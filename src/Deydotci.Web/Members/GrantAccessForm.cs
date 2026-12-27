using System.Globalization;
using Deydotci.Web.Live;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Members;

/// <summary>Grants a role. <paramref name="Grant"/> is the ID that the new grant gets, so a second submission finds the first.</summary>
internal sealed partial record GrantAccessForm(ListMembers Address, IReadOnlyList<MemberView> Members, IReadOnlyList<RoleView> Roles, IReadOnlyList<UnitView> Units, string Grant) : Component
{
    /// <summary>The chosen member. Each button in the list sets it before it opens the form. The browser keeps it to itself.</summary>
    public static readonly Signal<string> Member = new("_member");

    public override Key? Key => "grant-access-form";

    public IEnumerable<ChoiceOption> Offer => [.. MemberOptions, .. RoleOptions, .. Forms.Options(Units)];

    private IReadOnlyList<ChoiceOption> MemberOptions => [new("", "Choose a member"), .. Members.Select(member => new ChoiceOption(member.Id, member.DisplayName))];

    private IReadOnlyList<ChoiceOption> RoleOptions => [.. Roles.Select(role => new ChoiceOption(role.Id, role.Name))];

    protected override Widget Build() => Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 16, children: [
        OutdatedForm.For(Offer, "The members or units that you can choose have changed. Reload the page before you grant access.", Address),
        Members.Count == 0 ? Text("There is nobody to grant access to yet. Invite a member first.") : Forms.Post(new GrantAccess(Address.Org), "Grant access", [
            Field("Member", Select(Member, MemberOptions, "member", required: true), key: "grantmember"),
            Forms.Choice("grant", "Role", "role", RoleOptions),
            Forms.Units("grant", "Unit", "unit", Units),
            Forms.Choice("grant", "Scope", "scope", [new("subtree", "This unit and the units beneath it"), new("only", "This unit only")]),
            Forms.Input("grant", "Start date (UTC, optional)", "from", required: false, type: InputType.Date),
            Forms.Input("grant", "End date (UTC, optional)", "until", required: false, type: InputType.Date,
                hint: "Access ends at the start of the end date. Leave the end blank to inherit the limit of your own authority for the selected scope and period."),
            HiddenInput("grant", Grant),
            HiddenInput("page", (Address.Page ?? 1).ToString(CultureInfo.InvariantCulture)),
            HiddenInput("q", Address.Q ?? ""),
            Forms.Submit("Grant access"),
        ], formKey: MembersPage.GrantDrawer),
    ]).Signals(Member, "");
}
