using System;
using DeliriumRavenfield.Config;
using UnityEngine;
using static Delirium.Native;

namespace DeliriumRavenfield.Core
{
    public sealed class WoundedCombatController
    {
        private readonly Actor actor;
        private readonly ModConfig config;

        private float coverSeekCooldown;
        private float burstStateTimer;
        private float nextShotTime;
        private int burstShotsLeft;
        private bool isCrawlingBurstPause;
        private bool crawlCadenceInitialized;
        private bool isPointingArm;
        private float pointArmRefreshTimer;
        private float groundAimElapsed;
        private float groundAimWindupRequired;
        private float standingAimElapsed;
        private float standingAimWindupRequired;
        private float aimAlignedHoldElapsed;
        private float groundAimWanderPhase;
        private Vector2 groundBurstBiasDeg;
        private int groundBurstShotsFired;
        private Actor lastAimTargetActor;
        private bool lastAimWasGroundMode;
        private float visualAimWeight;

        public bool IsShootingBurst => isCrawlingBurstPause;
        public bool IsPointingArmActive => isPointingArm;
        public float VisualAimWeight01 => visualAimWeight;
        public int CompletedBurstCount { get; private set; }
        public Vector3 CurrentAimTarget { get; private set; }
        public Vector3 CurrentCoverWaypoint { get; private set; }

        public WoundedCombatController(Actor actor, ModConfig config)
        {
            this.actor = actor;
            this.config = config;
        }

        public void Reset()
        {
            coverSeekCooldown = 0f;
            burstStateTimer = 0f;
            nextShotTime = 0f;
            burstShotsLeft = 0;
            isCrawlingBurstPause = false;
            crawlCadenceInitialized = false;
            isPointingArm = false;
            pointArmRefreshTimer = 0f;
            groundAimElapsed = 0f;
            groundAimWindupRequired = 0f;
            standingAimElapsed = 0f;
            standingAimWindupRequired = 0f;
            aimAlignedHoldElapsed = 0f;
            groundAimWanderPhase = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
            groundBurstBiasDeg = Vector2.zero;
            groundBurstShotsFired = 0;
            lastAimTargetActor = null;
            lastAimWasGroundMode = false;
            visualAimWeight = 0f;
            CompletedBurstCount = 0;
            CurrentAimTarget = Vector3.zero;
            CurrentCoverWaypoint = Vector3.zero;
        }

        public bool HasUsableFirearm(bool allowDead = false)
        {
            if (actor == null || (!allowDead && actor.dead)) return false;
            if (ActorRagdollController.IsEligibleBlindFireWeapon(actor.activeWeapon)) return true;
            if (actor.weapons == null) return false;
            for (int slot = 0; slot < actor.weapons.Length; slot++)
            {
                Weapon cand = actor.weapons[slot];
                if (ActorRagdollController.IsEligibleBlindFireWeapon(cand))
                    return true;
            }
            return false;
        }

        public void RestoreActorFlags(BodyHealthState health)
        {
            if (actor == null) return;
            actor.movementSpeedMultiplier = 1f;
            if (health != null && health.AppliedAiIgnoreForSurrender)
            {
                actor.isIgnored = false;
                health.AppliedAiIgnoreForSurrender = false;
            }
        }

        public void HandleSurrenderSetup(BodyHealthState health)
        {
            if (actor == null || health == null) return;

            if (!health.HasDroppedWeaponForSurrender)
            {
                health.HasDroppedWeaponForSurrender = true;
                DropActiveWeaponForSurrender();
            }

            if (config.EnableSurrenderAiIgnore.Value && !health.AppliedAiIgnoreForSurrender)
            {
                actor.isIgnored = true;
                health.AppliedAiIgnoreForSurrender = true;
            }
            actor.movementSpeedMultiplier = 0f;
            isCrawlingBurstPause = false;
            burstShotsLeft = 0;
        }

        private void DropActiveWeaponForSurrender()
        {
            if (actor == null || actor.dead) return;
            try
            {
                int slot = actor.activeWeaponSlot;
                if (slot >= 0 && actor.weapons != null && slot < actor.weapons.Length && actor.weapons[slot] != null)
                {
                    ActorRagdollController.SetAllowDeferredDrop(true);
                    try
                    {
                        actor.DropWeapon(slot);
                    }
                    finally
                    {
                        ActorRagdollController.SetAllowDeferredDrop(false);
                    }
                }
                else if (actor.activeWeapon != null)
                {
                    actor.activeWeapon.Drop();
                }
            }
            catch { }
        }

        public void TickStandingWounded(BodyHealthState health, IntPtr agent, IntPtr world, float dt, Transform ragdollRightHand, bool allowFire)
        {
            if (actor == null || health == null) return;

            bool suppressWoundedAi = Plugin.LodManager != null && Plugin.LodManager.IsSuppressingWoundedCombat(actor);
            if (suppressWoundedAi)
            {
                actor.movementSpeedMultiplier = 0f;
                isCrawlingBurstPause = false;
                burstShotsLeft = 0;
                StopPointArm(agent, world);
                return;
            }

            // Movement speed scaled by wound severity & blood weakness
            float speedMul = 1f;
            switch (health.Condition)
            {
                case WoundedCondition.ArmOffhandDisabled: speedMul = 0.90f; break;
                case WoundedCondition.StomachHurt: speedMul = 0.62f; break;
                case WoundedCondition.ChestHurt: speedMul = 0.58f; break;
                case WoundedCondition.HoppingOneLeg: speedMul = 0.46f; break;
                default: speedMul = 0.75f; break;
            }
            speedMul *= Mathf.Lerp(1f, 0.55f, health.Weakness01);
            actor.movementSpeedMultiplier = Mathf.Clamp(speedMul, 0.22f, 1f);

            // Ask Ravenfield AI to seek cover away from the shooter
            TickCoverSeeking(health, dt);

            // Handle one-handed weapon choice + aiming/firing
            if (allowFire && !health.RightArmRuined)
            {
                EnsureOneHandedWeaponReady(health);
                TickAimAndShoot(health, agent, world, dt, ragdollRightHand, isCrawling: false, isOnGroundClutch: false, floorY: float.NaN);
            }
            else
            {
                ResetAimWindupState();
                StopPointArm(agent, world);
            }
        }

        /// <summary>
        /// Defiant fight-back ("ฮึดสู้") while staggering or dying upright: left hand clutches wound via Shot,
        /// right arm visibly raises to aim at the shooter and fires a gritty return burst only once physically aimed.
        /// </summary>
        public void TickDefiantStaggerFightBack(BodyHealthState health, IntPtr agent, IntPtr world, float dt, Transform ragdollRightHand, bool allowFire)
        {
            if (actor == null) return;
            bool suppressWoundedAi = Plugin.LodManager != null && Plugin.LodManager.IsSuppressingWoundedCombat(actor);
            bool rightArmRuined = health != null && health.RightArmRuined;
            if (!allowFire || suppressWoundedAi || rightArmRuined)
            {
                ResetAimWindupState();
                CurrentAimTarget = Vector3.zero;
                StopPointArm(agent, world);
                return;
            }
            EnsureOneHandedWeaponReady(health);
            TickAimAndShoot(health, agent, world, dt, ragdollRightHand, isCrawling: false, isOnGroundClutch: false, floorY: float.NaN);
        }

        public void TickGroundWounded(BodyHealthState health, IntPtr agent, IntPtr world, float dt, Vector3 pelvisPos, Transform ragdollRightHand, bool isStomachGroundClutch, bool allowFire, float floorY = float.NaN)
        {
            if (actor == null) return;

            actor.movementSpeedMultiplier = 0f;
            bool suppressWoundedAi = Plugin.LodManager != null && Plugin.LodManager.IsSuppressingWoundedCombat(actor);
            if (suppressWoundedAi)
            {
                isCrawlingBurstPause = false;
                burstShotsLeft = 0;
                ResetAimWindupState();
                StopPointArm(agent, world);
                return;
            }

            if (!isStomachGroundClutch && health != null)
            {
                TickCoverSeeking(health, dt);
                CurrentCoverWaypoint = ResolveCrawlWaypoint(health, pelvisPos);
            }

            bool rightArmRuined = health != null && health.RightArmRuined;
            if (allowFire && !rightArmRuined)
            {
                EnsureOneHandedWeaponReady(health);
                TickAimAndShoot(health, agent, world, dt, ragdollRightHand, isCrawling: !isStomachGroundClutch, isOnGroundClutch: isStomachGroundClutch, floorY: floorY);
            }
            else
            {
                isCrawlingBurstPause = false;
                burstShotsLeft = 0;
                ResetAimWindupState();
                CurrentAimTarget = Vector3.zero;
                StopPointArm(agent, world);
            }
        }

        private void ResetAimWindupState()
        {
            groundAimElapsed = 0f;
            groundAimWindupRequired = 0f;
            standingAimElapsed = 0f;
            standingAimWindupRequired = 0f;
            aimAlignedHoldElapsed = 0f;
            visualAimWeight = 0f;
        }

        private void TickCoverSeeking(BodyHealthState health, float dt)
        {
            coverSeekCooldown -= dt;
            if (coverSeekCooldown > 0f) return;
            coverSeekCooldown = 1.8f;

            var ai = actor.controller as AiActorController;
            if (ai == null) return;

            try
            {
                if (ai.IsInCover() || ai.IsMovingToCover() || ai.HasPath()) return;
                Vector3 threat = ResolveThreatPos(health, ai);
                bool found = false;
                if (threat != Vector3.zero)
                {
                    found = ai.FindCoverAwayFrom(threat);
                }
                if (!found)
                {
                    found = ai.FindCover();
                }
                if (!found)
                {
                    // Fallback when indoor/open map lacks cover nodes: actively path away from shooter!
                    Vector3 myPos = actor.transform.position;
                    Vector3 away = threat != Vector3.zero
                        ? Vector3.ProjectOnPlane(myPos - threat, Vector3.up)
                        : Vector3.ProjectOnPlane(-actor.transform.forward, Vector3.up);
                    if (away.sqrMagnitude < 0.04f) away = actor.transform.right;
                    Vector3 dest = myPos + away.normalized * 8f;
                    ai.Goto(dest, false);
                }
            }
            catch { }
        }

        private Vector3 ResolveCrawlWaypoint(BodyHealthState health, Vector3 pelvisPos)
        {
            var ai = actor.controller as AiActorController;
            if (ai != null)
            {
                try
                {
                    if (ai.HasPath())
                    {
                        if (ai.CurrentWaypoint(out Vector3 wp) && (wp - pelvisPos).sqrMagnitude > 0.25f)
                            return wp;
                        Vector3 end = ai.PathEndPoint();
                        if ((end - pelvisPos).sqrMagnitude > 0.25f)
                            return end;
                    }
                }
                catch { }
            }

            // Fallback: crawl away from last threat direction
            Vector3 threat = health.LastThreatPos;
            if (threat != Vector3.zero)
            {
                Vector3 away = Vector3.ProjectOnPlane(pelvisPos - threat, Vector3.up);
                if (away.sqrMagnitude > 0.04f)
                    return pelvisPos + away.normalized * 6f;
            }
            return pelvisPos + Vector3.ProjectOnPlane(actor.transform.forward, Vector3.up).normalized * 4f;
        }

        private Vector3 ResolveThreatPos(BodyHealthState health, AiActorController ai)
        {
            if (ai != null)
            {
                try
                {
                    if (ai.HasTarget())
                    {
                        var t = ai.GetTarget();
                        if (t != null && !t.dead)
                            return t.CenterPosition();
                    }
                }
                catch { }
            }
            if (health.LastAttacker != null && !health.LastAttacker.dead)
                return health.LastAttacker.CenterPosition();
            return health.LastThreatPos;
        }

        private void EnsureOneHandedWeaponReady(BodyHealthState health)
        {
            Weapon active = actor.activeWeapon;
            bool needSidearm = false;

            if (active == null || active.IsMeleeWeapon())
            {
                needSidearm = true;
            }
            else if (health != null && (health.LeftArmRuined || health.StomachRuined || health.BothLegsRuined || health.AnyLegRuined))
            {
                // Heavy/anti-armor launchers or empty primary mag when off-hand is ruined -> prefer sidearm pistol if available
                bool isHeavy = active.configuration != null &&
                               (active.configuration.effectiveRange > 250f ||
                                active.configuration.loud ||
                                active.slot == 2 ||
                                active.slot == 3);
                bool emptyBrokenOffhand = !active.HasLoadedAmmo() || active.ammo <= 0;
                if (isHeavy || emptyBrokenOffhand)
                {
                    needSidearm = true;
                }
            }

            if (!needSidearm || actor.weapons == null) return;

            // Ravenfield slot 1 is typically secondary/pistol
            for (int slot = 1; slot < actor.weapons.Length; slot++)
            {
                Weapon cand = actor.weapons[slot];
                if (cand == null || cand == active) continue;
                if (cand.IsMeleeWeapon() || cand.IsMountedWeapon() || cand is ThrowableWeapon) continue;
                if (cand.reloading || cand.ammo <= 0 || !cand.HasLoadedAmmo()) continue;
                if (cand.configuration == null || cand.configuration.projectilePrefab == null) continue;
                // Prefer slot 1 sidearm over gear slots
                if (slot == 1 || cand.configuration.ammo <= 24)
                {
                    try { actor.SwitchWeapon(slot); } catch { }
                    return;
                }
            }
        }

        private void TickAimAndShoot(BodyHealthState health, IntPtr agent, IntPtr world, float dt, Transform ragdollRightHand, bool isCrawling, bool isOnGroundClutch, float floorY)
        {
            var ai = actor.controller as AiActorController;
            Actor target = null;
            Actor player = ActorManager.instance != null ? ActorManager.instance.player : null;
            if (health != null && health.LastAttacker != null && !health.LastAttacker.dead && health.LastAttacker.team != actor.team)
            {
                float d2 = (health.LastAttacker.CenterPosition() - actor.CenterPosition()).sqrMagnitude;
                if (d2 < 65f * 65f)
                    target = health.LastAttacker;
            }
            if (target == null && ai != null)
            {
                try
                {
                    if (ai.HasTarget()) target = ai.GetTarget();
                }
                catch { }
            }
            if (target == null && player != null && !player.dead && player.team != actor.team)
            {
                float d2 = (player.CenterPosition() - actor.CenterPosition()).sqrMagnitude;
                if (d2 < 55f * 55f)
                    target = player;
            }

            float weakness = health != null ? health.Weakness01 : 0f;
            Weapon w = actor.activeWeapon;
            bool hasMagAmmo = w != null && !w.reloading && w.ammo > 0 && w.HasLoadedAmmo();
            bool canUseWeapon = hasMagAmmo && ActorRagdollController.IsEligibleBlindFireWeapon(w);

            if (target == null || target.dead || !canUseWeapon)
            {
                if (w != null && !hasMagAmmo)
                {
                    try { w.StopFire(); } catch { }
                }
                isCrawlingBurstPause = false;
                burstShotsLeft = 0;
                ResetAimWindupState();
                lastAimTargetActor = null;
                CurrentAimTarget = Vector3.zero;
                StopPointArm(agent, world);
                return;
            }

            Vector3 targetPos = target.CenterPosition() + Vector3.up * 0.15f;
            Vector3 myPos = ragdollRightHand != null ? ragdollRightHand.position : actor.CenterPosition();
            float dist = Vector3.Distance(myPos, targetPos);
            bool hasLos = dist < 75f && HasLineOfSight(myPos, targetPos, target);

            CurrentAimTarget = targetPos;

            if (!hasLos)
            {
                isCrawlingBurstPause = false;
                burstShotsLeft = 0;
                ResetAimWindupState();
                CurrentAimTarget = Vector3.zero;
                StopPointArm(agent, world);
                return;
            }

            bool isGroundMode = isCrawling || isOnGroundClutch;
            if (target != lastAimTargetActor || isGroundMode != lastAimWasGroundMode)
            {
                lastAimTargetActor = target;
                lastAimWasGroundMode = isGroundMode;
                aimAlignedHoldElapsed = 0f;
                if (isGroundMode)
                {
                    groundAimElapsed = 0f;
                    groundAimWindupRequired = UnityEngine.Random.Range(1.05f, 1.40f);
                    groundBurstBiasDeg = RollDisorientedBurstBias(weakness);
                    groundBurstShotsFired = 0;
                }
                else
                {
                    standingAimElapsed = 0f;
                    standingAimWindupRequired = UnityEngine.Random.Range(0.48f, 0.72f);
                }
            }

            // Crawling cadence: crawl/settle first, then pause to prop/roll up, visibly raise & aim, and fire a burst
            burstStateTimer -= dt;
            if (isCrawling)
            {
                if (!crawlCadenceInitialized)
                {
                    crawlCadenceInitialized = true;
                    isCrawlingBurstPause = false;
                    burstShotsLeft = 0;
                    groundAimElapsed = 0f;
                    groundAimWindupRequired = 0f;
                    aimAlignedHoldElapsed = 0f;
                    burstStateTimer = UnityEngine.Random.Range(1.05f, 1.75f);
                }
                else if (burstStateTimer <= 0f)
                {
                    isCrawlingBurstPause = !isCrawlingBurstPause;
                    if (isCrawlingBurstPause)
                    {
                        groundAimElapsed = 0f;
                        groundAimWindupRequired = UnityEngine.Random.Range(1.05f, 1.40f);
                        aimAlignedHoldElapsed = 0f;
                        groundBurstBiasDeg = RollDisorientedBurstBias(weakness);
                        groundBurstShotsFired = 0;
                        burstStateTimer = groundAimWindupRequired + UnityEngine.Random.Range(1.35f, 1.85f);
                        burstShotsLeft = w.configuration.auto ? UnityEngine.Random.Range(3, 6) : UnityEngine.Random.Range(1, 3);
                        nextShotTime = 0.08f;
                    }
                    else
                    {
                        burstStateTimer = UnityEngine.Random.Range(1.7f, 2.7f);
                        burstShotsLeft = 0;
                        groundAimElapsed = 0f;
                        groundAimWindupRequired = 0f;
                        aimAlignedHoldElapsed = 0f;
                        groundBurstShotsFired = 0;
                    }
                }
            }
            else
            {
                // Standing wounded / defiant stagger or fallen ground aim: deliberate paced bursts
                isCrawlingBurstPause = true;
                if (isOnGroundClutch && groundAimWindupRequired <= 0.01f)
                {
                    groundAimElapsed = 0f;
                    groundAimWindupRequired = UnityEngine.Random.Range(1.05f, 1.40f);
                    aimAlignedHoldElapsed = 0f;
                    groundBurstBiasDeg = RollDisorientedBurstBias(weakness);
                    groundBurstShotsFired = 0;
                }
                else if (!isOnGroundClutch && standingAimWindupRequired <= 0.01f)
                {
                    standingAimElapsed = 0f;
                    standingAimWindupRequired = UnityEngine.Random.Range(0.48f, 0.72f);
                    aimAlignedHoldElapsed = 0f;
                }
                if (burstShotsLeft <= 0 && burstStateTimer <= 0f)
                {
                    burstShotsLeft = w.configuration.auto ? UnityEngine.Random.Range(2, 5) : UnityEngine.Random.Range(1, 3);
                    burstStateTimer = UnityEngine.Random.Range(1.45f, 2.40f) * Mathf.Lerp(1f, 1.5f, weakness);
                    nextShotTime = isOnGroundClutch ? 0.22f : 0.14f;
                    if (isOnGroundClutch)
                    {
                        groundBurstBiasDeg = RollDisorientedBurstBias(weakness);
                        groundBurstShotsFired = 0;
                    }
                }
            }

            if (isCrawlingBurstPause)
            {
                if (isGroundMode)
                {
                    groundAimElapsed += dt;
                    groundAimWanderPhase += dt * Mathf.Lerp(2.2f, 3.4f, weakness);
                }
                else
                {
                    standingAimElapsed += dt;
                }
            }

            // Drive Delirium pointArm on right arm (layers cleanly after extras.tick!)
            // On the ground, wait a brief beat while torso starts propping & turning, then smoothly raise & extend arm
            // so the player CLEARLY sees the bot lift its gun and aim before any shot can fire.
            bool readyToPointArm = isCrawlingBurstPause && (!isGroundMode || groundAimElapsed >= 0.22f);
            if (readyToPointArm && agent != IntPtr.Zero && world != IntPtr.Zero)
            {
                pointArmRefreshTimer -= dt;
                if (!isPointingArm || pointArmRefreshTimer <= 0f)
                {
                    bool firstStart = !isPointingArm;
                    pointArmRefreshTimer = 0.08f;
                    isPointingArm = true;
                    float baseStiff = isGroundMode ? 9.2f : 9.0f;
                    float targetStiff = Mathf.Lerp(baseStiff, 7.0f, weakness);
                    float stiff = targetStiff;
                    float damping = 1.48f;
                    float straightness = isGroundMode ? 0.84f : 0.82f;
                    Vector3 pointTarget = targetPos;
                    if (isGroundMode && groundAimWindupRequired > 0.01f)
                    {
                        float u = Mathf.Clamp01((groundAimElapsed - 0.22f) / Mathf.Max(groundAimWindupRequired - 0.22f, 0.30f));
                        float s = u * u * (3f - 2f * u);
                        stiff = Mathf.Lerp(4.8f, targetStiff, s);
                        damping = Mathf.Lerp(1.75f, 1.48f, s);
                        straightness = Mathf.Lerp(0.50f, 0.84f, s);

                        // Visible unsteady aim sway & off-focus drift while lying wounded on the ground
                        Vector3 toT = targetPos - myPos;
                        float d = Mathf.Max(toT.magnitude, 1f);
                        Vector3 dirT = toT / d;
                        Vector3 rightAxis = Vector3.Cross(Vector3.up, dirT);
                        if (rightAxis.sqrMagnitude < 1e-4f) rightAxis = Vector3.right;
                        rightAxis.Normalize();
                        Vector3 upAxis = Vector3.Cross(dirT, rightAxis).normalized;

                        float swayYaw = Mathf.Sin(groundAimWanderPhase) * 0.09f + Mathf.Deg2Rad * groundBurstBiasDeg.x * 0.55f;
                        float swayPitch = Mathf.Cos(groundAimWanderPhase * 0.73f) * 0.07f + Mathf.Deg2Rad * groundBurstBiasDeg.y * 0.55f;
                        float offsetScale = Mathf.Min(d, 14f);
                        pointTarget = targetPos + (rightAxis * swayYaw + upAxis * swayPitch) * offsetScale;
                    }
                    else if (!isGroundMode && standingAimWindupRequired > 0.01f)
                    {
                        float u = Mathf.Clamp01(standingAimElapsed / Mathf.Max(standingAimWindupRequired, 0.25f));
                        float s = u * u * (3f - 2f * u);
                        stiff = Mathf.Lerp(5.4f, targetStiff, s);
                        straightness = Mathf.Lerp(0.56f, 0.82f, s);
                    }
                    nm_msg_begin(agent, "pointArm");
                    if (firstStart)
                        nm_msg_set_bool(agent, "start", 1);
                    nm_msg_set_bool(agent, "useLeftArm", 0);
                    nm_msg_set_vec3(agent, "target", ToNmVec(pointTarget));
                    nm_msg_set_float(agent, "armStiffness", stiff);
                    nm_msg_set_float(agent, "armDamping", damping);
                    nm_msg_set_float(agent, "armStraightness", straightness);
                    nm_msg_set_float(agent, "pointSwingLimit", 1.35f);
                    nm_msg_send(agent, world);
                }
            }
            else
            {
                StopPointArm(agent, world);
            }

            // Strict physical aim verification (BOTH ground AND standing):
            // 1) Arm & forearm must visibly point toward the target (<= 28 deg arm, <= 34 deg forearm; NEVER relaxed to 60 deg!)
            // 2) On the ground, chest & gun hand must visibly be propped off the floor before firing
            // 3) Must hold visible alignment continuously for a beat (0.28s ground / 0.18s standing) BEFORE pulling the trigger!
            bool physicallyAligned = isPointingArm && (isGroundMode
                ? IsGroundAimPhysicallyAligned(agent, targetPos, floorY)
                : IsStandingAimPhysicallyAligned(agent, targetPos));

            if (physicallyAligned)
            {
                aimAlignedHoldElapsed += dt;
            }
            else
            {
                aimAlignedHoldElapsed = Mathf.Max(0f, aimAlignedHoldElapsed - dt * 2.5f);
            }

            // Smooth visual barrel-alignment weight for LateUpdate gun grip polish
            float targetVisualWeight = 0f;
            if (isPointingArm)
            {
                float windFrac = isGroundMode
                    ? Mathf.Clamp01((groundAimElapsed - 0.22f) / Mathf.Max(groundAimWindupRequired - 0.22f, 0.30f))
                    : Mathf.Clamp01(standingAimElapsed / Mathf.Max(standingAimWindupRequired, 0.25f));
                targetVisualWeight = physicallyAligned ? Mathf.Max(windFrac, 0.85f) : (windFrac * 0.55f);
            }
            visualAimWeight = Mathf.MoveTowards(visualAimWeight, targetVisualWeight, dt * 4.5f);

            // If on the ground and the soldier physically CANNOT get its arm/chest aimed within overtime (e.g. wedged facing away),
            // cleanly abort the burst instead of firing sideways without aiming!
            if (isGroundMode && isCrawlingBurstPause && burstShotsLeft > 0 &&
                groundAimElapsed >= groundAimWindupRequired + 1.85f && aimAlignedHoldElapsed < 0.10f)
            {
                burstShotsLeft = 0;
                CompletedBurstCount++;
                if (isCrawling)
                {
                    isCrawlingBurstPause = false;
                    burstStateTimer = UnityEngine.Random.Range(1.5f, 2.3f);
                }
                else
                {
                    burstStateTimer = UnityEngine.Random.Range(1.2f, 1.8f);
                }
                ResetAimWindupState();
                StopPointArm(agent, world);
                return;
            }

            bool aimReadyToFire = isGroundMode
                ? (groundAimElapsed >= groundAimWindupRequired && physicallyAligned && aimAlignedHoldElapsed >= 0.28f)
                : (standingAimElapsed >= standingAimWindupRequired && physicallyAligned && aimAlignedHoldElapsed >= 0.18f);

            if (isCrawlingBurstPause && burstShotsLeft > 0 && aimReadyToFire)
            {
                nextShotTime -= dt;
                if (nextShotTime <= 0f)
                {
                    Vector3 aimDir = (targetPos - myPos).normalized;
                    Vector3 fireDir;
                    if (isGroundMode)
                    {
                        // Downed / lost-focus firing: blend with actual physical arm direction, apply a noticeable
                        // off-focus burst bias + wide shaky recoil cone so bullets spray near the player rather than lasering!
                        if (TryGetPhysicalArmDir(agent, out Vector3 physArmDir) && Vector3.Dot(physArmDir, aimDir) > 0.50f)
                        {
                            aimDir = Vector3.Slerp(aimDir, physArmDir, 0.45f).normalized;
                        }

                        Vector3 rightAxis = Vector3.Cross(Vector3.up, aimDir);
                        if (rightAxis.sqrMagnitude < 1e-4f) rightAxis = Vector3.right;
                        rightAxis.Normalize();
                        Vector3 upAxis = Vector3.Cross(aimDir, rightAxis).normalized;

                        float spreadScale = Mathf.Clamp(config.WoundedSpreadMultiplier.Value / 2.5f, 0.5f, 2.4f);
                        float recoilClimb = groundBurstShotsFired * (w.configuration.auto ? 2.4f : 3.2f);
                        float jitterYawDeg = UnityEngine.Random.Range(-10.5f, 10.5f) * spreadScale * Mathf.Lerp(1f, 1.55f, weakness);
                        float jitterPitchDeg = UnityEngine.Random.Range(-7.5f, 10.0f) * spreadScale * Mathf.Lerp(1f, 1.55f, weakness);

                        float totalYaw = groundBurstBiasDeg.x * spreadScale + jitterYawDeg;
                        float totalPitch = groundBurstBiasDeg.y * spreadScale + jitterPitchDeg + recoilClimb;

                        Quaternion rot = Quaternion.AngleAxis(totalYaw, upAxis) * Quaternion.AngleAxis(-totalPitch, rightAxis);
                        fireDir = (rot * aimDir).normalized;
                    }
                    else
                    {
                        float spreadDeg = 4.5f * config.WoundedSpreadMultiplier.Value * Mathf.Lerp(1f, 1.75f, weakness);
                        if (health != null && health.Condition == WoundedCondition.HoppingOneLeg) spreadDeg *= 1.25f;

                        Quaternion err = Quaternion.Euler(
                            UnityEngine.Random.Range(-spreadDeg, spreadDeg),
                            UnityEngine.Random.Range(-spreadDeg, spreadDeg),
                            0f);
                        fireDir = (err * aimDir).normalized;
                    }

                    try
                    {
                        if (w.reloading || w.ammo <= 0 || !w.HasLoadedAmmo())
                        {
                            w.StopFire();
                            burstShotsLeft = 0;
                            isCrawlingBurstPause = false;
                            StopPointArm(agent, world);
                            return;
                        }

                        if (!w.gameObject.activeSelf) w.gameObject.SetActive(true);
                        int ammoBefore = w.ammo;
                        if (w.Fire(fireDir, useMuzzleDirection: false, ignoreCanFireCheck: true))
                        {
                            // Guarantee real magazine consumption (even if a modded weapon ignores ammo under ignoreCanFireCheck)
                            if (w.ammo >= ammoBefore)
                                w.ammo = Mathf.Max(0, ammoBefore - 1);

                            burstShotsLeft--;
                            if (isGroundMode)
                                groundBurstShotsFired++;
                            if (burstShotsLeft <= 0)
                                CompletedBurstCount++;
                            if (agent != IntPtr.Zero)
                            {
                                var hp = new float[3];
                                if (nm_agent_get_part_transform(agent, 20, hp, null) >= 0)
                                {
                                    float kick = isGroundMode
                                        ? (w.configuration.auto ? 4.8f : 7.8f)
                                        : (w.configuration.auto ? 3.5f : 6.0f);
                                    nm_agent_apply_impulse(agent, 20, hp, ToNmVec(-fireDir * kick));
                                }
                            }

                            if (w.ammo <= 0 || !w.HasLoadedAmmo())
                            {
                                w.StopFire();
                                burstShotsLeft = 0;
                                isCrawlingBurstPause = false;
                                StopPointArm(agent, world);
                                return;
                            }
                        }
                    }
                    catch { }

                    float cd = w.configuration != null ? w.configuration.cooldown : 0.14f;
                    nextShotTime = isGroundMode
                        ? Mathf.Max(cd, 0.11f) * UnityEngine.Random.Range(1.45f, 2.20f)
                        : Mathf.Max(cd, 0.09f) * UnityEngine.Random.Range(1.25f, 1.85f);
                }
            }
        }

        public void StopPointArm(IntPtr agent, IntPtr world)
        {
            visualAimWeight = 0f;
            if (!isPointingArm) return;
            isPointingArm = false;
            if (agent != IntPtr.Zero && world != IntPtr.Zero)
            {
                nm_msg_begin(agent, "pointArm");
                nm_msg_set_bool(agent, "start", 0);
                nm_msg_send(agent, world);
            }
        }

        private static Vector2 RollDisorientedBurstBias(float weakness)
        {
            // Deliberately pull each downed burst noticeably off-center (left/right + slight high/low drift)
            // because the fallen soldier has lost focus and is firing unsteadily from the ground.
            float yawMag = UnityEngine.Random.Range(6.5f, 15.0f) * Mathf.Lerp(1f, 1.35f, weakness);
            float yawSign = UnityEngine.Random.value < 0.5f ? -1f : 1f;
            float pitch = UnityEngine.Random.Range(-4.5f, 9.5f) * Mathf.Lerp(1f, 1.30f, weakness);
            return new Vector2(yawMag * yawSign, pitch);
        }

        private static bool TryGetPhysicalArmDir(IntPtr agent, out Vector3 armDir)
        {
            armDir = Vector3.zero;
            if (agent == IntPtr.Zero) return false;
            var shArr = new float[3];
            var handArr = new float[3];
            bool hasSh = nm_agent_get_part_transform(agent, 18, shArr, null) >= 0 ||
                         nm_agent_get_part_transform(agent, 17, shArr, null) >= 0;
            bool hasHand = nm_agent_get_part_transform(agent, 20, handArr, null) >= 0;
            if (!hasSh || !hasHand) return false;
            Vector3 v = ToUnityVec(handArr) - ToUnityVec(shArr);
            if (v.sqrMagnitude < 0.01f) return false;
            armDir = v.normalized;
            return true;
        }

        private static bool IsStandingAimPhysicallyAligned(IntPtr agent, Vector3 targetPos)
        {
            if (agent == IntPtr.Zero) return false;
            var shArr = new float[3];
            var elArr = new float[3];
            var handArr = new float[3];
            bool hasSh = nm_agent_get_part_transform(agent, 18, shArr, null) >= 0 ||
                         nm_agent_get_part_transform(agent, 17, shArr, null) >= 0;
            bool hasEl = nm_agent_get_part_transform(agent, 19, elArr, null) >= 0;
            bool hasHand = nm_agent_get_part_transform(agent, 20, handArr, null) >= 0;
            if (!hasSh || !hasHand) return false;

            Vector3 shPos = ToUnityVec(shArr);
            Vector3 handPos = ToUnityVec(handArr);
            Vector3 armVec = handPos - shPos;
            Vector3 toTarget = targetPos - shPos;
            if (armVec.sqrMagnitude < 0.02f || toTarget.sqrMagnitude < 0.04f) return false;

            if (Vector3.Angle(armVec, toTarget) > 28f)
                return false;

            if (hasEl)
            {
                Vector3 elPos = ToUnityVec(elArr);
                Vector3 foreVec = handPos - elPos;
                Vector3 elToTarget = targetPos - elPos;
                if (foreVec.sqrMagnitude > 0.005f && elToTarget.sqrMagnitude > 0.04f &&
                    Vector3.Angle(foreVec, elToTarget) > 34f)
                {
                    return false;
                }
            }
            return true;
        }

        private static bool IsGroundAimPhysicallyAligned(IntPtr agent, Vector3 targetPos, float floorY)
        {
            if (agent == IntPtr.Zero) return false;
            var chestArr = new float[3];
            var shArr = new float[3];
            var elArr = new float[3];
            var handArr = new float[3];
            bool hasChest = nm_agent_get_part_transform(agent, 10, chestArr, null) >= 0;
            bool hasSh = nm_agent_get_part_transform(agent, 18, shArr, null) >= 0 ||
                         nm_agent_get_part_transform(agent, 17, shArr, null) >= 0;
            bool hasEl = nm_agent_get_part_transform(agent, 19, elArr, null) >= 0;
            bool hasHand = nm_agent_get_part_transform(agent, 20, handArr, null) >= 0;
            if (!hasSh || !hasHand) return false;

            Vector3 shPos = ToUnityVec(shArr);
            Vector3 handPos = ToUnityVec(handArr);

            // Require BOTH chest and gun hand to have visibly propped/lifted off the floor before shooting!
            if (!float.IsNaN(floorY))
            {
                if (hasChest && ToUnityVec(chestArr).y < floorY + 0.28f)
                    return false;
                if (handPos.y < floorY + 0.25f)
                    return false;
            }

            Vector3 armVec = handPos - shPos;
            Vector3 toTarget = targetPos - shPos;
            if (armVec.sqrMagnitude < 0.02f || toTarget.sqrMagnitude < 0.04f) return false;

            if (Vector3.Angle(armVec, toTarget) > 28f)
                return false;

            if (hasEl)
            {
                Vector3 elPos = ToUnityVec(elArr);
                Vector3 foreVec = handPos - elPos;
                Vector3 elToTarget = targetPos - elPos;
                if (foreVec.sqrMagnitude > 0.005f && elToTarget.sqrMagnitude > 0.04f &&
                    Vector3.Angle(foreVec, elToTarget) > 34f)
                {
                    return false;
                }
            }
            return true;
        }

        private static bool HasLineOfSight(Vector3 from, Vector3 to, Actor target)
        {
            Vector3 dir = to - from;
            float dist = dir.magnitude;
            if (dist < 0.5f) return true;
            // Ignore Hitbox & Ragdoll layers; check world geometry only (layer 0 = Default)
            if (Physics.Raycast(from, dir / dist, out RaycastHit hit, dist - 0.4f, 1 << 0, QueryTriggerInteraction.Ignore))
            {
                if (target != null && hit.transform != null && hit.transform.IsChildOf(target.transform))
                    return true;
                return false;
            }
            return true;
        }
    }
}
