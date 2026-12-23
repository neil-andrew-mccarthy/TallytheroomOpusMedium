using Npgsql;
using TallyTheRoom.Core.Email;

namespace TallyTheRoom.Worker;

public class OutboxWorker(IServiceScopeFactory scopes, ILogger<OutboxWorker> log) : BackgroundService
{
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(3);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<OutboxProcessor>();
                while (await processor.ProcessNextAsync(ct)) { }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedTable)
            {
                log.LogWarning("Waiting for the web service to set up the database");
            }
            catch (Exception ex)
            {
                // For example, the database restarting. Try again shortly.
                log.LogError(ex, "Email queue check failed");
            }
            try { await Task.Delay(Idle, ct); } catch (OperationCanceledException) { break; }
        }
    }
}
