namespace Deydotci.Web.Client;

/// <summary>
/// Passes the platform's cookies from the browser to the API, and the API's answers back. The API owns the session while
/// both share one host. A page never reads a cookie.
/// </summary>
/// <remarks>
/// Call the API before the page's response starts, because a cookie travels in the headers.
/// </remarks>
public sealed class BrowserCookies(IHttpContextAccessor accessor) : DelegatingHandler
{
    private const string Prefix = "deydotci";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
    {
        var browser = accessor.HttpContext ?? throw new InvalidOperationException("A page can call the API only during a request.");
        var cookies = browser.Request.Cookies.Where(cookie => cookie.Key.StartsWith(Prefix, StringComparison.Ordinal))
            .Select(cookie => $"{cookie.Key}={Uri.EscapeDataString(cookie.Value)}").ToArray();
        if (cookies.Length > 0) request.Headers.Add("Cookie", string.Join("; ", cookies));

        var response = await base.SendAsync(request, cancellation);
        if (response.Headers.TryGetValues("Set-Cookie", out var answers))
            foreach (var answer in answers.Where(answer => answer.StartsWith(Prefix, StringComparison.Ordinal)))
                browser.Response.Headers.Append("Set-Cookie", Secured(answer, browser.Request.IsHttps));
        return response;
    }

    /// <summary>The API sees plain HTTP inside the host, so it can't tell that the browser's own connection is secure.</summary>
    private static string Secured(string cookie, bool https) =>
        https && !cookie.Contains("; secure", StringComparison.OrdinalIgnoreCase) ? cookie + "; secure" : cookie;
}
