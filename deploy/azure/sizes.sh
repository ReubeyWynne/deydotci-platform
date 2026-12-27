#!/usr/bin/env bash
# Lists the cheapest machines that Azure lets this subscription create now, and changes nothing. Run it in Azure Cloud Shell.
# A size can be missing because its quota is used up or zero, or because Azure doesn't offer it to the subscription in that region.
#   ./sizes.sh [region...]
set -euo pipefail
(($#)) || set -- uksouth ukwest northeurope westeurope swedencentral francecentral germanywestcentral norwayeast
folder=$(mktemp -d)
trap 'rm -r "$folder"' EXIT

# One or two cores, 3.5 to 8 GB, and what main.bicep needs: an x64 processor, trusted launch and a SCSI disk.
usable='
  ($usage[0] | map({(.name.value | ascii_downcase): ((.limit | tonumber) - (.currentValue | tonumber))}) | add) as $free
  | $sizes[0][]
  | (.capabilities | map({(.name): .value}) | add) as $can
  | ($can.vCPUs | tonumber) as $cores
  | ($can.MemoryGB | tonumber) as $memory
  | select($cores <= 2 and $memory >= 3.5 and $memory <= 8)
  | select(($can.CpuArchitectureType // "x64") == "x64")
  | select((($can.HyperVGenerations // "") | contains("V2")) and ($can.TrustedLaunchDisabled // "False") != "True")
  | select(($can.DiskControllerTypes // "SCSI") | contains("SCSI"))
  | select(any(.restrictions[]?; .type == "Location") | not)
  | select(($free[.family | ascii_downcase] // 0) >= $cores and $free.cores >= $cores)
  | "\(.name) \($cores) \($memory)"'

price() {
  curl -fsS -m 20 -G https://prices.azure.com/api/retail/prices --data-urlencode \
    "\$filter=serviceName eq 'Virtual Machines' and priceType eq 'Consumption' and armRegionName eq '$1' and armSkuName eq '$2'" 2> /dev/null |
    jq -r '[.Items[] | select((.productName | test("Windows|Cloud Services")) or (.meterName | test("Spot|Low Priority")) | not) | .retailPrice | select(. > 0)] | min // empty' || true
}

check() {
  local region=$1 name cores memory cost
  if ! az vm list-usage -l "$region" -o json > "$folder/$region.usage" 2> "$folder/$region.error" ||
    ! az vm list-skus -l "$region" --resource-type virtualMachines --all -o json > "$folder/$region.sizes" 2> "$folder/$region.error"; then
    echo "$region: $(tail -n 1 "$folder/$region.error")" >&2
    return
  fi
  while read -r name cores memory; do
    cost=$(price "$region" "$name")
    echo "${cost:-9999} $region $name $cores $memory"
  done < <(jq -rn --slurpfile usage "$folder/$region.usage" --slurpfile sizes "$folder/$region.sizes" "$usable" | sort -u) > "$folder/$region.found"
  echo "$region: $(wc -l < "$folder/$region.found") sizes" >&2
}

echo "Asking Azure about $# regions. This takes a few minutes." >&2
for region; do check "$region" & done
wait

cat "$folder"/*.found 2> /dev/null | sort -g > "$folder/all" || true
if [[ ! -s $folder/all ]]; then
  echo "Azure offers this subscription no machine with enough memory in these regions." >&2
  exit 1
fi
printf '\nThe cheapest, in dollars an hour:\n'
head -n 8 "$folder/all" | while read -r cost region name cores memory; do
  [[ $cost == 9999 ]] && cost='?'
  printf '%-7s %s %s (%s GB)\n' "$cost" "$region" "${name#Standard_}" "$memory"
done
read -r _ region name _ < "$folder/all"
printf '\nTo create the first one:\nLOCATION=%s SIZE=%s deydotci-platform/deploy/azure/setup.sh\n' "$region" "$name"
