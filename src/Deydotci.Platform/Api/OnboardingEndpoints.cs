using Deydotci.Platform.Api.Contracts;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Onboarding;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Wolverine.Http;

namespace Deydotci.Platform.Api;

public static class ProvisioningEndpoints
{
    /// <summary>
    /// Accepts a request to provision a root organisation, and signs its founder in when the development sign-in is on
    /// and nobody else is. The work outlives this request, so the answer says how to follow it.
    /// </summary>
    [WolverinePost("/api/provisioning", OperationId = "StartProvisioning")]
    public static async Task<ProvisioningView> Start(ProvisionRoot body, HttpContext http, MemberLookup members, ProvisioningRequests requests,
        DevelopmentSignInOption development, TimeProvider clock, CancellationToken cancellation)
    {
        var account = await members.AccountAsync(http.User, cancellation);
        if (account is null && !development.On) throw Refusals.Unauthorised("Sign in before you provision an organisation.");
        if (SessionEndpoints.CallerOf(http) is not { } caller || !Guid.TryParseExact(body.Request, "N", out var id))
            throw new InvalidCommandException("The form has expired. Reload the page and try again.");
        // Validation happens here, before anything is stored or allocated.
        var accepted = await requests.AcceptAsync(ProvisioningRequest.Create(id, caller, account?.Identity ?? IdentityId.New(), body.Name,
            account?.DisplayName ?? body.Founder, body.Storage.Same<StorageChoice>()), cancellation);
        if (account is null) await DevelopmentEndpoints.SignInAsync(http, new IdentityId(accepted.Founder), clock);
        return accepted.ToView();
    }

    /// <summary>A request's progress, for the caller who made it.</summary>
    [WolverineGet("/api/provisioning/{request}", OperationId = "GetProvisioning")]
    public static async Task<ProvisioningView> Get(string request, HttpContext http, ProvisioningRequests requests, CancellationToken cancellation) =>
        (await Own(request, http, requests, cancellation)).ToView();

    /// <summary>The founder's retry of a stalled request. It resumes the same saga with the same IDs.</summary>
    [WolverinePost("/api/provisioning/{request}/retry", OperationId = "RetryProvisioning")]
    public static async Task Retry(string request, HttpContext http, ProvisioningRequests requests, CancellationToken cancellation) =>
        await requests.ResumeAsync((await Own(request, http, requests, cancellation)).Id, cancellation);

    private static async Task<ProvisioningRequest> Own(string request, HttpContext http, ProvisioningRequests requests, CancellationToken cancellation) =>
        await requests.FindAsync(ParseId.Address(request), SessionEndpoints.CallerOf(http), cancellation) ?? throw Refusals.NotFound();
}

public static class JoiningEndpoints
{
    /// <summary>What an open invitation offers. It is a POST so that the secret stays out of the address.</summary>
    [WolverinePost("/api/invitations/open", OperationId = "OpenInvitation")]
    public static async Task<InvitationView> Open(InvitationSecret body, HttpContext http, Joins joins, CancellationToken cancellation) =>
        await joins.FindInvitationAsync(body.Secret, SessionCookie.IdentityOf(http.User), cancellation) is { } invitation
            ? new(invitation.OrganisationName, invitation.DisplayName)
            : throw Refusals.NotFound();

    [WolverinePost("/api/invitations/accept", OperationId = "AcceptInvitation")]
    public static async Task<JoinView> Accept(InvitationSecret body, HttpContext http, MemberLookup members, Joins joins, CancellationToken cancellation)
    {
        var account = await members.AccountAsync(http.User, cancellation) ?? throw Refusals.Unauthorised("Sign in before you accept an invitation.");
        return (await joins.AcceptInvitationAsync(body.Secret, account.Identity, cancellation) ?? throw Refusals.NotFound()).ToView();
    }

    /// <summary>A join's progress, for the person who is joining.</summary>
    [WolverineGet("/api/joins/{join}", OperationId = "GetJoin"), Authorize]
    public static async Task<JoinView> Get(string join, HttpContext http, Joins joins, CancellationToken cancellation) =>
        (await Own(join, http, joins, cancellation)).ToView();

    [WolverinePost("/api/joins/{join}/retry", OperationId = "RetryJoin"), Authorize]
    public static async Task Retry(string join, HttpContext http, Joins joins, CancellationToken cancellation) =>
        await joins.ResumeAsync((await Own(join, http, joins, cancellation)).Id, cancellation);

    private static async Task<MembershipJoin> Own(string join, HttpContext http, Joins joins, CancellationToken cancellation) =>
        await joins.FindAsync(ParseId.Address(join), SessionCookie.IdentityOf(http.User), cancellation) ?? throw Refusals.NotFound();
}
