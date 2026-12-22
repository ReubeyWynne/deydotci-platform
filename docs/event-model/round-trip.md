# Round trip of a board

`delegate-access.emlang.yaml` is the first board that a tool imports. The host exports the same slices and examples under the same names, and CI fails when the two differ.

## Change the board

1. Edit `delegate-access.emlang.yaml`. A slice takes the name of its command or view. An example takes the name of its test.
2. Run `scripts/event-model.sh`. It writes `DelegateAccessModel.cs`, `derived.mmd` and `derived.emspec.json`. Never edit these files by hand, because each run replaces them.
3. Review the diff. A `⚠` comment in `DelegateAccessModel.cs` marks a guess by the importer. A new file under `Access/Features` is a stub for a type that the module doesn't have yet.
4. Write the specification in `Access/Specs`, in the class whose `[BobcatFeature]` names the slice. The method name is the example's name with underscores for spaces.
5. Run the specification and see it fail. Then implement the slice until it passes.
6. Commit the board, the generated files, the specification and the implementation together.

A new command also needs an entry after `--aggregate` in the script. The importer guesses an aggregate from the names of events, and it would otherwise invent an `Access` aggregate for `AccessRevoked`.

## What each check catches

| Change | Check that fails |
|---|---|
| A slice or an example changes on the board only | `scripts/event-model.sh --check` finds a different `DelegateAccessModel.cs` |
| A handler goes away or emits something else | `scripts/event-model.sh --check` finds a different export |
| The export loses the name of a slice or an example | `scripts/event-model.sh` stops with the name |
| An example has no specification, or a specification has no example | `BoardExampleTests` |
| The behaviour of an example breaks | `GrantAccessSpecs` or `RevokeAccessSpecs` |

## The proof on one example

ADR 007 asked for one example to fail, pass and keep its name before any import is automated. On 22 December 2026, the example `GrantAccess/an administrator grants read access within their subtree` went through these steps in a copy of the repository:

1. The board was imported, and `GrantAccessHandler` was deleted.
2. `scaffold` reported `GrantAccess` as the one declared slice without code, and wrote a skeleton for the slice. The skeleton was corrected as described below, and its body still threw `NotImplementedException`.
3. The specification failed with "The act failed: NotImplementedException: TODO: GrantAccess".
4. The real handler came back, and the specification passed.
5. The export named the slice `GrantAccess` and the example exactly as the board does.

These commands repeat the check on the finished slice:

```sh
scripts/event-model.sh --check
dotnet inlay test --check GrantAccessSpecs.an_administrator_grants_read_access_within_their_subtree
```

## Why the generated code is only a draft

The script runs the import alone. `write-specs` and `scaffold` are not part of it, for these reasons:

- `write-specs` 7.2 writes a specification that **doesn't fit our commands**. It sets a GUID named `Id`, and `GrantAccess` has typed IDs with other names. It also starts the host without assigning a tenant to a database.
- `write-specs` needs `WolverineFx.Bobcat.EventModel` in the host. That package brings YamlDotNet 18.1.0, which has a known vulnerability (GHSA-r5w3-c3gf-w53h), so the build refuses it unless a newer YamlDotNet is pinned.
- `scaffold` writes an HTTP endpoint, because a person starts the slice from a page. Our endpoints only send a command, so the skeleton must become a handler. It also can't find the member's stream until `[WriteModel]` names `Member`.
- Importing the **export** instead of the board renames every example, from `an administrator grants` to `grant access an administrator grants`. The script therefore compares the names in the export directly.

`scaffold` needs no extra package. This command shows what it would write for slices without code:

```sh
dotnet run --project src/Deydotci.Platform -- scaffold --dry-run -n Deydotci.Platform.Access
```
