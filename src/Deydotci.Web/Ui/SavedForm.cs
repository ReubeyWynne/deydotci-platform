using Deydotci.Web.Live;

namespace Deydotci.Web.Ui;

/// <summary>Answers a form that the API accepted.</summary>
internal static class SavedForm
{
    public static bool IsDatastar(this HttpContext http) => http.Request.Headers.ContainsKey("Datastar-Request");

    /// <summary>
    /// With script, the page stays, closes the overlay of the form and says <paramref name="message"/>. Without script, the
    /// browser goes to <paramref name="next"/>, so a reload can't send the form again.
    /// </summary>
    public static IResult Saved(this HttpContext http, IRoute next, string message, string? overlay = null) =>
        http.IsDatastar() ? Done(message, overlay) : Results.Redirect(next.Url);

    /// <summary>The same, and the page with script also takes <paramref name="changes"/>. Without script, nothing reads them.</summary>
    public static async Task<IResult> Saved(this HttpContext http, IRoute next, string message, Func<Task<Patch>> changes, string? overlay = null) =>
        http.IsDatastar() ? await changes() + Done(message, overlay) : Results.Redirect(next.Url);

    private static Patch Done(string message, string? overlay) =>
        (overlay is null ? Patch.None : Shell.CloseOverlay(overlay)) + LiveRegion.ReadAgain() + Shell.ToastPatch(message);
}
