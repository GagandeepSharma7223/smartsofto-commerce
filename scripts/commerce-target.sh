#!/usr/bin/env bash
# Sourced only from a verified handoff, its rollback stage or a reviewed checkout.
environment=${COMMERCE_TARGET:?Set COMMERCE_TARGET to qa or production}
helper=$(dirname -- "${BASH_SOURCE[0]}")
if [[ -f $helper/target && $(cat "$helper/target") != "$environment" ]]; then
  echo 'Operator files belong to a different environment.' >&2; exit 1
fi
case $environment in
  production)
    root=/opt/smartsofto config=/etc/smartsofto data=/var/lib/freshmooz
    database=smartsofto_commerce role=smartsofto dbuser=postgres socket=/var/run/postgresql dbport=5432
    api_unit=smartsofto-commerce-api.service admin_unit=freshmooz-admin.service web_unit=freshmooz-web.service
    api_host=api.smartsofto.com admin_host=admin.freshmooz.com web_host=freshmooz.com
    admin_port=3001 web_port=3000
    ;;
  qa)
    root=/opt/freshmooz-qa config=/etc/freshmooz-qa data=/var/lib/freshmooz-qa
    database=freshmooz_qa role=freshmooz_qa dbuser=fmq-db socket=/run/freshmooz-qa-db dbport=55432
    api_unit=freshmooz-qa-api.service admin_unit=freshmooz-qa-admin.service web_unit=freshmooz-qa-web.service
    api_host=qa-api.smartsofto.com admin_host=qa-admin.freshmooz.com web_host=qa.freshmooz.com
    admin_port=3101 web_port=3100
    ;;
  *) echo 'Unknown deployment target.' >&2; exit 2 ;;
esac
api=$root/api base=$root/releases backups=$root/api-backups
media=$data/product-media envfile=$config/commerce-api.env keyring=$config/commerce-phone-keys.json
marker=$config/commerce-environment
node_root=$base/next16-5fb5f74/node24
node=$node_root/node-v24.24.0-linux-x64/bin/node
units=("$api_unit" "$admin_unit" "$web_unit")
pg=(runuser -u "$dbuser" --)
pgargs=(-w -h "$socket" -p "$dbport" -U "$dbuser")
db=("${pg[@]}" psql -X "${pgargs[@]}" -d "$database" -v ON_ERROR_STOP=1)

trusted_dir() {
  [[ -d $1 && $(realpath -e "$1") == "$1" && $(stat -c %u "$1") == 0 && -z $(find "$1" -maxdepth 0 -perm /022 -print) ]]
}
verify_target() {
  local directory
  for directory in "$root" "$config" "$base" "$backups"; do
    trusted_dir "$directory" || { echo "Unexpected deployment root $directory" >&2; exit 1; }
  done
  [[ -f $marker && ! -L $marker && $(stat -c '%u:%a' "$marker") == 0:644 && $(cat "$marker") == "$environment" ]] ||
    { echo 'Deployment target mismatch.' >&2; exit 1; }
  [[ $(realpath -e "$media") == "$media" && -f $envfile && ! -L $envfile ]]
  if [[ $environment == qa ]]; then
    trusted_dir "$data"
    [[ $("${db[@]}" -Atc "SELECT current_database(),current_user,current_setting('data_directory'),current_setting('port')") == 'freshmooz_qa|fmq-db|/var/lib/freshmooz-qa/pgdata|55432' ]]
  fi
}

# Read-only live checks. A QA operation must never restart a production unit.
production_snapshot() {
  local service pid endpoint
  for service in smartsofto-commerce-api.service freshmooz-admin.service freshmooz-web.service; do
    systemctl is-active --quiet "$service" || return 1
    pid=$(systemctl show -p MainPID --value "$service") || return 1
    [[ $pid =~ ^[1-9][0-9]*$ ]] || return 1
    printf '%s=%s\n' "$service" "$pid"
  done
  for endpoint in api.smartsofto.com/health/ready admin.freshmooz.com/login freshmooz.com/; do
    [[ $(curl -fsS --max-time 10 --resolve "${endpoint%%/*}:443:127.0.0.1" -o /dev/null -w '%{http_code}' "https://$endpoint") == 200 ]] || return 1
  done
}
qa_guard_end() {
  local rc=$? after
  trap - EXIT
  if ! after=$(production_snapshot) || [[ $after != "$production_before" ]]; then
    echo 'STOP: production health or process identity changed. Investigate without restarting production.' >&2
    exit 1
  fi
  echo 'Production health and PIDs unchanged.'
  exit "$rc"
}
qa_guard() {
  production_before=$(production_snapshot)
  trap qa_guard_end EXIT
}
capacity() {
  local available used=0
  available=$(awk '/^MemAvailable:/ {print $2}' /proc/meminfo)
  if [[ -r /sys/fs/cgroup/freshmoozqa.slice/memory.current ]]; then
    read -r used < /sys/fs/cgroup/freshmoozqa.slice/memory.current
  fi
  free -m
  df -h /opt /var/lib /home
  df -i /opt /var/lib /home
  cat /proc/loadavg
  if [[ -r /sys/fs/cgroup/freshmoozqa.slice/memory.events ]]; then
    cat /sys/fs/cgroup/freshmoozqa.slice/memory.events
  fi
  if [[ $environment == qa ]]; then
    [[ -f /sys/fs/cgroup/cgroup.controllers && $available =~ ^[0-9]+$ && $used =~ ^[0-9]+$ ]]
    ((available + used/1024 >= 960*1024 && available >= 256*1024)) ||
      { echo 'Insufficient available memory for QA plus the production reserve.' >&2; return 1; }
    [[ $(df -PB1 /var/lib | awk 'NR==2 {print $4}') -gt 5368709120 ]]
  fi
}
