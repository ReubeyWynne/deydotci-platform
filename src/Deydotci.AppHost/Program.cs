using Microsoft.Extensions.Configuration;

// Local development and the browser tests. The credentials here are not for any shared environment.
var builder = DistributedApplication.CreateBuilder(args);
var dev = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", "dev"));

var password = builder.AddParameter("postgres-password", "deydotci", secret: true);
var postgres = builder.AddPostgres("postgres", password: password, port: 5449)
    .WithImageTag("17-alpine")
    .WithDataVolume("deydotci-postgres");
var database = postgres.AddDatabase("database", "deydotci");

// Two realms stand in for two customers' identity providers. The README lists their accounts.
var keycloak = builder.AddContainer("keycloak", "keycloak/keycloak", "26.8.4")
    .WithArgs("start-dev", "--import-realm")
    .WithEnvironment("KC_BOOTSTRAP_ADMIN_USERNAME", "admin")
    .WithEnvironment("KC_BOOTSTRAP_ADMIN_PASSWORD", "admin")
    .WithBindMount(Path.Combine(dev, "keycloak"), "/opt/keycloak/data/import", isReadOnly: true)
    .WithHttpEndpoint(port: 5180, targetPort: 8080)
    .WithHttpHealthCheck("/realms/meridian/.well-known/openid-configuration");
// Browsers and the issuer use this address. A platform that runs in a container reads metadata through another one.
var provider = keycloak.GetEndpoint("http", KnownNetworkIdentifiers.LocalhostNetwork);
keycloak.WithEnvironment("KC_HOSTNAME", provider).WithEnvironment("KC_HOSTNAME_BACKCHANNEL_DYNAMIC", "true");

// Holds the keys that encrypt confidential details. It unlocks itself with the key in dev/openbao, which is why this
// setup is for development only. docs/operations/openbao.md covers real hosts.
var openbao = builder.AddContainer("openbao", "openbao/openbao", "2.7.4")
    .WithArgs("server")
    .WithBindMount(Path.Combine(dev, "openbao"), "/openbao/config", isReadOnly: true)
    .WithVolume("deydotci-openbao", "/openbao/file")
    .WithHttpEndpoint(port: 8200, targetPort: 8200)
    .WithHttpHealthCheck("/v1/sys/health");

// The platform runs from its project, or from the image that the Dockerfile builds when Platform:Container is true.
if (builder.Configuration.GetValue<bool>("Platform:Container"))
{
    var platform = Configure(builder.AddDockerfile("platform", "../..")
        .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development")
        .WithHttpEndpoint(port: 5100, targetPort: 8080));
    foreach (var realm in new[] { "harbour", "meridian" })
        platform.WithEnvironment($"Auth__Providers__{realm}__MetadataAddress",
            ReferenceExpression.Create($"{keycloak.GetEndpoint("http")}/realms/{realm}/.well-known/openid-configuration"));
}
else
{
    Configure(builder.AddDotnetProject("platform", "../Deydotci.Platform/Deydotci.Platform.csproj"));
}

builder.Build().Run();

IResourceBuilder<T> Configure<T>(IResourceBuilder<T> platform) where T : IResourceWithEnvironment, IResourceWithWaitSupport, IResourceWithEndpoints
{
    foreach (var realm in new[] { "harbour", "meridian" })
        platform.WithEnvironment($"Auth__Providers__{realm}__Authority", ReferenceExpression.Create($"{provider}/realms/{realm}"));
    return platform
        .WithReference(database, connectionName: "Platform")
        .WithEnvironment("Keys__Address", openbao.GetEndpoint("http"))
        .WithHttpHealthCheck("/")
        .WithExternalHttpEndpoints()
        .WaitFor(database).WaitFor(keycloak).WaitFor(openbao);
}
