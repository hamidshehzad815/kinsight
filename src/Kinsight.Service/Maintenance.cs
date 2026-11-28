using Kinsight.Core;

namespace Kinsight.Service;

/// <summary>Applies the private-browsing policy at startup and deletes data older than the retention period.</summary>
internal sealed class Maintenance(Database db, ConfigStore config, ILogger<Maintenance> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        db.InsertEvent(new ActivityEvent
        {
            Time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Kind = EventKinds.ServiceStart,
            Detail = "Kinsight started",
        });

        // Re-apply in case someone changed the registry while the service was stopped.
        PolicyManager.Apply(config.Current.BlockPrivateBrowsing);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var cutoff = DateTimeOffset.UtcNow.AddDays(-config.Current.RetentionDays).ToUnixTimeMilliseconds();
                db.DeleteBefore(cutoff);
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Cleanup failed");
            }
            await Task.Delay(TimeSpan.FromHours(6), stoppingToken);
        }
    }
}
