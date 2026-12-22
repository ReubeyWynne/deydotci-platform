# 010 — Issue tokens from an OpenIddict host of our own

**Accepted**

## Context

[ADR 003](003-identity.md) asks for one internal issuer that every service trusts. It leaves open who runs it. At first there was one host. It signed people in through each customer's OpenID Connect provider, kept verified bindings itself and issued only its own session cookie. The second stage of [ADR 008](008-web.md) gives the pages a host of their own, so the API now needs a token that it can trust.

## Options

| Option | What it gives | What it costs |
|---|---|---|
| Federate in the business host, as before | No extra service. Bindings, sign-in policy and sessions stay in one codebase and one database. | It issues no tokens, so a separate API can't trust it. Adding a provider needs a configuration change and a restart. |
| A dedicated OpenIddict host | A real issuer in .NET, on PostgreSQL, with full control of switching and claims. | We operate it. Its documentation covers registering several [signing certificates](https://documentation.openiddict.com/configuration/encryption-and-signing-credentials) and picks one by date, but creating and replacing them is our job. |
| Keycloak as the broker | Brokering, an admin console, and active and passive realm keys. | We operate a Java service with its own database and upgrades. Its accounts duplicate the platform's identities. |
| A managed broker, such as Auth0 or Microsoft Entra External ID | Somebody else runs the keys, availability and recovery. | Price and lock-in. Third-party guides from 2026 put Auth0's extra enterprise connections at about $100 each a month. Entra bills by [monthly active users](https://learn.microsoft.com/en-gb/entra/external-id/external-identities-pricing) with 50,000 free. Confirm both prices before choosing. |

## Decision

Run OpenIddict in a host of its own, `Deydotci.Identity`. Deyci chose this on 22 December 2026, over running it inside the platform's host.

Provider secrets, signing keys and accounts leave the business host. The identity host keeps the provider registrations and the bindings in its own database. The platform trusts one issuer, holds no provider secret and keeps the check of each organisation's sign-in policy.

- The pages are the only client. They use the authorisation code flow with PKCE, a client secret and pushed requests.
- An access token is a signed JWT that lasts five minutes. The API checks it with the issuer's public keys, without a call for each request.
- A refresh token is a reference that lasts 12 hours. A sign-out revokes it.
- Tokens are signed with RSA, which a large quantum computer could break. OpenIddict 8 previews the post-quantum ML-DSA. A forged token needs the key within its lifetime, so recorded tokens don't become a risk later.

## Evidence

| Question | Answer |
|---|---|
| Does revocation work? | Yes. After a sign-out, a copied cookie can't renew itself. `Api/Session.test.cs` checks it. |
| What happens while the identity host is down? | Open sessions work until their access token expires, and nobody can sign in. The same test covers an open session. |
| Can signing keys change without signing anyone out? | The host accepts several certificates, and signs with the newest. Nobody has rehearsed the change yet. |
| Can a customer move to a new provider? | A person can link the new provider before the old one goes. Moving every person of a customer at once isn't built. |

Prefer a managed broker instead if nobody will own key rotation, monitoring and recovery for a sign-in service.
