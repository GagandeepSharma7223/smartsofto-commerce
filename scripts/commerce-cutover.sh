#!/usr/bin/env bash
set -euo pipefail
set +x

if [[ ${1:-} == --handoff ]]; then
  [[ $# == 4 && ( $2 == qa || $2 == production ) && $3 =~ ^[0-9a-f]{40}$ && $EUID == 0 && -t 0 && -t 1 ]]
  environment=$2 commit=$3 handoff=$4
  umask 077
  export COMMERCE_TARGET="$environment"
  case $environment in qa) expected=/opt/freshmooz-qa ;; production) expected=/opt/smartsofto ;; esac
  [[ $handoff =~ ^"$expected"/releases/\.commerce-handoff\.[0-9a-f]{64}$ &&
     $(realpath -e "$handoff") == "$handoff" && $(stat -c '%u:%a' "$handoff") == 0:700 ]]
  cd "$handoff"
  [[ $(sha256sum SHA256SUMS | cut -d ' ' -f1) == "${handoff##*.}" ]]
  sha256sum --strict -c SHA256SUMS
  [[ $(cat target) == "$environment" ]]
  source ./commerce-target.sh
  exec 9>/run/lock/freshmooz-coordinated-cutover.lock
  flock -n 9
  operator="$handoff/commerce-production.sh"
  trusted_dir "$root"
  trusted_dir "$base"
  capacity
  [[ $(uname -m) == x86_64 ]]
  libraries=$(ldconfig -p)
  for pattern in 'libssl\.so\.(3|1\.1)' 'libicuuc\.so\.' 'libgssapi_krb5\.so\.2' 'libfontconfig\.so\.1'; do
    grep -Eq "$pattern" <<< "$libraries" || { echo "Missing required native library matching $pattern" >&2; exit 1; }
  done
  for app in api admin storefront; do
    read -r manifest_commit manifest_app digest version extra < <(tr -d '\r' < "$app/MANIFEST")
    expected=v24.24.0
    [[ $app != api ]] || expected=-
    [[ $manifest_commit == "$commit" && $manifest_app == "$app" && $digest =~ ^[0-9a-f]{64}$ && $version == "$expected" && -z $extra ]]
    printf '%s  %s\n' "$digest" "$app/release.tar.gz" | sha256sum -c -
  done
  node_sha=e18f625c59096773a08eabc889e41a9b44a265478ca3ad36441b66f8216dde17
  node_dist=node-v24.24.0-linux-x64
  printf '%s  %s\n' "$node_sha" "$node_dist.tar.xz" | sha256sum -c -
  if [[ $environment == qa ]]; then
    qa_guard
    source ./commerce-qa.sh
    if [[ ! -s history.before ]]; then setup_qa; fi
    verify_target
    [[ ! -L $envfile && $(stat -c '%u:%a' "$envfile") == 0:600 ]]
    # Reject duplicate settings (including case variants) before any write.
    awk -F= '/^[[:space:]]*[A-Za-z_][A-Za-z_0-9]*[[:space:]]*=/ {gsub(/[[:space:]]/, "", $1); if (++seen[tolower($1)] > 1) exit 1}' "$envfile"
    for setting in CommerceTarget=qa DOTNET_ENVIRONMENT=QA ASPNETCORE_ENVIRONMENT=QA Smtp__Enabled=false CustomerEmails__Enabled=false ContactVerification__RequireMobile=false ContactVerification__RequireEmail=false Promotions__EnableIntroductoryCampaigns=false DeliveryPhones__KeyRingPath=/etc/freshmooz-qa/commerce-phone-keys.json; do
      grep -Fxq "$setting" "$envfile"
    done
    grep -Eq '^Razorpay__KeyId=rzp_test_[a-zA-Z0-9]+$' "$envfile"
    grep -Eq '^ConnectionStrings__DefaultConnection=Host=127\.0\.0\.1;Port=55432;Database=freshmooz_qa;Username=freshmooz_qa;Password=[a-f0-9]{64};Maximum Pool Size=6$' "$envfile"
  else
    verify_target
    ! grep -Eiq '^(CommerceTarget|DOTNET_ENVIRONMENT|ASPNETCORE_ENVIRONMENT)=qa$|freshmooz_qa' "$envfile" || exit 1
  fi
  history_sql='SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY 1;'
  before=$(cat history.before)
  initial=()
  recover_commit= recover_digest=
  if [[ -f qa-recover.from ]]; then
    [[ $environment == qa && -n $before ]]
    read -r recover_commit recover_digest extra < qa-recover.from
    [[ $recover_commit =~ ^[0-9a-f]{40}$ && $recover_digest =~ ^[0-9a-f]{64}$ && -z $extra ]]
  fi
  if [[ -z $before || -n $recover_commit ]]; then
    [[ $environment == qa ]] || exit 1
    initial=(--qa-initial)
    for app in api admin storefront; do
      if [[ ! -f $base/commerce-$commit-$app/rollback/activated ]]; then
        case $app in
          api) unit=$api_unit ;;
          admin) unit=$admin_unit ;;
          storefront) unit=$web_unit ;;
        esac
        [[ $(systemctl show -p LoadState --value "$unit") == loaded &&
           $(systemctl show -p ActiveState --value "$unit") == inactive &&
           ! -e /etc/systemd/system/$unit.d/zz-commerce-release.conf ]]
      fi
    done
  fi
  read_history() {
    local present
    present=$("${db[@]}" -At -c "SELECT to_regclass('public.\"__EFMigrationsHistory\"') IS NOT NULL;") || return 1
    if [[ $present == t ]]; then
      local rows
      rows=$("${db[@]}" -At -c "$history_sql") || return 1
      [[ -n $rows ]] || return 1
      printf '%s\n' "$rows"
    else
      [[ $present == f && $environment == qa && -z $before &&
          $("${db[@]}" -At -c "SELECT count(*) FROM pg_tables WHERE schemaname='public';") == 0 ]]
    fi
  }
  history=$(read_history)
  after=$(cat history.after)
  [[ -n $after ]]
  [[ $history == "$before" || $history == "$after" ]] || { echo 'Unexpected target migration history. Review the database before proceeding.' >&2; exit 1; }
  [[ $(grep -Ec '^[[:space:]]*Razorpay__RefundSubmissionEnabled[[:space:]]*=' "$envfile") == 1 ]]
  grep -Fxq 'Razorpay__RefundSubmissionEnabled=false' "$envfile"
  [[ $(grep -Eic '^[[:space:]]*Promotions__EnableIntroductoryCampaigns[[:space:]]*=' "$envfile") == 1 ]]
  grep -Fxq 'Promotions__EnableIntroductoryCampaigns=false' "$envfile"
  service_user=$(systemctl show -p User --value "$api_unit")
  [[ -f $keyring && ! -L $keyring && -n $service_user && $(stat -c '%U:%a' "$keyring") == "$service_user:600" ]]
  if [[ $environment == qa ]]; then
    [[ $service_user == fmq-api ]]
    if [[ ! -f qa-enable-webhook || ! -f $config/nginx.before-webhook ]]; then
      cmp "$config/nginx" /etc/nginx/conf.d/freshmooz-qa.conf
    fi
    [[ $(systemctl show -p User --value "$admin_unit") == fmq-admin && $(systemctl show -p User --value "$web_unit") == fmq-web ]]
    python3 - "$keyring" <<'PY'
import base64, json, sys
try:
    with open(sys.argv[1]) as stream:
        ring = json.load(stream)
    active = ring["activeKeyId"]
    if not active.startswith("qa-") or len(base64.b64decode(ring["keys"][active], validate=True)) != 32:
        raise ValueError()
except Exception:
    sys.exit("Invalid QA phone key ring.")
PY
  fi
  nginx -t
  df -h /opt /var/lib
  # Activation retains one extracted copy plus the archive for each application.
  needed=1073741824
  if [[ $environment == qa ]]; then needed=5368709120; fi
  for app in api admin storefront; do
    stage="$base/commerce-$commit-$app"
    if [[ ! -f $stage/rollback/activated ]]; then
      expanded=$(tar -tzvf "$app/release.tar.gz" | awk '{sum += $3+4096} END {printf "%.0f\n",sum}')
      needed=$((needed + expanded))
    fi
  done
  backup="$backups/commerce-$commit-api"
  if [[ ! -d $backup ]]; then
    db_size=$("${db[@]}" -At -c 'SELECT pg_database_size(current_database());')
    media_size=$(du -sb "$media" | cut -f1)
    needed=$((needed + db_size + media_size))
  fi
  [[ $(df -PB1 /opt | awk 'NR==2 {print $4}') -gt $needed ]] || { echo "Insufficient free space on /opt for the release and backup. Required conservative estimate $needed bytes." >&2; exit 1; }
  approval="deploy $environment $commit $(sha256sum SHA256SUMS | cut -d ' ' -f1)"
  printf 'Confirm the separate encrypted key backup and recovery verification, maintenance window and other writers quiesced. Type exactly:\n%s\n' "$approval"
  IFS= read -r answer
  [[ $answer == "$approval" ]]

  if [[ -n $recover_commit && ! -e $config/current ]]; then
    qa_recover_initial "$recover_commit" "$recover_digest"
  fi
  if [[ $environment == production ]]; then
    qa_root=/opt/freshmooz-qa/releases
    [[ $(cat /etc/freshmooz-qa/current) == "$commit" ]]
    for app in api admin storefront; do
      qs="$qa_root/commerce-$commit-$app"
      trusted_dir "$qs"
      [[ -f $qs/rollback/activated && ! -e $qs/rollback/rolled-back && $(cat "$qs/target") == qa ]]
    done
    cmp api/MANIFEST "$qa_root/commerce-$commit-api/MANIFEST"
    [[ $(sha256sum /opt/freshmooz-qa/api/SmartSofto.Commerce.Api.dll | cut -d ' ' -f1) == $(cat "$qa_root/commerce-$commit-api/rollback/dll-sha256") ]]
    for app in admin storefront; do
      unit=freshmooz-qa-web.service
      [[ $app != admin ]] || unit=freshmooz-qa-admin.service
      [[ $(systemctl show "$unit" -p WorkingDirectory --value) == $(cat "$qa_root/commerce-$commit-$app/rollback/directory") ]]
    done
    acceptance="accept qa $commit $(sha256sum api/release.tar.gz | cut -d ' ' -f1)"
    printf 'Confirm successful tester acceptance and all production approvals. Type exactly:\n%s\n' "$acceptance"
    IFS= read -r answer
    [[ $answer == "$acceptance" ]]
    printf '%s\n' "$acceptance" > "$base/.accepted-qa-$commit"
  else
    install -d -m 0755 "$base/next16-5fb5f74" "$node_root"
  fi
  if [[ ! -e $node_root/$node_dist ]]; then
    extract=$(mktemp -d "$node_root/.node-24.24.0.XXXXXX")
    tar --no-same-owner -xJf "$node_dist.tar.xz" -C "$extract"
    [[ $("$extract/$node_dist/bin/node" --version) == v24.24.0 ]]
    mv -T "$extract/$node_dist" "$node_root/$node_dist"
    rmdir "$extract"
  fi
  node="$node_root/$node_dist/bin/node"
  [[ $("$node" --version) == v24.24.0 ]]
  [[ $(sha256sum "$node" | cut -d ' ' -f1) == $(tar -xJOf "$node_dist.tar.xz" "$node_dist/bin/node" | sha256sum | cut -d ' ' -f1) ]]
  for app in api admin storefront; do
    stage="$base/commerce-$commit-$app"
    if [[ ! -e $stage ]]; then mkdir -m 0700 "$stage"; fi
    [[ ! -L $stage && $(stat -c %u "$stage") == 0 && -z $(find "$stage" -maxdepth 0 -perm /022 -print) ]]
    for file in target commerce-target.sh commerce-production.sh; do
      if [[ ! -e $stage/$file ]]; then install -m 0600 "$file" "$stage/$file"; fi
      cmp "$file" "$stage/$file"
    done
    for file in MANIFEST release.tar.gz; do
      if [[ ! -e $stage/$file ]]; then
        chmod 0600 "$app/$file"
        if [[ ! -e $stage/$file.part ]]; then ln "$app/$file" "$stage/$file.part"; fi
        [[ $stage/$file.part -ef $app/$file ]]
        mv -T "$stage/$file.part" "$stage/$file"
      fi
      cmp "$app/$file" "$stage/$file"
    done
    if [[ -d $stage/rollback && ! -f $stage/rollback/activated || -e $stage/rollback/rolled-back || ( -d $stage/candidate && ! -f $stage/rollback/activated ) ]]; then
      echo "Interrupted activation in $stage. Inspect its candidate, rollback files and service state before rerunning." >&2; exit 1
    fi
  done
  api_stage="$base/commerce-$commit-api"
  if [[ ! -e $api_stage/handoff.sha ]]; then printf '%s\n' "$approval" > "$api_stage/handoff.sha"; fi
  [[ $(cat "$api_stage/handoff.sha") == "$approval" ]]
  if [[ ! -e $api_stage/commerce-cleanup.sh ]]; then install -m 0600 commerce-cleanup.sh "$api_stage/commerce-cleanup.sh"; fi
  cmp commerce-cleanup.sh "$api_stage/commerce-cleanup.sh"
  if [[ $environment == qa ]]; then
    for file in commerce-qa.sh qa-reset.sql; do
      if [[ ! -e $api_stage/$file ]]; then install -m 0600 "$file" "$api_stage/$file"; fi
      cmp "$file" "$api_stage/$file"
    done
    sha256sum qa-reset.sql > "$api_stage/qa-reset.sha"
  fi
  if [[ ! -e $backup ]]; then
    [[ $history == "$before" ]] || { echo 'Missing pre-migration backup.' >&2; exit 1; }
    bash "$operator" prepare api "$commit" "${initial[@]}"
  fi
  (cd "$backup"; sha256sum --strict -c SHA256SUMS; pg_restore --list postgresql.dump >/dev/null; tar -tzf product-media.tar.gz >/dev/null)
  cmp "$backup/commerce-api.env" "$envfile"
  for app in admin storefront; do
    target="$backups/commerce-$commit-$app"
    if [[ ! -e $target ]]; then
      temp=$(mktemp -d "$backups/.commerce-backup.XXXXXX")
      for file in postgresql.dump product-media.tar.gz commerce-api.env SHA256SUMS; do ln "$backup/$file" "$temp/$file"; done
      mv -T "$temp" "$target"
    fi
  done
  if [[ $before != "$after" && ! -f $api_stage/rollback/activated ]]; then
    systemctl stop "$api_unit"
    [[ $(systemctl show -p ActiveState --value "$api_unit") == inactive ]]
    history=$(read_history)
    if [[ $history == "$before" ]]; then
      [[ -s migration.sql ]]
      if grep -Eiq '^[[:space:]]*(START[[:space:]]+TRANSACTION|BEGIN[[:space:]]*;|COMMIT[[:space:]]*;|ROLLBACK[[:space:]]*;)' migration.sql; then
        echo 'Migration SQL must use only the enclosing PostgreSQL transaction.' >&2; exit 1
      fi
      "${db[@]}" --single-transaction -c "SET ROLE $role;" -f - < migration.sql
    fi
    [[ $("${db[@]}" -At -c "$history_sql") == "$after" ]]
  fi
  check_route() {
    [[ $(curl -fsS --max-time 8 --resolve "$1:443:127.0.0.1" -o /dev/null -w '%{http_code}' "https://$1$2") == 200 ]]
  }
  for app in api admin storefront; do
    stage="$base/commerce-$commit-$app"
    if [[ ! -f $stage/rollback/activated ]]; then
      mode=()
      if [[ $app == api && $before != "$after" ]]; then mode=(--api-stopped); fi
      if ((${#initial[@]})); then mode=("--qa-initial"); fi
      bash "$operator" activate "$app" "$commit" "${mode[@]}"
    fi
    case "$app" in
      api)
        check_route "$api_host" /health/ready
        [[ $(sha256sum "$api/SmartSofto.Commerce.Api.dll" | cut -d ' ' -f1) == $(cat "$stage/rollback/dll-sha256") ]]
        pid=$(systemctl show -p MainPID --value "$api_unit")
        grep -zFxq 'Razorpay__RefundSubmissionEnabled=false' "/proc/$pid/environ"
        grep -zFxq 'Promotions__EnableIntroductoryCampaigns=false' "/proc/$pid/environ"
        if [[ $environment == qa ]]; then
          for setting in CommerceTarget=qa DOTNET_ENVIRONMENT=QA ASPNETCORE_ENVIRONMENT=QA Smtp__Enabled=false CustomerEmails__Enabled=false; do
            grep -zFxq "$setting" "/proc/$pid/environ"
          done
          grep -zEq '^Razorpay__KeyId=rzp_test_' "/proc/$pid/environ"
        fi
        ;;
      admin|storefront)
        [[ $app != admin ]] || check_route "$admin_host" /login
        [[ $app != storefront ]] || check_route "$web_host" /
        unit=$web_unit
        [[ $app != admin ]] || unit=$admin_unit
        pid=$(systemctl show -p MainPID --value "$unit")
        [[ $(readlink -f "/proc/$pid/cwd") == $(cat "$stage/rollback/directory") && $(readlink -f "/proc/$pid/exe") == "$node" ]]
        ;;
    esac
  done
  if [[ $environment == qa ]]; then
    if [[ -f qa-enable-webhook ]]; then qa_enable_webhook; fi
    systemctl enable "${units[@]}"
    if [[ -f $config/bootstrap.env ]]; then
      mv -T "$config/bootstrap.env" "$config/tester-credentials"
      echo "Initial QA credentials are in the root-only $config/tester-credentials. Transfer securely, rotate and remove the file."
    fi
    printf '%s\n' "$commit" > "$config/current"
    systemctl show freshmoozqa.slice -p MemoryCurrent -p TasksCurrent -p CPUUsageNSec
    capacity
  fi
  echo "$environment release $commit is healthy."
  if ((${#initial[@]})); then
    echo 'Initial QA install has no prior rollback target. Keep the backup and skip cleanup.'
  else
    if ! bash "$api_stage/commerce-cleanup.sh" "$commit" --plan; then
      echo 'Cleanup planning blocked. Preserve all artifacts and backups and inspect rollback state.' >&2
      exit 1
    fi
    echo "After acceptance run: COMMERCE_TARGET=$environment bash $api_stage/commerce-cleanup.sh $commit"
  fi
  exit 0
fi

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
