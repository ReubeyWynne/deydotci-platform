using Deydotci.Theme;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Members;

/// <summary>Invites a member. The drawer then shows an <see cref="InvitationLink"/> in its place.</summary>
internal sealed partial record InviteForm(string Org) : Component
{
    public const string Id = "invite-drawer-body";

    public override Key? Key => Id;

    protected override Widget Build() => Container(child: Forms.Post(new Invite(Org), "Invite a member", [
        Forms.Input("invite", "Name of the person to invite", "name"),
        Forms.Submit("Create invitation"),
    ], formKey: MembersPage.InviteDrawer));
}

/// <summary>The link of a new invitation. The platform stores no copy, so this is the only time that anyone sees it.</summary>
internal sealed partial record InvitationLink(InvitationIssued Invitation, string Address, Widget Leave) : Component
{
    public override Key? Key => InviteForm.Id;

    protected override Widget Build() => Container(child: Widgets.Theme(DeydotciTheme.Vault, Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
        Text($"Send this link to {Invitation.Name}", TextStyle.Title),
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
            Text(Address).Class("invitation-link"),
            Row(spacing: 8, children: [new PlainButton(Text("Copy link")).Class("ui-btn ui-outline").Attr("data-copy", Address), Leave]),
        ]).Class("dc-secret-box"),
        Text($"It works once, for {Invitation.ValidDays} days. Anyone who has it can join, so send it privately. You can't see it again after you leave.", TextStyle.Muted),
    ]).Class("dc-vault")));
}

/// <summary>The same link as a page of its own, for a browser without script.</summary>
public sealed record InvitationIssuedPage(InvitationIssued Invitation, string Address) : Page, IOrganisationPage
{
    public override string Title => "Invitation created · deydotci";
    public OrganisationContext Context => Invitation.Context;
    public Area Area => Area.Members;

    protected override Widget Scaffold() => Shell.Content(
        [new InvitationLink(Invitation, Address, Shell.Go(new ListMembers(Invitation.Context.Id), "Back to members"))],
        heading: "Invitation created");
}
