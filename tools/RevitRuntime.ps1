$exe = Join-Path $RevitInstallDir 'Revit.exe'
$api = Join-Path $RevitInstallDir 'RevitAPI.dll'
if (!(Test-Path -LiteralPath $exe) -or !(Test-Path -LiteralPath $api)) { throw 'Revit executable/API DLL not found.' }
$build = (Get-Item -LiteralPath $exe).VersionInfo.FileVersion
$apiBuild = (Get-Item -LiteralPath $api).VersionInfo.FileVersion
$config = Get-Content -LiteralPath (Join-Path $RevitInstallDir 'RevitAPI.runtimeconfig.json') -Raw | ConvertFrom-Json
$tfm = $config.runtimeOptions.tfm
$uiBuild = (Get-Item -LiteralPath (Join-Path $RevitInstallDir 'RevitAPIUI.dll')).VersionInfo.FileVersion
if ($apiBuild -ne $build -or $uiBuild -ne $build -or "${build}/$tfm" -notin '26.4.0.32/net8.0','26.5.10.38/net10.0') {
    throw "Unsupported Revit combination. Executable $build, API $apiBuild, UI $uiBuild, runtime $tfm."
}
$dotnet = 'dotnet'
$localSdk = Join-Path $repo '.artifacts/sdk10/dotnet.exe'
if ($tfm -eq 'net10.0' -and (Test-Path $localSdk)) { $dotnet = $localSdk }
