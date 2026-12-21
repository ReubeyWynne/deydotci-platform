using System.Security.Claims;
using Deydotci.Platform.Access;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Onboarding;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Workforce;
using JasperFx;
using JasperFx.Events;
using Marten;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Wolverine;
using Wolverine.Persistence;

namespace Deydotci.Platform.Web;

/// <summary>
/// The browser-facing endpoints. Each one turns a form into a command or query and hands it to Wolverine for the
/// organisation's tenant. Wolverine handlers check access again, so a message from any other entry point meets
/// the same policy.
/// </summary>
public static class Endpoints
{
    public static WebApplication MapPlatform(this WebApplication app)
    {
        var development = app.Configuration.GetValue<bool>("Auth:DevelopmentSignIn");

        app.MapGet("/", async (HttpContext http, MemberLookup members, IDocumentStore store) =>
        {
            var account = await members.AccountAsync(http.User, http.RequestAborted);
            IdentityAccount[] identities = [];
            if (development)
            {
                await using var session = store.QuerySession();
                identities = [.. (await session.Query<IdentityAccount>().ToListAsync(http.RequestAborted)).OrderBy(i => i.DisplayName)];
            }
            return new HomePage(account, identities, development);
        });

        app.MapPost("/organisations", async (HttpContext http, MemberLookup members, IMessageBus bus) =>
        {
            var form = await http.Request.ReadFormAsync();
            var account = await members.AccountAsync(http.User, http.RequestAborted);
            if (account is null && !development)
                return Refused(StatusCodes.Status401Unauthorized, "Sign in before you provision an organisation.");
            var founder = account?.Identity ?? IdentityId.New();
            var command = new ProvisionOrganisation(RootOrganisationId.New(), OrganisationUnitId.New(), form["name"].ToString(),
                founder, account?.DisplayName ?? form["founder"].ToString(), MembershipId.New(), GrantId.New());
            return await Run(async () =>
            {
                await bus.InvokeForTenantAsync(command.Organisation.ToTenantId(), command, http.RequestAborted);
                if (account is null) await SignInAsync(http, founder);
                return Results.Redirect($"/orgs/{command.Organisation.ToTenantId()}");
            });
        });

        if (development)
        {
            app.MapPost("/dev/sign-in", async (HttpContext http, IDocumentStore store) =>
            {
                var form = await http.Request.ReadFormAsync();
                if (!Guid.TryParseExact(form["identity"], "N", out var id)) return Results.BadRequest();
                await using var session = store.QuerySession();
                if (await session.LoadAsync<IdentityAccount>(id, http.RequestAborted) is null) return Results.NotFound();
                await SignInAsync(http, new IdentityId(id));
                return Results.Redirect("/");
            });
        }

        app.MapPost("/sign-out", async (HttpContext http) =>
        {
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Redirect("/");
        });

        var org = app.MapGroup("/orgs/{org}").RequireAuthorization();

        org.MapGet("", async (string org, int? page, HttpContext http, MemberLookup members, IMessageBus bus, TimeProvider clock) =>
            await AsMember(http, members, org, async (tenant, member) =>
            {
                var view = await bus.InvokeForTenantAsync<OrganisationOverview>(tenant.ToTenantId(),
                    new GetOrganisationOverview(tenant, member.Access.Membership, page ?? 1), http.RequestAborted);
                return new OrganisationPage(view, clock.GetUtcNow());
            }));

        org.MapPost("/units", [RequirePermission(Permissions.OrganisationManage)] async (string org, HttpContext http, MemberLookup members, IMessageBus bus) =>
            await Submit(http, members, org, bus, (tenant, member, form) =>
                new AddUnit(tenant, member, OrganisationUnitId.New(), ParseId<OrganisationUnitId>(form["parent"]), form["name"].ToString())));

        org.MapPost("/members", [RequirePermission(Permissions.AccessDelegate)] async (string org, HttpContext http, MemberLookup members, IMessageBus bus) =>
            await Submit(http, members, org, bus, (tenant, member, form) =>
                new AddMember(tenant, member, MembershipId.New(), IdentityId.New(), form["name"].ToString())));

        org.MapPost("/grants", [RequirePermission(Permissions.AccessDelegate)] async (string org, HttpContext http, MemberLookup members, IMessageBus bus) =>
            await Submit(http, members, org, bus, (tenant, member, form) =>
            {
                var unit = ParseId<OrganisationUnitId>(form["unit"]);
                return new GrantAccess(tenant, member, ParseId<MembershipId>(form["member"]), ParseId<GrantId>(form["grant"]),
                    new RoleId(form["role"].ToString()),
                    form["scope"] == "only" ? AccessScope.Only(unit) : AccessScope.Subtree(unit));
            }));

        org.MapPost("/grants/revoke", [RequirePermission(Permissions.AccessDelegate)] async (string org, HttpContext http, MemberLookup members, IMessageBus bus) =>
            await Submit(http, members, org, bus, (tenant, member, form) =>
                new RevokeAccess(tenant, member, ParseId<MembershipId>(form["member"]), ParseId<GrantId>(form["grant"]))));

        org.MapPost("/workers", [RequirePermission(Permissions.WorkforceWrite)] async (string org, HttpContext http, MemberLookup members, IMessageBus bus) =>
            await Submit(http, members, org, bus, (tenant, member, form) =>
                new RegisterWorker(tenant, member, ParseId<WorkerId>(form["worker"]), ParseId<OrganisationUnitId>(form["unit"]), form["name"].ToString())));

        org.MapGet("/workers/{worker}", [RequirePermission(Permissions.WorkforceRead)] async (string org, string worker, HttpContext http, MemberLookup members, IMessageBus bus) =>
            await AsMember(http, members, org, async (tenant, member) =>
            {
                if (!Guid.TryParseExact(worker, "N", out var id)) return NotFound();
                var detail = await bus.InvokeForTenantAsync<WorkerDetail?>(tenant.ToTenantId(),
                    new GetWorker(tenant, member.Access.Membership, new WorkerId(id)), http.RequestAborted);
                return detail is null ? NotFound() : new WorkerPageView($"/orgs/{org}", member.Access.DisplayName, detail);
            }));

        org.MapGet("/workers.csv", [RequirePermission(Permissions.WorkforceRead)] async (string org, HttpContext http, MemberLookup members, IMessageBus bus) =>
            await AsMember(http, members, org, async (tenant, member) =>
            {
                var csv = await bus.InvokeForTenantAsync<string>(tenant.ToTenantId(),
                    new ExportWorkers(tenant, member.Access.Membership), http.RequestAborted);
                return Results.Text(csv, "text/csv; charset=utf-8");
            }));

        return app;
    }

    /// <summary>Answers a refused request with a status code instead of a redirect to a sign-in page.</summary>
    public static Task Refuse(HttpContext http, int status)
    {
        http.Response.StatusCode = status;
        return Task.CompletedTask;
    }

    private static async Task SignInAsync(HttpContext http, IdentityId identity)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(MemberLookup.IdentityClaim, identity.Value.ToString("N"))], CookieAuthenticationDefaults.AuthenticationScheme));
        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);
    }

    private static async Task<IResult> AsMember(HttpContext http, MemberLookup members, string org,
        Func<RootOrganisationId, SignedInMember, Task<IResult>> action)
    {
        if (!Guid.TryParseExact(org, "N", out var id)) return NotFound();
        var tenant = new RootOrganisationId(id);
        var member = await members.FindAsync(http.User, tenant, http.RequestAborted);
        return member is null ? NotFound() : await Run(() => action(tenant, member));
    }

    private static Task<IResult> Submit(HttpContext http, MemberLookup members, string org, IMessageBus bus,
        Func<RootOrganisationId, MembershipId, IFormCollection, object> command) =>
        AsMember(http, members, org, async (tenant, member) =>
        {
            if (!http.Request.HasFormContentType) return Results.BadRequest();
            var form = await http.Request.ReadFormAsync(http.RequestAborted);
            await bus.InvokeForTenantAsync(tenant.ToTenantId(), command(tenant, member.Access.Membership, form), http.RequestAborted);
            return Results.Redirect($"/orgs/{tenant.ToTenantId()}");
        });

    private static async Task<IResult> Run(Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (AccessDeniedException ex)
        {
            return Refused(StatusCodes.Status403Forbidden, ex.Message);
        }
        catch (InvalidCommandException ex)
        {
            return Refused(StatusCodes.Status400BadRequest, ex.Message);
        }
        catch (RequiredDataMissingException)
        {
            return Refused(StatusCodes.Status404NotFound, "This organisation, member or record doesn't exist.");
        }
        catch (Exception ex) when (ex is ConcurrencyException or ExistingStreamIdCollisionException)
        {
            return Refused(StatusCodes.Status409Conflict, "Someone else changed this first. Reload the page and try again. ");
        }
    }

    private static T ParseId<T>(string? value) where T : struct, IGuidId<T> =>
        Guid.TryParseExact(value, "N", out var id) ? T.From(id) : throw new InvalidCommandException("The form has an invalid ID.");

    private static IResult NotFound() =>
        new MessagePage("Not found", "This page doesn't exist, or you don't have access to it.", StatusCodes.Status404NotFound);

    private static IResult Refused(int status, string message) =>
        new MessagePage(status switch
        {
            StatusCodes.Status403Forbidden => "Access denied",
            StatusCodes.Status409Conflict => "Changed by someone else",
            StatusCodes.Status401Unauthorized => "Sign in first",
            _ => "Can't do that",
        }, message, status);
}
