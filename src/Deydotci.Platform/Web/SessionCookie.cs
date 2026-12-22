using System.Globalization;
using System.Security.Claims;
using Deydotci.Platform.Shared;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Deydotci.Platform.Web;

/// <summary>
/// The browser session. The cookie holds the identity ID and one entry for each provider that the person used in this
/// session. It holds no permissions and no personal data, so nothing in it can go stale when access changes.
/// </summary>
public static class SessionCookie
{
    public const string IdentityClaim = ClaimTypes.NameIdentifier;
    public const string AuthenticationClaim = "deydotci:sign-in";

    /// <summary>The provider key of the development sign-in. No real provider can use it.</summary>
    public const string DevelopmentProvider = "development";

    public static IdentityId? IdentityOf(ClaimsPrincipal user) =>
        Guid.TryParseExact(user.FindFirstValue(IdentityClaim), "N", out var id) ? new IdentityId(id) : null;

    /// <summary>The sign-ins that this session holds, one for each provider.</summary>
    public static SessionAuthentication[] AuthenticationsOf(ClaimsPrincipal user) =>
        [.. user.FindAll(AuthenticationClaim).Select(claim => Read(claim.Value))];

    /// <summary>
    /// Signs the identity in. A session of the same identity keeps its sign-ins through other providers. A session of
    /// another identity is replaced whole.
    /// </summary>
    public static Task SignInAsync(HttpContext http, IdentityId identity, SessionAuthentication authentication) =>
        http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, Principal(http.User, identity, authentication));

    public static ClaimsPrincipal Principal(ClaimsPrincipal current, IdentityId identity, SessionAuthentication authentication)
    {
        var kept = IdentityOf(current) == identity
            ? AuthenticationsOf(current).Where(existing => existing.Provider != authentication.Provider)
            : [];
        return new(new ClaimsIdentity(
            [new Claim(IdentityClaim, identity.Value.ToString("N")), .. kept.Append(authentication).Select(sign => new Claim(AuthenticationClaim, Write(sign)))],
            CookieAuthenticationDefaults.AuthenticationScheme));
    }

    // "provider|seconds". A provider key can't contain the separator, and the time is empty when it isn't known.
    private static string Write(SessionAuthentication sign) =>
        $"{sign.Provider}|{sign.At?.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)}";

    private static SessionAuthentication Read(string value)
    {
        var separator = value.IndexOf('|');
        return new(value[..separator], long.TryParse(value.AsSpan(separator + 1), CultureInfo.InvariantCulture, out var seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null);
    }
}
