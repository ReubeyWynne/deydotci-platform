using System.Security.Cryptography;
using System.Text.Json.Serialization;
using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Identity;

/// <summary>
/// The control plane's record of one global identity. It is shared across tenants and carries no permissions,
/// employee data or memberships, so nothing rewrites it when the identity joins an organisation.
/// Each sign-in that proves it is a <see cref="ProviderBinding"/> of its own.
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
/// The join contract has two steps. <see cref="DecideReserve"/> claims the identity and organisation pair for one
/// membership before the membership stream starts. <see cref="DecideConfirm"/> confirms it once the stream exists.
/// Both are idempotent for the same membership and reject another membership. Two concurrent reservations insert
/// the same key, or replace the same version of it, so the second fails at commit, before it can write anything to the tenant.
/// Only a confirmed link lets the identity open the organisation. A membership that ended, or whose join was rejected, is closed: its ID stays
/// in <see cref="Closed"/> and can never reserve the pair again, so an old invitation or a delayed message can't block
/// a newer join.
/// </remarks>
public record IdentityMembership(Guid Id, Guid IdentityKey, Guid OrganisationKey, Guid MembershipKey, string OrganisationName,
    bool Confirmed = false, bool Ended = false, Guid[]? Closed = null)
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
    /// Reserves the pair for a membership. It returns the pending link to store, or nothing for a repeat. A new
    /// membership can replace one that has ended, so a person can join again.
    /// </summary>
    public static IdentityMembership? DecideReserve(IdentityMembership? existing, IdentityId identity,
        RootOrganisationId organisation, MembershipId membership, string organisationName)
    {
        if (existing?.IsClosed(membership) == true)
            throw new InvalidCommandException("This membership has ended. Ask for a new invitation.");
        if (existing is null or { Ended: true })
            return new(KeyOf(identity, organisation), identity.Value, organisation.Value, membership.Value, organisationName, Closed: existing?.Closed);
        return existing.Membership == membership
            ? null
            : throw new InvalidCommandException("The identity is already a member of this organisation.");
    }

    /// <summary>
    /// Confirms the link for a membership whose stream exists. It returns the link to store, or nothing when it is
    /// already confirmed. A founder has no reservation, because their organisation is new, so a missing link is
    /// created confirmed. Any other membership must hold the reservation.
    /// </summary>
    public static IdentityMembership? DecideConfirm(IdentityMembership? existing, IdentityId identity,
        RootOrganisationId organisation, MembershipId membership, string organisationName)
    {
        if (existing is null)
            return DecideReserve(null, identity, organisation, membership, organisationName)! with { Confirmed = true };
        if (existing.Ended || existing.Membership != membership)
            throw new InvalidCommandException("The membership doesn't hold this identity's place in the organisation.");
        return existing.Confirmed ? null : existing with { Confirmed = true };
    }

    /// <summary>Ends the link of a revoked membership. It returns nothing for a repeat or for another membership.</summary>
    public static IdentityMembership? DecideEnd(IdentityMembership? existing, MembershipId membership) =>
        existing is null || existing.Ended || existing.Membership != membership ? null : existing.Close(membership) with { Ended = true };

    /// <summary>
    /// Closes a membership whose join was rejected before it existed. It ends the link only when this membership holds
    /// it as a pending reservation. Another membership's link keeps its state. It returns nothing when there is nothing
    /// to change, or when the link is already confirmed.
    /// </summary>
    public static IdentityMembership? DecideRelease(IdentityMembership? existing, MembershipId membership)
    {
        if (existing is null || existing.IsClosed(membership)) return null;
        if (existing.Membership != membership) return existing.Close(membership);
        return existing.Confirmed ? null : existing.Close(membership) with { Ended = true };
    }

    // An ended link closes its own membership, whether or not the list names it.
    private bool IsClosed(MembershipId membership) =>
        Ended && Membership == membership || Closed?.Contains(membership.Value) == true;

    private IdentityMembership Close(MembershipId membership) => this with { Closed = [.. Closed ?? [], membership.Value] };
}
