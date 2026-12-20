param([switch]$IncludeRevit, [string]$RevitInstallDir = 'C:\Program Files\Autodesk\Revit 2026')
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
Push-Location $repo
try {
    if ($IncludeRevit) {
        . "$PSScriptRoot/RevitRuntime.ps1"
        & $dotnet build ArchVizStudio.sln --configuration Debug --nologo "-p:RevitInstallDir=$RevitInstallDir"
    }
    else {
        & dotnet build src/Studio.Desktop/Studio.Desktop.csproj --configuration Debug --nologo
        if ($LASTEXITCODE -ne 0) { throw 'Desktop build failed' }
        & dotnet build src/Studio.Cli/Studio.Cli.csproj --configuration Debug --nologo
    }
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
    & dotnet run --project tests/Studio.Tests -- (Get-Location).Path
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed' }
    & dotnet run --project tests/Studio.Desktop.Smoke -- (Get-Location).Path
    if ($LASTEXITCODE -ne 0) { throw 'Desktop smoke failed' }
} finally { Pop-Location }
