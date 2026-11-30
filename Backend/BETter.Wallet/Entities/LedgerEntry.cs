using BETter.Domain.Exceptions;
using BETter.Wallet.Enums;

namespace BETter.Wallet.Entities;

public class LedgerEntry
{
    public Guid Id { get; private set; }
    public Guid WalletId { get; private set; }
    public Guid? BetSlipId { get; private set; }
    public TransactionType Type { get; private set; }
    public decimal Amount { get; private set; }
    public decimal AvailableBalanceAfter { get; private set; }
    public decimal FrozenBalanceAfter { get; private set; }
    public decimal BonusBalanceAfter { get; private set; }
    public string Description { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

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
        var roundedAmount = Math.Round(amount, 2, MidpointRounding.AwayFromZero);

        if (id == Guid.Empty)
            throw new DomainException("LedgerEntry Id cannot be empty.");
        if (walletId == Guid.Empty)
            throw new DomainException("WalletId cannot be empty.");
        if (betSlipId is { } slipId && slipId == Guid.Empty)
            throw new DomainException("BetSlipId cannot be empty when specified.");
        if (!Enum.IsDefined(type))
            throw new DomainException($"Invalid transaction type: {type}.");
        if (roundedAmount <= 0m)
            throw new DomainException("Ledger entry amount must be greater than zero.");
        if (availableBalanceAfter < 0m || frozenBalanceAfter < 0m || bonusBalanceAfter < 0m)
            throw new DomainException("Post-operation wallet balances cannot be negative.");
        if (string.IsNullOrWhiteSpace(description))
            throw new DomainException("Ledger entry description cannot be empty.");

        Id = id;
        WalletId = walletId;
        BetSlipId = betSlipId;
        Type = type;
        Amount = roundedAmount;
        AvailableBalanceAfter = Math.Round(availableBalanceAfter, 2, MidpointRounding.AwayFromZero);
        FrozenBalanceAfter = Math.Round(frozenBalanceAfter, 2, MidpointRounding.AwayFromZero);
        BonusBalanceAfter = Math.Round(bonusBalanceAfter, 2, MidpointRounding.AwayFromZero);
        Description = description.Trim();
        CreatedAt = createdAt;
    }
}
