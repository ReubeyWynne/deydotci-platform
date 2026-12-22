using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Xunit;

namespace Deydotci.Platform.Api;

/// <summary>
/// Keeps docs/api/openapi.json equal to the running API, so that a review shows every change to the contract. Set
/// UPDATE_API_DOCUMENT=1 to write the new document.
/// </summary>
public class ApiDocumentTests(PlatformFixture app) : IClassFixture<PlatformFixture>
{
    [Fact, Verifies(typeof(ApiSetup), nameof(ApiSetup.AddApi))]
    public async Task TheCommittedDocumentDescribesTheApi()
    {
        using var client = app.CreateDefaultClient();
        var current = (await client.GetStringAsync(ApiSetup.DocumentPath, TestContext.Current.CancellationToken)).ReplaceLineEndings("\n") + "\n";
        var path = Path.Combine(SignInFixture.RepositoryRoot(), "docs", "api", "openapi.json");
        if (Environment.GetEnvironmentVariable("UPDATE_API_DOCUMENT") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, current, TestContext.Current.CancellationToken);
        }
        Assert.True(File.Exists(path) && await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken) == current,
            "The API has changed. Run this test with UPDATE_API_DOCUMENT=1 and commit docs/api/openapi.json.");
    }
}
