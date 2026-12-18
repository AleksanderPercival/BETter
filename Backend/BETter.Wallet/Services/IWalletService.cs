using BETter.Domain.Ports;
using BETter.Wallet.Entities;

namespace BETter.Wallet.Services;

public interface IWalletService : IWalletPort
{
    Task<Entities.Wallet> GetWalletAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<LedgerEntry>> GetLedgerHistoryAsync(Guid userId, int limit = 50, CancellationToken cancellationToken = default);
    Task<LedgerEntry> DepositAsync(Guid userId, decimal amount, CancellationToken cancellationToken = default);
    Task<LedgerEntry> WithdrawAsync(Guid userId, decimal amount, CancellationToken cancellationToken = default);
    Task UpdateBettingLimitsAsync(
        Guid userId,
        decimal? dailyDepositLimit,
        decimal? singleDepositMaxLimit,
        decimal? maxSingleStakeLimit,
        CancellationToken cancellationToken = default);
}
