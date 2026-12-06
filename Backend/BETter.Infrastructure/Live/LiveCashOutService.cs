using BETter.Domain.Entities;
using BETter.Domain.Enums;
using BETter.Domain.Exceptions;
using BETter.Domain.Ports;
using BETter.Infrastructure.Persistence;
using BETter.Infrastructure.Repositories;

namespace BETter.Infrastructure.Live;

public sealed record CashOutQuoteResult(
    Guid SlipId,
    bool IsAvailable,
    decimal CashOutAmount,
    decimal MarginMultiplier,
    string? Reason = null);

public sealed record CashOutExecutionResult(
    Guid SlipId,
    string Status,
    decimal CashOutAmount,
    DateTimeOffset SettledAt,
    WalletSnapshot Wallet,
    SlipSettledNotification Notification);

public interface ICashOutCoordinator
{
    Task<CashOutQuoteResult> GetQuoteAsync(Guid slipId, CancellationToken cancellationToken = default);

    Task<CashOutExecutionResult> ExecuteCashOutAsync(
        Guid slipId,
        Guid? userId = null,
        decimal? expectedAmount = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Koordynator wyceny i transakcyjnego wykonania wcześniejszego zamknięcia kuponu (Cash-out - PU-11 / WF-08).
/// </summary>
public class LiveCashOutService : ICashOutCoordinator
{
    public const decimal DefaultOperatorMarginMultiplier = 0.90m;

    private readonly BetterDbContext _dbContext;
    private readonly IBetSlipRepository _betSlipRepository;
    private readonly ISportEventRepository _sportEventRepository;
    private readonly IWalletPort _walletPort;
    private readonly WalletRepository _walletRepository;

    public LiveCashOutService(
        BetterDbContext dbContext,
        IBetSlipRepository betSlipRepository,
        ISportEventRepository sportEventRepository,
        IWalletPort walletPort,
        WalletRepository walletRepository)
    {
        _dbContext = dbContext;
        _betSlipRepository = betSlipRepository;
        _sportEventRepository = sportEventRepository;
        _walletPort = walletPort;
        _walletRepository = walletRepository;
    }

    public async Task<CashOutQuoteResult> GetQuoteAsync(
        Guid slipId,
        CancellationToken cancellationToken = default)
    {
        if (slipId == Guid.Empty)
        {
            throw new DomainException("SlipId cannot be empty.");
        }

        var slip = await _betSlipRepository.GetByIdAsync(slipId, cancellationToken)
            ?? throw new DomainException($"BetSlip '{slipId}' was not found.");

        return await EvaluateQuoteInternalAsync(slip, cancellationToken);
    }

    public async Task<CashOutExecutionResult> ExecuteCashOutAsync(
        Guid slipId,
        Guid? userId = null,
        decimal? expectedAmount = null,
        CancellationToken cancellationToken = default)
    {
        if (slipId == Guid.Empty)
        {
            throw new DomainException("SlipId cannot be empty.");
        }

        return await _dbContext.ExecuteInTransactionAsync(async ct =>
        {
            var slip = await _betSlipRepository.GetByIdAsync(slipId, ct)
                ?? throw new DomainException($"BetSlip '{slipId}' was not found.");

            var effectiveUserId = userId.HasValue && userId.Value != Guid.Empty
                ? userId.Value
                : slip.UserId;

            if (slip.UserId != effectiveUserId)
            {
                throw new DomainException("BetSlip does not belong to the specified user.");
            }

            // PU-11 / 3 & 3a: Weryfikacja w transakcji ACID czy żaden rynek nie przeszedł w stan Suspended Market
            var quote = await EvaluateQuoteInternalAsync(slip, ct);
            if (!quote.IsAvailable)
            {
                throw new DomainException(quote.Reason ?? "Cash-out is currently unavailable for this bet slip.");
            }

            if (expectedAmount.HasValue)
            {
                var roundedExpected = Math.Round(expectedAmount.Value, 2, MidpointRounding.AwayFromZero);
                if (roundedExpected != quote.CashOutAmount)
                {
                    throw new DomainException(
                        $"Cash-out offer changed from {roundedExpected:F2} PLN to {quote.CashOutAmount:F2} PLN.");
                }
            }

            var settledAt = DateTimeOffset.UtcNow;
            slip.MarkAsCashedOut(quote.CashOutAmount, settledAt);

            // PU-11 / 5: Zdjęcie pierwotnej stawki z FrozenBalance, zasilenie AvailableBalance kwotą Cash-out + wpis w Ledgerze
            await _walletPort.CashOutAsync(
                slip.UserId,
                slip.Id,
                slip.GrossStake,
                quote.CashOutAmount,
                ct);

            await _betSlipRepository.UpdateAsync(slip, ct);

            var walletSnapshot = await _walletRepository.GetSnapshotAsync(slip.UserId, ct);

            var notification = new SlipSettledNotification(
                SlipId: slip.Id,
                Id: slip.Id,
                UserId: slip.UserId,
                Status: slip.Status.ToString(),
                GrossStake: slip.GrossStake,
                SettledPayout: quote.CashOutAmount,
                Payout: quote.CashOutAmount,
                SettledAtUtc: settledAt);

            return new CashOutExecutionResult(
                slip.Id,
                slip.Status.ToString(),
                quote.CashOutAmount,
                settledAt,
                walletSnapshot,
                notification);
        }, cancellationToken);
    }

    private async Task<CashOutQuoteResult> EvaluateQuoteInternalAsync(
        BetSlip slip,
        CancellationToken cancellationToken)
    {
        if (slip.Status != SlipStatus.Open)
        {
            return new CashOutQuoteResult(
                slip.Id,
                IsAvailable: false,
                CashOutAmount: 0.00m,
                DefaultOperatorMarginMultiplier,
                Reason: $"Cash-out unavailable: slip is already in status '{slip.Status}'.");
        }

        if (slip.Items.Count == 0)
        {
            return new CashOutQuoteResult(
                slip.Id,
                IsAvailable: false,
                CashOutAmount: 0.00m,
                DefaultOperatorMarginMultiplier,
                Reason: "Cash-out unavailable: slip has no selections.");
        }

        if (slip.Items.Any(i => i.Status == SelectionStatus.Lost))
        {
            return new CashOutQuoteResult(
                slip.Id,
                IsAvailable: false,
                CashOutAmount: 0.00m,
                DefaultOperatorMarginMultiplier,
                Reason: "Cash-out unavailable: at least one selection on the slip has already lost.");
        }

        decimal progressionMultiplier = 1.00m;

        foreach (var item in slip.Items)
        {
            if (item.Status == SelectionStatus.Won)
            {
                progressionMultiplier *= item.LockedOdds;
                continue;
            }

            if (item.Status == SelectionStatus.Void)
            {
                progressionMultiplier *= 1.00m;
                continue;
            }

            var sportEvent = await _sportEventRepository.GetByIdAsync(item.SportEventId, cancellationToken);
            if (sportEvent is null)
            {
                return new CashOutQuoteResult(
                    slip.Id,
                    IsAvailable: false,
                    CashOutAmount: 0.00m,
                    DefaultOperatorMarginMultiplier,
                    Reason: $"Event '{item.EventName}' was not found.");
            }

            if (sportEvent.Status is not (EventStatus.Prematch or EventStatus.Live))
            {
                return new CashOutQuoteResult(
                    slip.Id,
                    IsAvailable: false,
                    CashOutAmount: 0.00m,
                    DefaultOperatorMarginMultiplier,
                    Reason: $"Event '{sportEvent.DisplayName}' is no longer active ({sportEvent.Status}).");
            }

            var market = sportEvent.Markets.FirstOrDefault(m => m.Id == item.MarketId);
            if (market is null || market.IsSuspended)
            {
                return new CashOutQuoteResult(
                    slip.Id,
                    IsAvailable: false,
                    CashOutAmount: 0.00m,
                    DefaultOperatorMarginMultiplier,
                    Reason: $"Market '{item.MarketName}' for '{sportEvent.DisplayName}' is currently suspended (Suspended Market).");
            }

            var selection = market.Selections.FirstOrDefault(s => s.Id == item.SelectionId);
            if (selection is null || selection.Status != SelectionStatus.Pending || selection.Odds <= 0m)
            {
                return new CashOutQuoteResult(
                    slip.Id,
                    IsAvailable: false,
                    CashOutAmount: 0.00m,
                    DefaultOperatorMarginMultiplier,
                    Reason: $"Selection '{item.SelectionName}' is currently unavailable for Cash-out.");
            }

            // Stosunek kursu zawartego (LockedOdds) do aktualnego kursu Live (PU-11 Krok 1)
            progressionMultiplier *= (item.LockedOdds / selection.Odds);
        }

        var effectiveNetStake = slip.NetStake > 0m
            ? slip.NetStake
            : Math.Round(slip.GrossStake * slip.TaxMultiplier, 2, MidpointRounding.AwayFromZero);

        var rawCashOut = effectiveNetStake * progressionMultiplier * DefaultOperatorMarginMultiplier;
        var maxCap = slip.PotentialPayout > 0m
            ? Math.Round(slip.PotentialPayout * 0.98m, 2, MidpointRounding.AwayFromZero)
            : rawCashOut;

        var finalOffer = Math.Round(Math.Clamp(rawCashOut, 0.01m, Math.Max(0.01m, maxCap)), 2, MidpointRounding.AwayFromZero);

        return new CashOutQuoteResult(
            slip.Id,
            IsAvailable: true,
            CashOutAmount: finalOffer,
            DefaultOperatorMarginMultiplier);
    }
}
