using Deydotci.Platform.Identity;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Tenancy;
using Marten;
using Wolverine;

namespace Deydotci.Platform.Web;

/// <summary>
/// Turns a verified sign-in at a provider into a session. A known provider account opens its identity. An unknown one
/// changes nothing until the person confirms, with a form post, that they want a new account or a link.
/// </summary>
public static class SignInEndpoints
{
    public static void MapSignIn(this WebApplication app)
    {
        app.MapGet("/sign-in/{provider}", async (string provider, string? returnTo, bool? fresh, bool? link, HttpContext http,
            MemberLookup members, IdentityProviders providers, TimeProvider clock) =>
        {
            if (providers.Find(provider) is null) return Endpoints.NotFound();
            var identity = SessionCookie.IdentityOf(http.User);
            if (link == true && identity is null)
                return Endpoints.Refused(StatusCodes.Status401Unauthorized, "Sign in before you link another provider.");
            if (link == true && StepUp.Find(SessionCookie.AuthenticationsOf(http.User), clock.GetUtcNow()) is null)
                return await StepUpToLink(http, members, providers, provider);
            return ProviderSignIn.Challenge(provider, returnTo, fresh == true, link == true ? identity : null);
        });

        app.MapGet("/sign-in/failed", () =>
            Endpoints.Refused(StatusCodes.Status400BadRequest, "The sign-in didn't finish. Go back and try again."));

        app.MapGet("/sign-in/complete", async (HttpContext http, MemberLookup members, IControlPlaneStore store, IdentityProviders providers, TimeProvider clock) =>
        {
            if (await ProviderSignIn.PendingAsync(http, clock.GetUtcNow()) is not { } pending) return Expired();
            var current = await members.AccountAsync(http.User, http.RequestAborted);
            if (pending.LinkTo is { } expected && current?.Identity != expected)
                return await Abandon(http, "Your session changed while you were linking a provider. Sign in and try again.");

            await using var session = store.QuerySession();
            var binding = await session.LoadAsync<ProviderBinding>(pending.Account.Key, http.RequestAborted);
            if (binding is null) return new ConfirmSignInPage(pending, providers.NameOf(pending.Account.Provider), current);
            if (pending.LinkTo is { } linking && binding.Identity != linking)
                return await Abandon(http, "That sign-in already belongs to another account.");
            return await Open(http, binding.Identity, pending);
        });

        app.MapPost("/sign-in/register", async (HttpContext http, IControlPlaneStore store, IMessageBus bus, TimeProvider clock) =>
            await Endpoints.Run(async () =>
            {
                if (!http.Request.HasFormContentType) return Results.BadRequest();
                var form = await http.Request.ReadFormAsync(http.RequestAborted);
                if (await Confirmed(http, form["account"], clock) is not { LinkTo: null } pending) return Expired();
                await using (var session = store.QuerySession())
                {
                    // A second submission of the same form finds the account that the first one created.
                    if (await session.LoadAsync<ProviderBinding>(pending.Account.Key, http.RequestAborted) is not null)
                        return Results.Redirect("/sign-in/complete");
                }
                var identity = IdentityId.New();
                await bus.InvokeAsync(new RegisterIdentity(identity, form["name"].ToString(), pending.Account), http.RequestAborted);
                return await Open(http, identity, pending);
            }));

        app.MapPost("/sign-in/link", async (HttpContext http, MemberLookup members, IdentityProviders providers, IMessageBus bus, TimeProvider clock) =>
            await Endpoints.Run(async () =>
            {
                if (!http.Request.HasFormContentType) return Results.BadRequest();
                var form = await http.Request.ReadFormAsync(http.RequestAborted);
                if (await Confirmed(http, form["account"], clock) is not { } pending) return Expired();
                var current = await members.AccountAsync(http.User, http.RequestAborted);
                // The form names the identity that the page showed, in case the session changed in another tab since.
                if (current is null || form["identity"] != current.Identity.ToString() || pending.LinkTo is { } expected && expected != current.Identity)
                    return await Abandon(http, "Your session changed while you were linking a provider. Sign in and try again.");
                // The new account's own sign-in doesn't count. It is in the pending cookie, not in the session.
                var session = SessionCookie.AuthenticationsOf(http.User);
                if (StepUp.Find(session, clock.GetUtcNow()) is null)
                {
                    await ProviderSignIn.ForgetPendingAsync(http);
                    return await StepUpToLink(http, members, providers, pending.Account.Provider);
                }
                await bus.InvokeAsync(new LinkProvider(current.Identity, pending.Account, session), http.RequestAborted);
                return await Open(http, current.Identity, pending);
            }));
    }

    /// <summary>Asks for a recent sign-in through a provider that is already linked, and then starts the link again.</summary>
    private static async Task<IResult> StepUpToLink(HttpContext http, MemberLookup members, IdentityProviders providers, string provider)
    {
        var account = await members.AccountAsync(http.User, http.RequestAborted);
        var linked = account is null ? [] : providers.Linked(await members.LinkedProvidersAsync(account.Identity, http.RequestAborted));
        return new StepUpPage(account?.DisplayName, SignInPolicy.Open.StepUpRequirement(), $"/sign-in/{provider}?link=true", linked);
    }

    /// <summary>The pending sign-in, when it is still the one that the submitted page showed.</summary>
    private static async Task<VerifiedSignIn?> Confirmed(HttpContext http, string? account, TimeProvider clock) =>
        await ProviderSignIn.PendingAsync(http, clock.GetUtcNow()) is { } pending && account == pending.Account.Key.ToString("N") ? pending : null;

    private static async Task<IResult> Open(HttpContext http, IdentityId identity, VerifiedSignIn pending)
    {
        await SessionCookie.SignInAsync(http, identity, pending.Authentication);
        await ProviderSignIn.ForgetPendingAsync(http);
        return Results.Redirect(pending.ReturnTo);
    }

    private static async Task<IResult> Abandon(HttpContext http, string reason)
    {
        await ProviderSignIn.ForgetPendingAsync(http);
        return Endpoints.Refused(StatusCodes.Status409Conflict, reason);
    }

    private static IResult Expired() =>
        Endpoints.Refused(StatusCodes.Status400BadRequest, "This sign-in has expired. Go back and sign in again.");
}
