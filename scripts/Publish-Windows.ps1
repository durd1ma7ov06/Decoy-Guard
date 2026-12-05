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
if ($LASTEXITCODE -ne 0) { throw "API paketlashda xatolik yuz berdi." }

Write-Host "DecoyGuard.Desktop paketlanmoqda ($Runtime, self-contained=$scFlag)..."
dotnet publish "$root\src\DecoyGuard.Desktop\DecoyGuard.Desktop.csproj" `
    -c $Configuration -r $Runtime --self-contained $scFlag `
    -o (Join-Path $outDir "Desktop")
if ($LASTEXITCODE -ne 0) { throw "Desktop paketlashda xatolik yuz berdi." }

Write-Host "DecoyGuard.MonitorService paketlanmoqda ($Runtime, self-contained=$scFlag)..."
dotnet publish "$root\src\DecoyGuard.MonitorService\DecoyGuard.MonitorService.csproj" `
    -c $Configuration -r $Runtime --self-contained $scFlag `
    -o (Join-Path $outDir "MonitorService")
if ($LASTEXITCODE -ne 0) { throw "MonitorService paketlashda xatolik yuz berdi." }

# A previous publish may contain a copied secret. Remove it before packaging.
foreach ($path in @((Join-Path $outDir "Api\.env"), (Join-Path $outDir "Desktop\.env"), (Join-Path $outDir "MonitorService\.env"))) {
    if (Test-Path -LiteralPath $path) {
        Remove-Item -LiteralPath $path -Force
    }
}

$secretFiles = @(Get-ChildItem -LiteralPath $outDir -Recurse -Force -File | Where-Object {
    $_.Name -eq ".env" -or $_.Name -eq "appsettings.Local.json"
})
if ($secretFiles.Count -gt 0) {
    throw "Paketlash to'xtatildi: publish papkasida maxfiy konfiguratsiya fayli bor."
}

$isccCandidates = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
)
$iscc = $isccCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1

if ($iscc) {
    Write-Host "Windows o'rnatuvchi (DecoyGuard-Setup-x64.exe) yig'ilmoqda..."
    & $iscc "$PSScriptRoot\DecoyGuard.iss"
    if ($LASTEXITCODE -ne 0) { throw "Windows o'rnatuvchi yig'ilmadi." }
    Write-Host "Installer tayyor: $root\publish\installer\DecoyGuard-Setup-x64.exe"
} else {
    Write-Host "Paketlash yakunlandi: $outDir (Inno Setup topilmadi)"
}
