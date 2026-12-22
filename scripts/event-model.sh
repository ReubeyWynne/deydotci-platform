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
# They start the local database from compose.yaml unless ConnectionStrings__Platform points somewhere else.
if [[ -z "${ConnectionStrings__Platform:-}" ]]; then
  docker compose up -d --wait db > /dev/null
fi
dotnet build src/Deydotci.Platform/Deydotci.Platform.csproj -c Release -v quiet -nologo
app=src/Deydotci.Platform/bin/Release/net11.0/Deydotci.Platform.dll
dotnet "$app" event-model --format mermaid -o "$out/derived.mmd" > /dev/null
dotnet "$app" event-model --format emspec -o "$out/derived.emspec.json" > /dev/null
if $check; then
  diff -u docs/event-model/derived.mmd "$out/derived.mmd"
  diff -u docs/event-model/derived.emspec.json "$out/derived.emspec.json"
  echo "The committed Event Model matches the host."
fi
