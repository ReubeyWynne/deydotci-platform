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
- **Identity owns the join.** Each identity's membership of a root organisation is its own `IdentityMembership` document, keyed by a hash of the identity and organisation IDs. Adding a member first inserts that document as a pending reservation, so a second membership for the same identity fails before the tenant changes. The endpoint first checks the name with `DisplayName.Validate`, the same rule that the tenant applies, so a rejected form reserves nothing, and of two concurrent joins only one insert succeeds. The membership stream starts next, then `JoinOrganisation` confirms the link and `ConfirmMembership` records `MembershipLinked`. Sign-in and the member directory ignore a membership until it is linked. Each step is idempotent, so submitting the same form again finishes an interrupted join. The `IdentityAccount` document is only ever inserted.
- **Provisioning forms are idempotent.** The home page renders a random request ID. The endpoint validates the inputs first, then the first POST stores the request with the caller, the inputs and every ID that provisioning uses. The record stays after completion. A retry by the same caller with the same inputs provisions with the stored IDs, and other inputs are rejected. A visitor who isn't signed in is bound through a random bootstrap cookie.
- **Permission keys are typed.** `PermissionKey` accepts only the published keys, so an unknown key fails closed. String constants remain for attribute arguments. Vogen and value types for names are not adopted yet.
- **Shared reads are Marten query plans.** `ReadWorkerPage` and `ReadMemberDirectory` hold the whole read, so every handler that shows a worker page or a member list returns the same rows.
- **Optimistic concurrency uses stream versions.** `[WriteModel]` appends at the version that it loaded, so a concurrent change returns HTTP 409.
- **One access policy.** `[RequirePermission]` is an ASP.NET Core policy attribute that checks that some active grant includes the permission. Each Wolverine handler then checks the resource's own scope through the same `AccessPolicy`, so a message from any entry point meets the same rules.
- **Development sign-in stands in for OIDC.** It is on only when `Auth:DevelopmentSignIn` is true. The cookie holds only the identity ID: no permissions and no personal data.

## Deferred

- OIDC federation, the broker choice between OpenIddict and a managed service, Keycloak realms and step-up.
- Moving a root between shared and dedicated storage, and dedicated database servers.
- Cleaning up a dedicated database when provisioning fails or is abandoned.
- A durable join workflow. A join that stops after its reservation finishes only when the same form is submitted again.
- Operator tools for provisioning. The founder's retry resumes a stalled request, but nobody else can see or retry it yet.
- Wolverine 7.2 doesn't put the saga ID on a message that a saga's `Start` returns, so its `Fault<T>` can't find the saga. `ProvisioningSaga.Start` sets the ID on its first step through `DeliveryOptions`.
- Wolverine 7.2 declares an ancillary store's session factory twice when a saga class carries `[MartenStore]` and has both `Handle` and `NotFound` for one message. `ProvisioningSaga` puts the attribute on each handler method instead.
- Customer-defined roles, exclusions and the explanation endpoint.
- Sensitive values, masking and redacted audit records.
- Aspire, OpenAPI with a generated Native AOT client, and browser tests through real OIDC redirects.
- Hiding unit names outside a member's scope. The chart shows every unit's name, but no records or counts outside the scope.
- Round-tripping the board through `critterstack import-event-model`. Milestone 0 exports the model from the host instead.
