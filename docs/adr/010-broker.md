# 010 — Federate in the host until a second host needs tokens

**Proposed**

## Context

[ADR 003](003-identity.md) asks for one internal issuer that every service trusts. It leaves open who runs it. Today there is one host. It signs people in through each customer's OpenID Connect provider, keeps verified bindings itself and issues only its own session cookie. No other service consumes a token yet.

## Options

| Option | What it gives | What it costs |
|---|---|---|
| Federate in the host, as this slice does | No extra service. Bindings, sign-in policy and sessions stay in one codebase and one database. | It issues no tokens, so a separate API can't trust it. Adding a provider needs a configuration change and a restart. |
| A dedicated OpenIddict host | A real issuer in .NET, on PostgreSQL, with full control of switching and claims. | We operate it. Its documentation covers registering several [signing certificates](https://documentation.openiddict.com/configuration/encryption-and-signing-credentials) and picks one by date, but creating and replacing them is our job. |
| Keycloak as the broker | Brokering, an admin console, and active and passive realm keys. | We operate a Java service with its own database and upgrades. Its accounts duplicate the platform's identities. |
| A managed broker, such as Auth0 or Microsoft Entra External ID | Somebody else runs the keys, availability and recovery. | Price and lock-in. Third-party guides from 2026 put Auth0's extra enterprise connections at about $100 each a month. Entra bills by [monthly active users](https://learn.microsoft.com/en-gb/entra/external-id/external-identities-pricing) with 50,000 free. Confirm both prices before choosing. |

## Proposal

Keep federation in the host now. Add a dedicated OpenIddict host when the first separate API or BFF from [ADR 008](008-web.md) needs a token. That is the second stage of ADR 008, and the first stage changes nothing here.

The move is contained. A binding is keyed by the customer's issuer and subject, so the new host can take over the provider registrations and the bindings without anyone linking again. The platform then trusts one provider, which is the OpenIddict host, and keeps the sign-in policy check.

Prefer a managed broker instead if nobody will own key rotation, monitoring and recovery for a sign-in service.

## Evidence needed before accepting

This slice didn't build or measure any of the three brokers. Before choosing one, prove signing key rotation without signing anyone out, revocation, moving a customer to a new provider, and recovery when the broker is down.
