using Deydotci.Web.Client;
using Deydotci.Web.Home;
using Deydotci.Web.Organisation;
using Deydotci.Web.SignIn;

namespace Deydotci.Web.Ui;

/// <summary>
/// Shows API refusals without wiping interactive forms. Datastar submissions receive an inline alert patch inside
/// the active form (or a toast for one-click actions). Plain HTML requests receive a full page with the exact status code.
/// </summary>
internal static class RefusalPages
{
    public static async ValueTask<object?> ShowAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            return await next(context);
        }
        catch (RefusedException ex)
        {
            return await ForAsync(ex.Refusal, context.HttpContext);
        }
    }

    private static async Task<IResult> ForAsync(Refusal refusal, HttpContext http)
    {
        var message = refusal.Detail ?? "Something went wrong. Try again later.";
        if (http.Request.Headers.ContainsKey("Datastar-Request"))
        {
            if (refusal is { Kind: RefusalKind.SignInPolicy } && http.Request.RouteValues["org"] is string policyOrg)
                return Patch.Redirect(new ShowOrganisation(policyOrg));

            if (http.Request.HasFormContentType)
            {
                var form = await http.Request.ReadFormAsync(http.RequestAborted);
                var errKey = form["_err"].ToString();
                if (errKey.Length > 0)
                    return Patch.Widgets(Forms.ErrorSlot(errKey, message));
            }
            return Shell.ToastPatch(message, Status.Danger, TitleOf(refusal.Status));
        }

        if (refusal is not { Kind: RefusalKind.SignInPolicy, SignIn: { } needed } || http.Request.RouteValues["org"] is not string org)
            return new MessagePage(TitleOf(refusal.Status), message, refusal.Status);
        // Only the organisation's own page explains its policy. The others lead there, and a form can't be sent again.
        var organisation = new ShowOrganisation(org);
        return HttpMethods.IsGet(http.Request.Method) && http.Request.Path != organisation.Url
            ? Results.Redirect(organisation.Url)
            : new SignInRequiredPage(refusal.Organisation ?? "", organisation.Url, needed);
    }

    /// <summary>Offers the sign-ins that a sensitive action needs, and then returns to <paramref name="returnTo"/>.</summary>
    public static async Task<IResult> OrStepUp(this Task<IResult> action, string returnTo)
    {
        try
        {
            return await action;
        }
        catch (RefusedException ex) when (ex.Refusal is { Kind: RefusalKind.StepUp, SignIn: { } needed })
        {
            return new StepUpPage(needed, returnTo);
        }
    }

    /// <summary>
    /// The refusal as a part of an open page, for a live page whose viewer lost access. The organisation's own page
    /// explains its sign-in policy.
    /// </summary>
    public static Widget Section(Refusal refusal, IRoute page) => Shell.Section(TitleOf(refusal.Status), [
        Text(refusal.Detail ?? "You can't see this any more."),
        refusal.Kind == RefusalKind.SignInPolicy ? Shell.Go(page, "See what this organisation accepts") : Shell.Go(new ShowHome(), "Back to your organisations"),
    ]);

    internal static string TitleOf(int status) => status switch
    {
        StatusCodes.Status401Unauthorized => "Sign in first",
        StatusCodes.Status403Forbidden => "Access denied",
        StatusCodes.Status404NotFound => "Not found",
        StatusCodes.Status409Conflict => "Changed by someone else",
        _ => "Can't do that",
    };
}

/// <summary>A plain page for a refusal, a missing resource or progress, with the matching status code.</summary>
public sealed record MessagePage(string Heading, string Message, int Status = StatusCodes.Status200OK, Widget? Action = null) : Page
{
    public override string Title => $"{Heading} · deydotci";
    public override int StatusCode => Status;

    protected override Widget Scaffold() => Shell.Frame(null, [
        Shell.Section(Heading, [Text(Message), Action, Shell.Go(new ShowHome(), "Back to your organisations")]),
    ]);
}

/// <summary>Follows work that outlives its request.</summary>
internal static class ProgressPage
{
    /// <summary>The page for each stage. While the work runs, the browser follows the Refresh header, so it needs no script.</summary>
    public static IResult For(HttpContext http, Progress progress, string? reason, string? organisation, (string Working, string Paused, string Message) words, IRoute retry)
    {
        switch (progress)
        {
            case Client.Progress.Done:
                return Results.Redirect(new ShowOrganisation(organisation!).Url);
            case Client.Progress.Refused:
                throw new RefusedException(new Refusal { Status = StatusCodes.Status409Conflict, Detail = reason ?? "This can't be finished." });
            case Client.Progress.Paused:
                return new MessagePage(words.Paused, reason ?? "It paused.", Action: Forms.Post(retry, "Retry", [Forms.Submit("Try again")], enhance: false));
            default:
                http.Response.Headers["Refresh"] = "1";
                return new MessagePage(words.Working, words.Message);
        }
    }
}
