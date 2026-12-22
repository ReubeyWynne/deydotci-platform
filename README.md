# deydotci platform

A workforce platform built on Hyper, Wolverine and Marten, with tests beside the code through Inlay. Milestone 0 proves the first product slice: a founding administrator delegates access to one branch of an organisation, and every read applies that scope. The second slice lets each root organisation choose shared or dedicated storage.

- [The board for the first slice](docs/event-model/delegate-access.md)
- [The board for shared and dedicated roots](docs/event-model/provision-roots.md)
- [Decisions for milestone 0](docs/decisions.md)
- [Architecture decision records](docs/adr/README.md)

## Run it

You need the .NET SDK from `global.json` and Docker.

```sh
docker compose up -d db
dotnet tool restore
dotnet run --project src/Deydotci.Platform --launch-profile Development
```

Open http://localhost:5100. Provision an organisation with shared or dedicated storage, then add units, members and grants. A dedicated organisation gets its own PostgreSQL database, so the database user must be allowed to create databases. Development sign-in lets you switch between members. To run the app in a container instead, use `docker compose --profile app up --build`.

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
| `Modules.test.cs` | Module boundaries |

The PostgreSQL checks start a disposable database through Testcontainers, so Docker must be running.

## Event Model

```sh
scripts/event-model.sh          # writes docs/event-model/derived.mmd and derived.emspec.json from the host
scripts/event-model.sh --check  # fails when the committed files differ from the host
```

The host reads the control plane's database even for these commands, so the script starts the `db` service from `compose.yaml` unless `ConnectionStrings__Platform` is set.

The host also runs JasperFx commands. For example, `dotnet run --project src/Deydotci.Platform -- describe-event-model` prints every slice.
