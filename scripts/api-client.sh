#!/usr/bin/env bash
# Writes the API's OpenAPI document from the host, and then the pages' client from that document.
# With --check, it fails when the committed client differs from the committed document. The tests compare the document
# with the host, so together they stop a change to the API from merging without its client.
set -euo pipefail
cd "$(dirname "$0")/.."
client=src/Deydotci.Web/Client/PlatformApi.g.cs
generate() { dotnet refitter --settings-file src/Deydotci.Web/Client/platform.refitter --no-logging > /dev/null; }
if [[ "${1:-}" == "--check" ]]; then
  committed=$(mktemp)
  cp "$client" "$committed"
  generate
  diff -u "$committed" "$client"
  echo "The committed client matches the OpenAPI document."
else
  UPDATE_API_DOCUMENT=1 dotnet inlay test --project Deydotci.Platform --check ApiDocumentTests.TheCommittedDocumentDescribesTheApi
  generate
fi
