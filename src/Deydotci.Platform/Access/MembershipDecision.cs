using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Access;

/// <summary>
/// The tenant's one answer to whether a membership may start, keyed by the membership ID. Whoever answers first inserts
/// it in the same transaction as the membership's first event. A competing or late delivery of the same command then
/// fails to insert its own answer, reads this one and returns it, so a refused membership can never start later.
/// </summary>
/// <param name="Refusal">Why the membership can't start, for the person who is joining. Null when it started.</param>
public record MembershipDecision(MembershipId Id, string? Refusal)
{
    public const string InviterLostAuthority = "The person who invited you can't add members any more. Ask for a new invitation.";

    public bool Started => Refusal is null;
}

/// <summary>What one delivery of the command commits: the answer to return, whether it is new, and the first event.</summary>
public record MembershipOutcome(MembershipDecision Decision, bool IsNew, MembershipStarted? Fact = null);
