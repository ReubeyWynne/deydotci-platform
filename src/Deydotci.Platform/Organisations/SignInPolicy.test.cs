using System;
using Deydotci.Platform.Shared;
using Xunit;

namespace Deydotci.Platform.Organisations;

public class SignInPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
    private static readonly string[] Known = ["harbour", "meridian"];

    private static SessionAuthentication Sign(string provider, int? minutesAgo) =>
        new(provider, minutesAgo is { } minutes ? Now.AddMinutes(-minutes) : null);

    [Fact]
    public void AnOpenPolicyAcceptsEverySession() => Assert.Null(SignInPolicy.Open.Check([], Now));

    [Fact]
    public void OnlyAPermittedProviderMeetsThePolicy()
    {
        var policy = SignInPolicy.Create(["meridian"], null, Known);
        Assert.Equal(["meridian"], policy.Check([Sign("harbour", 1)], Now)!.Providers);
        Assert.Null(policy.Check([Sign("harbour", 1), Sign("meridian", null)], Now));
    }

    [Theory]
    [InlineData(60, true)]
    [InlineData(61, false)]
    [InlineData(null, false)]
    public void ASignInMustBeRecentEnoughAndStateItsTime(int? minutesAgo, bool accepted) =>
        Assert.Equal(accepted, SignInPolicy.Create([], 60, Known).Check([Sign("harbour", minutesAgo)], Now) is null);

    [Fact]
    public void OneSignInMustMeetBothRules()
    {
        var policy = SignInPolicy.Create(["meridian"], 60, Known);
        Assert.NotNull(policy.Check([Sign("harbour", 1), Sign("meridian", 90)], Now));
    }

    [Fact]
    [Verifies(typeof(StepUp), nameof(StepUp.Find))]
    public void StepUpTakesTheLatestRecentSignInThatThePolicyAccepts()
    {
        SessionAuthentication[] session = [Sign("harbour", 1), Sign("meridian", 5)];
        Assert.Equal(session[0], SignInPolicy.Open.FindStepUp(session, Now));
        Assert.Equal(session[1], SignInPolicy.Create(["meridian"], null, Known).FindStepUp(session, Now));
    }

    [Theory]
    [Verifies(typeof(StepUp), nameof(StepUp.Find))]
    [InlineData("harbour", 10, true)]
    [InlineData("harbour", 11, false)]
    [InlineData("harbour", null, false)]
    [InlineData("harbour", -1, false)]
    [InlineData(SessionAuthentication.Development, 1, false)]
    public void StepUpNeedsATimeThatAProviderStatedAndThatIsRecent(string provider, int? minutesAgo, bool met) =>
        Assert.Equal(met, SignInPolicy.Open.FindStepUp([Sign(provider, minutesAgo)], Now) is not null);

    [Fact]
    public void AnUnknownProviderOrAnImpossibleAgeIsRejected()
    {
        Assert.Throws<InvalidCommandException>(() => SignInPolicy.Create(["harbour", "typo"], null, Known));
        Assert.Throws<InvalidCommandException>(() => SignInPolicy.Create([], SignInPolicy.ShortestMaxAge - 1, Known));
        Assert.Throws<InvalidCommandException>(() => SignInPolicy.Create([], SignInPolicy.LongestMaxAge + 1, Known));
    }

    [Fact]
    [Verifies(typeof(OrganisationChart), nameof(OrganisationChart.DecideSignInPolicy))]
    public void AnAdministratorCannotLockThemselvesOut()
    {
        var policy = SignInPolicy.Create(["meridian"], null, Known);
        Assert.Throws<InvalidCommandException>(() => OrganisationChart.DecideSignInPolicy(policy, [Sign("harbour", 1)], Now));

        var changed = OrganisationChart.DecideSignInPolicy(policy, [Sign("meridian", 1)], Now);
        var chart = OrganisationChart.Create(new(RootOrganisationId.New(), "Acme", OrganisationUnitId.New(), Now));
        Assert.Same(SignInPolicy.Open, chart.SignIn);
        Assert.Equal(["meridian"], chart.Apply(changed).SignIn.Providers);
    }
}
