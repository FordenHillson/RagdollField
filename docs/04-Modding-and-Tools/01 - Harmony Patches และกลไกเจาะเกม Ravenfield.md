---
title: Harmony Patches และกลไกเจาะเกม Ravenfield
aliases:
  - Harmony Patches
  - RavenfieldPatches
  - กลไกเจาะเกม Ravenfield
tags:
  - harmony
  - modding
  - ravenfield
  - unity
  - reverse-engineering
created: 2026-12-04
updated: 2026-12-04
version: 1.3.0
---

# 🪝 Harmony Patches และกลไกเจาะเกม Ravenfield (`RavenfieldPatches.cs`)

> [!info] บริบท
> [[00 - สารบัญหลัก (MOC)|← กลับสารบัญหลัก]] | ก่อนหน้า: [[03 - ระบบซิงค์ 2 ทางกับ Playroom (Lockstep Sync)]] | อ่านต่อ: [[02 - เครื่องมือทดสอบและดีบัก (Test Arena, UI & Diagnostics)]]

การแทรก Active Ragdoll Engine ภายนอกเข้าไปทำงานร่วมกับเกม Unity ที่คอมไพล์แล้วอย่าง **Ravenfield** โดยไม่ทำ AI พัง ไม่ทำอนิเมชันตีกัน และไม่ขัดกับ Mod อื่น (เช่น Mod ปืน, Mod สกิน, Mod Gore) ต้องอาศัย **Harmony Patches ทั้งหมด 22 จุด** ใน `Patches/RavenfieldPatches.cs`

---

## 1. ภาพรวม 22 Harmony Patches แบ่งตามหน้าที่

```mermaid
flowchart LR
    subgraph G1["1. ความเสียหายและการตาย (5 จุด)"]
        P1["Actor.Damage (Pre/Post/Fin)"]
        P2["Actor.Die (Post)"]
        P3["Actor.ResupplyHealth (Post)"]
        P4["ActorManager.Explode (Post)"]
        P5["Projectile.Travel (Post)"]
    end

    subgraph G2["2. การล้ม การลุก และร่มชูชีพ (7 จุด)"]
        P6["Actor.FallOver (Pre/Post)"]
        P7["Actor.KnockOver (Post)"]
        P8["Actor.UpdateRagdollStates (Pre)"]
        P9["Actor.CanDeployParachute (Pre)"]
        P10["ActiveRaggy.SyncAnimatorPosition (Post)"]
        P11["Actor.UpdateGetup & FinishGettingUp (Post)"]
        P12["Actor.UpdateMovement (Pre/Post)"]
    end

    subgraph G3["3. สิทธิ์คุม Ragdoll & อาวุธ (6 จุด)"]
        P13["ActiveRaggy.Ragdoll / Update / LateUpdate (Pre)"]
        P14["Actor.ApplyRigidbodyForce (Pre)"]
        P15["Actor.CanFireWeapon (Pre)"]
        P16["Weapon.Reload & AutoReload (Pre)"]
        P17["Actor.DropWeapon (Pre)"]
    end

    subgraph G4["4. วงจรชีวิต สกิน แผนที่ และ AI (4 จุด)"]
        P18["Actor.SpawnAt / EnterSeat / Deactivate"]
        P19["Actor.SetModelSkin (Pre)"]
        P20["MapPicker / MapDescriptor / MapEntryData"]
        P21["AiActorController (Tick/Stance/Fire)"]
    end
```

---

## 2. เจาะลึกแต่ละกลุ่มและเหตุผลที่ต้องดัก

### กลุ่มที่ 1: ความเสียหาย การตาย และเหตุการณ์การรบ
1. **`Actor.Damage` (`Prefix` / `Postfix` / `Finalizer`):**
   - ใช้ `[ThreadStatic] damageInProgressActor` เพื่อแจ้งให้ `FallOver`/`Die`/`ApplyRigidbodyForce` ที่ถูกเรียกซ้อนด้านในรู้ว่าต้นทางมาจาก `Damage`
   - **Prefix:** ข้ามตัวที่ `isInvulnerable` หรือดาเมจ `<= 0.01`, จำแนก `BodyZone` ผ่าน `BodyHealthState`, บีบ `healthDamage` ไว้ที่ `>= 5 HP` สำหรับแผลแขน/ขา/ท้องไม่ถึงตาย และตั้งดาเมจ `0` ให้หุ่น Lockstep Sync เพื่อไม่ให้ระบบ Despawn ทำลายหุ่น
   - **Postfix:** ถ้า `WasDead` และเปิด `EnableCorpseShootAndWake` จะปลุกศพมารับแรง; ถ้ารอดจะต้องเช็ก **`__result == true`** ก่อนจึงส่งเข้า Locational Shot / Death / Explosion / Melee / HighFall / LiveStagger
2. **`Actor.ResupplyHealth` (`Postfix`):** เรียก `BodyHealthState.OnHealed(35f)` เพื่อให้ Medkit หยุดเลือดและฟื้นสภาพแผล
3. **`Actor.Die` (`Postfix`):** ดักจับการตายแบบ Scripted / Silent Kill ที่ไม่ผ่าน `Actor.Damage`
4. **`ActorManager.Explode` (`Postfix`):**
   - กรองระเบิดไร้แรง (ควัน/แฟลชแบงที่ `force/damage/balance <= 1`)
   - กระทบเฉพาะตัวที่ **ตายแล้ว** (ปลุกศพ) หรือ **ล้มอยู่แล้ว** พร้อมตรวจ `Physics.Linecast` LOS บน Layer 0 (ตัวที่ยืนอยู่ได้รับแรงผ่าน `Actor.Damage` ไปแล้ว — ป้องกันโดนซ้ำหรือบอทหลังกำแพงล้มเอง!)
5. **`Projectile.Travel` (`Postfix`):**
   - ตรวจกระสุนเฉียด (`NearMissRadius = 1.6m`, ระยะกล้อง `< 45m`, Cooldown `2.5s`)
   - **กฎปลอดภัย v1.3:** ทำงานเฉพาะเมื่อ `MuscleStrength >= 0.65`, ยิงจากศัตรู, มี Wall LOS, และ **บอทกำลังจำลองอยู่ใน Delirium อยู่แล้วเท่านั้น** — ห้ามดึงบอทที่ยังไม่โดนยิงหลุดจาก Animator เด็ดขาด!

### กลุ่มที่ 2: การล้ม การลุก และบั๊กภายในของ Ravenfield
6. **`Actor.FallOver` (`Prefix` / `Postfix`) & `Actor.UpdateMovement` (`Pre/Post`):**
   - **Prefix:** บล็อก False Fall จาก `Actor.UpdateMovement` (เช่น บอทเพิ่งลุกขึ้นแล้วเหยียบรอยต่อพื้น/Props) เมื่อเช็กแล้วมีพื้นแข็งอยู่ใต้เท้าจริง (`TrySampleDirectRavenfieldGround` ≤ `0.75m`) แล้วเข้าคิว `pendingSafeStandPos` ไปแก้คืนใน `UpdateMovement.Postfix` พร้อมรีเฟรช `coyoteTime`
7. **`Actor.KnockOver` (`Postfix`):** รับแรงกระแทกพิเศษ (เช่น เตะ/ชน) เข้าสู่ Delirium
8. **`Actor.UpdateRagdollStates` (`Prefix`):** ปิดระบบ Auto-Getup ของเกมชั่วคราวขณะที่ Delirium ยังคุมตัวละครอยู่
9. **`Actor.CanDeployParachute` (`Prefix`):**
   - คืน `false` + เรียก `ResetParachuteCountdown` สำหรับบอทที่ Delirium คุมอยู่หรือเพิ่งลุก (ยกเว้นกำลังตกจากที่สูงจริงๆ `IsHighAltitudeFreefallForParachute()`)
   - **แก้บั๊ก:** เมื่อปิด `UpdateRagdollStates` ตัวนับเวลาตกของเกมจะนับต่อจนบอท **กางร่มชูชีพกลางพื้นดิน**!
10. **`ActiveRaggy.SyncAnimatorPosition` Coroutine `MoveNext` (`Postfix`):**
    - **แก้บั๊ก Vanilla ลอยกลางอากาศ ~0.8m ตอนลุก:** โค้ดเดิมของเกมยิง `Physics.Raycast(hipPos, Vector3.down, 2f)` แบบ **ไม่ใส่ LayerMask** ทำให้ Raycast ไปชน Hitbox ยืนของตัวบอทเอง! Patch นี้จึงดักตอนจบ `MoveNext` แล้ววาง `raggy.transform.position.y` ลงบนพื้นจริงผ่าน `TrySampleExactFloorBelow`
11. **`Actor.UpdateGetup` & `Actor.FinishGettingUp` (`Postfixes`):**
    - เรียก `SnapActorToGroundAfterGetUp` (วางตำแหน่งยืนอย่างปลอดภัยโดย Unparent `ragdollObject` ชั่วคราวไม่ให้ Pose กระโดด, รีเซ็ต `isFallingAsRagdoll`, `fallStartHeight`, `balance`, `coyoteTime`, ร่มชูชีพ)
    - `FinishGettingUp` ตั้ง `postRecoveryFireBlockUntil = 0.55s` ให้บอทยกปืนขึ้นก่อนยิง

### กลุ่มที่ 3: สิทธิ์คุม Ragdoll และอาวุธ
12. **`ActiveRaggy.Ragdoll`, `Update`, `LateUpdate` (`Prefixes`):** บล็อกไม่ให้ `ActiveRaggy` ของเกมเขียนทับตำแหน่งกระดูกขณะ Delirium กำลังคุมอยู่ (สำคัญมากสำหรับ `LateUpdate` ที่เพิ่งพบใน v1.2.1!)
13. **`Actor.ApplyRigidbodyForce` (`Prefix`):** บล็อกแรงดิบจากเกมขณะตัวละครอยู่ในความดูแลของ Delirium เพื่อไม่ให้แรงตีกันกับ `WeaponForceNormalizer`
14. **`Actor.CanFireWeapon` & `Weapon.Reload` / `AutoReload` (`Prefixes`):** ปิดการยิงและรีโหลดของ AI ปกติขณะกำลังเซ/ล้ม/บาดเจ็บ (ให้ `WoundedCombatController` คุมการยิงแทน)
15. **`Actor.DropWeapon` (`Prefix`):** ชะลอการทิ้งปืนเมื่อตายกะทันหันถ้าสุ่มติด **Blind-Fire** (ข้าม Patch เมื่อ `IsAllowingDeferredDrop = true`)

### กลุ่มที่ 4: วงจรชีวิต สกิน แผนที่จำลอง และ AI หุ่นทดสอบ
16. **`Actor.SpawnAt`, `EnterSeat`, `Deactivate`:** คืน Native Agent และรีเซ็ต `BodyHealthState` อย่างสะอาด (ไม่ให้เลือดเก่าติดมาตอนเกิดใหม่!)
17. **`Actor.SetModelSkin` (`Prefix`):** อนุญาตให้ Mod Gore/Dismemberment สลับสกินตอนตายได้โดย **ไม่ทำลาย Delirium Ragdoll ที่กำลังล้มหรือตายอยู่** (รีเซ็ตเฉพาะเมื่อตัวละครยังมีชีวิตและไม่ได้กำลัง Simulate)
18. **`MapPicker.GetBuiltInEntries`, `MapDescriptor.LoadFile`, `MapEntryData.LoadOrGenerateMetaData`:** แทรกแผนที่เสมือน 2 แผนที่ (`DeliriumTestRange.rfld` และ `DeliriumPlayroomMirror.rfld`) เข้าสู่เมนูเกมโดยไม่ต้องมีไฟล์ `.rfc` บนดิสก์!
19. **`AiActorController` (`TickAiCoroutines`, `UpdateStance`, `WantsToFire`):** ล็อก AI สำหรับหุ่นทดสอบโหมด `PureDummy` ใน Test Arena

---

## 🔗 บันทึกที่เกี่ยวข้อง
- [[01 - ภาพรวมระบบ (System Architecture)]] — ภาพรวมการเรียกใช้ Patches ใน Frame Loop
- [[02 - บันทึกความทรงจำและบทเรียนแก้บั๊ก (War Stories & Lessons Learned)]] — เบื้องหลังดราม่าของแต่ละ Patch (เช่น `SyncAnimatorPosition`, `CanDeployParachute`, `SetModelSkin`)
- [[02 - เครื่องมือทดสอบและดีบัก (Test Arena, UI & Diagnostics)]] — การสร้างแผนที่จำลองที่ถูกแทรกผ่าน `MapPicker`
