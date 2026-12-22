# deydotci platform

A workforce platform built on Hyper, Wolverine and Marten, with tests beside the code through Inlay. Milestone 0 proves the first product slice: a founding administrator delegates access to one branch of an organisation, and every read applies that scope. The second slice lets each root organisation choose shared or dedicated storage. The third signs people in through their own OpenID Connect providers. The fourth masks workers' confidential details, asks for a recent sign-in before it reveals one, and audits every attempt. Those details are encrypted with keys that OpenBao holds.

- [The board for the first slice](docs/event-model/delegate-access.md)
- [The board for shared and dedicated roots](docs/event-model/provision-roots.md)
- [The board for sign-in, linking and switching](docs/event-model/sign-in.md)
- [The board for confidential details](docs/event-model/disclose-details.md)
- [Restart and recover OpenBao](docs/operations/openbao.md)
- [Decisions for milestone 0](docs/decisions.md)
- [Architecture decision records](docs/adr/README.md)

## Run it

You need the .NET SDK from `global.json` and Docker.

```sh
docker compose up -d db keycloak openbao
dotnet tool restore
dotnet run --project src/Deydotci.Platform --launch-profile Development
```

Open http://localhost:5100. Provision an organisation with shared or dedicated storage, then add units, members and grants. A dedicated organisation gets its own PostgreSQL database, so the database user must be allowed to create databases. To run the app in a container instead, use `docker compose --profile app up --build`.

Two Keycloak realms on http://localhost:5180 stand in for two customers' providers. Keycloak takes about 15 seconds to start. Each password is the same as the username.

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
| `Program.test.cs` | The board examples through the pages and PostgreSQL: delegation, shared and dedicated roots, rejected forms, retries and conflicting joins |
| `Organisations/SignInPolicy.test.cs`, `Identity/ProviderBinding.test.cs`, `Identity/Invitation.test.cs`, `Access/MembershipRevocation.test.cs` | Pure decisions: sign-in policies, provider links, invitations and revoked memberships |
| `Onboarding/JoiningProgress.test.cs`, `Onboarding/JoiningRecovery.test.cs` | How a join advances, a host that stops part of the way through, lost replies, lost authority and late messages |
| `Web/SignIn.test.cs` | The sign-in board through PostgreSQL and two Keycloak realms: linking, switching, invitations and revocation |
| `Workforce/Disclosure.test.cs` | Pure decisions: who may record or reveal a confidential detail, and what the audit holds |
| `Web/WorkerDisclosure.test.cs` | The disclosure board through PostgreSQL and Keycloak: step-up, refusals, the audit, and a search of every log line and table for the revealed value |
| `Protection/ValueProtector.test.cs` | Encryption against a real OpenBao: moved or changed values, a restart, an outage and the platform's limited rights |
| `Modules.test.cs` | Module boundaries |

The integration checks start disposable PostgreSQL, Keycloak and OpenBao containers through Testcontainers, so Docker must be running.

## Event Model

```sh
scripts/event-model.sh          # writes docs/event-model/derived.mmd and derived.emspec.json from the host
scripts/event-model.sh --check  # fails when the committed files differ from the host
```

The host reads the control plane's database even for these commands, so the script starts the `db` service from `compose.yaml` unless `ConnectionStrings__Platform` is set.

The host also runs JasperFx commands. For example, `dotnet run --project src/Deydotci.Platform -- describe-event-model` prints every slice.
