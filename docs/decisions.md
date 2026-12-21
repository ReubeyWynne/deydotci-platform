# Decisions for milestone 0

These record what milestone 0 chose, and what it deliberately left for later. The product direction is in the two planning comments on [Inlay PR 17](https://github.com/ReubeyWynne/Inlay/pull/17).

## What milestone 0 builds

Milestone 0 is a walking skeleton of the first product milestone. A founding administrator provisions a root organisation, builds a small chart, invites members and delegates access to one subtree. Every list, total, export and direct URL applies the member's scope.

## Choices made

- **One host for now.** `Deydotci.Platform` is one ASP.NET Core host. It serves Hyper pages, runs Wolverine handlers and stores everything in Marten on PostgreSQL. The plan's separate Hyper BFF and Wolverine.HTTP API come later.
- **Modules are namespaces with tested boundaries.** `Organisations` and `Identity` depend on no other module. `Access` reads the chart. `Onboarding` and `Workforce` use `Access`. Only `Web` composes everything. `Modules.test.cs` fails when a type crosses these lines.
- **Shared storage with conjoined tenancy.** Each root organisation is a Marten tenant in one database. Its tenant ID is its `RootOrganisationId` and never changes. Dedicated databases come later.
- **Event streams for lifecycle history.** The chart and each membership are event streams with inline snapshots. Workforce records and identities are documents.
- **Pure decisions.** `Delegation`, `AccessPolicy` and `OrganisationChart.DecideAddUnit` take loaded state and return a fact or throw. Wolverine loads that state from attributes on each `Handle` parameter: `[ReadModel]` reads a stream with `FetchLatest`, `[WriteModel]` loads the stream that the handler appends to, and `[Entity]` loads a document. A missing actor or organisation throws, so Wolverine never drops a command without a word.
- **Events carry facts only.** Aggregates evolve their own state. No event has an `ApplyTo` method.
- **Typed IDs are record structs around a GUID.** JSON writes them as bare GUIDs. `OrganisationChart` and `MemberAccess` use them as their Marten identity, and Wolverine binds them by command member name. A typed ID must have exactly one public property, or Wolverine and Marten refuse it. `NewId.Next()` calls JasperFx's `SequentialGuid.NextPostgresOrder()`. Callers generate IDs once, so a retried command reuses them. Vogen and ULID are not adopted yet.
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
