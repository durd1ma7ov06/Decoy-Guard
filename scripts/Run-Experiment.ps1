param(
    [ValidateSet("A", "B")]
    [string]$Variant = "A",
    [int]$Iterations = 10,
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

$root = Resolve-Path "$PSScriptRoot\.."
$apiUrl = if ($env:DECOYGUARD_API_URL) { $env:DECOYGUARD_API_URL } else { "http://127.0.0.1:5077" }

Write-Host "API tekshirilmoqda ($apiUrl)..."
$apiProc = $null
$ready = $false
try {
    $r = Invoke-RestMethod -Uri "$apiUrl/health/ready" -Method Get -TimeoutSec 2
    if ($r.status -eq "ready") { $ready = $true }
} catch { }

if (-not $ready) {
    Write-Host "API vaqtincha ishga tushirilmoqda..."
    $apiProc = Start-Process -FilePath "dotnet" `
        -ArgumentList "run --project `"$root\src\DecoyGuard.Api\DecoyGuard.Api.csproj`" --urls $apiUrl" `
        -PassThru -WindowStyle Hidden

    for ($i = 0; $i -lt 30; $i++) {
        Start-Sleep -Seconds 1
        try {
            $r = Invoke-RestMethod -Uri "$apiUrl/health/ready" -Method Get -TimeoutSec 2
            if ($r.status -eq "ready") { $ready = $true; break }
        } catch { }
    }
}

if (-not $ready) {
    if ($apiProc -and -not $apiProc.HasExited) { Stop-Process -Id $apiProc.Id -Force }
    Write-Error "API tayyor bo'lmadi."
    exit 1
}

try {
    & dotnet run --project "$root\src\DecoyGuard.Desktop\DecoyGuard.Desktop.csproj" -- --experiment $Variant $Iterations
} finally {
    if ($apiProc -and -not $apiProc.HasExited) {
        Stop-Process -Id $apiProc.Id -Force
    }
}
