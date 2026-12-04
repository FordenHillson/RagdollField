---
title: ระบบซิงค์ 2 ทางกับ Playroom (Lockstep Sync)
aliases:
  - Playroom Lockstep Sync
  - PlayroomSyncClient
  - Mirror Map
  - ระบบซิงค์ 2 ทางกับ Playroom
tags:
  - lockstep-sync
  - networking
  - tcp
  - testing
  - benchmarking
  - parity
created: 2026-12-04
updated: 2026-12-04
version: 1.3.0
---

# 🔁 ระบบซิงค์ 2 ทางกับ Playroom (Lockstep Sync)

> [!info] บริบท
> [[00 - สารบัญหลัก (MOC)|← กลับสารบัญหลัก]] | ก่อนหน้า: [[02 - ส่วนต่อขยาย Rust เพื่อ RagdollField]] | อ่านต่อ: [[01 - Harmony Patches และกลไกเจาะเกม Ravenfield]]

หนึ่งในเครื่องมือทางวิศวกรรมที่ทรงพลังที่สุดในโปรเจกต์นี้คือ **2-Way Lockstep Sync** ระหว่าง **Bevy Playroom (Rust)** กับ **Ravenfield (Unity)** — ช่วยให้เราพิสูจน์ได้ในระดับ **มิลลิเมตร (mm)** และ **องศา (°)** ว่าฟิสิกส์ใน Unity ทำงานเหมือนต้นฉบับใน Rust ทุก Tick หรือเพี้ยนตรงข้อต่อไหน!

---

## 1. สถาปัตยกรรม Master-Clock Lockstep

```mermaid
sequenceDiagram
    participant PR as Bevy Playroom (Rust Server)<br/>127.0.0.1:47291 (Master Clock)
    participant RF as Ravenfield (Unity Client)<br/>PlayroomSyncClient.cs

    RF->>PR: {"type":"hello"}
    PR->>RF: {"type":"scene", stage, surfaces, blocks, tilted, floor_rects}
    Note over RF: สร้าง Unity Visual Stage + Mirror NmWorld ที่ z=0 เป๊ะตาม Playroom
    PR->>RF: {"type":"reset", frames[21x7], seed, strength, step_limit}
    Note over RF: nm_agent_create_exact() ตั้งค่าเริ่มต้นตรงทุกบิต

    loop ทุก Physics Tick (60 Hz)
        opt เมื่อผู้เล่นยิง/ผลักใน Ravenfield
            RF->>PR: {"type":"rf_cmd", "cmds":[msg, imp, kick, dead]}
        end
        PR->>PR: รันคำสั่ง + ก้าวฟิสิกส์ 1 Tick (1/60s)
        PR->>RF: {"type":"step", step, cmds, water, boxes, ref:{com,vel,ke,flags,cnt,j[20]}}
        RF->>RF: รันคำสั่งชุดเดียวกัน + nm_agent_step(1/60s)
        RF->>RF: คำนวณ Parity Diff (ΔCOM mm, ΔVel, MaxJoint°, FirstDivergence)
        opt เมื่อเปิดอัด Log
            PR-->>PR: เขียน playroom_sync_<session>.jsonl
            RF-->>RF: เขียน ravenfield_sync_<session>.jsonl
        end
    end
```

### รายละเอียดโปรโตคอล (`PlayroomSyncClient.cs` & `sync_bridge.rs`)
- **Transport:** TCP Localhost `127.0.0.1:47291` (`NoDelay = true`), ข้อความแบบ **NDJSON** (1 บรรทัด = 1 JSON Object) พาร์สด้วย `Sync/MiniJson.cs` (Zero-Dependency สำหรับ `.NET 4.7.1`)
- **Threading:** ฝั่ง Unity ใช้ Background Thread (`ReaderLoop`) อ่านเข้า `ConcurrentQueue<string>` แล้ว Main Thread ดึงมาประมวลผลสูงสุด `12` แพ็กเก็ต/เฟรม ใน `TickUpdate` (ฝั่ง Rust ใช้ Non-Blocking TCP + Deterministic RNG เมื่อเปิด `--sync`)

### โหมดการเทียบ 2 โหมด (`SyncParityMode`)
1. **`ExactHomer` (0):** ใช้ `BaseBuild` (`homer-own.json`) และ `nm_agent_create_exact` ด้วย `frames` จาก Playroom โดยตรง $\rightarrow$ ใช้พิสูจน์ว่า **Binding, Coordinate Transform และ World Geometry ตรงกัน 100% ระดับ Sub-Millimeter!**
2. **`RavenfieldSoldier` (1):** ใช้ Build ทหาร Ravenfield จริง (ปรับพื้นรองเท้าให้ตรงพื้น Playroom และคำนวณทิศหันหน้าจาก `Thigh_Left`/`Thigh_Right`) $\rightarrow$ ใช้เทียบและจูน **Rig Neutralization, น้ำหนักสกิน และรัศมีแคปซูล** ให้ใกล้เคียง Homer มากที่สุด!

---

## 2. สคีมาข้อความและแผนที่ `DeliriumPlayroomMirror`

### คำสั่งที่ Ravenfield ส่งกลับไป Playroom (2-Way Input)
| `type` | หน้าที่ |
|---|---|
| `hello` | แฮนด์เช็กเมื่อเชื่อมต่อหรือโหลดฉาก |
| `req_reset` | สั่งรีเซ็ตทั้ง 2 ฝั่งพร้อมกัน (`stand: true/false`) |
| `req_stage` | เปลี่ยนฉาก Playroom สดๆ (`room`, `bigstairs`, `lowwall`, `rooftop`, `street`) |
| `req_record` | สั่งเริ่ม/หยุดอัดไฟล์ JSONL พร้อมกันทั้ง 2 ฝั่งด้วย `session` ID เดียวกัน |
| `rf_cmd` | ส่งต่อการยิง (`ForwardShot`), ผลัก (`ForwardPush`), ระเบิด (`ForwardExplosion`), ตี (`ForwardMelee`) ไปยัง Master Clock (`k: "msg" | "imp" | "kick" | "dead"`) |

### แผนที่ `DeliriumPlayroomMirror.rfld` (`PlayroomMirrorSceneConstructor.cs`)
- ฉาก 1v1 สร้างด้วย Code: ผู้เล่นอยู่ที่ `(0, 10.1, -4.5)` หันหน้า `+Z`, บอทแดง (`PureDummy`) อยู่ที่ `(0, 10.05, 0)` หันหน้า `-Z`
- เลื่อนพื้นจริงของแผนที่ลงไปที่ `Y = 8.0` แล้ววางแผ่นพื้น `PlayroomMirror_BaseFloor` ขนาด `100×100` ที่ `Y = 10.0` (ซ่อนแผ่นพื้นอัตโนมัติเมื่อฉาก Playroom เป็นสระน้ำ `pool = true`)
- เมื่อได้รับแพ็กเก็ต `scene` จะสร้างกล่อง/บันได/กำแพงทั้ง Visual Unity และ `NmWorld` ด้วยตารางพื้น `1m × 1m` และกล่อง 12 สามเหลี่ยมแบบเดียวกับ Playroom เป๊ะ!
- **Real-Time Divergence Latch:** จับตาดูทุก Tick ถ้า `ΔCOM > 5 mm` หรือ `MaxJointErr > 2°` หรือธงสถานะไม่ตรง (`!FlagsMatch`) จะบันทึกเลข Tick แรกที่เริ่มเพี้ยน (`FirstDivergenceStep`) ไว้ทันที

---

## 3. เครื่องมือวิเคราะห์แบบออฟไลน์ (Headless Benchmark & Log Diff)

### A. `tools/compare_sync_logs.py` (ตัวเปรียบเทียบ Log 2 ฝั่ง)
เทียบ `playroom_sync_<session>.jsonl` กับ `ravenfield_sync_<session>.jsonl` ตามเลข `step` ของแต่ละ Segment (แบ่งตาม Reset):
```powershell
python tools/compare_sync_logs.py --latest
python tools/compare_sync_logs.py --latest --all-segments --csv diff.csv
```
**สิ่งที่รายงาน:**
- Tick แรกที่เริ่มคลาดเคลื่อน (`First divergence tick`)
- ค่า Mean / P95 / Max ของ **COM Error (mm)**, **Velocity Error (m/s)** และ **Kinetic Energy Error (J)**
- ความต่างของ Flags (`bal`, `fall`, `catch`, `relax`, `dead`) และ Contact Mask
- **Top 5 ข้อต่อที่เพี้ยนมากที่สุด** พร้อมมุม `actual → desired` และค่า `strength/damping`

### B. `crates/delirium-sdk/examples/pistol_rig_bench.rs` (Headless Parity Benchmark)
รันเทียบแบบ Headless ไม่ต้องเปิดเกม เพื่อวัดคุณภาพการ Calibration ระหว่าง **Playroom Homer** vs **`RF_Raw`** vs **`RF_Neutralized`** (`76.5 kg`):
- **16 เคสยิงปืนพก:** 8 โซนร่างกาย × ยิง 1 นัด / 3 นัด
- **5 เคสท่าบาดเจ็บ & ลุก:** `WoundedCrawl_Supine`, `Supine_Aim`, `Prone_Aim`, `PhysGetUp_Supine`, `PhysGetUp_Prone`
- รายงานระยะเซ, เวลาล้ม, ระยะมือเอื้อมถึงแผล, ความต่างมุมข้อต่อเฉลี่ย, ความต่างตำแหน่ง 21 ชิ้น และส่งออก Trace 15 Hz เป็น JSONL

> [!tip] บทเรียนวิศวกรรมจากการสร้าง Lockstep Sync
> ก่อนมี Lockstep Sync การแก้ปัญหา "ทำไมใน Unity บอทล้มไม่เหมือนใน Playroom?" คือการเดาด้วยสายตาซึ่งเสียเวลามาก แต่พอมี `PlayroomSyncClient` + `compare_sync_logs.py` + `pistol_rig_bench.rs` เราสามารถเห็นได้ทันทีถึงระดับข้อต่อว่า "ข้อต่อ `neck_lower` เพี้ยนไป +18° ตั้งแต่ Tick 0" หรือ "หน้าแข้ง `Shin_Left` แตะพื้นตั้งแต่นาทีแรก (`cnt=108`)" ทำให้แก้ต้นตอได้ตรงจุดทุกครั้ง!

---

## 🔗 บันทึกที่เกี่ยวข้อง
- [[03 - โครงสร้างร่างกาย 21 ชิ้นและ Skeleton Mapping]] — ผลลัพธ์ที่ได้จากการจูนด้วย Lockstep Sync (`NeutralizeBindPoseToStanding`, `Neck Verticalization`)
- [[02 - เครื่องมือทดสอบและดีบัก (Test Arena, UI & Diagnostics)]] — ปุ่มควบคุม Sync และ Joint Inspector ใน `TestPanelUI`
- [[02 - บันทึกความทรงจำและบทเรียนแก้บั๊ก (War Stories & Lessons Learned)]] — เคสจริงที่จับได้ด้วยระบบนี้
