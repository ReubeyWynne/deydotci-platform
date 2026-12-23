using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Deydotci.Platform.Access;
using Deydotci.Platform.Onboarding;
using Deydotci.Platform.Shared;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;
using Xunit;

namespace Deydotci.Platform.Workforce;

/// <summary>The board examples for the register, through the pages, the API and PostgreSQL.</summary>
[Verifies(typeof(Api.WorkforceEndpoints)), Verifies(typeof(Api.OrganisationEndpoints))]
[Verifies(typeof(RegisterWorkerHandler), nameof(RegisterWorkerHandler.Handle)), Verifies(typeof(StartEmploymentHandler), nameof(StartEmploymentHandler.Handle))]
[Verifies(typeof(MoveWorkerHandler), nameof(MoveWorkerHandler.Handle)), Verifies(typeof(EndEmploymentHandler), nameof(EndEmploymentHandler.Handle))]
[Verifies(typeof(AddEmployerHandler), nameof(AddEmployerHandler.Handle))]
[Verifies(typeof(AgreeContractHandler), nameof(AgreeContractHandler.Handle)), Verifies(typeof(SetEmployeeNumberHandler), nameof(SetEmployeeNumberHandler.Handle))]
public class WorkforceRegisterTests(PlatformFixture app) : IClassFixture<PlatformFixture>
{
    private static readonly DateOnly First = new(2026, 1, 5);
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private static DateOnly Today => DateTimeOffset.UtcNow.ToDay();
    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd");

    [Fact]
    public async Task AWorkerWithTwoJobsMovesAndLeavesOneWithoutLosingTheOther()
    {
        using var founder = app.NewBrowser();
        await founder.SignUp("Wyn");
        var org = await founder.Provision(new Dictionary<string, string> { ["name"] = "Acme" });
        async Task<HttpStatusCode> Submit(string path, string form, Dictionary<string, string>? values = null)
        {
            using var response = await founder.Submit(await founder.Page(path), form, values);
            return response.StatusCode;
        }
        foreach (var unit in new[] { "North", "South" })
            Assert.Equal(HttpStatusCode.SeeOther, await Submit(org, "Add a unit", new() { ["name"] = unit }));

        // Without an employer there is no form, only a sentence that says what is missing.
        Assert.Contains("no employer yet", (await founder.Page(org + "/workers")).Body!.TextContent);
        Assert.Equal(HttpStatusCode.SeeOther, await Submit(org, "Add an employer"));
        Assert.Equal(HttpStatusCode.SeeOther, await Submit(org, "Add an employer", new() { ["name"] = "Acme Care" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Submit(org, "Add an employer", new() { ["name"] = "acme" }));
        Assert.Equal(["Acme", "Acme Care"], (await founder.Page(org)).QuerySelectorAll(".employer").Select(e => e.TextContent));

        var page = await founder.Page(org + "/workers");
        string Option(string select, string text) => page.QuerySelectorAll($"select[name='{select}'] option")
            .First(option => option.TextContent.Trim().TrimStart('·', ' ') == text).GetAttribute("value")!;
        var (north, south, acme, care) = (Option("unit", "North"), Option("unit", "South"), Option("employer", "Acme"), Option("employer", "Acme Care"));
        var form = new Dictionary<string, string> { ["name"] = "Nell", ["employer"] = acme, ["unit"] = north, ["first-day"] = Iso(First) };
        Assert.Equal(HttpStatusCode.BadRequest, await Submit(org + "/workers", "Register a worker", new(form) { ["first-day"] = "" }));
        using (var first = await founder.Submit(page, "Register a worker", form)) Assert.Equal(HttpStatusCode.SeeOther, first.StatusCode);
        // The browser sends the same form again.
        using (var repeat = await founder.Submit(page, "Register a worker", form)) Assert.Equal(HttpStatusCode.SeeOther, repeat.StatusCode);
        page = await founder.Page(org + "/workers");
        var row = Assert.Single(page.QuerySelectorAll("tbody tr"));
        Assert.Equal(["Nell", "North", "Acme", "current"], row.Children.Select(cell => cell.TextContent.Trim()));
        var nell = row.QuerySelector("a")!.GetAttribute("href")!;

        // A second job, and a planned move of the first.
        Assert.Equal(HttpStatusCode.SeeOther, await Submit(nell, "Start another employment", new() { ["employer"] = care, ["unit"] = south, ["first-day"] = Iso(First) }));
        Assert.Equal(HttpStatusCode.BadRequest, await Submit(nell, "Start another employment", new() { ["employer"] = care, ["unit"] = north, ["first-day"] = Iso(Today) }));
        const string ofAcme = "employment with Acme from 5 Jan 2026";
        Assert.Equal(HttpStatusCode.SeeOther, await Submit(nell, "Move within the " + ofAcme, new() { ["unit"] = south, ["first-day"] = Iso(Today.AddDays(9)) }));
        page = await founder.Page(nell);
        Assert.Equal(3, page.QuerySelectorAll(".dc-employment tbody tr").Count(assignment => assignment.Closest(".contracts") is null));

        // Her terms change from today, and Acme gives her a number.
        Dictionary<string, string> Terms(string type, string hours, DateOnly first, string last = "") =>
            new() { ["type"] = type, ["hours"] = hours, ["first-day"] = Iso(first), ["last-day"] = last };
        Assert.Equal(HttpStatusCode.SeeOther, await Submit(nell, "Add a contract to the " + ofAcme, Terms("FixedTerm", "37.5", First, Iso(Today.AddDays(90)))));
        Assert.Equal(HttpStatusCode.SeeOther, await Submit(nell, "Add a contract to the " + ofAcme, Terms("Casual", "0", Today)));
        Assert.Equal(HttpStatusCode.BadRequest, await Submit(nell, "Add a contract to the " + ofAcme, Terms("FixedTerm", "20", Today.AddDays(1))));
        Assert.Equal(HttpStatusCode.SeeOther, await Submit(nell, "Set the number for the " + ofAcme, new() { ["number"] = "a-12" }));
        page = await founder.Page(nell);
        Assert.Equal(["Fixed term|37.5|ended", "Casual|0|current"], page.QuerySelectorAll(".contracts tbody tr")
            .Select(terms => string.Join("|", new[] { 0, 1, 3 }.Select(i => terms.Children[i].TextContent.Trim()))));
        Assert.Contains("Employee number: A-12", page.Body!.TextContent);

        // Her job at Acme ended yesterday, which also drops the move. Acme Care still employs her.
        Assert.Equal(HttpStatusCode.SeeOther, await Submit(nell, "End the " + ofAcme, new() { ["last-day"] = Iso(Today.AddDays(-1)) }));
        page = await founder.Page(nell);
        Assert.Equal(2, page.QuerySelectorAll(".dc-employment tbody tr").Count(assignment => assignment.Closest(".contracts") is null));
        Assert.Contains(page.QuerySelectorAll("form"), f => f.GetAttribute("aria-label") == "Move within the employment with Acme Care from 5 Jan 2026");
        Assert.DoesNotContain(page.QuerySelectorAll("form"), f => f.GetAttribute("aria-label") == "Move within the " + ofAcme);
        using var export = await founder.Get(org + "/workers.csv");
        Assert.EndsWith(",\"Nell\",\"South\",\"Acme Care\",Current\n", await export.Content.ReadAsStringAsync(Cancel));
    }

    [Fact]
    [Verifies(typeof(WorkforceQueries)), Verifies(typeof(ReadWorkerPage), nameof(ReadWorkerPage.Fetch)), Verifies(typeof(GetWorkerHandler), nameof(GetWorkerHandler.Handle))]
    public async Task EachUnitSeesAWorkerOnlyWhileTheyBelongThereAndTheStoredPlacesMatchTheEvents()
    {
        using var scope = app.Services.CreateScope();
        var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
        var store = app.Services.GetRequiredService<IDocumentStore>();
        var root = await ProgramTests.Provision(app.Services, "Register Ltd", "Reg");
        var (org, admin, tenant) = (root.Organisation, root.FounderMembership, root.Organisation.ToTenantId());
        Task Send(object command) => bus.InvokeForTenantAsync(tenant, command, Cancel);

        var (north, south, employer, other) = (OrganisationUnitId.New(), OrganisationUnitId.New(), EmployerId.New(), EmployerId.New());
        await Send(new AddUnit(org, admin, north, root.RootUnit, "North"));
        await Send(new AddUnit(org, admin, south, root.RootUnit, "South"));
        await Send(new AddEmployer(org, admin, employer, "One Ltd"));
        await Send(new AddEmployer(org, admin, other, "Two Ltd"));
        async Task<MembershipId> Editor(string name, OrganisationUnitId unit)
        {
            var member = MembershipId.New();
            await Send(new AddMember(org, admin, member, IdentityId.New(), name));
            await Send(new GrantAccess(org, admin, member, GrantId.New(), RoleCatalogue.WorkforceEditor.Id, AccessScope.Subtree(unit)));
            return member;
        }
        var (nora, sol) = (await Editor("Nora", north), await Editor("Sol", south));
        async Task<string[]> Names(MembershipId actor)
        {
            var page = await bus.InvokeForTenantAsync<WorkerPage>(tenant, new ListWorkers(org, actor), Cancel);
            Assert.Equal(page.Rows.Length, page.Total);
            return [.. page.Rows.Select(row => $"{row.Name} {row.Status}")];
        }
        async Task<EmploymentId> Register(string name, WorkerId worker)
        {
            var employment = EmploymentId.New();
            await Send(new RegisterWorker(org, nora, worker, name, employment, employer, AssignmentId.New(), north, First));
            return employment;
        }

        // Ann moves to South today, Bo moves tomorrow, Cat left last week, and Dee left North but has a job in South.
        var (ann, bo, cat, dee) = (WorkerId.New(), WorkerId.New(), WorkerId.New(), WorkerId.New());
        await Send(new MoveWorker(org, admin, ann, await Register("Ann", ann), AssignmentId.New(), south, Today));
        await Send(new MoveWorker(org, admin, bo, await Register("Bo", bo), AssignmentId.New(), south, Today.AddDays(1)));
        await Send(new EndEmployment(org, nora, cat, await Register("Cat", cat), Today.AddDays(-7)));
        var deeInNorth = await Register("Dee", dee);
        await Send(new StartEmployment(org, admin, dee, EmploymentId.New(), other, AssignmentId.New(), south, First));
        await Send(new EndEmployment(org, nora, dee, deeInNorth, Today.AddDays(-1)));

        Assert.Equal(["Bo Current", "Cat Ended"], await Names(nora));
        Assert.Equal(["Ann Current", "Bo Upcoming", "Dee Current"], await Names(sol));
        Assert.Equal(["Ann Current", "Bo Current", "Cat Ended", "Dee Current"], await Names(admin));

        // A worker who left North is as hidden from it as one who never existed.
        Assert.Null(await bus.InvokeForTenantAsync<WorkerDetail?>(tenant, new GetWorker(org, nora, dee, []), Cancel));
        var seen = (await bus.InvokeForTenantAsync<WorkerDetail?>(tenant, new GetWorker(org, sol, dee, []), Cancel))!;
        Assert.Equal(["Two Ltd"], seen.Employments.Select(employment => employment.EmployerName));
        var gone = await Assert.ThrowsAsync<AccessDeniedException>(() => Send(new EndEmployment(org, nora, dee, deeInNorth, Today)));
        var missing = await Assert.ThrowsAsync<AccessDeniedException>(() => Send(new EndEmployment(org, nora, WorkerId.New(), deeInNorth, Today)));
        Assert.Equal(gone.Message, missing.Message);

        // Of six overlapping employments with one employer that start together, exactly one commits.
        async Task<bool> Commits(DateOnly firstDay)
        {
            using var own = app.Services.CreateScope();
            try
            {
                await own.ServiceProvider.GetRequiredService<IMessageBus>().InvokeForTenantAsync(tenant,
                    new StartEmployment(org, admin, bo, EmploymentId.New(), other, AssignmentId.New(), north, firstDay), Cancel);
                return true;
            }
            catch (Exception ex) when (Collision.Is(ex) || ex is InvalidCommandException) { return false; }
        }
        Assert.Single(await Task.WhenAll(Enumerable.Range(1, 6).Select(day => Commits(First.AddDays(day)))), committed => committed);

        // One employer gives a number once, also when two workers get it at the same time. Another employer can use it too.
        async Task<Exception?> Number(WorkerId worker, EmployerId of, string number)
        {
            using var own = app.Services.CreateScope();
            return await Record.ExceptionAsync(() => own.ServiceProvider.GetRequiredService<IMessageBus>().InvokeForTenantAsync(tenant,
                new SetEmployeeNumber(org, admin, worker, of, number), Cancel));
        }
        Assert.Null(await Number(ann, employer, "7"));
        Assert.IsType<InvalidCommandException>(await Number(bo, employer, "7"));
        Assert.Null(await Number(bo, other, "7"));
        Assert.Null(await Number(ann, employer, "8"));
        Assert.Null(await Number(bo, employer, "7"));
        for (var round = 0; round < 5; round++)
        {
            var race = await Task.WhenAll(Number(ann, employer, $"R{round}"), Number(cat, employer, $"R{round}"));
            var lost = Assert.Single(race, refused => refused is not null)!;
            Assert.True(Collision.Is(lost) || lost is InvalidCommandException, lost.ToString());
        }

        await Send(new AgreeContract(org, admin, ann, (await Read(ann)).Employments[0].Id, ContractId.New(), ContractKind.FixedTerm, 37.5m, First, Today));

        // For every worker, a replay gives the stored history, and the history gives the stored places.
        foreach (var worker in new[] { ann, bo, cat, dee })
        {
            await using var session = store.QuerySession(tenant);
            var replayed = (await session.Events.AggregateStreamAsync<EmploymentHistory>(worker.Value, token: Cancel))!;
            var record = (await session.LoadAsync<WorkerRecord>(worker.Value, Cancel))!;
            Assert.Equivalent(replayed, await session.LoadAsync<EmploymentHistory>(worker, Cancel), strict: true);
            Assert.Equal(record.PlacedBy(replayed).Places, record.Places);
        }

        async Task<EmploymentHistory> Read(WorkerId worker)
        {
            await using var session = store.QuerySession(tenant);
            return (await session.LoadAsync<EmploymentHistory>(worker, Cancel))!;
        }
    }
}
