using Deydotci.Platform.Identity;
using Deydotci.Platform.Tenancy;
using JasperFx;
using JasperFx.Events;
using Marten;
using Wolverine;

namespace Deydotci.Platform.Onboarding;

/// <summary>
/// Provisions a root organisation in four steps, each safe to repeat:
/// place its storage, create its chart and founding access in its tenant, link the founder's identity, and activate it.
/// Nobody can open the organisation before the last step, so an interruption leaves nothing half usable, and running
/// the same request again finishes the work without duplicating storage, memberships or grants.
/// </summary>
public sealed class OrganisationProvisioning(IControlPlaneStore control, TenantDatabases databases, IMessageBus bus, TimeProvider clock)
{
    public async Task<OrganisationPlacement> RunAsync(ProvisioningRequest request, CancellationToken cancellation)
    {
        var placement = await PlaceAsync(request, cancellation);
        await ProvisionAsync(request, cancellation);
        await JoinAsync(request, cancellation);
        return await ActivateAsync(placement, cancellation);
    }

    /// <summary>Records the placement, then prepares its database and assigns the tenant to it.</summary>
    public async Task<OrganisationPlacement> PlaceAsync(ProvisioningRequest request, CancellationToken cancellation)
    {
        var command = request.Command();
        await using (var session = control.LightweightSession())
        {
            var existing = await session.LoadAsync<OrganisationPlacement>(command.Organisation.Value, cancellation);
            var placement = Placement.Decide(existing, command.Organisation, command.Name.Trim(), request.Storage, clock.GetUtcNow());
            if (existing is null)
            {
                session.Insert(placement);
                try
                {
                    await session.SaveChangesAsync(cancellation);
                }
                catch (DocumentAlreadyExistsException)
                {
                    // A concurrent retry recorded it first. Read its record instead.
                    return await PlaceAsync(request, cancellation);
                }
            }
            await databases.PrepareAsync(placement, cancellation);
            return placement;
        }
    }

    /// <summary>Creates the chart and the founding access in the organisation's tenant.</summary>
    public async Task ProvisionAsync(ProvisioningRequest request, CancellationToken cancellation)
    {
        var command = request.Command();
        var tenant = command.Organisation.ToTenantId();
        try
        {
            await bus.InvokeForTenantAsync(tenant, command, cancellation);
        }
        catch (Exception ex) when (ex is ExistingStreamIdCollisionException or DocumentAlreadyExistsException)
        {
            // A concurrent retry committed first. Running it again finds that commit and changes nothing.
            await bus.InvokeForTenantAsync(tenant, command, cancellation);
        }
    }

    /// <summary>Links the founder's identity to the new membership, through the Identity module.</summary>
    public async Task JoinAsync(ProvisioningRequest request, CancellationToken cancellation)
    {
        var command = request.Command();
        var join = new JoinOrganisation(command.Founder, command.FounderName, command.Organisation, command.FounderMembership, request.Name);
        try
        {
            await bus.InvokeAsync(join, cancellation);
        }
        catch (DocumentAlreadyExistsException)
        {
            await bus.InvokeAsync(join, cancellation);
        }
    }

    public async Task<OrganisationPlacement> ActivateAsync(OrganisationPlacement placement, CancellationToken cancellation)
    {
        await using var session = control.LightweightSession();
        var current = await session.LoadAsync<OrganisationPlacement>(placement.Id, cancellation) ?? placement;
        var active = Placement.Activate(current, clock.GetUtcNow());
        if (!ReferenceEquals(active, current))
        {
            session.Store(active);
            await session.SaveChangesAsync(cancellation);
        }
        return active;
    }
}
