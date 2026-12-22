using Deydotci.Platform.Access;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Onboarding;
using Deydotci.Platform.Organisations;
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
using Wolverine;
using Wolverine.Marten;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHyper(options =>
{
    options.AddStylesheet("/platform.css");
    options.VerifyTemplates = builder.Environment.IsDevelopment();
});

builder.Services.AddMarten(options =>
{
    options.Connection(builder.Configuration.GetConnectionString("Platform")
        ?? "Host=localhost;Port=5449;Database=deydotci;Username=postgres;Password=deydotci");
    options.UseSystemTextJsonForSerialization();

    // Shared storage: each root organisation is a Marten tenant in the same database.
    options.Events.TenancyStyle = TenancyStyle.Conjoined;
    options.Projections.Snapshot<OrganisationChart>(SnapshotLifecycle.Inline);
    options.Projections.Snapshot<MemberAccess>(SnapshotLifecycle.Inline);
    options.Schema.For<OrganisationChart>().MultiTenanted();
    options.Schema.For<MemberAccess>().MultiTenanted();
    options.Schema.For<WorkforceRecord>().MultiTenanted().Index(record => record.UnitId);
    // The control plane's identities are global, so they sit outside every tenant.
    options.Schema.For<IdentityAccount>();
    options.Schema.For<IdentityMembership>().Index(link => link.IdentityKey);
    options.Schema.For<ProvisioningRequest>();
}).IntegrateWithWolverine().UseLightweightSessions();

builder.Host.UseWolverine(options => options.Policies.AutoApplyTransactions());

builder.Services.AddSingleton<MemberLookup>();
builder.Services.AddSingleton<IAuthorizationHandler, RequirePermissionAuthorization>();
builder.Services.AddAuthorization();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "deydotci";
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Events.OnRedirectToLogin = context => Endpoints.Refuse(context.HttpContext, StatusCodes.Status401Unauthorized);
        options.Events.OnRedirectToAccessDenied = context => Endpoints.Refuse(context.HttpContext, StatusCodes.Status403Forbidden);
    });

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
await app.RunAsync();
return 0;

public partial class Program;
