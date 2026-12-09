#!/usr/bin/env bash
set -euo pipefail

mode=()
if [[ ${1:-} == --plan ]]; then mode=(--plan); shift; fi
commit=${1:-}
if [[ ! $commit =~ ^[0-9a-f]{40}$ || $# -lt 2 ]]; then
  echo 'Usage: commerce-cutover.sh [--plan] FULL_COMMIT api|admin|storefront [...]' >&2
  exit 2
fi
shift
selected=' '
for app in "$@"; do
  case "$app" in api|admin|storefront) ;; *) exit 2 ;; esac
  if [[ $selected == *" $app "* ]]; then exit 2; fi
  selected+="$app "
done

operator=$(dirname -- "${BASH_SOURCE[0]}")/commerce-production.sh
for app in api admin storefront; do
  [[ $selected == *" $app "* ]] || continue
  for action in preflight backup verify-backup; do
    bash "$operator" "$action" "$app" "$commit" "${mode[@]}" || exit $?
  done
done
for app in api admin storefront; do
  [[ $selected == *" $app "* ]] || continue
  bash "$operator" activate "$app" "$commit" "${mode[@]}" || exit $?
  bash "$operator" health "$app" "$commit" "${mode[@]}" || exit $?
done
