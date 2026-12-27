using Deydotci.Web.Client;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Attendance;

/// <summary>Corrects an entry. It is empty when the viewer can't change the entry.</summary>
internal sealed partial record CorrectTimeForm(ShowTime Address, TimeEntryView Entry) : Component
{
    /// <summary>The drawer around the form.</summary>
    public const string Drawer = "correct-time";

    public override Key? Key => "correct-time-form";

    protected override Widget Build() => Container(child: Entry.CanChange ? Form() : null);

    private Widget Form() => Forms.Post(new CorrectWorkedTime(Address.Org, Address.Worker, Address.Entry), "Correct this time", [
        TimeForm.Fields("correct", Entry.Worked),
        Forms.Choice("correct", "Reason", "reason", Enum.GetValues<TimeCorrection>()),
        TimeForm.Revision(Entry),
        Entry.Status == TimeState.Approved ? Text("The corrected time needs approval again.", TextStyle.Muted) : null,
        Forms.Submit("Save correction"),
    ], formKey: Drawer);
}

/// <summary>Voids an entry. It is empty when the viewer can't change the entry.</summary>
internal sealed partial record VoidTimeForm(ShowTime Address, TimeEntryView Entry) : Component
{
    /// <summary>The dialog around the form.</summary>
    public const string Dialog = "void-time";

    public override Key? Key => "void-time-form";

    protected override Widget Build() => Container(child: Entry.CanChange ? Form() : null);

    private Widget Form() => Forms.Post(new VoidWorkedTime(Address.Org, Address.Worker, Address.Entry), "Void this time", [
        Text("Voided time never counts again. If it was worked after all, record it again."),
        Forms.Choice("void", "Reason", "reason", Enum.GetValues<TimeVoiding>()),
        TimeForm.Revision(Entry),
        Row(mainAxisAlignment: MainAxisAlignment.End, spacing: 8, children: [
            Button("Cancel", variant: ButtonVariant.Outline, command: Command.Close(Dialog)).Attr("autofocus"),
            SubmitButton("Void time", ButtonVariant.Danger),
        ]),
    ], formKey: Dialog);
}
