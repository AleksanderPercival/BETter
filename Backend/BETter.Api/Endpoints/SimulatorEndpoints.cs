using BETter.Api.Contracts;
using BETter.Domain.Entities;
using BETter.Domain.Enums;
using BETter.Domain.Exceptions;
using BETter.Domain.Ports;
using BETter.Infrastructure.Live;

namespace BETter.Api.Endpoints;

/// <summary>
/// Endpointy Symulatora Live na obronę i prezentację zdalną:
/// POST /api/simulator/events/{id}/goal
/// POST /api/simulator/events/{id}/suspend
/// POST /api/simulator/events/{id}/finish
/// (+ kompatybilne aliasy /api/demo/events/{id}/... dla modalu symulatora w UI).
/// </summary>
public static class SimulatorEndpoints
{
    public static IEndpointRouteBuilder MapSimulatorEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/simulator/events/{id:guid}/goal", SimulateGoalAsync);
        app.MapPost("/api/simulator/events/{id:guid}/suspend", SimulateSuspendAsync);
        app.MapPost("/api/simulator/events/{id:guid}/finish", SimulateFinishAsync);

        // Aliasy zgodne z modalem symulatora w aplikacji Frontend SPA
        app.MapPost("/api/demo/events/{id:guid}/goal", SimulateGoalAsync);
        app.MapPost("/api/demo/events/{id:guid}/toggle-suspension", SimulateSuspendAsync);
        app.MapPost("/api/demo/events/{id:guid}/finish", (
            Guid id,
            HttpRequest httpRequest,
            ISportEventRepository sportEventRepository,
            ILiveSettlementCoordinator settlementEngine,
            ILiveBettingBroadcaster broadcaster,
            CancellationToken ct) =>
            SimulateFinishCoreAsync(id, forceCancelVoid: false, httpRequest, sportEventRepository, settlementEngine, broadcaster, ct));

        app.MapPost("/api/demo/events/{id:guid}/cancel", (
            Guid id,
            HttpRequest httpRequest,
            ISportEventRepository sportEventRepository,
            ILiveSettlementCoordinator settlementEngine,
            ILiveBettingBroadcaster broadcaster,
            CancellationToken ct) =>
            SimulateFinishCoreAsync(id, forceCancelVoid: true, httpRequest, sportEventRepository, settlementEngine, broadcaster, ct));

        return app;
    }

    private static async Task<IResult> SimulateGoalAsync(
        Guid id,
        string? side,
        HttpRequest httpRequest,
        ISportEventRepository sportEventRepository,
        ILiveBettingBroadcaster broadcaster,
        CancellationToken cancellationToken)
    {
        try
        {
            var body = await OptionalJsonRequestReader.ReadOptionalAsync<SimulateGoalRequest>(httpRequest, cancellationToken);
            var sportEvent = await sportEventRepository.GetByIdAsync(id, cancellationToken);
            if (sportEvent is null)
            {
                return Results.NotFound(new { error = $"SportEvent '{id}' was not found." });
            }

            if (sportEvent.Status is EventStatus.Final or EventStatus.Postponed or EventStatus.Canceled)
            {
                return Results.BadRequest(new
                {
                    error = $"Cannot simulate goal for finished/canceled event '{sportEvent.DisplayName}' ({sportEvent.Status})."
                });
            }

            var effectiveSide = (body?.Side ?? body?.Team ?? side ?? "home").Trim().ToLowerInvariant();
            bool homeScored = effectiveSide is not ("away" or "2" or "guest" or "goscie" or "goście");

            if (sportEvent.Status == EventStatus.Prematch)
            {
                sportEvent.ChangeStatus(EventStatus.Live);
            }

            var nextHomeScore = (sportEvent.HomeScore ?? 0) + (homeScored ? 1 : 0);
            var nextAwayScore = (sportEvent.AwayScore ?? 0) + (homeScored ? 0 : 1);
            sportEvent.UpdateScore(nextHomeScore, nextAwayScore);

            var now = DateTimeOffset.UtcNow;
            var oddsNotifications = new List<OddsUpdatedNotification>();

            foreach (var market in sportEvent.Markets.Where(m => m.Name.StartsWith("1X2", StringComparison.OrdinalIgnoreCase)))
            {
                var sel1 = market.Selections.FirstOrDefault(s => s.Name == "1");
                var selX = market.Selections.FirstOrDefault(s => string.Equals(s.Name, "X", StringComparison.OrdinalIgnoreCase));
                var sel2 = market.Selections.FirstOrDefault(s => s.Name == "2");

                if (sel1 is null || selX is null || sel2 is null)
                {
                    continue;
                }

                var (newHomeOdds, newDrawOdds, newAwayOdds) = LiveOddsCalculator.RecalculateAfterGoal(
                    sel1.Odds,
                    selX.Odds,
                    sel2.Odds,
                    nextHomeScore,
                    nextAwayScore,
                    homeScored);

                ApplySimulatedOddsChange(sportEvent.Id, market, sel1, newHomeOdds, oddsNotifications, now);
                ApplySimulatedOddsChange(sportEvent.Id, market, selX, newDrawOdds, oddsNotifications, now);
                ApplySimulatedOddsChange(sportEvent.Id, market, sel2, newAwayOdds, oddsNotifications, now);
            }

            await sportEventRepository.SaveAsync(sportEvent, cancellationToken);

            var eventUpdated = EventDisplayFormatter.ToEventUpdatedNotification(sportEvent);
            await broadcaster.BroadcastEventUpdatedAsync(eventUpdated, cancellationToken);

            foreach (var oddsNotification in oddsNotifications)
            {
                await broadcaster.BroadcastOddsUpdatedAsync(oddsNotification, cancellationToken);
            }

            return Results.Ok(new
            {
                sportEvent = PrototypeEndpoints.MapSportEvent(sportEvent),
                scoredBy = homeScored ? "home" : "away",
                oddsUpdates = oddsNotifications
            });
        }
        catch (DomainException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
    }

    private static async Task<IResult> SimulateSuspendAsync(
        Guid id,
        bool? isSuspended,
        HttpRequest httpRequest,
        ISportEventRepository sportEventRepository,
        ILiveBettingBroadcaster broadcaster,
        CancellationToken cancellationToken)
    {
        try
        {
            var body = await OptionalJsonRequestReader.ReadOptionalAsync<SimulateSuspendRequest>(httpRequest, cancellationToken);
            var sportEvent = await sportEventRepository.GetByIdAsync(id, cancellationToken);
            if (sportEvent is null)
            {
                return Results.NotFound(new { error = $"SportEvent '{id}' was not found." });
            }

            if (sportEvent.Status is EventStatus.Final or EventStatus.Postponed or EventStatus.Canceled)
            {
                return Results.BadRequest(new
                {
                    error = $"Cannot toggle market suspension on finished/canceled event '{sportEvent.DisplayName}' ({sportEvent.Status})."
                });
            }

            var targetMarkets = body?.MarketId is Guid targetMarketId && targetMarketId != Guid.Empty
                ? sportEvent.Markets.Where(m => m.Id == targetMarketId).ToList()
                : sportEvent.Markets.ToList();

            if (targetMarkets.Count == 0)
            {
                return Results.BadRequest(new { error = "No matching markets found on this event." });
            }

            var requestedSuspension = body?.IsSuspended ?? isSuspended;
            var now = DateTimeOffset.UtcNow;
            var suspensionNotifications = new List<MarketSuspensionChangedNotification>();

            foreach (var market in targetMarkets)
            {
                bool shouldSuspend = requestedSuspension ?? !market.IsSuspended;
                if (shouldSuspend)
                {
                    market.Suspend();
                }
                else
                {
                    market.Resume();
                }

                suspensionNotifications.Add(new MarketSuspensionChangedNotification(
                    SportEventId: sportEvent.Id,
                    EventId: sportEvent.Id,
                    MarketId: market.Id,
                    MarketName: market.Name,
                    IsSuspended: market.IsSuspended,
                    UpdatedAtUtc: now));
            }

            await sportEventRepository.SaveAsync(sportEvent, cancellationToken);

            foreach (var notification in suspensionNotifications)
            {
                await broadcaster.BroadcastMarketSuspensionChangedAsync(notification, cancellationToken);
            }

            return Results.Ok(new
            {
                sportEvent = PrototypeEndpoints.MapSportEvent(sportEvent),
                suspensionChanges = suspensionNotifications
            });
        }
        catch (DomainException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
    }

    private static Task<IResult> SimulateFinishAsync(
        Guid id,
        HttpRequest httpRequest,
        ISportEventRepository sportEventRepository,
        ILiveSettlementCoordinator settlementEngine,
        ILiveBettingBroadcaster broadcaster,
        CancellationToken cancellationToken) =>
        SimulateFinishCoreAsync(
            id,
            forceCancelVoid: false,
            httpRequest,
            sportEventRepository,
            settlementEngine,
            broadcaster,
            cancellationToken);

    private static async Task<IResult> SimulateFinishCoreAsync(
        Guid id,
        bool forceCancelVoid,
        HttpRequest httpRequest,
        ISportEventRepository sportEventRepository,
        ILiveSettlementCoordinator settlementEngine,
        ILiveBettingBroadcaster broadcaster,
        CancellationToken cancellationToken)
    {
        try
        {
            var body = await OptionalJsonRequestReader.ReadOptionalAsync<SimulateFinishRequest>(httpRequest, cancellationToken);
            var sportEvent = await sportEventRepository.GetByIdAsync(id, cancellationToken);
            if (sportEvent is null)
            {
                return Results.NotFound(new { error = $"SportEvent '{id}' was not found." });
            }

            var requestedMode = (body?.Status ?? body?.Action ?? string.Empty).Trim().ToLowerInvariant();
            EventStatus terminalStatus;

            if (forceCancelVoid || body?.IsVoid == true || requestedMode is "void" or "cancel" or "canceled" or "cancelled")
            {
                terminalStatus = EventStatus.Canceled;
            }
            else if (requestedMode == "postponed")
            {
                terminalStatus = EventStatus.Postponed;
            }
            else
            {
                terminalStatus = EventStatus.Final;
            }

            if (terminalStatus == EventStatus.Final)
            {
                var finalHomeScore = body?.HomeScore ?? sportEvent.HomeScore ?? 0;
                var finalAwayScore = body?.AwayScore ?? sportEvent.AwayScore ?? 0;
                sportEvent.UpdateScore(finalHomeScore, finalAwayScore);
            }

            sportEvent.ChangeStatus(terminalStatus);
            await sportEventRepository.SaveAsync(sportEvent, cancellationToken);

            var settlementSummary = await settlementEngine.SettleSportEventAsync(sportEvent.Id, cancellationToken);

            var now = DateTimeOffset.UtcNow;
            await broadcaster.BroadcastEventUpdatedAsync(
                EventDisplayFormatter.ToEventUpdatedNotification(sportEvent),
                cancellationToken);

            foreach (var market in sportEvent.Markets)
            {
                await broadcaster.BroadcastMarketSuspensionChangedAsync(
                    new MarketSuspensionChangedNotification(
                        SportEventId: sportEvent.Id,
                        EventId: sportEvent.Id,
                        MarketId: market.Id,
                        MarketName: market.Name,
                        IsSuspended: market.IsSuspended,
                        UpdatedAtUtc: now),
                    cancellationToken);
            }

            foreach (var settledSlip in settlementSummary.SettledSlips)
            {
                await broadcaster.BroadcastSlipSettledAsync(settledSlip, cancellationToken);
            }

            return Results.Ok(new
            {
                sportEvent = PrototypeEndpoints.MapSportEvent(sportEvent),
                settlement = settlementSummary
            });
        }
        catch (DomainException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
    }

    private static void ApplySimulatedOddsChange(
        Guid sportEventId,
        Market market,
        Selection selection,
        decimal newOdds,
        List<OddsUpdatedNotification> notifications,
        DateTimeOffset now)
    {
        if (selection.Status != SelectionStatus.Pending)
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
        notifications.Add(new OddsUpdatedNotification(
            SportEventId: sportEventId,
            EventId: sportEventId,
            MarketId: market.Id,
            SelectionId: selection.Id,
            SelectionName: selection.Name,
            OldOdds: oldRounded,
            NewOdds: newRounded,
            Odds: newRounded,
            UpdatedAtUtc: now));
    }
}
