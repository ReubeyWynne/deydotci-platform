using System.Globalization;
using Deydotci.Web.Attendance;
using Deydotci.Web.Client;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Workforce;

/// <summary>
/// The dialogs that one employment can open. They are outside its section, so that a patch of the section leaves them alone.
/// <paramref name="Entry"/>, <paramref name="Contract"/> and <paramref name="Assignment"/> are the IDs that new records get,
/// so a second submission finds the first.
/// </summary>
internal sealed partial record EmploymentDialogs(ShowWorker Worker, string Name, EmploymentView Employment, IReadOnlyList<UnitView> Units, bool CanMove,
    string Entry, string Contract, string Assignment) : Component
{
    public static string Time(string employment) => "time-" + employment;

    public static string Contracts(string employment) => "contract-" + employment;

    public static string Move(string employment) => "move-" + employment;

    public static string End(string employment) => "end-emp-" + employment;

    protected override Widget Build() => Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
        Employment.CanRecordTime ? RecordTime() : null,
        Employment.CanPlan() ? Shell.Drawer(Contracts(Employment.Id), "Add a contract", ContractForm()) : null,
        Employment.CanPlan() && CanMove ? Shell.Drawer(Move(Employment.Id), "Move to another unit", MoveForm()) : null,
        Employment.CanChange ? Ending() : null,
    ]);

    private Widget RecordTime() => Dialog(Time(Employment.Id), $"Record time for {Name}",
        Forms.Post(new RecordWorkedTime(Worker.Org, Worker.Worker, Employment.Id), $"Record time in the {Employment.Name()}", [
            TimeForm.Fields("time" + Employment.Id),
            Forms.Hidden("time" + Employment.Id, "entry", Entry),
            Forms.Submit("Record time"),
        ], formKey: Time(Employment.Id), enhance: false));

    private Widget ContractForm() => Forms.Post(new AgreeWorkerContract(Worker.Org, Worker.Worker, Employment.Id), $"Add a contract to the {Employment.Name()}", [
        Forms.Choice("contract" + Employment.Id, "Contract", "type", Enum.GetValues<ContractType>()),
        Forms.Input("contract" + Employment.Id, "Weekly hours", "hours", hint: "A casual contract can guarantee 0 hours."),
        Forms.Input("contract" + Employment.Id, "First day of these terms", "first-day", Employment.Contracts.Count == 0 ? Iso(Employment.FirstDay) : null, type: InputType.Date),
        Forms.Input("contract" + Employment.Id, "Last day, for a fixed term only", "last-day", required: false, type: InputType.Date),
        Forms.Hidden("contract" + Employment.Id, "contract", Contract),
        Forms.Submit("Add contract"),
    ], formKey: Contracts(Employment.Id));

    private Widget MoveForm() => Forms.Post(new MoveWorkerToUnit(Worker.Org, Worker.Worker, Employment.Id), $"Move within the {Employment.Name()}", [
        Forms.Units("move" + Employment.Id, "New unit", "unit", Units),
        Forms.Input("move" + Employment.Id, "First day there", "first-day", type: InputType.Date),
        Forms.Hidden("move" + Employment.Id, "assignment", Assignment),
        Forms.Submit("Move worker"),
    ], formKey: Move(Employment.Id));

    private Widget Ending() => CompactDialog(End(Employment.Id), Employment.LastDay is null ? "End this employment?" : "Correct the last day",
        Forms.Post(new EndWorkerEmployment(Worker.Org, Worker.Worker, Employment.Id), $"End the {Employment.Name()}", [
            Forms.Input("end" + Employment.Id, "Last day of the employment", "last-day", Employment.LastDay is { } last ? Iso(last) : null, type: InputType.Date,
                hint: "Moves and contracts that are planned for after this day are dropped."),
            Row(mainAxisAlignment: MainAxisAlignment.End, spacing: 8, children: [
                Button("Cancel", variant: ButtonVariant.Outline, command: Command.Close(End(Employment.Id))),
                SubmitButton(Employment.LastDay is null ? "End employment" : "Correct the last day", ButtonVariant.Danger),
            ]).Class("dc-form-actions"),
        ], formKey: End(Employment.Id))).Attr("role", "alertdialog").StaysOpen();

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>Starts a second job, or a return to an earlier employer. <paramref name="Employment"/> is the ID that the new record gets.</summary>
internal sealed partial record StartEmploymentDrawer(ShowWorker Worker, IReadOnlyList<EmployerView> Employers, IReadOnlyList<UnitView> Units, string Employment) : Component
{
    public const string Id = "start-employment-drawer";

    protected override Widget Build() => Shell.Drawer(Id, "Start another employment",
        Forms.Post(new StartWorkerEmployment(Worker.Org, Worker.Worker), "Start another employment", [
            Forms.Employers("employment", Employers),
            Forms.Units("employment", "Unit", "unit", Units),
            Forms.Input("employment", "First day", "first-day", type: InputType.Date),
            Forms.Hidden("employment", "employment", Employment),
            Forms.Submit("Start employment"),
        ], formKey: Id),
        "For a second job, or a return to an earlier employer. The other employments stay as they are.");
}
