using Deydotci.Web.Live;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Workforce;

/// <summary>
/// The workers that the viewer can read, with a search and a drawer that registers one. It decides which part answers
/// which event. The parts below only draw what they receive.
/// </summary>
public sealed record WorkersPage(ListWorkers Address, WorkersView View) : Page, IOrganisationPage
{
    public const string RegisterDrawer = "register-worker-drawer";

    public override string Title => $"Workforce of {View.Context.Name} · deydotci";
    public OrganisationContext Context => View.Context;
    public Area Area => Area.Workforce;

    private bool CanRegister => View.WritableUnits.Count > 0;

    private WatchWorkers Stream => new(Address.Org, Address.Page, Address.Q);

    protected override Widget Scaffold() => Shell.Content(
        [
            LiveRegion.Of(Stream, Fingerprint.Of(View), [
                Forms.Search(new ListWorkers(Address.Org), "Search workers", "Search name, unit, or employer…", Address.Q),
                Table(),
                !CanRegister ? null : Shell.Drawer(RegisterDrawer, "Register a worker", Form(),
                    "Creates a worker record, first employment, and unit assignment."),
            ]),
        ],
        heading: "Workforce",
        subtitle: "People who work in your units, will start there, or left from there.",
        actions: [
            GoButton(new ExportWorkers(Address.Org), "Export CSV"),
            !CanRegister ? null : Button("Register worker", variant: ButtonVariant.Primary, command: Command.ShowModal(RegisterDrawer)),
        ]);

    /// <summary>
    /// Something that this page shows has changed. The kit's list can't patch one row, so a change to a worker sends the
    /// table, and a change to the form's choices leaves it alone.
    /// </summary>
    internal IEnumerable<LivePart> Changed(WorkersView? before)
    {
        if (before is null || before.Paging.Total != View.Paging.Total || before.Paging.Page != View.Paging.Page
            || !before.Rows.Select(Fingerprint.Of).SequenceEqual(View.Rows.Select(Fingerprint.Of)))
            yield return new(Patch.Widgets(Table()), LivePatches.Room);
        yield return OutdatedForm.Compare(Form().Offer);
    }

    /// <summary>The viewer searched. The page then follows the new search instead of the old one.</summary>
    internal Patch Searched() => Patch.Widgets(Table(), LiveRegion.Opener(Stream, Fingerprint.Of(View)));

    internal RegisterWorkerForm Form() => new(Address, View.WritableUnits, View.Employers, Forms.NewId());

    private WorkerTable Table() => new(Address, View.Rows, View.Paging);
}

internal sealed partial record WorkerTable(ListWorkers Address, IReadOnlyList<WorkerView> Workers, Paging Paging) : Component
{
    public override Key? Key => "workers-table";

    protected override Widget Build() => Shell.Section("Workforce records", [
        Text($"Records you can read: {Paging.Total}", TextStyle.Muted with { Tabular = true }).Class("total"),
        Workers.Count > 0 ? Rows() : Text(string.IsNullOrWhiteSpace(Address.Q) ? "No workforce records in your scope yet." : $"No workers match \"{Address.Q}\".", TextStyle.Muted),
        Shell.Pages(Paging, page => Address with { Page = page }),
    ]);

    private Widget Rows() => DataList(Workers, [
        new("Name", worker => Shell.Open(new ShowWorker(Address.Org, worker.Id), worker.Name)) { Width = ColumnWidth.Flex() },
        new("Units", worker => Text(string.Join(", ", worker.Units))) { Width = ColumnWidth.Flex() },
        new("Employers", worker => Text(string.Join(", ", worker.Employers))) { Width = ColumnWidth.Flex() },
        new("Status", worker => Shell.Dot(worker.Status)),
    ], worker => worker.Id);
}

/// <summary>Registers a worker. <paramref name="Worker"/> is the ID that the new record gets, so a second submission finds the first.</summary>
internal sealed partial record RegisterWorkerForm(ListWorkers Address, IReadOnlyList<UnitView> Units, IReadOnlyList<EmployerView> Employers, string Worker) : Component
{
    public override Key? Key => "register-worker-form";

    public IEnumerable<ChoiceOption> Offer => [.. Forms.Options(Units), .. Forms.Options(Employers)];

    protected override Widget Build() => Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 16, children: [
        OutdatedForm.For(Offer, "The units or employers that you can choose have changed. Reload the page before you register a worker.", Address),
        Employers.Count == 0
            ? Text("This organisation has no employer yet. An administrator of the whole organisation adds one on the overview page.")
            : Forms.Post(new RegisterWorker(Address.Org), "Register a worker", [
                Forms.Input("worker", "Name", "name"),
                Forms.Employers("worker", Employers),
                Forms.Units("worker", "Unit", "unit", Units),
                Forms.Input<DateOnly>("worker", "First day", "first-day", null),
                HiddenInput("worker", Worker),
                Forms.Submit("Register worker"),
            ], formKey: WorkersPage.RegisterDrawer),
    ]);
}
