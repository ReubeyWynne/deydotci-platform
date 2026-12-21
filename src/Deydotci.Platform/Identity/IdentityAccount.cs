using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Identity;

public record OrganisationMembership(RootOrganisationId Organisation, MembershipId Membership, string OrganisationName);

/// <summary>
/// The control plane's record of one global identity and the organisations that it belongs to.
/// It is shared across tenants and carries no permissions or employee data.
/// Verified OIDC bindings replace the development sign-in in a later milestone.
/// </summary>
public record IdentityAccount(Guid Id, string DisplayName, OrganisationMembership[] Memberships)
{
    public IdentityId Identity => new(Id);

    public OrganisationMembership? In(RootOrganisationId organisation) =>
        Array.Find(Memberships, m => m.Organisation == organisation);

    public IdentityAccount Join(RootOrganisationId organisation, MembershipId membership, string organisationName) =>
        In(organisation) is not null ? this : this with { Memberships = [.. Memberships, new(organisation, membership, organisationName)] };
}
