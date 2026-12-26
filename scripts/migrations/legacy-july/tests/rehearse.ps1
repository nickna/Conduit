#Requires -Version 7.0
# Run from the repository root after building ConduitLLM.Migrator -c Release.
# All SQL (including failure injections) targets a new local PostgreSQL container.
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$migrator = (Resolve-Path 'tools/ConduitLLM.Migrator/bin/Release/net11.0/ConduitLLM.Migrator.dll').Path
$endpoint = if ($env:DOCKER_HOST) { $env:DOCKER_HOST } else { docker context inspect --format '{{.Endpoints.docker.Host}}' }
if ($endpoint -notmatch '^(npipe|unix)://') { throw 'Use a local Docker socket' }
$name = 'conduit-july-' + [guid]::NewGuid().ToString('N')
$previousDatabase = $env:DATABASE_URL
$previousPassword = $env:POSTGRES_PASSWORD
$db = 'july_fixture'

function Invoke-FixtureQuery([string]$Query) {
    $rows = $Query | docker exec -i $name psql -XqAt -U postgres -d $db -v ON_ERROR_STOP=1
    if ($LASTEXITCODE) { throw 'Fixture query failed' }
    return $rows
}

function Invoke-FixtureScript([string]$File, [string]$ExpectedError = '', [string]$Target = $db) {
    $rows = docker exec $name psql -XqAt -U postgres -d $db -v ON_ERROR_STOP=1 -v "expected_database=$Target" -v before_activation=yes -f "/opt/$File.sql" 2>&1
    if ($ExpectedError) {
        if (!$LASTEXITCODE -or ($rows | Out-String) -notmatch [regex]::Escape($ExpectedError)) {
            throw "$File did not fail as expected ($ExpectedError)"
        }
    } elseif ($LASTEXITCODE) {
        throw "$File failed $($rows | Out-String)"
    }
}

function Invoke-FixtureMigration {
    $output = dotnet $migrator 2>&1
    if ($LASTEXITCODE) { throw 'Release migration failed on the isolated fixture' }
}

try {
    $env:POSTGRES_PASSWORD = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
    $id = docker run --rm -d --name $name --tmpfs /var/lib/postgresql/data:rw,nosuid,nodev,size=1g --publish 127.0.0.1::5432 --env POSTGRES_PASSWORD --env "POSTGRES_DB=$db" postgres:16.16
    if ($LASTEXITCODE) { throw 'Could not create disposable database' }
    $port = docker port $name 5432/tcp
    if ($port -notmatch '^127\.0\.0\.1:\d+$') { throw 'Expected a private loopback port' }
    $env:DATABASE_URL = "postgresql://postgres:$env:POSTGRES_PASSWORD@$port/$db"
    $ready = $false
    for ($attempt = 0; $attempt -lt 60; $attempt++) {
        docker exec $name pg_isready -h 127.0.0.1 -U postgres -d $db | Out-Null
        if (!$LASTEXITCODE) { $ready = $true; break }
        Start-Sleep -Seconds 1
    }
    if (!$ready) { throw 'PostgreSQL did not become ready' }
    docker cp "$PSScriptRoot/../." "$name`:/opt/"
    if ($LASTEXITCODE) { throw 'Could not copy scripts' }
    Invoke-FixtureScript tests/fixture
    Invoke-FixtureScript stage 'Unexpected target database' 'wrong_target'
    Invoke-FixtureQuery 'INSERT INTO "RequestLogs" VALUES (1)'
    Invoke-FixtureScript stage 'Unsupported populated table'
    Invoke-FixtureQuery 'DELETE FROM "RequestLogs"'
    Invoke-FixtureQuery 'UPDATE "VirtualKeys" SET "CurrentSpend" = 1'
    Invoke-FixtureScript stage 'reviewed opening'
    Invoke-FixtureQuery 'UPDATE "VirtualKeys" SET "CurrentSpend" = 0'
    Invoke-FixtureQuery 'ALTER TABLE "RequestLogs" ADD COLUMN fixture_serial serial'
    Invoke-FixtureScript stage
    Invoke-FixtureScript stage 'Expected a fresh July'
    Invoke-FixtureMigration
    Invoke-FixtureQuery 'UPDATE "MediaRetentionPolicies" SET "PositiveBalanceRetentionDays"=61'
    Invoke-FixtureScript import 'seed values have changed'
    Invoke-FixtureQuery 'UPDATE "MediaRetentionPolicies" SET "PositiveBalanceRetentionDays"=60'

    # Fail after writing providers and catalog, then prove the entire transaction aborted.
    Invoke-FixtureQuery 'ALTER TABLE "VirtualKeys" ADD CONSTRAINT fixture_fault CHECK (false)'
    Invoke-FixtureScript import 'fixture_fault'
    if ((Invoke-FixtureQuery 'SELECT (SELECT count(*) FROM "Models") + (SELECT count(*) FROM "Providers") + (SELECT count(*) FROM "VirtualKeyGroups")') -ne '0') {
        throw 'Partial import survived a late failure'
    }
    Invoke-FixtureQuery 'ALTER TABLE "VirtualKeys" DROP CONSTRAINT fixture_fault'
    Invoke-FixtureScript import
    Invoke-FixtureScript verify
    Invoke-FixtureScript import 'Conversion phase'
    Invoke-FixtureMigration
    Invoke-FixtureScript verify
    if ((Invoke-FixtureQuery 'SELECT count(*) FROM "VirtualKeys" WHERE NOT "IsEnabled" AND "KeyHash"=repeat(''a'',64)') -ne '1' -or
        (Invoke-FixtureQuery 'SELECT count(*) FROM "ModelProviderMappings" WHERE NOT "IsEnabled" AND "ModelAlias"=''fixture-chat''') -ne '1' -or
        (Invoke-FixtureQuery 'SELECT count(*) FROM "Providers" WHERE NOT "IsEnabled"') -ne '1') {
        throw 'Quarantine or mapping failed'
    }

    Invoke-FixtureQuery 'UPDATE "Providers" SET "IsEnabled"=true'
    Invoke-FixtureScript verify 'Converted schema, data or sequence changed'
    Invoke-FixtureScript rollback 'Converted schema, data or sequence changed'
    Invoke-FixtureQuery 'UPDATE "Providers" SET "IsEnabled"=false'
    Invoke-FixtureQuery 'UPDATE legacy."VirtualKeys" SET "CurrentSpend" = 1'
    Invoke-FixtureScript rollback 'legacy archive has changed'
    Invoke-FixtureQuery 'UPDATE legacy."VirtualKeys" SET "CurrentSpend" = 0'

    # No row values change in these probes. Undo each change before checking the next.
    Invoke-FixtureQuery 'ALTER TABLE legacy."VirtualKeys" ENABLE ROW LEVEL SECURITY'
    Invoke-FixtureScript rollback 'legacy archive has changed'
    Invoke-FixtureQuery 'ALTER TABLE legacy."VirtualKeys" DISABLE ROW LEVEL SECURITY'
    Invoke-FixtureQuery 'ALTER TABLE legacy."VirtualKeys" FORCE ROW LEVEL SECURITY'
    Invoke-FixtureScript rollback 'legacy archive has changed'
    Invoke-FixtureQuery 'ALTER TABLE legacy."VirtualKeys" NO FORCE ROW LEVEL SECURITY'
    Invoke-FixtureQuery 'CREATE POLICY fixture_policy ON legacy."VirtualKeys" USING (false)'
    Invoke-FixtureScript rollback 'legacy archive has changed'
    Invoke-FixtureQuery 'DROP POLICY fixture_policy ON legacy."VirtualKeys"'
    Invoke-FixtureQuery 'ALTER SEQUENCE legacy."RequestLogs_fixture_serial_seq" OWNED BY NONE'
    Invoke-FixtureScript rollback 'legacy archive has changed'
    Invoke-FixtureQuery 'ALTER SEQUENCE legacy."RequestLogs_fixture_serial_seq" OWNED BY legacy."RequestLogs".fixture_serial'
    Invoke-FixtureScript verify
    Invoke-FixtureScript rollback
    Invoke-FixtureScript rollback 'No reversible conversion'
    if ((Invoke-FixtureQuery 'SELECT count(*) FROM "VirtualKeys" WHERE "IsEnabled" AND "CurrentSpend" = 0') -ne '1' -or
        (Invoke-FixtureQuery 'SELECT count(*) FROM "ProviderCredentials"') -ne '2' -or
        (Invoke-FixtureQuery 'SELECT count(*) FROM retired_public."VirtualKeys" WHERE NOT "IsEnabled"') -ne '1' -or
        (Invoke-FixtureQuery 'SELECT "MigrationId" FROM "__EFMigrationsHistory"') -ne '20250723043111_InitialCreate') {
        throw 'Original database or retired copy differs after rollback'
    }
    Write-Output 'July conversion, isolation, refusal and rollback checks passed.'
} finally {
    $env:DATABASE_URL = $previousDatabase
    $env:POSTGRES_PASSWORD = $previousPassword
    if ($id -match '^[a-f0-9]{64}$' -and (docker inspect -f '{{.Id}}' $name) -eq $id) {
        docker stop $id | Out-Null
        if ($LASTEXITCODE) { throw "Check disposable container cleanup for $name" }
    }
}
