param([ValidateSet('Debug','Release')][string]$Configuration='Release')
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
if (Get-Process Revit -ErrorAction SilentlyContinue) { throw 'Close Revit before updating the development package.' }
$registration = Join-Path $env:APPDATA 'Autodesk/Revit/Addins/2026/ArchVizStudio.addin'
if (!(Test-Path -LiteralPath $registration)) { throw 'No registered ArchViz Studio development package. Use Prepare-Revit2026.ps1 -Register first.' }
if ((Get-Item -LiteralPath $registration).Length -gt 16384) { throw 'Unexpected registration size.' }
$readerSettings = [Xml.XmlReaderSettings]::new()
$readerSettings.DtdProcessing = [Xml.DtdProcessing]::Prohibit
$readerSettings.XmlResolver = $null
$reader = [Xml.XmlReader]::Create($registration, $readerSettings)
try { $manifest = [Xml.XmlDocument]::new(); $manifest.XmlResolver = $null; $manifest.Load($reader) } finally { $reader.Dispose() }
$addin = $manifest.SelectSingleNode('/RevitAddIns/AddIn')
if ($manifest.SelectNodes('/RevitAddIns/AddIn').Count -ne 1 -or $addin.Name -ne 'ArchViz Studio Gate 0' -or $addin.AddInId -ne '5F937C99-CE65-48A6-8ED6-0C3A077D99D1' -or $addin.FullClassName -ne 'RevitBridge.Application' -or $addin.VendorId -ne 'RKAV') {
    throw 'Registration identity is not the expected ArchViz Studio Gate 0 development add-in.'
}
$assembly = [IO.Path]::GetFullPath([string]$addin.Assembly)
$package = Split-Path $assembly -Parent
$allowedRoot = [IO.Path]::GetFullPath((Join-Path $repo '.artifacts')) + [IO.Path]::DirectorySeparatorChar
if (!$package.StartsWith($allowedRoot, [StringComparison]::OrdinalIgnoreCase) -or [IO.Path]::GetFileName($assembly) -ne 'RevitBridge.2026.dll' -or !(Test-Path -LiteralPath $assembly)) {
    throw 'Registered assembly must be an existing development package within this workspace .artifacts folder.'
}
if (Get-ChildItem -LiteralPath $package -Force -Recurse | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }) { throw 'Linked package files are not supported.' }
function Assert-PackageIdle {
    foreach ($file in (Get-ChildItem -LiteralPath $package -Recurse -File | Where-Object { $_.Extension -in '.dll','.exe' })) {
        try { $handle = [IO.File]::Open($file.FullName, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::None); $handle.Dispose() }
        catch { throw 'Close Studio and its workers before updating the registered development package.' }
    }
}
for ($parent = $package; $parent; $parent = Split-Path $parent -Parent) {
    if ((Get-Item -LiteralPath $parent -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked package directories are not supported.' }
}
Push-Location $repo
try {
    Assert-PackageIdle
    $RevitInstallDir = 'C:\Program Files\Autodesk\Revit 2026'
    . "$PSScriptRoot/RevitRuntime.ps1"
    & $dotnet build ArchVizStudio.sln --configuration $Configuration --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Build failed; package not changed.' }
    if (Get-Process Revit -ErrorAction SilentlyContinue) { throw 'Revit started during build; package not changed.' }
    Assert-PackageIdle
    $backup = Join-Path $repo ('.artifacts/registered-package-backup-' + [guid]::NewGuid().ToString('N'))
    Copy-Item -LiteralPath $package -Destination $backup -Recurse
    Copy-Item -LiteralPath $registration -Destination (Join-Path $backup 'registration.addin.backup')
    $bridge = Join-Path $repo "src/RevitBridge.2026/bin/$Configuration/$tfm-windows"
    $desktop = Join-Path $repo "src/Studio.Desktop/bin/$Configuration/net8.0-windows"
    Copy-Item -Path (Join-Path $bridge '*') -Destination $package -Force
    Copy-Item -Path (Join-Path $desktop '*') -Destination (Join-Path $package 'studio') -Recurse -Force
    Write-Output "Updated development package: $package"
    Write-Output "Previous package and registration backup: $backup"
} finally { Pop-Location }
