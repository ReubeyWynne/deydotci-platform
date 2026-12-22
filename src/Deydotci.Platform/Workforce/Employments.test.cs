using System;
using System.Linq;
using System.Text.Json;
using Deydotci.Platform.Access;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Xunit;

namespace Deydotci.Platform.Workforce;

/// <summary>The decisions about employments, checked without a database session.</summary>
[Verifies(typeof(Employments)), Verifies(typeof(WorkerContext)), Verifies(typeof(EmploymentHistory)), Verifies(typeof(Employment)), Verifies(typeof(WorkerRecord))]
[Verifies(typeof(ContractTerms)), Verifies(typeof(Employee))]
public class EmploymentTests
{
    private static readonly DateOnly First = new(2026, 1, 5);
    private static DateTimeOffset On(DateOnly day) => new(day, new(9, 0), TimeSpan.Zero);

    private readonly SampleChart sample = new();
    private readonly MemberAccess admin;
    private DateTimeOffset now = On(First.AddDays(30));

    public EmploymentTests() => admin = Editor(sample.Root);

    private DateOnly Today => now.ToDay();

    private static MemberAccess Editor(OrganisationUnitId unit)
    {
        var member = MemberAccess.Create(new MembershipStarted(MembershipId.New(), IdentityId.New(), "Ed", null, SampleChart.Start));
        return member.Apply(new AccessGranted(member.Membership, GrantId.New(), RoleCatalogue.WorkforceEditor.Id,
            AccessScope.Subtree(unit), new EffectivePeriod(SampleChart.Start), null, SampleChart.Start));
    }

    private WorkerContext Context(MemberAccess actor, (WorkerRecord Record, EmploymentHistory History)? worker = null) =>
        new(sample.Chart, actor, worker?.Record, worker?.History, now);

    private RegisterWorker Registration(MemberAccess actor, OrganisationUnitId unit) => new(sample.Organisation, actor.Membership, WorkerId.New(), " Nell ",
        EmploymentId.New(), sample.Employer, AssignmentId.New(), unit, First);

    private (WorkerRecord Record, EmploymentHistory History) Register(OrganisationUnitId unit)
    {
        var (record, facts) = Employments.Register(Registration(admin, unit), Context(admin))!.Value;
        return (record, EmploymentHistory.Create((WorkerRegistered)facts[0]).After(facts[1..]));
    }

    private static (WorkerRecord Record, EmploymentHistory History) After((WorkerRecord Record, EmploymentHistory History) worker, object[] facts)
    {
        var history = worker.History.After(facts);
        return (worker.Record.PlacedBy(history), history);
    }

    private (WorkerRecord, EmploymentHistory) Start((WorkerRecord Record, EmploymentHistory History) worker, EmployerId employer, OrganisationUnitId unit, DateOnly day, MemberAccess? actor = null) =>
        After(worker, Employments.Start(new(sample.Organisation, (actor ?? admin).Membership, worker.Record.Worker, EmploymentId.New(), employer, AssignmentId.New(), unit, day), Context(actor ?? admin, worker)));

    private (WorkerRecord, EmploymentHistory) Move((WorkerRecord Record, EmploymentHistory History) worker, OrganisationUnitId unit, DateOnly day, MemberAccess? actor = null) =>
        After(worker, Employments.Move(new(sample.Organisation, (actor ?? admin).Membership, worker.Record.Worker, worker.History.Employments[0].Id, AssignmentId.New(), unit, day), Context(actor ?? admin, worker)));

    private (WorkerRecord, EmploymentHistory) End((WorkerRecord Record, EmploymentHistory History) worker, DateOnly day, int employment = 0, MemberAccess? actor = null) =>
        After(worker, Employments.End(new(sample.Organisation, (actor ?? admin).Membership, worker.Record.Worker, worker.History.Employments[employment].Id, day), Context(actor ?? admin, worker)));

    private string[] UnitsOn(WorkerRecord record, DateOnly day) => [.. record.PlacesOn(day).Select(place => sample.Chart.Find(new(place.UnitId))!.Name).Order()];

    [Fact]
    public void ARegistrationStartsAnEmploymentAndAnIdenticalRetryChangesNothing()
    {
        var editor = Editor(sample.North);
        var command = Registration(editor, sample.NorthEast);
        var (record, facts) = Employments.Register(command, Context(editor))!.Value;
        Assert.Equal(("Nell", "North East"), (record.Name, UnitsOn(record, Today).Single()));
        Assert.Equal([typeof(WorkerRegistered), typeof(EmploymentStarted), typeof(WorkerAssigned)], facts.Select(fact => fact.GetType()));
        Assert.DoesNotContain("Nell", string.Concat(facts.Select(fact => JsonSerializer.Serialize(fact, fact.GetType()))));

        var stored = (record, EmploymentHistory.Create((WorkerRegistered)facts[0]).After(facts[1..]));
        Assert.Null(Employments.Register(command with { Employment = EmploymentId.New(), Assignment = AssignmentId.New() }, Context(editor, stored)));
        foreach (var other in new[] { command with { Name = "Nora" }, command with { Unit = sample.North }, command with { FirstDay = First.AddDays(1) }, command with { Employer = sample.OtherEmployer } })
            Assert.Throws<InvalidCommandException>(() => Employments.Register(other, Context(editor, stored)));
    }

    [Fact]
    public void ARegistrationNeedsTheUnitAnEmployerANameAndASensibleDay()
    {
        var editor = Editor(sample.North);
        var command = Registration(editor, sample.North);
        Assert.Throws<AccessDeniedException>(() => Employments.Register(command with { Unit = sample.South }, Context(editor)));
        foreach (var invalid in new[] { command with { Name = " " }, command with { Name = new('x', 121) }, command with { Employer = EmployerId.New() }, command with { FirstDay = default } })
            Assert.Throws<InvalidCommandException>(() => Employments.Register(invalid, Context(editor)));
    }

    [Fact]
    public void EndingOneOfTwoEmploymentsLeavesTheOtherActive()
    {
        var nell = Start(Register(sample.North), sample.OtherEmployer, sample.South, First.AddDays(7));
        Assert.Equal(["North", "South"], UnitsOn(nell.Item1, Today));

        nell = End(nell, Today);
        Assert.Equal([Today, null], nell.Item2.Employments.Select(employment => employment.Days.LastDay));
        Assert.Equal(["North", "South"], UnitsOn(nell.Item1, Today));
        // North loses sight of her on the next day, because she still works in South.
        Assert.Equal(["South"], UnitsOn(nell.Item1, Today.AddDays(1)));
    }

    [Fact]
    public void AMoveTakesEffectOnItsDayAndLeavesNoGap()
    {
        var day = Today.AddDays(10);
        var (record, history) = Move(Register(sample.North), sample.South, day);
        Assert.Equal([new DayPeriod(First, day.AddDays(-1)), new DayPeriod(day)], history.Employments[0].DatedAssignments().Select(dated => dated.Days));
        Assert.Equal(["North", "South"], UnitsOn(record, day.AddDays(-1)));
        Assert.Equal(["South"], UnitsOn(record, day));

        foreach (var (unit, first) in new[] { (sample.South, day.AddDays(5)), (sample.North, day), (sample.North, First), (sample.North, new DateOnly(2300, 1, 1)) })
            Assert.Throws<InvalidCommandException>(() => Move((record, history), unit, first));
    }

    [Fact]
    public void ALeaverStaysWithTheirLastUnitUntilTheyReturnElsewhere()
    {
        var nell = End(Move(Register(sample.North), sample.NorthEast, First.AddDays(10)), Today.AddDays(-1));
        Assert.Equal(["North East"], UnitsOn(nell.Item1, Today.AddYears(1)));

        nell = Start(nell, sample.Employer, sample.South, Today.AddDays(20));
        Assert.Equal(["South"], UnitsOn(nell.Item1, Today));
        Assert.Equal(2, nell.Item2.Employments.Length);
    }

    [Fact]
    public void EmploymentsWithOneEmployerNeverOverlap()
    {
        var nell = Register(sample.North);
        Assert.Throws<InvalidCommandException>(() => Start(nell, sample.Employer, sample.North, Today));
        nell = End(nell, Today);
        Assert.Throws<InvalidCommandException>(() => Start(nell, sample.Employer, sample.North, Today));
        nell = Start(nell, sample.Employer, sample.North, Today.AddDays(1));
        // The end of the first can't move into the second.
        Assert.Throws<InvalidCommandException>(() => End(nell, Today.AddDays(1)));
        Assert.Equal(Today.AddDays(-3), End(nell, Today.AddDays(-3)).Item2.Employments[0].Days.LastDay);
    }

    [Fact]
    public void AnEndDropsLaterMovesAndItsCorrectionExtendsTheLastUnit()
    {
        var nell = End(Move(Register(sample.North), sample.South, Today.AddDays(10)), Today.AddDays(5));
        Assert.Equal(["North"], UnitsOn(nell.Item1, Today));
        nell = End(nell, Today.AddDays(30));
        Assert.Equal([new DayPeriod(First, Today.AddDays(30))], nell.Item2.Employments[0].DatedAssignments().Select(dated => dated.Days));

        Assert.Throws<InvalidCommandException>(() => Move(nell, sample.South, Today.AddDays(31)));
        Assert.Throws<InvalidCommandException>(() => End(nell, First.AddDays(-1)));
        Assert.Single(End(nell, First).Item2.Employments[0].Assignments);
    }

    [Fact]
    public void ARepeatedCommandAppendsNothingAndAReusedIdIsRejected()
    {
        var nell = Register(sample.North);
        var start = new StartEmployment(sample.Organisation, admin.Membership, nell.Record.Worker, EmploymentId.New(), sample.OtherEmployer, AssignmentId.New(), sample.South, First);
        nell = After(nell, Employments.Start(start, Context(admin, nell)));
        Assert.Empty(Employments.Start(start, Context(admin, nell)));
        Assert.Throws<InvalidCommandException>(() => Employments.Start(start with { Unit = sample.North }, Context(admin, nell)));

        var move = new MoveWorker(sample.Organisation, admin.Membership, nell.Record.Worker, start.Employment, AssignmentId.New(), sample.North, Today);
        nell = After(nell, Employments.Move(move, Context(admin, nell)));
        Assert.Empty(Employments.Move(move, Context(admin, nell)));
        Assert.Throws<InvalidCommandException>(() => Employments.Move(move with { FirstDay = Today.AddDays(1) }, Context(admin, nell)));

        var end = new EndEmployment(sample.Organisation, admin.Membership, nell.Record.Worker, start.Employment, Today);
        nell = After(nell, Employments.End(end, Context(admin, nell)));
        Assert.Empty(Employments.End(end, Context(admin, nell)));
    }

    [Fact]
    public void AnEditorChangesOnlyEmploymentsInTheirOwnUnits()
    {
        var (north, south) = (Editor(sample.North), Editor(sample.South));
        var nell = Register(sample.North);
        // South can't reach a North worker by giving them a job, and North can't push a worker into South.
        var hidden = Assert.Throws<AccessDeniedException>(() => Start(nell, sample.OtherEmployer, sample.South, Today, south));
        Assert.Throws<AccessDeniedException>(() => Start(nell, sample.OtherEmployer, sample.South, Today, north));
        Assert.Throws<AccessDeniedException>(() => Move(nell, sample.South, Today, north));
        Assert.Throws<AccessDeniedException>(() => Move(nell, sample.South, Today, south));

        // Nell also works in South. Each editor ends only the employment in their own unit.
        nell = Start(nell, sample.OtherEmployer, sample.South, First);
        Assert.Throws<AccessDeniedException>(() => End(nell, Today, employment: 1, actor: north));
        Assert.Throws<AccessDeniedException>(() => End(nell, Today, employment: 0, actor: south));
        Assert.Equal(Today, End(nell, Today, employment: 0, actor: north).Item2.Employments[0].Days.LastDay);

        // A worker who doesn't exist, and an employment that doesn't, get the same answer as a hidden one.
        var command = new EndEmployment(sample.Organisation, north.Membership, WorkerId.New(), EmploymentId.New(), Today);
        Assert.Equal(hidden.Message, Assert.Throws<AccessDeniedException>(() => Employments.End(command, Context(north))).Message);
        Assert.Equal(hidden.Message, Assert.Throws<AccessDeniedException>(() => Employments.End(command, Context(north, nell))).Message);
    }

    private AgreeContract Terms((WorkerRecord Record, EmploymentHistory History) worker, DateOnly first, DateOnly? last = null, ContractKind? kind = null, decimal hours = 37.5m, MemberAccess? actor = null) =>
        new(sample.Organisation, (actor ?? admin).Membership, worker.Record.Worker, worker.History.Employments[0].Id, ContractId.New(),
            kind ?? (last is null ? ContractKind.Permanent : ContractKind.FixedTerm), hours, first, last);

    private (WorkerRecord, EmploymentHistory) Agree((WorkerRecord Record, EmploymentHistory History) worker, AgreeContract command) =>
        After(worker, ContractTerms.Agree(command, Context(admin, worker)));

    private static DayPeriod[] ContractDays(EmploymentHistory history) => [.. history.Employments[0].DatedContracts().Select(dated => dated.Days)];

    [Fact]
    public void AContractLastsUntilTheNextItsOwnLastDayOrTheEndOfTheEmployment()
    {
        var nell = Register(sample.North);
        nell = Agree(nell, Terms(nell, First, Today));
        nell = Agree(nell, Terms(nell, Today.AddDays(5), Today.AddDays(50)));
        nell = Agree(nell, Terms(nell, Today.AddDays(20)));
        // The first runs out and leaves a gap. The second is replaced before its last day.
        Assert.Equal([new(First, Today), new(Today.AddDays(5), Today.AddDays(19)), new(Today.AddDays(20))], ContractDays(nell.Item2));

        nell = End(nell, Today.AddDays(10));
        Assert.Equal([new(First, Today), new(Today.AddDays(5), Today.AddDays(10))], ContractDays(nell.Item2));
        // A corrected end gives the second its own last day back. The third never happens.
        Assert.Equal(new DayPeriod(Today.AddDays(5), Today.AddDays(50)), ContractDays(End(nell, Today.AddDays(90)).Item2)[^1]);
    }

    [Fact]
    public void AContractNeedsSensibleTermsAndDaysWithinTheEmployment()
    {
        var nell = Register(sample.North);
        nell = Agree(nell, Terms(nell, First));
        nell = End(nell, Today.AddDays(10));
        foreach (var invalid in new[]
        {
            Terms(nell, First), Terms(nell, First.AddDays(-1)), Terms(nell, Today.AddDays(11)), Terms(nell, Today, Today.AddDays(-1)),
            Terms(nell, Today, kind: ContractKind.FixedTerm), Terms(nell, Today, Today, ContractKind.Permanent), Terms(nell, Today, kind: (ContractKind)9),
            Terms(nell, Today, hours: 0), Terms(nell, Today, hours: -1), Terms(nell, Today, hours: 168.5m), Terms(nell, Today, hours: 37.125m),
        })
            Assert.Throws<InvalidCommandException>(() => Agree(nell, invalid));

        var casual = Terms(nell, Today, kind: ContractKind.Casual, hours: 0);
        nell = Agree(nell, casual);
        Assert.Empty(ContractTerms.Agree(casual, Context(admin, nell)));
        Assert.Throws<InvalidCommandException>(() => Agree(nell, casual with { WeeklyHours = 8 }));
    }

    [Fact]
    public void ContractsAndNumbersNeedAuthorityOverAnEmploymentWithThatEmployer()
    {
        var (north, south) = (Editor(sample.North), Editor(sample.South));
        var nell = Start(Register(sample.North), sample.OtherEmployer, sample.South, First);
        Assert.Throws<AccessDeniedException>(() => ContractTerms.Agree(Terms(nell, First, actor: south), Context(south, nell)));
        Assert.Single(ContractTerms.Agree(Terms(nell, First, actor: north), Context(north, nell)));

        var command = new SetEmployeeNumber(sample.Organisation, north.Membership, nell.Item1.Worker, sample.Employer, " a-12 ");
        var employee = Employee.Decide(command, Context(north, nell), null, false)!;
        Assert.Equal((command.Employee, "A-12"), (employee.Id, employee.Number));
        Assert.Null(Employee.Decide(command, Context(north, nell), employee, false));
        Assert.Equal("B1", Employee.Decide(command with { Number = "b1" }, Context(north, nell), employee, false)!.Number);
        Assert.Throws<AccessDeniedException>(() => Employee.Decide(command, Context(south, nell), null, false));
        Assert.Throws<AccessDeniedException>(() => Employee.Decide(command with { Employer = sample.OtherEmployer }, Context(north, nell), null, false));
        Assert.Throws<InvalidCommandException>(() => Employee.Decide(command, Context(north, nell), null, taken: true));
        foreach (var invalid in new[] { " ", "a b", "é1", new string('1', Employee.MaxLength + 1) })
            Assert.Throws<InvalidCommandException>(() => Employee.Decide(command with { Number = invalid }, Context(north, nell), null, false));
    }

    [Fact]
    public void AHistoryStoredBeforeContractsExistedHasNone()
    {
        var stored = JsonSerializer.SerializeToNode(Register(sample.North).History)!;
        Assert.True(stored["Employments"]![0]!.AsObject().Remove("Agreed"));
        Assert.Empty(stored.Deserialize<EmploymentHistory>()!.Employments[0].Contracts);
    }

    [Fact]
    [Verifies(typeof(WorkforceQueries))]
    public void AReaderSeesOnlyTheAssignmentsInTheirUnits()
    {
        var nell = Start(Register(sample.North), sample.OtherEmployer, sample.South, First);
        nell = Move(nell, sample.NorthEast, Today.AddDays(3));
        EmploymentEntry[] Entries(MemberAccess actor) =>
            [.. WorkforceQueries.Entries(nell.Item2, [], sample.Chart, actor, WorkforceQueries.ReadableUnits(sample.Chart, actor, now), true, now)];

        var entry = Assert.Single(Entries(Editor(sample.North)));
        Assert.Equal(("Acme Ltd", EmploymentStatus.Current, true), (entry.EmployerName, entry.Status, entry.CanChange));
        Assert.Equal(["North", "North East"], entry.Assignments.Select(assignment => assignment.UnitName));
        Assert.Equal(["Acme Care Ltd"], Entries(Editor(sample.South)).Select(e => e.EmployerName));

        WorkerRow Row(OrganisationUnitId unit) => WorkforceQueries.Row(nell.Item1, sample.Chart, WorkforceQueries.ReadableUnits(sample.Chart, Editor(unit), now), Today);
        Assert.Equal(("North", EmploymentStatus.Current), (Row(sample.North).Units.Single(), Row(sample.North).Status));
        Assert.Equal(("North East", EmploymentStatus.Upcoming), (Row(sample.NorthEast).Units.Single(), Row(sample.NorthEast).Status));
        Assert.Equal(["Acme Care Ltd", "Acme Ltd"], Row(sample.Root).Employers);
    }
}
