# 003 — Federate identity and scope sessions to a membership

**Accepted** for the trust model. Broker implementation remains open.

## Context

One person may use different enterprise identity providers for different customers. A matching email address proves neither account ownership nor permission to enter another organisation.

## Decision

Trust one internal issuer. Maintain a lightweight identity, verified external bindings keyed by trusted issuer and subject, organisation memberships, provider registrations, authentication policies and expiring invitations. Linking requires proof of control. A provider change can replace a binding while preserving the membership.

On organisation switch, validate the destination membership, permitted provider, assurance and authentication age. Challenge again when required. Issue audience-bound credentials for that context. Keep mutable business permissions and workforce data out of tokens.

## Consequences and check

The host federates with each provider itself for now, and issues only its own session cookie. [ADR 010](010-broker.md) compares that with OpenIddict and an operated broker. Account for signing key rotation, revocation, provider migration and recovery.

A sensitive action needs a sign-in from the last ten minutes, which the provider's `auth_time` proves. Linking another provider needs the same.

`SignInTests` uses two Keycloak realms. It verifies that equal emails never auto-link, that a linked identity can switch after satisfying destination policy, and that revoking one membership leaves the other usable.
