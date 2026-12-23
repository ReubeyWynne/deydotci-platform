#!/usr/bin/env bash
# Starts the platform in a GitHub codespace. The first run also installs the .NET SDK from global.json.
#   scripts/codespace.sh             # installs what is missing, then starts everything
#   scripts/codespace.sh --prepare   # only installs and builds, which .devcontainer does for a new codespace
set -euo pipefail
cd "$(dirname "$0")/.."

if [[ "${CODESPACES:-}" != true ]]; then
  echo "This script is for a GitHub codespace. The README explains how to run the platform elsewhere." >&2
  exit 1
fi

# The SDK of the codespace's image can be older, so this one stays in a folder of its own.
version=$(sed -n 's/.*"version": "\([^"]*\)".*/\1/p' global.json)
export DOTNET_ROOT="$HOME/.deydotci/dotnet" DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
export PATH="$DOTNET_ROOT:$PATH"
if [[ ! -d "$DOTNET_ROOT/sdk/$version" ]]; then
  echo "Installing the .NET SDK $version"
  curl -fsSL https://raw.githubusercontent.com/dotnet/install-scripts/main/src/dotnet-install.sh \
    | bash -s -- --version "$version" --install-dir "$DOTNET_ROOT"
fi

dotnet tool restore
dotnet build Deydotci.slnx
[[ "${1:-}" == --prepare ]] && exit

# The link comes last, because Aspire fills the terminal while the hosts start.
(
  until curl -fs -o /dev/null http://localhost:5100/health; do sleep 2; done
  printf '\nThe platform is ready. Open this link:\n%s\n\n' "https://$CODESPACE_NAME-5100.$GITHUB_CODESPACES_PORT_FORWARDING_DOMAIN"
) &
trap 'kill $! 2>/dev/null || true' EXIT
dotnet run --no-build --project src/Deydotci.AppHost
