using AnkiCreateCardLLM.Application;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AnkiCreateCardLLM.Infrastructure;

public sealed class PendingCardSyncWorker(
    IAnkiCardService cards,
    IOfflineCardQueue queue,
    AnkiOptions options,
    ILogger<PendingCardSyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(10, options.PendingSyncIntervalSeconds));

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var pending = await queue.GetAllAsync(stoppingToken);
                if (pending.Count > 0)
                {
                    logger.LogInformation("Trying to sync {Count} pending Anki cards.", pending.Count);
                    var result = await cards.SyncPendingAsync(stoppingToken);
                    logger.LogInformation("Pending Anki sync finished. Synced={Synced}, Remaining={Remaining}.", result.Synced, result.Remaining);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Pending Anki sync skipped because AnkiConnect is unavailable or sync failed.");
            }

            await Task.Delay(interval, stoppingToken);
        }
    }
}
