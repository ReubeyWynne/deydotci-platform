using Deydotci.Platform.Shared;
using Deydotci.Platform.Tenancy;
using Marten;
using Wolverine;

namespace Deydotci.Platform.Onboarding;

/// <summary>
/// How any entry point starts, follows and resumes provisioning. <see cref="ProvisioningSaga"/> does the work.
/// </summary>
public sealed class ProvisioningRequests(IControlPlaneStore store, IMessageBus bus)
{
    /// <summary>
    /// Accepts a request by starting its saga, or finds the request that an earlier submission of the same form
    /// accepted. Of two concurrent submissions, one inserts the request and the saga, and the other reads them.
    /// </summary>
    public async Task<ProvisioningRequest> AcceptAsync(ProvisioningRequest request, CancellationToken cancellation)
    {
        for (var attempt = 0; ; attempt++)
        {
            await using (var session = store.QuerySession())
            {
                if (await session.LoadAsync<ProvisioningRequest>(request.Id, cancellation) is { } stored)
                    return stored.IsRetryOf(request)
                        ? stored
                        : throw new InvalidCommandException("This form was already used to provision another organisation. Reload the page and try again.");
            }
            try
            {
                await bus.InvokeAsync(new StartProvisioning(request), cancellation);
                return request;
            }
            catch (Exception ex) when (attempt == 0 && Collision.Is(ex))
            {
                // A concurrent submission accepted it first. Read what it stored.
            }
        }
    }

    /// <summary>The request, when this person made it.</summary>
    public async Task<ProvisioningRequest?> FindAsync(Guid request, IdentityId? person, CancellationToken cancellation)
    {
        if (person is not { } identity) return null;
        await using var session = store.QuerySession();
        return await session.LoadAsync<ProvisioningRequest>(request, cancellation) is { } record && record.BelongsTo(identity) ? record : null;
    }

    /// <summary>The requests that wait for staff, oldest first, with the time when each was made.</summary>
    public async Task<IReadOnlyList<(ProvisioningRequest Request, DateTimeOffset At)>> AwaitingApprovalAsync(CancellationToken cancellation)
    {
        await using var session = store.QuerySession();
        var waiting = await session.Query<ProvisioningSaga>().Where(saga => saga.Request.Status == ProvisioningStatus.AwaitingApproval).ToListAsync(cancellation);
        return [.. waiting.Select(saga => (saga.Request, saga.Placement.RequestedAt)).OrderBy(request => request.RequestedAt)];
    }

    /// <summary>
    /// Gives staff's answer, and returns the request with the decision that counts, which may be an earlier one. It
    /// returns nothing when no such request exists. The caller must already have established that this is staff.
    /// </summary>
    public async Task<ProvisioningRequest?> DecideAsync(Guid request, bool approved, string by, CancellationToken cancellation)
    {
        await bus.InvokeAsync(new DecideStorage(request, approved, by), cancellation);
        return await GetAsync(request, cancellation);
    }

    /// <summary>The request, whoever made it. Only staff's own tools may use this.</summary>
    public async Task<ProvisioningRequest?> GetAsync(Guid request, CancellationToken cancellation)
    {
        await using var session = store.QuerySession();
        return await session.LoadAsync<ProvisioningRequest>(request, cancellation);
    }

    public Task ResumeAsync(Guid request, CancellationToken cancellation) => bus.InvokeAsync(new ResumeProvisioning(request), cancellation);
}
