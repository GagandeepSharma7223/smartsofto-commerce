param(
    [ValidateSet('Plan','Validate','Build','Prepare')][string]$Action = 'Plan',
    [ValidateSet('api','admin','storefront')][string[]]$App,
    [ValidateSet('qa','production')][string]$Target = 'production',
    [string]$Base = 'origin/main',
    [string]$Commit = 'HEAD',
    [string]$ApiFilter,
    [string]$InfrastructureFilter,
    [switch]$Types,
    [switch]$Install,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Set-Location -LiteralPath $root
$frontend = @{ admin = 'frontend/freshmooz-admin'; storefront = 'frontend/freshmooz-web' }

function Invoke-Step([string]$Program, [string[]]$Arguments) {
    Write-Host "$Program $($Arguments -join ' ')"
    if ($DryRun) { return }
    $timer = [Diagnostics.Stopwatch]::StartNew()
    & $Program @Arguments
    $code = $LASTEXITCODE
    Write-Host "Exit $code in $($timer.Elapsed)"
    if ($code) { throw "$Program failed with exit $code" }
}

$resolved = git rev-parse --verify "$Commit^{commit}"
if ($LASTEXITCODE) { throw 'Commit could not be resolved.' }
if ($Action -eq 'Prepare') {
    $changed = @(git diff --name-only $Base $resolved)
} else {
    $changed = @(git diff --name-only $Base)
    if ($LASTEXITCODE) { throw 'Git change detection failed.' }
    $changed += @(git ls-files --others --exclude-standard)
}
if ($LASTEXITCODE) { throw 'Git change detection failed.' }
if (-not $App) {
    $App = @(
        if ($changed -match '^(backend/|global\.json$|\.config/dotnet-tools\.json$)') { 'api' }
        if ($changed -match '^frontend/(freshmooz-admin/|ui-core/|public/)') { 'admin' }
        if ($changed -match '^frontend/(freshmooz-web/|public/)') { 'storefront' }
    )
}
if ($changed -match '^frontend/src/') { Write-Warning 'Review legacy frontend changes separately. It has no managed production release.' }
Write-Host "Action $Action | Applications $($App -join ', ') | Commit $resolved"
if ($Action -eq 'Plan' -or !$App) { return }

foreach ($application in ($App | Select-Object -Unique)) {
    $artifact = Join-Path $root ".artifacts/commerce/$resolved/$application"
    if ($Target -eq 'qa' -and $application -ne 'api') { $artifact = Join-Path $root ".artifacts/commerce/$resolved/qa/$application" }
    $source = $root
    if ($Action -eq 'Prepare') {
        if (!$DryRun -and $application -ne 'api' -and !$IsLinux) {
            throw 'Prepare production frontend artifacts on Linux with the approved Node.js runtime.'
        }
        if (!$DryRun -and $application -ne 'api') {
            # Next inlines these at build time. Do not inherit arbitrary public endpoints.
            Get-ChildItem Env:NEXT_PUBLIC_* | ForEach-Object { Remove-Item -LiteralPath "Env:$($_.Name)" }
            if ($Target -eq 'qa') {
                $env:NEXT_PUBLIC_API_BASE = 'https://qa-api.smartsofto.com'
                $env:NEXT_PUBLIC_STORE_API_BASE = $env:NEXT_PUBLIC_API_BASE
                $env:NEXT_PUBLIC_PRODUCT_MEDIA_BASE = "$env:NEXT_PUBLIC_API_BASE/product-media"
            }
            $nodeVersion = node --version
            if ($LASTEXITCODE -or $nodeVersion -ne 'v24.24.0') {
                throw 'Prepare production frontend artifacts with the pinned Node.js v24.24.0 runtime.'
            }
        }
        $source = Join-Path $artifact 'source'
        if (!$DryRun) {
            if (Test-Path -LiteralPath $artifact) { throw "Release output already exists: $artifact" }
            New-Item -ItemType Directory -Path $source -Force | Out-Null
        }
        $archive = Join-Path $artifact 'source.tar'
        if ($application -eq 'api') {
            $sdkFile = git ls-tree --name-only $resolved -- global.json
            if ($LASTEXITCODE) { throw 'Could not inspect the release SDK configuration.' }
            $paths = @('backend')
            if ($sdkFile) { $paths += $sdkFile }
        } else {
            $paths = @($frontend[$application], 'frontend/public', 'frontend/ui-core')
        }
        Invoke-Step git (@('archive', '--format=tar', "--output=$archive", $resolved, '--') + $paths)
        Invoke-Step tar @('-xf', $archive, '-C', $source)
    }

    if ($application -eq 'api') {
        if ($Action -eq 'Validate') {
            if (!$ApiFilter -and !$InfrastructureFilter) { throw 'Select a focused test filter for each relevant test project.' }
            foreach ($suite in @(@{ Name = 'Api'; Filter = $ApiFilter }, @{ Name = 'Infrastructure'; Filter = $InfrastructureFilter })) {
                if ($suite.Filter) {
                    Invoke-Step dotnet @('test', "backend/SmartSofto.Commerce.$($suite.Name).Tests", '--filter', $suite.Filter,
                        '--results-directory', (Join-Path $artifact 'checks'), '--logger', "trx;LogFileName=$($suite.Name).trx")
                }
            }
        } elseif ($Action -eq 'Build') {
            Invoke-Step dotnet @('build', 'backend/SmartSofto.Commerce.Api', '--configuration', 'Release')
        } else {
            $published = Join-Path $artifact 'publish'
            if (!$DryRun) { Push-Location -LiteralPath $source }
            try {
                Invoke-Step dotnet @('publish', (Join-Path $source 'backend/SmartSofto.Commerce.Api'), '--configuration', 'Release',
                    '--runtime', 'linux-x64', '--self-contained', 'true', '--output', $published)
            } finally { if (!$DryRun) { Pop-Location } }
            Invoke-Step tar @('--exclude=appsettings*.json', '--exclude=web.config', '-czf', (Join-Path $artifact 'release.tar.gz'), '-C', $published, '.')
        }
    } else {
        $appPath = Join-Path $source $frontend[$application]
        if (!$DryRun) { Push-Location -LiteralPath $appPath }
        try {
            if ($Action -eq 'Prepare' -or $Install) { Invoke-Step npm @('ci', '--include=dev', '--no-audit', '--no-fund') }
            if ($Action -eq 'Validate') {
                $prefix = $frontend[$application] + '/'
                $lintFiles = @($changed | Sort-Object -Unique | Where-Object {
                    $_.StartsWith($prefix) -and $_ -match '\.[cm]?[jt]sx?$' -and (Test-Path -LiteralPath (Join-Path $root $_) -PathType Leaf)
                } | ForEach-Object { $_.Substring($prefix.Length) })
                if ($lintFiles.Count) { Invoke-Step node (@('node_modules/eslint/bin/eslint.js', '--') + $lintFiles) }
                if ($Types) {
                    Invoke-Step node @('node_modules/next/dist/bin/next', 'typegen')
                    Invoke-Step node @('node_modules/typescript/bin/tsc', '--noEmit', '--incremental', 'false')
                }
            } else { Invoke-Step npm @('run', 'build') }
        } finally { if (!$DryRun) { Pop-Location } }
        if ($Action -eq 'Prepare') {
            Invoke-Step tar @('-czf', (Join-Path $artifact 'release.tar.gz'), '-C', $source, 'frontend')
        }
    }

    if ($Action -eq 'Prepare') {
        Write-Host "Write release manifest in $artifact"
        if (!$DryRun) {
            $digest = (Get-FileHash -LiteralPath (Join-Path $artifact 'release.tar.gz')).Hash.ToLowerInvariant()
            $nodeVersion = if ($application -eq 'api') { '-' } else { (node --version) }
            Set-Content -LiteralPath (Join-Path $artifact 'MANIFEST') -Value "$resolved $application $digest $nodeVersion" -Encoding ascii
            Get-Content -LiteralPath (Join-Path $artifact 'MANIFEST')
        }
    }
}
