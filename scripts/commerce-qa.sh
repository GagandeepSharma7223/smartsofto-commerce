#!/usr/bin/env bash
# Sourced by the verified coordinator. No provisioning on import.
# Keep the QA certificate, ACME account, logs and renewal configuration separate.
qa_certbot() {
  "$certbot" "$@" --config "$config/acme.ini" --config-dir "$config/letsencrypt" \
    --work-dir "$data/acme-work" --logs-dir "$data/acme-logs" --non-interactive --no-directory-hooks
}

qa_dns() {
  python3 - "$web_host" "$admin_host" "$api_host" <<'PY'
import socket
import sys

for name in sys.argv[1:]:
    try:
        addresses = {entry[4][0] for entry in socket.getaddrinfo(name, 80, type=socket.SOCK_STREAM)}
    except socket.gaierror as error:
        sys.exit(f"QA DNS lookup failed for {name}: {error}")
    if addresses != {"178.128.235.178"}:
        sys.exit(f"QA DNS for {name} must resolve only to 178.128.235.178, got {sorted(addresses)}")
    print(f"{name} resolves to 178.128.235.178")
PY
}

# Only this vhost answers HTTP challenges. All application traffic uses the TLS vhosts.
qa_acme_nginx() {
  cat <<EOF
server {
    listen 80;
    server_name $web_host $admin_host $api_host;
    access_log off;
    location ^~ /.well-known/acme-challenge/ {
        allow all;
        auth_basic off;
        default_type text/plain;
        root $data/acme;
        try_files \$uri =404;
    }
    location / { return 404; }
}
EOF
}

qa_check_certificate() {
  local certificate="$config/letsencrypt/live/$web_host/fullchain.pem" host
  [[ -s $certificate && -s $config/letsencrypt/live/$web_host/privkey.pem ]] || return 1
  openssl x509 -in "$certificate" -noout -checkend 86400 || return 1
  for host in "$web_host" "$admin_host" "$api_host"; do
    openssl x509 -in "$certificate" -noout -checkhost "$host" |
      grep -Fx "Hostname $host does match certificate" || return 1
  done
}

qa_https() {
  local certbot probe host actual renewal="$config/letsencrypt/renewal/$web_host.conf"
  local timer=freshmooz-qa-certbot.timer
  certbot=$(command -v certbot)
  [[ $certbot == /* && -x $certbot ]]
  install -d -m 0755 "$data/acme" "$data/acme/.well-known" "$data/acme/.well-known/acme-challenge"
  install -d -m 0700 "$config/letsencrypt" "$data/acme-work" "$data/acme-logs"
  if [[ ! -e $config/acme.ini ]]; then install -m 0600 /dev/null "$config/acme.ini"; fi
  qa_acme_nginx > "$config/nginx-acme"
  qa_proxy "$config/nginx-acme" /etc/nginx/conf.d/freshmooz-qa-acme.conf

  probe=$(mktemp "$data/acme/.well-known/acme-challenge/qa-probe.XXXXXXXX")
  printf '%s' "${probe##*/}" > "$probe"
  chmod 0644 "$probe"
  for host in "$web_host" "$admin_host" "$api_host"; do
    if ! actual=$(curl --noproxy '*' --fail --silent --show-error --max-time 10 \
        --resolve "$host:80:178.128.235.178" "http://$host/.well-known/acme-challenge/${probe##*/}") ||
        [[ $actual != "${probe##*/}" ]]; then
      rm -- "$probe"
      echo "HTTP-01 challenge path failed for $host. Check port 80 and QA vhost routing." >&2
      return 1
    fi
  done
  rm -- "$probe"

  if [[ ! -f $renewal ]]; then
    local email
    read -r -p 'Email for the dedicated QA ACME account: ' email
    [[ $email =~ ^[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}$ ]]
    qa_certbot certonly --webroot -w "$data/acme" --agree-tos --email "$email" \
      --cert-name "$web_host" -d "$web_host" -d "$admin_host" -d "$api_host"
  elif ! qa_check_certificate; then
    qa_certbot renew --cert-name "$web_host"
  fi
  qa_check_certificate
  if [[ ! -f $config/acme-verified ]]; then
    qa_certbot renew --cert-name "$web_host" --dry-run
    install -m 0600 /dev/null "$config/acme-verified"
  fi

  # Install a timer for the isolated lineage only. Certbot's production timer remains independent.
  qa_install_unit freshmooz-qa-certbot.service <<EOF
[Unit]
Description=Renew the dedicated FreshMooz QA certificate
[Service]
Type=oneshot
ExecStart=$certbot renew --cert-name $web_host --config $config/acme.ini --config-dir $config/letsencrypt --work-dir $data/acme-work --logs-dir $data/acme-logs --non-interactive --no-directory-hooks --deploy-hook "$config/acme-reload"
EOF
  qa_install_unit "$timer" <<'EOF'
[Unit]
Description=Check FreshMooz QA certificate renewal twice daily
[Timer]
OnCalendar=*-*-* 03,15:00:00
RandomizedDelaySec=30m
Persistent=true
[Install]
WantedBy=timers.target
EOF
  cat > "$config/acme-reload" <<'EOF'
#!/bin/sh
set -eu
test "$RENEWED_LINEAGE" = /etc/freshmooz-qa/letsencrypt/live/qa.freshmooz.com
nginx -t
systemctl reload nginx
EOF
  chmod 0700 "$config/acme-reload"
  systemctl daemon-reload
  systemctl enable --now "$timer"
  systemctl is-active --quiet "$timer"
}

qa_install_unit() {
  local unit="/etc/systemd/system/$1" tmp
  tmp=$(mktemp "$config/.unit.XXXXXXXX")
  cat > "$tmp"
  if [[ -e $unit || -L $unit ]]; then
    [[ ! -L $unit ]] && cmp "$tmp" "$unit" || return 1
  else
    install -m 0644 "$tmp" "$unit" || return 1
  fi
  rm -- "$tmp"
}

qa_webhook_location() {
  cat <<'EOF'
    location = /api/checkout/razorpay/webhook {
        if ($request_method != POST) { return 405; }
        if ($http_x_razorpay_signature = "") { return 403; }
        allow all;
        client_max_body_size 1m;
        proxy_pass http://127.0.0.1:6079/api/checkout/razorpay/webhook;
    }
EOF
}

# Runs only under the QA root cutover lock after the new API is healthy.
qa_enable_webhook() {
  local site=/etc/nginx/conf.d/freshmooz-qa.conf saved="$config/nginx.before-webhook"
  local pending="$config/nginx.with-webhook" rendered staged
  [[ $environment == qa && -f $site && ! -L $site ]]
  grep -Eq '^Razorpay__WebhookSecret=[a-zA-Z0-9_+=./-]{16,128}$' "$envfile"
  if [[ ! -e $saved ]]; then
    cmp -s "$config/nginx" "$site"
    if grep -Fq 'location = /api/checkout/razorpay/webhook {' "$site"; then return; fi
    install -m 0600 "$site" "$saved"
  fi
  rendered=$(mktemp "$config/.webhook.XXXXXXXX")
  awk -v marker="    location /product-media/ { alias $media/published/; disable_symlinks on; }" '
    $0 == marker { matched++; print; while ((getline entry < "/dev/fd/3") > 0) print entry; next }
    { print }
    END { if (matched != 1) exit 1 }
  ' "$saved" 3< <(qa_webhook_location) > "$rendered"
  if [[ ! -e $pending ]]; then mv -T "$rendered" "$pending"; else cmp "$rendered" "$pending"; rm -- "$rendered"; fi
  for rendered in "$config/nginx" "$site"; do
    [[ -f $rendered && ! -L $rendered ]]
    cmp -s "$saved" "$rendered" || cmp -s "$pending" "$rendered"
  done
  staged=$(mktemp /etc/nginx/conf.d/.freshmooz-qa-webhook.XXXXXXXX)
  cat "$pending" > "$staged"
  mv -T "$staged" "$site"
  if ! nginx -t || ! systemctl reload nginx || [[ $(production_snapshot) != "$production_before" ]]; then
    install -m 0600 "$saved" "$site"
    nginx -t && systemctl reload nginx
    return 1
  fi
  staged=$(mktemp "$config/.nginx.XXXXXXXX")
  cat "$pending" > "$staged"
  mv -T "$staged" "$config/nginx"
  echo 'QA Razorpay webhook route enabled. Browser allowlist is unchanged.'
}

qa_nginx() {
  local address host port sibling
  for host in "$api_host" "$admin_host" "$web_host"; do
    case $host in
      "$api_host") port=6079 ;;
      "$admin_host") port=$admin_port ;;
      "$web_host") port=$web_port ;;
    esac
    cat <<EOF
server {
    listen 443 ssl;
    server_name $host;
    ssl_certificate $config/letsencrypt/live/$web_host/fullchain.pem;
    ssl_certificate_key $config/letsencrypt/live/$web_host/privkey.pem;
EOF
    # A browser can reuse one TLS connection across the QA certificate's names.
    # Reject the misdirected request before proxying so it can retry with fresh SNI.
    for sibling in "$api_host" "$admin_host" "$web_host"; do
      if [[ $sibling != "$host" ]]; then
        echo "    if (\$ssl_server_name = \"$sibling\") { return 421; }"
      fi
    done
    cat <<EOF
    if (\$ssl_server_name != "$host") { return 403; }
    access_log off;
    add_header X-Robots-Tag "noindex, nofollow, noarchive" always;
    client_max_body_size 26m;
    allow 127.0.0.1;
EOF
    for address in "$@"; do echo "    allow $address;"; done
    cat <<EOF
    deny all;
    proxy_set_header Host $host;
    proxy_set_header X-Forwarded-For \$remote_addr;
    proxy_set_header X-Forwarded-Proto https;
    location / { proxy_pass http://127.0.0.1:$port; }
EOF
    if [[ $host == "$api_host" ]]; then
      echo "    location /product-media/ { alias $media/published/; disable_symlinks on; }"
      if [[ $webhook == yes ]]; then
        qa_webhook_location
      fi
    fi
    echo '}'
  done
}

qa_units() {
  local service user
  cat > "$1/freshmoozqa.slice" <<'EOF'
[Slice]
MemoryAccounting=yes
CPUQuota=35%
CPUWeight=10
IOWeight=10
MemoryHigh=576M
MemoryMax=704M
TasksMax=192
EOF
  for service in db api admin web; do
    user=fmq-$service
    cat > "$1/freshmooz-qa-$service.service" <<EOF
[Unit]
After=network.target
[Service]
User=$user
Group=$user
Slice=freshmoozqa.slice
Nice=10
OOMScoreAdjust=700
Restart=on-failure
RestartSec=10
NoNewPrivileges=true
PrivateTmp=true
ProtectHome=true
ProtectSystem=strict
InaccessiblePaths=-/opt/smartsofto -/etc/smartsofto -/var/lib/freshmooz -/var/lib/postgresql -/run/postgresql
Environment=TZ=Asia/Kolkata
[Install]
WantedBy=multi-user.target
EOF
    case $service in
      db)
        cat >> "$1/freshmooz-qa-db.service" <<EOF
[Service]
Type=notify
RuntimeDirectory=freshmooz-qa-db
RuntimeDirectoryMode=0700
ReadWritePaths=$data/pgdata
ExecStart=$pgbin/postgres -D $data/pgdata -k $socket -h 127.0.0.1 -p $dbport -c shared_buffers=32MB -c work_mem=1MB -c max_connections=14 -c max_parallel_workers=0 -c max_wal_size=256MB -c jit=off
EOF
        ;;
      api)
        cat >> "$1/$api_unit" <<EOF
[Unit]
After=freshmooz-qa-db.service
Requires=freshmooz-qa-db.service
[Service]
EnvironmentFile=$envfile
EnvironmentFile=-$config/bootstrap.env
Environment=DOTNET_PROCESSOR_COUNT=1 DOTNET_GCHeapHardLimit=0x9000000 HOME=$data/home
WorkingDirectory=$api
ReadWritePaths=$media $data/home
ExecStart=$api/SmartSofto.Commerce.Api
EOF
        ;;
      *)
        cat >> "$1/freshmooz-qa-$service.service" <<EOF
[Unit]
After=$api_unit
[Service]
Environment=NODE_OPTIONS=--max-old-space-size=112 NEXT_TELEMETRY_DISABLED=1
BindReadOnlyPaths=$config/hosts:/etc/hosts
ExecStart=/usr/bin/false
EOF
        ;;
    esac
  done
}

qa_input() {
  local value
  read -rs -p "$2: " value
  echo
  [[ $value =~ $3 ]] || { echo "Invalid $2" >&2; return 1; }
  printf -v "$1" '%s' "$value"
}

qa_environment() {
  local key secret hook webhook addresses
  local -a testers
  read -r -p 'Approved individual tester public IPv4 addresses (space separated): ' addresses
  read -ra testers <<< "$addresses"
  python3 - "${testers[@]}" <<'PY'
import ipaddress, sys
if len(sys.argv) < 2 or not all(ipaddress.IPv4Address(ip).is_global for ip in sys.argv[1:]):
    sys.exit("Specify individual public IPv4 addresses.")
PY
  read -r -p 'Authorize public signed Razorpay test webhook POST only? [yes/no] ' webhook
  [[ $webhook == yes || $webhook == no ]]
  qa_input key 'QA Razorpay test key ID' '^rzp_test_[[:alnum:]]+$'
  qa_input secret 'QA Razorpay test secret' '^[a-zA-Z0-9_+=./-]{12,128}$'
  if [[ $webhook == yes ]]; then
    qa_input hook 'Dedicated QA webhook secret configured in Razorpay test mode' '^[a-zA-Z0-9_+=./-]{16,128}$'
  else
    hook=$(openssl rand -hex 32)
  fi
  local tmp
  tmp=$(mktemp -d "$config/.input.XXXXXXXX")
  qa_nginx "${testers[@]}" > "$tmp/nginx"
  qa_bootstrap_credentials "$tmp/bootstrap.env"
  printf '{"activeKeyId":"qa-1","keys":{"qa-1":"%s"}}\n' "$(openssl rand -base64 32)" > "$tmp/key"
  cat > "$tmp/env" <<EOF
CommerceTarget=qa
DOTNET_ENVIRONMENT=QA
ASPNETCORE_ENVIRONMENT=QA
ASPNETCORE_URLS=http://127.0.0.1:6079
ConnectionStrings__DefaultConnection=Host=127.0.0.1;Port=55432;Database=freshmooz_qa;Username=freshmooz_qa;Password=$(openssl rand -hex 32);Maximum Pool Size=6
JwtSettings__Issuer=freshmooz-qa
JwtSettings__Audience=freshmooz-qa
JwtSettings__SecretKey=$(openssl rand -base64 32)
DeliveryPhones__KeyRingPath=$keyring
ContactVerification__HashKeyBase64=$(openssl rand -base64 32)
ContactVerification__RequireMobile=false
ContactVerification__RequireEmail=false
Promotions__EnableIntroductoryCampaigns=false
Razorpay__KeyId=$key
Razorpay__KeySecret=$secret
Razorpay__WebhookSecret=$hook
Razorpay__RefundSubmissionEnabled=false
Smtp__Enabled=false
CustomerEmails__Enabled=false
StorefrontBaseUrl=https://$web_host
StaffRecoveryBaseUrl=https://$admin_host
Support__AdminOrigin=https://$admin_host
ProductMedia__RootPath=$media
ProductMedia__PublicBaseUrl=https://$api_host/product-media
EOF
  grep -Eq 'Password=[a-f0-9]{64};' "$tmp/env"
  [[ $(grep -Ec 'Base64=.{44}$|SecretKey=.{44}$' "$tmp/env") == 2 ]]
  chown fmq-api:fmq-api "$tmp/key"
  mv -T "$tmp" "$config/bootstrap-pending"
}

qa_publish_environment() {
  local pending="$config/bootstrap-pending" entry source destination
  for entry in nginx bootstrap.env key env; do
    source="$pending/$entry"
    case $entry in
      key) destination=$keyring ;;
      env) destination=$envfile ;;
      *) destination="$config/$entry" ;;
    esac
    if [[ -e $destination || -L $destination ]]; then
      [[ ! -L $destination ]] && cmp -s "$source" "$destination" || return 1
    else
      # Source and destination are in the same private QA configuration directory.
      ln -- "$source" "$destination"
    fi
  done
  local published
  published=$(mktemp -d "$config/.published.XXXXXXXX")
  mv -T "$pending" "$published"
  rm -- "$published/nginx" "$published/bootstrap.env" "$published/key" "$published/env"
  rmdir "$published"
}

qa_proxy() {
  local rendered=$1 site=$2 dump host_pattern after staged
  host_pattern="(${api_host//./\\.}|${admin_host//./\\.}|${web_host//./\\.})"
  if [[ -e $site || -L $site ]]; then
    [[ ! -L $site ]] && cmp -s "$rendered" "$site" || { echo "Unexpected QA Nginx include: $site" >&2; return 1; }
  else
    staged=$(mktemp /etc/nginx/conf.d/.freshmooz-qa.XXXXXXXX)
    cat "$rendered" > "$staged"
    mv -T "$staged" "$site"
  fi
  # Match diagnostics from the config test only. The dump verifies this file is included.
  if ! nginx -t || ! dump=$(nginx -T 2>&1) ||
     ! grep -Fq "# configuration file $site:" <<< "$dump" ||
     grep -Ei "conflicting server name.*${host_pattern}" <<< "$dump" ||
     ! systemctl reload nginx; then
    mv -T "$site" "$config/rejected-${site##*/}"
    echo 'QA include excluded. Inspect the Nginx configuration before retrying.' >&2
    return 1
  fi
  if ! after=$(production_snapshot) || [[ $production_before != "$after" ]]; then
    mv -T "$site" "$config/rejected-${site##*/}"
    nginx -t && systemctl reload nginx
    return 1
  fi
}

qa_matches_archive() {
  local directory=$1 archive=$2 member actual expected
  trusted_dir "$directory" || return 1
  for member in SmartSofto.Commerce.Api SmartSofto.Commerce.Api.dll; do
    [[ -f $directory/$member && ! -L $directory/$member ]] || return 1
    actual=$(sha256sum "$directory/$member" | cut -d ' ' -f1) || return 1
    expected=$(tar -xOzf "$archive" "./$member" | sha256sum | cut -d ' ' -f1) || return 1
    [[ $actual == "$expected" ]] || return 1
  done
}

# Recover the one interrupted first install named in the verified replacement handoff.
# Both moves are on the QA release filesystem and either intermediate state is resumable.
qa_recover_initial() {
  local old=$1 old_digest=$2 old_handoff old_stage parked placeholder service file
  [[ $environment == qa && $old != "$commit" && $old =~ ^[a-f0-9]{40}$ && $old_digest =~ ^[a-f0-9]{64}$ ]]
  [[ $(cat "$config/installed") == "$old" && ! -e $config/current ]]
  old_handoff="$base/.commerce-handoff.$old_digest"
  old_stage="$base/commerce-$old-api"
  parked="$old_stage/interrupted-api"
  placeholder="$old_stage/rollback/api"

  for file in "$old_handoff" "$old_stage" "$old_stage/rollback" "$backups/commerce-$old-api"; do trusted_dir "$file"; done
  [[ $(cat "$old_handoff/target") == qa && ! -s $old_handoff/history.before &&
     $(sha256sum "$old_handoff/SHA256SUMS" | cut -d ' ' -f1) == "$old_digest" &&
     ! -e $old_stage/rollback/activated && ! -e $old_stage/rollback/rolled-back ]]
  (cd "$old_handoff"; sha256sum --strict -c --status SHA256SUMS)
  cmp "$old_handoff/api/MANIFEST" "$old_stage/MANIFEST"
  [[ $(cut -d ' ' -f 1-2 "$old_stage/MANIFEST") == "$old api" ]]
  [[ $(cat "$old_handoff/history.after") == "$before" ]]
  (cd "$backups/commerce-$old-api"; sha256sum --strict -c --status SHA256SUMS;
    pg_restore --list postgresql.dump >/dev/null; tar -tzf product-media.tar.gz >/dev/null)

  if [[ ! -e $parked && ! -L $parked ]]; then
    for service in "${units[@]}"; do
      [[ $(systemctl show -p ActiveState --value "$service") == inactive &&
         $(systemctl show -p MainPID --value "$service") == 0 ]]
    done
    trusted_dir "$placeholder"
    [[ -s $placeholder/appsettings.json && ! -L $placeholder/appsettings.json && ! -e $placeholder/SmartSofto.Commerce.Api ]]
    qa_matches_archive "$api" "$old_handoff/api/release.tar.gz"
    [[ $(stat -c %d "$api") == "$(stat -c %d "$placeholder")" ]]
    mv -T "$api" "$parked"
  fi
  qa_matches_archive "$parked" "$old_handoff/api/release.tar.gz"
  if [[ ! -e $api && ! -L $api ]]; then
    [[ $(systemctl show -p ActiveState --value "$api_unit") == inactive ]]
    trusted_dir "$placeholder"
    [[ -s $placeholder/appsettings.json && ! -L $placeholder/appsettings.json && ! -e $placeholder/SmartSofto.Commerce.Api ]]
    mv -T "$placeholder" "$api"
  else
    [[ ! -e $placeholder ]]
  fi
  echo "Verified prior QA handoff and retained interrupted API at $parked."
}

setup_qa() {
  [[ $environment == qa && $root == /opt/freshmooz-qa && $data == /var/lib/freshmooz-qa && $config == /etc/freshmooz-qa ]]
  local version pgbin file answer service user directory tmp admin dbpass taken
  [[ $(uname -m) == x86_64 ]]
  for file in python3 openssl nginx ss useradd pg_dump pg_restore psql certbot curl; do
    command -v "$file" >/dev/null || { echo "Required executable is unavailable: $file" >&2; return 1; }
  done
  qa_dns
  version=$(runuser -u postgres -- psql -X -w -h /var/run/postgresql -p 5432 -U postgres -d postgres -Atc 'SHOW server_version_num')
  [[ $version =~ ^[0-9]{6}$ && $version -ge 150000 ]]
  pgbin=/usr/lib/postgresql/$((version/10000))/bin
  [[ -x $pgbin/initdb && -x $pgbin/postgres ]]
  nginx -t
  for directory in "$config" "$data"; do
    if [[ -e $directory || -L $directory ]]; then trusted_dir "$directory"; fi
  done
  if [[ -f $config/installed ]]; then
    [[ $(cat "$config/installed") == "$commit" ]]
    cmp "$config/nginx" /etc/nginx/conf.d/freshmooz-qa.conf
    qa_check_certificate
    systemctl is-active --quiet freshmooz-qa-certbot.timer
    return
  fi
  if [[ ! -f $config/installing ]]; then
    [[ ! -e $config && ! -e $data && ! -e $api && ! -e /etc/nginx/conf.d/freshmooz-qa.conf && ! -L /etc/nginx/conf.d/freshmooz-qa.conf ]]
    for service in db api admin web; do
      if getent passwd "fmq-$service" >/dev/null || getent group "fmq-$service" >/dev/null; then return 1; fi
      [[ $(systemctl show -p LoadState --value "freshmooz-qa-$service.service") == not-found ]]
    done
    [[ ! -e /etc/systemd/system/freshmoozqa.slice ]]
    for file in /etc/nginx/conf.d/freshmooz-qa-acme.conf /etc/systemd/system/freshmooz-qa-certbot.{service,timer}; do
      [[ ! -e $file && ! -L $file ]]
    done
    taken=$(ss -H -ltn 'sport = :3100 or sport = :3101 or sport = :6079 or sport = :55432')
    [[ -z $taken ]] || { echo 'QA port already in use.' >&2; return 1; }
  else
    [[ $(cat "$config/installing") == "$commit" ]]
  fi
  printf 'Create or resume isolated QA resources, database and validated Nginx configuration. Type exactly:\nsetup qa %s\n' "$commit"
  IFS= read -r answer
  [[ $answer == "setup qa $commit" ]]
  if [[ ! -d $config ]]; then
    tmp=$(mktemp -d /etc/.freshmooz-qa.XXXXXXXX)
    echo "$commit" > "$tmp/installing"
    chmod 0711 "$tmp"
    mv -T "$tmp" "$config"
  fi
  echo qa > "$marker"
  chmod 0644 "$marker"
  for service in db api admin web; do
    user=fmq-$service
    if ! getent passwd "$user" >/dev/null; then
      useradd --system --user-group --no-create-home --home-dir /nonexistent --shell /usr/sbin/nologin "$user"
    fi
    [[ $(id -u "$user") != 0 && $(id -gn "$user") == "$user" && $(getent passwd "$user" | cut -d: -f7) == /usr/sbin/nologin ]]
  done
  install -d -m 0755 "$data" "$api"
  install -d -m 0700 "$backups"
  install -d -m 0700 -o fmq-db -g fmq-db "$data/pgdata"
  install -d -m 0700 -o fmq-api -g fmq-api "$data/home"
  install -d -m 0755 -o fmq-api -g fmq-api "$media"
  [[ ! -e $api/SmartSofto.Commerce.Api ]]
  echo '{}' > "$api/appsettings.json"
  chmod 0644 "$api/appsettings.json"
  if [[ ! -e $envfile && ! -d $config/bootstrap-pending ]]; then qa_environment; fi
  if [[ -d $config/bootstrap-pending ]]; then qa_publish_environment; fi
  qa_https
  [[ -s $keyring && -s $config/bootstrap.env && -s $config/nginx ]]
  printf '127.0.0.1 localhost %s %s %s\n::1 localhost\n' "$api_host" "$admin_host" "$web_host" > "$config/hosts"
  chmod 0644 "$config/hosts"
  if [[ ! -s $data/pgdata/PG_VERSION ]]; then
    (cd /; runuser -u fmq-db -- "$pgbin/initdb" -D "$data/pgdata" --auth-local=peer --auth-host=scram-sha-256 --encoding=UTF8 --locale=C.UTF-8)
  fi
  tmp=$(mktemp -d "$config/.units.XXXXXXXX")
  qa_units "$tmp"
  for file in "$tmp"/*; do
    if [[ -e /etc/systemd/system/${file##*/} ]]; then
      cmp "$file" "/etc/systemd/system/${file##*/}"
    else
      install -m 0644 "$file" /etc/systemd/system/
    fi
  done
  systemctl daemon-reload
  systemctl enable --now freshmooz-qa-db.service
  admin=("${pg[@]}" "$pgbin/psql" -X "${pgargs[@]}" -d postgres -v ON_ERROR_STOP=1)
  [[ $("${admin[@]}" -Atc 'SHOW data_directory') == "$data/pgdata" ]]
  if [[ $("${admin[@]}" -Atc "SELECT count(*) FROM pg_roles WHERE rolname='freshmooz_qa'") == 0 ]]; then
    dbpass=$(sed -n 's/^ConnectionStrings__DefaultConnection=.*;Password=\([0-9a-f]\{64\}\);Maximum Pool Size=6$/\1/p' "$envfile")
    [[ ${#dbpass} == 64 ]]
    # The password travels on stdin. Suppress statement logging for this session only.
    {
      printf 'SET log_statement = none; SET log_min_error_statement = panic;\n'
      printf "CREATE ROLE freshmooz_qa LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE CONNECTION LIMIT 8 PASSWORD '%s';\n" "$dbpass"
    } | "${admin[@]}" -q
  fi
  if [[ $("${admin[@]}" -Atc "SELECT count(*) FROM pg_database WHERE datname='freshmooz_qa'") == 0 ]]; then
    "${admin[@]}" -c 'CREATE DATABASE freshmooz_qa OWNER freshmooz_qa'
  fi
  qa_proxy "$config/nginx" /etc/nginx/conf.d/freshmooz-qa.conf
  mv -T "$config/installing" "$config/installed"
}

qa_bootstrap_credentials() {
  local admin_password customer_password
  admin_password="Qa!1$(openssl rand -hex 24)"
  customer_password="Qa!1$(openssl rand -hex 24)"
  [[ $admin_password =~ ^Qa!1[0-9a-f]{48}$ && $customer_password =~ ^Qa!1[0-9a-f]{48}$ ]]
  printf 'BootstrapAdmin__Password=%s\nBootstrapQaCustomer__Password=%s\n' "$admin_password" "$customer_password" > "$1"
}
