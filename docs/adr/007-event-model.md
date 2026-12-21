# 007 — Review slices through examples and the derived Event Model

**Accepted**

## Context

A diagram can drift from working behaviour. A passing test suite can also miss a whole slice that was never implemented.

## Decision

Keep stable slice names and editable examples in the [board](../event-model/delegate-access.md). Connect each example to executable checks. Use Bobcat for workflow examples and colocated Inlay tests for domain rules, persistence, HTTP and architecture. Let fixtures own infrastructure.

Regenerate the host model with `scripts/event-model.sh`. Review the Mermaid and EM Spec changes alongside the examples. CI detects stale exports. Human review still needs to compare intended behaviour with the host model.

## Consequences and check

The Markdown board is currently maintained by hand. Before automating import, pin compatible tooling and prove one example through import, `write-specs`, `scaffold`, implementation and `describe-event-model`. Verify the example fails before implementation, succeeds afterwards and survives export without losing its slice identity. Review generated changes before replacing hand-written code.
