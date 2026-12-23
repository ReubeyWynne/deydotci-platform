namespace Deydotci.Web.Live;

/// <summary>What one read gave: an answer, or the reason why the viewer may not have it, or neither when nobody could say.</summary>
internal readonly record struct ViewerRead<TAnswer>(TAnswer? Answer, Refusal? Refusal) where TAnswer : class;

/// <summary>
/// Reads for the open pages of this host. One change can make every viewer of an organisation read at once. The low limit
/// keeps those reads from delaying the pages that people open meanwhile. ADR 013 has the measurements.
/// </summary>
internal sealed class ViewerReads(ILogger<ViewerReads> log)
{
    private static readonly TimeSpan LongestRead = TimeSpan.FromSeconds(10);

    private readonly SemaphoreSlim places = new(4);

    public async Task<ViewerRead<TAnswer>> ReadAsync<TAnswer>(Func<CancellationToken, Task<TAnswer>> read, CancellationToken end) where TAnswer : class
    {
        try
        {
            await places.WaitAsync(end);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(end);
            limit.CancelAfter(LongestRead);
            try { return new(await read(limit.Token), null); }
            finally { places.Release(); }
        }
        catch (RefusedException ex) when (IsFinal(ex.Refusal.Status))
        {
            return new(null, ex.Refusal);
        }
        catch (Exception ex) when (ex is RefusedException or HttpRequestException or IOException or OperationCanceledException)
        {
            if (!end.IsCancellationRequested) log.LogWarning(ex, "A live page couldn't read from the API.");
            return default;
        }
    }

    /// <summary>
    /// The session was valid when the stream started, so a 401 means that its token ran out while nobody could renew it.
    /// </summary>
    private static bool IsFinal(int status) => status is >= 400 and < 500
        and not (StatusCodes.Status401Unauthorized or StatusCodes.Status408RequestTimeout or StatusCodes.Status429TooManyRequests);
}
