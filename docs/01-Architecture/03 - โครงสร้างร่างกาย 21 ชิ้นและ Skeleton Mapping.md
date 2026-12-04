---
title: โครงสร้างร่างกาย 21 ชิ้นและ Skeleton Mapping
aliases:
  - Skeleton Mapping
  - 21-Part Body
  - Rig Neutralization
  - โครงสร้างร่างกาย 21 ชิ้น
tags:
  - skeleton
  - rigging
  - active-ragdoll
  - workshop-skins
  - calibration
created: 2026-12-04
updated: 2026-12-04
version: 1.3.0
---

# 🦴 โครงสร้างร่างกาย 21 ชิ้นและ Skeleton Mapping

> [!info] บริบท
> [[00 - สารบัญหลัก (MOC)|← กลับสารบัญหลัก]] | ก่อนหน้า: [[02 - คณิตศาสตร์และระบบพิกัด (Math & Coordinates)]] | อ่านต่อ: [[04 - การจัดการโลกฟิสิกส์ LOD และ Engine Proxy]]

หัวใจที่ทำให้ **RagdollField** ใช้งานได้กับทั้งทหาร Ravenfield ดั้งเดิมและ **Custom Skin จาก Steam Workshop** แทบทุกตัว โดยไม่เกิดอาการแขนบิดเข้าซี่โครง ไหล่ห่อ หรือขาทรุด อยู่ที่ไปป์ไลน์ 8 ขั้นตอนใน `Core/SkeletonMapper.cs`

---

## 1. ตารางโครงสร้างร่างกาย 21 ชิ้น / 20 ข้อต่อ (Humanoid Body)

Delirium Physics จำลองมนุษย์เป็น **Articulated Tree** ที่มีรากคือ `Buttocks` (Part 0) ประกอบจาก **21 ชิ้นส่วน** (19 Capsule + 2 Box สำหรับเท้าซ้าย/ขวา) เชื่อมด้วย **20 ข้อต่อ (Effectors)** แบ่งเป็น **16 Ball Joints (3 DOF)** และ **4 Hinge Joints (1 DOF)** ได้แก่ เข่าซ้าย/ขวา และ ศอกซ้าย/ขวา

| Part Idx | ชื่อ NM Part | Parent | Joint / Effector Idx & ชื่อ | DOF | รูปทรง | Unity `HumanBodyBones` |
|---:|---|---:|---|---|---|---|
| `0` | `Buttocks` | `-1` (Root) | *(root)* | — | Capsule | `Hips` |
| `1` | `Thigh_Left` | `0` | `0`: `hip_left` | 3 (Ball) | Capsule | `LeftUpperLeg` |
| `2` | `Shin_Left` | `1` | `1`: `knee_left` | **1 (Hinge)** | Capsule | `LeftLowerLeg` |
| `3` | `Foot_Left` | `2` | `2`: `ankle_left` | 3 (Ball) | **Box** | `LeftFoot` |
| `4` | `Thigh_Right` | `0` | `3`: `hip_right` | 3 (Ball) | Capsule | `RightUpperLeg` |
| `5` | `Shin_Right` | `4` | `4`: `knee_right` | **1 (Hinge)** | Capsule | `RightLowerLeg` |
| `6` | `Foot_Right` | `5` | `5`: `ankle_right` | 3 (Ball) | **Box** | `RightFoot` |
| `7` | `Spine0` | `0` | `6`: `spine_0` | 3 (Ball) | Capsule | `Spine` |
| `8` | `Spine1` | `7` | `7`: `spine_1` | 3 (Ball) | Capsule | *(interpolated / name)* |
| `9` | `Spine2` | `8` | `8`: `spine_2` | 3 (Ball) | Capsule | `Chest` |
| `10` | `Spine3` | `9` | `9`: `spine_3` | 3 (Ball) | Capsule | `UpperChest` |
| `11` | `Neck` | `10` | `10`: `neck_lower` | 3 (Ball) | Capsule | `Neck` |
| `12` | `Head` | `11` | `11`: `neck_upper` | 3 (Ball) | Capsule | `Head` |
| `13` | `Clavicle_Left` | `10` | `12`: `clavicle_left` | 3 (Ball) | Capsule | `LeftShoulder` |
| `14` | `Upper_Arm_Left` | `13` | `13`: `shoulder_left` | 3 (Ball) | Capsule | `LeftUpperArm` |
| `15` | `Lower_Arm_Left` | `14` | `14`: `elbow_left` | **1 (Hinge)** | Capsule | `LeftLowerArm` |
| `16` | `Hand_Left` | `15` | `15`: `wrist_left` | 3 (Ball) | Capsule | `LeftHand` |
| `17` | `Clavicle_Right` | `10` | `16`: `clavicle_right` | 3 (Ball) | Capsule | `RightShoulder` |
| `18` | `Upper_Arm_Right` | `17` | `17`: `shoulder_right` | 3 (Ball) | Capsule | `RightUpperArm` |
| `19` | `Lower_Arm_Right` | `18` | `18`: `elbow_right` | **1 (Hinge)** | Capsule | `RightLowerArm` |
| `20` | `Hand_Right` | `19` | `19`: `wrist_right` | 3 (Ball) | Capsule | `RightHand` |

### รหัส Body-Part Mask ของ Delirium (ใช้เวลาส่งคำสั่งควบคุมแยกส่วน)
- `fb` = Full Body (ทั้งตัว), `ub` = Upper Body (ท่อนบน), `lb` = Lower Body (ท่อนล่าง)
- `ul` / `ur` = แขนซ้าย / แขนขวา, `ll` / `lr` = ขาซ้าย / ขาขวา
- `ua` = Upper Arms / แขนสองข้าง, `un` = คอและหัว, `us` = กระดูกสันหลัง

---

## 2. ไปป์ไลน์สร้าง Rig 8 ขั้นตอน (`SkeletonMapper.BuildRigForActor`)

```mermaid
flowchart LR
    S1["1. Bone Discovery\n(BoneMap -> HumanBones -> Name)"]
    S2["2. Extract Bind-Pose\n& Upright Alignment"]
    S3["3. Rig Neutralization\n(A/T-pose -> Homer Standing)"]
    S4["4. Anatomical Calibration\n(Pelvis/Spine/Neck/Clavicle)"]
    S5["5. Size Fitting\n(Auto / Real / Homer)"]
    S6["6. Skin Weighing\n(Clamp 70..86 kg)"]
    S7["7. Capsule Radii\n(Surface Fit & Anti-Grind)"]
    S8["8. Background\nAdaptive Tune"]

    S1 --> S2 --> S3 --> S4 --> S5 --> S6 --> S7 --> S8
```

### ขั้นตอนที่ 1: ค้นหากระดูก (Bone-to-Part Discovery)
เรียงลำดับความสำคัญ 4 ชั้น เพื่อให้รองรับตั้งแต่สกินมาตรฐานยันสกิน Workshop ที่ตั้งชื่อกระดูกแปลกๆ:
1. `hips` $\rightarrow$ Part `0` (`Buttocks`)
2. ค่า Override จากผู้ใช้ใน Config `BoneMap` (เช่น `Pelvis_jnt=Buttocks, Tail=None`)
3. `ActiveRaggy.HumanBoneTransformRagdoll(HumanBodyBones)` ของ Unity Humanoid
4. `nm_rig_part_for_name(bone.name)` ฝั่ง Rust ที่เดาจากชื่อกระดูก

> เดินเก็บกระดูกแบบ Depth-First (`hips.GetComponentsInChildren<Transform>(true)`) เพื่อรับประกันว่า **Index ของกระดูกแม่จะมาก่อนกระดูกลูกเสมอ**

### ขั้นตอนที่ 2: ดึง Bind-Pose และตั้งตรง (`ExtractBindPoseUpright`)
สกิน Workshop หลายตัว Export จาก Blender แบบ Z-up หรือนอนราบใน Bind-Pose:
- ดึงเมทริกซ์ Bind-Pose ด้วย `l2w * mesh.bindposes[i].inverse` (ถ้าได้น้อยกว่า 8 กระดูก จะ Fallback ไปดึงจาก Animated SMR ผ่าน `AnimatedToRagdoll`)
- หาแกนกายวิภาคจริงจาก Bind-Pose:
  - $\text{bindUp} = \text{Head} - \text{midFeet}$
  - $\text{bindRight} = \text{Thigh}_R - \text{Thigh}_L$ (หรือ $\text{Arm}_R - \text{Arm}_L$)
  - $\text{bindFwd} = \text{bindRight} \times \text{bindUp}$
- หมุนทั้งโครงกระดูกให้ตั้งตรงหันหน้าไปทิศที่ต้องการด้วย `alignRot = LookRotation(resolvedFwd, Up) * Inverse(LookRotation(bindFwd, bindUp))`
- **วัดพื้นรองเท้าจริง (Boot-Sole Grounding):** สแกน Vertex ของ Mesh ที่อ่านได้เพื่อหาจุดต่ำสุด (`minVertRelY`) แล้ววาง `alignedHipPos.y = groundY - bootSoleRelY` ทำให้รองเท้าแตะพื้นพอดีไม่ลอยและไม่จม!

### ขั้นตอนที่ 3: Rig Neutralization (`NeutralizeBindPoseToStanding`) — จุดเปลี่ยนสำคัญใน v1.1!
> [!important] ทำไมต้องทำ Rig Neutralization?
> โมเดลทหาร Ravenfield ใน Bind-Pose มีแขนกางออกถึง **46°** และศอกงอ **40°** ถ้าส่งเข้า `nm_rig_create` / `nm_build_fit` โดยตรง Delirium จะบันทึกความคลาดเคลื่อนของไหล่และศอกผิดไป ~34° ทำให้พอเริ่ม Simulation แขนจะตึงผิดธรรมชาติหรือหมุนบิดเข้าลำตัว

`NeutralizeBindPoseToStanding` แก้ปัญหานี้ด้วยการหมุนแขนและขาของ Bind-Pose (พร้อมลูกหลานทั้งหมดรอบจุดหมุน `pivot`) ให้ตรงกับทิศท่ายืนมาตรฐานของ **Homer (`homer-own.json`)** ก่อนเข้า `nm_rig_create`:
- **ต้นขาและหน้าแข้ง (`1→2, 2→3, 4→5, 5→6`):** ดิ่งลงตรงๆ (`-Up`)
- **ต้นแขน (`14→15, 18→19`):** `(0.293 * Side - 0.956 * Up).normalized` (กางลงประมาณ `17.0°`)
- **ปลายแขน (`15→16, 19→20`):** `(0.030 * Side + 0.298 * Fwd - 0.954 * Up).normalized`
- รักษาความสูงพื้นรองเท้า `footYBefore` ไว้เป๊ะหลังหมุน ผลลัพธ์คือค่า Offset ใน `nm_rig_create` เหลือใกล้ `0°`!

### ขั้นตอนที่ 4: Anatomical Calibration (ปรับสมดุลกระดูกสันหลัง-คอ-ไหปลาร้าใน v1.2)
หลังได้ตำแหน่งข้อต่อจาก `nm_rig_joints` ระบบจะแก้ไขความเพี้ยนเฉพาะตัวของสกิน Low-Poly:
- **ยกกระดูกเชิงกราน (`Pelvis Lift`):** ทหาร Ravenfield วางจุด Hips ต่ำกว่าแนวข้อสะโพก ระบบจะยก `Buttocks` ขึ้นไปที่ `midHipZ + 0.01m` ถ้าต่ำกว่า `midHipZ - 0.04m`
- **กระจายกระดูกสันหลัง (`Spine0..Spine3`):** วางตามสัดส่วนของ Homer คือ **`{0.14, 0.30, 0.48, 0.68}`** จาก `Buttocks` ถึง `Neck` (ปรับจากเดิม `{0.17, 0.35, 0.54, 0.74}` ใน v1.2)
- **ตั้งคอและหัวให้ตรง (`Neck/Head Verticalization`):** จัด `Neck [11]` และ `Head [12]` ให้ตั้งตรงเหนือ `Spine3 [10]` โดย `headZ >= neckZ + 0.075m` → **กำจัดความคลาดเคลื่อนคอหงายหลัง +18°** จาก Bind-Pose ทหาร Ravenfield!
- **ระยะไหปลาร้า (`Clavicle Span`):** ถ้าระยะ `Clavicle ↔ UpperArm < 0.055m` จะวาง `Clavicle [13]/[17]` ที่ 38% จากกึ่งกลาง `Spine3` ไปยังข้อไหล่ เพื่อให้พฤติกรรม `reachForWound` เอื้อมแตะแผลได้เหมือน Playroom Homer

### ขั้นตอนที่ 5 & 6: Size Fitting & Skin Weighing (`TryWeighSkin`)
- ปรับขนาดด้วย `nm_build_fit_sized` ตาม `SizeMode` (`Auto` / `Real` / `Homer`)
- คำนวณน้ำหนักจริงจากปริมาตร Vertex ของ Mesh (`nm_build_weigh_skin`)
- **บทเรียนน้ำหนักสกิน (v1.2 → v1.3):** โมเดล Low-Poly ทรงกล่องอย่างทหาร Ravenfield คำนวณปริมาตรได้ถึง **101 kg** (หนักจนเข่าอ่อนทรุดเอง!) ส่วนสกินบางๆ อาจได้แค่ **60 kg** (ปลิวเกินไป) จึงกำหนดเพดานปลอดภัย:
  - ถ้า `skinKg < 70` หรือ `skinKg > 86` $\rightarrow$ Clamp ด้วย `nm_build_set_weight(build, Clamp(fittedWeight * 1.25f, 74f, 84f))` (Fallback `76 kg` ถ้าอ่าน Mesh ไม่ได้)

### ขั้นตอนที่ 7: ปรับรัศมีแคปซูล (`ApplyVisualSurfaceRadii`)
กำหนดรัศมีขั้นต่ำ (ที่ `scale = 1.0`) เพื่อไม่ให้โมเดล Low-Poly จมพื้น แต่ต้องระวัง **2 กฎเหล็ก** ที่เรียนรู้จากการทดสอบจริง:
- **ขั้นต่ำที่บังคับ:** `Thighs (1,4) >= 0.088m`, `Spine2 (9) >= 0.116m`, `Spine3 (10) >= 0.124m`, `Neck (11) >= 0.068m`, `UpperArm (14,18) >= 0.058m`, `LowerArm (15,19) >= 0.050m`, `Hand (16,20) >= 0.036m`, และ `Head` ใช้ `nm_build_set_head(build, 0.055 * scale, 1.38f)` (ยกจุดศูนย์กลางหัวขึ้นจากคางเข้าสู่กลางหมวกเหล็ก)

> [!danger] 2 กฎเหล็กเรื่องรัศมีแคปซูล (ห้ามละเมิด!)
> 1. **ห้ามขยายรัศมีหน้าแข้ง `Shins (2,5)`:** การเพิ่มรัศมีหน้าแข้งเกิน `0.058m` ทำให้ปลายแคปซูลหน้าแข้งยื่นทะลุลงต่ำกว่าฝ่าเท้า → เกิดการขูดพื้นตลอดเวลา (`cnt=108`) จนบอทเสียสมดุลล้มเอง!
> 2. **ต้องจำกัดเอว `Spine0/Spine1 (7,8)` ไม่เกิน `0.122m`:** ถ้าแคปซูลเอวอ้วนเกินไป ปลายแขนจะเด้งชนเอวตอนทำท่า `reachForWound` กุมแผล

### ขั้นตอนที่ 8: Background Adaptive Balance Tuning (`ApplyOrScheduleTune`)
- แคชผลการจูนสมดุลด้วยคีย์ `$"{skinKey}|{preset}|{sizeMode}"` ทั้งใน RAM และไฟล์ `delirium-ravenfield-tunes.txt`
- ถ้ามีในแคชจะคัดลอกทันทีด้วย `nm_build_copy_tune`
- ถ้ายังไม่มี จะส่งเข้า `ThreadPool` เบื้องหลังเพื่อสร้าง Build ที่เหมือนเป๊ะ (รวมถึง `targetWeightKg` ที่แก้ให้ตรงกันใน v1.3!) แล้วรัน `nm_build_tune(temp, 160)` เพื่อหาค่าจูนสมดุลเฉพาะสกินนั้นโดยไม่ทำเกมกระตุก

---

## 🔗 บันทึกที่เกี่ยวข้อง
- [[02 - คณิตศาสตร์และระบบพิกัด (Math & Coordinates)]] — `SafeMatrixRotation` และ Zero-Scale Gore Safety
- [[02 - ส่วนต่อขยาย Rust เพื่อ RagdollField]] — `nm_build_set_part_radius` และโมเดล RF Soldier ใน Playroom
- [[02 - เครื่องมือทดสอบและดีบัก (Test Arena, UI & Diagnostics)]] — การใช้ `RigDiagnostics` ตรวจสอบข้อต่อและ `FIT_JOINTS_63`
- [[02 - บันทึกความทรงจำและบทเรียนแก้บั๊ก (War Stories & Lessons Learned)]] — เรื่องราวหน้าแข้งขูดพื้นและคอหงายหลัง +18°
