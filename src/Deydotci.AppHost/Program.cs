using Aspire.Hosting.Dotnet;
using Aspire.Hosting.Yarp;
using Aspire.Hosting.Yarp.Transforms;
using Microsoft.Extensions.Configuration;
using Yarp.ReverseProxy.Configuration;

// Local development and the browser tests. The credentials here are not for any shared environment.
var builder = DistributedApplication.CreateBuilder(args);
var dev = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", "dev"));

// GitHub gives each port of a codespace a public HTTPS address of its own, which only its owner's browser can open.
var codespace = builder.Configuration.GetValue<bool>("CODESPACES")
    ? (Name: builder.Configuration["CODESPACE_NAME"], Domain: builder.Configuration["GITHUB_CODESPACES_PORT_FORWARDING_DOMAIN"]) : default;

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
// Browsers and the issuer use this address. The identity host reads metadata through another one.
var provider = Public(keycloak);
keycloak.WithEnvironment("KC_HOSTNAME", provider).WithEnvironment("KC_HOSTNAME_BACKCHANNEL_DYNAMIC", "true");

// Holds the keys that encrypt confidential details. It unlocks itself with the key in dev/openbao, which is why this
// setup is for development only. docs/operations/openbao.md covers real hosts.
var openbao = builder.AddContainer("openbao", "openbao/openbao", "2.7.4")
    .WithArgs("server")
    .WithBindMount(Path.Combine(dev, "openbao"), "/openbao/config", isReadOnly: true)
    .WithVolume("deydotci-openbao", "/openbao/file")
    .WithHttpEndpoint(port: 8200, targetPort: 8200)
    .WithHttpHealthCheck("/v1/sys/health");

// With Platform:Copies set to 2, the pages and the API each run twice behind a proxy, as they do when they are scaled out.
// The browser tests use it to stop one copy while a page is open.
var twice = builder.Configuration.GetValue("Platform:Copies", 1) == 2;
string[] pagesNames = twice ? ["web", "web-2"] : ["web"], apiNames = twice ? ["platform", "platform-2"] : ["platform"];

// The three hosts run from their projects, or from the images that the Dockerfile builds when Platform:Container is true.
// Browsers visit the pages and the identity host. Only the pages call the API.
if (builder.Configuration.GetValue<bool>("Platform:Container"))
{
    IResourceBuilder<ContainerResource> Image(string name, string stage, int? port) => builder.AddDockerfile(name, "../..", stage: stage)
        .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development")
        .WithHttpEndpoint(port: port, targetPort: 8080);
    var identity = Image("identity", "identity", 5110);
    var platforms = apiNames.Select(name => Image(name, "platform", name == "platform" ? 5120 : null)).ToArray();
    var webs = pagesNames.Select(name => Image(name, "web", name == "web" ? 5100 : null)).ToArray();
    Configure(identity, platforms, webs);
    foreach (var (host, key) in webs.Select(web => (web, "web")).Append((identity, "identity")))
        host.WithBindMount(SessionKey(key), "/run/secrets/session.key", isReadOnly: true).WithEnvironment("SessionKeys__Files__0", "/run/secrets/session.key");
    // A certificate that a container made for itself would disappear with it. The API would then refuse the new tokens.
    identity.WithBindMount(Path.Combine(dev, "certificates"), "/run/secrets/certificates", isReadOnly: true)
        .WithEnvironment("Certificates__Signing__0", "/run/secrets/certificates/signing.pfx")
        .WithEnvironment("Certificates__Encryption__0", "/run/secrets/certificates/encryption.pfx")
        .WithEnvironment("Certificates__Password", "deydotci");
    foreach (var web in webs) web.WithVolume("deydotci-web-keys", "/session-keys");
}
else
{
    var identity = builder.AddDotnetProject("identity", "../Deydotci.Identity/Deydotci.Identity.csproj");
    // The launch profile fixes the port, so only the first copy uses it.
    var platforms = apiNames.Select(name => Project(name, "../Deydotci.Platform/Deydotci.Platform.csproj", profile: name == "platform")).ToArray();
    var webs = pagesNames.Select(name => Project(name, "../Deydotci.Web/Deydotci.Web.csproj", profile: name == "web")).ToArray();
    Configure(identity, platforms, webs);
    identity.WithEnvironment("SessionKeys__Files__0", SessionKey("identity"));
    foreach (var web in webs)
        web.WithEnvironment("SessionKeys__Files__0", SessionKey("web")).WithEnvironment("SessionKeys__Folder", Path.Combine(builder.AppHostDirectory, "obj", "session-keys"));

    IResourceBuilder<DotnetProjectResource> Project(string name, string path, bool profile) => profile ? builder.AddDotnetProject(name, path)
        : builder.AddDotnetProject(name, path, options => options.ExcludeLaunchProfile = true).WithHttpEndpoint().WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development");
}

builder.Build().Run();

// The files in the dev folder are public, so they are for development only. docs/operations/session-keys.md covers real hosts.
string SessionKey(string host) => Path.Combine(dev, "session-keys", host + ".key");

// The address that a browser uses. Hosts must not call each other through it, because a container can't reach another one
// there, and GitHub answers such a call to a codespace with its own sign-in page.
ReferenceExpression Public<T>(IResourceBuilder<T> host) where T : IResourceWithEndpoints
{
    var endpoint = host.GetEndpoint("http", KnownNetworkIdentifiers.LocalhostNetwork);
    return codespace.Name is null ? ReferenceExpression.Create($"{endpoint}")
        : ReferenceExpression.Create($"https://{codespace.Name}-{endpoint.Property(EndpointProperty.Port)}.{codespace.Domain}");
}

void Configure<T>(IResourceBuilder<T> identity, IResourceBuilder<T>[] platforms, IResourceBuilder<T>[] webs) where T : class, IResourceWithEnvironment, IResourceWithWaitSupport, IResourceWithEndpoints
{
    var secret = builder.AddParameter("web-secret", "deydotci-local-web-secret", secret: true);

    foreach (var realm in new[] { "harbour", "meridian" })
        identity.WithEnvironment($"Auth__Providers__{realm}__Authority", ReferenceExpression.Create($"{provider}/realms/{realm}"))
            .WithEnvironment($"Auth__Providers__{realm}__MetadataAddress", ReferenceExpression.Create($"{keycloak.GetEndpoint("http")}/realms/{realm}/.well-known/openid-configuration"));
    foreach (var host in platforms.Concat(webs))
        host.WithEnvironment("Identity__MetadataAddress", ReferenceExpression.Create($"{identity.GetEndpoint("http")}/.well-known/openid-configuration"));
    keycloak.WithEnvironment("IDENTITY_ADDRESS", Public(identity));
    if (codespace.Name is not null)
        foreach (var host in webs.Append(identity)) host.WithEnvironment("PublicAddress", Public(host));
    identity.WithReference(accounts, connectionName: "Identity")
        .WithEnvironment("Issuer", Public(identity))
        .WithEnvironment("Web__Address", Public(webs[0]))
        .WithEnvironment("Web__Secret", secret)
        .WithHttpHealthCheck("/health").WithExternalHttpEndpoints()
        .WaitFor(accounts).WaitFor(keycloak);

    foreach (var platform in platforms)
        platform.WithReference(database, connectionName: "Platform")
            .WithEnvironment("Keys__Address", openbao.GetEndpoint("http"))
            .WithEnvironment("Identity__Issuer", Public(identity))
            .WithHttpHealthCheck("/health")
            .WaitFor(database).WaitFor(openbao);
    // The first copy creates the databases.
    foreach (var platform in platforms.Skip(1)) platform.WaitFor(platforms[0]);

    var api = platforms.Length == 1 ? platforms[0].GetEndpoint("http") : Proxy("api-proxy", platforms);
    foreach (var web in webs)
        web.WithEnvironment("Api__Address", api)
            .WithEnvironment("Identity__Issuer", Public(identity))
            .WithEnvironment("Identity__Secret", secret)
            .WithHttpHealthCheck("/health").WithExternalHttpEndpoints()
            .WaitFor(identity).WaitFor(platforms[^1]);
    if (webs.Length > 1) Proxy("web-proxy", webs);
}

// It sends each request to the next copy, and leaves out a copy that stopped answering.
EndpointReference Proxy<T>(string name, IResourceBuilder<T>[] copies) where T : class, IResourceWithEndpoints, IResourceWithWaitSupport
{
    var proxy = builder.AddYarp(name).WithConfiguration(yarp => yarp.AddRoute(yarp.AddCluster(name, [.. copies.Select(copy => (object)copy.GetEndpoint("http"))])
            .WithLoadBalancingPolicy("RoundRobin")
            .WithHealthCheckConfig(new HealthCheckConfig { Active = new() { Enabled = true, Path = "/health" } }))
        .WithTransformUseOriginalHostHeader());
    // Aspire 17.0 writes a time in a form that the proxy ignores, so these go to it directly. A copy that hangs keeps its
    // connections open, and only the last limit then frees the browser. An idle stream sends something every 20 seconds.
    foreach (var (setting, time) in new[] { ("HEALTHCHECK__ACTIVE__INTERVAL", "00:00:01"), ("HEALTHCHECK__ACTIVE__TIMEOUT", "00:00:01"), ("HTTPREQUEST__ACTIVITYTIMEOUT", "00:00:30") })
        proxy.WithEnvironment($"REVERSEPROXY__CLUSTERS__cluster_{name}__{setting}", time);
    // The reference tells the proxy where the copy listens.
    foreach (var copy in copies) proxy.WithReference(copy.GetEndpoint("http")).WaitFor(copy);
    return proxy.GetEndpoint("http");
}
