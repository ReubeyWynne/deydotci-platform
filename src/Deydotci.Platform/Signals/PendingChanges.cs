using System.Threading.Channels;

namespace Deydotci.Platform.Signals;

/// <summary>Changes that somebody still has to pass on. <paramref name="Everything"/> means that some may be unknown.</summary>
public readonly record struct ChangeSet(bool Everything, IReadOnlyCollection<Change> Changes);

/// <summary>
/// Collects changes until one reader takes them. It is a set and not a queue, so a slow reader costs no more memory than
/// a fixed number of resources for each area of each organisation. Past that number, or with a change of the whole area, it
/// keeps only the area.
/// </summary>
public sealed class PendingChanges
{
    private readonly Lock gate = new();
    private readonly Channel<bool> ready = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    // A null set means that the whole area changed.
    private Dictionary<(string Tenant, ChangeArea Area), HashSet<string>?> changes = [];
    private bool everything;

    public void Add(ChangeSet more)
    {
        if (!more.Everything && more.Changes.Count == 0) return;
        lock (gate)
        {
            everything |= more.Everything;
            foreach (var change in more.Changes) Merge(change);
        }
        ready.Writer.TryWrite(true);
    }

    private void Merge(Change change)
    {
        var key = (change.Tenant, change.Area);
        if (!changes.TryGetValue(key, out var resources))
            changes[key] = change.Resource is null ? null : [change.Resource];
        else if (resources is null) return;
        else if (change.Resource is null || resources.Count >= ChangeMessage.ResourcesPerArea && !resources.Contains(change.Resource)) changes[key] = null;
        else resources.Add(change.Resource);
    }

    /// <summary>Waits until something has changed.</summary>
    public async Task<ChangeSet> TakeAsync(CancellationToken cancellation)
    {
        await ready.Reader.ReadAsync(cancellation);
        return Take();
    }

    /// <summary>Whatever has changed since the last call, which can be nothing.</summary>
    public ChangeSet Take()
    {
        lock (gate)
        {
            var taken = new ChangeSet(everything, [.. changes.SelectMany(entry => entry.Value is null
                ? [new Change(entry.Key.Tenant, entry.Key.Area)] : entry.Value.Select(resource => new Change(entry.Key.Tenant, entry.Key.Area, resource)))]);
            (everything, changes) = (false, []);
            return taken;
        }
    }
}
