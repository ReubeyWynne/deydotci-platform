using Deydotci.Platform.Api.Contracts;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Wolverine.Http;

namespace Deydotci.Platform.Api;

public static class SessionEndpoints
{
    /// <summary>Who the caller is, and what they can open. Without a token, it answers with only the providers.</summary>
    [WolverineGet("/api/session", OperationId = "GetSession")]
    public static async Task<SessionView> Get(HttpContext http, MemberLookup members, IdentityProviders providers, CancellationToken cancellation)
    {
        var caller = Caller.Of(http.User);
        var memberships = caller is null ? [] : await members.MembershipsAsync(caller.Identity, cancellation);
        return new(caller is null ? null : new(caller.Identity.ToString(), caller.Name),
            [.. memberships.Select(m => new MembershipView(m.Placement.Organisation.ToTenantId(), m.Placement.Name, m.Placement.Storage.Same<StorageKind>()))],
            [.. providers.All.Select(p => p.ToView(caller?.LinkedProviders.Contains(p.Key) == true))]);
    }
}
