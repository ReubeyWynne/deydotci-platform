# Board: provision shared and dedicated roots

This board is the editable source for the second slice. It covers the first acceptance check of the onboarding milestone: provision one shared and one dedicated root, retry interrupted provisioning without duplicates, and activate a root only after founding access exists.

## Actors

- A **founder** submits the provisioning form, signed in or not.
- The **control plane** records where each root lives, links identities to memberships and activates roots.
- The **tenant** holds the root's chart, memberships and workforce records, wherever its placement puts it.

## Storage

Marten's sharded tenancy holds a pool of PostgreSQL databases. The control plane assigns each root's tenant to one of them explicitly.

| Choice | Database | Tenancy inside the database |
|---|---|---|
| Shared | `{prefix}shared`, created at start-up | Conjoined with every other shared root |
| Dedicated | `{prefix}org_{organisation}`, created during provisioning | The only tenant |

The control plane's own store holds identities, identity links, provisioning requests and placements, in the `control` schema of the main database. The tenant ID is the root's ID, so a later move only changes the placement's database.

## Slices

| Slice | Kind | Step or message | Facts or records |
|---|---|---|---|
| `claim-provisioning-request` | Control plane | `ProvisioningRequests.ClaimAsync` | `ProvisioningRequest` |
| `place-organisation` | Control plane | `OrganisationProvisioning.PlaceAsync` | `OrganisationPlacement` (provisioning), database, pool entry, tenant assignment |
| `provision-organisation` | Command | `ProvisionOrganisation` | `OrganisationProvisioned`, `MembershipStarted`, `AccessGranted` |
| `join-organisation` | Command | `JoinOrganisation` | `IdentityAccount`, `IdentityMembership` |
| `activate-organisation` | Control plane | `OrganisationProvisioning.ActivateAsync` | `OrganisationPlacement` (active) |

## Examples

| Given | When | Then | Checked by |
|---|---|---|---|
| A founder chooses shared storage | Submit the form | Record a shared placement, provision the tenant in the shared database and activate it. | `ProgramTests` |
| A founder chooses dedicated storage | Submit the form | Create a database for the root alone, provision the tenant there and activate it. Its records never reach the shared database. | `ProgramTests` |
| Provisioning stopped after the tenant's streams were written | Run the same request twice more | Finish it once: one database, one chart event, one founding member with one grant, one identity link, an active placement. | `ProgramTests` |
| Provisioning stopped before activation | Open the organisation, then submit the same form again | Answer 404 and leave it off the home page. The retry activates it, and it opens. | `ProgramTests` |
| A placement exists with shared storage | Retry with dedicated storage | Reject the retry, because the first choice may already hold data. | `PlacementTests`, `ProvisioningTests` |

## Rules that the examples rely on

1. Each step is safe to repeat, and a retry with the same request reuses every ID.
2. Nobody can open a root, and the home page doesn't list it, until its placement is active.
3. The control plane resolves the placement before any code opens a session in the tenant.
4. The storage choice can't change after the first attempt. Moving a root is later work.
