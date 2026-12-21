using System.Security.Claims;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Shared;
using Marten;
using Microsoft.AspNetCore.Authorization;

namespace Deydotci.Platform.Access;

/// <summary>
/// Requires the signed-in member to hold a permission in the organisation named by the <c>org</c> route value.
/// It checks only that some active grant includes the permission. The handler then checks the resource's own
/// scope against data that it loads, through the same <see cref="AccessPolicy"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true)]
public sealed class RequirePermissionAttribute(string permission)
    : AuthorizeAttribute, IAuthorizationRequirement, IAuthorizationRequirementData
{
    public string Permission { get; } = permission;

    public IEnumerable<IAuthorizationRequirement> GetRequirements() => [this];
}

public sealed class RequirePermissionAuthorization(MemberLookup members, TimeProvider clock)
    : AuthorizationHandler<RequirePermissionAttribute>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, RequirePermissionAttribute requirement)
    {
        if (context.Resource is not HttpContext http) return;
        if (!Guid.TryParseExact(http.Request.RouteValues["org"] as string, "N", out var org)) return;
        var member = await members.FindAsync(context.User, new RootOrganisationId(org), http.RequestAborted);
        if (member?.Access.HoldsAnywhere(requirement.Permission, clock.GetUtcNow()) == true)
            context.Succeed(requirement);
    }
}

public record SignedInMember(IdentityAccount Account, MemberAccess Access);

/// <summary>Finds the signed-in identity's membership in one organisation, reading the membership stream directly.</summary>
public sealed class MemberLookup(IDocumentStore store)
{
    public const string IdentityClaim = ClaimTypes.NameIdentifier;

    public static IdentityId? IdentityOf(ClaimsPrincipal user) =>
        Guid.TryParseExact(user.FindFirstValue(IdentityClaim), "N", out var id) ? new IdentityId(id) : null;

    public async Task<IdentityAccount?> AccountAsync(ClaimsPrincipal user, CancellationToken cancellation)
    {
        if (IdentityOf(user) is not { } identity) return null;
        await using var session = store.QuerySession();
        return await session.LoadAsync<IdentityAccount>(identity.Value, cancellation);
    }

    public async Task<SignedInMember?> FindAsync(ClaimsPrincipal user, RootOrganisationId organisation, CancellationToken cancellation)
    {
        var account = await AccountAsync(user, cancellation);
        if (account?.In(organisation) is not { } membership) return null;
        await using var session = store.LightweightSession(organisation.ToTenantId());
        var access = await session.Events.FetchLatest<MemberAccess>(membership.Membership.Value, cancellation);
        return access is null || access.Identity != account.Identity ? null : new(account, access);
    }
}
