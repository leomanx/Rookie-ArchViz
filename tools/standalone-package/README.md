# Rookie-ArchViz — Standalone Portable Package

เครื่องมือทดลองเรนเดอร์ภาพสถาปัตยกรรมด้วย AI (OpenRouter BYOK), ปรับแต่งโทนภาพแบบไม่ทำลายต้นฉบับ (Non-destructive Editor) และจัดทำเพลตพรีเซนต์พร้อมฟอนต์ภาษาไทย (Presentation Board) — **ใช้งานได้ทันทีโดยไม่ต้องมีโปรแกรม Autodesk Revit ในเครื่อง**

> **สิทธิ์การใช้งาน (Non-Commercial Community License)**: แจกจ่ายฟรีเพื่อการทดลอง ศึกษาเรียนรู้ และปรับปรุงพัฒนาแบ่งปันต่อในชุมชน **ห้ามนำไปจำหน่าย และห้ามดัดแปลง/ต่อยอดเพื่อนำไปขายเป็นเครื่องมือของตนเองโดยเด็ดขาด** อ่านรายละเอียดฉบับเต็มในไฟล์ `LICENSE`

---

## วิธีเปิดใช้งานแบบเร็วที่สุด (Quick Start)

1. **แตกไฟล์ ZIP (Extract All)** ลงในโฟลเดอร์บนไดรฟ์ในเครื่อง เช่น `C:\Tools\Rookie-ArchViz` *(ห้ามดับเบิลคลิกเปิดโปรแกรมจากข้างในไฟล์ ZIP โดยยังไม่แตกไฟล์)*
2. ติดตั้ง **.NET 8 Windows Desktop Runtime (x64)** หากเครื่องยังไม่มี (ดาวน์โหลดฟรีจากเว็บ Microsoft)
3. ดับเบิลคลิกไฟล์:
   - **`Launch-Studio.cmd`** (หรือ `app\Studio.Desktop.exe`) เพื่อเปิดหน้าต่างโปรแกรมหลัก
   - **`Launch-Demo.cmd`** เพื่อเปิดโปรเจกต์ตัวอย่างที่มีบอร์ดพรีเซนต์เตรียมไว้ให้ทดลองเล่นทันที
4. *(กรณี Windows SmartScreen แจ้งเตือน Windows protected your PC เนื่องจากเป็นไฟล์ชุมชนที่ไม่ได้ซื้อใบรับรอง Code Signing)* ให้คลิก **More info** -> **Run anyway**

---

## การตั้งค่า OpenRouter API Key (เฉพาะเมื่อต้องการใช้ฟีเจอร์ AI)

- ฟีเจอร์ปรับโทนภาพ, มาร์กอัป, ใส่ข้อความภาษาไทย (`Sarabun`), จัด Presentation Board และ Export ไฟล์ภาพ **ทำงานแบบ Offline ฟรี 100% ไม่ต้องใส่ API Key**
- หากต้องการใช้ **AI render / refine** หรือ **Comment & Refine (AI draft)**:
  1. สมัครและสร้าง API Key จาก https://openrouter.ai/ (แนะนำให้ตั้ง **Credit Limit** จำกัดงบประมาณในหน้าเว็บ OpenRouter ด้วยเสมอ)
  2. ในโปรแกรม คลิกปุ่ม **`OpenRouter API token`** วางคีย์ แล้วกด **`Save encrypted`** (เข้ารหัสด้วย Windows DPAPI ผูกกับบัญชีผู้ใช้ Windows ของคุณเท่านั้น ไม่ถูกบันทึกลงในโฟลเดอร์โปรเจกต์)
  3. กด **`Check connection`** เพื่อทดสอบว่าคีย์ใช้งานได้โดยไม่เสียค่าใช้จ่าย

---

## สรุปฟีเจอร์หลักและคีย์ลัด

- **01 Project & Files**: นำเข้าไฟล์ `PNG` / `JPEG` (จาก SketchUp, Rhino, Enscape, D5, Blender, Revit หรือภาพถ่ายหุ่นจำลอง), เปิด/แพ็กไฟล์โปรเจกต์พกพา `.avproject` (สูงสุด 256 MiB)
- **02 Render & Refine (AI Exploration)**:
  - โหมด **Guided · dropdowns** (เลือกสไตล์สถาปัตยกรรม แสง โทนสี วัสดุ พร้อมจานสี 5 เฉด และโหมด Strict Preservation) หรือ **Manual · custom**
  - รองรับโมเดล Economy (`FLUX.2 Klein`, `Seedream 5.0 Flash` ~$0.018/ภาพ), Balanced (`Seedream 4.5` ~$0.04/ภาพ) และ Premium (`Nano Banana 2`, `GPT Image 2.6 Flare`, `Gemini 3 Pro Image`)
  - ระบบเช็กราคาประเมิน (Preflight) และขอคำยืนยันทุกครั้งก่อนส่งคำสั่ง **ไม่มีการ Retry อัตโนมัติ** เพื่อป้องกันค่าใช้จ่ายบานปลาย
  - *ข้อควรระวัง*: ภาพจาก AI เป็นภาพแนวคิด (Concept Visualization) ไม่รับประกันความแม่นยำของโครงสร้าง มุมกล้อง หรือสเกลทางสถาปัตยกรรม 100%
- **03 Edit & Compose**:
  - **Edit image**: ปรับโทนภาพ (Natural, Grayscale, Sepia, Cyanotype, Warm film), แสง/เงา/อุณหภูมิสี, วาดกรอบ Mask เฉพาะจุด หรือเซ็นเซอร์ภาพ (Pixelate / Cover) และเปิด **Comment & Refine** เพื่อปักหมุด/วาด Polygon แก้ไขเฉพาะส่วน
  - **Presentation board**: วางข้อความด้วยฟอนต์ลิขสิทธิ์เปิด (OFL 1.1) ที่ฝังมาในตัว (`Sarabun` รองรับภาษาไทยสมบูรณ์, `Lato`, `Crimson Text`), วาดลูกศร เส้นประ กรอบ วงรี ป้ายตัวเลขลำดับ (`N`), แทรกรูปอ้างอิง, ล็อกเลเยอร์, ปรับสีด้วยวงล้อ HSV / RGB / CMYK (ค่าประมาณบนหน้าจอ sRGB)
  - คีย์ลัด: `V` เลือกวัตถุ, `T` ข้อความ, `A` ลูกศร, `R` สี่เหลี่ยม, `N` ป้ายตัวเลข, `Ctrl+C`/`Ctrl+V` คัดลอกข้ามโปรเจกต์, `Ctrl+D` ทำซ้ำ, `Ctrl+Z`/`Ctrl+Y` ย้อนกลับ, `Ctrl+ล้อเมาส์` ซูม, คลิกเมาส์กลางลากเลื่อนภาพ
- **04 Export & Handoff**: ส่งออกเป็น `PNG`, `JPEG` (คุณภาพ 1–100), `TIFF` (LZW), `BMP`, รายงาน `HTML Review` แบบเปิดดูออฟไลน์ หรือส่งภาพเข้าคิว `Send to Revit` (เมื่อติดตั้งคู่กับ Revit Bridge ที่รองรับ)
