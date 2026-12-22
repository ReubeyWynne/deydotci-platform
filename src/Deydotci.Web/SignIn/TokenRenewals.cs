using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;

namespace Deydotci.Web.SignIn;

/// <summary>New tokens for a session. The identity host may leave out the ones that stay valid.</summary>
internal sealed record RenewedTokens(string AccessToken, string? RefreshToken, string? IdToken, DateTimeOffset ExpiresAt);

/// <summary>
/// Renews tokens. Requests of one browser often arrive together, so the ones with the same refresh token share one
/// renewal. The identity host accepts a refresh token once, and again for 30 seconds after that. It refuses a request that
/// meets another one at the same moment, for example from another copy of this host, so a refused renewal is tried again.
/// </summary>
internal sealed class TokenRenewals(IdentityClient identity, TimeProvider clock)
{
    private const int Attempts = 3;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
    private readonly ConcurrentDictionary<string, Lazy<Task<RenewedTokens?>>> running = new();

    /// <summary>The new tokens, or nothing when the identity host refuses. It throws when the identity host doesn't answer.</summary>
    public async Task<RenewedTokens?> RenewAsync(string refresh, CancellationToken cancellation)
    {
        var renewal = running.GetOrAdd(refresh, key => new(() => RunAsync(key)));
        return await renewal.Value.WaitAsync(cancellation);
    }

    /// <summary>It has its own time limit, because the browser that started it may leave while others wait for it.</summary>
    private async Task<RenewedTokens?> RunAsync(string refresh)
    {
        using var limit = new CancellationTokenSource(Limit);
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                using var answer = await identity.PostAsync(endpoints => endpoints.TokenEndpoint, new() { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh }, limit.Token);
                if (answer.StatusCode == HttpStatusCode.BadRequest)
                {
                    if (attempt == Attempts) return null;
                    await Task.Delay(Random.Shared.Next(50, 300), limit.Token);
                    continue;
                }
                answer.EnsureSuccessStatusCode();
                using var tokens = await JsonDocument.ParseAsync(await answer.Content.ReadAsStreamAsync(limit.Token), cancellationToken: limit.Token);
                string? Value(string name) => tokens.RootElement.TryGetProperty(name, out var value) ? value.GetString() : null;
                return new(Value("access_token")!, Value("refresh_token"), Value("id_token"), clock.GetUtcNow().AddSeconds(tokens.RootElement.GetProperty("expires_in").GetInt32()));
            }
        }
        finally { running.TryRemove(refresh, out _); }
    }
}
