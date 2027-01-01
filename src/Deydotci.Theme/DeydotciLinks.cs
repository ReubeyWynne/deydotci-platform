namespace Deydotci.Theme;

/// <summary>
/// The links of both hosts. They load whole documents, because live pages and the state of forms belong to each page.
/// </summary>
public static class DeydotciLinks
{
    /// <summary>An underlined link in running content.</summary>
    public static Widget Go(IRoute route, string label) =>
        Link(route, Text(label, new TextStyle(Decoration: TextDecoration.Underline)), navigation: LinkNavigation.Document).Class("dc-link");

    /// <summary>A link that looks like a button.</summary>
    public static Widget GoButton(IRoute route, string label) =>
        Link(route, Text(label), navigation: LinkNavigation.Document).Class("ui-btn ui-outline");
}
