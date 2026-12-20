param([switch]$Force)
$ErrorActionPreference = 'Stop'

if (Get-Process Revit -ErrorAction SilentlyContinue) {
    throw 'กรุณาปิดโปรแกรม Autodesk Revit ก่อนติดตั้ง Add-in (Please close Autodesk Revit before installing the add-in).'
}

$bridgeDll = Join-Path $PSScriptRoot 'RevitBridge.2026.dll'
$studioExe = Join-Path $PSScriptRoot 'studio\Studio.Desktop.exe'
if (!(Test-Path -LiteralPath $bridgeDll) -or !(Test-Path -LiteralPath $studioExe)) {
    throw 'ไม่พบไฟล์ RevitBridge.2026.dll หรือ studio\Studio.Desktop.exe กรุณาแตกไฟล์ ZIP ทั้งหมดออกมาก่อนรันตัวติดตั้ง (Extract the entire ZIP archive before running installer).'
}

$depsFile = Join-Path $PSScriptRoot 'RevitBridge.2026.deps.json'
$expectedBuild = if ((Test-Path -LiteralPath $depsFile) -and (Select-String -LiteralPath $depsFile -Pattern 'Version=v10\.0' -Quiet)) { '26.5.10.38' } else { '26.4.0.32' }

$revitExe = 'C:\Program Files\Autodesk\Revit 2026\Revit.exe'
if (Test-Path -LiteralPath $revitExe) {
    $detectedBuild = (Get-Item -LiteralPath $revitExe).VersionInfo.FileVersion
    Write-Host "ตรวจพบ Autodesk Revit 2026 ในเครื่อง (Detected build): $detectedBuild (แพ็กเกจนี้สำหรับรุ่น $expectedBuild)"
    if ($detectedBuild -ne $expectedBuild) {
        Write-Warning "หมายเหตุ: แพ็กเกจนี้ถูกคอมไพล์สำหรับ Revit Build $expectedBuild แต่เครื่องของคุณเป็นรุ่น $detectedBuild เมื่อเปิด Revit ตัว Add-in จะปฏิเสธการโหลด แนะนำให้เลือกแพ็กเกจให้ตรงรุ่น อัปเดต Revit หรือใช้โหมด Standalone (Launch-Standalone-Studio.cmd) แทนครับ"
    }
} else {
    Write-Warning 'ไม่พบ Revit 2026 ในพาธมาตรฐาน C:\Program Files\Autodesk\Revit 2026 (ระบบจะลงทะเบียนไฟล์ .addin ล่วงหน้าไว้ให้)'
}

# Unblock files extracted from internet ZIP downloads so Windows/Revit doesn't block assembly load
Get-ChildItem -LiteralPath $PSScriptRoot -Recurse -File | Unblock-File -ErrorAction SilentlyContinue

$addinsDir = Join-Path $env:APPDATA 'Autodesk\Revit\Addins\2026'
New-Item -ItemType Directory -Force -Path $addinsDir | Out-Null
$addinPath = Join-Path $addinsDir 'ArchVizStudio.addin'

if ((Test-Path -LiteralPath $addinPath) -and -not $Force) {
    $backupPath = "$addinPath.bak-" + (Get-Date -Format 'yyyyMMdd-HHmmss')
    Copy-Item -LiteralPath $addinPath -Destination $backupPath -Force
    Write-Host "สำรองไฟล์ลงทะเบียนเดิมไว้ที่ (Backed up previous .addin to): $backupPath"
}

$escapedAssembly = [System.Security.SecurityElement]::Escape([IO.Path]::GetFullPath($bridgeDll))
$manifest = @"
<?xml version="1.0" encoding="utf-8"?>
<RevitAddIns>
  <AddIn Type="Application">
    <Name>ArchViz Studio</Name>
    <Assembly>$escapedAssembly</Assembly>
    <AddInId>5F937C99-CE65-48A6-8ED6-0C3A077D99D1</AddInId>
    <FullClassName>RevitBridge.Application</FullClassName>
    <VendorId>RKAV</VendorId>
    <VendorDescription>Rookie-ArchViz Community Bridge (Non-Commercial)</VendorDescription>
  </AddIn>
</RevitAddIns>
"@

Set-Content -LiteralPath $addinPath -Value $manifest -Encoding utf8
Write-Host ''
Write-Host 'ติดตั้งสำเร็จ! (Rookie-ArchViz Revit 2026 Add-in registered successfully)' -ForegroundColor Green
Write-Host "ไฟล์ลงทะเบียน (.addin): $addinPath"
Write-Host "ชี้ไปยังโฟลเดอร์โปรแกรม: $PSScriptRoot"
Write-Host 'ข้อควรระวัง: ห้ามลบหรือย้ายโฟลเดอร์นี้ตราบใดที่ยังใช้งาน Add-in อยู่ เปิด Revit 2026 แล้วเลือก Always Load / Load Once ที่แท็บ ArchViz Studio ได้เลยครับ'
