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

$apiUrl = if ($env:DECOYGUARD_API_URL) { $env:DECOYGUARD_API_URL } else { "http://127.0.0.1:5077" }
$root = Resolve-Path "$PSScriptRoot\.."

Write-Host "DecoyGuard API ishga tushirilmoqda ($apiUrl)..."
$apiProc = Start-Process -FilePath "dotnet" `
    -ArgumentList "run --project `"$root\src\DecoyGuard.Api\DecoyGuard.Api.csproj`" --urls $apiUrl" `
    -PassThru -WindowStyle Hidden

$ready = $false
for ($i = 0; $i -lt 30; $i++) {
    Start-Sleep -Seconds 1
    try {
        $resp = Invoke-RestMethod -Uri "$apiUrl/health/ready" -Method Get -TimeoutSec 2
        if ($resp.status -eq "ready") {
            $ready = $true
            break
        }
    } catch {
        # Wait for API startup
    }
}

if (-not $ready) {
    Write-Warning "API tayyorlik tekshiruvidan o'tmadi. PostgreSQL ishlayotganini tekshiring."
} else {
    Write-Host "API va PostgreSQL tayyor. WPF ilovasi ishga tushirilmoqda..."
}

try {
    & dotnet run --project "$root\src\DecoyGuard.Desktop\DecoyGuard.Desktop.csproj"
} finally {
    if ($apiProc -and -not $apiProc.HasExited) {
        Stop-Process -Id $apiProc.Id -Force
    }
}

