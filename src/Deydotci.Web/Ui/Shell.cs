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
    public const string Css = """
        .platform { box-sizing: border-box; width: 100%; max-width: 60rem; margin-inline: auto; padding: 1.5rem 1.25rem 3rem; height: auto; min-height: 100%; }
        .platform a:not(.ui-tab, .brand) { color: var(--ui-accent); text-decoration: underline; text-underline-offset: 0.2em; }
        .brand { font-weight: 700; color: var(--hw-ink); text-decoration: none; }
        .invitation-link { font-family: var(--ui-font-mono); overflow-wrap: anywhere; user-select: all; }
        .notice:empty { display: none; }
        .fold { display: block; }
        .fold > summary { display: list-item; list-style: disclosure-closed inside; width: fit-content; cursor: pointer; color: var(--ui-accent); padding-block: 0.25rem; }
        .fold > summary > * { display: inline; }
        .fold[open] > summary { list-style-type: disclosure-open; margin-bottom: 0.75rem; }
        .masked { letter-spacing: 0.1em; }
        """;
}

/// <summary>The areas of an organisation, in the order of its navigation.</summary>
internal enum Area { Overview, Members, Workforce, Attendance, Audit }

/// <summary>
/// The frames around every page. Links load whole documents, because each form carries IDs for one submission, and a page
/// that Datastar patches in would keep the old ones.
/// </summary>
internal static class Shell
{
    public static Widget Frame(string? signedInAs, IReadOnlyList<Widget?> content) =>
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 24, children: [
            Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 16, children: [
                Expanded(Row(children: [Go(new ShowHome(), "deydotci").Class("brand")])),
                signedInAs is null ? null : Text($"Signed in as {signedInAs}", TextStyle.Muted),
                signedInAs is null ? null : Forms.PostInline(new SignOut(), "Sign out", [SubmitButton("Sign out", ButtonVariant.Ghost)]),
            ]),
            Rule(),
            .. content,
        ]).Class("platform");

    /// <summary>A page of one organisation, with links to the areas that the member can open.</summary>
    public static Widget Organisation(OrganisationContext context, Area area, IReadOnlyList<Widget?> content)
    {
        (Area Area, string Label, IRoute Route)[] areas =
        [
            (Area.Overview, "Overview", new ShowOrganisation(context.Id)),
            .. context.CanDelegate ? [(Area.Members, "Members", new ListMembers(context.Id))] : Array.Empty<(Area, string, IRoute)>(),
            (Area.Workforce, "Workforce", new ListWorkers(context.Id)),
            .. context.CanReadTime ? [(Area.Attendance, "Attendance", new ListTime(context.Id))] : Array.Empty<(Area, string, IRoute)>(),
            .. context.CanAudit ? [(Area.Audit, "Disclosure audit", new ListDisclosures(context.Id))] : Array.Empty<(Area, string, IRoute)>(),
        ];
        return Frame(context.SignedInAs, [
            Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 4, children: [Label("ROOT ORGANISATION"), Headline(context.Name)]),
            // The look of the kit's RouteTabs, whose links are always Datastar requests.
            Container(tag: SemanticTag.Nav, child: Row(children:
                [.. areas.Select(a => a.Area == area ? Go(a.Route, a.Label).Class("ui-tab").Attr("aria-current", "page") : Go(a.Route, a.Label).Class("ui-tab"))])
                .Class("ui-tablist")).Class("ui-tabs-nav").Attr("aria-label", context.Name),
            .. content,
        ]);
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
