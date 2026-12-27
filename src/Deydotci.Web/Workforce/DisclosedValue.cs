using Deydotci.Theme;
using Deydotci.Web.Client;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Workforce;

/// <summary>One revealed value inside the vault. Hiding it removes it from the page.</summary>
internal sealed partial record DisclosedValue(DiscloseDetail Attempt, DisclosedDetail Detail) : Component
{
    public const string Id = "disclosed-slot";

    public override Key? Key => Id;

    protected override Widget Build() => Container(child: Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 14, children: [
        Text(Labels.Of(Attempt.Kind), TextStyle.Small),
        Text(Detail.Value).Class("ui-mono dc-secret disclosed"),
        Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 8, children: [
            Shell.Copy("Copy", Detail.Value),
            Button("Hide it", Js($"document.getElementById('{Id}')?.replaceChildren()"), ButtonVariant.Ghost),
            Expanded(SizedBox()),
            Text($"Purpose: {Labels.Of(Attempt.Purpose)}. Recorded in audit.", TextStyle.Muted),
        ]),
    ]));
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
                Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 16, children: [
                    Text(Labels.Of(Attempt.Kind), TextStyle.Title),
                    Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 14, children: [
                        Text(Detail.Value).Class("ui-mono dc-secret disclosed"),
                        Row(spacing: 12, children: [
                            Shell.Copy("Copy", Detail.Value),
                            Go(Worker, "Hide it and go back"),
                        ]),
                    ]),
                    Text($"Purpose: {Labels.Of(Attempt.Purpose)}. This disclosure is in the audit.", TextStyle.Muted),
                ]).Styled(Shell.VaultBox)),
        ],
        heading: "Confidential detail");
}
