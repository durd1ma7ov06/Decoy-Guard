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
$demoPasswords = @(
    $env:DECOYGUARD_DEMO_EMPLOYEE_PASSWORD,
    $env:DECOYGUARD_DEMO_AUDITOR_PASSWORD,
    $env:DECOYGUARD_DEMO_OPERATOR_PASSWORD
)

if ([string]::IsNullOrWhiteSpace($pgPass) -or [string]::IsNullOrWhiteSpace($runtimePass)) {
    Write-Error "POSTGRES_PASSWORD va DECOYGUARD_RUNTIME_PASSWORD .env faylida ko'rsatilishi kerak."
    exit 1
}

if (($demoPasswords | Where-Object { [string]::IsNullOrWhiteSpace($_) -or $_.Length -lt 12 -or $_.StartsWith('CHANGE_ME_') }).Count -gt 0 -or
    ($demoPasswords | Select-Object -Unique).Count -ne 3) {
    Write-Error "Uchta alohida, kamida 12 belgili DECOYGUARD_DEMO_*_PASSWORD qiymatini .env faylida belgilang."
    exit 1
}

$env:PGPASSWORD = $pgPass
$migrationsDir = Resolve-Path "$PSScriptRoot\..\db\migrations"

Write-Host "PostgreSQL tayyorligi tekshirilmoqda ($pgHost`:$pgPort/$pgDb)..."
$psqlCommand = Get-Command psql -ErrorAction SilentlyContinue
if (-not $psqlCommand) {
    $localPsql = Join-Path $env:ProgramFiles "PostgreSQL\18\bin\psql.exe"
    if (Test-Path -LiteralPath $localPsql) {
        $psqlCommand = $localPsql
    }
}
$useDocker = -not $psqlCommand
if ($useDocker -and -not (Get-Command docker -ErrorAction SilentlyContinue)) {
    Write-Error "psql yoki Docker topilmadi. PostgreSQL 18 mijozini o'rnating."
    exit 1
}

if (-not $useDocker) {
    & $psqlCommand -h $pgHost -p $pgPort -U $pgUser -d $pgDb -c "SELECT 1;" | Out-Null
} else {
    docker exec decoyguard-postgres pg_isready -U $pgUser -d $pgDb | Out-Null
}
if ($LASTEXITCODE -ne 0) { throw "PostgreSQL tayyor emas." }

$files = Get-ChildItem -Path $migrationsDir -Filter "*.sql" | Sort-Object Name
foreach ($file in $files) {
    Write-Host "Migratsiya tekshirilmoqda: $($file.Name)"
    $checkSql = "SELECT 1 FROM information_schema.tables WHERE table_name = 'schema_migrations';"
    $hasTable = if ($useDocker) {
        docker exec -i decoyguard-postgres psql -U $pgUser -d $pgDb -tAc $checkSql
    } else {
        & $psqlCommand -h $pgHost -p $pgPort -U $pgUser -d $pgDb -tAc $checkSql
    }
    if ($LASTEXITCODE -ne 0) { throw "Migratsiya holatini tekshirishda xatolik yuz berdi." }

    if ("$hasTable".Trim() -eq "1") {
        $applied = if ($useDocker) {
            docker exec -i decoyguard-postgres psql -U $pgUser -d $pgDb -tAc "SELECT 1 FROM schema_migrations WHERE version = '$($file.Name)';"
        } else {
            & $psqlCommand -h $pgHost -p $pgPort -U $pgUser -d $pgDb -tAc "SELECT 1 FROM schema_migrations WHERE version = '$($file.Name)';"
        }
        if ($LASTEXITCODE -ne 0) { throw "Migratsiya versiyasini tekshirishda xatolik yuz berdi." }
        if ("$applied".Trim() -eq "1") {
            Write-Host "  -> Allaqachon qo'llangan, o'tkazib yuborildi."
            continue
        }
    }

    if ($useDocker) {
        Get-Content $file.FullName -Raw | docker exec -i decoyguard-postgres psql -v ON_ERROR_STOP=1 -U $pgUser -d $pgDb
        if ($LASTEXITCODE -ne 0) { throw "Migratsiya bajarilmadi: $($file.Name)" }
        docker exec -i decoyguard-postgres psql -v ON_ERROR_STOP=1 -U $pgUser -d $pgDb -c "INSERT INTO schema_migrations (version) VALUES ('$($file.Name)') ON CONFLICT DO NOTHING;"
    } else {
        & $psqlCommand -v ON_ERROR_STOP=1 -h $pgHost -p $pgPort -U $pgUser -d $pgDb -f $file.FullName
        if ($LASTEXITCODE -ne 0) { throw "Migratsiya bajarilmadi: $($file.Name)" }
        & $psqlCommand -v ON_ERROR_STOP=1 -h $pgHost -p $pgPort -U $pgUser -d $pgDb -c "INSERT INTO schema_migrations (version) VALUES ('$($file.Name)') ON CONFLICT DO NOTHING;"
    }
    if ($LASTEXITCODE -ne 0) { throw "Migratsiya versiyasi saqlanmadi: $($file.Name)" }
}

$roleSql = "ALTER ROLE $runtimeUser WITH LOGIN PASSWORD '$($runtimePass.Replace("'", "''"))';"
if ($useDocker) {
    $roleSql | docker exec -i decoyguard-postgres psql -v ON_ERROR_STOP=1 -U $pgUser -d $pgDb
} else {
    $roleSql | & $psqlCommand -v ON_ERROR_STOP=1 -h $pgHost -p $pgPort -U $pgUser -d $pgDb
}
if ($LASTEXITCODE -ne 0) { throw "Runtime rolini sozlashda xatolik yuz berdi." }

Write-Host "Demo foydalanuvchilar va hujjatlar kiritilmoqda..."
if (Get-Command dotnet -ErrorAction SilentlyContinue) {
    dotnet run --project "$PSScriptRoot\..\src\DecoyGuard.Api\DecoyGuard.Api.csproj" `
        -c Release --no-launch-profile -- --seed
    if ($LASTEXITCODE -ne 0) { throw "Demo ma'lumotlarini kiritishda xatolik yuz berdi." }
} else {
    throw "dotnet topilmadi. Demo ma'lumotlari kiritilmadi."
}

Write-Host "Baza va migratsiyalar muvaffaqiyatli tayyorlandi."
