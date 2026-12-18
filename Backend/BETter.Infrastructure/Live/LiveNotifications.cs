using BETter.Domain.Entities;
using BETter.Domain.Enums;

namespace BETter.Infrastructure.Live;

public sealed record OddsUpdatedNotification(
    Guid SportEventId,
    Guid EventId,
    Guid MarketId,
    Guid SelectionId,
    string SelectionName,
    decimal OldOdds,
    decimal NewOdds,
    decimal Odds,
    DateTimeOffset UpdatedAtUtc);

public sealed record MarketSuspensionChangedNotification(
    Guid SportEventId,
    Guid EventId,
    Guid MarketId,
    string MarketName,
    bool IsSuspended,
    DateTimeOffset UpdatedAtUtc);

public sealed record EventUpdatedNotification(
    Guid SportEventId,
    Guid Id,
    string Status,
    bool IsLive,
    int? HomeScore,
    int? AwayScore,
    string StartTime,
    DateTimeOffset UpdatedAtUtc);

public sealed record SlipSettledNotification(
    Guid SlipId,
    Guid Id,
    Guid UserId,
    string Status,
    decimal GrossStake,
    decimal? SettledPayout,
    decimal? Payout,
    DateTimeOffset SettledAtUtc);

public interface ILiveBettingBroadcaster
{
    Task BroadcastOddsUpdatedAsync(OddsUpdatedNotification payload, CancellationToken cancellationToken = default);
    Task BroadcastMarketSuspensionChangedAsync(MarketSuspensionChangedNotification payload, CancellationToken cancellationToken = default);
    Task BroadcastEventUpdatedAsync(EventUpdatedNotification payload, CancellationToken cancellationToken = default);
    Task BroadcastSlipSettledAsync(SlipSettledNotification payload, CancellationToken cancellationToken = default);
}

public sealed class NullLiveBettingBroadcaster : ILiveBettingBroadcaster
{
    public Task BroadcastOddsUpdatedAsync(OddsUpdatedNotification payload, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task BroadcastMarketSuspensionChangedAsync(MarketSuspensionChangedNotification payload, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task BroadcastEventUpdatedAsync(EventUpdatedNotification payload, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task BroadcastSlipSettledAsync(SlipSettledNotification payload, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}

public static class EventDisplayFormatter
{
    public static string FormatStartTime(SportEvent sportEvent)
    {
        if (sportEvent.Status == EventStatus.Live)
        {
            return sportEvent.HomeScore.HasValue && sportEvent.AwayScore.HasValue
                ? $"LIVE • {sportEvent.HomeScore}:{sportEvent.AwayScore}"
                : "LIVE";
        }

        if (sportEvent.Status is EventStatus.Final or EventStatus.Postponed or EventStatus.Canceled)
        {
            var statusLabel = sportEvent.Status.ToString().ToUpperInvariant();
            return sportEvent.HomeScore.HasValue && sportEvent.AwayScore.HasValue
                ? $"{statusLabel} ({sportEvent.HomeScore}:{sportEvent.AwayScore})"
                : statusLabel;
        }

        var localStart = sportEvent.StartTime.ToLocalTime();
        var today = DateTimeOffset.Now.Date;

        if (localStart.Date == today)
        {
            return $"Dziś, {localStart:HH:mm}";
        }

        if (localStart.Date == today.AddDays(1))
        {
            return $"Jutro, {localStart:HH:mm}";
        }

        return $"{localStart:dd.MM, HH:mm}";
    }

    public static EventUpdatedNotification ToEventUpdatedNotification(SportEvent sportEvent) =>
        new(
            SportEventId: sportEvent.Id,
            Id: sportEvent.Id,
            Status: sportEvent.Status.ToString(),
            IsLive: sportEvent.Status == EventStatus.Live,
            HomeScore: sportEvent.HomeScore,
            AwayScore: sportEvent.AwayScore,
            StartTime: FormatStartTime(sportEvent),
            UpdatedAtUtc: DateTimeOffset.UtcNow);
}
