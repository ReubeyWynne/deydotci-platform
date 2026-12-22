# 009 — Separate employment history, personal data and attendance

**Proposed**

## Context

A worker may have no login, hold concurrent jobs and later return to an employer. Terminating one employment must preserve unrelated employments and memberships.

## Proposal

Represent a person independently of their optional account. An employee belongs to an employer. An employment records a continuous engagement. Contracts describe terms and assignments place the worker in operational units, positions and locations. Keep legal ownership, operational hierarchy and reporting lines distinct.

Use effective dates for business changes and record when each change became known. Preserve the location time zone alongside attendance instants. Attendance owns recorded, corrected, approved and voided time. Publish versioned contracts carrying stable employment, assignment and attendance references. Planning consumes them into its own views.

Keep sensitive details in protected mutable storage. Minimise identifiers in events and apply retention rules to linked records. Mask by default. Require scoped permission and recent verified assurance for disclosure. Audit actor, purpose, data category and outcome. Keep disclosed values out of logs, traces and dead letters.

The platform already masks, discloses and audits this way on its placeholder records. See the [disclosure board](../event-model/disclose-details.md). The rest of this record is still a proposal.

## Adoption test

Correct attendance after a restructure and verify the historical assignment still resolves. Redeliver the correction and verify payable time is counted once. Terminate one of two employments and confirm the other remains active. Check that expired assurance blocks disclosure and the audit contains no sensitive value.
