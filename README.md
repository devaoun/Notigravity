# Notigravity

หน้าต่างลอยแจ้งเตือนสไตล์ **Google Antigravity** สำหรับ Windows 10/11 — สร้างด้วย C# / WPF (.NET Framework 4.x) คอมไพล์เป็นไฟล์ `.exe` แท้ **ไม่ต้องติดตั้ง Python, Node หรือไลบรารีเพิ่ม**

## ฟีเจอร์หลัก
- **ดีไซน์โทนเดียวกับ Antigravity** (`#111114` / `#17181D` / hairline border + monochrome vector icons + ไอคอนกระดิ่ง Notigravity)
- **ขอบเปลี่ยนสีตามสถานะสด** (กำลังทำงาน = ฟ้า, เสร็จสิ้น = เขียว, รอคำตอบ = เหลือง, Error = แดง)
- **โหมด Mini Pill + Animation ขยาย/ย่อแบบสมูท 60 FPS** (ลากได้ทั่วทั้งแถบและพื้นที่ว่าง, จำตำแหน่งและขนาดอัตโนมัติ)
- **ติดตามหลายงานพร้อมกัน (Multi-Task Live List)**: แสดงงานที่กำลังทำงาน/รอคำตอบ/มี Error จากหลายแชทพร้อมกัน เรียงตามความสำคัญ (`รอคำตอบ` → `กำลังทำ` → `Error` → `เสร็จ`), สรุปจำนวนบน Header/Mini Pill (เช่น `รอคำตอบ 1 · กำลังทำ 2`), กด `×` นำออกทีละงาน หรือ `ล้างงานที่เสร็จ` ได้
- **แจ้งเตือนครบเหตุการณ์หลัก**:
  - `SessionStart` — เริ่มแชทใหม่
  - `PreInvocation` — อัปเดตสถานะกำลังทำงานแบบเรียลไทม์
  - `PreToolUse` (`ask_question`) — ตอน Antigravity รอคำตอบจากคุณ (ไม่ยุ่งกับการขออนุมัติรันคำสั่งปกติ)
  - `PostToolUse` (`*`) — แจ้งทันทีเมื่อคำสั่ง/เครื่องมือเกิด Error (เปิดบันทึก `run_command` ปกติเพิ่มได้ในตั้งค่า)
  - `Stop` — งานเสร็จสิ้น / Error / ยกเลิก / เกินลิมิต
- **แสดงชื่อโปรเจ็กต์บน Antigravity, ชื่อไฟล์ล่าสุด, และหลอด Context 2 สีเหมือนต้นฉบับ** (`36% used · 185.3K of 512K tokens`) พร้อมเลือกเพดาน `200K / 256K / 512K / 1M`
- **ปุ่ม `↗ เปิด` / `↗ เปิดแชท`**:
  - ดึงหน้าต่าง Antigravity ขึ้นมา, **สลับภาษาเป็น ENG อัตโนมัติ** ก่อนกด `Ctrl+K → Ctrl+A → Ctrl+V` วางคำค้นทิ้งไว้ให้กด Enter เข้าแชทได้เลย แล้ว**สลับกลับเป็นภาษาไทยให้ทันที**
  - คลิกขวาที่การ์ดเลือกเปิดต่อใน **Antigravity CLI (`agy --conversation <id>`)** ได้
- **เด้งขึ้นบนสุดเสมอ + Auto Game Mode**:
  - เด้งขึ้นมาโดยไม่แย่งโฟกัสคีย์บอร์ด (`SWP_NOACTIVATE`)
  - ตรวจจับเกม/เต็มจออัตโนมัติ (`SHQueryUserNotificationState` + borderless fullscreen) เพื่อไม่เด้งทับตอนเล่นเกม
  - มีปุ่มเปิด/ปิดโหมดห้ามรบกวนทั้งในเมนู `⚙` และคลิกขวา System Tray
- **ไม่มี Balloon Popup ซ้ำกับมุมขวาล่างของ Windows/Antigravity**
- **เน้นความเร็ว**: Hook fast-path, แคช `conv-cache.json`, `O(1)` append, dirty-check UI, frozen brushes/geometries, แยก shadow layer

## วิธีติดตั้งบนเครื่องอื่น (Windows 10/11)

> แนะนำให้ clone ไว้ในโฟลเดอร์ที่**ไม่มีเว้นวรรค** เช่น `C:\Tools\Notigravity`

```powershell
git clone https://github.com/devaoun/Notigravity.git C:\Tools\Notigravity
cd C:\Tools\Notigravity
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

`install.ps1` จะทำการ:
1. คอมไพล์ `bin\AgyNotifyHook.exe` และ `bin\AgyNotifier.exe` ด้วย `csc.exe` ที่มีมากับ Windows
2. เพิ่มการผูก Hook `"agy-notifier"` เข้า `%USERPROFILE%\.gemini\config\hooks.json` อัตโนมัติ (ไม่ลบ Hook อื่นที่มีอยู่แล้ว)
3. เปิดโปรแกรม **Notigravity** ให้ใช้งานทันที

## อัปเดตเวอร์ชัน / ถอนการติดตั้ง

- **ในแอป**: Notigravity จะเช็กอัปเดตจาก GitHub ให้อัตโนมัติตอนเปิด (เปิด/ปิดได้ในเมนู `⚙` → `เช็กอัปเดตจาก GitHub อัตโนมัติตอนเปิด`) ถ้ามีเวอร์ชันหรือ commit ใหม่ จะขึ้นป้าย **`อัปเดต ...`** บนหัวหน้าต่างให้กดอัปเดตได้เลย
- **อัปเดตแบบคลิกเดียว**: ดับเบิลคลิก `update.bat` หรือรัน:

```powershell
# อัปเดต (git pull + build + รีสตาร์ทอัตโนมัติ)
powershell -ExecutionPolicy Bypass -File .\update.ps1

# ถอนการติดตั้ง (ลบ Hook และ Startup entry)
powershell -ExecutionPolicy Bypass -File .\uninstall.ps1
```

## การเปิดโปรแกรมภายหลัง
- ดับเบิลคลิก `start-widget.bat` หรือเปิด `bin\AgyNotifier.exe`
- เปิด **"เปิดโปรแกรมพร้อม Windows"** ได้ในเมนู `⚙` (ตั้งค่า)
- ที่เก็บประวัติและค่าตั้งของผู้ใช้: `%USERPROFILE%\.gemini\antigravity\notifier\`

## ความต้องการระบบ
- Windows 10 หรือ Windows 11 (.NET Framework 4.x และ `csc.exe` มากับระบบอยู่แล้ว)
- Google Antigravity
- Git (สำหรับติดตั้งผ่าน `git clone` และอัปเดตผ่าน `update.bat`)
