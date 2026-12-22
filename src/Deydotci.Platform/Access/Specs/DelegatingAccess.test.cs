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
/// What every example of the DelegateAccess chapter arranges: a fresh tenant, and commands sent through Wolverine.
/// The board is docs/event-model/delegate-access.emlang.yaml. Each class below covers one of its slices, and each
/// method name is the name of an example there, so the exported model links them.
/// </summary>
public abstract class DelegatingAccess(PlatformFixture app) : WolverineSpec(app.Services), IClassFixture<PlatformFixture>
{
    protected readonly SampleChart sample = new();
    protected readonly MembershipId administrator = MembershipId.New();
    protected readonly MembershipId reader = MembershipId.New();
    protected DeliveryOptions Tenant => new() { TenantId = sample.Organisation.ToTenantId() };

    /// <summary>Acme has North, North East and South. Nadia administers North. Rob has no grants.</summary>
    protected async Task GivenNadiaAdministersNorth()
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
}

[BobcatFeature("GrantAccess")]
[BobcatSlice(SliceType = typeof(GrantAccess))]
public class GrantAccessSpecs(PlatformFixture app) : DelegatingAccess(app)
{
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

[BobcatFeature("RevokeAccess")]
[BobcatSlice(SliceType = typeof(RevokeAccess))]
public class RevokeAccessSpecs(PlatformFixture app) : DelegatingAccess(app)
{
    [Fact]
    public async Task an_administrator_revokes_a_grant_within_their_subtree()
    {
        await GivenNadiaAdministersNorth();
        var grant = GrantId.New();
        await ForTenant(sample.Organisation.ToTenantId()).GivenEvents<MemberAccess>(reader.Value,
            new AccessGranted(reader, grant, RoleCatalogue.WorkforceReader.Id, AccessScope.Subtree(sample.North),
                new EffectivePeriod(SampleChart.Start), administrator, SampleChart.Start));

        await WhenReceived(new RevokeAccess(sample.Organisation, administrator, reader, grant), options: Tenant);

        ForTenant(sample.Organisation.ToTenantId()).ThenEventsOn<MemberAccess>(reader.Value,
            Specify<AccessRevoked>()
                .With(e => e.Grant, grant)
                .With(e => e.RevokedBy, administrator));
    }
}
