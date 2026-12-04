---
title: สูตรคำนวณแรงอาวุธ (Weapon Force Normalizer)
aliases:
  - Weapon Force Normalizer
  - สูตรคำนวณแรงอาวุธ
  - Soft-Knee Force Normalization
tags:
  - math
  - physics
  - weapons
  - impulse
  - combat
created: 2026-12-04
updated: 2026-12-04
version: 1.3.0
---

# 💥 สูตรคำนวณแรงอาวุธ (Weapon Force Normalizer)

> [!info] บริบท
> [[00 - สารบัญหลัก (MOC)|← กลับสารบัญหลัก]] | ก่อนหน้า: [[01 - State Machine ของ Active Ragdoll]] | อ่านต่อ: [[03 - ระบบบาดเจ็บแยกส่วน (Locational Health & Wounds)]]

Ravenfield มีปืนจาก Steam Workshop นับพันกระบอกที่ตั้งค่า `impactForce` และ `damage` ไม่เท่ากันเลย (บางกระบอกตั้งแรง `50`, บางกระบอกตั้ง `50,000` หรือปืน Minigun ยิงรัว 20 นัด/วินาที) หากส่งแรงดิบเข้า Active Ragdoll ตรงๆ บอทจะ **ปลิวทะลุแผนที่หรือหมุนติ้วเป็นลูกข่าง**

`Core/WeaponForceNormalizer.cs` + `ActorRagdollController.cs` แก้ปัญหานี้ด้วย **ระบบปรับแรง 5 ชั้น** ที่คงความแตกต่างระหว่าง ปืนพก $\rightarrow$ ไรเฟิล $\rightarrow$ ลูกซอง $\rightarrow$ สไนเปอร์ ไว้ครบถ้วนแต่ไม่เคยหลุดเพดานฟิสิกส์

---

## 1. ชั้นที่ 1: สูตร Soft-Knee Single-Shot (`NormalizeShot`)

รับค่าจาก `DamageInfo`: `rawDmg = max(healthDamage, 0)`, `rawBal = max(balanceDamage, 0)`, `rawForce = |impactForce|` (ถ้า `rawForce <= 1` จะประมาณด้วย `rawDmg * 3.2 + rawBal * 1.5`)

### ขั้นที่ 1: แปลงเป็นคะแนนไร้มิติแบบ Logarithmic (`log1p`)
ใช้ $\ln(1 + x/k)$ เพื่อบีบอัดค่าสุดโต่งของปืน Workshop ให้โตช้าลงแบบนุ่มนวล:

$$\text{dmgScore} = \ln\!\left(1 + \frac{\text{rawDmg}}{32}\right), \quad \text{balScore} = \ln\!\left(1 + \frac{\text{rawBal}}{45}\right), \quad \text{forceScore} = \ln\!\left(1 + \frac{\text{effectiveForce}}{140}\right)$$

### ขั้นที่ 2: รวมน้ำหนักพลังอาวุธ (`power`)
$$\text{power} = 0.45 \cdot \text{dmgScore} + 0.25 \cdot \text{balScore} + 0.30 \cdot \text{forceScore} + \begin{cases} 0.18 & \text{ถ้า isPiercing} \\ 0 & \text{กรณีอื่น} \end{cases}$$

### ขั้นที่ 3: อิ่มตัวแบบนุ่มนวลสู่ช่วง $[0, 1)$ ด้วย $\tanh$
$$t = \tanh(0.72 \cdot \text{power})$$

### ขั้นที่ 4: แปลงเป็น Impulse จริง (หน่วย $\text{N}\cdot\text{s}$)
$$\text{TotalImpulse} = \text{clamp}\!\Big(\text{Lerp}(\text{MinShotImpulse},\; \text{MaxShotImpulse},\; t) \cdot \text{ShotForceScale},\;\; 12,\;\; 1.35 \cdot \text{MaxShotImpulse}\Big)$$

ด้วยค่าเริ่มต้น `MinShotImpulse = 20`, `MaxShotImpulse = 76`, `ShotForceScale = 1.0` จะได้ย่านแรงที่เทียบเท่า Playroom พอดี:

| กลุ่มอาวุธ | ค่า $t$ (`power01`) | NM `WeaponSet` | แรง Impulse โดยประมาณ | `TaskForce` |
|---|---|---|---|---|
| **SMG** | $t < 0.25$ (ไม่ Crit) | `SMG_WEAPON` | `~26 – 32 N·s` | `~240 – 345` |
| **Pistol** | $0.25 \le t < 0.42$ | `PISTOL_WEAPON` | `~32 – 38 N·s` | `~345 – 415` |
| **Assault Rifle** | $0.42 \le t < 0.68$ | `POWERFUL_WEAPON` | `~40 – 52 N·s` | `~415 – 525` |
| **Shotgun** | $0.68 \le t < 0.84$ | `SHOTGUN` | `~58 – 68 N·s` | `~525 – 595` |
| **Sniper / Heavy** | $t \ge 0.84$ | `SNIPER_RIFLE` | `~68 – 82 N·s` | `~595 – 660` |

### สูตรอาวุธประเภทอื่น
- **Melee / Kick:** $t = \tanh\!\big(0.65 \ln(1 + \text{raw}/140)\big)$ $\rightarrow$ `55..92 N·s` (เตะ) / `32..82 N·s` (มีด/พานท้าย) จำกัด `[18, 110] N·s`
- **Explosion (ความเร็วดีด):** $t = \tanh\!\big(0.65 \ln(1 + \text{rawForce}/250)\big)$ $\rightarrow$ `7.5..13.5 m/s` จำกัด `[5, 1.25 * maxSpd]`
- **KnockOver / FallOver:** $t = \tanh\!\big(0.60 \ln(1 + \text{rawForce}/210)\big)$ $\rightarrow$ `14..72.2 N·s` จำกัด `[12, 76] N·s`

### การกรองทิศทางกระสุน (Direction Sanitization — v1.3.0)
- ปืน Mod บางตัวส่ง `DamageInfo.direction` กลับด้าน! ถ้ายิงตรงแล้วพบ `Dot(dir, shooter → hit) < -0.15` จะปฏิเสธและใช้ทิศ `shooter → hit` แทน
- บีบความชันแกน $Y$ แบบนุ่มนวล (`dir.y > 0.18` ดึงลงเล็กน้อย, `dir.y < -0.40` ยกขึ้นเล็กน้อย) กันตัวละครลอยเหินฟ้าหรือมุดดิน

---

## 2. ชั้นที่ 2: การคุมปืนยิงรัว & ลูกซอง (Rapid Attenuation + Burst Budget)

- **ShotTask Batch Window (`35 ms`):** รวบเฉพาะเม็ดลูกซองที่โดนเฟรมเดียวกันให้ส่งเป็น `ShotTask` เดียว ส่วนปืนกล SMG/AR ที่ห่างกันเกิน `35 ms` ทุกนัดจะเรียก `ShotTask::next_hit` ใหม่ให้เห็นแรงกระตุกทุกนัด (Rapid-Shot Parity!)
- **Rapid-Fire Attenuation:** ถ้านัดติดกันห่างน้อยกว่า `0.16 s` จะลดสเกลแรงลงตาม `Lerp(0.94, 0.78, (hits-1)/6)`
- **Sliding Burst Budget (`ConsumeBurstBudget`):**
  - มีถังงบแรงสูงสุด `MaxBurstImpulse = 380 N·s` ที่ค่อยๆ คืนงบด้วยอัตรา `cap / 0.18 s` ต่อวินาที
  - เมื่อยิงรัวเกินงบ จะไม่ตัดเหลือ 0 แต่จ่ายแรงขั้นต่ำแบบ Soft-Knee `max(remaining, min(desired * 0.55, 28 N·s))` เพื่อให้ปืนกลยังคงผลักศพได้แต่ไม่ระเบิดฟิสิกส์

---

## 3. ชั้นที่ 3: แก้แรงบิดผี (Anti-Phantom Lever-Arm Torque)

> [!danger] บั๊กแรงบิดมหัศจรรย์ใน v1.2 → แก้ขาดใน v1.3
> Hitbox ของ Unity อาจอยู่ห่างจากตำแหน่งชิ้นส่วนจริงใน Delirium เล็กน้อย หากส่ง `hitPoint` ดิบเข้าไป คำนวณทอร์ก $\boldsymbol{\tau} = \mathbf{r} \times \mathbf{J}$ แขนคาน $\mathbf{r}$ ที่ยาวเกินจริงจะดีดตัวละครหมุนติ้วกลางอากาศ!

วิธีแก้ใน `ClampPointToLivePart`:
- บีบ `hitPoint` ให้กลับมาอยู่บนผิวแคปซูลจริงของชิ้นส่วน Delirium (`maxRadius = 0.13*scale` สำหรับลำตัว, `0.085*scale` สำหรับแขนขา)
- ล็อกค่า `shot.shockSpinMin = 12`, `shockSpinMax = 36`, และ `shockSpinLiftForceMult = 0` เพื่อไม่ให้แรงปั่นยกตัวลอยจากพื้น

---

## 4. ชั้นที่ 4: เบรกแรงวิ่งสวนกระสุน (`BrakeCounterRunningVelocity`)

เวลาบอทกำลังวิ่งพุ่งเข้าใส่ผู้เล่น (`alongBullet < -1.10 m/s`) แล้วโดนยิงด้วยปืนแรง (`power01 >= 0.22`):
- ถ้าใส่แรงแค่จุดเดียว บอทอาจวิ่งทะลุกระสุนต่อหรือหน้าทิ่มแปลกๆ
- ระบบจึงใส่แรงเบรกศูนย์กลาง `min((-alongBullet) * Lerp(0.22, 0.55, power01) * 24, 28 N·s)` แบ่ง **`55%` ที่สะโพก (`Part 0`) + `45%` ที่อก (`Part 10`)** โดยไม่เตะเท้าที่เหยียบพื้นอยู่ $\rightarrow$ หยุดโมเมนตัมการวิ่งอย่างเป็นธรรมชาติ!

---

## 5. ชั้นที่ 5: การกระจายแรงตามโซนร่างกาย (`ApplyNaturalDistributedImpulse`)

```mermaid
flowchart LR
    Total["Total Impulse\n(หลัง Normalizer & Budget)"]
    Local["Local Whip Impulse\n(50–68% ที่จุดโดนยิง)\nจำกัดด้วย partMass × MaxLimbDeltaV"]
    Excess["Excess Torso Impulse\n(แรงส่วนที่เหลือ ส่งเข้าจุดศูนย์กลาง\nไม่สร้างทอร์กส่วนเกิน)"]

    Total --> Local
    Total --> Excess

    Excess -->|"โดนท่อนบน (part ≥ 9)"| Z1["55% Chest (10) + 45% Pelvis (0)"]
    Excess -->|"โดนขา (part 1..6)"| Z2["80% Pelvis (0) + 20% Spine0 (7)"]
    Excess -->|"โดนท้อง/สะโพก (0,7,8)"| Z3["65% Pelvis (0) + 35% MidSpine (9)"]
```

- **Per-Limb Velocity Cap (`MaxLimbDeltaV = 6.8 m/s`):** ชิ้นส่วนที่มวลเบาอย่างหัวหรือมือจะรับ Local Impulse ไม่เกิน `partMass * 6.8 * (0.92..0.95)` แรงที่เกินจากนั้นจะถูกผ่องถ่ายเข้าลำตัวแทน $\rightarrow$ **ไม่เกิดอาการหัวหรือแขนกระชากหลุดข้อต่อ!**
- **Velocity Saturation Cap:** เมื่อความเร็วตัวละครเริ่มสูง (`> 5.6 m/s` ตอนยืน, `> 4.4 m/s` ตอนล้ม) จะค่อยๆ ลดแรงส่งลง (`satT`) เพื่อกันตัวละครปลิวเกินจริง
- **Grounded Downward Guard:** ถ้าตัวละครนอนอยู่บนพื้น จะจำกัด `dir.y >= -0.18` เพื่อไม่ให้กระสุนอัดศพทะลุพื้นแล้วเด้งกลับขึ้นมา
- **Anatomical Stagger Deflection:** โดนแขนซ้ายเบี่ยงทิศเซ `+8..15°`, แขนขวา `-8..15°`, โดนขาเบี่ยงน้ำหนักไปทางขาข้างที่พับ `0.24`

---

## 🔗 บันทึกที่เกี่ยวข้อง
- [[01 - State Machine ของ Active Ragdoll]] — การนำผลลัพธ์จาก Normalizer ไปสั่ง `ShotTask` และ `leanInDirection`
- [[03 - ระบบบาดเจ็บแยกส่วน (Locational Health & Wounds)]] — การสุ่ม `RollSignedSpinePainMultiplier` และโซนบาดเจ็บ
- [[03 - ระบบซิงค์ 2 ทางกับ Playroom (Lockstep Sync)]] — `pistol_rig_bench.rs` ที่ใช้เทียบแรง `45 N·s` กับ Playroom
