using System.Text;
using Deydotci.Web.Client;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Workforce;

[Route("GET /orgs/{Org}/workers")]
public sealed partial record ListWorkers(string Org, int? Page = null)
{
    public static async Task<IResult> Handle(ListWorkers route, PlatformApi api, CancellationToken cancellation) =>
        new WorkersPage(await api.Workers(route.Org, route.Page, cancellation));
}

[Route("POST /orgs/{Org}/workers")]
public sealed partial record RegisterWorker(string Org)
{
    public static async Task<IResult> Handle(RegisterWorker route, FormInput form, PlatformApi api, CancellationToken cancellation)
    {
        await api.RegisterWorker(route.Org, new(form.Id("worker"), form.Id("unit"), form.Text("name")), cancellation);
        return Results.Redirect(new ListWorkers(route.Org).Url);
    }
}

[Route("GET /orgs/{Org}/workers.csv")]
public sealed partial record ExportWorkers(string Org)
{
    public static async Task<IResult> Handle(ExportWorkers route, PlatformApi api, CancellationToken cancellation) =>
        Results.Text(await api.ExportWorkers(route.Org, cancellation), "text/csv", Encoding.UTF8);
}

[Route("GET /orgs/{Org}/workers/{Worker}")]
public sealed partial record ShowWorker(string Org, string Worker)
{
    public static async Task<IResult> Handle(ShowWorker route, PlatformApi api, CancellationToken cancellation) =>
        new WorkerDetailPage(await api.Worker(route.Org, route.Worker, cancellation));
}

[Route("POST /orgs/{Org}/workers/{Worker}/details")]
public sealed partial record RecordWorkerDetail(string Org, string Worker)
{
    public static async Task<IResult> Handle(RecordWorkerDetail route, FormInput form, PlatformApi api, CancellationToken cancellation)
    {
        await api.RecordDetail(route.Org, route.Worker, form.Choice<DetailKind>("category"), new(form.Text("value")), cancellation);
        return Results.Redirect(new ShowWorker(route.Org, route.Worker).Url);
    }
}

/// <summary>Answers with the value itself instead of a redirect, because nothing may keep it for a second request.</summary>
[Route("POST /orgs/{Org}/workers/{Worker}/disclosures")]
public sealed partial record RevealWorkerDetail(string Org, string Worker)
{
    public static Task<IResult> Handle(RevealWorkerDetail route, FormInput form, HttpContext http, PlatformApi api, CancellationToken cancellation) =>
        Reveal(route, form, http, api, cancellation).OrStepUp(new ShowWorker(route.Org, route.Worker).Url);

    private static async Task<IResult> Reveal(RevealWorkerDetail route, FormInput form, HttpContext http, PlatformApi api, CancellationToken cancellation)
    {
        http.Response.Headers.CacheControl = "no-store";
        var attempt = new DiscloseDetail(form.Choice<DetailKind>("category"), form.Choice<DisclosureReason>("purpose"));
        return new DisclosedDetailPage(new(route.Org, route.Worker), attempt, await api.Disclose(route.Org, route.Worker, attempt, cancellation));
    }
}

[Route("GET /orgs/{Org}/disclosures")]
public sealed partial record ListDisclosures(string Org, int? Page = null)
{
    public static async Task<IResult> Handle(ListDisclosures route, PlatformApi api, CancellationToken cancellation) =>
        new DisclosureAuditPage(await api.Disclosures(route.Org, route.Page, cancellation));
}
