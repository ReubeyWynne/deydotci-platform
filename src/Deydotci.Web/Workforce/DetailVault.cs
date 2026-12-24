using Deydotci.Theme;
using Deydotci.Web.Client;
using Deydotci.Web.SignIn;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Workforce;

/// <summary>The confidential details of a worker, all hidden. The buttons open the dialogs of <see cref="DetailDialogs"/>.</summary>
internal sealed partial record DetailVault(ShowWorker Worker, IReadOnlyList<DetailKind> Held, bool CanWrite, bool CanDisclose, SignInNeeded? StepUp) : Component
{
    public override Key? Key => "worker-vault";

    protected override Widget Build() => Container(child: Widgets.Theme(DeydotciTheme.Vault,
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
            Row(children: [
                Expanded(Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
                    Heading(HeadingLevel.H2, "Confidential details", TextStyle.Title),
                    Text("Values stay hidden until you reveal one. Every attempt is audited with your name, purpose, and detail kind.", TextStyle.Muted).Class("dc-section-note"),
                ]).Class("dc-section-title-group")),
                Row(children: [
                    Held.Count > 0 && CanDisclose && StepUp is null
                        ? Button("Reveal detail", variant: ButtonVariant.Outline, command: Command.ShowModal(DetailDialogs.Reveal)) : null,
                    CanWrite ? Button("Record detail", variant: ButtonVariant.Outline, command: Command.ShowModal(DetailDialogs.Record)) : null,
                ]).Class("dc-section-actions"),
            ]).Class("dc-vault-head"),
            DataList(Enum.GetValues<DetailKind>(), [
                new("Detail", kind => Text(Labels.Of(kind))) { Width = ColumnWidth.Flex() },
                new("Value", kind => Held.Contains(kind) ? Text("••••••").Attr("aria-label", "Hidden").Class("masked") : Text("Not recorded", TextStyle.Muted))
                    { Width = ColumnWidth.Flex() },
            ], kind => kind.ToString()),
            Container(key: DisclosedValue.Id),
            Held.Count == 0 ? null
                : !CanDisclose ? Text("You don't have permission to reveal these details.", TextStyle.Muted)
                : StepUp is { } needed ? SignInAgain(needed) : null,
        ]).Class("dc-vault")));

    private Widget SignInAgain(SignInNeeded needed) => Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 8, children: [
        Text("Sign in again before you reveal a detail. " + needed.Reason),
        SignInLinks.ToStepUp(needed, Worker.Url),
    ]).Class("step-up");
}

/// <summary>Records a detail, or reveals one of those that the worker already has.</summary>
internal sealed partial record DetailDialogs(ShowWorker Worker, IReadOnlyList<DetailKind> Held, bool CanWrite, bool CanReveal) : Component
{
    public const string Record = "record-detail-drawer", Reveal = "reveal-detail-dialog";

    public override Key? Key => "worker-detail-dialogs";

    protected override Widget Build() => Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
        CanWrite ? Shell.Drawer(Record, "Record a detail", RecordForm(), "Confidential details are encrypted at rest and stay hidden until revealed.") : null,
        CanReveal && Held.Count > 0 ? CompactDialog(Reveal, "Reveal a confidential detail", RevealForm()).StaysOpen() : null,
    ]);

    private Widget RecordForm() => Forms.Post(new RecordWorkerDetail(Worker.Org, Worker.Worker), "Record a confidential detail", [
        Forms.Choice("record", "Detail", "category", Enum.GetValues<DetailKind>()),
        Forms.Confidential("record", "New value", "value"),
        Forms.Submit("Save detail"),
    ], formKey: Record);

    private Widget RevealForm() => Forms.Post(new RevealWorkerDetail(Worker.Org, Worker.Worker), "Reveal a confidential detail", [
        Forms.Choice("reveal", "Detail", "category", Held),
        Forms.Choice("reveal", "Purpose", "purpose", Enum.GetValues<DisclosureReason>()),
        Forms.Submit("Reveal"),
    ], formKey: Reveal);
}
