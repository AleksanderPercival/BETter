using BETter.Domain.Entities;

namespace BETter.Domain.Services;

public interface ISettlementEngine
{
    Task<EventSettlementSummary> SettleSportEventAsync(
        Guid sportEventId,
        CancellationToken cancellationToken = default);

    Task<EventSettlementSummary> SettleSportEventAsync(
        SportEvent sportEvent,
        CancellationToken cancellationToken = default);
}
