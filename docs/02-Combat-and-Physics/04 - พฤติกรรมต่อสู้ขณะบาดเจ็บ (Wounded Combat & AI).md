---
title: พฤติกรรมต่อสู้ขณะบาดเจ็บ (Wounded Combat & AI)
aliases:
  - Wounded Combat
  - WoundedCombatController
  - Defiant Fight-Back
  - Blind-Fire
  - พฤติกรรมต่อสู้ขณะบาดเจ็บ
tags:
  - ai
  - wounded-combat
  - aiming
  - pointArm
  - breathing
  - immersion
created: 2026-12-04
updated: 2026-12-04
version: 1.3.0
---

# 🎯 พฤติกรรมต่อสู้ขณะบาดเจ็บ (Wounded Combat & AI)

> [!info] บริบท
> [[00 - สารบัญหลัก (MOC)|← กลับสารบัญหลัก]] | ก่อนหน้า: [[03 - ระบบบาดเจ็บแยกส่วน (Locational Health & Wounds)]] | อ่านต่อ: [[01 - เบื้องหลัง Delirium Physics Engine (Rust)]]

`Core/WoundedCombatController.cs` (ทำงานคู่กับ `ActorRagdollController.cs` และ `extras_wounded.rs` ฝั่ง Rust) คือระบบที่ทำให้บอทใน Ravenfield ดูมี "สัญชาตญาณเอาชีวิตรอด" — ตั้งแต่การกัดฟันยิงสวนขณะเซ, นอนดันอกเล็งปืนพกจากพื้น, อาการปืนลั่นตอนตกใจ, หายใจหอบ ไปจนถึงการทิ้งปืนยอมจำนน

---

## 1. การเคลื่อนที่ การหาที่กำบัง และการสลับปืนพก

### ความเร็วเคลื่อนที่เมื่อบาดเจ็บขณะยืน (`WoundedStanding`)
คูณเพิ่มด้วย `Lerp(1.0, 0.55, Weakness01)` (จำกัดต่ำสุด `0.22`):
- `ArmOffhandDisabled` (แขนซ้ายพัง): **`0.90x`**
- `StomachHurt` (เจ็บท้อง): **`0.62x`**
- `ChestHurt` (เจ็บอก): **`0.58x`**
- `HoppingOneLeg` (กระโดดขาเดียว): **`0.46x`** (พร้อมจังหวะเด้งสะโพกแบบ Cosine `hopY = 0.055 * (0.5 - 0.5 * cos(phase))`)

### การหาที่กำบัง (`TickCoverSeeking`)
- ทำงานทุก `1.8 s`: เรียก `AiActorController.FindCoverAwayFrom(threat)` $\rightarrow$ Fallback `FindCover()` $\rightarrow$ Fallback เดินถอยห่างจากศัตรู `8 m`
- ตอนคลาน (`WoundedCrawling`): ใช้ `ResolveCrawlWaypoint` (ดึง Waypoint ปัจจุบันของ AI หรือถอยห่างศัตรู `6 m`) แล้วส่งเวกเตอร์ทิศทางไปอัปเดต `woundedCrawl` ฝั่ง Rust แบบ Live ทุกเฟรม

### การสลับเป็นปืนพกมือเดียว (`EnsureOneHandedWeaponReady`)
เมื่อแขนซ้ายพัง, เจ็บท้อง, หรือขาหัก และในมือยังถืออาวุธประชิด/อาวุธหนัก/กระสุนหมด ระบบจะสลับไป Slot 1 (ปืนพก/Sidearm) ที่ยังมีกระสุนอัตโนมัติ เพื่อให้เล็งยิงมือเดียวด้วย `pointArm` ได้สมจริง

### การยอมจำนน (`Surrendering`)
เมื่อแขนขวา (แขนยิงปืน) พัง:
- เรียก `Actor.DropWeapon(slot)` ทิ้งปืนลงพื้น
- ตั้ง `actor.isIgnored = true` (ถ้าเปิด `EnableSurrenderAiIgnore`) เพื่อไม่ให้บอทฝ่ายตรงข้ามรุมยิงซ้ำคนยอมจำนน
- รันพฤติกรรม `surrender` ฝั่ง Rust ให้มือซ้ายเอื้อมมากุมแขนขวาที่ห้อยและค่อยๆ คุกเข่าลงตาม `SurrenderKneel01`

---

## 2. การฮึดสู้ขณะเซ (`Defiant Fight-Back` — เพิ่มใน v1.3.0)

เมื่อบอทยืนรับกระสุนนัดแรกและแขนขวายังดี + มีปืน + ไม่ได้ติด Blind-Fire จะสุ่มโหมด **"ฮึดสู้"**:
- **โอกาสติด:**
  - กระสุนปกติ: **`65%`** ถ้าสุ่มได้สไตล์ `0` (`DefiantFightBack`) หรือ `4` (`GritBrace`), นอกนั้น `45%`
  - กระสุน Locational: **`72%`** (สไตล์ `0`/`4`), นอกนั้น `48%`
  - `DyingStagger` Last-Stand: **`42%`** (ยืดเวลาเซก่อนตายเป็น `>= 2.3 s`)
- **กลไกฟิสิกส์ (C# ↔ Rust):**
  - ส่ง `shot.noReachRight = 1`, `shot.useHeadLook = 1` และ `spinePainMultiplier = -Random(0.55..1.05)` (แอ่นอกต้านแรงไม่ก้มหน้า)
  - ฝั่ง Rust (`nmshot.rs`) จะปล่อยมือขวาให้เป็นอิสระสำหรับเล็งปืนด้วย `pointArm` + ล็อกสายตา `headLook` ไปที่ผู้ยิง ส่วนมือซ้ายยังกุมแผลไว้ตามปกติ!

---

## 3. การเล็งยิงจากพื้นพร้อม "การตรวจสอบมุมแขนจริง" (Visible Downed Aiming)

> [!important] ปัญหาที่แก้ขาดใน v1.3.0
> ก่อนหน้านี้บอทที่ล้มบางครั้งยิงกระสุนพุ่งออกจากลำตัวทั้งที่แขนยังกางนอนราบอยู่กับพื้น ทำให้ผู้เล่นรู้สึก "โดนยิงจากอากาศ"

ระบบใหม่ใน `WoundedCombatController` บังคับให้ **แขนกายภาพต้องยกขึ้นและชี้ไปหาเป้าหมายจริงก่อนจึงจะเหนี่ยวไกได้**:

```mermaid
flowchart TD
    A["ล้มนิ่งบนพื้น (ActiveFallen / WoundedCrawling)\nสุ่ม DownedFightBack (50%)"]
    B["Phase 1: Prop-Up Windup (1.05–1.40s)\nรอ 0.22s ให้ท่อนบนดันอกพ้นพื้นก่อนเริ่ม pointArm"]
    C["Phase 2: Drive pointArm (มือขวา, รีเฟรชทุก 0.08s)\nSmoothStep stiffness 4.8 → 7.0..9.2\nเพิ่มการส่าย (Wander) + ออฟเซ็ตมึนงง"]
    D{"Phase 3: ตรวจกายภาพจริง\n1. มุมต้นแขน (18→20) ≤ 28°\n2. มุมปลายแขน (19→20) ≤ 34°\n3. อกสูงจากพื้น ≥ 0.28m\n4. มือสูงจากพื้น ≥ 0.25m"}
    E["ถือแนวเล็งนิ่งต่อเนื่อง 0.28s\n(ยืน: 0.18s) — ถ้าหลุดลดตัวนับ 2.5x"]
    F["ยิงชุดกระสุน (1–2 semi / 3–5 auto)\nผสมทิศเป้าหมาย 45% + ทิศแขนจริง 55%\n+ แรงถีบ Recoil เข้า Part 20"]
    G["ถ้าติดขัดจัดแนวไม่ได้เกิน windup+1.85s\n→ ยกเลิกชุดยิงอย่างสะอาด"]

    A --> B --> C --> D
    D -- ผ่าน --> E --> F
    D -- ไม่ผ่าน --> G
```

### รายละเอียดการปรับแต่งภาพและวิถีกระสุน
- **Weapon Tracking & Barrel Polish (`ApplyPoseLateUpdate`):** ย้าย `WeaponParent` ไปติดกับกระดูกมือขวาของ Ragdoll (`RightHand`) ด้วย Offset ท่าจับเดิม และในช่วงเล็ง (`VisualAimWeight01 > 0.01`) จะค่อยๆ บิดลำกล้องปืนเข้าหา `CurrentAimTarget` โดยจำกัดมุมข้อมือไว้ที่ **`<= 48°`** เพื่อไม่ให้ข้อมือหักผิดธรรมชาติ
- **Disoriented Burst Bias:** บอทที่นอนบาดเจ็บจะสุ่มความคลาดเคลื่อนประจำชุดยิง (Yaw `±6.5..15°`, Pitch `-4.5..9.5°` เพิ่มตามความอ่อนแรง) + ส่ายทุกนัด + แรงดีดเงย (`+2.4°` auto / `+3.2°` semi) พร้อมแรง Recoil จริงเข้าที่มือขวา NM Part 20 (`4.8 / 7.8 N·s`)
- **จังหวะการคลานสลับยิง (`WoundedCrawling`):** คลานหนี `1.05–2.7 s` สลับกับหยุดดันอกยิงเป็นชุด `1–2` หรือ `3–5` นัด

---

## 4. อาการตกใจปืนลั่น (`Startled Reflex Blind-Fire`)

- **เงื่อนไข:** `EnableBlindFire = true`, โอกาส **`18%`** (หรือ `45%` ตอนเข้า `DyingStagger`), ยิงสะดุ้ง `1–2` นัดภายใน `0.75 s` ด้วยความกระจาย `38°`
- **Defer Weapon Drop:** ใช้ `Patch_Actor_DropWeapon` ชะลอการปล่อยปืนตอนตายกะทันหัน เพื่อให้ปืนยังติดมือขวาขณะนิ้วกระตุกเหนี่ยวไก (`0.02..0.09 s` หลังโดนยิง) พร้อมแรงถีบมือ `5.5 / 8.5 N·s`
- **Safety Deflection (กฎสำคัญทาง Game Feel!):** ถ้าทิศกระสุนลั่นสุ่มไปเข้าใกล้ผู้เล่นหรือ `LastAttacker` น้อยกว่า **`58°`** ระบบจะเบี่ยงวิถีออกด้านข้างและขึ้นฟ้าอัตโนมัติ เพื่อให้ชัดเจนว่าเป็น "ปืนลั่นเพราะตกใจ" ไม่ใช่บอทแอบเล็งยิงโกงตอนตาย!

---

## 5. การหายใจของหน้าอกขณะนอนบาดเจ็บ (`UpdateAndApplyBreathing`)

- เก็บ `localScale` ตั้งต้นของ NM Part `9` (`Chest`) และ `10` (`UpperChest`)
- ทำงานขณะยังมีชีวิตและนอนบนพื้น (`ActiveFallen`, `WoundedCrawling`, `SurrenderingGround`) ที่ความถี่ **`0.36..0.50 Hz`** และเร่งขึ้นถึง **`0.72 Hz`** เมื่อเสียเลือดหนัก; ในช่วง `DeathAgony` จะค่อยๆ ช้าลงจาก `0.42` $\rightarrow$ `0.18 Hz` แล้วหยุดนิ่งเมื่อตายสนิท
- ใช้กราฟคลื่นหายใจแบบไม่สมมาตร (สูดเข้าชัด ผ่อนออกยาว):
  $$\text{wave} = \left(\frac{1 - \cos(\phi)}{2}\right)^{1.35}$$
  $$\text{amp} = 0.028 \cdot \text{Intensity} \cdot (1.2\text{ ถ้าเลือดออก}) \cdot w \cdot \text{wave}$$
  แล้วขยาย `localScale` ของอกเป็น $(1 + \text{amp},\; 1 + 0.35\,\text{amp},\; 1 + \text{amp})$

---

## 🔗 บันทึกที่เกี่ยวข้อง
- [[02 - ส่วนต่อขยาย Rust เพื่อ RagdollField]] — พฤติกรรม `woundedCrawl`, `woundedHop`, `woundedClutch` และ `surrender` ที่รับคำสั่งจาก `WoundedCombatController`
- [[01 - State Machine ของ Active Ragdoll]] — จังหวะเปลี่ยนผ่านระหว่าง `ActiveFallen`, `WoundedCrawling` และ Get-Up
- [[01 - ไทม์ไลน์พัฒนาการ (Evolution v1.0 - v1.3)]] — การพัฒนาฟีเจอร์นี้ใน v1.2 และ v1.3
