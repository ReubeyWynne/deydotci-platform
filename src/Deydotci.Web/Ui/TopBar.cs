using Deydotci.Theme;
using Deydotci.Web.Home;
using Deydotci.Web.SignIn;

namespace Deydotci.Web.Ui;

/// <summary>The bar above every page: who is signed in, which organisation is open, the search and the colour mode.</summary>
internal static class TopBar
{
    /// <summary>The bar of a page outside any organisation. A visitor sees the product's name in place of theirs.</summary>
    public static Widget Of(string? signedInAs) => Bar([
        signedInAs is null
            ? DeydotciBrand.Wordmark(new ShowHome())
            : Flexible(AccountMenu(signedInAs)),
    ]);

    public static Widget Of(OrganisationContext context) => Bar([
        Flexible(AccountMenu(context.SignedInAs)),
        Text("/", TextStyle.Muted).Attr("aria-hidden", "true"),
        Flexible(SwitchOrganisation.Finder(context)),
    ], IconButton(DeydotciIcons.Search, "Search", command: Command.ShowModal(JumpTo.Key)));

    private static Widget Bar(IReadOnlyList<Widget?> place, Widget? search = null) =>
        Row(tag: SemanticTag.Header, spacing: 4, children: [
            Expanded(Row(spacing: 4, children: place)),
            search,
            ThemeToggle(iconOnly: true),
        ]).Class("dc-bar");

    /// <summary>The viewer's own name opens the menu. A mouse also opens it by pointing.</summary>
    private static Widget AccountMenu(string name) => Popover("account-menu",
        Row(mainAxisSize: MainAxisSize.Min, spacing: 8, children: [
            DeydotciBrand.Mark,
            Flexible(DeydotciBrand.Name(name).Class("dc-account-name")),
            Icon(DeydotciIcons.ChevronDown, 14),
        ]).Class("dc-bar-label"),
        Column(crossAxisAlignment: CrossAxisAlignment.Start, children: [
            Item(new ShowProfile(), "Profile"),
            Item(new ShowHome(), "Organisations"),
            Forms.PostInline(new SignOut(), "Sign out", [RawButton(Text("Sign out"), submit: true).Class("ui-menu-item")], enhance: false),
        ]), ButtonVariant.Ghost, openOnHover: true).Class("dc-fits dc-account");

    private static Widget Item(IRoute route, string label) => Link(route, Text(label), navigation: LinkNavigation.Document).Class("ui-menu-item");
}
