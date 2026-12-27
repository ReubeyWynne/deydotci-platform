#!/usr/bin/env bash
# Installs or changes the platform on this machine. setup.sh runs it as root, with these settings:
#   HOST_NAME       the machine's public name
#   RUN_MINUTES     how long the machine runs after each start, or "never"
#   TENANT_ID, CLIENT_ID, CLIENT_SECRET, EMAIL_DOMAINS   the Microsoft Entra application that signs people in
# It creates each secret once and keeps it, so it is safe to run again.
set -euo pipefail
umask 077
source=$(cd "$(dirname "$0")" && pwd)
settings=/etc/deydotci app=/opt/deydotci

# The machine must not stop during an installation. Afterwards its time starts again, even if the installation failed.
systemctl stop deydotci-stop.timer 2> /dev/null || true
trap 'systemctl start deydotci-stop.timer 2> /dev/null || true' EXIT

if ! command -v docker > /dev/null; then
  export DEBIAN_FRONTEND=noninteractive
  apt-get -o DPkg::Lock::Timeout=300 update -q
  apt-get -o DPkg::Lock::Timeout=300 install -qy docker.io docker-compose-v2
fi
if [[ ! -f /swapfile ]]; then
  fallocate -l 2G /swapfile.new && mkswap /swapfile.new > /dev/null && mv /swapfile.new /swapfile
  echo '/swapfile none swap sw 0 0' >> /etc/fstab
  swapon /swapfile
fi

mkdir -p "$settings"/{openbao,identity,web} "$app"
cd "$settings"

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
(cd openbao && certificate tls -addext subjectAltName=IP:127.0.0.1)
for use in signing encryption; do
  certificate "$use"
  once "identity/$use.pfx" openssl pkcs12 -export -in "$use.crt" -inkey "$use.key" -passout file:certificates.password
done

pages=https://$HOST_NAME identity=https://$HOST_NAME:8443
# The garbage collector for servers would reserve far more memory than this machine has.
common="ASPNETCORE_ENVIRONMENT=Production
DOTNET_gcServer=0
DOTNET_GCConserveMemory=7"

cat > postgres.env <<END
POSTGRES_PASSWORD=$(< postgres.password)
PLATFORM_PASSWORD=$(< platform.password)
IDENTITY_PASSWORD=$(< identity.password)
END
cat > identity.env <<END
$common
ASPNETCORE_URLS=http://127.0.0.1:5110
PublicAddress=$identity
Issuer=$identity
Web__Address=$pages
Web__Secret=$(< web.secret)
ConnectionStrings__Identity=Host=127.0.0.1;Database=identity;Username=identity;Password=$(< identity.password)
SessionKeys__Files__0=/run/secrets/deydotci/session.key
Certificates__Signing__0=/run/secrets/deydotci/signing.pfx
Certificates__Encryption__0=/run/secrets/deydotci/encryption.pfx
Certificates__Password=$(< certificates.password)
Auth__Providers__microsoft__Name=Microsoft
Auth__Providers__microsoft__Authority=https://login.microsoftonline.com/$TENANT_ID/v2.0
Auth__Providers__microsoft__ClientId=$CLIENT_ID
Auth__Providers__microsoft__ClientSecret=$CLIENT_SECRET
$(i=0; for domain in $EMAIL_DOMAINS; do echo "Auth__Providers__microsoft__Domains__$((i++))=$domain"; done)
END
cat > platform.env <<END
$common
ASPNETCORE_URLS=http://127.0.0.1:5120
Identity__Issuer=$identity
Providers__microsoft=Microsoft
ConnectionStrings__Platform=Host=127.0.0.1;Database=deydotci;Username=platform;Password=$(< platform.password)
Keys__Address=https://127.0.0.1:8200
Keys__RoleId=deydotci
Keys__SecretId=$(< openbao/secret-id)
SSL_CERT_FILE=/run/secrets/openbao.crt
Wolverine__Solo=true
END
cat > web.env <<END
$common
ASPNETCORE_URLS=http://127.0.0.1:5100
PublicAddress=$pages
Api__Address=http://127.0.0.1:5120
Identity__Issuer=$identity
Identity__Secret=$(< web.secret)
SessionKeys__Files__0=/run/secrets/deydotci/session.key
END
# The users inside the images: app is 1654, and openbao is 100 in group 1000.
chmod 711 "$settings"
chown -R 1654:1654 identity web
chown -R 100:1000 openbao
chmod 755 openbao && chmod 644 openbao/tls.crt

install -m 644 "$source"/{compose.yaml,Caddyfile,openbao.hcl} "$app"
install -m 755 "$source/databases.sh" "$app"
echo "HOST_NAME=$HOST_NAME" > "$app/.env"

# The machine looks for new images itself, so nothing outside Azure needs a key to it.
cat > /etc/systemd/system/deydotci-update.service <<END
[Unit]
Description=Run the newest images of the platform
After=docker.service network-online.target
Wants=network-online.target

[Service]
Type=oneshot
WorkingDirectory=$app
ExecStart=/usr/bin/docker compose pull -q
ExecStart=/usr/bin/docker compose up -d --remove-orphans
ExecStart=/usr/bin/docker image prune -f
END
cat > /etc/systemd/system/deydotci-update.timer <<'END'
[Unit]
Description=Look for new images of the platform

[Timer]
OnBootSec=30s
OnUnitActiveSec=10min

[Install]
WantedBy=timers.target
END

install -m 755 "$source/stop.sh" "$app"
cat > /etc/systemd/system/deydotci-stop.service <<END
[Unit]
Description=Release this machine, so that Azure stops charging for it
After=network-online.target
Wants=network-online.target

[Service]
Type=oneshot
ExecStart=$app/stop.sh
END
if [[ $RUN_MINUTES == never ]]; then
  systemctl disable -q deydotci-stop.timer 2> /dev/null || true
  rm -f /etc/systemd/system/deydotci-stop.timer
else
  # The time counts from the start of the timer, which is the start of the machine or the end of an installation. Azure needs
  # a moment to stop the machine. If it still runs after five minutes, the request failed, and the timer sends another one.
  cat > /etc/systemd/system/deydotci-stop.timer <<END
[Unit]
Description=Release this machine some time after it starts

[Timer]
OnActiveSec=${RUN_MINUTES}min
OnUnitInactiveSec=5min

[Install]
WantedBy=timers.target
END
fi
systemctl daemon-reload
[[ $RUN_MINUTES == never ]] || systemctl enable -q deydotci-stop.timer
systemctl enable -q --now deydotci-update.timer
systemctl start deydotci-update.service
# A changed setting in a mounted file doesn't make Compose replace the container.
docker compose --project-directory "$app" restart caddy > /dev/null
