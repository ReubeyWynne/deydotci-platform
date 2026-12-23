using System.Text;
using System.Text.Json;
using Deydotci.Theme;
using Deydotci.Web.Live;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Members;

/// <summary>
/// Members and grants as a live read surface. Mutations open in slide-over drawers, destructive actions require
/// confirmation dialogs kept outside #member-list, and live patches never disturb an open drawer draft.
/// </summary>
public sealed record MembersPage(MembersView View, int? Shown = null) : Page
{
    public const string GrantDrawer = "grant-access-drawer";
    public const string InviteDrawer = "invite-member-drawer";
    private const string List = "member-list", Dialogs = "member-dialogs", Outdated = "member-choices", InviteBody = "invite-drawer-body";

    public override string Title => $"Members of {View.Context.Name} · deydotci";

    private string Org => View.Context.Id;

    private string Version => LiveStream.VersionOf(JsonSerializer.SerializeToUtf8Bytes(View, PlatformApiSerializerContext.Default.MembersView));

    /// <summary>Changes when the form to grant access would offer something else.</summary>
    private string Choices => LiveStream.VersionOf(Encoding.UTF8.GetBytes(string.Join('\n',
        [.. View.Rows.Select(member => member.Id + member.DisplayName), "", .. View.Roles.Select(role => role.Id), "", .. View.DelegableUnits.Select(unit => unit.Id + unit.Name)])));

    protected override Widget Scaffold() => Shell.Organisation(
        View.Context,
        Area.Members,
        [
            LiveStream.Content(new WatchMembers(Org, LiveStream.Release, Version, Choices, Shown), [
                View.Rows.Count > 0 ? Shell.FilterBar(List, "Filter members or grants…", "member-count", $"{View.Rows.Count} shown") : null,
                Members(),
                LiveStream.Notice(Outdated),
                MemberDialogs(),
                View.Rows.Count == 0 ? null : Shell.Drawer(GrantDrawer, "Grant access", GrantForm(),
                    "Grants add up: a member sees a unit when any active grant covers it."),
                !View.CanInvite ? null : Shell.Drawer(InviteDrawer, "Invite a member", InviteForm(),
                    "Creates a single-use private link. The link cannot be retrieved again after you leave."),
            ]),
        ],
        heading: "Members",
        subtitle: "Delegate scoped access and manage organisation memberships. This list updates live.",
        actions: [
            View.Rows.Count == 0 ? null : Button("Grant access", variant: ButtonVariant.Outline, command: Command.ShowModal(GrantDrawer)),
            View.CanInvite ? Button("Invite member", variant: ButtonVariant.Primary, command: Command.ShowModal(InviteDrawer)) : null,
        ]);

    /// <summary>The list and its confirmation dialogs for a page whose form offers <paramref name="choices"/>.</summary>
    internal LiveView Live(string choices) => new(Version, Patch.Widgets(Members(), MemberDialogs(), choices == Choices ? LiveStream.Notice(Outdated)
        : LiveStream.Notice(Outdated, "The members or units have changed since you opened this page. Reload it before you grant access.", Shell.Go(new ListMembers(Org, Shown), "Reload the page"))));

    internal Widget Members() => Container(key: List, child: Shell.Section("Members and grants", [
        View.Rows.Count == 0 ? Text("No other members within your scope.", TextStyle.Muted) : null,
        .. View.Rows.Select(Member),
        Shell.Pages(View.Paging, page => new ListMembers(Org, page)),
    ], "You see the members and grants within your own scope."));

    internal Widget MemberDialogs() => Container(key: Dialogs, child: Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
        .. View.Rows.SelectMany(member => member.Grants.Where(g => g.Revocable).Select(grant =>
            Shell.ConfirmAction("revoke-" + grant.Id,
                $"Revoke {grant.Role}?",
                $"Remove {grant.Role} on {grant.Scope} from {member.DisplayName}.",
                new RevokeAccess(Org),
                $"Revoke {grant.Role} from {member.DisplayName}",
                "Revoke",
                [Forms.Hidden("revoke" + grant.Id, "member", member.Id), Forms.Hidden("revoke" + grant.Id, "grant", grant.Id)]))),
        .. !View.CanEndMemberships ? Array.Empty<Widget>() : View.Rows.Select(member =>
            Shell.ConfirmAction("end-" + member.Id,
                $"End membership of {member.DisplayName}?",
                $"{member.DisplayName} will immediately lose access to {View.Context.Name}.",
                new EndMembership(Org),
                $"End the membership of {member.DisplayName}",
                "End membership",
                [Forms.Hidden("end" + member.Id, "member", member.Id)])),
    ]));

    private Widget Member(MemberView member)
    {
        var endDialogId = "end-" + member.Id;
        var filterText = member.DisplayName + " " + string.Join(' ', member.Grants.Select(g => $"{g.Role} {g.Scope} {Labels.Of(g.Status)}"));
        return Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
            Row(children: [
                Expanded(Text(member.DisplayName, TextStyle.Title).Class("member-name")),
                Row(mainAxisSize: MainAxisSize.Min, crossAxisAlignment: CrossAxisAlignment.Center, spacing: 6, children: [
                    Shell.OpenPreselected("Grant", GrantDrawer, "member", member.Id, ButtonVariant.Outline),
                    !View.CanEndMemberships ? null : Button("End membership", variant: ButtonVariant.Ghost, command: Command.ShowModal(endDialogId)),
                ]),
            ]).Class("dc-member-head"),
            Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
                .. member.Grants.Count == 0
                    ? [Text("No grants", TextStyle.Muted)]
                    : member.Grants.Select(grant =>
                    {
                        var revokeId = "revoke-" + grant.Id;
                        return Shell.Grant(grant, grant.Revocable
                            ? Button("Revoke", variant: ButtonVariant.Ghost, command: Command.ShowModal(revokeId))
                            : null);
                    }),
            ]).Class("dc-member-grants"),
        ]).Class("member dc-member").Attr("data-filter-item", "").Attr("data-filter-text", filterText);
    }

    internal Widget GrantForm() => Container(key: "grant-access-form", child:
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
        ], formKey: GrantDrawer));

    private Widget InviteForm() => Container(key: InviteBody, child:
        Forms.Post(new Invite(Org), "Invite a member", [
            Forms.Input("invite", "Name of the person to invite", "name"),
            Forms.Submit("Create invitation"),
        ], formKey: InviteDrawer));

    /// <summary>One-time invitation link inside the vault drawer after Datastar creation.</summary>
    internal static Widget InvitationResult(InvitationIssued issued, string address) =>
        Container(key: InviteBody, child: Widgets.Theme(DeydotciTheme.Vault,
            Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
                Text($"Send this link to {issued.Name}", TextStyle.Title),
                Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
                    Text(address).Class("invitation-link"),
                    Row(spacing: 8, children: [
                        new PlainButton(Text("Copy link")).Class("ui-btn ui-outline").Attr("data-copy", address),
                        Button("Done", variant: ButtonVariant.Primary, command: Command.Close(InviteDrawer)),
                    ]),
                ]).Class("dc-secret-box"),
                Text($"It works once, for {issued.ValidDays} days. Anyone who has it can join, so send it privately. You can't see it again after closing this drawer.", TextStyle.Muted),
            ]).Class("dc-vault")));
}

/// <summary>Shows the inviter the invitation's link for non-Datastar requests. The platform can't show it again.</summary>
public sealed record InvitationIssuedPage(InvitationIssued Invitation, string Address) : Page
{
    public override string Title => "Invitation created · deydotci";

    protected override Widget Scaffold() => Shell.Organisation(
        Invitation.Context,
        Area.Members,
        [
            Widgets.Theme(DeydotciTheme.Vault,
                Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
                    Text($"Send this link to {Invitation.Name}", TextStyle.Title),
                    Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
                        Text(Address).Class("invitation-link"),
                        Row(spacing: 8, children: [
                            new PlainButton(Text("Copy link")).Class("ui-btn ui-outline").Attr("data-copy", Address),
                            Shell.Go(new ListMembers(Invitation.Context.Id), "Back to members"),
                        ]),
                    ]).Class("dc-secret-box"),
                    Text($"It works once, for {Invitation.ValidDays} days. Anyone who has it can join, so send it privately. You can't see it again after you leave this page.", TextStyle.Muted),
                ]).Class("dc-vault")),
        ],
        heading: "Invitation created");
}
