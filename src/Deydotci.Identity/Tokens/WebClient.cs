using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Deydotci.Identity;

/// <summary>The one client: the host that serves the pages. It keeps its secret and its tokens away from the browser.</summary>
public sealed record WebClient(Uri Address, string Secret)
{
    public const string Id = "deydotci-web";

    /// <summary>The scope that a client asks for, and the audience of the token that it then gets.</summary>
    public const string ApiScope = "platform", ApiAudience = "deydotci-platform";

    /// <summary>
    /// The scope of the token that the client gets for itself, without a person. It opens only the stream that says which
    /// areas of which organisations changed.
    /// </summary>
    public const string SignalsScope = "signals";

    /// <summary>Writes the client's current settings, so that a changed address or secret needs only a restart.</summary>
    public async Task RegisterAsync(IOpenIddictApplicationManager applications, CancellationToken cancellation)
    {
        var client = new OpenIddictApplicationDescriptor
        {
            ClientId = Id, ClientSecret = Secret, ClientType = ClientTypes.Confidential, ConsentType = ConsentTypes.Implicit, DisplayName = "deydotci",
            RedirectUris = { new Uri(Address, "/signed-in") },
            PostLogoutRedirectUris = { new Uri(Address, "/signed-out") },
            Permissions =
            {
                Permissions.Endpoints.Authorization, Permissions.Endpoints.PushedAuthorization, Permissions.Endpoints.Token,
                Permissions.Endpoints.EndSession, Permissions.Endpoints.Revocation,
                Permissions.GrantTypes.AuthorizationCode, Permissions.GrantTypes.RefreshToken, Permissions.GrantTypes.ClientCredentials,
                Permissions.ResponseTypes.Code, Permissions.Prefixes.Scope + ApiScope, Permissions.Prefixes.Scope + SignalsScope,
            },
            Requirements = { Requirements.Features.ProofKeyForCodeExchange },
        };
        if (await applications.FindByClientIdAsync(Id, cancellation) is { } existing) await applications.UpdateAsync(existing, client, cancellation);
        else await applications.CreateAsync(client, cancellation);
    }
}
