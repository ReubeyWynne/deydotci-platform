namespace Deydotci.Web.Ui;

/// <summary>
/// Hides its child behind a line that opens it, with the browser's own <c>details</c> element, so it needs no script. The
/// browser keeps at most one fold of a <paramref name="Group"/> open. The kit has no widget for this.
/// </summary>
internal sealed record Fold(string Title, string Group, Widget Child) : Widget
{
    internal static readonly StyleClass Box = new("fold", new() { Display = BoxDisplay.Block });

    internal static readonly StyleClass Line = new("fold-line", new() { Color = Colors.Accent, Padding = EdgeInsets.Symmetric(vertical: 8), Clickable = true });

    protected override (bool Width, bool Height) Expands(RenderContext ctx) => (true, false);

    protected override void RenderCore(RenderContext ctx)
    {
        var root = ctx.Element("details", Key, ctx.Layout.Fill(Expands(ctx))).Class(Box.ClassName).Attr("name", Group);
        root.Open();
        var inner = ctx.Child(new LayoutContext { BoundedWidth = true, TightWidth = true, BoundedHeight = false });
        var summary = inner.Element("summary", null, (false, false)).Class(Line.ClassName);
        summary.Open();
        RenderChild(Row(mainAxisSize: MainAxisSize.Min, spacing: 6, children: [Icon(IconName.ChevronDown, 14), Text(Title)]),
            inner.Child(new LayoutContext { BoundedWidth = false, BoundedHeight = false }));
        summary.Close();
        RenderChild(Child, inner);
        root.Close();
    }
}
