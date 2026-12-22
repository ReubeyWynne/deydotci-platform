#!/usr/bin/env bash
# Writes docs/api/openapi.json from the running API. Every build of the pages generates their client from that file.
# It needs only the API to compile, so it also works while the pages still use something that the API no longer offers.
set -euo pipefail
cd "$(dirname "$0")/.."
db=$(docker run -d --rm -e POSTGRES_PASSWORD=deydotci -e POSTGRES_DB=deydotci -p 127.0.0.1::5432 postgres:17-alpine)
host=
trap 'if [[ -n "$host" ]]; then kill "$host" 2> /dev/null || true; fi; docker stop "$db" > /dev/null' EXIT
# The image restarts PostgreSQL once during setup. Only the final server listens on TCP.
ready() { docker exec "$db" pg_isready -q -h 127.0.0.1 -U postgres -d deydotci; }
for _ in {1..60}; do ready && break; sleep 0.5; done
address=$(docker port "$db" 5432/tcp)
dotnet build src/Deydotci.Platform/Deydotci.Platform.csproj -c Release -v quiet -nologo
log=$(mktemp)
(
  cd src/Deydotci.Platform
  export ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://127.0.0.1:0 Logging__LogLevel__Microsoft_Hosting_Lifetime=Information
  export ConnectionStrings__Platform="Host=localhost;Port=${address##*:};Database=deydotci;Username=postgres;Password=deydotci"
  exec dotnet bin/Release/net11.0/Deydotci.Platform.dll
) > "$log" 2>&1 &
host=$!
url=
for _ in {1..120}; do
  url=$(sed -n 's/.*Now listening on: \(http[^ ]*\).*/\1/p' "$log" | head -1)
  [[ -n "$url" ]] && break
  kill -0 "$host" 2> /dev/null || break
  sleep 0.5
done
[[ -n "$url" ]] || { cat "$log" >&2; echo "The API didn't start." >&2; exit 1; }
curl --fail --silent --show-error --noproxy '*' "$url/api/openapi.json" > docs/api/openapi.json.new
echo >> docs/api/openapi.json.new
mv docs/api/openapi.json.new docs/api/openapi.json
echo "Wrote docs/api/openapi.json."
