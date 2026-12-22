# 012 — Encrypt each host's session keys with a key file

**Accepted**

Deyci chose a key file "for now" on 22 December 2026, over OpenBao, a certificate and a hardware security module.

## Context

ASP.NET Core encrypts cookies with its Data Protection keys. In a container it kept them only inside the container, so each restart signed everyone out. The pages and the identity host have cookies. The API accepts only access tokens, so it needs no such keys.

## Decision

1. **Each host has its own keys and its own 256-bit key file.** Only copies of the same host share them. The file encrypts the keys with AES-256-GCM before they are stored, so no public-key algorithm protects them.
2. **The identity host stores its keys in its own PostgreSQL database.**
3. **The pages store their keys in a folder.** ADR 008 gives that host no database, and losing the folder only makes people sign in again.
4. **A small library, `Deydotci.SessionKeys`, holds the encryption.** ASP.NET Core still creates and replaces the keys. It has no built-in encryption with a key file.

## Options

| Option | Why we didn't choose it |
|---|---|
| OpenBao | A host that restarts while OpenBao is locked couldn't read its cookies. Sign-in would then wait for people with shares. |
| A certificate | ASP.NET Core has this built in, but it relies on RSA, which isn't post-quantum. |
| A hardware security module | It costs the most and depends on the choice of host. |
| A database for the pages | Copies on several machines wouldn't need a shared folder. It adds a database, credentials and a driver to a host that needs none of them otherwise. |

## Consequences

- **The file and the store together open every session of that host.** They must be kept and backed up apart. [The runbook](../operations/session-keys.md) covers this and how to replace a file.
- **Copies of the pages on several machines need a shared folder.** Choose a database for them instead if the production host can't offer one. Only one line of `Deydotci.Web/Program.cs` names the store.
- **The decryptor's type name is part of each stored key.** Renaming it signs everyone out once.
