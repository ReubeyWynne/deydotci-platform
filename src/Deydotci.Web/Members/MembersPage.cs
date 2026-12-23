using System.Text;
using System.Text.Json;
using Deydotci.Web.Live;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Members;

/// <summary>
/// The members and grants within the viewer's scope, and the forms that change them. The list stays current while the page
/// is open. No patch touches the two forms below it, so nobody loses what they are typing.
/// </summary>
public sealed record MembersPage(MembersView View, int? Shown = null) : Page
{
    private const string List = "member-list", Outdated = "member-choices";

    public override string Title => $"Members of {View.Context.Name} · deydotci";

    private string Org => View.Context.Id;

    private string Version => LiveStream.VersionOf(JsonSerializer.SerializeToUtf8Bytes(View, PlatformApiSerializerContext.Default.MembersView));

    /// <summary>Changes when the form to grant access would offer something else.</summary>
    private string Choices => LiveStream.VersionOf(Encoding.UTF8.GetBytes(string.Join('\n',
        [.. View.Rows.Select(member => member.Id + member.DisplayName), "", .. View.Roles.Select(role => role.Id), "", .. View.DelegableUnits.Select(unit => unit.Id + unit.Name)])));

    protected override Widget Scaffold() => Shell.Organisation(View.Context, Area.Members, [
        LiveStream.Content(new WatchMembers(Org, LiveStream.Release, Version, Choices, Shown), [
            Members(),
            LiveStream.Notice(Outdated),
            View.Rows.Count == 0 ? null : Grant(),
            View.CanInvite ? Shell.Section("Invite a member", [
                Forms.Post(new Invite(Org), "Invite a member", [Forms.Input("invite", "Name of the person to invite", "name"), Forms.Submit("Create invitation")]),
            ]) : null,
        ]),
    ], heading: "Members");

    /// <summary>The list for a page whose form offers <paramref name="choices"/>, with a note when that form is out of date.</summary>
    internal LiveView Live(string choices) => new(Version, Patch.Widgets(Members(), choices == Choices ? LiveStream.Notice(Outdated)
        : LiveStream.Notice(Outdated, "The members or units have changed since you opened this page. Reload it before you grant access.", Shell.Go(new ListMembers(Org, Shown), "Reload the page"))));

    private Widget Members() => Container(key: List, child: Shell.Section("Members and grants", [
        View.Rows.Count == 0 ? Text("No other members within your scope.", TextStyle.Muted) : null,
        .. View.Rows.Select(Member),
        Shell.Pages(View.Paging, page => new ListMembers(Org, page)),
    ], "You see the members and grants within your own scope. Grants add up: a member sees a unit when any active grant covers it."));

    private Widget Member(MemberView member) => Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 6, children: [
        Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 10, children: [
            Expanded(Text(member.DisplayName, TextStyle.Title).Class("member-name")),
            !View.CanEndMemberships ? null : Forms.PostInline(new EndMembership(Org), $"End the membership of {member.DisplayName}", [
                Forms.Hidden("end" + member.Id, "member", member.Id),
                SubmitButton("End membership", ButtonVariant.Ghost),
            ]),
        ]),
        .. member.Grants.Count == 0
            ? [Text("No grants", TextStyle.Muted)]
            : member.Grants.Select(grant => Shell.Grant(grant, grant.Revocable ? Revoke(member, grant) : null)),
        Rule(),
    ]).Class("member");

    private Widget Revoke(MemberView member, GrantView grant) => Forms.PostInline(new RevokeAccess(Org), $"Revoke {grant.Role} from {member.DisplayName}", [
        Forms.Hidden("revoke" + grant.Id, "member", member.Id),
        Forms.Hidden("revoke" + grant.Id, "grant", grant.Id),
        SubmitButton("Revoke", ButtonVariant.Ghost),
    ]);

    private Widget Grant() => Shell.Section("Grant access", [
        Forms.Post(new GrantAccess(Org), "Grant access", [
            Forms.Choice("grant", "Member", "member", [.. View.Rows.Select(member => new ChoiceOption(member.Id, member.DisplayName))]),
            Forms.Choice("grant", "Role", "role", [.. View.Roles.Select(role => new ChoiceOption(role.Id, role.Name))]),
            Forms.Units("grant", "Unit", "unit", View.DelegableUnits),
            Forms.Choice("grant", "Scope", "scope", [new("subtree", "This unit and the units beneath it"), new("only", "This unit only")]),
            Forms.Input("grant", "Start date (UTC, optional)", "from", required: false, type: InputType.Date),
            Forms.Input("grant", "End date (UTC, optional)", "until", required: false, type: InputType.Date,
                hint: "Access ends at the start of the end date. Leave the end blank to inherit the limit of your own authority for the selected scope and period."),
            Forms.Hidden("grant", "grant", Forms.NewId()),
            Forms.Submit("Grant access"),
        ]),
    ]);
}

/// <summary>Shows the inviter the invitation's link. The platform can't show it again, because it keeps only a hash.</summary>
public sealed record InvitationIssuedPage(InvitationIssued Invitation, string Address) : Page
{
    public override string Title => "Invitation created · deydotci";

    protected override Widget Scaffold() => Shell.Organisation(Invitation.Context, Area.Members, [
        Shell.Section($"Send this link to {Invitation.Name}", [
            Text(Address).Class("invitation-link"),
            Text($"It works once, for {Invitation.ValidDays} days. Anyone who has it can join, so send it privately. You can't see it again after you leave this page.", TextStyle.Muted),
        ]),
    ], heading: "Invitation created");
}
