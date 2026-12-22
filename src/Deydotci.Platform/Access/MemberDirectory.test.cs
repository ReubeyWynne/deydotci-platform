using System;
using System.Linq;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Xunit;

namespace Deydotci.Platform.Access;

/// <summary>A delegate sees only the members and grants within their own scope.</summary>
public class MemberDirectoryTests
{
    private readonly SampleChart sample = new();
    private static DateTimeOffset Now => SampleChart.Start.AddDays(1);

    private static MemberAccess Member(string name) => Unlinked(name).Apply(new MembershipLinked(default, SampleChart.Start));

    /// <summary>A member whose identity link hasn't been confirmed yet, as during an unfinished join.</summary>
    private static MemberAccess Unlinked(string name) =>
        MemberAccess.Create(new MembershipStarted(MembershipId.New(), IdentityId.New(), name, null, SampleChart.Start));

    private static MemberAccess With(MemberAccess member, Role role, AccessScope scope) =>
        member.Apply(new AccessGranted(member.Membership, GrantId.New(), role.Id, scope, new EffectivePeriod(SampleChart.Start), null, SampleChart.Start));

    [Fact]
    public void NorthAdministratorSeesNorthGrantsAndUnassignedMembersOnly()
    {
        var nadia = With(Member("Nadia"), RoleCatalogue.Administrator, AccessScope.Subtree(sample.North));
        var sid = With(Member("Sid"), RoleCatalogue.WorkforceReader, AccessScope.Subtree(sample.South));
        var mia = With(With(Member("Mia"), RoleCatalogue.WorkforceReader, AccessScope.Only(sample.NorthEast)),
            RoleCatalogue.WorkforceEditor, AccessScope.Subtree(sample.South));
        var una = Member("Una");

        var visible = MemberDirectory.Visible(nadia, sample.Chart, [nadia, sid, mia, una], Now);

        Assert.Equal(["Mia", "Una"], visible.Select(m => m.DisplayName));
        var mixed = visible[0];
        var grant = Assert.Single(mixed.Grants);
        Assert.Equal(AccessScope.Only(sample.NorthEast), grant.Grant.Scope);
        Assert.True(grant.Revocable);
        Assert.Empty(visible[1].Grants);
    }

    [Fact]
    public void RootAdministratorSeesEveryOtherMemberAndGrant()
    {
        var ada = With(Member("Ada"), RoleCatalogue.Administrator, AccessScope.Subtree(sample.Root));
        var sid = With(Member("Sid"), RoleCatalogue.WorkforceReader, AccessScope.Subtree(sample.South));
        var mia = With(With(Member("Mia"), RoleCatalogue.WorkforceReader, AccessScope.Only(sample.NorthEast)),
            RoleCatalogue.WorkforceEditor, AccessScope.Subtree(sample.South));

        var visible = MemberDirectory.Visible(ada, sample.Chart, [ada, sid, mia], Now);

        Assert.Equal(["Mia", "Sid"], visible.Select(m => m.DisplayName));
        Assert.Equal(2, visible[0].Grants.Length);
    }

    [Fact]
    public void MemberWhoseJoinIsUnfinishedStaysOutOfTheDirectory()
    {
        var ada = With(Member("Ada"), RoleCatalogue.Administrator, AccessScope.Subtree(sample.Root));
        var una = Unlinked("Una");
        var sid = With(Unlinked("Sid"), RoleCatalogue.WorkforceReader, AccessScope.Subtree(sample.South));

        Assert.Empty(MemberDirectory.Visible(ada, sample.Chart, [ada, una, sid], Now));
    }

    [Fact]
    public void MemberWhoCantDelegateSeesNobody()
    {
        var rob = With(Member("Rob"), RoleCatalogue.WorkforceReader, AccessScope.Subtree(sample.Root));
        Assert.Empty(MemberDirectory.Visible(rob, sample.Chart, [rob, Member("Una")], Now));
    }

    [Fact]
    public void UnknownPermissionKeysFailClosed()
    {
        Assert.False(PermissionKey.TryParse("workforce.delete", out _));
        Assert.False(PermissionKey.TryParse(null, out _));
        Assert.True(PermissionKey.TryParse("workforce.read", out var read));
        Assert.Equal(PermissionKey.WorkforceRead, read);

        var ada = With(Member("Ada"), RoleCatalogue.Administrator, AccessScope.Subtree(sample.Root));
        Assert.False(AccessPolicy.Decide(ada, sample.Chart, default, sample.North, Now).Allowed);
    }
}
