using Deydotci.Platform.Workforce;
using Hyper;
using static Hyper.Widgets;

namespace Deydotci.Platform.Web;

public sealed record WorkerPageView(string OrganisationPath, string SignedInAs, WorkerDetail Detail) : Page
{
    public override string Title => $"{Detail.Row.Name} · deydotci";

    protected override Widget Scaffold() => Shell.Frame(SignedInAs, [
        Link(OrganisationPath, Text("Back to the organisation"), navigation: LinkNavigation.Document),
        Shell.Section(Detail.Row.Name, [
            Text($"Unit: {Detail.Row.UnitName}"),
            Text($"Access: {Detail.Explanation}").Class("muted"),
        ]),
    ]);
}
