using Deydotci.Theme;
using Deydotci.Web.Client;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Workforce;

/// <summary>One revealed value inside the vault. Hiding it removes it from the page.</summary>
internal sealed partial record DisclosedValue(DiscloseDetail Attempt, DisclosedDetail Detail) : Component
{
    public const string Id = "disclosed-slot";

    public override Key? Key => Id;

    protected override Widget Build() => Container(child: Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
        Text(Labels.Of(Attempt.Kind), TextStyle.Small),
        Text(Detail.Value).Class("disclosed"),
        Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 8, children: [
            new PlainButton(Text("Copy")).Class("ui-btn ui-outline").Attr("data-copy", Detail.Value),
            new PlainButton(Text("Hide it")).Class("ui-btn ui-ghost").On("click", new Expr($"document.getElementById('{Id}')?.replaceChildren()")),
            Expanded(SizedBox()),
            Text($"Purpose: {Labels.Of(Attempt.Purpose)}. Recorded in audit.", TextStyle.Muted),
        ]),
    ]).Class("dc-secret-box"));
}

/// <summary>Shows one revealed value for non-Datastar requests. The response is never cached.</summary>
public sealed record DisclosedDetailPage(ShowWorker Worker, DiscloseDetail Attempt, DisclosedDetail Detail) : Page, IOrganisationPage
{
    public override string Title => $"{Labels.Of(Attempt.Kind)} · deydotci";
    public OrganisationContext Context => Detail.Context;
    public Area Area => Area.Workforce;

    protected override Widget Scaffold() => Shell.Content(
        [
            Widgets.Theme(DeydotciTheme.Vault,
                Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
                    Text(Labels.Of(Attempt.Kind), TextStyle.Title),
                    Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
                        Text(Detail.Value).Class("disclosed"),
                        Row(spacing: 8, children: [
                            new PlainButton(Text("Copy")).Class("ui-btn ui-outline").Attr("data-copy", Detail.Value),
                            Shell.Go(Worker, "Hide it and go back"),
                        ]),
                    ]).Class("dc-secret-box"),
                    Text($"Purpose: {Labels.Of(Attempt.Purpose)}. This disclosure is in the audit.", TextStyle.Muted),
                ]).Class("dc-vault")),
        ],
        heading: "Confidential detail");
}
