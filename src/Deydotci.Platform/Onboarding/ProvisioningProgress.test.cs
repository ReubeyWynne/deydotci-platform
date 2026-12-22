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

    private static ProvisioningStepFailed Failed(ProvisioningStage stage) =>
        new(Request.Id, stage, Request.Organisation, Request.Founder, "A rule was broken.");

    [Fact]
    public void OnlyAFailureOfTheAwaitedStepEndsTheSaga()
    {
        var current = ProvisioningStage.FoundingAccessCommitted;
        // A stale failure from a step that has already completed.
        Assert.False(ProvisioningProgress.Fails(current, Request, Failed(ProvisioningStage.StoragePrepared)));
        Assert.False(ProvisioningProgress.Fails(current, Request, Failed(ProvisioningStage.FoundingAccessCommitted)));
        // A premature failure from a step that hasn't started.
        Assert.False(ProvisioningProgress.Fails(current, Request, Failed(ProvisioningStage.MembershipConfirmed)));
        // A failure for another root or founder.
        Assert.False(ProvisioningProgress.Fails(current, Request, Failed(ProvisioningStage.IdentityLinked) with { Organisation = Guid.NewGuid() }));
        Assert.False(ProvisioningProgress.Fails(current, Request, Failed(ProvisioningStage.IdentityLinked) with { Founder = Guid.NewGuid() }));
        // The matching failure.
        Assert.True(ProvisioningProgress.Fails(current, Request, Failed(ProvisioningStage.IdentityLinked)));
        // Nothing fails a saga that has finished.
        Assert.False(ProvisioningProgress.Fails(ProvisioningStage.MembershipConfirmed, Request, Failed(ProvisioningStage.MembershipConfirmed)));
    }

    [Theory]
    [InlineData(ProvisioningStage.StoragePrepared, false)]
    [InlineData(ProvisioningStage.MembershipConfirmed, false)]
    [InlineData(ProvisioningStage.IdentityLinked, true)]
    public void SagaEndsAndMarksTheRequestFailedOnlyForTheMatchingFailure(ProvisioningStage failed, bool ends)
    {
        var saga = new ProvisioningSaga
        {
            Id = Request.Id, Request = Request, Stage = ProvisioningStage.FoundingAccessCommitted,
            Placement = Placement.Decide(null, Request.Root, Request.Name, Request.Storage, DateTimeOffset.UnixEpoch),
        };

        var op = saga.Handle(Failed(failed));

        Assert.Equal(ends, saga.IsCompleted());
        Assert.Equal(ProvisioningStage.FoundingAccessCommitted, saga.Stage);
        if (ends)
            Assert.Equal(ProvisioningStatus.Failed, Assert.IsType<ProvisioningRequest>(Assert.IsType<Wolverine.Marten.StoreDoc<ProvisioningRequest>>(op).Document).Status);
        else
            Assert.IsType<Wolverine.Marten.NoOp>(op);
    }

    [Fact]
    public void OnlyAStallOfTheAwaitedStepPausesTheSaga()
    {
        ProvisioningStepStalled Stalled(ProvisioningStage stage) =>
            new(Request.Id, stage, Request.Organisation, Request.Founder, "The database was unavailable.");
        var current = ProvisioningStage.Accepted;
        Assert.True(ProvisioningProgress.Stalls(current, Request, Stalled(ProvisioningStage.StoragePrepared)));
        Assert.False(ProvisioningProgress.Stalls(current, Request, Stalled(ProvisioningStage.FoundingAccessCommitted)));
        Assert.False(ProvisioningProgress.Stalls(ProvisioningStage.StoragePrepared, Request, Stalled(ProvisioningStage.StoragePrepared)));
    }

    [Theory]
    [InlineData("   ", "Ada")]
    [InlineData("Acme", "")]
    public void RequestWithInvalidInputIsRejectedBeforeAnythingIsStored(string name, string founder) =>
        Assert.Throws<InvalidCommandException>(() =>
            ProvisioningRequest.Create(Guid.NewGuid(), "identity:test", IdentityId.New(), name, founder, StorageChoice.Dedicated));
}
