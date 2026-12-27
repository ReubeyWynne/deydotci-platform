#!/usr/bin/env bash
# Creates or changes the platform on Fly.io. Run it in Azure Cloud Shell (https://shell.azure.com, Bash), because Microsoft Entra
# signs people in and that shell can already register the sign-in. docs/operations/fly.md has the steps and the costs.
#   EMAIL_DOMAINS   the email domains that lead to Microsoft's sign-in (those of the directory and of your own account)
set -euo pipefail
cd "$(dirname "$0")"
app=$(sed -n 's/^app = "\(.*\)"$/\1/p' fly.toml)
region=$(sed -n 's/^primary_region = "\(.*\)"$/\1/p' fly.toml)
pages=https://$app.fly.dev identity=https://$app.fly.dev:8443

export PATH=$HOME/.fly/bin:$PATH
if ! command -v flyctl > /dev/null; then
  echo "Installing Fly's command."
  curl -fsSL https://fly.io/install.sh | sh > /dev/null
fi
if ! flyctl auth whoami > /dev/null 2>&1; then
  echo "Open the address below in your browser and sign in to Fly.io. This continues by itself."
  flyctl auth login
fi

new=false
if ! flyctl apps list --json | jq -e --arg app "$app" 'any(.[]; .Name == $app)' > /dev/null; then
  echo "This creates the app $app at Fly.io, for the account $(flyctl auth whoami)."
  read -rp "It can cost up to a few dollars a month. Type yes to go on: " answer
  [[ $answer == yes ]] || exit 1
  # Asks for the organisation if the account has more than one.
  flyctl apps create "$app" || { echo "If somebody else has the name $app, change it in $PWD/fly.toml." >&2; exit 1; }
  new=true
fi
count() { "$@" --json | jq 'length'; }
[[ $(count flyctl volumes list -a "$app") != 0 ]] || flyctl volumes create data -a "$app" -r "$region" -s 3 --yes > /dev/null
if [[ $(count flyctl ips list -a "$app") == 0 ]]; then
  # Both kinds are free.
  flyctl ips allocate-v4 --shared -a "$app" > /dev/null
  flyctl ips allocate-v6 -a "$app" > /dev/null
fi

echo "Registering the sign-in at Microsoft Entra."
name="deydotci sign-in"
# Entra states when a person signed in only if the application asks. Revealing a confidential detail needs that time.
application=(--web-redirect-uris "$identity/signin-oidc/microsoft" --sign-in-audience AzureADMyOrg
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
# Each run replaces the secret, so running this again also renews one that is about to expire.
secret=$(az ad app credential reset --id "$client" --display-name setup --years 1 --query password -o tsv --only-show-errors)
flyctl secrets import --stage -a "$app" > /dev/null <<END
TENANT_ID="$(az account show --query tenantId -o tsv)"
CLIENT_ID="$client"
CLIENT_SECRET="$secret"
EMAIL_DOMAINS="$EMAIL_DOMAINS"
END

echo "Installing the platform. This takes a few minutes."
flyctl deploy . --remote-only --ha=false --no-public-ips --yes

echo "Waiting for the platform to answer."
for _ in {1..60}; do
  if curl -fs -m 10 -o /dev/null "$pages/health" && curl -fs -m 10 -o /dev/null "$identity/health"; then
    printf '\nThe platform is ready: %s\nSign in with an address at one of: %s\n' "$pages" "$EMAIL_DOMAINS"
    if $new; then
      printf '\nTo let GitHub install each merge, save the line below as the secret FLY_API_TOKEN at\nhttps://github.com/ReubeyWynne/deydotci-platform/settings/secrets/actions/new\nAnyone who has it controls this app, so show it to nobody.\n\n'
      flyctl tokens create deploy -a "$app" -n github -x 8760h
    fi
    exit
  fi
  sleep 5
done
echo "$pages doesn't answer yet. Read the log: flyctl logs -a $app" >&2
exit 1
