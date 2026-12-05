param(
    [string]$PackageRoot,
    [string]$EnvFile,
    [string]$DataRoot = (Join-Path $env:LOCALAPPDATA "DecoyGuard")
)

$ErrorActionPreference = "Stop"
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Bu skriptni administrator PowerShell oynasida ishga tushiring."
}

if (-not $PackageRoot) {
    $published = Join-Path $PSScriptRoot "..\publish\win-x64"
    $PackageRoot = if (Test-Path (Join-Path $published "MonitorService\DecoyGuard.MonitorService.exe")) {
        $published
    } else {
        Split-Path -Parent $PSScriptRoot
    }
}
if (-not $EnvFile) {
    $repoEnv = Join-Path $PSScriptRoot "..\.env"
    $EnvFile = if (Test-Path $repoEnv) { $repoEnv } else { Join-Path $DataRoot ".env" }
}

$PackageRoot = (Resolve-Path -LiteralPath $PackageRoot).Path
$EnvFile = (Resolve-Path -LiteralPath $EnvFile).Path
$DataRoot = [IO.Path]::GetFullPath($DataRoot)
$programFilesRoot = [IO.Path]::GetFullPath((Join-Path $env:ProgramFiles "."))
if (-not $PackageRoot.StartsWith($programFilesRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw "SYSTEM xizmati faqat Program Files ichidagi o'rnatilgan paketdan ishga tushiriladi. Avval installer orqali o'rnating."
}
$serviceExe = Join-Path $PackageRoot "MonitorService\DecoyGuard.MonitorService.exe"
$apiExe = Join-Path $PackageRoot "Api\DecoyGuard.Api.exe"
if (-not (Test-Path -LiteralPath $serviceExe) -or -not (Test-Path -LiteralPath $apiExe)) {
    throw "MonitorService yoki API paket fayli topilmadi: $PackageRoot"
}
if (Get-Service -Name "DecoyGuardMonitor" -ErrorAction SilentlyContinue) {
    throw "DecoyGuardMonitor allaqachon o'rnatilgan. Avval uni yangilash yoki o'chirish tartibidan foydalaning."
}

New-Item -ItemType Directory -Path $DataRoot -Force | Out-Null
$serviceConfigDir = Join-Path $env:ProgramData "DecoyGuard"
New-Item -ItemType Directory -Path $serviceConfigDir -Force | Out-Null
$systemSid = [Security.Principal.SecurityIdentifier]::new("S-1-5-18")
$adminsSid = [Security.Principal.SecurityIdentifier]::new("S-1-5-32-544")
$usersSid = [Security.Principal.SecurityIdentifier]::new("S-1-5-32-545")
$inherit = [Security.AccessControl.InheritanceFlags]::ContainerInherit -bor [Security.AccessControl.InheritanceFlags]::ObjectInherit
$privateAcl = Get-Acl -LiteralPath $serviceConfigDir
$privateAcl.SetAccessRuleProtection($true, $false)
foreach ($entry in @($privateAcl.Access)) { $privateAcl.PurgeAccessRules($entry.IdentityReference) }
$privateAcl.SetOwner($adminsSid)
foreach ($sid in @($systemSid, $adminsSid)) {
    $privateAcl.SetAccessRule([Security.AccessControl.FileSystemAccessRule]::new(
        $sid, [Security.AccessControl.FileSystemRights]::FullControl, $inherit,
        [Security.AccessControl.PropagationFlags]::None,
        [Security.AccessControl.AccessControlType]::Allow))
}
$privateAcl.SetAccessRule([Security.AccessControl.FileSystemAccessRule]::new(
    $usersSid, [Security.AccessControl.FileSystemRights]::ReadAndExecute, $inherit,
    [Security.AccessControl.PropagationFlags]::None,
    [Security.AccessControl.AccessControlType]::Allow))
Set-Acl -LiteralPath $serviceConfigDir -AclObject $privateAcl
$targetEnv = Join-Path $serviceConfigDir "service.env"
Copy-Item -LiteralPath $EnvFile -Destination $targetEnv -Force
$envAcl = Get-Acl -LiteralPath $targetEnv
$envAcl.SetAccessRuleProtection($true, $false)
foreach ($entry in @($envAcl.Access)) { $envAcl.PurgeAccessRules($entry.IdentityReference) }
$envAcl.SetOwner($adminsSid)
foreach ($sid in @($systemSid, $adminsSid)) {
    $envAcl.SetAccessRule([Security.AccessControl.FileSystemAccessRule]::new(
        $sid, [Security.AccessControl.FileSystemRights]::FullControl,
        [Security.AccessControl.AccessControlType]::Allow))
}
Set-Acl -LiteralPath $targetEnv -AclObject $envAcl
$stateDir = Join-Path $serviceConfigDir "state"
New-Item -ItemType Directory -Path $stateDir -Force | Out-Null
$stateAcl = Get-Acl -LiteralPath $stateDir
$stateAcl.SetAccessRuleProtection($true, $false)
foreach ($entry in @($stateAcl.Access)) { $stateAcl.PurgeAccessRules($entry.IdentityReference) }
$stateAcl.SetOwner($adminsSid)
foreach ($rule in $privateAcl.Access) { $stateAcl.SetAccessRule($rule) }
Set-Acl -LiteralPath $stateDir -AclObject $stateAcl

# Baseline fayli birinchi ishga tushishda yaratiladi; keyingi ishga tushishlarda eski hash saqlanadi.
& $serviceExe --prepare --data-root $DataRoot
if ($LASTEXITCODE -ne 0) { throw "Tuzoq baseline tayyorlanmadi." }
$userBaseline = Join-Path $DataRoot "state\baseline.json"
$protectedBaseline = Join-Path $stateDir "baseline.json"
Copy-Item -LiteralPath $userBaseline -Destination $protectedBaseline -Force

# Audit File System subcategory GUID: Windows tilidan qat'i nazar ishlaydi.
$fileSystemAuditGuid = "{0CCE921D-69AE-11D9-BED3-505054503030}"
& auditpol.exe /set "/subcategory:$fileSystemAuditGuid" /success:enable
if ($LASTEXITCODE -ne 0) { throw "Windows File System audit siyosati yoqilmadi." }

$snapshot = Get-Content -LiteralPath (Join-Path $DataRoot "state\baseline.json") -Raw | ConvertFrom-Json
$everyone = [Security.Principal.SecurityIdentifier]::new("S-1-1-0")
foreach ($decoy in $snapshot.Decoys) {
    $path = Join-Path $decoy.RootPath $decoy.RelativePath
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Tuzoq fayl topilmadi: $path"
    }
    $acl = Get-Acl -LiteralPath $path -Audit
    $exists = @($acl.Audit | Where-Object {
        $_.IdentityReference.Translate([Security.Principal.SecurityIdentifier]).Value -eq $everyone.Value -and
        ($_.FileSystemRights -band [Security.AccessControl.FileSystemRights]::ReadData) -ne 0 -and
        ($_.AuditFlags -band [Security.AccessControl.AuditFlags]::Success) -ne 0
    }).Count -gt 0
    if (-not $exists) {
        $rule = [Security.AccessControl.FileSystemAuditRule]::new(
            $everyone,
            [Security.AccessControl.FileSystemRights]::ReadData,
            [Security.AccessControl.AuditFlags]::Success)
        $acl.AddAuditRule($rule)
        Set-Acl -LiteralPath $path -AclObject $acl
    }
}

$binaryPath = '"{0}" --service --data-root "{1}" --state-root "{2}" --env-file "{3}" --api-exe "{4}"' -f `
    $serviceExe, $DataRoot, $serviceConfigDir, $targetEnv, $apiExe
New-Service -Name "DecoyGuardMonitor" -BinaryPathName $binaryPath `
    -DisplayName "DecoyGuard fayl kuzatuv xizmati" -StartupType Automatic | Out-Null
& sc.exe failure DecoyGuardMonitor reset= 86400 actions= restart/5000/restart/5000/restart/5000 | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Windows xizmatini avtomatik qayta ishga tushirish sozlanmadi." }
Start-Service -Name "DecoyGuardMonitor"
Start-Sleep -Seconds 2
$service = Get-Service -Name "DecoyGuardMonitor"
if ($service.Status -ne "Running") {
    throw "Xizmat ishlamadi. Jurnal: $(Join-Path $serviceConfigDir 'logs\monitor-service.log')"
}
Write-Host "DecoyGuardMonitor ishlayapti. Holat: $($service.Status)."
