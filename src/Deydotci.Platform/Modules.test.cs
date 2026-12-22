using System.Linq;
using NetArchTest.Rules;
using Xunit;

namespace Deydotci.Platform;

/// <summary>
/// Keeps the modules extractable. Tenancy and Organisations depend on no other module. Identity uses only the
/// control plane's store from Tenancy. Access reads the chart, and never identities or placements. Workforce uses
/// Access and Protection. Protection depends on no other module. Onboarding composes Tenancy, Identity and Access to
/// provision a root. Only the API composes everything, and it is the only module that uses the contracts.
/// </summary>
public class ModuleTests
{
    private const string Root = "Deydotci.Platform.";

    [Theory]
    [InlineData("Shared", new[] { "Tenancy", "Organisations", "Identity", "Access", "Onboarding", "Workforce", "Protection", "Api" })]
    [InlineData("Protection", new[] { "Tenancy", "Organisations", "Identity", "Access", "Onboarding", "Workforce", "Api" })]
    [InlineData("Tenancy", new[] { "Organisations", "Identity", "Access", "Onboarding", "Workforce", "Api" })]
    [InlineData("Organisations", new[] { "Tenancy", "Identity", "Access", "Onboarding", "Workforce", "Api" })]
    [InlineData("Identity", new[] { "Organisations", "Access", "Onboarding", "Workforce", "Api" })]
    [InlineData("Access", new[] { "Tenancy", "Identity", "Onboarding", "Workforce", "Api" })]
    [InlineData("Onboarding", new[] { "Workforce", "Api" })]
    [InlineData("Workforce", new[] { "Tenancy", "Onboarding", "Identity", "Api" })]
    public void ModuleDependsOnlyOnModulesBelowIt(string module, string[] forbidden)
    {
        var result = Types.InAssembly(typeof(Program).Assembly)
            .That().ResideInNamespace(Root + module)
            .ShouldNot().HaveDependencyOnAny([.. forbidden.Select(name => Root + name)])
            .GetResult();
        Assert.True(result.IsSuccessful,
            $"{module} depends on a forbidden module: {string.Join(", ", result.FailingTypes?.Select(type => type.FullName) ?? [])}");
    }

    [Theory]
    [InlineData("Shared"), InlineData("Protection"), InlineData("Tenancy"), InlineData("Organisations"), InlineData("Identity")]
    [InlineData("Access"), InlineData("Onboarding"), InlineData("Workforce")]
    public void OnlyTheApiUsesTheContracts(string module)
    {
        var result = Types.InAssembly(typeof(Program).Assembly)
            .That().ResideInNamespace(Root + module)
            .ShouldNot().HaveDependencyOnAny("Deydotci.Contracts")
            .GetResult();
        Assert.True(result.IsSuccessful, $"These use the contracts: {string.Join(", ", result.FailingTypes?.Select(type => type.FullName) ?? [])}");
    }

    /// <summary>The pages move to a host of their own later, so they may know the platform only through its contracts.</summary>
    [Fact]
    public void ThePagesKnowOnlyTheContractsAndTheHostNeverUsesHyper()
    {
        string[] Uses(System.Reflection.Assembly assembly) => [.. assembly.GetReferencedAssemblies().Select(name => name.Name!)];
        var pages = Uses(typeof(Deydotci.Web.WebSetup).Assembly);
        Assert.Equal(["Deydotci.Contracts"], pages.Where(name => name.StartsWith("Deydotci")));
        Assert.DoesNotContain(pages, name => name.StartsWith("Marten") || name.StartsWith("Wolverine") || name.StartsWith("Npgsql"));
        Assert.DoesNotContain(Uses(typeof(Program).Assembly), name => name.StartsWith("Hyper"));
        Assert.DoesNotContain(Uses(typeof(Contracts.Refusal).Assembly), name => !name.StartsWith("System") && name != "netstandard");
    }
}
