---
title: สารบัญหลัก (MOC) — RagdollField & Delirium Physics Knowledge Base
aliases:
  - MOC
  - Home
  - สารบัญหลัก
  - RagdollField Knowledge Base
tags:
  - moc
  - ragdollfield
  - delirium-physics
  - index
created: 2026-12-04
updated: 2026-12-04
version: 1.4.0
---

# 🧠 RagdollField & Delirium Physics — สารบัญหลัก (MOC)

> [!abstract] วัตถุประสงค์ของคลังความรู้นี้
> เอกสารชุดนี้จัดทำขึ้นสำหรับเปิดอ่านใน **Obsidian** เพื่อเก็บบันทึก **องค์ความรู้ทางวิศวกรรม สถาปัตยกรรม สูตรคณิตศาสตร์ และความทรงจำจากการแก้บั๊ก** ของโปรเจกต์ **RagdollField** (Mod Active Ragdoll สไตล์ Euphoria / NaturalMotion สำหรับเกม Ravenfield) ที่พัฒนาต่อยอดบน **Delirium Physics (No-Game Fork)** ตั้งแต่เวอร์ชัน `v1.0.0` จนถึง `v1.3.0`

---

## 🗺️ แผนภาพความเชื่อมโยงของคลังความรู้

```mermaid
flowchart TB
    MOC["🧠 00 - สารบัญหลัก (MOC)"]

    subgraph ARCH["01 - สถาปัตยกรรมและพื้นฐาน"]
        A1["01 - ภาพรวมระบบ"]
        A2["02 - คณิตศาสตร์และระบบพิกัด"]
        A3["03 - ร่างกาย 21 ชิ้น & Skeleton Mapping"]
        A4["04 - โลกฟิสิกส์, LOD & Engine Proxy"]
    end

    subgraph COMBAT["02 - ระบบการต่อสู้และฟิสิกส์"]
        C1["01 - State Machine ของ Active Ragdoll"]
        C2["02 - สูตรคำนวณแรงอาวุธ"]
        C3["03 - ระบบบาดเจ็บแยกส่วน"]
        C4["04 - พฤติกรรมต่อสู้ขณะบาดเจ็บ"]
    end

    subgraph RUST["03 - Rust Engine & Playroom Sync"]
        R1["01 - เบื้องหลัง Delirium Physics (Rust)"]
        R2["02 - ส่วนต่อขยาย Rust เพื่อ RagdollField"]
        R3["03 - ซิงค์ 2 ทางกับ Playroom (Lockstep)"]
    end

    subgraph TOOLS["04 - Modding & เครื่องมือทดสอบ"]
        T1["01 - Harmony Patches เจาะเกม Ravenfield"]
        T2["02 - Test Arena, UI & Diagnostics"]
    end

    subgraph MEM["05 - ความทรงจำและบทเรียน"]
        M1["01 - ไทม์ไลน์พัฒนาการ v1.0 - v1.3"]
        M2["02 - War Stories & บทเรียนแก้บั๊ก"]
    end

    MOC --> ARCH
    MOC --> COMBAT
    MOC --> RUST
    MOC --> TOOLS
    MOC --> MEM

    ARCH <--> RUST
    COMBAT <--> RUST
    TOOLS <--> COMBAT
    MEM -.-> ARCH
    MEM -.-> COMBAT
```

---

## 📚 สารบัญแยกตามหมวดหมู่ (Table of Contents)

### 01. สถาปัตยกรรมและโครงสร้างพื้นฐาน (`01-Architecture/`)
เข้าใจภาพรวมตั้งแต่ Unity Mono x64, BepInEx, FFI ข้ามภาษา C# ↔ Rust ไปจนถึงคณิตศาสตร์ระบบพิกัดและการสร้างโลกฟิสิกส์

1. [[01 - ภาพรวมระบบ (System Architecture)]] — ภาพรวมโปรเจกต์, Pipeline ระหว่าง Unity / BepInEx / Rust DLL, ลำดับการทำงานใน `Update` / `FixedUpdate` / `LateUpdate` และระบบ Config
2. [[02 - คณิตศาสตร์และระบบพิกัด (Math & Coordinates)]] — การแปลงพิกัด Unity (Y-up, Left-Handed) ↔ Delirium NM (Z-up, Right-Handed), การสะท้อน Quaternion / Spin / Triangle Winding และทิศทาง Capsule
3. [[03 - โครงสร้างร่างกาย 21 ชิ้นและ Skeleton Mapping]] — ตารางกระดูก 21 ชิ้น / 20 ข้อต่อ, การดึง Bind-Pose, **Rig Neutralization**, การรองรับ Workshop Skin, กฎรัศมีแคปซูล และ Background Adaptive Tuning
4. [[04 - การจัดการโลกฟิสิกส์ LOD และ Engine Proxy]] — `SharedWorldEntry`, การจำลอง MeshCollider ที่อ่านไม่ได้ด้วย Graded Raycast Grid, ยานพาหนะ/น้ำ, `EnginePhysicsProxy` และระบบจัดลำดับการ Evict / Freeze ศพ

---

### 02. ระบบการต่อสู้ ฟิสิกส์ และ AI บาดเจ็บ (`02-Combat-and-Physics/`)
หัวใจของความสมจริง: ทำไมโดนยิงแล้วเซเป็นธรรมชาติ ปืน Workshop ไม่ดีดหลุดโลก และบอทบาดเจ็บสู้กลับได้อย่างไร

5. [[01 - State Machine ของ Active Ragdoll]] — แผนภาพ `RagdollPhase` ทั้ง 11 สถานะ, Dual-Layer Entry Blend, Standing Stagger, `DyingStagger`, `DeathAgony` 3 แบบ, การส่งต่อคืน `Actor.GetUp()` และการ Freeze ศพอย่างปลอดภัย
6. [[02 - สูตรคำนวณแรงอาวุธ (Weapon Force Normalizer)]] — สูตร Soft-Knee ($\ln(1+x)$ + $\tanh$), Burst Budget, ขีดจำกัดความเร็วต่อชิ้นส่วน (`MaxLimbDeltaV`), การแก้ Phantom Lever-Arm Torque และการกระจายแรงตามโซนร่างกาย
7. [[03 - ระบบบาดเจ็บแยกส่วน (Locational Health & Wounds)]] — โซนร่างกายทั้ง 8 โซน, กฎหัวใจ/อก/ท้อง/แขน/ขา, ระบบเสียเลือด (`Blood Pool`), เส้นโค้งความอ่อนแรง, การห้ามเลือดด้วย Medkit และท่าทางบาดเจ็บ 5 สไตล์
8. [[04 - พฤติกรรมต่อสู้ขณะบาดเจ็บ (Wounded Combat & AI)]] — ระบบฮึดสู้ (**Defiant Fight-Back**), การเล็งยิงจากพื้นพร้อมเงื่อนไขตรวจสอบมุมแขนจริง, อาการปืนลั่น (**Blind-Fire**), การหายใจของหน้าอก และการยอมจำนน

---

### 03. เจาะลึก Rust Engine & ระบบซิงค์ Playroom (`03-Rust-Engine-and-Sync/`)
เบื้องหลังฝั่ง Native Rust (`delirium-physics-no-game`) และเครื่องมือพิสูจน์ความเหมือนระดับมิลลิเมตร

9. [[01 - เบื้องหลัง Delirium Physics Engine (Rust)]] — โครงสร้าง Crate, Featherstone 6D Articulated-Body Solver, BVH/GJK, โหมด `LEAD` vs `FOLLOW`, ระบบ Behavior Message 61 ตัว, Neural Net (`getup.net` / `walk.net`) และ No-Game Stand-In Data
10. [[02 - ส่วนต่อขยาย Rust เพื่อ RagdollField]] — 6 พฤติกรรมบาดเจ็บใหม่ใน `extras_wounded.rs`, การอัปเดต Extra แบบ Live, การปรับ `nmshot.rs` & `learned.rs` (รองรับความสูงพื้นจริง), FFI ใหม่ และโมเดลทหาร Ravenfield ใน Playroom
11. [[03 - ระบบซิงค์ 2 ทางกับ Playroom (Lockstep Sync)]] — โปรโตคอล TCP NDJSON พอร์ต `47291`, Master Clock Lockstep, โหมด `ExactHomer` vs `RavenfieldSoldier`, แผนที่ `Playroom Mirror`, `pistol_rig_bench.rs` และ `compare_sync_logs.py`

---

### 04. การ Mod เกม Ravenfield และเครื่องมือดีบัก (`04-Modding-and-Tools/`)
รวมเทคนิคการเจาะเกม Unity ด้วย Harmony และชุดเครื่องมือทดสอบที่ช่วยประหยัดเวลาดีบักไปมหาศาล

12. [[01 - Harmony Patches และกลไกเจาะเกม Ravenfield]] — สรุป Harmony Patches ทั้ง 22 จุด แบ่งตามหน้าที่ พร้อมอธิบายว่าทำไมต้องดักแต่ละเมธอดของ `Actor`, `ActiveRaggy`, `Weapon` และ `Projectile`
13. [[02 - เครื่องมือทดสอบและดีบัก (Test Arena, UI & Diagnostics)]] — สนามทดสอบ 6 สถานี (24 หุ่น), ปุ่มลัด `F6`–`F10`, แผงควบคุม `TestPanelUI`, Playroom Joint Inspector, 3D GL Wireframe Overlay, การ Dump Rig และสคริปต์ Build/Deploy

---

### 05. ความทรงจำ ประวัติการพัฒนา และบทเรียน (`05-Memories-and-Lessons/`)
บันทึกเส้นทางการเรียนรู้และ "บาดแผลจากการแก้บั๊ก" ที่คุ้มค่าที่สุดในการกลับมาอ่านซ้ำ

14. [[01 - ไทม์ไลน์พัฒนาการ (Evolution v1.0 - v1.3)]] — เส้นทางการเติบโตจาก `v1.0.0` → `v1.3.0` สิ่งที่เพิ่ม สิ่งที่ตัดออก (เช่น `HomerVisualBody`) และเหตุผลเบื้องหลัง
15. [[02 - บันทึกความทรงจำและบทเรียนแก้บั๊ก (War Stories & Lessons Learned)]] — เจาะลึก 12 เคสบั๊กสุดโหด (ศพแข็งกลางอากาศ, ลุกแล้วลอย, กางร่มชูชีพบนพื้น, Gore NaN Matrix, หน้าแข้งขูดพื้น, บอทสะดุด Proxy ล้มเอง ฯลฯ) และหลักคิดวิศวกรรมที่ตกผลึก

---

## 🧭 เส้นทางการอ่านแนะนำ (Reading Paths)

> [!tip] เลือกอ่านตามเป้าหมายของคุณ
> - **อยากทบทวนภาพรวมเร็วๆ (15 นาที):** อ่าน [[01 - ภาพรวมระบบ (System Architecture)]] → [[01 - ไทม์ไลน์พัฒนาการ (Evolution v1.0 - v1.3)]] → [[02 - บันทึกความทรงจำและบทเรียนแก้บั๊ก (War Stories & Lessons Learned)]]
> - **อยากศึกษาคณิตศาสตร์และฟิสิกส์เกม:** อ่าน [[02 - คณิตศาสตร์และระบบพิกัด (Math & Coordinates)]] → [[02 - สูตรคำนวณแรงอาวุธ (Weapon Force Normalizer)]] → [[01 - เบื้องหลัง Delirium Physics Engine (Rust)]]
> - **อยากเข้าใจระบบ Active Ragdoll + AI บาดเจ็บ:** อ่าน [[01 - State Machine ของ Active Ragdoll]] → [[03 - ระบบบาดเจ็บแยกส่วน (Locational Health & Wounds)]] → [[04 - พฤติกรรมต่อสู้ขณะบาดเจ็บ (Wounded Combat & AI)]]
> - **อยากทำ Mod Unity / BepInEx / Native DLL โปรเจกต์หน้า:** อ่าน [[03 - โครงสร้างร่างกาย 21 ชิ้นและ Skeleton Mapping]] → [[01 - Harmony Patches และกลไกเจาะเกม Ravenfield]] → [[03 - ระบบซิงค์ 2 ทางกับ Playroom (Lockstep Sync)]]

---

## 🔑 ข้อมูลอ้างอิงด่วน (Quick Reference)

| หัวข้อ | ค่าสำคัญ |
|---|---|
| **Plugin GUID / Version** | `com.fordg.deliriumravenfield` / `v1.4.0` |
| **Runtime Target** | Unity 2020.3 Mono x64, `.NET Framework 4.7.1`, BepInEx 5 + Harmony |
| **Native Engine** | `delirium_physics.dll` (Rust `x86_64-pc-windows-gnu`, `target-cpu=x86-64-v3`) |
| **Physics Rate** | Fixed `60 Hz` (`1/60 s`), Multi-threaded Rayon via `nm_world_step_agents` |
| **Humanoid Rig** | 21 Parts (19 Capsules + 2 Box Feet), 20 Effectors (16 Ball + 4 Hinge) |
| **NM Behaviors** | 61 Behaviors (55 Core/Extras + 6 Custom Wounded Behaviors) |
| **Default Hotkeys** | `F6` Spawn Dummy · `F7` Test Panel · `F8` Test Range · `F9` Push · `F10` Release All |
| **Playroom Sync Port** | `127.0.0.1:47291` (TCP NDJSON Lockstep) |
| **License** | `GPL-3.0-only` |

> [!note] วิธีใช้งานคลังนี้ใน Obsidian
> 1. เปิด Obsidian แล้วเลือก **Open folder as vault** ไปที่โฟลเดอร์ `docs/` ของโปรเจกต์ `delirium-ravenfield`
> 2. ใช้ **Graph View** (`Ctrl+G`) เพื่อดูความเชื่อมโยงระหว่างคณิตศาสตร์ โค้ด C#, Rust Engine และ War Stories
> 3. ใช้ **Quick Switcher** (`Ctrl+O`) ค้นหาได้ทั้งภาษาไทยและภาษาอังกฤษ (เช่น พิมพ์ `State Machine`, `Normalizer`, `War Stories`, `Harmony`, `Lockstep`)
