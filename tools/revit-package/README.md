# Rookie-ArchViz — Revit 2026 Add-in + Bundled Standalone Studio

แพ็กเกจนี้รวมทั้ง **Revit 2026 Add-in (`RevitBridge.2026`)** และตัวโปรแกรม **Standalone Studio (`studio\Studio.Desktop.exe`)** ไว้ในชุดเดียวกัน *(ไม่มีไฟล์ DLL ของ Autodesk แนบมาในแพ็กเกจ)*

> **สิทธิ์การใช้งาน (Non-Commercial Community License)**: อนุญาตให้ใช้เพื่อการทดลอง ศึกษาเรียนรู้ และพัฒนาแบ่งปันต่อฟรี **ห้ามนำไปขาย หรือต่อยอดเพื่อขายเป็นเครื่องมือของตนเองเด็ดขาด** (อ่านฉบับเต็มใน `LICENSE`)

---

## รุ่นของ Revit ที่รองรับ

- **Autodesk Revit 2026.4** (Build `26.4.0.32` บน `.NET 8`) — *ผ่านการทดสอบจริงบนเครื่อง Host*
- **Autodesk Revit 2026.5** (Build `26.5.10.38` บน `.NET 10`) — *เฉพาะเมื่อ Build แพ็กเกจคู่กับ Revit 2026.5 / .NET 10 SDK*
- **หากใช้ Revit รุ่นอื่น (เช่น 2022–2025 หรือ 2026.0–2026.3)**: ตัว Add-in จะตรวจสอบเลข Build และปฏิเสธการโหลดเพื่อป้องกันปัญหา Runtime ชนกัน **คุณยังสามารถดับเบิลคลิก `Launch-Standalone-Studio.cmd` เพื่อเปิดใช้งานโหมด Standalone ได้ 100%** เพียง Export ภาพ PNG/JPG จาก Revit แล้วกด `Import image` ใน Studio

---

## วิธีติดตั้ง (3 ขั้นตอนง่ายๆ ไม่ต้องใช้สิทธิ์ Admin)

1. **ปิดโปรแกรม Autodesk Revit** ให้สนิทก่อน
2. **แตกไฟล์ ZIP** ไปวางในโฟลเดอร์ถาวรบนเครื่อง เช่น `C:\Tools\Rookie-ArchViz-Revit2026` *(ห้ามย้ายหรือลบโฟลเดอร์นี้หลังติดตั้ง เพราะ Revit จะอ่านไฟล์จากตำแหน่งนี้)*
3. ดับเบิลคลิกไฟล์ **`Install-RevitAddin.cmd`**
   - สคริปต์จะปลดบล็อกไฟล์ (Unblock-File) และสร้างไฟล์ลงทะเบียน `%APPDATA%\Autodesk\Revit\Addins\2026\ArchVizStudio.addin` ให้อัตโนมัติ
4. เปิดโปรแกรม **Revit 2026**:
   - เมื่อมีหน้าต่างถามความเชื่อถือ *Security – Unsigned Add-In* ให้กด **Always Load** (หรือ **Load Once** เพื่อทดลอง)
   - จะปรากฏแท็บ **`ArchViz Studio`** บนแถบ Ribbon ด้านบน พร้อมปุ่ม:
     - **Send to Studio**: จับภาพมุมมองปัจจุบัน (3D Perspective/Orthographic, Plan, Elevation, Section, Detail, Sheet) ส่งเข้า Studio อัตโนมัติโดยไม่แก้ไขไฟล์ `.rvt`
     - **Capture Folder**: เลือกโฟลเดอร์จัดเก็บโปรเจกต์ในเครื่อง
     - **Receive image**: รับภาพ AI หรือ Presentation Board จาก Studio กลับเข้ามาเป็น `Rendering View` ในโปรเจกต์ Revit (เลือกอัปเดตบอร์ดเดิมหรือแยกภาพใหม่ได้)
     - **Open Studio**: เปิดโปรแกรม Studio โดยไม่ต้องจับภาพใหม่

## วิธีถอนการติดตั้ง

1. ปิดโปรแกรม Autodesk Revit
2. ดับเบิลคลิก **`Uninstall-RevitAddin.cmd`** (ลบเฉพาะไฟล์ `.addin` ออกจาก Revit โดยไม่ลบไฟล์งานหรือรูปภาพที่คุณเคยทำไว้)
