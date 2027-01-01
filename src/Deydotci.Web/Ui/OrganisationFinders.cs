using Deydotci.Theme;
using Deydotci.Web.Client;
using Deydotci.Web.Home;
using Deydotci.Web.Organisation;

namespace Deydotci.Web.Ui;

/// <summary>Finds another organisation of the viewer. It never lists them all, because one person can have very many.</summary>
[Route("GET /orgs/{Org}/switch")]
public sealed partial record SwitchOrganisation(string Org, string? Q = null)
{
    private const string Key = "org-finder";

    public static async Task<IResult> Handle(SwitchOrganisation route, IPlatformApi api, CancellationToken cancellation)
    {
        var matches = await api.FindOrganisations(route.Org, route.Q, cancellation);
        return Patch.Widgets(Results([.. matches.Rows.Select(Command)], matches.More))
            .WithDocumentAt(!string.IsNullOrWhiteSpace(route.Q) && matches.Rows.FirstOrDefault() is { } best ? new ShowOrganisation(best.Id) : new ShowHome());
    }

    /// <summary>The name of the open organisation, as the button that opens the search.</summary>
    internal static Widget Finder(OrganisationContext context) => Ui.Finder.Of(Key, "Switch organisation", "Search your organisations…",
        new SwitchOrganisation(context.Id), Results([], more: false),
        trigger: Row(mainAxisSize: MainAxisSize.Min, spacing: 4, children: [
            Flexible(Text(context.Name, new TextStyle { NoWrap = true, Overflow = TextOverflow.Ellipsis })), Icon(DeydotciIcons.ChevronDown, 14),
        ]).Class("dc-bar-label"));

    internal static PaletteCommand Command(OrganisationLink organisation) =>
        PaletteCommand.Link(organisation.Name, new ShowOrganisation(organisation.Id), navigation: LinkNavigation.Document);

    private static Widget Results(IReadOnlyList<PaletteCommand> found, bool more) => CommandPaletteList(Key,
        [.. found, PaletteCommand.Link("All organisations", new ShowHome(), navigation: LinkNavigation.Document)],
        statusText: more ? $"The first {found.Count} by name. Type to find another."
            : found.Count switch { 0 => "No other organisation matches.", 1 => "1 other organisation", var count => $"{count} other organisations" });
}

/// <summary>Finds an area of the open organisation, or another organisation, from the keyboard.</summary>
[Route("GET /orgs/{Org}/jump")]
public sealed partial record JumpTo(string Org, string? Q = null)
{
    internal const string Key = "jump-finder";

    public static async Task<IResult> Handle(JumpTo route, IPlatformApi api, CancellationToken cancellation)
    {
        var search = route.Q?.Trim() ?? "";
        var matches = await api.FindOrganisations(route.Org, search, cancellation);
        var areas = AreaLink.Of(matches.Context).Where(area => area.Label.Contains(search, StringComparison.OrdinalIgnoreCase)).ToArray();
        return Patch.Widgets(Results(matches.Context, areas, search.Length == 0 ? [] : [.. matches.Rows])).WithDocumentAt(
            areas.FirstOrDefault()?.Route ?? (matches.Rows.FirstOrDefault() is { } best ? new ShowOrganisation(best.Id) : new ShowOrganisation(route.Org)));
    }

    internal static Widget Finder(OrganisationContext context) => Ui.Finder.Of(Key, "Jump to", "Search areas or organisations…",
        new JumpTo(context.Id), Results(context, AreaLink.Of(context), []));

    private static Widget Results(OrganisationContext context, IReadOnlyList<AreaLink> areas, IReadOnlyCollection<OrganisationLink> organisations) => CommandPaletteList(Key, [
        .. areas.Select(area => PaletteCommand.Link(area.Label, area.Route, navigation: LinkNavigation.Document, group: context.Name, icon: area.Icon)),
        .. organisations.Select(organisation => SwitchOrganisation.Command(organisation) with { Group = "Switch organisation" }),
    ], emptyText: "Try another name.", statusText: (areas.Count + organisations.Count) switch { 0 => "Nothing matches.", 1 => "1 result", var count => $"{count} results" });
}
