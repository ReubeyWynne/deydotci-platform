namespace Deydotci.Theme;

/// <summary>Consistent 16px icons used across workspace navigation and actions.</summary>
public static class DeydotciIcons
{
    public static SvgIcon Overview => IconName.Layout;
    public static SvgIcon Members => IconName.User;
    public static SvgIcon Workforce => IconName.Folder;
    public static SvgIcon Attendance => IconName.Clock;
    public static SvgIcon Audit => IconName.Lock;
    public static SvgIcon Search => IconName.Search;
    public static SvgIcon Plus => IconName.Plus;
    public static SvgIcon ChevronDown => IconName.ChevronDown;
    public static SvgIcon Copy => IconName.Copy;
    public static SvgIcon Download => IconName.Download;
    public static SvgIcon Edit => IconName.Edit;
    public static SvgIcon Eye => IconName.Eye;
    public static SvgIcon Building => IconName.Home;
    public static SvgIcon ArrowLeft => IconName.ArrowLeft;

    /// <summary>A screen, for the colour mode that follows the device.</summary>
    public static SvgIcon SystemMode { get; } = SvgIcon.FromShapes("0 0 24 24", [
        SvgNode.Rect(3, 4, 18, 12, ("rx", "2")),
        SvgNode.Path("M9 20h6M12 16v4"),
    ]);
}
