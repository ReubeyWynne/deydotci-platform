namespace Deydotci.Web.Ui;

/// <summary>
/// Workspace frames, slide-over drawers, confirmation dialogs, toasts, and shared ledger primitives.
/// </summary>
internal static partial class Shell
{
    public const string ToastsKey = "dc-toasts";

    /// <summary>
    /// The layout around every page, which <c>Program.cs</c> gives to the pages' route group. A route can answer with a page of
    /// its organisation or with a refusal, so the page decides which frame it gets, and not the route.
    /// </summary>
    public static Widget Layout(Widget body, Page page) => page is IOrganisationPage inside
        ? Organisation(inside.Context, inside.Area, body)
        : Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
            TopBar.Of((page as IAccountPage)?.SignedInAs),
            Canvas(body, 896),
            ToastRegion(ToastsKey).Styled(Toasts),
        ]);

    /// <summary>
    /// The areas are a rail beside the page on a wide screen, and a bar at the bottom of a narrow one, where a thumb reaches
    /// them. A phone also keeps the page's actions there.
    /// </summary>
    private static Widget Organisation(OrganisationContext context, Area area, Widget body) =>
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
            // Ctrl+K opens the first finder of the document, so this one comes before the bar's.
            JumpTo.Finder(context),
            TopBar.Of(context),
            Column(tag: SemanticTag.Nav, crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
                .. AreaLink.Of(context).Select(link => NavLink(link, link.Area == area)),
            ]).Styled(Areas).Attr("aria-label", context.Name),
            Canvas(body, 1088).Styled(BesideAreas),
            ToastRegion(ToastsKey).Styled(Toasts),
        ]);

    private static Widget Canvas(Widget body, double width) =>
        Column(tag: SemanticTag.Main, crossAxisAlignment: CrossAxisAlignment.Center, children: [
            ConstrainedBox(maxWidth: width, child: body),
        ]).Styled(Page);

    /// <summary>What a page puts inside the layout: its heading with any actions, its content, and the dialogs that these open.</summary>
    public static Widget Content(
        IReadOnlyList<Widget?> content,
        string? heading = null,
        string? subtitle = null,
        IReadOnlyList<Widget?>? actions = null,
        Widget? breadcrumb = null,
        IReadOnlyList<Widget?>? overlays = null)
    {
        var head = heading is null ? null
            : Row(crossAxisAlignment: CrossAxisAlignment.End, spacing: 24, children: [
                Expanded(Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 6, children: [
                    breadcrumb,
                    Headline(heading),
                    subtitle is null ? null : Subtitle(subtitle),
                ])),
                actions?.Any(action => action is not null) == true
                    ? Row(mainAxisSize: MainAxisSize.Min, spacing: 8, children: actions).Styled(Actions) : null,
            ]).Ruled(20);
        return Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 32, children: [head, .. content, .. overlays ?? []]);
    }

    /// <summary>The line under the page's heading. A patch replaces it when an action changes what it says.</summary>
    public static Widget Subtitle(string text) => Text(text, TextStyle.Muted, key: "page-subtitle");

    private static Widget NavLink(AreaLink area, bool active)
    {
        var link = Link(area.Route, Row(mainAxisSize: MainAxisSize.Min, spacing: 10, children: [Icon(area.Icon, 18), Text(area.Label)]).Styled(AreaLabel),
            navigation: LinkNavigation.Document).Class("ui-nav-item").Styled(AreaItem);
        return active ? link.Class("current").Attr("aria-current", "page") : link;
    }

    /// <summary>An open-paper ruled section with an optional header action slot and quiet description.</summary>
    public static Widget Section(string title, IReadOnlyList<Widget?> children, string? note = null, IReadOnlyList<Widget?>? actions = null, Key? key = null) =>
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 16, key: key, children: [
            SectionHead(title, note, actions).Ruled(10, strong: true),
            .. children,
        ]);

    /// <summary>The title of a section, with its actions beside it.</summary>
    public static Widget SectionHead(string title, string? note = null, IReadOnlyList<Widget?>? actions = null) =>
        Row(crossAxisAlignment: CrossAxisAlignment.End, spacing: 16, children: [
            Expanded(Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 3, children: [
                Heading(HeadingLevel.H2, title, TextStyle.Title),
                note is null ? null : Text(note, TextStyle.Muted),
            ])),
            actions?.Any(action => action is not null) == true ? Row(mainAxisSize: MainAxisSize.Min, spacing: 8, children: actions) : null,
        ]);

    /// <summary>One row of a list, above a hairline.</summary>
    public static Widget LedgerRow(params IReadOnlyList<Widget?> children) =>
        Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 12, children: children).Ruled(12, above: 12);

    /// <summary>Draws a hairline below a widget.</summary>
    public static Widget Ruled(this Widget child, double below, double above = 0, bool strong = false) => child.Decorate(new()
    {
        Padding = EdgeInsets.Only(top: above, bottom: below),
        BottomBorder = new BorderSide(strong ? Colors.BorderStrong : Colors.Border),
    });

    /// <summary>A right-hand slide-over drawer on desktop and a native swipe-down bottom sheet on mobile.</summary>
    public static Widget Drawer(Key key, string title, Widget body, string? subtitle = null) =>
        Sheet(key, title, placement: SheetPlacement.End, body: Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 16, children: [
            subtitle is null ? null : Text(subtitle, TextStyle.Muted),
            body,
        ]));

    /// <summary>A compact confirmation dialog for destructive actions with Cancel focused first.</summary>
    public static Widget ConfirmAction(Key key, string title, string message, IRoute action, string formLabel, string confirmLabel, IReadOnlyList<Widget?>? hiddenFields = null, bool enhance = true) =>
        CompactDialog(key, title, Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 16, children: [
            Text(message),
            Forms.Post(action, formLabel, [
                .. hiddenFields ?? [],
                Row(mainAxisAlignment: MainAxisAlignment.End, spacing: 8, children: [
                    Button("Cancel", variant: ButtonVariant.Outline, command: Command.Close(key)).Attr("autofocus"),
                    SubmitButton(confirmLabel, ButtonVariant.Danger),
                ]),
            ], formKey: key.Value, enhance: enhance),
        ])).Attr("role", "alertdialog");

    /// <summary>A button that copies <paramref name="value"/>, through Hyper's clipboard script. The text beside it announces the result.</summary>
    public static Widget Copy(string label, string value) => Row(mainAxisSize: MainAxisSize.Min, children: [
        new CopyButton(label, value).Class("ui-btn ui-outline"),
        Text("").Class("ui-visually-hidden").Attr("aria-live", "polite"),
    ]);

    /// <summary>The kit disables a button that has neither a command nor an action, and only an attribute gives this one its action.</summary>
    private sealed record CopyButton(string Label, string Value) : Widget
    {
        protected override (bool Width, bool Height) Expands(RenderContext ctx) => (false, false);

        protected override void RenderCore(RenderContext ctx)
        {
            var button = ctx.Element("button", Key, (false, false)).Attr("type", "button").Attr("data-copy", Value);
            button.Open();
            RenderChild(Text(Label).Attr("data-copy-label", ""), ctx.Child(new LayoutContext { BoundedWidth = false, BoundedHeight = false }));
            button.Close();
        }
    }

    public static Widget Kpi(string value, string label, string? className = null) =>
        Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 3, children: [
            Text(value, TextStyle.Headline with { Tabular = true }).Class("ui-heading figure"),
            Text(label, TextStyle.Small with { Color = Colors.InkMuted }),
        ]).Class(className ?? "");

    public static Widget Kpis(IReadOnlyList<Widget?> children, Key? key = null) =>
        AutoGrid(140, children, spacing: 32, runSpacing: 16, key: key).Ruled(20);

    /// <summary>A link whose text is the name of what it opens, such as a person in a list.</summary>
    public static Widget Open(IRoute route, string name) => Link(route, Text(name), navigation: LinkNavigation.Document).Styled(NameLink);

    /// <summary>Links to the pages of a list, when it has more than one.</summary>
    public static Widget? Pages(Paging paging, Func<int, IRoute> page) => paging.PageCount <= 1 ? null
        : Row(spacing: 12, crossAxisAlignment: CrossAxisAlignment.Center, children: [
            paging.Page > 1 ? Go(page(paging.Page - 1), "Previous") : null,
            Text($"Page {paging.Page} of {paging.PageCount}", TextStyle.Muted with { Tabular = true }),
            paging.Page < paging.PageCount ? Go(page(paging.Page + 1), "Next") : null,
        ]);

    public static Widget Dot(WorkStatus status) => StatusDot(status switch
    {
        WorkStatus.Current => Status.Success,
        WorkStatus.Upcoming => Status.Neutral,
        _ => Status.Warning,
    }, Labels.Of(status));

    public static Widget Dot(TimeState state) => StatusDot(state switch
    {
        TimeState.Approved => Status.Success,
        TimeState.Recorded => Status.Neutral,
        _ => Status.Warning,
    }, Labels.Of(state));

    public static Widget Grant(GrantView grant, Widget? action = null) =>
        LedgerRow(
            Expanded(Text($"{grant.Role} on {grant.Scope}{(grant.Until is { } until ? $", until {until:d MMM yyyy}" : "")}")),
            StatusDot(grant.Status switch
            {
                GrantStatus.Active => Status.Success,
                GrantStatus.Scheduled => Status.Neutral,
                GrantStatus.Expired => Status.Warning,
                _ => Status.Danger,
            }, Labels.Of(grant.Status)),
            action);

    /// <summary>A patch that appends a transient toast notification to the workspace ToastRegion.</summary>
    public static Patch ToastPatch(string message, Status status = Status.Success, string? title = null) =>
        Patch.Append(ToastsKey, Toast("t-" + Guid.NewGuid().ToString("N")[..8], message, status, title)
            .Styled(ToastTone).Class(status switch { Status.Danger => "danger", Status.Warning => "warning", Status.Success => "success", _ => "" }));
}
