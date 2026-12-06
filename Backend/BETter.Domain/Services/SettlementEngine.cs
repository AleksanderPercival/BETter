using BETter.Domain.Entities;
using BETter.Domain.Enums;
using BETter.Domain.Exceptions;
using BETter.Domain.Ports;

namespace BETter.Domain.Services;

public class SettlementEngine : ISettlementEngine
{
    private readonly ISportEventRepository _sportEventRepository;
    private readonly IBetSlipRepository _betSlipRepository;
    private readonly IWalletPort _walletPort;
    private readonly ICouponCalculator _couponCalculator;
    private readonly TimeProvider _timeProvider;

    public SettlementEngine(
        ISportEventRepository sportEventRepository,
        IBetSlipRepository betSlipRepository,
        IWalletPort walletPort,
        ICouponCalculator couponCalculator,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(sportEventRepository);
        ArgumentNullException.ThrowIfNull(betSlipRepository);
        ArgumentNullException.ThrowIfNull(walletPort);
        ArgumentNullException.ThrowIfNull(couponCalculator);

        _sportEventRepository = sportEventRepository;
        _betSlipRepository = betSlipRepository;
        _walletPort = walletPort;
        _couponCalculator = couponCalculator;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<EventSettlementSummary> SettleSportEventAsync(
        Guid sportEventId,
        CancellationToken cancellationToken = default)
    {
        if (sportEventId == Guid.Empty)
            throw new DomainException("SportEventId cannot be empty.");

        var sportEvent = await _sportEventRepository.GetByIdAsync(sportEventId, cancellationToken)
            ?? throw new DomainException($"SportEvent '{sportEventId}' was not found.");

        return await SettleSportEventAsync(sportEvent, cancellationToken);
    }

    public async Task<EventSettlementSummary> SettleSportEventAsync(
        SportEvent sportEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sportEvent);

        if (sportEvent.Status is not (EventStatus.Final or EventStatus.Postponed or EventStatus.Canceled))
        {
            throw new DomainException(
                $"SportEvent '{sportEvent.Id}' cannot be settled while in status '{sportEvent.Status}'. Expected Final, Postponed, or Canceled.");
        }

        if (sportEvent.Status == EventStatus.Final &&
            (!sportEvent.HomeScore.HasValue || !sportEvent.AwayScore.HasValue))
        {
            throw new DomainException(
                $"SportEvent '{sportEvent.Id}' has Final status but is missing HomeScore or AwayScore.");
        }

        sportEvent.SuspendAllMarkets();

        var resolvedBySelectionId = ResolveEventSelections(sportEvent);
        await _sportEventRepository.SaveAsync(sportEvent, cancellationToken);

        var openSlips = await _betSlipRepository.GetOpenSlipsBySportEventIdAsync(
            sportEvent.Id,
            cancellationToken);

        var settledAt = _timeProvider.GetUtcNow();
        int wonSlips = 0;
        int lostSlips = 0;
        int voidSlips = 0;
        int remainingOpenSlips = 0;

        foreach (var slip in openSlips)
        {
            if (slip.Status != SlipStatus.Open)
                continue;

            bool slipModified = false;

            foreach (var item in slip.Items.Where(i => i.SportEventId == sportEvent.Id && i.Status == SelectionStatus.Pending))
            {
                if (resolvedBySelectionId.TryGetValue(item.SelectionId, out var resolvedStatus))
                {
                    item.Settle(resolvedStatus);
                    slipModified = true;
                }
                else if (TryResolveFallbackStatus(sportEvent, item.MarketName, item.SelectionName, out var fallbackStatus))
                {
                    item.Settle(fallbackStatus);
                    slipModified = true;
                }
            }

            // PU-12: Kupon jest rozliczany finansowo, gdy wszystkie jego selekcje mają już status końcowy
            if (slip.Items.Count > 0 && slip.Items.All(i => i.Status != SelectionStatus.Pending))
            {
                if (slip.Items.Any(i => i.Status == SelectionStatus.Lost))
                {
                    slip.MarkAsLost(settledAt);
                    await _walletPort.SettleLossAsync(
                        slip.UserId,
                        slip.Id,
                        slip.GrossStake,
                        cancellationToken);
                    lostSlips++;
                }
                else if (slip.Items.All(i => i.Status == SelectionStatus.Void))
                {
                    slip.MarkAsVoid(settledAt);
                    await _walletPort.RefundVoidAsync(
                        slip.UserId,
                        slip.Id,
                        slip.GrossStake,
                        cancellationToken);
                    voidSlips++;
                }
                else
                {
                    // Wszystkie selekcje mają status Won lub Void (przy min. 1 Won) -> przeliczenie z kursem 1.00m dla Void
                    var finalTotalOdds = _couponCalculator.CalculateTotalOdds(slip.Items);
                    var effectiveNetStake = slip.NetStake > 0m
                        ? slip.NetStake
                        : Math.Round(slip.GrossStake * slip.TaxMultiplier, 2, MidpointRounding.AwayFromZero);
                    var finalPayout = _couponCalculator.CalculatePotentialPayout(effectiveNetStake, finalTotalOdds);

                    slip.MarkAsWon(finalTotalOdds, finalPayout, settledAt);
                    await _walletPort.SettleWinAsync(
                        slip.UserId,
                        slip.Id,
                        slip.GrossStake,
                        finalPayout,
                        cancellationToken);
                    wonSlips++;
                }

                slipModified = true;
            }
            else
            {
                remainingOpenSlips++;
            }

            if (slipModified)
            {
                await _betSlipRepository.UpdateAsync(slip, cancellationToken);
            }
        }

        return new EventSettlementSummary(
            sportEvent.Id,
            sportEvent.Status,
            resolvedBySelectionId.Count,
            openSlips.Count,
            wonSlips,
            lostSlips,
            voidSlips,
            remainingOpenSlips);
    }

    private static Dictionary<Guid, SelectionStatus> ResolveEventSelections(SportEvent sportEvent)
    {
        var resolved = new Dictionary<Guid, SelectionStatus>();

        if (sportEvent.Status is EventStatus.Postponed or EventStatus.Canceled)
        {
            foreach (var selection in sportEvent.Markets.SelectMany(m => m.Selections))
            {
                if (selection.Status == SelectionStatus.Pending)
                {
                    selection.Settle(SelectionStatus.Void);
                }

                resolved[selection.Id] = selection.Status;
            }

            return resolved;
        }

        var winningOutcome = Determine1X2Outcome(sportEvent.HomeScore!.Value, sportEvent.AwayScore!.Value);

        foreach (var market in sportEvent.Markets)
        {
            if (!Is1X2Market(market.Name))
                continue;

            foreach (var selection in market.Selections)
            {
                if (selection.Status == SelectionStatus.Pending)
                {
                    var normalizedCode = Normalize1X2SelectionCode(selection.Name);
                    if (normalizedCode is null)
                        continue;

                    var status = normalizedCode == winningOutcome
                        ? SelectionStatus.Won
                        : SelectionStatus.Lost;

                    selection.Settle(status);
                }

                resolved[selection.Id] = selection.Status;
            }
        }

        return resolved;
    }

    private static bool TryResolveFallbackStatus(
        SportEvent sportEvent,
        string marketName,
        string selectionName,
        out SelectionStatus status)
    {
        if (sportEvent.Status is EventStatus.Postponed or EventStatus.Canceled)
        {
            status = SelectionStatus.Void;
            return true;
        }

        if (sportEvent.Status == EventStatus.Final &&
            sportEvent.HomeScore.HasValue &&
            sportEvent.AwayScore.HasValue &&
            Is1X2Market(marketName))
        {
            var normalizedCode = Normalize1X2SelectionCode(selectionName);
            if (normalizedCode is not null)
            {
                var winningOutcome = Determine1X2Outcome(sportEvent.HomeScore.Value, sportEvent.AwayScore.Value);
                status = normalizedCode == winningOutcome
                    ? SelectionStatus.Won
                    : SelectionStatus.Lost;
                return true;
            }
        }

        status = SelectionStatus.Pending;
        return false;
    }

    private static string Determine1X2Outcome(int homeScore, int awayScore)
    {
        if (homeScore > awayScore)
            return "1";
        if (homeScore < awayScore)
            return "2";
        return "X";
    }

    private static bool Is1X2Market(string marketName)
    {
        if (string.IsNullOrWhiteSpace(marketName))
            return false;

        var normalized = marketName.Trim();
        return normalized.StartsWith("1X2", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "Match Result", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "Wynik meczu", StringComparison.OrdinalIgnoreCase);
    }

    private static string? Normalize1X2SelectionCode(string selectionName)
    {
        if (string.IsNullOrWhiteSpace(selectionName))
            return null;

        return selectionName.Trim().ToUpperInvariant() switch
        {
            "1" or "HOME" or "HOME WIN" or "GOSPODARZE" or "WYGRANA GOSPODARZY" => "1",
            "X" or "DRAW" or "REMIS" => "X",
            "2" or "AWAY" or "AWAY WIN" or "GOŚCIE" or "GOSCIE" or "WYGRANA GOŚCI" or "WYGRANA GOSCI" => "2",
            _ => null
        };
    }
}
