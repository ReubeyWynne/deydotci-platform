using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Tenancy;
using Wolverine.Marten;
using Wolverine.Persistence;

namespace Deydotci.Platform.Identity;

/// <summary>
/// An open offer of one membership. Whoever holds the secret can accept it once, under the identity that they prove by
/// signing in. The control plane keeps only a hash of the secret, as the document's key.
/// </summary>
/// <remarks>
/// The invitation grants nothing by itself. The inviter is the actor of the join that follows, so the organisation's
/// tenant checks their authority at that moment.
/// </remarks>
public record Invitation(Guid Id, Guid OrganisationKey, string OrganisationName, Guid MembershipKey, Guid InviterKey, string DisplayName,
    DateTimeOffset ExpiresAt, Guid? ClaimedByKey = null)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    [JsonIgnore] public RootOrganisationId Organisation => new(OrganisationKey);
    [JsonIgnore] public MembershipId Membership => new(MembershipKey);
    [JsonIgnore] public MembershipId Inviter => new(InviterKey);

    public static string NewSecret() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    public static Guid KeyOf(string secret) => new(SHA256.HashData(Encoding.UTF8.GetBytes(secret)).AsSpan(..16));

    /// <summary>
    /// Whether the identity may use the invitation now. The identity that claimed it may repeat an interrupted join,
    /// even after the expiry. Nobody else may.
    /// </summary>
    public bool IsOpenTo(IdentityId? identity, DateTimeOffset now) =>
        ClaimedByKey is { } claimed ? identity?.Value == claimed : now < ExpiresAt;

    /// <summary>Claims the invitation for one identity. It returns nothing for a repeat by the same identity.</summary>
    public static Invitation? DecideClaim(Invitation existing, IdentityId identity, DateTimeOffset now)
    {
        if (!existing.IsOpenTo(identity, now))
            throw new InvalidCommandException("This invitation has expired or was already used.");
        return existing.ClaimedByKey is null ? existing with { ClaimedByKey = identity.Value } : null;
    }
}

public record IssueInvitation(Guid Invitation, RootOrganisationId Organisation, string OrganisationName, MembershipId Membership,
    MembershipId Inviter, string DisplayName);

public record ClaimInvitation(Guid Invitation, IdentityId Identity);

/// <summary>Runs against the control plane's store, because the invited person belongs to no tenant yet.</summary>
[MartenStore(typeof(IControlPlaneStore))]
public static class IssueInvitationHandler
{
    public static IMartenOp Handle(IssueInvitation command, TimeProvider clock) =>
        MartenOps.Insert(new Invitation(command.Invitation, command.Organisation.Value, command.OrganisationName, command.Membership.Value,
            command.Inviter.Value, DisplayName.Validate(command.DisplayName), clock.GetUtcNow() + Invitation.Lifetime));
}

/// <summary>
/// Runs against the control plane's store, because the invited person belongs to no tenant yet. The document uses
/// optimistic concurrency, so of two identities that claim one invitation at the same time, only one succeeds.
/// </summary>
[MartenStore(typeof(IControlPlaneStore))]
public static class ClaimInvitationHandler
{
    public static IMartenOp Handle(ClaimInvitation command,
        [Entity(nameof(ClaimInvitation.Invitation), OnMissing = OnMissing.ThrowException)] Invitation invitation, TimeProvider clock) =>
        Invitation.DecideClaim(invitation, command.Identity, clock.GetUtcNow()) is { } claimed
            ? MartenOps.Store(claimed)
            : MartenOps.Nothing();
}
