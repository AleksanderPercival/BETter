using BETter.Domain.Exceptions;
using BETter.Wallet.Enums;

namespace BETter.Wallet.Entities;

public class LedgerEntry
{
    public Guid Id { get; }
    public Guid WalletId { get; }
    public Guid? BetSlipId { get; }
    public TransactionType Type { get; }
    public decimal Amount { get; }
    public decimal AvailableBalanceAfter { get; }
    public decimal FrozenBalanceAfter { get; }
    public decimal BonusBalanceAfter { get; }
    public string Description { get; }
    public DateTimeOffset CreatedAt { get; }

    private LedgerEntry()
    {
        Description = string.Empty;
    }

    public LedgerEntry(
        Guid id,
        Guid walletId,
        Guid? betSlipId,
        TransactionType type,
        decimal amount,
        decimal availableBalanceAfter,
        decimal frozenBalanceAfter,
        decimal bonusBalanceAfter,
        string description,
        DateTimeOffset createdAt)
    {
        if (id == Guid.Empty)
            throw new DomainException("LedgerEntry Id cannot be empty.");
        if (walletId == Guid.Empty)
            throw new DomainException("WalletId cannot be empty.");
        if (betSlipId is { } slipId && slipId == Guid.Empty)
            throw new DomainException("BetSlipId cannot be empty when specified.");
        if (!Enum.IsDefined(type))
            throw new DomainException($"Invalid transaction type: {type}.");
        if (amount <= 0m)
            throw new DomainException("Ledger entry amount must be greater than zero.");
        if (availableBalanceAfter < 0m || frozenBalanceAfter < 0m || bonusBalanceAfter < 0m)
            throw new DomainException("Post-operation wallet balances cannot be negative.");
        if (string.IsNullOrWhiteSpace(description))
            throw new DomainException("Ledger entry description cannot be empty.");

        Id = id;
        WalletId = walletId;
        BetSlipId = betSlipId;
        Type = type;
        Amount = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
        AvailableBalanceAfter = Math.Round(availableBalanceAfter, 2, MidpointRounding.AwayFromZero);
        FrozenBalanceAfter = Math.Round(frozenBalanceAfter, 2, MidpointRounding.AwayFromZero);
        BonusBalanceAfter = Math.Round(bonusBalanceAfter, 2, MidpointRounding.AwayFromZero);
        Description = description.Trim();
        CreatedAt = createdAt;
    }
}
