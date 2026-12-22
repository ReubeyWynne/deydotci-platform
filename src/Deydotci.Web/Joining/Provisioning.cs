using Deydotci.Web.Client;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Joining;

[Route("POST /organisations")]
public sealed partial record ProvisionOrganisation
{
    public static async Task<IResult> Handle(ProvisionOrganisation route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        var storage = form.Text("storage") switch
        {
            "shared" => StorageKind.Shared,
            "dedicated" => StorageKind.Dedicated,
            _ => throw new RefusedException("Choose shared or dedicated storage."),
        };
        var accepted = await api.StartProvisioning(new() { Request = form.Text("request"), Name = form.Text("name"), Storage = storage }, cancellation);
        return Results.Redirect(new ShowProvisioning(accepted.Id).Url);
    }
}

/// <summary>Shows a request's progress to the caller who made it, and sends them to the root once it is active.</summary>
[Route("GET /provisioning/{Request}")]
public sealed partial record ShowProvisioning(string Request)
{
    public static async Task<IResult> Handle(ShowProvisioning route, HttpContext http, IPlatformApi api, CancellationToken cancellation)
    {
        var view = await api.GetProvisioning(route.Request, cancellation);
        if (view.Progress == Client.Progress.AwaitingApproval)
        {
            // Approval can take days, so the page checks less often than it does while the work runs.
            http.Response.Headers["Refresh"] = "60";
            return new MessagePage($"{view.Name} is waiting for approval",
                "Our staff approve each dedicated database before it's created. Keep this page's address to see their answer. Once they approve, the organisation also appears on your home page.");
        }
        if (view.Progress == Client.Progress.Refused)
            return new MessagePage($"{view.Name} can't be set up", view.Reason ?? "This can't be finished.", StatusCodes.Status409Conflict);
        return ProgressPage.For(http, view.Progress, view.Reason, view.Organisation,
            ($"Setting up {view.Name}", $"Setting up {view.Name} has paused", view.Storage == StorageKind.Dedicated
                ? "Creating its own database and the founding administrator's access. This page opens it when it's ready."
                : "Creating the founding administrator's access. This page opens it when it's ready."),
            new RetryProvisioning(view.Id));
    }
}

[Route("POST /provisioning/{Request}/retry")]
public sealed partial record RetryProvisioning(string Request)
{
    public static async Task<IResult> Handle(RetryProvisioning route, IPlatformApi api, CancellationToken cancellation)
    {
        await api.RetryProvisioning(route.Request, cancellation);
        return Results.Redirect(new ShowProvisioning(route.Request).Url);
    }
}
