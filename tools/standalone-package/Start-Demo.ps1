$ErrorActionPreference = 'Stop'
$launch = [Diagnostics.ProcessStartInfo]::new((Join-Path $PSScriptRoot 'app/Studio.Desktop.exe'))
$launch.UseShellExecute = $false
$launch.ArgumentList.Add((Join-Path $PSScriptRoot 'example-project'))
[void][Diagnostics.Process]::Start($launch)
