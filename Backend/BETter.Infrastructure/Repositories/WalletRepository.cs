using BETter.Infrastructure.Persistence;
using BETter.Wallet.Entities;
using BETter.Wallet.Enums;
using BETter.Wallet.Ports;
using Microsoft.EntityFrameworkCore;

namespace BETter.Infrastructure.Repositories;

/// <summary>
/// Adapter repozytorium portfela dla PostgreSQL (EF Core) implementujący port IWalletRepository z BETter.Wallet.
/// Cała logika domenowa i finansowa żyje w warstwie Inside (BETter.Wallet).
/// </summary>
public class WalletRepository : IWalletRepository
{
    private readonly BetterDbContext _dbContext;

    public WalletRepository(BetterDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<Wallet.Entities.Wallet?> GetByIdAsync(
        Guid walletId,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.Wallets
            .Include(w => w.BettingLimits)
            .FirstOrDefaultAsync(w => w.Id == walletId, cancellationToken);
    }

    public async Task<Wallet.Entities.Wallet?> GetByUserIdAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.Wallets
            .Include(w => w.BettingLimits)
            .FirstOrDefaultAsync(w => w.UserId == userId, cancellationToken);
    }

    public async Task<decimal> GetDailyDepositTotalAsync(
        Guid walletId,
        DateTimeOffset utcDayStart,
        CancellationToken cancellationToken = default)
    {
        var depositedTodayEntries = await _dbContext.LedgerEntries
            .AsNoTracking()
            .Where(le => le.WalletId == walletId
                      && le.Type == TransactionType.Deposit
                      && le.CreatedAt >= utcDayStart)
            .Select(le => le.Amount)
            .ToListAsync(cancellationToken);

        return depositedTodayEntries.Sum();
    }

    public async Task<IReadOnlyList<LedgerEntry>> GetLedgerEntriesAsync(
        Guid walletId,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var effectiveLimit = Math.Clamp(limit, 1, 500);

        return await _dbContext.LedgerEntries
            .AsNoTracking()
            .Where(le => le.WalletId == walletId)
            .OrderByDescending(le => le.CreatedAt)
            .Take(effectiveLimit)
            .ToListAsync(cancellationToken);
    }

    public async Task AddAsync(
        Wallet.Entities.Wallet wallet,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wallet);

        await _dbContext.Wallets.AddAsync(wallet, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(
        Wallet.Entities.Wallet wallet,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wallet);

        if (_dbContext.Entry(wallet).State == EntityState.Detached)
        {
            _dbContext.Wallets.Attach(wallet);
            _dbContext.Entry(wallet).State = EntityState.Modified;
        }

        if (wallet.BettingLimits is not null)
        {
            var limitsExists = await _dbContext.BettingLimits
                .AsNoTracking()
                .AnyAsync(l => l.Id == wallet.BettingLimits.Id, cancellationToken);

            var limitsEntry = _dbContext.Entry(wallet.BettingLimits);
            if (!limitsExists)
            {
                limitsEntry.State = EntityState.Added;
            }
            else if (limitsEntry.State == EntityState.Detached)
            {
                _dbContext.BettingLimits.Attach(wallet.BettingLimits);
                limitsEntry.State = EntityState.Modified;
            }
        }

        if (wallet.LedgerEntries.Count > 0)
        {
            var entryIds = wallet.LedgerEntries.Select(le => le.Id).ToList();
            var existingEntryIds = await _dbContext.LedgerEntries
                .AsNoTracking()
                .Where(le => entryIds.Contains(le.Id))
                .Select(le => le.Id)
                .ToHashSetAsync(cancellationToken);

            foreach (var ledgerEntry in wallet.LedgerEntries)
            {
                if (!existingEntryIds.Contains(ledgerEntry.Id))
                {
                    _dbContext.Entry(ledgerEntry).State = EntityState.Added;
                }
            }
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
    }
}
