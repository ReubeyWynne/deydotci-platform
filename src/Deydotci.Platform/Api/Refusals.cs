using Deydotci.Platform.Api.Contracts;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Protection;
using Deydotci.Platform.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Wolverine.Persistence;

namespace Deydotci.Platform.Api;

/// <summary>Ends a request with a refusal that no domain exception describes.</summary>
public sealed class RefusedException(Refusal refusal) : Exception(refusal.Detail)
{
    public Refusal Refusal => refusal;
}

/// <summary>
/// Turns every refusal into the one shape that <see cref="Refusal"/> describes. Endpoints throw, and never build an
/// error response themselves.
/// </summary>
public static class Refusals
{
    public static RefusedException Unauthorised(string detail) => new(new(StatusCodes.Status401Unauthorized, detail));

    public static RefusedException NotFound() => new(Missing);

    public static RefusedException Conflict(string detail) => new(new(StatusCodes.Status409Conflict, detail));

    public static RefusedException StepUp(SignInRequirement requirement, IdentityProviders providers, IReadOnlyCollection<string> linked) =>
        new(new(StatusCodes.Status403Forbidden, requirement.Reason, RefusalKind.StepUp, requirement.ToStepUp(providers, linked)));

    /// <summary>One answer for what doesn't exist and what the person can't see, so that it confirms nothing.</summary>
    public static readonly Refusal Missing = new(StatusCodes.Status404NotFound, "This doesn't exist, or you don't have access to it.");

    /// <summary>The refusal that an exception stands for, or nothing for a fault of the platform's own.</summary>
    public static Refusal? Of(Exception exception) => exception switch
    {
        RefusedException refused => refused.Refusal,
        AccessDeniedException => new(StatusCodes.Status403Forbidden, exception.Message),
        InvalidCommandException => new(StatusCodes.Status400BadRequest, exception.Message),
        BadHttpRequestException bad => new(bad.StatusCode, "The request isn't valid."),
        RequiredDataMissingException => Missing,
        ProtectionException => new(StatusCodes.Status503ServiceUnavailable, "This detail can't be saved or read at the moment. Try again later."),
        _ when Collision.Is(exception) => new(StatusCodes.Status409Conflict, "Someone else changed this first. Reload the page and try again."),
        _ => null,
    };

    /// <summary>
    /// Why the member check failed. A person who isn't a member learns nothing about the organisation. A member whose
    /// session doesn't meet its sign-in policy learns which sign-ins do.
    /// </summary>
    public static Refusal Of(MemberResult member, IdentityProviders providers) => member switch
    {
        { Requirement: { } requirement } => new(StatusCodes.Status403Forbidden, requirement.Reason, RefusalKind.SignInPolicy,
            requirement.ToSignIn(providers.All), member.OrganisationName),
        { Member: not null } => new(StatusCodes.Status403Forbidden, "You don't have permission to do this in this organisation."),
        _ => Missing,
    };

    /// <summary>
    /// Answers an exception that stands for a refusal, and passes on any other. It keeps the headers that the endpoint has
    /// set, because a refused sign-in also deletes its cookie. ASP.NET Core's own exception handler clears them.
    /// </summary>
    public static async Task AnswerAsync(HttpContext http, RequestDelegate next)
    {
        try
        {
            await next(http);
        }
        catch (Exception ex) when (!http.Response.HasStarted && Of(ex) is not null)
        {
            await WriteAsync(http, Of(ex)!);
        }
    }

    public static Task WriteAsync(HttpContext http, Refusal refusal) =>
        Results.Json(refusal, ContractsJson.Default.Refusal, "application/problem+json", refusal.Status).ExecuteAsync(http);
}

/// <summary>Answers a request that authorisation stopped, instead of a redirect to a sign-in page.</summary>
/// <remarks>Wolverine takes any class whose name ends in Handler for a message handler, so this name avoids that.</remarks>
public sealed class RefusedAccess(IdentityProviders providers) : IAuthorizationMiddlewareResultHandler
{
    public Task HandleAsync(RequestDelegate next, HttpContext http, AuthorizationPolicy policy, PolicyAuthorizationResult result) =>
        result switch
        {
            { Succeeded: true } => next(http),
            { Challenged: true } => Refusals.WriteAsync(http, new(StatusCodes.Status401Unauthorized, "Your session has ended, or you haven't signed in yet.")),
            _ => Refusals.WriteAsync(http, Refusals.Of(http.Items[typeof(MemberResult)] as MemberResult? ?? default, providers)),
        };
}
