#!/usr/bin/env bash
# Creates or changes the platform on Azure. Run it in Azure Cloud Shell (https://shell.azure.com, Bash).
# docs/operations/azure.md has the steps and the costs. Settings, all optional:
#   LOCATION        the region of a new machine (swedencentral)
#   SIZE            the size of the machine (the one it has, or Standard_B2als_v2 for a new one; sizes.sh lists others)
#   RUN_MINUTES     how long the machine runs after each start, or "never" to keep it running (60)
#   EMAIL_DOMAINS   the email domains that lead to Microsoft's sign-in (those of the directory and of your own account)
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
group=deydotci
minutes=${RUN_MINUTES:-60}
[[ $minutes == never || $minutes =~ ^[1-9][0-9]*$ ]] || { echo 'RUN_MINUTES must be a number of minutes, or "never".' >&2; exit 1; }
[[ $minutes == never ]] && stops=false || stops=true

for host in identity platform web; do
  image=reubeywynne/deydotci-$host
  token=$(curl -fsS "https://ghcr.io/token?scope=repository:$image:pull" 2> /dev/null | sed -E 's/.*"token": *"([^"]*)".*/\1/') || token=
  if ! curl -fsS -o /dev/null -H "Authorization: Bearer $token" -H 'Accept: application/vnd.oci.image.index.v1+json, application/vnd.oci.image.manifest.v1+json, application/vnd.docker.distribution.manifest.v2+json' \
    "https://ghcr.io/v2/$image/manifests/main" 2> /dev/null; then
    echo "The machine can't download the image deydotci-$host. The publish job on main must have finished, and the image must be public:" >&2
    echo "https://github.com/users/ReubeyWynne/packages/container/package/deydotci-$host" >&2
    exit 1
  fi
done

key=$(az vm show -g "$group" -n deydotci --query 'osProfile.linuxConfiguration.ssh.publicKeys[0].keyData' -o tsv 2> /dev/null || true)
size=${SIZE:-$(az vm show -g "$group" -n deydotci --query hardwareProfile.vmSize -o tsv 2> /dev/null || true)}
if [[ -z $key ]]; then
  az account show --query '{Subscription:name, Account:user.name}' -o table
  read -rp "This creates a machine that costs money in this subscription. Type yes to go on: " answer
  [[ $answer == yes ]] || exit 1
  az group create -n "$group" -l "${LOCATION:-swedencentral}" -o none
  # Nobody can use this key: no port for SSH is open, and the private half is deleted here.
  folder=$(mktemp -d)
  ssh-keygen -q -t rsa -b 4096 -N '' -C deydotci -f "$folder/key"
  key=$(< "$folder/key.pub")
  rm -r "$folder"
fi

echo "Creating the machine. This takes a few minutes."
host=$(az deployment group create -g "$group" -n deydotci -f "$here/main.bicep" --query properties.outputs.hostName.value -o tsv \
  -p sshPublicKey="$key" size="${size:-Standard_B2als_v2}" stops="$stops")
az vm start -g "$group" -n deydotci -o none

echo "Registering the sign-in at Microsoft Entra."
name="deydotci sign-in"
# Entra states when a person signed in only if the application asks. Revealing a confidential detail needs that time.
application=(--web-redirect-uris "https://$host:8443/signin-oidc/microsoft" --sign-in-audience AzureADMyOrg
  --optional-claims '{"idToken":[{"name":"auth_time","essential":false}]}')
client=$(az ad app list --filter "displayName eq '$name'" --query '[0].appId' -o tsv)
if [[ -z $client ]]; then
  client=$(az ad app create --display-name "$name" "${application[@]}" --query appId -o tsv)
else
  az ad app update --id "$client" "${application[@]}"
fi
az ad sp show --id "$client" -o none 2> /dev/null || az ad sp create --id "$client" -o none
if [[ -z ${EMAIL_DOMAINS:-} ]]; then
  account=$(az account show --query user.name -o tsv)
  EMAIL_DOMAINS="${account##*@} $(az rest --url https://graph.microsoft.com/v1.0/organization --query 'value[0].verifiedDomains[].name' -o tsv)"
fi
EMAIL_DOMAINS=$(tr -s '[:space:]' '\n' <<< "$EMAIL_DOMAINS" | sort -u | xargs)

echo "Installing the platform. This takes a few minutes."
# Each run replaces the secret, so running this again also renews one that is about to expire.
secret=$(az ad app credential reset --id "$client" --display-name setup --years 1 --query password -o tsv --only-show-errors)
script="#!/bin/bash
set -euo pipefail
folder=\$(mktemp -d)
trap 'rm -r \"\$folder\"' EXIT
base64 -d <<< '$(tar -cz -C "$here/server" . | base64 -w0)' | tar -xz -C \"\$folder\"
bash \"\$folder/install.sh\""
az vm run-command create -g "$group" --vm-name deydotci -n install -l "$(az vm show -g "$group" -n deydotci --query location -o tsv)" \
  --script "$script" --timeout-in-seconds 1800 -o none \
  --protected-parameters HOST_NAME="$host" RUN_MINUTES="$minutes" TENANT_ID="$(az account show --query tenantId -o tsv)" CLIENT_ID="$client" CLIENT_SECRET="$secret" EMAIL_DOMAINS="$EMAIL_DOMAINS"
result=$(az vm run-command show -g "$group" --vm-name deydotci -n install --instance-view --query instanceView -o json)
if [[ $(jq -r .exitCode <<< "$result") != 0 ]]; then
  jq -r '.executionMessage, .output, .error' <<< "$result" >&2
  exit 1
fi

echo "Waiting for the platform to answer."
for _ in {1..60}; do
  if curl -fs -m 5 -o /dev/null "https://$host/health" && curl -fs -m 5 -o /dev/null "https://$host:8443/health"; then
    printf '\nThe platform is ready: https://%s\nSign in with an address at one of: %s\n' "$host" "$EMAIL_DOMAINS"
    [[ $minutes == never ]] || echo "The machine stops in $minutes minutes."
    exit
  fi
  sleep 5
done
echo "https://$host doesn't answer yet. docs/operations/azure.md says how to read the logs." >&2
exit 1
