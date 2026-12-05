$ErrorActionPreference = "Stop"
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Bu skriptni administrator PowerShell oynasida ishga tushiring."
}

$service = Get-Service -Name "DecoyGuardMonitor" -ErrorAction SilentlyContinue
if ($service) {
    if ($service.Status -ne "Stopped") {
        Stop-Service -Name "DecoyGuardMonitor" -Force
        $service.WaitForStatus("Stopped", [TimeSpan]::FromSeconds(30))
    }
    & sc.exe delete DecoyGuardMonitor | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "DecoyGuardMonitor xizmati o'chirilmadi." }
}

$serviceEnv = Join-Path $env:ProgramData "DecoyGuard\service.env"
if (Test-Path -LiteralPath $serviceEnv) {
    Remove-Item -LiteralPath $serviceEnv -Force
}
Write-Host "DecoyGuardMonitor xizmati o'chirildi. Windows audit siyosati va tuzoq fayllar saqlandi."
