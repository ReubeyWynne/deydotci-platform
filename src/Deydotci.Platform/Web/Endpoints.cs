using System.Security.Claims;
using Deydotci.Platform.Access;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Onboarding;
using Deydotci.Platform.Organisations;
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

        app.MapSignIn();

        app.MapGet("/", async (HttpContext http, MemberLookup members, IControlPlaneStore store, IdentityProviders providers) =>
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
            var linked = account is null ? [] : await members.LinkedProvidersAsync(account.Identity, http.RequestAborted);
            return new HomePage(account, memberships, identities, development, Guid.NewGuid(), providers, linked);
        });

        app.MapPost("/organisations", async (HttpContext http, MemberLookup members, IControlPlaneStore store, IMessageBus bus) =>
        {
            var form = await http.Request.ReadFormAsync();
            var account = await members.AccountAsync(http.User, http.RequestAborted);
            if (account is null && !development)
                return Refused(StatusCodes.Status401Unauthorized, "Sign in before you provision an organisation.");
            if (Caller(http, account) is not { } caller || !Guid.TryParseExact(form["request"], "N", out var requestId))
                return Refused(StatusCodes.Status400BadRequest, "The form has expired. Reload the page and try again.");
            if (!Enum.TryParse<StorageChoice>(form["storage"], ignoreCase: true, out var storage))
                return Refused(StatusCodes.Status400BadRequest, "Choose shared or dedicated storage.");

            return await Run(async () =>
            {
                // Validation happens here, before anything is stored or allocated.
                var request = ProvisioningRequest.Create(requestId, caller, account?.Identity ?? IdentityId.New(),
                    form["name"].ToString(), account?.DisplayName ?? form["founder"].ToString(), storage);
                var accepted = await AcceptAsync(store, bus, request, http.RequestAborted);
                if (account is null) await DevelopmentSignInAsync(http, new IdentityId(accepted.Founder));
                return Results.Redirect($"/provisioning/{accepted.Id:N}");
            });
        });

        // Shows a request's progress to the caller who made it, and sends them to the root once it is active.
        app.MapGet("/provisioning/{request}", async (string request, HttpContext http, MemberLookup members, IControlPlaneStore store) =>
        {
            var account = await members.AccountAsync(http.User, http.RequestAborted);
            if (!Guid.TryParseExact(request, "N", out var id) || Caller(http, account) is not { } caller) return NotFound();
            await using var session = store.QuerySession();
            var record = await session.LoadAsync<ProvisioningRequest>(id, http.RequestAborted);
            if (record is null || !record.BelongsTo(caller)) return NotFound();
            return record.Status switch
            {
                ProvisioningStatus.Completed => Results.Redirect($"/orgs/{record.Root.ToTenantId()}"),
                ProvisioningStatus.Failed => Refused(StatusCodes.Status409Conflict, record.Failure ?? "Provisioning failed."),
                ProvisioningStatus.Stalled => new MessagePage("Setting up " + record.Name + " has paused",
                    record.Failure ?? "Provisioning paused.", StatusCodes.Status200OK,
                    Forms.Form($"/provisioning/{id:N}/retry", [Forms.Submit("Try again")], "Retry provisioning")),
                _ => Pending(http, record),
            };
        });

        // The founder's retry of a stalled request. It resumes the same saga with the same IDs.
        app.MapPost("/provisioning/{request}/retry", async (string request, HttpContext http, MemberLookup members, IControlPlaneStore store,
            IMessageBus bus) =>
        {
            var account = await members.AccountAsync(http.User, http.RequestAborted);
            if (!Guid.TryParseExact(request, "N", out var id) || Caller(http, account) is not { } caller) return NotFound();
            await using (var session = store.QuerySession())
            {
                var record = await session.LoadAsync<ProvisioningRequest>(id, http.RequestAborted);
                if (record is null || !record.BelongsTo(caller)) return NotFound();
            }
            await bus.InvokeAsync(new ResumeProvisioning(id), http.RequestAborted);
            return Results.Redirect($"/provisioning/{id:N}");
        });

        if (development)
        {
            app.MapPost("/dev/sign-in", async (HttpContext http, IControlPlaneStore store) =>
            {
                var form = await http.Request.ReadFormAsync();
                if (!Guid.TryParseExact(form["identity"], "N", out var id)) return Results.BadRequest();
                await using var session = store.QuerySession();
                if (await session.LoadAsync<IdentityAccount>(id, http.RequestAborted) is null) return Results.NotFound();
                await DevelopmentSignInAsync(http, new IdentityId(id));
                return Results.Redirect("/");
            });
        }

        app.MapPost("/sign-out", async (HttpContext http) =>
        {
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            await ProviderSignIn.ForgetPendingAsync(http);
            return Results.Redirect("/");
        });

        MapInvitations(app);

        var org = app.MapGroup("/orgs/{org}").RequireAuthorization();

        org.MapGet("", async (string org, int? page, HttpContext http, MemberLookup members, IMessageBus bus, IdentityProviders providers, TimeProvider clock) =>
            await AsMember(http, members, org, async (tenant, member) =>
            {
                var view = await bus.InvokeForTenantAsync<OrganisationOverview>(tenant.ToTenantId(),
                    new GetOrganisationOverview(tenant, member.Access.Membership, page ?? 1), http.RequestAborted);
                return new OrganisationPage(view, clock.GetUtcNow(), providers, development);
            }));

        org.MapPost("/units", [RequirePermission(Permissions.OrganisationManage)] async (string org, HttpContext http, MemberLookup members, IMessageBus bus) =>
            await Submit(http, members, org, bus, (tenant, member, form) =>
                new AddUnit(tenant, member, OrganisationUnitId.New(), ParseId<OrganisationUnitId>(form["parent"]), form["name"].ToString())));

        // Creates an identity that only the development sign-in can open. Real members join through an invitation.
        if (development) org.MapPost("/members", [RequirePermission(Permissions.AccessDelegate)] async (string org, HttpContext http, MemberLookup members, IMessageBus bus) =>
            await AsMember(http, members, org, async (tenant, member) =>
            {
                if (!http.Request.HasFormContentType) return Results.BadRequest();
                var form = await http.Request.ReadFormAsync(http.RequestAborted);
                // The form carries both IDs, so that a retry after a lost response finishes the same membership.
                var command = new AddMember(tenant, member.Access.Membership, ParseId<MembershipId>(form["membership"]),
                    ParseId<IdentityId>(form["identity"]), form["name"].ToString());
                // 0. Check the input with the same rule as the tenant, so a rejected form reserves nothing.
                DisplayName.Validate(command.DisplayName);
                await JoinAsync(bus, members, command, http.RequestAborted);
                return Results.Redirect($"/orgs/{tenant.ToTenantId()}");
            }));

        org.MapPost("/invitations", [RequirePermission(Permissions.AccessDelegate)] async (string org, HttpContext http, MemberLookup members, IMessageBus bus) =>
            await AsMember(http, members, org, async (tenant, member) =>
            {
                if (!http.Request.HasFormContentType) return Results.BadRequest();
                var form = await http.Request.ReadFormAsync(http.RequestAborted);
                var secret = Invitation.NewSecret();
                var name = DisplayName.Validate(form["name"]);
                await bus.InvokeAsync(new IssueInvitation(Invitation.KeyOf(secret), tenant, await members.OrganisationNameAsync(tenant, http.RequestAborted),
                    MembershipId.New(), member.Access.Membership, name), http.RequestAborted);
                http.Response.Headers.CacheControl = "no-store";
                return new InvitationIssuedPage(name, $"{http.Request.Scheme}://{http.Request.Host}/invitations/{secret}", $"/orgs/{tenant.ToTenantId()}");
            }));

        org.MapPost("/members/revoke", [RequirePermission(Permissions.AccessDelegate)] async (string org, HttpContext http, MemberLookup members, IMessageBus bus) =>
            await Submit(http, members, org, bus, (tenant, member, form) =>
                new RevokeMembership(tenant, member, ParseId<MembershipId>(form["member"]))));

        org.MapPost("/sign-in-policy", [RequirePermission(Permissions.OrganisationManage)] async (string org, HttpContext http, MemberLookup members, IMessageBus bus) =>
            await Submit(http, members, org, bus, (tenant, member, form) =>
                new SetSignInPolicy(tenant, member, form["providers"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries),
                    ParseMinutes(form["max-age"]), SessionCookie.AuthenticationsOf(http.User))));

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

    /// <summary>
    /// Refuses a request that the policy denied. When the session doesn't meet the organisation's sign-in policy, a
    /// page request goes to the organisation's page instead, which offers the sign-ins that do.
    /// </summary>
    public static Task RefuseAccess(HttpContext http)
    {
        if (http.Items.ContainsKey(typeof(SignInRequirement)) && HttpMethods.IsGet(http.Request.Method))
        {
            http.Response.Redirect($"/orgs/{http.Request.RouteValues["org"]}");
            return Task.CompletedTask;
        }
        return Refuse(http, StatusCodes.Status403Forbidden);
    }

    private static Task DevelopmentSignInAsync(HttpContext http, IdentityId identity) =>
        SessionCookie.SignInAsync(http, identity, new(SessionCookie.DevelopmentProvider, http.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow()));

    private static void MapInvitations(WebApplication app)
    {
        app.MapGet("/invitations/{secret}", async (string secret, HttpContext http, MemberLookup members, IControlPlaneStore store,
            IdentityProviders providers, TimeProvider clock) =>
        {
            var account = await members.AccountAsync(http.User, http.RequestAborted);
            await using var session = store.QuerySession();
            var invitation = await session.LoadAsync<Invitation>(Invitation.KeyOf(secret), http.RequestAborted);
            return invitation?.IsOpenTo(account?.Identity, clock.GetUtcNow()) == true
                ? new InvitationPage(invitation, $"/invitations/{secret}", account, providers)
                : NotFound();
        });

        app.MapPost("/invitations/{secret}/accept", async (string secret, HttpContext http, MemberLookup members, IControlPlaneStore store,
            IMessageBus bus, TimeProvider clock) =>
            await Run(async () =>
            {
                if (await members.AccountAsync(http.User, http.RequestAborted) is not { } account)
                    return Refused(StatusCodes.Status401Unauthorized, "Sign in before you accept an invitation.");
                Invitation? invitation;
                await using (var session = store.QuerySession())
                    invitation = await session.LoadAsync<Invitation>(Invitation.KeyOf(secret), http.RequestAborted);
                if (invitation?.IsOpenTo(account.Identity, clock.GetUtcNow()) != true) return NotFound();
                if (!await members.MayInviteAsync(invitation.Organisation, invitation.Inviter, http.RequestAborted))
                    return Refused(StatusCodes.Status403Forbidden, "The person who invited you can't add members any more. Ask for a new invitation.");
                await bus.InvokeAsync(new ClaimInvitation(invitation.Id, account.Identity), http.RequestAborted);
                await JoinAsync(bus, members, new AddMember(invitation.Organisation, invitation.Inviter, invitation.Membership, account.Identity,
                    invitation.DisplayName), http.RequestAborted);
                return Results.Redirect($"/orgs/{invitation.Organisation.ToTenantId()}");
            }));
    }

    /// <summary>
    /// Joins an identity to an organisation. Each step is idempotent, so running it again with the same command
    /// finishes an interrupted join.
    /// </summary>
    private static async Task JoinAsync(IMessageBus bus, MemberLookup members, AddMember command, CancellationToken cancellation)
    {
        var tenant = command.Organisation;
        var organisationName = await members.OrganisationNameAsync(tenant, cancellation);
        var reserve = new ReserveMembership(command.Identity, tenant, command.Membership, organisationName);
        // 1. Claim the identity for this membership, so a conflicting join fails before the tenant changes.
        try
        {
            await bus.InvokeAsync(reserve, cancellation);
        }
        catch (Exception ex) when (IsCollision(ex))
        {
            // A concurrent join reserved it first. Deciding again accepts the same membership or rejects another.
            await bus.InvokeAsync(reserve, cancellation);
        }
        // 2. Start the membership. 3. Confirm the identity link. 4. Mark the membership as linked.
        await bus.InvokeForTenantAsync(tenant.ToTenantId(), command, cancellation);
        await bus.InvokeAsync(new JoinOrganisation(command.Identity, command.DisplayName, tenant, command.Membership, organisationName), cancellation);
        await bus.InvokeForTenantAsync(tenant.ToTenantId(), new ConfirmMembership(tenant, command.Membership), cancellation);
    }

    private static async Task<IResult> AsMember(HttpContext http, MemberLookup members, string org,
        Func<RootOrganisationId, SignedInMember, Task<IResult>> action)
    {
        if (!Guid.TryParseExact(org, "N", out var id)) return NotFound();
        var tenant = new RootOrganisationId(id);
        var (member, requirement) = await members.FindAsync(http.User, tenant, http.RequestAborted);
        if (requirement is not null)
            return new SignInRequiredPage(await members.OrganisationNameAsync(tenant, http.RequestAborted), $"/orgs/{tenant.ToTenantId()}",
                requirement, http.RequestServices.GetRequiredService<IdentityProviders>());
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

    internal static async Task<IResult> Run(Func<Task<IResult>> action)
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
        catch (Exception ex) when (IsCollision(ex))
        {
            return Refused(StatusCodes.Status409Conflict, "Someone else changed this first. Reload the page and try again. ");
        }
    }

    /// <summary>
    /// Whether a write lost a race with a concurrent write of the same document or stream. Marten wraps several such
    /// failures from one transaction in an <see cref="AggregateException"/>.
    /// </summary>
    private static bool IsCollision(Exception ex) => ex switch
    {
        ConcurrencyException or ExistingStreamIdCollisionException or DocumentAlreadyExistsException => true,
        AggregateException aggregate => aggregate.InnerExceptions.All(IsCollision),
        _ => false,
    };

    private const string BootstrapCookie = "deydotci.bootstrap";

    /// <summary>
    /// Who is provisioning. The bootstrap cookie comes first, so that a repeat after the first response signed the
    /// visitor in still matches the request that they made before they had an identity.
    /// </summary>
    private static string? Caller(HttpContext http, IdentityAccount? account) =>
        http.Request.Cookies[BootstrapCookie] is { Length: > 0 } bootstrap ? "bootstrap:" + bootstrap
        : account is not null ? "identity:" + account.Id.ToString("N")
        : null;

    /// <summary>
    /// Accepts a request by starting its saga, or finds the request that an earlier submission of the same form
    /// accepted. Of two concurrent submissions, one inserts the request and the saga, and the other reads them.
    /// </summary>
    private static async Task<ProvisioningRequest> AcceptAsync(IControlPlaneStore store, IMessageBus bus, ProvisioningRequest request,
        CancellationToken cancellation)
    {
        for (var attempt = 0; ; attempt++)
        {
            await using (var session = store.QuerySession())
            {
                if (await session.LoadAsync<ProvisioningRequest>(request.Id, cancellation) is { } stored)
                    return stored.IsRetryOf(request)
                        ? stored
                        : throw new InvalidCommandException("This form was already used to provision another organisation. Reload the page and try again.");
            }
            try
            {
                await bus.InvokeAsync(new StartProvisioning(request), cancellation);
                return request;
            }
            catch (Exception ex) when (attempt == 0 && IsCollision(ex))
            {
                // A concurrent submission accepted it first. Read what it stored.
            }
        }
    }

    private static IResult Pending(HttpContext http, ProvisioningRequest request)
    {
        // Browsers follow the Refresh header, so the page checks again without script.
        http.Response.Headers["Refresh"] = "1";
        return new MessagePage("Setting up " + request.Name,
            request.Storage == StorageChoice.Dedicated
                ? "Creating its own database and the founding administrator's access. This page opens it when it's ready."
                : "Creating the founding administrator's access. This page opens it when it's ready.",
            StatusCodes.Status200OK);
    }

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

    private static int? ParseMinutes(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null
        : int.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var minutes) ? minutes
        : throw new InvalidCommandException("The form has an invalid number of minutes.");

    private static DateTimeOffset StartOf(DateOnly date) => new(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    private static T ParseId<T>(string? value) where T : struct, IGuidId<T> =>
        Guid.TryParseExact(value, "N", out var id) ? T.From(id) : throw new InvalidCommandException("The form has an invalid ID.");

    internal static IResult NotFound() =>
        new MessagePage("Not found", "This page doesn't exist, or you don't have access to it.", StatusCodes.Status404NotFound);

    internal static IResult Refused(int status, string message) =>
        new MessagePage(status switch
        {
            StatusCodes.Status403Forbidden => "Access denied",
            StatusCodes.Status409Conflict => "Changed by someone else",
            StatusCodes.Status401Unauthorized => "Sign in first",
            _ => "Can't do that",
        }, message, status);
}
