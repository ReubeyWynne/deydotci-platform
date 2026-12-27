using Deydotci.Web.Client;
using Deydotci.Web.Joining;
using Deydotci.Web.Live;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Members;

[Route("GET /orgs/{Org}/members")]
public sealed partial record ListMembers(string Org, int? Page = null, string? Q = null)
{
    public static async Task<IResult> Handle(ListMembers route, IPlatformApi api, CancellationToken cancellation)
    {
        var page = new MembersPage(route, await api.ListMembers(route.Org, route.Page, route.Q, cancellation));
        return page.Searched().WithDocument(page);
    }
}

/// <summary>Keeps the list of an open members page current.</summary>
[Route("GET /orgs/{Org}/members/live")]
public sealed partial record WatchMembers(string Org, int? Page = null, string? Q = null)
{
    [LiveStream]
    internal static IResult Handle(WatchMembers route, HttpContext http, IPlatformApi api, LiveStream live)
    {
        var address = new ListMembers(route.Org, route.Page, route.Q);
        return live.Follow(http, new(route.Org, address, [Areas.Access, Areas.Organisation]),
            read: cancellation => api.ListMembers(route.Org, route.Page, route.Q, cancellation),
            show: view => new MembersPage(address, view).Changed());
    }
}

// After each of the next three, the page's stream reads again and patches the list. Only the stream knows which part of it is open.

[Route("POST /orgs/{Org}/members/revoke")]
public sealed partial record EndMembership(string Org)
{
    public static async Task<IResult> Handle(EndMembership route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        var member = form.Id("member");
        await api.EndMembership(route.Org, member, cancellation);
        return Forms.Accepted("Ended membership.", MemberDialogs.End(member)).WithDocumentAt(new ListMembers(route.Org));
    }
}

[Route("POST /orgs/{Org}/grants")]
public sealed partial record GrantAccess(string Org)
{
    public static async Task<IResult> Handle(GrantAccess route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        await api.GrantRole(route.Org, form.Id("member"), new()
        {
            Grant = form.Id("grant"), Role = form.Text("role"), Unit = form.Id("unit"), ThisUnitOnly = form.Text("scope") == "only",
            From = form.Date("from"), Until = form.Date("until"),
        }, cancellation);
        // The form offers the members that the page shows, so the next one needs the same part of the list.
        var address = new ListMembers(route.Org, form.Number("page"), form.Text("q"));
        var page = new MembersPage(address, await api.ListMembers(address.Org, address.Page, address.Q, cancellation));
        return (Patch.Widgets(page.Form()) + Patch.Signals(GrantAccessForm.Member, "") + Forms.Accepted("Granted access.", MembersPage.GrantDrawer))
            .WithDocumentAt(address);
    }
}

[Route("POST /orgs/{Org}/grants/revoke")]
public sealed partial record RevokeAccess(string Org)
{
    public static async Task<IResult> Handle(RevokeAccess route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        var grant = form.Id("grant");
        await api.RevokeGrant(route.Org, form.Id("member"), grant, cancellation);
        return Forms.Accepted("Revoked grant.", MemberDialogs.Revoke(grant)).WithDocumentAt(new ListMembers(route.Org));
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
        var done = Button("Done", variant: ButtonVariant.Primary, command: Command.Close(MembersPage.InviteDrawer));
        return (Patch.Widgets(new InvitationLink(issued, address, done)) + Shell.ToastPatch($"Created invitation for {issued.Name}."))
            .WithDocument(new InvitationIssuedPage(issued, address));
    }
}
