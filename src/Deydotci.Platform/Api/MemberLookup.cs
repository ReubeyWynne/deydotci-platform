using System.Reflection;
using System.Security.Claims;
using Deydotci.Platform.Access;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Tenancy;
using JasperFx;
using JasperFx.CodeGeneration.Frames;
using JasperFx.CodeGeneration.Model;
using Marten;
using Microsoft.AspNetCore.Authorization;
using Wolverine.Http;
using Wolverine.Http.CodeGen;

namespace Deydotci.Platform.Api;

/// <summary>
/// Checks <see cref="RequireMemberAttribute"/> and <see cref="RequirePermissionAttribute"/>. It looks the member up once
/// for each request and keeps the answer for the endpoint, which takes it as a <see cref="SignedInMember"/> parameter.
/// Handlers then check the resource's own scope.
/// </summary>
public sealed class MemberAuthorization(MemberLookup members, TimeProvider clock) : IAuthorizationHandler
{
    public async Task HandleAsync(AuthorizationHandlerContext context)
    {
        if (context.Resource is not HttpContext http) return;
        foreach (var requirement in context.PendingRequirements.ToArray())
        {
            if (requirement is not (RequireMemberAttribute or RequirePermissionAttribute)) continue;
            if (await FindAsync(http, context.User) is { Member: { } member } && Allows(requirement, member)) context.Succeed(requirement);
        }
    }

    /// <summary>An unknown key fails closed, so a misspelt attribute denies every request instead of allowing it.</summary>
    private bool Allows(IAuthorizationRequirement requirement, SignedInMember member) => requirement is RequireMemberAttribute
        || requirement is RequirePermissionAttribute needed && PermissionKey.TryParse(needed.Permission, out var permission)
            && member.Access.HoldsAnywhere(permission, clock.GetUtcNow());

    private async Task<MemberResult> FindAsync(HttpContext http, ClaimsPrincipal user)
    {
        if (http.Items[typeof(MemberResult)] is MemberResult found) return found;
        var result = Guid.TryParseExact(http.Request.RouteValues["org"] as string, "N", out var org)
            ? await members.FindAsync(user, new RootOrganisationId(org), http.RequestAborted)
            : default;
        http.Items[typeof(MemberResult)] = result;
        return result;
    }
}

/// <summary>
/// The member that the request's authorisation found, with the organisation's chart at that moment. It serves for names
/// and choices. Every command and query reads both streams again before it decides anything.
/// </summary>
public record SignedInMember(IdentityAccount Account, MemberAccess Access, OrganisationChart Chart)
{
    public RootOrganisationId Organisation => Chart.Organisation;
    public MembershipId Id => Access.Membership;
    public string Tenant => Organisation.ToTenantId();

    /// <summary>The generated code calls this before an endpoint that takes a <see cref="SignedInMember"/>.</summary>
    /// <remarks>An endpoint without one of the member attributes has no member, and fails here instead of running without a check.</remarks>
    public static SignedInMember Of(HttpContext http) => (http.Items[typeof(MemberResult)] as MemberResult?)?.Member
        ?? throw new InvalidOperationException("The endpoint needs [RequireMember] or [RequirePermission].");
}

/// <summary>Lets an endpoint take the <see cref="SignedInMember"/> as a parameter. Wolverine would otherwise read it from the request's body.</summary>
public sealed class SignedInMemberParameter : IParameterStrategy
{
    public bool TryMatch(HttpChain chain, IServiceContainer container, ParameterInfo parameter, out Variable? variable)
    {
        variable = null;
        if (parameter.ParameterType != typeof(SignedInMember)) return false;
        var find = new MethodCall(typeof(SignedInMember), nameof(SignedInMember.Of));
        chain.Middleware.Add(find);
        variable = find.ReturnVariable;
        return true;
    }
}

/// <summary>
/// The outcome of a lookup: a member who may open the organisation, or what a member's session still needs before it
/// can. Both are null when the identity isn't a member, so a caller that reads only <see cref="Member"/> fails closed.
/// </summary>
public readonly record struct MemberResult(SignedInMember? Member, SignInRequirement? Requirement, string OrganisationName = "");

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

    /// <summary>The keys of the providers that are linked to the identity.</summary>
    public async Task<string[]> LinkedProvidersAsync(IdentityId identity, CancellationToken cancellation)
    {
        await using var session = control.QuerySession();
        return [.. (await session.Query<ProviderBinding>().Where(binding => binding.IdentityKey == identity.Value).ToListAsync(cancellation))
            .Select(binding => binding.Provider).Distinct().Order(StringComparer.Ordinal)];
    }

    public async Task<MemberResult> FindAsync(ClaimsPrincipal user, RootOrganisationId organisation, CancellationToken cancellation)
    {
        if (SessionCookie.IdentityOf(user) is not { } identity) return default;
        IdentityAccount? account;
        IdentityMembership? link;
        OrganisationPlacement? placement;
        await using (var session = control.QuerySession())
        {
            placement = await session.LoadAsync<OrganisationPlacement>(organisation.Value, cancellation);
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
            ? new(null, requirement, placement.Name)
            : new(new(account, access, chart), null, placement.Name);
    }
}
