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

## Flow

The form is validated and bound to its caller before anything is stored. The endpoint then starts a `ProvisioningSaga` in the control plane, keyed by the request ID. One control-plane transaction stores the saga, the request record, the placement and the first step message. The founder sees a progress page that reloads until the root is active.

Each step runs on a durable local queue. A step handler does the I/O and replies with a confirmation, and the saga's pure decision, `ProvisioningProgress.Advance`, moves it on by one stage.

| Stage | Step message | Work, each safe to repeat | Confirmation |
|---|---|---|---|
| Accepted | `PrepareStorage` | Create the dedicated database if it is missing, add it to the pool and assign the tenant | `StoragePrepared` |
| StoragePrepared | `CommitFoundingAccess` | Write the chart, the founding membership and its grant in the tenant | `FoundingAccessCommitted` |
| FoundingAccessCommitted | `LinkFounder` | Create the founder's identity and a confirmed identity link | `IdentityLinked` |
| IdentityLinked | `ConfirmFounderMembership` | Record `MembershipLinked` on the founding membership | `MembershipConfirmed` |
| MembershipConfirmed | None | The saga activates the placement, marks the request completed and ends | None |

## Slices

| Slice | Kind | Step or message | Facts or records |
|---|---|---|---|
| `accept-provisioning` | Control plane | `StartProvisioning` | `ProvisioningSaga`, `ProvisioningRequest` (accepted), `OrganisationPlacement` (provisioning), `PrepareStorage` |
| `prepare-storage` | Step | `PrepareStorage` | Database, pool entry, tenant assignment |
| `provision-organisation` | Command | `ProvisionOrganisation` | `OrganisationProvisioned`, `MembershipStarted`, `AccessGranted` |
| `join-organisation` | Command | `JoinOrganisation` | `IdentityAccount`, `IdentityMembership` (confirmed) |
| `confirm-membership` | Command | `ConfirmMembership` | `MembershipLinked` |
| `activate-organisation` | Saga | `ProvisioningStepCompleted` (MembershipConfirmed) | `OrganisationPlacement` (active), `ProvisioningRequest` (completed) |
| `fail-provisioning` | Saga | `ProvisioningStepFailed` for the awaited step | `ProvisioningRequest` (failed) |
| `stall-provisioning` | Saga | `ProvisioningStepStalled` for the awaited step | `ProvisioningRequest` (stalled) |
| `resume-provisioning` | Saga | `ResumeProvisioning`, from the founder's retry or the reconciler | The awaited step again, `ProvisioningRequest` (accepted) |

## Recovery path

A host can stop at any point. Every unfinished step is still a stored message, so the next host runs it again without a second form submission or a direct call to the saga.

1. A host stops after the tenant's chart and founding grant are committed, before the founder's identity is linked.
2. The `LinkFounder` message stays in the control plane's inbox, because its handler never finished.
3. A new host starts against the same PostgreSQL and recovers the stored message.
4. `LinkFounder` runs again. It creates the identity and the link once, and confirms `IdentityLinked`.
5. The saga sends `ConfirmFounderMembership`, which records `MembershipLinked` once.
6. On `MembershipConfirmed`, the saga activates the root. The founder's progress page now redirects to it.

A step whose work committed before the stop finds that work done and confirms again. The saga ignores a confirmation, a failure or a stall that is a duplicate, that arrives before its prerequisite, or that names another root or founder. Only a reply about the step that the saga waits for moves it.

A broken rule fails the saga. The request is marked failed, the progress page says so, and the root stays inactive and hidden.

A transient database failure is retried three times with a cooldown. If the last attempt fails too, the step replies `ProvisioningStepStalled` instead of leaving the request waiting with no outcome. The saga stays open, the request shows a stalled status, and the progress page offers a "Try again" button. Two things resume a stalled request, and each sends the awaited step again with the same IDs:

1. The founder presses "Try again" on the progress page.
2. The `ProvisioningReconciler` finds a saga that hasn't changed for two minutes and resumes it. It also catches a step that went to the error queue for any other reason.

The control plane holds the sagas, the request records and the durable inbox. While it is unavailable, the form can't accept a request, and an unfinished step stays in the inbox. The reconciler's query fails and runs again a minute later. Once the control plane is back, the inbox recovers the step and the reconciler resumes any saga that stalled.

## Examples

| Given | When | Then | Checked by |
|---|---|---|---|
| A founder chooses shared storage | Submit the form | Record a shared placement, provision the tenant in the shared database and activate it. | `ProgramTests` |
| A founder chooses dedicated storage | Submit the form | Create a database for the root alone, provision the tenant there and activate it. Its records never reach the shared database. | `ProgramTests` |
| A form with a blank name, a blank founder or an unknown storage choice | Submit the form | Answer 400. Store no request, placement or saga, and create no database. | `ProgramTests` |
| The host stopped after the tenant commit, before the founder link | Start a new host against the same database | Finish without a second submission: one placement, one chart event, one founding grant, one confirmed identity link, an active placement. Before that, the root answers 404 and the home page doesn't list it. Runs for shared and dedicated roots. | `ProvisioningRecoveryTests` |
| A request was accepted or has completed | Submit the same form again | Return the same progress page, which opens the same root. | `ProgramTests` |
| The saga waits for one stage | A duplicate, early or foreign confirmation arrives | Change nothing. | `ProvisioningProgressTests` |
| The saga waits for one stage | A stale, premature or foreign failure arrives | Change nothing. Only the matching failure ends the saga and marks the request failed. | `ProvisioningProgressTests` |
| Storage preparation fails on every attempt | Retries run out | Mark the request stalled and keep the root hidden. Once the database is back, the founder's retry or the reconciler finishes it once. Runs for shared and dedicated roots. | `ProvisioningRecoveryTests` |
| A saga is moving or has ended | Resume it several times | Duplicate nothing. | `ProvisioningRecoveryTests` |
| A placement exists with shared storage | Retry with dedicated storage | Reject the retry, because the first choice may already hold data. | `PlacementTests`, `ProvisioningTests` |

## Rules that the examples rely on

1. The endpoint validates and binds a request before it stores anything or allocates storage.
2. Acceptance and the first step commit in one transaction, and every later step travels as a durable message.
3. Each step is safe to repeat, and a retry reuses every ID from the request record.
4. The root activates only after every confirmation for this root and founder. Until then, nobody can open it, and the home page doesn't list it.
5. The control plane resolves the placement before any code opens a session in the tenant.
6. The storage choice can't change after the first attempt. Moving a root is later work.
7. The request record stays after completion, so a late repeat returns the same root.
8. Every outcome is visible: completed, failed, or stalled with a way to resume.
