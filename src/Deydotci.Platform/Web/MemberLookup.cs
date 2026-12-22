using System.Security.Claims;
using Deydotci.Platform.Access;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Tenancy;
using Marten;
using Microsoft.AspNetCore.Authorization;

namespace Deydotci.Platform.Web;

/// <summary>
/// Checks <see cref="RequirePermissionAttribute"/>: the signed-in member must hold the permission somewhere in the
/// organisation named by the <c>org</c> route value. Handlers then check the resource's own scope.
/// </summary>
public sealed class RequirePermissionAuthorization(MemberLookup members, TimeProvider clock)
    : AuthorizationHandler<RequirePermissionAttribute>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, RequirePermissionAttribute requirement)
    {
        if (context.Resource is not HttpContext http) return;
        // An unknown key fails closed, so a misspelt attribute denies every request instead of allowing it.
        if (!PermissionKey.TryParse(requirement.Permission, out var permission)) return;
        if (!Guid.TryParseExact(http.Request.RouteValues["org"] as string, "N", out var org)) return;
        var member = await members.FindAsync(context.User, new RootOrganisationId(org), http.RequestAborted);
        if (member?.Access.HoldsAnywhere(permission, clock.GetUtcNow()) == true)
            context.Succeed(requirement);
    }
}

public record SignedInMember(IdentityAccount Account, MemberAccess Access);

/// <summary>
/// Resolves the signed-in identity's membership in one organisation. The control plane answers who the identity is,
/// whether it belongs to the organisation and whether the organisation is active. Only then does the lookup open a
/// session in the organisation's tenant, wherever its placement puts it, and read the membership stream directly.
/// </summary>
public sealed class MemberLookup(IControlPlaneStore control, IDocumentStore tenants)
{
    public const string IdentityClaim = ClaimTypes.NameIdentifier;

    public static IdentityId? IdentityOf(ClaimsPrincipal user) =>
        Guid.TryParseExact(user.FindFirstValue(IdentityClaim), "N", out var id) ? new IdentityId(id) : null;

    public async Task<IdentityAccount?> AccountAsync(ClaimsPrincipal user, CancellationToken cancellation)
    {
        if (IdentityOf(user) is not { } identity) return null;
        await using var session = control.QuerySession();
        return await session.LoadAsync<IdentityAccount>(identity.Value, cancellation);
    }

    /// <summary>The identity's memberships of active organisations, with each organisation's placement.</summary>
    public async Task<(IdentityMembership Link, OrganisationPlacement Placement)[]> MembershipsAsync(IdentityId identity, CancellationToken cancellation)
    {
        await using var session = control.QuerySession();
        var links = await session.Query<IdentityMembership>().Where(link => link.IdentityKey == identity.Value && link.Confirmed).ToListAsync(cancellation);
        var placements = await session.LoadManyAsync<OrganisationPlacement>(cancellation, links.Select(link => link.OrganisationKey));
        return [.. links
            .Join(placements.Where(p => p.IsActive), link => link.OrganisationKey, placement => placement.Id, (link, placement) => (link, placement))
            .OrderBy(pair => pair.link.OrganisationName, StringComparer.CurrentCultureIgnoreCase)];
    }

    public async Task<string> OrganisationNameAsync(RootOrganisationId organisation, CancellationToken cancellation)
    {
        await using var session = control.QuerySession();
        return (await session.LoadAsync<OrganisationPlacement>(organisation.Value, cancellation))?.Name ?? "";
    }

    public async Task<SignedInMember?> FindAsync(ClaimsPrincipal user, RootOrganisationId organisation, CancellationToken cancellation)
    {
        if (IdentityOf(user) is not { } identity) return null;
        IdentityAccount? account;
        IdentityMembership? link;
        await using (var session = control.QuerySession())
        {
            var placement = await session.LoadAsync<OrganisationPlacement>(organisation.Value, cancellation);
            if (placement is not { IsActive: true }) return null;
            account = await session.LoadAsync<IdentityAccount>(identity.Value, cancellation);
            link = await session.LoadAsync<IdentityMembership>(IdentityMembership.KeyOf(identity, organisation), cancellation);
        }
        if (account is null || link is not { Confirmed: true }) return null;
        await using var tenant = tenants.LightweightSession(organisation.ToTenantId());
        var access = await tenant.Events.FetchLatest<MemberAccess>(link.MembershipKey, cancellation);
        return access is not { Linked: true } || access.Identity != account.Identity ? null : new(account, access);
    }
}
