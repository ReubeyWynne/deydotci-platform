using Deydotci.Platform.Access;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Marten;
using Wolverine.Marten;
using Wolverine.Persistence.EventSourcing;

namespace Deydotci.Platform.Onboarding;

public static class ProvisionOrganisationHandler
{
    public static async Task<(OrganisationChart?, IdentityAccount?)> LoadAsync(ProvisionOrganisation command, IDocumentSession session, CancellationToken cancellation)
    {
        if (AccessContext.TenantOf(session) != command.Organisation)
            throw new InvalidCommandException("Provision an organisation within its own tenant.");
        return (await session.Events.FetchLatest<OrganisationChart>(command.Organisation.Value, cancellation),
                await session.LoadAsync<IdentityAccount>(command.Founder.Value, cancellation));
    }

    [Emits(typeof(OrganisationProvisioned), typeof(MembershipStarted), typeof(AccessGranted))]
    public static IEnumerable<IMartenOp> Handle(ProvisionOrganisation command, OrganisationChart? existing, IdentityAccount? founder, TimeProvider clock)
    {
        // A retry after a commit finds the organisation and the founder's membership, and changes nothing.
        if (existing is not null)
        {
            if (founder?.In(command.Organisation)?.Membership == command.FounderMembership) yield break;
            throw new InvalidCommandException("The organisation already exists.");
        }

        var name = command.Name.Trim();
        var founderName = command.FounderName.Trim();
        if (name.Length is 0 or > 80 || founderName.Length is 0 or > 80)
            throw new InvalidCommandException("Names must have 1 to 80 characters.");

        var now = clock.GetUtcNow();
        yield return MartenOps.StartStream<OrganisationChart>(command.Organisation.Value,
            new OrganisationProvisioned(command.Organisation, name, command.RootUnit, now));
        yield return MartenOps.StartStream<MemberAccess>(command.FounderMembership.Value,
            new MembershipStarted(command.FounderMembership, command.Founder, founderName, null, now),
            new AccessGranted(command.FounderMembership, command.FounderGrant, RoleCatalogue.Administrator.Id,
                AccessScope.Subtree(command.RootUnit), new EffectivePeriod(now), null, now));
        founder ??= new IdentityAccount(command.Founder.Value, founderName, []);
        yield return MartenOps.Store(founder.Join(command.Organisation, command.FounderMembership, name));
    }
}

public static class AddUnitHandler
{
    public static Task<AccessContext> LoadAsync(AddUnit command, IDocumentSession session, CancellationToken cancellation) =>
        AccessContext.LoadAsync(session, command.Actor, cancellation);

    [Emits(typeof(UnitAdded))]
    public static IMartenOp Handle(AddUnit command, AccessContext context, TimeProvider clock)
    {
        var now = clock.GetUtcNow();
        context.Decide(Permissions.OrganisationManage, command.Parent, now).ThrowIfDenied();
        var added = context.Chart.DecideAddUnit(command.Unit, command.Parent, command.Name, now);
        return StreamAppend.After(context.Chart.Id, context.Chart.Version, added);
    }
}
