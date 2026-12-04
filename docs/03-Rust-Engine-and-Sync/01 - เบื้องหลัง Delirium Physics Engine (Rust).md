---
title: เบื้องหลัง Delirium Physics Engine (Rust)
aliases:
  - Delirium Physics Engine
  - Featherstone Solver
  - เบื้องหลัง Delirium Physics Engine
tags:
  - rust
  - physics-engine
  - featherstone
  - articulated-body
  - neural-network
  - no-game
created: 2026-12-04
updated: 2026-12-04
version: 1.3.0
---

# ⚙️ เบื้องหลัง Delirium Physics Engine (Rust)

> [!info] บริบท
> [[00 - สารบัญหลัก (MOC)|← กลับสารบัญหลัก]] | ก่อนหน้า: [[04 - พฤติกรรมต่อสู้ขณะบาดเจ็บ (Wounded Combat & AI)]] | อ่านต่อ: [[02 - ส่วนต่อขยาย Rust เพื่อ RagdollField]]

**Delirium Physics (`delirium-physics-no-game`, GPL-3.0-only)** คือ Active Ragdoll Engine ภาษา Rust ที่ออกแบบตามแนวคิด **Euphoria / NaturalMotion** โดยสามารถทำงานใน **No-Game Mode** ได้แบบ Standalone 100% โดยไม่พึ่งไฟล์ Asset ใดๆ จากเกมอื่น

---

## 1. โครงสร้าง Cargo Workspace (`c:\Git\delirium-physics-no-game`)

| Crate | บทบาทหลัก |
|---|---|
| **`delirium`** | Core Physics & Behavior Engine ภาษา Rust ล้วน (Headless): Articulated-Body Solver, Collision, หุ่น 21 ชิ้น, พฤติกรรม NM ทั้งหมด, Tasks และตัวรัน Neural Network |
| **`delirium-data`** | ตัวอ่านไฟล์, RNG, ตารางค่าพารามิเตอร์ Task, ข้อมูลคลิปอนิเมชันลุก และตารางค่าคงที่ `kv!()` (`kv-own.txt` ในโหมด No-Game) |
| **`delirium-sdk`** | C ABI Shared Library (`delirium_physics.dll`, ฟังก์ชัน `nm_*`) ที่ห่อ `delirium` พร้อม Bindings สำหรับ C, Python, C# และ Unity |
| **`delirium-room`** | แอปเดสก์ท็อป **Playroom** (Bevy + egui) ใช้ทดลองยิง สั่งสคริปต์ ฝึก Neural Network และเชื่อม Live Lockstep Sync กับ Ravenfield |

---

## 2. Featherstone 6D Articulated-Body Solver (`artic.rs`, `ragdoll.rs`)

> [!abstract] ทำไม Active Ragdoll ถึงไม่ใช้ Constraint Solver แบบ PhysX ทั่วไป?
> ใน PhysX ทั่วไป ข้อต่อมักถูกแก้แบบ Iterative (PGS/TGS) ซึ่งเวลาโดนแรงกระแทกสูงหรือแขนถูกดึงแรงๆ **ข้อต่อจะยืดหลุดออกจากกัน** (Joint Separation) หรือสั่น (Jitter)
>
> Delirium ใช้ **Featherstone's Articulated-Body Algorithm (ABA)** ในพิกัด 6 มิติ (Spatial Algebra: แรง 3 แกน + ทอร์ก 3 แกน) แก้สมการทั้งต้นไม้กระดูกแบบ **Exact $O(n)$** ภายในรอบเดียว!

องค์ประกอบหลักใน `crates/delirium/src/artic.rs`:
- **Symmetric $6 \times 6$ Spatial Articulated Inertia (`Sym`):** คำนวณความเฉื่อยรวมของกิ่งกระดูกจากปลายแขนขาไล่กลับเข้าหาราก (`Buttocks`)
- **LDL Matrix Inversion (`ldl_inverse`):** หาอินเวอร์สเมทริกซ์สมมาตรอย่างเสถียรโดยไม่เกิด Numerical Explosion
- **Coriolis / Gyroscopic Bias Forces (`bias`):** คิดแรงหนีศูนย์และแรงไจโรสโคปิกของข้อต่อที่หมุนเร็วอย่างแม่นยำ
- **Bottom-Up / Top-Down Propagation (`solve_f` / `solve_rows`):** รองรับทั้ง **3-DOF Ball Joints (`Side3` / `Dof::Ball`)** และ **1-DOF Hinge Joints (`Side1` / `Dof::Hinge`)**
- **Spring-Damper Muscle Effectors:** พฤติกรรม (Behaviors) ไม่ได้วาร์ปกระดูกตรงๆ แต่สั่ง **มุมเป้าหมาย (`desired`)**, ความแข็ง (`strength`), ความหน่วง (`damping`), `muscle_stiffness` และ `oppose_gravity` ให้มอเตอร์ข้อต่อออกแรงดึงจริงตามกฎฟิสิกส์!

### การชนฉาก (World Collision)
- **Static World (`bvh.rs`, `collision.rs`):** เก็บสามเหลี่ยมของฉากทั้งหมดในโครงสร้าง **BVH** เพื่อตรวจชนเร็วมาก
- **Dynamic Obstacles (`gjk.rs`):** ใช้ **GJK Convex Query** สำหรับกล่องเคลื่อนที่ (เช่น รถยนต์และ Props จาก Unity)
- **Surface Table:** เก็บค่า Friction และ Elasticity ตาม Surface Material ID

---

## 3. โหมด `LEAD` vs `FOLLOW`

| โหมด | การทำงาน | การใช้งานใน RagdollField |
|---|---|---|
| **`LEAD` (Default)** | Delirium เป็นเจ้าของและ Integrate ตำแหน่ง/ความเร็วทั้ง 21 ชิ้นเองที่ `60 Hz` แล้วส่ง Pose กลับให้ Unity แสดงผล | **ใช้งานหลักใน RagdollField** (ได้ฟิสิกส์เป๊ะและเสถียรสูงสุด) |
| **`FOLLOW`** | Host Engine เป็นเจ้าของ Rigidbodies แล้วป้อนตำแหน่ง/ความเร็ว `13 floats/part` ก่อน `step` และรับแรง/ทอร์กกลับมาใส่เอง | ไม่ได้ใช้เป็นโหมดหลัก (ใช้ `EnginePhysicsProxy` แทนในฝั่ง Unity) |

---

## 4. ระบบ Message-Driven Behaviors (61 พฤติกรรม)

- ต้นฉบับมี **55 Typed Messages**:
  - 30 Core Messages เช่น `bodyBalance`, `shot`, `catchFall`, `highFall`, `grab`, `pointArm`, `headLook`, `bodyRelax`, `bodyWrithe`, `bodyFoetal`, `stayUpright`, `leanInDirection`, `applyImpulse`
  - 25 Extra Behaviors ใน `extras.rs`, `extras_fall.rs`, `extras_held.rs`
- **ขยายเพิ่มเป็น 61 Messages** โดยเพิ่ม 6 พฤติกรรมบาดเจ็บเฉพาะทางใน `extras_wounded.rs` (ดู [[02 - ส่วนต่อขยาย Rust เพื่อ RagdollField]])
- **Composable Body Masks:** ส่งหลายพฤติกรรมพร้อมกันได้ผ่าน Mask เช่น `lb` (ขาสองข้าง) ก้าวประคองตัว, `ul` (แขนซ้าย) กุมแผล, `ur` (แขนขวา) เล็งปืนด้วย `pointArm`, `un` (หัว) หันมองศัตรูด้วย `headLook` พร้อมกัน!
- **Per-Step Feedback Events:** หลังจบแต่ละ Tick พฤติกรรมจะส่ง Event กลับออกมาให้ Host รู้ (เช่น `woundedHopFell`, `surrenderFell`, balance failed)

---

## 5. โครงข่ายประสาทเทียม (`learned.rs` — `getup.net` & `walk.net`)

Delirium มีระบบรัน **MLP Neural Network** ขนาดกะทัดรัด (2 Hidden Layers: `[in, 64, 64, out]`, Activation `tanh`) ที่ฝึกบน CPU ด้วย **Evolution Strategies + Adam** (`delirium-room/src/learn.rs`):

- **`getup.net`:**
  - **Input Observation:** ความสูงสะโพกเทียบพื้น, ทิศทาง Root, ตำแหน่ง/ความเร็ว/เวกเตอร์ชี้ขึ้นของทั้ง 21 ชิ้น, ความเร็ว Root และ One-Hot ของ Menu Slot ที่กำลังใช้งาน
  - **Output:** มุมชดเชยทั้ง `20 × 3` ข้อต่อรอบ Rest Pose, ตัวคูณความแข็งกล้ามเนื้อ และ **40-Slot Behavior Menu** (เปลี่ยนคำสั่งทุก ~15 steps) — นั่นคือ **AI ควบคุมมัดกล้ามเนื้อและ Behaviors เหมือนที่สคริปต์ทำ ไม่ใช่การเล่นอนิเมชัน!**
- **`walk.net` / `run.net`:**
  - รับ `body_obs` + `(sin(phase), cos(phase))` แล้วพ่นค่า 4 ตัวไปจูน `ConfigureBalance` (`leg_stiffness`, `step_height`, `step_clamp_scale`, `muscle_stiffness_x`) แบบไดนามิก

---

## 6. Clean-Room No-Game Stand-In Data (`docs/no-game.md`)

เหตุผลที่โปรเจกต์นี้รันได้ทันทีโดยไม่ต้องมีไฟล์จากเกมอื่นใดเลย:
- `crates/delirium-data/src/kv-own.txt` — ตารางค่าคงที่ทางฟิสิกส์ 706 ช่องที่สร้างขึ้นใหม่
- `crates/delirium-room/src/homer-own.json` — ข้อมูลตัวละครมาตรฐาน (`nm-character-1`)
- `taskparams-own.txt` — ค่าพารามิเตอร์มาตรฐานของ Tasks
- ค่าพรีเซ็ตอาวุธ 4 แบบ, ผิวสัมผัส 5 แบบ และคลิปท่าลุกที่เขียนเอง + สร้างจาก NVIDIA Kimodo
- เปิดให้โฮสต์ภายนอกเรียกใช้ผ่าน 2 ฟังก์ชัน: `nm_unlock_own(null)` และ `nm_own_character(buf, len)`

---

## 🔗 บันทึกที่เกี่ยวข้อง
- [[02 - ส่วนต่อขยาย Rust เพื่อ RagdollField]] — สิ่งที่เราแก้ไขและเพิ่มลงใน Rust เพื่อ RagdollField โดยเฉพาะ
- [[03 - ระบบซิงค์ 2 ทางกับ Playroom (Lockstep Sync)]] — การใช้ Bevy Playroom เทียบผลลัพธ์กับ Unity แบบ Tick-by-Tick
- [[02 - คณิตศาสตร์และระบบพิกัด (Math & Coordinates)]] — สะพานเชื่อมระหว่าง Z-up RH ของ Rust กับ Y-up LH ของ Unity
