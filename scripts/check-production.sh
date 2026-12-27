#!/usr/bin/env bash
# Starts an image of the API as a production host, with an empty database, and waits until it answers.
#   scripts/check-production.sh <image>
set -euo pipefail
image=$1
trap 'docker rm -f deydotci-check-api deydotci-check-db > /dev/null 2>&1; docker network rm deydotci-check > /dev/null 2>&1 || true' EXIT
docker network create deydotci-check > /dev/null
docker run -d --name deydotci-check-db --network deydotci-check -e POSTGRES_PASSWORD=check -e POSTGRES_DB=deydotci postgres:17-alpine > /dev/null
until docker exec deydotci-check-db pg_isready -q -h 127.0.0.1 -U postgres -d deydotci; do sleep 0.5; done
# Nothing calls the identity host or OpenBao before the first request, so their addresses only need the right form.
docker run -d --name deydotci-check-api --network deydotci-check -p 127.0.0.1::8080 \
  -e 'ConnectionStrings__Platform=Host=deydotci-check-db;Database=deydotci;Username=postgres;Password=check' \
  -e Identity__Issuer=https://identity.example -e Keys__Address=https://keys.example -e Keys__RoleId=check -e Keys__SecretId=check \
  -e Wolverine__Solo=true "$image" > /dev/null
for _ in {1..60}; do
  address=$(docker port deydotci-check-api 8080 2> /dev/null) || break
  curl -fs --noproxy '*' -m 2 -o /dev/null "http://$address/health" && { echo "The API started."; exit; }
  sleep 1
done
docker logs --tail 60 deydotci-check-api >&2
echo "The API didn't start." >&2
exit 1
