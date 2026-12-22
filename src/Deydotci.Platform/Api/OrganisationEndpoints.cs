using Deydotci.Platform.Access;
using Deydotci.Platform.Api.Contracts;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Shared;
using Wolverine;
using Wolverine.Http;

namespace Deydotci.Platform.Api;

public static class OrganisationEndpoints
{
    [WolverineGet("/api/orgs/{org}", OperationId = "GetOrganisation"), RequireMember]
    public static OrganisationView Get(SignedInMember member, IdentityProviders providers, TimeProvider clock)
    {
        var now = clock.GetUtcNow();
        var manageable = member.UnitsWith(PermissionKey.OrganisationManage, now);
        var policy = member.Chart.SignIn;
        return new(member.ToContext(now), [.. member.Access.Grants.Select(grant => grant.ToView(member.Chart, now))], member.Chart.ToTree(), manageable,
            manageable.Any(unit => unit.Id == member.Chart.Root.Id.ToString()) && providers.All.Count > 0
                ? new(policy.Providers, policy.MaxAgeMinutes, [.. providers.All.Select(p => p.ToView())])
                : null);
    }

    [WolverinePost("/api/orgs/{org}/units", OperationId = "AddUnit"), RequirePermission(Permissions.OrganisationManage)]
    public static Task AddUnit(AddUnit body, SignedInMember member, IMessageBus bus, CancellationToken cancellation) =>
        bus.InvokeForTenantAsync(member.Tenant, new Onboarding.AddUnit(member.Organisation, member.Id, OrganisationUnitId.New(),
            ParseId.Of<OrganisationUnitId>(body.Parent), body.Name), cancellation);

    [WolverinePut("/api/orgs/{org}/sign-in-policy", OperationId = "SetSignInPolicy"), RequirePermission(Permissions.OrganisationManage)]
    public static Task SetSignInPolicy(SetSignInPolicy body, SignedInMember member, HttpContext http, IMessageBus bus, CancellationToken cancellation) =>
        bus.InvokeForTenantAsync(member.Tenant, new Onboarding.SetSignInPolicy(member.Organisation, member.Id, body.Providers, body.MaxAgeMinutes,
            SessionCookie.AuthenticationsOf(http.User)), cancellation);
}
