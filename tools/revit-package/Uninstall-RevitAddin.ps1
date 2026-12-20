$ErrorActionPreference = 'Stop'

if (Get-Process Revit -ErrorAction SilentlyContinue) {
    throw 'กรุณาปิดโปรแกรม Autodesk Revit ก่อนถอนการติดตั้ง Add-in (Please close Autodesk Revit before uninstalling).'
}

$addinPath = Join-Path $env:APPDATA 'Autodesk\Revit\Addins\2026\ArchVizStudio.addin'
if (Test-Path -LiteralPath $addinPath) {
    Remove-Item -LiteralPath $addinPath -Force
    Write-Host "ถอนการติดตั้ง Add-in เรียบร้อยแล้ว (Removed $addinPath)." -ForegroundColor Green
    Write-Host 'ไฟล์โปรเจกต์และภาพที่เคยเรนเดอร์ไว้ทั้งหมดยังคงอยู่ครบถ้วน ไม่ถูกลบ'
} else {
    Write-Host 'ไม่พบการลงทะเบียน ArchVizStudio.addin ในระบบ (Nothing to uninstall).'
}
