namespace Deydotci.Platform.Signals;

/// <summary>
/// Writes changes as text, one entry for each organisation, such as <c>0f…9a Access,Workforce</c>. PostgreSQL and the
/// pages both receive this form.
/// </summary>
public static class ChangeMessage
{
    /// <summary>PostgreSQL limits one notification to 8,000 bytes, and an entry takes about 70.</summary>
    private const int EntriesPerNotification = 100;

    private const char Between = ';';

    public static IEnumerable<string> Entries(IEnumerable<Change> changes) =>
        changes.GroupBy(change => change.Tenant).Select(organisation => $"{organisation.Key} {string.Join(',', organisation.Select(change => change.Area).Order())}");

    public static IEnumerable<string> Notifications(IEnumerable<Change> changes) =>
        Entries(changes).Chunk(EntriesPerNotification).Select(entries => string.Join(Between, entries));

    /// <summary>During a release, a newer copy can name an area that this one doesn't have. The change then counts for every area.</summary>
    public static Change[] Read(string notification) => [.. notification.Split(Between, StringSplitOptions.RemoveEmptyEntries).SelectMany(entry =>
    {
        var separator = entry.IndexOf(' ');
        var tenant = entry[..separator];
        var names = entry[(separator + 1)..].Split(',');
        var areas = names.All(name => Enum.TryParse<ChangeArea>(name, out _)) ? names.Select(Enum.Parse<ChangeArea>) : Enum.GetValues<ChangeArea>();
        return areas.Select(area => new Change(tenant, area));
    })];
}
