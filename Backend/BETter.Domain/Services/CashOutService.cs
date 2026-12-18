using BETter.Domain.Entities;
using BETter.Domain.Enums;
using BETter.Domain.Exceptions;
using BETter.Domain.Ports;

namespace BETter.Domain.Services;

public class CashOutService : ICashOutService
{
    public const decimal DefaultMarginMultiplier = 0.90m;

    private readonly IBetSlipRepository _betSlipRepository;
    private readonly ISportEventRepository _sportEventRepository;
    private readonly IWalletPort _walletPort;
    private readonly TimeProvider _timeProvider;

    public decimal MarginMultiplier { get; }

    public CashOutService(
        IBetSlipRepository betSlipRepository,
        ISportEventRepository sportEventRepository,
        IWalletPort walletPort,
        decimal marginMultiplier = DefaultMarginMultiplier,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(betSlipRepository);
        ArgumentNullException.ThrowIfNull(sportEventRepository);
        ArgumentNullException.ThrowIfNull(walletPort);

        if (marginMultiplier is <= 0m or > 1.00m)
            throw new DomainException("Cash-out margin multiplier must be in range (0.00, 1.00].");

        _betSlipRepository = betSlipRepository;
        _sportEventRepository = sportEventRepository;
        _walletPort = walletPort;
        MarginMultiplier = marginMultiplier;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<CashOutOffer> CalculateCashOutOfferAsync(
        Guid betSlipId,
        CancellationToken cancellationToken = default)
    {
        if (betSlipId == Guid.Empty)
            throw new DomainException("BetSlipId cannot be empty.");

        var slip = await _betSlipRepository.GetByIdAsync(betSlipId, cancellationToken)
            ?? throw new DomainException($"BetSlip '{betSlipId}' was not found.");

        return await EvaluateOfferAsync(slip, cancellationToken);
    }

    public async Task<BetSlip> ExecuteCashOutAsync(
        Guid userId,
        Guid betSlipId,
        decimal expectedAmount,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
            throw new DomainException("UserId cannot be empty.");
        if (betSlipId == Guid.Empty)
            throw new DomainException("BetSlipId cannot be empty.");
        if (expectedAmount <= 0m)
            throw new DomainException("Expected cash-out amount must be greater than zero.");

        var slip = await _betSlipRepository.GetByIdAsync(betSlipId, cancellationToken)
            ?? throw new DomainException($"BetSlip '{betSlipId}' was not found.");

        if (slip.UserId != userId)
            throw new DomainException("BetSlip does not belong to the specified user.");

        var offer = await EvaluateOfferAsync(slip, cancellationToken);
        if (!offer.IsAvailable)
        {
            throw new DomainException(offer.UnavailableReason ?? "Cash-out is currently unavailable for this bet slip.");
        }

        var normalizedExpected = Math.Round(expectedAmount, 2, MidpointRounding.AwayFromZero);
        if (normalizedExpected != offer.CashOutAmount)
        {
            throw new DomainException(
                $"Cash-out offer changed from {normalizedExpected:F2} to {offer.CashOutAmount:F2}.");
        }

        var settledAt = _timeProvider.GetUtcNow();
        slip.MarkAsCashedOut(offer.CashOutAmount, settledAt);

        await _walletPort.CashOutAsync(
            userId,
            slip.Id,
            slip.GrossStake,
            offer.CashOutAmount,
            cancellationToken);

        await _betSlipRepository.UpdateAsync(slip, cancellationToken);

        return slip;
    }

    private async Task<CashOutOffer> EvaluateOfferAsync(
        BetSlip slip,
        CancellationToken cancellationToken)
    {
        if (slip.Status != SlipStatus.Open)
        {
            return CashOutOffer.Unavailable(
                slip.Id,
                MarginMultiplier,
                $"BetSlip is not open (current status: {slip.Status}).");
        }

        if (slip.Items.Count == 0)
        {
            return CashOutOffer.Unavailable(
                slip.Id,
                MarginMultiplier,
                "BetSlip contains no selections.");
        }

        if (slip.Items.Any(i => i.Status == SelectionStatus.Lost))
        {
            return CashOutOffer.Unavailable(
                slip.Id,
                MarginMultiplier,
                "Cash-out is unavailable because at least one selection has already lost.");
        }

        decimal oddsRatioProduct = 1.00m;
        int pendingSelectionsCount = 0;
        var eventCache = new Dictionary<Guid, SportEvent?>();

        foreach (var item in slip.Items)
        {
            if (item.Status == SelectionStatus.Won)
            {
                oddsRatioProduct *= item.LockedOdds;
                continue;
            }

            if (item.Status == SelectionStatus.Void)
            {
                continue;
            }

            if (!eventCache.TryGetValue(item.SportEventId, out var sportEvent))
            {
                sportEvent = await _sportEventRepository.GetByIdAsync(item.SportEventId, cancellationToken);
                eventCache[item.SportEventId] = sportEvent;
            }

            if (sportEvent is null)
            {
                return CashOutOffer.Unavailable(
                    slip.Id,
                    MarginMultiplier,
                    $"SportEvent '{item.SportEventId}' was not found.");
            }

            var market = sportEvent.Markets.FirstOrDefault(m => m.Id == item.MarketId);
            if (market is null)
            {
                return CashOutOffer.Unavailable(
                    slip.Id,
                    MarginMultiplier,
                    $"Market '{item.MarketId}' was not found in '{sportEvent.DisplayName}'.");
            }

            // PU-11 / 3a: Blokada Cash-out gdy rynek jest zamrożony (Suspended Market)
            if (market.IsSuspended)
            {
                return CashOutOffer.Unavailable(
                    slip.Id,
                    MarginMultiplier,
                    $"Market '{market.Name}' for '{sportEvent.DisplayName}' is currently suspended (Suspended Market).");
            }

            if (sportEvent.Status is not (EventStatus.Prematch or EventStatus.Live))
            {
                return CashOutOffer.Unavailable(
                    slip.Id,
                    MarginMultiplier,
                    $"Event '{sportEvent.DisplayName}' is no longer active for cash-out (status: {sportEvent.Status}).");
            }

            var selection = market.Selections.FirstOrDefault(s => s.Id == item.SelectionId);
            if (selection is null)
            {
                return CashOutOffer.Unavailable(
                    slip.Id,
                    MarginMultiplier,
                    $"Selection '{item.SelectionId}' was not found.");
            }

            if (selection.Status == SelectionStatus.Lost)
            {
                return CashOutOffer.Unavailable(
                    slip.Id,
                    MarginMultiplier,
                    $"Selection '{selection.Name}' in '{sportEvent.DisplayName}' has lost.");
            }

            if (selection.Status == SelectionStatus.Won)
            {
                oddsRatioProduct *= item.LockedOdds;
                continue;
            }

            if (selection.Status == SelectionStatus.Void)
            {
                continue;
            }

            if (selection.Odds < Selection.MinOdds)
            {
                return CashOutOffer.Unavailable(
                    slip.Id,
                    MarginMultiplier,
                    $"Invalid current odds ({selection.Odds:F2}) for selection '{selection.Name}'.");
            }

            pendingSelectionsCount++;
            oddsRatioProduct *= item.LockedOdds / selection.Odds;
        }

        if (pendingSelectionsCount == 0)
        {
            return CashOutOffer.Unavailable(
                slip.Id,
                MarginMultiplier,
                "All selections on this bet slip are already settled.");
        }

        var netStake = slip.NetStake > 0m
            ? slip.NetStake
            : Math.Round(slip.GrossStake * slip.TaxMultiplier, 2, MidpointRounding.AwayFromZero);

        if (netStake <= 0m)
        {
            return CashOutOffer.Unavailable(
                slip.Id,
                MarginMultiplier,
                "BetSlip net stake must be greater than zero.");
        }

        var proposedAmount = Math.Round(
            netStake * oddsRatioProduct * MarginMultiplier,
            2,
            MidpointRounding.AwayFromZero);

        if (slip.PotentialPayout > 0m && proposedAmount > slip.PotentialPayout)
        {
            proposedAmount = slip.PotentialPayout;
        }

        if (proposedAmount <= 0m)
        {
            return CashOutOffer.Unavailable(
                slip.Id,
                MarginMultiplier,
                "Calculated cash-out amount must be greater than zero.");
        }

        return CashOutOffer.Available(slip.Id, proposedAmount, MarginMultiplier);
    }
}
