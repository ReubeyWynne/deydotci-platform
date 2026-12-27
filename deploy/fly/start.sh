#!/usr/bin/env bash
# Runs the whole platform on one machine and stops when one part stops, so that Fly starts the machine again.
# The storage in /data keeps the databases and the secrets, which are created at the first start. Settings:
#   TENANT_ID, CLIENT_ID, CLIENT_SECRET, EMAIL_DOMAINS   the Microsoft Entra application that signs people in
#   HOST_NAME                                            the public name, if it isn't the one that Fly gives the app
set -euo pipefail
export HOST_NAME=${HOST_NAME:-$FLY_APP_NAME.fly.dev}
: "${TENANT_ID:?}" "${CLIENT_ID:?}" "${CLIENT_SECRET:?}" "${EMAIL_DOMAINS:?}"
secrets=/data/secrets
umask 077
mkdir -p "$secrets"/{openbao,identity,web} /data/{openbao,web} /run/deydotci
cd "$secrets"

# Writes a secret unless it exists. A new one would lock the databases, or lose every confidential detail.
once() { [[ -s $1 ]] || { "${@:2}" > "$1.new" && mv "$1.new" "$1"; }; }
# OpenBao takes a newline at the end of the file for a part of the secret, so there is none.
random() { printf %s "$(openssl rand -hex 32)"; }
certificate() { # name, extra openssl arguments
  [[ -s $1.crt ]] || { openssl req -x509 -newkey rsa:3072 -nodes -days 3650 -subj "/CN=$1" -keyout "$1.key" -out "$1.new" "${@:2}" 2> /dev/null && mv "$1.new" "$1.crt"; }
}
for name in postgres platform identity; do once "$name.password" random; done
once web.secret random
once certificates.password random
once openbao/seal.key openssl rand 32
once openbao/secret-id random
once identity/session.key openssl rand -base64 32
once web/session.key openssl rand -base64 32
for use in signing encryption; do
  certificate "$use"
  once "identity/$use.pfx" openssl pkcs12 -export -in "$use.crt" -inkey "$use.key" -passout file:certificates.password
done
# Only this machine uses this certificate, for OpenBao and for the calls to the identity host, so each start can make a new one.
rm -f openbao/tls.{crt,key}
(cd openbao && certificate tls -addext "subjectAltName=IP:127.0.0.1,DNS:$HOST_NAME")
install -m 600 openbao/tls.{crt,key} /run/deydotci
grep -q " $HOST_NAME\$" /etc/hosts || echo "127.0.0.1 $HOST_NAME" >> /etc/hosts

chown -R app:app identity web /data/web
chown -R openbao:openbao openbao /data/openbao
chmod 711 /data "$secrets" /run/deydotci
chmod 755 openbao && chmod 644 openbao/tls.crt

# Runs a program as a user, with only these settings: a host never sees another one's secrets.
run() { # user, settings..., --, program...
  local user=$1 settings=()
  shift
  while [[ $1 != -- ]]; do settings+=("$1"); shift; done
  shift
  exec env -i PATH="$PATH" LANG=C.UTF-8 HOME=/tmp "${settings[@]}" setpriv --reuid "$user" --regid "$user" --clear-groups "$@"
}
answers() { # port, path
  local status
  { exec 3<> "/dev/tcp/127.0.0.1/$1" && printf 'GET %s HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n' "$2" >&3 && read -r _ status _ <&3; } 2> /dev/null && [[ $status == 200 ]]
}
until_ready() { # what, test...
  for _ in {1..180}; do
    "${@:2}" && return
    # A part that already failed never becomes ready.
    [[ $(jobs -pr | wc -l) == "${#parts[@]}" ]] || break
    sleep 0.5
  done
  echo "$1 didn't start." >&2
  exit 1
}

parts=()
stop() {
  trap '' TERM INT
  # The hosts first, and PostgreSQL last. Its signal INT ends the open connections and writes everything to the disk.
  for ((i = ${#parts[@]} - 1; i > 0; i--)); do kill -TERM "${parts[i]}" 2> /dev/null || true; done
  for ((i = ${#parts[@]} - 1; i > 0; i--)); do wait "${parts[i]}" 2> /dev/null || true; done
  [[ ${#parts[@]} == 0 ]] || { kill -INT "${parts[0]}" 2> /dev/null || true; wait "${parts[0]}" 2> /dev/null || true; }
}
trap stop EXIT
trap 'exit 0' TERM INT

env -i PATH="$PATH" LANG=en_US.utf8 PGDATA=/data/postgres POSTGRES_PASSWORD="$(< postgres.password)" PLATFORM_PASSWORD="$(< platform.password)" IDENTITY_PASSWORD="$(< identity.password)" \
  docker-entrypoint.sh postgres -c listen_addresses=127.0.0.1 -c shared_buffers=64MB -c max_connections=300 &
parts+=($!)
run openbao -- bao server -config=/etc/deydotci/openbao.hcl &
parts+=($!)
# PostgreSQL listens on this address only after it has created the databases.
until_ready PostgreSQL pg_isready -q -h 127.0.0.1 -U postgres -d identity

pages=https://$HOST_NAME identity=https://$HOST_NAME:8443
# The garbage collector for servers would reserve far more memory than this machine has.
common=(ASPNETCORE_ENVIRONMENT=Production DOTNET_gcServer=0 DOTNET_GCConserveMemory=7 DOTNET_CLI_TELEMETRY_OPTOUT=1)
domains=()
for domain in $EMAIL_DOMAINS; do domains+=("Auth__Providers__microsoft__Domains__${#domains[@]}=$domain"); done

(cd /srv/identity && run app "${common[@]}" "${domains[@]}" ASPNETCORE_URLS=http://127.0.0.1:5110 \
  PublicAddress="$identity" Issuer="$identity" Web__Address="$pages" Web__Secret="$(< $secrets/web.secret)" \
  ConnectionStrings__Identity="Host=127.0.0.1;Database=identity;Username=identity;Password=$(< $secrets/identity.password)" \
  SessionKeys__Files__0=$secrets/identity/session.key \
  Certificates__Signing__0=$secrets/identity/signing.pfx Certificates__Encryption__0=$secrets/identity/encryption.pfx \
  Certificates__Password="$(< $secrets/certificates.password)" \
  Auth__Providers__microsoft__Name=Microsoft Auth__Providers__microsoft__Authority="https://login.microsoftonline.com/$TENANT_ID/v2.0" \
  Auth__Providers__microsoft__ClientId="$CLIENT_ID" Auth__Providers__microsoft__ClientSecret="$CLIENT_SECRET" \
  -- /usr/share/dotnet/dotnet Deydotci.Identity.dll) &
parts+=($!)
platform=("${common[@]}" ASPNETCORE_URLS=http://127.0.0.1:5120 Wolverine__Solo=true
  Identity__Issuer="$identity" Providers__microsoft=Microsoft
  ConnectionStrings__Platform="Host=127.0.0.1;Database=deydotci;Username=platform;Password=$(< $secrets/platform.password)"
  Keys__Address=https://127.0.0.1:8200 Keys__RoleId=deydotci Keys__SecretId="$(< $secrets/openbao/secret-id)"
  SSL_CERT_FILE=$secrets/openbao/tls.crt)
# platform.sh runs the API's commands with these settings.
printf '%s\0' "${platform[@]}" > /run/deydotci/platform.settings
(cd /srv/platform && run app "${platform[@]}" -- /usr/share/dotnet/dotnet Deydotci.Platform.dll) &
parts+=($!)
(cd /srv/web && run app "${common[@]}" ASPNETCORE_URLS=http://127.0.0.1:5100 PublicAddress="$pages" Api__Address=http://127.0.0.1:5120 \
  Identity__Issuer="$identity" Identity__Secret="$(< $secrets/web.secret)" \
  SessionKeys__Files__0=$secrets/web/session.key SessionKeys__Folder=/data/web SSL_CERT_FILE=$secrets/openbao/tls.crt \
  -- ./Deydotci.Web) &
parts+=($!)
until_ready "The identity host" answers 5110 /health
until_ready "The API" answers 5120 /health
until_ready "The host of the pages" answers 5100 /health

# Last, because Fly holds a visitor's first request until something listens.
caddy run --config /etc/deydotci/Caddyfile &
parts+=($!)
echo "The platform is ready at $pages"
wait -n "${parts[@]}" || true
echo "A part of the platform stopped, so the machine stops too." >&2
exit 1
