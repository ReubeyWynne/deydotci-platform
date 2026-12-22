using Deydotci.Platform.Api.Contracts;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Tenancy;
using Marten;
using Wolverine;
using Wolverine.Http;

namespace Deydotci.Platform.Api;

/// <summary>
/// Turns a verified sign-in at a provider into a session. A known provider account opens its identity. An unknown one
/// changes nothing until the person confirms that they want a new account or a link.
/// </summary>
public static class SignInEndpoints
{
    /// <summary>
    /// The only address outside <c>/api</c>, because the browser itself must visit the provider and come back. It answers
    /// with redirects and never with a page. A request that can't go ahead returns to the page that says why.
    /// </summary>
    public static void MapChallenge(IEndpointRouteBuilder app) =>
        app.MapGet("/auth/{provider}", (string provider, string? returnTo, bool? fresh, bool? link, HttpContext http, IdentityProviders providers, TimeProvider clock) =>
        {
            var linking = link == true;
            var identity = SessionCookie.IdentityOf(http.User);
            if (providers.Find(provider) is null || linking && (identity is null || !HasSteppedUp(http, clock)))
                return Results.Redirect($"/sign-in/{Uri.EscapeDataString(provider)}{(linking ? "?link=true" : "")}");
            return ProviderSignIn.Challenge(provider, returnTo, fresh == true, linking ? identity : null);
        }).ExcludeFromDescription();

    /// <summary>Checks that a sign-in through this provider can start. A link needs a session with a recent sign-in.</summary>
    [WolverineGet("/api/sign-in/{provider}", OperationId = "CheckSignIn"), EmptyResponse]
    public static async Task Check(string provider, bool? link, HttpContext http, MemberLookup members, IdentityProviders providers, TimeProvider clock,
        CancellationToken cancellation)
    {
        if (providers.Find(provider) is null) throw Refusals.NotFound();
        if (link != true) return;
        if (SessionCookie.IdentityOf(http.User) is null) throw Refusals.Unauthorised("Sign in before you link another provider.");
        if (!HasSteppedUp(http, clock)) throw await StepUpToLinkAsync(http, members, providers, cancellation);
    }

    /// <summary>Reads the provider's answer, which the browser brought back in a cookie.</summary>
    [WolverinePost("/api/sign-in/complete", OperationId = "CompleteSignIn")]
    public static async Task<SignInAnswer> Complete(HttpContext http, MemberLookup members, IControlPlaneStore store, IdentityProviders providers, TimeProvider clock,
        CancellationToken cancellation)
    {
        var pending = await ProviderSignIn.PendingAsync(http, clock.GetUtcNow()) ?? throw Expired();
        var current = await members.AccountAsync(http.User, cancellation);
        if (pending.LinkTo is { } expected && current?.Identity != expected)
            throw await AbandonAsync(http, "Your session changed while you were linking a provider. Sign in and try again.");

        await using var session = store.QuerySession();
        var binding = await session.LoadAsync<ProviderBinding>(pending.Account.Key, cancellation);
        if (binding is null)
            return new(null, new(KeyOf(pending), new(pending.Account.Provider, providers.NameOf(pending.Account.Provider), false), pending.Name, current?.ToView()));
        if (pending.LinkTo is { } linking && binding.Identity != linking)
            throw await AbandonAsync(http, "That sign-in already belongs to another account.");
        return await OpenAsync(http, binding.Identity, pending);
    }

    [WolverinePost("/api/sign-in/register", OperationId = "RegisterAccount")]
    public static async Task<SignInAnswer> Register(RegisterAccount body, HttpContext http, IControlPlaneStore store, IMessageBus bus, TimeProvider clock,
        CancellationToken cancellation)
    {
        if (await ConfirmedAsync(http, body.Account, clock) is not { LinkTo: null } pending) throw Expired();
        await using (var session = store.QuerySession())
        {
            // A second submission of the same form finds the account that the first one created.
            if (await session.LoadAsync<ProviderBinding>(pending.Account.Key, cancellation) is { } existing)
                return await OpenAsync(http, existing.Identity, pending);
        }
        var identity = IdentityId.New();
        await bus.InvokeAsync(new RegisterIdentity(identity, body.Name, pending.Account), cancellation);
        return await OpenAsync(http, identity, pending);
    }

    [WolverinePost("/api/sign-in/link", OperationId = "LinkAccount")]
    public static async Task<SignInAnswer> Link(LinkAccount body, HttpContext http, MemberLookup members, IdentityProviders providers, IMessageBus bus, TimeProvider clock,
        CancellationToken cancellation)
    {
        var pending = await ConfirmedAsync(http, body.Account, clock) ?? throw Expired();
        var current = await members.AccountAsync(http.User, cancellation);
        // The request names the identity that the page showed, in case the session changed in another tab since.
        if (current is null || body.Identity != current.Identity.ToString() || pending.LinkTo is { } expected && expected != current.Identity)
            throw await AbandonAsync(http, "Your session changed while you were linking a provider. Sign in and try again.");
        // The new account's own sign-in doesn't count. It is in the pending cookie, not in the session.
        if (!HasSteppedUp(http, clock))
        {
            await ProviderSignIn.ForgetPendingAsync(http);
            throw await StepUpToLinkAsync(http, members, providers, cancellation);
        }
        await bus.InvokeAsync(new LinkProvider(current.Identity, pending.Account, SessionCookie.AuthenticationsOf(http.User)), cancellation);
        return await OpenAsync(http, current.Identity, pending);
    }

    private static bool HasSteppedUp(HttpContext http, TimeProvider clock) =>
        StepUp.Find(SessionCookie.AuthenticationsOf(http.User), clock.GetUtcNow()) is not null;

    private static async Task<RefusedException> StepUpToLinkAsync(HttpContext http, MemberLookup members, IdentityProviders providers, CancellationToken cancellation) =>
        Refusals.StepUp(SignInPolicy.Open.StepUpRequirement(), providers,
            SessionCookie.IdentityOf(http.User) is { } identity ? await members.LinkedProvidersAsync(identity, cancellation) : []);

    private static string KeyOf(VerifiedSignIn pending) => pending.Account.Key.ToString("N");

    /// <summary>The pending sign-in, when it is still the one that the person saw.</summary>
    private static async Task<VerifiedSignIn?> ConfirmedAsync(HttpContext http, string account, TimeProvider clock) =>
        await ProviderSignIn.PendingAsync(http, clock.GetUtcNow()) is { } pending && account == KeyOf(pending) ? pending : null;

    private static async Task<SignInAnswer> OpenAsync(HttpContext http, IdentityId identity, VerifiedSignIn pending)
    {
        await SessionCookie.SignInAsync(http, identity, pending.Authentication);
        await ProviderSignIn.ForgetPendingAsync(http);
        return new(pending.ReturnTo, null);
    }

    private static async Task<RefusedException> AbandonAsync(HttpContext http, string reason)
    {
        await ProviderSignIn.ForgetPendingAsync(http);
        return Refusals.Conflict(reason);
    }

    private static InvalidCommandException Expired() => new("This sign-in has expired. Go back and sign in again.");
}
