using Deydotci.Web.Client;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Workforce;

/// <summary>
/// One worker's employments and confidential details. It decides which part answers which event. The parts only draw what
/// they receive.
/// </summary>
public sealed record WorkerDetailPage(WorkerDetailView View) : Page, IOrganisationPage
{
    public override string Title => $"{View.Worker.Name} · deydotci";
    public OrganisationContext Context => View.Context;
    public Area Area => Area.Workforce;

    private ShowWorker Address => new(View.Context.Id, View.Worker.Id);

    private bool CanStart => View.WritableUnits.Count > 0 && View.Employers.Count > 0;

    protected override Widget Scaffold() => Shell.Content(
        [Employments(), Vault(), EmploymentDialogs(), VaultDialogs()],
        heading: View.Worker.Name,
        subtitle: Summary,
        breadcrumb: Row(children: [
            Shell.Go(new ListWorkers(Address.Org), "Workforce"),
            Text("/").Class("dc-crumb-slash").Attr("aria-hidden", "true"),
            Text(View.Worker.Name),
        ]).Class("dc-breadcrumb"),
        actions: [
            CanStart ? Button("Start employment", variant: ButtonVariant.Outline, command: Command.ShowModal(StartEmploymentDrawer.Id)) : null,
        ]);

    /// <summary>
    /// An employment started, moved, ended or got a contract or number. Each of these can change the units, the actions and
    /// every form, so all of them are drawn again.
    /// </summary>
    internal Patch EmploymentsChanged() => Patch.Widgets(Shell.Subtitle(Summary), Employments(), EmploymentDialogs());

    /// <summary>A detail was recorded. The first one also makes it possible to reveal something.</summary>
    internal Patch DetailsChanged() => Patch.Widgets(Vault(), VaultDialogs());

    private string Summary => $"{(View.Worker.Units.Count == 1 ? "Unit" : "Units")}: {string.Join(", ", View.Worker.Units)} · Access: {View.Access}";

    private Widget Employments() => Column(key: "worker-employments", crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 32, children: [
        .. View.Employments.Select(employment => new EmploymentSection(Address, employment, CanMove)),
    ]);

    private Widget EmploymentDialogs() => Column(key: "worker-employment-dialogs", crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
        CanStart ? new StartEmploymentDrawer(Address, View.Employers, View.WritableUnits, Forms.NewId()) : null,
        .. View.Employments.Select(employment => new EmploymentDialogs(Address, View.Worker.Name, employment, View.WritableUnits, CanMove,
            Entry: Forms.NewId(), Contract: Forms.NewId(), Assignment: Forms.NewId())),
    ]);

    private bool CanMove => View.WritableUnits.Count > 1;

    private DetailVault Vault() => new(Address, View.Held, View.CanWrite, View.CanDisclose, View.StepUp);

    private DetailDialogs VaultDialogs() => new(Address, View.Held, View.CanWrite, View.CanDisclose && View.StepUp is null);
}
