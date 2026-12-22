using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Deydotci.Platform.Access;
using Deydotci.Platform.Onboarding;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Workforce;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;
using Xunit;

namespace Deydotci.Platform.Attendance;

/// <summary>The attendance board through the pages, the API and PostgreSQL.</summary>
[Verifies(typeof(Api.AttendanceEndpoints)), Verifies(typeof(TimeQueries))]
[Verifies(typeof(RecordTimeHandler)), Verifies(typeof(CorrectTimeHandler)), Verifies(typeof(ApproveTimeHandler)), Verifies(typeof(VoidTimeHandler))]
[Verifies(typeof(ListTimeHandler)), Verifies(typeof(GetTimeHandler))]
public class AttendanceTests(PlatformFixture app) : IClassFixture<PlatformFixture>
{
    // A Wednesday, in a week that is long over.
    private static readonly DateOnly First = new(2026, 1, 5), Day = new(2026, 1, 14);
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TimeIsRecordedApprovedCorrectedAndVoidedOnThePages()
    {
        using var founder = app.NewBrowser();
        await founder.SignUp("Wyn");
        var org = await founder.Provision(new Dictionary<string, string> { ["name"] = "Acme" });
        async Task<HttpStatusCode> Submit(string path, string form, Dictionary<string, string>? values = null)
        {
            using var response = await founder.Submit(await founder.Page(path), form, values);
            return response.StatusCode;
        }
        Assert.Equal(HttpStatusCode.Found, await Submit(org, "Add an employer"));
        Assert.Equal(HttpStatusCode.Found, await Submit(org + "/workers", "Register a worker", new() { ["name"] = "Nell", ["first-day"] = "2026-01-05" }));
        var nell = (await founder.Page(org + "/workers")).QuerySelector("tbody a")!.GetAttribute("href")!;

        const string record = "Record time in the employment with Acme from 5 Jan 2026";
        Dictionary<string, string> Times(string start, string end, string rest = "30") => new() { ["day"] = "2026-01-14", ["start"] = start, ["end"] = end, ["break"] = rest };
        var page = await founder.Page(nell);
        // The browser sends the same form twice.
        foreach (var _ in new[] { 1, 2 })
            using (var response = await founder.Submit(page, record, Times("09:00", "17:00")))
                Assert.Equal((HttpStatusCode.Found, org + "/time?day=2026-01-14"), (response.StatusCode, response.Headers.Location!.ToString().ToLowerInvariant()));
        Assert.Equal(HttpStatusCode.BadRequest, await Submit(nell, record, Times("16:00", "18:00")));
        Assert.Equal(HttpStatusCode.BadRequest, await Submit(nell, record, Times("", "18:00")));
        Assert.Equal(HttpStatusCode.Found, await Submit(nell, record, Times("22:00", "02:00", "0")));

        var week = org + "/time?day=2026-01-18";
        async Task<(string Approved, string Waiting, int Rows)> Totals()
        {
            page = await founder.Page(week);
            return (page.QuerySelector(".approved")!.TextContent, page.QuerySelector(".waiting")!.TextContent, page.QuerySelectorAll("tbody tr").Length);
        }
        Assert.Equal(("Approved: 0 h 00 min", "Waiting for approval: 11 h 30 min", 2), await Totals());
        Assert.Contains("Nobody has recorded time", (await founder.Page(org + "/time?day=2026-01-19")).Body!.TextContent);

        // An approval on the list counts once, however often it arrives, and returns to the same week.
        foreach (var _ in new[] { 1, 2 })
            using (var response = await founder.Submit(page, "Approve Nell, Wed 14 Jan 2026, 09:00 to 17:00"))
                Assert.Contains("2026-01-12", response.Headers.Location!.ToString());
        Assert.Equal(("Approved: 7 h 30 min", "Waiting for approval: 4 h 00 min", 2), await Totals());

        // The same correction arrives twice. It takes the approval away, and the time still counts once.
        var entry = page.QuerySelector("tbody a")!.GetAttribute("href")!;
        page = await founder.Page(entry);
        Assert.Equal("Europe/London", page.QuerySelector("form[aria-label='Correct this time'] input[name='zone']")!.GetAttribute("value"));
        foreach (var _ in new[] { 1, 2 })
            using (var response = await founder.Submit(page, "Correct this time", new Dictionary<string, string> { ["end"] = "16:00", ["reason"] = "WorkerQuery" }))
                Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        // This page is out of date now, so its other forms change nothing.
        using (var response = await founder.Submit(page, "Void this time")) Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(("Approved: 0 h 00 min", "Waiting for approval: 10 h 30 min", 2), await Totals());
        Assert.Equal(HttpStatusCode.Found, await Submit(entry, "Approve this time"));
        Assert.Equal(HttpStatusCode.Found, await Submit(entry, "Void this time", new() { ["reason"] = "RecordedTwice" }));
        Assert.Equal(("Approved: 0 h 00 min", "Waiting for approval: 4 h 00 min", 2), await Totals());

        page = await founder.Page(entry);
        Assert.Equal(["Recorded", "Approved", "Corrected: The worker asked for it", "Approved", "Voided: Recorded twice"],
            page.QuerySelectorAll(".changes tbody tr").Select(change => change.Children[2].TextContent.Trim()));
        Assert.All(page.QuerySelectorAll(".changes tbody tr"), change => Assert.Equal("Wyn", change.Children[1].TextContent.Trim()));
        Assert.DoesNotContain(page.QuerySelectorAll("form"), form => form.GetAttribute("aria-label")!.EndsWith("this time"));
        using var missing = await founder.Get(entry[..^4] + "0000");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task EachUnitSeesItsOwnTimeAndOfSixOverlappingEntriesOneCommits()
    {
        using var scope = app.Services.CreateScope();
        var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
        var root = await ProgramTests.Provision(app.Services, "Attendance Ltd", "Reg");
        var (org, admin, tenant) = (root.Organisation, root.FounderMembership, root.Organisation.ToTenantId());
        Task Send(object command) => bus.InvokeForTenantAsync(tenant, command, Cancel);
        var (north, south, employer) = (OrganisationUnitId.New(), OrganisationUnitId.New(), EmployerId.New());
        await Send(new AddUnit(org, admin, north, root.RootUnit, "North"));
        await Send(new AddUnit(org, admin, south, root.RootUnit, "South"));
        await Send(new AddEmployer(org, admin, employer, "One Ltd"));
        async Task<MembershipId> Member(string name, Role role, OrganisationUnitId unit)
        {
            var member = MembershipId.New();
            await Send(new AddMember(org, admin, member, IdentityId.New(), name));
            await Send(new GrantAccess(org, admin, member, GrantId.New(), role.Id, AccessScope.Subtree(unit)));
            return member;
        }
        var (nora, sol, editor) = (await Member("Nora", RoleCatalogue.Timekeeper, north), await Member("Sol", RoleCatalogue.TimeApprover, south), await Member("Ed", RoleCatalogue.WorkforceEditor, north));

        // Ann moves to South on the Thursday, and leaves at the end of January.
        var (ann, job) = (WorkerId.New(), EmploymentId.New());
        await Send(new RegisterWorker(org, admin, ann, "Ann", job, employer, AssignmentId.New(), north, First));
        ClockTimes At(DateOnly day, int start, int end) => new(day, new(start, 0), new(end, 0), "Europe/London", 0);
        var (inNorth, inSouth) = (TimeEntryId.New(), TimeEntryId.New());
        await Send(new RecordTime(org, nora, ann, job, inNorth, At(Day, 9, 17)));
        await Send(new MoveWorker(org, admin, ann, job, AssignmentId.New(), south, Day.AddDays(1)));
        await Send(new RecordTime(org, admin, ann, job, inSouth, At(Day.AddDays(1), 9, 12)));
        await Send(new EndEmployment(org, admin, ann, job, new(2026, 1, 31)));

        async Task<string> Week(MembershipId actor)
        {
            var page = await bus.InvokeForTenantAsync<TimePage>(tenant, new ListTime(org, actor, Day), Cancel);
            Assert.Equal(page.Rows.Length, page.Total);
            return $"{string.Join(", ", page.Rows.Select(row => $"{row.WorkerName} {row.UnitName} {row.CanChange} {row.CanApprove}"))} {page.WaitingMinutes} {page.ApprovedMinutes}";
        }
        Assert.Equal("Ann North True False 480 0", await Week(nora));
        Assert.Equal("Ann South False True 180 0", await Week(sol));
        Assert.Equal(" 0 0", await Week(editor));
        Assert.Null(await bus.InvokeForTenantAsync<TimeDetail?>(tenant, new GetTime(org, nora, ann, inSouth), Cancel));

        // North corrects its own time after the move and the end, and the entry still names the old assignment.
        await Send(new CorrectTime(org, nora, ann, inNorth, 1, At(Day, 9, 16), CorrectionReason.WrongTimes));
        var detail = (await bus.InvokeForTenantAsync<TimeDetail?>(tenant, new GetTime(org, nora, ann, inNorth), Cancel))!;
        Assert.Equal(("North", "One Ltd", 420), (detail.Row.UnitName, detail.EmployerName, detail.Row.Entry.Minutes));
        await using (var session = app.Services.GetRequiredService<IDocumentStore>().QuerySession(tenant))
        {
            var employment = (await session.LoadAsync<EmploymentHistory>(ann, Cancel))!.Find(job)!;
            Assert.Equal(north, Assert.Single(employment.Assignments, assignment => assignment.Id.Value == detail.Row.Entry.AssignmentId).Unit);
            Assert.Equivalent(await session.Events.AggregateStreamAsync<TimeEntry>(inNorth.Value, token: Cancel), detail.Row.Entry, strict: true);
        }
        await Assert.ThrowsAsync<AccessDeniedException>(() => Send(new CorrectTime(org, nora, ann, inSouth, 1, At(Day, 18, 19), CorrectionReason.WrongTimes)));
        await Assert.ThrowsAsync<InvalidCommandException>(() => Send(new RecordTime(org, admin, ann, job, TimeEntryId.New(), At(new(2026, 2, 1), 9, 12))));

        // In each round, a new worker's first entry has no turn to load, and a later one has. The six entries all overlap.
        var bo = (Worker: WorkerId.New(), Job: EmploymentId.New());
        await Send(new RegisterWorker(org, admin, bo.Worker, "Bo", bo.Job, employer, AssignmentId.New(), south, First));
        async Task<bool> Commits(ClockTimes times)
        {
            using var own = app.Services.CreateScope();
            try
            {
                await own.ServiceProvider.GetRequiredService<IMessageBus>().InvokeForTenantAsync(tenant, new RecordTime(org, admin, bo.Worker, bo.Job, TimeEntryId.New(), times), Cancel);
                return true;
            }
            catch (Exception ex) when (Collision.Is(ex) || ex is InvalidCommandException) { return false; }
        }
        for (var round = 0; round < 5; round++)
            Assert.Single(await Task.WhenAll(Enumerable.Range(1, 6).Select(hour => Commits(At(Day.AddDays(round), hour, 12)))), committed => committed);
    }
}
