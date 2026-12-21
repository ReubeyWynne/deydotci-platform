using System.Linq;
using NetArchTest.Rules;
using Xunit;

namespace Deydotci.Platform;

/// <summary>
/// Keeps the modules extractable. Organisations and Identity depend on no other module. Access reads the chart.
/// Workforce and Onboarding use Access. Only the web layer composes everything.
/// </summary>
public class ModuleTests
{
    private const string Root = "Deydotci.Platform.";

    [Theory]
    [InlineData("Shared", new[] { "Organisations", "Identity", "Access", "Onboarding", "Workforce", "Web" })]
    [InlineData("Organisations", new[] { "Identity", "Access", "Onboarding", "Workforce", "Web" })]
    [InlineData("Identity", new[] { "Organisations", "Access", "Onboarding", "Workforce", "Web" })]
    [InlineData("Access", new[] { "Onboarding", "Workforce", "Web" })]
    [InlineData("Onboarding", new[] { "Workforce", "Web" })]
    [InlineData("Workforce", new[] { "Onboarding", "Identity", "Web" })]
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
