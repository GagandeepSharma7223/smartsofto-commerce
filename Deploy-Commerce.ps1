param(
    [Parameter(Mandatory)][ValidateSet('qa','production')][string]$Target,
    [string]$Commit,
    [string]$Baseline,
    [string]$RecoverQaCommit,
    [string]$RecoverQaHandoff,
    [switch]$EnableQaWebhook,
    [switch]$Upload,
    [string]$AcceptLocalHandoff
)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
. (Join-Path $PSScriptRoot 'scripts/commerce-local-cleanup.ps1')

function Invoke-Checked([string]$Program, [string[]]$Arguments) {
    & $Program @Arguments
    if ($LASTEXITCODE) { throw "$Program exited with $LASTEXITCODE" }
}
function Get-Sha([string]$File) { (Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash.ToLowerInvariant() }
function Convert-ToWsl([string]$Path) {
    $full = [IO.Path]::GetFullPath($Path).Replace('\','/')
    if ($full -notmatch '^([A-Za-z]):(/.*)$') { throw 'Expected a local Windows drive.' }
    '/mnt/' + $Matches[1].ToLowerInvariant() + $Matches[2]
}

$Target = $Target.ToLowerInvariant()
$qa = $Target -eq 'qa'
$head = Invoke-Checked git @('rev-parse','HEAD')
if (!$Commit) { $Commit = $head }
if ($Commit -cnotmatch '^[0-9a-f]{40}$') { throw 'Expected a full release commit.' }
$release = Join-Path $PSScriptRoot ".artifacts/commerce/$Commit"
$localRoot = Split-Path -Parent $release
$lockPath = Join-Path $localRoot 'local-prepare.lock'

if ($AcceptLocalHandoff) {
    if ($Upload -or $AcceptLocalHandoff -cnotmatch '^[0-9a-f]{64}$') { throw 'Supply the accepted handoff digest without -Upload.' }
    $targetRoot = Join-Path $release $Target
    if (!(Assert-CommerceLocalPath $targetRoot)) { throw 'No local handoff for this target and commit.' }
    [void](Assert-CommerceLocalPath $lockPath)
    $localLock = [IO.File]::Open($lockPath, 'OpenOrCreate', 'ReadWrite', 'None')
    try {
        $stage = Join-Path $targetRoot 'handoff-work'
        $archive = Join-Path $targetRoot "commerce-$Target-$Commit-$AcceptLocalHandoff.tar"
        $receipt = Join-Path $targetRoot 'local-upload.receipt'
        foreach ($path in @($archive,$receipt)) {
            if (!(Assert-CommerceLocalPath $path)) { throw "Missing local acceptance data: $path" }
        }
        $verifiedSha = Get-Sha $archive
        if ((Get-Content -LiteralPath $receipt -Raw).Trim() -cne "$AcceptLocalHandoff $verifiedSha") { throw 'Local archive differs from the verified upload receipt.' }
        if (!(Assert-CommerceLocalPath $stage)) {
            Write-Host 'Local handoff staging is already absent.'
            return
        }
        if ((Get-Content -LiteralPath "$stage/commerce-local-owner" -Raw).Trim() -cne "$Target $Commit" -or
            (Get-Sha "$stage/SHA256SUMS") -cne $AcceptLocalHandoff) { throw 'Local staging differs from the accepted handoff.' }
        $approval = "accept $Target $Commit $AcceptLocalHandoff"
        if ((Read-Host "After verifying deployment health and acceptance, type '$approval'") -cne $approval) { throw 'Local acceptance declined.' }
        Remove-CommerceGenerated $targetRoot @('handoff-work')
    } finally { $localLock.Dispose() }
    return
}
if (!$Baseline) { $Baseline = Read-Host "Verified last migration in $Target (0 for an empty QA database)" }
if (!($qa -and $Baseline -ceq '0') -and $Baseline -cnotmatch '^\d{14}_[a-zA-Z0-9_]+$') { throw 'Expected the verified target migration ID.' }
if ($EnableQaWebhook -and (!$qa -or $Baseline -eq '0')) { throw 'Existing QA webhook setup requires a nonzero QA baseline.' }
if (($RecoverQaCommit -or $RecoverQaHandoff) -and
    (!$qa -or $Baseline -eq '0' -or $RecoverQaCommit -cnotmatch '^[0-9a-f]{40}$' -or $RecoverQaHandoff -cnotmatch '^[0-9a-f]{64}$' -or $RecoverQaCommit -ceq $Commit)) {
    throw 'QA recovery requires the verified nonzero baseline and the earlier QA release and handoff hashes.'
}
if ($Commit -cnotmatch '^[0-9a-f]{40}$' -or $Commit -cne $head) { throw 'Check out the approved release commit on Windows.' }
$dirty = @(Invoke-Checked git @('status','--porcelain','--untracked-files=all'))
if ($dirty) { throw 'Commit the reviewed application and automation together. A clean checkout is required.' }
if ((Invoke-Checked git @('rev-parse','refs/heads/main')) -cne $Commit) { throw 'Local main differs from the approved commit.' }
$upstream = Invoke-Checked git @('ls-remote','--exit-code','origin','refs/heads/main')
if (($upstream -split '\s+')[0] -cne $Commit) { throw 'Approved commit differs from origin/main.' }

Test-CommerceHostSpace
[void](Assert-CommerceLocalPath $release)
New-Item -ItemType Directory -Path $release -Force | Out-Null
[void](Assert-CommerceLocalPath $lockPath)
$lock = [IO.File]::Open($lockPath, 'OpenOrCreate', 'ReadWrite', 'None')
$originalTemp = $env:TEMP
$originalTmp = $env:TMP
try {
    $tools = Join-Path $PSScriptRoot '.artifacts/release-tools'
    [void](Assert-CommerceLocalPath $tools)
    New-Item -ItemType Directory -Path $tools -Force | Out-Null
    $tempName = "temp-$([guid]::NewGuid().ToString('N'))"
    New-Item -ItemType Directory -Path "$tools/$tempName" | Out-Null
    $env:TEMP = "$tools/$tempName"
    $env:TMP = $env:TEMP
    if (!$env:DOTNET_CLI_HOME) { $env:DOTNET_CLI_HOME = "$tools/cli" }
    $sdk = (Get-Content global.json -Raw | ConvertFrom-Json).sdk.version
    $dotnet = $null
    $system = Get-Command dotnet -ErrorAction SilentlyContinue
    foreach ($candidate in @($system.Source, "$tools/dotnet-$sdk/dotnet.exe", "$PSScriptRoot/.artifacts/task11a/sdk/dotnet.exe")) {
        if ($candidate -and (Test-Path -LiteralPath $candidate) -and ((& $candidate --list-sdks) -match "^$([regex]::Escape($sdk)) ")) {
            $dotnet = $candidate
            break
        }
    }
    if (!$dotnet) {
        $channel = ($sdk -split '\.')[0..1] -join '.'
        $metadata = Invoke-RestMethod "https://builds.dotnet.microsoft.com/dotnet/release-metadata/$channel/releases.json"
        $package = @($metadata.releases | ForEach-Object { $_.sdks } | Where-Object version -eq $sdk | ForEach-Object files | Where-Object { $_.rid -eq 'win-x64' -and $_.name -like '*.zip' })[0]
        if (!$package -or $package.hash -notmatch '^[a-f0-9]{128}$' -or ([uri]$package.url).Host -ne 'builds.dotnet.microsoft.com') { throw 'Missing official SDK download metadata.' }
        $zip = "$tools/dotnet-$sdk.zip"
        Invoke-WebRequest -UseBasicParsing $package.url -OutFile $zip
        if ((Get-FileHash $zip -Algorithm SHA512).Hash -ine $package.hash) { throw 'SDK checksum mismatch.' }
        $extract = "$tools/sdk-$([guid]::NewGuid().ToString('N'))"
        Expand-Archive -LiteralPath $zip -DestinationPath $extract
        Move-Item -LiteralPath $extract -Destination "$tools/dotnet-$sdk"
        $dotnet = "$tools/dotnet-$sdk/dotnet.exe"
        Remove-CommerceGenerated $tools @("dotnet-$sdk.zip")
    }
    $env:PATH = "$(Split-Path -Parent $dotnet);$env:PATH"
    $env:DOTNET_ROOT = Split-Path -Parent $dotnet
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    if ((Invoke-Checked dotnet @('--version')) -cne $sdk) { throw "Expected SDK $sdk." }
    $nodeFile = 'node-v24.24.0-linux-x64.tar.xz'
    $nodeSha = 'e18f625c59096773a08eabc889e41a9b44a265478ca3ad36441b66f8216dde17'
    $nodeArchive = "$tools/$nodeFile"
    if (!(Test-Path $nodeArchive) -or (Get-Sha $nodeArchive) -cne $nodeSha) {
        Invoke-WebRequest -UseBasicParsing "https://nodejs.org/dist/v24.24.0/$nodeFile" -OutFile "$nodeArchive.part"
        if ((Get-Sha "$nodeArchive.part") -cne $nodeSha) { throw 'Node checksum mismatch.' }
        Move-Item -LiteralPath "$nodeArchive.part" -Destination $nodeArchive -Force
    }
    $bundle = "$release/main.bundle"
    Invoke-Checked git @('bundle','create',$bundle,'refs/heads/main')
    $linuxRoot = '/home/gagan/commerce-build'
    $wsl = @('-d','Ubuntu','-u','gagan','--exec')

    $api = "$release/api"
    & ./scripts/commerce.ps1 -Action Prepare -App api -Commit $Commit -ReusePrepared
    $handoff = "$release/$Target/handoff-work"
    if (!(Assert-CommerceLocalPath $handoff)) {
        New-Item -ItemType Directory -Path $handoff -Force | Out-Null
        [IO.File]::WriteAllText("$handoff/commerce-local-owner", "$Target $Commit")
    } elseif ((Get-Content -LiteralPath "$handoff/commerce-local-owner" -Raw).Trim() -cne "$Target $Commit") {
        throw 'Local staging ownership differs.'
    }
    $ids = @(Invoke-Checked git @('ls-tree','-r','--name-only',$Commit,'--','backend/SmartSofto.Commerce.Infrastructure/Migrations') | Where-Object { $_ -match '/\d{14}_[^.]+\.cs$' } | ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_) } | Sort-Object)
    $index = [array]::IndexOf($ids,$Baseline)
    if ($index -lt 0 -and $Baseline -cne '0') { throw 'Baseline is absent from the approved commit. Supply the verified target migration with -Baseline.' }
    $last = $ids[-1]
    $before = if ($index -lt 0) { '' } else { ($ids[0..$index] -join "`n") + "`n" }
    [IO.File]::WriteAllText("$handoff/history.before", $before)
    [IO.File]::WriteAllText("$handoff/target", $Target + "`n")
    [IO.File]::WriteAllText("$handoff/history.after", ($ids -join "`n") + "`n")
    $sql = "$handoff/migration.sql"
    [IO.File]::WriteAllText($sql, '')
    if ($qa -or $Baseline -cne $last) {
        $env:ConnectionStrings__DefaultConnection = 'Host=127.0.0.1;Port=1;Database=release_design_time;Username=release'
        $env:JwtSettings__SecretKey = [guid]::NewGuid().ToString('N') + [guid]::NewGuid().ToString('N')
        $env:JwtSettings__Issuer = 'release-design-time'
        $env:JwtSettings__Audience = 'release-design-time'
        Invoke-Checked dotnet @('tool','restore')
        Invoke-Checked dotnet @('restore','backend/SmartSofto.Commerce.Api')
        $ef = @('--idempotent','--no-transactions','--project','backend/SmartSofto.Commerce.Infrastructure','--startup-project','backend/SmartSofto.Commerce.Api','--configuration','Release','--framework','net10.0','--output')
        if ($Baseline -cne $last) {
            Invoke-Checked dotnet (@('ef','migrations','script',$Baseline,$last) + $ef + @($sql))
        }
        if ($qa) {
            if ($Baseline -eq '0') { Copy-Item -LiteralPath $sql -Destination "$handoff/qa-reset.sql" -Force }
            else { Invoke-Checked dotnet (@('ef','migrations','script','0',$last) + $ef + @("$handoff/qa-reset.sql")) }
        }
    }
    Write-Host "Review $sql (SHA-256 $(Get-Sha $sql)) before authorizing deployment."
    Invoke-Checked wsl ($wsl + @('bash',(Convert-ToWsl "$PSScriptRoot/scripts/commerce-wsl-prepare.sh"),$linuxRoot,(Convert-ToWsl $bundle),$Commit,(Convert-ToWsl $nodeArchive),$nodeSha,$Target))
    Remove-CommerceGenerated $release @('main.bundle')
    $linuxArtifacts = "\\wsl.localhost\Ubuntu\home\gagan\commerce-build\.artifacts\commerce\$Commit"
    if ($qa) { $linuxArtifacts += '\qa' }
    foreach ($app in 'api','admin','storefront') {
        $source = if ($app -eq 'api') { $api } else { "$linuxArtifacts\$app" }
        $version = if ($app -eq 'api') { '-' } else { 'v24.24.0' }
        $hash = Get-Sha "$source/release.tar.gz"
        if ((Get-Content "$source/MANIFEST" -Raw).Trim() -cne "$Commit $app $hash $version") { throw "Invalid $app manifest." }
        $members = @(Invoke-Checked tar @('-tzf',"$source/release.tar.gz"))
        $marker = @{api='^\./SmartSofto\.Commerce\.Api$';admin='^frontend/freshmooz-admin/\.next/BUILD_ID$';storefront='^frontend/freshmooz-web/\.next-local/BUILD_ID$'}[$app]
        if (!($members -match $marker) -or ($members | Where-Object { $_ -notmatch '/node_modules/' -and $_ -match '(^|/)(\.env[^/]*(?<!\.example)|appsettings[^/]*\.json|web\.config|commerce-phone-keys\.json)$' })) {
            throw "Unexpected archive contents for $app."
        }
        New-Item -ItemType Directory -Path "$handoff/$app" -Force | Out-Null
        Copy-Item -LiteralPath "$source/MANIFEST","$source/release.tar.gz" -Destination "$handoff/$app"
        if ((Get-Sha "$handoff/$app/release.tar.gz") -cne $hash) { throw "Copy checksum mismatch for $app." }
    }
    $files = @('target','history.before','history.after','migration.sql',$nodeFile,'commerce-cutover.sh','commerce-production.sh','commerce-cleanup.sh','commerce-target.sh')
    if ($qa) { $files += @('commerce-qa.sh','qa-reset.sql') }
    if ($EnableQaWebhook) {
        [IO.File]::WriteAllText("$handoff/qa-enable-webhook", "qa" + "`n")
        $files += 'qa-enable-webhook'
    }
    if ($RecoverQaCommit) {
        [IO.File]::WriteAllText("$handoff/qa-recover.from", "$RecoverQaCommit $RecoverQaHandoff" + "`n")
        $files += 'qa-recover.from'
    }
    foreach ($file in $files | Where-Object { $_ -like '*.sh' }) {
        $script = "$PSScriptRoot/scripts/$file"
        if ([IO.File]::ReadAllText($script).Contains("`r")) { throw "Expected LF in $file." }
        Copy-Item -LiteralPath $script -Destination $handoff
    }
    Copy-Item -LiteralPath $nodeArchive -Destination $handoff
    $files += @('api','admin','storefront' | ForEach-Object { "$_/MANIFEST"; "$_/release.tar.gz" })
    $sums = $files | ForEach-Object { "$(Get-Sha "$handoff/$_")  $_" }
    [IO.File]::WriteAllText("$handoff/SHA256SUMS", ($sums -join "`n") + "`n")
    $digest = Get-Sha "$handoff/SHA256SUMS"
    $name = "commerce-$Target-$Commit-$digest.tar"
    $archive = "$release/$Target/$name"
    if (!(Test-Path $archive)) {
        Invoke-Checked tar (@('-cf',"$archive.part",'-C',$handoff,'SHA256SUMS') + $files)
        Move-Item -LiteralPath "$archive.part" -Destination $archive
    }
    $archiveSha = Get-Sha $archive
    Write-Host "Local handoff: $archive"
    Write-Host "SHA-256: $archiveSha"
    $serverRoot = if ($qa) { '/opt/freshmooz-qa' } else { '/opt/smartsofto' }
    $reserve = if ($qa) { 5368709120L } else { 1073741824L }
    $archiveSize = (Get-Item -LiteralPath $archive).Length
    if ($Upload) {
        $apiDigest = Get-Sha "$api/release.tar.gz"
        if (!$qa) {
            $receipt = "$release/qa/uploaded.txt"
            if (!(Test-Path -LiteralPath $receipt) -or
                (Get-Content -LiteralPath $receipt -Raw).Trim() -cne "$Commit $apiDigest") {
                throw 'Upload and accept QA on this commit with the same API archive first.'
            }
            Write-Host "Production approval confirms QA acceptance of this exact commit, reviewed SQL and release gates."
        }
        $approval = "upload $Target $Commit $digest"
        if ((Read-Host "Type '$approval' to upload to $Target") -cne $approval) { throw 'Upload approval declined.' }
        $identity = '.ssh/smartsofto_codex'
        $ssh = @('-i',(Join-Path $env:USERPROFILE $identity),'-o','IdentitiesOnly=yes','-o','BatchMode=yes','-o','StrictHostKeyChecking=yes')
        $remote = 'charn@178.128.235.178'
        $probe = 'test $(id -un) = charn && test $HOME = /home/charn && test $(df -PB1 /home | awk ''NR==2 {print $4}'') -gt ' + ($archiveSize + $reserve)
        if (!$qa) { $probe += ' && grep -Fxq production /etc/smartsofto/commerce-environment' }
        Invoke-Checked ssh ($ssh + @($remote,$probe))
        $exists = Invoke-Checked ssh ($ssh + @($remote,"if test -f $name; then sha256sum $name; fi"))
        if (!$exists) {
            $part = "$name.$([guid]::NewGuid().ToString('N')).part"
            Invoke-Checked scp ($ssh + @($archive,"${remote}:$part"))
            Invoke-Checked ssh ($ssh + @($remote,"printf '%s  %s\n' $archiveSha $part | sha256sum -c - && mv -n -- $part $name"))
            $exists = Invoke-Checked ssh ($ssh + @($remote,"sha256sum $name"))
        }
        if (($exists -split '\s+')[0] -cne $archiveSha) { throw 'Remote archive checksum mismatch.' }
        [IO.File]::WriteAllText("$release/$Target/local-upload.receipt", "$digest $archiveSha")
        if ($qa) { [IO.File]::WriteAllText("$release/qa/uploaded.txt", "$Commit $apiDigest") }
    }
    $staging = if ($qa) {
        'for d in /opt/freshmooz-qa /opt/freshmooz-qa/releases; do test ! -L "$d"; if test ! -e "$d"; then mkdir -m 0755 "$d"; fi; test "$(stat -c %u:%a "$d")" = 0:755; done'
    } else {
        'grep -Fxq production /etc/smartsofto/commerce-environment'
    }
    $deploy = "(set -euo pipefail; umask 077; test `$EUID = 0; $staging; stage=$serverRoot/releases/.commerce-handoff.$digest; if test ! -e `"`$stage`"; then test `$(df -PB1 /opt | awk 'NR==2 {print `$4}') -gt $([long]$archiveSize * 2 + $reserve); temp=`$(mktemp -d $serverRoot/releases/.commerce-handoff.XXXXXX); install -m 0600 /home/charn/$name `"`$temp/handoff.tar`"; printf '%s  %s\n' $archiveSha `"`$temp/handoff.tar`" | sha256sum -c -; tar --no-same-owner -xf `"`$temp/handoff.tar`" -C `"`$temp`"; rm -- `"`$temp/handoff.tar`"; mv -T `"`$temp`" `"`$stage`"; fi; test ! -L `"`$stage`"; test `"`$(stat -c %u:%a `"`$stage`")`" = 0:700; cd `"`$stage`"; printf '%s  SHA256SUMS\n' $digest | sha256sum -c -; sha256sum --strict -c SHA256SUMS; bash `"`$stage/commerce-cutover.sh`" --handoff $Target $Commit `"`$stage`")"
    [IO.File]::WriteAllText("$release/$Target/DEPLOY-COMMAND.txt", $deploy + "`n")
    Write-Output $deploy
    if ($Upload) { Write-Host "After verifying and accepting deployment: .\Deploy-Commerce.ps1 -Target $Target -Commit $Commit -AcceptLocalHandoff $digest" }
    Remove-CommerceGenerated $tools @($tempName)
} finally {
    $env:TEMP = $originalTemp
    $env:TMP = $originalTmp
    $lock.Dispose()
}
