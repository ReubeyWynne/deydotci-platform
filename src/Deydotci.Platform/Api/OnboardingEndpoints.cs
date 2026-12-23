using Deydotci.Platform.Api.Contracts;
using Deydotci.Platform.Onboarding;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Wolverine.Http;

namespace Deydotci.Platform.Api;

public static class ProvisioningEndpoints
{
    /// <summary>
    /// Accepts a request to provision a root organisation, with the caller as its founder. The work outlives this
    /// request, so the answer says how to follow it.
    /// </summary>
    [WolverinePost("/api/provisioning", OperationId = "StartProvisioning"), Authorize]
    public static async Task<ProvisioningView> Start(ProvisionRoot body, HttpContext http, IdentityProviders providers, ProvisioningRequests requests,
        CancellationToken cancellation)
    {
        var caller = Caller.Of(http.User)!;
        if (!Guid.TryParseExact(body.Request, "N", out var id)) throw new InvalidCommandException("The form has expired. Reload the page and try again.");
        // Validation happens here, before anything is stored or allocated.
        return (await requests.AcceptAsync(ProvisioningRequest.Create(id, caller.Identity, body.Name, caller.Name, body.Storage.Same<StorageChoice>(),
            providers.OfFounder(caller.SignIns)), cancellation)).ToView();
    }

    /// <summary>A request's progress, for the person who made it.</summary>
    [WolverineGet("/api/provisioning/{request}", OperationId = "GetProvisioning"), Authorize]
    public static async Task<ProvisioningView> Get(string request, HttpContext http, ProvisioningRequests requests, CancellationToken cancellation) =>
        (await Own(request, http, requests, cancellation)).ToView();

    /// <summary>The founder's retry of a stalled request. It resumes the same saga with the same IDs.</summary>
    [WolverinePost("/api/provisioning/{request}/retry", OperationId = "RetryProvisioning"), Authorize]
    public static async Task Retry(string request, HttpContext http, ProvisioningRequests requests, CancellationToken cancellation) =>
        await requests.ResumeAsync((await Own(request, http, requests, cancellation)).Id, cancellation);

    private static async Task<ProvisioningRequest> Own(string request, HttpContext http, ProvisioningRequests requests, CancellationToken cancellation) =>
        await requests.FindAsync(ParseId.Address(request), Caller.Of(http.User)?.Identity, cancellation) ?? throw Refusals.NotFound();
}

public static class JoiningEndpoints
{
    /// <summary>What an open invitation offers. It is a POST so that the secret stays out of the address.</summary>
    [WolverinePost("/api/invitations/open", OperationId = "OpenInvitation")]
    public static async Task<InvitationView> Open(InvitationSecret body, HttpContext http, Joins joins, IdentityProviders providers, CancellationToken cancellation)
    {
        var caller = Caller.Of(http.User);
        var invitation = await joins.FindInvitationAsync(body.Secret, caller?.Identity, cancellation) ?? throw Refusals.NotFound();
        return new(invitation.OrganisationName, invitation.DisplayName,
            [.. providers.Of(await joins.AcceptedProvidersAsync(invitation, cancellation)).Select(p => p.ToView(caller?.LinkedProviders ?? []))]);
    }

    [WolverinePost("/api/invitations/accept", OperationId = "AcceptInvitation"), Authorize]
    public static async Task<JoinView> Accept(InvitationSecret body, HttpContext http, Joins joins, CancellationToken cancellation) =>
        (await joins.AcceptInvitationAsync(body.Secret, Caller.Of(http.User)!.Identity, cancellation) ?? throw Refusals.NotFound()).ToView();

    /// <summary>A join's progress, for the person who is joining.</summary>
    [WolverineGet("/api/joins/{join}", OperationId = "GetJoin"), Authorize]
    public static async Task<JoinView> Get(string join, HttpContext http, Joins joins, CancellationToken cancellation) =>
        (await Own(join, http, joins, cancellation)).ToView();

    [WolverinePost("/api/joins/{join}/retry", OperationId = "RetryJoin"), Authorize]
    public static async Task Retry(string join, HttpContext http, Joins joins, CancellationToken cancellation) =>
        await joins.ResumeAsync((await Own(join, http, joins, cancellation)).Id, cancellation);

    private static async Task<MembershipJoin> Own(string join, HttpContext http, Joins joins, CancellationToken cancellation) =>
        await joins.FindAsync(ParseId.Address(join), Caller.Of(http.User)?.Identity, cancellation) ?? throw Refusals.NotFound();
}
