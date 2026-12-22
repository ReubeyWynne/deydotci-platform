# Decisions for milestone 0

This page describes the milestone 0 implementation. The [architecture decision records](adr/README.md) explain the intended boundaries, trade-offs and open proposals.

## What milestone 0 builds

Milestone 0 is a walking skeleton of the first product milestone. A founding administrator provisions a root organisation, builds a small chart, invites members and delegates access to one subtree. Every list, total, export and direct URL applies the member's scope.

## Choices made

- **One host for now.** `Deydotci.Platform` is one ASP.NET Core host. It serves Hyper pages, runs Wolverine handlers and stores everything in Marten on PostgreSQL. The plan's separate Hyper BFF and Wolverine.HTTP API come later.
- **Modules are namespaces with tested boundaries.** `Tenancy` and `Organisations` depend on no other module. `Identity` uses only the control plane's store from `Tenancy`. `Access` reads the chart, and never identities or placements. `Workforce` uses `Access`. `Onboarding` composes `Tenancy`, `Identity` and `Access`. Only `Web` composes everything. `Modules.test.cs` fails when a type crosses these lines.
- **Hybrid tenancy through Marten's sharded pool.** Each root organisation is a Marten tenant whose ID is its `RootOrganisationId` and never changes. At provisioning, the founder chooses shared storage, a conjoined tenant in `{prefix}shared`, or dedicated storage, a database of its own. The control plane assigns the tenant explicitly, so no tenant reaches a database by hashing.
- **A control plane with its own store.** `IControlPlaneStore` is a second Marten store in the `control` schema. It holds identities, identity links, provisioning requests and placements. A handler writes to one store only, so provisioning is a Wolverine saga in the control plane, keyed by the request ID. Its steps travel on durable local queues: prepare storage, commit founding access, link the founder, confirm the membership. Each step is safe to repeat, and a host that stops part of the way through leaves its step stored for the next host. The saga activates a root only after every confirmation for that root and founder, and only a reply about the awaited step moves it. The saga is revisioned, so racing replies can't both move it. A step that runs out of retries is dead-lettered, and the saga hears about it through Wolverine's typed `Fault<T>` replies. The request then shows a stalled status, and the founder's retry resumes it with the same IDs.
- **Wolverine stores its envelopes in the main database.** Sharded tenancy has no default database, so `IntegrateWithWolverine` names the control plane's connection string as Wolverine's main database.
- **Event streams for lifecycle history.** The chart and each membership are event streams with inline snapshots. Workforce records and identities are documents.
- **Pure decisions.** `Delegation`, `AccessPolicy`, `Registration`, `Provisioning`, `IdentityMembership.DecideReserve` and `DecideConfirm`, `ProvisioningProgress.Advance` and `OrganisationChart.DecideAddUnit` take loaded state and return a fact or throw. Wolverine loads that state from attributes on each `Handle` parameter: `[ReadModel]` reads a stream with `FetchLatest`, `[WriteModel]` loads the stream that the handler appends to, and `[Entity]` loads a document. A missing actor or organisation throws, so Wolverine never drops a command without a word.
- **Events carry facts only.** Aggregates evolve their own state. No event has an `ApplyTo` method.
- **Typed IDs are record structs around a GUID.** JSON writes them as bare GUIDs. `OrganisationChart` and `MemberAccess` use them as their Marten identity, and Wolverine binds them by command member name. A typed ID must have exactly one public property, or Wolverine and Marten refuse it. `NewId.Next()` calls JasperFx's `SequentialGuid.NextPostgresOrder()`. Callers generate IDs once, so a retried command reuses them. Vogen and ULID are not adopted yet.
- **Delegated access can't outlast the delegate.** Deyci chose this on 21 December 2026. A grant must fit inside the delegate's unbroken cover for every permission that it passes on, and an empty end date takes the delegate's end. Revoking a delegate's own grant doesn't yet end the grants that they made.
- **Delegates see members within their scope.** The organisation page shows only the grants that the viewer's delegation scope covers, and members who have no live grant yet. A member whose only grants sit outside the scope stays hidden until those grants are revoked.
- **A saga owns each join.** `JoiningSaga` lives in the control plane and is keyed by the membership ID. The saga, its `MembershipJoin` record and its first step commit together, so a closed browser or a stopped host can't strand a join. Its steps are: reserve the identity, start the membership, link the identity, confirm the membership.
- **Identity owns the reservation.** Each identity's place in a root organisation is one `IdentityMembership` document, keyed by a hash of both IDs. A pending reservation stops a second membership before the tenant changes. Sign-in and the member directory ignore a membership until it is linked. A membership that ended, or whose join was rejected, is closed: its ID can never reserve the place again.
- **A rejected join releases only its own pending reservation.** This happens in the transaction that ends the saga, and only before the membership exists. When a step's outcome is unknown, the saga releases nothing. The step runs again and returns the tenant's stored `MembershipDecision`, which commits with the membership's first event or records its refusal.
- **Provisioning forms are idempotent.** The home page renders a random request ID. The endpoint validates the inputs first, then the first POST stores the request with the caller, the inputs and every ID that provisioning uses. The record stays after completion. A retry by the same caller with the same inputs provisions with the stored IDs, and other inputs are rejected. A visitor who isn't signed in is bound through a random bootstrap cookie.
- **Permission keys are typed.** `PermissionKey` accepts only the published keys, so an unknown key fails closed. String constants remain for attribute arguments. Vogen and value types for names are not adopted yet.
- **Shared reads are Marten query plans.** `ReadWorkerPage` and `ReadMemberDirectory` hold the whole read, so every handler that shows a worker page or a member list returns the same rows.
- **Optimistic concurrency uses stream versions.** `[WriteModel]` appends at the version that it loaded, so a concurrent change returns HTTP 409.
- **One access policy.** `[RequirePermission]` is an ASP.NET Core policy attribute that checks that some active grant includes the permission. Each Wolverine handler then checks the resource's own scope through the same `AccessPolicy`, so a message from any entry point meets the same rules.
- **People sign in through OpenID Connect providers.** `Auth:Providers:{key}` registers each one with a name, an authority and client credentials. The host uses the authorisation code flow with PKCE and asks for `openid profile`, never for an email address. The answer waits in a ten-minute cookie until the platform decides what it opens.
- **The issuer and subject identify a provider account.** Each `ProviderBinding` is keyed by a hash of both. An unknown account creates nothing until the person confirms with a form post. They get a new identity, or a link to the identity that they are signed in as. Linking always asks the provider for a fresh sign-in.
- **The session cookie holds the identity ID and the time of each provider sign-in.** It holds no permissions and no personal data. It ends after 12 idle hours.
- **Each organisation owns its sign-in policy.** `SignInPolicyChanged` is an event on the chart's stream, so it has a history and the same permission check as other changes. A policy names the accepted providers and a maximum age. `MemberLookup.FindAsync` checks it on every request. An administrator can't save a policy that their own session doesn't meet.
- **People join through invitations.** An `Invitation` holds a hash of its secret, lasts seven days and works for one identity. The page shows the link to the inviter, because the platform sends no email yet. The inviter is the actor of the join, so the tenant rejects an invitation from a former administrator and the progress page says why.
- **Revoking a membership ends its grants.** `MembershipRevoked` marks every grant as revoked, so every check denies the member at once. It needs authority over the whole organisation. A durable message then ends the control plane's link. A person can join again with a new membership.
- **Development sign-in is for tests.** It is on only when `Auth:DevelopmentSignIn` is true. Local development uses two Keycloak realms instead. The "Add a member" form, which creates an identity without a sign-in, exists only with it.

## Deferred

- The broker choice, which [ADR 010](adr/010-broker.md) proposes.
- Step-up, and assurance levels in a sign-in policy.
- Unlinking a provider, and merging two identities that one person created by mistake.
- Registering a provider without a restart. Removing a provider that an organisation's policy requires locks that organisation until an operator changes the policy.
- Signing out at the provider. Signing out of the platform leaves the provider's own session open.
- Listing and withdrawing open invitations, and sending them by email.
- Choosing a set of several providers in the sign-in policy form. The command accepts a set, and the form offers any provider or one.
- Moving a root between shared and dedicated storage, and dedicated database servers.
- Cleaning up a dedicated database when provisioning fails or is abandoned.
- Operator tools for provisioning and joins. The founder's retry resumes a stalled request, but nobody else can see or retry it yet.
- Wolverine 7.2 doesn't put the saga ID on a message that a saga's `Start` returns, so its `Fault<T>` can't find the saga. `ProvisioningSaga.Start` sets the ID on its first step through `DeliveryOptions`.
- Wolverine 7.2 declares an ancillary store's session factory twice when a saga class carries `[MartenStore]` and has both `Handle` and `NotFound` for one message. `ProvisioningSaga` puts the attribute on each handler method instead.
- Customer-defined roles, exclusions and the explanation endpoint.
- Sensitive values, masking and redacted audit records.
- Aspire, OpenAPI with a generated Native AOT client, and browser tests against the published host. `SignInTests` follows real OIDC redirects over HTTP, without a browser.
- Hiding unit names outside a member's scope. The chart shows every unit's name, but no records or counts outside the scope.
- Round-tripping the board through `critterstack import-event-model`. Milestone 0 exports the model from the host instead.
