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
    public static async Task<IResult> Handle(EndMembership route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        await api.EndMembership(route.Org, form.Id("member"), cancellation);
        return Results.Redirect(new ListMembers(route.Org).Url);
    }
}

/// <summary>Answers with the page itself instead of a redirect, because nobody can read the secret a second time.</summary>
[Route("POST /orgs/{Org}/invitations")]
public sealed partial record Invite(string Org)
{
    public static async Task<IResult> Handle(Invite route, FormInput form, HttpContext http, IPlatformApi api, CancellationToken cancellation)
    {
        var issued = await api.InviteMember(route.Org, new() { Name = form.Text("name") }, cancellation);
        http.Response.Headers.CacheControl = "no-store";
        return new InvitationIssuedPage(issued, $"{http.Request.Scheme}://{http.Request.Host}{new ShowInvitation(issued.Secret).Url}");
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
        return Results.Redirect(new ListMembers(route.Org).Url);
    }
}

[Route("POST /orgs/{Org}/grants/revoke")]
public sealed partial record RevokeAccess(string Org)
{
    public static async Task<IResult> Handle(RevokeAccess route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        await api.RevokeGrant(route.Org, form.Id("member"), form.Id("grant"), cancellation);
        return Results.Redirect(new ListMembers(route.Org).Url);
    }
}
