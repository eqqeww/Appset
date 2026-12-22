# SOUL OPTIMIZER (Full Phase 1–9 Package)

แอปเดสก์ท็อป Windows 10/11 (WPF `.NET 8`, `x64`) สำหรับปรับแต่งระบบและ FiveM อย่างปลอดภัย พร้อมระบบสำรองค่าเดิม (`.reg` / `.json`), LIFO Rollback, QoS, Benchmark, ธีม Wind Breaker 4 ชุด, Log Viewer และ Support Bundle

## วิธีสร้างไฟล์ `SoulOptimizer.exe` ในคลิกเดียว (บน Windows)

1. แตกไฟล์ `.zip` นี้ลงโฟลเดอร์ใดก็ได้ (เช่น `D:\SoulOptimizer`)
2. ดับเบิลคลิก **`BUILD_EXE.bat`**
   - หากเครื่องยังไม่มี `.NET 8 SDK` สคริปต์จะติดตั้งผ่าน `winget` ให้อัตโนมัติ
   - ระบบจะคอมไพล์ รัน Unit Tests ทั้งหมด สร้างไฟล์เดียว **`SoulOptimizer.exe`** แบบ Self-Contained (`win-x64`) พร้อม `SHA256SUMS.txt` และเปิดโฟลเดอร์ปลายทางให้อัตโนมัติ

## วิธีให้ GitHub Actions สร้าง `.exe` ให้ฟรี (ไม่ต้องลง .NET ในเครื่อง)

1. อัปโหลดโฟลเดอร์นี้ทั้งหมดขึ้น GitHub Repository
2. เข้าแท็บ **Actions** → **Build, Test & Release (Windows x64)** → กด **Run workflow**
3. รอ ~2–4 นาที แล้วดาวน์โหลด `SoulOptimizer.exe` ได้ทันทีจากหัวข้อ **Artifacts** (หรือ push tag `v1.0.0` เพื่อสร้างหน้า Release)

## โครงสร้างครบทุก Phase (1–9)
- **Phase 1–3:** Dashboard, Hardware Telemetry, Ping/Jitter & Disk I/O Benchmark + Export CSV
- **Phase 4:** Low Input Lag Tweaks (Game Mode, Mouse Raw Input + Win32 live apply, Power Plan, HAGS, Power Throttling) + Startup Manager (HKCU/HKLM)
- **Phase 5:** TCP Global Parameters, Physical Network Adapters, FiveM QoS Policy (`SOULOPT_FiveM_*`)
- **Phase 7:** Backup & Rollback Center (Filters, CSV Export, Single & LIFO Rollback All, `.reg`/QoS Inspector, Safe Unreferenced Cleanup)
- **Phase 8:** 4 Wind Breaker Themes (Bofurin / Sakura / Suo / Umemiya), `settings.json`, Live Log Viewer, Diagnostic Support Bundle (`.zip` with Path Redaction)
- **Phase 9:** `app.manifest` (PerMonitorV2 + `asInvoker`), Multi-Size `SoulOptimizer.ico`, `WinX64SingleFile.pubxml`, `build-release.ps1`, `BUILD_EXE.bat`, `.github/workflows/release.yml`
