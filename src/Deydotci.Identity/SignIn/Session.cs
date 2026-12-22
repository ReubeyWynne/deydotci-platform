using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Deydotci.Identity.SignIn;

/// <summary>
/// One completed sign-in within a session: the provider's key, and when the provider says that the person authenticated.
/// <see cref="At"/> is null when the provider didn't state a time, so it can't meet an age limit.
/// </summary>
public readonly record struct CompletedSignIn(string Provider, DateTimeOffset? At)
{
    /// <summary>The provider key of the development sign-in. No real provider can use it.</summary>
    public const string Development = "development";

    /// <summary>"provider|seconds". A provider key can't contain the separator, and the time is empty when it isn't known.</summary>
    /// <remarks>The API reads this text from the sign_ins claim, so a change here is a change to the token.</remarks>
    public override string ToString() => $"{Provider}|{At?.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)}";

    public static CompletedSignIn Parse(string value)
    {
        var separator = value.IndexOf('|');
        return new(value[..separator], long.TryParse(value.AsSpan(separator + 1), CultureInfo.InvariantCulture, out var seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null);
    }
}

/// <summary>
/// The extra proof that a link needs: a provider authenticated the person a few minutes ago. An open session alone isn't
/// enough, because somebody else may be using the person's browser. The API applies the same rule to its own actions.
/// </summary>
public static class StepUp
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    public static CompletedSignIn? Find(IEnumerable<CompletedSignIn> session, DateTimeOffset now) =>
        session.Where(sign => sign.Provider != CompletedSignIn.Development && sign.At is { } at && at <= now && now - at <= Window)
            .OrderByDescending(sign => sign.At).Select(sign => (CompletedSignIn?)sign).FirstOrDefault();
}

/// <summary>
/// The browser's session at this host. It holds the account's ID and one entry for each provider that the person used. It
/// lets a second app sign the person in without another visit to a provider.
/// </summary>
public static class Session
{
    public const string AccountClaim = "sub", SignInsClaim = "sign_ins";

    public static Guid? AccountOf(ClaimsPrincipal user) => Guid.TryParseExact(user.FindFirstValue(AccountClaim), "N", out var id) ? id : null;

    public static CompletedSignIn[] SignInsOf(ClaimsPrincipal user) => [.. user.FindAll(SignInsClaim).Select(claim => CompletedSignIn.Parse(claim.Value))];

    /// <summary>
    /// A session of the same account keeps its sign-ins through other providers. A session of another account is replaced
    /// whole.
    /// </summary>
    public static ClaimsPrincipal With(ClaimsPrincipal current, Guid account, CompletedSignIn signIn)
    {
        var kept = AccountOf(current) == account ? SignInsOf(current).Where(existing => existing.Provider != signIn.Provider) : [];
        return new(new ClaimsIdentity([new Claim(AccountClaim, account.ToString("N")), .. kept.Append(signIn).Select(sign => new Claim(SignInsClaim, sign.ToString()))],
            CookieAuthenticationDefaults.AuthenticationScheme));
    }

    public static Task OpenAsync(HttpContext http, Guid account, CompletedSignIn signIn) =>
        http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, With(http.User, account, signIn));
}
