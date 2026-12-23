using Deydotci.Web.Attendance;
using Deydotci.Web.Home;
using Deydotci.Web.Members;
using Deydotci.Web.Organisation;
using Deydotci.Web.SignIn;
using Deydotci.Web.Workforce;

namespace Deydotci.Web.Ui;

/// <summary>The rules that the kit has no widget for. Everything else comes from the kit's Drafting theme.</summary>
internal static class Look
{
    public static readonly string Css = Read();

    /// <summary>The kit's theme without boxes: rules and space separate the sections.</summary>
    public static readonly ThemeData Theme = Drafting.Theme.With(Tokens.PanelStyle, "ruled");

    private static string Read()
    {
        using var stream = typeof(Look).Assembly.GetManifestResourceStream("look.css") ?? throw new InvalidOperationException("The build left out look.css.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

/// <summary>The areas of an organisation, in the order of its navigation.</summary>
internal enum Area { Overview, Members, Workforce, Attendance, Audit }

/// <summary>
/// The frames around every page. Links load whole documents, because each form carries IDs for one submission, and a page
/// that Datastar patches in would keep the old ones.
/// </summary>
internal static class Shell
{
    public static Widget Frame(string? signedInAs, IReadOnlyList<Widget?> content, Widget? where = null) =>
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 24, children: [
            Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 16, children: [
                Expanded(Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 8, children: [Go(new ShowHome(), "deydotci").Class("brand plain"), where is null ? null : Text("/").Class("slash").Attr("aria-hidden", "true"), where])),
                signedInAs is null ? null : Text($"Signed in as {signedInAs}", TextStyle.Muted).Class("who"),
                signedInAs is null ? null : Forms.PostInline(new SignOut(), "Sign out", [SubmitButton("Sign out", ButtonVariant.Ghost)]),
            ]).Class("top"),
            .. content,
        ]).Class("platform");

    /// <summary>
    /// A page of one organisation, with links to the areas that the member can open. A page without a
    /// <paramref name="heading"/> brings one of its own.
    /// </summary>
    public static Widget Organisation(OrganisationContext context, Area area, IReadOnlyList<Widget?> content, string? heading)
    {
        (Area Area, string Label, IRoute Route)[] areas =
        [
            (Area.Overview, "Overview", new ShowOrganisation(context.Id)),
            .. context.CanDelegate ? [(Area.Members, "Members", new ListMembers(context.Id))] : Array.Empty<(Area, string, IRoute)>(),
            (Area.Workforce, "Workforce", new ListWorkers(context.Id)),
            .. context.CanReadTime ? [(Area.Attendance, "Attendance", new ListTime(context.Id))] : Array.Empty<(Area, string, IRoute)>(),
            .. context.CanAudit ? [(Area.Audit, "Audit", new ListDisclosures(context.Id))] : Array.Empty<(Area, string, IRoute)>(),
        ];
        return Frame(context.SignedInAs, [
            // The look of the kit's RouteTabs, whose links are always Datastar requests.
            Container(tag: SemanticTag.Nav, child: Row(children:
                [.. areas.Select(a => a.Area == area ? Go(a.Route, a.Label).Class("ui-tab").Attr("aria-current", "page") : Go(a.Route, a.Label).Class("ui-tab"))])
                .Class("ui-tablist")).Class("ui-tabs-nav").Attr("aria-label", context.Name),
            heading is null ? null : Headline(heading),
            .. content,
        ], Text(context.Name).Class("where"));
    }

    public static Widget Section(string title, IReadOnlyList<Widget?> children, string? note = null) =>
        Panel(title, Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 16, children: [
            note is null ? null : Text(note, TextStyle.Muted),
            .. children,
        ]));

    public static Widget Go(IRoute route, string label) => Link(route, Text(label), navigation: LinkNavigation.Document);

    /// <summary>Links to the pages of a list, when it has more than one.</summary>
    public static Widget? Pages(Paging paging, Func<int, IRoute> page) => paging.PageCount <= 1 ? null
        : Row(spacing: 12, crossAxisAlignment: CrossAxisAlignment.Center, children: [
            paging.Page > 1 ? Go(page(paging.Page - 1), "Previous") : null,
            Text($"Page {paging.Page} of {paging.PageCount}", TextStyle.Muted),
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
        Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 10, children: [
            Expanded(Text($"{grant.Role} on {grant.Scope}{(grant.Until is { } until ? $", until {until:d MMM yyyy}" : "")}")),
            StatusDot(grant.Status switch
            {
                GrantStatus.Active => Status.Success,
                GrantStatus.Scheduled => Status.Neutral,
                GrantStatus.Expired => Status.Warning,
                _ => Status.Danger,
            }, Labels.Of(grant.Status)),
            action,
        ]);
}
