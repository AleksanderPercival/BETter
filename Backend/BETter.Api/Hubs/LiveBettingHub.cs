using Microsoft.AspNetCore.SignalR;

namespace BETter.Api.Hubs;

/// <summary>
/// [LIVE-02] Hub SignalR (/hubs/live) rozsyłający w czasie rzeczywistym zdarzenia:
/// OddsUpdated, MarketSuspensionChanged, EventUpdated oraz SlipSettled (WF-11 / WNF-04 / PU-13).
/// </summary>
public sealed class LiveBettingHub : Hub
{
    public const string HubPath = "/hubs/live";

    public const string OddsUpdatedEvent = "OddsUpdated";
    public const string MarketSuspensionChangedEvent = "MarketSuspensionChanged";
    public const string EventUpdatedEvent = "EventUpdated";
    public const string SlipSettledEvent = "SlipSettled";

    public async Task SubscribeSportEvent(Guid sportEventId)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, $"event:{sportEventId}");
    }

    public async Task UnsubscribeSportEvent(Guid sportEventId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"event:{sportEventId}");
    }
}
