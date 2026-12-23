using Deydotci.Platform.Access;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Organisations;
using Marten;
using Wolverine;
using Wolverine.Marten;
using Wolverine.Persistence;
using Wolverine.Persistence.EventSourcing;
using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Onboarding;

public static class ProvisionOrganisationHandler
{
    /// <summary>The organisation's own stream must live in its own tenant.</summary>
    public static void Before(ProvisionOrganisation command, IDocumentSession session)
    {
        if (session.TenantId != command.Organisation.ToTenantId())
            throw new InvalidCommandException("Provision an organisation within its own tenant.");
    }

    [Emits(typeof(OrganisationProvisioned), typeof(SignInPolicyChanged), typeof(MembershipStarted), typeof(AccessGranted))]
    public static IEnumerable<IMartenOp> Handle(ProvisionOrganisation command,
        [ReadModel(nameof(ProvisionOrganisation.Organisation), Required = false)] OrganisationChart? existing,
        [ReadModel(nameof(ProvisionOrganisation.FounderMembership), Required = false)] MemberAccess? founder,
        TimeProvider clock)
    {
        if (Provisioning.Decide(command, existing, founder, clock.GetUtcNow()) is not { } provisioned) yield break;
        yield return MartenOps.StartStream<OrganisationChart>(command.Organisation.Value,
            provisioned.Policy is { } policy ? [provisioned.Organisation, policy] : [provisioned.Organisation]);
        yield return MartenOps.StartStream<MemberAccess>(command.FounderMembership.Value, provisioned.Founder, provisioned.Grant);
    }
}

public static class AddUnitHandler
{
    public static UnitAdded Handle(AddUnit command,
        [WriteModel(nameof(AddUnit.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(AddUnit.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        TimeProvider clock)
    {
        var now = clock.GetUtcNow();
        new AccessContext(chart, actor).Decide(PermissionKey.OrganisationManage, command.Parent, now).ThrowIfDenied();
        return chart.DecideAddUnit(command.Unit, command.Parent, command.Name, now);
    }
}

public static class AddEmployerHandler
{
    public static EmployerAdded Handle(AddEmployer command,
        [WriteModel(nameof(AddEmployer.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(AddEmployer.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        TimeProvider clock)
    {
        var now = clock.GetUtcNow();
        new AccessContext(chart, actor).Decide(PermissionKey.OrganisationManage, chart.Root.Id, now).ThrowIfDenied();
        return chart.DecideAddEmployer(command.Employer, command.Name, now);
    }
}

public static class SetSignInPolicyHandler
{
    public static SignInPolicyChanged Handle(SetSignInPolicy command,
        [WriteModel(nameof(SetSignInPolicy.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(SetSignInPolicy.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        IdentityProviders providers, TimeProvider clock)
    {
        var now = clock.GetUtcNow();
        new AccessContext(chart, actor).Decide(PermissionKey.OrganisationManage, chart.Root.Id, now).ThrowIfDenied();
        var policy = SignInPolicy.Create(command.Providers, command.MaxAgeMinutes,
            [.. providers.ChoicesFor(chart.SignIn, command.Linked).Select(provider => provider.Key)]);
        return OrganisationChart.DecideSignInPolicy(policy, command.Session, now);
    }
}

/// <summary>
/// Ends the membership in the tenant, then ends the identity's link in the control plane. The second step is a durable
/// message that commits with the event. A repeat sends it again, and ending a link twice changes nothing.
/// </summary>
public static class RevokeMembershipHandler
{
    [Emits(typeof(MembershipRevoked))]
    public static (Events, OutgoingMessages) Handle(RevokeMembership command,
        [ReadModel(nameof(RevokeMembership.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(RevokeMembership.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        [WriteModel(nameof(RevokeMembership.Member), OnMissing = OnMissing.ThrowException)] MemberAccess member,
        TimeProvider clock)
    {
        Events facts = [];
        if (Delegation.RevokeMembership(actor, chart, member, clock.GetUtcNow()) is { } revoked) facts.Add(revoked);
        return (facts, [new EndIdentityMembership(member.Identity, command.Organisation, member.Membership)]);
    }
}
