param([string]$RevitInstallDir = 'C:\Program Files\Autodesk\Revit 2026', [switch]$Register, [ValidateSet('Debug','Release')][string]$Configuration='Release')
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
. "$PSScriptRoot/RevitRuntime.ps1"
Push-Location $repo
try {
    & $dotnet build ArchVizStudio.sln --configuration $Configuration --nologo "-p:RevitInstallDir=$RevitInstallDir"
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
    $bridge = Join-Path $repo "src/RevitBridge.2026/bin/$Configuration/$tfm-windows"
    $desktop = Join-Path $repo "src/Studio.Desktop/bin/$Configuration/net8.0-windows"
    $package = Join-Path $repo ('.artifacts/revit2026-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $package | Out-Null
    Copy-Item -Path (Join-Path $bridge '*') -Destination $package -Recurse
    Copy-Item -LiteralPath $desktop -Destination (Join-Path $package 'studio') -Recurse
    $assembly = [System.Security.SecurityElement]::Escape((Join-Path $package 'RevitBridge.2026.dll'))
    $manifest = @"
<?xml version="1.0" encoding="utf-8"?>
<RevitAddIns><AddIn Type="Application">
<Name>ArchViz Studio Gate 0</Name><Assembly>$assembly</Assembly>
<AddInId>5F937C99-CE65-48A6-8ED6-0C3A077D99D1</AddInId>
<FullClassName>RevitBridge.Application</FullClassName><VendorId>RKAV</VendorId>
<VendorDescription>Local Gate 0 capture bridge</VendorDescription>
</AddIn></RevitAddIns>
"@
    $manifestPath = Join-Path $package 'ArchVizStudio.addin'
    Set-Content -LiteralPath $manifestPath -Value $manifest -Encoding utf8
    if ($Register) {
        if (Get-Process Revit -ErrorAction SilentlyContinue) { throw 'Close Revit before registering the add-in.' }
        $registration = Join-Path $env:APPDATA 'Autodesk/Revit/Addins/2026'
        New-Item -ItemType Directory -Force -Path $registration | Out-Null
        $target = Join-Path $registration 'ArchVizStudio.addin'
        if (Test-Path -LiteralPath $target) { throw 'Existing registration found; inspect it before replacing.' }
        Copy-Item -LiteralPath $manifestPath -Destination $target
    }
    Write-Output "Prepared $package (Revit $build / $($config.runtimeOptions.tfm)). Registration requested: $Register"
} finally { Pop-Location }
