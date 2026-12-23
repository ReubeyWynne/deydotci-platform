using System.Text;
using Deydotci.Web.Client;
using Deydotci.Web.Live;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Workforce;

[Route("GET /orgs/{Org}/workers")]
public sealed partial record ListWorkers(string Org, int? Page = null, string? Q = null, string? Choices = null)
{
    public static async Task<IResult> Handle(ListWorkers route, HttpContext http, IPlatformApi api, CancellationToken cancellation)
    {
        var page = new WorkersPage(await api.ListWorkers(route.Org, route.Page, route.Q, cancellation), route.Q, route.Page);
        return http.IsDatastar() ? page.Searched(route.Choices) : page;
    }
}

/// <summary>Keeps the table of an open workforce page current. The page states what it shows, and which release drew it.</summary>
[Route("GET /orgs/{Org}/workers/live")]
public sealed partial record WatchWorkers(string Org, string Release = "", string Version = "", string Choices = "", int? Page = null, string? Q = null)
{
    [LiveStream]
    internal static IResult Handle(WatchWorkers route, HttpContext http, IPlatformApi api, LiveStream live) =>
        live.Follow(http, new(route.Org, [Areas.Workforce, Areas.Access, Areas.Organisation], route.Release, route.Version, new ListWorkers(route.Org, route.Page, route.Q)),
            async cancellation => new WorkersPage(await api.ListWorkers(route.Org, route.Page, route.Q, cancellation), route.Q, route.Page).Live(route.Choices));
}

[Route("POST /orgs/{Org}/workers")]
public sealed partial record RegisterWorker(string Org)
{
    public static async Task<IResult> Handle(RegisterWorker route, FormInput form, HttpContext http, IPlatformApi api, CancellationToken cancellation)
    {
        var name = form.Text("name");
        await api.RegisterWorker(route.Org, new()
        {
            Worker = form.Id("worker"), Name = name, Employer = form.Id("employer"), Unit = form.Id("unit"), FirstDay = form.RequiredDate("first-day"),
        }, cancellation);
        if (!http.IsDatastar()) return Results.Redirect(new ListWorkers(route.Org).Url);
        var page = new WorkersPage(await api.ListWorkers(route.Org, null, null, cancellation));
        return Patch.Combine([
            Shell.CloseOverlay(WorkersPage.RegisterDrawer),
            page.Registered(),
            Shell.ToastPatch($"Registered {name}."),
        ]);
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

[Route("POST /orgs/{Org}/workers/{Worker}/employments")]
public sealed partial record StartWorkerEmployment(string Org, string Worker)
{
    public static async Task<IResult> Handle(StartWorkerEmployment route, FormInput form, HttpContext http, IPlatformApi api, CancellationToken cancellation)
    {
        await api.StartEmployment(route.Org, route.Worker, new()
        {
            Employment = form.Id("employment"), Employer = form.Id("employer"), Unit = form.Id("unit"), FirstDay = form.RequiredDate("first-day"),
        }, cancellation);
        if (!http.IsDatastar()) return Results.Redirect(new ShowWorker(route.Org, route.Worker).Url);
        var page = new WorkerDetailPage(await api.GetWorker(route.Org, route.Worker, cancellation));
        return Patch.Combine([
            Shell.CloseOverlay(WorkerDetailPage.StartEmploymentDrawer),
            Patch.Widgets(page.EmploymentsRegion(), page.EmploymentOverlays(), page.StartEmploymentForm()),
            Shell.ToastPatch("Started employment."),
        ]);
    }
}

[Route("POST /orgs/{Org}/workers/{Worker}/employments/{Employment}/assignments")]
public sealed partial record MoveWorkerToUnit(string Org, string Worker, string Employment)
{
    public static async Task<IResult> Handle(MoveWorkerToUnit route, FormInput form, HttpContext http, IPlatformApi api, CancellationToken cancellation)
    {
        await api.MoveWorker(route.Org, route.Worker, route.Employment, new()
        {
            Assignment = form.Id("assignment"), Unit = form.Id("unit"), FirstDay = form.RequiredDate("first-day"),
        }, cancellation);
        if (!http.IsDatastar()) return Results.Redirect(new ShowWorker(route.Org, route.Worker).Url);
        var page = new WorkerDetailPage(await api.GetWorker(route.Org, route.Worker, cancellation));
        return Patch.Combine([
            Shell.CloseOverlay("move-" + route.Employment),
            Patch.Widgets(page.EmploymentsRegion(), page.MoveForm(route.Employment)),
            Shell.ToastPatch("Scheduled unit move."),
        ]);
    }
}

[Route("POST /orgs/{Org}/workers/{Worker}/employments/{Employment}/end")]
public sealed partial record EndWorkerEmployment(string Org, string Worker, string Employment)
{
    public static async Task<IResult> Handle(EndWorkerEmployment route, FormInput form, HttpContext http, IPlatformApi api, CancellationToken cancellation)
    {
        await api.EndEmployment(route.Org, route.Worker, route.Employment, new() { LastDay = form.RequiredDate("last-day") }, cancellation);
        if (!http.IsDatastar()) return Results.Redirect(new ShowWorker(route.Org, route.Worker).Url);
        var page = new WorkerDetailPage(await api.GetWorker(route.Org, route.Worker, cancellation));
        return Patch.Combine([
            Shell.CloseOverlay("end-emp-" + route.Employment),
            Patch.Widgets(page.EmploymentsRegion(), page.EndForm(route.Employment)),
            Shell.ToastPatch("Updated employment end date."),
        ]);
    }
}

[Route("POST /orgs/{Org}/workers/{Worker}/employments/{Employment}/contracts")]
public sealed partial record AgreeWorkerContract(string Org, string Worker, string Employment)
{
    public static async Task<IResult> Handle(AgreeWorkerContract route, FormInput form, HttpContext http, IPlatformApi api, CancellationToken cancellation)
    {
        await api.AgreeContract(route.Org, route.Worker, route.Employment, new()
        {
            Contract = form.Id("contract"), Type = form.Choice<ContractType>("type"), WeeklyHours = form.Decimal("hours"),
            FirstDay = form.RequiredDate("first-day"), LastDay = form.Date("last-day"),
        }, cancellation);
        if (!http.IsDatastar()) return Results.Redirect(new ShowWorker(route.Org, route.Worker).Url);
        var page = new WorkerDetailPage(await api.GetWorker(route.Org, route.Worker, cancellation));
        return Patch.Combine([
            Shell.CloseOverlay("contract-" + route.Employment),
            Patch.Widgets(page.EmploymentsRegion(), page.ContractForm(route.Employment)),
            Shell.ToastPatch("Added contract."),
        ]);
    }
}

[Route("POST /orgs/{Org}/workers/{Worker}/employers/{Employer}/number")]
public sealed partial record SetWorkerNumber(string Org, string Worker, string Employer)
{
    public static async Task<IResult> Handle(SetWorkerNumber route, FormInput form, HttpContext http, IPlatformApi api, CancellationToken cancellation)
    {
        var number = form.Text("number");
        await api.SetEmployeeNumber(route.Org, route.Worker, route.Employer, new() { Number = number }, cancellation);
        if (!http.IsDatastar()) return Results.Redirect(new ShowWorker(route.Org, route.Worker).Url);
        var page = new WorkerDetailPage(await api.GetWorker(route.Org, route.Worker, cancellation));
        return Patch.Combine([
            Patch.Widgets(page.EmploymentsRegion()),
            Shell.ToastPatch($"Saved employee number {number}."),
        ]);
    }
}

[Route("POST /orgs/{Org}/workers/{Worker}/details")]
public sealed partial record RecordWorkerDetail(string Org, string Worker)
{
    public static async Task<IResult> Handle(RecordWorkerDetail route, FormInput form, HttpContext http, IPlatformApi api, CancellationToken cancellation)
    {
        var kind = form.Choice<DetailKind>("category");
        await api.RecordDetail(route.Org, route.Worker, kind.ToString(), new() { Value = form.Text("value") }, cancellation);
        if (!http.IsDatastar()) return Results.Redirect(new ShowWorker(route.Org, route.Worker).Url);
        var page = new WorkerDetailPage(await api.GetWorker(route.Org, route.Worker, cancellation));
        return Patch.Combine([
            Shell.CloseOverlay(WorkerDetailPage.RecordDetailDrawer),
            Patch.Widgets(page.VaultSection(), page.RecordDetailForm()),
            Shell.ToastPatch($"Saved {Labels.Of(kind).ToLowerInvariant()}."),
        ]);
    }
}

/// <summary>Reveals one detail with Cache-Control: no-store. Datastar patches it inside the vault with Copy + Hide.</summary>
[Route("POST /orgs/{Org}/workers/{Worker}/disclosures")]
public sealed partial record RevealWorkerDetail(string Org, string Worker)
{
    public static Task<IResult> Handle(RevealWorkerDetail route, FormInput form, HttpContext http, IPlatformApi api, CancellationToken cancellation) =>
        Reveal(route, form, http, api, cancellation).OrStepUp(new ShowWorker(route.Org, route.Worker).Url);

    private static async Task<IResult> Reveal(RevealWorkerDetail route, FormInput form, HttpContext http, IPlatformApi api, CancellationToken cancellation)
    {
        http.Response.Headers.CacheControl = "no-store";
        var attempt = new DiscloseDetail { Kind = form.Choice<DetailKind>("category"), Purpose = form.Choice<DisclosureReason>("purpose") };
        var detail = await api.DiscloseDetail(route.Org, route.Worker, attempt, cancellation);
        if (!http.IsDatastar()) return new DisclosedDetailPage(new(route.Org, route.Worker), attempt, detail);
        return Patch.Combine([
            Shell.CloseOverlay(WorkerDetailPage.RevealDialog),
            Patch.Widgets(WorkerDetailPage.DisclosedSlot(attempt, detail)),
        ]);
    }
}

[Route("GET /orgs/{Org}/disclosures")]
public sealed partial record ListDisclosures(string Org, int? Page = null)
{
    public static async Task<IResult> Handle(ListDisclosures route, IPlatformApi api, CancellationToken cancellation) =>
        new DisclosureAuditPage(await api.ListDisclosures(route.Org, route.Page, cancellation));
}
