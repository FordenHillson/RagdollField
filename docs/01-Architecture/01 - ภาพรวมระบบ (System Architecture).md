---
title: ภาพรวมระบบ (System Architecture)
aliases:
  - System Architecture
  - ภาพรวมระบบ
  - Architecture Overview
tags:
  - architecture
  - unity
  - bepinex
  - rust-ffi
  - ragdollfield
created: 2026-12-04
updated: 2026-12-04
version: 1.3.0
---

# 🏗️ ภาพรวมระบบ (System Architecture)

> [!info] บริบท
> [[00 - สารบัญหลัก (MOC)|← กลับสารบัญหลัก]] | อ่านต่อ: [[02 - คณิตศาสตร์และระบบพิกัด (Math & Coordinates)]]

**RagdollField** (`DeliriumRavenfield`) คือ Mod แบบ BepInEx 5 ที่นำ **Active Ragdoll Engine** ภาษา Rust (`delirium_physics.dll` จากโปรเจกต์ `delirium-physics-no-game`) มาเชื่อมเข้ากับเกม **Ravenfield** (Unity 2020.3 Mono x64) แบบ **No-Game Mode** โดยไม่ต้องพึ่งไฟล์ Asset จากเกมอื่น

---

## 1. ภาพรวมสถาปัตยกรรม 4 ชั้น (4-Layer Architecture)

```mermaid
flowchart TB
    subgraph L1["Layer 1: เกม Ravenfield (Unity 2020.3 Mono x64)"]
        RF_Actor["Actor / ActiveRaggy / Weapon / Projectile / Vehicle"]
        RF_Phys["Unity PhysX (Colliders / Raycasts / Rigidbodies)"]
        RF_UI["Unity IMGUI & Camera.onPostRender (GL)"]
    end

    subgraph L2["Layer 2: BepInEx & Harmony Hook Layer"]
        Plugin["Plugin.cs (Entrypoint & Frame Loop)"]
        Patches["Patches/RavenfieldPatches.cs (22 Harmony Patches)"]
        Config["Config/ModConfig.cs (8 Sections)"]
    end

    subgraph L3["Layer 3: RagdollField Core (C# .NET 4.7.1)"]
        LOD["LodManager (Pool, Distance, Bleedout, Eviction)"]
        Ctrl["ActorRagdollController (11-Phase State Machine)"]
        Health["BodyHealthState (8 Zones, Bleed, Posture)"]
        Wounded["WoundedCombatController (Aim, Cover, Breath)"]
        Norm["WeaponForceNormalizer (log1p + tanh)"]
        Skel["SkeletonMapper (Bind-Pose & Neutralization)"]
        Runtime["DeliriumRuntime (Worlds, BVH, 60Hz Step, Vehicles)"]
        Proxy["EnginePhysicsProxy (21 Kinematic Unity RBs)"]
        Sync["PlayroomSyncClient (TCP NDJSON 47291)"]
        Arena["TestArena & PlayroomMirror + UI/Overlay"]
    end

    subgraph L4["Layer 4: Native Physics Engine (Rust C ABI)"]
        FFI["Native/DeliriumNative.cs (P/Invoke Cdecl)"]
        DLL["delirium_physics.dll (delirium-sdk + delirium)"]
        Nets["getup.net (Optional Learned MLP)"]
    end

    RF_Actor <--> Patches
    Patches --> LOD
    Plugin --> Sync
    Plugin --> LOD
    Plugin --> Arena
    LOD --> Ctrl
    Ctrl --> Health
    Ctrl --> Wounded
    Ctrl --> Norm
    Ctrl --> Skel
    Ctrl --> Runtime
    Ctrl --> Proxy
    Proxy --> RF_Phys
    Runtime <--> RF_Phys
    Runtime --> FFI
    Ctrl --> FFI
    FFI <--> DLL
    DLL -.-> Nets
```

---

## 2. โครงสร้างไฟล์ใน Repository (`c:\Git\delirium-ravenfield`)

| โฟลเดอร์ / ไฟล์ | หน้าที่หลัก |
|---|---|
| `Plugin.cs` | จุดเริ่มต้น (`BaseUnityPlugin`), ถือ Singleton ของระบบทั้งหมด, ขับเคลื่อน `Update` / `FixedUpdate` / `LateUpdate` และจัดการ `OnSceneUnloaded` |
| `Config/ModConfig.cs` | กำหนดค่าคอนฟิก 8 หมวดใน `BepInEx/config/com.fordg.deliriumravenfield.cfg` พร้อม `ResetGameplayDefaults()` |
| `Native/DeliriumNative.cs` | P/Invoke Binding ไปยัง `delirium_physics.dll` + ฟังก์ชันแปลงพิกัด Unity ↔ NM |
| `Core/DeliriumRuntime.cs` | จัดการ `SharedWorldEntry`, ดึง Static Geometry, Sync ยานพาหนะ/Props, รัน 60 Hz Fixed Step และ Ground Samplers |
| `Core/SkeletonMapper.cs` | จับคู่กระดูก Unity กับ 21 Parts ของ Delirium, ดึง Bind-Pose, Neutralize ท่ายืน, ปรับรัศมีแคปซูล และรัน Adaptive Tuning |
| `Core/ActorRagdollController.cs` | หัวใจของตัวละครแต่ละคน: ควบคุม 11 สถานะ, Blending, Stagger, Get-Up, Dying, Death Agony และการ Freeze ศพ |
| `Core/BodyHealthState.cs` | ระบบ HP แยก 8 โซน, เลือด (`Blood`), อัตราเสียเลือด, ความอ่อนแรง และสุ่มบุคลิกท่าเจ็บ 5 แบบ |
| `Core/WoundedCombatController.cs` | คุม AI ตอนบาดเจ็บ: หาที่กำบัง, สลับปืนพก, เล็งยิงด้วย `pointArm` แบบตรวจมุมแขนจริง, หายใจ และยอมจำนน |
| `Core/WeaponForceNormalizer.cs` | ปรับแรงปืน/ระเบิด/เตะด้วยสูตร Soft-Knee ให้ Mod ปืนทุกชนิดใน Workshop ทำงานสมจริง |
| `Core/EnginePhysicsProxy.cs` | สร้าง 21 Kinematic Rigidbodies บนเลเยอร์ `Ignore Raycast` เพื่อดัน Props/ระเบิดใน Unity PhysX |
| `Core/LodManager.cs` | คุมระยะ LOD (`60m`), เพดานจำนวน Agent (`18`), Tick เสียเลือดทั่วแผนที่ และจัดคิว Eviction |
| `Core/RigDiagnostics.cs` | Dump ข้อมูล Rig/Joints/Contacts และอัด Trace 3 วินาทีสำหรับวิเคราะห์เชิงลึก |
| `Patches/RavenfieldPatches.cs` | Harmony Patches 22 จุด เชื่อม Event ของ Ravenfield เข้ากับ RagdollField |
| `Sync/PlayroomSyncClient.cs` & `MiniJson.cs` | ระบบ Lockstep Sync 2 ทางผ่าน TCP พอร์ต `47291` ระหว่าง Ravenfield กับ Bevy Playroom |
| `TestArena/*` | แผนที่จำลอง 2 แผนที่ (`Delirium Test Range` และ `Delirium Playroom Mirror`) สร้างด้วย Code 100% |
| `UI/TestPanelUI.cs` & `DeliriumDebugOverlay.cs` | หน้าต่างปรับค่าแบบ Live (`F7`), Joint Inspector และเส้น 3D GL Wireframe Debug |

---

## 3. วงจรการทำงานในแต่ละเฟรม (Frame Execution Lifecycle)

จุดสำคัญของการผสม **Unity Animator + Unity PhysX + Rust Fixed 60 Hz Engine** คือ **ลำดับการรันใน 1 เฟรมต้องเป๊ะ** เพื่อไม่ให้ Animation ทับ Pose ของ Physics หรือเกิดอาการกระตุก 1 เฟรม

```mermaid
sequenceDiagram
    participant U as Unity Engine
    participant P as Plugin.cs
    participant S as PlayroomSync
    participant L as LodManager
    participant C as ActorRagdollController
    participant R as DeliriumRuntime (Rust 60Hz)
    participant E as EnginePhysicsProxy

    Note over U,E: 1. Update() — Logic, Pose Feed & Rust Physics Step
    U->>P: Update()
    P->>S: TickUpdate(dt) (รับ packet Lockstep สูงสุด 12/เฟรม)
    P->>L: TickUpdate(dt)
    L->>L: TickMapWideHealthStates(dt) (เสียเลือดทั่วแผนที่ + LOD promotion)
    L->>C: FeedIncomingAnimatedPose(dt) (ส่งท่า Animator ให้ partial ragdoll / arm follow)
    L->>R: StepSimulation(activeList, dt) (Fixed 1/60s, max 4 substeps, Rayon multi-thread)
    L->>C: UpdateLogic(dt) (อัปเดต State Machine, Wounded AI, Timers, Freeze check)
    P->>P: TestArenaManager.TickUpdate(dt)

    Note over U,E: 2. FixedUpdate() — Unity PhysX Two-Way Push
    U->>P: FixedUpdate()
    P->>L: TickFixedUpdate()
    L->>E: SyncEnginePhysicsFixedUpdate() (MovePosition/MoveRotation ทั้ง 21 ชิ้น)

    Note over U,E: 3. LateUpdate() — Apply Final Bone Transforms
    U->>P: LateUpdate()
    P->>L: TickLateUpdate()
    L->>C: ApplyPoseLateUpdate() (nm_rig_pose -> เขียน localRotation + Hips world pos + Breathing + Weapon grip)
    L->>U: Physics.SyncTransforms() (เรียกครั้งเดียวต่อเฟรมถ้ามีตัวขยับ -> อัปเดต Hitbox)
```

> [!tip] ทำไมต้องเรียก `Physics.SyncTransforms()` แค่ครั้งเดียวตอนจบ `LateUpdate()`?
> หลังจาก Delirium เขียนตำแหน่งกระดูก (`Transform`) ใหม่ใน `LateUpdate` แล้ว Hitbox ของ Ravenfield ที่ผูกกับกระดูกจะยังอยู่ตำแหน่งเก่าใน PhysX จนกว่าจะ Sync การเรียก `Physics.SyncTransforms()` รวมครั้งเดียวที่ปลาย `LateUpdate` ทำให้ยิงซ้ำบน Ragdoll ที่กำลังล้มโดนแม่นยำโดยไม่เสีย Overhead ซ้ำซ้อนต่อตัวละคร

---

## 4. รายละเอียดการโหลด Native DLL และ Scene Safety

### การโหลด `delirium_physics.dll`
- ใน `DeliriumRuntime.Initialize(pluginDir)` จะใช้ Win32 API `LoadLibrary` โหลด `delirium_physics.dll` จากโฟลเดอร์เดียวกับ `DeliriumRavenfield.dll` โดยตรงก่อนเรียก P/Invoke เพื่อกันปัญหา Mono หา DLL ไม่เจอใน PATH
- เรียก `nm_unlock_own(null)` เพื่อเปิดใช้ตารางค่าคงที่ Clean-Room (`kv-own.txt`, `taskparams-own.txt`) และ `nm_own_character` เพื่อโหลดโครงสร้างต้นแบบ `homer-own.json` เป็น `BaseBuild`
- **กฎเหล็กสำคัญ (`nm_set_headshot_kills(0)`):** ปิดการตัดสินตายจาก Headshot ในฝั่ง Rust โดยตั้งใจ เพื่อให้ฝั่ง **Ravenfield (`Actor.dead`) เป็นแหล่งความจริงเดียว (Single Source of Truth)** มิฉะนั้นถ้าโดนเฉียดหัวแบบไม่ตาย Rust จะตั้งธง `a.dead = true` แล้ว `nm_agent_should_get_up` จะไม่ยอมคืนค่า `1` อีกเลย

### Scene Unload Guard (`Plugin.OnSceneUnloaded`)
- เวลาโหลดเข้าแผนที่จำลอง (`TestArena` หรือ `PlayroomMirror`) ฉากเมนูเก่าอาจส่ง Event `sceneUnloaded` ตามหลังมาทีหลังเมื่อฉากใหม่เปิดไปแล้ว
- `Plugin.OnSceneUnloaded` จึงต้องเช็ก `MirrorSceneHandle` / `ArenaSceneHandle` และเทียบ `active.handle == scene.handle` ก่อนสั่ง `LodManager.ReleaseAll(false)` และ `Runtime.ClearAllWorlds()` มิฉะนั้นจะเผลอล้าง World ของฉากใหม่ทิ้งทันทีที่โหลดเสร็จ

---

## 5. ระบบการตั้งค่า (`Config/ModConfig.cs`)

ค่าคอนฟิกแบ่งเป็น **8 หมวดหลัก** ใน BepInEx Config (ปรับสดในเกมผ่าน `F7` ได้เกือบทั้งหมด):

| หมวด Config | ค่าสำคัญ (Default) |
|---|---|
| `[General]` | `Enabled=true`, `DebugLog=false`, `DebugHud=false` |
| `[LOD]` | `ActiveDistance=60m`, `MaxConcurrentAgents=18`, `FreezeDeadAfterSeconds=2.0s`, `FreezeDeadVelocityThreshold=0.22 m/s` |
| `[Reactions]` | `ShotForceScale=1.0`, `Min/MaxShotImpulse=20..76 Ns`, `MaxBurstImpulse=380 Ns`, `MaxLimbDeltaV=6.8 m/s`, `MuscleStrength=1.0`, `DyingStagger=85%`, `BlindFire=18%`, `DownedFightBack=50%`, `DeathAgony=55%` |
| `[StaggerAndGetUp]` | `MinDamageForLiveStagger=12`, `StaggerRecoverSeconds=1.1s`, `EntryBlend=0.16s`, `GetUpBlend=0.35s`, `EnablePureDeliriumGetUp=false` |
| `[Environment]` | `EnableVehicles=true`, `EnableWaterBuoyancy=true`, `EnableNearMissFlinch=true (1.6m)`, `EnableEnginePhysicsColliders=true`, `EnableCorpseShootAndWake=true` |
| `[Skeleton]` | `SizeMode="Auto"`, `AdaptiveTuning=true`, `BodyPreset="Fitted"`, `BoneMap=""` |
| `[LocationalHealth]` | `Leg=0.45`, `Arm=0.40`, `Stomach=0.55`, `Chest=0.60`, `HeartFatal=15`, `BleedRates=5.5..10.0/s`, `WoundedSpreadMultiplier=2.5x` |
| `[TestRange]` | `F6` Spawn, `F7` UI, `F8` Range, `F9` Push (60 Ns), `F10` ReleaseAll, `AutoRespawn=4.5s` |

---

## 🔗 บันทึกที่เกี่ยวข้อง
- [[02 - คณิตศาสตร์และระบบพิกัด (Math & Coordinates)]] — สูตรแปลงข้อมูลผ่านชั้น FFI
- [[01 - เบื้องหลัง Delirium Physics Engine (Rust)]] — การทำงานภายใน `delirium_physics.dll`
- [[01 - Harmony Patches และกลไกเจาะเกม Ravenfield]] — จุดเชื่อมต่อทั้ง 22 จุดกับโค้ดเกม
