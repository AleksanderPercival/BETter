using BETter.Domain.Entities;
using BETter.Domain.Enums;
using BETter.Domain.Exceptions;
using BETter.Domain.Ports;
using BETter.Domain.Services;
using BETter.Infrastructure.Persistence;

namespace BETter.Infrastructure.Live;

public sealed record SettlementExecutionResult(
    Guid SportEventId,
    EventStatus EventStatus,
    int SettledSelectionsCount,
    int ProcessedSlipsCount,
    int WonSlipsCount,
    int LostSlipsCount,
    int VoidSlipsCount,
    int RemainingOpenSlipsCount,
    IReadOnlyList<SlipSettledNotification> SettledSlips);

public interface ISettlementEngine
{
    Task<SettlementExecutionResult> SettleSportEventAsync(
        Guid sportEventId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Silnik rozliczania zakładów (PU-12 / WF-07) wykonywany w atomowej transakcji ACID (WNF-02).
/// Obsługuje scenariusze WON, LOST, VOID oraz wielomeczowe kupony AKO w trakcie rozgrywania (PU-12 / 4a).
/// </summary>
public class LiveSettlementEngine : ISettlementEngine
{
    private readonly BetterDbContext _dbContext;
    private readonly ISportEventRepository _sportEventRepository;
    private readonly IBetSlipRepository _betSlipRepository;
    private readonly IWalletPort _walletPort;
    private readonly ICouponCalculator _couponCalculator;

    public LiveSettlementEngine(
        BetterDbContext dbContext,
        ISportEventRepository sportEventRepository,
        IBetSlipRepository betSlipRepository,
        IWalletPort walletPort,
        ICouponCalculator couponCalculator)
    {
        _dbContext = dbContext;
        _sportEventRepository = sportEventRepository;
        _betSlipRepository = betSlipRepository;
        _walletPort = walletPort;
        _couponCalculator = couponCalculator;
    }

    public async Task<SettlementExecutionResult> SettleSportEventAsync(
        Guid sportEventId,
        CancellationToken cancellationToken = default)
    {
        if (sportEventId == Guid.Empty)
        {
            throw new DomainException("SportEventId cannot be empty.");
        }

        return await _dbContext.ExecuteInTransactionAsync(async ct =>
        {
            var sportEvent = await _sportEventRepository.GetByIdAsync(sportEventId, ct)
                ?? throw new DomainException($"SportEvent '{sportEventId}' was not found.");

            if (sportEvent.Status is not (EventStatus.Final or EventStatus.Postponed or EventStatus.Canceled))
            {
                throw new DomainException(
                    $"SportEvent '{sportEvent.DisplayName}' cannot be settled while in status '{sportEvent.Status}'.");
            }

            if (sportEvent.Status == EventStatus.Final &&
                (!sportEvent.HomeScore.HasValue || !sportEvent.AwayScore.HasValue))
            {
                throw new DomainException(
                    $"SportEvent '{sportEvent.DisplayName}' has Final status but is missing final score.");
            }

            sportEvent.SuspendAllMarkets();

            var resolvedBySelectionId = ResolveSelections(sportEvent);
            await _sportEventRepository.SaveAsync(sportEvent, ct);

            var openSlips = await _betSlipRepository.GetOpenSlipsBySportEventIdAsync(sportEvent.Id, ct);
            var settledAt = DateTimeOffset.UtcNow;

            int wonCount = 0;
            int lostCount = 0;
            int voidCount = 0;
            int remainingOpenCount = 0;
            var settledNotifications = new List<SlipSettledNotification>();

            foreach (var slip in openSlips)
            {
                if (slip.Status != SlipStatus.Open)
                {
                    continue;
                }

                bool modified = false;

                foreach (var item in slip.Items.Where(i => i.SportEventId == sportEvent.Id && i.Status == SelectionStatus.Pending))
                {
                    if (resolvedBySelectionId.TryGetValue(item.SelectionId, out var itemOutcome))
                    {
                        item.Settle(itemOutcome);
                        modified = true;
                    }
                    else if (TryResolveBySelectionName(sportEvent, item.MarketName, item.SelectionName, out var fallbackOutcome))
                    {
                        item.Settle(fallbackOutcome);
                        modified = true;
                    }
                }

                bool hasLostSelection = slip.Items.Any(i => i.Status == SelectionStatus.Lost);
                bool allSelectionsResolved = slip.Items.Count > 0 && slip.Items.All(i => i.Status != SelectionStatus.Pending);

                if (hasLostSelection)
                {
                    // Kupon przegrany (LOST) -> pobranie stawki z FrozenBalance (wpis SettleLoss w Ledgerze)
                    slip.MarkAsLost(settledAt);
                    await _walletPort.SettleLossAsync(slip.UserId, slip.Id, slip.GrossStake, ct);
                    lostCount++;
                    modified = true;

                    settledNotifications.Add(new SlipSettledNotification(
                        SlipId: slip.Id,
                        Id: slip.Id,
                        UserId: slip.UserId,
                        Status: slip.Status.ToString(),
                        GrossStake: slip.GrossStake,
                        SettledPayout: 0.00m,
                        Payout: 0.00m,
                        SettledAtUtc: settledAt));
                }
                else if (allSelectionsResolved)
                {
                    if (slip.Items.All(i => i.Status == SelectionStatus.Void))
                    {
                        // Całkowity zwrot (VOID) -> pełna stawka brutto wraca z FrozenBalance na AvailableBalance (RefundVoid)
                        slip.MarkAsVoid(settledAt);
                        await _walletPort.RefundVoidAsync(slip.UserId, slip.Id, slip.GrossStake, ct);
                        voidCount++;

                        settledNotifications.Add(new SlipSettledNotification(
                            SlipId: slip.Id,
                            Id: slip.Id,
                            UserId: slip.UserId,
                            Status: slip.Status.ToString(),
                            GrossStake: slip.GrossStake,
                            SettledPayout: slip.GrossStake,
                            Payout: slip.GrossStake,
                            SettledAtUtc: settledAt));
                    }
                    else
                    {
                        // Kupon wygrany (WON) -> przeliczenie EffectiveOdds (1.00m dla VOID) i wypłata na AvailableBalance (Payout)
                        var finalTotalOdds = _couponCalculator.CalculateTotalOdds(slip.Items);
                        var effectiveNetStake = slip.NetStake > 0m
                            ? slip.NetStake
                            : Math.Round(slip.GrossStake * slip.TaxMultiplier, 2, MidpointRounding.AwayFromZero);
                        var finalPayout = _couponCalculator.CalculatePotentialPayout(effectiveNetStake, finalTotalOdds);

                        slip.MarkAsWon(finalTotalOdds, finalPayout, settledAt);
                        await _walletPort.SettleWinAsync(slip.UserId, slip.Id, slip.GrossStake, finalPayout, ct);
                        wonCount++;

                        settledNotifications.Add(new SlipSettledNotification(
                            SlipId: slip.Id,
                            Id: slip.Id,
                            UserId: slip.UserId,
                            Status: slip.Status.ToString(),
                            GrossStake: slip.GrossStake,
                            SettledPayout: finalPayout,
                            Payout: finalPayout,
                            SettledAtUtc: settledAt));
                    }

                    modified = true;
                }
                else
                {
                    // PU-12 / 4a: Na kuponie AKO pozostały jeszcze nierozstrzygnięte spotkania i brak statusu LOST
                    remainingOpenCount++;
                }

                if (modified)
                {
                    await _betSlipRepository.UpdateAsync(slip, ct);
                }
            }

            return new SettlementExecutionResult(
                sportEvent.Id,
                sportEvent.Status,
                resolvedBySelectionId.Count,
                openSlips.Count,
                wonCount,
                lostCount,
                voidCount,
                remainingOpenCount,
                settledNotifications);
        }, cancellationToken);
    }

    private static Dictionary<Guid, SelectionStatus> ResolveSelections(SportEvent sportEvent)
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

        var winningCode = Determine1X2Winner(sportEvent.HomeScore!.Value, sportEvent.AwayScore!.Value);

        foreach (var market in sportEvent.Markets)
        {
            if (!Is1X2Market(market.Name))
            {
                continue;
            }

            foreach (var selection in market.Selections)
            {
                if (selection.Status == SelectionStatus.Pending)
                {
                    var code = NormalizeSelectionCode(selection.Name);
                    if (code is not null)
                    {
                        selection.Settle(code == winningCode ? SelectionStatus.Won : SelectionStatus.Lost);
                    }
                }

                resolved[selection.Id] = selection.Status;
            }
        }

        return resolved;
    }

    private static bool TryResolveBySelectionName(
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
            var code = NormalizeSelectionCode(selectionName);
            if (code is not null)
            {
                var winningCode = Determine1X2Winner(sportEvent.HomeScore.Value, sportEvent.AwayScore.Value);
                status = code == winningCode ? SelectionStatus.Won : SelectionStatus.Lost;
                return true;
            }
        }

        status = SelectionStatus.Pending;
        return false;
    }

    private static string Determine1X2Winner(int homeScore, int awayScore)
    {
        if (homeScore > awayScore) return "1";
        if (homeScore < awayScore) return "2";
        return "X";
    }

    private static bool Is1X2Market(string marketName) =>
        !string.IsNullOrWhiteSpace(marketName) &&
        (marketName.Trim().StartsWith("1X2", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(marketName.Trim(), "Match Result", StringComparison.OrdinalIgnoreCase));

    private static string? NormalizeSelectionCode(string selectionName) =>
        selectionName.Trim().ToUpperInvariant() switch
        {
            "1" or "HOME" => "1",
            "X" or "DRAW" => "X",
            "2" or "AWAY" => "2",
            _ => null
        };
}
