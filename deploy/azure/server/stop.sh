#!/usr/bin/env bash
# Asks Azure to release this machine. A machine that shuts down from the inside keeps its place, and Azure keeps charging for it.
# main.bicep gives the machine the right to do this to itself.
set -euo pipefail
local=http://169.254.169.254/metadata
ask() { curl -fsS --noproxy '*' --retry 3 -m 20 -H Metadata:true "$local/$1"; }
machine=$(ask 'instance/compute/resourceId?api-version=2021-02-01&format=text')
token=$(ask 'identity/oauth2/token?api-version=2018-02-01&resource=https://management.azure.com/' | sed -E 's/.*"access_token": *"([^"]*)".*/\1/')
# curl reads the token from its input, so that no list of processes shows it.
curl -fsS --retry 3 -m 60 -X POST -H 'Content-Length: 0' -K - "https://management.azure.com$machine/deallocate?api-version=2024-07-01" <<< "header = \"Authorization: Bearer $token\""
echo "Azure is stopping this machine."
