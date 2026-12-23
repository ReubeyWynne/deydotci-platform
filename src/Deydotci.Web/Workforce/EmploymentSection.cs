using System.Globalization;
using Deydotci.Theme;
using Deydotci.Web.Client;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Workforce;

/// <summary>One employment with its units and contracts. The buttons open the dialogs of <see cref="EmploymentDialogs"/>.</summary>
internal sealed partial record EmploymentSection(ShowWorker Worker, EmploymentView Employment, bool CanMove) : Component
{
    protected override Widget Build() => Shell.Section($"Employment with {Employment.Employer}", [
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
            Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 12, children: [
                Expanded(Text(Days(Employment.FirstDay, Employment.LastDay))),
                Shell.Dot(Employment.Status),
            ]),
            new EmployeeNumber(Worker, Employment),
            DataList(Employment.Assignments, [
                new("Unit", assignment => Text(assignment.UnitName)) { Width = ColumnWidth.Flex() },
                new("Days", assignment => Text(Days(assignment.FirstDay, assignment.LastDay))) { Width = ColumnWidth.Flex() },
            ]),
            Employment.Contracts.Count == 0 ? Text("No contract recorded", TextStyle.Muted) : Contracts(),
            Row(children: [
                Employment.CanRecordTime ? Opens("Record time", EmploymentDialogs.Time(Employment.Id)) : null,
                Employment.CanPlan() ? Opens("Add contract", EmploymentDialogs.Contracts(Employment.Id)) : null,
                Employment.CanPlan() && CanMove ? Opens("Move unit", EmploymentDialogs.Move(Employment.Id)) : null,
                Employment.CanChange ? Opens(Employment.LastDay is null ? "End employment" : "Correct last day", EmploymentDialogs.End(Employment.Id), ButtonVariant.Ghost) : null,
            ]).Class("dc-action-strip"),
        ]).Class("dc-employment"),
    ]);

    private Widget Contracts() => DataList(Employment.Contracts, [
        new("Contract", contract => Text(Labels.Of(contract.Type))) { Width = ColumnWidth.Flex() },
        new("Weekly hours", contract => Tabular(contract.WeeklyHours.ToString("0.##", CultureInfo.InvariantCulture))),
        new("Days", contract => Text(Days(contract.FirstDay, contract.LastDay))) { Width = ColumnWidth.Flex() },
        new("Status", contract => Shell.Dot(contract.Status)),
    ]).Class("contracts");

    private static Widget Opens(string label, string dialog, ButtonVariant variant = ButtonVariant.Outline) =>
        Button(label, variant: variant, command: Command.ShowModal(dialog));

    private static string Days(DateOnly first, DateOnly? last) => last is { } end ? $"{Employments.Day(first)} to {Employments.Day(end)}" : $"From {Employments.Day(first)}";
}

/// <summary>The employee number, with a small form that takes its place while someone edits it.</summary>
internal sealed partial record EmployeeNumber(ShowWorker Worker, EmploymentView Employment) : Component
{
    public override Key? Key => "emp-num-" + Employment.Id;

    protected override Widget Build() => Container(child: Employment.CanChange ? Editor() : Display());

    private Widget Display() => Employment.EmployeeNumber is { } number
        ? Text($"Employee number: {number}").Class("employee-number")
        : Text("No employee number", TextStyle.Muted).Class("employee-number");

    private Widget Editor() => Column(crossAxisAlignment: CrossAxisAlignment.Start, children: [
        Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 8, children: [
            Display(),
            Toggle(Employment.EmployeeNumber is null ? "Set" : "Edit", "open"),
        ]).Attr("data-inline-view", ""),
        Forms.Post(new SetWorkerNumber(Worker.Org, Worker.Worker, Employment.EmployerId), $"Set the number for the {Employment.Name()}", [
            Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 8, children: [
                Expanded(TextField(new Signal<string>("num_" + Employment.Id), name: "number", placeholder: "Employee number", required: true)
                    .Attr("aria-label", "Employee number").Attr("value", Employment.EmployeeNumber ?? "")),
                SubmitButton("Save number"),
                Toggle("Cancel", "close"),
            ]).Class("dc-inline-form"),
        ], formKey: "num-" + Employment.Id).Attr("hidden", "").Attr("data-inline-form", ""),
    ]).Class("dc-inline-edit").Attr("data-inline-editor", "");

    private static Widget Toggle(string label, string action) => new PlainButton(Text(label)).Class("ui-btn ui-ghost").Attr("data-inline-toggle", action);
}

/// <summary>What the section and the dialogs of an employment both need.</summary>
internal static class Employments
{
    /// <summary>Nobody can plan a move or a contract for an employment that has ended.</summary>
    public static bool CanPlan(this EmploymentView employment) => employment.CanChange && employment.Status != WorkStatus.Ended;

    /// <summary>Tells the employments of one worker apart in the names of their forms.</summary>
    public static string Name(this EmploymentView employment) => $"employment with {employment.Employer} from {Day(employment.FirstDay)}";

    public static string Day(DateOnly day) => day.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
}
