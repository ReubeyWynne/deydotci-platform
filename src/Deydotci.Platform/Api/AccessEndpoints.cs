using Deydotci.Platform.Access;
using Deydotci.Platform.Api.Contracts;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Shared;
using Wolverine;
using Wolverine.Http;

namespace Deydotci.Platform.Api;

public static class AccessEndpoints
{
    [WolverineGet("/api/orgs/{org}/members", OperationId = "ListMembers"), RequirePermission(Permissions.AccessDelegate)]
    public static async Task<MembersView> List(int? page, SignedInMember member, IdentityProviders providers, DevelopmentSignInOption development,
        IMessageBus bus, TimeProvider clock, CancellationToken cancellation)
    {
        var now = clock.GetUtcNow();
        var members = await bus.InvokeForTenantAsync<MemberPage>(member.Tenant, new ListMembers(member.Organisation, member.Id, page ?? 1), cancellation);
        return new(member.ToContext(now),
            [.. members.Rows.Select(row => new MemberView(row.Membership.ToString(), row.DisplayName,
                [.. row.Grants.Select(g => g.Grant.ToView(member.Chart, now, g.Revocable))]))],
            new(members.Page, members.PageCount, members.Total),
            member.UnitsWith(PermissionKey.AccessDelegate, now), [.. RoleCatalogue.All.Select(role => new RoleView(role.Id.Value, role.Name))],
            Delegation.CanEndMemberships(member.Access, member.Chart, now), providers.All.Count > 0, development.On);
    }

    [WolverinePost("/api/orgs/{org}/invitations", OperationId = "InviteMember"), RequirePermission(Permissions.AccessDelegate)]
    public static async Task<InvitationIssued> Invite(InviteMember body, SignedInMember member, HttpContext http, IMessageBus bus, TimeProvider clock,
        CancellationToken cancellation)
    {
        var secret = Invitation.NewSecret();
        var name = DisplayName.Validate(body.Name);
        await bus.InvokeAsync(new IssueInvitation(Invitation.KeyOf(secret), member.Organisation, member.Chart.Name, MembershipId.New(), member.Id, name), cancellation);
        http.Response.Headers.CacheControl = "no-store";
        return new(member.ToContext(clock.GetUtcNow()), name, secret, Invitation.Lifetime.Days);
    }

    [WolverineDelete("/api/orgs/{org}/members/{membership}", OperationId = "EndMembership"), RequirePermission(Permissions.AccessDelegate)]
    public static Task EndMembership(string membership, SignedInMember member, IMessageBus bus, CancellationToken cancellation) =>
        bus.InvokeForTenantAsync(member.Tenant, new RevokeMembership(member.Organisation, member.Id, ParseId.Of<MembershipId>(membership)), cancellation);

    [WolverinePost("/api/orgs/{org}/members/{membership}/grants", OperationId = "GrantRole"), RequirePermission(Permissions.AccessDelegate)]
    public static Task Grant(string membership, GrantRole body, SignedInMember member, IMessageBus bus, TimeProvider clock, CancellationToken cancellation)
    {
        var unit = ParseId.Of<OrganisationUnitId>(body.Unit);
        // No start or today means now, because the start of today has already passed. Any other date passes through, so
        // that the domain rejects a date in the past.
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        return bus.InvokeForTenantAsync(member.Tenant, new GrantAccess(member.Organisation, member.Id, ParseId.Of<MembershipId>(membership),
            ParseId.Of<GrantId>(body.Grant), new RoleId(body.Role), body.ThisUnitOnly ? AccessScope.Only(unit) : AccessScope.Subtree(unit),
            body.From == today ? null : StartOf(body.From), StartOf(body.Until)), cancellation);
    }

    [WolverineDelete("/api/orgs/{org}/members/{membership}/grants/{grant}", OperationId = "RevokeGrant"), RequirePermission(Permissions.AccessDelegate)]
    public static Task Revoke(string membership, string grant, SignedInMember member, IMessageBus bus, CancellationToken cancellation) =>
        bus.InvokeForTenantAsync(member.Tenant, new RevokeAccess(member.Organisation, member.Id, ParseId.Of<MembershipId>(membership),
            ParseId.Of<GrantId>(grant)), cancellation);

    private static DateTimeOffset? StartOf(DateOnly? date) => date is { } day ? new(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) : null;
}
