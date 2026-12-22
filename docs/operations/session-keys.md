# Keep people signed in across restarts

The pages and the identity host each encrypt their cookies with **session keys**, which ASP.NET Core creates and replaces every 90 days. Each host stores its session keys and encrypts them with a **key file** of its own. A restarted host reads both again, so nobody is signed out. This doesn't involve OpenBao, so a locked OpenBao stops nobody from signing in.

| Host | Where the encrypted session keys are | Settings |
|---|---|---|
| Identity | The `DataProtectionKeys` table of its own database | `SessionKeys__Files__0` |
| Web | A folder, because this host has no database | `SessionKeys__Files__0`, `SessionKeys__Folder` |
| Platform | Nowhere. It accepts only access tokens and has no cookies | None |

## Set up a host

1. Create a different file for each host.

   ```sh
   (umask 077 && openssl rand -base64 32 > identity.key)
   ```

2. Give the file to the host as a mounted secret that only its user can read, and set `SessionKeys__Files__0` to its path. In the published images, that user is `app` (ID 1654).
3. For the pages, mount storage that outlives the container at `/session-keys`. The image sets `SessionKeys__Folder` to that path, and the `app` user must be able to write there.

Copies of one host need the same file and the same store. Copies of the pages on several machines therefore need a shared folder.

Outside development, a host stops at the start when its file is missing or malformed, or when it can't write to its store.

## Protect and back up the file

- **Keep the file away from the database, the folder and their backups.** Someone who has a host's file and its stored session keys can make cookies that the host accepts. With those of the identity host, they can sign in as anyone.
- **Keep one copy of each file in your store for secrets.** Losing a file loses no business data. The host makes new session keys with a new file, and everyone signs in again.

## Replace a file on schedule

The first file in the list encrypts new session keys. Every file in the list decrypts.

1. Create a new file. Set `SessionKeys__Files__0` to the new one and `SessionKeys__Files__1` to the old one.
2. Restart every copy of the host. Nobody is signed out.
3. Remove the old file after 91 days. By then the host has made new session keys with the new file, and every cookie from before has expired.

Removing the old file earlier signs everyone out of that host once.

## Replace a file that may have leaked

The old session keys are no longer safe, so the host must stop accepting them. This signs everyone out of that host.

1. Stop every copy of the host.
2. Delete its session keys: run `DELETE FROM "DataProtectionKeys";` in the identity host's database, or delete the `key-*.xml` files in the pages' folder.
3. Replace the file, with no old file in the list, and start the host.

After a leak at the pages, also treat the tokens inside stolen cookies as exposed. An access token lasts five minutes. A refresh token lasts up to 12 hours and needs the pages' client secret, so replace `Identity__Secret` and `Web__Secret` too.

## What has been tested

| Case | Where |
|---|---|
| Both sessions continue after every host restarts | `Api/SessionKeys.test.cs`, and a browser test that replaces the containers in CI |
| The native executable of the pages reads its stored keys again | The same browser test, and by hand on 22 December 2026 |
| A new file before the old one, a missing old file, a damaged or missing file, and a store that can't be written | `Deydotci.SessionKeys/KeyFiles.test.cs` |

These parts are **not rehearsed**: several copies of one host, a shared folder between machines, and the leak procedure.
