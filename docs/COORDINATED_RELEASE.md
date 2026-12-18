# Coordinated API, admin and storefront release

Use one approved full commit in the Windows and Ubuntu build checkouts. The recorded API release is `a7b4d3a9fbe2a121bc14df6206f92d41b711de6b`. Its migration sources end at `20261214030107_AddFinancialOperationReceipts`. The production database history controls the SQL starting point. The root-console block compares the full recorded history with the expected history before any migration runs. If they differ, reconcile the actual history and regenerate the incremental SQL using the confirmed baseline.

## A. Prepare, verify and upload in local PowerShell

Run from the Windows repository root. The Ubuntu checkout at `/home/gagan/commerce-build` must be on the approved commit. Use the Node binary directory extracted from the verified upstream 24.24.0 archive. Reuse an existing artifact only after checking the build configuration, manifest and digest. Keep this PowerShell session dedicated to release preparation. [Official Node archive and checksum](https://nodejs.org/en/blog/release/v24.24.0/#shasums)

```powershell
$ErrorActionPreference = 'Stop'
function Run-Checked([string]$Program, [string[]]$Arguments) {
    & $Program @Arguments
    if ($LASTEXITCODE) { throw "$Program exited with $LASTEXITCODE" }
}
$commit = Read-Host 'Approved full release commit'
if ($commit -cnotmatch '^[0-9a-f]{40}$' -or (Run-Checked git @('rev-parse','HEAD')) -cne $commit -or (Run-Checked git @('status','--porcelain'))) {
    throw 'Use a clean Windows checkout of the approved full commit.'
}
$linuxRoot = '/home/gagan/commerce-build'
$nodeBin = Read-Host 'Verified Linux Node v24.24.0 bin directory'
if ($nodeBin -cnotmatch '^/[a-zA-Z0-9_./-]+$') { throw 'Expected an absolute Linux bin directory.' }
$wsl = @('-d','Ubuntu','-u','gagan','--exec')
if ((Run-Checked wsl ($wsl + @('git','-C',$linuxRoot,'rev-parse','HEAD'))) -cne $commit -or
    (Run-Checked wsl ($wsl + @('git','-C',$linuxRoot,'status','--porcelain')))) { throw 'Use the same clean approved Ubuntu checkout.' }
if ((Run-Checked wsl ($wsl + @("$nodeBin/node",'--version'))) -cne 'v24.24.0') { throw 'Incorrect Linux Node version.' }
$local = (Get-Location).Path
$windowsApi = Join-Path $local ".artifacts/commerce/$commit/api"
$linuxArtifacts = "\\wsl.localhost\Ubuntu\home\gagan\commerce-build\.artifacts\commerce\$commit"
if (!(Test-Path "$windowsApi/MANIFEST")) { & ./scripts/commerce.ps1 -Action Prepare -App api -Commit $commit }
foreach ($app in 'admin','storefront') {
    if (!(Test-Path "$linuxArtifacts/$app/MANIFEST")) {
        Run-Checked wsl ($wsl + @('env',"PATH=${nodeBin}:/home/gagan/.local/bin:/usr/local/bin:/usr/bin:/bin",'pwsh','-NoProfile','-File',"$linuxRoot/scripts/commerce.ps1",'-Action','Prepare','-App',$app,'-Commit',$commit))
    }
}
$folders = @{api=$windowsApi; admin="$linuxArtifacts/admin"; storefront="$linuxArtifacts/storefront"}
$hashes = @{}
foreach ($app in 'api','admin','storefront') {
    $folder = $folders[$app]
    $manifest = (Get-Content "$folder/MANIFEST" -Raw).Trim() -split '\s+'
    $hashes[$app] = (Get-FileHash "$folder/release.tar.gz" -Algorithm SHA256).Hash.ToLowerInvariant()
    $version = if ($app -eq 'api') { '-' } else { 'v24.24.0' }
    if (($manifest -join ' ') -cne "$commit $app $($hashes[$app]) $version") { throw "Invalid $app manifest." }
    $members = @(Run-Checked tar @('-tzf',"$folder/release.tar.gz") | ForEach-Object { $_ -replace '^\./', '' })
    $marker = switch ($app) {
        'api' { 'SmartSofto.Commerce.Api' }
        'admin' { 'frontend/freshmooz-admin/.next/BUILD_ID' }
        'storefront' { 'frontend/freshmooz-web/.next-local/BUILD_ID' }
    }
    if ($marker -cnotin $members -or ($app -eq 'api' -and 'libcoreclr.so' -cnotin $members) -or
        ($app -ne 'api' -and !($members -match '/static/.+\.js$'))) { throw "Missing $app build output." }
    $config = $members | Where-Object { $_ -notmatch '(^|/)node_modules/' -and $_ -match '(^|/)(\.env([^/]*)(?<!\.example)|appsettings[^/]*\.json|web\.config|commerce-phone-keys\.json)$' }
    if ($config) { throw "Unexpected configuration in $app archive." }
}
$handoff = Join-Path $local ".artifacts/commerce/$commit/handoff"
New-Item -ItemType Directory -Path $handoff -Force | Out-Null
$ids = @(Run-Checked git @('ls-tree','-r','--name-only',$commit,'--','backend/SmartSofto.Commerce.Infrastructure/Migrations') |
    Where-Object { $_ -match '/\d{14}_[^.]+\.cs$' } | ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_) } | Sort-Object)
$first = Read-Host 'Verified production last migration [20261214030107_AddFinancialOperationReceipts]'
if (!$first) { $first = '20261214030107_AddFinancialOperationReceipts' }
$index = [array]::IndexOf($ids, $first)
if ($index -lt 0 -or $ids[-1] -cne '20261218204513_AddInvoiceNumberSequence') { throw 'Review the migration range.' }
$ids[0..$index] | Set-Content "$handoff/history.before" -Encoding ascii
$ids | Set-Content "$handoff/history.after" -Encoding ascii
$sql = "$handoff/migration.sql"
if ($first -eq $ids[-1]) {
    [IO.File]::WriteAllText($sql, '')
} else {
    $env:ConnectionStrings__DefaultConnection = 'Host=127.0.0.1;Port=1;Database=release_design_time;Username=release'
    $env:JwtSettings__SecretKey = [guid]::NewGuid().ToString('N') + [guid]::NewGuid().ToString('N')
    $env:JwtSettings__Issuer = 'release-design-time'
    $env:JwtSettings__Audience = 'release-design-time'
    Run-Checked dotnet @('tool','restore')
    Run-Checked dotnet @('ef','migrations','script',$first,$ids[-1],'--idempotent','--project','backend/SmartSofto.Commerce.Infrastructure','--startup-project','backend/SmartSofto.Commerce.Api','--configuration','Release','--framework','net10.0','--output',$sql)
}
$nodeArchive = Read-Host 'Windows path to verified node-v24.24.0-linux-x64.tar.xz'
$nodeSha = 'e18f625c59096773a08eabc889e41a9b44a265478ca3ad36441b66f8216dde17'
if ((Get-FileHash -LiteralPath $nodeArchive -Algorithm SHA256).Hash -ine $nodeSha) { throw 'Node archive checksum mismatch.' }
$operatorFiles = @('commerce-production.sh','commerce-cutover.sh','commerce-cleanup.sh')
foreach ($file in $operatorFiles) {
    $script = Join-Path $local "scripts/$file"
    if ([IO.File]::ReadAllText($script).Contains("`r")) { throw "Expected LF in $file." }
    Copy-Item -LiteralPath $script -Destination $handoff
}
$files = @('migration.sql','history.before','history.after') + $operatorFiles
$digests = foreach ($file in $files) { (Get-FileHash "$handoff/$file" -Algorithm SHA256).Hash.ToLowerInvariant() }
$remote = 'charn@178.128.235.178'
$key = Join-Path $env:USERPROFILE '.ssh/smartsofto_codex'
$sshOptions = @('-i',$key,'-o','BatchMode=yes','-o','StrictHostKeyChecking=yes')
$upload = "commerce-$commit"
Run-Checked ssh ($sshOptions + @($remote,"mkdir -m 700 -- $upload $upload/api $upload/admin $upload/storefront"))
foreach ($app in 'api','admin','storefront') {
    $folder = $folders[$app]
    if ($app -ne 'api') {
        $copy = Join-Path $handoff $app
        New-Item -ItemType Directory -Path $copy -Force | Out-Null
        Copy-Item -LiteralPath "$folder/MANIFEST","$folder/release.tar.gz" -Destination $copy
        if ((Get-FileHash "$copy/release.tar.gz" -Algorithm SHA256).Hash -ine $hashes[$app]) { throw "Copy checksum mismatch for $app." }
        $folder = $copy
    }
    Run-Checked scp ($sshOptions + @("$folder/MANIFEST","$folder/release.tar.gz","${remote}:$upload/$app/"))
}
$transfer = @($files | ForEach-Object { "$handoff/$_" })
Copy-Item -LiteralPath $nodeArchive -Destination "$handoff/node-v24.24.0-linux-x64.tar.xz"
Run-Checked scp ($sshOptions + $transfer + @("$handoff/node-v24.24.0-linux-x64.tar.xz","${remote}:$upload/"))
(@($commit,$hashes.api,$hashes.admin,$hashes.storefront) + $digests) -join ' '
```

## B. Verify, back up, migrate and activate from the root console

Paste the handoff line printed by A when prompted. Before approval, verify the seller and support disclosures, the host dependencies, the protected key ring and its separate recovery backup, the application rollback targets and the maintenance window. Quiesce other database writers and coordinate webhook retries. The API stop in this block pauses its phone and invoice writers after the verified backups. Keep email sending disabled until controlled mailbox acceptance. The script prints each approval and stops if it differs. Failed stopped-API activation restores the old files and leaves the service stopped. Review compatibility before restarting any prior API.

```bash
(
set -Eeuo pipefail
umask 077
[[ $EUID == 0 && -t 0 && -t 1 ]]
echo 'Paste the independently verified handoff line from PowerShell'
read -r commit api_sha admin_sha web_sha sql_sha before_sha after_sha ops_sha cutover_sha cleanup_sha extra
[[ $commit =~ ^[0-9a-f]{40}$ && -z $extra ]]
for hash in "$api_sha" "$admin_sha" "$web_sha" "$sql_sha" "$before_sha" "$after_sha" "$ops_sha" "$cutover_sha" "$cleanup_sha"; do
  [[ $hash =~ ^[0-9a-f]{64}$ ]]
done
envfile=/etc/smartsofto/commerce-api.env
if [[ $(grep -Ec '^[[:space:]]*Razorpay__RefundSubmissionEnabled[[:space:]]*=' "$envfile") != 1 ]] ||
   ! grep -Fxq 'Razorpay__RefundSubmissionEnabled=false' "$envfile"; then
  echo 'Stop. Verify exactly one explicit Razorpay__RefundSubmissionEnabled=false setting in the protected API environment.' >&2
  exit 1
fi
keyring=/etc/smartsofto/commerce-phone-keys.json
service_user=$(systemctl show -p User --value smartsofto-commerce-api.service)
if [[ ! -f $keyring || -L $keyring || $(stat -c %a "$keyring") != 600 ||
      -z $service_user || $(stat -c %U "$keyring") != "$service_user" ]]; then
  echo 'Stop. Verify the API service user owns the protected key-ring file with mode 0600.' >&2
  exit 1
fi
incoming="$(getent passwd charn | cut -d: -f6)/commerce-$commit"
db=(runuser -u postgres -- psql -X -w -h /var/run/postgresql -U postgres -d smartsofto_commerce -v ON_ERROR_STOP=1)
history_sql='SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY 1;'
printf '%s  %s\n' "$before_sha" "$incoming/history.before" | sha256sum -c -
diff -u <(tr -d '\r' < "$incoming/history.before") <("${db[@]}" -At -c "$history_sql")
prefix="/opt/smartsofto/releases/commerce-$commit"
ops="$prefix-api"
apps=(api admin storefront)
declare -A sha=([api]="$api_sha" [admin]="$admin_sha" [storefront]="$web_sha")
for app in "${apps[@]}"; do
  [[ ! -e $prefix-$app && ! -e /opt/smartsofto/api-backups/commerce-$commit-$app ]]
  test -s "$incoming/$app/MANIFEST"
  test -s "$incoming/$app/release.tar.gz"
done
for app in "${apps[@]}"; do
  stage="$prefix-$app"
  mkdir -m 0700 -- "$stage"
  install -m 0600 -- "$incoming/$app/MANIFEST" "$incoming/$app/release.tar.gz" "$stage/"
  expected=v24.24.0
  [[ $app != api ]] || expected=-
  [[ $(tr -d '\r' < "$stage/MANIFEST") == "$commit $app ${sha[$app]} $expected" ]]
  printf '%s  %s\n' "${sha[$app]}" "$stage/release.tar.gz" | sha256sum -c -
done
for file in migration.sql history.before history.after commerce-production.sh commerce-cutover.sh commerce-cleanup.sh node-v24.24.0-linux-x64.tar.xz; do
  install -m 0600 -- "$incoming/$file" "$ops/$file"
done
printf '%s  %s\n' "$sql_sha" "$ops/migration.sql" "$before_sha" "$ops/history.before" "$after_sha" "$ops/history.after" \
  "$ops_sha" "$ops/commerce-production.sh" "$cutover_sha" "$ops/commerce-cutover.sh" "$cleanup_sha" "$ops/commerce-cleanup.sh" \
  e18f625c59096773a08eabc889e41a9b44a265478ca3ad36441b66f8216dde17 "$ops/node-v24.24.0-linux-x64.tar.xz" | sha256sum -c -
diff -u <(tr -d '\r' < "$ops/history.before") <("${db[@]}" -At -c "$history_sql")
node_root=/opt/smartsofto/releases/next16-5fb5f74/node24
node_release=node-v24.24.0-linux-x64
node="$node_root/$node_release/bin/node"
if [[ ! -e $node_root/$node_release ]]; then
  df -h "$node_root"
  unpack=$(mktemp -d "$node_root/.node-24.24.0.XXXXXX")
  tar --no-same-owner -xJf "$ops/$node_release.tar.xz" -C "$unpack"
  [[ $("$unpack/$node_release/bin/node" --version) == v24.24.0 ]]
  mv -T -- "$unpack/$node_release" "$node_root/$node_release"
  rmdir -- "$unpack"
fi
[[ $("$node" --version) == v24.24.0 ]]
diff -u <(tar -xJOf "$ops/$node_release.tar.xz" "$node_release/bin/node" | sha256sum | cut -d ' ' -f1) \
  <(sha256sum "$node" | cut -d ' ' -f1)
operator="$ops/commerce-production.sh"
bash "$ops/commerce-cutover.sh" --plan "$commit" api admin storefront
for app in "${apps[@]}"; do
  for action in preflight backup verify-backup; do bash "$operator" "$action" "$app" "$commit"; done
done
api_mode=()
if [[ -s $ops/migration.sql ]]; then
  approval="migrate api $commit $sql_sha"
  printf 'Approve the API write pause and reviewed migration. Type exactly:\n%s\n' "$approval"
  IFS= read -r answer
  [[ $answer == "$approval" ]]
  systemctl stop smartsofto-commerce-api.service
  [[ $(systemctl show -p ActiveState --value smartsofto-commerce-api.service) == inactive ]]
  diff -u <(tr -d '\r' < "$ops/history.before") <("${db[@]}" -At -c "$history_sql")
  printf '%s  %s\n' "$sql_sha" "$ops/migration.sql" | sha256sum -c -
  "${db[@]}" -c 'SET ROLE smartsofto;' -f - < "$ops/migration.sql"
  diff -u <(tr -d '\r' < "$ops/history.after") <("${db[@]}" -At -c "$history_sql")
  api_mode=(--api-stopped)
fi
bash "$operator" activate api "$commit" "${api_mode[@]}"
bash "$operator" health api "$commit"
[[ $(curl -fsS --max-time 6 --resolve api.smartsofto.com:443:127.0.0.1 -o /dev/null -w '%{http_code}' https://api.smartsofto.com/health/ready) == 200 ]]
pid=$(systemctl show -p MainPID --value smartsofto-commerce-api.service)
grep -zFxq 'Razorpay__RefundSubmissionEnabled=false' "/proc/$pid/environ"
for app in admin storefront; do
  bash "$operator" activate "$app" "$commit"
  bash "$operator" health "$app" "$commit"
done
)
```

Approvals are `preflight <app> <commit>`, `backup <app> <commit>`, `verify-backup <app> <commit>`, `migrate api <commit> <sql-sha256>`, `activate <app> <commit> <archive-sha256>`, and `health <app> <commit>`. After any failure, inspect the application, backup, migration and activation state before resuming. To recover after encrypted-only phone writes or sequence allocation, follow the compatibility rules in the deployment runbook. [Encryption-aware recovery](DEPLOYMENT.md#encryption-aware-recovery)

## C. Confirm health, complete acceptance and preview cleanup

Run after the operator verifies signed-in and anonymous flows, authenticated PDF rendering, media, order and fulfillment operations, recovery, and controlled Razorpay and mailbox tests. Keep the tested rollback paths and backup material available. Review the cleanup preview before approving the separate deletion command. [Acceptance checklist](PRODUCTION_READINESS.md#end-to-end-acceptance)

```bash
(
set -euo pipefail
echo 'Enter the approved full release commit'
read -r commit
[[ $commit =~ ^[0-9a-f]{40}$ ]]
ops="/opt/smartsofto/releases/commerce-$commit-api"
for app in api admin storefront; do bash "$ops/commerce-production.sh" health "$app" "$commit"; done
bash "$ops/commerce-cleanup.sh" "$commit" --plan
bash "$ops/commerce-cleanup.sh" "$commit"
)
```

After reviewing the plan, enter `cleanup <full-commit>` at the existing prompt. If the immediate rollback frontend is an older layout the cleanup script does not recognize, keep the release trees and resolve that layout before cleanup.
