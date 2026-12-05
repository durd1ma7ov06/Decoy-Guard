$ErrorActionPreference = "Stop"

$demoRoot = Join-Path $env:LOCALAPPDATA "DecoyGuard\demo\files"
$stateDir = Join-Path $env:LOCALAPPDATA "DecoyGuard\state"

if (-not $demoRoot.StartsWith($env:LOCALAPPDATA, [System.StringComparison]::OrdinalIgnoreCase)) {
    Write-Error "Xavfsizlik tekshiruvi: demo yo'li LOCALAPPDATA ichida emas."
    exit 1
}

if (Test-Path $demoRoot) {
    Write-Host "Demo papkasi tozalanmoqda: $demoRoot"
    Remove-Item -Path "$demoRoot\*" -Recurse -Force
} else {
    New-Item -ItemType Directory -Path $demoRoot -Force | Out-Null
}

if (Test-Path $stateDir) {
    Write-Host "Mahalliy navbat va baseline tozalanmoqda: $stateDir"
    Remove-Item -Path "$stateDir\*" -Recurse -Force
}

Write-Host "Demo holati tozalandi. Ilova qayta ishga tushganda sintetik tuzoq fayllar yaratiladi."

