# deydotci platform

A workforce platform built on Hyper, Wolverine and Marten, with tests beside the code through Inlay. Milestone 0 proves the first product slice: a founding administrator delegates access to one branch of an organisation, and every read applies that scope.

- [The board for the first slice](docs/event-model/delegate-access.md)
- [Decisions for milestone 0](docs/decisions.md)
- [Architecture decision records](docs/adr/README.md)

## Run it

You need the .NET SDK from `global.json` and Docker.

```sh
docker compose up -d db
dotnet tool restore
dotnet run --project src/Deydotci.Platform --launch-profile Development
```

Open http://localhost:5100. Provision an organisation, then add units, members and grants. Development sign-in lets you switch between members. To run the app in a container instead, use `docker compose --profile app up --build`.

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
| `Program.test.cs` | All four board examples through the pages, plus provisioning retries and internal commands |
| `Modules.test.cs` | Module boundaries |

The PostgreSQL checks start a disposable database through Testcontainers, so Docker must be running.

## Event Model

```sh
scripts/event-model.sh          # writes docs/event-model/derived.mmd and derived.emspec.json from the host
scripts/event-model.sh --check  # fails when the committed files differ from the host
```

The host also runs JasperFx commands. For example, `dotnet run --project src/Deydotci.Platform -- describe-event-model` prints every slice.
