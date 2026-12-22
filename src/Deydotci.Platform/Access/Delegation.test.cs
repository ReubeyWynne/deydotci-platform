using System;
using System.Linq;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Xunit;

namespace Deydotci.Platform.Access;

/// <summary>The board examples for delegating access to one subtree, as pure checks.</summary>
public class DelegationTests
{
    private readonly SampleChart sample = new();
    private static DateTimeOffset Now => SampleChart.Start.AddDays(1);

    private static MemberAccess Member(string name) =>
        MemberAccess.Create(new MembershipStarted(MembershipId.New(), IdentityId.New(), name, null, SampleChart.Start));

    private static MemberAccess Granted(MemberAccess member, Role role, AccessScope scope, out GrantId grant)
    {
        grant = GrantId.New();
        return member.Apply(new AccessGranted(member.Membership, grant, role.Id, scope,
            new EffectivePeriod(SampleChart.Start), null, SampleChart.Start));
    }

    /// <summary>An administrator who can delegate within North only.</summary>
    private MemberAccess NorthAdministrator() =>
        Granted(Member("Nadia"), RoleCatalogue.Administrator, AccessScope.Subtree(sample.North), out _);

    [Fact]
    public void GrantWithinNorthLetsTheMemberSeeNorthAndItsDescendants()
    {
        var reader = Member("Rob");
        var command = new GrantAccess(sample.Organisation, NorthAdministrator().Membership, reader.Membership, GrantId.New(),
            RoleCatalogue.WorkforceReader.Id, AccessScope.Subtree(sample.North));

        var granted = Delegation.Grant(command, NorthAdministrator(), sample.Chart, reader, Now);
        reader = reader.Apply(granted);

        var visible = AccessPolicy.PermittedUnits(reader, sample.Chart, PermissionKey.WorkforceRead, Now);
        Assert.Equal([sample.North, sample.NorthEast], visible.OrderBy(u => u.Value));
        Assert.True(AccessPolicy.Decide(reader, sample.Chart, PermissionKey.WorkforceRead, sample.NorthEast, Now).Allowed);
    }

    [Fact]
    public void GrantOutsideTheAdministratorsSubtreeIsRejected()
    {
        var reader = Member("Rob");
        var administrator = NorthAdministrator();
        var command = new GrantAccess(sample.Organisation, administrator.Membership, reader.Membership, GrantId.New(),
            RoleCatalogue.WorkforceReader.Id, AccessScope.Subtree(sample.South));

        Assert.Throws<AccessDeniedException>(() => Delegation.Grant(command, administrator, sample.Chart, reader, Now));
    }

    [Fact]
    public void DelegationCantWidenAScopeOrARole()
    {
        var reader = Member("Rob");
        var administrator = NorthAdministrator();
        var wider = new GrantAccess(sample.Organisation, administrator.Membership, reader.Membership, GrantId.New(),
            RoleCatalogue.WorkforceReader.Id, AccessScope.Subtree(sample.Root));
        Assert.Throws<AccessDeniedException>(() => Delegation.Grant(wider, administrator, sample.Chart, reader, Now));

        var editor = Granted(Member("Eve"), RoleCatalogue.WorkforceReader, AccessScope.Subtree(sample.Root), out _);
        var delegating = Granted(editor, RoleCatalogue.Administrator, AccessScope.Only(sample.North), out _);
        var subtree = new GrantAccess(sample.Organisation, delegating.Membership, reader.Membership, GrantId.New(),
            RoleCatalogue.WorkforceReader.Id, AccessScope.Subtree(sample.North));
        Assert.Throws<AccessDeniedException>(() => Delegation.Grant(subtree, delegating, sample.Chart, reader, Now));
    }

    [Fact]
    public void MemberCantGrantAccessToThemselves()
    {
        var administrator = NorthAdministrator();
        var command = new GrantAccess(sample.Organisation, administrator.Membership, administrator.Membership, GrantId.New(),
            RoleCatalogue.WorkforceReader.Id, AccessScope.Only(sample.North));
        Assert.Throws<AccessDeniedException>(() => Delegation.Grant(command, administrator, sample.Chart, administrator, Now));
    }

    [Fact]
    public void RevokedGrantStopsApplyingAtOnce()
    {
        var administrator = NorthAdministrator();
        var reader = Granted(Member("Rob"), RoleCatalogue.WorkforceReader, AccessScope.Subtree(sample.North), out var grant);
        Assert.True(AccessPolicy.Decide(reader, sample.Chart, PermissionKey.WorkforceRead, sample.North, Now).Allowed);

        reader = reader.Apply(Delegation.Revoke(new RevokeAccess(sample.Organisation, administrator.Membership, reader.Membership, grant),
            administrator, sample.Chart, reader, Now));

        Assert.False(AccessPolicy.Decide(reader, sample.Chart, PermissionKey.WorkforceRead, sample.North, Now).Allowed);
        Assert.Empty(AccessPolicy.PermittedUnits(reader, sample.Chart, PermissionKey.WorkforceRead, Now));
        Assert.Throws<InvalidCommandException>(() => Delegation.Revoke(
            new RevokeAccess(sample.Organisation, administrator.Membership, reader.Membership, grant), administrator, sample.Chart, reader, Now));
    }

    [Fact]
    public void AdministratorCantRevokeAGrantOutsideTheirScope()
    {
        var reader = Granted(Member("Rob"), RoleCatalogue.WorkforceReader, AccessScope.Subtree(sample.South), out var grant);
        Assert.Throws<AccessDeniedException>(() => Delegation.Revoke(
            new RevokeAccess(sample.Organisation, NorthAdministrator().Membership, reader.Membership, grant), NorthAdministrator(), sample.Chart, reader, Now));
    }

    [Fact]
    public void ExpiredGrantDoesNotApply()
    {
        var reader = Member("Rob");
        reader = reader.Apply(new AccessGranted(reader.Membership, GrantId.New(), RoleCatalogue.WorkforceReader.Id,
            AccessScope.Subtree(sample.North), new EffectivePeriod(SampleChart.Start, Now), null, SampleChart.Start));
        Assert.True(AccessPolicy.Decide(reader, sample.Chart, PermissionKey.WorkforceRead, sample.North, Now.AddTicks(-1)).Allowed);
        Assert.False(AccessPolicy.Decide(reader, sample.Chart, PermissionKey.WorkforceRead, sample.North, Now).Allowed);
    }

    [Fact]
    public void DecisionExplainsTheGrantAndThePath()
    {
        var reader = Granted(Member("Rob"), RoleCatalogue.WorkforceReader, AccessScope.Subtree(sample.North), out var grant);
        var decision = AccessPolicy.Decide(reader, sample.Chart, PermissionKey.WorkforceRead, sample.NorthEast, Now);
        Assert.Equal(grant, decision.Grant);
        Assert.Equal("Workforce reader on North and the units beneath it, through North › North East.", decision.Explanation);
        Assert.False(AccessPolicy.Decide(reader, sample.Chart, PermissionKey.WorkforceWrite, sample.NorthEast, Now).Allowed);
    }
}
