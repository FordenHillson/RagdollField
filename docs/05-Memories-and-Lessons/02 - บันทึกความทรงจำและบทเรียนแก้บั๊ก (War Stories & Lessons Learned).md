---
title: บันทึกความทรงจำและบทเรียนแก้บั๊ก (War Stories & Lessons Learned)
aliases:
  - War Stories
  - Lessons Learned
  - บันทึกความทรงจำและบทเรียนแก้บั๊ก
  - Postmortems
tags:
  - lessons-learned
  - war-stories
  - postmortem
  - debugging
  - memories
  - engineering-principles
created: 2026-12-04
updated: 2026-12-07
version: 1.4.2
---

# 🧠 บันทึกความทรงจำและบทเรียนแก้บั๊ก (War Stories & Lessons Learned)

> [!info] บริบท
> [[00 - สารบัญหลัก (MOC)|← กลับสารบัญหลัก]] | ก่อนหน้า: [[01 - ไทม์ไลน์พัฒนาการ (Evolution v1.0 - v1.3)]]

> [!abstract] ทำไมหน้านี้ถึงสำคัญที่สุดในคลังความรู้?
> โค้ดอาจเปลี่ยนไปตามกาลเวลา แต่ **ความเข้าใจว่าทำไมระบบฟิสิกส์และเกมเอนจินถึงพังในรูปแบบที่คาดไม่ถึง** คือสมบัติที่ติดตัวไปใช้ได้ในทุกโปรเจกต์ในอนาคต นี่คือ **12 เหตุการณ์แก้บั๊กที่จำไม่ลืม** จากการสร้าง RagdollField พร้อมหลักคิดวิศวกรรมที่ตกผลึกได้

---

## 🔥 12 War Stories (เหตุการณ์จริง อาการ ต้นตอ และวิธีแก้)

### 1. ศพแข็งค้างกลางอากาศตอนโดนยิงตายทันที (v1.2.1)
- **อาการ:** บอทโดน Headshot หรือโดนยิงกลางอากาศ/บันได แล้วตัวแข็งนิ่งเป็นรูปปั้นลอยอยู่กลางอากาศ!
- **ต้นตอ (3 เด้งพร้อมกัน):**
  1. เงื่อนไข Freeze ศพเดิมเช็กแค่ "ความเร็วต่ำ" ซึ่งศพที่พิงกำแพงหรือค้างขอบบัวผนังก็มีความเร็วเป็น `0` และ Raycast พื้นเดิมไปโดนหน้าตัดกำแพง/บัวผนัง (`normal.y < 0.55`) แล้วนึกว่าเป็นพื้น!
  2. เมื่อ Slot เต็ม `18` ตัว `LodManager` เลือก Evict ศพที่กำลังร่วงอยู่กลางอากาศแล้วสั่ง `FreezeDeadCorpse()` ทันที!
  3. เวลายกเลิก Takeover แล้วคืนให้ Unity เดิมไม่ได้ปลุก `Rigidbody` ให้พ้นโหมด `isKinematic`
- **วิธีแก้ & บทเรียน:**
  - ใช้ `SampleFloorHeightBelow` ที่บังคับ `normal.y >= 0.55` และตรวจทั้งความสูง **สะโพก + หัว + Contact จริง** ก่อน Freeze
  - แยก Eviction: ศพที่ยังไม่ถึงพื้น **ห้าม Freeze เด็ดขาด** ให้เรียก `ReleaseDeadToVanillaPhysics()` ส่งต่อความเร็วให้ Unity PhysX ดึงร่วงตามแรงโน้มถ่วงแทน!
  - **หลักคิด:** *"ความเร็ว = 0 ไม่ได้แปลว่าถึงพื้น — ต้องตรวจ Geometry และ Contact เสมอ"*

---

### 2. บอทลุกขึ้นแล้วลอยสูงจากพื้น ~0.8 เมตร (v1.3.0)
- **อาการ:** พอบอทล้มแล้วส่งกลับไปให้เกมเล่นท่า `Actor.GetUp()` ตัวบอทกลับวาร์ปลอยขึ้นกลางอากาศ ~0.8–1.0 เมตร แล้วค่อยตกลงมาล้มซ้ำ!
- **ต้นตอ:** แกะโค้ดภายในของเกม `ActiveRaggy.SyncAnimatorPosition` (Coroutine) พบว่าเกมยิง `Physics.Raycast(hipPos, Vector3.down, 2f)` **โดยไม่ใส่ LayerMask**! ทำให้ Raycast ไปชน **Hitbox ท่ายืนของตัวบอทเอง** แล้วนึกว่าหัวเข่า/สะโพกของตัวเองคือพื้นดิน!
- **วิธีแก้ & บทเรียน:**
  - เขียน Harmony Postfix ดัก `MoveNext()` ของ Coroutine `SyncAnimatorPosition` แล้ววาง `raggy.transform.position.y` ลงบนพื้นจริงด้วย `TrySampleExactFloorBelow`
  - **หลักคิด:** *"เวลาทำ Mod เกม อย่าเชื่อว่าโค้ดต้นฉบับของเกมจะใส่ LayerMask ถูกทุกจุด — แกะดูให้ถึง IL/Coroutine!"*

---

### 3. บอทกางร่มชูชีพกลางพื้นดิน! (v1.3.0)
- **อาการ:** บอทที่นอนบาดเจ็บหรือเพิ่งลุกขึ้นบนพื้นราบ จู่ๆ กางร่มชูชีพพรึ่บกลางสนามรบ!
- **ต้นตอ:** เราใช้ Harmony ปิด `Actor.UpdateRagdollStates` เพื่อไม่ให้เกมแย่งสั่ง Auto-Getup แต่ `UpdateRagdollStates` ดันเป็นจุดเดียวที่เกมคอยรีเซ็ตตัวนับถอยหลังกางร่มชูชีพ (`parachuteCountdown`) พอปิดไว้ ตัวนับเลยไหลครบแล้วเกมนึกว่าบอทกำลังตกจากเครื่องบิน!
- **วิธีแก้ & บทเรียน:**
  - เพิ่ม `Patch_Actor_CanDeployParachute` คืน `false` + รีเซ็ตตัวนับร่มชูชีพสำหรับตัวละครที่ Delirium คุมอยู่ (ยกเว้นตกจากที่สูงจริงๆ)
  - **หลักคิด:** *"การ `return false` ข้ามเมธอดเกมใน Harmony Prefix มักมี Side-Effect แฝงที่มองไม่เห็นในเมธอดนั้น — ต้องไล่เช็กทุก State ที่เมธอดนั้นเคยรีเซ็ต"*

---

### 4. หน้าแข้งขูดพื้น (`cnt=108`) จนบอทเข่าอ่อนล้มเอง (v1.1.0)
- **อาการ:** ใน Playroom Sync บอททหาร Ravenfield ยืนเฉยๆ ก็ขาสั่นและล้มง่ายกว่า Homer มาก ทั้งที่ยังไม่ได้โดนยิง และ Log โชว์ `cnt=108` ตลอดเวลา
- **ต้นตอ:** ตอนปรับรัศมีแคปซูลให้พอดีกับโมเดล Low-Poly เราเผลอขยายรัศมี **หน้าแข้ง (`Shin_Left/Right`, Parts 2 & 5)** เกิน `0.058m` ทำให้หัวท้ายทรงกลมของแคปซูลหน้าแข้ง **ยื่นทะลุลงต่ำกว่าพื้นรองเท้า** จนหน้าแข้งขูดพื้นตลอดเวลา!
- **วิธีแก้ & บทเรียน:**
  - ยกเว้น `Shins (2,5)` ไม่ขยายรัศมี และจำกัดเอว `Spine0/1 (7,8) <= 0.122m` (ไม่ให้แขนเด้งเวลาเอื้อมกุมแผล)
  - **หลักคิด:** *"แคปซูลมีความยาวรวมซีกทรงกลมสองปลาย (`halfLen + radius`) — การเพิ่ม `radius` ทำให้ชิ้นส่วน 'ยาวขึ้น' ด้วย ไม่ใช่แค่ 'อ้วนขึ้น'!"*

---

### 5. แขนกาง 46° และคอหงายหลัง +18° ของโมเดลทหาร Ravenfield (v1.1.0 & v1.2.0)
- **อาการ:** ทหาร Ravenfield เวลาเข้า Active Ragdoll ไหล่จะบิดตึง แขนหมุนเข้าซี่โครง และหัวหงายหลังแปลกๆ เมื่อเทียบกับ Playroom Homer
- **ต้นตอ:** ตรวจผ่าน `pistol_rig_bench.rs` และ Joint Inspector พบว่า Bind-Pose ของทหาร Ravenfield กางแขน `46°`, งอศอก `40°`, วาง `Hips` ต่ำกว่าแนวสะโพก และคอเอียงหลัง `+18°` ทำให้ `nm_rig_create` จำค่า Rest Pose ผิด!
- **วิธีแก้ & บทเรียน:**
  - สร้าง **`NeutralizeBindPoseToStanding`** หมุนแขน/ขาของ Bind-Pose ให้ตรงทิศยืนมาตรฐานของ Homer ก่อนส่งเข้า `nm_rig_create` + ปรับสัดส่วน `Spine0..3` เป็น `{0.14, 0.30, 0.48, 0.68}` และจัด `Neck`/`Head` ให้ตั้งตรงเหนือ `Spine3`
  - **หลักคิด:** *"ก่อนส่ง Skeletal Rig จากเอนจินหนึ่งไปอีกเอนจินหนึ่ง ให้ Neutralize ท่าตั้งต้นเข้าสู่ Canonical Frame เดียวกันเสมอ อย่าปล่อยให้ A-Pose/T-Pose ไปปนเปื้อน Joint Limits"*

---

### 6. Mod Gore / Dismemberment ทำเกมค้างและ Ragdoll หายวับ (v1.2.1)
- **อาการ:** เมื่อลง Mod ตัดแขนขา (Gore Mutator) แล้วบอทหัวขาด/แขนขาด ตัวละครแข็งค้างกลางอากาศหรือหายวับ
- **ต้นตอ (2 จุด):**
  1. Mod Gore เรียก `Actor.SetModelSkin` ตอนตายเพื่อสลับเป็นสกินเลือดสาด แต่ Patch เดิมของเราสั่งทำลาย Delirium Agent ทันทีทุกครั้งที่ `SetModelSkin` ถูกเรียก!
  2. Mod Gore ซ่อนแขนที่ขาดด้วยการตั้ง `localScale = (0, 0, 0)` พอ `SkeletonMapper` เรียก `parent.worldToLocalMatrix` และ `Matrix4x4.rotation` ก็เกิด Singular Matrix $\rightarrow$ **`NaN` ระบาดทั้งโครงกระดูก!**
- **วิธีแก้ & บทเรียน:**
  - ให้ `Patch_Actor_SetModelSkin` ปล่อยผ่านถ้าบอทตาย/กำลัง Simulate อยู่
  - เลิกใช้ `worldToLocalMatrix` เปลี่ยนเป็น `Matrix4x4.TRS(localPos, localRot, Vector3.one)`, ข้ามกระดูกที่ `lossyScale.sqrMagnitude < 1e-4`, และสร้าง `SafeMatrixRotation` ที่มี NaN Guard
  - **หลักคิด:** *"ในโลก Modding เกมอื่นสามารถตั้ง `localScale = 0` บนกระดูกใดก็ได้ทุกเมื่อ — โค้ดคำนวณ Matrix ต้องทนต่อสเกล 0 และ NaN ได้เสมอ"*

---

### 7. บอทที่ไม่ได้โดนยิง เดินอยู่ดีๆ ก็ล้มกลิ้งเอง! (v1.2.2 & v1.3.0)
- **อาการ:** บอท AI ที่เดินผ่านศพหรืออยู่ใกล้การยิงปะทะ จู่ๆ ทรุดล้มลงไปเองทั้งที่เลือดเต็ม 100
- **ต้นตอ (หลายสาเหตุซ้อนกัน — ต้องแกะทีละชั้น!):**
  1. `EnginePhysicsProxy` (21 Kinematic Rigidbodies ของศพ) เคยสั่ง `IgnoreCollision` แค่กับผู้เล่น **ไม่ได้ข้าม AI บอทตัวอื่น** ทำให้บอทที่เดินเหยียบศพสะดุด Proxy จน `Actor.UpdateMovement` สั่ง `FallOver`!
  2. `Patch_Projectile_Travel` (Near-Miss Flinch) ดึงบอทที่ยังไม่โดนยิงหลุดจาก Animator เข้า Full-Body Ragdoll
  3. ระเบิดควัน/แฟลชแบง (`force <= 1`) ทะลุเข้า `Patch_ActorManager_Explode` โดยไม่มี Wall LOS check
  4. `Actor.Damage` ส่งอีเวนต์แม้ตัวละคร `isInvulnerable` หรือ `__result == false`
- **วิธีแก้ & บทเรียน:**
  - `EnginePhysicsProxy` ข้าม Collision กับ `ActorManager.actors` ทุกตัว
  - Near-Miss Flinch ทำงานเฉพาะบอทที่ **กำลัง Simulate ใน Delirium อยู่แล้วเท่านั้น**
  - กรองระเบิดไร้แรง + ตรวจ Wall LOS + ตรวจ `__result == true`
  - **หลักคิด:** *"อย่าดึงตัวละครจาก Animated เข้า Full-Body Physics โดยไม่มีแรงกระทบจริง (เช่น เสียง/ลมเฉียด) เพราะต้นทุนความเสี่ยงของการเสียสมดุลสูงเกินไป"*

---

### 8. พื้นกระจกล่องหนเหนือบันไดและหน้าผา (v1.1.0)
- **อาการ:** บอทที่โดนยิงบนขอบตึกหรือหัวบันไดไม่ยอมกลิ้งตกบันได แต่ไถลลอยอยู่กลางอากาศระดับเดียวกับพื้นชั้นบน!
- **ต้นตอ:** โค้ดเริ่มต้นเคยใส่ `nm_world_add_floor(world, groundY)` เป็นพื้นราบอนันต์ควบคู่กับ Mesh ฉาก ทำให้ช่องว่างของบันไดและขอบหน้าผามี "พื้นกระจกล่องหน" ปิดไว้หมด!
- **วิธีแก้ & บทเรียน:**
  - ใช้ `nm_world_add_floor` **เฉพาะเมื่อเก็บได้ 0 สามเหลี่ยมเท่านั้น** และสร้าง Graded Raycast Grid (`0.25m` ใกล้ตัว) + Wall Probe 16 ทิศสำหรับ `MeshCollider` ที่อ่านไม่ได้
  - **หลักคิด:** *"Fallback ที่ดูเหมือน 'ปลอดภัยไว้ก่อน' (เช่น Infinite Ground Plane) สามารถทำลายฟิสิกส์ของสภาพแวดล้อมแนวดิ่งได้ทั้งระบบ"*

---

### 9. แรงบิดผี (Phantom Lever-Arm Torque) ดีดตัวละครหมุนติ้ว (v1.3.0)
- **อาการ:** บางครั้งยิงปืนพกธรรมดาโดนแขนหรือไหล่ แต่ตัวละครหมุนปั่นเป็นลูกข่างปลิวข้ามห้อง
- **ต้นตอ:** Hitbox ของ Unity เหลื่อมจากตำแหน่งจริงของชิ้นส่วน Delirium อยู่บ้าง เมื่อส่ง `hitPoint` ดิบเข้าไป คำนวณ $\boldsymbol{\tau} = \mathbf{r} \times \mathbf{J}$ แขนคาน $\mathbf{r}$ ที่ยาวเกินผิวจริงสร้างทอร์กมหาศาล + `shockSpinLiftForceMult` ช่วยงัดตัวลอย!
- **วิธีแก้ & บทเรียน:**
  - เพิ่ม `ClampPointToLivePart` บีบจุดกระทบลงบนผิวแคปซูลจริงของ Delirium (`0.13m` ลำตัว / `0.085m` แขนขา) + ปิด `shockSpinLiftForceMult = 0` และจำกัด `shockSpin ∈ [12, 36]`
  - **หลักคิด:** *"Impulse เล็กๆ ที่กระทำผ่าน Lever Arm ที่ผิดตำแหน่งเพียง 20 ซม. ให้พลังงานการหมุนมหาศาล — Clamp จุดกระทบเข้ากับ Live Physics Proxy เสมอ"*

---

### 10. สกิน Low-Poly หนัก 101 kg จนเข่าอ่อน และ Background Tune จูนผิดน้ำหนัก (v1.3.0)
- **อาการ:** ทหาร Ravenfield ดูเหมือนจะยืนไม่ค่อยอยู่ ขาอ่อนทรุดง่ายเวลาโดนยิงเบาๆ
- **ต้นตอ:** `nm_build_weigh_skin` คำนวณมวลจากปริมาตรกล่องของโมเดล Low-Poly ได้ถึง **101 kg** (หนักกว่าคนปกติ 30%) แถมตอน Background Adaptive Tune ยังส่งน้ำหนักตั้งต้นไปจูนไม่ตรงกับน้ำหนักที่ Clamp ไว้จริง!
- **วิธีแก้ & บทเรียน:**
  - จำกัดเพดาน `TryWeighSkin` ไว้ที่ `[70, 86] kg` (Clamp เป็น `74..84 kg`) และส่ง `targetWeightKg` เดียวกันเป๊ะเข้า `ThreadPool` ตอนรัน `nm_build_tune`
  - **หลักคิด:** *"โมเดล Low-Poly มีปริมาตรอากาศหลอก (เสื้อผ้า/กระเป๋า/ทรงกล่อง) เยอะกว่ากายวิภาคจริง และทุกอย่างที่ Tune เบื้องหลังต้องใช้พารามิเตอร์ตรงกับ Runtime 100%"*

---

### 11. `getup.net` ใช้ไม่ได้บนแผนที่เนินเขา (Rust `learned.rs`)
- **อาการ:** ท่าลุกด้วย Neural Net ทำงานดีใน Playroom แต่พอมาอยู่ใน Test Arena (`Y = 10.0m`) บอทกลับนอนดิ้นไม่ยอมลุก
- **ต้นตอ:** ฟังก์ชัน `obs()` ใน `learned.rs` ใช้ค่า `pelvis.z` ตรงๆ โดยสมมติว่าพื้นโลกอยู่ที่ `z = 0` พอพื้นอยู่ที่ `z = 10.0m` โครงข่ายประสาทเทียมเลยนึกว่าตัวละครลอยอยู่สูงจากพื้น 10 เมตร!
- **วิธีแก้ & บทเรียน:**
  - เพิ่ม `obs_at` / `step_at` / `standing_at` ที่ลบ `floor_z` ออกก่อนป้อนเข้า MLP และยิง Raycast หา `floor_z` อัตโนมัติใน `nm_agent_learned_getup`
  - **หลักคิด:** *"Observation ของ Reinforcement Learning / Policy Network ต้องเป็น Translation-Invariant เทียบกับพื้นท้องถิ่น (Relative to Floor) เสมอ"*

---

### 12. การตัดสิน Headshot สองทาง ทำให้บอทโดนเฉียดหัวแล้วไม่ยอมลุกตลอดกาล
- **อาการ:** บอทโดนกระสุนปืนเบาเฉียดหัว ไม่ตาย แต่ล้มลงแล้วนอนนิ่งไม่ยอมลุกอีกเลย
- **ต้นตอ:** ฝั่ง Rust เปิด `headshot_kills = 1` เป็นค่าเริ่มต้น พอโดน Part 12 (Head) Rust ตั้ง `a.dead = true` เองทันที แม้ฝั่ง Ravenfield บอทจะยังมี HP เหลือ ทำให้ `nm_agent_should_get_up` คืน `0` ตลอดไป!
- **วิธีแก้ & บทเรียน:**
  - ตั้ง `nm_set_headshot_kills(0)` ทันทีตอนเริ่มต้น เพื่อให้ **เกม (Ravenfield) เป็น Single Source of Truth เรื่องความเป็นความตายเพียงหนึ่งเดียว**
  - **หลักคิด:** *"ห้ามมี 2 ระบบตัดสินสถานะสำคัญ (เช่น ตาย/ไม่ตาย) แยกกันโดยไม่ซิงค์ — กำหนด Single Source of Truth ให้ชัดตั้งแต่ต้น"*

---

### 13. `oppose_gravity = 1.0` ไม่มีผลเมื่อ Keyframe ช่วงล่าง — ทำ 5 สไตล์บาดเจ็บพับตัว +60° (v1.4.0)
- **อาการ:** ในการจำลอง Headless (`ragdollfield_sim.rs`) พบว่า `WoundedClutch` ท่ายืนทั้ง 5 สไตล์ (แม้แต่ `ShockedLeanBack`) พับตัวไปข้างหน้า `+46°..+63°` จนหัวตกมาที่ `0.95m`
- **ต้นตอ:** `nmdbm::oppose_gravity` เช็กว่าเท้าสัมผัสพื้นหรือไม่ (`doll.touch[foot]`) ถ้าไม่มี Contact จะตั้ง `g = Vec3::ZERO` ทันที และเมื่อ `nm_agent_keyframe("lb", 1)` พินขาไว้ เท้าจะไม่เกิด Contact ทำให้แรงโน้มถ่วงดึงลำตัว 30 kg พับลงเต็มๆ
- **วิธีแก้ & บทเรียน:** เพิ่ม `SPINE()` stiffness (`12.2–14.4`) + แรงต้านแรงโน้มถ่วงบนอกโดยตรงเมื่อ Keyframe ช่วงล่าง
  - **หลักคิด:** *"อย่าเชื่อแค่ชื่อ Flag (`oppose_gravity = 1.0`) — ตรวจสอบเงื่อนไขภายในเอนจินและวัดมุมข้อต่อจริงใน Simulation เสมอ"*

---

### 14. กำแพงล่องหน 0.4 เมตรจาก `balancerCollisionsReaction` ตัด `DyingStagger` ล้มใน 0.7s (v1.4.0)
- **อาการ:** บอทที่โดนยิงเข้า `DyingStagger` กลางทุ่งโล่งล้มภายใน `0.70–0.80s` ทุกครั้ง แทนที่จะเซ `1.5–2.2s`
- **ต้นตอ:** `extras_fall.rs` กำหนดว่าถ้าส่ง `balancerCollisionsReaction` โดย `objectBehindVictimPos == 0` ให้จำลอง "กำแพงสูงระดับเอวห่าง 0.4m ด้านหลัง" แล้วลดแรงขา 85% หลัง 0.6–0.75s!
- **วิธีแก้ & บทเรียน:** ยิง `Physics.Raycast` ตรวจหากำแพงจริงด้านหลังในระยะ `2.2m` ก่อนส่ง `balancerCollisionsReaction` พร้อมพิกัดและ Normal จริง

---

### 15. `leanInDirection start=false` ถูกละเลยใน `msg.rs` (v1.4.0)
- **อาการ:** หลังครบเวลาเอนเซ `0.32–0.56s` โค้ด C# ส่ง `"leanInDirection start=false"` แต่บอทยังคงเอนถอยหลังต่อไปไม่หยุด
- **ต้นตอ:** `crates/delirium/src/msg.rs` ไม่ได้เช็ก `start == Some(false)` สำหรับ `leanInDirection` / `leanToPosition` / `leanTowardsObject` จึงส่ง `lean_amount` เดิมซ้ำด้วยระยะเวลา `f32::INFINITY`!
- **วิธีแก้ & บทเรียน:** เพิ่ม `Agent::clear_lean()` ใน `nm.rs` และผูก `start == Some(false)` ใน `msg.rs`

---

### 16. โครงกระดูกสันหลังแนวตรงทำ `Build::fit` บิดสะโพก +22° และเกิด Self-Collision 7 ชิ้น (v1.4.0)
- **อาการ:** `RF_v13` ยืน Idle เอนหลัง `-11.5°`, `spine_0` ชนลิมิต `-14.3°`, และมี Contact 7 ชิ้น (`0x8805b`) เทียบกับ Homer ที่มีแค่เท้า 2 ข้าง (`0x48`)
- **ต้นตอ:** `homer-own.json` มีแนวสันหลังเป็นรูป S-Curve (`Spine0` เยื้องหลัง `-3cm`, `Neck` เยื้องหน้า `+9.9cm`) เมื่อเราส่งแนวสันหลังตรงดิ่งให้ `Build::fit` ตัว Solver จึงหมุนเชิงกรานและอกชดเชยจนเกิดออฟเซ็ตถาวร
- **วิธีแก้ & บทเรียน:** ปรับ `fitJoints` ใน `SkeletonMapper.cs` ให้เรียงตาม S-Curve กายวิภาคของ Homer ขณะคง `restFrames` จริงของสกินไว้ → Idle Contact เหลือ `0x48` (0 Self-Collision!) และ `meanJErr` ลดจาก `4.1°` เหลือ `2.9°`!

---

### 17. บอทล้มแล้วกระพริบยืน–กลับไปล้มใหม่วนลูป (v1.4.1)
- **อาการ:** บอทที่ล้มลงพื้นแล้วกำลังลุกขึ้นยืน กระพริบวาร์ปกลับมายืน 1 เฟรมแล้วร่วงกลับลงไปนอนล้มใหม่วนลูปซ้ำไปมาไม่หยุด
- **ต้นตอ (หลาย Race ซ้อนกัน):**
  1. `HandBackToRavenfieldGetUp()` ตั้ง `Phase = Animated` + `Actor.fallenOver = true` แล้วเรียก `Actor.GetUp()` (`PreInterpolate` 2s) แต่ **เฟรมถัดมา** `LodManager.TickMapWideHealthStates()` เห็นว่าบอทที่บาดเจ็บท่ายืน (`ChestHurt`/`StomachHurt`/`ArmOffhandDisabled`) มี `hs.IsWounded && !isSimulating` จึงเรียก `SyncFromHealthState()` ดึงกลับมาทันที → `EnsureTakenOver()` เห็น `ActiveRaggy.IsRagdoll() == false` (ระหว่าง `PreInterpolate`) เลยเรียก `Ragdoll()` ก๊อปปี้ท่ายืนจาก `animatedObject` ทับ แล้วเข้า `WoundedStanding` (กระพริบยืน!) ก่อนจะเจอ `Actor.fallenOver == true` แล้วร่วงกลับเข้า `ActiveFallen` วนลูปไม่รู้จบ
  2. การเข้าคุม Delirium กลาง `PreInterpolate`/`Interpolate` ไม่ได้หยุด Coroutine `SyncAnimatorPosition` และไม่ได้ล้าง `getupAction`/`wantsToGetUp`
  3. เกราะกัน `FallOver` ปลอมใน `Patch_Actor_FallOver` เช็ก `caller == "Actor.UpdateMovement"` ผ่าน StackTrace ที่ข้ามเฟรม `DMD<...>` ทำให้ข้าม `DMD<Actor::UpdateMovement>` เองไปด้วย จนเกราะกันล้มซ้ำไม่เคยทำงาน!
- **วิธีแก้ & บทเรียน:**
  - เพิ่ม `IsVanillaGetUpInProgress()` และ `CancelVanillaGetUpState()` ให้ `TickMapWideHealthStates()` รอจน `Actor.FinishGettingUp()` จบก่อนค่อยเข้า `WoundedStanding` และหยุด Coroutine/getupAction เสมอเมื่อเข้าคุมกลางคัน (โดยคง `ragdollTransforms` เดิมไว้เมื่ออยู่ใน `PreInterpolate`/`Interpolate`)
  - ใช้ `[ThreadStatic] updateMovementInProgressActor` ใน `Patch_Actor_UpdateMovement` แทนการเดาจาก StackTrace `DMD<...>` และคุ้มครองทั้ง `WoundedStanding` และบอทที่เพิ่งลุกยืนบนพื้นแข็งจริง
  - **หลักคิด:** *"State Machine ที่ส่งมือข้ามกันระหว่าง Mod กับ Game Coroutine (2 วินาที) ต้องเช็ก In-Flight Transition ของอีกฝั่งเสมอ และห้ามเทียบชื่อ StackFrame ใน Harmony เพราะ DMD wrapper เปลี่ยนชื่อเมธอด"*

---

### 18. บอท "ตายไม่จริง" แม้โดนยิงหัวหลายนัด (v1.4.2)
- **อาการ:** บอทล้มลงนอนเหมือนตายแต่เกมไม่นับคิล (หรือซักพักลุกขึ้นมาอีก) และเวลายิงหัวซ้ำหลายนัดมีเลือดสาดและ hitmarker แต่ไม่ตายจริง
- **ต้นตอ (4 จุดซ้อนกัน):**
  1. `Hitbox.ProjectileHit` บนบอทนอน/บาดเจ็บมักส่ง `isCriticalHit == false` แล้ว `nm_agent_nearest_part` โดนแขน/ไหล่ที่กุมแผลบังหน้าแย่งเป็น `Arm`/`Chest`, ส่วนบอทที่ไม่ได้ Simulate (`PreInterpolate`/`Interpolate` หรือนอก LOD) ใช้ `EstimatePartWithoutDelirium` ที่เช็ก `IsRagdoll()` (`false` ระหว่าง `PreInterpolate`) และ fallback `local.y > 1.48f` ซึ่งพลาดทั้งท่านอนและสกิน `scale < 1.0` → ยิงหัวถูกตีเป็นขา (`Part 2/5`)
  2. `Patch_Actor_Damage.Prefix` บีบดาเมจด้วย `targetFloor = Blood% * maxHealth` (`= 100%` เมื่อชิ้นส่วนยังไม่พัง) ทำให้ลด HP เหลือ `0f` ทั้งที่แสดง hitmarker/เลือด และไม่มีเพดาน `CumulativeRawDamage` (6 ชิ้นส่วนรวมกันรับได้ ~285 HP)
  3. `Patch_Actor_Damage.Postfix` เข้า `MarkDead()` ทันทีที่ `Outcome.Lethal == true` โดยไม่เช็กว่า `Actor.dead` ของเกมเป็น `true` แล้วหรือยัง → เกิด Fake-Death (`DeadSimulating`/`DeadFrozen` แต่ `Actor.dead == false`) แล้ว `TickMapWideHealthStates` ปลุกศพที่ `DeadFrozen` กลับขึ้นมาจากพื้น
- **วิธีแก้ & บทเรียน:**
  - ดัก `Hitbox.ProjectileHit` ด้วย `Patch_Hitbox_ProjectileHit` เพื่อดู Hitbox หัวจริง (`!heightBasedMultiplier && multiplier > 1.01f`, bone `Head`, ชื่อ `head/neck/skull/helmet`) + ตรวจระยะ 3D จาก `Head (part 12)` (`<= 0.21f * scale`) และแก้ `EstimatePartWithoutDelirium` ให้ใช้ `state != Animate` กับความสูงตามสัดส่วนจริง
  - เพิ่ม `CumulativeRawDamage` + Mild Trauma Blood Drain ใน `BodyHealthState.ApplyHit` เพื่อไม่ให้ `targetFloor` กดดาเมจเป็น `0` และตายแน่นอนเมื่อรับดาเมจสะสมถึงเกณฑ์
  - บังคับ Invariant: **ห้ามเข้า `MarkDead()`/`DeadSimulating` ถ้า `!Actor.dead` (ยกเว้น Lockstep Sync)**, ถ้า `Outcome.Lethal` ให้ปิดงานฆ่าใน `Actor.Die` ทันทีใน Postfix (หากไม่ได้ติด `hasHeroArmor`/`isInvulnerable`) พร้อม Safety Net ใน `TickMapWideHealthStates` และ `UpdateLogic`
  - **หลักคิด:** *"ตัวเลข HP รวมทุกชิ้นส่วนต้องมีเพดานตายสะสม และห้ามเข้าสถานะศพใน Mod จนกว่าเกมต้นฉบับจะยืนยัน `Actor.dead == true` จริง"*

---

## 💎 7 หลักคิดวิศวกรรมที่ตกผลึกจากโปรเจกต์นี้

> [!tip] สิ่งที่จะพกติดตัวไปใช้ในทุกโปรเจกต์เกมและฟิสิกส์ในอนาคต
> 1. **สร้างเครื่องมือวัดผลก่อนจูนด้วยสายตา:** การลงทุนสร้าง **Lockstep Sync + Joint Inspector + 3D GL Wireframe + Headless Benchmark** ดูเหมือนเสียเวลาในวันแรก แต่ประหยัดเวลาเดาสุ่มไปเป็นสิบๆ เท่า!
> 2. **Single Source of Truth:** เกมตัดสินความเป็นความตายและสกอร์, Rust Physics ตัดสินการเคลื่อนไหวของกระดูก — อย่าให้สองฝั่งตัดสินซ้ำซ้อนกัน
> 3. **Soft-Knee เสมอสำหรับ Input จากภายนอก:** เมื่อต้องรองรับ User-Generated Content (ปืน Workshop, สกิน Workshop, แผนที่ Workshop) ให้ใช้ฟังก์ชันอิ่มตัวอย่าง `log1p + tanh` และ Clamp ช่วงปลอดภัยแทนค่าดิบเสมอ
> 4. **แยก Physical Truth ออกจาก Visual Polish:** ยืนยันมุมแขนจริงและระยะพ้นพื้นก่อนยิง (`<=28°/34°`) แล้วค่อยเติม Visual Polish (Barrel Tracking `<=48°`, Breathing, Entry Blend) เพื่อความสวยโดยไม่โกงฟิสิกส์
> 5. **เคารพ Improper Reflection ($\det = -1$):** เมื่อข้ามระหว่าง Left-Handed กับ Right-Handed ให้แยก Polar Vector ออกจาก Pseudovector/Quaternion และตรวจสอบ Triangle Winding + Negative Scale เสมอ
> 6. **Defend Against Zero & NaN:** ในสภาพแวดล้อม Modding ที่ใครก็มาแก้ Transform/Scale/Skin ได้ โค้ดต้องทนต่อ `scale = 0`, `Mesh.isReadable = false`, และ Coroutine ภายในเกมที่ไม่ใส่ LayerMask
> 7. **กล้าตัดฟีเจอร์ทดลองที่ไม่ตอบโจทย์:** การถอด `HomerVisualBody` ใน v1.2.2 แล้วทุ่มแรง Calibrate โมเดลจริงแทน ทำให้โค้ดสะอาดขึ้นและผลลัพธ์ดีขึ้นสำหรับทุกสกินในเกม

---

## 🔗 กลับสู่สารบัญ
- [[00 - สารบัญหลัก (MOC)|🧠 00 - สารบัญหลัก (MOC)]]
- [[01 - ไทม์ไลน์พัฒนาการ (Evolution v1.0 - v1.3)]]
