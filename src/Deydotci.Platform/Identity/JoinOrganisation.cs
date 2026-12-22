using Deydotci.Platform.Shared;
using Deydotci.Platform.Tenancy;
using Wolverine.Marten;
using Wolverine.Persistence;

namespace Deydotci.Platform.Identity;

/// <summary>
/// Claims an identity and organisation pair for one membership, before the membership stream starts.
/// </summary>
public record ReserveMembership(IdentityId Identity, RootOrganisationId Organisation, MembershipId Membership, string OrganisationName)
{
    public Guid Link => IdentityMembership.KeyOf(Identity, Organisation);
}

/// <summary>
/// Confirms an identity's link to its membership of one root organisation. The caller sends it after the membership stream exists, with the same IDs on every retry.
/// </summary>
public record JoinOrganisation(IdentityId Identity, RootOrganisationId Organisation, MembershipId Membership,
    string OrganisationName)
{
    public Guid Link => IdentityMembership.KeyOf(Identity, Organisation);
}

/// <summary>Ends an identity's link after its membership was revoked in the organisation's tenant.</summary>
public record EndIdentityMembership(IdentityId Identity, RootOrganisationId Organisation, MembershipId Membership)
{
    public Guid Link => IdentityMembership.KeyOf(Identity, Organisation);
}

/// <summary>Runs against the control plane's store, because identities belong to no tenant.</summary>
[MartenStore(typeof(IControlPlaneStore))]
public static class ReserveMembershipHandler
{
    public static IMartenOp Handle(ReserveMembership command,
        [Entity(nameof(ReserveMembership.Link), Required = false)] IdentityMembership? link) =>
        IdentityMembership.DecideReserve(link, command.Identity, command.Organisation, command.Membership, command.OrganisationName) is { } reserved
            ? link is null ? MartenOps.Insert(reserved) : MartenOps.Store(reserved)
            : MartenOps.Nothing();
}

/// <summary>Runs against the control plane's store, because identities belong to no tenant.</summary>
[MartenStore(typeof(IControlPlaneStore))]
public static class JoinOrganisationHandler
{
    public static IMartenOp Handle(JoinOrganisation command,
        [Entity(nameof(JoinOrganisation.Link), Required = false)] IdentityMembership? link) =>
        IdentityMembership.DecideConfirm(link, command.Identity, command.Organisation, command.Membership, command.OrganisationName) is { } confirmed
            ? link is null ? MartenOps.Insert(confirmed) : MartenOps.Store(confirmed)
            : MartenOps.Nothing();
}

/// <summary>Runs against the control plane's store, because identities belong to no tenant.</summary>
[MartenStore(typeof(IControlPlaneStore))]
public static class EndIdentityMembershipHandler
{
    public static IMartenOp Handle(EndIdentityMembership command,
        [Entity(nameof(EndIdentityMembership.Link), Required = false)] IdentityMembership? link) =>
        IdentityMembership.DecideEnd(link, command.Membership) is { } ended ? MartenOps.Store(ended) : MartenOps.Nothing();
}
