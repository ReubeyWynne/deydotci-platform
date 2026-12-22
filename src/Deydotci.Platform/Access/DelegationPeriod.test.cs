using System;
using System.Linq;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Xunit;

namespace Deydotci.Platform.Access;

/// <summary>Board examples for the lifetime rule: delegated access stays inside the delegate's own continuous cover.</summary>
public class DelegationPeriodTests
{
    private readonly SampleChart sample = new();
    private static DateTimeOffset Now => SampleChart.Start.AddDays(1);
    private static DateTimeOffset End => Now.AddDays(30);

    private static MemberAccess Member(string name) =>
        MemberAccess.Create(new MembershipStarted(MembershipId.New(), IdentityId.New(), name, null, SampleChart.Start));

    private static MemberAccess With(MemberAccess member, Role role, AccessScope scope, EffectivePeriod period) =>
        member.Apply(new AccessGranted(member.Membership, GrantId.New(), role.Id, scope, period, null, SampleChart.Start));

    /// <summary>A temporary administrator of North, until <see cref="End"/>.</summary>
    private MemberAccess TemporaryAdministrator() =>
        With(Member("Tia"), RoleCatalogue.Administrator, AccessScope.Subtree(sample.North), new(SampleChart.Start, End));

    private GrantAccess Request(MemberAccess actor, MemberAccess target, DateTimeOffset? from = null, DateTimeOffset? until = null) =>
        new(sample.Organisation, actor.Membership, target.Membership, GrantId.New(), RoleCatalogue.WorkforceReader.Id,
            AccessScope.Subtree(sample.North), from, until);

    [Fact]
    public void EmptyEndInheritsTheDelegatesEnd()
    {
        var admin = TemporaryAdministrator();
        var granted = Delegation.Grant(Request(admin, Member("Rob")), admin, sample.Chart, Member("Rob"), Now);
        Assert.Equal(new EffectivePeriod(Now, End), granted.Period);
    }

    [Fact]
    public void EndOnTheDelegatesEndIsAllowed()
    {
        var admin = TemporaryAdministrator();
        var rob = Member("Rob");
        Assert.Equal(End, Delegation.Grant(Request(admin, rob, until: End), admin, sample.Chart, rob, Now).Period.Until);
    }

    [Fact]
    public void EndAfterTheDelegatesEndIsRejected()
    {
        var admin = TemporaryAdministrator();
        var rob = Member("Rob");
        Assert.Throws<AccessDeniedException>(() =>
            Delegation.Grant(Request(admin, rob, until: End.AddTicks(1)), admin, sample.Chart, rob, Now));
    }

    [Fact]
    public void LaterStartIsAllowedInsideTheCoverAndRejectedOutsideIt()
    {
        var admin = TemporaryAdministrator();
        var rob = Member("Rob");
        var later = Delegation.Grant(Request(admin, rob, from: Now.AddDays(7)), admin, sample.Chart, rob, Now);
        Assert.Equal(new EffectivePeriod(Now.AddDays(7), End), later.Period);

        Assert.Throws<AccessDeniedException>(() =>
            Delegation.Grant(Request(admin, rob, from: End), admin, sample.Chart, rob, Now));
    }

    [Fact]
    public void StartInThePastIsRejected()
    {
        var admin = TemporaryAdministrator();
        var rob = Member("Rob");
        Assert.Throws<InvalidCommandException>(() =>
            Delegation.Grant(Request(admin, rob, from: Now.AddTicks(-1)), admin, sample.Chart, rob, Now));
    }

    [Fact]
    public void GapInTheDelegatesCoverEndsTheGrantAtTheGap()
    {
        // Tia administers North until End, and again from a week after End, with no planned end.
        var admin = With(TemporaryAdministrator(), RoleCatalogue.Administrator, AccessScope.Subtree(sample.North), new(End.AddDays(7)));
        var rob = Member("Rob");

        Assert.Throws<AccessDeniedException>(() =>
            Delegation.Grant(Request(admin, rob, until: End.AddDays(8)), admin, sample.Chart, rob, Now));
        Assert.Equal(End, Delegation.Grant(Request(admin, rob), admin, sample.Chart, rob, Now).Period.Until);
    }

    [Fact]
    public void BackToBackGrantsCoverWithoutAGap()
    {
        var admin = With(TemporaryAdministrator(), RoleCatalogue.Administrator, AccessScope.Subtree(sample.Root), new(End));
        var rob = Member("Rob");
        Assert.Null(Delegation.Grant(Request(admin, rob), admin, sample.Chart, rob, Now).Period.Until);
    }

    [Fact]
    public void EmptyEndFollowsTheAuthorityForTheChosenScope()
    {
        // Tia administers South with no planned end, and North only until End.
        var admin = With(TemporaryAdministrator(), RoleCatalogue.Administrator, AccessScope.Subtree(sample.South), new(SampleChart.Start));
        var rob = Member("Rob");
        Assert.Equal(End, Delegation.Grant(Request(admin, rob), admin, sample.Chart, rob, Now).Period.Until);
        var south = Request(admin, rob) with { Scope = AccessScope.Subtree(sample.South) };
        Assert.Null(Delegation.Grant(south, admin, sample.Chart, rob, Now).Period.Until);
    }

    [Fact]
    public void AuthorityThatStartsLaterCantBeUsedEarly()
    {
        // Tia administers South now, and North only from next month.
        var admin = With(Member("Tia"), RoleCatalogue.Administrator, AccessScope.Subtree(sample.South), new(SampleChart.Start));
        admin = With(admin, RoleCatalogue.Administrator, AccessScope.Subtree(sample.North), new(Now.AddDays(31)));
        var rob = Member("Rob");
        Assert.Throws<AccessDeniedException>(() =>
            Delegation.Grant(Request(admin, rob, from: Now.AddDays(40)), admin, sample.Chart, rob, Now));
        Assert.Throws<AccessDeniedException>(() =>
            Delegation.Grant(Request(admin, rob), admin, sample.Chart, rob, Now));
    }
}
