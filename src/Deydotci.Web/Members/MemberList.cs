using Deydotci.Web.Ui;

namespace Deydotci.Web.Members;

internal sealed partial record MemberList(ListMembers Address, IReadOnlyList<MemberView> Members, Paging Paging, bool CanEndMemberships) : Component
{
    public const string Id = "member-list";

    public override Key? Key => Id;

    protected override Widget Build() => Shell.Section("Members and grants", [
        Members.Count == 0 ? Text("No other members within your scope.", TextStyle.Muted) : null,
        .. Members.Select(member => new MemberEntry(member, CanEndMemberships)),
        Shell.Pages(Paging, page => Address with { Page = page }),
    ], "You see the members and grants within your own scope.");
}

/// <summary>One member with their grants. The buttons open the dialogs of <see cref="MemberDialogs"/>.</summary>
internal sealed partial record MemberEntry(MemberView Member, bool CanEnd) : Component
{
    protected override Widget Build() => Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
        Row(children: [
            Expanded(Text(Member.DisplayName, TextStyle.Title).Class("member-name")),
            Row(mainAxisSize: MainAxisSize.Min, crossAxisAlignment: CrossAxisAlignment.Center, spacing: 6, children: [
                Shell.OpenPreselected("Grant", MembersPage.GrantDrawer, "member", Member.Id, ButtonVariant.Outline),
                CanEnd ? Button("End membership", variant: ButtonVariant.Ghost, command: Command.ShowModal(MemberDialogs.End(Member.Id))) : null,
            ]),
        ]).Class("dc-member-head"),
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
            Member.Grants.Count == 0 ? Text("No grants", TextStyle.Muted) : null,
            .. Member.Grants.Select(grant => Shell.Grant(grant, grant.Revocable
                ? Button("Revoke", variant: ButtonVariant.Ghost, command: Command.ShowModal(MemberDialogs.Revoke(grant.Id))) : null)),
        ]).Class("dc-member-grants"),
    ]).Class("member dc-member").Attr("data-filter-item", "")
        .Attr("data-filter-text", string.Join(' ', [Member.DisplayName, .. Member.Grants.Select(grant => $"{grant.Role} {grant.Scope} {Labels.Of(grant.Status)}")]));
}

/// <summary>The confirmations that the list can open. They are outside the list, so that a patch of the list leaves an open one alone.</summary>
internal sealed partial record MemberDialogs(string Org, string Organisation, IReadOnlyList<MemberView> Members, bool CanEndMemberships) : Component
{
    public override Key? Key => "member-dialogs";

    public static string Revoke(string grant) => "revoke-" + grant;

    public static string End(string member) => "end-" + member;

    protected override Widget Build() => Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
        .. from member in Members from grant in member.Grants where grant.Revocable select Revocation(member, grant),
        .. from member in Members where CanEndMemberships select Ending(member),
    ]);

    private Widget Revocation(MemberView member, GrantView grant) => Shell.ConfirmAction(Revoke(grant.Id), $"Revoke {grant.Role}?",
        $"Remove {grant.Role} on {grant.Scope} from {member.DisplayName}.",
        new RevokeAccess(Org), $"Revoke {grant.Role} from {member.DisplayName}", "Revoke",
        [Forms.Hidden("revoke" + grant.Id, "member", member.Id), Forms.Hidden("revoke" + grant.Id, "grant", grant.Id)]);

    private Widget Ending(MemberView member) => Shell.ConfirmAction(End(member.Id), $"End membership of {member.DisplayName}?",
        $"{member.DisplayName} will immediately lose access to {Organisation}.",
        new EndMembership(Org), $"End the membership of {member.DisplayName}", "End membership",
        [Forms.Hidden("end" + member.Id, "member", member.Id)]);
}
