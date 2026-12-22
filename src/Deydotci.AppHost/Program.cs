using Microsoft.Extensions.Configuration;

// Local development and the browser tests. The credentials here are not for any shared environment.
var builder = DistributedApplication.CreateBuilder(args);
var dev = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", "dev"));

var password = builder.AddParameter("postgres-password", "deydotci", secret: true);
var postgres = builder.AddPostgres("postgres", password: password, port: 5449)
    .WithImageTag("17-alpine")
    .WithDataVolume("deydotci-postgres");
var database = postgres.AddDatabase("database", "deydotci");
// The identity host has a database of its own, which no other host can name.
var accounts = postgres.AddDatabase("accounts", "identity");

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

// The three hosts run from their projects, or from the images that the Dockerfile builds when Platform:Container is true.
// Browsers visit the pages and the identity host. Only the pages call the API.
if (builder.Configuration.GetValue<bool>("Platform:Container"))
{
    IResourceBuilder<ContainerResource> Image(string name, int port) => builder.AddDockerfile(name, "../..", stage: name)
        .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development")
        .WithHttpEndpoint(port: port, targetPort: 8080);
    var (identity, platform, web) = (Image("identity", 5110), Image("platform", 5120), Image("web", 5100));
    Configure(identity, platform, web);
    foreach (var realm in new[] { "harbour", "meridian" })
        identity.WithEnvironment($"Auth__Providers__{realm}__MetadataAddress",
            ReferenceExpression.Create($"{keycloak.GetEndpoint("http")}/realms/{realm}/.well-known/openid-configuration"));
    // One container can't reach another through the address that browsers use.
    foreach (var host in new[] { platform, web })
        host.WithEnvironment("Identity__MetadataAddress", ReferenceExpression.Create($"{identity.GetEndpoint("http")}/.well-known/openid-configuration"));
    foreach (var host in new[] { identity, web })
        host.WithBindMount(SessionKey(host.Resource.Name), "/run/secrets/session.key", isReadOnly: true).WithEnvironment("SessionKeys__Files__0", "/run/secrets/session.key");
    // A certificate that a container made for itself would disappear with it. The API would then refuse the new tokens.
    identity.WithBindMount(Path.Combine(dev, "certificates"), "/run/secrets/certificates", isReadOnly: true)
        .WithEnvironment("Certificates__Signing__0", "/run/secrets/certificates/signing.pfx")
        .WithEnvironment("Certificates__Encryption__0", "/run/secrets/certificates/encryption.pfx")
        .WithEnvironment("Certificates__Password", "deydotci");
    web.WithVolume("deydotci-web-keys", "/session-keys");
}
else
{
    var identity = builder.AddDotnetProject("identity", "../Deydotci.Identity/Deydotci.Identity.csproj");
    var web = builder.AddDotnetProject("web", "../Deydotci.Web/Deydotci.Web.csproj");
    Configure(identity, builder.AddDotnetProject("platform", "../Deydotci.Platform/Deydotci.Platform.csproj"), web);
    foreach (var host in new[] { identity, web }) host.WithEnvironment("SessionKeys__Files__0", SessionKey(host.Resource.Name));
    web.WithEnvironment("SessionKeys__Folder", Path.Combine(builder.AppHostDirectory, "obj", "session-keys"));
}

builder.Build().Run();

// The files in the dev folder are public, so they are for development only. docs/operations/session-keys.md covers real hosts.
string SessionKey(string host) => Path.Combine(dev, "session-keys", host + ".key");

void Configure<T>(IResourceBuilder<T> identity, IResourceBuilder<T> platform, IResourceBuilder<T> web) where T : class, IResourceWithEnvironment, IResourceWithWaitSupport, IResourceWithEndpoints
{
    EndpointReference Public(IResourceBuilder<T> host) => host.GetEndpoint("http", KnownNetworkIdentifiers.LocalhostNetwork);
    var secret = builder.AddParameter("web-secret", "deydotci-local-web-secret", secret: true);

    foreach (var realm in new[] { "harbour", "meridian" })
        identity.WithEnvironment($"Auth__Providers__{realm}__Authority", ReferenceExpression.Create($"{provider}/realms/{realm}"));
    identity.WithReference(accounts, connectionName: "Identity")
        .WithEnvironment("Issuer", Public(identity))
        .WithEnvironment("Web__Address", Public(web))
        .WithEnvironment("Web__Secret", secret)
        .WithHttpHealthCheck("/health").WithExternalHttpEndpoints()
        .WaitFor(accounts).WaitFor(keycloak);

    platform.WithReference(database, connectionName: "Platform")
        .WithEnvironment("Keys__Address", openbao.GetEndpoint("http"))
        .WithEnvironment("Identity__Issuer", Public(identity))
        .WithHttpHealthCheck("/health")
        .WaitFor(database).WaitFor(openbao);

    web.WithEnvironment("Api__Address", platform.GetEndpoint("http"))
        .WithEnvironment("Identity__Issuer", Public(identity))
        .WithEnvironment("Identity__Secret", secret)
        .WithHttpHealthCheck("/health").WithExternalHttpEndpoints()
        .WaitFor(identity).WaitFor(platform);
}
