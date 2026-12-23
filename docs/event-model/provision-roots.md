# Board: provision shared and dedicated roots

This board is the editable source for the second slice. It covers the first acceptance check of the onboarding milestone: provision one shared and one dedicated root, retry interrupted provisioning without duplicates, and activate a root only after founding access exists.

## Actors

- A **founder** submits the provisioning form, signed in or not.
- **Staff** approve or decline each request for dedicated storage, with a command on the platform's host.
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

The form is validated and bound to its caller before anything is stored. The endpoint then starts a `ProvisioningSaga` in the control plane, keyed by the request ID. One control-plane transaction stores the saga, the request record, the placement and, for a shared root, the first step message. A dedicated root has no first step yet. Its request waits until staff approve it, and the approval then commits together with the first step. The founder sees a progress page that reloads until the root is active.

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
| `accept-provisioning` | Control plane | `StartProvisioning` | `ProvisioningSaga`, `ProvisioningRequest` (accepted, or awaiting approval for a dedicated root), `OrganisationPlacement` (provisioning), and `PrepareStorage` for a shared root |
| `approve-storage` | Saga | `DecideStorage`, from staff's approval | `ProvisioningRequest` (accepted, with the decision), `PrepareStorage` |
| `decline-storage` | Saga | `DecideStorage`, from staff's refusal | `ProvisioningRequest` (failed, with the decision) |
| `prepare-storage` | Step | `PrepareStorage` | Database, pool entry, tenant assignment |
| `provision-organisation` | Command | `ProvisionOrganisation` | `OrganisationProvisioned`, `SignInPolicyChanged` with the founder's provider, `MembershipStarted`, `AccessGranted` |
| `join-organisation` | Command | `JoinOrganisation` | `IdentityMembership` (confirmed) |
| `confirm-membership` | Command | `ConfirmMembership` | `MembershipLinked` |
| `activate-organisation` | Saga | `ProvisioningStepCompleted` (MembershipConfirmed) | `OrganisationPlacement` (active), `ProvisioningRequest` (completed) |
| `fail-provisioning` | Saga | `ProvisioningStepFailed` for the awaited step | `ProvisioningRequest` (failed) |
| `pause-provisioning` | Saga | `Fault<T>` of the awaited step, after its retries run out | `ProvisioningRequest` (stalled) |
| `resume-provisioning` | Saga | `ResumeProvisioning`, from the founder's retry | The awaited step again, `ProvisioningRequest` (accepted) |

## Recovery path

A host can stop at any point. Every unfinished step is still a stored message, so the next host runs it again without a second form submission or a direct call to the saga.

1. A host stops after the tenant's chart and founding grant are committed, before the founder's identity is linked.
2. The `LinkFounder` message stays in the control plane's inbox, because its handler never finished.
3. A new host starts against the same PostgreSQL and recovers the stored message.
4. `LinkFounder` runs again. It creates the identity and the link once, and confirms `IdentityLinked`.
5. The saga sends `ConfirmFounderMembership`, which records `MembershipLinked` once.
6. On `MembershipConfirmed`, the saga activates the root. The founder's progress page now redirects to it.

A step whose work committed before the stop finds that work done and confirms again. The saga ignores a confirmation, a failure or a fault that is a duplicate, that arrives before its prerequisite, or that names another root or founder. Only a reply about the step that the saga waits for moves it. A late fault therefore can't undo a step that has already succeeded.

The saga is revisioned, so Marten checks its version on save. When two replies race for one saga, the loser retries, reloads the saga and sees the winner's change. Only one of them moves the saga and sends the next step.

A broken rule fails the saga. The step replies `ProvisioningStepFailed`, the request is marked failed, the progress page says so, and the root stays inactive and hidden.

Any other failure in a step is retried three times with a cooldown. When the retries run out, Wolverine dead-letters the step and sends the saga a `Fault<T>` for it, because the saga declares a handler for each step's fault. The saga stays open and the root stays hidden. The request shows a stalled status with a safe reason, never the raw error. The progress page offers a "Try again" button, which sends the awaited step again with the same IDs.

Wolverine 7.2 puts the saga ID only on messages that the saga's own handlers send. A fault of the first step, which `Start` returns, couldn't find the saga, so that step names the saga ID itself.

The control plane holds the sagas, the request records and the durable inbox. While it is unavailable, the form can't accept a request. A step that runs out of retries then can't be dead-lettered either, so Wolverine schedules it to run again 30 seconds later. Once the control plane is back, the step runs and the request finishes by itself. No separate reconciler is needed.

## Examples

| Given | When | Then | Checked by |
|---|---|---|---|
| A founder chooses shared storage | Submit the form | Record a shared placement, provision the tenant in the shared database and activate it. | `ProgramTests` |
| A founder chooses dedicated storage | Submit the form, then press retry | Create no database and send no step. The progress page says that the request waits for staff. | `DedicatedCommandTests`, `ProvisioningProgressTests` |
| A dedicated request waits | Staff decline it, and then somebody approves or retries it | Create nothing. The progress page says that staff declined. | `DedicatedCommandTests`, `ProvisioningProgressTests` |
| A dedicated request waits | One person approves while another declines | Keep one answer. Create a database only if it was the approval. | `DedicatedCommandTests` |
| A dedicated request waits | Staff approve it | Create a database for the root alone, provision the tenant there and activate it. Its records never reach the shared database. | `ProgramTests` |
| A form with a blank name, a blank founder or an unknown storage choice | Submit the form | Answer 400. Store no request, placement or saga, and create no database. | `ProgramTests` |
| The host stopped after the tenant commit, before the founder link | Start a new host against the same database | Finish without a second submission: one placement, one chart event, one founding grant, one confirmed identity link, an active placement. Before that, the root answers 404 and the home page doesn't list it. Runs for shared and dedicated roots. | `ProvisioningRecoveryTests` |
| A request was accepted or has completed | Submit the same form again | Return the same progress page, which opens the same root. | `ProgramTests` |
| The saga waits for one stage | A duplicate, early or foreign confirmation arrives | Change nothing. | `ProvisioningProgressTests` |
| The saga waits for one stage | A stale, premature or foreign failure arrives | Change nothing. Only the matching failure ends the saga and marks the request failed. | `ProvisioningProgressTests` |
| Storage preparation or the founder's link fails on every attempt | Retries run out | The saga hears the fault. Mark the request stalled with a safe reason and keep the root hidden. Once the database is back, the founder's retry finishes it once. Covers the first step, which `Start` sends, and a later one. | `ProvisioningRecoveryTests` |
| Founding access has committed | A late fault of storage preparation arrives | Change nothing. | `ProvisioningProgressTests` |
| Eight copies of one confirmation | Arrive at once | Move the saga once and send one next step. | `ProvisioningRecoveryTests` |
| The control plane goes away before the founder's link, for longer than every retry | It comes back | The step runs again, and the request finishes by itself, once. | `ProvisioningRecoveryTests` |
| A saga is moving or has ended | Resume it several times | Duplicate nothing. | `ProvisioningRecoveryTests` |
| A placement exists with shared storage | Retry with dedicated storage | Reject the retry, because the first choice may already hold data. | `PlacementTests`, `ProvisioningTests` |

## Rules that the examples rely on

1. The endpoint validates and binds a request before it stores anything or allocates storage.
2. Acceptance and the first step commit in one transaction, and every later step travels as a durable message.
3. Each step is safe to repeat, and a retry reuses every ID from the request record.
4. The root activates only after every confirmation for this root and founder. Until then, nobody can open it, and the home page doesn't list it.
5. The control plane resolves the placement before any code opens a session in the tenant.
6. A dedicated database is created only after staff approve it. The first answer stands.
7. The storage choice can't change after the first attempt. Moving a root is later work.
8. The request record stays after completion, so a late repeat returns the same root.
9. Every outcome is visible: awaiting approval, completed, failed, or stalled with a way to resume.
