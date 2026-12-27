namespace Deydotci.Web.Ui;

/// <summary>What the frame looks like on a wide and on a narrow screen. Everything else gets its layout from its widgets.</summary>
internal static partial class Shell
{
    private const double AreasWidth = 248, AreasHeight = 60;

    /// <summary>The height of the bar at the top of every page.</summary>
    public const double BarHeight = 56;

    /// <summary>The room for the bars, which stay on the screen while the page scrolls.</summary>
    internal static readonly StyleClass Page = new("page", new() { Padding = EdgeInsets.Only(32, BarHeight + 28, 32, 72) })
    {
        Narrow = new() { Padding = EdgeInsets.Only(20, BarHeight + 20, 20, AreasHeight + 100) },
    };

    internal static readonly StyleClass BesideAreas = new("beside-areas", new() { Margin = EdgeInsets.Only(left: AreasWidth) })
    {
        Narrow = new() { Margin = EdgeInsets.All(0) },
    };

    internal static readonly StyleClass Areas = new("areas", new()
    {
        Position = BoxPosition.Fixed, Top = BarHeight, Bottom = 0, Left = 0, Width = AreasWidth, Layer = 10,
        Padding = EdgeInsets.Symmetric(14, 20), Gap = 2, Background = Colors.SurfaceSubtle,
    })
    {
        Narrow = new()
        {
            Top = Length.Auto, Width = Length.Percent(100), Direction = FlexDirection.Row, Justify = Justify.Center,
            Padding = EdgeInsets.Symmetric(4), Gap = 0, Background = Colors.Surface, BorderTop = new BorderSide(Colors.Border),
        },
    };

    internal static readonly StyleClass AreaItem = new("area", new() { Radius = Radius.Md })
    {
        Narrow = new() { Grow = true, MaxWidth = 128, Height = AreasHeight, Padding = EdgeInsets.All(0), Justify = Justify.Center, FontSize = Length.Rem(0.8125) },
        When = [("current", new() { Color = Colors.Accent, Background = Colors.AccentSoft })],
        NarrowWhen = [("current", new() { Background = Color.Transparent })],
    };

    internal static readonly StyleClass AreaLabel = new("area-label", new()) { Narrow = new() { Direction = FlexDirection.Column, Justify = Justify.Center, Gap = 4, LineHeight = 1.2 } };

    /// <summary>On a narrow screen, all of the page's actions float together above the areas, where a thumb reaches them.</summary>
    internal static readonly StyleClass Actions = new("actions", new())
    {
        Narrow = new()
        {
            Position = BoxPosition.Fixed, Right = 16, Bottom = AreasHeight + 12, Layer = 9, Padding = EdgeInsets.All(4), Gap = 4, Radius = Radius.Full,
            Background = Colors.SurfaceRaised, Border = new BorderSide(Colors.Border), Shadows = [new(Color.WithAlpha(Color.Rgb(0), 0.2), y: 4, blur: 16)],
        },
        NarrowParts = [(Part.Children, new() { Radius = Radius.Full, Border = new BorderSide(Color.Transparent) })],
    };

    internal static readonly StyleClass Toasts = new("toasts", new()) { Narrow = new() { Bottom = AreasHeight + 80 } };

    /// <summary>A toast shows its status with its whole border, in place of the kit's stripe.</summary>
    internal static readonly StyleClass ToastTone = new("toast", new() { Border = new BorderSide(Colors.BorderStrong) })
    {
        When =
        [
            ("success", new() { Border = new BorderSide(Colors.Success) }),
            ("warning", new() { Border = new BorderSide(Colors.Warning) }),
            ("danger", new() { Border = new BorderSide(Colors.Danger) }),
        ],
    };

    internal static readonly StyleClass NameLink = new("name-link", new() { Weight = FontWeight.W600 }) { Hover = new() { Color = Colors.Accent } };

    /// <summary>Holds confidential details and links that work once.</summary>
    internal static readonly StyleClass VaultBox = new("vault", new()
    {
        Background = Colors.Surface, Border = new BorderSide(Colors.Border), Radius = Radius.Md, Padding = EdgeInsets.All(20),
    });

    /// <summary>A message about the page or a form. Its tone is one of the classes below, and <c>empty</c> hides it.</summary>
    internal static readonly StyleClass Notice = new("notice", new() { Padding = EdgeInsets.Symmetric(14, 10), Radius = Radius.Md })
    {
        When = [("warning", Toned(Colors.Warning)), ("danger", Toned(Colors.Danger)), ("empty", new() { Display = BoxDisplay.None })],
    };

    private static BoxStyle Toned(Color tone) => new()
    {
        Border = new BorderSide(Color.Mix(tone, Colors.Border, 40)), Background = Color.Mix(tone, Colors.Surface, 8),
    };
}
