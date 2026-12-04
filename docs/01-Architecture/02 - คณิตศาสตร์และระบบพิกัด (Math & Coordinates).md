---
title: คณิตศาสตร์และระบบพิกัด (Math & Coordinates)
aliases:
  - Math & Coordinates
  - Coordinate Conversion
  - คณิตศาสตร์และระบบพิกัด
tags:
  - math
  - coordinates
  - quaternion
  - physics
  - unity
  - rust-ffi
created: 2026-12-04
updated: 2026-12-04
version: 1.3.0
---

# 📐 คณิตศาสตร์และระบบพิกัด (Math & Coordinates)

> [!info] บริบท
> [[00 - สารบัญหลัก (MOC)|← กลับสารบัญหลัก]] | ก่อนหน้า: [[01 - ภาพรวมระบบ (System Architecture)]] | อ่านต่อ: [[03 - โครงสร้างร่างกาย 21 ชิ้นและ Skeleton Mapping]]

ความท้าทายพื้นฐานที่สุดอย่างหนึ่งเมื่อเชื่อม **Unity** เข้ากับ **Delirium Physics (Rust)** คือทั้งสองฝั่งใช้ **ระบบพิกัด (Coordinate System) และความถนัดมือ (Handedness) ต่างกันโดยสิ้นเชิง** หากแปลงผิดแม้แต่เครื่องหมายเดียว ตัวละครจะหมุนกลับหัว ข้อต่อบิดหลุด หรือพื้นฉากจะกลายเป็นกำแพงล่องหน

---

## 1. เปรียบเทียบระบบพิกัด: Unity vs Delirium (NM)

| คุณสมบัติ | Unity Engine | Delirium Physics (NM) |
|---|---|---|
| **แกนขึ้น (Up Axis)** | $+Y$ (`Y-up`) | $+Z$ (`Z-up`) |
| **ความถนัดมือ (Handedness)** | **Left-Handed (มือซ้าย)** | **Right-Handed (มือขวา)** |
| **แกนไปข้างหน้า (Forward)** | $+Z$ | $+Y$ |
| **แกนขวา (Right)** | $+X$ | $+X$ |
| **แกนยาวของ Capsule** | ตั้งได้ (`direction = 0/1/2`) | แกน **Local $Y$** ของ NM |
| **หน่วยวัด** | เมตร / กิโลกรัม / วินาที | เมตร / กิโลกรัม / วินาที |

---

## 2. เมทริกซ์การสะท้อน (Improper Reflection $S$)

การเปลี่ยนจาก Unity `(X, Y, Z)` ไปเป็น Delirium `(X, Z, Y)` คือการสลับแกน $Y \leftrightarrow Z$:

$$S = \begin{pmatrix} 1 & 0 & 0 \\ 0 & 0 & 1 \\ 0 & 1 & 0 \end{pmatrix}$$

สังเกตสมบัติสำคัญ 2 ข้อของเมทริกซ์ $S$:
1. **$S^{-1} = S$** (เป็น Involution — แปลงไปและแปลงกลับใช้สูตรเดียวกันเป๊ะ!)
2. **$\det(S) = -1$** (เป็น **Improper Reflection** — เปลี่ยนความถนัดมือจาก Left-Handed เป็น Right-Handed!)

> [!warning] เพราะ $\det(S) = -1$ ไม่ใช่ทุกอย่างจะสลับแค่ $Y \leftrightarrow Z$!
> ปริมาณทางฟิสิกส์แบ่งเป็น **Polar Vectors** (เวกเตอร์แท้) กับ **Pseudovectors / Bivectors** (ปริมาณที่เกี่ยวกับการหมุนและมือขวา/มือซ้าย) ซึ่ง **Pseudovector ต้องกลับเครื่องหมายลบ** เมื่อผ่านเมทริกซ์ที่ $\det = -1$!

---

## 3. สูตรแปลงครบทุกปริมาณ (`Native/DeliriumNative.cs`)

### 3.1 เวกเตอร์แท้ (Polar Vectors): ตำแหน่ง, ความเร็ว, แรง, Impulse, Half-Extents
สลับ $Y \leftrightarrow Z$ ตรงๆ ไม่มีเครื่องหมายลบ:

$$\mathbf{v}_{\text{NM}} = \text{ToNmVec}(\mathbf{v}_U) = (v_x,\; v_z,\; v_y)$$
$$\mathbf{v}_U = \text{ToUnityVec}(\mathbf{f}_{\text{NM}}) = (f_0,\; f_2,\; f_1)$$

### 3.2 Quaternion (การหมุน 3 มิติ)
Quaternion $q = (q_x, q_y, q_z, q_w)$ มีส่วนจินตภาพ $(q_x, q_y, q_z) = \hat{\mathbf{u}} \sin(\theta/2)$ ซึ่งเป็น **Bivector / Axial Vector** เมื่อสะท้อนระบบพิกัดด้วย $S$ แกนหมุน $\hat{\mathbf{u}}$ จะถูกสลับ $Y \leftrightarrow Z$ **และกลับเครื่องหมายลบ** (ในขณะที่ $q_w = \cos(\theta/2)$ คงเดิม):

$$q_{\text{NM}} = \text{ToNmQuat}(q_U) = (-q_x,\; -q_z,\; -q_y,\; q_w)$$
$$q_U = \text{ToUnityQuat}(f_{\text{NM}}) = (-f_0,\; -f_2,\; -f_1,\; f_3)$$

### 3.3 ความเร็วเชิงมุม (Angular Velocity / Spin)
ความเร็วเชิงมุม $\boldsymbol{\omega}$ เป็น **Pseudovector** (เกิดจาก Cross Product $\mathbf{r} \times \mathbf{v}$) จึงต้องสลับ $Y \leftrightarrow Z$ **และกลับเครื่องหมายลบ** เช่นเดียวกับส่วนจินตภาพของ Quaternion:

$$\boldsymbol{\omega}_{\text{NM}} = \text{ToNmSpin}(\boldsymbol{\omega}_U) = (-\omega_x,\; -\omega_z,\; -\omega_y)$$

### 3.4 ลำดับจุดยอดสามเหลี่ยม (Triangle Winding Order)
เมื่อส่ง Mesh ฉากจาก Unity ไปสร้าง BVH ใน Delirium (`DeliriumRuntime.PopulateStaticGeometry.AddTri`):
- การสะท้อน $Y \leftrightarrow Z$ ทำให้ทิศทาง Normal ของสามเหลี่ยม $(a, b, d)$ **พลิกกลับด้าน**
- จึงต้องสลับลำดับจุดยอดเป็น **`(a, d, b)`** เพื่อให้ด้านหน้าของพื้น/กำแพงหันออกถูกด้าน
- **กรณียกเว้น (Negative Scale):** ถ้า `MeshCollider` ในแผนที่ Workshop ถูก Mirror มา (มี `lossyScale.x * lossyScale.y * lossyScale.z < 0`) การสะท้อน 2 ครั้งจะหักล้างกัน! โค้ดจึงเช็ก `lossyScale` แล้วสลับกลับเป็น `(a, b, d)` อัตโนมัติ

### 3.5 รูปทรง Collider (`EnginePhysicsProxy`)
เมื่อสร้าง Collider ฝั่ง Unity PhysX ให้ตรงกับรูปทรงใน Delirium:
- **Capsule:** แคปซูลใน Delirium วางยาวตามแกน Local $Y$ ของ NM $\xrightarrow{\text{สลับ } Y \leftrightarrow Z}$ กลายเป็นแกน **Local $Z$** ของ Unity (`CapsuleCollider.direction = 2`)
- **Box (เท้าทั้งสองข้าง):** Half-extents ใน NM $(h_x, h_y, h_z)$ แปลงเป็นขนาดกล่องเต็มฝั่ง Unity:
  $$\text{BoxCollider.size} = (2 h_x,\; 2 h_z,\; 2 h_y) \times \text{scale}$$

---

## 4. สูตรกันพังสำหรับ Matrix & Rotation (Zero-Scale Safety)

> [!danger] กับดัก `Matrix4x4.rotation` และ `worldToLocalMatrix` ใน Unity
> เมื่อใช้ Mod Gore / Dismemberment ที่ตัดแขนขาด้วยการตั้ง `localScale = (0, 0, 0)`:
> - `parent.worldToLocalMatrix` จะเป็น Singular Matrix (หา Inverse ไม่ได้ → เกิด `NaN` / `Infinity`)
> - `Matrix4x4.rotation` จะพังหรือคืน Quaternion ที่เป็น `NaN` ทำให้ Ragdoll หายวับหรือค้างกลางอากาศ!

วิธีแก้ที่ใช้ใน `SkeletonMapper.cs`:
1. หลีกเลี่ยง `parent.worldToLocalMatrix` สำหรับกระดูกที่ไม่มี Bind-Pose โดยสร้างเมทริกซ์ลูกจาก `m[parent] * Matrix4x4.TRS(localPos, localRot, Vector3.one)` (บังคับ Scale เป็น 1 เสมอ)
2. สร้างฟังก์ชัน **`SafeMatrixRotation(mat)`** ที่ดึงคอลัมน์ Forward และ Up มาสร้าง Quaternion ด้วย `Quaternion.LookRotation` พร้อมเช็กความยาวเวกเตอร์และ `NaN` guard ก่อนเสมอ (ถ้าพังให้ fallback เป็น `Quaternion.identity`)
3. ข้ามกระดูกที่ `lossyScale.sqrMagnitude < 1e-4` เวลาคำนวณอัตราขยายขนาดตัว (`grow`)

---

## 5. สรุปตารางเช็กเร็ว (Cheat Sheet)

| ข้อมูล | Unity $\rightarrow$ Delirium NM | Delirium NM $\rightarrow$ Unity |
|---|---|---|
| Position / Velocity / Impulse | `(v.x, v.z, v.y)` | `(f[0], f[2], f[1])` |
| Quaternion | `(-q.x, -q.z, -q.y, q.w)` | `(-f[0], -f[2], -f[1], f[3])` |
| Angular Velocity (Spin) | `(-w.x, -w.z, -w.y)` | `(-f[0], -f[2], -f[1])` |
| Triangle Indices (`det > 0`) | `(a, d, b)` | — |
| Triangle Indices (`det < 0`) | `(a, b, d)` | — |
| NM Capsule Local Axis | Local `Y` | Unity `direction = 2` (Local `Z`) |
| NM Box Half-Extents | `(hx, hy, hz)` | `BoxCollider.size = (2*hx, 2*hz, 2*hy) * scale` |

---

## 🔗 บันทึกที่เกี่ยวข้อง
- [[03 - โครงสร้างร่างกาย 21 ชิ้นและ Skeleton Mapping]] — การใช้คณิตศาสตร์นี้จัดแนว Bind-Pose และ Rig Neutralization
- [[04 - การจัดการโลกฟิสิกส์ LOD และ Engine Proxy]] — การแปลง Mesh ฉากและ Box/Capsule
- [[02 - บันทึกความทรงจำและบทเรียนแก้บั๊ก (War Stories & Lessons Learned)]] — เคส Gore Zero-Scale NaN Matrix
