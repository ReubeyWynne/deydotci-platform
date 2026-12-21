# 005 — Separate commands and queries with pure domain decisions

**Accepted**

## Context

An organisation chart needs replayable history. Identity configuration and editable personal details have different retention needs. Both benefit from explicit write authority.

## Decision

Commands express intent. Wolverine supplies authoritative state, actor, time and identifiers. Prefer declarative loading where supported. Make optional state explicit. Domain functions enforce invariants without I/O and return facts or a rejection. Handlers return persistence effects for Wolverine to commit. A command may acknowledge a revision. Queries retrieve views and never initialise business state.

Use Marten streams for lifecycle history and ordinary documents where current state suffices. Events contain facts. Aggregate evolution and projection logic interpret those facts independently. Use inline projections for immediate visibility and asynchronous ones only where lag is acceptable.

## Consequences and check

Separate models require replay tests. Race two changes against the same expected version. Verify one commit, one conflict and no duplicate effects. Compare replay with the persisted projection. A rejected first command must leave no stream. A missing query result must leave storage unchanged.
