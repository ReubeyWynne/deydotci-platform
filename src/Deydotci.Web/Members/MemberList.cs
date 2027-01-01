using Deydotci.Web.Ui;

namespace Deydotci.Web.Members;

/// <summary><see cref="MemberListChanges"/> can send it with only the first of its members, and add the others after it.</summary>
internal sealed partial record MemberList(ListMembers Address, IReadOnlyList<MemberView> Members, Paging Paging, bool CanEndMemberships) : Component
{
    public const string Id = "member-list", Rows = "member-rows";

    public override Key? Key => Id;

    protected override Widget Build() => Shell.Section("Members and grants", [
        Paging.Total == 0 ? Text(string.IsNullOrWhiteSpace(Address.Q) ? "No other members within your scope." : $"No members match \"{Address.Q}\".", TextStyle.Muted)
            : Column(key: Rows, crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 16, children: [
                .. Members.Select(member => new MemberEntry(Address, member, CanEndMemberships)),
            ]),
        Shell.Pages(Paging, page => Address with { Page = page }),
    ], "You see the members and grants within your own scope.");
}

/// <summary>One member with their grants. The grants come last, so that a patch can add more of them.</summary>
internal sealed partial record MemberEntry(ListMembers Address, MemberView Member, bool CanEnd) : Component
{
    public static Key KeyFor(string member) => "member-" + member;

    public override Key? Key => KeyFor(Member.Id);

    protected override Widget Build() => Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 4, children: [
        Row(spacing: 16, children: [
            Expanded(Text(Member.DisplayName, TextStyle.Title).Class("member-name")),
            Row(mainAxisSize: MainAxisSize.Min, crossAxisAlignment: CrossAxisAlignment.Center, spacing: 6, children: [
                Button("Grant", () => GrantAccessForm.Member.Value = Member.Id, ButtonVariant.Outline, Command.ShowModal(MembersPage.GrantDrawer)),
                CanEnd ? Button("End membership", Call(ConfirmMemberChange.End(Address, Member.Id)), ButtonVariant.Ghost) : null,
            ]),
        ]),
        Member.Grants.Count == 0 ? Text("No grants", TextStyle.Muted) : null,
        .. Member.Grants.Select(grant => new MemberGrant(Address, Member.Id, grant)),
    ]).Class("member");
}

internal sealed partial record MemberGrant(ListMembers Address, string Member, GrantView Grant) : Component
{
    public override Key? Key => "grant-" + Grant.Id;

    protected override Widget Build() => Shell.Grant(Grant, Grant.Revocable
        ? Button("Revoke", Call(ConfirmMemberChange.Revoke(Address, Member, Grant.Id)), ButtonVariant.Ghost) : null);
}

/// <summary>
/// The one dialog that asks before a change to a member. It is empty until a button in the list asks for its content. It is
/// outside the list, so that a patch of the list leaves it alone while it is open.
/// </summary>
internal static class MemberConfirmation
{
    public const string Id = "member-confirmation";

    public static Widget Closed() => RawDialog(Id, Text(""));

    public static Widget Revocation(string org, MemberView member, GrantView grant) => Shell.ConfirmAction(Id, $"Revoke {grant.Role}?",
        $"Remove {grant.Role} on {grant.Scope} from {member.DisplayName}.",
        new RevokeAccess(org), $"Revoke {grant.Role} from {member.DisplayName}", "Revoke",
        [HiddenInput("member", member.Id), HiddenInput("grant", grant.Id)]);

    public static Widget Ending(OrganisationContext organisation, MemberView member) => Shell.ConfirmAction(Id, $"End membership of {member.DisplayName}?",
        $"{member.DisplayName} will immediately lose access to {organisation.Name}.",
        new EndMembership(organisation.Id), $"End the membership of {member.DisplayName}", "End membership",
        [HiddenInput("member", member.Id)]);
}
