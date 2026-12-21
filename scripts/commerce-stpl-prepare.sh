#!/usr/bin/env bash
# Prepare only the approved STPL storefront payload from a published revision.
set -euo pipefail
umask 077
checkout=${1:?checkout required} target=${2:?target required} commit=${3:?commit required} node_archive=${4:?verified Node archive required}
[[ $# == 4 && $commit =~ ^[0-9a-f]{40}$ ]]
baseline=bea15b529ccb6ece721c3f7ec1a2d530012e2c09
case $target in
  production) ref=refs/heads/hotfix/stpl-business-identity; endpoint=https://api.smartsofto.com; forbidden=https://qa-api.smartsofto.com ;;
  qa) ref=refs/heads/main; endpoint=https://qa-api.smartsofto.com; forbidden=https://api.smartsofto.com ;;
  *) echo 'Expected production or qa.' >&2; exit 2 ;;
esac
cd "$checkout"
[[ $(git symbolic-ref -q HEAD) == "$ref" ]]
[[ $(git remote get-url origin) == https://github.com/GagandeepSharma7223/smartsofto-commerce.git ]]
[[ $(git rev-parse HEAD) == "$commit" && -z $(git status --porcelain --untracked-files=all) ]]
[[ ! -L .artifacts && ! -L .artifacts/.commerce-wsl.lock ]]
mkdir -p .artifacts
exec 9>>.artifacts/.commerce-wsl.lock
flock -n 9 || { echo 'Another storefront build is active.' >&2; exit 1; }
[[ $(git ls-remote --exit-code origin "$ref") == "$commit"$'\t'"$ref" ]]
if [[ $target == production ]]; then
  git merge-base --is-ancestor "$baseline" "$commit"
  changes=$(git diff --name-only --no-renames "$baseline" "$commit")
  [[ -n $changes ]]
  while IFS= read -r file; do
    case $file in
      frontend/freshmooz-web/src/app/about/page.tsx|frontend/freshmooz-web/src/app/cart/page.tsx|frontend/freshmooz-web/src/app/contact/page.tsx|\
      frontend/freshmooz-web/src/app/page.tsx|frontend/freshmooz-web/src/app/robots.ts|frontend/freshmooz-web/src/app/sitemap.ts|\
      frontend/freshmooz-web/src/components/SiteFooter.tsx|frontend/freshmooz-web/src/components/SiteHeader.tsx|\
      frontend/freshmooz-web/src/components/StorefrontInfoPage.tsx|frontend/freshmooz-web/src/lib/storefront.ts|frontend/freshmooz-web/src/lib/api.ts) ;;
      *) printf 'Unexpected production hotfix path: %s\n' "$file" >&2; exit 1 ;;
    esac
  done <<< "$changes"
fi

node_sha=e18f625c59096773a08eabc889e41a9b44a265478ca3ad36441b66f8216dde17
printf '%s  %s\n' "$node_sha" "$node_archive" | sha256sum -c -
node_root="$HOME/.local/opt/commerce-release/node-v24.24.0-linux-x64"
diff <(sha256sum "$node_root/bin/node" | cut -d' ' -f1) <(tar -xJOf "$node_archive" node-v24.24.0-linux-x64/bin/node | sha256sum | cut -d' ' -f1)
export PATH="$node_root/bin:$PATH" NEXT_TELEMETRY_DISABLED=1
[[ $(node --version) == v24.24.0 ]]
for setting in ${!NEXT_PUBLIC_@}; do unset "$setting"; done
export NEXT_PUBLIC_API_BASE="$endpoint" NEXT_PUBLIC_STORE_API_BASE="$endpoint"
if [[ $target == qa ]]; then export NEXT_PUBLIC_PRODUCT_MEDIA_BASE="$endpoint/product-media"; fi

output=".artifacts/stpl-$target-$commit"
[[ ! -e $output && ! -L $output ]]
work=$(mktemp -d ".artifacts/stpl-$target-build.XXXXXXXX")
trap 'rc=$?; if ((rc)); then printf "Build diagnostics retained in %s\n" "$work" >&2; fi' EXIT
git archive "$commit" frontend/freshmooz-web frontend/public | tar -xf - -C "$work"
(
  cd "$work/frontend/freshmooz-web"
  npm ci --include=dev --no-audit --no-fund
  node --test src/lib/*.test.cjs
  npm run build
) > "$work/build.log" 2>&1
app="$work/frontend/freshmooz-web"
[[ -s "$app/.next-local/BUILD_ID" ]]
grep -rFql -- "$endpoint" "$app/.next-local/static/chunks"
if grep -rFql --exclude='*.map' -- "$forbidden" "$app/.next-local/static/chunks" "$app/.next-local/server"; then
  echo 'Compiled storefront references the other environment API.' >&2
  exit 1
fi
# The operator starts the built storefront. Keep source and build caches out of the payload.
tar --exclude='frontend/freshmooz-web/src' --exclude='frontend/freshmooz-web/.env*' \
  --exclude='frontend/freshmooz-web/.next-local/cache' \
  -czf "$work/release.tar.gz" -C "$work" frontend
digest=$(sha256sum "$work/release.tar.gz" | cut -d' ' -f1)
printf '%s storefront %s v24.24.0\n' "$commit" "$digest" > "$work/MANIFEST"
printf '%s\n' "$target" > "$work/target"
# Only this private build's extracted tree is removed.
rm -rf -- "$work/frontend"
mv -T -- "$work" "$output"
printf 'Verified %s at %s\n' "$digest" "$output"
