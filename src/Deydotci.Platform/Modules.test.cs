using System.Linq;
using NetArchTest.Rules;
using Xunit;

namespace Deydotci.Platform;

/// <summary>
/// Keeps the modules extractable. Tenancy and Organisations depend on no other module. Identity uses only the
/// control plane's store from Tenancy. Access reads the chart, and never identities or placements. Workforce uses
/// Access and Protection. Attendance reads employments from Workforce. Protection depends on no other module. Onboarding composes Tenancy, Identity and Access to
/// provision a root. Signals names the events and
/// documents of Access, Organisations, Workforce and Attendance, and none of them knows it. Only the API composes everything, and the contracts are part of it.
/// </summary>
public class ModuleTests
{
    private const string Root = "Deydotci.Platform.";

    [Theory]
    [InlineData("Shared", new[] { "Tenancy", "Organisations", "Identity", "Access", "Onboarding", "Workforce", "Attendance", "Protection", "Signals", "Api" })]
    [InlineData("Protection", new[] { "Tenancy", "Organisations", "Identity", "Access", "Onboarding", "Workforce", "Attendance", "Signals", "Api" })]
    [InlineData("Tenancy", new[] { "Organisations", "Identity", "Access", "Onboarding", "Workforce", "Attendance", "Signals", "Api" })]
    [InlineData("Organisations", new[] { "Tenancy", "Identity", "Access", "Onboarding", "Workforce", "Attendance", "Signals", "Api" })]
    [InlineData("Identity", new[] { "Organisations", "Access", "Onboarding", "Workforce", "Attendance", "Signals", "Api" })]
    [InlineData("Access", new[] { "Tenancy", "Identity", "Onboarding", "Workforce", "Attendance", "Signals", "Api" })]
    [InlineData("Onboarding", new[] { "Workforce", "Attendance", "Signals", "Api" })]
    [InlineData("Workforce", new[] { "Attendance", "Tenancy", "Onboarding", "Identity", "Signals", "Api" })]
    [InlineData("Attendance", new[] { "Tenancy", "Onboarding", "Identity", "Protection", "Signals", "Api" })]
    [InlineData("Signals", new[] { "Tenancy", "Onboarding", "Identity", "Protection", "Api" })]
    public void ModuleDependsOnlyOnModulesBelowIt(string module, string[] forbidden)
    {
        var result = Types.InAssembly(typeof(Program).Assembly)
            .That().ResideInNamespace(Root + module)
            .ShouldNot().HaveDependencyOnAny([.. forbidden.Select(name => Root + name)])
            .GetResult();
        Assert.True(result.IsSuccessful,
            $"{module} depends on a forbidden module: {string.Join(", ", result.FailingTypes?.Select(type => type.FullName) ?? [])}");
    }

    /// <summary>The three hosts deploy on their own, so they know each other only through HTTP.</summary>
    [Fact]
    public void NoHostUsesAnotherOnesCodeAndTheApiNeverUsesHyper()
    {
        string[] Uses(System.Reflection.Assembly assembly) => [.. assembly.GetReferencedAssemblies().Select(name => name.Name!)];
        var (pages, identity, platform) = (Uses(typeof(Deydotci.Web.Client.AccessTokens).Assembly), Uses(typeof(Deydotci.Identity.Accounts.AccountStore).Assembly), Uses(typeof(Program).Assembly));
        // The two browser-facing hosts share only session key encryption and the pure UI theme library.
        Assert.All([pages, identity], uses => Assert.Equal(["Deydotci.SessionKeys", "Deydotci.Theme"], uses.Where(name => name.StartsWith("Deydotci")).Order()));
        Assert.DoesNotContain(Uses(typeof(Deydotci.SessionKeys.KeyFiles).Assembly), name => name.StartsWith("Deydotci"));
        Assert.DoesNotContain(Uses(typeof(Deydotci.Theme.DeydotciTheme).Assembly), name => name.StartsWith("Deydotci"));
        Assert.DoesNotContain(platform, name => name.StartsWith("Deydotci"));
        Assert.DoesNotContain(pages, name => name.StartsWith("Marten") || name.StartsWith("Wolverine") || name.StartsWith("Npgsql"));
        Assert.DoesNotContain(platform, name => name.StartsWith("Hyper"));
    }
}
