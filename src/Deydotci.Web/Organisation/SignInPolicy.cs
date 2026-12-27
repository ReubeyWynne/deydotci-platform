using System.Globalization;
using Deydotci.Web.Client;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Organisation;

/// <summary>The sign-in policy in words. The button opens the drawer of <see cref="SignInPolicyForm"/>.</summary>
internal sealed partial record SignInPolicySection(SignInPolicyView Policy) : Component
{
    public override Key? Key => "org-policy";

    protected override Widget Build() => Shell.Section("Sign-in policy", [
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
            Shell.LedgerRow(Expanded(Text("Accepted sign-ins", TextStyle.Muted)), Text(Policy.Providers.Count == 0 ? "Not chosen yet" : Policy.Accepted())),
            Shell.LedgerRow(Expanded(Text("Maximum age", TextStyle.Muted)), Text(SignInAges.Label(Policy.MaxAgeMinutes))),
        ]),
    ], "Every member's session must meet this policy.", actions: [
        Button("Edit policy", variant: ButtonVariant.Outline, command: Command.ShowModal(SignInPolicyForm.Drawer)),
    ]);
}

/// <summary>Changes the policy. The current choice comes first in each list, because a browser selects the first option.</summary>
internal sealed partial record SignInPolicyForm(ShowOrganisation Address, SignInPolicyView Policy) : Component
{
    /// <summary>The drawer around the form.</summary>
    public const string Drawer = "edit-policy-drawer";

    public override Key? Key => "edit-policy-form";

    protected override Widget Build() => Container(child: Forms.Post(new ChangeSignInPolicy(Address.Org), "Set the sign-in policy", [
        Forms.Choice("policy", "Accepted sign-ins", "providers", Providers),
        Forms.Choice("policy", "Maximum age of a sign-in", "max-age", Ages, required: false),
        Forms.Submit("Save policy"),
    ], formKey: Drawer));

    private string Current => string.Join(',', Policy.Providers);

    /// <summary>Each provider alone, and the current combination when it has more than one.</summary>
    private IReadOnlyList<ChoiceOption> Providers => CurrentFirst(
    [
        .. Policy.Available.Select(provider => new ChoiceOption(provider.Key, "Only " + provider.Name)),
        .. Policy.Providers.Count > 1 ? [new ChoiceOption(Current, Policy.Accepted())] : Array.Empty<ChoiceOption>(),
    ], Current);

    private IReadOnlyList<ChoiceOption> Ages => CurrentFirst(SignInAges.Options(Policy.MaxAgeMinutes), SignInAges.Value(Policy.MaxAgeMinutes));

    private static IReadOnlyList<ChoiceOption> CurrentFirst(IEnumerable<ChoiceOption> options, string current) =>
        [.. options.OrderByDescending(option => option.Value == current)];
}

internal static class SignInPolicies
{
    /// <summary>The names of the providers that the policy accepts.</summary>
    public static string Accepted(this SignInPolicyView policy) =>
        string.Join(" or ", policy.Providers.Select(key => policy.Available.FirstOrDefault(provider => provider.Key == key)?.Name ?? key));
}

/// <summary>The maximum ages of a sign-in that the form offers. The API accepts others, so a policy can hold one of those.</summary>
internal static class SignInAges
{
    private static readonly IReadOnlyList<ChoiceOption> Usual = [new("", "Any age"), new("60", "1 hour"), new("480", "8 hours"), new("1440", "24 hours")];

    /// <summary>What the form sends. No value means any age.</summary>
    public static string Value(int? minutes) => minutes?.ToString(CultureInfo.InvariantCulture) ?? "";

    public static string Label(int? minutes) => Usual.FirstOrDefault(age => age.Value == Value(minutes))?.Label ?? $"{minutes} minutes";

    public static IEnumerable<ChoiceOption> Options(int? current) =>
        Usual.Any(age => age.Value == Value(current)) ? Usual : [.. Usual, new(Value(current), Label(current))];
}
