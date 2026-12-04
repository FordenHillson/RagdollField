---
title: ระบบบาดเจ็บแยกส่วน (Locational Health & Wounds)
aliases:
  - Locational Health
  - BodyHealthState
  - ระบบบาดเจ็บแยกส่วน
  - Wounded Posture Styles
tags:
  - locational-damage
  - health-system
  - bleedout
  - posture-variety
  - combat
created: 2026-12-04
updated: 2026-12-04
version: 1.3.0
---

# 🩸 ระบบบาดเจ็บแยกส่วน (Locational Health & Wounds)

> [!info] บริบท
> [[00 - สารบัญหลัก (MOC)|← กลับสารบัญหลัก]] | ก่อนหน้า: [[02 - สูตรคำนวณแรงอาวุธ (Weapon Force Normalizer)]] | อ่านต่อ: [[04 - พฤติกรรมต่อสู้ขณะบาดเจ็บ (Wounded Combat & AI)]]

`Core/BodyHealthState.cs` เปลี่ยนระบบ HP แท่งเดียวของ Ravenfield ให้กลายเป็น **ระบบบาดเจ็บเชิงกายวิภาค 8 โซน** ที่มีผลต่อทั้งฟิสิกส์ร่างกาย (เดินกะเผลก, คลาน, กุมแผล, ทิ้งปืนยอมจำนน), การเสียเลือดทั่วแผนที่ และบุคลิกท่าเจ็บที่หลากหลาย

---

## 1. โซนร่างกายทั้ง 8 โซน (`BodyZone`) และผลกระทบ

ค่า HP ของแต่ละโซนจะปรับสเกลตาม `MaxScale = clamp(actor.maxHealth / 100, 0.25, 10)` เพื่อรองรับทั้งบอทปกติ (100 HP) และบอส/ทหารเกราะหนาจาก Workshop

| โซน (`BodyZone`) | NM Parts | HP Ratio (เริ่มต้น) | เมื่อบาดเจ็บ (Damaged) | เมื่อพัง (Ruined) | อัตราเสียเลือด (`/s` จาก 100) |
|---|---|---:|---|---|---:|
| **`Head`** | `11, 12` (หรือ `isCritical`) | `1 HP` | — | ตายทันที (`DeadHeadshot` — เข่าทรุด) | — |
| **`ChestLeft` (หัวใจ)** | `10` (ซีกซ้ายจริง: `sideDot < -0.025`, `upDot ∈ (-0.14, 0.20)`) | สะสม `15 × MaxScale` | — | ถึงตาย (`DyingHeart` $\rightarrow$ `DyingStagger`) | `10.0 /s` |
| **`ChestOther`** | `9, 10` | `0.60` (ขั้นต่ำ 15) | `ChestHurt` (เดินกุมอก/ฮึดสู้) | ถึงตาย (`DyingChest` $\rightarrow$ `DyingStagger`) | `10.0 /s` |
| **`Stomach`** | `0, 7, 8` | `0.55` (ขั้นต่ำ 15) | `StomachHurt` (เดินกุมท้อง ช้าลง) | `FallenStomachClutch` (ล้มนอนกุมท้อง) | `9.5 /s` |
| **`LeftArm`** | `13..16` | `0.40` (ขั้นต่ำ 12) | — | `ArmOffhandDisabled` (`injury ul 0.94`, แขนซ้ายห้อย ใช้มือเดียว) | `5.5 /s` |
| **`RightArm`** | `17..20` | `0.40` (ขั้นต่ำ 12) | — | `Surrendering` / `SurrenderingGround` (`injury ur 0.94`, ทิ้งปืน) | `5.5 /s` |
| **`LeftLeg` / `RightLeg`** | `1..3` / `4..6` | `0.45` (ขั้นต่ำ 15) | — | พัง 1 ข้าง $\rightarrow$ `HoppingOneLeg` (หรือ `CrawlingOneLeg` ถ้าแรงยิงสูง)<br>พัง 2 ข้าง $\rightarrow$ `CrawlingTwoLegs` | `6.0 /s` |

### กฎการล้มเมื่อขาหัก 1 ข้าง (`HoppingOneLeg` vs `CrawlingOneLeg`)
- ตอนขาพังครั้งแรก: ถ้า `power01 >= 0.68` หรือ `impulse >= 48 N·s` $\rightarrow$ ล้มลงคลานเลย (`CrawlingOneLeg`) มิฉะนั้นจะกระโดดขาเดียว (`HoppingOneLeg`)
- ตอนกำลังกระโดดขาเดียว: ถ้าโดนยิงซ้ำแรง `power01 >= 0.45` หรือ `impulse >= 34 N·s` หรือ Rust ส่ง Feedback `woundedHopFell` $\rightarrow$ เปลี่ยนเป็น `CrawlingOneLeg`

### การทำงานร่วมกับ `Actor.Damage` (Harmony Prefix)
- เพื่อให้บอทไม่ตายก่อนเห็นอาการบาดเจ็บแยกส่วน `Patch_Actor_Damage.Prefix` จะ:
  - **บีบ `healthDamage`** เพื่อรักษาระดับ `actor.health >= 5` และตั้ง `balanceDamage = 0`, `isCriticalHit = false` สำหรับแผลแขน/ขา/ท้องที่ยังไม่ถึงตาย
  - **เพิ่ม `healthDamage`** ให้เพียงพอเมื่อโดนหัวใจ/อกพัง/หัว เพื่อให้เกมบันทึกการตายและให้เครดิตคิลถูกต้อง

---

## 2. ระบบเลือด (`Blood Pool`), ความอ่อนแรง และ Medkit

### สมการการเสียเลือดและเส้นโค้งความอ่อนแรง
- ตัวละครทุกคนเริ่มด้วย `Blood = 100.0`
- อัตราเสียเลือดรวม `TotalBleedRate` = ผลรวมอัตราของทุกโซนที่พัง
- ยิงซ้ำโซนที่พังแล้วจะลด `Blood` โดยตรง (`-0.35 * dmg` ที่ท้อง, `-0.25 * dmg` ที่แขนขา)
- **Bleeding Finish-Off (กันบอทอึดผิดปกติ — เพิ่มใน v1.2):** เมื่อกำลังเสียเลือดอยู่ ถ้าโดนยิงซ้ำครบ `BleedingFinishThreshold = Random(2..3)` นัด (Debounce `0.06s`) จะลด `Blood = 0` ตายทันที!

เส้นโค้ง **`Weakness01`** (เริ่มอ่อนแรงเมื่อเลือดต่ำกว่า 35%) และ **`SurrenderKneel01`** (เริ่มคุกเข่าเมื่อเลือดต่ำกว่า 60%):

$$\text{Weakness01} = \text{clamp}_{[0,1]}\!\left(\frac{35 - \text{Blood}}{35}\right)$$

$$\text{SurrenderKneel01} = \text{clamp}_{[0,1]}\!\left(\frac{60 - \text{Blood}}{48}\right)$$

ผลกระทบของ `Weakness01`:
1. ลดความแข็งแรงกล้ามเนื้อ Delirium: `MuscleStrength * (1 - 0.55 * Weakness01)`
2. ลดความเร็วเดิน/กะเผลก: `speed * Lerp(1.0, 0.55, Weakness01)`
3. เพิ่มความส่ายของปืนตอนยิงสวน (`WoundedSpreadMultiplier`)
4. เร่งอัตราการหายใจหอบตอนนอนพื้น (`0.36..0.50` $\rightarrow$ `0.72 Hz`)

### การรักษาด้วย Medkit (`Actor.ResupplyHealth` $\rightarrow$ `OnHealed`)
เมื่อเปิด `EnableMedkitStopBleed = true`:
- หยุดการเสียเลือดทันที (`TotalBleedRate = 0`, `BleedingStoppedByMedkit = true`)
- รีเซ็ตตัวนับ `BleedingFollowUpHits`
- เติม `Blood += max(0.6 * heal, 35)`
- รักษาอาการบาดเจ็บระดับ `Damaged` ของอก/ท้องให้หายเมื่อ HP โซนฟื้นถึง `>= 85%`

### Active Wound Bleeding VFX (หยดเลือดตามจุดแผลจริง)
เก็บจุดแผลในพิกัด Local ของกระดูกได้สูงสุด 4 จุด (`ActiveWound` ผ่าน `nm_agent_part_local_point`) แล้วปล่อยเอฟเฟกต์เลือดผ่าน `DecalManager.CreateBloodDrop` และ `EmitBloodEffect` เป็นจังหวะตามความแรงของเลือดออก:
$$\Delta t_{\text{pulse}} = \text{Lerp}\!\left(0.45\text{ s},\; 0.16\text{ s},\; \text{clamp}_{[0,1]}\!\left(\frac{\text{TotalBleedRate}}{12}\right)\right) \times \text{Random}(0.8,\; 1.25)$$

---

## 3. ความหลากหลายของท่าทางบาดเจ็บ (`WoundedPostureStyle` — v1.3.0)

> [!tip] ทำไมต้องมี 5 สไตล์?
> ในเวอร์ชันแรกๆ บอทที่โดนยิงลำตัวทุกตัวจะก้มหน้างอตัวไปข้างหน้าเหมือนกันหมด ทำให้ดูซ้ำซาก ใน v1.3.0 จึงเพิ่มการสุ่มบุคลิก 5 สไตล์ (พร้อม Anti-Repeat ไม่ให้ซ้ำกับตัวก่อนหน้า) และค่า `spinePainMultiplier` แบบมีเครื่องหมาย (+/-)

| Style ID | ชื่อสไตล์ | ค่า Hunch Bias | ลักษณะท่าทาง |
|---:|---|---:|---|
| `0` | **`DefiantFightBack`** | `[-0.45, -0.05]` | เชิดอกยืนแข็ง ต้านแรงกระสุน พร้อมฮึดสู้ยิงสวน |
| `1` | **`ShockedLeanBack`** | `[-0.90, -0.45]` | ผงะหงายหลังด้วยความตกใจ |
| `2` | **`UprightSideGuard`** | `[-0.20, 0.15]` | ยืนตรงเอียงข้างป้องแผล |
| `3` | **`StaggeredForwardClutch`** | `[0.35, 0.72]` | ก้มงอตัวกุมท้อง/อก |
| `4` | **`GritBrace`** | `[-0.10, 0.25]` | กัดฟันย่อตัวตั้งหลักแบบนักกีฬา |

### Signed Spine Pain (`RollSignedSpinePainMultiplier`)
- **โดนหน้าอก/ไหล่ด้านหน้า:** สุ่ม **55% แอ่นหลัง (`-1.15..-2.15`)**, 25% ยืนช็อก (`-0.45..0.12`), 20% งอตัวไปข้างหน้า
- **โดนท้อง:** สุ่ม 45% งอตัวกุมท้อง, 30% ยืนเอียงป้อง, 25% สะดุ้งแอ่นหลังเฮือก!
- **ค่า `WoundedSideBias` / `WoundedLocalSide`:** คำนวณจากตำแหน่งซ้าย/ขวาจริงของจุดกระสุนเทียบกับ `Actor.CenterPosition()` ทำให้เอียงตัวไปตามด้านที่ถูกยิงจริง

---

## 🔗 บันทึกที่เกี่ยวข้อง
- [[04 - พฤติกรรมต่อสู้ขณะบาดเจ็บ (Wounded Combat & AI)]] — การนำ `BodyHealthState` และ 5 สไตล์ไปขับเคลื่อน AI
- [[02 - ส่วนต่อขยาย Rust เพื่อ RagdollField]] — พฤติกรรม `woundedCrawl`, `woundedHop`, `woundedClutch`, `surrender` และ `nmshot.rs` ที่รับค่าลบของ `spinePainMultiplier`
- [[01 - Harmony Patches และกลไกเจาะเกม Ravenfield]] — `Patch_Actor_Damage` และ `Patch_Actor_ResupplyHealth`
