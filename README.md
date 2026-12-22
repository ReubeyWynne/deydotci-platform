# deydotci platform

A workforce platform built on Hyper, Wolverine and Marten, with tests beside the code through Inlay. Milestone 0 proves the first product slice: a founding administrator delegates access to one branch of an organisation, and every read applies that scope. The second slice lets each root organisation choose shared or dedicated storage. The third signs people in through their own OpenID Connect providers. The fourth masks workers' confidential details, asks for a recent sign-in before it reveals one, and audits every attempt. Those details are encrypted with keys that OpenBao holds.

| Project | What it holds |
|---|---|
| `src/Deydotci.Platform` | The host: the business modules, the Wolverine.HTTP API under `/api`, the session and the redirects to sign-in providers |
| `src/Deydotci.Web` | The Hyper pages. They reach the platform only through a client that is generated from the API's OpenAPI document |
| `src/Deydotci.AppHost` | The Aspire setup for local development, and the browser tests |

- [The board for the first slice](docs/event-model/delegate-access.md)
- [The board for shared and dedicated roots](docs/event-model/provision-roots.md)
- [The board for sign-in, linking and switching](docs/event-model/sign-in.md)
- [The board for confidential details](docs/event-model/disclose-details.md)
- [Restart and recover OpenBao](docs/operations/openbao.md)
- [The API as an OpenAPI document](docs/api/openapi.json)
- [Decisions for milestone 0](docs/decisions.md)
- [Architecture decision records](docs/adr/README.md)

## Run it

You need the .NET SDK from `global.json` and Docker.

```sh
dotnet tool restore
dotnet run --project src/Deydotci.AppHost
```

[Aspire](https://aspire.dev) starts PostgreSQL, Keycloak and OpenBao, and then the platform. `src/Deydotci.AppHost/Program.cs` describes them. The terminal shows a link to the dashboard, which has every log and can restart one part alone. Pressing Ctrl+C stops everything. The data stays in the Docker volumes `deydotci-postgres` and `deydotci-openbao`. Delete both or neither, because the database holds details that only the keys in OpenBao can open.

Open http://localhost:5100. Provision an organisation with shared or dedicated storage, then add units, members and grants. A dedicated organisation gets its own PostgreSQL database, so the database user must be allowed to create databases. To run the platform from the image that the `Dockerfile` builds, set `Platform__Container=true` first.

Two Keycloak realms on http://localhost:5180 stand in for two customers' providers. Each password is the same as the username.

| Provider | Accounts |
|---|---|
| Harbour | `ada`, `ben` |
| Meridian | `ada`, `mia` |

The two `ada` accounts share an email address, and the platform still treats them as strangers until you link them. To try the whole flow, sign in as `ada` at Harbour, provision an organisation, invite a member and open the invitation link in a private window as `ben`.

Register a real provider with these settings, and give it the callback address `https://{host}/signin-oidc/{key}`:

```sh
Auth__Providers__acme__Name="Acme"
Auth__Providers__acme__Authority="https://login.acme.example"
Auth__Providers__acme__ClientId="deydotci"
Auth__Providers__acme__ClientSecret="..."
```

The pages are native HTML forms, so they work while Datastar's CDN is unreachable.

## Test it

```sh
dotnet inlay test
```

Inlay builds the colocated `*.test.cs` files into a generated xUnit project under `obj/inlay` and runs them.

| Checks | What they cover |
|---|---|
| `Organisations/OrganisationChart.test.cs`, `Access/Delegation.test.cs` | Pure decisions: chart rules, scopes, delegation, revocation and expiry |
| `Access/Specs/DelegatingAccess.test.cs` | The first two board examples as Bobcat specifications, through Wolverine and PostgreSQL |
| `Tenancy/Placement.test.cs`, `Onboarding/Provisioning.test.cs`, `Onboarding/ProvisioningProgress.test.cs` | Pure placement and provisioning decisions, and how the saga advances |
| `Onboarding/ProvisioningRecovery.test.cs` | A host that stops part of the way through provisioning, a step that runs out of retries, racing replies, and a control plane that goes away |
| `Program.test.cs` | The board examples through the pages, the API and PostgreSQL: delegation, shared and dedicated roots, rejected forms, retries and conflicting joins |
| `Organisations/SignInPolicy.test.cs`, `Identity/ProviderBinding.test.cs`, `Identity/Invitation.test.cs`, `Access/MembershipRevocation.test.cs` | Pure decisions: sign-in policies, provider links, invitations and revoked memberships |
| `Onboarding/JoiningProgress.test.cs`, `Onboarding/JoiningRecovery.test.cs` | How a join advances, a host that stops part of the way through, lost replies, lost authority and late messages |
| `Api/SignIn.test.cs` | The sign-in board through PostgreSQL and two Keycloak realms: linking, switching, invitations and revocation |
| `Workforce/Disclosure.test.cs` | Pure decisions: who may record or reveal a confidential detail, and what the audit holds |
| `Api/WorkerDisclosure.test.cs` | The disclosure board through PostgreSQL and Keycloak: step-up, refusals, the audit, and a search of every log line and table for the revealed value |
| `Protection/ValueProtector.test.cs` | Encryption against a real OpenBao: moved or changed values, a restart, an outage and the platform's limited rights |
| `Api/BrowserCookies.test.cs` | The session's way from the browser through a page to the API and back, and requests from another site |
| `Api/ApiDocument.test.cs`, `Api/Views.test.cs` | The committed OpenAPI document matches the API, and the contracts name the same choices as the domain |
| `Modules.test.cs` | Module boundaries, and that the pages never reference the host, nor the host's code Hyper |
| `Deydotci.AppHost/BrowserJourneys.test.cs` | Chromium through the whole Aspire setup: an invitation, a policy that needs another provider, and step-up before a detail is revealed |

The integration checks start disposable PostgreSQL, Keycloak and OpenBao containers through Testcontainers, so Docker must be running.

The browser tests start the AppHost with free ports and no stored data, so they can run beside your own copy. Playwright downloads Chromium on the first run, unless `BROWSER_PATH` names an installed one. A failed test saves its pages and every log to `TestResults/browser`. CI sets `Platform__Container=true`, so there the tests drive the built image.

```sh
dotnet inlay test --project Deydotci.AppHost    # the browser tests alone
dotnet inlay test --project Deydotci.Platform   # everything else
```

## API

The pages call the API over HTTP, even though one host serves both for now. The host finds its own address. Set `Api__Address` when that address doesn't work from inside the host. If you restrict `AllowedHosts`, keep `localhost` in the list, because the pages' requests arrive under that name.

A development host describes the API at `/api/openapi.json`. The endpoints and the types in `Api/Contracts` are the only source. When you change one, write the document and the client again, and commit both:

```sh
scripts/api-client.sh          # writes docs/api/openapi.json and src/Deydotci.Web/Client/PlatformApi.g.cs
scripts/api-client.sh --check  # fails when the client differs from the document
```

[Refitter](https://github.com/christianhelle/refitter) generates the client, and `platform.refitter` beside it holds the settings. A page that uses something that the API no longer offers then fails to compile. The host still compiles against the old client until then, so make the change in the API first.

## Event Model

```sh
scripts/event-model.sh          # writes docs/event-model/derived.mmd and derived.emspec.json from the host
scripts/event-model.sh --check  # fails when the committed files differ from the host
```

The host reads the control plane's database even for these commands, so the script starts an empty PostgreSQL container and removes it afterwards. Set `ConnectionStrings__Platform` to use another database.

The host also runs JasperFx commands. For example, `dotnet run --project src/Deydotci.Platform -- describe-event-model` prints every slice.
