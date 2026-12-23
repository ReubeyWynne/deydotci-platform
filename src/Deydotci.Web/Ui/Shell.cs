using System.Text.Json;
using Deydotci.Theme;
using Deydotci.Web.Attendance;
using Deydotci.Web.Home;
using Deydotci.Web.Members;
using Deydotci.Web.Organisation;
using Deydotci.Web.SignIn;
using Deydotci.Web.Workforce;

namespace Deydotci.Web.Ui;

/// <summary>The areas of an organisation, in the order of its navigation.</summary>
internal enum Area { Overview, Members, Workforce, Attendance, Audit }

/// <summary>
/// Workspace frames, slide-over drawers, confirmation dialogs, command palette, toasts, and shared ledger primitives.
/// Links load whole documents because live pages and CSRF/form state belong to each route.
/// </summary>
internal static class Shell
{
    public const string ToastsKey = "dc-toasts";
    public const string PaletteKey = "cmd-palette";

    private static readonly Signal<string> PaletteQuery = new("dc_palette_q");

    /// <summary>Standalone editorial frame for Home, Invitations, Refusals, and Step-up pages.</summary>
    public static Widget Frame(string? signedInAs, IReadOnlyList<Widget?> content, Widget? headerActions = null) =>
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
            Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 12, children: [
                Link(new ShowHome(), DeydotciBrand.Wordmark(), navigation: LinkNavigation.Document).Class("dc-brand"),
                Expanded(SizedBox()),
                headerActions,
                signedInAs is null ? null : Text($"Signed in as {signedInAs}", TextStyle.Muted).Class("dc-who"),
                signedInAs is null ? null : Forms.PostInline(new SignOut(), "Sign out", [SubmitButton("Sign out", ButtonVariant.Ghost)], enhance: false),
            ]).Class("dc-frame-bar"),
            Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
                .. content,
            ]).Class("dc-canvas dc-canvas-narrow"),
            Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 12, children: [
                DeydotciTheme.ModeSwitcher(),
            ]).Class("dc-frame-footer"),
            ToastRegion(ToastsKey),
        ]).Class("dc-frame");

    /// <summary>
    /// Persistent AppShell workspace for one organisation: warm tinted sidebar rail with org switcher and icon navigation,
    /// compact top bar with command palette trigger, responsive body canvas, toast region, and ⌘K command palette.
    /// </summary>
    public static Widget Organisation(
        OrganisationContext context,
        Area area,
        IReadOnlyList<Widget?> content,
        string? heading,
        string? subtitle = null,
        IReadOnlyList<Widget?>? actions = null,
        Widget? breadcrumb = null,
        IReadOnlyList<Widget?>? overlays = null)
    {
        (Area Area, string Label, IRoute Route, SvgIcon Icon)[] areas =
        [
            (Area.Overview, "Overview", new ShowOrganisation(context.Id), DeydotciIcons.Overview),
            .. context.CanDelegate ? [(Area.Members, "Members", new ListMembers(context.Id), DeydotciIcons.Members)] : Array.Empty<(Area, string, IRoute, SvgIcon)>(),
            (Area.Workforce, "Workforce", new ListWorkers(context.Id), DeydotciIcons.Workforce),
            .. context.CanReadTime ? [(Area.Attendance, "Attendance", new ListTime(context.Id), DeydotciIcons.Attendance)] : Array.Empty<(Area, string, IRoute, SvgIcon)>(),
            .. context.CanAudit ? [(Area.Audit, "Audit", new ListDisclosures(context.Id), DeydotciIcons.Audit)] : Array.Empty<(Area, string, IRoute, SvgIcon)>(),
        ];

        var topTitle = Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 8, children: [
            Link(new ShowHome(), DeydotciBrand.Wordmark(), navigation: LinkNavigation.Document).Class("dc-brand"),
            Text("/").Class("dc-crumb-slash").Attr("aria-hidden", "true"),
            Text(context.Name).Class("dc-crumb-org"),
        ]);

        var topActions = Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 8, children: [
            RawButton(Row(mainAxisSize: MainAxisSize.Min, crossAxisAlignment: CrossAxisAlignment.Center, spacing: 8, children: [
                Icon(DeydotciIcons.Search, 14),
                Text("Jump to…"),
                Text("⌘K").Class("dc-kbd"),
            ]), command: Command.ShowModal(PaletteKey)).Class("dc-cmd-trigger").Attr("type", "button").Attr("aria-label", "Open command palette"),
        ]);

        var switcherItems = new List<MenuItem>();
        foreach (var org in context.Organisations)
            switcherItems.Add(new MenuItem(org.Name) { Href = new ShowOrganisation(org.Id).Url, Navigation = LinkNavigation.Document });
        if (!context.Organisations.Any(o => o.Id == context.Id))
            switcherItems.Add(new MenuItem(context.Name) { Href = new ShowOrganisation(context.Id).Url, Navigation = LinkNavigation.Document });
        switcherItems.Add(new MenuItem("All organisations") { Href = new ShowHome().Url, Navigation = LinkNavigation.Document });

        var sidebar = Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
            Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 16, children: [
                Container(child: Menu("org-switcher", context.Name, switcherItems, ButtonVariant.Outline)).Class("dc-org-switcher"),
                Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 2, children: [
                    .. areas.Select(a => NavLink(a.Route, a.Label, a.Icon, a.Area == area)),
                ]).Class("dc-sidebar-nav").Attr("aria-label", context.Name),
            ]).Class("dc-sidebar-top"),
            Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 10, children: [
                Text($"Signed in as {context.SignedInAs}", TextStyle.Muted).Class("dc-who"),
                DeydotciTheme.ModeSwitcher(),
                Forms.PostInline(new SignOut(), "Sign out", [SubmitButton("Sign out", ButtonVariant.Ghost)], enhance: false),
            ]).Class("dc-sidebar-footer"),
        ]).Class("dc-sidebar");

        var paletteCommands = new List<PaletteCommand>();
        foreach (var a in areas)
            paletteCommands.Add(PaletteCommand.Link(a.Label, a.Route, navigation: LinkNavigation.Document, group: context.Name, description: $"Open {a.Label}"));
        foreach (var org in context.Organisations.Where(o => o.Id != context.Id))
            paletteCommands.Add(PaletteCommand.Link(org.Name, new ShowOrganisation(org.Id), navigation: LinkNavigation.Document, group: "Switch organisation", description: "Switch workspace"));
        paletteCommands.Add(PaletteCommand.Link("All organisations", new ShowHome(), navigation: LinkNavigation.Document, group: "Navigation", description: "Return to home"));

        var pageHead = heading is null && breadcrumb is null && (actions is null || actions.Count == 0) ? null
            : Row(children: [
                Expanded(Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
                    breadcrumb,
                    heading is null ? null : Headline(heading),
                    subtitle is null ? null : Text(subtitle, TextStyle.Muted),
                ]).Class("dc-page-head-copy")),
                actions is { Count: > 0 } ? Row(children: actions).Class("dc-page-head-actions") : null,
            ]).Class("dc-page-head");

        var body = Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
            pageHead,
            .. content,
            ToastRegion(ToastsKey),
            CommandPalette(PaletteKey, PaletteQuery, paletteCommands, title: "Jump to", placeholder: "Search areas or organisations…"),
            .. overlays ?? [],
        ]).Class("dc-canvas");

        return AppShell(topTitle, sidebar, body, actions: topActions).Class("dc-shell");
    }

    private static Widget NavLink(IRoute route, string label, SvgIcon icon, bool active)
    {
        var link = Link(route, Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 10, children: [
            Icon(icon, 16).Class("dc-nav-icon"),
            Text(label),
        ]), navigation: LinkNavigation.Document).Class("dc-nav-link");
        return active ? link.Attr("aria-current", "page") : link;
    }

    /// <summary>An open-paper ruled section with an optional header action slot and quiet description.</summary>
    public static Widget Section(string title, IReadOnlyList<Widget?> children, string? note = null, IReadOnlyList<Widget?>? actions = null, Key? key = null) =>
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, key: key, children: [
            Row(children: [
                Expanded(Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
                    Heading(HeadingLevel.H2, title, TextStyle.Title),
                    note is null ? null : Text(note, TextStyle.Muted).Class("dc-section-note"),
                ]).Class("dc-section-title-group")),
                actions is { Count: > 0 } ? Row(children: actions).Class("dc-section-actions") : null,
            ]).Class("dc-section-head"),
            .. children,
        ]).Class("dc-section");

    /// <summary>A right-hand slide-over drawer on desktop and a native swipe-down bottom sheet on mobile.</summary>
    public static Widget Drawer(Key key, string title, Widget body, string? subtitle = null) =>
        Sheet(key, title, Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 16, children: [
            subtitle is null ? null : Text(subtitle, TextStyle.Muted),
            body,
        ])).Class("dc-drawer").StaysOpen();

    /// <summary>A compact confirmation dialog for destructive actions with Cancel focused first.</summary>
    public static Widget ConfirmAction(Key key, string title, string message, IRoute action, string formLabel, string confirmLabel, IReadOnlyList<Widget?>? hiddenFields = null, bool enhance = true) =>
        CompactDialog(key, title, Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 16, children: [
            Text(message),
            Forms.Post(action, formLabel, [
                .. hiddenFields ?? [],
                Row(mainAxisAlignment: MainAxisAlignment.End, spacing: 8, children: [
                    Button("Cancel", variant: ButtonVariant.Outline, command: Command.Close(key)).Attr("autofocus"),
                    SubmitButton(confirmLabel, ButtonVariant.Danger),
                ]).Class("dc-form-actions"),
            ], formKey: key.Value, enhance: enhance),
        ])).Attr("role", "alertdialog").StaysOpen();

    /// <summary>The browser owns the <c>open</c> attribute of a dialog. Without this, a patch of an open dialog closes it.</summary>
    private static Widget StaysOpen(this Widget dialog) => dialog.Attr("data-preserve-attr", "open");

    /// <summary>A button that opens a drawer or dialog while optionally pre-selecting a field value inside it.</summary>
    public static Widget OpenPreselected(string label, string dialogId, string fieldName, string value, ButtonVariant variant = ButtonVariant.Outline) =>
        Button(label, variant: variant, command: Command.ShowModal(dialogId))
            .Attr("data-preselect-field", fieldName)
            .Attr("data-preselect-value", value);

    public static Widget Kpi(string value, string label, string? className = null) =>
        Column(crossAxisAlignment: CrossAxisAlignment.Start, children: [
            Text(value).Class("dc-kpi-value figure"),
            Text(label).Class("dc-kpi-label"),
        ]).Class(className is null ? "dc-kpi" : $"dc-kpi {className}");

    public static Widget Go(IRoute route, string label, string cssClass = "dc-link") =>
        Link(route, Text(label), navigation: LinkNavigation.Document).Class(cssClass);

    public static Widget FilterBar(string listId, string placeholder, string? countId = null, string? initialCount = null) =>
        Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 12, children: [
            Expanded(RawInput(new Signal<string>("dc_filter_" + new string([.. listId.Where(char.IsAsciiLetterOrDigit)])),
                type: InputType.Search, placeholder: placeholder)
                .Class("ui-field dc-filter-input")
                .Attr("aria-label", placeholder)
                .Attr("data-filter-list", listId)
                .Attr("data-filter-count", countId ?? "")),
            countId is null ? null : Text(initialCount ?? "", TextStyle.Muted).Attr("id", countId).Class("dc-filter-count"),
        ]).Class("dc-filter-bar");

    /// <summary>Links to the pages of a list, when it has more than one.</summary>
    public static Widget? Pages(Paging paging, Func<int, IRoute> page) => paging.PageCount <= 1 ? null
        : Row(spacing: 12, crossAxisAlignment: CrossAxisAlignment.Center, children: [
            paging.Page > 1 ? Go(page(paging.Page - 1), "Previous") : null,
            Text($"Page {paging.Page} of {paging.PageCount}", TextStyle.Muted).Class("dc-num"),
            paging.Page < paging.PageCount ? Go(page(paging.Page + 1), "Next") : null,
        ]).Class("dc-pager");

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
        Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 12, children: [
            Expanded(Text($"{grant.Role} on {grant.Scope}{(grant.Until is { } until ? $", until {until:d MMM yyyy}" : "")}")),
            StatusDot(grant.Status switch
            {
                GrantStatus.Active => Status.Success,
                GrantStatus.Scheduled => Status.Neutral,
                GrantStatus.Expired => Status.Warning,
                _ => Status.Danger,
            }, Labels.Of(grant.Status)),
            action,
        ]).Class("dc-ledger-row");

    /// <summary>A patch that appends a transient toast notification to the workspace ToastRegion.</summary>
    public static Patch ToastPatch(string message, Status status = Status.Success, string? title = null) =>
        Patch.Append(ToastsKey, Toast("t-" + Guid.NewGuid().ToString("N")[..8], message, status, title));

    /// <summary>A patch that closes a modal dialog or slide-over drawer by element ID.</summary>
    public static Patch CloseOverlay(string id)
    {
#pragma warning disable HW0004 // Value is JSON-encoded via JsonEncodedText before interpolation.
        return Patch.Script($"document.getElementById({JsString(id)})?.close()");
#pragma warning restore HW0004
    }

    /// <summary>Escapes a string literal safely for inline Patch.Script without reflection.</summary>
    public static string JsString(string value) =>
        JsonEncodedText.Encode(value).ToString() is var encoded ? $"\"{encoded}\"" : "\"\"";
}
