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

    public Task ResumeAsync(Guid request, CancellationToken cancellation) => bus.InvokeAsync(new ResumeProvisioning(request), cancellation);
}
