using BETter.Domain.Entities;
using BETter.Domain.Enums;
using BETter.Domain.Ports;
using BETter.Infrastructure.Live;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BETter.Infrastructure.External.Espn;

public sealed record OfferSyncReport(
    IReadOnlyList<EventUpdatedNotification> UpdatedEvents,
    IReadOnlyList<OddsUpdatedNotification> OddsUpdates,
    IReadOnlyList<MarketSuspensionChangedNotification> SuspensionChanges,
    IReadOnlyList<Guid> TerminalEventIdsToSettle)
{
    public static OfferSyncReport Empty { get; } = new([], [], [], []);
}

public interface IOfferSynchronizer
{
    Task EnsureOfferReadyAsync(bool forceRefresh = false, CancellationToken cancellationToken = default);
    Task<OfferSyncReport> SynchronizeAsync(bool forceRefresh = true, CancellationToken cancellationToken = default);
}

public class EspnOfferSynchronizer : IOfferSynchronizer
{
    private static readonly SemaphoreSlim SyncLock = new(1, 1);
    private static DateTimeOffset _lastSyncUtc = DateTimeOffset.MinValue;

    private readonly IEspnApiClient _espnApiClient;
    private readonly ISportEventRepository _sportEventRepository;
    private readonly EspnOptions _options;
    private readonly ILogger<EspnOfferSynchronizer> _logger;

    public EspnOfferSynchronizer(
        IEspnApiClient espnApiClient,
        ISportEventRepository sportEventRepository,
        IOptions<EspnOptions> options,
        ILogger<EspnOfferSynchronizer> logger)
    {
        _espnApiClient = espnApiClient;
        _sportEventRepository = sportEventRepository;
        _options = options.Value;
        _logger = logger;
    }

    public async Task EnsureOfferReadyAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        await SynchronizeAsync(forceRefresh, cancellationToken);
    }

    public async Task<OfferSyncReport> SynchronizeAsync(
        bool forceRefresh = true,
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        if (!forceRefresh && (now - _lastSyncUtc).TotalSeconds < _options.SyncIntervalSeconds)
        {
            return OfferSyncReport.Empty;
        }

        await SyncLock.WaitAsync(cancellationToken);
        try
        {
            now = DateTimeOffset.UtcNow;
            if (!forceRefresh && (now - _lastSyncUtc).TotalSeconds < _options.SyncIntervalSeconds)
            {
                return OfferSyncReport.Empty;
            }

            var updatedEvents = new List<EventUpdatedNotification>();
            var oddsUpdates = new List<OddsUpdatedNotification>();
            var suspensionChanges = new List<MarketSuspensionChangedNotification>();
            var terminalEventIds = new HashSet<Guid>();
            bool anyNetworkFailure = false;

            var fetchTasks = _options.Leagues.Select(async league =>
            {
                try
                {
                    var snapshots = await _espnApiClient.FetchLeagueScoreboardAsync(
                        league.Slug,
                        league.DisplayName,
                        cancellationToken);

                    return (League: league, Snapshots: snapshots.Take(12).ToList(), NetworkFailed: false);
                }
                catch (HttpRequestException ex) when (ex.StatusCode is System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.NotFound)
                {
                    _logger.LogInformation(
                        "ESPN league {LeagueSlug} returned {StatusCode} (skipping league).",
                        league.Slug,
                        ex.StatusCode);
                    return (League: league, Snapshots: new List<ExternalMatchSnapshot>(), NetworkFailed: false);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                {
                    _logger.LogWarning(
                        "ESPN API unreachable for league {LeagueSlug} ({Reason}). Applying safety suspension for Live events (PU-13 / 1a).",
                        league.Slug,
                        ex.Message);
                    return (League: league, Snapshots: new List<ExternalMatchSnapshot>(), NetworkFailed: true);
                }
            });

            var leagueResults = await Task.WhenAll(fetchTasks);

            foreach (var result in leagueResults)
            {
                if (result.NetworkFailed)
                {
                    anyNetworkFailure = true;
                }

                foreach (var snapshot in result.Snapshots)
                {
                    await UpsertEventSnapshotAsync(
                        snapshot,
                        updatedEvents,
                        oddsUpdates,
                        suspensionChanges,
                        terminalEventIds,
                        cancellationToken);
                }
            }

            if (anyNetworkFailure)
            {
                await SuspendLiveEventsForSafetyAsync(suspensionChanges, cancellationToken);
            }

            var activeEvents = await _sportEventRepository.GetActiveEventsAsync(cancellationToken);
            if (activeEvents.Count == 0)
            {
                _logger.LogInformation("No active events in database after ESPN sync. Seeding fallback offer.");
                await SeedFallbackEventsAsync(
                    updatedEvents,
                    oddsUpdates,
                    suspensionChanges,
                    terminalEventIds,
                    cancellationToken);
            }

            _lastSyncUtc = DateTimeOffset.UtcNow;

            return new OfferSyncReport(
                updatedEvents,
                oddsUpdates,
                suspensionChanges,
                terminalEventIds.ToList());
        }
        finally
        {
            SyncLock.Release();
        }
    }

    private async Task UpsertEventSnapshotAsync(
        ExternalMatchSnapshot snapshot,
        List<EventUpdatedNotification> updatedEvents,
        List<OddsUpdatedNotification> oddsUpdates,
        List<MarketSuspensionChangedNotification> suspensionChanges,
        HashSet<Guid> terminalEventIds,
        CancellationToken cancellationToken)
    {
        var existing = await _sportEventRepository.GetByExternalIdAsync(snapshot.ExternalId, cancellationToken);

        if (existing is null)
        {
            var eventId = Guid.NewGuid();
            var sportEvent = new SportEvent(
                eventId,
                snapshot.ExternalId,
                snapshot.Sport,
                snapshot.League,
                snapshot.HomeTeam,
                snapshot.AwayTeam,
                snapshot.StartTime,
                snapshot.Status);

            if (snapshot.HomeScore.HasValue && snapshot.AwayScore.HasValue)
            {
                sportEvent.UpdateScore(snapshot.HomeScore.Value, snapshot.AwayScore.Value);
            }

            var marketId = Guid.NewGuid();
            var market = new Market(marketId, eventId, "1X2", snapshot.IsSuspended);
            market.AddSelection(new Selection(Guid.NewGuid(), marketId, eventId, "1", snapshot.HomeOdds));
            market.AddSelection(new Selection(Guid.NewGuid(), marketId, eventId, "X", snapshot.DrawOdds));
            market.AddSelection(new Selection(Guid.NewGuid(), marketId, eventId, "2", snapshot.AwayOdds));

            sportEvent.AddMarket(market);
            await _sportEventRepository.SaveAsync(sportEvent, cancellationToken);
            return;
        }

        var previousStatus = existing.Status;
        var previousHomeScore = existing.HomeScore;
        var previousAwayScore = existing.AwayScore;

        var primaryMarket = existing.Markets.FirstOrDefault(m => m.Name.StartsWith("1X2", StringComparison.OrdinalIgnoreCase));
        var wasSuspended = primaryMarket?.IsSuspended ?? false;

        if (snapshot.HomeScore.HasValue && snapshot.AwayScore.HasValue)
        {
            existing.UpdateScore(snapshot.HomeScore.Value, snapshot.AwayScore.Value);
        }

        existing.ChangeStatus(snapshot.Status);

        var now = DateTimeOffset.UtcNow;

        if (primaryMarket is not null && existing.Status is EventStatus.Prematch or EventStatus.Live)
        {
            if (snapshot.IsSuspended)
            {
                primaryMarket.Suspend();
            }
            else
            {
                primaryMarket.Resume();
            }

            UpdateSelectionAndTrackDiff(existing.Id, primaryMarket, "1", snapshot.HomeOdds, oddsUpdates, now);
            UpdateSelectionAndTrackDiff(existing.Id, primaryMarket, "X", snapshot.DrawOdds, oddsUpdates, now);
            UpdateSelectionAndTrackDiff(existing.Id, primaryMarket, "2", snapshot.AwayOdds, oddsUpdates, now);
        }

        await _sportEventRepository.SaveAsync(existing, cancellationToken);

        if (previousStatus != existing.Status ||
            previousHomeScore != existing.HomeScore ||
            previousAwayScore != existing.AwayScore)
        {
            updatedEvents.Add(EventDisplayFormatter.ToEventUpdatedNotification(existing));
        }

        if (primaryMarket is not null && wasSuspended != primaryMarket.IsSuspended)
        {
            suspensionChanges.Add(new MarketSuspensionChangedNotification(
                SportEventId: existing.Id,
                EventId: existing.Id,
                MarketId: primaryMarket.Id,
                MarketName: primaryMarket.Name,
                IsSuspended: primaryMarket.IsSuspended,
                UpdatedAtUtc: now));
        }

        if (previousStatus is EventStatus.Prematch or EventStatus.Live &&
            existing.Status is EventStatus.Final or EventStatus.Postponed or EventStatus.Canceled)
        {
            terminalEventIds.Add(existing.Id);
        }
    }

    private static void UpdateSelectionAndTrackDiff(
        Guid sportEventId,
        Market market,
        string selectionName,
        decimal newOdds,
        List<OddsUpdatedNotification> oddsUpdates,
        DateTimeOffset updatedAtUtc)
    {
        var selection = market.Selections.FirstOrDefault(s =>
            string.Equals(s.Name, selectionName, StringComparison.OrdinalIgnoreCase));

        if (selection is null || selection.Status != SelectionStatus.Pending)
        {
            return;
        }

        var oldRounded = Math.Round(selection.Odds, 2, MidpointRounding.AwayFromZero);
        var newRounded = Math.Round(newOdds, 2, MidpointRounding.AwayFromZero);

        if (oldRounded == newRounded)
        {
            return;
        }

        selection.UpdateOdds(newRounded);
        oddsUpdates.Add(new OddsUpdatedNotification(
            SportEventId: sportEventId,
            EventId: sportEventId,
            MarketId: market.Id,
            SelectionId: selection.Id,
            SelectionName: selection.Name,
            OldOdds: oldRounded,
            NewOdds: newRounded,
            Odds: newRounded,
            UpdatedAtUtc: updatedAtUtc));
    }

    private async Task SuspendLiveEventsForSafetyAsync(
        List<MarketSuspensionChangedNotification> suspensionChanges,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var liveEvents = await _sportEventRepository.GetByStatusAsync(EventStatus.Live, cancellationToken);

        foreach (var liveEvent in liveEvents)
        {
            var unsuspendedMarkets = liveEvent.Markets.Where(m => !m.IsSuspended).ToList();
            if (unsuspendedMarkets.Count == 0)
            {
                continue;
            }

            liveEvent.SuspendAllMarkets();
            await _sportEventRepository.SaveAsync(liveEvent, cancellationToken);

            foreach (var market in unsuspendedMarkets)
            {
                suspensionChanges.Add(new MarketSuspensionChangedNotification(
                    SportEventId: liveEvent.Id,
                    EventId: liveEvent.Id,
                    MarketId: market.Id,
                    MarketName: market.Name,
                    IsSuspended: true,
                    UpdatedAtUtc: now));
            }
        }
    }

    private async Task SeedFallbackEventsAsync(
        List<EventUpdatedNotification> updatedEvents,
        List<OddsUpdatedNotification> oddsUpdates,
        List<MarketSuspensionChangedNotification> suspensionChanges,
        HashSet<Guid> terminalEventIds,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var seeds = new[]
        {
            new ExternalMatchSnapshot(
                "seed:ita.1:inter-milan",
                "Soccer",
                "Serie A",
                "Inter Mediolan",
                "AC Milan",
                now.AddHours(3),
                EventStatus.Prematch,
                null,
                null,
                2.05m,
                3.45m,
                3.60m,
                IsSuspended: false),
            new ExternalMatchSnapshot(
                "seed:ita.1:juventus-napoli",
                "Soccer",
                "Serie A",
                "Juventus",
                "SSC Napoli",
                now.AddHours(5),
                EventStatus.Prematch,
                null,
                null,
                2.25m,
                3.25m,
                3.30m,
                IsSuspended: false),
            new ExternalMatchSnapshot(
                "seed:pol.1:gornik-legia",
                "Soccer",
                "PKO BP Ekstraklasa",
                "Górnik Zabrze",
                "Legia Warszawa",
                now.AddHours(2),
                EventStatus.Prematch,
                null,
                null,
                2.65m,
                3.30m,
                2.55m,
                IsSuspended: false),
            new ExternalMatchSnapshot(
                "seed:eng.1:mancity-villa",
                "Soccer",
                "Premier League",
                "Manchester City",
                "Aston Villa",
                now.AddMinutes(-35),
                EventStatus.Live,
                1,
                1,
                1.65m,
                3.90m,
                5.10m,
                IsSuspended: false),
            new ExternalMatchSnapshot(
                "seed:ucl:real-bayern",
                "Soccer",
                "UEFA Champions League",
                "Real Madryt",
                "Bayern Monachium",
                now.AddDays(1),
                EventStatus.Prematch,
                null,
                null,
                2.10m,
                3.65m,
                3.25m,
                IsSuspended: false)
        };

        foreach (var seed in seeds)
        {
            await UpsertEventSnapshotAsync(
                seed,
                updatedEvents,
                oddsUpdates,
                suspensionChanges,
                terminalEventIds,
                cancellationToken);
        }
    }
}
