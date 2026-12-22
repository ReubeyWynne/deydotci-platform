using System;
using Deydotci.Platform.Shared;
using Xunit;

namespace Deydotci.Platform.Identity;

public class InvitationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);

    private static Invitation Open() => new(Invitation.KeyOf(Invitation.NewSecret()), Guid.NewGuid(), "Acme", Guid.NewGuid(), Guid.NewGuid(),
        "Ben", Now + Invitation.Lifetime);

    [Fact]
    public void OneIdentityClaimsAnInvitationAndMayRepeatIt()
    {
        var ben = IdentityId.New();
        var claimed = Invitation.DecideClaim(Open(), ben, Now)!;
        Assert.Equal(ben.Value, claimed.ClaimedByKey);
        // An interrupted join can finish later, even after the invitation would have expired.
        Assert.Null(Invitation.DecideClaim(claimed, ben, claimed.ExpiresAt.AddDays(1)));
        Assert.Throws<InvalidCommandException>(() => Invitation.DecideClaim(claimed, IdentityId.New(), Now));
        Assert.False(claimed.IsOpenTo(null, Now));
    }

    [Fact]
    public void AnExpiredInvitationIsRejected()
    {
        var invitation = Open();
        Assert.True(invitation.IsOpenTo(null, invitation.ExpiresAt.AddSeconds(-1)));
        Assert.Throws<InvalidCommandException>(() => Invitation.DecideClaim(invitation, IdentityId.New(), invitation.ExpiresAt));
    }

    [Fact]
    public void EverySecretIsNew() => Assert.NotEqual(Invitation.NewSecret(), Invitation.NewSecret());
}
