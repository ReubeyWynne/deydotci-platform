using System.Security.Claims;
using Deydotci.Platform.Access;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Onboarding;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Protection;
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
        if (development) org.MapPost("/members", [RequirePermission(Permissions.AccessDelegate)] async (string org, HttpContext http, MemberLookup members, IControlPlaneStore store, IMessageBus bus) =>
            await AsMember(http, members, org, async (tenant, member) =>
            {
                if (!http.Request.HasFormContentType) return Results.BadRequest();
                var form = await http.Request.ReadFormAsync(http.RequestAborted);
                // The form carries both IDs, so that a retry after a lost response finishes the same membership.
                var command = new AddMember(tenant, member.Access.Membership, ParseId<MembershipId>(form["membership"]),
                    ParseId<IdentityId>(form["identity"]), form["name"].ToString());
                var join = MembershipJoin.Create(tenant, await members.OrganisationNameAsync(tenant, http.RequestAborted),
                    command.Membership, command.Identity, command.Actor, command.DisplayName);
                await AcceptAsync(store, bus, join, http.RequestAborted);
                // The administrator has no progress page for somebody else's join, so this form waits for the outcome.
                var outcome = await OutcomeAsync(store, join.Id, http.RequestAborted);
                return outcome.Status == JoinStatus.Completed
                    ? Results.Redirect($"/orgs/{tenant.ToTenantId()}")
                    : Refused(StatusCodes.Status400BadRequest, outcome.Failure ?? "The member hasn't joined yet. Submit the same form again.");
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

        org.MapGet("/workers/{worker}", [RequirePermission(Permissions.WorkforceRead)] async (string org, string worker, HttpContext http, MemberLookup members, IdentityProviders providers, IMessageBus bus) =>
            await AsMember(http, members, org, async (tenant, member) =>
            {
                if (!Guid.TryParseExact(worker, "N", out var id)) return NotFound();
                var detail = await bus.InvokeForTenantAsync<WorkerDetail?>(tenant.ToTenantId(),
                    new GetWorker(tenant, member.Access.Membership, new WorkerId(id), SessionCookie.AuthenticationsOf(http.User)), http.RequestAborted);
                return detail is null ? NotFound() : new WorkerPageView($"/orgs/{org}", member.Access.DisplayName, detail,
                    providers.Linked(await members.LinkedProvidersAsync(member.Account.Identity, http.RequestAborted)));
            }));

        org.MapPost("/workers/{worker}/details", [RequirePermission(Permissions.WorkforceWrite)] async (string org, string worker, HttpContext http, MemberLookup members, IMessageBus bus) =>
            await Submit(http, members, org, bus, (tenant, member, form) =>
                new RecordWorkerDetail(tenant, member, ParseId<WorkerId>(worker), ParseChoice<DetailCategory>(form["category"]), new Sensitive(form["value"].ToString())),
                $"/workers/{worker}"));

        // This asks only for read access. The handler decides on disclosure, so that the audit also holds the refusals.
        org.MapPost("/workers/{worker}/disclosures", [RequirePermission(Permissions.WorkforceRead)] async (string org, string worker, HttpContext http, MemberLookup members, IdentityProviders providers, IMessageBus bus) =>
            await AsMember(http, members, org, async (tenant, member) =>
            {
                if (!http.Request.HasFormContentType) return Results.BadRequest();
                var form = await http.Request.ReadFormAsync(http.RequestAborted);
                var command = new DiscloseWorkerDetail(tenant, member.Access.Membership, ParseId<WorkerId>(worker), DisclosureId.New(),
                    ParseChoice<DetailCategory>(form["category"]), ParseChoice<DisclosurePurpose>(form["purpose"]), SessionCookie.AuthenticationsOf(http.User));
                var answer = await bus.InvokeForTenantAsync<Disclosure>(tenant.ToTenantId(), command, http.RequestAborted);
                http.Response.Headers.CacheControl = "no-store";
                var path = $"/orgs/{org}/workers/{worker}";
                return answer.Outcome switch
                {
                    DisclosureOutcome.Disclosed => new DisclosedDetailPage(path, member.Access.DisplayName, command.Category, command.Purpose, answer.Value!),
                    DisclosureOutcome.StepUpRequired => new StepUpPage(member.Access.DisplayName, answer.StepUp!, path,
                        providers.Linked(await members.LinkedProvidersAsync(member.Account.Identity, http.RequestAborted))),
                    DisclosureOutcome.AccessDenied => Refused(StatusCodes.Status403Forbidden, answer.Explanation),
                    _ => NotFound(),
                };
            }));

        org.MapGet("/disclosures", [RequirePermission(Permissions.WorkforceAudit)] async (string org, int? page, HttpContext http, MemberLookup members, IMessageBus bus) =>
            await AsMember(http, members, org, async (tenant, member) =>
                new DisclosureAuditPage($"/orgs/{org}", member.Access.DisplayName, await bus.InvokeForTenantAsync<DisclosurePage>(tenant.ToTenantId(),
                    new ListDisclosures(tenant, member.Access.Membership, page ?? 1), http.RequestAborted))));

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
        SessionCookie.SignInAsync(http, identity, new(SessionAuthentication.Development, http.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow()));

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
                await bus.InvokeAsync(new ClaimInvitation(invitation.Id, account.Identity), http.RequestAborted);
                var join = await AcceptAsync(store, bus, MembershipJoin.Create(invitation.Organisation, invitation.OrganisationName,
                    invitation.Membership, account.Identity, invitation.Inviter, invitation.DisplayName), http.RequestAborted);
                return join.Status == JoinStatus.Completed && !await members.HoldsAsync(join, http.RequestAborted)
                    ? Refused(StatusCodes.Status400BadRequest, "This invitation was already used, and that membership has ended. Ask for a new invitation.")
                    : Results.Redirect($"/joins/{join.Id:N}");
            }));

        // Shows a join's progress to the person who is joining, and sends them to the organisation once it is done.
        app.MapGet("/joins/{join}", async (string join, HttpContext http, IControlPlaneStore store) =>
        {
            if (await OwnJoinAsync(join, http, store) is not { } record) return NotFound();
            switch (record.Status)
            {
                case JoinStatus.Completed:
                    return Results.Redirect($"/orgs/{record.Root.ToTenantId()}");
                case JoinStatus.Rejected:
                    return Refused(StatusCodes.Status409Conflict, record.Failure ?? "You can't join this organisation.");
                case JoinStatus.Stalled:
                    return new MessagePage($"Joining {record.OrganisationName} has paused", record.Failure ?? "Joining paused.",
                        StatusCodes.Status200OK, Forms.Form($"/joins/{record.Id:N}/retry", [Forms.Submit("Try again")], "Retry joining"));
                default:
                    http.Response.Headers["Refresh"] = "1";
                    return new MessagePage($"Joining {record.OrganisationName}", "This page opens the organisation when it's ready.",
                        StatusCodes.Status200OK);
            }
        });

        app.MapPost("/joins/{join}/retry", async (string join, HttpContext http, IControlPlaneStore store, IMessageBus bus) =>
        {
            if (await OwnJoinAsync(join, http, store) is not { } record) return NotFound();
            await bus.InvokeAsync(new ResumeJoin(record.Id), http.RequestAborted);
            return Results.Redirect($"/joins/{record.Id:N}");
        });
    }

    /// <summary>The join, when it belongs to the signed-in identity.</summary>
    private static async Task<MembershipJoin?> OwnJoinAsync(string join, HttpContext http, IControlPlaneStore store)
    {
        if (!Guid.TryParseExact(join, "N", out var id) || SessionCookie.IdentityOf(http.User) is not { } identity) return null;
        await using var session = store.QuerySession();
        var record = await session.LoadAsync<MembershipJoin>(id, http.RequestAborted);
        return record?.Identity == identity.Value ? record : null;
    }

    /// <summary>
    /// Starts a join, or finds the one that an earlier submission started and resumes it when it has stalled. The saga
    /// and its first message commit together, so the join no longer depends on this request.
    /// </summary>
    private static async Task<MembershipJoin> AcceptAsync(IControlPlaneStore store, IMessageBus bus, MembershipJoin join, CancellationToken cancellation)
    {
        for (var attempt = 0; ; attempt++)
        {
            await using (var session = store.QuerySession())
            {
                if (await session.LoadAsync<MembershipJoin>(join.Id, cancellation) is { } stored)
                {
                    if (!stored.IsRetryOf(join)) throw new InvalidCommandException("The membership already exists.");
                    if (stored.Status == JoinStatus.Stalled) await bus.InvokeAsync(new ResumeJoin(join.Id), cancellation);
                    return stored;
                }
            }
            try
            {
                await bus.InvokeAsync(new StartJoin(join), cancellation);
                return join;
            }
            catch (Exception ex) when (attempt == 0 && Collision.Is(ex))
            {
                // A concurrent submission started it first. Read what it stored.
            }
        }
    }

    /// <summary>Waits up to ten seconds for a join to end, and returns its latest record.</summary>
    private static async Task<MembershipJoin> OutcomeAsync(IControlPlaneStore store, Guid join, CancellationToken cancellation)
    {
        for (var attempt = 0; ; attempt++)
        {
            await using (var session = store.QuerySession())
            {
                var record = (await session.LoadAsync<MembershipJoin>(join, cancellation))!;
                if (record.Status is JoinStatus.Completed or JoinStatus.Rejected || attempt == 200) return record;
            }
            await Task.Delay(50, cancellation);
        }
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
        Func<RootOrganisationId, MembershipId, IFormCollection, object> command, string returnTo = "") =>
        AsMember(http, members, org, async (tenant, member) =>
        {
            if (!http.Request.HasFormContentType) return Results.BadRequest();
            var form = await http.Request.ReadFormAsync(http.RequestAborted);
            await bus.InvokeForTenantAsync(tenant.ToTenantId(), command(tenant, member.Access.Membership, form), http.RequestAborted);
            return Results.Redirect($"/orgs/{tenant.ToTenantId()}{returnTo}");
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
        catch (ProtectionException)
        {
            return Refused(StatusCodes.Status503ServiceUnavailable, "This detail can't be saved or read at the moment. Try again later.");
        }
        catch (Exception ex) when (Collision.Is(ex))
        {
            return Refused(StatusCodes.Status409Conflict, "Someone else changed this first. Reload the page and try again. ");
        }
    }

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
            catch (Exception ex) when (attempt == 0 && Collision.Is(ex))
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

    /// <summary>Reads a choice by its name. Enum.TryParse also accepts numbers, so this refuses any value that isn't a known name.</summary>
    private static T ParseChoice<T>(string? value) where T : struct, Enum =>
        Enum.GetNames<T>().Contains(value) ? Enum.Parse<T>(value!) : throw new InvalidCommandException("The form has an invalid choice.");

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
