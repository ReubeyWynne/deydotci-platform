using Deydotci.Platform.Access;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Organisations;
using Marten;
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

    [Emits(typeof(OrganisationProvisioned), typeof(MembershipStarted), typeof(AccessGranted))]
    public static IEnumerable<IMartenOp> Handle(ProvisionOrganisation command,
        [ReadModel(nameof(ProvisionOrganisation.Organisation), Required = false)] OrganisationChart? existing,
        [Entity(nameof(ProvisionOrganisation.Founder), Required = false)] IdentityAccount? founder,
        [Entity(nameof(ProvisionOrganisation.FounderLink), Required = false)] IdentityMembership? founderLink,
        TimeProvider clock)
    {
        if (Provisioning.Decide(command, existing, founderLink, clock.GetUtcNow()) is not { } provisioned) yield break;

        yield return MartenOps.StartStream<OrganisationChart>(command.Organisation.Value, provisioned.Organisation);
        yield return MartenOps.StartStream<MemberAccess>(command.FounderMembership.Value, provisioned.Founder, provisioned.Grant);
        if (founder is null) yield return MartenOps.Insert(new IdentityAccount(command.Founder.Value, provisioned.Founder.DisplayName));
        if (IdentityMembership.DecideJoin(founderLink, command.Founder, command.Organisation, command.FounderMembership,
                provisioned.Organisation.Name) is { } join)
            yield return MartenOps.Insert(join);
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
