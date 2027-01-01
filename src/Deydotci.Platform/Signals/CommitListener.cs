using JasperFx.Events;
using Marten;
using Marten.Services;

namespace Deydotci.Platform.Signals;

/// <summary>Hears of every commit to an organisation's storage, from a request or from a message, and of no commit that failed.</summary>
public sealed class CommitListener(ChangeSender sender) : DocumentSessionListenerBase
{
    public override Task AfterCommitAsync(IDocumentSession session, IChangeSet commit, CancellationToken token)
    {
        sender.Changed(session.TenantId, commit.GetEvents().Select(stored => new Touched(stored.EventType, StreamOf(stored)))
            .Concat(commit.Inserted.Concat(commit.Updated).Select(document => new Touched(document.GetType())))
            .Concat(commit.Deleted.Select(deletion => new Touched(deletion.DocumentType))));
        return Task.CompletedTask;
    }

    /// <summary>The stream's ID in the form that its own events use, or null for an event that has none.</summary>
    private static string? StreamOf(IEvent stored) => stored.StreamId != Guid.Empty ? stored.StreamId.ToString("N") : string.IsNullOrEmpty(stored.StreamKey) ? null : stored.StreamKey;
}
