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
            ? Link(new ShowHome(), DeydotciBrand.Wordmark(), navigation: LinkNavigation.Document).Class("dc-brand")
            : AccountMenu(signedInAs),
    ]);

    public static Widget Of(OrganisationContext context) => Bar([
        AccountMenu(context.SignedInAs),
        Text("/").Class("dc-crumb-slash").Attr("aria-hidden", "true"),
        SwitchOrganisation.Finder(context),
    ], IconButton(DeydotciIcons.Search, "Search", command: Command.ShowModal(JumpTo.Key)));

    private static Widget Bar(IReadOnlyList<Widget?> place, Widget? search = null) =>
        Row(tag: SemanticTag.Header, crossAxisAlignment: CrossAxisAlignment.Center, children: [
            Row(crossAxisAlignment: CrossAxisAlignment.Center, children: place).Class("dc-bar-place"),
            search,
            DeydotciTheme.ModeButton(),
        ]).Class("dc-bar");

    /// <summary>The viewer's own name opens the menu. A mouse also opens it by pointing, through <c>theme.js</c>.</summary>
    private static Widget AccountMenu(string name) => Popover("account-menu",
        Row(mainAxisSize: MainAxisSize.Min, crossAxisAlignment: CrossAxisAlignment.Center, spacing: 8, children: [
            Icon(DeydotciBrand.Monogram, 20).Class("dc-brand-mark"),
            Text(name).Class("dc-bar-label dc-account-name"),
            Icon(DeydotciIcons.ChevronDown, 14),
        ]),
        Column(crossAxisAlignment: CrossAxisAlignment.Start, children: [
            Item(new ShowProfile(), "Profile"),
            Item(new ShowHome(), "Organisations"),
            Forms.PostInline(new SignOut(), "Sign out", [RawButton(Text("Sign out"), submit: true).Class("ui-menu-item")], enhance: false),
        ]).Class("dc-account-items"), ButtonVariant.Ghost).Class("dc-account").Attr("data-hover-menu", "");

    private static Widget Item(IRoute route, string label) => Link(route, Text(label), navigation: LinkNavigation.Document).Class("ui-menu-item");
}
