using Deydotci.Web.Client;
using Deydotci.Web.Joining;
using Deydotci.Web.Live;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Members;

[Route("GET /orgs/{Org}/members")]
public sealed partial record ListMembers(string Org, int? Page = null)
{
    public static async Task<IResult> Handle(ListMembers route, IPlatformApi api, CancellationToken cancellation) =>
        new MembersPage(await api.ListMembers(route.Org, route.Page, cancellation), route.Page);
}

/// <summary>Keeps the list of an open members page current. The page states what it shows, and which release drew it.</summary>
[Route("GET /orgs/{Org}/members/live")]
public sealed partial record WatchMembers(string Org, string Release = "", string Version = "", string Choices = "", int? Page = null)
{
    [LiveStream]
    internal static IResult Handle(WatchMembers route, HttpContext http, IPlatformApi api, LiveStream live) =>
        live.Follow(http, new(route.Org, [Areas.Access, Areas.Organisation], route.Release, route.Version, new ListMembers(route.Org, route.Page)),
            async cancellation => new MembersPage(await api.ListMembers(route.Org, route.Page, cancellation), route.Page).Live(route.Choices));
}

[Route("POST /orgs/{Org}/members/revoke")]
public sealed partial record EndMembership(string Org)
{
    public static async Task<IResult> Handle(EndMembership route, FormInput form, HttpContext http, IPlatformApi api, CancellationToken cancellation)
    {
        var member = form.Id("member");
        await api.EndMembership(route.Org, member, cancellation);
        if (!http.IsDatastar()) return Results.Redirect(new ListMembers(route.Org).Url);
        var page = new MembersPage(await api.ListMembers(route.Org, null, cancellation));
        return Patch.Combine([
            Shell.CloseOverlay("end-" + member),
            Patch.Widgets(page.Members(), page.MemberDialogs(), page.GrantForm()),
            Shell.ToastPatch("Ended membership."),
        ]);
    }
}

/// <summary>Shows the one-time invitation link without caching; Datastar patches it inside the vault drawer.</summary>
[Route("POST /orgs/{Org}/invitations")]
public sealed partial record Invite(string Org)
{
    public static async Task<IResult> Handle(Invite route, FormInput form, HttpContext http, IPlatformApi api, CancellationToken cancellation)
    {
        var issued = await api.InviteMember(route.Org, new() { Name = form.Text("name") }, cancellation);
        http.Response.Headers.CacheControl = "no-store";
        var address = $"{http.Request.Scheme}://{http.Request.Host}{new ShowInvitation(issued.Secret).Url}";
        if (!http.IsDatastar()) return new InvitationIssuedPage(issued, address);
        return Patch.Combine([
            Patch.Widgets(MembersPage.InvitationResult(issued, address)),
            Shell.ToastPatch($"Created invitation for {issued.Name}."),
        ]);
    }
}

[Route("POST /orgs/{Org}/grants")]
public sealed partial record GrantAccess(string Org)
{
    public static async Task<IResult> Handle(GrantAccess route, FormInput form, HttpContext http, IPlatformApi api, CancellationToken cancellation)
    {
        await api.GrantRole(route.Org, form.Id("member"), new()
        {
            Grant = form.Id("grant"), Role = form.Text("role"), Unit = form.Id("unit"), ThisUnitOnly = form.Text("scope") == "only",
            From = form.Date("from"), Until = form.Date("until"),
        }, cancellation);
        if (!http.IsDatastar()) return Results.Redirect(new ListMembers(route.Org).Url);
        var page = new MembersPage(await api.ListMembers(route.Org, null, cancellation));
        return Patch.Combine([
            Shell.CloseOverlay(MembersPage.GrantDrawer),
            Patch.Widgets(page.Members(), page.MemberDialogs(), page.GrantForm()),
            Shell.ToastPatch("Granted access."),
        ]);
    }
}

[Route("POST /orgs/{Org}/grants/revoke")]
public sealed partial record RevokeAccess(string Org)
{
    public static async Task<IResult> Handle(RevokeAccess route, FormInput form, HttpContext http, IPlatformApi api, CancellationToken cancellation)
    {
        var grant = form.Id("grant");
        await api.RevokeGrant(route.Org, form.Id("member"), grant, cancellation);
        if (!http.IsDatastar()) return Results.Redirect(new ListMembers(route.Org).Url);
        var page = new MembersPage(await api.ListMembers(route.Org, null, cancellation));
        return Patch.Combine([
            Shell.CloseOverlay("revoke-" + grant),
            Patch.Widgets(page.Members(), page.MemberDialogs()),
            Shell.ToastPatch("Revoked grant."),
        ]);
    }
}
