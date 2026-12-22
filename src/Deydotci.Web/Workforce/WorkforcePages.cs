using System.Globalization;
using Deydotci.Web.SignIn;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Workforce;

/// <summary>The workers that the viewer can read, and the form that registers one.</summary>
public sealed record WorkersPage(WorkersView View) : Page
{
    public override string Title => $"Workforce of {View.Context.Name} · deydotci";

    private string Org => View.Context.Id;

    protected override Widget Scaffold() => Shell.Organisation(View.Context, Area.Workforce, [
        Shell.Section("Workforce records", [
            Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 12, children: [
                Expanded(Text($"Records you can read: {View.Paging.Total}").Class("total")),
                Shell.Go(new ExportWorkers(Org), "Export CSV"),
            ]),
            View.Rows.Length == 0 ? null : DataList(View.Rows, [
                new("Name", worker => Shell.Go(new ShowWorker(Org, worker.Id), worker.Name)) { Width = ColumnWidth.Flex() },
                new("Unit", worker => Text(worker.UnitName)) { Width = ColumnWidth.Flex() },
            ], worker => worker.Id),
            Shell.Pages(View.Paging, page => new ListWorkers(Org, page)),
        ], "Placeholder records. They prove that lists, totals and exports apply your scope."),
        View.WritableUnits.Length == 0 ? null : Shell.Section("Register a worker", [
            Forms.Post(new RegisterWorker(Org), "Register a worker", [
                Forms.Units("worker", "Unit", "unit", View.WritableUnits),
                Forms.Input("worker", "Name", "name"),
                Forms.Hidden("worker", "worker", Forms.NewId()),
                Forms.Submit("Register worker"),
            ]),
        ]),
    ]);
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
        Shell.Section(View.Worker.Name, [
            Text($"Unit: {View.Worker.UnitName}"),
            Text($"Access: {View.Access}", TextStyle.Muted),
        ]),
        Shell.Section("Confidential details", [
            DataList(Enum.GetValues<DetailKind>(), [
                new("Detail", kind => Text(Labels.Of(kind))) { Width = ColumnWidth.Flex() },
                new("Value", kind => View.Held.Contains(kind) ? Text(Mask).Attr("aria-label", "Hidden").Class("masked") : Text("Not recorded", TextStyle.Muted))
                    { Width = ColumnWidth.Flex() },
            ], kind => kind.ToString()),
            Reveal(),
            !View.CanRecord ? null : Forms.Post(new RecordWorkerDetail(Org, View.Worker.Id), "Record a confidential detail", [
                Forms.Choice("record", "Detail", "category", Enum.GetValues<DetailKind>()),
                Forms.Input("record", "New value", "value"),
                Forms.Submit("Save detail"),
            ]),
        ], "Values stay hidden until you reveal one. Every attempt is recorded with your name, the purpose and the kind of detail."),
    ]);

    private Widget? Reveal()
    {
        if (View.Held.Length == 0) return null;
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
    ]);
}

/// <summary>Who revealed confidential details, or tried to, within the viewer's audit scope. It never shows a value.</summary>
public sealed record DisclosureAuditPage(DisclosuresView View) : Page
{
    public override string Title => "Disclosure audit · deydotci";

    protected override Widget Scaffold() => Shell.Organisation(View.Context, Area.Audit, [
        Shell.Section("Disclosure audit", [
            Text($"Attempts that you can see: {View.Paging.Total}").Class("total"),
            View.Rows.Length == 0 ? null : DataList(View.Rows, [
                new("Time (UTC)", row => Tabular(row.At.UtcDateTime.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture))),
                new("Member", row => Text(row.Member)),
                new("Worker", row => Text(row.Worker)),
                new("Detail", row => Text(Labels.Of(row.Kind))),
                new("Purpose", row => Text(Labels.Of(row.Purpose))),
                new("Outcome", row => Text(Labels.Of(row.Result))),
            ]),
            Shell.Pages(View.Paging, page => new ListDisclosures(View.Context.Id, page)),
        ], "Newest first. The audit names the kind of detail and never its value."),
    ]);
}
