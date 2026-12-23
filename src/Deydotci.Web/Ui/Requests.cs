namespace Deydotci.Web.Ui;

/// <summary>
/// Requests that Hyper 0.1.0-preview.3 can't write. The URL of a route is already escaped, so it can't end the quoted text
/// early. Hyper's next release writes <see cref="KeepOpen"/> as <c>Send(route, keepOpen: true)</c>.
/// </summary>
internal static class Requests
{
    /// <summary>Opens a stream again after every end, and closes it with its element.</summary>
    public static Expr KeepOpen(IRoute stream) =>
        new($"@get('{stream.Url}', {{requestCancellation: 'cleanup', retry: 'always', retryMaxCount: Infinity, retryInterval: 500 + Math.random() * 1000}})");

    /// <summary>
    /// Sends only the fields of the form around it, and no signals. A write is never sent again after an error, because
    /// the first one may have arrived.
    /// </summary>
    public static Expr SendForm(IRoute route) => HttpMethods.IsGet(route.Method)
        ? new($"@get('{route.Url}', {{contentType: 'form'}})")
        : new($"@{route.Method.ToLowerInvariant()}('{route.Url}', {{contentType: 'form', retry: 'never', retryMaxCount: 0}})");
}
