#!/usr/bin/env bash
set -Eeuo pipefail
umask 077

environment=${COMMERCE_TARGET:-production}
case "$environment" in
  production) database=smartsofto_commerce role=smartsofto
    api_host=api.smartsofto.com admin_host=admin.freshmooz.com web_host=freshmooz.com ;;
  qa) database=freshmooz_qa role=freshmooz_qa
    api_host=qa-api.freshmooz.com admin_host=qa-admin.freshmooz.com web_host=qa.freshmooz.com ;;
  *) exit 2 ;;
esac
action=${1:-}
app=${2:-}
commit=${3:-}
mode=${4:-}
case "$action" in preflight|prepare|backup|verify-backup|activate|health|rollback) ;; *) exit 2 ;; esac
case "$app" in
  api) unit=smartsofto-commerce-api.service; host=$api_host; route=/api/products ;;
  admin) unit=freshmooz-admin.service; host=$admin_host; route=/login; port=3001; folder=freshmooz-admin; build=.next ;;
  storefront) unit=freshmooz-web.service; host=$web_host; route=/; port=3000; folder=freshmooz-web; build=.next-local ;;
  *) echo 'Specify api, admin or storefront.' >&2; exit 2 ;;
esac
[[ $# -le 4 && $commit =~ ^[0-9a-f]{40}$ && ( -z $mode || $mode == --plan ||
  ( $mode == --qa-initial && $environment == qa && ( $action == prepare || $action == activate ) ) ||
  ( $mode == --api-stopped && $action == activate && $app == api ) ) ]] || {
  echo 'Check the full commit, target and requested operator mode.' >&2; exit 2;
}
stage=/opt/smartsofto/releases/commerce-$commit-$app
backup=/opt/smartsofto/api-backups/commerce-$commit-$app
api=/opt/smartsofto/api
envfile=/etc/smartsofto/commerce-api.env
node=/opt/smartsofto/releases/next16-5fb5f74/node24/node-v24.24.0-linux-x64/bin/node
dropin=/etc/systemd/system/$unit.d/zz-commerce-release.conf
state=$stage/rollback

if [[ $mode == --plan ]]; then
  printf '%s %s %s\nService %s\nStage %s\nBackup %s\nHealth https://%s%s\n' "$action" "$app" "$commit" "$unit" "$stage" "$backup" "$host" "$route"
  echo 'Run on the selected host from an authorized operator console. Activation verifies the archive and backup, restarts one service, and restores the prior application on failed health checks.'
  exit 0
fi

[[ $EUID == 0 ]] || { echo 'Use an authorized root console.' >&2; exit 1; }
[[ -t 0 && -t 1 ]] || { echo 'An interactive operator terminal is required.' >&2; exit 1; }
marker=/etc/smartsofto/commerce-environment
[[ -f $marker && ! -L $marker && $(stat -c '%u:%a' "$marker") == 0:644 && $(cat "$marker") == "$environment" ]] || { echo 'Deployment target mismatch.' >&2; exit 1; }
if [[ $mode == --qa-initial ]]; then
  [[ $(systemctl show -p ActiveState --value "$unit") == inactive && $(systemctl show -p MainPID --value "$unit") == 0 ]]
  [[ ! -e $dropin ]]
  if [[ $app == api ]]; then
    [[ -d $api && ! -L $api && ! -e $api/SmartSofto.Commerce.Api && ! -e $api/SmartSofto.Commerce.Api.dll && -s $api/appsettings.json ]]
  fi
fi
approval="$action $environment $app $commit"
if [[ $action == activate ]]; then
  for path in "$stage" "$stage/MANIFEST" "$stage/release.tar.gz"; do
    [[ ! -L $path && $(stat -c %u "$path") == 0 && -z $(find "$path" -maxdepth 0 -perm /022 -print) ]] || {
      echo 'Release inputs must be owned by root and writable only by root.' >&2; exit 1;
    }
  done
  read -r manifest_commit manifest_app digest version extra < "$stage/MANIFEST"
  [[ $manifest_commit == "$commit" && $manifest_app == "$app" && $digest =~ ^[0-9a-f]{64}$ && -z $extra ]]
  approval="$approval $digest"
fi
if [[ $mode == --api-stopped ]]; then
  echo 'The API must be stopped after the verified backup and approved migration. On failure the previous files are restored and the service stays stopped for operator review.'
fi
printf 'Review the intended release and confirmation. Type exactly:\n%s\n' "$approval"
IFS= read -r answer
[[ $answer == "$approval" ]] || { echo 'Approval did not match.' >&2; exit 1; }
lock=/run/lock/freshmooz-coordinated-cutover.lock
if [[ $(readlink "/proc/$$/fd/9" 2>/dev/null || true) != "$lock" ]]; then
  exec 9>"$lock"
fi
flock -n 9

health() {
  local code
  for _ in {1..20}; do
    if systemctl is-active --quiet "$unit" && code=$(curl -sS --max-time 5 --resolve "$host:443:127.0.0.1" \
      -o /dev/null -w '%{http_code}' "https://$host$route" 2>/dev/null) && [[ $code == 200 ]]; then
      printf '%s HTTP %s\n' "$host$route" "$code"
      return 0
    fi
    sleep 1
  done
  echo "Health check failed for $unit" >&2
  return 1
}

preflight() {
  if [[ $app != api && ! -x $node ]]; then
    echo "Provision the approved Node runtime before frontend cutover: $node" >&2
    return 1
  fi
  df -h /opt /var/www /var/lib
  df -i /opt /var/www /var/lib
  local service pid
  for service in smartsofto-commerce-api.service freshmooz-admin.service freshmooz-web.service; do
    systemctl show --no-pager -p MainPID -p WorkingDirectory -p DropInPaths "$service"
    pid=$(systemctl show --no-pager -p MainPID --value "$service")
    if [[ $pid != 0 ]]; then readlink -f "/proc/$pid/exe" "/proc/$pid/cwd"; fi
  done
  du -sh /opt/smartsofto/api /var/lib/freshmooz/product-media
  if [[ -d "$stage" ]]; then du -sh "$stage"; fi
}

verify_backup() (
  cd "$backup"
  sha256sum -c SHA256SUMS
  pg_restore --list postgresql.dump >/dev/null
  tar -tzf product-media.tar.gz >/dev/null
)

restore_application() {
  if [[ $app == api ]]; then
    if [[ -d "$state/api" ]]; then
      systemctl stop "$unit" || return 1
      if [[ -e "$api" ]]; then mv -T "$api" "$state/replaced-api" || return 1; fi
      mv -T "$state/api" "$api" || return 1
    fi
    if [[ ${1:-} == --leave-stopped ]]; then
      systemctl stop "$unit" || return 1
      return 0
    fi
  else
    if [[ -f "$dropin" ]]; then mv -T "$dropin" "$state/replaced.conf" || return 1; fi
    if [[ -f "$state/previous.conf" ]]; then install -m 0644 "$state/previous.conf" "$dropin" || return 1; fi
    systemctl daemon-reload || return 1
  fi
  systemctl restart "$unit" || return 1
  health
}

create_backup() (
    mkdir -m 0700 "$backup"
    cd "$backup"
    runuser -u postgres -- pg_dump -w -h /var/run/postgresql -U postgres --role="$role" --format=custom --dbname="$database" > postgresql.dump
    pg_restore --file=/dev/null postgresql.dump
    tar -czf product-media.tar.gz -C /var/lib/freshmooz product-media
    install -m 0600 "$envfile" commerce-api.env
    sha256sum postgresql.dump product-media.tar.gz commerce-api.env > SHA256SUMS
    verify_backup
)

case "$action" in
  preflight) preflight; health ;;
  health) health ;;
  prepare) preflight; if [[ $mode != --qa-initial ]]; then health; fi; create_backup ;;
  backup) create_backup ;;
  verify-backup) verify_backup ;;
  activate)
    preflight
    if [[ $mode == --api-stopped || $mode == --qa-initial ]]; then
      [[ $(systemctl show -p ActiveState --value "$unit") == inactive &&
         $(systemctl show -p MainPID --value "$unit") == 0 ]] || {
        echo 'Expected the API to be stopped for the migration window.' >&2; exit 1;
      }
    else
      health
    fi
    verify_backup
    cmp -s "$backup/commerce-api.env" "$envfile"
    cd "$stage"
    printf '%s  release.tar.gz\n' "$digest" | sha256sum -c -
    [[ $(df -Pk /opt | awk 'NR==2 {print $4}') -gt 1048576 ]]
    mkdir "$state"
    mkdir candidate
    tar --no-same-owner -xzf release.tar.gz -C candidate
    [[ $(df -Pk /opt | awk 'NR==2 {print $4}') -gt 1048576 ]]
    if [[ $app == api ]]; then
      [[ ! -L $api && ( $mode == --qa-initial || -f $api/SmartSofto.Commerce.Api ) ]]
      [[ $(stat -c %d "$api") == $(stat -c %d "$state") ]]
      test -s candidate/SmartSofto.Commerce.Api.dll
      chmod 0755 candidate/SmartSofto.Commerce.Api
      find "$api" -maxdepth 1 -type f -name 'appsettings*.json' -exec cp -a -t candidate -- {} +
      test -s candidate/appsettings.json
      chmod --reference="$api" candidate
      sha256sum candidate/SmartSofto.Commerce.Api.dll | cut -d ' ' -f 1 > "$state/dll-sha256"
    else
      previous=$(systemctl show -p WorkingDirectory --value "$unit")
      if [[ $mode != --qa-initial ]]; then
        test -s "$previous/$build/BUILD_ID"
        "$node" -e 'if (!require(process.argv[1]).version.startsWith("16.")) process.exit(1)' "$previous/node_modules/next/package.json"
      fi
      [[ $version == $("$node" --version) ]]
      directory=$stage/candidate/frontend/$folder
      test -s "$directory/$build/BUILD_ID"
      "$node" -e 'if (!require(process.argv[1]).version.startsWith("16.")) process.exit(1)' "$directory/node_modules/next/package.json"
      if [[ -f "$dropin" ]]; then cp -a "$dropin" "$state/previous.conf"; fi
      mkdir -p "$(dirname "$dropin")"
      cat > "$state/current.conf" <<EOF
[Service]
WorkingDirectory=$directory
Environment=PATH=$(dirname "$node"):/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin
ExecStart=
ExecStart=$node $directory/node_modules/next/dist/bin/next start --hostname 127.0.0.1 --port $port
EOF
      printf '%s\n' "$directory" > "$state/directory"
      # The live service must be able to traverse the staged application tree.
      chmod 0755 "$stage" "$stage/candidate"
    fi
    on_failure() {
      local rc=$?
      trap - EXIT
      if ((rc)); then
        if [[ $mode == --qa-initial ]]; then
          systemctl stop "$unit" || echo 'Initial QA install failed. Verify the service is stopped.' >&2
        elif [[ $mode == --api-stopped ]]; then
          restore_application --leave-stopped || echo 'Application rollback requires operator attention.' >&2
        else
          restore_application || echo 'Application rollback requires operator attention.' >&2
        fi
      fi
      exit "$rc"
    }
    trap on_failure EXIT
    trap 'exit 129' HUP
    trap 'exit 130' INT
    trap 'exit 143' TERM
    if [[ $app == api ]]; then
      systemctl stop "$unit"
      mv -T "$api" "$state/api"
      mv -T candidate "$api"
    else
      install -m 0644 "$state/current.conf" "$dropin.next"
      mv -T "$dropin.next" "$dropin"
      systemctl daemon-reload
    fi
    systemctl restart "$unit"
    health
    if [[ $mode == --api-stopped ]]; then
      [[ $(curl -sS --max-time 5 --resolve "$host:443:127.0.0.1" \
        -o /dev/null -w '%{http_code}' "https://$host/health/ready") == 200 ]]
    fi
    pid=$(systemctl show -p MainPID --value "$unit")
    if [[ $app == api ]]; then
      [[ $(readlink -f "/proc/$pid/exe") == "$api/SmartSofto.Commerce.Api" ]]
    else
      [[ $(readlink -f "/proc/$pid/cwd") == "$directory" && $(readlink -f "/proc/$pid/exe") == $(readlink -f "$node") ]]
    fi
    cmp -s "$backup/commerce-api.env" "$envfile"
    if [[ $mode == --qa-initial ]]; then touch "$state/initial-qa"; fi
    touch "$state/activated"
    trap - EXIT
    echo "Activated $app $commit. Retain $state and the previous application and runtime."
    ;;
  rollback)
    [[ ! -e $state/initial-qa ]] || { echo "No prior release for initial QA." >&2; exit 1; }
    test -f "$state/activated"
    test ! -e "$state/rolled-back"
    if [[ $app == api ]]; then
      [[ $(sha256sum "$api/SmartSofto.Commerce.Api.dll" | cut -d ' ' -f 1) == $(cat "$state/dll-sha256") ]]
      test -d "$state/api"
    else
      cmp -s "$state/current.conf" "$dropin"
      [[ $(systemctl show -p WorkingDirectory --value "$unit") == $(cat "$state/directory") ]]
    fi
    restore_application
    touch "$state/rolled-back"
    ;;
esac
