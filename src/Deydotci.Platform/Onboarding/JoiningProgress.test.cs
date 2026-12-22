using System;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Shared;
using Wolverine.Marten;
using Xunit;

namespace Deydotci.Platform.Onboarding;

[Verifies(typeof(JoinProgress)), Verifies(typeof(MembershipJoin))]
public class JoiningProgressTests
{
    private static readonly MembershipJoin Join =
        MembershipJoin.Create(RootOrganisationId.New(), "Acme", MembershipId.New(), IdentityId.New(), MembershipId.New(), " Ben ");

    private static bool Expects(JoinStage current, JoinStage replied) =>
        JoinProgress.Expects(current, Join, Join.Id, replied, Join.Organisation, Join.Identity);

    [Fact]
    public void EachStageWaitsForTheNextOneOnly()
    {
        for (var stage = JoinStage.Accepted; stage < JoinStage.MembershipConfirmed; stage++)
        {
            Assert.NotNull(JoinProgress.NextStep(stage, Join));
            foreach (var replied in Enum.GetValues<JoinStage>())
                Assert.Equal(replied == stage + 1, Expects(stage, replied));
        }
        Assert.Null(JoinProgress.NextStep(JoinStage.MembershipConfirmed, Join));
        Assert.False(JoinProgress.Expects(JoinStage.Accepted, Join, Guid.NewGuid(), JoinStage.IdentityReserved, Join.Organisation, Join.Identity));
        Assert.False(JoinProgress.Expects(JoinStage.Accepted, Join, Join.Id, JoinStage.IdentityReserved, Guid.NewGuid(), Join.Identity));
        Assert.False(JoinProgress.Expects(JoinStage.Accepted, Join, Join.Id, JoinStage.IdentityReserved, Join.Organisation, Guid.NewGuid()));
    }

    [Theory]
    [InlineData(JoinStage.IdentityReserved, true)]
    [InlineData(JoinStage.MembershipStarted, false)]
    [InlineData(JoinStage.IdentityLinked, false)]
    public void ARejectionReleasesTheReservationOnlyBeforeTheMembershipExists(JoinStage current, bool releases)
    {
        var saga = new JoiningSaga { Id = Join.Id, Join = Join, Stage = current };
        var pending = IdentityMembership.DecideReserve(null, new(Join.Identity), Join.Root, Join.Membership, "Acme");
        var (link, record) = saga.Handle(new JoinStepRejected(Join.Id, current + 1, Join.Organisation, Join.Identity, "No."), pending);
        Assert.Equal(releases, link is DocumentOp { Document: IdentityMembership { Ended: true } });
        Assert.IsType<StoreDoc<MembershipJoin>>(record);
        Assert.True(saga.IsCompleted());
    }

    [Fact]
    public void ANameIsCheckedBeforeAnythingIsStoredAndARetryMustMatch()
    {
        Assert.Equal("Ben", Join.DisplayName);
        Assert.Throws<InvalidCommandException>(() => Join with { DisplayName = MembershipJoin.Create(Join.Root, "Acme", Join.Membership,
            new(Join.Identity), new(Join.Inviter), " ").DisplayName });
        Assert.True((Join with { Status = JoinStatus.Completed }).IsRetryOf(Join));
        Assert.False(Join.IsRetryOf(Join with { Identity = Guid.NewGuid() }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyAStalledJoinSendsItsStepAgain(bool stalled)
    {
        var saga = new JoiningSaga { Id = Join.Id, Join = Join, Stage = JoinStage.IdentityReserved, Stalled = stalled };
        Assert.Equal(stalled ? 1 : 0, saga.Handle(new ResumeJoin(Join.Id)).Item2.Count);
        // A second resume finds the step in flight.
        Assert.Empty(saga.Handle(new ResumeJoin(Join.Id)).Item2);
    }
}
