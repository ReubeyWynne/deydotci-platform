using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using Xunit;

namespace Deydotci.Platform.Api;

/// <summary>What the two hosts with cookies keep when they restart: key files, PostgreSQL and the pages' folder.</summary>
[Verifies(typeof(Deydotci.SessionKeys.SessionKeysSetup))]
public sealed class SessionKeysTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("session-keys-");

    public async ValueTask InitializeAsync() => await postgres.StartAsync(TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync()
    {
        await postgres.DisposeAsync();
        folder.Delete(recursive: true);
    }

    [Fact]
    public async Task BothSessionsSurviveARestartOfEveryHost()
    {
        string pages, identity;
        await using (var hosts = new Hosts(postgres.GetConnectionString(), folder))
        {
            using var ada = hosts.NewBrowser();
            await ada.SignUp("Lasting Ada");
            (pages, identity) = (ada.Cookie("deydotci"), ada.Cookie("deydotci.identity", PlatformHost.IdentityAddress));
        }

        await using (var hosts = new Hosts(postgres.GetConnectionString(), folder))
        {
            using var ada = hosts.NewBrowser();
            ada.SetCookie("deydotci", pages);
            Assert.Equal("Lasting Ada", (await ada.Page("/")).QuerySelector(".dc-account-name")?.TextContent);

            // The session at the identity host alone signs a browser in to the pages, with no choice of provider.
            using var other = hosts.NewBrowser();
            other.SetCookie("deydotci.identity", identity, PlatformHost.IdentityAddress);
            using (await other.Arrive(await other.Get("/sign-in"))) { }
            Assert.Equal("Lasting Ada", (await other.Page("/")).QuerySelector(".dc-account-name")?.TextContent);

            await using var scope = hosts.Identity.CreateAsyncScope();
            var stored = await scope.ServiceProvider.GetRequiredService<Deydotci.Identity.Accounts.IdentityDatabase>().DataProtectionKeys.SingleAsync(TestContext.Current.CancellationToken);
            Assert.Contains("encryptedWithKeyFile", stored.Xml);
            Assert.DoesNotContain("masterKey", stored.Xml);
            Assert.Single(folder.GetFiles("key-*.xml"));
        }
    }

    private sealed class Hosts(string connection, DirectoryInfo folder) : PlatformHost
    {
        protected override string Connection => connection;

        protected override void ConfigureEveryHost(IWebHostBuilder builder)
        {
            base.ConfigureEveryHost(builder);
            var file = Path.Combine(folder.FullName, "session.key");
            if (!File.Exists(file)) File.WriteAllText(file, Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));
            builder.UseSetting("SessionKeys:Files:0", file).UseSetting("SessionKeys:Folder", folder.FullName).UseSetting("Wolverine:Solo", "true");
        }
    }
}
