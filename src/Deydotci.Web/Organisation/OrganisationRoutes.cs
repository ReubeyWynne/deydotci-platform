using Deydotci.Web.Client;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Organisation;

[Route("GET /orgs/{Org}")]
public sealed partial record ShowOrganisation(string Org)
{
    public static async Task<IResult> Handle(ShowOrganisation route, IPlatformApi api, CancellationToken cancellation) =>
        new OrganisationPage(await api.GetOrganisation(route.Org, cancellation));
}

[Route("POST /orgs/{Org}/units")]
public sealed partial record CreateUnit(string Org)
{
    public static async Task<IResult> Handle(CreateUnit route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        var name = form.Text("name");
        await api.AddUnit(route.Org, new() { Parent = form.Text("parent"), Name = name }, cancellation);
        var page = new OrganisationPage(await api.GetOrganisation(route.Org, cancellation));
        return (page.UnitsChanged() + Forms.Accepted($"Added unit {name}.", AddUnitForm.Drawer))
            .WithDocumentAt(new ShowOrganisation(route.Org));
    }
}

[Route("POST /orgs/{Org}/employers")]
public sealed partial record CreateEmployer(string Org)
{
    public static async Task<IResult> Handle(CreateEmployer route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        var name = form.Text("name");
        await api.AddEmployer(route.Org, new() { Name = name }, cancellation);
        var page = new OrganisationPage(await api.GetOrganisation(route.Org, cancellation));
        return (page.EmployersChanged() + Forms.Accepted($"Added employer {name}.", AddEmployerForm.Drawer))
            .WithDocumentAt(new ShowOrganisation(route.Org));
    }
}

[Route("POST /orgs/{Org}/sign-in-policy")]
public sealed partial record ChangeSignInPolicy(string Org)
{
    public static async Task<IResult> Handle(ChangeSignInPolicy route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        await api.SetSignInPolicy(route.Org, new()
        {
            Providers = form.Text("providers").Split(',', StringSplitOptions.RemoveEmptyEntries), MaxAgeMinutes = form.Number("max-age"),
        }, cancellation);
        var page = new OrganisationPage(await api.GetOrganisation(route.Org, cancellation));
        return (page.PolicyChanged() + Forms.Accepted("Saved sign-in policy.", SignInPolicyForm.Drawer))
            .WithDocumentAt(new ShowOrganisation(route.Org));
    }
}
