# 009 — Separate employment history, personal data and attendance

**Accepted in part**

## Context

A worker may have no login, hold concurrent jobs and later return to an employer. Terminating one employment must preserve unrelated employments and memberships.

## Proposal

Represent a person independently of their optional account. An employee belongs to an employer. An employment records a continuous engagement. Contracts describe terms and assignments place the worker in operational units, positions and locations. Keep legal ownership, operational hierarchy and reporting lines distinct.

Use effective dates for business changes and record when each change became known. Preserve the location time zone alongside attendance instants. Attendance owns recorded, corrected, approved and voided time. Publish versioned contracts carrying stable employment, assignment and attendance references. Planning consumes them into its own views.

Keep sensitive details in protected mutable storage. Minimise identifiers in events and apply retention rules to linked records. Mask by default. Require scoped permission and recent verified assurance for disclosure. Audit actor, purpose, data category and outcome. Keep disclosed values out of logs, traces and dead letters.

## What is built

The platform holds people, employers, employments, contracts, employee numbers and assignments to units. See the [register's board](../event-model/employ-workers.md). It masks, discloses and audits confidential details. See the [disclosure board](../event-model/disclose-details.md). It also records, corrects, approves and voids worked time. See the [attendance board](../event-model/keep-time.md).

- **Each worker has one event stream with all their employments.** A decision then sees concurrent employments without a second query, and two changes at the same time can't both commit. Employments and assignments keep IDs of their own, which attendance can refer to.
- **Employers live on the organisation's stream, beside the units.** Every decision already loads that stream, so it can check an employer without another read.
- **`WorkerRecord` copies the places of the history.** One database query can then filter by unit, sort by name and page. Each handler stores the events and the copy in one transaction, and a test compares the copy with a replay.
- **Contracts are facts on the worker's stream, and employee numbers are documents.** The history of terms matters, and a number identifies a person. A unique index keeps two workers of one employer from sharing a number.

- **`Attendance` is a module of its own, and each entry has its own stream.** Entries keep arriving for as long as somebody works, so one stream for each worker would never stop growing. An entry holds the IDs of the worker, employment and assignment, and they stay valid after a move.
- **`WorkerTime` makes changes to one worker's time take turns.** Overlaps span several streams, so no stream version can prevent them. Each new or corrected entry stores this document with optimistic concurrency, and one of two simultaneous changes fails.
- **A revision identifies what someone saw.** A correction, an approval and a void name it, so a stale page can't approve a time that changed. A later consumer can use it to count each entry once.
- **Attendance reads `EmploymentHistory` directly.** Before the module gets a host of its own, that read must become a contract, as [ADR 001](001-modules.md) says for access.

Pay, positions, locations and reporting lines are still a proposal. So is the versioned contract that carries attendance to planning, because nothing consumes it yet.

## Adoption test

Correct attendance after a restructure and verify the historical assignment still resolves. Redeliver the correction and verify payable time is counted once. Terminate one of two employments and confirm the other remains active. Check that expired assurance blocks disclosure and the audit contains no sensitive value.
