param()
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
Push-Location $repoRoot
try {
    foreach ($project in @('Studio.Desktop', 'Studio.Cli')) {
        & dotnet build "src/$project/$project.csproj" --configuration Release --nologo
        if ($LASTEXITCODE -ne 0) { throw "$project build failed" }
    }
    $package = Join-Path $repoRoot ('.artifacts/standalone-' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $package | Out-Null
    $desktopBuild = Join-Path $repoRoot 'src/Studio.Desktop/bin/Release/net8.0-windows'
    Copy-Item -LiteralPath $desktopBuild -Destination (Join-Path $package 'app') -Recurse
    Copy-Item -LiteralPath (Join-Path $repoRoot 'LICENSE') -Destination $package
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'standalone-package/README.md') -Destination $package
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'standalone-package/Launch-Studio.cmd') -Destination $package
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'standalone-package/Launch-Demo.cmd') -Destination $package
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'standalone-package/Start-Demo.ps1') -Destination $package
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'standalone-package/Start-Studio.ps1') -Destination $package
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Set-OpenRouterKey.ps1') -Destination $package
    $example = Join-Path $package 'example-project'
    $cli = Join-Path $repoRoot 'src/Studio.Cli/bin/Release/net8.0/Studio.Cli.dll'
    & dotnet $cli import (Join-Path $PSScriptRoot 'test_fixtures/view.png') $example
    if ($LASTEXITCODE -ne 0) { throw 'Packaged example import failed' }
    & dotnet $cli brief $example 'Warm modern' 'First-round concept workflow. Preserve source geometry; this preview is an unchanged local mock.'
    if ($LASTEXITCODE -ne 0) { throw 'Example brief failed' }
    & dotnet $cli render $example (Join-Path $package 'app/worker/Studio.Worker.dll')
    if ($LASTEXITCODE -ne 0) { throw 'Packaged worker execution failed' }
    $inspection = & dotnet $cli inspect $example
    if ($LASTEXITCODE -ne 0) { throw 'Packaged example validation failed' }
    $loaded = ($inspection -join [Environment]::NewLine) | ConvertFrom-Json
    if ($loaded.jobs.Count -ne 1 -or $loaded.jobs[0].status -ne 'completed' -or
        $loaded.source.sha256 -ne $loaded.jobs[0].output.sha256) { throw 'Packaged example integrity failed' }
    & dotnet $cli approve $example
    if ($LASTEXITCODE -ne 0) { throw 'Example approval failed' }
    & dotnet $cli review $example (Join-Path $package 'example-review.html')
    if ($LASTEXITCODE -ne 0) { throw 'Example review failed' }
    & dotnet $cli sample-board $example
    if ($LASTEXITCODE -ne 0) { throw 'Example presentation setup failed' }
    $boardExport = [Diagnostics.ProcessStartInfo]::new((Join-Path $package 'app/Studio.Desktop.exe'))
    $boardExport.UseShellExecute = $false
    $boardExport.ArgumentList.Add('--export-board')
    $boardExport.ArgumentList.Add($example)
    $boardExport.ArgumentList.Add((Join-Path $package 'example-board.png'))
    $boardProcess = [Diagnostics.Process]::Start($boardExport)
    if (-not $boardProcess.WaitForExit(30000)) { $boardProcess.Kill(); throw 'Example board export timed out' }
    if ($boardProcess.ExitCode -ne 0 -or -not (Test-Path -LiteralPath (Join-Path $package 'example-board.png'))) { throw 'Packaged board export failed' }
    $boardProcess.Dispose()
    & dotnet $cli pack $example (Join-Path $package 'example.avproject')
    if ($LASTEXITCODE -ne 0) { throw 'Example archive export failed' }
    $forbidden = @(Get-ChildItem -LiteralPath $package -Recurse -File | Where-Object {
        $_.Name -match '(?i)(Autodesk|Revit)' -or
        ($_.Extension -eq '.json' -and (Select-String -LiteralPath $_.FullName -Pattern 'Autodesk|RevitAPI' -Quiet))
    })
    if ($forbidden.Count -gt 0) { throw 'Unexpected Autodesk/Revit dependency in standalone package' }
    $archive = $package + '.zip'
    Compress-Archive -Path (Join-Path $package '*') -DestinationPath $archive
    Write-Output 'PASS packaged worker + presets/layers + board PNG + portable archive; no Autodesk dependencies'
    Write-Output "Folder: $package"
    Write-Output "ZIP: $archive"
    Write-Output ('ZIP SHA256: ' + (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant())
} finally { Pop-Location }
