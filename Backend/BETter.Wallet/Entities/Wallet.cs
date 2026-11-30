using BETter.Domain.Exceptions;
using BETter.Wallet.Enums;

namespace BETter.Wallet.Entities;

public class Wallet
{
    private readonly List<LedgerEntry> _ledgerEntries = [];

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public decimal AvailableBalance { get; private set; }
    public decimal FrozenBalance { get; private set; }
    public decimal BonusBalance { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public long Version { get; private set; }
    public BettingLimits? BettingLimits { get; private set; }

    public IReadOnlyCollection<LedgerEntry> LedgerEntries => _ledgerEntries.AsReadOnly();

    private Wallet() { }

    public Wallet(
        Guid id,
        Guid userId,
        DateTimeOffset createdAt,
        decimal initialAvailableBalance = 0.00m,
        decimal initialBonusBalance = 0.00m,
        BettingLimits? bettingLimits = null)
    {
        if (id == Guid.Empty)
            throw new DomainException("Wallet Id cannot be empty.");
        if (userId == Guid.Empty)
            throw new DomainException("UserId cannot be empty.");
        if (bettingLimits is not null && bettingLimits.WalletId != id)
            throw new DomainException("BettingLimits does not belong to this Wallet.");

        Id = id;
        UserId = userId;
        AvailableBalance = ValidateNonNegativeAmount(initialAvailableBalance, nameof(initialAvailableBalance));
        FrozenBalance = 0.00m;
        BonusBalance = ValidateNonNegativeAmount(initialBonusBalance, nameof(initialBonusBalance));
        UpdatedAt = createdAt;
        Version = 1;
        BettingLimits = bettingLimits;
    }

    public void EnsureCanDeposit(decimal amount, decimal depositedToday)
    {
        var roundedAmount = ValidatePositiveAmount(amount, "Deposit amount");
        var roundedDepositedToday = ValidateNonNegativeAmount(depositedToday, "Deposited today");
        BettingLimits?.EnsureDepositWithinLimits(roundedAmount, roundedDepositedToday);
    }

    public void EnsureCanWithdraw(decimal amount)
    {
        var roundedAmount = ValidatePositiveAmount(amount, "Withdrawal amount");

        // Sub-account isolation (PU-03 / 3a): frozen and bonus balances cannot be withdrawn.
        if (roundedAmount > AvailableBalance)
        {
            throw new DomainException(
                $"Insufficient available deposit balance ({AvailableBalance:F2} PLN). Frozen and bonus funds cannot be withdrawn.");
        }
    }

    public LedgerEntry Deposit(decimal amount, decimal depositedToday, DateTimeOffset occurredAt)
    {
        EnsureCanDeposit(amount, depositedToday);
        var roundedAmount = RoundMoney(amount);

        AvailableBalance = RoundMoney(AvailableBalance + roundedAmount);

        return RecordMutation(
            betSlipId: null,
            TransactionType.Deposit,
            roundedAmount,
            $"Deposit +{roundedAmount:F2} PLN",
            occurredAt);
    }

    public LedgerEntry Withdraw(decimal amount, DateTimeOffset occurredAt)
    {
        EnsureCanWithdraw(amount);
        var roundedAmount = RoundMoney(amount);

        AvailableBalance = RoundMoney(AvailableBalance - roundedAmount);

        return RecordMutation(
            betSlipId: null,
            TransactionType.Withdrawal,
            roundedAmount,
            $"Withdrawal -{roundedAmount:F2} PLN",
            occurredAt);
    }

    public bool TryHoldStake(Guid betSlipId, decimal amount, DateTimeOffset occurredAt, out LedgerEntry? ledgerEntry)
    {
        ValidateBetSlipId(betSlipId);
        var roundedAmount = ValidatePositiveAmount(amount, "Hold stake amount");

        BettingLimits?.EnsureStakeWithinLimits(roundedAmount);

        if (AvailableBalance < roundedAmount)
        {
            ledgerEntry = null;
            return false;
        }

        AvailableBalance = RoundMoney(AvailableBalance - roundedAmount);
        FrozenBalance = RoundMoney(FrozenBalance + roundedAmount);

        ledgerEntry = RecordMutation(
            betSlipId,
            TransactionType.Hold,
            roundedAmount,
            $"Pre-authorization (Hold) for BetSlip {betSlipId}",
            occurredAt);

        return true;
    }

    public LedgerEntry SettleWin(Guid betSlipId, decimal stakeAmount, decimal payoutAmount, DateTimeOffset occurredAt)
    {
        ValidateBetSlipId(betSlipId);
        var roundedStake = ValidatePositiveAmount(stakeAmount, "Stake amount");
        var roundedPayout = ValidatePositiveAmount(payoutAmount, "Payout amount");

        EnsureSufficientFrozenBalance(roundedStake);

        FrozenBalance = RoundMoney(FrozenBalance - roundedStake);
        AvailableBalance = RoundMoney(AvailableBalance + roundedPayout);

        return RecordMutation(
            betSlipId,
            TransactionType.Payout,
            roundedPayout,
            $"Winning BetSlip {betSlipId} payout +{roundedPayout:F2} PLN",
            occurredAt);
    }

    public LedgerEntry SettleLoss(Guid betSlipId, decimal stakeAmount, DateTimeOffset occurredAt)
    {
        ValidateBetSlipId(betSlipId);
        var roundedStake = ValidatePositiveAmount(stakeAmount, "Stake amount");

        EnsureSufficientFrozenBalance(roundedStake);

        FrozenBalance = RoundMoney(FrozenBalance - roundedStake);

        return RecordMutation(
            betSlipId,
            TransactionType.SettleLoss,
            roundedStake,
            $"Lost BetSlip {betSlipId} stake settled (-{roundedStake:F2} PLN from Frozen)",
            occurredAt);
    }

    public LedgerEntry RefundVoid(Guid betSlipId, decimal stakeAmount, DateTimeOffset occurredAt)
    {
        ValidateBetSlipId(betSlipId);
        var roundedStake = ValidatePositiveAmount(stakeAmount, "Stake amount");

        EnsureSufficientFrozenBalance(roundedStake);

        FrozenBalance = RoundMoney(FrozenBalance - roundedStake);
        AvailableBalance = RoundMoney(AvailableBalance + roundedStake);

        return RecordMutation(
            betSlipId,
            TransactionType.RefundVoid,
            roundedStake,
            $"Void BetSlip {betSlipId} stake refunded (+{roundedStake:F2} PLN)",
            occurredAt);
    }

    public LedgerEntry CashOut(Guid betSlipId, decimal stakeAmount, decimal cashOutAmount, DateTimeOffset occurredAt)
    {
        ValidateBetSlipId(betSlipId);
        var roundedStake = ValidatePositiveAmount(stakeAmount, "Stake amount");
        var roundedCashOut = ValidatePositiveAmount(cashOutAmount, "Cash-out amount");

        EnsureSufficientFrozenBalance(roundedStake);

        FrozenBalance = RoundMoney(FrozenBalance - roundedStake);
        AvailableBalance = RoundMoney(AvailableBalance + roundedCashOut);

        return RecordMutation(
            betSlipId,
            TransactionType.Cashout,
            roundedCashOut,
            $"Early Cash-out for BetSlip {betSlipId} (+{roundedCashOut:F2} PLN)",
            occurredAt);
    }

    public void ConfigureLimits(
        decimal? dailyDepositLimit,
        decimal? singleDepositMaxLimit,
        decimal? maxSingleStakeLimit,
        DateTimeOffset updatedAt)
    {
        if (BettingLimits is null)
        {
            BettingLimits = new BettingLimits(
                Guid.NewGuid(),
                Id,
                dailyDepositLimit,
                singleDepositMaxLimit,
                maxSingleStakeLimit,
                updatedAt);
        }
        else
        {
            BettingLimits.Update(
                dailyDepositLimit,
                singleDepositMaxLimit,
                maxSingleStakeLimit,
                updatedAt);
        }

        UpdatedAt = updatedAt;
        Version++;
    }

    private LedgerEntry RecordMutation(
        Guid? betSlipId,
        TransactionType type,
        decimal amount,
        string description,
        DateTimeOffset occurredAt)
    {
        UpdatedAt = occurredAt;
        Version++;

        var entry = new LedgerEntry(
            Guid.NewGuid(),
            Id,
            betSlipId,
            type,
            amount,
            AvailableBalance,
            FrozenBalance,
            BonusBalance,
            description,
            occurredAt);

        _ledgerEntries.Add(entry);
        return entry;
    }

    private void EnsureSufficientFrozenBalance(decimal stakeAmount)
    {
        if (FrozenBalance < stakeAmount)
        {
            throw new DomainException(
                $"Frozen balance ({FrozenBalance:F2} PLN) is lower than required stake ({stakeAmount:F2} PLN).");
        }
    }

    private static void ValidateBetSlipId(Guid betSlipId)
    {
        if (betSlipId == Guid.Empty)
            throw new DomainException("BetSlipId cannot be empty.");
    }

    private static decimal ValidatePositiveAmount(decimal amount, string fieldName)
    {
        var rounded = RoundMoney(amount);
        if (rounded <= 0m)
            throw new DomainException($"{fieldName} must be greater than zero.");

        return rounded;
    }

    private static decimal ValidateNonNegativeAmount(decimal amount, string fieldName)
    {
        if (amount < 0m)
            throw new DomainException($"{fieldName} cannot be negative.");

        return RoundMoney(amount);
    }

    private static decimal RoundMoney(decimal amount) =>
        Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
