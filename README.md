# deydotci platform

A workforce platform built on Hyper, Wolverine and Marten, with tests beside the code through Inlay. Milestone 0 proves the first product slice: a founding administrator delegates access to one branch of an organisation, and every read applies that scope. The second slice lets each root organisation choose shared or dedicated storage. The third signs people in through their own OpenID Connect providers. The fourth masks workers' confidential details, asks for a recent sign-in before it reveals one, and audits every attempt. Those details are encrypted with keys that OpenBao holds. The fifth starts the workforce register: people, their employers, employments, contracts and assignments to units. The sixth keeps their time: it is recorded, approved, corrected and voided.

| Project | What it holds |
|---|---|
| `src/Deydotci.Platform` | The API host: the business modules and the Wolverine.HTTP API under `/api`. It accepts only access tokens |
| `src/Deydotci.Web` | The host of the Hyper pages, published as a Native AOT executable. It keeps each person's tokens in an encrypted cookie and has no database. It reaches the platform only through a client that is generated from the API's OpenAPI document |
| `src/Deydotci.Identity` | The identity host: accounts, links to sign-in providers, and the tokens that OpenIddict issues. It has a database of its own |
| `src/Deydotci.SessionKeys` | A small library for the two hosts with cookies. It encrypts the keys of those cookies with a key file, so that a restart signs nobody out |
| `src/Deydotci.AppHost` | The Aspire setup for local development, and the browser tests |

- [The board for the first slice](docs/event-model/delegate-access.md)
- [The board for shared and dedicated roots](docs/event-model/provision-roots.md)
- [The board for sign-in, linking and switching](docs/event-model/sign-in.md)
- [The board for confidential details](docs/event-model/disclose-details.md)
- [The board for the workforce register](docs/event-model/employ-workers.md)
- [The board for attendance](docs/event-model/keep-time.md)
- [Restart and recover OpenBao](docs/operations/openbao.md)
- [Keep people signed in across restarts](docs/operations/session-keys.md)
- [Run the platform on Azure](docs/operations/azure.md)
- [The API as an OpenAPI document](docs/api/openapi.json)
- [Design system and UX specification](docs/design-system.md)
- [Decisions for milestone 0](docs/decisions.md)
- [Architecture decision records](docs/adr/README.md)

## Run it

You need the .NET SDK from `global.json` and Docker.

```sh
dotnet tool restore
dotnet run --project src/Deydotci.AppHost
```

[Aspire](https://aspire.dev) starts PostgreSQL, Keycloak and OpenBao, and then the three hosts. `src/Deydotci.AppHost/Program.cs` describes them. The terminal shows a link to the dashboard, which has every log and can restart one part alone. Pressing Ctrl+C stops everything. The data stays in the Docker volumes `deydotci-postgres` and `deydotci-openbao`. Delete both or neither, because the database holds details that only the keys in OpenBao can open. When the hosts run from images, the volume `deydotci-web-keys` keeps the pages' sessions, and you can delete it alone.

Open http://localhost:5100. The identity host runs on port 5110 and the API on port 5120. Provision an organisation with shared storage, then add units, employers, members, grants and workers. A dedicated organisation waits until staff [approve it with a command](docs/operations/dedicated-databases.md). It then gets its own PostgreSQL database, so the database user must be allowed to create databases. To run the hosts from the images that the `Dockerfile` builds, set `Platform__Container=true` first.

Two Keycloak realms on http://localhost:5180 stand in for two customers' providers. The sign-in page asks for a work email address, and its domain leads to one of them. The provider then asks for an account. Each password is the same as the username.

| Provider | Work email address to type | Accounts |
|---|---|---|
| Harbour | Anything at `harbour.example` | `ada`, `ben` |
| Meridian | Anything at `meridian.example` | `ada`, `mia` |

The two `ada` accounts share an email address, and the platform still treats them as strangers until you link them. To try the whole flow, sign in as `ada` at Harbour, provision an organisation, invite a member and open the invitation link in a private window as `ben`.

Register a real provider with these settings of the identity host, and give it the callback address `https://{identity host}/signin-oidc/{key}`:

```sh
Auth__Providers__acme__Name="Acme"
Auth__Providers__acme__Authority="https://login.acme.example"
Auth__Providers__acme__ClientId="deydotci"
Auth__Providers__acme__ClientSecret="..."
Auth__Providers__acme__Domains__0="acme.example"
```

The domains are those of the work email addresses of its people. Two providers can't share one. Add `Providers__acme="Acme"` to the platform's settings too.

The pages are native HTML forms, so they work while Datastar's CDN is unreachable. The members list and the workforce list also update themselves while they are open, which needs Datastar.

To run two copies of the pages and two of the API behind proxies, set `Platform__Copies=2`. [ADR 013](docs/adr/013-live-pages.md) says what a proxy in production must do.

### Run it in a GitHub codespace

A codespace needs only a browser. Open one on this repository and run this in its terminal:

```sh
scripts/codespace.sh
```

The script installs the .NET SDK when it is missing, starts everything and prints the platform's link. Run it again after the codespace has stopped. The data stays until you delete the codespace.

GitHub gives each port its own HTTPS address, such as `https://{codespace}-5100.app.github.dev`, and only your GitHub account can open it. Browsers use those addresses, and the hosts call each other through `localhost`. Keep the ports private, because the accounts and secrets in this repository are public. Running the hosts from their images (`Platform__Container=true`) doesn't work in a codespace.

## Settings outside local development

[`deploy/azure`](docs/operations/azure.md) sets all of these on one small machine.

| Host | Setting | Value |
|---|---|---|
| Identity | `ConnectionStrings__Identity` | Its own PostgreSQL database, which no other host may open |
| Identity | `Issuer` | Its public HTTPS address |
| Identity | `Web__Address`, `Web__Secret` | The public address of the pages, and the secret that they share |
| Identity | `Certificates__Signing__0`, `Certificates__Encryption__0`, `Certificates__Password` | PKCS #12 files. To replace one, add the new file, restart the identity host and then the platform, and remove the old one after the longest token lifetime of 12 hours |
| Identity, Web | `SessionKeys__Files__0` | [A key file](docs/operations/session-keys.md) for each host, which keeps people signed in across restarts |
| Web | `SessionKeys__Folder` | Where the pages store their encrypted session keys. The image uses `/session-keys`, so mount lasting storage there |
| Platform | `ConnectionStrings__Platform` | The control plane's database |
| Platform | `Identity__Issuer`, `Providers__{key}` | The identity host's address, and the name of each provider that a policy can require |
| Web | `Api__Address` | The API's address, which the browser never needs |
| Web | `Identity__Issuer`, `Identity__Secret` | The identity host's address and the shared secret |

Set `PublicAddress` on the identity host and on the pages when a proxy on the same machine replaces the `Host` header. The host then accepts that one address from `X-Forwarded-Host`.

Set `Identity__MetadataAddress` when a host can't reach the identity host through its public address. Requests to the pages carry about 5 KB of cookies, so a proxy in front of them must accept headers of that size. Live pages need more from it, which [ADR 013](docs/adr/013-live-pages.md) lists.

## Test it

```sh
dotnet inlay test --profile fast   # use this while you work
dotnet inlay test --profile slow   # the browser, recovery and live page tests
dotnet inlay test                  # both
```

Mark a test class with `[Trait("Category", "slow")]` when it drives a browser, restarts hosts or waits for a timeout. A pull request runs only the fast tests. The slow tests run after each merge to `main`, and on a pull request that has the label `full tests`. `inlay.profiles.json` defines both profiles.

Inlay builds the colocated `*.test.cs` files into a generated xUnit project under `obj/inlay` and runs them.

| Checks | What they cover |
|---|---|
| `Organisations/OrganisationChart.test.cs`, `Access/Delegation.test.cs` | Pure decisions: chart rules, scopes, delegation, revocation and expiry |
| `Access/Specs/DelegatingAccess.test.cs` | The examples of the imported board as Bobcat specifications, through Wolverine and PostgreSQL |
| `Access/Specs/BoardExamples.test.cs` | Every imported example has one specification, and every specification has an example |
| `Tenancy/Placement.test.cs`, `Onboarding/Provisioning.test.cs`, `Onboarding/ProvisioningProgress.test.cs` | Pure placement and provisioning decisions, and how the saga advances |
| `Onboarding/ProvisioningRecovery.test.cs` | A host that stops part of the way through provisioning, a step that runs out of retries, racing replies, and a control plane that goes away |
| `Onboarding/DedicatedCommand.test.cs` | Staff's command: a dedicated root that creates nothing until it is approved, a declined one, and two answers at once |
| `Program.test.cs` | The board examples through the pages, the API and PostgreSQL: delegation, shared and dedicated roots, rejected forms, retries and conflicting joins |
| `Hosts.test.cs` | No checks of its own. It runs the three hosts in one process for the checks that go through the pages |
| `Organisations/SignInPolicy.test.cs`, `Identity/Invitation.test.cs`, `Access/MembershipRevocation.test.cs` | Pure decisions: sign-in policies, invitations and revoked memberships |
| `Deydotci.Identity/Accounts/AccountRules.test.cs`, `Deydotci.Identity/SignIn/ProviderSignIn.test.cs`, `Deydotci.Identity/SignIn/Session.test.cs` | Pure decisions: provider links, which domain leads to which provider, and the sign-ins that a session keeps |
| `Onboarding/JoiningProgress.test.cs`, `Onboarding/JoiningRecovery.test.cs` | How a join advances, a host that stops part of the way through, lost replies, lost authority and late messages |
| `Api/SignIn.test.cs` | The sign-in board through PostgreSQL and two Keycloak realms: linking, switching, invitations, revocation, and pages that never name another customer's provider |
| `Workforce/Employments.test.cs`, `Shared/DayPeriod.test.cs` | Pure decisions: registering, moving and ending employments, contract terms, who may do it, and which units see a worker on a day |
| `Workforce/Disclosure.test.cs` | Pure decisions: who may record or reveal a confidential detail, and what the audit holds |
| `Workforce/WorkforceRegister.test.cs` | The register's board through the pages and PostgreSQL: two jobs, contracts, employee numbers, moves, leavers, scope, and a comparison of the stored places with a replay |
| `Attendance/Timekeeping.test.cs` | Pure decisions: night shifts, changes of the clocks, overlaps, corrections, approvals of a revision, and whose unit decides |
| `Attendance/Attendance.test.cs` | The attendance board through the pages and PostgreSQL: totals, repeated requests, stale pages, scope after a move, and overlapping entries at the same time |
| `Api/WorkerDisclosure.test.cs` | The disclosure board through PostgreSQL and Keycloak: step-up, refusals, the audit, and a search of every log line and table for the revealed value |
| `Protection/ValueProtector.test.cs` | Encryption against a real OpenBao: moved or changed values, a restart, an outage and the platform's limited rights |
| `Api/Session.test.cs` | Tokens: renewal, sign-out, an identity host that is down, requests from another site, and what the API and the identity host refuse |
| `Api/SessionKeys.test.cs`, `Deydotci.SessionKeys/KeyFiles.test.cs` | Both sessions after a restart, replaced, damaged and missing key files, and a store that can't be written |
| `Api/ApiDocument.test.cs`, `Api/Views.test.cs` | The committed OpenAPI document matches the API, and the contracts name the same choices as the domain |
| `Signals/LivePages.test.cs` | Live pages with two copies of the API and of the pages: who gets which patch, copies that stop, lost signals, renewed, ended and idle sessions, and who may read the signals |
| `Signals/Changes.test.cs`, `Deydotci.Web/Live/LiveStream.test.cs` | Every stored event and document has an area, many signals become one read, and when a stream ends |
| `Modules.test.cs` | Module boundaries, and that hosts share only the library for session keys |
| `Deydotci.AppHost/BrowserJourneys.test.cs` | Chromium through the whole Aspire setup: an invitation, a policy that needs another provider, step-up before a detail is revealed, a night shift that is recorded and corrected, and a restart that signs nobody out |
| `Deydotci.AppHost/LivePages.test.cs` | A live page in Chromium while each copy of the pages and the API crashes and then restarts, a hidden tab, and an ended session |
| `Deydotci.AppHost/SessionExpiry.test.cs` | A session that ends on an open page: a command, a live stream and unsaved input. It uses `/lab/session`, which only a development host maps |

The integration checks start disposable PostgreSQL, Keycloak and OpenBao containers through Testcontainers, so Docker must be running.

The browser tests start the AppHost with free ports and no stored data, so they can run beside your own copy. Playwright downloads Chromium on the first run, unless `BROWSER_PATH` names an installed one. The tests of sessions and live pages load Datastar from its CDN, unless `DATASTAR_PATH` names a copy of `datastar.js`. A failed test saves its pages and every log to `TestResults/browser`. CI sets `Platform__Container=true`, so there the tests drive the built images.

```sh
dotnet inlay test --project Deydotci.AppHost    # the browser tests alone
dotnet inlay test --project Deydotci.AppHost -- --explicit only   # the cases that Hyper still fails (hyperwidgets issue 227)
dotnet inlay test --project Deydotci.Platform   # the hosts and their rules
```

### Measure live pages under load

The load test runs release builds of two copies of the pages and two of the API, with empty databases. It needs Docker and Linux, and no test in CI runs it. [ADR 013](docs/adr/013-live-pages.md) has the results so far.

```sh
scripts/load/setup.sh build && scripts/load/setup.sh up
taskset -c 3 dotnet run -c Release scripts/load/live-pages.cs -- delay   # or crash, or crowd
scripts/load/setup.sh down
```

The hosts use cores 0 to 2, unless `CORES` names others. Compare only results from one machine.

## API

Only the pages call the API. Each request carries the person's access token, which lasts five minutes. A development host describes the API at `/api/openapi.json`. The endpoints and the types in `Api/Contracts` are the only source. When you change one, write the new document and commit it:

```sh
scripts/api-document.sh
```

The script needs only the API to compile. A test fails while the committed document differs from the API.

The next build generates the client of the pages from that document, with the source generator of [Refitter](https://github.com/christianhelle/refitter). `src/Deydotci.Web/Client/platform.refitter` holds its settings. A page that uses something that the API no longer offers then fails to compile.

## Event Model

```sh
scripts/event-model.sh          # imports the board, then writes derived.mmd and derived.emspec.json from the host
scripts/event-model.sh --check  # fails when the committed files differ from the board or the host
```

The board is `docs/event-model/delegate-access.emlang.yaml`. [The round trip page](docs/event-model/round-trip.md) explains how to change it.

The host reads the control plane's database even for these commands, so the script starts an empty PostgreSQL container and removes it afterwards. Set `ConnectionStrings__Platform` to use another database.

The host also runs JasperFx commands. For example, `dotnet run --project src/Deydotci.Platform -- describe-event-model` prints every slice.
