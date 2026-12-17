using BETter.Domain.Exceptions;
using BETter.Wallet.Entities;
using BETter.Wallet.Ports;

namespace BETter.Wallet.Services;

public class WalletService : IWalletService
{
    public const int MaxLedgerHistoryLimit = 500;

    private readonly IWalletRepository _walletRepository;
    private readonly IPaymentGatewayPort _paymentGateway;
    private readonly TimeProvider _timeProvider;

    public WalletService(
        IWalletRepository walletRepository,
        IPaymentGatewayPort paymentGateway,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(walletRepository);
        ArgumentNullException.ThrowIfNull(paymentGateway);

        _walletRepository = walletRepository;
        _paymentGateway = paymentGateway;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public Task<Entities.Wallet> GetWalletAsync(
        Guid userId,
        CancellationToken cancellationToken = default) =>
        LoadWalletAsync(userId, cancellationToken);

    public async Task<IReadOnlyList<LedgerEntry>> GetLedgerHistoryAsync(
        Guid userId,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        if (limit <= 0)
            throw new DomainException("Ledger history limit must be greater than zero.");

        var effectiveLimit = Math.Min(limit, MaxLedgerHistoryLimit);
        var wallet = await LoadWalletAsync(userId, cancellationToken);

        return await _walletRepository.GetLedgerEntriesAsync(wallet.Id, effectiveLimit, cancellationToken);
    }

    public async Task<LedgerEntry> DepositAsync(
        Guid userId,
        decimal amount,
        CancellationToken cancellationToken = default)
    {
        var wallet = await LoadWalletAsync(userId, cancellationToken);
        var now = _timeProvider.GetUtcNow();
        var utcDayStart = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);

        var depositedToday = await _walletRepository.GetDailyDepositTotalAsync(
            wallet.Id,
            utcDayStart,
            cancellationToken);

        wallet.EnsureCanDeposit(amount, depositedToday);

        var roundedAmount = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
        var isAuthorized = await _paymentGateway.AuthorizeDepositAsync(userId, roundedAmount, cancellationToken);
        if (!isAuthorized)
        {
            throw new DomainException("Deposit authorization was declined by the external payment gateway.");
        }

        var entry = wallet.Deposit(roundedAmount, depositedToday, now);
        await _walletRepository.UpdateAsync(wallet, cancellationToken);
        return entry;
    }

    public async Task<LedgerEntry> WithdrawAsync(
        Guid userId,
        decimal amount,
        CancellationToken cancellationToken = default)
    {
        var wallet = await LoadWalletAsync(userId, cancellationToken);
        wallet.EnsureCanWithdraw(amount);

        var roundedAmount = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
        var isProcessed = await _paymentGateway.ProcessWithdrawalAsync(userId, roundedAmount, cancellationToken);
        if (!isProcessed)
        {
            throw new DomainException("Withdrawal request was rejected by the external payment gateway.");
        }

        var entry = wallet.Withdraw(roundedAmount, _timeProvider.GetUtcNow());
        await _walletRepository.UpdateAsync(wallet, cancellationToken);
        return entry;
    }

    public async Task<bool> HoldStakeAsync(
        Guid userId,
        Guid betSlipId,
        decimal amount,
        CancellationToken cancellationToken = default)
    {
        var wallet = await LoadWalletAsync(userId, cancellationToken);

        if (!wallet.TryHoldStake(betSlipId, amount, _timeProvider.GetUtcNow(), out _))
        {
            return false;
        }

        await _walletRepository.UpdateAsync(wallet, cancellationToken);
        return true;
    }

    public async Task SettleWinAsync(
        Guid userId,
        Guid betSlipId,
        decimal stakeAmount,
        decimal payoutAmount,
        CancellationToken cancellationToken = default)
    {
        var wallet = await LoadWalletAsync(userId, cancellationToken);
        wallet.SettleWin(betSlipId, stakeAmount, payoutAmount, _timeProvider.GetUtcNow());
        await _walletRepository.UpdateAsync(wallet, cancellationToken);
    }

    public async Task SettleLossAsync(
        Guid userId,
        Guid betSlipId,
        decimal stakeAmount,
        CancellationToken cancellationToken = default)
    {
        var wallet = await LoadWalletAsync(userId, cancellationToken);
        wallet.SettleLoss(betSlipId, stakeAmount, _timeProvider.GetUtcNow());
        await _walletRepository.UpdateAsync(wallet, cancellationToken);
    }

    public async Task RefundVoidAsync(
        Guid userId,
        Guid betSlipId,
        decimal stakeAmount,
        CancellationToken cancellationToken = default)
    {
        var wallet = await LoadWalletAsync(userId, cancellationToken);
        wallet.RefundVoid(betSlipId, stakeAmount, _timeProvider.GetUtcNow());
        await _walletRepository.UpdateAsync(wallet, cancellationToken);
    }

    public async Task CashOutAsync(
        Guid userId,
        Guid betSlipId,
        decimal stakeAmount,
        decimal cashOutAmount,
        CancellationToken cancellationToken = default)
    {
        var wallet = await LoadWalletAsync(userId, cancellationToken);
        wallet.CashOut(betSlipId, stakeAmount, cashOutAmount, _timeProvider.GetUtcNow());
        await _walletRepository.UpdateAsync(wallet, cancellationToken);
    }

    public async Task UpdateBettingLimitsAsync(
        Guid userId,
        decimal? dailyDepositLimit,
        decimal? singleDepositMaxLimit,
        decimal? maxSingleStakeLimit,
        CancellationToken cancellationToken = default)
    {
        var wallet = await LoadWalletAsync(userId, cancellationToken);
        wallet.ConfigureLimits(
            dailyDepositLimit,
            singleDepositMaxLimit,
            maxSingleStakeLimit,
            _timeProvider.GetUtcNow());

        await _walletRepository.UpdateAsync(wallet, cancellationToken);
    }

    private async Task<Entities.Wallet> LoadWalletAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty)
            throw new DomainException("UserId cannot be empty.");

        var wallet = await _walletRepository.GetByUserIdAsync(userId, cancellationToken);
        return wallet ?? throw new DomainException($"Wallet for user {userId} was not found.");
    }
}
