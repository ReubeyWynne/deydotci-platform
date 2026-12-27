#!/usr/bin/env bash
# Runs a command of the API on this machine, with the settings of the running one. For example: platform dedicated
set -euo pipefail
running=$(pgrep -u app -f Deydotci.Platform.dll | head -n 1)
mapfile -d '' settings < "/proc/$running/environ"
cd /srv/platform
exec env -i "${settings[@]}" setpriv --reuid app --regid app --clear-groups /usr/share/dotnet/dotnet Deydotci.Platform.dll "$@"
