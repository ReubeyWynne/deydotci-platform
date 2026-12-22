using System.IO;
using System.Linq;
using System.Text.Json;
using Bobcat;
using Deydotci.Platform.Access.DelegateAccess;
using Deydotci.Platform.Api;
using Xunit;

namespace Deydotci.Platform.Access.Specs;

/// <summary>
/// Keeps every example of an imported board connected to a Bobcat specification. The exported model names an example
/// "GrantAccess/an administrator ...", which is the feature of a class and the name of one of its methods.
/// </summary>
public class BoardExampleTests
{
    [Fact, Verifies(typeof(DelegateAccessModel))]
    public void EveryExampleHasOneSpecificationAndEverySpecificationHasAnExample()
    {
        var path = Path.Combine(SignInFixture.RepositoryRoot(), "docs", "event-model", "derived.emspec.json");
        using var model = JsonDocument.Parse(File.ReadAllText(path));
        var examples = model.RootElement.GetProperty("slices").EnumerateArray()
            .SelectMany(slice => slice.GetProperty("specifications").EnumerateArray())
            .Select(example => example.GetProperty("title").GetString()!);

        var specifications =
            from type in typeof(BoardExampleTests).Assembly.GetTypes()
            from feature in type.GetCustomAttributes(typeof(BobcatFeatureAttribute), false).Cast<BobcatFeatureAttribute>()
            from method in type.GetMethods()
            where method.IsDefined(typeof(FactAttribute), false)
            select $"{feature.Title}/{method.Name.Replace('_', ' ')}";

        Assert.Equal(examples.Order(), specifications.Order());
    }
}
