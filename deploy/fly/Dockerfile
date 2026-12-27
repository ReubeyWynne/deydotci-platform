# Everything on one Fly machine: the three published hosts, PostgreSQL, OpenBao and Caddy. start.sh runs them.
ARG VERSION=main
FROM ghcr.io/reubeywynne/deydotci-identity:${VERSION} AS identity
FROM ghcr.io/reubeywynne/deydotci-platform:${VERSION} AS platform
FROM ghcr.io/reubeywynne/deydotci-web:${VERSION} AS web
FROM openbao/openbao:2.7.4 AS openbao
FROM caddy:2 AS caddy

# This base also has the ICU and OpenSSL libraries that .NET needs.
FROM postgres:17-trixie
COPY --from=identity /usr/share/dotnet /usr/share/dotnet
# The base trusts no certificate authority, so the identity host couldn't call Microsoft.
COPY --from=identity /etc/ssl/certs/ca-certificates.crt /etc/ssl/certs/
COPY --from=identity /app /srv/identity
COPY --from=platform /app /srv/platform
COPY --from=web /app /srv/web
COPY --from=openbao /usr/bin/bao /usr/local/bin/bao
COPY --from=caddy /usr/bin/caddy /usr/local/bin/caddy
COPY databases.sh /docker-entrypoint-initdb.d/
COPY Caddyfile openbao.hcl /etc/deydotci/
COPY start.sh /usr/local/bin/
COPY platform.sh /usr/local/bin/platform
# The storage is mounted at /data. OpenBao's settings expect its files in these places.
RUN mkdir -p /openbao /run/secrets && ln -s /data/openbao /openbao/file && ln -s /data/secrets/openbao /run/secrets/openbao \
  && groupadd -g 1654 app && useradd -M -u 1654 -g app app && groupadd -g 1000 openbao && useradd -M -u 100 -g openbao openbao
ENTRYPOINT ["start.sh"]
