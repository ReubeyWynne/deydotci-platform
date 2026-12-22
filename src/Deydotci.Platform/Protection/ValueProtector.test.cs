using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Deydotci.Platform.Shared;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Xunit;

namespace Deydotci.Platform.Protection;

/// <summary>
/// An OpenBao container with the settings of local development. It keeps one host port, so it can stop and start again.
/// </summary>
public sealed class OpenBaoServer : IAsyncDisposable
{
    private readonly IContainer container;

    public string Address { get; }

    public OpenBaoServer()
    {
        using var free = new TcpListener(IPAddress.Loopback, 0);
        free.Start();
        var port = ((IPEndPoint)free.LocalEndpoint).Port;
        Address = $"http://localhost:{port}";
        container = new ContainerBuilder("openbao/openbao:2.7.4").WithCommand("server")
            .WithResourceMapping(DirectoryPath.Of(Path.Combine(RepositoryRoot(), "dev", "openbao")), DirectoryPath.Of("/openbao/config"))
            .WithPortBinding(port, 8200)
            .Build();
    }

    /// <summary>Starts OpenBao, and waits until it has unlocked itself and signs the platform in.</summary>
    public async Task StartAsync()
    {
        await container.StartAsync(TestContext.Current.CancellationToken);
        using var http = new HttpClient();
        for (var deadline = DateTime.UtcNow.AddSeconds(30); ; await Task.Delay(200, TestContext.Current.CancellationToken))
        {
            try
            {
                using var answer = await http.PostAsJsonAsync(Address + "/v1/auth/approle/login",
                    new { role_id = "deydotci-local", secret_id = "deydotci-local-secret" }, TestContext.Current.CancellationToken);
                if (answer.IsSuccessStatusCode) return;
            }
            catch (HttpRequestException) when (DateTime.UtcNow < deadline) { }
            Assert.True(DateTime.UtcNow < deadline, "OpenBao didn't unlock itself within 30 seconds.");
        }
    }

    public Task StopAsync() => container.StopAsync(TestContext.Current.CancellationToken);

    public ValueTask DisposeAsync() => container.DisposeAsync();

    private static string RepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Deydotci.slnx"))) folder = folder.Parent;
        return folder?.FullName ?? throw new InvalidOperationException("The tests must run inside the repository.");
    }
}

public sealed class OpenBaoFixture : IAsyncLifetime
{
    public OpenBaoServer Server { get; } = new();
    public async ValueTask InitializeAsync() => await Server.StartAsync();
    public ValueTask DisposeAsync() => Server.DisposeAsync();
}

/// <summary>Encryption through a real OpenBao server.</summary>
[Verifies(typeof(OpenBaoKeyService)), Verifies(typeof(SealingContext))]
public class ValueProtectorTests(OpenBaoFixture bao) : IClassFixture<OpenBaoFixture>
{
    private const string Account = "GB00TEST1234";
    private readonly SealingContext context = new(RootOrganisationId.New(), Guid.NewGuid(), "BankAccount");

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private ValueProtector Protector(string secret = "deydotci-local-secret") =>
        new(new OpenBaoKeyService(new HttpClient { BaseAddress = new(bao.Server.Address + "/") }, new() { RoleId = "deydotci-local", SecretId = secret }));

    [Fact]
    public async Task AValueOpensAfterItIsStoredAndEveryHostRestarts()
    {
        var stored = JsonSerializer.Serialize(await Protector().SealAsync(new(Account), context, Cancel));
        Assert.DoesNotContain(Account, stored);
        await bao.Server.StopAsync();
        await bao.Server.StartAsync();
        Assert.Equal(Account, (await Protector().OpenAsync(JsonSerializer.Deserialize<SealedValue>(stored)!, context, Cancel)).Reveal());
    }

    [Fact]
    public async Task FirstValuesCanRaceAndEqualValuesDoNotLookEqual()
    {
        var protector = Protector();
        var values = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => protector.SealAsync(new(Account), context, Cancel)));
        Assert.Equal(4, values.Select(value => Convert.ToHexString(value.Bytes)).Distinct().Count());
        Assert.Equal(4, values.Select(value => value.Key.Value).Distinct().Count());
        foreach (var value in values) Assert.Equal(Account, (await protector.OpenAsync(value, context, Cancel)).Reveal());
    }

    [Fact]
    public async Task AValueOpensOnlyWhereItBelongs()
    {
        var protector = Protector();
        var value = await protector.SealAsync(new(Account), context, Cancel);
        var elsewhere = context with { Organisation = RootOrganisationId.New() };
        await protector.SealAsync(new("x"), elsewhere, Cancel);
        foreach (var other in new[] { elsewhere, context with { Owner = Guid.NewGuid() }, context with { Kind = "HomeAddress" } })
            await Assert.ThrowsAsync<ProtectionException>(() => protector.OpenAsync(value, other, Cancel));
        await Assert.ThrowsAsync<ProtectionException>(() =>
            protector.OpenAsync(value with { Key = value.Key with { MasterKey = OpenBaoKeyService.KeyName(elsewhere.Organisation) } }, elsewhere, Cancel));
    }

    [Fact]
    public async Task AChangedValueALostMasterKeyAndAWrongCredentialAreRefused()
    {
        var protector = Protector();
        var value = await protector.SealAsync(new(Account), context, Cancel);
        byte[] changed = [.. value.Bytes];
        changed[^1] ^= 1;
        foreach (var broken in new[] { value with { Bytes = changed }, value with { Bytes = [] } })
            await Assert.ThrowsAsync<ProtectionException>(() => protector.OpenAsync(broken, context, Cancel));

        // An organisation whose master key is gone. Reading must not create a new one.
        var lost = context with { Organisation = RootOrganisationId.New() };
        foreach (var _ in new[] { 1, 2 })
        {
            var refusal = await Assert.ThrowsAsync<ProtectionException>(() =>
                protector.OpenAsync(value with { Key = value.Key with { MasterKey = OpenBaoKeyService.KeyName(lost.Organisation) } }, lost, Cancel));
            Assert.Contains("master key doesn't exist", refusal.Message);
        }
        await Assert.ThrowsAsync<ProtectionException>(() => Protector("wrong").SealAsync(new(Account), context, Cancel));
    }

    [Theory]
    [Verifies(typeof(KeyServices), nameof(KeyServices.AddKeyService))]
    [InlineData("Development", "http://localhost:8200", "secret", true)]
    [InlineData("Production", "https://keys.example", "secret", true)]
    [InlineData("Production", "http://keys.example", "secret", false)]
    [InlineData("Development", "", "secret", false)]
    [InlineData("Development", "http://localhost:8200", "", false)]
    public void TheHostNeedsCompleteSettingsAndHttpsOutsideDevelopment(string environment, string address, string secret, bool starts)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection([new("Keys:Address", address), new("Keys:RoleId", "role"), new("Keys:SecretId", secret)]).Build();
        using var services = new ServiceCollection().AddKeyService(configuration, new HostingEnvironment { EnvironmentName = environment }).BuildServiceProvider();
        if (starts) Assert.IsType<OpenBaoKeyService>(services.GetRequiredService<IKeyService>());
        else Assert.Throws<InvalidOperationException>(services.GetRequiredService<IKeyService>);
    }
}
