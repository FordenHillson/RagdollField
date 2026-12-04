---
title: State Machine ของ Active Ragdoll
aliases:
  - Ragdoll State Machine
  - RagdollPhase
  - ActorRagdollController
  - State Machine ของ Active Ragdoll
tags:
  - state-machine
  - active-ragdoll
  - combat
  - animation-blending
  - get-up
  - death-agony
created: 2026-12-04
updated: 2026-12-04
version: 1.3.0
---

# 🔄 State Machine ของ Active Ragdoll (`ActorRagdollController`)

> [!info] บริบท
> [[00 - สารบัญหลัก (MOC)|← กลับสารบัญหลัก]] | ก่อนหน้า: [[04 - การจัดการโลกฟิสิกส์ LOD และ Engine Proxy]] | อ่านต่อ: [[02 - สูตรคำนวณแรงอาวุธ (Weapon Force Normalizer)]]

`Core/ActorRagdollController.cs` คือสมองส่วนกลางของตัวละครแต่ละตัว จัดการวงจรชีวิตทั้งหมดตั้งแต่ตอนถูกยิงขณะยืน, ทรงตัวเซ, บาดเจ็บแยกส่วน, ล้มกลิ้ง, ยิงสวนจากพื้น, ลุกขึ้นกลับไปสู้ต่อ ไปจนถึงการตายอย่างเป็นธรรมชาติและการ Freeze ศพผ่าน **11 สถานะ (`RagdollPhase`)**

---

## 1. แผนภาพสถานะทั้ง 11 (`RagdollPhase`)

```mermaid
stateDiagram-v2
    [*] --> Animated

    Animated --> ActiveStagger : โดนยิงขณะยืน (Alive)
    Animated --> ActiveFallen : โดนระเบิด / รถชน / ตกที่สูง / FallOver
    Animated --> DyingStagger : โดนยิงถึงตายขณะยืน (85%, ไม่ใช่ Headshot)
    Animated --> DeadSimulating : Headshot / Critical / ระเบิดตายทันที

    ActiveStagger --> BlendingToStand : ทรงตัวได้ 1.1s (หรือ 3.5s)
    ActiveStagger --> ActiveFallen : เสียหลัก / ตกขอบ / โดนซ้ำจนล้ม
    ActiveStagger --> WoundedStanding : บาดเจ็บอก/ท้อง/แขนซ้าย/ขา 1 ข้าง
    ActiveStagger --> WoundedCrawling : ขาพัง 2 ข้าง / โดนยิงล้มตอนขาหัก / ท้องพัง
    ActiveStagger --> Surrendering : แขนขวา (แขนถือปืน) พัง
    ActiveStagger --> DyingStagger : โดนยิงซ้ำถึงตายขณะยังยืน
    ActiveStagger --> DeadSimulating : Headshot / ตายทันที

    WoundedStanding --> WoundedCrawling : ล้ม / ขาอีกข้างพัง / woundedHopFell
    WoundedStanding --> Surrendering : แขนขวาพัง
    WoundedStanding --> DyingStagger : เสียเลือด/โดนยิงถึงตาย
    WoundedStanding --> DeadSimulating : Headshot / ตายทันที

    WoundedCrawling --> DeadSimulating : เสียเลือดหมด / โดนยิงตาย
    Surrendering --> DeadSimulating : เสียเลือดหมด / โดนยิงตาย

    ActiveFallen --> PhysicsGetUp : EnablePureDeliriumGetUp = true
    ActiveFallen --> Animated : HandBackToRavenfieldGetUp() (Default)
    ActiveFallen --> BlendingToStand : ตัวเองทรงตัวยืนขึ้นได้เอง
    ActiveFallen --> DeadSimulating : ตายขณะล้ม

    PhysicsGetUp --> BlendingToStand : ยืนสูงพอ + หัวตั้งตรง
    PhysicsGetUp --> ActiveFallen : โดนผลักซ้ำ / ลื่นตกขอบ

    BlendingToStand --> Animated : ครบ GetUpBlendSeconds (0.35s)

    DyingStagger --> DeadSimulating : ครบเวลา / โดนซ้ำเกิน 2 นัด / Headshot

    DeadSimulating --> DeadFrozen : นอนนิ่งบนพื้นจริงครบเงื่อนไข
    DeadFrozen --> DeadSimulating : EnableCorpseShootAndWake (ยิง/ระเบิดซ้ำ)
```

---

## 2. ตารางสรุปทั้ง 11 สถานะและสิทธิ์ควบคุม (Control Flags)

| # | `RagdollPhase` | หน้าที่หลัก | Simulating? | หยุด Movement? | หยุด Vanilla Fire? | หยุด Vanilla GetUp? |
|---:|---|---|:-:|:-:|:-:|:-:|
| 1 | `Animated` | ควบคุมโดย Ravenfield Animator ตามปกติ (`Agent == 0`) | ✗ | ✗ | ✗ | ✗ |
| 2 | `ActiveStagger` | ยืนเซรับแรงกระสุน (`bodyBalance` + `ShotTask` + `leanInDirection`) | ✓ | ✓ | ✓ | ✓ |
| 3 | `ActiveFallen` | ล้มลงพื้น (`catchFall` / `highFall` + สุ่มสู้กลับหรือดิ้นเจ็บ) | ✓ | ✓ | ✓ | ✓ |
| 4 | `PhysicsGetUp` | ลุกขึ้นด้วยฟิสิกส์ล้วน (`physicsGetUp` 2-stage / `getup.net`) | ✓ | ✓ | ✓ | ✓ |
| 5 | `BlendingToStand` | ปล่อย Agent แล้ว SmoothStep เกลี่ยท่ากลับเข้า `InstantAnimate()` | ✗ | ✓ | ✓ | ✗ |
| 6 | `WoundedStanding` | Partial Ragdoll (`nm_agent_keyframe` ช่วงล่างตาม NavMesh, ท่อนบนเป็นฟิสิกส์) | ✓ | **✗ (เดินได้)** | ✓ (ยิงผ่าน WoundedAI) | ✓ |
| 7 | `WoundedCrawling` | คลาน 1–2 ขา หรือนอนกุมท้อง (`woundedCrawl` / `woundedClutch onGround=1`) | ✓ | ✓ | ✓ (ยิงผ่าน WoundedAI) | ✓ |
| 8 | `Surrendering` | แขนขวาพัง ทิ้งปืน ยกมือ/กุมแขน คุกเข่าเมื่อเสียเลือด (`actor.isIgnored = true`) | ✓ | ✓ | ✓ | ✓ |
| 9 | `DyingStagger` | โดนยิงถึงตายขณะยืน แต่ยังเซยันกำแพง กุมแผล เลือดพุ่ง ก่อนทรุด | ✓ | ✓ | ✓ | ✓ |
| 10 | `DeadSimulating` | ทรุดตัวตาย 2 จังหวะ + `DeathAgony` (ถ้าสุ่มได้) รอสงบนิ่งบนพื้น | ✓ | — | — | — |
| 11 | `DeadFrozen` | คืน Native Agent/World แต่คง Unity Collider ในท่าสุดท้าย (ปลุกได้) | ✗ | — | — | — |

---

## 3. กลไกสำคัญของแต่ละช่วงชีวิต

### A. Entry Blend & Arm Follow (ลบรอยต่อ 1 เฟรมตอนเปลี่ยนจากถือปืนเป็น Ragdoll)
> [!tip] ปัญหาคลาสสิกของ Active Ragdoll
> ถ้าตัดเข้าฟิสิกส์ทันทีใน 1 เฟรม แขนที่ถือไรเฟิลอยู่จะ "ดีดวาร์ป" ออกทันทีดูแข็งทื่อ

วิธีแก้ใน `CaptureEntryPoseSnapshot`:
- **Dual-Layer Entry Blend (`EntryBlendSeconds = 0.16s`):**
  - ลำตัว/สะโพก (Core): ใช้กราฟ Ease-out $k_{\text{core}} = 1 - (1 - t)^2$ เสร็จเร็วภายใน `62%` ของเวลา เพื่อให้แรงกระแทกเห็นชัดทันที
  - แขนและหัว (NM Parts `11..20`): ใช้ `SmoothStep` ตลอด `0.16s` เพื่อค่อยๆ ลอกแขนออกจากท่าประทับปืน
- **Upper-Arm Follow:** ส่งท่าตั้งต้นเข้า `nm_agent_set_incoming_transforms` + `nm_agent_follow(Agent, "ua", 0.72f)` แล้วค่อยๆ ลดน้ำหนักลงเหลือ `0` ใน `0.26s` → แขนจะค่อยๆ ละจากปืนมากุมแผลอย่างนุ่มนวล ขณะที่ปืนยังตามมือขวาไม่ลอยค้างกลางอากาศ!
- **ตอนตาย:** ใช้ Anti-Pop Blend สั้นๆ แค่ `min(EntryBlendSeconds, 0.07s)`

### B. Standing Stagger (`ActiveStagger`) & การทรงตัว
- ฝั่ง Delirium `shottask.rs` แบ่งปฏิกิริยาตามค่า `nmHealth`:
  - `>= 100`: ยังยืนสู้แรง (`stayUpright` + `reachForWound` + ก้าวเท้าประคองตัว)
  - `50..99`: `shotRelax` + `catchFall` (ล้มลงทั้งที่ยังไม่ตาย)
  - `< 50`: ท่าตาย
- เมื่อโดนยิงซ้ำภายใน `0.70s` (`0.75s` แบบ Locational):
  - นับ `consecutiveAliveHits` เพิ่มแรงเอน `leanAmount` ขึ้นครั้งละ `+9%` (จำกัด `[0.28, 0.72]`)
  - ลดความแข็งของ `stayUpright.stiffness` ด้วย `uprightFatigue = Lerp(1.0, 0.35, (hits-1)/3)`
- **ทริกสำคัญ `0.04s`:** ต้องสั่ง `leanInDirection` ซ้ำที่ `staggerElapsed >= 0.04s` เพราะใน Tick แรกที่ `shot` ทำงาน `nm.rs` จะเคลียร์ `self.lean` ทิ้ง!
- **Ledge/Drop Safety:** เช็กพื้นตรงใต้สะโพกจริง (`CheckLivePelvisFloorSupport(1.60 * scale)`) ถ้าไม่มีพื้นหรือ `lastComVel.y < -1.35 m/s` จะตัดเข้า `ActiveFallen` + `nm_agent_task_high_fall` ทันที (ไม่ฝืนยืนกลางอากาศ!)

### C. การส่งต่อคืนท่าลุก (`ActiveFallen` $\rightarrow$ Get-Up)
ก่อนลุกได้ต้องผ่านเงื่อนไข **`restingOnFloor`** (`-0.25 <= hipH/scale <= 0.62`, `|vy| < 0.38`) และอยู่นิ่งครบ `LyingStillBeforeGetUp` (`0.8s`) หรือครบ `MaxFallenBeforeGetUp` (`3.0s`):

1. **โหมดมาตรฐาน (`EnablePureDeliriumGetUp = false`) $\rightarrow$ `HandBackToRavenfieldGetUp()`:**
   - ถามทิศการนอนจาก Rust ผ่าน `nm_agent_get_lying` (`faceUp`, ทิศหัว)
   - หาจุดยืนที่ปลอดภัยด้วย `FindSafeStandPosition` (ใช้ `RavenfieldGroundMask = 2232321` และไม่ดึงบอทที่ตกหน้าผากลับขึ้นมา)
   - ปล่อย Native Agent ตั้งพารามิเตอร์ `AnimParRagdolled = true`, `AnimParOnBack = faceUp` แล้วเรียก `Actor.GetUp()` ของเกมผ่าน Reflection → ท่าลุกหงาย/คว่ำตรงกับท่านอนจริง 100%!
   - ปิดกั้นไม่ให้บอทยิงทันที (`postRecoveryFireBlock = 1.45s`) เพื่อให้ยกปืนประทับบ่าให้เห็นก่อน
2. **โหมดทดลอง (`EnablePureDeliriumGetUp = true`) $\rightarrow$ `StartPureDeliriumGetUp()`:**
   - สั่ง `physicsGetUp` ให้พลิกตัวจากหงายเป็นคว่ำแล้วดันมือลุกขึ้นด้วยฟิสิกส์ล้วน จน `hipHeight in [0.76, 1.35]*scale` และ `headAboveHips >= 0.44*scale` จึงค่อย `BlendingToStand`

> [!note] Ledge-Hang Unsnag
> ถ้าบอทตกค้างห้อยอยู่ขอบตึก (`!hasFloorNear` และ `|v| < 0.60` นาน `0.55s`) ระบบจะสั่ง `bodyRelax relaxation=80 damping=0.35 holdPose=false` เพื่อให้แรงโน้มถ่วงดึงหลุดลงไปตามธรรมชาติ

### D. `DyingStagger`, Headshot Knee-Buckle และ `DeathAgony`
- **Headshot / Critical Instant Kill (`StartHeadshotKneeBuckleCollapse`):**
  - สั่ง `bodyRelax` แยกโซนทันที (`lb: 99`, `un: 99`, `ub: 95`, `holdPose=true` เพื่อ **ไม่ให้เด้งเป็นท่า A-Pose!**) + ใส่แรงเฉือนลงที่สะโพก `14 Ns` (`0.45*flat + 0.89*down`) ให้เข่าทรุดพับลงตรงๆ ใต้น้ำหนักตัว
- **Standing Fatal Hit (`DyingStagger` — โอกาส `85%`):**
  - เดินเซก่อนตาย `1.2–2.8s` (โดนขาสั้นลง `*0.65`) โดยยังเปิด `nm_agent_set_dead(0)` และ `balancerCollisionsReaction` ไว้ เพื่อให้เอามือกุมแผล พิงกำแพง เลือดพุ่ง (`dyingBleedEndTime = dur + 1.4s`) หรือฮึดยิงสวนเฮือกสุดท้าย (42%)
  - ที่ `45%` ของเวลาจะปลด `stayUpright` และเริ่ม `shotRelax`
  - ถ้ายิงซ้ำโดนหัว หรือยิงซ้ำครบ `2` นัด จะตัดเข้า `DeadSimulating` ทันที!
- **Two-Stage Natural Collapse:**
  - Stage 1 (`0..0.25–0.32s`): ผ่อนกล้ามเนื้อขา/คอก่อน (`lb: 97`, `un: 95`, `ub: 88`, `holdPose=true`)
  - Stage 2 (`GoFullyLimp`): ผ่อนทั้งตัว `relaxation=99`, ตั้ง `nm_agent_set_dead(1)`, ปิด env reactions
- **Death Agony (โอกาส `55%` เมื่อตายโดยไม่ใช่ Headshot/ระเบิด):**
  - เริ่มเมื่อศพแตะพื้นแล้ว (`deadElapsed >= 0.35s`) ยิงเป็นคลื่น 2 จังหวะ (ที่ `0%` และ `55%` ของเวลา `1.6–3.0s`) สุ่ม 3 สไตล์:
    1. **Style 0 — Gentle Writhe:** `bodyWrithe` ทั้งตัว (`mask=fb, rollOverFlag=false`) ขยับหายใจเฮือกสุดท้าย
    2. **Style 1 — Foetal Curl:** `bodyFoetal` งอเข่าห่อตัวเล็กน้อยแบบอสมมาตร (`asymmetry ∈ [-0.55, 0.55]`)
    3. **Style 2 — Upper-Body Reach:** `bodyWrithe` เฉพาะท่อนบน (`mask=ub`) ขาหนักนิ่ง แขนเอื้อมแผ่วๆ
  - **Double-Tap Finish:** ถ้ายิงซ้ำหลัง `0.35s` จะตัด `DeathAgony` จบทันที!

### E. กฎเหล็กการ Freeze ศพ (`DeadSimulating` $\rightarrow$ `DeadFrozen`)
> [!warning] บทเรียนจากบั๊ก v1.2.1 (ศพแข็งกลางอากาศ)
> ห้ามเชื่อแค่ความเร็วต่ำ (`|v| < 0.22`) เพราะศพที่พิงกำแพงหรือค้างขอบบันไดก็มีความเร็วเป็น 0!

เงื่อนไขที่ต้องผ่านครบทุกข้อก่อน `FreezeDeadCorpse()`:
1. ตรวจความสูงพื้นใต้ตัวจริงด้วย `SampleFloorHeightBelow` (`normal.y >= 0.55`, ไม่นับกำแพง)
2. `onGroundOrLow`: ทั้งสะโพก (`-0.25 < hipsH/scale < 0.46`) **และ** หัว (`headH/scale < 0.65`) ต้องอยู่ติดพื้น + มีจุดสัมผัส (`hasContact`) + `|vy| < 0.18`
3. **Anti-Propping Nudge:** ถ้ายังไม่นอนราบแต่ความเร็วนิ่งหลัง `0.40s` จะผลักอกเบาๆ `22 Ns` ให้ล้มลงจากกำแพง
4. **Airborne Safety Fallback:** ถ้าเลย `hardFreezeLimit + 4.0s` (~12s+) แล้วยังลอย/ค้างอยู่ ห้าม Freeze เด็ดขาด ให้เรียก **`ReleaseDeadToVanillaPhysics()`** ปล่อยให้ Unity PhysX ดึงร่วงลงพื้นแทน!

---

## 🔗 บันทึกที่เกี่ยวข้อง
- [[02 - สูตรคำนวณแรงอาวุธ (Weapon Force Normalizer)]] — แรงกระสุนที่ขับเคลื่อน `ActiveStagger` และ `DyingStagger`
- [[03 - ระบบบาดเจ็บแยกส่วน (Locational Health & Wounds)]] — ตัวกำหนดการเปลี่ยนสู่ `WoundedStanding` / `WoundedCrawling` / `Surrendering`
- [[04 - พฤติกรรมต่อสู้ขณะบาดเจ็บ (Wounded Combat & AI)]] — รายละเอียดการฮึดสู้ ปืนลั่น และยิงจากพื้น
- [[02 - บันทึกความทรงจำและบทเรียนแก้บั๊ก (War Stories & Lessons Learned)]] — เรื่องราวศพแข็งกลางอากาศและลุกแล้วลอย
