using System.Security.Cryptography;
using Deydotci.Platform.Api.Contracts;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Tenancy;
using Marten;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Wolverine.Http;

namespace Deydotci.Platform.Api;

public static class SessionEndpoints
{
    private const string BootstrapCookie = "deydotci.bootstrap";

    /// <summary>
    /// With the development sign-in on, a visitor who isn't signed in also gets a random cookie, so that a provisioning
    /// request can be bound to them before they have an identity.
    /// </summary>
    [WolverineGet("/api/session", OperationId = "GetSession")]
    public static async Task<SessionView> Get(HttpContext http, MemberLookup members, IdentityProviders providers, DevelopmentSignInOption development,
        IControlPlaneStore store, CancellationToken cancellation)
    {
        var account = await members.AccountAsync(http.User, cancellation);
        var memberships = account is null ? [] : await members.MembershipsAsync(account.Identity, cancellation);
        var linked = account is null ? [] : await members.LinkedProvidersAsync(account.Identity, cancellation);
        AccountView[]? identities = null;
        if (development.On)
        {
            await using var session = store.QuerySession();
            identities = [.. (await session.Query<IdentityAccount>().ToListAsync(cancellation)).OrderBy(i => i.DisplayName).Select(i => i.ToView())];
            if (account is null && !http.Request.Cookies.ContainsKey(BootstrapCookie))
                http.Response.Cookies.Append(BootstrapCookie, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),
                    new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, Secure = http.Request.IsHttps, IsEssential = true });
        }
        return new(account?.ToView(),
            [.. memberships.Select(m => new MembershipView(m.Placement.Organisation.ToTenantId(), m.Placement.Name, m.Placement.Storage.Same<StorageKind>()))],
            [.. providers.All.Select(p => p.ToView(linked.Contains(p.Key)))], identities);
    }

    [WolverineDelete("/api/session", OperationId = "SignOut")]
    public static async Task Delete(HttpContext http)
    {
        await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        await ProviderSignIn.ForgetPendingAsync(http);
    }

    /// <summary>
    /// Who is provisioning. The bootstrap cookie comes first, so that a repeat after the first response signed the
    /// visitor in still matches the request that they made before they had an identity.
    /// </summary>
    internal static string? CallerOf(HttpContext http) =>
        http.Request.Cookies[BootstrapCookie] is { Length: > 0 } bootstrap ? "bootstrap:" + bootstrap
        : SessionCookie.IdentityOf(http.User) is { } identity ? "identity:" + identity
        : null;
}

/// <summary>Whether anyone may sign in as any identity. It is only for tests and local work.</summary>
public sealed record DevelopmentSignInOption(bool On);

/// <summary>These endpoints exist only while the development sign-in is on.</summary>
public static class DevelopmentEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/development/session", async (DevelopmentSignIn body, HttpContext http, IControlPlaneStore store, TimeProvider clock) =>
        {
            var id = ParseId.Of<IdentityId>(body.Account);
            await using var session = store.QuerySession();
            if (await session.LoadAsync<IdentityAccount>(id.Value, http.RequestAborted) is null) throw Refusals.NotFound();
            await SignInAsync(http, id, clock);
            return TypedResults.NoContent();
        }).WithName("SignInForDevelopment").WithMetadata(ApiSetup.RefusalMetadata);

        // Creates an identity that only this sign-in can open. Real members join through an invitation.
        app.MapPost("/api/development/orgs/{org}/members", [Access.RequirePermission(Access.Permissions.AccessDelegate)] async (string org, AddDevelopmentMember body, HttpContext http, Onboarding.Joins joins) =>
        {
            var member = SignedInMember.Of(http);
            // The request carries both IDs, so that a retry after a lost response finishes the same membership.
            var join = await joins.AcceptAsync(Onboarding.MembershipJoin.Create(member.Organisation, member.Chart.Name,
                ParseId.Of<MembershipId>(body.Membership), ParseId.Of<IdentityId>(body.Identity), member.Id, body.Name), http.RequestAborted);
            // The administrator has no progress page for somebody else's join, so this request waits for the outcome.
            var outcome = await joins.OutcomeAsync(join.Id, http.RequestAborted);
            if (outcome.Status != Onboarding.JoinStatus.Completed)
                throw new InvalidCommandException(outcome.Failure ?? "The member hasn't joined yet. Submit the same form again.");
            return TypedResults.NoContent();
        }).WithName("AddMemberForDevelopment").WithMetadata(ApiSetup.RefusalMetadata);
    }

    internal static Task SignInAsync(HttpContext http, IdentityId identity, TimeProvider clock) =>
        SessionCookie.SignInAsync(http, identity, new(SessionAuthentication.Development, clock.GetUtcNow()));
}
