# Board: reveal a confidential detail

This board is the editable source for the fourth slice. It covers the fourth acceptance check of the onboarding milestone: exercise step-up, expiry, denied access and redacted audit records, and verify that an internal command can't bypass the same policy.

## Actors

- An **editor** holds `workforce.write` on a unit and records its workers' details. They can't read the values back.
- A **confidential reader** holds `workforce.disclose` on a unit and reveals one detail at a time.
- An **auditor** holds `workforce.audit` on a unit and sees who revealed details there, or tried to.

## Slices

| Slice | Kind | Command or query | Records or read model |
|---|---|---|---|
| `record-worker-detail` | Command | `RecordWorkerDetail` | `ConfidentialDetails` |
| `disclose-worker-detail` | Command | `DiscloseWorkerDetail` | `DisclosureRecord`, and `Disclosure` as the answer |
| `read-worker` | Query | `GetWorker` | `WorkerDetail`, with every value masked |
| `list-disclosures` | Query | `ListDisclosures` | `DisclosurePage` |

## Examples

| Given | When | Then | Checked by |
|---|---|---|---|
| Nell's bank account is recorded | Open her page or export the workforce | Mask the value on the page, and leave it out of the export. | `WorkerDisclosureTests` |
| Ben is a confidential reader in North and signed in a minute ago | Reveal Nell's bank account for payroll | Show it on a page that is never cached. Record Ben, Nell, the purpose and the kind of detail. | `DisclosureTests`, `WorkerDisclosureTests` |
| Ben signed in eleven minutes ago | Open Nell's page, or post the form anyway | Offer a fresh sign-in, show no value and record the refused attempt. | `DisclosureTests`, `WorkerDisclosureTests` |
| Ben follows that sign-in | Return to Nell's page and reveal it | Show the value. | `WorkerDisclosureTests` |
| The organisation accepts only Meridian | Reveal a detail after a recent Harbour sign-in | Ask for a Meridian sign-in. | `SignInPolicyTests` |
| Rob can read North, and holds no disclosure permission | Post the form | Refuse it with HTTP 403 and record the attempt. | `DisclosureTests`, `WorkerDisclosureTests` |
| Sam works in South, or Ben's grant has ended | Ben tries to reveal Sam's detail | Answer "not found", so that Ben can't learn that Sam exists. Record the attempt for South's auditors. | `DisclosureTests`, `WorkerDisclosureTests` |
| A message from inside the host carries no recent sign-in | Send `DiscloseWorkerDetail` | Refuse and record it, as for a request. | `WorkerDisclosureTests` |
| The audit record can't be saved | Reveal a detail | Fail, and return no value. | `WorkerDisclosureTests` |
| OpenBao is stopped | Record or reveal a detail, then start OpenBao again | Answer HTTP 503 and show no value. Work again without restarting the platform. | `WorkerDisclosureTests` |
| Someone copies an encrypted value to another worker's row | Reveal it there | Fail, and return no value. | `WorkerDisclosureTests`, `ValueProtectorTests` |
| Several attempts were made in North and South | An administrator opens the audit | List them newest first, with no value. A member without `workforce.audit` gets HTTP 403. | `WorkerDisclosureTests` |

## Rules that the examples rely on

1. A recent sign-in is at most ten minutes old by the provider's own `auth_time`. A sign-in with no stated time never counts.
2. The decision checks the permission before the sign-in, so a person isn't sent to sign in for something that they still can't do.
3. An attempt on a worker that doesn't exist isn't recorded, because it has no unit and so no auditor.
4. Only `ConfidentialDetails` holds the value, and only in encrypted form. A test reveals one, then searches every log line and every table for its plain text.
