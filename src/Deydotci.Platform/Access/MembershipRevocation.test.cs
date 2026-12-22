using System;
using System.Linq;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Xunit;

namespace Deydotci.Platform.Access;

public class MembershipRevocationTests
{
    private readonly SampleChart sample = new();
    private static readonly DateTimeOffset Now = SampleChart.Start.AddDays(1);

    private OrganisationChart Chart => sample.Chart;

    private static MemberAccess Member(string name, params AccessScope[] scopes)
    {
        var id = MembershipId.New();
        return scopes.Aggregate(
            MemberAccess.Create(new(id, IdentityId.New(), name, null, SampleChart.Start)).Apply(new MembershipLinked(id, SampleChart.Start)),
            (member, scope) => member.Apply(new AccessGranted(id, GrantId.New(), RoleCatalogue.Administrator.Id, scope,
                new EffectivePeriod(SampleChart.Start), null, SampleChart.Start)));
    }

    [Fact]
    [Verifies(typeof(Delegation), nameof(Delegation.RevokeMembership)), Verifies(typeof(MemberAccess), nameof(MemberAccess.Apply))]
    public void AnEndedMembershipHoldsNoAccessAndCannotReceiveAny()
    {
        var ada = Member("Ada", AccessScope.Subtree(sample.Root));
        var ben = Member("Ben", AccessScope.Subtree(sample.North));

        var ended = ben.Apply(Delegation.RevokeMembership(ada, Chart, ben, Now)!);

        Assert.True(ended.Ended);
        Assert.False(AccessPolicy.Decide(ended, Chart, PermissionKey.WorkforceRead, sample.North, Now).Allowed);
        Assert.Empty(MemberDirectory.Visible(ada, Chart, [ended], Now));
        Assert.Null(Delegation.RevokeMembership(ada, Chart, ended, Now));
        Assert.Throws<InvalidCommandException>(() => Delegation.Grant(new(sample.Organisation, ada.Id, ended.Id, GrantId.New(),
            RoleCatalogue.WorkforceReader.Id, AccessScope.Subtree(sample.North)), ada, Chart, ended, Now));
    }

    [Fact]
    [Verifies(typeof(Delegation), nameof(Delegation.CanEndMemberships))]
    public void OnlyAnAdministratorOfTheWholeOrganisationEndsMembershipsAndNeverTheirOwn()
    {
        var ada = Member("Ada", AccessScope.Subtree(sample.Root));
        var ben = Member("Ben");
        foreach (var narrower in new[] { AccessScope.Subtree(sample.North), AccessScope.Only(sample.Root) })
            Assert.Throws<AccessDeniedException>(() => Delegation.RevokeMembership(Member("Nadia", narrower), Chart, ben, Now));
        Assert.Throws<AccessDeniedException>(() => Delegation.RevokeMembership(ada, Chart, ada, Now));
    }

    [Fact]
    [Verifies(typeof(Delegation), nameof(Delegation.AddMember)), Verifies(typeof(MembershipDecision))]
    public void TheFirstAnswerToANewMembershipIsFinal()
    {
        var (able, unable) = (Member("Ada", AccessScope.Subtree(sample.Root)), Member("Nadia"));
        var command = new AddMember(sample.Organisation, able.Id, MembershipId.New(), IdentityId.New(), "Ben");

        var refused = Delegation.AddMember(command, unable, null, null, Now);
        Assert.Equal((false, true, null), (refused.Decision.Started, refused.IsNew, refused.Fact));
        var late = Delegation.AddMember(command, able, null, refused.Decision, Now);
        Assert.Equal((refused.Decision, false, null), (late.Decision, late.IsNew, late.Fact));

        var started = Delegation.AddMember(command, able, null, null, Now);
        Assert.True(started is { Decision.Started: true, IsNew: true, Fact: not null });
        var ben = MemberAccess.Create(started.Fact);
        var repeated = Delegation.AddMember(command, unable, ben, started.Decision, Now);
        Assert.True(repeated is { Decision.Started: true, IsNew: false, Fact: null });
        Assert.False(Delegation.AddMember(command with { Identity = IdentityId.New() }, able, ben, started.Decision, Now).Decision.Started);
        Assert.False(Delegation.AddMember(command, able, ben with { Ended = true }, started.Decision, Now).Decision.Started);
    }
}
