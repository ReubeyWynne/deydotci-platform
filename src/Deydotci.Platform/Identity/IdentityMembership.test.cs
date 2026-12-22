using Deydotci.Platform.Shared;
using Xunit;

namespace Deydotci.Platform.Identity;

public class IdentityMembershipTests
{
    [Fact]
    public void JoinIsIdempotentForTheSameMembershipAndRejectsAnother()
    {
        var identity = IdentityId.New();
        var organisation = RootOrganisationId.New();
        var membership = MembershipId.New();

        var reserved = IdentityMembership.DecideReserve(null, identity, organisation, membership, "Acme");
        Assert.NotNull(reserved);
        Assert.False(reserved.Confirmed);
        Assert.Equal(IdentityMembership.KeyOf(identity, organisation), reserved.Id);
        Assert.Null(IdentityMembership.DecideReserve(reserved, identity, organisation, membership, "Acme"));
        Assert.Throws<InvalidCommandException>(() =>
            IdentityMembership.DecideReserve(reserved, identity, organisation, MembershipId.New(), "Acme"));

        var confirmed = IdentityMembership.DecideConfirm(reserved, identity, organisation, membership, "Acme");
        Assert.True(confirmed!.Confirmed);
        Assert.Null(IdentityMembership.DecideConfirm(confirmed, identity, organisation, membership, "Acme"));
        Assert.Throws<InvalidCommandException>(() =>
            IdentityMembership.DecideConfirm(confirmed, identity, organisation, MembershipId.New(), "Acme"));
        Assert.True(IdentityMembership.DecideConfirm(null, identity, organisation, membership, "Acme")!.Confirmed);
    }

    [Fact]
    public void EachOrganisationHasItsOwnKey()
    {
        var identity = IdentityId.New();
        Assert.NotEqual(IdentityMembership.KeyOf(identity, RootOrganisationId.New()), IdentityMembership.KeyOf(identity, RootOrganisationId.New()));
    }

    [Fact]
    public void AnEndedLinkCanBeReplacedByANewMembershipOnly()
    {
        var identity = IdentityId.New();
        var organisation = RootOrganisationId.New();
        var first = MembershipId.New();
        var confirmed = IdentityMembership.DecideConfirm(null, identity, organisation, first, "Acme")!;

        Assert.Null(IdentityMembership.DecideEnd(null, first));
        Assert.Null(IdentityMembership.DecideEnd(confirmed, MembershipId.New()));
        var ended = IdentityMembership.DecideEnd(confirmed, first)!;
        Assert.Null(IdentityMembership.DecideEnd(ended, first));
        Assert.Throws<InvalidCommandException>(() => IdentityMembership.DecideReserve(ended, identity, organisation, first, "Acme"));

        var second = MembershipId.New();
        var reserved = IdentityMembership.DecideReserve(ended, identity, organisation, second, "Acme")!;
        Assert.Equal((ended.Id, second, false, false), (reserved.Id, reserved.Membership, reserved.Confirmed, reserved.Ended));
    }

    [Fact]
    public void AClosedMembershipNeverReservesAgainWhateverCameAfterIt()
    {
        var (identity, organisation) = (IdentityId.New(), RootOrganisationId.New());
        var (a, b, c) = (MembershipId.New(), MembershipId.New(), MembershipId.New());
        IdentityMembership? Reserve(IdentityMembership? link, MembershipId membership) =>
            IdentityMembership.DecideReserve(link, identity, organisation, membership, "Acme");
        IdentityMembership JoinAndEnd(IdentityMembership? link, MembershipId membership) => IdentityMembership.DecideEnd(
            IdentityMembership.DecideConfirm(Reserve(link, membership), identity, organisation, membership, "Acme"), membership)!;

        var ended = JoinAndEnd(JoinAndEnd(null, a), b);
        Assert.Throws<InvalidCommandException>(() => Reserve(ended, a));
        Assert.Throws<InvalidCommandException>(() => Reserve(ended, b));
        Assert.Throws<InvalidCommandException>(() => IdentityMembership.DecideConfirm(ended, identity, organisation, a, "Acme"));
        Assert.Equal(c, Reserve(ended, c)!.Membership);
    }

    [Fact]
    public void ReleaseEndsOnlyItsOwnPendingReservation()
    {
        var (identity, organisation) = (IdentityId.New(), RootOrganisationId.New());
        var (a, b) = (MembershipId.New(), MembershipId.New());
        var pending = IdentityMembership.DecideReserve(null, identity, organisation, a, "Acme")!;

        var released = IdentityMembership.DecideRelease(pending, a)!;
        Assert.True(released.Ended);
        Assert.Null(IdentityMembership.DecideRelease(released, a));
        Assert.Throws<InvalidCommandException>(() => IdentityMembership.DecideReserve(released, identity, organisation, a, "Acme"));

        // A rejected join closes its own ID, and leaves the reservation of another join as it was.
        var other = IdentityMembership.DecideReserve(released, identity, organisation, b, "Acme")!;
        Assert.Null(IdentityMembership.DecideRelease(other, a));
        var closed = IdentityMembership.DecideRelease(pending, b)!;
        Assert.Equal((a, false, false), (closed.Membership, closed.Confirmed, closed.Ended));

        // A confirmed membership ends only through a revocation.
        Assert.Null(IdentityMembership.DecideRelease(pending with { Confirmed = true }, a));
        Assert.Null(IdentityMembership.DecideRelease(null, a));
    }
}
