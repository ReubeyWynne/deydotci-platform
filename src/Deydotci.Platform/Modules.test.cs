using System.Linq;
using NetArchTest.Rules;
using Xunit;

namespace Deydotci.Platform;

/// <summary>
/// Keeps the modules extractable. Tenancy and Organisations depend on no other module. Identity uses only the
/// control plane's store from Tenancy. Access reads the chart, and never identities or placements. Workforce uses
/// Access and Protection. Protection depends on no other module. Onboarding composes Tenancy, Identity and Access to provision a root. Only the web layer composes everything.
/// </summary>
public class ModuleTests
{
    private const string Root = "Deydotci.Platform.";

    [Theory]
    [InlineData("Shared", new[] { "Tenancy", "Organisations", "Identity", "Access", "Onboarding", "Workforce", "Protection", "Web" })]
    [InlineData("Protection", new[] { "Tenancy", "Organisations", "Identity", "Access", "Onboarding", "Workforce", "Web" })]
    [InlineData("Tenancy", new[] { "Organisations", "Identity", "Access", "Onboarding", "Workforce", "Web" })]
    [InlineData("Organisations", new[] { "Tenancy", "Identity", "Access", "Onboarding", "Workforce", "Web" })]
    [InlineData("Identity", new[] { "Organisations", "Access", "Onboarding", "Workforce", "Web" })]
    [InlineData("Access", new[] { "Tenancy", "Identity", "Onboarding", "Workforce", "Web" })]
    [InlineData("Onboarding", new[] { "Workforce", "Web" })]
    [InlineData("Workforce", new[] { "Tenancy", "Onboarding", "Identity", "Web" })]
    public void ModuleDependsOnlyOnModulesBelowIt(string module, string[] forbidden)
    {
        var result = Types.InAssembly(typeof(Program).Assembly)
            .That().ResideInNamespace(Root + module)
            .ShouldNot().HaveDependencyOnAny([.. forbidden.Select(name => Root + name)])
            .GetResult();
        Assert.True(result.IsSuccessful,
            $"{module} depends on a forbidden module: {string.Join(", ", result.FailingTypes?.Select(type => type.FullName) ?? [])}");
    }
}
