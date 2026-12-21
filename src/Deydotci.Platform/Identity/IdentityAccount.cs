using System.Security.Cryptography;
using System.Text.Json.Serialization;
using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Identity;

/// <summary>
/// The control plane's record of one global identity. It is shared across tenants and carries no permissions,
/// employee data or memberships, so nothing rewrites it when the identity joins an organisation.
/// Verified OIDC bindings replace the development sign-in in a later milestone.
/// </summary>
public record IdentityAccount(Guid Id, string DisplayName)
{
    public IdentityId Identity => new(Id);
}

/// <summary>
/// The link from one identity to its membership in one root organisation. Each link is its own document, keyed by
/// <see cref="KeyOf"/>, so joins to two organisations write two documents and can't overwrite each other.
/// </summary>
/// <remarks>
/// The join contract: joining is idempotent for the same membership. A second join of the same identity to the same
/// organisation with another membership is rejected. Two concurrent first joins insert the same key, so the second
/// fails at commit instead of silently replacing the first.
/// </remarks>
public record IdentityMembership(Guid Id, Guid IdentityKey, Guid OrganisationKey, Guid MembershipKey, string OrganisationName)
{
    [JsonIgnore] public IdentityId Identity => new(IdentityKey);
    [JsonIgnore] public RootOrganisationId Organisation => new(OrganisationKey);
    [JsonIgnore] public MembershipId Membership => new(MembershipKey);

    /// <summary>A stable key for one identity in one organisation, derived from both IDs.</summary>
    public static Guid KeyOf(IdentityId identity, RootOrganisationId organisation)
    {
        Span<byte> input = stackalloc byte[32];
        identity.Value.TryWriteBytes(input[..16]);
        organisation.Value.TryWriteBytes(input[16..]);
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(input, hash);
        return new Guid(hash[..16]);
    }

    /// <summary>
    /// Decides a join. It returns the link to insert, or nothing when the same membership already joined.
    /// </summary>
    public static IdentityMembership? DecideJoin(IdentityMembership? existing, IdentityId identity,
        RootOrganisationId organisation, MembershipId membership, string organisationName)
    {
        if (existing is null)
            return new(KeyOf(identity, organisation), identity.Value, organisation.Value, membership.Value, organisationName);
        if (existing.Membership == membership) return null;
        throw new InvalidCommandException("The identity is already a member of this organisation.");
    }
}
