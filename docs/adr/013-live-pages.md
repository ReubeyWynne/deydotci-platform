# 013 — Keep open pages current with signals and fresh reads

**Accepted**

Deyci approved the design on 22 December 2026, starting with the members list. [The design document](https://claude.ai/artifact/UfnwvJ5DvV1emnhn2mSaTf) has the measurements.

## Context

A list on an open page went out of date until someone reloaded it. The pages and the API are separate hosts, and each can run as several copies. A change arrives at one copy of the API, while the people who should see it are connected to any copy of the pages. People in one organisation also see different rows, because each list applies the viewer's own scope.

## Decision

1. **The API sends only which areas of which organisation changed, and optionally which resources.** A signal holds no data, so it can't show anybody what they may not see. `ChangeAreas` names the area of every stored event and document. A type that nobody has listed counts for every area. A resource is the opaque ID of the event stream that a commit wrote to. It lets a page about one worker or one player ignore changes to everyone else.
2. **Signals leave after the commit, through `pg_notify` in the control plane's database.** Marten calls `CommitListener` after each commit to an organisation's storage. `ChangeSender` then sends at most every 50 milliseconds on a connection of its own. Every copy of the API listens on one connection.
3. **Each copy of the pages holds one signal stream, `GET /api/signals`.** It uses a token of its own from the identity host. The token has the scope `signals` and names no person, so it opens nothing else.
4. **Each live page then reads again as its own viewer.** `LiveStream` sends a patch only when the answer differs from what the page shows. No copy keeps anything that another one needs, so a browser can reconnect to any copy. A copy remembers its latest answers for six minutes only to keep the next patch small.
5. **Every stream ends in the last seconds of its access token and starts again with a read.** The new request renews the token. It also repairs a lost signal, and it removes a grant that ran out by its date.

## Rules for a live page

- A stream patches lists and totals, and never a form. The form and the stream each state a fingerprint of the choices on offer. The browser compares them and shows a line above the form when they differ.
- Only the stream patches a live list. A search replaces the stream, and a saved form starts it again, so it reads at once. The handler of a form therefore doesn't need to know which search or page of the list is open.
- An open dialog stays open through a patch, because the browser owns its `open` attribute.
- A viewer has one mark and no queue. It reads at most once a second, and one copy of the pages runs at most 4 of these reads at a time, so that they don't delay the pages that people open.
- **A patch holds only what changed.** The members list sends the members who changed or left. It sends the whole list when somebody joins or the order changes, because an insertion that arrives twice would show that person twice. The kit's `DataList` has no patch for one row, so the workforce page sends its table.
- **A page sends the fingerprint of the answer that it shows**, in the signal `shown`. A stream that opens therefore sends nothing until the answer differs.
- **No patch is larger than 64 KiB**, because Hyper refuses a larger one on a protected stream. `LivePatches` splits a long list into several patches, and the signal stays at `new` until the last one has arrived.
- **A list has one dialog, and not one for each row.** The button asks the server for its content. 25 members with two grants each used to need 181 KB of dialogs in each patch.
- The streams carry `[Authorize, SessionStream]`, so Hyper ends them with the session. `LiveSessions` sets Hyper's limit for one stream to six minutes, because our own streams end and reconnect within five.
- When the session is over, the page shows a link to sign in and keeps what the person was typing. A viewer who lost access loses the content too.
- The last patch of a stream is `Patch.End`. Datastar can ask once more, when it reads the end of the stream before it has dropped the replaced element. Hyper then answers without content, which is the only answer that stops it.
- A stream request doesn't count as activity. The cookie keeps the time of the last other request, so a page that stays open doesn't extend the 12-hour limit. Deyci hasn't decided this yet, and `Session.NoteActivity` is the only place to change.
- The page works without the stream, and without script.

## Resources

- **A signal without a resource means that any part of the area may have changed.** The members and workforce lists watch whole areas, because almost any change in the area can affect a list.
- **A page can also name the resources that its read depends on.** It then hears of changes to those resources and of changes that name none. It must list every stream that its read depends on, because the signal names only the stream that an event was written to. When a page can't be sure, it watches the area.
- **Only a listed event type names a resource.** A plain document, a deletion, an event with no stream ID and a type that nobody has listed name the whole area, because they have no stream that a page could depend on.
- **Many resources collapse to the area.** `PendingChanges` keeps at most 20 resources for each area of each organisation and keeps the area alone beyond that. A change of the whole area hides the resources of that area. This keeps a notification well under the 8,000 bytes that PostgreSQL allows, and it keeps the memory of a slow reader fixed.
- **The text form stays readable by every earlier copy.** An area always appears by its plain name, as before, and a second word such as `Workforce:3c…|8d…` follows when resources are known. An earlier copy of the API reads the unknown word as a change in every area. An earlier copy of the pages finds the plain name and reads the whole area. Both read more often and never less, so the copies can run together during a release, in either order.

The members list and the workforce list are live. The pages that follow the setup of an organisation, or a join, still reload themselves through the `Refresh` header. They usually last seconds and hold no form, and the header works without script. Their progress is in the control plane, which sends no signals.

The code has one part for each job:

| Part | Job |
|---|---|
| `Changes` | Receives the signals and marks the open pages that they concern |
| `ViewerReads` | Reads from the API as the viewer, with a limit for the whole host |
| `LiveStream` | Decides when a page reads, when it gets a patch and when its stream ends |
| `LivePatches` | Packs the parts of a change into patches that Hyper accepts |
| `LiveSessions` | Sets how Hyper ends a stream with its session |
| `MemberListChanges` | Finds the members who changed |
| `LiveRegion` | Draws the part of the page that needs access, and opens the stream |
| `OutdatedForm` | Says when the choices of a form are out of date |
| The page, such as `WorkersPage` | Decides which of its components a change patches |

## What the hosts need

- **A proxy in front of several copies** must keep the original `Host` header and must not buffer. It needs no sticky sessions. Its idle limit must be longer than 20 seconds, because an idle stream sends something that often. A limit of 30 to 60 seconds frees a browser from a copy that hangs.
- **The proxy must stop sending requests to a copy before that copy stops.** A copy of the API refuses new connections as soon as it shuts down. Until the proxy notices, some of the pages' requests to it fail, and a person can see an error.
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

## Measurements

`scripts/load` measured this on 22 December 2026, on a machine with four cores. The two copies of the pages, the two of the API, the identity host, the proxy and PostgreSQL shared three of them. The figures show how the design behaves and not what a larger setup can carry. The patches have become smaller since then, and these figures leave that out.

| Measure | Target | Result |
|---|---|---|
| Delay from a command to the patch, 95th percentile, with 1,000 pages in 50 organisations and 5 changes a second | 1 second | 74 ms over seven minutes, in which every stream restarted once |
| Every page is current after a copy crashes, with a change in all 50 organisations at that moment | 5 seconds | 4.0 seconds for the pages, 2.8 for the API |
| The same after a copy shuts down normally | 5 seconds | 5.7 seconds for the pages, 3.7 for the API |
| Memory of the pages for each open page | 200 KB | 35 to 88 KB |
| Slowdown of other page loads while an organisation with 200 viewers changes every second | 20% | From 12 to between 15 and 23 ms at the median, and from 15 to between 34 and 38 ms at the 95th percentile |

- **The last target is missed, and the limit of 4 reads is what keeps the slowdown small.** With 32 reads at a time, the 95th percentile was about 200 ms. With 8 it was about 65 ms. In normal use, 95% of the patches still arrived within 100 ms.
- **Most of the 5.7 seconds come from the changes themselves.** The same 50 changes take 3.3 seconds to reach every page when no copy stops, because they cause 1,000 reads at once.

## Consequences

- **A signal can get lost** when a copy of the API crashes between a commit and the send. Live pages then catch up within five minutes, or when the person reloads.
- **A page that watches resources must keep its list complete.** A stream that the page doesn't list can change without a read, until the next reconnect within five minutes.
- **Reads grow with the viewers of an organisation**, because each viewer reads for themselves. One read costs about 7 milliseconds of processor time across all hosts and PostgreSQL. An organisation with 200 viewers that changes every second therefore uses more than one core.

## Check

`Signals/LivePages.test.cs` runs two copies of the API and two of the pages over one PostgreSQL. `Deydotci.AppHost/LivePages.test.cs` does the same with a browser and proxies, kills each copy, and then replaces all of them while a form is half filled in.
