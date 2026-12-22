# 013 — Keep open pages current with signals and fresh reads

**Accepted**

Deyci approved the design on 22 December 2026, starting with the members list. [The design document](https://claude.ai/artifact/UfnwvJ5DvV1emnhn2mSaTf) has the measurements.

## Context

A list on an open page went out of date until someone reloaded it. The pages and the API are separate hosts, and each can run as several copies. A change arrives at one copy of the API, while the people who should see it are connected to any copy of the pages. People in one organisation also see different rows, because each list applies the viewer's own scope.

## Decision

1. **The API sends only which areas of which organisation changed.** A signal holds no data, so it can't show anybody what they may not see. `ChangeAreas` names the area of every stored event and document. A type that nobody has listed counts for every area.
2. **Signals leave after the commit, through `pg_notify` in the control plane's database.** Marten calls `CommitListener` after each commit to an organisation's storage. `ChangeSender` then sends at most every 50 milliseconds on a connection of its own. Every copy of the API listens on one connection.
3. **Each copy of the pages holds one signal stream, `GET /api/signals`.** It uses a token of its own from the identity host. The token has the scope `signals` and names no person, so it opens nothing else.
4. **Each live page then reads again as its own viewer.** `LiveStream` sends a patch only when the answer has changed. No copy keeps anything that another one needs, so a browser can reconnect to any copy.
5. **Every stream ends in the last seconds of its access token and starts again with a read.** The new request renews the token. It also repairs a lost signal, and it removes a grant that ran out by its date.

## Rules for a live page

- A stream patches lists and totals, and never a form. A line above the form says when its choices are out of date.
- A viewer has one mark and no queue. It reads at most once a second, and one copy of the pages runs at most 32 of these reads at a time.
- When the session is over, the page shows a link to sign in and keeps what the person was typing. A viewer who lost access loses the content too.
- The last patch of a stream carries the ID `over`. Datastar asks once more with that ID and gets an answer without content, which is the only thing that always stops it.
- A stream request doesn't count as activity. The cookie keeps the time of the last other request, so a page that stays open doesn't extend the 12-hour limit. Deyci hasn't decided this yet, and `Session.NoteActivity` is the only place to change.
- The page works without the stream, and without script.

## What the hosts need

- **A proxy in front of several copies** must keep the original `Host` header and must not buffer. It needs no sticky sessions. Its idle limit must be longer than 20 seconds, because an idle stream sends something that often. A limit of 30 to 60 seconds frees a browser from a copy that hangs.
- **HTTP/2 between browsers and the proxy**, because a browser opens at most six HTTP/1.1 connections to one site, and each visible live page holds one.
- **A direct connection to PostgreSQL for the listener.** A pooler that hands out a connection for each transaction can't carry `LISTEN`.
- **One folder of session keys for all copies of the pages**, as [ADR 012](012-session-keys.md) says.

## Options

| Option | Why we didn't choose it |
|---|---|
| `NOTIFY` inside the transaction | PostgreSQL commits such transactions one at a time. It cut our commits by about 63% with 32 clients, in every database of the server. |
| Rendered patches from the API | The API would need to know each viewer's page and permissions. |
| A message broker or Redis | It adds a service, and a signal that gets lost is already repaired. |
| Change data capture, for example with [Wallaby](https://github.com/Hawxy/Wallaby) | It also delivers a change that committed just before a crash. According to its documentation, version 1.6.0 doesn't support Marten with separate databases, which our dedicated organisations use. It needs `wal_level = logical` and a replication slot, which keeps the log on disk while nobody reads it. |
| A regular check of Marten's latest event number | It would find a lost signal sooner. It needs a query for every database, and it misses a change that writes only a document. |

`ChangeSender.Changed` is the only entry for changes. A reader of PostgreSQL's log could call it in place of `CommitListener`, and nothing after it would change.

## Consequences

- **A signal can get lost** when a copy of the API crashes between a commit and the send. Live pages then catch up within five minutes, or when the person reloads.
- **Reads grow with the viewers of an organisation**, because each viewer reads for themselves. The load test that comes next must show where that stops being cheap.

## Check

`Signals/LivePages.test.cs` runs two copies of the API and two of the pages over one PostgreSQL. `Deydotci.AppHost/LivePages.test.cs` does the same with a browser and proxies, kills each copy, and then replaces all of them while a form is half filled in.
