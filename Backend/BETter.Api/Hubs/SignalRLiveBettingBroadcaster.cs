using BETter.Infrastructure.Live;
using Microsoft.AspNetCore.SignalR;

namespace BETter.Api.Hubs;

public sealed class SignalRLiveBettingBroadcaster : ILiveBettingBroadcaster
{
    private readonly IHubContext<LiveBettingHub> _hubContext;

    public SignalRLiveBettingBroadcaster(IHubContext<LiveBettingHub> hubContext)
    {
        _hubContext = hubContext;
    }

    public Task BroadcastOddsUpdatedAsync(
        OddsUpdatedNotification payload,
        CancellationToken cancellationToken = default) =>
        _hubContext.Clients.All.SendAsync(LiveBettingHub.OddsUpdatedEvent, payload, cancellationToken);

    public Task BroadcastMarketSuspensionChangedAsync(
        MarketSuspensionChangedNotification payload,
        CancellationToken cancellationToken = default) =>
        _hubContext.Clients.All.SendAsync(LiveBettingHub.MarketSuspensionChangedEvent, payload, cancellationToken);

    public Task BroadcastEventUpdatedAsync(
        EventUpdatedNotification payload,
        CancellationToken cancellationToken = default) =>
        _hubContext.Clients.All.SendAsync(LiveBettingHub.EventUpdatedEvent, payload, cancellationToken);

    public Task BroadcastSlipSettledAsync(
        SlipSettledNotification payload,
        CancellationToken cancellationToken = default) =>
        _hubContext.Clients.All.SendAsync(LiveBettingHub.SlipSettledEvent, payload, cancellationToken);
}
