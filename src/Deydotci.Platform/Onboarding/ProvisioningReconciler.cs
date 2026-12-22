using Deydotci.Platform.Tenancy;
using Marten;
using Wolverine;

namespace Deydotci.Platform.Onboarding;

/// <param name="Every">How often the reconciler looks for sagas that have stopped moving.</param>
/// <param name="StalledAfter">How long a saga may go without a change before the reconciler resumes it.</param>
public record ProvisioningReconcilerOptions(TimeSpan Every, TimeSpan StalledAfter);

/// <summary>
/// Resumes every provisioning saga that hasn't changed for a while: one that stalled on a transient failure, and one
/// whose step went to the error queue. It finds them in the control plane, so while the control plane is unavailable
/// it fails and tries again on the next round. A resume sends the awaited step again with the same IDs, and each step
/// is safe to repeat, so a resume of a saga that is still moving duplicates nothing.
/// </summary>
public sealed class ProvisioningReconciler(IControlPlaneStore store, IServiceProvider services, ProvisioningReconcilerOptions options,
    TimeProvider clock, ILogger<ProvisioningReconciler> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        using var timer = new PeriodicTimer(options.Every, clock);
        while (await timer.WaitForNextTickAsync(stopping))
        {
            try
            {
                await ReconcileAsync(stopping);
            }
            catch (Exception ex) when (!stopping.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Couldn't reconcile provisioning. Trying again in {Every}.", options.Every);
            }
        }
    }

    /// <summary>Resumes each saga that has gone without a change for longer than the threshold.</summary>
    public async Task<int> ReconcileAsync(CancellationToken cancellation)
    {
        var cutoff = clock.GetUtcNow() - options.StalledAfter;
        IReadOnlyList<Guid> waiting;
        await using (var session = store.QuerySession())
            waiting = await session.Query<ProvisioningSaga>().Where(saga => saga.LastModified < cutoff).Select(saga => saga.Id)
                .ToListAsync(cancellation);
        using var scope = services.CreateScope();
        var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
        foreach (var request in waiting)
            await bus.SendAsync(new ResumeProvisioning(request));
        return waiting.Count;
    }
}
