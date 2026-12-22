using System;
using System.Threading.Tasks;
using Bobcat;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Wolverine;
using Wolverine.Bobcat;
using Xunit;

namespace Deydotci.Platform.Access.Specs;

/// <summary>
/// The first two board examples as Bobcat specifications. Each one arranges events in a fresh tenant, sends the
/// command through Wolverine, and judges what the command appended.
/// </summary>
[BobcatFeature("Delegate access to one subtree")]
public class DelegatingAccess(PlatformFixture app) : WolverineSpec(app.Services), IClassFixture<PlatformFixture>
{
    private readonly SampleChart sample = new();
    private readonly MembershipId administrator = MembershipId.New();
    private readonly MembershipId reader = MembershipId.New();
    private DeliveryOptions Tenant => new() { TenantId = sample.Organisation.ToTenantId() };

    /// <summary>Acme has North, North East and South. Nadia administers North. Rob has no grants.</summary>
    private async Task GivenNadiaAdministersNorth()
    {
        // The control plane assigns each tenant to a database before anything is written there.
        await app.Services.GetRequiredService<IDocumentStore>().Advanced.AddTenantToShardAsync(
            sample.Organisation.ToTenantId(), Tenancy.Placement.SharedDatabase, TestContext.Current.CancellationToken);
        var tenant = ForTenant(sample.Organisation.ToTenantId());
        await tenant.GivenEvents<OrganisationChart>(sample.Organisation.Value,
            new OrganisationProvisioned(sample.Organisation, "Acme", sample.Root, SampleChart.Start),
            new UnitAdded(sample.North, sample.Root, "North", SampleChart.Start),
            new UnitAdded(sample.NorthEast, sample.North, "North East", SampleChart.Start),
            new UnitAdded(sample.South, sample.Root, "South", SampleChart.Start));
        await tenant.GivenEvents<MemberAccess>(administrator.Value,
            new MembershipStarted(administrator, IdentityId.New(), "Nadia", null, SampleChart.Start),
            new AccessGranted(administrator, GrantId.New(), RoleCatalogue.Administrator.Id, AccessScope.Subtree(sample.North),
                new EffectivePeriod(SampleChart.Start), null, SampleChart.Start));
        await tenant.GivenEvents<MemberAccess>(reader.Value,
            new MembershipStarted(reader, IdentityId.New(), "Rob", administrator, SampleChart.Start));
    }

    [Fact]
    public async Task an_administrator_grants_read_access_within_their_subtree()
    {
        await GivenNadiaAdministersNorth();
        var grant = GrantId.New();

        await WhenReceived(new GrantAccess(sample.Organisation, administrator, reader, grant, RoleCatalogue.WorkforceReader.Id,
            AccessScope.Subtree(sample.North)), options: Tenant);

        ForTenant(sample.Organisation.ToTenantId()).ThenEventsOn<MemberAccess>(reader.Value,
            Specify<AccessGranted>()
                .With(e => e.Grant, grant)
                .With(e => e.Role, RoleCatalogue.WorkforceReader.Id)
                .With(e => e.Scope, AccessScope.Subtree(sample.North))
                .With(e => e.GrantedBy, (MembershipId?)administrator));
    }

    [Fact]
    public async Task an_administrator_cannot_grant_access_outside_their_subtree()
    {
        await GivenNadiaAdministersNorth();

        await WhenReceived(new GrantAccess(sample.Organisation, administrator, reader, GrantId.New(), RoleCatalogue.WorkforceReader.Id,
            AccessScope.Subtree(sample.South)), options: Tenant);

        ThenRefusedWith<AccessDeniedException>();
        ThenNoEvents();
    }
}
