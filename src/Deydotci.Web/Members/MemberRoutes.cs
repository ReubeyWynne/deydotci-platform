using Deydotci.Web.Client;
using Deydotci.Web.Joining;
using Deydotci.Web.Live;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Members;

[Route("GET /orgs/{Org}/members")]
public sealed partial record ListMembers(string Org, int? Page = null)
{
    public static async Task<IResult> Handle(ListMembers route, IPlatformApi api, CancellationToken cancellation) =>
        new MembersPage(route, await api.ListMembers(route.Org, route.Page, cancellation));
}

/// <summary>Keeps the list of an open members page current.</summary>
[Route("GET /orgs/{Org}/members/live")]
public sealed partial record WatchMembers(string Org, int? Page = null)
{
    [LiveStream]
    internal static IResult Handle(WatchMembers route, HttpContext http, IPlatformApi api, LiveStream live)
    {
        var address = new ListMembers(route.Org, route.Page);
        return live.Follow(http, new(route.Org, address, [Areas.Access, Areas.Organisation]),
            read: cancellation => api.ListMembers(route.Org, route.Page, cancellation),
            show: view => new MembersPage(address, view).Changed());
    }
}

// After each of the next three, the page's stream reads again and patches the list. Only the stream knows which page of it is open.

[Route("POST /orgs/{Org}/members/revoke")]
public sealed partial record EndMembership(string Org)
{
    public static async Task<IResult> Handle(EndMembership route, FormInput form, HttpContext http, IPlatformApi api, CancellationToken cancellation)
    {
        var member = form.Id("member");
        await api.EndMembership(route.Org, member, cancellation);
        return http.Saved(new ListMembers(route.Org), "Ended membership.", overlay: MemberDialogs.End(member));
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
        return await http.Saved(new ListMembers(route.Org), "Granted access.", async () =>
            Patch.Widgets(new MembersPage(new(route.Org), await api.ListMembers(route.Org, null, cancellation)).Form()), overlay: MembersPage.GrantDrawer);
    }
}

[Route("POST /orgs/{Org}/grants/revoke")]
public sealed partial record RevokeAccess(string Org)
{
    public static async Task<IResult> Handle(RevokeAccess route, FormInput form, HttpContext http, IPlatformApi api, CancellationToken cancellation)
    {
        var grant = form.Id("grant");
        await api.RevokeGrant(route.Org, form.Id("member"), grant, cancellation);
        return http.Saved(new ListMembers(route.Org), "Revoked grant.", overlay: MemberDialogs.Revoke(grant));
    }
}

/// <summary>Shows the one-time invitation link without caching.</summary>
[Route("POST /orgs/{Org}/invitations")]
public sealed partial record Invite(string Org)
{
    public static async Task<IResult> Handle(Invite route, FormInput form, HttpContext http, IPlatformApi api, CancellationToken cancellation)
    {
        var issued = await api.InviteMember(route.Org, new() { Name = form.Text("name") }, cancellation);
        http.Response.Headers.CacheControl = "no-store";
        var address = $"{http.Request.Scheme}://{http.Request.Host}{new ShowInvitation(issued.Secret).Url}";
        if (!http.IsDatastar()) return new InvitationIssuedPage(issued, address);
        var done = Button("Done", variant: ButtonVariant.Primary, command: Command.Close(MembersPage.InviteDrawer));
        return Patch.Widgets(new InvitationLink(issued, address, done)) + Shell.ToastPatch($"Created invitation for {issued.Name}.");
    }
}
