using Deydotci.Web.Client;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Workforce;

[Route("GET /orgs/{Org}/workers/{Worker}")]
public sealed partial record ShowWorker(string Org, string Worker)
{
    public static async Task<IResult> Handle(ShowWorker route, IPlatformApi api, CancellationToken cancellation) =>
        new WorkerDetailPage(await api.GetWorker(route.Org, route.Worker, cancellation));
}

[Route("POST /orgs/{Org}/workers/{Worker}/employments")]
public sealed partial record StartWorkerEmployment(string Org, string Worker)
{
    public static async Task<IResult> Handle(StartWorkerEmployment route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        await api.StartEmployment(route.Org, route.Worker, new()
        {
            Employment = form.Id("employment"), Employer = form.Id("employer"), Unit = form.Id("unit"), FirstDay = form.RequiredDate("first-day"),
        }, cancellation);
        var page = new WorkerDetailPage(await api.GetWorker(route.Org, route.Worker, cancellation));
        return (page.EmploymentsChanged() + Forms.Accepted("Started employment.", StartEmploymentDrawer.Id))
            .WithDocumentAt(new ShowWorker(route.Org, route.Worker));
    }
}

[Route("POST /orgs/{Org}/workers/{Worker}/employments/{Employment}/assignments")]
public sealed partial record MoveWorkerToUnit(string Org, string Worker, string Employment)
{
    public static async Task<IResult> Handle(MoveWorkerToUnit route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        await api.MoveWorker(route.Org, route.Worker, route.Employment, new()
        {
            Assignment = form.Id("assignment"), Unit = form.Id("unit"), FirstDay = form.RequiredDate("first-day"),
        }, cancellation);
        var page = new WorkerDetailPage(await api.GetWorker(route.Org, route.Worker, cancellation));
        return (page.EmploymentsChanged() + Forms.Accepted("Saved unit move.", EmploymentDialogs.Move(route.Employment)))
            .WithDocumentAt(new ShowWorker(route.Org, route.Worker));
    }
}

[Route("POST /orgs/{Org}/workers/{Worker}/employments/{Employment}/end")]
public sealed partial record EndWorkerEmployment(string Org, string Worker, string Employment)
{
    public static async Task<IResult> Handle(EndWorkerEmployment route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        await api.EndEmployment(route.Org, route.Worker, route.Employment, new() { LastDay = form.RequiredDate("last-day") }, cancellation);
        var page = new WorkerDetailPage(await api.GetWorker(route.Org, route.Worker, cancellation));
        return (page.EmploymentsChanged() + Forms.Accepted("Updated employment end date.", EmploymentDialogs.End(route.Employment)))
            .WithDocumentAt(new ShowWorker(route.Org, route.Worker));
    }
}

[Route("POST /orgs/{Org}/workers/{Worker}/employments/{Employment}/contracts")]
public sealed partial record AgreeWorkerContract(string Org, string Worker, string Employment)
{
    public static async Task<IResult> Handle(AgreeWorkerContract route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        await api.AgreeContract(route.Org, route.Worker, route.Employment, new()
        {
            Contract = form.Id("contract"), Type = form.Choice<ContractType>("type"), WeeklyHours = form.Decimal("hours"),
            FirstDay = form.RequiredDate("first-day"), LastDay = form.Date("last-day"),
        }, cancellation);
        var page = new WorkerDetailPage(await api.GetWorker(route.Org, route.Worker, cancellation));
        return (page.EmploymentsChanged() + Forms.Accepted("Added contract.", EmploymentDialogs.Contracts(route.Employment)))
            .WithDocumentAt(new ShowWorker(route.Org, route.Worker));
    }
}

[Route("POST /orgs/{Org}/workers/{Worker}/employers/{Employer}/number")]
public sealed partial record SetWorkerNumber(string Org, string Worker, string Employer)
{
    public static async Task<IResult> Handle(SetWorkerNumber route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        var number = form.Text("number");
        await api.SetEmployeeNumber(route.Org, route.Worker, route.Employer, new() { Number = number }, cancellation);
        var page = new WorkerDetailPage(await api.GetWorker(route.Org, route.Worker, cancellation));
        return (page.EmploymentsChanged() + EmployeeNumber.Close(page.View.Employments.Where(employment => employment.EmployerId == route.Employer))
                + Forms.Accepted($"Saved employee number {number}."))
            .WithDocumentAt(new ShowWorker(route.Org, route.Worker));
    }
}

[Route("POST /orgs/{Org}/workers/{Worker}/details")]
public sealed partial record RecordWorkerDetail(string Org, string Worker)
{
    public static async Task<IResult> Handle(RecordWorkerDetail route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        var kind = form.Choice<DetailKind>("category");
        await api.RecordDetail(route.Org, route.Worker, kind.ToString(), new() { Value = form.Text("value") }, cancellation);
        var page = new WorkerDetailPage(await api.GetWorker(route.Org, route.Worker, cancellation));
        return (page.DetailsChanged() + Forms.Accepted($"Saved {Labels.Of(kind).ToLowerInvariant()}.", DetailDialogs.Record))
            .WithDocumentAt(new ShowWorker(route.Org, route.Worker));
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
        return (Patch.Widgets(new DisclosedValue(attempt, detail)) + Patch.Run(Command.Close(DetailDialogs.Reveal)))
            .WithDocument(new DisclosedDetailPage(new(route.Org, route.Worker), attempt, detail));
    }
}

[Route("GET /orgs/{Org}/disclosures")]
public sealed partial record ListDisclosures(string Org, int? Page = null, string? Q = null, string? Kind = null, string? Result = null)
{
    public static async Task<IResult> Handle(ListDisclosures route, IPlatformApi api, CancellationToken cancellation)
    {
        var page = new DisclosureAuditPage(route, await api.ListDisclosures(route.Org, route.Page, route.Q, route.Kind, route.Result, cancellation));
        return page.Searched().WithDocument(page);
    }
}
