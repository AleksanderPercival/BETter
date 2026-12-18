using BETter.Domain.Exceptions;
using BETter.Domain.Ports;
using BETter.Domain.Services;
using BETter.Infrastructure.Persistence;
using BETter.Wallet.Services;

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
    BETter.Wallet.Entities.Wallet Wallet,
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
/// Deleguje logikę biznesową do domenowego <see cref="ICashOutService"/> (BETter.Domain)
/// oraz odczytuje zaktualizowane salda z <see cref="IWalletService"/> (BETter.Wallet).
/// </summary>
public class LiveCashOutService : ICashOutCoordinator
{
    private readonly BetterDbContext _dbContext;
    private readonly ICashOutService _domainCashOutService;
    private readonly IBetSlipRepository _betSlipRepository;
    private readonly IWalletService _walletService;

    public LiveCashOutService(
        BetterDbContext dbContext,
        ICashOutService domainCashOutService,
        IBetSlipRepository betSlipRepository,
        IWalletService walletService)
    {
        _dbContext = dbContext;
        _domainCashOutService = domainCashOutService;
        _betSlipRepository = betSlipRepository;
        _walletService = walletService;
    }

    public async Task<CashOutQuoteResult> GetQuoteAsync(
        Guid slipId,
        CancellationToken cancellationToken = default)
    {
        var offer = await _domainCashOutService.CalculateCashOutOfferAsync(slipId, cancellationToken);

        return new CashOutQuoteResult(
            SlipId: offer.BetSlipId,
            IsAvailable: offer.IsAvailable,
            CashOutAmount: offer.CashOutAmount,
            MarginMultiplier: offer.MarginMultiplier,
            Reason: offer.UnavailableReason);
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

            decimal targetExpectedAmount;
            if (expectedAmount.HasValue)
            {
                targetExpectedAmount = expectedAmount.Value;
            }
            else
            {
                var currentOffer = await _domainCashOutService.CalculateCashOutOfferAsync(slipId, ct);
                if (!currentOffer.IsAvailable)
                {
                    throw new DomainException(
                        currentOffer.UnavailableReason ?? "Cash-out is currently unavailable for this bet slip.");
                }

                targetExpectedAmount = currentOffer.CashOutAmount;
            }

            var updatedSlip = await _domainCashOutService.ExecuteCashOutAsync(
                effectiveUserId,
                slipId,
                targetExpectedAmount,
                ct);

            var wallet = await _walletService.GetWalletAsync(updatedSlip.UserId, ct);
            var cashOutAmount = updatedSlip.SettledPayout ?? targetExpectedAmount;
            var settledAt = updatedSlip.SettledAt ?? DateTimeOffset.UtcNow;

            var notification = new SlipSettledNotification(
                SlipId: updatedSlip.Id,
                Id: updatedSlip.Id,
                UserId: updatedSlip.UserId,
                Status: updatedSlip.Status.ToString(),
                GrossStake: updatedSlip.GrossStake,
                SettledPayout: cashOutAmount,
                Payout: cashOutAmount,
                SettledAtUtc: settledAt);

            return new CashOutExecutionResult(
                updatedSlip.Id,
                updatedSlip.Status.ToString(),
                cashOutAmount,
                settledAt,
                wallet,
                notification);
        }, cancellationToken);
    }
}
