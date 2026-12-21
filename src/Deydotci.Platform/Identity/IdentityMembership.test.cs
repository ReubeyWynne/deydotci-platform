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

        var link = IdentityMembership.DecideJoin(null, identity, organisation, membership, "Acme");
        Assert.NotNull(link);
        Assert.Equal(IdentityMembership.KeyOf(identity, organisation), link.Id);
        Assert.Null(IdentityMembership.DecideJoin(link, identity, organisation, membership, "Acme"));
        Assert.Throws<InvalidCommandException>(() =>
            IdentityMembership.DecideJoin(link, identity, organisation, MembershipId.New(), "Acme"));
    }

    [Fact]
    public void EachOrganisationHasItsOwnKey()
    {
        var identity = IdentityId.New();
        Assert.NotEqual(IdentityMembership.KeyOf(identity, RootOrganisationId.New()), IdentityMembership.KeyOf(identity, RootOrganisationId.New()));
    }
}
