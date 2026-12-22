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
}
