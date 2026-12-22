# 011 — Encrypt confidential details with keys held in OpenBao

**Accepted**

Deyci chose OpenBao on 22 December 2026, on the condition that its [restart procedures](../operations/openbao.md) are clearly documented.

## Context

The platform holds home addresses, bank accounts and national IDs. Article 32 of the GDPR names encryption as one appropriate measure. Someone who copies the database or a backup must not be able to read these values.

Deyci asked for a post-quantum design that depends less on elliptic curves, and doesn't want to depend on a key service that only one provider sells.

## Decision

1. **Each value has its own AES-256-GCM key.** The platform encrypts the value, and OpenBao encrypts that key with the organisation's master key. The database holds only the two encrypted parts. No elliptic curve or other public-key algorithm protects stored data.
2. **Each organisation has its own master key, which never leaves OpenBao.** The platform may create a master key and use it. Its policy doesn't let it read, export, rotate or delete one.
3. **Each encrypted value is bound to its organisation, worker and kind of detail.** A value that someone copies to another row doesn't open.
4. **We run OpenBao ourselves.** Development and tests use the real server, so there is no stand-in that behaves differently. `IKeyService` is the only part of the platform that names a key service.
5. **An outage of OpenBao affects confidential details only.** Recording and revealing one answers HTTP 503. The platform starts and serves everything else, and recovers by itself.

## Options

| Option | Why we didn't choose it |
|---|---|
| A cloud provider's key service | It ties the platform to one provider and adds the first full SaaS dependency. |
| A master key in the platform's configuration | Anyone who can read the host's configuration could decrypt every organisation. No separate system would record its use. |
| PostgreSQL's `pgcrypto` | The key would travel to the database, which is the system that we want to protect against. |
| HashiCorp Vault | It works in the same way, but its Business Source Licence restricts some uses. OpenBao is an open-source fork under the Mozilla Public License. |

## Post-quantum status

| Where | Today | What remains |
|---|---|---|
| Stored details | AES-256 only | Nothing |
| Platform to OpenBao | A test from the .NET 11 container image negotiated `X25519MLKEM768`, which combines a curve with ML-KEM | Require it on real hosts |
| Platform to PostgreSQL | PostgreSQL 18.7 defaults to curves alone | Require the hybrid group in PostgreSQL's configuration |
| Browsers to the platform | Depends on the future host's proxy | Choose a host that supports the hybrid group |
| Public TLS certificates and customers' sign-in tokens | RSA or elliptic-curve signatures | Certificate authorities and customers' providers must change first |

The hybrid group still uses a curve, but an attacker must break ML-KEM as well to read recorded traffic. The signatures in the last row don't expose recorded data. They matter once someone can forge them.

## Consequences

- **We operate a second stateful service.** It needs three nodes, backups, share holders and rehearsed restarts.
- **Losing the master keys loses the details.** OpenBao's backups must be at least as recent as PostgreSQL's.
- **A running platform can still decrypt.** Encryption protects copied databases and backups. Someone who controls the platform's process can request values, and OpenBao's audit file records each request.
- **Names aren't encrypted.** Membership events and workforce records still hold them as plain text.

## Still open

- How production nodes unlock: people with shares, or an HSM. This waits for the choice of host.
- Destroying an organisation's master key when its data must be erased, and how long backups keep that key.
- Retention, export and erasure of personal data, and moving names out of immutable events.
