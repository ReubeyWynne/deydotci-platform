using Deydotci.Platform.Access;
using Deydotci.Platform.Api.Contracts;
using Deydotci.Platform.Organisations;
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
        var managesAll = manageable.Any(unit => unit.Id == member.Chart.Root.Id.ToString());
        var policy = member.Chart.SignIn;
        var linked = member.Caller.LinkedProviders;
        var choices = managesAll ? providers.ChoicesFor(policy, linked) : [];
        return new(member.ToContext(now), [.. member.Access.Grants.Select(grant => grant.ToView(member.Chart, now))], member.Chart.ToTree(), manageable,
            member.Chart.ToEmployers(), managesAll, choices.Length > 0
                ? new(policy.Providers, policy.MaxAgeMinutes, [.. choices.Select(p => p.ToView(linked))])
                : null);
    }

    [WolverinePost("/api/orgs/{org}/units", OperationId = "AddUnit"), RequirePermission(Permissions.OrganisationManage)]
    public static Task AddUnit(AddUnit body, SignedInMember member, IMessageBus bus, CancellationToken cancellation) =>
        bus.InvokeForTenantAsync(member.Tenant, new Onboarding.AddUnit(member.Organisation, member.Id, OrganisationUnitId.New(),
            ParseId.Of<OrganisationUnitId>(body.Parent), body.Name), cancellation);

    [WolverinePost("/api/orgs/{org}/employers", OperationId = "AddEmployer"), RequirePermission(Permissions.OrganisationManage)]
    public static Task AddEmployer(AddEmployer body, SignedInMember member, IMessageBus bus, CancellationToken cancellation) =>
        bus.InvokeForTenantAsync(member.Tenant, new Onboarding.AddEmployer(member.Organisation, member.Id, EmployerId.New(), body.Name), cancellation);

    [WolverinePut("/api/orgs/{org}/sign-in-policy", OperationId = "SetSignInPolicy"), RequirePermission(Permissions.OrganisationManage)]
    public static Task SetSignInPolicy(SetSignInPolicy body, SignedInMember member, IMessageBus bus, CancellationToken cancellation) =>
        bus.InvokeForTenantAsync(member.Tenant, new Onboarding.SetSignInPolicy(member.Organisation, member.Id, body.Providers, body.MaxAgeMinutes,
            member.Caller.SignIns, member.Caller.LinkedProviders), cancellation);
}
