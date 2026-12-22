using System.Security.Claims;
using Deydotci.Platform.Access;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Organisations;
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
        var (member, needed) = await members.FindAsync(context.User, new RootOrganisationId(org), http.RequestAborted);
        // The refusal sends the browser to the organisation's page, which explains what the policy needs.
        if (needed is not null) http.Items[typeof(SignInRequirement)] = needed;
        if (member?.Access.HoldsAnywhere(permission, clock.GetUtcNow()) == true)
            context.Succeed(requirement);
    }
}

public record SignedInMember(IdentityAccount Account, MemberAccess Access);

/// <summary>
/// The outcome of a lookup: a member who may open the organisation, or what a member's session still needs before it
/// can. Both are null when the identity isn't a member, so a caller that reads only <see cref="Member"/> fails closed.
/// </summary>
public readonly record struct MemberResult(SignedInMember? Member, SignInRequirement? Requirement);

/// <summary>
/// Resolves the signed-in identity's membership in one organisation. The control plane answers who the identity is,
/// whether it belongs to the organisation and whether the organisation is active. Only then does the lookup open a
/// session in the organisation's tenant, wherever its placement puts it, and read the membership stream directly.
/// The organisation's own sign-in policy then decides whether this session is good enough.
/// </summary>
public sealed class MemberLookup(IControlPlaneStore control, IDocumentStore tenants, TimeProvider clock)
{
    public async Task<IdentityAccount?> AccountAsync(ClaimsPrincipal user, CancellationToken cancellation)
    {
        if (SessionCookie.IdentityOf(user) is not { } identity) return null;
        await using var session = control.QuerySession();
        return await session.LoadAsync<IdentityAccount>(identity.Value, cancellation);
    }

    /// <summary>The identity's memberships of active organisations, with each organisation's placement.</summary>
    public async Task<(IdentityMembership Link, OrganisationPlacement Placement)[]> MembershipsAsync(IdentityId identity, CancellationToken cancellation)
    {
        await using var session = control.QuerySession();
        var links = await session.Query<IdentityMembership>().Where(link => link.IdentityKey == identity.Value && link.Confirmed && !link.Ended).ToListAsync(cancellation);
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

    /// <summary>The keys of the providers that are linked to the identity.</summary>
    public async Task<string[]> LinkedProvidersAsync(IdentityId identity, CancellationToken cancellation)
    {
        await using var session = control.QuerySession();
        return [.. (await session.Query<ProviderBinding>().Where(binding => binding.IdentityKey == identity.Value).ToListAsync(cancellation))
            .Select(binding => binding.Provider).Distinct().Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// Whether the member could add another member now. An invitation is checked before it is claimed, so that one
    /// from a former administrator reserves nothing. The tenant checks again when the membership starts.
    /// </summary>
    public async Task<bool> MayInviteAsync(RootOrganisationId organisation, MembershipId inviter, CancellationToken cancellation)
    {
        await using var tenant = tenants.LightweightSession(organisation.ToTenantId());
        var access = await tenant.Events.FetchLatest<MemberAccess>(inviter.Value, cancellation);
        return access?.HoldsAnywhere(PermissionKey.AccessDelegate, clock.GetUtcNow()) == true;
    }

    public async Task<MemberResult> FindAsync(ClaimsPrincipal user, RootOrganisationId organisation, CancellationToken cancellation)
    {
        if (SessionCookie.IdentityOf(user) is not { } identity) return default;
        IdentityAccount? account;
        IdentityMembership? link;
        await using (var session = control.QuerySession())
        {
            var placement = await session.LoadAsync<OrganisationPlacement>(organisation.Value, cancellation);
            if (placement is not { IsActive: true }) return default;
            account = await session.LoadAsync<IdentityAccount>(identity.Value, cancellation);
            link = await session.LoadAsync<IdentityMembership>(IdentityMembership.KeyOf(identity, organisation), cancellation);
        }
        if (account is null || link is not { Confirmed: true, Ended: false }) return default;
        await using var tenant = tenants.LightweightSession(organisation.ToTenantId());
        var access = await tenant.Events.FetchLatest<MemberAccess>(link.MembershipKey, cancellation);
        if (access is not { Linked: true, Ended: false } || access.Identity != account.Identity) return default;
        var chart = await tenant.Events.FetchLatest<OrganisationChart>(organisation.Value, cancellation);
        if (chart is null) return default;
        return chart.SignIn.Check(SessionCookie.AuthenticationsOf(user), clock.GetUtcNow()) is { } requirement
            ? new(null, requirement)
            : new(new(account, access), null);
    }
}
