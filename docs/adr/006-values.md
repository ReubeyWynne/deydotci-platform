# 006 — Give domain values distinct types and stable identifiers

**Accepted**

## Context

A root, unit and membership can all have GUID keys. Accidentally substituting one for another can direct an access check at the wrong resource.

## Decision

Use distinct domain types at command and policy boundaries. Group related values such as an effective period or access scope with their validation rules. Milestone 0 uses record structs with scalar GUID JSON representations. Generate new PostgreSQL keys once through `NewId.Next()`, backed by JasperFx `SequentialGuid.NextPostgresOrder()`. Reuse them across retries. Use stream versions for concurrency and sequence.

## Consequences and check

Converters and bindings must preserve the types through Wolverine loading, Marten persistence and HTTP serialisation. Round-trip a representative identifier through each layer and the eventual generated client. Evaluate Vogen if it reduces converter maintenance. Require representative concurrent generation and indexed insert measurements before changing generators or adopting ULID.
