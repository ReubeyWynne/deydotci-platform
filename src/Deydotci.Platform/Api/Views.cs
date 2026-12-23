using Deydotci.Platform.Access;
using Deydotci.Platform.Api.Contracts;
using Deydotci.Platform.Onboarding;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Tenancy;

namespace Deydotci.Platform.Api;

/// <summary>
/// Turns domain types into contracts. Names, statuses and choices are worked out here, so that no client needs a rule of
/// the platform to show them.
/// </summary>
public static class Views
{
    /// <summary>The member of another enum with the same name. A test checks that every name has a match.</summary>
    public static T Same<T>(this Enum value) where T : struct, Enum => Enum.Parse<T>(value.ToString());

    public static ProviderView ToView(this IdentityProvider provider, IReadOnlyCollection<string> linked) => new(provider.Key, provider.Name, linked.Contains(provider.Key));

    public static OrganisationContext ToContext(this SignedInMember member, DateTimeOffset now) => new(member.Tenant, member.Chart.Name, member.Access.DisplayName,
        AccessPolicy.PermittedUnits(member.Access, member.Chart, PermissionKey.AccessDelegate, now).Count > 0,
        member.Access.HoldsAnywhere(PermissionKey.WorkforceAudit, now),
        member.Access.HoldsAnywhere(PermissionKey.AttendanceRead, now),
        member.Organisations ?? []);

    public static UnitView[] ToTree(this OrganisationChart chart) =>
        [.. chart.InTreeOrder().Select(unit => new UnitView(unit.Id.ToString(), unit.Name, chart.Depth(unit.Id)))];

    public static EmployerView[] ToEmployers(this OrganisationChart chart) =>
        [.. chart.Employers.OrderBy(employer => employer.Name).Select(employer => new EmployerView(employer.Id.ToString(), employer.Name))];

    /// <summary>The units in which the member holds a permission now, in tree order.</summary>
    public static UnitView[] UnitsWith(this SignedInMember member, PermissionKey permission, DateTimeOffset now)
    {
        var permitted = AccessPolicy.PermittedUnits(member.Access, member.Chart, permission, now).Select(unit => unit.ToString()).ToHashSet();
        return [.. member.Chart.ToTree().Where(unit => permitted.Contains(unit.Id))];
    }

    public static GrantView ToView(this Grant grant, OrganisationChart chart, DateTimeOffset now, bool revocable = false) =>
        new(grant.Id.ToString(), RoleCatalogue.Find(grant.Role)?.Name ?? grant.Role.Value, grant.Scope.Describe(chart), grant.Period.Until,
            grant.Revoked ? GrantStatus.Revoked
            : grant.IsActive(now) ? GrantStatus.Active
            : grant.Period.From > now ? GrantStatus.Scheduled
            : GrantStatus.Expired, revocable);

    /// <summary>
    /// The sign-ins that meet a requirement. While the organisation hasn't chosen a provider, only the linked ones are named.
    /// </summary>
    public static SignInNeeded ToSignIn(this SignInRequirement requirement, IdentityProviders providers, IReadOnlyCollection<string> linked) =>
        new(requirement.Reason, [.. providers.Of(requirement.Providers.Length == 0 ? linked : requirement.Providers).Select(p => p.ToView(linked))],
            requirement.MaxAge is not null);

    /// <summary>A step-up needs a provider that is already linked, because a new one proves nothing about the person.</summary>
    public static SignInNeeded ToStepUp(this SignInRequirement requirement, IdentityProviders providers, IReadOnlyCollection<string> linked) =>
        requirement.ToSignIn(providers, linked) is var needed ? needed with { Providers = [.. needed.Providers.Where(p => p.Linked)], Fresh = true } : needed;

    public static ProvisioningView ToView(this ProvisioningRequest request) => new(request.Id.ToString("N"), request.Name, request.Storage.Same<StorageKind>(),
        request.Status switch
        {
            ProvisioningStatus.Completed => Progress.Done,
            ProvisioningStatus.Stalled => Progress.Paused,
            ProvisioningStatus.Failed => Progress.Refused,
            ProvisioningStatus.AwaitingApproval => Progress.AwaitingApproval,
            _ => Progress.Working,
        }, request.Failure, request.Status == ProvisioningStatus.Completed ? request.Root.ToTenantId() : null);

    public static JoinView ToView(this MembershipJoin join) => new(join.Id.ToString("N"), join.OrganisationName,
        join.Status switch
        {
            JoinStatus.Completed => Progress.Done,
            JoinStatus.Stalled => Progress.Paused,
            JoinStatus.Rejected => Progress.Refused,
            _ => Progress.Working,
        }, join.Failure, join.Status == JoinStatus.Completed ? join.Root.ToTenantId() : null);
}

/// <summary>Reads the opaque IDs of the contracts.</summary>
internal static class ParseId
{
    public static T Of<T>(string? value) where T : struct, IGuidId<T> =>
        Guid.TryParseExact(value, "N", out var id) ? T.From(id) : throw new InvalidCommandException("The request has an invalid ID.");

    /// <summary>For an ID in the address. A malformed one names nothing.</summary>
    public static Guid Address(string? value) => Guid.TryParseExact(value, "N", out var id) ? id : throw Refusals.NotFound();
}
