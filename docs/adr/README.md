# Architecture decision records

Start with the [milestone 0 implementation](../decisions.md) and [delegated access board](../event-model/delegate-access.md) to see what works today.

**Accepted** records describe agreed constraints. Some require further implementation. **Proposed** records identify a choice that still needs evidence. **Accepted in part** means that the record says which part is built. Each record includes a check that a future change can demonstrate.

| ADR | Status | Decision |
|---|---|---|
| [001](001-modules.md) | Accepted | Keep business modules independently hostable |
| [002](002-tenancy.md) | Accepted | Choose database placement at the root organisation |
| [003](003-identity.md) | Accepted | Federate identity and scope sessions to a membership |
| [004](004-access.md) | Accepted | Authorise actions and queries against current scope |
| [005](005-cqrs.md) | Accepted | Separate commands and queries with pure domain decisions |
| [006](006-values.md) | Accepted | Give domain values distinct types and stable identifiers |
| [007](007-event-model.md) | Accepted | Review slices through examples and the derived Event Model |
| [008](008-web.md) | Accepted | Publish Hyper independently through an OpenAPI client |
| [009](009-workforce.md) | Accepted in part | Separate employment history, personal data and attendance |
| [010](010-broker.md) | Accepted | Issue tokens from an OpenIddict host of our own |
| [011](011-encryption.md) | Accepted | Encrypt confidential details with keys held in OpenBao |
| [012](012-session-keys.md) | Accepted | Encrypt each host's session keys with a key file |
| [013](013-live-pages.md) | Accepted | Keep open pages current with signals and fresh reads |
| [014](014-azure.md) | Superseded by 015 | Run a first deployment on one small Azure machine |
| [015](015-fly.md) | Accepted | Run a first deployment on one Fly.io machine that stops when idle |

When a decision changes, link its replacement from the old record. Update the implementation summary as capabilities ship.

Background discussions cover the [product direction](https://github.com/ReubeyWynne/Inlay/pull/17#issuecomment-7920608982) and [implementation handover](https://github.com/ReubeyWynne/Inlay/pull/17#issuecomment-7921609988).
