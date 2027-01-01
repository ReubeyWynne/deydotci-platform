using System.Text;
using Deydotci.Web.Client;
using Deydotci.Web.Live;
using Deydotci.Web.Ui;
using Microsoft.AspNetCore.Authorization;

namespace Deydotci.Web.Workforce;

[Route("GET /orgs/{Org}/workers")]
public sealed partial record ListWorkers(string Org, int? Page = null, string? Q = null)
{
    public static async Task<IResult> Handle(ListWorkers route, IPlatformApi api, CancellationToken cancellation)
    {
        var page = new WorkersPage(route, await api.ListWorkers(route.Org, route.Page, route.Q, cancellation));
        return page.Searched().WithDocument(page);
    }
}

/// <summary>Keeps the table of an open workforce page current.</summary>
[Route("GET /orgs/{Org}/workers/live")]
public sealed partial record WatchWorkers(string Org, int? Page = null, string? Q = null)
{
    [Authorize, SessionStream, LiveStream]
    internal static IResult Handle(WatchWorkers route, HttpContext http, Signals signals, IPlatformApi api, LiveStream live)
    {
        var address = new ListWorkers(route.Org, route.Page, route.Q);
        return live.Follow(http, signals, new(route.Org, address, [Areas.Workforce, Areas.Access, Areas.Organisation]),
            read: cancellation => api.ListWorkers(route.Org, route.Page, route.Q, cancellation),
            show: (before, view) => new WorkersPage(address, view).Changed(before));
    }
}

[Route("POST /orgs/{Org}/workers")]
public sealed partial record RegisterWorker(string Org)
{
    public static async Task<IResult> Handle(RegisterWorker route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        var name = form.Text("name");
        await api.RegisterWorker(route.Org, new()
        {
            Worker = form.Id("worker"), Name = name, Employer = form.Id("employer"), Unit = form.Id("unit"), FirstDay = form.RequiredDate("first-day"),
        }, cancellation);
        // The page's stream reads again and adds the worker to the table. Only the stream knows which search the table shows.
        var page = new WorkersPage(new(route.Org), await api.ListWorkers(route.Org, null, null, cancellation));
        return (Patch.Widgets(page.Form()) + Forms.Accepted($"Registered {name}.", WorkersPage.RegisterDrawer))
            .WithDocumentAt(new ListWorkers(route.Org));
    }
}

[Route("GET /orgs/{Org}/workers.csv")]
public sealed partial record ExportWorkers(string Org)
{
    public static async Task<IResult> Handle(ExportWorkers route, IPlatformApi api, CancellationToken cancellation) =>
        Results.Text(await api.ExportWorkers(route.Org, cancellation), "text/csv", Encoding.UTF8);
}
