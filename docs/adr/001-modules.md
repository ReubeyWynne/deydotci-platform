# 001 — Keep business modules independently hostable

**Accepted**

## Context

A grant requires organisation structure and membership state. Starting with separate services would introduce network failure modes before we understand those dependencies. A single shared persistence model would make later extraction expensive.

## Decision

Start with one business host and explicit module composition. Each module owns its writes, contracts, schema and projections. Keep transactions local to the owner. Prefer local read projections for independently changing data. Use a request to the authority where stale answers are unsafe.

Publish stable integration contracts separately from internal events. For durable delivery, commit outgoing messages with the local change and make receivers safe under redelivery. A workflow crossing transaction boundaries needs a recovery path for partial completion.

## Consequences and check

Milestone 0 enforces namespace dependencies in `Modules.test.cs`. The `Api` namespace composes the modules, and the pages in `Deydotci.Web` see only published contracts. Access currently reads the chart directly. Before extracting either module, name that dependency in a contract and test its failure behaviour. An unavailable authority must never expand access. Prove a candidate module can boot without another module's implementation assembly or database credentials.
