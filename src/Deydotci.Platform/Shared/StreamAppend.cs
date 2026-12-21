using Wolverine.Marten;

namespace Deydotci.Platform.Shared;

public static class StreamAppend
{
    /// <summary>
    /// Appends events to a stream that was read at <paramref name="readVersion"/>, and fails with a concurrency error if
    /// another writer appended in the meantime. Marten's expected version is the version after the append, so this
    /// adds the number of events.
    /// </summary>
    public static IMartenOp After(Guid stream, long readVersion, params object[] events) =>
        MartenOps.Append(stream, readVersion + events.Length, events);
}
