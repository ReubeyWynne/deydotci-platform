#!/usr/bin/env bash
# Takes the board through its round trip: it imports the board into the host, exports the Event Model that
# Wolverine derives from the host, and compares the slices and examples of the export with the board.
# With --check, it writes nothing and fails when the committed files differ from the board or from the host, so
# that a change to a slice or an example can't merge without its updated model.
set -euo pipefail
cd "$(dirname "$0")/.."
out=docs/event-model
check=false
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
[[ "${1:-}" == "--check" ]] && check=true && out=$work/export && mkdir "$out"

dotnet tool restore > /dev/null
board=docs/event-model/delegate-access.emlang.yaml
module=src/Deydotci.Platform/Access
definition=Features/DelegateAccess/DelegateAccessModel.cs
target=$module
# The importer changes files, so a check works on a copy of the module.
if $check; then target=$work/Access; cp -r "$module" "$target"; fi
# The import merges into a definition that exists, and it doesn't report an example that changed or left the board. So
# each run writes the definition from scratch, and nobody edits it by hand. The importer guesses an aggregate from the
# names of events, so the board's commands name theirs here.
rm -f "$target/$definition"
dotnet critterstack import-event-model "$board" --model Deydotci.Platform --namespace Deydotci.Platform.Access \
  --aggregate GrantAccess=MemberAccess RevokeAccess=MemberAccess --out "$target" > "$work/import.txt" \
  || { cat "$work/import.txt" >&2; exit 1; }
if $check; then
  diff -ru "$module" "$target" || { echo "$board has changed. Run scripts/event-model.sh and commit the result." >&2; exit 1; }
fi
# The host resolves tenant placement through the control plane's database, so the commands need PostgreSQL.
# They start an empty one, and remove it at the end, unless ConnectionStrings__Platform points somewhere else.
if [[ -z "${ConnectionStrings__Platform:-}" ]]; then
  db=$(docker run -d --rm -e POSTGRES_PASSWORD=deydotci -e POSTGRES_DB=deydotci -p 127.0.0.1::5432 postgres:17-alpine)
  trap 'docker stop "$db" > /dev/null; rm -rf "$work"' EXIT
  # The image restarts PostgreSQL once during setup. Only the final server listens on TCP.
  ready() { docker exec "$db" pg_isready -q -h 127.0.0.1 -U postgres -d deydotci; }
  for _ in {1..60}; do ready && break; sleep 0.5; done
  ready || { echo "PostgreSQL didn't start." >&2; exit 1; }
  address=$(docker port "$db" 5432/tcp)
  export ConnectionStrings__Platform="Host=localhost;Port=${address##*:};Database=deydotci;Username=postgres;Password=deydotci"
fi
# The commands check no token, so this address only has to exist.
export Identity__Issuer=${Identity__Issuer:-http://localhost:5110}
dotnet build src/Deydotci.Platform/Deydotci.Platform.csproj -c Release -v quiet -nologo
app=src/Deydotci.Platform/bin/Release/net11.0/Deydotci.Platform.dll
dotnet "$app" event-model --format mermaid -o "$out/derived.mmd" > /dev/null
dotnet "$app" event-model --format emspec -o "$out/derived.emspec.json" > /dev/null

# The round trip closes here: the export must still name every slice and example of the board.
lost=false
expect() { grep -qF "$1" "$out/derived.emspec.json" || { echo "The exported Event Model has lost $1" >&2; lost=true; }; }
while read -r slice; do expect "\"id\": \"$slice\","; done \
  < <(sed -nE 's/^ *model\.(Command|View|Query|Automation)<([A-Za-z]+)>.*/\2/p' "$target/$definition")
while read -r example; do expect "\"title\": \"$example\","; done \
  < <(sed -nE 's/.*LinksToSpecification\("([^"]+)".*/\1/p' "$target/$definition")
if $lost; then exit 1; fi

if $check; then
  diff -u docs/event-model/derived.mmd "$out/derived.mmd"
  diff -u docs/event-model/derived.emspec.json "$out/derived.emspec.json"
  echo "The committed Event Model matches the board and the host."
fi
