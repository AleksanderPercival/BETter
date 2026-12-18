using BETter.Infrastructure.External.Espn;
using BETter.Infrastructure.Live;
using Microsoft.Extensions.Options;

namespace BETter.Api.Background;

/// <summary>
/// [LIVE-01] Usługa tła (WF-11 / PU-13) cyklicznie synchronizująca ofertę ESPN w tle,
/// emitująca aktualizacje przez SignalR oraz wyzwalająca automatycznie ISettlementEngine (PU-12)
/// dla spotkań przechodzących w stan Final / Postponed / Canceled.
/// </summary>
public sealed class LiveOfferBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILiveBettingBroadcaster _broadcaster;
    private readonly EspnOptions _options;
    private readonly ILogger<LiveOfferBackgroundService> _logger;

    public LiveOfferBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILiveBettingBroadcaster broadcaster,
        IOptions<EspnOptions> options,
        ILogger<LiveOfferBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _broadcaster = broadcaster;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var intervalSeconds = Math.Clamp(_options.BackgroundSyncSeconds, 10, 300);

        // Wstępna nieblokująca synchronizacja po uruchomieniu hosta
        await RunSyncAndSettlementCycleAsync(forceRefresh: false, stoppingToken);

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(intervalSeconds));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await RunSyncAndSettlementCycleAsync(forceRefresh: true, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normalne zamknięcie hosta
        }
    }

    private async Task RunSyncAndSettlementCycleAsync(bool forceRefresh, CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var offerSynchronizer = scope.ServiceProvider.GetRequiredService<IOfferSynchronizer>();
            var settlementEngine = scope.ServiceProvider.GetRequiredService<ILiveSettlementCoordinator>();

            var syncReport = await offerSynchronizer.SynchronizeAsync(forceRefresh, stoppingToken);

            foreach (var eventUpdated in syncReport.UpdatedEvents)
            {
                await _broadcaster.BroadcastEventUpdatedAsync(eventUpdated, stoppingToken);
            }

            foreach (var suspensionChanged in syncReport.SuspensionChanges)
            {
                await _broadcaster.BroadcastMarketSuspensionChangedAsync(suspensionChanged, stoppingToken);
            }

            foreach (var oddsUpdated in syncReport.OddsUpdates)
            {
                await _broadcaster.BroadcastOddsUpdatedAsync(oddsUpdated, stoppingToken);
            }

            foreach (var terminalEventId in syncReport.TerminalEventIdsToSettle)
            {
                try
                {
                    var summary = await settlementEngine.SettleSportEventAsync(terminalEventId, stoppingToken);

                    _logger.LogInformation(
                        "Settled SportEvent {SportEventId} ({Status}): Processed={Processed}, Won={Won}, Lost={Lost}, Void={Void}, RemainingOpen={RemainingOpen}.",
                        summary.SportEventId,
                        summary.EventStatus,
                        summary.ProcessedSlipsCount,
                        summary.WonSlipsCount,
                        summary.LostSlipsCount,
                        summary.VoidSlipsCount,
                        summary.RemainingOpenSlipsCount);

                    foreach (var settledSlip in summary.SettledSlips)
                    {
                        await _broadcaster.BroadcastSlipSettledAsync(settledSlip, stoppingToken);
                    }
                }
                catch (Exception settleEx) when (settleEx is not OperationCanceledException)
                {
                    _logger.LogError(
                        settleEx,
                        "Failed to settle SportEvent {SportEventId} during background cycle.",
                        terminalEventId);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Ignorujemy podczas zamykania aplikacji
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "LiveOfferBackgroundService cycle failed.");
        }
    }
}
