using System;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Tenancy;
using Xunit;

namespace Deydotci.Platform.Onboarding;

public class ProvisioningProgressTests
{
    private static readonly ProvisioningRequest Request =
        ProvisioningRequest.Create(Guid.NewGuid(), "identity:test", IdentityId.New(), "Acme", "Ada", StorageChoice.Dedicated);

    private static ProvisioningStepCompleted Done(ProvisioningStage stage) =>
        new(Request.Id, stage, Request.Organisation, Request.Founder);

    [Fact]
    public void EachConfirmationAdvancesOneStageInOrder()
    {
        var stage = ProvisioningStage.Accepted;
        foreach (var next in new[]
        {
            ProvisioningStage.StoragePrepared, ProvisioningStage.FoundingAccessCommitted,
            ProvisioningStage.IdentityLinked, ProvisioningStage.MembershipConfirmed,
        })
        {
            Assert.NotNull(ProvisioningProgress.NextStep(stage, Request, "org_x"));
            stage = Assert.NotNull(ProvisioningProgress.Advance(stage, Request, Done(next)));
            Assert.Equal(next, stage);
        }
        Assert.Null(ProvisioningProgress.NextStep(stage, Request, "org_x"));
    }

    [Fact]
    public void DuplicateAndEarlyConfirmationsChangeNothing()
    {
        // A duplicate of the confirmation that already moved the saga.
        Assert.Null(ProvisioningProgress.Advance(ProvisioningStage.FoundingAccessCommitted, Request,
            Done(ProvisioningStage.FoundingAccessCommitted)));
        // A confirmation that arrives before its prerequisite.
        Assert.Null(ProvisioningProgress.Advance(ProvisioningStage.StoragePrepared, Request,
            Done(ProvisioningStage.IdentityLinked)));
        // A confirmation after the root is active.
        Assert.Null(ProvisioningProgress.Advance(ProvisioningStage.MembershipConfirmed, Request,
            Done(ProvisioningStage.MembershipConfirmed)));
    }

    [Fact]
    public void ConfirmationForAnotherRootOrFounderIsIgnored()
    {
        var current = ProvisioningStage.IdentityLinked;
        var expected = Done(ProvisioningStage.MembershipConfirmed);
        Assert.Null(ProvisioningProgress.Advance(current, Request, expected with { Organisation = Guid.NewGuid() }));
        Assert.Null(ProvisioningProgress.Advance(current, Request, expected with { Founder = Guid.NewGuid() }));
        Assert.Null(ProvisioningProgress.Advance(current, Request, expected with { Request = Guid.NewGuid() }));
        Assert.Equal(ProvisioningStage.MembershipConfirmed, ProvisioningProgress.Advance(current, Request, expected));
    }

    [Theory]
    [InlineData("   ", "Ada")]
    [InlineData("Acme", "")]
    public void RequestWithInvalidInputIsRejectedBeforeAnythingIsStored(string name, string founder) =>
        Assert.Throws<InvalidCommandException>(() =>
            ProvisioningRequest.Create(Guid.NewGuid(), "identity:test", IdentityId.New(), name, founder, StorageChoice.Dedicated));
}
