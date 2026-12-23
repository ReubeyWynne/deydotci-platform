namespace Deydotci.Theme;

/// <summary>Minimal architectural ledger monogram and wordmark for deydotci.</summary>
public static class DeydotciBrand
{
    public static SvgIcon Monogram { get; } = SvgIcon.FromShapes("0 0 24 24", [
        SvgNode.Rect(2, 2, 20, 20, ("rx", "4"), ("fill", "none"), ("stroke", "currentColor"), ("stroke-width", "1.75")),
        SvgNode.Path("M7 8.5h10M7 12h10M7 15.5h6.5", ("stroke", "currentColor"), ("stroke-width", "1.75"), ("stroke-linecap", "round")),
    ]);

    public static Widget Wordmark(string text = "deydotci") =>
        Row(mainAxisSize: MainAxisSize.Min, crossAxisAlignment: CrossAxisAlignment.Center, spacing: 8, children: [
            Icon(Monogram, 20).Class("dc-brand-mark"),
            Text(text),
        ]);
}
