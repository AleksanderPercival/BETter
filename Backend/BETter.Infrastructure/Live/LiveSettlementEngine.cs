using BETter.Domain.Enums;
using BETter.Domain.Exceptions;
using BETter.Domain.Ports;
using BETter.Domain.Services;
using BETter.Infrastructure.Persistence;

namespace BETter.Infrastructure.Live;

public sealed record SettlementExecutionResult(
    Guid SportEventId,
    EventStatus EventStatus,
    int SettledSelectionsCount,
    int ProcessedSlipsCount,
    int WonSlipsCount,
    int LostSlipsCount,
    int VoidSlipsCount,
    int RemainingOpenSlipsCount,
    IReadOnlyList<SlipSettledNotification> SettledSlips);

public interface ILiveSettlementCoordinator
{
    Task<SettlementExecutionResult> SettleSportEventAsync(
        Guid sportEventId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Koordynator rozliczania zakładów (PU-12 / WF-07) w atomowej transakcji ACID (WNF-02).
/// Deleguje logikę biznesową do domenowego <see cref="ISettlementEngine"/> (BETter.Domain)
/// i przygotowuje powiadomienia <see cref="SlipSettledNotification"/> dla SignalR.
/// </summary>
public class LiveSettlementEngine : ILiveSettlementCoordinator
{
    private readonly BetterDbContext _dbContext;
    private readonly ISettlementEngine _domainSettlementEngine;
    private readonly IBetSlipRepository _betSlipRepository;

    public LiveSettlementEngine(
        BetterDbContext dbContext,
        ISettlementEngine domainSettlementEngine,
        IBetSlipRepository betSlipRepository)
    {
        _dbContext = dbContext;
        _domainSettlementEngine = domainSettlementEngine;
        _betSlipRepository = betSlipRepository;
    }

    public async Task<SettlementExecutionResult> SettleSportEventAsync(
        Guid sportEventId,
        CancellationToken cancellationToken = default)
    {
        if (sportEventId == Guid.Empty)
        {
            throw new DomainException("SportEventId cannot be empty.");
        }

        return await _dbContext.ExecuteInTransactionAsync(async ct =>
        {
            var openSlipIds = (await _betSlipRepository.GetOpenSlipsBySportEventIdAsync(sportEventId, ct))
                .Where(s => s.Status == SlipStatus.Open)
                .Select(s => s.Id)
                .ToList();

            var summary = await _domainSettlementEngine.SettleSportEventAsync(sportEventId, ct);

            var settledNotifications = new List<SlipSettledNotification>();
            foreach (var slipId in openSlipIds)
            {
                var slip = await _betSlipRepository.GetByIdAsync(slipId, ct);
                if (slip is null || slip.Status == SlipStatus.Open)
                {
                    continue;
                }

                settledNotifications.Add(new SlipSettledNotification(
                    SlipId: slip.Id,
                    Id: slip.Id,
                    UserId: slip.UserId,
                    Status: slip.Status.ToString(),
                    GrossStake: slip.GrossStake,
                    SettledPayout: slip.SettledPayout,
                    Payout: slip.SettledPayout,
                    SettledAtUtc: slip.SettledAt ?? DateTimeOffset.UtcNow));
            }

            return new SettlementExecutionResult(
                summary.SportEventId,
                summary.EventStatus,
                summary.SettledSelectionsCount,
                summary.ProcessedSlipsCount,
                summary.WonSlipsCount,
                summary.LostSlipsCount,
                summary.VoidSlipsCount,
                summary.RemainingOpenSlipsCount,
                settledNotifications);
        }, cancellationToken);
    }
}
