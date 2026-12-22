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
}
