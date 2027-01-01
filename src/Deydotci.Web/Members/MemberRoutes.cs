using Deydotci.Web.Client;
using Deydotci.Web.Joining;
using Deydotci.Web.Live;
using Deydotci.Web.Ui;
using Microsoft.AspNetCore.Authorization;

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
    [Authorize, SessionStream, LiveStream]
    internal static IResult Handle(WatchMembers route, HttpContext http, Signals signals, IPlatformApi api, LiveStream live)
    {
        var address = new ListMembers(route.Org, route.Page, route.Q);
        return live.Follow(http, signals, new(route.Org, address, [Areas.Access, Areas.Organisation]),
            read: cancellation => api.ListMembers(route.Org, route.Page, route.Q, cancellation),
            show: (before, view) => new MembersPage(address, view).Changed(before));
    }
}

/// <summary>
/// Asks before a grant is revoked, or before a membership ends when there is no grant. It fills and opens the page's one
/// dialog, so the list needs no dialog for each of its buttons. It takes the address of the list, because that is where the
/// viewer saw the member.
/// </summary>
[Route("GET /orgs/{Org}/members/{Member}/confirm")]
public sealed partial record ConfirmMemberChange(string Org, string Member, string? Grant = null, int? Page = null, string? Q = null)
{
    internal static ConfirmMemberChange Revoke(ListMembers list, string member, string grant) => new(list.Org, member, grant, list.Page, list.Q);

    internal static ConfirmMemberChange End(ListMembers list, string member) => new(list.Org, member, null, list.Page, list.Q);

    public static async Task<IResult> Handle(ConfirmMemberChange route, IPlatformApi api, CancellationToken cancellation)
    {
        var list = new ListMembers(route.Org, route.Page, route.Q);
        var view = await api.ListMembers(list.Org, list.Page, list.Q, cancellation);
        var member = view.Rows.FirstOrDefault(row => row.Id == route.Member);
        var grant = member?.Grants.FirstOrDefault(grant => grant.Id == route.Grant && grant.Revocable);
        if (member is null || (route.Grant is null ? !view.CanEndMemberships : grant is null))
            throw new RefusedException(new Refusal { Status = StatusCodes.Status409Conflict, Detail = "This list has changed. Reload the page and try again." });
        var dialog = grant is null ? MemberConfirmation.Ending(view.Context, member) : MemberConfirmation.Revocation(route.Org, member, grant);
        return (Patch.Widgets(dialog) + Patch.Run(Command.ShowModal(MemberConfirmation.Id))).WithDocumentAt(list);
    }
}

// After each of the next three, the page's stream reads again and patches the list. Only the stream knows which part of it is open.

[Route("POST /orgs/{Org}/members/revoke")]
public sealed partial record EndMembership(string Org)
{
    public static async Task<IResult> Handle(EndMembership route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        await api.EndMembership(route.Org, form.Id("member"), cancellation);
        return Forms.Accepted("Ended membership.", MemberConfirmation.Id).WithDocumentAt(new ListMembers(route.Org));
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
        await api.RevokeGrant(route.Org, form.Id("member"), form.Id("grant"), cancellation);
        return Forms.Accepted("Revoked grant.", MemberConfirmation.Id).WithDocumentAt(new ListMembers(route.Org));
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
