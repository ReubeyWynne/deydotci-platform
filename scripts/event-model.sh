#!/usr/bin/env bash
# Writes the Event Model that Wolverine derives from the host into docs/event-model.
# With --check, it fails when the committed files differ from the host, so that a change to a slice
# can't merge without its updated model.
set -euo pipefail
cd "$(dirname "$0")/.."
out=docs/event-model
check=false
[[ "${1:-}" == "--check" ]] && check=true && out=$(mktemp -d)
# The host resolves tenant placement through the control plane's database, so the commands need PostgreSQL.
# They start an empty one, and remove it at the end, unless ConnectionStrings__Platform points somewhere else.
if [[ -z "${ConnectionStrings__Platform:-}" ]]; then
  db=$(docker run -d --rm -e POSTGRES_PASSWORD=deydotci -e POSTGRES_DB=deydotci -p 127.0.0.1::5432 postgres:17-alpine)
  trap 'docker stop "$db" > /dev/null' EXIT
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
if $check; then
  diff -u docs/event-model/derived.mmd "$out/derived.mmd"
  diff -u docs/event-model/derived.emspec.json "$out/derived.emspec.json"
  echo "The committed Event Model matches the host."
fi
