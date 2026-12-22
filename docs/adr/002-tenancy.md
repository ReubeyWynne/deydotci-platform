# 002 — Choose database placement at the root organisation

**Accepted**

## Context

Some customers can share infrastructure. Others need a dedicated database. A root can represent a holding group or a direct employer. Its descendants belong to the same isolation boundary.

## Decision

Choose shared or dedicated placement at provisioning. Keep the root organisation ID as the stable tenant key in both cases. A control plane records status and a database reference. Resolve authenticated membership and active placement before opening a tenant session. A route slug can select a sign-in flow but cannot establish authority.

Staff must approve a dedicated placement before the platform creates its database. Shared placement needs no approval. Deyci chose this on 22 December 2026, because each dedicated database costs money and upkeep.

Provision storage, establish the root and founding membership, then activate access. Retrying a failed step must reuse the original identifiers. Unknown or unavailable placement fails closed. Never fall back to shared storage.

## Consequences and check

Milestone 0 uses conjoined Marten tenancy only. Dedicated placement adds provisioning, migration and projection management per database. Exercise two shared roots and one dedicated root with overlapping local identifiers. Verify isolation for queries, exports, message retries and projection rebuilds. Interrupt provisioning and confirm retry produces exactly one founding membership.
