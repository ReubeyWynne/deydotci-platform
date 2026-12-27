#!/usr/bin/env bash
# Builds the image for Fly.io from the local images of the three hosts, and checks that everything in it starts with an empty disk.
#   scripts/check-fly.sh
set -euo pipefail
cd "$(dirname "$0")/.."
trap 'docker rm -fv deydotci-check-fly > /dev/null 2>&1 || true' EXIT
docker build -q -t deydotci-fly:check deploy/fly > /dev/null
docker run -d --name deydotci-check-fly --memory 2g -v /data -p 127.0.0.1::8080 -p 127.0.0.1::8081 \
  -e HOST_NAME=check.example -e TENANT_ID=check -e CLIENT_ID=check -e CLIENT_SECRET=check -e EMAIL_DOMAINS=check.example deydotci-fly:check > /dev/null
answers() { curl -fs --noproxy '*' -m 2 -o /dev/null "http://$(docker port deydotci-check-fly "$1")/health"; }
for _ in {1..90}; do
  [[ $(docker inspect -f '{{.State.Running}}' deydotci-check-fly) == true ]] || break
  answers 8080 && answers 8081 && { echo "The platform started."; exit; }
  sleep 1
done
docker logs --tail 80 deydotci-check-fly >&2
echo "The platform didn't start." >&2
exit 1
