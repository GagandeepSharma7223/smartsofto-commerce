#!/usr/bin/env bash
# Sourced by the verified coordinator. No provisioning on import.
qa_nginx() {
  local address host port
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
    ssl_certificate /etc/letsencrypt/live/qa.freshmooz.com/fullchain.pem;
    ssl_certificate_key /etc/letsencrypt/live/qa.freshmooz.com/privkey.pem;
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
        cat <<'EOF'
    location = /api/checkout/razorpay/webhook {
        if ($request_method != POST) { return 405; }
        if ($http_x_razorpay_signature = "") { return 403; }
        allow all;
        client_max_body_size 1m;
        proxy_pass http://127.0.0.1:6079/api/checkout/razorpay/webhook;
    }
EOF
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
  qa_input hook 'Dedicated QA webhook secret' '^[a-zA-Z0-9_+=./-]{16,128}$'
  local tmp
  tmp=$(mktemp -d "$config/.input.XXXXXXXX")
  qa_nginx "${testers[@]}" > "$tmp/nginx"
  qa_bootstrap_password "$tmp/bootstrap.env"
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
  [[ ! -e $keyring && ! -e $envfile && ! -e $config/bootstrap.env ]]
  mv -T "$tmp/nginx" "$config/nginx"
  mv -T "$tmp/bootstrap.env" "$config/bootstrap.env"
  chown fmq-api:fmq-api "$tmp/key"
  mv -T "$tmp/key" "$keyring"
  mv -T "$tmp/env" "$envfile"
  rmdir "$tmp"
}

qa_proxy() {
  local site=/etc/nginx/conf.d/freshmooz-qa.conf dump
  if [[ -e $site || -L $site ]]; then
    [[ ! -L $site ]] && cmp "$config/nginx" "$site" || return 1
  else
    dump=$(nginx -T 2>&1)
    if grep -Eq 'server_name .*qa(-api|-admin)?\.freshmooz\.com' <<< "$dump"; then
      echo 'Existing QA virtual host requires review.' >&2
      return 1
    fi
    install -m 0600 "$config/nginx" "$site"
  fi
  if ! nginx -t || ! dump=$(nginx -T 2>&1) ||
     ! grep -Fq "# configuration file $site:" <<< "$dump" ||
     grep -Ei 'conflicting server name.*qa(-api|-admin)?\.freshmooz\.com' <<< "$dump" ||
     ! systemctl reload nginx; then
    mv -T "$site" "$config/rejected-nginx"
    echo 'QA proxy excluded. Inspect Nginx before resuming.' >&2
    return 1
  fi
  if ! after=$(production_snapshot) || [[ $production_before != "$after" ]]; then
    mv -T "$site" "$config/rejected-nginx"
    nginx -t && systemctl reload nginx
    return 1
  fi
}

setup_qa() {
  [[ $environment == qa && $root == /opt/freshmooz-qa && $data == /var/lib/freshmooz-qa && $config == /etc/freshmooz-qa ]]
  local version pgbin file answer service user directory tmp admin dbpass taken
  [[ $(uname -m) == x86_64 ]]
  for file in python3 openssl nginx ss useradd pg_dump pg_restore psql; do command -v "$file" >/dev/null; done
  version=$(runuser -u postgres -- psql -X -w -h /var/run/postgresql -p 5432 -U postgres -d postgres -Atc 'SHOW server_version_num')
  [[ $version =~ ^[0-9]{6}$ && $version -ge 150000 ]]
  pgbin=/usr/lib/postgresql/$((version/10000))/bin
  [[ -x $pgbin/initdb && -x $pgbin/postgres ]]
  nginx -t
  openssl x509 -in /etc/letsencrypt/live/qa.freshmooz.com/fullchain.pem -noout -checkend 86400
  for file in "$api_host" "$admin_host" "$web_host"; do
    openssl x509 -in /etc/letsencrypt/live/qa.freshmooz.com/fullchain.pem -noout -checkhost "$file" |
      grep -F "Hostname $file does match certificate"
  done
  [[ -s /etc/letsencrypt/live/qa.freshmooz.com/privkey.pem ]]
  for directory in "$config" "$data"; do
    if [[ -e $directory || -L $directory ]]; then trusted_dir "$directory"; fi
  done
  if [[ -f $config/installed ]]; then
    [[ $(cat "$config/installed") == "$commit" ]]
    cmp "$config/nginx" /etc/nginx/conf.d/freshmooz-qa.conf
    return
  fi
  if [[ ! -f $config/installing ]]; then
    [[ ! -e $config && ! -e $data && ! -e $api && ! -e /etc/nginx/conf.d/freshmooz-qa.conf && ! -L /etc/nginx/conf.d/freshmooz-qa.conf ]]
    for service in db api admin web; do
      if getent passwd "fmq-$service" >/dev/null || getent group "fmq-$service" >/dev/null; then return 1; fi
      [[ $(systemctl show -p LoadState --value "freshmooz-qa-$service.service") == not-found ]]
    done
    [[ ! -e /etc/systemd/system/freshmoozqa.slice ]]
    taken=$(ss -H -ltn 'sport = :3100 or sport = :3101 or sport = :6079 or sport = :55432')
    [[ -z $taken ]] || { echo 'QA port already in use.' >&2; return 1; }
  else
    [[ $(cat "$config/installing") == "$commit" ]]
  fi
  printf 'Create or resume isolated QA resources, database and validated Nginx configuration. Type exactly:\nsetup qa %s\n' "$commit"
  IFS= read -r answer
  [[ $answer == "setup qa $commit" ]]
  if [[ ! -d $config ]]; then
    mkdir -m 0711 "$config"
    echo "$commit" > "$config/installing"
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
  if [[ ! -e $envfile ]]; then qa_environment; fi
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
    printf "CREATE ROLE freshmooz_qa LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE CONNECTION LIMIT 8 PASSWORD '%s';\n" "$dbpass" | "${admin[@]}" -q
  fi
  if [[ $("${admin[@]}" -Atc "SELECT count(*) FROM pg_database WHERE datname='freshmooz_qa'") == 0 ]]; then
    "${admin[@]}" -c 'CREATE DATABASE freshmooz_qa OWNER freshmooz_qa'
  fi
  qa_proxy
  mv -T "$config/installing" "$config/installed"
}

qa_bootstrap_password() {
  local password
  qa_input password 'New temporary QA admin password' '^[a-zA-Z0-9!@%_+=./-]{16,100}$'
  [[ $password =~ [A-Z] && $password =~ [a-z] && $password =~ [0-9] && $password =~ [^a-zA-Z0-9] ]]
  printf 'BootstrapAdmin__Password=%s\n' "$password" > "$1"
}
