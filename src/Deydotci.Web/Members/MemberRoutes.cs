using Deydotci.Web.Client;
using Deydotci.Web.Joining;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Members;

[Route("GET /orgs/{Org}/members")]
public sealed partial record ListMembers(string Org, int? Page = null)
{
    public static async Task<IResult> Handle(ListMembers route, PlatformApi api, CancellationToken cancellation) =>
        new MembersPage(await api.Members(route.Org, route.Page, cancellation));
}

/// <summary>Adds an identity that only the development sign-in can open.</summary>
[Route("POST /orgs/{Org}/members")]
public sealed partial record AddMember(string Org)
{
    public static async Task<IResult> Handle(AddMember route, FormInput form, PlatformApi api, CancellationToken cancellation)
    {
        await api.AddMemberForDevelopment(route.Org, new(form.Id("membership"), form.Id("identity"), form.Text("name")), cancellation);
        return Results.Redirect(new ListMembers(route.Org).Url);
    }
}

[Route("POST /orgs/{Org}/members/revoke")]
public sealed partial record EndMembership(string Org)
{
    public static async Task<IResult> Handle(EndMembership route, FormInput form, PlatformApi api, CancellationToken cancellation)
    {
        await api.EndMembership(route.Org, form.Id("member"), cancellation);
        return Results.Redirect(new ListMembers(route.Org).Url);
    }
}

/// <summary>Answers with the page itself instead of a redirect, because nobody can read the secret a second time.</summary>
[Route("POST /orgs/{Org}/invitations")]
public sealed partial record Invite(string Org)
{
    public static async Task<IResult> Handle(Invite route, FormInput form, HttpContext http, PlatformApi api, CancellationToken cancellation)
    {
        var issued = await api.Invite(route.Org, new(form.Text("name")), cancellation);
        http.Response.Headers.CacheControl = "no-store";
        return new InvitationIssuedPage(issued, $"{http.Request.Scheme}://{http.Request.Host}{new ShowInvitation(issued.Secret).Url}");
    }
}

[Route("POST /orgs/{Org}/grants")]
public sealed partial record GrantAccess(string Org)
{
    public static async Task<IResult> Handle(GrantAccess route, FormInput form, PlatformApi api, CancellationToken cancellation)
    {
        await api.Grant(route.Org, form.Id("member"), new(form.Id("grant"), form.Text("role"), form.Id("unit"), form.Text("scope") == "only",
            form.Date("from"), form.Date("until")), cancellation);
        return Results.Redirect(new ListMembers(route.Org).Url);
    }
}

[Route("POST /orgs/{Org}/grants/revoke")]
public sealed partial record RevokeAccess(string Org)
{
    public static async Task<IResult> Handle(RevokeAccess route, FormInput form, PlatformApi api, CancellationToken cancellation)
    {
        await api.Revoke(route.Org, form.Id("member"), form.Id("grant"), cancellation);
        return Results.Redirect(new ListMembers(route.Org).Url);
    }
}
