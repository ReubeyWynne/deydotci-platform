using Deydotci.Platform.Shared;
using Deydotci.Platform.Tenancy;
using Wolverine.Marten;
using Wolverine.Persistence;

namespace Deydotci.Platform.Identity;

/// <summary>
/// Links an identity to its membership of one root organisation, and creates the identity's account when it is new.
/// The caller sends it after the membership stream exists, with the same IDs on every retry.
/// </summary>
public record JoinOrganisation(IdentityId Identity, string DisplayName, RootOrganisationId Organisation, MembershipId Membership,
    string OrganisationName)
{
    public Guid Link => IdentityMembership.KeyOf(Identity, Organisation);
}

/// <summary>Runs against the control plane's store, because identities belong to no tenant.</summary>
[MartenStore(typeof(IControlPlaneStore))]
public static class JoinOrganisationHandler
{
    public static IEnumerable<IMartenOp> Handle(JoinOrganisation command,
        [Entity(nameof(JoinOrganisation.Identity), Required = false)] IdentityAccount? account,
        [Entity(nameof(JoinOrganisation.Link), Required = false)] IdentityMembership? link)
    {
        if (account is null) yield return MartenOps.Insert(new IdentityAccount(command.Identity.Value, command.DisplayName.Trim()));
        if (IdentityMembership.DecideJoin(link, command.Identity, command.Organisation, command.Membership, command.OrganisationName) is { } join)
            yield return MartenOps.Insert(join);
    }
}
