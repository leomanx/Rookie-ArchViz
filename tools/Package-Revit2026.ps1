param(
    [string]$RevitInstallDir = 'C:\Program Files\Autodesk\Revit 2026',
    [ValidateSet('Debug','Release')][string]$Configuration = 'Release'
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$repoRoot = $repo
. "$PSScriptRoot/RevitRuntime.ps1"

Push-Location $repoRoot
try {
    & $dotnet build ArchVizStudio.sln --configuration $Configuration --nologo "-p:RevitInstallDir=$RevitInstallDir"
    if ($LASTEXITCODE -ne 0) { throw 'Solution build failed' }

    $bridge = Join-Path $repoRoot "src/RevitBridge.2026/bin/$Configuration/$tfm-windows"
    $desktop = Join-Path $repoRoot "src/Studio.Desktop/bin/$Configuration/net8.0-windows"
    $package = Join-Path $repoRoot (".artifacts/revit2026-dist-$build-" + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $package | Out-Null

    Copy-Item -Path (Join-Path $bridge '*') -Destination $package -Recurse
    Copy-Item -LiteralPath $desktop -Destination (Join-Path $package 'studio') -Recurse
    Copy-Item -LiteralPath (Join-Path $repoRoot 'LICENSE') -Destination $package
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Set-OpenRouterKey.ps1') -Destination $package
    foreach ($helper in @('Install-RevitAddin.ps1','Install-RevitAddin.cmd','Uninstall-RevitAddin.ps1','Uninstall-RevitAddin.cmd','Launch-Standalone-Studio.cmd','README.md')) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot "revit-package/$helper") -Destination $package
    }

    # Strictly ensure NO proprietary Autodesk DLLs are redistributed in the ZIP
    $forbidden = @(Get-ChildItem -LiteralPath $package -Recurse -File | Where-Object {
        $_.Name -match '(?i)^(Autodesk\.|RevitAPI|AdWindows|UIFramework)'
    })
    if ($forbidden.Count -gt 0) {
        throw ("Forbidden Autodesk DLL detected in package: " + ($forbidden.Name -join ', '))
    }

    $archive = $package + '.zip'
    Compress-Archive -Path (Join-Path $package '*') -DestinationPath $archive
    Write-Output "PASS packaged Revit $build ($tfm) add-in + bundled Studio; zero Autodesk binaries redistributed"
    Write-Output "Folder: $package"
    Write-Output "ZIP: $archive"
    Write-Output ('ZIP SHA256: ' + (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant())
} finally {
    Pop-Location
}
