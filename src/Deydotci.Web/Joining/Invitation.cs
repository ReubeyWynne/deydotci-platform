using Deydotci.Web.Client;
using Deydotci.Web.SignIn;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Joining;

[Route("GET /invitations/{Secret}")]
public sealed partial record ShowInvitation(string Secret)
{
    public static async Task<IResult> Handle(ShowInvitation route, IPlatformApi api, CancellationToken cancellation)
    {
        var invitation = await api.OpenInvitation(new() { Secret = route.Secret }, cancellation);
        return new InvitationPage(invitation, route, await api.GetSession(cancellation));
    }
}

[Route("POST /invitations/{Secret}/accept")]
public sealed partial record AcceptInvitation(string Secret)
{
    public static async Task<IResult> Handle(AcceptInvitation route, IPlatformApi api, CancellationToken cancellation) =>
        Results.Redirect(new ShowJoin((await api.AcceptInvitation(new() { Secret = route.Secret }, cancellation)).Id).Url);
}

/// <summary>Shows a join's progress to the person who is joining, and sends them to the organisation once it is done.</summary>
[Route("GET /joins/{Join}")]
public sealed partial record ShowJoin(string Join)
{
    public static async Task<IResult> Handle(ShowJoin route, HttpContext http, IPlatformApi api, CancellationToken cancellation)
    {
        var view = await api.GetJoin(route.Join, cancellation);
        return ProgressPage.For(http, view.Progress, view.Reason, view.Organisation, ($"Joining {view.OrganisationName}",
            $"Joining {view.OrganisationName} has paused", "This page opens the organisation when it's ready."), new RetryJoin(view.Id));
    }
}

[Route("POST /joins/{Join}/retry")]
public sealed partial record RetryJoin(string Join)
{
    public static async Task<IResult> Handle(RetryJoin route, IPlatformApi api, CancellationToken cancellation)
    {
        await api.RetryJoin(route.Join, cancellation);
        return Results.Redirect(new ShowJoin(route.Join).Url);
    }
}

/// <summary>Offers an invitation to whoever opens its link. They accept it under the identity that they sign in with.</summary>
public sealed record InvitationPage(InvitationView Invitation, ShowInvitation Address, SessionView Session) : Page, IAccountPage
{
    public override string Title => $"Join {Invitation.OrganisationName} · deydotci";
    public string? SignedInAs => Session.Account?.DisplayName;

    protected override Widget Scaffold() => Shell.Content([
        Shell.Section($"Join {Invitation.OrganisationName}", [
            Text($"You are invited as {Invitation.DisplayName}."),
            Session.Account is null
                ? SignInLinks.For(Invitation.Providers, Address.Url)
                : Forms.Post(new AcceptInvitation(Address.Secret), "Accept the invitation", [Forms.Submit("Accept the invitation")], enhance: false),
            Session.Account is null ? Shell.Go(new ChooseSignIn(Address.Url), Invitation.Providers.Count == 0 ? "Sign in" : "Use an account that you already have") : null,
        ], Session.Account is null ? "Sign in first. If you already have an account here, use the same sign-in as before." : null),
    ]);
}
