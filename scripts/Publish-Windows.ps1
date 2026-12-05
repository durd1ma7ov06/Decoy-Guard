param(
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [switch]$SelfContained = $true
)

$ErrorActionPreference = "Stop"

$root = Resolve-Path "$PSScriptRoot\.."
$outDir = Join-Path $root "publish\$Runtime"
$scFlag = if ($SelfContained) { "true" } else { "false" }

New-Item -ItemType Directory -Path $outDir -Force | Out-Null

Write-Host "DecoyGuard.Api paketlanmoqda ($Runtime, self-contained=$scFlag)..."
dotnet publish "$root\src\DecoyGuard.Api\DecoyGuard.Api.csproj" `
    -c $Configuration -r $Runtime --self-contained $scFlag `
    -o (Join-Path $outDir "Api")

$envPath = Join-Path $root ".env"
if (Test-Path $envPath) {
    Copy-Item $envPath (Join-Path $outDir "Api\.env") -Force
}

Write-Host "DecoyGuard.Desktop paketlanmoqda ($Runtime, self-contained=$scFlag)..."
dotnet publish "$root\src\DecoyGuard.Desktop\DecoyGuard.Desktop.csproj" `
    -c $Configuration -r $Runtime --self-contained $scFlag `
    -o (Join-Path $outDir "Desktop")

$isccCandidates = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
)
$iscc = $isccCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1

if ($iscc) {
    Write-Host "Windows o'rnatuvchi (DecoyGuard-Setup-x64.exe) yig'ilmoqda..."
    & $iscc "$PSScriptRoot\DecoyGuard.iss"
    Write-Host "Installer tayyor: $root\publish\installer\DecoyGuard-Setup-x64.exe"
} else {
    Write-Host "Paketlash yakunlandi: $outDir (Inno Setup topilmadi)"
}
