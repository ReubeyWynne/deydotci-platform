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
            LiveRegion.Of(Stream, [
                new WorkerSearch(Address),
                Table(),
                !CanRegister ? null : Shell.Drawer(RegisterDrawer, "Register a worker", Form(),
                    "Creates a worker record, first employment, and unit assignment."),
            ]),
        ],
        heading: "Workforce",
        subtitle: "People who work in your units, will start there, or left from there.",
        actions: [
            Shell.Go(new ExportWorkers(Address.Org), "Export CSV", "ui-btn ui-outline"),
            !CanRegister ? null : Button("Register worker", variant: ButtonVariant.Primary, command: Command.ShowModal(RegisterDrawer)),
        ]);

    /// <summary>Something that this page shows has changed.</summary>
    internal Patch Changed() => Patch.Widgets(Table()) + OutdatedForm.Compare(Form().Offer);

    /// <summary>The viewer searched. The page then follows the new search instead of the old one.</summary>
    internal Patch Searched() => Patch.Widgets(Table(), LiveRegion.Opener(Stream));

    internal RegisterWorkerForm Form() => new(Address, View.WritableUnits, View.Employers, Forms.NewId());

    private WorkerTable Table() => new(Address, View.Rows, View.Paging);
}

/// <summary>Searches while the person types. Without script, it is a form with a button.</summary>
internal sealed partial record WorkerSearch(ListWorkers Address) : Component
{
    private static readonly Signal<string> Text = new("workers_q");

    protected override Widget Build()
    {
        var search = new ListWorkers(Address.Org);
        return Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 8, tag: SemanticTag.Form, children: [
            Expanded(TextField(Text, type: InputType.Search, name: "q", placeholder: "Search name, unit, or employer…").Class("dc-filter-input")
                .Attr("aria-label", "Search workers").Attr("value", Address.Q ?? "")
                .On("input__debounce.200ms", Submit(search))),
            SubmitButton("Search", ButtonVariant.Outline),
        ]).Class("dc-filter-bar").Attr("method", "get").Attr("action", search.Url).Attr("aria-label", "Search workers")
            .On("submit__prevent", Submit(search));
    }
}

internal sealed partial record WorkerTable(ListWorkers Address, IReadOnlyList<WorkerView> Workers, Paging Paging) : Component
{
    public override Key? Key => "workers-table";

    protected override Widget Build() => Shell.Section("Workforce records", [
        Text($"Records you can read: {Paging.Total}", TextStyle.Muted).Class("total dc-num"),
        Workers.Count > 0 ? Rows() : Text(string.IsNullOrWhiteSpace(Address.Q) ? "No workforce records in your scope yet." : $"No workers match \"{Address.Q}\".", TextStyle.Muted),
        Shell.Pages(Paging, page => Address with { Page = page }),
    ]);

    private Widget Rows() => DataList(Workers, [
        new("Name", worker => Shell.Go(new ShowWorker(Address.Org, worker.Id), worker.Name, "dc-plain-link entry-name")) { Width = ColumnWidth.Flex() },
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
                Forms.Input("worker", "First day", "first-day", type: InputType.Date),
                Forms.Hidden("worker", "worker", Worker),
                Forms.Submit("Register worker"),
            ], formKey: WorkersPage.RegisterDrawer),
    ]);
}
