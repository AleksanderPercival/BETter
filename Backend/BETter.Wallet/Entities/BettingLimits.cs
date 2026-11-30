using BETter.Domain.Exceptions;

namespace BETter.Wallet.Entities;

public class BettingLimits
{
    public Guid Id { get; private set; }
    public Guid WalletId { get; private set; }
    public decimal? DailyDepositLimit { get; private set; }
    public decimal? SingleDepositMaxLimit { get; private set; }
    public decimal? MaxSingleStakeLimit { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    private BettingLimits() { }

    public BettingLimits(
        Guid id,
        Guid walletId,
        decimal? dailyDepositLimit,
        decimal? singleDepositMaxLimit,
        decimal? maxSingleStakeLimit,
        DateTimeOffset updatedAt)
    {
        if (id == Guid.Empty)
            throw new DomainException("BettingLimits Id cannot be empty.");
        if (walletId == Guid.Empty)
            throw new DomainException("WalletId cannot be empty.");

        Id = id;
        WalletId = walletId;
        Update(dailyDepositLimit, singleDepositMaxLimit, maxSingleStakeLimit, updatedAt);
    }

    public void Update(
        decimal? dailyDepositLimit,
        decimal? singleDepositMaxLimit,
        decimal? maxSingleStakeLimit,
        DateTimeOffset updatedAt)
    {
        var normalizedDaily = NormalizeOptionalLimit(dailyDepositLimit, nameof(dailyDepositLimit));
        var normalizedSingle = NormalizeOptionalLimit(singleDepositMaxLimit, nameof(singleDepositMaxLimit));
        var normalizedStake = NormalizeOptionalLimit(maxSingleStakeLimit, nameof(maxSingleStakeLimit));

        if (normalizedSingle.HasValue && normalizedDaily.HasValue && normalizedSingle.Value > normalizedDaily.Value)
            throw new DomainException("Single deposit limit cannot exceed daily deposit limit.");

        DailyDepositLimit = normalizedDaily;
        SingleDepositMaxLimit = normalizedSingle;
        MaxSingleStakeLimit = normalizedStake;
        UpdatedAt = updatedAt;
    }

    public void EnsureDepositWithinLimits(decimal depositAmount, decimal depositedToday)
    {
        if (depositAmount <= 0m)
            throw new DomainException("Deposit amount must be greater than zero.");
        if (depositedToday < 0m)
            throw new DomainException("Deposited today total cannot be negative.");

        if (SingleDepositMaxLimit is decimal maxSingle && depositAmount > maxSingle)
        {
            throw new DomainException(
                $"Deposit amount ({depositAmount:F2} PLN) exceeds responsible gaming single deposit limit ({maxSingle:F2} PLN).");
        }

        if (DailyDepositLimit is decimal maxDaily && depositedToday + depositAmount > maxDaily)
        {
            throw new DomainException(
                $"Deposit violates daily responsible gaming limit ({maxDaily:F2} PLN).");
        }
    }

    public void EnsureStakeWithinLimits(decimal stakeAmount)
    {
        if (stakeAmount <= 0m)
            throw new DomainException("Stake amount must be greater than zero.");

        if (MaxSingleStakeLimit is decimal maxStake && stakeAmount > maxStake)
        {
            throw new DomainException(
                $"Stake ({stakeAmount:F2} PLN) exceeds responsible gaming max single stake ({maxStake:F2} PLN).");
        }
    }

    private static decimal? NormalizeOptionalLimit(decimal? limit, string fieldName)
    {
        if (!limit.HasValue)
            return null;

        if (limit.Value <= 0m)
            throw new DomainException($"{fieldName} must be greater than zero when specified.");

        return Math.Round(limit.Value, 2, MidpointRounding.AwayFromZero);
    }
}
