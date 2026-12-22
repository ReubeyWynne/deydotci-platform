using System.Text;
using Deydotci.Web.Client;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Workforce;

[Route("GET /orgs/{Org}/workers")]
public sealed partial record ListWorkers(string Org, int? Page = null)
{
    public static async Task<IResult> Handle(ListWorkers route, IPlatformApi api, CancellationToken cancellation) =>
        new WorkersPage(await api.ListWorkers(route.Org, route.Page, cancellation));
}

[Route("POST /orgs/{Org}/workers")]
public sealed partial record RegisterWorker(string Org)
{
    public static async Task<IResult> Handle(RegisterWorker route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        await api.RegisterWorker(route.Org, new() { Worker = form.Id("worker"), Unit = form.Id("unit"), Name = form.Text("name") }, cancellation);
        return Results.Redirect(new ListWorkers(route.Org).Url);
    }
}

[Route("GET /orgs/{Org}/workers.csv")]
public sealed partial record ExportWorkers(string Org)
{
    public static async Task<IResult> Handle(ExportWorkers route, IPlatformApi api, CancellationToken cancellation) =>
        Results.Text(await api.ExportWorkers(route.Org, cancellation), "text/csv", Encoding.UTF8);
}

[Route("GET /orgs/{Org}/workers/{Worker}")]
public sealed partial record ShowWorker(string Org, string Worker)
{
    public static async Task<IResult> Handle(ShowWorker route, IPlatformApi api, CancellationToken cancellation) =>
        new WorkerDetailPage(await api.GetWorker(route.Org, route.Worker, cancellation));
}

[Route("POST /orgs/{Org}/workers/{Worker}/details")]
public sealed partial record RecordWorkerDetail(string Org, string Worker)
{
    public static async Task<IResult> Handle(RecordWorkerDetail route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        await api.RecordDetail(route.Org, route.Worker, form.Choice<DetailKind>("category").ToString(), new() { Value = form.Text("value") }, cancellation);
        return Results.Redirect(new ShowWorker(route.Org, route.Worker).Url);
    }
}

/// <summary>Answers with the value itself instead of a redirect, because nothing may keep it for a second request.</summary>
[Route("POST /orgs/{Org}/workers/{Worker}/disclosures")]
public sealed partial record RevealWorkerDetail(string Org, string Worker)
{
    public static Task<IResult> Handle(RevealWorkerDetail route, FormInput form, HttpContext http, IPlatformApi api, CancellationToken cancellation) =>
        Reveal(route, form, http, api, cancellation).OrStepUp(new ShowWorker(route.Org, route.Worker).Url);

    private static async Task<IResult> Reveal(RevealWorkerDetail route, FormInput form, HttpContext http, IPlatformApi api, CancellationToken cancellation)
    {
        http.Response.Headers.CacheControl = "no-store";
        var attempt = new DiscloseDetail { Kind = form.Choice<DetailKind>("category"), Purpose = form.Choice<DisclosureReason>("purpose") };
        return new DisclosedDetailPage(new(route.Org, route.Worker), attempt, await api.DiscloseDetail(route.Org, route.Worker, attempt, cancellation));
    }
}

[Route("GET /orgs/{Org}/disclosures")]
public sealed partial record ListDisclosures(string Org, int? Page = null)
{
    public static async Task<IResult> Handle(ListDisclosures route, IPlatformApi api, CancellationToken cancellation) =>
        new DisclosureAuditPage(await api.ListDisclosures(route.Org, route.Page, cancellation));
}
