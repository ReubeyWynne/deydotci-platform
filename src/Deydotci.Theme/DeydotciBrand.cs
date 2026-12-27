namespace Deydotci.Theme;

/// <summary>Minimal architectural ledger monogram and wordmark for deydotci.</summary>
public static class DeydotciBrand
{
    internal static readonly StyleClass MarkStyle = new("brand-mark", new() { Color = Colors.Accent });

    public static SvgIcon Monogram { get; } = SvgIcon.FromShapes("0 0 24 24", [
        SvgNode.Rect(2, 2, 20, 20, ("rx", "4"), ("fill", "none"), ("stroke", "currentColor"), ("stroke-width", "1.75")),
        SvgNode.Path("M7 8.5h10M7 12h10M7 15.5h6.5", ("stroke", "currentColor"), ("stroke-width", "1.75"), ("stroke-linecap", "round")),
    ]);

    /// <summary>The monogram in the accent colour.</summary>
    public static Widget Mark { get; } = Container(child: Icon(Monogram, 22)).Styled(MarkStyle);

    /// <summary>The product's name, as a link.</summary>
    public static Widget Wordmark(IRoute home) =>
        Link(home, Row(mainAxisSize: MainAxisSize.Min, crossAxisAlignment: CrossAxisAlignment.Center, spacing: 8, children: [
            Mark,
            Name("deydotci"),
        ]), navigation: LinkNavigation.Document);

    /// <summary>A name in the typeface of the headings, on one line. It ends in an ellipsis where there is no room.</summary>
    public static Widget Name(string text) =>
        Text(text, new TextStyle(Length.Rem(1.125), FontWeight.W600) { NoWrap = true, Overflow = TextOverflow.Ellipsis }).Class("ui-heading dc-name");
}
