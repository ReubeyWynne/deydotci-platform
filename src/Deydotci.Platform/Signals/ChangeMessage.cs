namespace Deydotci.Platform.Signals;

/// <summary>
/// Writes changes as text, one entry for each organisation, such as <c>0f…9a Access,Workforce,Workforce:3c…|8d…</c>. PostgreSQL
/// and the pages both receive this form.
/// </summary>
/// <remarks>
/// Every area that changed appears once by its plain name, exactly as before resources existed. When only some resources of
/// the area changed, a second word follows, such as <c>Workforce:3c…|8d…</c>. A reader that doesn't know resources then finds
/// the whole area, which makes it read more often and never less. A reader that knows them uses the second word and finds
/// only those resources. An area with a plain name alone means that any part of it may have changed.
/// </remarks>
public static class ChangeMessage
{
    /// <summary>PostgreSQL limits one notification to 8,000 bytes. One entry stays under 4,500.</summary>
    private const int LongestNotification = 7000;

    /// <summary>More resources than this in one area of one organisation count as the whole area.</summary>
    public const int ResourcesPerArea = 20;

    private const int LongestResource = 40;

    private const char Between = ';', Inside = ':', Join = '|';

    /// <summary>A resource travels as plain text between separators, so it may not hold any.</summary>
    public static bool CanCarry(string? resource) =>
        resource is { Length: > 0 and <= LongestResource } && resource.All(letter => char.IsAsciiLetterOrDigit(letter) || letter is '-' or '_');

    public static IEnumerable<string> Entries(IEnumerable<Change> changes) =>
        changes.GroupBy(change => change.Tenant).Select(organisation => $"{organisation.Key} {string.Join(',', Words(organisation))}");

    private static IEnumerable<string> Words(IEnumerable<Change> organisation)
    {
        foreach (var area in organisation.GroupBy(change => change.Area).OrderBy(area => area.Key))
        {
            yield return area.Key.ToString();
            var resources = area.Select(change => change.Resource).ToArray();
            // A change of the whole area hides every resource of it.
            if (resources.Length <= ResourcesPerArea && resources.All(CanCarry))
                yield return $"{area.Key}{Inside}{string.Join(Join, resources.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))}";
        }
    }

    public static IEnumerable<string> Notifications(IEnumerable<Change> changes)
    {
        var text = new System.Text.StringBuilder();
        foreach (var entry in Entries(changes))
        {
            if (text.Length > 0 && text.Length + 1 + entry.Length > LongestNotification)
            {
                yield return text.ToString();
                text.Clear();
            }
            if (text.Length > 0) text.Append(Between);
            text.Append(entry);
        }
        if (text.Length > 0) yield return text.ToString();
    }

    /// <summary>During a release, a newer copy can name an area that this one doesn't have. The change then counts for every area.</summary>
    public static Change[] Read(string notification) => [.. notification.Split(Between, StringSplitOptions.RemoveEmptyEntries).SelectMany(entry =>
    {
        var separator = entry.IndexOf(' ');
        var tenant = entry[..separator];
        var words = entry[(separator + 1)..].Split(',');
        var plain = words.Where(word => !word.Contains(Inside)).ToArray();
        var scoped = words.Where(word => word.Contains(Inside)).Select(word => word.Split(Inside, 2)).ToArray();
        if (!plain.All(name => Enum.TryParse<ChangeArea>(name, out _)) || !scoped.All(word => Enum.TryParse<ChangeArea>(word[0], out _)))
            return Enum.GetValues<ChangeArea>().Select(area => new Change(tenant, area));
        return plain.Select(Enum.Parse<ChangeArea>).Concat(scoped.Select(word => Enum.Parse<ChangeArea>(word[0]))).Distinct().SelectMany(area =>
        {
            var resources = scoped.Where(word => Enum.Parse<ChangeArea>(word[0]) == area).SelectMany(word => word[1].Split(Join, StringSplitOptions.RemoveEmptyEntries)).ToArray();
            return resources.Length == 0 ? [new Change(tenant, area)] : resources.Select(resource => new Change(tenant, area, resource));
        });
    })];
}
