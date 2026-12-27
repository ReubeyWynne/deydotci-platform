#!/usr/bin/env bash
# Runs a command of the API on this machine, with the settings that start.sh gave to the running one. For example: platform dedicated
set -euo pipefail
mapfile -d '' settings < /run/deydotci/platform.settings
cd /srv/platform
exec env -i PATH="$PATH" LANG=C.UTF-8 HOME=/tmp "${settings[@]}" setpriv --reuid app --regid app --clear-groups /usr/share/dotnet/dotnet Deydotci.Platform.dll "$@"
