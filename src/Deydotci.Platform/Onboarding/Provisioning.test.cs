using System;
using Deydotci.Platform.Identity;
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
    public void RetryChangesNothingAndAnotherFounderIsRejected()
    {
        var command = Command();
        var provisioned = Provisioning.Decide(command, null, null, Now)!;
        var chart = OrganisationChart.Create(provisioned.Organisation);
        var link = IdentityMembership.DecideJoin(null, command.Founder, command.Organisation, command.FounderMembership, "Acme");

        Assert.Null(Provisioning.Decide(command, chart, link, Now));
        Assert.Throws<InvalidCommandException>(() =>
            Provisioning.Decide(command with { FounderMembership = MembershipId.New() }, chart, link, Now));
    }

    [Fact]
    public void RequestMatchesOnlyARetryByTheSameCaller()
    {
        var id = Guid.NewGuid();
        var first = ProvisioningRequest.Create(id, "identity:a", IdentityId.New(), "Acme", "Ada");
        Assert.True(first.IsRetryOf(ProvisioningRequest.Create(id, "identity:a", IdentityId.New(), " Acme ", "Ada")));
        Assert.False(first.IsRetryOf(ProvisioningRequest.Create(id, "identity:b", IdentityId.New(), "Acme", "Ada")));
        Assert.False(first.IsRetryOf(ProvisioningRequest.Create(id, "identity:a", IdentityId.New(), "Acme Two", "Ada")));
    }
}
