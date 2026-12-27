using Deydotci.Platform.Access;
using Deydotci.Platform.Attendance;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Onboarding;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Protection;
using Deydotci.Platform.Signals;
using Deydotci.Platform.Tenancy;
using Deydotci.Platform.Workforce;
using Deydotci.Platform.Api;
using JasperFx;
using JasperFx.CodeGeneration;
using JasperFx.Events;
using JasperFx.Events.Projections;
using JasperFx.MultiTenancy;
using Marten;
using Marten.Schema;
using Marten.Schema.Indexing.Unique;
using Npgsql;
using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.Marten;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddKeyService(builder.Configuration, builder.Environment);
builder.Services.AddApi(builder.Configuration);

// A first argument such as `dedicated` or `event-model` runs a command instead of the server.
var runsCommand = args.Length > 0 && !args[0].StartsWith('-');
// A command that starts the host runs beside the server, so it takes any free local port.
if (runsCommand)
{
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Logging.AddFilter(level => level >= LogLevel.Warning);
}

var controlPlane = builder.Configuration.GetConnectionString("Platform")
    ?? "Host=localhost;Port=5449;Database=deydotci;Username=postgres;Password=deydotci";
// Wolverine opens many connections at once when it stops. A command must leave enough of them for the server beside it.
// The limit stays out of the connection strings that the pool of tenant databases stores, because the server reads those.
var limited = runsCommand ? new LimitedDataSources() : null;
var tenantDatabases = new TenantDatabaseOptions(controlPlane, builder.Configuration["Storage:DatabasePrefix"] ?? "deydotci_");
builder.Services.AddSingleton(tenantDatabases);
// Registered before Marten and Wolverine, so that the shared tenant database exists before either starts.
builder.Services.AddHostedService<PlacementStartup>();
builder.Services.AddChangeSignals(controlPlane, receives: !runsCommand);

// Tenant storage: a pool of databases. Each root organisation is a tenant that the control plane assigns
// explicitly, either to the shared database as a conjoined tenant or to a database of its own.
builder.Services.AddMarten(options =>
{
    if (limited is not null) options.DataSourceFactory(limited, controlPlane);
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
    options.Projections.Snapshot<EmploymentHistory>(SnapshotLifecycle.Inline);
    options.Projections.Snapshot<TimeEntry>(SnapshotLifecycle.Inline);
    options.Schema.For<OrganisationChart>().MultiTenanted();
    options.Schema.For<MemberAccess>().MultiTenanted();
    options.Schema.For<MembershipDecision>().MultiTenanted();
    options.Schema.For<EmploymentHistory>().MultiTenanted();
    options.Schema.For<WorkerRecord>().MultiTenanted().UseOptimisticConcurrency(true);
    options.Schema.For<Employee>().MultiTenanted().UseOptimisticConcurrency(true)
        .UniqueIndex(UniqueIndexType.Computed, "employee_number", TenancyScope.PerTenant, employee => employee.EmployerId, employee => employee.Number);
    options.Schema.For<ConfidentialDetails>().MultiTenanted().UseOptimisticConcurrency(true);
    options.Schema.For<DisclosureRecord>().MultiTenanted();
    options.Schema.For<TimeEntry>().MultiTenanted().Index(entry => entry.EmploymentId).Index(entry => entry.Day);
    options.Schema.For<WorkerTime>().MultiTenanted().UseOptimisticConcurrency(true);
}).IntegrateWithWolverine(wolverine => wolverine.MainDatabaseConnectionString = limited is null ? controlPlane : LimitedDataSources.Limit(controlPlane)).UseLightweightSessions();
if (!runsCommand) builder.Services.AddHostedService<TenantSchemaStartup>();

// The control plane: memberships of global identities, placements and provisioning requests, outside every tenant.
builder.Services.AddMartenStore<IControlPlaneStore>(options =>
{
    options.Connection(controlPlane);
    if (limited is not null) options.DataSourceFactory(limited, controlPlane);
    options.DatabaseSchemaName = "control";
    options.UseSystemTextJsonForSerialization();
    options.Schema.For<IdentityMembership>().Index(link => link.IdentityKey).UseOptimisticConcurrency(true);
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

#if HANDLERS_COMPILED_IN
// Wolverine expects compiled handlers in production only. The browser tests run the release image as a development host.
builder.Services.CritterStackDefaults(options =>
{
    options.Development.GeneratedCodeMode = TypeLoadMode.Static;
    options.Development.AssertAllPreGeneratedTypesExist = true;
});
#endif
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

var app = builder.Build();
app.UseApiRefusals();
app.UseAuthentication();
app.UseAuthorization();
app.MapApi();
app.MapGet("/health", () => Results.Ok()).ExcludeFromDescription();
if (runsCommand)
    return await app.RunJasperFxCommands(args);
// A host without complete settings for the key service stops here, before it can accept a value that it can't protect.
_ = app.Services.GetRequiredService<IKeyService>();
await app.RunAsync();
return 0;

public partial class Program;
