namespace Deydotci.Web.Ui;

/// <summary>Hides content behind a line that opens it. The browser does this itself, so it needs no script.</summary>
internal static class Fold
{
    /// <param name="group">The browser keeps at most one fold of a group open.</param>
    public static Widget Of(string title, string group, Widget child) =>
        Details(Row(mainAxisSize: MainAxisSize.Min, spacing: 6, children: [Icon(IconName.ChevronDown, 14), Text(title)]), child)
            .Class("dc-fold").Attr("name", group);
}
