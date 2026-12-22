using Deydotci.Web.Client;
using Deydotci.Web.Home;
using Deydotci.Web.Organisation;
using Deydotci.Web.SignIn;

namespace Deydotci.Web.Ui;

/// <summary>Shows every refusal of the API as a page with the same status, so that no page handles one itself.</summary>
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
            return For(ex.Refusal, context.HttpContext);
        }
    }

    private static IResult For(Refusal refusal, HttpContext http)
    {
        if (refusal is not { Kind: RefusalKind.SignInPolicy, SignIn: { } needed } || http.Request.RouteValues["org"] is not string org)
            return new MessagePage(TitleOf(refusal.Status), refusal.Detail ?? "Something went wrong. Try again later.", refusal.Status);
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

    private static string TitleOf(int status) => status switch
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
                return new MessagePage(words.Paused, reason ?? "It paused.", Action: Forms.Post(retry, "Retry", [Forms.Submit("Try again")]));
            default:
                http.Response.Headers["Refresh"] = "1";
                return new MessagePage(words.Working, words.Message);
        }
    }
}
