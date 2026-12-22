using System.Security.Claims;
using Deydotci.Platform.Access;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Onboarding;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Tenancy;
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

        app.MapGet("/", async (HttpContext http, MemberLookup members, IControlPlaneStore store) =>
        {
            var account = await members.AccountAsync(http.User, http.RequestAborted);
            var memberships = account is null ? [] : await members.MembershipsAsync(account.Identity, http.RequestAborted);
            IdentityAccount[] identities = [];
            if (development)
            {
                await using var session = store.QuerySession();
                identities = [.. (await session.Query<IdentityAccount>().ToListAsync(http.RequestAborted)).OrderBy(i => i.DisplayName)];
                if (account is null) EnsureBootstrapCookie(http);
            }
            // A random ID, not a sequential one, so that nobody can guess another visitor's pending request.
            return new HomePage(account, memberships, identities, development, Guid.NewGuid());
        });

        app.MapPost("/organisations", async (HttpContext http, MemberLookup members, IControlPlaneStore store, OrganisationProvisioning provisioning) =>
        {
            var form = await http.Request.ReadFormAsync();
            var account = await members.AccountAsync(http.User, http.RequestAborted);
            if (account is null && !development)
                return Refused(StatusCodes.Status401Unauthorized, "Sign in before you provision an organisation.");
            // The bootstrap cookie comes first, so that a retry after the first response signed the visitor in
            // still matches the request that the visitor made before they had an identity.
            var caller = http.Request.Cookies[BootstrapCookie] is { Length: > 0 } bootstrap ? "bootstrap:" + bootstrap
                : account is not null ? "identity:" + account.Id.ToString("N") : null;
            if (caller is null || !Guid.TryParseExact(form["request"], "N", out var requestId))
                return Refused(StatusCodes.Status400BadRequest, "The form has expired. Reload the page and try again.");
            if (!Enum.TryParse<StorageChoice>(form["storage"], ignoreCase: true, out var storage))
                return Refused(StatusCodes.Status400BadRequest, "Choose shared or dedicated storage.");

            return await Run(async () =>
            {
                var request = await ProvisioningRequests.ClaimAsync(store, ProvisioningRequest.Create(requestId, caller,
                    account?.Identity ?? IdentityId.New(), form["name"].ToString(), account?.DisplayName ?? form["founder"].ToString(), storage),
                    http.RequestAborted);
                var placement = await provisioning.RunAsync(request, http.RequestAborted);
                var command = request.Command();
                if (account is null) await SignInAsync(http, command.Founder);
                return Results.Redirect($"/orgs/{placement.Organisation.ToTenantId()}");
            });
        });

        if (development)
        {
            app.MapPost("/dev/sign-in", async (HttpContext http, IControlPlaneStore store) =>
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
            await AsMember(http, members, org, async (tenant, member) =>
            {
                if (!http.Request.HasFormContentType) return Results.BadRequest();
                var form = await http.Request.ReadFormAsync(http.RequestAborted);
                // The form carries both IDs, so that a retry after a lost response finishes the same membership.
                var command = new AddMember(tenant, member.Access.Membership, ParseId<MembershipId>(form["membership"]),
                    ParseId<IdentityId>(form["identity"]), form["name"].ToString());
                await bus.InvokeForTenantAsync(tenant.ToTenantId(), command, http.RequestAborted);
                await bus.InvokeAsync(new JoinOrganisation(command.Identity, command.DisplayName, tenant, command.Membership,
                    await members.OrganisationNameAsync(tenant, http.RequestAborted)), http.RequestAborted);
                return Results.Redirect($"/orgs/{tenant.ToTenantId()}");
            }));

        org.MapPost("/grants", [RequirePermission(Permissions.AccessDelegate)] async (string org, HttpContext http, MemberLookup members, IMessageBus bus, TimeProvider clock) =>
            await Submit(http, members, org, bus, (tenant, member, form) =>
            {
                var unit = ParseId<OrganisationUnitId>(form["unit"]);
                var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
                // A blank start or today means now, because the start of today has already passed. Any other date
                // passes through, so that the domain rejects a date in the past.
                var from = ParseDate(form["from"]) is { } start && start != today ? StartOf(start) : (DateTimeOffset?)null;
                var until = ParseDate(form["until"]) is { } end ? StartOf(end) : (DateTimeOffset?)null;
                return new GrantAccess(tenant, member, ParseId<MembershipId>(form["member"]), ParseId<GrantId>(form["grant"]),
                    new RoleId(form["role"].ToString()),
                    form["scope"] == "only" ? AccessScope.Only(unit) : AccessScope.Subtree(unit), from, until);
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
        catch (Exception ex) when (ex is ConcurrencyException or ExistingStreamIdCollisionException or DocumentAlreadyExistsException)
        {
            return Refused(StatusCodes.Status409Conflict, "Someone else changed this first. Reload the page and try again. ");
        }
    }

    private const string BootstrapCookie = "deydotci.bootstrap";

    /// <summary>
    /// Gives a visitor who isn't signed in a random cookie, so that a provisioning request can be bound to them
    /// before they have an identity.
    /// </summary>
    private static void EnsureBootstrapCookie(HttpContext http)
    {
        if (http.Request.Cookies.ContainsKey(BootstrapCookie)) return;
        http.Response.Cookies.Append(BootstrapCookie, Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
            new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, Secure = http.Request.IsHttps, IsEssential = true });
    }

    private static DateOnly? ParseDate(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null
        : DateOnly.TryParseExact(value, "yyyy-MM-dd", out var date) ? date
        : throw new InvalidCommandException("The form has an invalid date.");

    private static DateTimeOffset StartOf(DateOnly date) => new(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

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
