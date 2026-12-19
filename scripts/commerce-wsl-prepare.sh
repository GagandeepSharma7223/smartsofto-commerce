#!/usr/bin/env bash
set -euo pipefail
checkout=$1 bundle=$2 commit=$3 node_archive=$4 node_sha=$5 target=${6:?expected qa or production}
[[ $target == qa || $target == production ]]
cd "$checkout"
mkdir -p "$checkout/.artifacts"
if ! probe=$(mktemp "$checkout/.artifacts/.commerce-write-test.XXXXXX"); then
  echo 'Ubuntu release storage is not writable. Check WSL and free space on its Windows host volume.' >&2
  exit 1
fi
rm -- "$probe"
[[ -z $(git status --porcelain) ]]
git bundle verify "$bundle"
git fetch "$bundle" refs/heads/main
[[ $(git rev-parse FETCH_HEAD) == "$commit" ]]
git merge --ff-only FETCH_HEAD
[[ $(git rev-parse HEAD) == "$commit" ]]
printf '%s  %s\n' "$node_sha" "$node_archive" | sha256sum -c -
tools="$HOME/.local/opt/commerce-release"
mkdir -p "$tools"
node_root="$tools/node-v24.24.0-linux-x64"
if [[ ! -e $node_root ]]; then
  extract=$(mktemp -d "$tools/node.XXXXXX")
  tar -xJf "$node_archive" -C "$extract"
  mv -T "$extract/node-v24.24.0-linux-x64" "$node_root"
  rmdir "$extract"
fi
[[ $("$node_root/bin/node" --version) == v24.24.0 ]]
diff <(sha256sum "$node_root/bin/node" | cut -d ' ' -f1) <(tar -xJOf "$node_archive" node-v24.24.0-linux-x64/bin/node | sha256sum | cut -d ' ' -f1)
export PATH="$node_root/bin:$HOME/.local/bin:$PATH" NEXT_TELEMETRY_DISABLED=1
export LD_LIBRARY_PATH="$HOME/.local/opt/commerce-icu/usr/lib/x86_64-linux-gnu${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
unset NEXT_PUBLIC_API_BASE NEXT_PUBLIC_STORE_API_BASE
for app in admin storefront; do
  artifact=".artifacts/commerce/$commit/$app"
  if [[ $target == qa ]]; then artifact=".artifacts/commerce/$commit/qa/$app"; fi
  if [[ -s $artifact/MANIFEST && -s $artifact/release.tar.gz ]]; then
    digest=$(sha256sum "$artifact/release.tar.gz" | cut -d ' ' -f1)
    [[ $(cat "$artifact/MANIFEST") == "$commit $app $digest v24.24.0" ]] || exit 1
    continue
  fi
  if [[ -e $artifact ]]; then
    [[ -d $artifact && ! -L $artifact ]]
    mv -T "$artifact" "${artifact}.incomplete.$(date +%s).$$"
  fi
  pwsh -NoProfile -File scripts/commerce.ps1 -Action Prepare -App "$app" -Commit "$commit" -Base "$commit" -Target "$target"
done
