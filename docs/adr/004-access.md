# 004 — Authorise actions and queries against current scope

**Accepted**

## Context

An administrator of North may hold the required permission yet have no authority over South. The same operation may arrive through HTTP or a message handler.

## Decision

Modules define stable permission keys. Roles collect permissions. Effective-dated grants bind roles to memberships within a scope. Grants add up. A future exclusion narrows only its own grant. Deny by default.

Use ASP.NET Core policy metadata for the endpoint check and apply the same pure policy to the actual resource in Wolverine. Resolve the actor from trusted context. Check current membership and hierarchy for each operation. Delegators need delegation authority and every requested permission over the entire scope. Reject self-grants.

Restrict data before counting, searching, paging or exporting it. Explain successful decisions through the matching grant and hierarchy path. UI capabilities guide rendering only.

## Consequences and check

Authoritative reads cost more than trusting cached claims. They prevent a stale projection from extending revoked access. Exercise the [board examples](../event-model/delegate-access.md) through HTTP and directly dispatched messages. Milestone 0 still exposes unit names across the chart. Decide how to restrict that metadata before loading customer data.
