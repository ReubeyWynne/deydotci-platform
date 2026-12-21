# Decisions for milestone 0

These record what milestone 0 chose, and what it deliberately left for later. The product direction is in the two planning comments on [Inlay PR 17](https://github.com/ReubeyWynne/Inlay/pull/17).

## What milestone 0 builds

Milestone 0 is a walking skeleton of the first product milestone. A founding administrator provisions a root organisation, builds a small chart, invites members and delegates access to one subtree. Every list, total, export and direct URL applies the member's scope.

## Choices made

- **One host for now.** `Deydotci.Platform` is one ASP.NET Core host. It serves Hyper pages, runs Wolverine handlers and stores everything in Marten on PostgreSQL. The plan's separate Hyper BFF and Wolverine.HTTP API come later.
- **Modules are namespaces with tested boundaries.** `Organisations` and `Identity` depend on no other module. `Access` reads the chart. `Onboarding` and `Workforce` use `Access`. Only `Web` composes everything. `Modules.test.cs` fails when a type crosses these lines.
- **Shared storage with conjoined tenancy.** Each root organisation is a Marten tenant in one database. Its tenant ID is its `RootOrganisationId` and never changes. Dedicated databases come later.
- **Event streams for lifecycle history.** The chart and each membership are event streams with inline snapshots. Workforce records and identities are documents.
- **Pure decisions.** `Delegation`, `AccessPolicy`, `Registration`, `Provisioning`, `IdentityMembership.DecideJoin` and `OrganisationChart.DecideAddUnit` take loaded state and return a fact or throw. Wolverine loads that state from attributes on each `Handle` parameter: `[ReadModel]` reads a stream with `FetchLatest`, `[WriteModel]` loads the stream that the handler appends to, and `[Entity]` loads a document. A missing actor or organisation throws, so Wolverine never drops a command without a word.
- **Events carry facts only.** Aggregates evolve their own state. No event has an `ApplyTo` method.
- **Typed IDs are record structs around a GUID.** JSON writes them as bare GUIDs. `OrganisationChart` and `MemberAccess` use them as their Marten identity, and Wolverine binds them by command member name. A typed ID must have exactly one public property, or Wolverine and Marten refuse it. `NewId.Next()` calls JasperFx's `SequentialGuid.NextPostgresOrder()`. Callers generate IDs once, so a retried command reuses them. Vogen and ULID are not adopted yet.
- **Delegated access can't outlast the delegate.** Deyci chose this on 21 December 2026. A grant must fit inside the delegate's unbroken cover for every permission that it passes on, and an empty end date takes the delegate's end. Revoking a delegate's own grant doesn't yet end the grants that they made.
- **Delegates see members within their scope.** The organisation page shows only the grants that the viewer's delegation scope covers, and members who have no live grant yet. A member whose only grants sit outside the scope stays hidden until those grants are revoked.
- **Identity owns the join.** Each identity's membership of a root organisation is its own `IdentityMembership` document, keyed by a hash of the identity and organisation IDs. A join inserts that document, so two joins to different organisations can't overwrite each other. A repeated join with the same membership changes nothing, and a join with another membership is rejected. The `IdentityAccount` document is only ever inserted.
- **Provisioning forms are idempotent.** The home page renders a random request ID. The first POST stores it with the caller, the inputs and every ID that provisioning uses. A retry by the same caller with the same inputs provisions with the stored IDs, and other inputs are rejected. A visitor who isn't signed in is bound through a random bootstrap cookie.
- **Permission keys are typed.** `PermissionKey` accepts only the published keys, so an unknown key fails closed. String constants remain for attribute arguments. Vogen and value types for names are not adopted yet.
- **Shared reads are Marten query plans.** `ReadWorkerPage` and `ReadMemberDirectory` hold the whole read, so every handler that shows a worker page or a member list returns the same rows.
- **Optimistic concurrency uses stream versions.** `[WriteModel]` appends at the version that it loaded, so a concurrent change returns HTTP 409.
- **One access policy.** `[RequirePermission]` is an ASP.NET Core policy attribute that checks that some active grant includes the permission. Each Wolverine handler then checks the resource's own scope through the same `AccessPolicy`, so a message from any entry point meets the same rules.
- **Development sign-in stands in for OIDC.** It is on only when `Auth:DevelopmentSignIn` is true. The cookie holds only the identity ID: no permissions and no personal data.

## Deferred

- OIDC federation, the broker choice between OpenIddict and a managed service, Keycloak realms and step-up.
- Dedicated database placement and the control plane that resolves it.
- Customer-defined roles, exclusions and the explanation endpoint.
- Sensitive values, masking and redacted audit records.
- Aspire, OpenAPI with a generated Native AOT client, and browser tests through real OIDC redirects.
- Hiding unit names outside a member's scope. The chart shows every unit's name, but no records or counts outside the scope.
- Round-tripping the board through `critterstack import-event-model`. Milestone 0 exports the model from the host instead.
