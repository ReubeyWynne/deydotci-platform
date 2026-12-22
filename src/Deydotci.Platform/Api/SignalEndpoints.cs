using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using Deydotci.Platform.Signals;
using OpenIddict.Abstractions;

namespace Deydotci.Platform.Api;

/// <summary>
/// Streams which areas of which organisations have changed. It serves a host and not a person: each copy of the pages
/// keeps one of these streams for all of its viewers, and every viewer then reads with their own permissions.
/// </summary>
/// <remarks>It isn't in the API document, because the client that is generated from it can't read a stream.</remarks>
public static class SignalEndpoints
{
    public const string Path = "/api/signals";

    /// <summary>The scope of a token that a host gets for itself. A person's token never has it.</summary>
    public const string Scope = "signals";

    /// <summary>The names of the events. The client treats a stream without any event for a while as broken.</summary>
    public const string Changed = "changed", Everything = "everything", Alive = "alive";

    private static readonly TimeSpan AliveInterval = TimeSpan.FromSeconds(15), LongestStream = TimeSpan.FromMinutes(5);

    public static void MapSignals(this IEndpointRouteBuilder app) =>
        app.MapGet(Path, (ClaimsPrincipal caller, ChangeFeed feed, TimeProvider clock, IHostApplicationLifetime host, CancellationToken cancellation) =>
                TypedResults.ServerSentEvents(ReadAsync(feed, LifeOf(caller, clock), host.ApplicationStopping, cancellation)))
            .RequireAuthorization(policy => policy.RequireAuthenticatedUser().RequireAssertion(context => context.User.HasScope(Scope)))
            .ExcludeFromDescription();

    /// <summary>A stream ends with its token, so a client that lost its credential stops receiving within minutes.</summary>
    private static TimeSpan LifeOf(ClaimsPrincipal caller, TimeProvider clock)
    {
        var left = caller.GetExpirationDate() - clock.GetUtcNow() ?? LongestStream;
        return left < TimeSpan.Zero ? TimeSpan.Zero : left < LongestStream ? left : LongestStream;
    }

    private static async IAsyncEnumerable<SseItem<string>> ReadAsync(ChangeFeed feed, TimeSpan life, CancellationToken stopping,
        [EnumeratorCancellation] CancellationToken cancellation)
    {
        using var subscription = feed.Subscribe();
        // Without the first of these, an open stream would delay the end of the host until its time limit.
        using var end = CancellationTokenSource.CreateLinkedTokenSource(stopping, cancellation);
        end.CancelAfter(life);
        while (true)
        {
            var (ended, changes) = await NextAsync(subscription.Pending, end.Token);
            if (ended) yield break;
            if (changes is not { } set) yield return new("", Alive);
            else if (set.Everything) yield return new("", Everything);
            else foreach (var entry in ChangeMessage.Entries(set.Changes)) yield return new(entry, Changed);
        }
    }

    private static async Task<(bool Ended, ChangeSet? Changes)> NextAsync(PendingChanges pending, CancellationToken end)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(end);
        wait.CancelAfter(AliveInterval);
        try { return (false, await pending.TakeAsync(wait.Token)); }
        catch (OperationCanceledException) { return (end.IsCancellationRequested, null); }
    }
}
