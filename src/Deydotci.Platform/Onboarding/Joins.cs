using Deydotci.Platform.Identity;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Tenancy;
using Marten;
using Wolverine;

namespace Deydotci.Platform.Onboarding;

/// <summary>How any entry point starts, follows and resumes a join. <see cref="JoiningSaga"/> does the work.</summary>
public sealed class Joins(IControlPlaneStore store, IMessageBus bus, TimeProvider clock)
{
    /// <summary>The invitation that a secret opens, when the identity may use it now.</summary>
    public async Task<Invitation?> FindInvitationAsync(string secret, IdentityId? identity, CancellationToken cancellation)
    {
        await using var session = store.QuerySession();
        var invitation = await session.LoadAsync<Invitation>(Invitation.KeyOf(secret), cancellation);
        return invitation?.IsOpenTo(identity, clock.GetUtcNow()) == true ? invitation : null;
    }

    /// <summary>
    /// Claims the invitation and starts its join. Accepting it again finds the same join. It returns nothing when the
    /// invitation isn't open to this identity.
    /// </summary>
    public async Task<MembershipJoin?> AcceptInvitationAsync(string secret, IdentityId identity, CancellationToken cancellation)
    {
        if (await FindInvitationAsync(secret, identity, cancellation) is not { } invitation) return null;
        await bus.InvokeAsync(new ClaimInvitation(invitation.Id, identity), cancellation);
        var join = await AcceptAsync(MembershipJoin.Create(invitation.Organisation, invitation.OrganisationName, invitation.Membership, identity,
            invitation.Inviter, invitation.DisplayName), cancellation);
        return join.Status == JoinStatus.Completed && !await HoldsAsync(join, cancellation)
            ? throw new InvalidCommandException("This invitation was already used, and that membership has ended. Ask for a new invitation.")
            : join;
    }

    /// <summary>
    /// Starts a join, or finds the one that an earlier submission started and resumes it when it has stalled. The saga
    /// and its first message commit together, so the join no longer depends on this request.
    /// </summary>
    public async Task<MembershipJoin> AcceptAsync(MembershipJoin join, CancellationToken cancellation)
    {
        for (var attempt = 0; ; attempt++)
        {
            if (await LoadAsync(join.Id, cancellation) is { } stored)
            {
                if (!stored.IsRetryOf(join)) throw new InvalidCommandException("The membership already exists.");
                if (stored.Status == JoinStatus.Stalled) await ResumeAsync(join.Id, cancellation);
                return stored;
            }
            try
            {
                await bus.InvokeAsync(new StartJoin(join), cancellation);
                return join;
            }
            catch (Exception ex) when (attempt == 0 && Collision.Is(ex))
            {
                // A concurrent submission started it first. Read what it stored.
            }
        }
    }

    /// <summary>The join, when it belongs to the identity.</summary>
    public async Task<MembershipJoin?> FindAsync(Guid join, IdentityId? identity, CancellationToken cancellation) =>
        await LoadAsync(join, cancellation) is { } record && record.Identity == identity?.Value ? record : null;

    public Task ResumeAsync(Guid join, CancellationToken cancellation) => bus.InvokeAsync(new ResumeJoin(join), cancellation);

    /// <summary>Waits up to ten seconds for a join to end, and returns its latest record.</summary>
    public async Task<MembershipJoin> OutcomeAsync(Guid join, CancellationToken cancellation)
    {
        for (var attempt = 0; ; attempt++)
        {
            var record = (await LoadAsync(join, cancellation))!;
            if (record.Status is JoinStatus.Completed or JoinStatus.Rejected || attempt == 200) return record;
            await Task.Delay(50, cancellation);
        }
    }

    /// <summary>Whether the identity's place in the organisation belongs to this membership, and hasn't ended.</summary>
    private async Task<bool> HoldsAsync(MembershipJoin join, CancellationToken cancellation)
    {
        await using var session = store.QuerySession();
        var link = await session.LoadAsync<IdentityMembership>(IdentityMembership.KeyOf(new(join.Identity), join.Root), cancellation);
        return link is { Ended: false } && link.Membership == join.Membership;
    }

    private async Task<MembershipJoin?> LoadAsync(Guid join, CancellationToken cancellation)
    {
        await using var session = store.QuerySession();
        return await session.LoadAsync<MembershipJoin>(join, cancellation);
    }
}
