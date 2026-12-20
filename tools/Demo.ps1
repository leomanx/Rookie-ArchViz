param([switch]$OpenStudio)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
Push-Location $repoRoot
try {
    & dotnet build src/Studio.Cli/Studio.Cli.csproj --configuration Debug --nologo
    if ($LASTEXITCODE -ne 0) { throw 'CLI build failed' }
    & dotnet build src/Studio.Worker/Studio.Worker.csproj --configuration Debug --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Worker build failed' }
    if ($OpenStudio) {
        & dotnet build src/Studio.Desktop/Studio.Desktop.csproj --configuration Debug --nologo
        if ($LASTEXITCODE -ne 0) { throw 'Desktop build failed' }
    }
    $projectPath = Join-Path $repoRoot ('.artifacts/demo-' + [Guid]::NewGuid().ToString('N'))
    $cli = Join-Path $repoRoot 'src/Studio.Cli/bin/Debug/net8.0/Studio.Cli.dll'
    $worker = Join-Path $repoRoot 'src/Studio.Worker/bin/Debug/net8.0/Studio.Worker.dll'
    & dotnet $cli import (Join-Path $PSScriptRoot 'test_fixtures/view.png') $projectPath
    if ($LASTEXITCODE -ne 0) { throw 'Demo import failed' }
    & dotnet $cli brief $projectPath 'Warm modern' 'Draft concept: preserve the building silhouette; review the local mock before connecting a renderer.'
    if ($LASTEXITCODE -ne 0) { throw 'Demo brief failed' }
    & dotnet $cli render $projectPath $worker
    if ($LASTEXITCODE -ne 0) { throw 'Demo render failed' }
    # Reload through the production validator, including input/output integrity checks.
    $inspection = & dotnet $cli inspect $projectPath
    if ($LASTEXITCODE -ne 0) { throw 'Demo reopen failed' }
    $project = ($inspection -join [Environment]::NewLine) | ConvertFrom-Json
    if ($project.jobs.Count -ne 1 -or $project.jobs[0].status -ne 'completed' -or
        $project.source.sha256 -ne $project.jobs[0].output.sha256) {
        throw 'Demo output/history verification failed'
    }
    & dotnet $cli approve $projectPath
    if ($LASTEXITCODE -ne 0) { throw 'Demo approval failed' }
    & dotnet $cli review $projectPath ($projectPath + '.html')
    if ($LASTEXITCODE -ne 0) { throw 'Demo review export failed' }
    & dotnet $cli pack $projectPath ($projectPath + '.avproject')
    if ($LASTEXITCODE -ne 0) { throw 'Demo archive failed' }
    $restored = $projectPath + '-reopened'
    & dotnet $cli unpack ($projectPath + '.avproject') $restored
    if ($LASTEXITCODE -ne 0) { throw 'Demo archive reopen failed' }
    $draft = Get-Content -LiteralPath (Join-Path $restored 'workflow.json') -Raw | ConvertFrom-Json
    if ($draft.approvedJobId -ne $project.jobs[0].id -or $draft.style -ne 'Warm modern') { throw 'Demo workflow was not preserved' }
    Write-Output "PASS import -> brief -> mock -> approve -> review/archive export -> restored project"
    Write-Output "Review: $($projectPath + '.html')"
    Write-Output "Archive: $($projectPath + '.avproject')"
    $projectPath = $restored
    Write-Output "Project: $projectPath"
    if ($OpenStudio) {
        $desktop = Join-Path $repoRoot 'src/Studio.Desktop/bin/Debug/net8.0-windows/Studio.Desktop.exe'
        $launch = [Diagnostics.ProcessStartInfo]::new($desktop)
        $launch.UseShellExecute = $false
        $launch.ArgumentList.Add($projectPath)
        [void][Diagnostics.Process]::Start($launch)
    }
} finally { Pop-Location }
