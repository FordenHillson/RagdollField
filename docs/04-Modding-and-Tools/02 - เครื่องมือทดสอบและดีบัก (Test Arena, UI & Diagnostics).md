---
title: เครื่องมือทดสอบและดีบัก (Test Arena, UI & Diagnostics)
aliases:
  - Test Arena
  - TestPanelUI
  - DeliriumDebugOverlay
  - RigDiagnostics
  - เครื่องมือทดสอบและดีบัก
tags:
  - tools
  - debugging
  - test-arena
  - ui
  - diagnostics
  - build-deploy
created: 2026-12-04
updated: 2026-12-04
version: 1.3.0
---

# 🧪 เครื่องมือทดสอบและดีบัก (Test Arena, UI & Diagnostics)

> [!info] บริบท
> [[00 - สารบัญหลัก (MOC)|← กลับสารบัญหลัก]] | ก่อนหน้า: [[01 - Harmony Patches และกลไกเจาะเกม Ravenfield]] | อ่านต่อ: [[01 - ไทม์ไลน์พัฒนาการ (Evolution v1.0 - v1.3)]]

การจูนฟิสิกส์ Active Ragdoll ให้ "รู้สึกใช่" ต้องอาศัยการทดลองซ้ำนับร้อยครั้ง เราจึงสร้างระบบนิเวศเครื่องมือทดสอบครบวงจรฝังไว้ใน Mod เลย ตั้งแต่สนามทดสอบ 6 สถานี, แผงควบคุมสด (`F7`), Joint Inspector, 3D Wireframe Overlay ไปจนถึงตัว Dump Trace

---

## 1. สนามทดสอบ `Delirium Test Range` (`TestArena/*`)

สร้างขึ้นแบบ Procedural 100% ผ่าน `MapEditor.ISceneConstructor` (`TestArenaSceneConstructor.cs`):
- ภูมิประเทศราบ `256×256` ที่ `GroundY = 10.0 m`, บ่อน้ำลึก (`PoolBottomY = 5.5 m`, `WaterY = 8.2 m`), จุดยึดธงที่ไม่สามารถยึดได้ (ไม่จบเกม), สปอว์นรถ Jeep, สแกน A* NavMesh ทั้งคนเดินและรถ และปลดล็อกปืนทุกกระบอก (`1v24`)
- มี **24 หุ่นทดสอบ (`DummySlots`)** พร้อม **Auto-Respawn** (`4.5 s`) และ **ปุ่มวาร์ป 6 สถานี**:

| สถานี | จำนวนหุ่น | สิ่งที่ใช้วัดและทดสอบ |
|---|---:|---|
| **1. Main Shooting Lane & Booth** | 10 | สนามยิงระยะ `10m / 20m / 35m` พร้อมเส้นบอกระยะ `5..40m` ทดสอบ Weapon Normalizer และ Locational Wounds |
| **2. Wall & Corner Bracing** | 3 | กำแพง, มุมตัว L, ราวกันตกระดับเอว ทดสอบ `NM_XR_WALL` และการพิงกำแพงตอน `DyingStagger` |
| **3. Stairs & Elevated Drop Tower** | 3 | บันได 12 ขั้น (`3m`) + หอคอยตกที่สูง 12 ขั้น (`6m`) ทดสอบ `NM_XR_LEDGE`, `highFall` และ Graded Raycast Grid |
| **4. Cover & Wounded Crawl** | 3 | แผงกำบังสูง `1.1m` และเสา ทดสอบ `TickCoverSeeking` และการคลาน/ยิงสวนจากพื้น |
| **5. Vehicle Ramming Lane** | 3 | ถนนยางมะตอยยาว `54m` + รถ Jeep ทดสอบ `CheckApproachingVehicleBrace` และ `nm_agent_car_hit` |
| **6. Water Pool & Diving Ledge** | 2 | แท่นกระโดด `+2.0m` เหนือผิวน้ำ `3.8m` ทดสอบ `nm_agent_set_water` แรงลอยตัวและการตกน้ำ |

### โหมดของบอทใน Test Range (`TestBotMode`)
1. **`Normal`:** บอท AI ปกติเต็มรูปแบบ
2. **`PureDummy` (`F8`):** ยืนนิ่งไม่ยิงไม่เดิน ไม่รัน Wounded AI (เหมาะทดสอบแรงปืนเพียวๆ)
3. **`WoundedAiActive`:** ยืนนิ่งรอจนกว่าจะโดนยิงนัดแรก จากนั้น Wounded AI จะเริ่มทำงานทันที (เหมาะทดสอบคลาน/สู้กลับ/หาที่กำบัง!)

---

## 2. ปุ่มลัดและหน้าต่างควบคุม (`UI/TestPanelUI.cs`)

### Default Hotkeys
| ปุ่ม | หน้าที่ |
|---|---|
| **`F6`** | เสกหรือวาร์ปหุ่นทดสอบมาตรงเป้าเล็ง (ใช้ได้ทุกแผนที่!) |
| **`F7`** | เปิด/ปิด **Delirium Test Panel** (ปรับค่าทุกอย่างแบบ Live + Reset Defaults) |
| **`F8`** | สลับโหมด `PureDummy` ↔ `Normal` |
| **`F9`** | ผลัก / Ragdoll บอทใต้เป้าเล็ง (`60 N·s`) |
| **`F10`** | ปล่อย Active Ragdoll ทั้งหมดกลับสู่ Ravenfield |

### ฟีเจอร์เด่นใน Test Panel (`F7`)
- **Main Menu Quick Launch:** ปุ่มกดเข้า `Launch Test Range` และ `Playroom Mirror Map` จากหน้าเมนูหลักทันที
- **Compact Debug HUD:** แสดงจำนวน Active Agents/Cap, Wounded, Frozen, เวลา Step (ms), และสถานะ `BodyHealthState` + `GetDiagnosticSummary()` ของตัวที่เล็งอยู่
- **Locational Wound Trigger Buttons:** ปุ่มจำลองแผลทันทีโดยไม่ต้องเล็งยิงเอง (`Break L-Leg`, `Break Both Legs`, `Break L-Arm`, `Surrender (R-Arm)`, `Stomach 50%/0%`, `Chest Right`, `Heart`, `Headshot`, `Heal / Stop Bleed`, `Push 60`, `Blast`)
- **Playroom Live Sync Panel:** เชื่อมต่อพอร์ต `47291`, สลับ `Exact Homer` / `RF Soldier`, สั่ง Reset Both, เปลี่ยนฉาก Playroom, ซ่อน Mesh เพื่อดูโครง 3D, อัด Log คู่ และดูค่า Parity สีสดๆ (`dCOM mm`, `MaxJoint°`, `FirstDiv`)
- **Playroom-Style Joint Inspector Window:** แสดงครบ **20 Effectors** แบบเรียลไทม์ (`actual → desired` องศา) พร้อมแถบสีความตึงข้อต่อ (เขียว `<10°`, เหลือง `<24°`, แดง `>=24°`), คอลัมน์เทียบ `PR dDeg` กับ Playroom และแถบ Axis Limits ของข้อต่อที่เลือก!

---

## 3. 3D GL Debug Overlay (`UI/DeliriumDebugOverlay.cs`) & `RigDiagnostics.cs`

### 3D Wireframe Overlay (`Camera.onPostRender`)
วาดเส้น 3D ทับภาพเกมด้วย `UnityEngine.GL` โดยไม่ต้องสร้าง Mesh:
- **3D World BVH:** พื้น/บันได = สีฟ้าอมเขียว (`ny > 0.55`), กำแพง = สีส้มอุ่น $\rightarrow$ มองเห็นทันทีว่า Raycast Grid เก็บขั้นบันไดและกำแพงครบหรือไม่!
- **3D Delirium Skeleton:** โครงกระดูก 21 ชิ้นเชื่อมตามจุดหมุนจริง (สีขาว $\rightarrow$ **สีแดงเมื่อสัมผัสพื้น/กำแพง**), กล่องลวดที่เท้าและมือ, จุด COM สีส้ม + เวกเตอร์ความเร็วสีเขียวมะนาว + เส้นดิ่งลงพื้นสีเขียว
- **Playroom Sync Visuals:** กล่อง Dynamic Obstacles สีม่วงแดง + Ghost COM ของ Playroom สีฟ้าอมเขียว (เห็นความต่างด้วยตาเปล่าทันที!)

### การ Dump Rig และอัด Trace 3 วินาที (`RigDiagnostics.cs`)
กดปุ่ม **`Record 3s Trace`** เพื่อเขียนไฟล์ `BepInEx/config/delirium-rig-dump.txt`:
- ข้อมูล `SkinnedMeshRenderer`, `RigBuildResult` (`Scale`, `FittedWeightKg`, `FinalWeightKg`, `nm_rig_check`, `nm_agent_check`)
- พิกัดข้อต่อ 21 ชิ้น + บรรทัด **`FIT_JOINTS_63:`** (ก๊อปไปรันซ้ำแบบ Headless ใน SmokeTest ได้ทันที!)
- มวล/รัศมี/ความยาวของทั้ง 21 ชิ้นส่วน + ตารางกระดูกทั้งต้นไม้
- **Time-Series Trace 30 แถว (`0.10s` ตลอด `3.05s`):** บันทึก Phase, ธง `bal/fall/rel/dead`, จำนวน Contact, จำนวนสามเหลี่ยมฉาก, ความสูงพื้น/ตัวละคร/COM และ **Top 4 ข้อต่อที่ Error สูงสุด**

---

## 4. ขั้นตอนการ Build & Deploy (`build-and-deploy.ps1`)

```powershell
# คอมไพล์เฉพาะ C# Mod และก๊อปลงเกม Ravenfield
.\build-and-deploy.ps1

# คอมไพล์ใหม่ทั้ง Rust Native DLL (delirium_physics.dll) + C# Mod
.\build-and-deploy.ps1 -RebuildNative
```

สิ่งที่สคริปต์ทำให้โดยอัตโนมัติ:
1. *(เมื่อใส่ `-RebuildNative`)* รัน `cargo build --release -p delirium-sdk --target x86_64-pc-windows-gnu` ด้วย `RUSTFLAGS="-C target-cpu=x86-64-v3"` ใน `c:\Git\delirium-physics-no-game`
2. รัน `dotnet build DeliriumRavenfield.csproj -c Release` (Target `.NET 4.7.1`, `x64`, `AllowUnsafeBlocks=false`)
3. **Conflict Mitigation:** ค้นหา Mod Ragdoll ที่อาจชน Harmony Hook กัน (`*Wero*Ragdoll*.dll`) ใน `BepInEx\plugins` แล้วเปลี่ยนชื่อเป็น `*.disabled` อัตโนมัติ
4. Deploy `DeliriumRavenfield.dll`, `delirium_physics.dll` และ `getup.net` (ถ้ามี) ไปยัง `<RavenfieldDir>\BepInEx\plugins\DeliriumRavenfield\`

---

## 🔗 บันทึกที่เกี่ยวข้อง
- [[03 - ระบบซิงค์ 2 ทางกับ Playroom (Lockstep Sync)]] — การใช้งาน Mirror Map และ `compare_sync_logs.py`
- [[01 - ไทม์ไลน์พัฒนาการ (Evolution v1.0 - v1.3)]] — จุดเริ่มต้นของ Test Arena และ Playroom Sync ใน v1.1.0
- [[02 - บันทึกความทรงจำและบทเรียนแก้บั๊ก (War Stories & Lessons Learned)]] — เคสบั๊กที่เครื่องมือเหล่านี้ช่วยจับได้
