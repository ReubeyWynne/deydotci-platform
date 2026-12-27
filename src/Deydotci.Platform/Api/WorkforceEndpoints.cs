using Deydotci.Platform.Access;
using Deydotci.Platform.Api.Contracts;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Workforce;
using Microsoft.AspNetCore.Mvc;
using Wolverine;
using Wolverine.Http;

namespace Deydotci.Platform.Api;

public static class WorkforceEndpoints
{
    /// <summary>Every member may ask. The answer holds only the workers within their scope, which may be none.</summary>
    [WolverineGet("/api/orgs/{org}/workers", OperationId = "ListWorkers"), RequireMember]
    public static async Task<WorkersView> List(int? page, string? q, SignedInMember member, IMessageBus bus, TimeProvider clock, CancellationToken cancellation)
    {
        var now = clock.GetUtcNow();
        var workers = await bus.InvokeForTenantAsync<WorkerPage>(member.Tenant, new ListWorkers(member.Organisation, member.Id, page ?? 1, Search: q), cancellation);
        return new(member.ToContext(now), [.. workers.Rows.Select(ToView)], new(workers.Page, workers.PageCount, workers.Total),
            member.UnitsWith(PermissionKey.WorkforceWrite, now), member.Chart.ToEmployers());
    }

    [WolverinePost("/api/orgs/{org}/workers", OperationId = "RegisterWorker"), RequirePermission(Permissions.WorkforceWrite)]
    public static Task Register(Contracts.RegisterWorker body, SignedInMember member, IMessageBus bus, CancellationToken cancellation) =>
        bus.InvokeForTenantAsync(member.Tenant, new Workforce.RegisterWorker(member.Organisation, member.Id, ParseId.Of<WorkerId>(body.Worker), body.Name,
            EmploymentId.New(), ParseId.Of<EmployerId>(body.Employer), AssignmentId.New(), ParseId.Of<OrganisationUnitId>(body.Unit), body.FirstDay), cancellation);

    [WolverinePost("/api/orgs/{org}/workers/{worker}/employments", OperationId = "StartEmployment"), RequirePermission(Permissions.WorkforceWrite)]
    public static Task Start(string worker, Contracts.StartEmployment body, SignedInMember member, IMessageBus bus, CancellationToken cancellation) =>
        bus.InvokeForTenantAsync(member.Tenant, new Workforce.StartEmployment(member.Organisation, member.Id, new(ParseId.Address(worker)),
            ParseId.Of<EmploymentId>(body.Employment), ParseId.Of<EmployerId>(body.Employer), AssignmentId.New(), ParseId.Of<OrganisationUnitId>(body.Unit), body.FirstDay), cancellation);

    [WolverinePost("/api/orgs/{org}/workers/{worker}/employments/{employment}/assignments", OperationId = "MoveWorker"), RequirePermission(Permissions.WorkforceWrite)]
    public static Task Move(string worker, string employment, Contracts.MoveWorker body, SignedInMember member, IMessageBus bus, CancellationToken cancellation) =>
        bus.InvokeForTenantAsync(member.Tenant, new Workforce.MoveWorker(member.Organisation, member.Id, new(ParseId.Address(worker)),
            new(ParseId.Address(employment)), ParseId.Of<AssignmentId>(body.Assignment), ParseId.Of<OrganisationUnitId>(body.Unit), body.FirstDay), cancellation);

    [WolverinePut("/api/orgs/{org}/workers/{worker}/employments/{employment}/end", OperationId = "EndEmployment"), RequirePermission(Permissions.WorkforceWrite)]
    public static Task End(string worker, string employment, Contracts.EndEmployment body, SignedInMember member, IMessageBus bus, CancellationToken cancellation) =>
        bus.InvokeForTenantAsync(member.Tenant, new Workforce.EndEmployment(member.Organisation, member.Id, new(ParseId.Address(worker)),
            new(ParseId.Address(employment)), body.LastDay), cancellation);

    [WolverinePost("/api/orgs/{org}/workers/{worker}/employments/{employment}/contracts", OperationId = "AgreeContract"), RequirePermission(Permissions.WorkforceWrite)]
    public static Task Agree(string worker, string employment, Contracts.AgreeContract body, SignedInMember member, IMessageBus bus, CancellationToken cancellation) =>
        bus.InvokeForTenantAsync(member.Tenant, new Workforce.AgreeContract(member.Organisation, member.Id, new(ParseId.Address(worker)),
            new(ParseId.Address(employment)), ParseId.Of<ContractId>(body.Contract), body.Type.Same<ContractKind>(), body.WeeklyHours, body.FirstDay, body.LastDay), cancellation);

    [WolverinePut("/api/orgs/{org}/workers/{worker}/employers/{employer}/number", OperationId = "SetEmployeeNumber"), RequirePermission(Permissions.WorkforceWrite)]
    public static Task SetNumber(string worker, string employer, Contracts.SetEmployeeNumber body, SignedInMember member, IMessageBus bus, CancellationToken cancellation) =>
        bus.InvokeForTenantAsync(member.Tenant, new Workforce.SetEmployeeNumber(member.Organisation, member.Id, new(ParseId.Address(worker)),
            new(ParseId.Address(employer)), body.Number), cancellation);

    [WolverineGet("/api/orgs/{org}/workers.csv", OperationId = "ExportWorkers"), RequirePermission(Permissions.WorkforceRead), ProducesResponseType<string>(StatusCodes.Status200OK, "text/csv")]
    public static async Task<IResult> Export(SignedInMember member, IMessageBus bus, CancellationToken cancellation) =>
        Results.Text(await bus.InvokeForTenantAsync<string>(member.Tenant, new ExportWorkers(member.Organisation, member.Id), cancellation), "text/csv; charset=utf-8");

    [WolverineGet("/api/orgs/{org}/workers/{worker}", OperationId = "GetWorker"), RequirePermission(Permissions.WorkforceRead)]
    public static async Task<WorkerDetailView> Get(string worker, SignedInMember member, IdentityProviders providers,
        IMessageBus bus, TimeProvider clock, CancellationToken cancellation)
    {
        var detail = await bus.InvokeForTenantAsync<WorkerDetail?>(member.Tenant, new GetWorker(member.Organisation, member.Id,
            new(ParseId.Address(worker)), member.Caller.SignIns), cancellation) ?? throw Refusals.NotFound();
        var stepUp = detail.StepUp?.ToStepUp(providers, member.Caller.LinkedProviders);
        var now = clock.GetUtcNow();
        var timekept = AccessPolicy.PermittedUnits(member.Access, member.Chart, PermissionKey.AttendanceWrite, now);
        return new(member.ToContext(now), ToView(detail.Row), detail.Explanation, [.. detail.Employments.Select(employment => ToView(employment, now.ToDay(), timekept))],
            detail.CanWrite ? member.UnitsWith(PermissionKey.WorkforceWrite, now) : [], detail.CanWrite ? member.Chart.ToEmployers() : [],
            [.. detail.Held.Select(kind => kind.Same<DetailKind>())], detail.CanWrite, detail.CanDisclose, stepUp);
    }

    [WolverinePut("/api/orgs/{org}/workers/{worker}/details/{kind}", OperationId = "RecordDetail"), RequirePermission(Permissions.WorkforceWrite)]
    public static Task Record(string worker, string kind, RecordDetail body, SignedInMember member, IMessageBus bus, CancellationToken cancellation) =>
        bus.InvokeForTenantAsync(member.Tenant, new RecordWorkerDetail(member.Organisation, member.Id, ParseId.Of<WorkerId>(worker),
            Enum.GetNames<DetailCategory>().Contains(kind) ? Enum.Parse<DetailCategory>(kind) : throw Refusals.NotFound(), new Sensitive(body.Value)), cancellation);

    /// <summary>
    /// Reveals one detail. This asks only for read access. The handler decides on disclosure, so that the audit also
    /// holds the refusals.
    /// </summary>
    [WolverinePost("/api/orgs/{org}/workers/{worker}/disclosures", OperationId = "DiscloseDetail"), RequirePermission(Permissions.WorkforceRead)]
    public static async Task<DisclosedDetail> Disclose(string worker, DiscloseDetail body, SignedInMember member, HttpContext http,
        IdentityProviders providers, IMessageBus bus, TimeProvider clock, CancellationToken cancellation)
    {
        http.Response.Headers.CacheControl = "no-store";
        var answer = await bus.InvokeForTenantAsync<Disclosure>(member.Tenant, new DiscloseWorkerDetail(member.Organisation, member.Id,
            ParseId.Of<WorkerId>(worker), DisclosureId.New(), body.Kind.Same<DetailCategory>(), body.Purpose.Same<DisclosurePurpose>(),
            member.Caller.SignIns), cancellation);
        return answer.Outcome switch
        {
            DisclosureOutcome.Disclosed => new(member.ToContext(clock.GetUtcNow()), answer.Value!.Reveal()),
            DisclosureOutcome.StepUpRequired => throw Refusals.StepUp(answer.StepUp!, providers, member.Caller.LinkedProviders),
            DisclosureOutcome.AccessDenied => throw new AccessDeniedException(answer.Explanation),
            _ => throw Refusals.NotFound(),
        };
    }

    [WolverineGet("/api/orgs/{org}/disclosures", OperationId = "ListDisclosures"), RequirePermission(Permissions.WorkforceAudit)]
    public static async Task<DisclosuresView> Audit(int? page, string? q, string? kind, string? result, SignedInMember member, IMessageBus bus, TimeProvider clock, CancellationToken cancellation)
    {
        var audit = await bus.InvokeForTenantAsync<DisclosurePage>(member.Tenant, new ListDisclosures(member.Organisation, member.Id, page ?? 1,
            Search: q, Category: Named<DetailCategory>(kind), Outcome: Named<DisclosureOutcome>(result)), cancellation);
        return new(member.ToContext(clock.GetUtcNow()),
            [.. audit.Rows.Select(row => new DisclosureView(row.At, row.Actor, row.Worker, row.Category.Same<DetailKind>(), row.Purpose.Same<DisclosureReason>(),
                row.Outcome.Same<DisclosureResult>()))],
            new(audit.Page, audit.PageCount, audit.Total));
    }

    /// <summary>A filter from the address. No value means every value.</summary>
    private static T? Named<T>(string? name) where T : struct, Enum => string.IsNullOrEmpty(name) ? null
        : Enum.GetNames<T>().Contains(name) ? Enum.Parse<T>(name) : throw new InvalidCommandException("Choose a filter from the lists.");

    private static WorkerView ToView(WorkerRow row) => new(row.Worker.ToString(), row.Name, row.Units, row.Employers, row.Status.Same<WorkStatus>());

    private static EmploymentView ToView(EmploymentEntry entry, DateOnly today, IReadOnlySet<OrganisationUnitId> timekept) => new(entry.Employment.ToString(), entry.Employer.ToString(), entry.EmployerName, entry.EmployeeNumber,
        entry.Days.FirstDay, entry.Days.LastDay,
        entry.Status.Same<WorkStatus>(), [.. entry.Assignments.Select(dated => new AssignmentView(dated.UnitName, dated.Days.FirstDay, dated.Days.LastDay))],
        [.. entry.Contracts.Select(dated => new ContractView(dated.Contract.Kind.Same<ContractType>(), dated.Contract.WeeklyHours, dated.Days.FirstDay, dated.Days.LastDay,
            dated.Days.StatusOn(today).Same<WorkStatus>()))], entry.CanChange, entry.Assignments.Any(assignment => timekept.Contains(assignment.Unit)));
}
