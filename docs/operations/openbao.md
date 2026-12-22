# Restart and recover OpenBao

After any restart, OpenBao is **locked** until it gets its unlock key. While it is locked, nobody can record or reveal a confidential detail, and the rest of the platform works. The platform doesn't need a restart. It signs in to OpenBao again on the next request.

Never delete OpenBao's storage to fix a problem. The organisations' master keys exist only there and in its backups. Without them, every confidential detail is permanently unreadable.

## Find the procedure

| What happened | What to do |
|---|---|
| Someone restarted the development container | [Nothing. It unlocks itself.](#development-unlocks-itself) |
| You need to restart a node for an upgrade or a host patch | [Restart one node at a time](#restart-one-node-at-a-time) |
| One node restarted by itself | [Unlock that node](#unlock-a-node) |
| Every node is down or locked | [Recover from a full outage](#recover-from-a-full-outage) |
| The storage is lost or damaged | [Restore a backup](#restore-a-backup) |
| No administrator can sign in | [Create a temporary administrator token](#create-a-temporary-administrator-token) |
| A share holder leaves, or a share may have leaked | [Replace the shares](#replace-the-shares) |
| OpenBao answers HTTP 500 to everything | Free space on the disk that holds the audit file |
| The platform's credentials may have leaked | [Replace the platform's credentials](#replace-the-platforms-credentials) |

## Check the current state

Ask each node separately, because each one locks and unlocks alone.

```sh
export BAO_ADDR=https://bao1.example:8200
bao status
curl -s -o /dev/null -w '%{http_code}\n' "$BAO_ADDR/v1/sys/health"
```

| Health code | Meaning |
|---|---|
| 200 | The node is unlocked and active. |
| 429 | The node is unlocked and on standby. It forwards requests to the active node, so a load balancer must treat it as healthy. |
| 503 | The node is locked. |
| 501 | The node has no storage yet. If it used to have some, stop and [restore a backup](#restore-a-backup). Don't initialise it. |

The platform answers HTTP 503 when someone records or reveals a detail while OpenBao is unavailable. A reveal that fails this way shows no value and leaves no audit record.

## Development unlocks itself

`src/Deydotci.AppHost/Program.cs` runs one node with a static unlock key from `dev/openbao/seal.key`. That key is public, so this setup is for development only.

```sh
dotnet aspire resource openbao restart
curl -s -o /dev/null -w '%{http_code}\n' http://127.0.0.1:8200/v1/sys/health   # 200 after about two seconds
```

- A **wrong key** leaves OpenBao running and locked. Its log says `failed to unseal core` and `message authentication failed`. Restoring the right key and restarting brings the data back.
- A **missing key file** stops OpenBao from starting. Its log says `Error configuring seal "static"`.

The master keys are in the Docker volume `deydotci-openbao`, and the database is in `deydotci-postgres`. Delete both or neither. Deleting only `deydotci-openbao` leaves details that nobody can read.

## The production setup that these procedures assume

These procedures assume three nodes on separate machines, with OpenBao's own Raft storage and TLS 1.3. Two of the three nodes must be running and unlocked. There are two ways to unlock them:

- **People unlock each node with shares.** The unlock key is split into five shares, and any three unlock a node. No machine can unlock itself, so an unplanned restart waits for three people.
- **A node unlocks itself with a key from elsewhere.** The key comes from a hardware security module (HSM) or from a protected file. Restarts need nobody, and the outside key becomes the thing to protect and back up.

[ADR 011](../adr/011-encryption.md) leaves this choice open until there is a host. The commands on this page use shares. With self-unlocking nodes, skip each unlock step.

Give each share to a different person, and keep every share away from the backups. Losing three of the five shares makes the next restart permanent, because the remaining two can't unlock anything.

Each node's configuration follows this pattern. Every node has the same `audit` block and its own names.

```hcl
storage "raft" {
  path    = "/openbao/file"
  node_id = "bao1"
  retry_join {
    leader_api_addr     = "https://bao2.example:8200"
    leader_ca_cert_file = "/openbao/config/ca.crt"
  }
  retry_join {
    leader_api_addr     = "https://bao3.example:8200"
    leader_ca_cert_file = "/openbao/config/ca.crt"
  }
}

listener "tcp" {
  address         = "0.0.0.0:8200"
  tls_cert_file   = "/openbao/config/tls.crt"
  tls_key_file    = "/openbao/config/tls.key"
  tls_min_version = "tls13"
}

api_addr     = "https://bao1.example:8200"
cluster_addr = "https://bao1.example:8201"

audit "file" "main" {
  options = { file_path = "/openbao/audit/audit.log" }
}
```

OpenBao 2.7 accepts audit devices only from this file, and refuses `bao audit enable`. Only the active node writes requests to its audit file, so collect the files from all three. A **full audit disk** makes OpenBao answer HTTP 500 to every request. Freeing space brings it back without a restart. Alert on that disk's free space.

## Unlock a node

Three share holders each run this command against the locked node. The command asks for the share, so the share stays out of the shell's history.

```sh
export BAO_ADDR=https://bao1.example:8200
bao operator unseal
bao status      # Sealed must be false
```

## Restart one node at a time

The service continues throughout, as long as two nodes stay unlocked. Arrange for three share holders before you start.

1. Check that all three nodes are unlocked, and take [a backup](#take-a-backup).
2. Restart a standby node, then [unlock it](#unlock-a-node).
3. Wait until its health code is 429 and `bao operator raft list-peers` shows it as a voter. Only then go to the next node.
4. Repeat steps 2 and 3 for the other standby node.
5. Move the active role away from the last node with `bao operator step-down`. Then restart and unlock that node.
6. Reveal a test detail through the platform.

## Recover from a full outage

1. Start all three nodes. Each one comes back locked.
2. Unlock two of them. The service returns once those two choose an active node, which took about 15 seconds in the rehearsal.
3. Unlock the third node, so that the next failure doesn't stop the service.
4. Reveal a test detail through the platform.

If only one node can start, don't initialise the others again. Repair their machines, or [restore a backup](#restore-a-backup).

## Take a backup

```sh
bao operator raft snapshot save "openbao-$(date +%F-%H%M).snap"
```

- Take a backup every day, before each planned restart and **after each new organisation records its first detail**. That first detail creates the organisation's master key.
- Keep an OpenBao backup that is **at least as recent as each PostgreSQL backup**. A PostgreSQL backup can hold details whose master key is missing from an older OpenBao backup.
- Store the two kinds of backup in different places. Someone needs a PostgreSQL backup, an OpenBao backup and the unlock key to read a detail.
- Keep the shares that were current when each backup was made, until that backup is deleted. A backup opens only with those shares.
- Straight after a restart, the command can fail with `nothing new to snapshot`. It works again after the next write.

## Restore a backup

This procedure rebuilds the cluster from one new node. Keep the old storage until step 8 succeeds.

1. Stop the platform's access to the old nodes. Start one new node with empty storage.
2. Initialise it with temporary shares, then unlock it with them. The restore replaces these shares and the temporary token.

   ```sh
   bao operator init -key-shares=1 -key-threshold=1
   bao operator unseal
   bao login
   ```

3. Restore the backup.

   ```sh
   bao operator raft snapshot restore -force openbao-2026-12-22-0900.snap
   ```

4. Unlock the node with the **original** shares from the time of the backup.
5. Start two more nodes with empty storage, and with `retry_join` pointing to the restored node. Don't initialise them. Unlock each one with the original shares.
6. Wait until `bao operator raft list-peers` shows three voters. They become voters after about ten seconds.
7. Replace the platform's credentials. A restore brings back the credentials, policies and shares from the time of the backup, including any that you destroyed since.
8. Point the platform at the new nodes and reveal a detail from several organisations.

## Create a temporary administrator token

Revoke the root token after the first setup, and give administrators their own sign-in. If every administrator sign-in is lost, three share holders can create a new root token. OpenBao 2.7 refuses this by default, so it needs a listener that only the machine itself can reach.

1. Add this listener to every node, because any of them can become active. Then [restart one node at a time](#restart-one-node-at-a-time).

   ```hcl
   listener "tcp" {
     address         = "127.0.0.1:8210"
     tls_cert_file   = "/openbao/config/tls.crt"
     tls_key_file    = "/openbao/config/tls.key"
     tls_min_version = "tls13"
     disable_unauthed_generate_root_endpoints = false
   }
   ```

   You can't use `step-down` here without an administrator token. Restart the active node last, and expect a pause of about 15 seconds.

2. On the **active** node, start the process. Keep the `nonce` and the `otp` from the answer.

   ```sh
   export BAO_ADDR=https://127.0.0.1:8210
   bao write -f -format=json sys/generate-root/attempt
   ```

3. Three share holders each send their share. `key=-` reads the share from the terminal. Paste it, press Enter, then press Ctrl+D.

   ```sh
   bao write -format=json sys/generate-root/update nonce="$NONCE" key=-
   ```

4. Decode `encoded_token` from the last answer.

   ```sh
   python3 -c 'import base64, sys
   token, otp = sys.argv[1], sys.argv[2].encode()
   raw = base64.b64decode(token + "=" * (-len(token) % 4))
   print(bytes(a ^ b for a, b in zip(raw, otp)).decode())' "$ENCODED_TOKEN" "$OTP"
   ```

5. Repair the administrators' sign-in with the token. Then run `bao token revoke -self`, remove the listener and restart one node at a time again.

In 2.7.4, `bao operator generate-root` failed with `permission denied` even on this listener, because it calls a different path. The commands above worked.

## Replace the shares

An administrator starts the change, and three holders of the current shares approve it. The service continues, and stored details don't change.

```sh
bao operator rotate-keys -init -key-shares=5 -key-threshold=3
bao operator rotate-keys      # each of three holders, with the nonce from the first command
```

The last command prints the five new shares once. The old shares stop working for the running cluster at once. They still open older backups, so a leaked set of shares stays dangerous until those backups are deleted.

## Replace the platform's credentials

1. Create a new secret, and give it to the platform as `Keys__SecretId`.

   ```sh
   bao write -f auth/approle/role/platform/secret-id
   ```

2. Restart the platform, because it reads its credentials when it starts. Then reveal a test detail.
3. List the accessors, and destroy the old one.

   ```sh
   bao list auth/approle/role/platform/secret-id
   bao write auth/approle/role/platform/secret-id-accessor/destroy secret_id_accessor="$OLD"
   ```

Tokens that the old secret already created last for up to one hour. After a leak, revoke them immediately with `bao lease revoke -prefix auth/approle/login`. The platform then signs in again with its new secret.

## What has been rehearsed

These procedures ran on 22 December 2026 against OpenBao 2.7.4, with three nodes in containers on one machine and five shares.

| Procedure | Result |
|---|---|
| Rolling restart, with `step-down` before the active node | Decryption continued between restarts |
| Full outage | An active node was ready 26 seconds after the restart began, with the shares typed by a script |
| Backup, and restore to a new node | Old data opened after the node was unlocked with the original shares |
| Two empty nodes added to the restored node | Both joined and became voters |
| Temporary administrator token | Worked on the loopback listener |
| Replacing the shares | New shares unlocked a node, and old shares didn't |
| Declared audit file | The active node wrote to it, with tokens hashed |
| New platform secret, destroying an old one, and revoking its tokens | Worked |
| Full audit disk | Every request failed with HTTP 500 until space was freed |
| Development restart, wrong key, missing key | As described above |
| OpenBao stopped and started under the running platform | Automated in `Api/WorkerDisclosure.test.cs` |

These parts are **not rehearsed**: separate machines, an HSM, restoring a self-unlocking cluster, a first production setup, and an upgrade between OpenBao versions. The platform's policy in `dev/openbao/openbao.hcl` is the one to use in production, with new credentials. Rehearse this page on the real host before it holds a customer's data, and repeat the restore every quarter.
