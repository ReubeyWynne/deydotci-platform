using Deydotci.Web.Live;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Members;

/// <summary>
/// The members and grants within the viewer's scope, with drawers that invite someone and grant access. It decides which
/// part answers which event. The parts only draw what they receive.
/// </summary>
public sealed record MembersPage(ListMembers Address, MembersView View) : Page, IOrganisationPage
{
    public const string GrantDrawer = "grant-access-drawer", InviteDrawer = "invite-member-drawer";

    public override string Title => $"Members of {View.Context.Name} · deydotci";
    public OrganisationContext Context => View.Context;
    public Area Area => Area.Members;

    private WatchMembers Stream => new(Address.Org, Address.Page, Address.Q);

    protected override Widget Scaffold() => Shell.Content(
        [
            LiveRegion.Of(Stream, Fingerprint.Of(View), [
                Forms.Search(new ListMembers(Address.Org), "Search members", "Search name, role, or unit…", Address.Q),
                List(),
                MemberConfirmation.Closed(),
                Shell.Drawer(GrantDrawer, "Grant access", Form(),
                    "Grants add up: a member sees a unit when any active grant covers it."),
                !View.CanInvite ? null : Shell.Drawer(InviteDrawer, "Invite a member", new InviteForm(Address.Org),
                    "Creates a single-use private link. The link cannot be retrieved again after you leave."),
            ]),
        ],
        heading: "Members",
        subtitle: "Delegate scoped access and manage organisation memberships. This list updates live.",
        actions: [
            Button("Grant access", variant: ButtonVariant.Outline, command: Command.ShowModal(GrantDrawer)),
            View.CanInvite ? Button("Invite member", variant: ButtonVariant.Primary, command: Command.ShowModal(InviteDrawer)) : null,
        ]);

    /// <summary>
    /// Something that this page shows has changed. <paramref name="before"/> is what it showed until now, or null when nobody
    /// knows that.
    /// </summary>
    internal IEnumerable<LivePart> Changed(MembersView? before) =>
        [.. MemberListChanges.Between(Address, before, View), OutdatedForm.Compare(Form().Offer)];

    /// <summary>
    /// The viewer searched. The page then follows the new search. The form changes too, because it offers the members in the
    /// list.
    /// </summary>
    internal Patch Searched() => Patch.Widgets(List(), Form(), LiveRegion.Opener(Stream, Fingerprint.Of(View)));

    internal GrantAccessForm Form() => new(Address, View.Rows, View.Roles, View.DelegableUnits, Forms.NewId());

    private MemberList List() => new(Address, View.Rows, View.Paging, View.CanEndMemberships);
}
