---
title: ไทม์ไลน์พัฒนาการ (Evolution v1.0 - v1.3)
aliases:
  - Evolution Timeline
  - Changelog & Milestones
  - ไทม์ไลน์พัฒนาการ
tags:
  - history
  - changelog
  - milestones
  - memories
  - ragdollfield
created: 2026-12-04
updated: 2026-12-04
version: 1.4.0
---

# 📅 ไทม์ไลน์พัฒนาการ (Evolution v1.0 – v1.3)

> [!info] บริบท
> [[00 - สารบัญหลัก (MOC)|← กลับสารบัญหลัก]] | ก่อนหน้า: [[02 - เครื่องมือทดสอบและดีบัก (Test Arena, UI & Diagnostics)]] | อ่านต่อ: [[02 - บันทึกความทรงจำและบทเรียนแก้บั๊ก (War Stories & Lessons Learned)]]

บันทึกความทรงจำเส้นทางการพัฒนา **RagdollField** ตลอดช่วง **25 พฤศจิกายน – 3 ธันวาคม 2026** — จาก Mod Active Ragdoll เบื้องต้นที่แค่ล้มและเซ สู่ระบบฟิสิกส์การรบเต็มรูปแบบพร้อม Locational Wounds, Wounded AI, Playroom Lockstep Sync และความเสถียรระดับใช้งานจริง

---

## 🗺️ ภาพรวมเส้นทางการเติบโต

```mermaid
flowchart LR
    V10["v1.0.0\n25 Nov 2026\nฐานราก Active Ragdoll\n5,958 บรรทัด"]
    V11["v1.1.0\n26 Nov 2026\nLockstep Sync, Test Arena,\nLocational Wounds & Rig Fix\n+9,651 บรรทัด"]
    V12["v1.2.0\n28 Nov 2026\nDowned Fight-Back,\nBreathing, Neck/Waist Calib"]
    V121["v1.2.1\n28 Nov 2026\nแก้ศพแข็งกลางอากาศ\n& Mod Gore Swap"]
    V122["v1.2.2\n28 Nov 2026\nถอด HomerVisualBody\n& แก้บอทไม่โดนยิงล้มเอง"]
    V13["v1.3.0\n3 Dec 2026\n5 Posture Styles, ฮึดสู้,\nVisible Downed Aim, Anti-Fling"]
    V14["v1.4.0\n4 Dec 2026\nHeadless Sim Verification,\nS-Curve Rig, 7/7 Downed Aim,\nDyingStagger & Surrender Fixes"]

    V10 --> V11 --> V12 --> V121 --> V122 --> V13 --> V14
```

---

## 1. `v1.0.0` — Initial Release (`b0934f9`, 25 Nov 2026)
> *ก้าวแรก: นำ `delirium_physics.dll` (No-Game Mode) มารันใน Unity Mono x64 ของ Ravenfield*

- **สิ่งที่สร้างขึ้น:**
  - โครงสร้างหลัก: `Plugin.cs`, `DeliriumNative.cs`, `DeliriumRuntime.cs`, `ActorRagdollController.cs`, `SkeletonMapper.cs`, `LodManager.cs`, `WeaponForceNormalizer.cs`, `RavenfieldPatches.cs`, `TestPanelUI.cs` (`16` ไฟล์, `5,958` บรรทัด)
  - สูตรปรับแรงอาวุธ Workshop (`log1p + tanh`, Burst Budget, `MaxLimbDeltaV`)
  - Dual-Layer Entry Blend + Upper-Arm Follow (ลบรอยต่อจากถือปืนเป็น Ragdoll)
  - 2-Stage `holdPose` Death Collapse (แก้ปัญหาตายแล้วดีดเป็นท่า A-Pose)
  - `DeathAgony` 3 สไตล์ + ส่งต่อคืน `Actor.GetUp()` ตรงตามท่านอนหงาย/คว่ำ
  - LOD, การ Freeze ศพ, รองรับ Workshop Skin, รถชน/น้ำ/Near-Miss และหน้าต่าง `F7`

---

## 2. `v1.1.0` — The Giant Leap (`9b86b27`, 26 Nov 2026)
> *ก้าวกระโดดครั้งใหญ่ที่สุด (+9,651 บรรทัด ใน 21 ไฟล์): จาก "พอใช้ได้" สู่ "วัดผลได้ระดับมิลลิเมตร"*

- **ระบบพิสูจน์และทดสอบ (Engineering Infrastructure):**
  - สร้าง **2-Way Playroom Lockstep Sync** (`PlayroomSyncClient.cs`, `MiniJson.cs`, `sync_bridge.rs`) + แผนที่ `Delirium Playroom Mirror` + `compare_sync_logs.py`
  - สร้าง **Delirium Test Range** (6 สถานี, 24 หุ่นทดสอบ, Auto-Respawn, ปุ่มวาร์ป)
  - เพิ่ม **Playroom Joint Inspector** และ **3D GL Debug Overlay** (`DeliriumDebugOverlay.cs`)
- **ความสมจริงเชิงลึก (Locational Combat & Physics Parity):**
  - เพิ่ม **`BodyHealthState`** (8 โซนร่างกาย, เสียเลือด, Medkit) และ **`WoundedCombatController`** (กระโดดขาเดียว, คลาน 1–2 ขา, กุมท้อง, ยอมจำนน)
  - เพิ่ม **`DyingStagger`** (เซยันกำแพงกุมแผลพร้อมเลือดพุ่งก่อนทรุด) และ **`Blind-Fire`** (อาการปืนลั่น)
  - เพิ่ม **`EnginePhysicsProxy`** (21 Kinematic Rigidbodies บน Layer 2 ดัน Props ใน Unity)
  - ค้นพบและสร้าง **`NeutralizeBindPoseToStanding`** (แก้แขนกาง 46° ของทหาร Ravenfield), **Graded Raycast Grid** สำหรับ Mesh ที่อ่านไม่ได้, และ **Rapid-Shot Parity** (Batch เฉพาะเม็ดลูกซองภายใน 35 ms)

---

## 3. `v1.2.0` — Downed Life & Rig Calibration (`f2efa90`, 28 Nov 2026)
> *เติมชีวิตให้ช่วงเวลาบนพื้น และจูนโครงกระดูกทหาร Ravenfield ให้เทียบชั้น Playroom Homer*

- **ฟีเจอร์ใหม่:**
  - **Downed Fight-Back vs Writhing Roll:** บอทที่ล้มมีโอกาส `50%` ยิงสวนจากพื้น แทนที่จะนอนรอเฉยๆ
  - **Downed Chest Breathing (`UpdateAndApplyBreathing`):** หน้าอกขยับหายใจหอบตามอัตราเสียเลือดและค่อยๆ แผ่วดับใน `DeathAgony`
  - **Bleeding Finish-Off (`2–3` นัด):** ป้องกันบอทที่กำลังเสียเลือดกลายเป็นกระสอบทราย
  - เพิ่มตัวเลือก **`PhysicsGetUp`** (ลุกด้วยฟิสิกส์ล้วน) + Deploy `getup.net`
  - เพิ่ม `EnsureRagdollRenderersNeverCull` แก้ปัญหา Mesh ตัวละครหายวับเวลาล้มออกนอก Bounds เดิม
- **การ Calibrate โครงกระดูก:**
  - ปรับสัดส่วน `Spine0..3` เป็น `{0.14, 0.30, 0.48, 0.68}`, ตั้ง `Neck`/`Head` ตรงเหนือ `Spine3` (กำจัด Error คอหงายหลัง **+18°**!), บังคับระยะไหปลาร้า `0.055m` (38%), ลดรัศมีแขน/มือ และจำกัดเอว `<= 0.122m` ไม่ให้แขนเด้งเวลาเอื้อมกุมแผล

---

## 4. `v1.2.1` — Critical Bugfix: Mid-Air Corpses & Gore Mods (`b2fb52e`, 28 Nov 2026)
> *บทเรียนสำคัญเรื่อง "อย่าเชื่อแค่ความเร็วต่ำ" และ "อย่าไว้ใจ Matrix เมื่อเจอกระดูกสเกล 0"*

- **แก้ศพแข็งกลางอากาศตอน Instant Kill:**
  - เพิ่ม `SampleFloorHeightBelow` (`normal.y >= 0.55`), เช็กความสูงทั้งสะโพกและหัว + Contact จริงก่อน Freeze
  - แยกความสำคัญ Eviction ใน `LodManager`: ศพที่ยังไม่ถึงพื้นให้ปล่อยเข้า Unity PhysX (`ReleaseDeadToVanillaPhysics`) ห้าม Freeze กลางอากาศ!
- **แก้ Mod Gore / Dismemberment พังตอนสลับสกิน:**
  - ปกป้อง `Patch_Actor_SetModelSkin` ไม่ให้ทำลาย Ragdoll ตอนตาย
  - แก้ `ExtractBindPoseUpright` ไม่ใช้ `worldToLocalMatrix` กับกระดูกที่ถูกตัด (สเกล `0`) และสร้าง `SafeMatrixRotation`
  - เพิ่ม `Patch_ActiveRaggy_LateUpdate` กันเกมเขียนทับ Pose หลัง Delirium

---

## 5. `v1.2.2` — Pruning & Stability (`aaff2e3`, 28 Nov 2026)
> *บทเรียนของการ "กล้าตัดของทดลองทิ้ง" และการอุดช่องโหว่บอทล้มเองโดยไม่โดนยิง*

- **ถอด `HomerVisualBody.cs` (`UsePlayroomHomerModel`) ออก:** ลดความซับซ้อนที่ไม่จำเป็น กลับมามุ่งเน้นให้โมเดล Ravenfield และ Workshop Skin ทำงานสมบูรณ์แบบแทน
- **แก้ 4 สาเหตุที่ทำให้บอทไม่โดนยิงล้มเอง:**
  1. เพิ่ม Guard `isInvulnerable`, `<= 0.01` และ `__result == true` ใน `Patch_Actor_Damage`
  2. กรองระเบิดควัน/แฟลชแบงไร้แรง + เพิ่ม Wall LOS ใน `Patch_ActorManager_Explode`
  3. เพิ่มเงื่อนไขเข้มงวดใน `Patch_Projectile_Travel` (Near-Miss Flinch)
  4. จำกัดการดิ้น `ActiveFallen` เฉพาะตัวที่บาดเจ็บจากการต่อสู้จริง

---

## 6. `v1.3.0` — Combat Feel, Defiant Fight-Back & Polish (`2bd7e65`, 3 Dec 2026)
> *ยกระดับ "ความรู้สึกในการยิง" และความฉลาดของท่าทาง (+2,295 / -388 บรรทัด ใน 10 ไฟล์)*

- **ท่าเจ็บหลากหลาย 5 สไตล์ (`WoundedPostureStyle`) + Signed Spine Pain:** เลิกก้มหน้าซ้ำๆ เปลี่ยนเป็นแอ่นอกผงะ, ยืนป้องข้าง, กัดฟันต้าน, กุมท้อง อย่างเป็นธรรมชาติ
- **ระบบฮึดสู้ (`Defiant Fight-Back`):** ยืนเซ/ใกล้ตายแต่มือซ้ายกุมแผล มือขวายกปืนยิงสวนพร้อมสายตาล็อกผู้ยิง (`noReachRight=1`)
- **การเล็งยิงจากพื้นที่ "เห็นชัดและถูกหลักกายภาพ":** รอ Prop-up `1.05–1.40s`, ตรวจมุมต้นแขน `<=28°` + ปลายแขน `<=34°` + อก/มือลอยพ้นพื้นจริง, ถือแนวเล็ง `0.28s`, ปรับมุมลำกล้อง (`<=48°`) และเบี่ยง Blind-Fire ออกห่างผู้เล่น `>=58°`
- **ปรับจูนแรงปืน & แก้แรงดีดหลอก:** ปรับสูตร `WeaponForceNormalizer` (`32/45/140`, `0.72` tanh) เทียบ Playroom `45 N·s`, เพิ่ม `ClampPointToLivePart` (กำจัด Phantom Lever-Arm Torque), `BrakeCounterRunningVelocity`, `HeadshotKneeBuckleCollapse`
- **อุดบั๊กจุกจิกของ Ravenfield ครบชุด:**
  - `EnginePhysicsProxy` ข้าม Collision กับ AI บอททุกตัว (เลิกสะดุด Proxy ล้มเอง!)
  - Near-Miss ห้ามดึงบอทที่ยังไม่ Simulate เข้า Ragdoll
  - แก้ลุกแล้วลอย (`SyncAnimatorPosition` Patch), แก้กางร่มชูชีพบนพื้น (`CanDeployParachute` Patch), แก้False Fall หลังลุก (`FallOver.Prefix` + `FindSafeStandPosition`), และแก้ `TryWeighSkin` เพดาน `86 kg` + ส่ง `targetWeightKg` เข้า Background Tune ให้ตรงกันเป๊ะ!

---

## 7. `v1.4.0` — Simulation-Driven Physics Calibration & Wounded Polish (4 Dec 2026)
> *สร้างชุดจำลอง Headless 31 สถานการณ์ (`ragdollfield_sim.rs`) จับและแก้ 7 บั๊กฟิสิกส์เชิงลึกด้วยตัวเลขจริง*

- **Homer Anatomical S-Curve Rig Calibration (`SkeletonMapper.cs`):** จัดแนว `Pelvis / Spine0..Spine3 / Neck / Head / Clavicle / UpperArm` ตามเส้นโค้ง S-Curve กายวิภาคของ Homer ลด Idle Self-Collision จาก 7 ชิ้น (`0x8805b`) เหลือ `0` ชิ้น (`0x48` — เฉพาะฝ่าเท้า 2 ข้างเหมือน Homer เป๊ะ!), ลด `meanJErr` จาก `4.1°` เหลือ `2.9°`, และลด Idle Drift ลง `3.6×` (`0.080m → 0.022m`)
- **แก้ `WoundedClutch` Standing ทั้ง 5 สไตล์ไม่ให้พับตัว +60°:** ค้นพบว่า `nmdbm::oppose_gravity` ปิดตัวเองเป็น 0 เมื่อ Keyframe ช่วงล่าง (`"lb"`) จึงเพิ่มกำลังมอเตอร์สันหลัง (`12.2–14.4`) + แรงต้านโน้มถ่วงอกโดยตรง ทำให้ทั้ง 5 สไตล์แยกบุคลิกชัดเจน (`-15.4°` ถึง `+26.1°`, `headZ = 1.56–1.74m`)
- **แก้ `DyingStagger` ล้มใน 0.7s กลางทุ่งโล่ง:** ยิง Raycast ตรวจกำแพงจริงก่อนส่ง `balancerCollisionsReaction` (กันการสร้างกำแพงล่องหน 0.4m) ทำให้ `DyingStagger` ยืนเซได้ `1.82–2.20s` และพิงกำแพงจริง
- **แก้ `leanInDirection start=false` (`msg.rs`/`nm.rs`) และแยก Tier `SMG_WEAPON` (`t < 0.30`):** หยุดเอนถอยหลังได้อย่างถูกต้องและแยกความต่างปืนเบา-หนักชัดเจนขึ้น
- **100% Downed Aiming (`7/7`), Faster `WoundedCrawl` (2.7×–3.4×), และ Smooth `Surrender` Kneel:** เพิ่ม Hip-Pivot Torque ตอนนอนหันหลังให้ศัตรู, แรงยกแขนขวาใน `WoundedCrawl` โหมดยิง, Roll Hysteresis + Belly Stabilizer, และปรับแรงพยุง `Surrender` / `WoundedHop` + `DeathAgony` Wave 1/2 ให้แผ่วดับอย่างเป็นธรรมชาติ

---

## 🔗 บันทึกที่เกี่ยวข้อง
- [[02 - บันทึกความทรงจำและบทเรียนแก้บั๊ก (War Stories & Lessons Learned)]] — เจาะลึกเบื้องหลัง 12 บั๊กเด็ดจากไทม์ไลน์นี้
- [[00 - สารบัญหลัก (MOC)]] — กลับไปเลือกอ่านรายละเอียดแต่ละระบบ
