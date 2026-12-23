using System;
using Deydotci.Platform.Tenancy;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Xunit;

namespace Deydotci.Platform.Onboarding;

public class ProvisioningTests
{
    private static readonly DateTimeOffset Now = SampleChart.Start;

    private static ProvisionOrganisation Command() => new(RootOrganisationId.New(), OrganisationUnitId.New(), " Acme ",
        IdentityId.New(), "Ada", MembershipId.New(), GrantId.New());

    [Fact]
    public void ProvisionsTheOrganisationAndTheFoundersSubtreeGrant()
    {
        var command = Command();
        var provisioned = Provisioning.Decide(command, null, null, Now);
        Assert.NotNull(provisioned);
        Assert.Equal("Acme", provisioned.Organisation.Name);
        Assert.Equal(command.RootUnit, provisioned.Grant.Scope.Unit);
        Assert.True(provisioned.Grant.Scope.IncludesDescendants);
    }

    [Fact]
    public void TheOrganisationAcceptsOnlyItsFoundersProvider()
    {
        var provisioned = Provisioning.Decide(Command() with { Provider = "harbour" }, null, null, Now)!;
        Assert.Equal(["harbour"], OrganisationChart.Create(provisioned.Organisation).Apply(provisioned.Policy!).SignIn.Providers);
        Assert.Null(Provisioning.Decide(Command(), null, null, Now)!.Policy);
    }

    [Fact]
    public void RetryChangesNothingAndAnotherFounderIsRejected()
    {
        var command = Command();
        var provisioned = Provisioning.Decide(command, null, null, Now)!;
        var chart = OrganisationChart.Create(provisioned.Organisation);
        var founder = Access.MemberAccess.Create(provisioned.Founder).Apply(provisioned.Grant);

        Assert.Null(Provisioning.Decide(command, chart, founder, Now));
        Assert.Throws<InvalidCommandException>(() =>
            Provisioning.Decide(command with { Founder = IdentityId.New() }, chart, founder, Now));
        Assert.Throws<InvalidCommandException>(() =>
            Provisioning.Decide(command with { FounderMembership = MembershipId.New() }, chart, null, Now));
    }

    [Fact]
    public void RequestMatchesOnlyARetryByTheSamePerson()
    {
        var (id, ada) = (Guid.NewGuid(), IdentityId.New());
        var first = ProvisioningRequest.Create(id, ada, "Acme", "Ada", StorageChoice.Shared);
        Assert.True(first.IsRetryOf(ProvisioningRequest.Create(id, ada, " Acme ", "Ada", StorageChoice.Shared)));
        Assert.False(first.IsRetryOf(ProvisioningRequest.Create(id, IdentityId.New(), "Acme", "Ada", StorageChoice.Shared)));
        Assert.False(first.IsRetryOf(ProvisioningRequest.Create(id, ada, "Acme Two", "Ada", StorageChoice.Shared)));
        Assert.False(first.IsRetryOf(ProvisioningRequest.Create(id, ada, "Acme", "Ada", StorageChoice.Dedicated)));
        // The founder may have signed in through another provider since.
        Assert.True(first.IsRetryOf(ProvisioningRequest.Create(id, ada, "Acme", "Ada", StorageChoice.Shared, "harbour")));
    }
}
