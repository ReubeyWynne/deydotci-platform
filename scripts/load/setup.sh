#!/usr/bin/env bash
# Runs the setup of the load test: two copies of the pages and two of the API, with everything that they need.
#   setup.sh build         publishes the three hosts
#   setup.sh up            starts everything with empty databases
#   setup.sh start web-2   starts one host again
#   setup.sh kill web-2    ends one host at once, as a crash does
#   setup.sh stop web-2    asks one host to shut down, as a release does, and waits for it
#   setup.sh down          stops everything
# The hosts share the cores in CORES. The load test runs on another core.
set -euo pipefail
repo=$(cd "$(dirname "$0")/../.." && pwd)
work=${WORK:-${TMPDIR:-/tmp}/deydotci-load}
cores=${CORES:-0-2}
mkdir -p "$work"

certificate() {
  [[ -f $work/tls.crt ]] && return
  openssl req -x509 -newkey rsa:2048 -nodes -days 7 -subj /CN=localhost -addext subjectAltName=DNS:localhost \
    -keyout "$work/tls.key" -out "$work/tls.crt" 2> /dev/null
}

start() {
  local name=$1 folder
  local -a run settings=("SSL_CERT_FILE=$work/tls.crt" ASPNETCORE_ENVIRONMENT=Production Logging__LogLevel__Default=Warning)
  local tls=("Kestrel__Certificates__Default__Path=$work/tls.crt" "Kestrel__Certificates__Default__KeyPath=$work/tls.key")
  case $name in
    identity)
      folder=identity run=(dotnet Deydotci.Identity.dll)
      # The development sign-in replaces a provider, because this test doesn't measure sign-ins.
      settings+=("${tls[@]}" ASPNETCORE_URLS=https://localhost:5110 Issuer=https://localhost:5110 Auth__DevelopmentSignIn=true
        Web__Address=https://localhost:5100 Web__Secret=deydotci-load "SessionKeys__Files__0=$repo/dev/session-keys/identity.key"
        "Certificates__Signing__0=$repo/dev/certificates/signing.pfx" "Certificates__Encryption__0=$repo/dev/certificates/encryption.pfx" Certificates__Password=deydotci
        "ConnectionStrings__Identity=Host=localhost;Port=5459;Database=identity;Username=postgres;Password=deydotci") ;;
    platform | platform-2)
      folder=platform run=(dotnet Deydotci.Platform.dll)
      # Only a development host accepts a key service without TLS. Nothing else that matters here depends on it.
      settings+=(ASPNETCORE_ENVIRONMENT=Development Wolverine__Solo=false Identity__Issuer=https://localhost:5110 Keys__Address=http://localhost:8259
        "ConnectionStrings__Platform=Host=localhost;Port=5459;Database=deydotci;Username=postgres;Password=deydotci")
      [[ $name == platform ]] && settings+=(ASPNETCORE_URLS=http://localhost:5120) || settings+=(ASPNETCORE_URLS=http://localhost:5121) ;;
    web | web-2)
      folder=web run=(./Deydotci.Web)
      settings+=("${tls[@]}" Api__Address=http://localhost:5129 Identity__Issuer=https://localhost:5110 Identity__Secret=deydotci-load
        "SessionKeys__Files__0=$repo/dev/session-keys/web.key" "SessionKeys__Folder=$work/keys")
      [[ $name == web ]] && settings+=(ASPNETCORE_URLS=https://localhost:5100) || settings+=(ASPNETCORE_URLS=https://localhost:5101) ;;
    *) echo "There is no host called $name." >&2; exit 1 ;;
  esac
  (cd "$work/$folder" && exec setsid env "${settings[@]}" taskset -c "$cores" "${run[@]}" >> "$work/$name.log" 2>&1 < /dev/null) &
  echo $! > "$work/$name.pid"
  local port; port=$(printf '%s\n' "${settings[@]}" | sed -nE 's/^ASPNETCORE_URLS=(.*)/\1/p')
  for _ in {1..240}; do curl -sfk -m 1 --noproxy '*' -o /dev/null "$port/health" && return; sleep 0.25; done
  echo "$name didn't start. Read $work/$name.log." >&2; exit 1
}

halt() { [[ -f $work/$2.pid ]] && kill "-$1" "$(cat "$work/$2.pid")" 2> /dev/null && while kill -0 "$(cat "$work/$2.pid")" 2> /dev/null; do sleep 0.02; done; rm -f "$work/$2.pid"; }

down() {
  for name in web web-2 platform platform-2 identity; do halt KILL "$name"; done
  docker rm -f deydotci-load-db deydotci-load-bao deydotci-load-proxy > /dev/null 2>&1 || true
}

case ${1:-} in
  build) for host in Identity Platform Web; do dotnet publish "$repo/src/Deydotci.$host/Deydotci.$host.csproj" -c Release -o "$work/${host,,}" -v quiet -nologo; done ;;
  up)
    down; certificate; rm -rf "$work"/*.log "$work/keys"; mkdir -p "$work/keys"
    docker run -d --name deydotci-load-db --cpuset-cpus "$cores" -p 127.0.0.1:5459:5432 -e POSTGRES_PASSWORD=deydotci -e POSTGRES_DB=deydotci postgres:17-alpine -c max_connections=300 > /dev/null
    docker run -d --name deydotci-load-bao --cpuset-cpus "$cores" -p 127.0.0.1:8259:8200 -v "$repo/dev/openbao:/openbao/config:ro" openbao/openbao:2.7.4 server > /dev/null
    # The proxy in front of the API checks each copy every second, as the AppHost's does.
    docker run -d --name deydotci-load-proxy --cpuset-cpus "$cores" --network host -e ASPNETCORE_URLS=http://127.0.0.1:5129 -v "$repo/scripts/load/proxy.json:/etc/yarp.config:ro" mcr.microsoft.com/dotnet/nightly/yarp:2.3-preview > /dev/null
    for _ in {1..60}; do docker exec deydotci-load-db pg_isready -q -h 127.0.0.1 -U postgres -d deydotci && break; sleep 0.5; done
    docker exec deydotci-load-db createdb -U postgres identity
    for name in identity platform platform-2 web web-2; do start "$name"; done ;;
  start) start "$2" ;;
  kill) halt KILL "$2" ;;
  stop) halt TERM "$2" ;;
  down) down ;;
  *) sed -n '2,9s/^# \{0,1\}//p' "$0"; exit 1 ;;
esac
