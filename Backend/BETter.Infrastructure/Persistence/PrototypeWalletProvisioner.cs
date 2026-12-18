using BETter.Wallet.Entities;
using BETter.Wallet.Ports;
using Microsoft.EntityFrameworkCore;

namespace BETter.Infrastructure.Persistence;

public interface IPrototypeWalletProvisioner
{
    Task<Wallet.Entities.Wallet> EnsureWalletExistsAsync(Guid userId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Tymczasowy provisioner konta demo na potrzeby Prototypu #1 (przed wdrożeniem rejestracji JWT w PU-01/PU-02).
/// Korzysta wyłącznie z encji domenowych BETter.Wallet.
/// </summary>
public class PrototypeWalletProvisioner : IPrototypeWalletProvisioner
{
    public static readonly Guid DemoUserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public const decimal DefaultInitialAvailableBalance = 1000.00m;
    public const decimal DefaultInitialBonusBalance = 50.00m;

    private readonly BetterDbContext _dbContext;
    private readonly IWalletRepository _walletRepository;

    public PrototypeWalletProvisioner(
        BetterDbContext dbContext,
        IWalletRepository walletRepository)
    {
        _dbContext = dbContext;
        _walletRepository = walletRepository;
    }

    public async Task<Wallet.Entities.Wallet> EnsureWalletExistsAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var effectiveUserId = userId == Guid.Empty ? DemoUserId : userId;

        var existingWallet = await _walletRepository.GetByUserIdAsync(effectiveUserId, cancellationToken);
        if (existingWallet is not null)
        {
            return existingWallet;
        }

        var now = DateTimeOffset.UtcNow;
        var userExists = await _dbContext.Users.AnyAsync(u => u.Id == effectiveUserId, cancellationToken);
        if (!userExists)
        {
            var isDemo = effectiveUserId == DemoUserId;
            var user = new User(
                effectiveUserId,
                username: isDemo ? "demo.player" : $"player-{effectiveUserId.ToString()[..8]}",
                email: isDemo ? "demo@better.local" : $"{effectiveUserId:N}@better.local",
                passwordHash: "PROTOTYPE_HASH_18_PLUS",
                isAdultConfirmed: true,
                createdAt: now);

            await _dbContext.Users.AddAsync(user, cancellationToken);
        }

        var walletId = Guid.NewGuid();
        var defaultLimits = new BettingLimits(
            id: Guid.NewGuid(),
            walletId: walletId,
            dailyDepositLimit: 50_000.00m,
            singleDepositMaxLimit: 10_000.00m,
            maxSingleStakeLimit: 10_000.00m,
            updatedAt: now);

        var wallet = new Wallet.Entities.Wallet(
            id: walletId,
            userId: effectiveUserId,
            createdAt: now,
            initialAvailableBalance: effectiveUserId == DemoUserId ? DefaultInitialAvailableBalance : 0.00m,
            initialBonusBalance: effectiveUserId == DemoUserId ? DefaultInitialBonusBalance : 0.00m,
            bettingLimits: defaultLimits);

        await _walletRepository.AddAsync(wallet, cancellationToken);
        return wallet;
    }
}
