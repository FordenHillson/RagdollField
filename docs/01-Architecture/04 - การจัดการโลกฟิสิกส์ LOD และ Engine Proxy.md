---
title: การจัดการโลกฟิสิกส์ LOD และ Engine Proxy
aliases:
  - World Geometry & LOD
  - EnginePhysicsProxy
  - LodManager
  - DeliriumRuntime
tags:
  - physics-world
  - bvh
  - lod
  - performance
  - collision
  - vehicles
created: 2026-12-04
updated: 2026-12-04
version: 1.3.0
---

# 🌍 การจัดการโลกฟิสิกส์ LOD และ Engine Proxy

> [!info] บริบท
> [[00 - สารบัญหลัก (MOC)|← กลับสารบัญหลัก]] | ก่อนหน้า: [[03 - โครงสร้างร่างกาย 21 ชิ้นและ Skeleton Mapping]] | อ่านต่อ: [[01 - State Machine ของ Active Ragdoll]]

ในสนามรบ Ravenfield ที่มีบอทได้เป็นร้อยตัวพร้อมแผนที่ซับซ้อน (ที่หลายแผนที่ปิด `isReadable` ของ Mesh ไว้) การจะรัน Active Ragdoll 60 Hz ให้ลื่นและชนฉากเป๊ะต้องอาศัย 4 ระบบหลัก: **Spatial World Sharing**, **Non-Readable Geometry Reconstruction**, **EnginePhysicsProxy** และ **LOD/Slot Eviction**

---

## 1. การแชร์โลกฟิสิกส์ (`DeliriumRuntime.AcquireWorld`)

แทนที่จะสร้าง `NmWorld` ใหม่ 1 โลกต่อบอท 1 ตัว (ซึ่งเปลือง RAM และทำให้ Ragdoll ไม่ชนกันเอง) `DeliriumRuntime` ใช้ระบบ **`SharedWorldEntry`** แบบ Reference Counting:

- บอทสองตัวจะ **ใช้โลกฟิสิกส์เดียวกัน** เมื่อครบเงื่อนไขทั้งหมด:
  1. อยู่ `SceneId` เดียวกัน
  2. ขนาดตัวใกล้กัน (`|Scale - scale| < 0.01`)
  3. ระดับพื้นใกล้กัน (`|Anchor.y - groundY| < 1.5m * scale`) — ทำให้บอทบนพื้นเดียวกันหรือขั้นบันไดใกล้กันชนกันได้ แต่บอทที่อยู่คนละชั้นของตึก (~3m) จะแยกโลกกันเพื่อไม่ให้หลังคา/พื้นชั้นบนไปบังกัน
  4. ระยะห่าง 3D น้อยกว่า `6m * scale`
- เก็บ `DebugTriangles` (สูงสุด 3,500 สามเหลี่ยมในรัศมี 11m) ไว้แสดงผลใน 3D GL Debug Overlay

---

## 2. การดึงเรขาคณิตฉาก (`PopulateStaticGeometry`)

เมื่อสร้างโลกใหม่ ระบบจะสแกน `Physics.OverlapSphere(center, 15m * scale)` โดยกรองเลเยอร์ที่ต้องข้าม (`Hitbox`, `Ragdoll`, `Seated`, `Vehicle`, `Water`, `Ignore Raycast`) และดึงสามเหลี่ยมจาก Collider ทุกประเภท:
- **Readable `MeshCollider`:** แปลง Vertex เข้า World Space โดยตรง
- **`BoxCollider` / `SphereCollider` / `CapsuleCollider`:** สร้างตาข่ายสามเหลี่ยม (12 tris / UV Sphere / Cylinder+Cones) ตามสเกลจริง
- **`TerrainCollider`:** สุ่มความสูงเป็นตาราง `1m × 1m` ด้วย `TerrainData.GetInterpolatedHeight`
- **Surface Material Mapping:** แปลงค่า `(dynamicFriction / 0.6f, bounciness)` ของ Unity `PhysicMaterial` ไปผูกกับ Surface ID `200..255` ผ่าน `nm_set_surface`

### การสร้างฉากใหม่เมื่อเจอ Non-Readable `MeshCollider` (`SampleColliderViaRaycast`)
> [!tip] ปัญหาคลาสสิกของแผนที่ Vanilla และ Steam Workshop
> แผนที่ Ravenfield ส่วนใหญ่ตั้ง `Mesh.isReadable = false` ทำให้ C# อ่าน `mesh.vertices` ไม่ได้เลย!

วิธีแก้ที่ออกแบบไว้ใน `SampleColliderViaRaycast`:
1. **ตรวจเพดาน (Ceiling Check):** ยิง Ray ขึ้นบน (`+0.45m` สูงสุด `8m`) เพื่อไม่ให้หลังคาอาคารบังการสแกนพื้นห้องหรือบันไดด้านใน
2. **Graded Tensor-Product Grid (ไร้ T-Junction):** ยิง Ray ลงพื้นด้วยความละเอียดไล่ระดับ:
   - ระยะ `0 – 3.5m`: ช่องละ **`0.25m`** (เก็บขอบขั้นบันไดคมกริบ!)
   - ระยะ `3.5 – 8.0m`: ช่องละ **`0.50m`**
   - ระยะ `8.0 – 13.0m`: ช่องละ **`1.25m`**
3. **ทะลุชายคา (Overhang Penetration):** ถ้ายิงลงแล้วชนจุดสูงกว่า `groundY + 2.15m` จะยิงซ้ำจากใต้จุดนั้นลงไปเพื่อเก็บพื้นเดินได้ใต้ชายคา และไม่เชื่อม Quad ข้ามหน้าผาที่สูงต่างกันเกิน `4.0m`
4. **Wall Probe (สแกนกำแพงแนวตั้ง):** ยิง Ray แนวนอน 16 ทิศรอบตัวที่ความสูงระดับอก (`groundY + 1.0m`, ระยะ `5.5m`) ลบจุดซ้ำบนกริด `0.6m` แล้วสร้างแผ่นกำแพงแนวตั้ง (`1.3m × 2.4m`) ตาม Normal ของกำแพง เพื่อให้บอทยันกำแพง (`NM_XR_WALL`) และกระแทกกำแพงได้แม้เป็น Mesh ที่อ่านไม่ได้!
5. **กฎเหล็ก Fallback Floor:** จะเรียก `nm_world_add_floor` **เฉพาะเมื่อเก็บได้ 0 สามเหลี่ยมเท่านั้น** ห้ามสร้างพื้นราบอนันต์ทับฉากจริงเด็ดขาด เพราะมันจะกลายเป็น "พื้นกระจกล่องหน" ปิดปากบันไดและขอบหน้าผา!

---

## 3. ยานพาหนะ Dynamic Movers และน้ำ (`SyncVehicles`)

- **Fixed Timestep Stepping:** `StepSimulation` สะสม `dt` (จำกัดไม่เกิน `4/60 s` ต่อเฟรมกัน Spiral of Death) แล้วก้าวทีละ `1/60 s` โดยจัดกลุ่ม Agent ตาม `SharedWorldEntry` ส่งเข้า `nm_world_step_agents(w, agents, count, dt, threads=0)` ให้ Rust รันขนานทุกแกน CPU ด้วย **Rayon**
- **ยานพาหนะ & Props:** Sync ยานพาหนะ (ไม่ใช่ป้อมปืน) ในระยะ `ActiveDistance + 25m` (ตำแหน่ง, หมุน, ความเร็ว, Spin แบบ Finite-Difference, ชนิด `NM_HIT_CAR | NM_HIT_PLAYER`) + Props ที่เป็น Non-Kinematic `Rigidbody` สูงสุด 24 ชิ้นในรัศมี `6m` เป็น `NM_HIT_OBJECT`
- **Pre-Impact Bracing (`CheckApproachingVehicleBrace`):** ถ้ารถวิ่งเร็ว `>= 3.0 m/s` จะเช็ก `Physics.OverlapBox` ล่วงหน้า `0.35s` แล้วสั่งบอทที่ยืนขวางอยู่ให้เริ่มท่ากันกระแทก (`nm_agent_task_brace` + `brace_control` นานสุด `2.5s`) ก่อนโดนชนจริง (`nm_agent_car_hit`)!
- **Ground & Clearance Samplers (อัปเกรดใน v1.2.1 & v1.3.0):**
  - ใช้ `RavenfieldGroundMask = 2232321` (Layers `0, 12, 17, 21` ตรงกับ `Actor.PROJECT_TO_GROUND_MASK` ของเกมเป๊ะ)
  - `SampleFloorHeightBelow`: บังคับ `normal.y >= 0.55` และ `point.y <= fromPos.y + 0.15m` (กันกำแพงหรือบัวผนังหลอกว่าเป็นพื้น)
  - `FindSafeStandPosition`: ตรวจพื้นตรงใต้ตัวก่อน (ถ้าเหวลึกเกิน `1.50m` ให้ล้มเหลวทันที — ห้ามดึงบอทที่กำลังตกหน้าผากลับขึ้นมา!) จะขยับหาวงแหวนรอบข้าง `{0.40, 0.85, 1.25}m` เฉพาะตอนมีสิ่งกีดขวางหัว (เช่น ใต้โต๊ะ) บนพื้นระดับเดียวกัน (`|Δy| <= 0.45m`) เท่านั้น

---

## 4. `EnginePhysicsProxy` — ให้ Ragdoll ดัน Props ใน Unity ได้

เนื่องจาก Ragdoll คำนวณอยู่ในโลก Rust (Delirium) ไม่ได้ใช้ `Rigidbody` ของ Unity โดยตรง เราจึงสร้าง **`DeliriumEnginePhys_<name>`** ขึ้นมาจำลอง 21 ชิ้นส่วนแบบ **Kinematic `Rigidbody`** ใน Unity PhysX (`MovePosition` / `MoveRotation` ใน `FixedUpdate`):

- **วางไว้บน Layer `"Ignore Raycast"` (Layer 2) ด้วยเหตุผล 3 ประการพร้อมกัน:**
  1. กระสุน Ravenfield ข้าม Layer 2 $\rightarrow$ ยิงทะลุไปโดน `Hitbox` จริงของตัวละครได้ปกติ
  2. `DeliriumRuntime` ข้าม Layer 2 $\rightarrow$ Proxy ไม่ย้อนกลับไปสร้างเป็นฉากแข็งใน BVH ของตัวเอง
  3. Unity PhysX ยังชน Layer 2 กับ Dynamic Props / อาวุธที่ตกพื้น / ระเบิด / Trigger Volumes ได้เต็มที่!
- **การป้องกันการชนกันเองและสะดุดขา (Collision Ignore):**
  - สั่ง `Physics.IgnoreCollision` ข้าม 21 ชิ้นของตัวเอง + Collider ของเจ้าของ
  - **บทเรียนสำคัญใน v1.3.0:** ต้องสั่ง `IgnoreCollision` กับ **บอท AI ทุกตัวใน `ActorManager.actors`** ด้วย! (เดิมทำแค่กับผู้เล่น ทำให้บอท AI ที่เดินผ่านศพสะดุด `EnginePhysicsProxy` แล้วเกมสั่ง `Actor.UpdateMovement → FallOver` ล้มกลิ้งเอง!)

---

## 5. ระบบ LOD, Slot Budget และ Map-Wide Bleedout (`Core/LodManager.cs`)

| พารามิเตอร์ | ค่าเริ่มต้น | บทบาท |
|---|---|---|
| `ActiveDistance` | `60 m` | ระยะจาก `Camera.main` ที่บอทจะใช้ Delirium (ผู้เล่นอยู่ในระยะเสมอ) |
| `MaxConcurrentAgents` | `18` | จำนวน Active Ragdoll สูงสุดที่จำลองพร้อมกัน |
| `FreezeDeadAfterSeconds` | `2.0 s` | เวลาที่ศพนอนนิ่งบนพื้นก่อน Freeze (`DeadFrozen`) เพื่อคืน Slot |

### การคำนวณเสียเลือดทั่วทั้งแผนที่ (`TickMapWideHealthStates`)
- บอทที่บาดเจ็บอยู่นอกระยะ `60m` จะไม่ต้องรัน Delirium Physics แต่ `LodManager` ยังคง Tick `BodyHealthState.TickBleed(dt)` ให้เบาๆ ทั่วทั้งแผนที่
- สะท้อนค่าเลือดลง `actor.health = Max(5f, (Blood/100) * maxHealth)` เพื่อไม่ให้ระบบ Vanilla ขโมยคิลก่อนเสียเลือดหมด
- เมื่อบอทบาดเจ็บเดินเข้ามาในระยะ `60m` จะถูก **Promote** เข้าสู่ Delirium อัตโนมัติ และถ้าเสียเลือดตายนอกระยะจะเรียก `KillActorFromBleedout` โดยเก็บเครดิตคนยิง (`LastAttacker`) ไว้ครบ!

### ลำดับความสำคัญในการยึด Slot คืน (`EnsureSlotAvailable`)
เมื่อจำนวน Agent ครบ `18` ตัว และมีตัวใหม่ขอเข้าใช้งาน ระบบจะคำนวณคะแนน Eviction (`score = distToCam + phaseBias`) เพื่อเลือกตัวที่ควรถูกถอดออกที่สุด (ผู้เล่นไม่ถูก Evict เด็ดขาด):

| สถานะของตัวละคร | `phaseBias` | การดำเนินการเมื่อถูก Evict |
|---|---:|---|
| `DeadSimulating` ที่นอนนิ่งบนพื้นแล้ว (`IsDeadSafeToFreeze`) | **`1500` + `Min(DeadElapsed*40, 400)`** | เรียก `FreezeDeadCorpse()` (ปลอดภัย 100%) |
| `DyingStagger` | `400` | ปล่อยเข้าสู่ collapse/vanilla |
| `DeadSimulating` ที่ยังลอย/ยังไม่นิ่ง (`DeadElapsed >= 1.5s`) | `320` | เรียก **`ReleaseDeadToVanillaPhysics()`** ให้ร่วงลงพื้นตามแรงโน้มถ่วง Unity ห้าม Freeze กลางอากาศ! |
| `ActiveStagger` / `ActiveFallen` | `120` | Evict ได้เฉพาะเมื่อ `highPriority` และไกลกว่าตัวใหม่เกิน `10m` |
| `DeadSimulating` ที่เพิ่งโดนยิง (`< 1.5s`) | `90` | ปกป้องไม่ให้ตัดจังหวะล้มทันที |
| `WoundedStanding` / `WoundedCrawling` / `Surrendering` | **`0`** | ปกป้องสูงสุดจากการถูก Evict |

---

## 🔗 บันทึกที่เกี่ยวข้อง
- [[01 - State Machine ของ Active Ragdoll]] — เงื่อนไข `IsDeadSafeToFreeze` และ `ReleaseDeadToVanillaPhysics`
- [[03 - ระบบบาดเจ็บแยกส่วน (Locational Health & Wounds)]] — กลไก `BodyHealthState` ที่ `LodManager` เรียก Tick
- [[02 - บันทึกความทรงจำและบทเรียนแก้บั๊ก (War Stories & Lessons Learned)]] — เคสศพแข็งกลางอากาศและบอทสะดุด Proxy
