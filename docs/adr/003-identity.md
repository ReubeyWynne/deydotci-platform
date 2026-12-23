# 003 — Federate identity and scope sessions to a membership

**Accepted** for the trust model. Broker implementation remains open.

## Context

One person may use different enterprise identity providers for different customers. A matching email address proves neither account ownership nor permission to enter another organisation.

## Decision

Trust one internal issuer. Maintain a lightweight identity, verified external bindings keyed by trusted issuer and subject, organisation memberships, provider registrations, authentication policies and expiring invitations. Linking requires proof of control. A provider change can replace a binding while preserving the membership.

On organisation switch, validate the destination membership, permitted provider, assurance and authentication age. Challenge again when required. Issue audience-bound credentials for that context. Keep mutable business permissions and workforce data out of tokens.

Each provider belongs to a customer, so the platform never shows one customer's provider to another. Deyci chose this on 23 December 2026:

- A visitor types a work email address, and its domain leads to the provider. The identity host uses the domain and stores no part of the address. It is never used to match accounts.
- A new organisation accepts only the provider that its founder signed in with. No policy accepts every provider.
- An administrator can choose only a provider that the organisation already accepts or that their own account has linked.
- An invitation offers only the providers that the inviting organisation accepts.
- The API names no provider without a token, and answers a hidden provider and an unknown one in the same way.

## Consequences and check

Somebody who guesses a customer's domain or provider key can still learn that it is registered, because the sign-in has to lead there. Use a provider key that doesn't name the customer where that matters. Nothing limits the rate of guesses yet.

An organisation that is older than these rules, or whose founder used the development sign-in, has no chosen provider. It accepts every session of its members until an administrator chooses one, and it can't go back.

The identity host federates with each provider and issues the tokens that the other hosts trust. [ADR 010](010-broker.md) compares that with an operated broker. Account for signing key rotation, revocation, provider migration and recovery.

A sensitive action needs a sign-in from the last ten minutes, which the provider's `auth_time` proves. Linking another provider needs the same.

`SignInTests` uses two Keycloak realms. It verifies that equal emails never auto-link, that no page shows another customer's provider, that a linked identity can switch after satisfying destination policy, and that revoking one membership leaves the other usable.
