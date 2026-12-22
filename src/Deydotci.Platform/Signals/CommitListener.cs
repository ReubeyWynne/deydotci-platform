using Marten;
using Marten.Services;

namespace Deydotci.Platform.Signals;

/// <summary>Hears of every commit to an organisation's storage, from a request or from a message, and of no commit that failed.</summary>
public sealed class CommitListener(ChangeSender sender) : DocumentSessionListenerBase
{
    public override Task AfterCommitAsync(IDocumentSession session, IChangeSet commit, CancellationToken token)
    {
        sender.Changed(session.TenantId, commit.GetEvents().Select(stored => stored.EventType)
            .Concat(commit.Inserted.Concat(commit.Updated).Select(document => document.GetType()))
            .Concat(commit.Deleted.Select(deletion => deletion.DocumentType)));
        return Task.CompletedTask;
    }
}
