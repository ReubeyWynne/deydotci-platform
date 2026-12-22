using System;
using Deydotci.Platform.Shared;
using Xunit;

namespace Deydotci.Platform.Tenancy;

public class PlacementTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void SharedAndDedicatedRootsGetTheirDatabases()
    {
        var organisation = RootOrganisationId.New();
        Assert.Equal("shared", Placement.Decide(null, organisation, "Acme", StorageChoice.Shared, Now).DatabaseId);
        var dedicated = Placement.Decide(null, organisation, "Acme", StorageChoice.Dedicated, Now);
        Assert.Equal("org_" + organisation.Value.ToString("N"), dedicated.DatabaseId);
        Assert.Equal(PlacementStatus.Provisioning, dedicated.Status);
    }

    [Fact]
    public void RetryKeepsThePlacementAndRefusesAnotherChoice()
    {
        var organisation = RootOrganisationId.New();
        var placement = Placement.Decide(null, organisation, "Acme", StorageChoice.Shared, Now);
        Assert.Same(placement, Placement.Decide(placement, organisation, "Acme", StorageChoice.Shared, Now.AddMinutes(1)));
        Assert.Throws<InvalidCommandException>(() => Placement.Decide(placement, organisation, "Acme", StorageChoice.Dedicated, Now));
    }

    [Fact]
    public void ActivatingTwiceKeepsTheFirstTime()
    {
        var placement = Placement.Activate(Placement.Decide(null, RootOrganisationId.New(), "Acme", StorageChoice.Shared, Now), Now);
        Assert.True(placement.IsActive);
        Assert.Same(placement, Placement.Activate(placement, Now.AddHours(1)));
    }
}
