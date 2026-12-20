param([string]$Project)
$ErrorActionPreference = 'Stop'
$start = [Diagnostics.ProcessStartInfo]::new((Join-Path $PSScriptRoot 'app/Studio.Desktop.exe'))
$start.UseShellExecute = $false
if ($Project) { $start.ArgumentList.Add([IO.Path]::GetFullPath($Project)) }
[void][Diagnostics.Process]::Start($start)
