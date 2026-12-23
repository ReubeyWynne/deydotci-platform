using System.Globalization;
using System.Text;
using System.Text.Json;
using Deydotci.Web.Attendance;
using Deydotci.Web.Live;
using Deydotci.Web.SignIn;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Workforce;

/// <summary>
/// The workers that the viewer can read, and the form that registers one. The list stays current while the page is open.
/// No patch touches the form, so nobody loses what they are typing.
/// </summary>
public sealed record WorkersPage(WorkersView View, int? Shown = null) : Page
{
    private const string List = "worker-list", Outdated = "worker-choices";

    public override string Title => $"Workforce of {View.Context.Name} · deydotci";

    private string Org => View.Context.Id;

    private string Version => LiveStream.VersionOf(JsonSerializer.SerializeToUtf8Bytes(View, PlatformApiSerializerContext.Default.WorkersView));

    /// <summary>Changes when the form to register a worker would offer something else.</summary>
    private string Choices => LiveStream.VersionOf(Encoding.UTF8.GetBytes(string.Join('\n',
        [.. View.WritableUnits.Select(unit => unit.Id + unit.Name), "", .. View.Employers.Select(employer => employer.Id + employer.Name)])));

    protected override Widget Scaffold() => Shell.Organisation(View.Context, Area.Workforce, [
        LiveStream.Content(new WatchWorkers(Org, LiveStream.Release, Version, Choices, Shown), [
            Workers(),
            LiveStream.Notice(Outdated),
            View.WritableUnits.Count == 0 ? null : Shell.Section("Register a worker", [
                View.Employers.Count == 0 ? Text("This organisation has no employer yet. An administrator of the whole organisation adds one on the overview page.") : Forms.Post(new RegisterWorker(Org), "Register a worker", [
                    Forms.Input("worker", "Name", "name"),
                    Forms.Employers("worker", View.Employers),
                    Forms.Units("worker", "Unit", "unit", View.WritableUnits),
                    Forms.Input("worker", "First day", "first-day", type: InputType.Date),
                    Forms.Hidden("worker", "worker", Forms.NewId()),
                    Forms.Submit("Register worker"),
                ]),
            ]),
        ]),
    ], heading: "Workforce");

    /// <summary>The list for a page whose form offers <paramref name="choices"/>, with a note when that form is out of date.</summary>
    internal LiveView Live(string choices) => new(Version, Patch.Widgets(Workers(), choices == Choices ? LiveStream.Notice(Outdated)
        : LiveStream.Notice(Outdated, "The units or employers that you can choose have changed since you opened this page. Reload it before you register a worker.", Shell.Go(new ListWorkers(Org, Shown), "Reload the page"))));

    private Widget Workers() => Container(key: List, child: Shell.Section("Workforce records", [
        Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 12, children: [
            Expanded(Text($"Records you can read: {View.Paging.Total}").Class("total")),
            Shell.Go(new ExportWorkers(Org), "Export CSV"),
        ]),
        View.Rows.Count == 0 ? null : DataList(View.Rows, [
            new("Name", worker => Shell.Go(new ShowWorker(Org, worker.Id), worker.Name)) { Width = ColumnWidth.Flex() },
            new("Units", worker => Text(string.Join(", ", worker.Units))) { Width = ColumnWidth.Flex() },
            new("Employers", worker => Text(string.Join(", ", worker.Employers))) { Width = ColumnWidth.Flex() },
            new("Status", worker => Shell.Dot(worker.Status)),
        ], worker => worker.Id),
        Shell.Pages(View.Paging, page => new ListWorkers(Org, page)),
    ], "People who work in your units, will start there, or left from there."));
}

/// <summary>
/// One worker. Confidential details are always masked here. The page offers to reveal one only when the member may do
/// that and has signed in recently, and otherwise says what is missing.
/// </summary>
public sealed record WorkerDetailPage(WorkerDetailView View) : Page
{
    private const string Mask = "••••••";

    public override string Title => $"{View.Worker.Name} · deydotci";

    private string Org => View.Context.Id;
    private ShowWorker Address => new(Org, View.Worker.Id);

    protected override Widget Scaffold() => Shell.Organisation(View.Context, Area.Workforce, [
        Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 4, children: [
            Text($"{(View.Worker.Units.Count == 1 ? "Unit" : "Units")}: {string.Join(", ", View.Worker.Units)}"),
            Text($"Access: {View.Access}", TextStyle.Muted),
        ]),
        .. View.Employments.Select(Employment),
        View.WritableUnits.Count == 0 || View.Employers.Count == 0 ? null : Shell.Section("Start another employment", [
            new Fold("Choose an employer, a unit and a first day", "start", Forms.Post(new StartWorkerEmployment(Org, View.Worker.Id), "Start another employment", [
                Forms.Employers("employment", View.Employers),
                Forms.Units("employment", "Unit", "unit", View.WritableUnits),
                Forms.Input("employment", "First day", "first-day", type: InputType.Date),
                Forms.Hidden("employment", "employment", Forms.NewId()),
                Forms.Submit("Start employment"),
            ])),
        ], "For a second job, or a return to an earlier employer. The other employments stay as they are."),
        Shell.Section("Confidential details", [
            DataList(Enum.GetValues<DetailKind>(), [
                new("Detail", kind => Text(Labels.Of(kind))) { Width = ColumnWidth.Flex() },
                new("Value", kind => View.Held.Contains(kind) ? Text(Mask).Attr("aria-label", "Hidden").Class("masked") : Text("Not recorded", TextStyle.Muted))
                    { Width = ColumnWidth.Flex() },
            ], kind => kind.ToString()),
            Reveal(),
            !View.CanWrite ? null : new Fold("Record a detail", "record", Forms.Post(new RecordWorkerDetail(Org, View.Worker.Id), "Record a confidential detail", [
                Forms.Choice("record", "Detail", "category", Enum.GetValues<DetailKind>()),
                Forms.Input("record", "New value", "value"),
                Forms.Submit("Save detail"),
            ])),
        ], "Values stay hidden until you reveal one. Every attempt is recorded with your name, the purpose and the kind of detail."),
    ], heading: View.Worker.Name);

    private Widget Employment(EmploymentView employment) =>
        Shell.Section($"Employment with {employment.Employer}", [
            Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 10, children: [
                Expanded(Text(Days(employment.FirstDay, employment.LastDay))),
                Shell.Dot(employment.Status),
            ]),
            Text(employment.EmployeeNumber is { } number ? $"Employee number: {number}" : "No employee number", employment.EmployeeNumber is null ? TextStyle.Muted : null).Class("employee-number"),
            DataList(employment.Assignments, [
                new("Unit", assignment => Text(assignment.UnitName)) { Width = ColumnWidth.Flex() },
                new("Days", assignment => Text(Days(assignment.FirstDay, assignment.LastDay))) { Width = ColumnWidth.Flex() },
            ]),
            employment.Contracts.Count == 0 ? Text("No contract recorded", TextStyle.Muted) : DataList(employment.Contracts, [
                new("Contract", contract => Text(Labels.Of(contract.Type))) { Width = ColumnWidth.Flex() },
                new("Weekly hours", contract => Tabular(contract.WeeklyHours.ToString("0.##", CultureInfo.InvariantCulture))),
                new("Days", contract => Text(Days(contract.FirstDay, contract.LastDay))) { Width = ColumnWidth.Flex() },
                new("Status", contract => Shell.Dot(contract.Status)),
            ]).Class("contracts"),
            !employment.CanRecordTime ? null : Row(children: [Button("Record time", variant: ButtonVariant.Outline, command: Command.ShowModal("time" + employment.Id))]),
            !employment.CanRecordTime ? null : Dialog("time" + employment.Id, $"Record time for {View.Worker.Name}", Forms.Post(new RecordWorkedTime(Org, View.Worker.Id, employment.Id), $"Record time in the {Name(employment)}", [
                TimeForm.Fields("time" + employment.Id),
                Forms.Hidden("time" + employment.Id, "entry", Forms.NewId()),
                Forms.Submit("Record time"),
            ])),
            !employment.CanChange ? null : Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 8, children: [
                new Fold(employment.EmployeeNumber is null ? "Set the employee number" : "Change the employee number", employment.Id, Forms.Post(new SetWorkerNumber(Org, View.Worker.Id, employment.EmployerId), $"Set the number for the {Name(employment)}", [
                    Forms.Input("number" + employment.Id, "Employee number", "number", employment.EmployeeNumber),
                    Forms.Submit("Save number"),
                ])),
                employment.Status == WorkStatus.Ended ? null : new Fold("Add a contract", employment.Id, Forms.Post(new AgreeWorkerContract(Org, View.Worker.Id, employment.Id), $"Add a contract to the {Name(employment)}", [
                    Forms.Choice("contract" + employment.Id, "Contract", "type", Enum.GetValues<ContractType>()),
                    Forms.Input("contract" + employment.Id, "Weekly hours", "hours", hint: "A casual contract can guarantee 0 hours."),
                    Forms.Input("contract" + employment.Id, "First day of these terms", "first-day",
                        employment.Contracts.Count == 0 ? employment.FirstDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null, type: InputType.Date),
                    Forms.Input("contract" + employment.Id, "Last day, for a fixed term only", "last-day", required: false, type: InputType.Date),
                    Forms.Hidden("contract" + employment.Id, "contract", Forms.NewId()),
                    Forms.Submit("Add contract"),
                ])),
                employment.Status == WorkStatus.Ended || View.WritableUnits.Count < 2 ? null : new Fold("Move to another unit", employment.Id, Forms.Post(new MoveWorkerToUnit(Org, View.Worker.Id, employment.Id), $"Move within the {Name(employment)}", [
                    Forms.Units("move" + employment.Id, "New unit", "unit", View.WritableUnits),
                    Forms.Input("move" + employment.Id, "First day there", "first-day", type: InputType.Date),
                    Forms.Hidden("move" + employment.Id, "assignment", Forms.NewId()),
                    Forms.Submit("Move worker"),
                ])),
                new Fold(employment.LastDay is null ? "End this employment" : "Correct the last day", employment.Id, Forms.Post(new EndWorkerEmployment(Org, View.Worker.Id, employment.Id), $"End the {Name(employment)}", [
                    Forms.Input("end" + employment.Id, "Last day of the employment", "last-day", employment.LastDay?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), type: InputType.Date,
                        hint: "Moves and contracts that are planned for after this day are dropped."),
                    Forms.Submit(employment.LastDay is null ? "End employment" : "Correct the last day"),
                ])),
            ]),
        ]).Class("employment");

    /// <summary>The first day tells two employments with one employer apart.</summary>
    private static string Name(EmploymentView employment) => $"employment with {employment.Employer} from {Day(employment.FirstDay)}";

    private static string Day(DateOnly day) => day.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    private static string Days(DateOnly first, DateOnly? last) => last is { } end ? $"{Day(first)} to {Day(end)}" : $"From {Day(first)}";

    private Widget? Reveal()
    {
        if (View.Held.Count == 0) return null;
        if (!View.CanDisclose) return Text("You don't have permission to reveal these details.", TextStyle.Muted);
        if (View.StepUp is { } needed)
            return Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 8, children: [
                Text("Sign in again before you reveal a detail. " + needed.Reason),
                SignInLinks.ToStepUp(needed, Address.Url),
            ]).Class("step-up");
        return Forms.Post(new RevealWorkerDetail(Org, View.Worker.Id), "Reveal a confidential detail", [
            Forms.Choice("reveal", "Detail", "category", View.Held),
            Forms.Choice("reveal", "Purpose", "purpose", Enum.GetValues<DisclosureReason>()),
            Forms.Submit("Reveal"),
        ]);
    }
}

/// <summary>Shows one revealed value. The response is never cached, and leaving the page hides the value again.</summary>
public sealed record DisclosedDetailPage(ShowWorker Worker, DiscloseDetail Attempt, DisclosedDetail Detail) : Page
{
    public override string Title => $"{Labels.Of(Attempt.Kind)} · deydotci";

    protected override Widget Scaffold() => Shell.Organisation(Detail.Context, Area.Workforce, [
        Shell.Section(Labels.Of(Attempt.Kind), [
            Mono(Detail.Value).Class("disclosed"),
            Text($"Purpose: {Labels.Of(Attempt.Purpose)}. This disclosure is in the audit.", TextStyle.Muted),
            Shell.Go(Worker, "Hide it and go back"),
        ]),
    ], heading: "Confidential detail");
}

/// <summary>Who revealed confidential details, or tried to, within the viewer's audit scope. It never shows a value.</summary>
public sealed record DisclosureAuditPage(DisclosuresView View) : Page
{
    public override string Title => "Disclosure audit · deydotci";

    protected override Widget Scaffold() => Shell.Organisation(View.Context, Area.Audit, [
        Shell.Section("Attempts to reveal a detail", [
            Text($"Attempts that you can see: {View.Paging.Total}").Class("total"),
            View.Rows.Count == 0 ? null : DataList(View.Rows, [
                new("Time (UTC)", row => Tabular(row.At.UtcDateTime.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture))),
                new("Member", row => Text(row.Member)),
                new("Worker", row => Text(row.Worker)),
                new("Detail", row => Text(Labels.Of(row.Kind))),
                new("Purpose", row => Text(Labels.Of(row.Purpose))),
                new("Outcome", row => Text(Labels.Of(row.Result))),
            ]),
            Shell.Pages(View.Paging, page => new ListDisclosures(View.Context.Id, page)),
        ], "Newest first. The audit names the kind of detail and never its value."),
    ], heading: "Disclosure audit");
}
