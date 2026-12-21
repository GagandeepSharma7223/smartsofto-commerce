#!/usr/bin/env bash
set -Eeuo pipefail
set +x
umask 077

source "$(dirname -- "${BASH_SOURCE[0]}")/commerce-target.sh"
action=${1:-}
app=${2:-}
commit=${3:-}
mode=${4:-}
case "$action" in preflight|prepare|backup|verify-backup|activate|health|rollback|reset) ;; *) exit 2 ;; esac
case "$app" in
  api) unit=$api_unit; host=$api_host; route=/api/products ;;
  admin) unit=$admin_unit; host=$admin_host; route=/login; port=$admin_port; folder=freshmooz-admin; build=.next ;;
  storefront) unit=$web_unit; host=$web_host; route=/; port=$web_port; folder=freshmooz-web; build=.next-local ;;
  *) echo 'Specify api, admin or storefront.' >&2; exit 2 ;;
esac
[[ $# -le 4 && $commit =~ ^[0-9a-f]{40}$ && ( -z $mode || $mode == --plan ||
  ( $mode == --qa-initial && $environment == qa && ( $action == prepare || $action == activate ) ) ||
  ( $mode == --api-stopped && $action == activate && $app == api ) ||
  ( $mode == --stpl-storefront && $environment == production && $action == activate && $app == storefront ) ) ]] || {
  echo 'Check the full commit, target and requested operator mode.' >&2; exit 2;
}
if [[ $action == reset && ( $environment != qa || $app != api || $mode == --qa-initial ) ]]; then
  echo 'Only the QA API database can be reset.' >&2; exit 2
fi
stage=$base/commerce-$commit-$app
backup=$backups/commerce-$commit-$app
dropin=/etc/systemd/system/$unit.d/zz-commerce-release.conf
state=$stage/rollback

if [[ $mode == --plan ]]; then
  printf '%s %s %s\nService %s\nStage %s\nBackup %s\nHealth https://%s%s\n' "$action" "$app" "$commit" "$unit" "$stage" "$backup" "$host" "$route"
  echo 'Run on the selected host from an authorized operator console. Activation verifies the archive and backup, restarts one service, and restores the prior application on failed health checks.'
  exit 0
fi

[[ $EUID == 0 ]] || { echo 'Use an authorized root console.' >&2; exit 1; }
[[ -t 0 && -t 1 ]] || { echo 'An interactive operator terminal is required.' >&2; exit 1; }
verify_target
if [[ $environment == qa ]]; then qa_guard; fi
if [[ $action == activate || $action == rollback ]]; then
  trusted_dir "$stage"
  [[ $(cat "$stage/target") == "$environment" ]]
fi
if [[ $environment == qa ]]; then
  [[ ! -L ${dropin%/*} && ! -L $dropin && ! -L $api ]]
fi
if [[ $mode == --qa-initial ]]; then
  [[ $(systemctl show -p ActiveState --value "$unit") == inactive && $(systemctl show -p MainPID --value "$unit") == 0 ]]
  [[ ! -e $dropin ]]
  if [[ $app == api ]]; then
    [[ -d $api && ! -L $api && ! -e $api/SmartSofto.Commerce.Api && ! -e $api/SmartSofto.Commerce.Api.dll && -s $api/appsettings.json ]]
  fi
fi

stpl_peer_snapshot() {
  local service pid endpoint
  for service in "$api_unit" "$admin_unit" freshmooz-qa-api.service freshmooz-qa-admin.service freshmooz-qa-web.service; do
    systemctl is-active --quiet "$service" || return 1
    pid=$(systemctl show -p MainPID --value "$service") || return 1
    [[ $pid =~ ^[1-9][0-9]*$ ]] || return 1
    printf '%s=%s\n' "$service" "$pid"
  done
  for endpoint in "$api_host/health/ready" "$admin_host/login" qa-api.smartsofto.com/health/ready qa-admin.freshmooz.com/login qa.freshmooz.com/; do
    [[ $(curl -fsS --max-time 8 --resolve "${endpoint%%/*}:443:127.0.0.1" -o /dev/null -w '%{http_code}' "https://$endpoint") == 200 ]] || return 1
  done
}

check_stpl_acceptance() {
  local baseline=bea15b529ccb6ece721c3f7ec1a2d530012e2c09
  local receipt="$stage/stpl-storefront-acceptance" qa_stage tag candidate_sha candidate_hash qa_sha qa_hash extra
  [[ ! -L $receipt && $(stat -c '%u:%a' "$receipt") == 0:600 ]] || return 1
  IFS=' ' read -r tag candidate_sha candidate_hash qa_sha qa_hash extra < "$receipt"
  [[ $tag == stpl-storefront && $candidate_sha == "$commit" && $candidate_hash == "$digest" &&
     $qa_sha =~ ^[0-9a-f]{40}$ && $qa_hash =~ ^[0-9a-f]{64}$ && -z $extra ]] || return 1
  [[ $(systemctl show -p WorkingDirectory --value "$web_unit") == "$base/commerce-$baseline-storefront/candidate/frontend/$folder" ]] || return 1
  qa_stage="/opt/freshmooz-qa/releases/commerce-$qa_sha-storefront"
  trusted_dir "$qa_stage" && [[ $(cat "$qa_stage/target") == qa && -f $qa_stage/rollback/activated &&
     ! -e $qa_stage/rollback/rolled-back &&
     $(systemctl show -p WorkingDirectory --value freshmooz-qa-web.service) == "$qa_stage/candidate/frontend/$folder" &&
     $(cat "$qa_stage/MANIFEST") == "$qa_sha storefront $qa_hash v24.24.0" ]] || return 1
  printf '%s  %s\n' "$qa_hash" "$qa_stage/release.tar.gz" | sha256sum -c --status -
}

approval="$action $environment $app $commit"
if [[ $action == reset ]]; then
  approval="reset qa freshmooz_qa $commit"
  echo 'Destructive QA-only database reset. The current database and media will be backed up. QA will be unavailable.'
fi
if [[ $action == activate ]]; then
  for path in "$stage" "$stage/MANIFEST" "$stage/release.tar.gz"; do
    [[ ! -L $path && $(stat -c %u "$path") == 0 && -z $(find "$path" -maxdepth 0 -perm /022 -print) ]] || {
      echo 'Release inputs must be owned by root and writable only by root.' >&2; exit 1;
    }
  done
  read -r manifest_commit manifest_app digest version extra < "$stage/MANIFEST"
  [[ $manifest_commit == "$commit" && $manifest_app == "$app" && $digest =~ ^[0-9a-f]{64}$ && -z $extra ]]
  if [[ $mode == --stpl-storefront ]]; then
    check_stpl_acceptance || { echo 'Missing or inconsistent independent STPL and deployed QA storefront acceptance.' >&2; exit 1; }
    approval="activate stpl production storefront $commit $digest"
  elif [[ $environment == production ]]; then
    [[ $(cat "$base/.accepted-qa-$commit") == "accept qa $commit $(sha256sum "$base/commerce-$commit-api/release.tar.gz" | cut -d ' ' -f1)" ]]
  fi
  if [[ $mode != --stpl-storefront ]]; then approval="$approval $digest"; fi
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
if [[ $mode == --stpl-storefront ]]; then
  check_stpl_acceptance || exit 1
  stpl_peers_before=$(stpl_peer_snapshot)
fi

# QA startup retries share one elapsed deadline, including unsuccessful HTTP calls.
qa_wait_health() {
  local route=$1 deadline=$((SECONDS + 150)) remaining code state next_guard=$SECONDS
  while ((SECONDS < deadline)); do
    if ((SECONDS >= next_guard)); then
      [[ $(production_snapshot) == "$production_before" ]] ||
        { echo 'Production health changed during QA readiness.' >&2; return 1; }
      next_guard=$((SECONDS + 15))
    fi
    state=$(systemctl show -p ActiveState --value "$unit")
    case $state in
      failed|inactive|deactivating) break ;;
    esac
    remaining=$((deadline - SECONDS))
    ((remaining > 0)) || break
    if ((remaining > 5)); then remaining=5; fi
    if code=$(curl --noproxy '*' -sS --max-time "$remaining" --resolve "$host:443:127.0.0.1" \
      -o /dev/null -w '%{http_code}' "https://$host$route" 2>/dev/null) && [[ $code == 200 ]] &&
      systemctl is-active --quiet "$unit"; then
      printf '%s%s HTTP %s\n' "$host" "$route" "$code"
      return 0
    fi
    sleep 1
  done
  echo "QA readiness failed for $unit (state: $state, last HTTP: ${code:-unavailable})." >&2
  return 1
}

qa_park_failed_attempt() {
  local failed
  failed=$(mktemp -d "$stage/.failed.XXXXXXXX") || return 1
  if [[ -d $stage/candidate ]]; then mv -T "$stage/candidate" "$failed/candidate" || return 1; fi
  if [[ -d $state ]]; then mv -T "$state" "$failed/rollback" || return 1; fi
  echo "Retained the failed QA activation in $failed."
}

health() {
  if [[ $environment == qa ]]; then
    local qa_route=$route
    if [[ $unit == "$api_unit" ]]; then qa_route=/health/ready; fi
    qa_wait_health "$qa_route"
    return
  fi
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
  for service in "${units[@]}"; do
    systemctl show --no-pager -p MainPID -p WorkingDirectory -p DropInPaths "$service"
    pid=$(systemctl show --no-pager -p MainPID --value "$service")
    if [[ $pid != 0 ]]; then readlink -f "/proc/$pid/exe" "/proc/$pid/cwd"; fi
  done
  du -sh "$api" "$media"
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
    [[ ! -e $backup ]]
    local final=$backup
    backup=$(mktemp -d "$backups/.pending.XXXXXXXX")
    cd "$backup"
    "${pg[@]}" pg_dump "${pgargs[@]}" --role="$role" --format=custom --dbname="$database" > postgresql.dump
    pg_restore --file=/dev/null postgresql.dump
    tar -czf product-media.tar.gz -C "$data" product-media
    install -m 0600 "$envfile" commerce-api.env
    sha256sum postgresql.dump product-media.tar.gz commerce-api.env > SHA256SUMS
    verify_backup
    mv -T "$backup" "$final"
)

case "$action" in
  reset)
    trusted_dir "$stage"
    [[ -f $state/activated && ! -e $state/rolled-back && $(cat "$stage/target") == qa ]]
    [[ $(sha256sum "$api/SmartSofto.Commerce.Api.dll" | cut -d' ' -f1) == $(cat "$state/dll-sha256") ]]
    [[ $(cat "$config/current") == "$commit" && $(systemctl show "$api_unit" -p User --value) == fmq-api ]]
    (cd "$stage"; sha256sum --strict -c qa-reset.sha)
    health
    capacity
    backup="$backups/reset-$commit-$(date -u +%Y%m%dT%H%M%SZ)"
    source "$stage/commerce-qa.sh"
    qa_bootstrap_credentials "$config/reset.env"
    systemctl stop "$web_unit" "$admin_unit" "$api_unit"
    create_backup
    verify_backup
    echo "Verified pre-reset backup: $backup"
    # Only the isolated cluster, guarded again after quiescing QA.
    verify_target
    [[ $(sha256sum "$api/SmartSofto.Commerce.Api.dll" | cut -d ' ' -f1) == $(cat "$state/dll-sha256") ]]
    "${db[@]}" --single-transaction -c "SET ROLE freshmooz_qa; DROP SCHEMA public CASCADE; CREATE SCHEMA public AUTHORIZATION freshmooz_qa;" -f - < "$stage/qa-reset.sql"
    mv -T "$config/reset.env" "$config/bootstrap.env"
    systemctl start "$api_unit"
    health
    mv -T "$config/bootstrap.env" "$config/tester-credentials"
    echo "Reset QA credentials are in the root-only $config/tester-credentials."
    systemctl start "$admin_unit" "$web_unit"
    unit=$admin_unit host=$admin_host route=/login
    health
    unit=$web_unit host=$web_host route=/
    health
    echo 'Verify both QA frontends and repeat acceptance. Existing QA media retained.'
    ;;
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
    grep -Fxq 'Razorpay__RefundSubmissionEnabled=false' "$envfile"
    grep -Fxq 'Promotions__EnableIntroductoryCampaigns=false' "$envfile"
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
        if [[ $environment == qa ]]; then
          [[ $previous =~ ^"$base"/commerce-[0-9a-f]{40}-$app/candidate/frontend/$folder$ && -s $dropin ]]
        fi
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
          if systemctl stop "$unit"; then
            if [[ $app == api ]]; then
              restore_application --leave-stopped && qa_park_failed_attempt ||
                echo 'Initial QA API rollback requires operator inspection.' >&2
            elif [[ -f $dropin && ! -L $dropin ]] && cmp -s "$dropin" "$state/current.conf"; then
              mv -T "$dropin" "$state/replaced.conf" && systemctl daemon-reload && qa_park_failed_attempt ||
                echo 'Initial QA frontend rollback requires operator inspection.' >&2
            elif [[ ! -e $dropin && ! -L $dropin && ! -e $dropin.next ]]; then
              qa_park_failed_attempt || echo 'Initial QA attempt requires operator inspection.' >&2
            fi
          else
            echo 'Initial QA install failed. Verify the service is stopped.' >&2
          fi
        elif [[ $mode == --api-stopped ]]; then
          restore_application --leave-stopped || echo 'Application rollback requires operator attention.' >&2
        else
          restore_application || echo 'Application rollback requires operator attention.' >&2
        fi
      fi
      if [[ $environment == qa ]]; then
        [[ $(production_snapshot) == "$production_before" ]] || echo 'Check production state immediately.' >&2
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
    if [[ $mode == --stpl-storefront ]]; then
      [[ $(stpl_peer_snapshot) == "$stpl_peers_before" ]]
    fi
    if [[ $mode == --qa-initial ]]; then touch "$state/initial-qa"; fi
    touch "$state/activated"
    trap - EXIT
    if [[ $environment == qa ]]; then trap qa_guard_end EXIT; fi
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
