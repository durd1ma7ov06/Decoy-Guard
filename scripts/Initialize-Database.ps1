param(
    [string]$EnvFile = "$PSScriptRoot\..\.env"
)

$ErrorActionPreference = "Stop"

if (Test-Path $EnvFile) {
    Get-Content $EnvFile | ForEach-Object {
        if ($_ -match '^\s*([^#][^=]+)=(.*)$') {
            [Environment]::SetEnvironmentVariable($matches[1].Trim(), $matches[2].Trim(), "Process")
        }
    }
}

$pgHost = if ($env:POSTGRES_HOST) { $env:POSTGRES_HOST } else { "127.0.0.1" }
$pgPort = if ($env:POSTGRES_PORT) { $env:POSTGRES_PORT } else { "5432" }
$pgDb = if ($env:POSTGRES_DB) { $env:POSTGRES_DB } else { "decoyguard" }
$pgUser = if ($env:POSTGRES_USER) { $env:POSTGRES_USER } else { "decoyguard_owner" }
$pgPass = $env:POSTGRES_PASSWORD
$runtimeUser = if ($env:DECOYGUARD_RUNTIME_USER) { $env:DECOYGUARD_RUNTIME_USER } else { "app_runtime" }
$runtimePass = $env:DECOYGUARD_RUNTIME_PASSWORD

if ([string]::IsNullOrWhiteSpace($pgPass) -or [string]::IsNullOrWhiteSpace($runtimePass)) {
    Write-Error "POSTGRES_PASSWORD va DECOYGUARD_RUNTIME_PASSWORD .env faylida ko'rsatilishi kerak."
    exit 1
}

$env:PGPASSWORD = $pgPass
$migrationsDir = Resolve-Path "$PSScriptRoot\..\db\migrations"

Write-Host "PostgreSQL tayyorligi tekshirilmoqda ($pgHost`:$pgPort/$pgDb)..."
$useDocker = -not (Get-Command psql -ErrorAction SilentlyContinue)

if (-not $useDocker) {
    psql -h $pgHost -p $pgPort -U $pgUser -d $pgDb -c "SELECT 1;" | Out-Null
} else {
    docker exec decoyguard-postgres pg_isready -U $pgUser -d $pgDb | Out-Null
}

$files = Get-ChildItem -Path $migrationsDir -Filter "*.sql" | Sort-Object Name
foreach ($file in $files) {
    Write-Host "Migratsiya tekshirilmoqda: $($file.Name)"
    $checkSql = "SELECT 1 FROM information_schema.tables WHERE table_name = 'schema_migrations';"
    $hasTable = if ($useDocker) {
        docker exec -i decoyguard-postgres psql -U $pgUser -d $pgDb -tAc $checkSql
    } else {
        psql -h $pgHost -p $pgPort -U $pgUser -d $pgDb -tAc $checkSql
    }

    if ("$hasTable".Trim() -eq "1") {
        $applied = if ($useDocker) {
            docker exec -i decoyguard-postgres psql -U $pgUser -d $pgDb -tAc "SELECT 1 FROM schema_migrations WHERE version = '$($file.Name)';"
        } else {
            psql -h $pgHost -p $pgPort -U $pgUser -d $pgDb -tAc "SELECT 1 FROM schema_migrations WHERE version = '$($file.Name)';"
        }
        if ("$applied".Trim() -eq "1") {
            Write-Host "  -> Allaqachon qo'llangan, o'tkazib yuborildi."
            continue
        }
    }

    if ($useDocker) {
        Get-Content $file.FullName -Raw | docker exec -i decoyguard-postgres psql -v ON_ERROR_STOP=1 -U $pgUser -d $pgDb
        docker exec -i decoyguard-postgres psql -v ON_ERROR_STOP=1 -U $pgUser -d $pgDb -c "INSERT INTO schema_migrations (version) VALUES ('$($file.Name)') ON CONFLICT DO NOTHING;"
    } else {
        psql -v ON_ERROR_STOP=1 -h $pgHost -p $pgPort -U $pgUser -d $pgDb -f $file.FullName
        psql -v ON_ERROR_STOP=1 -h $pgHost -p $pgPort -U $pgUser -d $pgDb -c "INSERT INTO schema_migrations (version) VALUES ('$($file.Name)') ON CONFLICT DO NOTHING;"
    }
}

$roleSql = "ALTER ROLE $runtimeUser WITH LOGIN PASSWORD '$($runtimePass.Replace("'", "''"))';"
if ($useDocker) {
    docker exec -i decoyguard-postgres psql -v ON_ERROR_STOP=1 -U $pgUser -d $pgDb -c $roleSql
} else {
    psql -v ON_ERROR_STOP=1 -h $pgHost -p $pgPort -U $pgUser -d $pgDb -c $roleSql
}

Write-Host "Demo foydalanuvchilar va hujjatlar kiritilmoqda..."
$env:DECOYGUARD_OWNER_CONNECTION = "Host=$pgHost;Port=$pgPort;Database=$pgDb;Username=$pgUser;Password=$pgPass"
if (Get-Command dotnet -ErrorAction SilentlyContinue) {
    dotnet run --project "$PSScriptRoot\..\src\DecoyGuard.Api\DecoyGuard.Api.csproj" -- --seed
}

Write-Host "Baza va migratsiyalar muvaffaqiyatli tayyorlandi."
