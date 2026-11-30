namespace BETter.Wallet.Ports;

public interface IWalletRepository
{
    Task<Entities.Wallet?> GetByIdAsync(Guid walletId, CancellationToken cancellationToken = default);
    Task<Entities.Wallet?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<decimal> GetDailyDepositTotalAsync(Guid walletId, DateTimeOffset utcDayStart, CancellationToken cancellationToken = default);
    Task AddAsync(Entities.Wallet wallet, CancellationToken cancellationToken = default);
    Task UpdateAsync(Entities.Wallet wallet, CancellationToken cancellationToken = default);
}
