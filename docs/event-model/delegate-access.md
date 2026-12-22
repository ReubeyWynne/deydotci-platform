# Board: delegate access to one subtree

This board describes the first slice. The slice names are stable. Tests and docs refer to them.

`delegate-access.emlang.yaml` is the editable source for the slices `grant-access`, `revoke-access` and `member-access`, and for their Bobcat examples. The importer names a slice after its type, so they are `GrantAccess`, `RevokeAccess` and `MemberAccess` there and in the exported model. [The round trip page](round-trip.md) explains how to change it. This page is the source for everything else.

`derived.mmd` and `derived.emspec.json` are review artefacts that Wolverine derives from the host. CI fails when they differ from the host, so regenerate them with `scripts/event-model.sh`.

## Actors

- A **founding administrator** provisions a root organisation and holds Administrator on its whole chart.
- A **delegating administrator** holds Administrator on one subtree, such as North.
- A **member** receives grants and reads workforce records.
- The **system** acts only through provisioning, which has no human actor.

## Slices

| Slice | Kind | Command or query | Facts or read model |
|---|---|---|---|
| `provision-organisation` | Command | `ProvisionOrganisation` | `OrganisationProvisioned`, `MembershipStarted`, `AccessGranted` |
| `add-unit` | Command | `AddUnit` | `UnitAdded` |
| `reserve-membership` | Command | `ReserveMembership`, from `JoiningSaga` | `IdentityMembership` (pending) |
| `add-member` | Command | `AddMember` | `MembershipStarted` |
| `link-member` | Command | `JoinOrganisation`, then `ConfirmMembership` | `IdentityMembership` (confirmed), `MembershipLinked` |
| `grant-access` | Command | `GrantAccess` | `AccessGranted` |
| `revoke-access` | Command | `RevokeAccess` | `AccessRevoked` |
| `organisation-chart` | View | | `OrganisationChart` |
| `member-access` | View | | `MemberAccess` |
| `read-workforce` | Query | `ListWorkers`, `GetWorker`, `ExportWorkers` | `WorkerPage`, `WorkerDetail` with confidential details masked, CSV |

## Examples

| Given | When | Then | Checked by |
|---|---|---|---|
| An active administrator can delegate access within North | Grant workforce read access to a member for North | Record the scoped grant. The member sees North and its descendants. | `GrantAccessSpecs` (Bobcat), `DelegationTests`, `ProgramTests` |
| The same administrator has no authority over South | Attempt to grant access to South | Reject the command and append no grant event. | `GrantAccessSpecs` (Bobcat), `DelegationTests`, `ProgramTests` |
| The member has only the North grant | Query South directly or through search, totals or export | Disclose no South records or counts. | `ProgramTests` |
| The member has an active session and the directory projection is behind | Revoke the grant, then repeat a protected operation | Deny the next operation even while the session is valid. | `RevokeAccessSpecs` (Bobcat), `DelegationTests`, `ProgramTests` |
| A North administrator's own access ends on a date | Grant access with no end date | Record a grant that ends on the administrator's end date. | `DelegationPeriodTests` |
| The same temporary administrator | Grant access that ends exactly on their own end date | Record the grant. | `DelegationPeriodTests` |
| The same temporary administrator | Grant access that ends after their own end date, or starts on or after it | Reject the command and append no grant event. | `DelegationPeriodTests` |
| The administrator's access has a gap of one week | Grant access that runs across the gap | Reject the command. With no end date, the grant ends where the gap starts. | `DelegationPeriodTests` |
| An administrator has South authority now and North authority only from next month | Schedule North access to start after next month | Reject the command, through the form and through an internal message, and append no grant event. | `DelegationPeriodTests`, `ProgramTests` |
| An administrator administers South with no end and North until a date | Grant North access, then South access, with no end date | The North grant ends on that date. The South grant has no planned end. | `DelegationPeriodTests` |
| A member submits the grant form | Give a start date of yesterday, then of today | Reject yesterday with HTTP 400 and no event. Start today's grant now. | `ProgramTests` |
| A North administrator, a South-only member and a member with grants in both | Open the organisation page | Show the mixed member with only the North grant, offer only them and unassigned members in the picker, and hide the South-only member. | `MemberDirectoryTests`, `ProgramTests` |

## Rules that the examples rely on

1. Grants add up, and access is denied by default.
2. A grant applies only while it is active, and only to the units within its scope.
3. A delegating administrator needs `access.delegate` and every permission of the role across the whole requested scope. Delegation can't widen access.
4. A delegate needs authority over the requested scope when they make the grant, and a delegated grant must fit inside their own unbroken cover, for `access.delegate` and for every permission that it passes on. An empty end date takes the end of that cover. A grant can't start in the past.
5. A member can't grant access to themselves.
6. A delegate sees only the grants that their own delegation scope covers. They see a member when they can see one of the member's grants, or when the member has no live grant: every grant is revoked or expired. A grant that starts in the future is live.
7. Authorisation reads the chart and the acting member from their streams with `FetchLatest`. It never reads a directory projection, so a stale projection can't extend a revoked grant.
