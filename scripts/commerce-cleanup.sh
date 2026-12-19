#!/usr/bin/env bash
# FreshMooz: run after successful activation and health checks.
# One approval, no database writes, no service reconfiguration or restarts.
set -Eeuo pipefail
umask 077
export SYSTEMD_PAGER=cat
shopt -s nullglob

die() { printf 'STOP: %s\n' "$*" >&2; exit 1; }
usage() {
  printf 'Usage: %s FULL_RELEASE_COMMIT [--plan]\n' "${0##*/}"
  printf '   or: %s --apps API_COMMIT ADMIN_COMMIT STOREFRONT_COMMIT [--plan]\n' "${0##*/}"
  printf 'Run as root after successful activation and health checks; --apps supports independently released applications.\n'
  printf 'Default: preview, prompt once, then delete eligible old release stages and duplicate uploads.\n'
  printf '%s\n' '--plan: preview only. Database backups, runtime directories and legacy config are never deleted.'
}
if [[ ${1:-} == --help || ${1:-} == -h ]]; then usage; exit 0; fi
declare -A revisions=()
if [[ ${1:-} == --apps ]]; then
  [[ $# == 4 || $# == 5 ]] || { usage >&2; exit 2; }
  revisions=([api]="$2" [admin]="$3" [storefront]="$4")
  mode=${5:-}
  approval="cleanup $2 $3 $4"
else
  [[ $# == 1 || $# == 2 ]] || { usage >&2; exit 2; }
  rev=$1
  revisions=([api]="$rev" [admin]="$rev" [storefront]="$rev")
  mode=${2:-}
  approval="cleanup $rev"
fi
[[ -z $mode || $mode == --plan ]] || { usage >&2; exit 2; }
for commit in "${revisions[@]}"; do
  [[ $commit =~ ^[0-9a-f]{40}$ ]] || { usage >&2; exit 2; }
done
[[ $EUID == 0 ]] || die 'Run from an authorized root console.'
if [[ $mode != --plan ]]; then [[ -t 0 && -t 1 ]] || die 'Interactive terminal required.'; fi

environment=${COMMERCE_TARGET:-production}
case "$environment" in
  production) database=smartsofto_commerce role=smartsofto
    api_host=api.smartsofto.com admin_host=admin.freshmooz.com web_host=freshmooz.com ;;
  qa) database=freshmooz_qa role=freshmooz_qa
    api_host=qa-api.freshmooz.com admin_host=qa-admin.freshmooz.com web_host=qa.freshmooz.com ;;
  *) exit 2 ;;
esac
marker=/etc/smartsofto/commerce-environment
[[ -f $marker && ! -L $marker && $(stat -c '%u:%a' "$marker") == 0:644 && $(cat "$marker") == "$environment" ]] || { echo 'Deployment target mismatch.' >&2; exit 1; }
approval="${approval/cleanup /cleanup $environment }"
base=/opt/smartsofto/releases
backups=/opt/smartsofto/api-backups
home=$(getent passwd charn | cut -d: -f6)
[[ $home == /home/charn ]] || die 'Expected deployment account home differs; review before use.'
apps=(api admin storefront)
units=(smartsofto-commerce-api.service freshmooz-admin.service freshmooz-web.service)

# Cooperate with commerce-production.sh: no concurrent cleanup or activation.
exec 9>/run/lock/freshmooz-coordinated-cutover.lock
flock -n 9 || die 'Another deployment operator action is running.'
[[ $(realpath -e "$base") == "$base" ]] || die 'Release root is not the expected real directory.'

declare -A keep=()
declare -a live_trees=()
keep_path() { keep["$1"]=1; }
root_input() {
  [[ -e $1 && ! -L $1 && $(stat -c %u -- "$1") == 0 && -z $(find "$1" -maxdepth 0 -perm /022 -print) ]]
}
health() {
  local host=$1 route=$2 code
  code=$(curl -sS --max-time 15 --resolve "$host:443:127.0.0.1" -o /dev/null -w '%{http_code}' "https://$host$route")
  [[ $code == 200 ]] || die "$host$route returned HTTP $code"
  printf '%s%s HTTP 200\n' "$host" "$route"
}
check_services() {
  local i app stage unit pid expected prev oldstage oldfolder build expected_sha
  live_trees=()
  keep=()
  for i in "${!apps[@]}"; do
    app=${apps[i]}; unit=${units[i]}; stage="$base/commerce-${revisions[$app]}-$app"
    root_input "$stage" && root_input "$stage/rollback" && root_input "$stage/rollback/activated" ||
      die "Missing or untrusted activation receipt: $app"
    [[ ! -e "$stage/rollback/rolled-back" ]] || die "$app was rolled back."
    keep_path "$stage"
    systemctl is-active --quiet "$unit" || die "$unit is not active."
    pid=$(systemctl show "$unit" -p MainPID --value)
    [[ $pid =~ ^[1-9][0-9]*$ ]] || die "No main PID for $unit"
    case "$app" in
      api)
        expected=/opt/smartsofto/api
        [[ $(systemctl show "$unit" -p WorkingDirectory --value) == "$expected" ]] || die 'API working directory differs.'
        [[ $(readlink -f "/proc/$pid/exe") == "$expected/SmartSofto.Commerce.Api" ]] || die 'API executable differs.'
        root_input "$stage/rollback/dll-sha256" || die 'Missing API activation digest.'
        read -r expected_sha < "$stage/rollback/dll-sha256"
        [[ $expected_sha =~ ^[0-9a-f]{64}$ && $(sha256sum "$expected/SmartSofto.Commerce.Api.dll" | cut -d' ' -f1) == "$expected_sha" ]] || die 'Running API DLL does not match release.'
        test -s "$stage/rollback/api/SmartSofto.Commerce.Api.dll" || die 'Immediate API rollback is missing.'
        live_trees+=("$expected" "$stage/rollback/api")
        ;;
      admin|storefront)
        if [[ $app == admin ]]; then oldfolder=freshmooz-admin; build=.next; else oldfolder=freshmooz-web; build=.next-local; fi
        expected="$stage/candidate/frontend/$oldfolder"
        [[ $(systemctl show "$unit" -p WorkingDirectory --value) == "$expected" && $(readlink -f "/proc/$pid/cwd") == "$expected" ]] || die "$app is not running the specified release."
        root_input "$stage/rollback/current.conf" && root_input "$stage/rollback/previous.conf" || die "Missing $app rollback configuration."
        cmp -s "$stage/rollback/current.conf" "/etc/systemd/system/$unit.d/zz-commerce-release.conf" || die "$app current override differs."
        mapfile -t previous < <(sed -n 's/^WorkingDirectory=//p' "$stage/rollback/previous.conf")
        [[ ${#previous[@]} == 1 ]] || die "Ambiguous previous working directory for $app."
        prev=${previous[0]}
        oldstage=${prev%/candidate/frontend/$oldfolder}
        [[ $oldstage =~ ^/opt/smartsofto/releases/commerce-[0-9a-f]{40}-$app$ && "$oldstage/candidate/frontend/$oldfolder" == "$prev" && $oldstage != "$stage" ]] ||
          die "$app previous target is not a distinct recognized Commerce release."
        [[ $(realpath -e "$oldstage") == "$oldstage" && -s "$prev/$build/BUILD_ID" && -s "$expected/$build/BUILD_ID" ]] ||
          die "$app current or previous build is missing."
        keep_path "$oldstage"
        live_trees+=("$expected" "$prev")
        ;;
    esac
  done
}

verify_backups() {
  local app path
  for app in "${apps[@]}"; do
    path="$backups/commerce-${revisions[$app]}-$app"
    root_input "$path" && root_input "$path/SHA256SUMS" || die "Missing verified current backup for $app."
    # Current backup is a pre-migration recovery point; do not compare the live environment to it.
    (cd "$path"; sha256sum --strict -c SHA256SUMS >/dev/null; pg_restore --list postgresql.dump >/dev/null; tar -tzf product-media.tar.gz >/dev/null)
  done
}

# Collect release roots referenced in current/rollback application symlinks and
# in live process cwd/exe/open files/maps. Errors other than vanished processes
# are fatal, not treated as permission to delete.
scan_refs() {
  python3 - "$base" "${live_trees[@]}" <<'PY'
import os, re, sys
base = sys.argv[1]
rx = re.compile(re.escape(base) + r"/commerce-[0-9a-f]{40}-(?:api|admin|storefront)(?=/|\s|$)")
refs = set()
def add(value):
    refs.update(m.group(0) for m in rx.finditer(value))
def walk_error(exc):
    raise exc
for root in sys.argv[2:]:
    for parent, dirs, files in os.walk(root, followlinks=False, onerror=walk_error):
        for name in dirs + files:
            path = os.path.join(parent, name)
            if os.path.islink(path):
                add(os.path.realpath(path))
for entry in os.scandir("/proc"):
    if not entry.name.isdecimal():
        continue
    proc = entry.path
    try:
        for name in ("cwd", "exe"):
            try:
                add(os.readlink(os.path.join(proc, name)))
            except (FileNotFoundError, ProcessLookupError):
                pass
        with os.scandir(os.path.join(proc, "fd")) as fds:
            for fd in fds:
                try:
                    add(os.readlink(fd.path))
                except (FileNotFoundError, ProcessLookupError):
                    pass
        with open(os.path.join(proc, "maps"), errors="replace") as maps:
            for line in maps:
                add(line)
    except (FileNotFoundError, ProcessLookupError):
        pass
for path in sorted(refs):
    print(path)
PY
}

# Check text references in service, nginx and scheduler configuration plus
# immediate rollback overrides. Do not edit historical overrides automatically.
declare -a config_roots=()
for d in /etc/systemd/system /usr/lib/systemd/system /run/systemd/system /etc/nginx /etc/cron.d /etc/cron.daily /etc/cron.hourly /etc/cron.weekly /etc/cron.monthly /etc/crontab /var/spool/cron/crontabs; do
  [[ ! -e $d ]] || config_roots+=("$d")
done
config_roots+=("$base/commerce-${revisions[admin]}-admin/rollback" "$base/commerce-${revisions[storefront]}-storefront/rollback")
referenced() {
  local stage=$1 rc
  if grep -rIlF -- "$stage" "${config_roots[@]}" >/dev/null; then return 0; else
    rc=$?
    [[ $rc == 1 ]] || die "Configuration reference scan failed for $stage"
    return 1
  fi
}

echo '=== Verify selected environment and immediate rollback targets ==='
check_services
verify_backups
health "$api_host" /api/products
health "$admin_host" /login
health "$web_host" /
refs=$(scan_refs)
declare -a obsolete=() duplicates=()
for stage in "$base"/commerce-*; do
  [[ -d $stage && ! -L $stage && ${stage##*/} =~ ^commerce-([0-9a-f]{40})-(api|admin|storefront)$ ]] || continue
  oldrev=${BASH_REMATCH[1]}; app=${BASH_REMATCH[2]}
  # A missing manifest or unsafe ownership is an operator review case, not a candidate.
  if ! root_input "$stage" || ! root_input "$stage/MANIFEST" || ! root_input "$stage/release.tar.gz"; then
    printf 'KEEP (unverified stage): %s\n' "$stage"
    continue
  fi
  read -r mf_rev mf_app mf_sha mf_node mf_extra < "$stage/MANIFEST"
  if [[ $mf_rev != "$oldrev" || $mf_app != "$app" || ! $mf_sha =~ ^[0-9a-f]{64}$ || -n $mf_extra ]]; then
    printf 'KEEP (invalid manifest): %s\n' "$stage"
    continue
  fi
  incoming="$home/commerce-$oldrev/$app/release.tar.gz"
  if [[ -f $incoming && ! -L $incoming && $(realpath -e "$incoming") == "$incoming" ]] &&
     cmp -s "$incoming" "$stage/release.tar.gz" &&
     [[ $(sha256sum "$stage/release.tar.gz" | cut -d' ' -f1) == "$mf_sha" ]]; then
    duplicates+=("$incoming")
  fi
  if [[ -v 'keep[$stage]' ]] || grep -Fxq -- "$stage" <<< "$refs" || referenced "$stage"; then
    printf 'KEEP (current, rollback or referenced): %s\n' "$stage"
    continue
  fi
  # Never traverse or delete nested mounts.
  mounts=$(findmnt -rn -o TARGET)
  if grep -Eq "^$stage(/|$)" <<< "$mounts"; then
    printf 'KEEP (mounted): %s\n' "$stage"
    continue
  fi
  obsolete+=("$stage")
done

echo '=== Cleanup preview ==='
if ((${#obsolete[@]})); then du -sch -- "${obsolete[@]}"; else echo 'No eligible obsolete release stages.'; fi
if ((${#duplicates[@]})); then du -sch -- "${duplicates[@]}"; else echo 'No verified duplicate uploads.'; fi
echo '=== Disk before cleanup ==='
df -h /
if [[ $mode == --plan ]]; then echo 'Plan only; nothing deleted.'; exit 0; fi
if ((${#obsolete[@]} + ${#duplicates[@]} == 0)); then echo 'Nothing to delete.'; exit 0; fi
printf 'Type exactly to approve the above deletions:\n%s\n' "$approval"
IFS= read -r answer
[[ $answer == "$approval" ]] || die 'Approval did not match.'

# Recheck live state/references under the same lock after the approval.
check_services
refs=$(scan_refs)
for stage in "${obsolete[@]}"; do
  [[ ! -v 'keep[$stage]' ]] || die "Newly protected: $stage"
  ! grep -Fxq -- "$stage" <<< "$refs" || die "New process or symlink reference: $stage"
  if referenced "$stage"; then die "New configuration reference: $stage"; fi
  mounts=$(findmnt -rn -o TARGET)
  ! grep -Eq "^$stage(/|$)" <<< "$mounts" || die "New mount: $stage"
  root_input "$stage" || die "Stage changed: $stage"
done

# Delete only identical transferred copies while their verified stage still exists.
for incoming in "${duplicates[@]}"; do
  [[ -f $incoming && ! -L $incoming && $(realpath -e "$incoming") == "$incoming" ]] || die "Upload changed: $incoming"
  relative=${incoming#"$home/"}
  release=${relative%%/*}
  remainder=${relative#*/}
  app=${remainder%%/*}
  stage="$base/$release-$app"
  cmp -s "$incoming" "$stage/release.tar.gz" || die "Duplicate no longer matches: $incoming"
  rm -- "$incoming"
  printf 'Removed duplicate upload: %s\n' "$incoming"
done
for stage in "${obsolete[@]}"; do
  rm -rf --one-file-system -- "$stage"
  printf 'Removed obsolete stage: %s\n' "$stage"
done
echo '=== Post-cleanup verification ==='
check_services
health "$api_host" /api/products
health "$admin_host" /login
health "$web_host" /
df -h /
du -sh "$base"
echo 'Cleanup complete. Current and immediate rollback releases, all database backups, runtime and service configurations retained.'
