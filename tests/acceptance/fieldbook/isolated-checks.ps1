# Start only from the local fieldbook. Never use ambient database credentials.
param([ValidateSet('Api','Infrastructure')]$Project, [Parameter(Mandatory)][string]$Run, [Parameter(Mandatory)][string]$Methods)
$ErrorActionPreference='Stop'
if ($Run -notmatch '^\d{13}-[a-f0-9-]{36}$' -or $Methods -notmatch '^[A-Za-z0-9_.,]+$') { throw 'Invalid selection' }
Set-Location "$PSScriptRoot/../../.."
$results=(Resolve-Path ".artifacts/fieldbook/runs/$Run").Path
$pg='C:\Program Files\PostgreSQL\15\bin'
$env:DOTNET_ROOT=(Resolve-Path '.artifacts/task11a/sdk').Path
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:FIELDBOOK_BROWSER=Join-Path $PSScriptRoot 'fulfillment.cjs'
$dir=Join-Path $results ('pg-'+[guid]::NewGuid().ToString('N'))
# Let Windows exclude reserved and occupied ports. pg_ctl must still bind successfully.
$probe=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
try { $probe.Start(); $port=$probe.LocalEndpoint.Port } finally { $probe.Stop() }
$started=$false
try {
    $env:PGPASSWORD=[guid]::NewGuid().ToString('N')+[guid]::NewGuid().ToString('N')
    $file=[IO.Path]::GetTempFileName()
    try {
        [IO.File]::WriteAllText($file,$env:PGPASSWORD,[Text.Encoding]::ASCII)
        & "$pg/initdb.exe" -D $dir -U postgres -A scram-sha-256 "--pwfile=$file" --encoding=UTF8 --locale=C --no-sync
    } finally { Remove-Item -LiteralPath $file -Force }
    if ($LASTEXITCODE) {throw 'Cluster initialization failed'}
    & "$pg/pg_ctl.exe" -D $dir -l "$results/cluster.log" -o "-h 127.0.0.1 -p $port -c shared_buffers=24MB" -w start
    if ($LASTEXITCODE) {throw 'Cluster unavailable'}
    $started=$true
    $base="Host=127.0.0.1;Port=$port;Username=postgres;Password=$env:PGPASSWORD;Database="
    $env:SMARTSOFTO_ORDER_EMAIL_TEST_POSTGRES=$null # Select the private SQLite test fixture.
    $env:SMARTSOFTO_INVENTORY_TEST_POSTGRES=$base+'postgres'
    $env:SMARTSOFTO_RAZORPAY_TEST_POSTGRES=$base+'postgres'
    $env:FRESHMOOZ_PROMOTIONS_TEST_POSTGRES=$base+'freshmooz_promotions_concurrency'
    $env:SMARTSOFTO_CRITICAL_WRITES_TEST_POSTGRES=$base+'smartsofto_critical_writes_test'
    $filter=($Methods.Split(',') | ForEach-Object {"FullyQualifiedName~$_"}) -join '|'
    & "$env:DOTNET_ROOT/dotnet.exe" test "backend/SmartSofto.Commerce.$Project.Tests" --no-restore --filter $filter --results-directory $results --logger "trx;LogFileName=$Project.trx"
    $code=$LASTEXITCODE
} finally {
    if($started){
        & "$pg/pg_ctl.exe" -D $dir -m fast -w stop
        if ($LASTEXITCODE) {throw 'Check disposable cluster before cleanup'}
    }
    if((Test-Path -LiteralPath $dir) -and (Resolve-Path -LiteralPath $dir).Path -eq $dir -and (Split-Path $dir -Parent) -eq $results -and !((Get-Item -LiteralPath $dir).Attributes -band [IO.FileAttributes]::ReparsePoint)){
        Remove-Item -LiteralPath $dir -Recurse -Force
    }
}
exit $code
