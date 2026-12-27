using Deydotci.Web.Client;
using Deydotci.Web.Ui;
using Deydotci.Web.Workforce;

namespace Deydotci.Web.Attendance;

/// <summary>
/// One entry, what the viewer may do with it, and its history. It decides what a change patches. The parts only draw what
/// they receive.
/// </summary>
public sealed record TimeEntryPage(TimeDetailView View) : Page, IOrganisationPage
{
    public override string Title => $"Time of {View.Entry.Worker} · deydotci";
    public OrganisationContext Context => View.Context;
    public Area Area => Area.Attendance;

    private TimeEntryView Entry => View.Entry;

    private ShowTime Address => new(View.Context.Id, Entry.WorkerId, Entry.Id);

    protected override Widget Scaffold() => Shell.Content(
        [Detail()],
        heading: $"{Entry.Worker}, {TimeText.LongDay(Entry.Worked.Day)}",
        breadcrumb: Go(new ListTime(Address.Org, Entry.Worked.Day), "Back to the week"),
        actions: [
            GoButton(new ShowWorker(Address.Org, Entry.WorkerId), "Open worker"),
        ],
        overlays: [
            !Entry.CanChange ? null : Shell.Drawer(CorrectTimeForm.Drawer, "Correct this time", Correction()),
            !Entry.CanChange ? null : CompactDialog(VoidTimeForm.Dialog, "Void this time", Voiding()).Attr("role", "alertdialog"),
        ]);

    /// <summary>
    /// The entry was corrected, approved or voided. Each of these raises its revision, which both forms send. The patch leaves
    /// the drawer and the dialog around the forms alone.
    /// </summary>
    internal Patch Changed() => Patch.Widgets(Detail(), Correction(), Voiding());

    private TimeEntryDetail Detail() => new(Address, Entry, View.Employer, View.Changes);

    private CorrectTimeForm Correction() => new(Address, Entry);

    private VoidTimeForm Voiding() => new(Address, Entry);
}
