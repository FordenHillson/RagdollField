---
title: ส่วนต่อขยาย Rust เพื่อ RagdollField
aliases:
  - Rust Custom Extensions
  - extras_wounded.rs
  - ส่วนต่อขยาย Rust เพื่อ RagdollField
tags:
  - rust
  - custom-behaviors
  - ffi
  - wounded-physics
  - delirium-sdk
created: 2026-12-04
updated: 2026-12-04
version: 1.3.0
---

# 🛠️ ส่วนต่อขยาย Rust เพื่อ RagdollField (`delirium-physics-no-game`)

> [!info] บริบท
> [[00 - สารบัญหลัก (MOC)|← กลับสารบัญหลัก]] | ก่อนหน้า: [[01 - เบื้องหลัง Delirium Physics Engine (Rust)]] | อ่านต่อ: [[03 - ระบบซิงค์ 2 ทางกับ Playroom (Lockstep Sync)]]

นอกจากฝั่ง C# ใน `delirium-ravenfield` แล้ว เราได้ต่อยอดโค้ด Rust ใน `c:\Git\delirium-physics-no-game` (12 ไฟล์ที่แก้ไข + 6 ไฟล์ใหม่) เพื่อให้ Active Ragdoll ทำพฤติกรรมบาดเจ็บทางยุทธวิธี, รองรับระดับความสูงพื้นที่หลากหลายของ Ravenfield, ส่งออก FFI ใหม่ๆ และแสดงโมเดลทหาร Ravenfield ใน Playroom ได้จริง

---

## 1. Live Extra Updates & 6 พฤติกรรมบาดเจ็บใหม่ (`extras_wounded.rs`)

### ก้าวสำคัญใน `extras.rs`: `Extra::update(&mut self, p: &mut P)`
เดิมที Extra Behaviors ของ Delirium รับพารามิเตอร์ได้แค่ตอนเริ่ม (`start=true`) เราจึงเพิ่มเมธอด `update` เข้าไปใน Trait `Extra` ทำให้ C# สามารถส่งข้อความแบบ **ไม่ใส่ `start=`** เพื่อ **อัปเดตพารามิเตอร์สดที่ 60 Hz** ได้ (เช่น เป้าเล็งที่กำลังเคลื่อนที่, ความเร็วจาก NavMesh, ความสูงพื้น `groundZ`, ระดับความอ่อนแรง `weakness`, และระดับการคุกเข่า `kneelAmount`)!

### 6 พฤติกรรมใหม่ใน `crates/delirium/src/extras_wounded.rs` (1,882 บรรทัด)

| # | ชื่อ Message | กลไกฟิสิกส์เด่นภายใน Rust |
|---:|---|---|
| 1 | **`woundedCrawl`** | คลานลากขา 1 ข้าง หรือคลาน 2 แขน (ขาพังหมด): ตรวจหงาย/คว่ำด้วย `torso_basis` แล้ว **พลิกตัวจากหงายเป็นคว่ำกับที่โดยไม่ไถล**, ใช้ `limb_ik` เอื้อม-ปักมือ-ดึงสลับแขน + ถีบขาดีแบบ Frog-kick และรองรับโหมด `shooting=true` (ดันอก/หัวพ้น `groundZ` เพื่อเล็งปืนด้วยมือขวา) พร้อม **`floor_drift_damping` แบบรู้ความเร็ว** (หยุดการไถลจากแรงกล้ามเนื้อเมื่อ `< 0.65 m/s` แต่ปล่อยฟรีเมื่อ `> 1.15 m/s` เพื่อให้โดนกระสุนแล้วกระเด็นได้ธรรมชาติ!) |
| 2 | **`woundedHop`** | กระโดดขาเดียว รองรับทั้งโหมด Partial Ragdoll (`anchorPos == 0` ให้ Unity คีย์เฟรมสะโพก+ขาดี) และโหมดฟิสิกส์ล้วน (`anchorPos != 0` พร้อม `apply_smooth_upright_assist` ที่ปลอดภัยต่อ Explicit Euler), รองรับ 5 `postureStyle`, `postureBias`/`sideBias`, กุมแผลด้านหน้าด้วยมือซ้าย และส่ง Feedback `woundedHopFell` เมื่อล้ม |
| 3 | **`woundedClutch`** | ทำงานได้ 2 โหมด:<br>• **ท่ายืน (`onGround=false`):** Partial Ragdoll ท่อนบน 5 สไตล์ (`Defiant`, `Shocked`, `SideGuard`, `ForwardClutch`, `GritBrace`), ตั้ง `oppose_gravity = 1.0`, บิดไหล่ + `headLook` ไปที่ `aimTarget` และเอื้อมมือซ้ายกุมแผลด้านหน้าลำตัว (`clutch_front_torso_left_arm`)<br>• **ท่านอน (`onGround=true`):** ดิ้นเจ็บอยู่กับที่ (`writhing=true`) หรือ Smoothstep ลุกครึ่งตัวใน `0.85 s` เป็นท่านั่งพิง/ท่าวิดพื้นเล็งยิง (พลิกตัวอัตโนมัติถ้านอนคว่ำหันหลังให้ศัตรู!) |
| 4 | **`surrender`** | ปล่อยแขนถือปืนห้อยหมดแรง (`stiffness=1.4, oppose_gravity=0`), เอื้อมมือดีข้ามมากุมแขนเจ็บ **โดยวางมือนอกรัศมีแคปซูลเพื่อกันอาการสั่นจากการชนตัวเอง (Self-Collision Buzz)**, มองผู้ยิงด้วย `headLook`, คุกเข่าตาม `kneelAmount ∈ [0,1]` และส่ง `surrenderFell` เมื่อทรุด |
| 5 | **`physicsGetUp`** | ท่าลุกด้วยฟิสิกส์ล้วน 4 ขั้น: Stage 0 พลิกหงาย→คว่ำกับที่ → Stage 1 ปักสองมือดันอกแบบ Cobra/Push-up → Stage 2 ชันเข่าครึ่งตัวเหนือเท้า → Stage 3 ยันตัวยืนตรงเหนือ `foot_mid` |
| 6 | **`holdRifle`** | จับไรเฟิลสองมือ (มือขวาที่ด้ามปืน, มือซ้ายยื่นไปข้างหน้า `0.29 m` ตาม `aim_dir` เชื่อมด้วย Virtual Foregrip Spring) และปลดอัตโนมัติเมื่อล้ม (`spine_up.z < 0.45` หรือสะโพกต่ำกว่า `0.48 m`) |

---

## 2. การปรับปรุง `nmshot.rs`, `msg.rs` และ `learned.rs`

### `msg.rs` & `nmshot.rs` (รองรับ "ฮึดสู้" และแอ่นอกหงายหลัง)
- เพิ่มพารามิเตอร์ `noReachLeft` และ `noReachRight` ใน `shot` เพื่อปล่อยแขนขวาให้ว่างสำหรับยิงสวนขณะมือซ้ายกุมแผล
- **รองรับ `spinePainMultiplier` ค่าติดลบ (Backward Chest Arch):** เมื่อ `lean < 0` จะกระจายน้ำหนักแอ่นกระดูกสันหลังส่วนบน `[0.65, 0.95, 1.30, 1.45]` พร้อม `oppose_gravity = 1.0` และแอ่นคออย่างเป็นธรรมชาติ (ส่วนถ้า `noReachRight` จะจำกัดการก้มหน้าไว้ไม่เกิน `0.10`)
- **ล็อกสายตาและลดแรงดึงอก:** ในโหมดฮึดสู้/ยืนต้าน จะล็อก `head_look_target` ที่ผู้ยิงแทนการก้มมองแผล, ลดมุมดึงไหปลาร้าเหลือ `20–30%` และลดแรงปฏิกิริยาใน `Shot::pull()` ลงเหลือ `0.22` เพื่อไม่ให้การเอื้อมมือไปกุมแผลดึงอกก้มลงมาเอง!

### `learned.rs` (ทำให้ `getup.net` ทำงานบนเนินเขาได้!)
> [!tip] ทำไม `getup.net` เดิมถึงพังในแผนที่ Ravenfield?
> เดิมที `getup.net` คำนวณความสูงสะโพกโดยสมมติว่าพื้นอยู่ที่ `z = 0` เสมอ แต่แผนที่ Ravenfield (เช่น เนินเขาหรือ Test Arena ที่ `Y = 10.0m`) พื้นไม่ได้อยู่ที่ 0!

- เพิ่มฟังก์ชัน **`obs_at`, `body_obs_at`, `step_at`, และ `standing_at`** ที่รับค่า `floor_z: f32` จริง
- ใน `nm_agent_learned_getup` จะยิง Raycast หา `floor_z` อัตโนมัติใน Tick แรก, จบการทำงานเร็วขึ้นเมื่อ `standing_at` ผ่านต่อเนื่อง 18 เฟรม และรองรับ `net_path == NULL` เพื่อสั่งยกเลิกอย่างสะอาด

---

## 3. FFI Exports ใหม่ใน `delirium-sdk` (`crates/delirium-sdk/src/lib.rs`)

เพิ่ม `extern "C"` 8 ฟังก์ชันใหม่ (พร้อมอัปเดต C Header, Python, C# และ Unity bindings):

| ฟังก์ชัน C ABI | หน้าที่ |
|---|---|
| `nm_build_set_part_radius(b, i, r)` | ปรับรัศมีแคปซูลเฉพาะชิ้นส่วน (ใช้ใน `SkeletonMapper.ApplyVisualSurfaceRadii`) |
| `nm_agent_create_exact(b, frames, parts, yaw, seed)` | สร้าง Agent จาก Transform ทั้ง 21×7 ชิ้นแบบเป๊ะๆ สำหรับ Playroom Lockstep Parity |
| `nm_agent_part_local_point(a, i, world_pt, out_local)` | แปลงจุดใน World Space เป็น Local NM Metres (ใช้เช็กโซนหัวใจและปักจุดเลือดไหล) |
| `nm_agent_effector_count(a)` / `nm_agent_effector_name(...)` | อ่านจำนวนและชื่อข้อต่อจริง (`hip_left`, `spine_0`, ...) |
| `nm_agent_get_effector(...)` | อ่านข้อมูล Joint Inspector รายข้อต่อ (`actual`, `desired`, `limits`, `stats`, `parts`) |
| `nm_agent_get_all_effectors(...)` | ดึงข้อมูลครบทั้ง 20 ข้อต่อใน 1 FFI Call (ลด Overhead สำหรับ 60 Hz Lockstep & Logger) |
| `nm_agent_contact_mask(a)` | คืน 32-bit Bitmask ว่าชิ้นส่วนไหนกำลังแตะพื้น/กำแพงอยู่บ้าง |

### การปรับพฤติกรรมใน SDK เพิ่มเติม
- **Dying-Shot Reactions:** เช็ก `dying_shot = a.shot.is_some() && !a.agent.relaxing()` เพื่อให้ตัวละครที่โดนยิงถึงตายยังสามารถยันกำแพงหรือกลิ้งตกบันไดได้ระหว่าง `DyingStagger`
- **One-Handed Wall Bracing:** เมื่อกำลังกุมแผลและเคลื่อนที่ช้า (`<= 1.4 m/s`) จะใช้เฉพาะ "แขนข้างที่ว่าง" ยันกำแพง เพื่อไม่ให้มือหลุดจากแผล
- **Unit Tests (`wounded_tests`):** เพิ่มชุดทดสอบอัตโนมัติ 4 เคสยืนยัน `woundedCrawl + pointArm`, `woundedHop`, `woundedClutch/surrender` และความเสถียรของท่าแอ่นหลัง vs ก้มหน้า

---

## 4. โมเดลทหาร Ravenfield ใน Playroom (`delirium-room/src/ravenfield.rs`)

เพื่อให้ดีบักสัดส่วนทหาร Ravenfield ได้ตรงๆ ใน Bevy Playroom โดยไม่ต้องเปิดเกม Unity ทุกครั้ง:
- เพิ่มพรีเซ็ตตัวละครลำดับ #14 **`RF` (`Ravenfield`, `1.78 m`, `77.5 kg`)** เข้าไปใน `BODIES()`
- ฝังไฟล์ **`rf_soldier_mesh.bin`** (`194 KB`, ฟอร์แมต `RFSM`: 19 Bind-Pose Bones, Vertices, Normals, Vertex Colors, 4-Bone Skin Weights, Triangles)
- `skin_soldier_mesh()` ทำ **4-Bone Linear Blend Skinning** สดๆ จาก 21 เฟรมของ Delirium พร้อมสลับสีชุด Eagle Blue ↔ Raven Red ตามสีใน Playroom และเพิ่มปุ่ม **Hold Rifle** (เรนเดอร์ปืนเชื่อมระหว่างมือซ้าย `16` และมือขวา `20`)

---

## 🔗 บันทึกที่เกี่ยวข้อง
- [[03 - ระบบซิงค์ 2 ทางกับ Playroom (Lockstep Sync)]] — `sync_bridge.rs`, `pistol_rig_bench.rs` และ `compare_sync_logs.py`
- [[03 - โครงสร้างร่างกาย 21 ชิ้นและ Skeleton Mapping]] — การใช้ `nm_build_set_part_radius` และ `RF` Soldier Calibration
- [[04 - พฤติกรรมต่อสู้ขณะบาดเจ็บ (Wounded Combat & AI)]] — ฝั่ง C# ที่ขับเคลื่อน 6 พฤติกรรมใหม่นี้
