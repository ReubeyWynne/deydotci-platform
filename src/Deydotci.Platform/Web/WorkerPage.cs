using Deydotci.Platform.Identity;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Workforce;
using Hyper;
using static Hyper.Widgets;

namespace Deydotci.Platform.Web;

internal static class DetailLabels
{
    public static string Of(DetailCategory category) => category switch
    {
        DetailCategory.HomeAddress => "Home address",
        DetailCategory.BankAccount => "Bank account",
        DetailCategory.NationalId => "National ID number",
        _ => category.ToString(),
    };

    public static string Of(DisclosurePurpose purpose) => purpose switch
    {
        DisclosurePurpose.Payroll => "Run payroll",
        DisclosurePurpose.IdentityCheck => "Check the worker's identity",
        DisclosurePurpose.EmergencyContact => "Contact the worker in an emergency",
        DisclosurePurpose.WorkerRequest => "Answer the worker's own request",
        _ => purpose.ToString(),
    };

    public static string Of(DisclosureOutcome outcome) => outcome switch
    {
        DisclosureOutcome.Disclosed => "Revealed",
        DisclosureOutcome.AccessDenied => "Refused: no permission",
        DisclosureOutcome.StepUpRequired => "Refused: no recent sign-in",
        DisclosureOutcome.NothingRecorded => "Nothing recorded",
        _ => outcome.ToString(),
    };
}

/// <summary>
/// One worker. Confidential details are always masked here. The page offers to reveal one only when the member may do
/// that and has signed in recently, and otherwise says what is missing.
/// </summary>
public sealed record WorkerPageView(string OrganisationPath, string SignedInAs, WorkerDetail Detail, IdentityProvider[] LinkedProviders) : Page
{
    public override string Title => $"{Detail.Row.Name} · deydotci";

    private string Path => $"{OrganisationPath}/workers/{Detail.Row.Worker}";

    protected override Widget Scaffold() => Shell.Frame(SignedInAs, [
        Link(OrganisationPath, Text("Back to the organisation"), navigation: LinkNavigation.Document),
        Shell.Section(Detail.Row.Name, [
            Text($"Unit: {Detail.Row.UnitName}"),
            Text($"Access: {Detail.Explanation}").Class("muted"),
        ]),
        Shell.Section("Confidential details", [
            RawTable([Text("Detail"), Text("Value")],
                [.. Enum.GetValues<DetailCategory>().Select(category => (IReadOnlyList<Widget?>)[
                    Text(DetailLabels.Of(category)),
                    Detail.Held.Contains(category) ? Text(Sensitive.Mask).Attr("aria-label", "Hidden").Class("masked") : Text("Not recorded").Class("muted"),
                ])],
                caption: "Confidential details").Class("table"),
            Reveal(),
            !Detail.CanRecord ? null : Forms.Form($"{Path}/details", [
                Forms.Choice("record", "Detail", "category", Options(Enum.GetValues<DetailCategory>())),
                Forms.Field("record", "New value", "value"),
                Forms.Submit("Save detail"),
            ], "Record a confidential detail"),
        ], "Values stay hidden until you reveal one. Every attempt is recorded with your name, the purpose and the kind of detail."),
    ]);

    private Widget? Reveal()
    {
        if (Detail.Held.Length == 0) return null;
        if (!Detail.CanDisclose) return Text("You don't have permission to reveal these details.").Class("muted");
        if (Detail.StepUp is { } needed)
            return Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 8, children: [
                Text("Sign in again before you reveal a detail. " + needed.Reason),
                StepUpLinks.For(needed, LinkedProviders, Path),
            ]).Class("step-up");
        return Forms.Form($"{Path}/disclosures", [
            Forms.Choice("reveal", "Detail", "category", Options(Detail.Held)),
            Forms.Choice("reveal", "Purpose", "purpose", [.. Enum.GetValues<DisclosurePurpose>().Select(p => new ChoiceOption(p.ToString(), DetailLabels.Of(p)))]),
            Forms.Submit("Reveal"),
        ], "Reveal a confidential detail");
    }

    private static ChoiceOption[] Options(IEnumerable<DetailCategory> categories) =>
        [.. categories.Select(category => new ChoiceOption(category.ToString(), DetailLabels.Of(category)))];
}

/// <summary>Shows one revealed value. The response is never cached, and leaving the page hides the value again.</summary>
public sealed record DisclosedDetailPage(string WorkerPath, string SignedInAs, DetailCategory Category, DisclosurePurpose Purpose, Sensitive Value) : Page
{
    public override string Title => $"{DetailLabels.Of(Category)} · deydotci";

    protected override Widget Scaffold() => Shell.Frame(SignedInAs, [
        Shell.Section(DetailLabels.Of(Category), [
            Text(Value.Reveal()).Class("disclosed"),
            Text($"Purpose: {DetailLabels.Of(Purpose)}. This disclosure is in the audit.").Class("muted"),
            Link(WorkerPath, Text("Hide it and go back"), navigation: LinkNavigation.Document),
        ]),
    ]);
}

/// <summary>Who revealed confidential details, or tried to, within the viewer's audit scope. It never shows a value.</summary>
public sealed record DisclosureAuditPage(string OrganisationPath, string SignedInAs, DisclosurePage Audit) : Page
{
    public override string Title => "Disclosure audit · deydotci";

    private string Path => $"{OrganisationPath}/disclosures";

    protected override Widget Scaffold() => Shell.Frame(SignedInAs, [
        Link(OrganisationPath, Text("Back to the organisation"), navigation: LinkNavigation.Document),
        Shell.Section("Disclosure audit", [
            Text($"Attempts that you can see: {Audit.Total}").Class("total"),
            Audit.Rows.Length == 0 ? null : RawTable(
                [Text("Time (UTC)"), Text("Member"), Text("Worker"), Text("Detail"), Text("Purpose"), Text("Outcome")],
                [.. Audit.Rows.Select(row => (IReadOnlyList<Widget?>)[
                    Text(row.At.UtcDateTime.ToString("d MMM yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture)),
                    Text(row.Actor), Text(row.Worker), Text(DetailLabels.Of(row.Category)), Text(DetailLabels.Of(row.Purpose)), Text(DetailLabels.Of(row.Outcome)),
                ])],
                caption: "Attempts to reveal confidential details, newest first").Class("table"),
            Row(spacing: 12, crossAxisAlignment: CrossAxisAlignment.Center, children: [
                Audit.Page > 1 ? Link($"{Path}?page={Audit.Page - 1}", Text("Previous"), navigation: LinkNavigation.Document) : null,
                Text($"Page {Audit.Page} of {Audit.PageCount}").Class("muted"),
                Audit.Page < Audit.PageCount ? Link($"{Path}?page={Audit.Page + 1}", Text("Next"), navigation: LinkNavigation.Document) : null,
            ]),
        ], "The audit names the kind of detail and never its value."),
    ]);
}
