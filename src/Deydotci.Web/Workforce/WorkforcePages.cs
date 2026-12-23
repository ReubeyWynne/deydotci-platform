using System.Globalization;
using System.Text;
using System.Text.Json;
using Deydotci.Theme;
using Deydotci.Web.Attendance;
using Deydotci.Web.Live;
using Deydotci.Web.SignIn;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Workforce;

/// <summary>
/// The workers register with debounced search, CSV export, and a slide-over drawer to register workers. The table stays
/// current while the page is open, also during a search. No live patch touches the search box or the drawer's form, so
/// nobody loses what they are typing.
/// </summary>
public sealed record WorkersPage(WorkersView View, string? Query = null, int? Shown = null) : Page
{
    public const string RegisterDrawer = "register-worker-drawer";
    private const string TableKey = "workers-table", Outdated = "worker-choices";

    public override string Title => $"Workforce of {View.Context.Name} · deydotci";

    private string Org => View.Context.Id;

    private string Version => LiveStream.VersionOf(JsonSerializer.SerializeToUtf8Bytes(View, PlatformApiSerializerContext.Default.WorkersView));

    /// <summary>Changes when the form to register a worker would offer something else.</summary>
    private string Choices => LiveStream.VersionOf(Encoding.UTF8.GetBytes(string.Join('\n',
        [.. View.WritableUnits.Select(unit => unit.Id + unit.Name), "", .. View.Employers.Select(employer => employer.Id + employer.Name)])));

    protected override Widget Scaffold() => Shell.Organisation(
        View.Context,
        Area.Workforce,
        [
            LiveStream.Content(Stream(Choices), [
                SearchBar(),
                Table(),
                LiveStream.Notice(Outdated),
                View.WritableUnits.Count == 0 ? null : Shell.Drawer(RegisterDrawer, "Register a worker", RegisterForm(),
                    "Creates a worker record, first employment, and unit assignment."),
            ]),
        ],
        heading: "Workforce",
        subtitle: "People who work in your units, will start there, or left from there.",
        actions: [
            Shell.Go(new ExportWorkers(Org), "Export CSV", "ui-btn ui-outline"),
            View.WritableUnits.Count == 0 ? null : Button("Register worker", variant: ButtonVariant.Primary, command: Command.ShowModal(RegisterDrawer)),
        ]);

    private WatchWorkers Stream(string choices) => new(Org, LiveStream.Release, Version, choices, Shown, Query);

    /// <summary>The table for a page whose form offers <paramref name="choices"/>, with a note when that form is out of date.</summary>
    internal LiveView Live(string choices) => new(Version, Patch.Widgets(Table(), choices == Choices ? LiveStream.Notice(Outdated)
        : LiveStream.Notice(Outdated, "The units or employers that you can choose have changed since you opened this page. Reload it before you register a worker.", Shell.Go(new ListWorkers(Org, Shown, Query), "Reload the page"))));

    /// <summary>
    /// The table of another search. The page's stream changes with it, because the old one would bring the old table back.
    /// </summary>
    internal Patch Searched(string? choices) => Patch.Widgets(Table(), LiveStream.Opener(Stream(choices ?? Choices)));

    /// <summary>The whole list and an empty form, after the viewer has registered a worker.</summary>
    internal Patch Registered() => Patch.Widgets(Table(), RegisterForm(), LiveStream.Notice(Outdated), LiveStream.Opener(Stream(Choices)));

    private Widget SearchBar()
    {
        // Only the script states the choices. A form without script leaves them out of the address.
        var route = new ListWorkers(Org);
        var search = new Expr($"@get('{new ListWorkers(Org, Choices: Choices).Url}', {{contentType: 'form'}})");
        var input = TextField(new Signal<string>("workers_q"), type: InputType.Search, name: "q", placeholder: "Search name, unit, or employer…")
            .Class("dc-filter-input")
            .Attr("aria-label", "Search workers")
            .On("input__debounce.200ms", search);
        return Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 8, tag: SemanticTag.Form, children: [
            Expanded(Query is null ? input : input.Attr("value", Query)),
            SubmitButton("Search", ButtonVariant.Outline),
        ]).Class("dc-filter-bar").Attr("method", "get").Attr("action", route.Url)
          .On("submit__prevent", search).Attr("aria-label", "Search workers");
    }

    private Widget Table() => Container(key: TableKey, child: Shell.Section("Workforce records", [
        Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 12, children: [
            Expanded(Text($"Records you can read: {View.Paging.Total}", TextStyle.Muted).Class("total dc-num")),
        ]),
        View.Rows.Count == 0
            ? Text(string.IsNullOrWhiteSpace(Query) ? "No workforce records in your scope yet." : $"No workers match \"{Query}\".", TextStyle.Muted)
            : DataList(View.Rows, [
                new("Name", worker => Shell.Go(new ShowWorker(Org, worker.Id), worker.Name, "dc-plain-link entry-name")) { Width = ColumnWidth.Flex() },
                new("Units", worker => Text(string.Join(", ", worker.Units))) { Width = ColumnWidth.Flex() },
                new("Employers", worker => Text(string.Join(", ", worker.Employers))) { Width = ColumnWidth.Flex() },
                new("Status", worker => Shell.Dot(worker.Status)),
            ], worker => worker.Id),
        Shell.Pages(View.Paging, page => new ListWorkers(Org, page, Query)),
    ]));

    private Widget RegisterForm() => Container(key: "register-worker-form", child:
        View.Employers.Count == 0
            ? Text("This organisation has no employer yet. An administrator of the whole organisation adds one on the overview page.")
            : Forms.Post(new RegisterWorker(Org), "Register a worker", [
                Forms.Input("worker", "Name", "name"),
                Forms.Employers("worker", View.Employers),
                Forms.Units("worker", "Unit", "unit", View.WritableUnits),
                Forms.Input("worker", "First day", "first-day", type: InputType.Date),
                Forms.Hidden("worker", "worker", Forms.NewId()),
                Forms.Submit("Register worker"),
            ], formKey: RegisterDrawer));
}

/// <summary>
/// One worker record: employment history with inline employee-number micro-editing, contextual drawers/dialogs
/// kept outside morphed regions, and a scoped confidential vault.
/// </summary>
public sealed record WorkerDetailPage(WorkerDetailView View) : Page
{
    public const string StartEmploymentDrawer = "start-employment-drawer";
    public const string RecordDetailDrawer = "record-detail-drawer";
    public const string RevealDialog = "reveal-detail-dialog";
    public const string DisclosedKey = "disclosed-slot";
    private const string Mask = "••••••";

    public override string Title => $"{View.Worker.Name} · deydotci";

    private string Org => View.Context.Id;
    private ShowWorker Address => new(Org, View.Worker.Id);

    protected override Widget Scaffold() => Shell.Organisation(
        View.Context,
        Area.Workforce,
        [
            EmploymentsRegion(),
            VaultSection(),
        ],
        heading: View.Worker.Name,
        subtitle: $"{(View.Worker.Units.Count == 1 ? "Unit" : "Units")}: {string.Join(", ", View.Worker.Units)} · Access: {View.Access}",
        breadcrumb: Row(children: [
            Shell.Go(new ListWorkers(Org), "Workforce"),
            Text("/").Class("dc-crumb-slash").Attr("aria-hidden", "true"),
            Text(View.Worker.Name),
        ]).Class("dc-breadcrumb"),
        actions: [
            View.WritableUnits.Count == 0 || View.Employers.Count == 0 ? null
                : Button("Start employment", variant: ButtonVariant.Outline, command: Command.ShowModal(StartEmploymentDrawer)),
        ],
        overlays: [
            EmploymentOverlays(),
            View.WritableUnits.Count == 0 || View.Employers.Count == 0 ? null
                : Shell.Drawer(StartEmploymentDrawer, "Start another employment", StartEmploymentForm(),
                    "For a second job, or a return to an earlier employer. The other employments stay as they are."),
            !View.CanWrite ? null
                : Shell.Drawer(RecordDetailDrawer, "Record a detail", RecordDetailForm(),
                    "Confidential details are encrypted at rest and stay hidden until revealed."),
            !View.CanDisclose || View.Held.Count == 0 || View.StepUp is not null ? null
                : CompactDialog(RevealDialog, "Reveal a confidential detail", RevealForm()),
        ]);

    internal Widget EmploymentsRegion() => Column(key: "worker-employments", crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 32, children: [
        .. View.Employments.Select(Employment),
    ]);

    internal Widget EmploymentOverlays() => Container(key: "worker-emp-overlays", child: Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
        .. View.Employments.SelectMany(BuildEmploymentOverlays),
    ]));

    internal Widget StartEmploymentForm() => Container(key: "start-employment-form", child:
        Forms.Post(new StartWorkerEmployment(Org, View.Worker.Id), "Start another employment", [
            Forms.Employers("employment", View.Employers),
            Forms.Units("employment", "Unit", "unit", View.WritableUnits),
            Forms.Input("employment", "First day", "first-day", type: InputType.Date),
            Forms.Hidden("employment", "employment", Forms.NewId()),
            Forms.Submit("Start employment"),
        ], formKey: StartEmploymentDrawer));

    private Widget Employment(EmploymentView employment)
    {
        var timeId = "time-" + employment.Id;
        var contractId = "contract-" + employment.Id;
        var moveId = "move-" + employment.Id;
        var endId = "end-emp-" + employment.Id;

        return Shell.Section($"Employment with {employment.Employer}", [
            Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
                Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 12, children: [
                    Expanded(Text(Days(employment.FirstDay, employment.LastDay))),
                    Shell.Dot(employment.Status),
                ]),
                EmployeeNumber(employment),
                DataList(employment.Assignments, [
                    new("Unit", assignment => Text(assignment.UnitName)) { Width = ColumnWidth.Flex() },
                    new("Days", assignment => Text(Days(assignment.FirstDay, assignment.LastDay))) { Width = ColumnWidth.Flex() },
                ]),
                employment.Contracts.Count == 0
                    ? Text("No contract recorded", TextStyle.Muted)
                    : DataList(employment.Contracts, [
                        new("Contract", contract => Text(Labels.Of(contract.Type))) { Width = ColumnWidth.Flex() },
                        new("Weekly hours", contract => Tabular(contract.WeeklyHours.ToString("0.##", CultureInfo.InvariantCulture))),
                        new("Days", contract => Text(Days(contract.FirstDay, contract.LastDay))) { Width = ColumnWidth.Flex() },
                        new("Status", contract => Shell.Dot(contract.Status)),
                    ]).Class("contracts"),
                Row(children: [
                    !employment.CanRecordTime ? null : Button("Record time", variant: ButtonVariant.Outline, command: Command.ShowModal(timeId)),
                    !employment.CanChange || employment.Status == WorkStatus.Ended ? null : Button("Add contract", variant: ButtonVariant.Outline, command: Command.ShowModal(contractId)),
                    !employment.CanChange || employment.Status == WorkStatus.Ended || View.WritableUnits.Count < 2 ? null : Button("Move unit", variant: ButtonVariant.Outline, command: Command.ShowModal(moveId)),
                    !employment.CanChange ? null : Button(employment.LastDay is null ? "End employment" : "Correct last day", variant: ButtonVariant.Ghost, command: Command.ShowModal(endId)),
                ]).Class("dc-action-strip"),
            ]).Class("dc-employment"),
        ]).Class("employment");
    }

    private IEnumerable<Widget?> BuildEmploymentOverlays(EmploymentView employment)
    {
        var timeId = "time-" + employment.Id;
        var contractId = "contract-" + employment.Id;
        var moveId = "move-" + employment.Id;
        var endId = "end-emp-" + employment.Id;

        if (employment.CanRecordTime)
            yield return Dialog(timeId, $"Record time for {View.Worker.Name}",
                Forms.Post(new RecordWorkedTime(Org, View.Worker.Id, employment.Id), $"Record time in the {Name(employment)}", [
                    TimeForm.Fields("time" + employment.Id),
                    Forms.Hidden("time" + employment.Id, "entry", Forms.NewId()),
                    Forms.Submit("Record time"),
                ], formKey: timeId, enhance: false));

        if (employment.CanChange && employment.Status != WorkStatus.Ended)
            yield return Shell.Drawer(contractId, "Add a contract", ContractForm(employment));

        if (employment.CanChange && employment.Status != WorkStatus.Ended && View.WritableUnits.Count >= 2)
            yield return Shell.Drawer(moveId, "Move to another unit", MoveForm(employment));

        if (employment.CanChange)
            yield return CompactDialog(endId, employment.LastDay is null ? "End this employment?" : "Correct the last day", EndForm(employment)).Attr("role", "alertdialog");
    }

    internal Widget? ContractForm(string employmentId) =>
        View.Employments.FirstOrDefault(e => e.Id == employmentId) is { } employment ? ContractForm(employment) : null;

    internal Widget ContractForm(EmploymentView employment) => Container(key: "contract-form-" + employment.Id, child:
        Forms.Post(new AgreeWorkerContract(Org, View.Worker.Id, employment.Id), $"Add a contract to the {Name(employment)}", [
            Forms.Choice("contract" + employment.Id, "Contract", "type", Enum.GetValues<ContractType>()),
            Forms.Input("contract" + employment.Id, "Weekly hours", "hours", hint: "A casual contract can guarantee 0 hours."),
            Forms.Input("contract" + employment.Id, "First day of these terms", "first-day",
                employment.Contracts.Count == 0 ? employment.FirstDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null, type: InputType.Date),
            Forms.Input("contract" + employment.Id, "Last day, for a fixed term only", "last-day", required: false, type: InputType.Date),
            Forms.Hidden("contract" + employment.Id, "contract", Forms.NewId()),
            Forms.Submit("Add contract"),
        ], formKey: "contract-" + employment.Id));

    internal Widget? MoveForm(string employmentId) =>
        View.Employments.FirstOrDefault(e => e.Id == employmentId) is { } employment ? MoveForm(employment) : null;

    internal Widget MoveForm(EmploymentView employment) => Container(key: "move-form-" + employment.Id, child:
        Forms.Post(new MoveWorkerToUnit(Org, View.Worker.Id, employment.Id), $"Move within the {Name(employment)}", [
            Forms.Units("move" + employment.Id, "New unit", "unit", View.WritableUnits),
            Forms.Input("move" + employment.Id, "First day there", "first-day", type: InputType.Date),
            Forms.Hidden("move" + employment.Id, "assignment", Forms.NewId()),
            Forms.Submit("Move worker"),
        ], formKey: "move-" + employment.Id));

    internal Widget? EndForm(string employmentId) =>
        View.Employments.FirstOrDefault(e => e.Id == employmentId) is { } employment ? EndForm(employment) : null;

    internal Widget EndForm(EmploymentView employment) => Container(key: "end-form-" + employment.Id, child:
        Forms.Post(new EndWorkerEmployment(Org, View.Worker.Id, employment.Id), $"End the {Name(employment)}", [
            Forms.Input("end" + employment.Id, "Last day of the employment", "last-day", employment.LastDay?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), type: InputType.Date,
                hint: "Moves and contracts that are planned for after this day are dropped."),
            Row(mainAxisAlignment: MainAxisAlignment.End, spacing: 8, children: [
                Button("Cancel", variant: ButtonVariant.Outline, command: Command.Close("end-emp-" + employment.Id)),
                SubmitButton(employment.LastDay is null ? "End employment" : "Correct the last day", ButtonVariant.Danger),
            ]).Class("dc-form-actions"),
        ], formKey: "end-emp-" + employment.Id));

    /// <summary>Inline micro-editor for employee number: display + Edit toggle swaps to a compact form right in place.</summary>
    private Widget EmployeeNumber(EmploymentView employment)
    {
        var display = Text(employment.EmployeeNumber is { } number ? $"Employee number: {number}" : "No employee number",
            employment.EmployeeNumber is null ? TextStyle.Muted : null).Class("employee-number");
        if (!employment.CanChange) return display;

        return Container(key: "emp-num-" + employment.Id, child: Column(crossAxisAlignment: CrossAxisAlignment.Start, children: [
            Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 8, children: [
                display,
                new PlainButton(Text(employment.EmployeeNumber is null ? "Set" : "Edit")).Class("ui-btn ui-ghost")
                    .Attr("data-inline-toggle", "open"),
            ]).Attr("data-inline-view", ""),
            Forms.Post(new SetWorkerNumber(Org, View.Worker.Id, employment.EmployerId), $"Set the number for the {Name(employment)}", [
                Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 8, children: [
                    Expanded(TextField(new Signal<string>("num_" + employment.Id), name: "number", placeholder: "Employee number", required: true)
                        .Attr("aria-label", "Employee number")
                        .Attr("value", employment.EmployeeNumber ?? "")),
                    SubmitButton("Save number"),
                    new PlainButton(Text("Cancel")).Class("ui-btn ui-ghost")
                        .Attr("data-inline-toggle", "close"),
                ]).Class("dc-inline-form"),
            ], formKey: "num-" + employment.Id).Attr("hidden", "").Attr("data-inline-form", ""),
        ]).Class("dc-inline-edit").Attr("data-inline-editor", ""));
    }

    internal Widget VaultSection() => Container(key: "worker-vault", child:
        Widgets.Theme(DeydotciTheme.Vault,
            Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
                Row(children: [
                    Expanded(Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
                        Heading(HeadingLevel.H2, "Confidential details", TextStyle.Title),
                        Text("Values stay hidden until you reveal one. Every attempt is audited with your name, purpose, and detail kind.", TextStyle.Muted).Class("dc-section-note"),
                    ]).Class("dc-section-title-group")),
                    Row(children: [
                        View.Held.Count > 0 && View.CanDisclose && View.StepUp is null
                            ? Button("Reveal detail", variant: ButtonVariant.Outline, command: Command.ShowModal(RevealDialog)) : null,
                        !View.CanWrite ? null
                            : Button("Record detail", variant: ButtonVariant.Outline, command: Command.ShowModal(RecordDetailDrawer)),
                    ]).Class("dc-section-actions"),
                ]).Class("dc-vault-head"),
                DataList(Enum.GetValues<DetailKind>(), [
                    new("Detail", kind => Text(Labels.Of(kind))) { Width = ColumnWidth.Flex() },
                    new("Value", kind => View.Held.Contains(kind) ? Text(Mask).Attr("aria-label", "Hidden").Class("masked") : Text("Not recorded", TextStyle.Muted))
                        { Width = ColumnWidth.Flex() },
                ], kind => kind.ToString()),
                Container(key: DisclosedKey),
                VaultStatus(),
            ]).Class("dc-vault")));

    private Widget? VaultStatus()
    {
        if (View.Held.Count == 0) return null;
        if (!View.CanDisclose) return Text("You don't have permission to reveal these details.", TextStyle.Muted);
        if (View.StepUp is { } needed)
            return Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 8, children: [
                Text("Sign in again before you reveal a detail. " + needed.Reason),
                SignInLinks.ToStepUp(needed, Address.Url),
            ]).Class("step-up");
        return null;
    }

    internal Widget RecordDetailForm() => Container(key: "record-detail-form", child:
        Forms.Post(new RecordWorkerDetail(Org, View.Worker.Id), "Record a confidential detail", [
            Forms.Choice("record", "Detail", "category", Enum.GetValues<DetailKind>()),
            Forms.Input("record", "New value", "value"),
            Forms.Submit("Save detail"),
        ], formKey: RecordDetailDrawer));

    private Widget RevealForm() => Forms.Post(new RevealWorkerDetail(Org, View.Worker.Id), "Reveal a confidential detail", [
        Forms.Choice("reveal", "Detail", "category", View.Held),
        Forms.Choice("reveal", "Purpose", "purpose", Enum.GetValues<DisclosureReason>()),
        Forms.Submit("Reveal"),
    ], formKey: RevealDialog);

    /// <summary>Disclosed value shown inside the vault with one-click Copy and DOM-clearing Hide.</summary>
    internal static Widget DisclosedSlot(DiscloseDetail attempt, DisclosedDetail detail) =>
        Container(key: DisclosedKey, child: Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
            Text(Labels.Of(attempt.Kind), TextStyle.Small),
            Text(detail.Value).Class("disclosed"),
            Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 8, children: [
                new PlainButton(Text("Copy")).Class("ui-btn ui-outline").Attr("data-copy", detail.Value),
                new PlainButton(Text("Hide it")).Class("ui-btn ui-ghost")
                    .On("click", new Expr($"document.getElementById('{DisclosedKey}')?.replaceChildren()")),
                Expanded(SizedBox()),
                Text($"Purpose: {Labels.Of(attempt.Purpose)}. Recorded in audit.", TextStyle.Muted),
            ]),
        ]).Class("dc-secret-box"));

    private static string Name(EmploymentView employment) => $"employment with {employment.Employer} from {Day(employment.FirstDay)}";
    private static string Day(DateOnly day) => day.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
    private static string Days(DateOnly first, DateOnly? last) => last is { } end ? $"{Day(first)} to {Day(end)}" : $"From {Day(first)}";
}

/// <summary>Shows one revealed value for non-Datastar requests. The response is never cached.</summary>
public sealed record DisclosedDetailPage(ShowWorker Worker, DiscloseDetail Attempt, DisclosedDetail Detail) : Page
{
    public override string Title => $"{Labels.Of(Attempt.Kind)} · deydotci";

    protected override Widget Scaffold() => Shell.Organisation(
        Detail.Context,
        Area.Workforce,
        [
            Widgets.Theme(DeydotciTheme.Vault,
                Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
                    Text(Labels.Of(Attempt.Kind), TextStyle.Title),
                    Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
                        Text(Detail.Value).Class("disclosed"),
                        Row(spacing: 8, children: [
                            new PlainButton(Text("Copy")).Class("ui-btn ui-outline").Attr("data-copy", Detail.Value),
                            Shell.Go(Worker, "Hide it and go back"),
                        ]),
                    ]).Class("dc-secret-box"),
                    Text($"Purpose: {Labels.Of(Attempt.Purpose)}. This disclosure is in the audit.", TextStyle.Muted),
                ]).Class("dc-vault")),
        ],
        heading: "Confidential detail");
}

/// <summary>Who revealed confidential details, or tried to, within the viewer's audit scope. It never shows a value.</summary>
public sealed record DisclosureAuditPage(DisclosuresView View) : Page
{
    public override string Title => "Disclosure audit · deydotci";

    protected override Widget Scaffold() => Shell.Organisation(
        View.Context,
        Area.Audit,
        [
            View.Rows.Count == 0
                ? Text("There are no attempts that you can see.", TextStyle.Muted)
                : Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 12, children: [
                    Shell.FilterBar("audit-list", "Filter audit by member, worker, detail, or outcome…", "audit-count", $"{View.Rows.Count} shown"),
                    Container(key: "audit-list", child: DataList(View.Rows, [
                        new("Time (UTC)", row => Mono(row.At.UtcDateTime.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture))),
                        new("Member", row => Text(row.Member)),
                        new("Worker", row => Text(row.Worker)),
                        new("Detail", row => Text(Labels.Of(row.Kind))),
                        new("Purpose", row => Text(Labels.Of(row.Purpose))),
                        new("Outcome", row => StatusDot(row.Result == DisclosureResult.Disclosed ? Status.Success : Status.Warning, Labels.Of(row.Result))),
                    ])),
                ]),
            Shell.Pages(View.Paging, page => new ListDisclosures(View.Context.Id, page)),
        ],
        heading: "Disclosure audit",
        subtitle: "Attempts to reveal a confidential detail that you can see, newest first. The audit names the kind of detail and never its value.");
}
