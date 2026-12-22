# 007 — Review slices through examples and the derived Event Model

**Accepted**

## Context

A diagram can drift from working behaviour. A passing test suite can also miss a whole slice that was never implemented.

## Decision

Keep stable slice names and editable examples in the [board](../event-model/delegate-access.md). Connect each example to executable checks. Use Bobcat for workflow examples and colocated Inlay tests for domain rules, persistence, HTTP and architecture. Let fixtures own infrastructure.

The `DelegateAccess` chapter has a [board that a tool reads](../event-model/delegate-access.emlang.yaml). `scripts/event-model.sh` imports it into the host with the pinned `critterstack` tool, exports the host model and compares the names of the slices and examples. The [round trip page](../event-model/round-trip.md) has the steps.

Regenerate the host model with the same script. Review the Mermaid and EM Spec changes alongside the examples. CI detects a stale import and stale exports. Human review still needs to compare intended behaviour with the host model.

## Consequences and check

One example went through import, `scaffold`, implementation and `describe-event-model`. It failed before the implementation, passed after it and kept its name in the export. The import is therefore automated. `write-specs` and `scaffold` are not, because their output doesn't fit typed IDs, tenant databases and thin endpoints. Specifications and handlers stay handwritten, and a test keeps each imported example connected to one specification.

The other boards are still Markdown only. Move a chapter to emlang when its slices change next. Upgrade `critterstack` together with Wolverine and Bobcat, and review the regenerated files.
