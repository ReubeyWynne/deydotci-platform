using Deydotci.Platform.Access;
using Deydotci.Platform.Api.Contracts;
using Deydotci.Platform.Attendance;
using Deydotci.Platform.Shared;
using Wolverine;
using Wolverine.Http;

namespace Deydotci.Platform.Api;

public static class AttendanceEndpoints
{
    /// <summary>The week that holds the day, or else the current one.</summary>
    [WolverineGet("/api/orgs/{org}/time", OperationId = "ListTime"), RequirePermission(Permissions.AttendanceRead)]
    public static async Task<TimeView> List(DateOnly? day, int? page, SignedInMember member, IMessageBus bus, TimeProvider clock, CancellationToken cancellation)
    {
        var now = clock.GetUtcNow();
        var week = await bus.InvokeForTenantAsync<TimePage>(member.Tenant, new ListTime(member.Organisation, member.Id, day ?? now.ToDay(), page ?? 1), cancellation);
        return new(member.ToContext(now), week.Monday, [.. week.Rows.Select(ToView)], new(week.Page, week.PageCount, week.Total), week.WaitingMinutes, week.ApprovedMinutes);
    }

    [WolverineGet("/api/orgs/{org}/workers/{worker}/time/{entry}", OperationId = "GetTime"), RequirePermission(Permissions.AttendanceRead)]
    public static async Task<TimeDetailView> Get(string worker, string entry, SignedInMember member, IMessageBus bus, TimeProvider clock, CancellationToken cancellation)
    {
        var detail = await bus.InvokeForTenantAsync<TimeDetail?>(member.Tenant, new GetTime(member.Organisation, member.Id, new(ParseId.Address(worker)), new(ParseId.Address(entry))), cancellation)
            ?? throw Refusals.NotFound();
        return new(member.ToContext(clock.GetUtcNow()), ToView(detail.Row), detail.EmployerName, [.. detail.Changes.Select(ToView)]);
    }

    [WolverinePost("/api/orgs/{org}/workers/{worker}/employments/{employment}/time", OperationId = "RecordTime"), RequirePermission(Permissions.AttendanceWrite)]
    public static Task Record(string worker, string employment, Contracts.RecordTime body, SignedInMember member, IMessageBus bus, CancellationToken cancellation) =>
        bus.InvokeForTenantAsync(member.Tenant, new Attendance.RecordTime(member.Organisation, member.Id, new(ParseId.Address(worker)), new(ParseId.Address(employment)),
            ParseId.Of<TimeEntryId>(body.Entry), Read(body.Times)), cancellation);

    [WolverinePut("/api/orgs/{org}/workers/{worker}/time/{entry}", OperationId = "CorrectTime"), RequirePermission(Permissions.AttendanceWrite)]
    public static Task Correct(string worker, string entry, Contracts.CorrectTime body, SignedInMember member, IMessageBus bus, CancellationToken cancellation) =>
        bus.InvokeForTenantAsync(member.Tenant, new Attendance.CorrectTime(member.Organisation, member.Id, new(ParseId.Address(worker)), new(ParseId.Address(entry)),
            body.Revision, Read(body.Times), body.Reason.Same<CorrectionReason>()), cancellation);

    [WolverinePut("/api/orgs/{org}/workers/{worker}/time/{entry}/approval", OperationId = "ApproveTime"), RequirePermission(Permissions.AttendanceApprove)]
    public static Task Approve(string worker, string entry, Contracts.ApproveTime body, SignedInMember member, IMessageBus bus, CancellationToken cancellation) =>
        bus.InvokeForTenantAsync(member.Tenant, new Attendance.ApproveTime(member.Organisation, member.Id, new(ParseId.Address(worker)), new(ParseId.Address(entry)), body.Revision), cancellation);

    [WolverinePut("/api/orgs/{org}/workers/{worker}/time/{entry}/void", OperationId = "VoidTime"), RequirePermission(Permissions.AttendanceWrite)]
    public static Task Void(string worker, string entry, Contracts.VoidTime body, SignedInMember member, IMessageBus bus, CancellationToken cancellation) =>
        bus.InvokeForTenantAsync(member.Tenant, new Attendance.VoidTime(member.Organisation, member.Id, new(ParseId.Address(worker)), new(ParseId.Address(entry)),
            body.Revision, body.Reason.Same<VoidReason>()), cancellation);

    private static ClockTimes Read(TimesWorked times) => new(times.Day, times.Start, times.End, times.TimeZone, times.BreakMinutes, times.Repeated.Same<RepeatedHour>());

    private static WorkedView ToView(WorkedTime worked) => new(worked.Day, worked.StartsAt, worked.EndsAt, worked.TimeZone, worked.BreakMinutes, worked.Minutes);

    private static TimeEntryView ToView(TimeRow row) => new(row.Entry.Id.ToString(), row.Entry.Revision, row.Entry.Worker.ToString(), row.WorkerName,
        row.Entry.EmploymentId.ToString("N"), row.Entry.AssignmentId.ToString("N"), row.UnitName, ToView(row.Entry.Worked), row.Entry.Status.Same<TimeState>(), row.CanChange, row.CanApprove);

    private static TimeChangeView ToView(TimeChange change) => change.Fact switch
    {
        TimeRecorded e => new(TimeChangeKind.Recorded, change.At, change.Member, ToView(e.Worked), TimeChangeReason.None),
        TimeCorrected e => new(TimeChangeKind.Corrected, change.At, change.Member, ToView(e.Worked), e.Reason.Same<TimeChangeReason>()),
        TimeApproved => new(TimeChangeKind.Approved, change.At, change.Member, null, TimeChangeReason.None),
        TimeVoided e => new(TimeChangeKind.Voided, change.At, change.Member, null, e.Reason.Same<TimeChangeReason>()),
        _ => throw new InvalidOperationException($"{change.Fact.GetType().Name} has no view."),
    };
}
