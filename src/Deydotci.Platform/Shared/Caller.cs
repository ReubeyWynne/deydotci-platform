using System.Globalization;
using System.Security.Claims;

namespace Deydotci.Platform.Shared;

/// <summary>
/// The person that an access token names, and how they signed in. The identity host writes these claims. A token holds no
/// permission and no membership, so nothing in it can go stale when access changes.
/// </summary>
public sealed record Caller(IdentityId Identity, string Name, SessionAuthentication[] SignIns, string[] LinkedProviders)
{
    /// <summary>The caller, or nothing when the request has no valid token.</summary>
    public static Caller? Of(ClaimsPrincipal user) => user.Identity?.IsAuthenticated == true && Guid.TryParseExact(user.FindFirstValue("sub"), "N", out var id)
        ? new(new(id), user.FindFirstValue("name") ?? "", [.. user.FindAll("sign_ins").Select(claim => Read(claim.Value))],
            [.. user.FindAll("linked_providers").Select(claim => claim.Value).Order(StringComparer.Ordinal)])
        : null;

    /// <summary>"provider|seconds". The time is empty when the provider didn't state one.</summary>
    private static SessionAuthentication Read(string value)
    {
        var separator = value.IndexOf('|');
        return separator < 0 ? new(value, null) : new(value[..separator], long.TryParse(value.AsSpan(separator + 1), CultureInfo.InvariantCulture, out var seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null);
    }
}
