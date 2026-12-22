using Deydotci.Platform.Access;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Onboarding;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Protection;
using Deydotci.Platform.Tenancy;
using Deydotci.Platform.Workforce;
using Deydotci.Platform.Web;
using Hyper;
using JasperFx;
using JasperFx.Events;
using JasperFx.Events.Projections;
using JasperFx.MultiTenancy;
using Marten;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Npgsql;
using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.Marten;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddKeyService(builder.Configuration, builder.Environment);
builder.Services.AddHyper(options =>
{
    options.AddStylesheet("/platform.css");
    options.VerifyTemplates = builder.Environment.IsDevelopment();
});

var controlPlane = builder.Configuration.GetConnectionString("Platform")
    ?? "Host=localhost;Port=5449;Database=deydotci;Username=postgres;Password=deydotci";
var tenantDatabases = new TenantDatabaseOptions(controlPlane, builder.Configuration["Storage:DatabasePrefix"] ?? "deydotci_");
builder.Services.AddSingleton(tenantDatabases);
// Registered before Marten and Wolverine, so that the shared tenant database exists before either starts.
builder.Services.AddHostedService<PlacementStartup>();

// Tenant storage: a pool of databases. Each root organisation is a tenant that the control plane assigns
// explicitly, either to the shared database as a conjoined tenant or to a database of its own.
builder.Services.AddMarten(options =>
{
    options.MultiTenantedWithShardedDatabases(pool =>
    {
        pool.ConnectionString = controlPlane;
        pool.SchemaName = "tenancy";
        pool.AddDatabase(Placement.SharedDatabase,
            new NpgsqlConnectionStringBuilder(controlPlane) { Database = tenantDatabases.Prefix + Placement.SharedDatabase }.ConnectionString);
        pool.UseExplicitAssignment();
    });
    options.UseSystemTextJsonForSerialization();
    options.Events.TenancyStyle = TenancyStyle.Conjoined;
    options.Projections.Snapshot<OrganisationChart>(SnapshotLifecycle.Inline);
    options.Projections.Snapshot<MemberAccess>(SnapshotLifecycle.Inline);
    options.Schema.For<OrganisationChart>().MultiTenanted();
    options.Schema.For<MemberAccess>().MultiTenanted();
    options.Schema.For<MembershipDecision>().MultiTenanted();
    options.Schema.For<WorkforceRecord>().MultiTenanted().Index(record => record.UnitId);
    options.Schema.For<ConfidentialDetails>().MultiTenanted().UseOptimisticConcurrency(true);
    options.Schema.For<DisclosureRecord>().MultiTenanted().Index(record => record.UnitId);
}).IntegrateWithWolverine(wolverine => wolverine.MainDatabaseConnectionString = controlPlane).UseLightweightSessions();

// The control plane: global identities, placements and provisioning requests, outside every tenant.
builder.Services.AddMartenStore<IControlPlaneStore>(options =>
{
    options.Connection(controlPlane);
    options.DatabaseSchemaName = "control";
    options.UseSystemTextJsonForSerialization();
    options.Schema.For<IdentityAccount>();
    options.Schema.For<IdentityMembership>().Index(link => link.IdentityKey).UseOptimisticConcurrency(true);
    options.Schema.For<ProviderBinding>().Index(binding => binding.IdentityKey);
    options.Schema.For<Invitation>().UseOptimisticConcurrency(true);
    options.Schema.For<ProvisioningRequest>();
    options.Schema.For<ProvisioningSaga>();
    options.Schema.For<OrganisationPlacement>();
    options.Schema.For<MembershipJoin>();
    options.Schema.For<JoiningSaga>();
}).IntegrateWithWolverine();
builder.Services.AddSingleton<TenantDatabases>();
builder.Services.AddSingleton<ProvisioningProbe>();
builder.Services.AddSingleton<JoinProbe>();

builder.Host.UseWolverine(options =>
{
    options.Policies.AutoApplyTransactions();
    // Every local message, such as each provisioning step, is stored before it runs. A step that a stopped host
    // didn't finish runs again on the next host.
    options.Policies.UseDurableLocalQueues();
    options.Durability.PersistOutgoingMessagesBeforeCompletion = true;
    // One node owns every stored message, so a restarted host recovers them at once. A cluster uses Balanced.
    if (builder.Configuration.GetValue<bool>("Wolverine:Solo")) options.Durability.Mode = DurabilityMode.Solo;
    // A provisioning step that still fails on its last retry is dead-lettered, and its saga hears about it as a Fault<T>.
    options.OnException<NpgsqlException>().RetryWithCooldown(ProvisioningRetries.Cooldowns);
});

builder.Services.AddSingleton<MemberLookup>();
builder.Services.AddSingleton<IAuthorizationHandler, RequirePermissionAuthorization>();
builder.Services.AddAuthorization();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "deydotci";
        options.Cookie.SameSite = SameSiteMode.Lax;
        // An idle session ends after a working day. An organisation's sign-in policy can ask for less.
        options.ExpireTimeSpan = TimeSpan.FromHours(12);
        options.Events.OnRedirectToLogin = context =>
            Endpoints.Refused(StatusCodes.Status401Unauthorized, "Your session has ended, or you haven't signed in yet.").ExecuteAsync(context.HttpContext);
        options.Events.OnRedirectToAccessDenied = context => Endpoints.RefuseAccess(context.HttpContext);
    })
    .AddProviders(builder.Configuration);

var app = builder.Build();
app.UseStaticFiles();
app.UseScriptNonces();
app.UseHyperCsrf();
app.MapHyperAssets();
app.UseAuthentication();
app.UseAuthorization();
app.MapPlatform();
// A first argument such as `event-model` or `db-apply` runs a JasperFx command instead of the server.
if (args.Length > 0 && !args[0].StartsWith('-'))
    return await app.RunJasperFxCommands(args);
// A host without complete settings for the key service stops here, before it can accept a value that it can't protect.
_ = app.Services.GetRequiredService<IKeyService>();
await app.RunAsync();
return 0;

public partial class Program;
