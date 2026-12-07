using System;
using System.Collections.Generic;
using DeliriumRavenfield.Core;
using DeliriumRavenfield.TestArena;
using HarmonyLib;
using MapEditor;
using UnityEngine;
using static Delirium.Native;

namespace DeliriumRavenfield.Patches
{
    public static class RavenfieldPatches
    {
        private static readonly Dictionary<Actor, float> nearMissCooldown = new Dictionary<Actor, float>();
        private static readonly Dictionary<Actor, float> recentGetUpUntil = new Dictionary<Actor, float>();
        private static readonly Dictionary<Actor, float> postRecoveryFireBlockUntil = new Dictionary<Actor, float>();
        private static readonly Dictionary<Actor, Vector3> pendingSafeStandPos = new Dictionary<Actor, Vector3>();
        private static readonly Dictionary<Actor, string> lastDiagByActor = new Dictionary<Actor, string>();
        private static readonly Dictionary<Actor, float> lastDiagTimeByActor = new Dictionary<Actor, float>();
        private static readonly System.Reflection.FieldInfo CoyoteTimeField =
            AccessTools.Field(typeof(Actor), "coyoteTime");
        private static readonly System.Reflection.FieldInfo IsFallingAsRagdollField =
            AccessTools.Field(typeof(Actor), "isFallingAsRagdoll");
        private static readonly System.Reflection.FieldInfo RagdollExceedsFallingSpeedField =
            AccessTools.Field(typeof(Actor), "ragdollExceedsFallingSpeed");
        private static readonly System.Reflection.FieldInfo FallStartHeightField =
            AccessTools.Field(typeof(Actor), "fallStartHeight");
        private static readonly System.Reflection.MethodInfo ResetParachuteCountdownMethod =
            AccessTools.Method(typeof(Actor), "ResetParachuteCountdown");
        private static readonly System.Reflection.MethodInfo ResetCachedVelocityMethod =
            AccessTools.Method(typeof(Actor), "ResetCachedVelocity");
        private static readonly System.Reflection.MethodInfo ActorDieMethod =
            AccessTools.Method(typeof(Actor), "Die", new[] { typeof(DamageInfo), typeof(bool) });
        [ThreadStatic] private static Actor damageInProgressActor;
        [ThreadStatic] private static Actor updateMovementInProgressActor;
        [ThreadStatic] private static Hitbox hitInProgressHitbox;

        public static string GetRecentDiagnosticForActor(Actor actor)
        {
            if (actor == null) return null;
            if (lastDiagByActor.TryGetValue(actor, out string msg) &&
                lastDiagTimeByActor.TryGetValue(actor, out float ts) &&
                Time.time - ts <= 15f)
            {
                return $"{msg} ({Time.time - ts:F1}s ago)";
            }
            return null;
        }

        private static void RecordActorDiag(Actor actor, string msg)
        {
            if (actor == null) return;
            lastDiagByActor[actor] = msg;
            lastDiagTimeByActor[actor] = Time.time;
        }

        private static string ProbeGroundBelowForDiag(Vector3 pos, Transform ignoreOwner)
        {
            var hits = Physics.RaycastAll(pos + Vector3.up * 1.5f, Vector3.down, 5.5f, ~0, QueryTriggerInteraction.Ignore);
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            var sb = new System.Text.StringBuilder();
            int shown = 0;
            for (int i = 0; i < hits.Length && shown < 3; i++)
            {
                var h = hits[i];
                if (h.collider == null) continue;
                if (ignoreOwner != null && h.transform.IsChildOf(ignoreOwner)) continue;
                if (h.collider.GetComponentInParent<Actor>() != null) continue;
                int layer = h.collider.gameObject.layer;
                bool inMask = (DeliriumRuntime.RavenfieldGroundMask & (1 << layer)) != 0;
                string lname = LayerMask.LayerToName(layer);
                if (string.IsNullOrEmpty(lname)) lname = $"L{layer}";
                if (shown > 0) sb.Append("; ");
                sb.Append($"{h.collider.name}[L{layer}:{lname},inMask={inMask},y={h.point.y:F2},dy={h.point.y - pos.y:F2},ny={h.normal.y:F2}]");
                shown++;
            }
            return shown == 0 ? "NONE_HIT_IN_5.5M" : sb.ToString();
        }

        public static void RecordRecentGetUpAndRefreshCoyote(Actor actor)
        {
            if (actor == null) return;
            recentGetUpUntil[actor] = Time.time + 2.5f;
            RefreshActorCoyoteTime(actor);
        }

        public static void RecordPostRecoveryFireBlock(Actor actor, float seconds)
        {
            if (actor == null || seconds <= 0f) return;
            float until = Time.time + seconds;
            if (!postRecoveryFireBlockUntil.TryGetValue(actor, out float prev) || until > prev)
                postRecoveryFireBlockUntil[actor] = until;
        }

        public static bool IsPostRecoveryFireBlocked(Actor actor)
        {
            return actor != null && postRecoveryFireBlockUntil.TryGetValue(actor, out float until) && Time.time < until;
        }

        public static void KeepParachuteCountdownReset(Actor actor)
        {
            if (actor == null || ResetParachuteCountdownMethod == null) return;
            try { ResetParachuteCountdownMethod.Invoke(actor, null); } catch { }
        }

        public static void ResetActorFallAndParachuteState(Actor actor, float floorY)
        {
            if (actor == null) return;
            try
            {
                if (IsFallingAsRagdollField != null) IsFallingAsRagdollField.SetValue(actor, false);
                if (RagdollExceedsFallingSpeedField != null) RagdollExceedsFallingSpeedField.SetValue(actor, false);
                if (FallStartHeightField != null) FallStartHeightField.SetValue(actor, floorY);
                if (actor.balance < actor.maxBalance)
                    actor.balance = actor.maxBalance;
                ResetCachedVelocityMethod?.Invoke(actor, null);
                ResetParachuteCountdownMethod?.Invoke(actor, null);
            }
            catch { }
            RecordRecentGetUpAndRefreshCoyote(actor);
        }

        public static bool IsRecentlyGotUp(Actor actor)
        {
            return actor != null && recentGetUpUntil.TryGetValue(actor, out float until) && Time.time < until;
        }

        private static void RefreshActorCoyoteTime(Actor actor)
        {
            if (actor == null || CoyoteTimeField == null) return;
            try
            {
                object boxed = CoyoteTimeField.GetValue(actor);
                if (boxed is TimedAction ta)
                {
                    ta.Start();
                    CoyoteTimeField.SetValue(actor, ta);
                }
            }
            catch { }
        }

        // 0. Track exact Hitbox collider struck by Projectile.Hit before Hitbox.ProjectileHit invokes Actor.Damage
        [HarmonyPatch(typeof(Hitbox), nameof(Hitbox.ProjectileHit))]
        private static class Patch_Hitbox_ProjectileHit
        {
            private static void Prefix(Hitbox __instance, out Hitbox __state)
            {
                __state = hitInProgressHitbox;
                hitInProgressHitbox = __instance;
            }

            private static Exception Finalizer(Exception __exception, Hitbox __state)
            {
                hitInProgressHitbox = __state;
                return __exception;
            }
        }

        private static bool IsHeadHitbox(Actor actor, Hitbox hb)
        {
            if (actor == null || hb == null || hb.parent != actor)
                return false;
            if (!hb.heightBasedMultiplier && hb.multiplier > 1.01f)
                return true;

            try
            {
                if (actor.ragdoll != null)
                {
                    Transform ragHead = actor.ragdoll.HumanBoneTransformRagdoll(HumanBodyBones.Head);
                    if (ragHead != null && (hb.transform == ragHead || hb.transform.IsChildOf(ragHead)))
                        return true;
                    Transform animHead = actor.ragdoll.HumanBoneTransformAnimated(HumanBodyBones.Head);
                    if (animHead != null && (hb.transform == animHead || hb.transform.IsChildOf(animHead)))
                        return true;
                }
            }
            catch { }

            string n = hb.name ?? "";
            return n.IndexOf("head", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   n.IndexOf("neck", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   n.IndexOf("skull", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   n.IndexOf("helmet", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // 1. Actor.Damage -> locational health override + live stagger, melee/kick, explosion, vehicle ram, fall, or fatal reaction
        [HarmonyPatch(typeof(Actor), nameof(Actor.Damage))]
        private static class Patch_Actor_Damage
        {
            private struct DamagePreState
            {
                public bool WasDead;
                public float PrevHealth;
                public bool WasFallen;
                public Actor PrevInProgress;
                public bool UsedLocational;
                public bool IsSyncedLockstep;
                public float RawHealthDamage;
                public BodyHealthState HealthState;
                public HitOutcome Outcome;
            }

            private static void Prefix(Actor __instance, ref DamageInfo info, out DamagePreState __state)
            {
                __state = new DamagePreState
                {
                    WasDead = __instance != null && __instance.dead,
                    PrevHealth = __instance != null ? __instance.health : 0f,
                    WasFallen = __instance != null && __instance.fallenOver,
                    PrevInProgress = damageInProgressActor,
                    UsedLocational = false,
                    RawHealthDamage = info.healthDamage
                };
                damageInProgressActor = __instance;

                if (__instance == null || __instance.dead || __instance.isInvulnerable || Plugin.LodManager == null || Plugin.ConfigInstance == null)
                    return;
                if (!Plugin.ConfigInstance.Enabled.Value || !Plugin.ConfigInstance.EnableLocationalHealth.Value)
                    return;
                if (LodManager.IsAllowingBleedoutKill)
                    return;
                if (info.healthDamage <= 0.01f && info.balanceDamage <= 0.01f)
                    return;

                // Only AI bots (not player, not seated in vehicles)
                bool isPlayer = ActorManager.instance != null && __instance == ActorManager.instance.player;
                if (isPlayer || __instance.IsSeated())
                    return;

                bool isBulletOrMelee =
                    info.type == DamageInfo.DamageSourceType.Projectile ||
                    info.type == DamageInfo.DamageSourceType.ProjectileShatter ||
                    info.type == DamageInfo.DamageSourceType.Melee ||
                    info.isKick;
                if (!isBulletOrMelee)
                    return;

                // Skip splash damage so explosions / fragmentation keep normal lethal area logic
                if (info.isSplashDamage)
                    return;

                var hs = Plugin.LodManager.GetOrCreateHealthState(__instance);
                if (hs == null) return;

                Vector3 hitPt = info.point != Vector3.zero ? info.point : __instance.CenterPosition();
                bool isHeadHit = info.isCriticalHit || IsHeadHitbox(__instance, hitInProgressHitbox);
                int part;
                bool isSyncedLockstep = false;
                bool hasCtrl = Plugin.LodManager.TryGetController(__instance, out var existingCtrl);
                if (hasCtrl && existingCtrl.IsSimulating && existingCtrl.Agent != IntPtr.Zero)
                {
                    isSyncedLockstep = existingCtrl.IsSyncLockstepControlled && Plugin.PlayroomSync != null && Plugin.PlayroomSync.IsConnected;
                    Vector3 queryPt = isSyncedLockstep ? (hitPt - existingCtrl.SyncVisualOffset) : hitPt;
                    if (!isHeadHit && existingCtrl.TryGetHeadWorldPosition(out Vector3 headWorldPos, out float agentScale))
                    {
                        float headRad = 0.21f * Mathf.Max(agentScale, 0.5f);
                        if ((hitPt - headWorldPos).sqrMagnitude <= headRad * headRad)
                            isHeadHit = true;
                    }
                    part = isHeadHit ? 12 : nm_agent_nearest_part(existingCtrl.Agent, ToNmVec(queryPt));
                    if (part < 0 || part >= 21) part = 10;
                }
                else
                {
                    part = isHeadHit ? 12 : BodyHealthState.EstimatePartWithoutDelirium(__instance, hitPt, info.isCriticalHit);
                }
                if (isHeadHit)
                {
                    info.isCriticalHit = true;
                }

                BodyZone zone = BodyHealthState.ClassifyZone(__instance, part, hitPt, info.isCriticalHit);
                Vector3 hitNrm = info.direction.sqrMagnitude > 1e-4f ? -info.direction.normalized : __instance.transform.forward;
                float rawDmg = Mathf.Max(info.healthDamage, 1f);
                bool isDowned = __instance.fallenOver ||
                                (hasCtrl && (existingCtrl.Phase == RagdollPhase.ActiveFallen ||
                                             existingCtrl.Phase == RagdollPhase.WoundedCrawling ||
                                             existingCtrl.Phase == RagdollPhase.Surrendering));

                HitOutcome outcome = hs.ApplyHit(zone, part, rawDmg, hitPt, hitNrm, info.sourceActor, isDowned);
                __state.UsedLocational = true;
                __state.IsSyncedLockstep = isSyncedLockstep;
                __state.HealthState = hs;
                __state.Outcome = outcome;

                if (isSyncedLockstep)
                {
                    // Keep the synced test subject alive in Ravenfield's match state so vanilla despawn/respawn timers
                    // never destroy it while we test shots/headshots/wounds live alongside Playroom!
                    info.healthDamage = 0f;
                    info.balanceDamage = 0f;
                    info.isCriticalHit = false;
                }
                else if (outcome.Lethal)
                {
                    // Ensure Ravenfield cleanly registers kill credit for headshots, heart hits, and chest destruction
                    info.healthDamage = Mathf.Max(info.healthDamage, __instance.health + __instance.maxHealth + 100f);
                    if (outcome.InstantHeadshot)
                        info.isCriticalHit = true;
                }
                else
                {
                    // Prevent vanilla Actor.Damage from prematurely killing or forcing vanilla FallOver on non-lethal limb/stomach hits
                    float targetFloor = Mathf.Max(5f, (outcome.BloodRemaining / 100f) * __instance.maxHealth);
                    float maxAllowedDmg = Mathf.Max(0f, __instance.health - targetFloor);
                    info.healthDamage = Mathf.Min(info.healthDamage, maxAllowedDmg);
                    info.balanceDamage = 0f;
                    info.isCriticalHit = false;
                }
            }

            private static void Postfix(Actor __instance, DamageInfo info, bool __result, DamagePreState __state)
            {
                damageInProgressActor = __state.PrevInProgress;
                if (__instance == null || Plugin.LodManager == null || !Plugin.ConfigInstance.Enabled.Value)
                    return;

                // Handle hits on DyingStagger, DeadSimulating, and DeadFrozen actors BEFORE checking __result
                if (__state.WasDead)
                {
                    if (!Plugin.ConfigInstance.EnableCorpseShootAndWake.Value) return;
                    var deadCtrl = Plugin.LodManager.TryAcquireOrWakeCorpse(__instance);
                    if (deadCtrl == null) return;

                    if (info.type == DamageInfo.DamageSourceType.Explosion || info.type == DamageInfo.DamageSourceType.StickyExplosive)
                    {
                        float rawF = info.impactForce.magnitude > 1f ? info.impactForce.magnitude : (info.healthDamage * 4f);
                        deadCtrl.ApplyExplosion(info.point != Vector3.zero ? info.point : __instance.CenterPosition(), 6f, rawF, fatal: true, isAlreadyNormalizedSpeed: false);
                    }
                    else if (info.type == DamageInfo.DamageSourceType.Melee || info.isKick)
                    {
                        deadCtrl.ApplyMelee(info, fatal: true);
                    }
                    else
                    {
                        bool isAlreadyCorpse = deadCtrl.Phase != RagdollPhase.DyingStagger;
                        deadCtrl.ApplyShot(info, fatal: true, alreadyDeadCorpse: isAlreadyCorpse);
                    }
                    return;
                }

                // Locational health hit routing (only when Actor.Damage accepted the hit, even if clamped healthDamage was 0!)
                if (!__result)
                    return;

                if (__state.UsedLocational && __state.HealthState != null)
                {
                    // Restore raw damage on local copy for accurate impulse normalization
                    DamageInfo rawInfo = info;
                    rawInfo.healthDamage = __state.RawHealthDamage;

                    if (__state.Outcome.Lethal && !__instance.dead && !__state.IsSyncedLockstep)
                    {
                        if (!__instance.hasHeroArmor && !__instance.isInvulnerable && ActorDieMethod != null)
                        {
                            __instance.health = 0f;
                            try { ActorDieMethod.Invoke(__instance, new object[] { rawInfo, false }); } catch { }
                        }
                    }

                    if (__instance.dead || (__state.Outcome.Lethal && __state.IsSyncedLockstep))
                    {
                        var ctrl = Plugin.LodManager.TryAcquireForFallOrDeath(__instance);
                        if (ctrl != null)
                        {
                            ctrl.HealthState = __state.HealthState;
                            ctrl.ApplyLocationalShot(rawInfo, __state.Outcome, __state.HealthState);
                        }
                        return;
                    }

                    // Non-lethal locational wound inside LOD range -> acquire Delirium and drive wounded/hop/crawl/clutch/surrender
                    var liveCtrl = Plugin.LodManager.TryAcquireForWounded(__instance);
                    if (liveCtrl != null)
                    {
                        liveCtrl.HealthState = __state.HealthState;
                        liveCtrl.ApplyLocationalShot(rawInfo, __state.Outcome, __state.HealthState);
                    }
                    else if (__state.HealthState.RightArmRuined)
                    {
                        // Even outside Delirium LOD range, gun-arm ruined bots drop their weapon & stop shooting
                        var fallback = new WoundedCombatController(__instance, Plugin.ConfigInstance);
                        fallback.HandleSurrenderSetup(__state.HealthState);
                    }
                    return;
                }

                if (!__result)
                    return;

                bool becameDead = !__state.WasDead && __instance.dead;
                bool isAlive = !__instance.dead;

                if (becameDead)
                {
                    if (LodManager.IsAllowingBleedoutKill)
                    {
                        // Handled directly by LodManager.KillActorFromBleedout -> ApplyBleedoutDeath
                        return;
                    }
                    var ctrl = Plugin.LodManager.TryAcquireForFallOrDeath(__instance);
                    ctrl?.ApplyDeath(info);
                    return;
                }

                if (!isAlive) return;

                // Alive reactions by damage source type (Player, Explosions, FallDamage, or when LocationalHealth is disabled)
                if (info.type == DamageInfo.DamageSourceType.Explosion || info.type == DamageInfo.DamageSourceType.StickyExplosive)
                {
                    var ctrl = Plugin.LodManager.TryAcquireForFallOrDeath(__instance);
                    float rawF = info.impactForce.magnitude > 1f ? info.impactForce.magnitude : (info.healthDamage * 4f);
                    ctrl?.ApplyExplosion(info.point != Vector3.zero ? info.point : __instance.CenterPosition(), 6f, rawF, fatal: false, isAlreadyNormalizedSpeed: false);
                }
                else if (info.type == DamageInfo.DamageSourceType.Melee || info.isKick)
                {
                    var ctrl = Plugin.LodManager.TryAcquireForLiveReaction(__instance);
                    ctrl?.ApplyMelee(info, fatal: false);
                }
                else if (info.type == DamageInfo.DamageSourceType.FallDamage)
                {
                    var ctrl = Plugin.LodManager.TryAcquireForFallOrDeath(__instance);
                    ctrl?.ApplyHighFall();
                }
                else if (info.type == DamageInfo.DamageSourceType.Projectile || info.type == DamageInfo.DamageSourceType.ProjectileShatter)
                {
                    if (!Plugin.ConfigInstance.EnableLiveShotStagger.Value && !__instance.fallenOver) return;
                    float totalImpact = info.healthDamage + info.balanceDamage * 0.5f;
                    if (totalImpact < Plugin.ConfigInstance.MinDamageForLiveStagger.Value && !__instance.fallenOver)
                        return;

                    var ctrl = Plugin.LodManager.TryAcquireForLiveReaction(__instance);
                    ctrl?.ApplyShot(info, fatal: false);
                }
            }

            private static Exception Finalizer(Exception __exception, DamagePreState __state)
            {
                damageInProgressActor = __state.PrevInProgress;
                return __exception;
            }
        }

        // 1b. Actor.ResupplyHealth -> Medipack stops bleeding & restores blood
        [HarmonyPatch(typeof(Actor), nameof(Actor.ResupplyHealth))]
        private static class Patch_Actor_ResupplyHealth
        {
            private static void Postfix(Actor __instance, bool __result)
            {
                if (!__result || __instance == null || Plugin.LodManager == null || Plugin.ConfigInstance == null)
                    return;
                if (!Plugin.ConfigInstance.EnableLocationalHealth.Value || !Plugin.ConfigInstance.EnableMedkitStopBleed.Value)
                    return;

                if (Plugin.LodManager.TryGetHealthState(__instance, out var hs))
                {
                    hs.OnHealed(35f);
                }
            }
        }

        // 2. Actor.FallOver & Actor.KnockOver -> route non-dead knockdowns through Delirium
        [HarmonyPatch(typeof(Actor), nameof(Actor.FallOver))]
        private static class Patch_Actor_FallOver
        {
            private static bool Prefix(Actor __instance)
            {
                if (__instance == null || __instance == damageInProgressActor || __instance.dead) return true;
                if (Plugin.LodManager == null || Plugin.Runtime == null || Plugin.ConfigInstance == null || !Plugin.ConfigInstance.Enabled.Value) return true;
                if (ActorManager.instance != null && __instance == ActorManager.instance.player) return true;

                // Prevent false Actor.UpdateMovement FallOver() right after getting up or on flat seams/props/bridges
                // when a real solid walkable floor is STRICTLY DIRECTLY beneath the bot's feet (ZERO sideways radial
                // pull — if there is air directly beneath curPos, the bot is over a ledge/drop and MUST fall!).
                Vector3 vel = __instance.Velocity();
                Vector3 curPos = __instance.transform.position;
                string caller = GetExternalCallerName();
                bool fromUpdateMovement = __instance == updateMovementInProgressActor || caller == "Actor.UpdateMovement";
                bool deliriumActive = Plugin.LodManager.TryGetController(__instance, out var existingCtrl) && existingCtrl.IsSimulating;
                bool isWoundedStanding = deliriumActive && existingCtrl.Phase == RagdollPhase.WoundedStanding;
                bool isWounded = Plugin.LodManager.TryGetHealthState(__instance, out var hs) && hs.IsWounded;
                bool recentlyGotUp = IsRecentlyGotUp(__instance);

                if ((!deliriumActive || isWoundedStanding) &&
                    (!isWounded || recentlyGotUp || isWoundedStanding) &&
                    __instance.balance > 10f && vel.y > -2.5f && fromUpdateMovement)
                {
                    float directFloorY;
                    bool hasDirectFloor = false;
                    if (Plugin.Runtime.TrySampleDirectRavenfieldGround(curPos, __instance.transform, out float exactY) &&
                        Mathf.Abs(exactY - curPos.y) <= 0.75f)
                    {
                        directFloorY = exactY;
                        hasDirectFloor = true;
                    }
                    else if (Plugin.Runtime.TrySampleExactFloorBelow(curPos + Vector3.up * 0.35f, __instance.transform, 1.05f, out float propFloorY) &&
                             Mathf.Abs(propFloorY - curPos.y) <= 0.85f)
                    {
                        directFloorY = propFloorY;
                        hasDirectFloor = true;
                    }
                    else
                    {
                        directFloorY = curPos.y;
                    }

                    if (hasDirectFloor)
                    {
                        Vector3 safePos = new Vector3(curPos.x, directFloorY, curPos.z);
                        __instance.SetPositionAndRotation(safePos, __instance.transform.rotation);
                        if (isWoundedStanding && __instance.ragdoll != null && __instance.ragdoll.autoDisableColliders && __instance.ragdoll.animatedColliders != null)
                        {
                            for (int ci = 0; ci < __instance.ragdoll.animatedColliders.Length; ci++)
                            {
                                var ac = __instance.ragdoll.animatedColliders[ci];
                                if (ac != null && ac.enabled) ac.enabled = false;
                            }
                        }
                        // Re-apply in Patch_Actor_UpdateMovement.Postfix because Actor.UpdateMovement writes
                        // `this.movementPosition = V_5` at IL_2002 right after calling FallOver()!
                        pendingSafeStandPos[__instance] = safePos;
                        RefreshActorCoyoteTime(__instance);
                        if (Plugin.ConfigInstance.DebugLog.Value)
                            Plugin.Log?.LogInfo($"[Delirium] Prevented false Actor.UpdateMovement FallOver on {__instance.name} (recentGetUp={recentlyGotUp}, vel={vel:F2}) -> kept on floor Y={directFloorY:F2}");
                        return false;
                    }
                }

                RecordActorDiag(__instance, $"FallOver({caller})");
                if (Plugin.ConfigInstance.DebugLog.Value)
                {
                    string groundInfo = ProbeGroundBelowForDiag(curPos, __instance.transform);
                    Plugin.Log?.LogInfo($"[Delirium] Actor.FallOver on {__instance.name} (hp={__instance.health:F0}/{__instance.maxHealth:F0}, bal={__instance.balance:F0}, vel={vel:F2}, caller={caller}) | ground=[{groundInfo}]");
                }
                return true;
            }

            private static void Postfix(Actor __instance)
            {
                if (__instance == null || __instance == damageInProgressActor || Plugin.LodManager == null || !Plugin.ConfigInstance.Enabled.Value) return;
                if (__instance.dead) return;
                if (Plugin.LodManager.TryGetController(__instance, out var existing) && existing.IsSimulating)
                {
                    if (existing.Phase == RagdollPhase.WoundedStanding)
                    {
                        existing.OnVanillaFallOverDuringWoundedStanding();
                    }
                    return;
                }

                string caller = GetExternalCallerName();
                var ctrl = Plugin.LodManager.TryAcquireForFallOrDeath(__instance);
                ctrl?.ApplyFallOver(Vector3.zero, caller);
            }
        }

        [HarmonyPatch(typeof(Actor), nameof(Actor.KnockOver))]
        private static class Patch_Actor_KnockOver
        {
            private static void Postfix(Actor __instance, Vector3 force)
            {
                if (__instance == null || __instance == damageInProgressActor || Plugin.LodManager == null || !Plugin.ConfigInstance.Enabled.Value) return;
                string caller = GetExternalCallerName();
                RecordActorDiag(__instance, $"KnockOver(F={force.magnitude:F0},{caller})");
                if (Plugin.ConfigInstance.DebugLog.Value)
                    Plugin.Log?.LogInfo($"[Delirium] Actor.KnockOver on {__instance.name} (F={force.magnitude:F1}, hp={__instance.health:F0}/{__instance.maxHealth:F0}, caller={caller})");
                var ctrl = Plugin.LodManager.TryAcquireForFallOrDeath(__instance);
                ctrl?.ApplyFallOver(force, caller);
            }
        }

        private static string GetExternalCallerName()
        {
            try
            {
                var st = new System.Diagnostics.StackTrace(2, false);
                for (int i = 0; i < st.FrameCount && i < 8; i++)
                {
                    var m = st.GetFrame(i)?.GetMethod();
                    if (m == null) continue;
                    string dt = m.DeclaringType != null ? m.DeclaringType.Name : "";
                    if (m.Name.StartsWith("DMD<", StringComparison.Ordinal))
                    {
                        int lt = m.Name.IndexOf('<');
                        int gt = m.Name.IndexOf('>', lt + 1);
                        if (gt > lt + 1)
                        {
                            string inner = m.Name.Substring(lt + 1, gt - lt - 1).Replace("::", ".");
                            if (inner.EndsWith(".FallOver", StringComparison.Ordinal) || inner.EndsWith(".KnockOver", StringComparison.Ordinal))
                                continue;
                            return inner;
                        }
                        continue;
                    }
                    if (dt.Contains("Patch_Actor_") || m.Name == "FallOver" || m.Name == "KnockOver")
                        continue;
                    return string.IsNullOrEmpty(dt) ? m.Name : $"{dt}.{m.Name}";
                }
            }
            catch { }
            return "unknown";
        }

        // 3. Actor.Die -> handle silent/scripted kills that bypassed Actor.Damage
        [HarmonyPatch(typeof(Actor), "Die")]
        private static class Patch_Actor_Die
        {
            private static void Postfix(Actor __instance, DamageInfo info, bool isSilentKill)
            {
                if (__instance == null || __instance == damageInProgressActor || isSilentKill || Plugin.LodManager == null || !Plugin.ConfigInstance.Enabled.Value) return;
                if (LodManager.IsAllowingBleedoutKill) return;
                if (Plugin.LodManager.TryGetController(__instance, out var existing) && existing.IsDeadOrFrozen) return;

                var ctrl = Plugin.LodManager.TryAcquireForFallOrDeath(__instance);
                ctrl?.ApplyDeath(info);
            }
        }

        // 4. Suppress vanilla automatic GetUp while Delirium is still simulating active stagger/fall/wounded crawl
        [HarmonyPatch(typeof(Actor), "UpdateRagdollStates")]
        private static class Patch_Actor_UpdateRagdollStates
        {
            private static bool Prefix(Actor __instance)
            {
                if (__instance == null || Plugin.LodManager == null) return true;
                return !Plugin.LodManager.IsSuppressingVanillaGetUp(__instance);
            }
        }

        // 4a. Prevent fallen/downed AI bots from randomly popping parachutes on the ground because
        // UpdateRagdollStates (which normally calls ResetParachuteCountdown) is suppressed while Delirium owns them!
        [HarmonyPatch(typeof(Actor), "CanDeployParachute")]
        private static class Patch_Actor_CanDeployParachute
        {
            private static bool Prefix(Actor __instance, ref bool __result)
            {
                if (__instance == null || __instance.dead || Plugin.LodManager == null || Plugin.ConfigInstance == null) return true;
                if (!Plugin.ConfigInstance.Enabled.Value) return true;
                if (ActorManager.instance != null && __instance == ActorManager.instance.player) return true;

                if (Plugin.LodManager.TryGetController(__instance, out var ctrl) &&
                    (ctrl.IsSimulating || ctrl.Phase == RagdollPhase.BlendingToStand))
                {
                    if (!ctrl.IsHighAltitudeFreefallForParachute())
                    {
                        KeepParachuteCountdownReset(__instance);
                        __result = false;
                        return false;
                    }
                }

                if (IsRecentlyGotUp(__instance))
                {
                    KeepParachuteCountdownReset(__instance);
                    __result = false;
                    return false;
                }

                return true;
            }
        }

        // 4a2. Fix ActiveRaggy.SyncAnimatorPosition's unmasked Physics.Raycast(hipPos, Vector3.down, 2f) which hits
        // the bot's own standing hitbox/ragdoll colliders and lifts the getting-up model ~0.8m off the ground!
        [HarmonyPatch]
        private static class Patch_ActiveRaggy_SyncAnimatorPosition
        {
            private static System.Reflection.FieldInfo thisField;
            private static System.Reflection.FieldInfo interpSourcePosField;

            private static System.Reflection.MethodBase TargetMethod()
            {
                var nested = typeof(ActiveRaggy).GetNestedTypes(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                for (int i = 0; i < nested.Length; i++)
                {
                    if (nested[i].Name.IndexOf("SyncAnimatorPosition", StringComparison.Ordinal) >= 0)
                    {
                        thisField = AccessTools.Field(nested[i], "<>4__this");
                        interpSourcePosField = AccessTools.Field(typeof(ActiveRaggy), "interpolateSourcePosition");
                        return AccessTools.Method(nested[i], "MoveNext");
                    }
                }
                return null;
            }

            private static void Postfix(object __instance, bool __result)
            {
                if (__result || __instance == null || thisField == null) return;
                if (Plugin.Runtime == null || !Plugin.Runtime.IsReady || Plugin.ConfigInstance == null || !Plugin.ConfigInstance.Enabled.Value) return;

                var raggy = thisField.GetValue(__instance) as ActiveRaggy;
                if (raggy == null) return;
                if (Plugin.LodManager != null && Plugin.LodManager.IsOwnedByDelirium(raggy)) return;
                var actor = raggy.GetComponentInParent<Actor>();
                if (actor == null || actor.dead || actor.IsSeated() || actor.IsOnLadder() || actor.immersedInWater) return;
                if (ActorManager.instance != null && actor == ActorManager.instance.player) return;

                Vector3 hipPos = actor.transform.position + Vector3.up * 0.4f;
                try
                {
                    Transform ragHips = raggy.HumanBoneTransformRagdoll(HumanBodyBones.Hips);
                    if (ragHips != null && interpSourcePosField?.GetValue(raggy) is Dictionary<Transform, Vector3> dict &&
                        dict.TryGetValue(ragHips, out Vector3 srcHip))
                    {
                        hipPos = srcHip;
                    }
                }
                catch { }

                if (Plugin.Runtime.TrySampleExactFloorBelow(hipPos + Vector3.up * 0.25f, actor.transform, 2.5f, out float floorY))
                {
                    Vector3 cur = raggy.transform.position;
                    if (Mathf.Abs(cur.y - floorY) > 0.03f && Mathf.Abs(cur.y - floorY) < 2.2f)
                    {
                        raggy.transform.position = new Vector3(cur.x, floorY, cur.z);
                    }
                }
            }
        }

        // 4b. Keep getting-up AI bots planted flush on the real floor (ActiveRaggy.SyncAnimatorPosition casts an unmasked
        // ray that hits the bot's own standing hitboxes/ragdoll colliders, lifting the model ~0.8-1.0m off the ground!)
        private static void SnapActorToGroundAfterGetUp(Actor actor)
        {
            if (actor == null || actor.dead || actor.IsSeated() || actor.IsOnLadder() || actor.immersedInWater) return;
            if (ActorManager.instance != null && actor == ActorManager.instance.player) return;
            if (Plugin.Runtime == null || !Plugin.Runtime.IsReady) return;

            if (actor.ragdoll != null && actor.ragdoll.transform != null && actor.ragdoll.transform != actor.transform)
            {
                if (actor.ragdoll.transform.localPosition.sqrMagnitude > 1e-4f)
                {
                    actor.ragdoll.transform.localPosition = Vector3.zero;
                    actor.ragdoll.transform.localRotation = Quaternion.identity;
                }
            }

            Vector3 pos = actor.transform.position;
            Vector3 safePos;
            bool hasSafe = Plugin.Runtime.FindSafeStandPosition(pos, actor.transform, out safePos);
            if (!hasSafe && Plugin.Runtime.TrySampleExactFloorBelow(pos + Vector3.up * 0.35f, actor.transform, 1.40f, out float propFloorY))
            {
                safePos = new Vector3(pos.x, propFloorY, pos.z);
                hasSafe = true;
            }
            if (hasSafe)
            {
                Vector3 delta = safePos - pos;
                float horizSqr = delta.x * delta.x + delta.z * delta.z;
                if (delta.sqrMagnitude > 0.04f * 0.04f && Mathf.Abs(delta.y) <= 1.25f && horizSqr <= 1.30f * 1.30f)
                {
                    Transform ragObjTf = actor.ragdoll != null && actor.ragdoll.ragdollObject != null ? actor.ragdoll.ragdollObject.transform : null;
                    Transform origParent = ragObjTf != null ? ragObjTf.parent : null;
                    bool preserveRag = ragObjTf != null && ragObjTf.gameObject.activeSelf;
                    if (preserveRag) ragObjTf.SetParent(null, true);

                    actor.SetPositionAndRotation(safePos, actor.transform.rotation);

                    if (preserveRag) ragObjTf.SetParent(origParent, true);
                }
            }
            ResetActorFallAndParachuteState(actor, hasSafe ? safePos.y : pos.y);
        }

        [HarmonyPatch(typeof(Actor), "UpdateGetup")]
        private static class Patch_Actor_UpdateGetup
        {
            private static bool Prefix(Actor __instance)
            {
                if (__instance != null && Plugin.LodManager != null &&
                    Plugin.LodManager.TryGetController(__instance, out var ctrl) &&
                    (ctrl.IsSimulating || ctrl.Phase == RagdollPhase.DeadFrozen))
                {
                    ActorRagdollController.CancelVanillaGetUpState(__instance);
                    return false;
                }
                return true;
            }

            private static void Postfix(Actor __instance)
            {
                if (!Plugin.ConfigInstance.Enabled.Value) return;
                SnapActorToGroundAfterGetUp(__instance);
            }
        }

        [HarmonyPatch(typeof(Actor), "FinishGettingUp")]
        private static class Patch_Actor_FinishGettingUp
        {
            private static bool Prefix(Actor __instance)
            {
                if (__instance != null && Plugin.LodManager != null &&
                    Plugin.LodManager.TryGetController(__instance, out var ctrl) &&
                    (ctrl.IsSimulating || ctrl.Phase == RagdollPhase.DeadFrozen))
                {
                    ActorRagdollController.CancelVanillaGetUpState(__instance);
                    return false;
                }
                return true;
            }

            private static void Postfix(Actor __instance)
            {
                if (!Plugin.ConfigInstance.Enabled.Value) return;
                SnapActorToGroundAfterGetUp(__instance);
                // Give getting-up AI bots a visible beat to shoulder and aim their rifle before firing
                if (ActorManager.instance == null || __instance != ActorManager.instance.player)
                    RecordPostRecoveryFireBlock(__instance, 0.55f);
            }
        }

        // 5. Pause vanilla AI walking only when Delirium owns ground/stagger/surrender (WoundedStanding uses NavMesh anchor!)
        [HarmonyPatch(typeof(Actor), "UpdateMovement")]
        private static class Patch_Actor_UpdateMovement
        {
            private static bool Prefix(Actor __instance, out Actor __state)
            {
                __state = updateMovementInProgressActor;
                if (__instance == null || Plugin.LodManager == null)
                {
                    updateMovementInProgressActor = __instance;
                    return true;
                }
                if (Plugin.LodManager.IsSuppressingMovement(__instance))
                    return false;
                updateMovementInProgressActor = __instance;
                return true;
            }

            private static void Postfix(Actor __instance, Actor __state)
            {
                updateMovementInProgressActor = __state;
                if (__instance == null) return;
                if (pendingSafeStandPos.TryGetValue(__instance, out Vector3 safePos))
                {
                    pendingSafeStandPos.Remove(__instance);
                    if (!__instance.dead && !__instance.fallenOver)
                    {
                        __instance.SetPositionAndRotation(safePos, __instance.transform.rotation);
                        RefreshActorCoyoteTime(__instance);
                    }
                }
            }

            private static Exception Finalizer(Exception __exception, Actor __state)
            {
                updateMovementInProgressActor = __state;
                return __exception;
            }
        }

        // Suppress vanilla AI firing while Delirium owns the ragdoll or right after getting up (prevents instant post-fall shots before aiming)
        [HarmonyPatch(typeof(Actor), "CanFireWeapon")]
        private static class Patch_Actor_CanFireWeapon
        {
            private static bool Prefix(Actor __instance, ref bool __result)
            {
                if (__instance == null || Plugin.LodManager == null) return true;
                if (Plugin.LodManager.IsSuppressingWeaponFire(__instance) || IsPostRecoveryFireBlocked(__instance))
                {
                    __result = false;
                    return false;
                }
                return true;
            }
        }

        // Prevent automatic magazine reloads while a bot is wounded, staggering, crawling, or fallen
        [HarmonyPatch(typeof(Weapon), nameof(Weapon.Reload))]
        private static class Patch_Weapon_Reload
        {
            private static bool Prefix(Weapon __instance)
            {
                if (__instance == null || Plugin.LodManager == null || !Plugin.ConfigInstance.Enabled.Value) return true;
                var user = __instance.user;
                if (user != null && Plugin.LodManager.IsSuppressingReload(user))
                {
                    return false;
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(Weapon), "AutoReload")]
        private static class Patch_Weapon_AutoReload
        {
            private static bool Prefix(Weapon __instance)
            {
                if (__instance == null || Plugin.LodManager == null || !Plugin.ConfigInstance.Enabled.Value) return true;
                var user = __instance.user;
                if (user != null && Plugin.LodManager.IsSuppressingReload(user))
                {
                    return false;
                }
                return true;
            }
        }

        // 5a. Briefly defer weapon destruction on sudden death when startled reflex blind-fire triggers
        [HarmonyPatch(typeof(Actor), nameof(Actor.DropWeapon))]
        private static class Patch_Actor_DropWeapon
        {
            private static bool Prefix(Actor __instance, int slot)
            {
                if (ActorRagdollController.IsAllowingDeferredDrop) return true;
                if (__instance == null || Plugin.LodManager == null || Plugin.ConfigInstance == null) return true;
                if (!Plugin.ConfigInstance.Enabled.Value || !Plugin.ConfigInstance.EnableBlindFire.Value) return true;
                if (ActorManager.instance != null && __instance == ActorManager.instance.player) return true;
                if (!__instance.dead || __instance.IsSeated()) return true;
                if (slot < 0 || __instance.weapons == null || slot >= __instance.weapons.Length) return true;

                Weapon w = __instance.weapons[slot];
                if (w == null || w != __instance.activeWeapon) return true;
                if (!ActorRagdollController.IsEligibleBlindFireWeapon(w)) return true;

                var ctrl = Plugin.LodManager.TryAcquireForFallOrDeath(__instance);
                if (ctrl != null && ctrl.TryDeferWeaponDropForBlindFire(w, slot))
                {
                    return false;
                }
                return true;
            }
        }

        // 5b. Prevent ActiveRaggy & Unity PhysX from fighting or resetting Delirium-controlled ragdolls
        [HarmonyPatch(typeof(ActiveRaggy), nameof(ActiveRaggy.Ragdoll))]
        private static class Patch_ActiveRaggy_Ragdoll
        {
            private static bool Prefix(ActiveRaggy __instance)
            {
                if (__instance == null || Plugin.LodManager == null) return true;
                return !Plugin.LodManager.IsSimulatingRaggy(__instance);
            }
        }

        [HarmonyPatch(typeof(ActiveRaggy), "Update")]
        private static class Patch_ActiveRaggy_Update
        {
            private static bool Prefix(ActiveRaggy __instance)
            {
                if (__instance == null || Plugin.LodManager == null) return true;
                return !Plugin.LodManager.IsOwnedByDelirium(__instance);
            }
        }

        [HarmonyPatch(typeof(ActiveRaggy), "LateUpdate")]
        private static class Patch_ActiveRaggy_LateUpdate
        {
            private static bool Prefix(ActiveRaggy __instance)
            {
                if (__instance == null || Plugin.LodManager == null) return true;
                return !Plugin.LodManager.IsOwnedByDelirium(__instance);
            }
        }

        [HarmonyPatch(typeof(Actor), nameof(Actor.ApplyRigidbodyForce))]
        private static class Patch_Actor_ApplyRigidbodyForce
        {
            private static bool Prefix(Actor __instance)
            {
                if (__instance == null || Plugin.LodManager == null || !Plugin.ConfigInstance.Enabled.Value) return true;
                if (__instance == damageInProgressActor && Plugin.LodManager.IsWithinLodRange(__instance)) return false;
                return !Plugin.LodManager.IsOwnedByDelirium(__instance.ragdoll);
            }
        }

        // 6. Clean lifecycle cleanup on respawn, seat entry, skin change, deactivate
        [HarmonyPatch(typeof(Actor), nameof(Actor.SpawnAt))]
        private static class Patch_Actor_SpawnAt
        {
            private static void Prefix(Actor __instance)
            {
                Plugin.LodManager?.ReleaseActor(__instance, restoreGame: false);
                Plugin.LodManager?.ResetHealthState(__instance);
            }

            private static void Postfix(Actor __instance)
            {
                Plugin.TestArenaManager?.OnActorSpawned(__instance);
            }
        }

        [HarmonyPatch(typeof(Actor), nameof(Actor.SetModelSkin))]
        private static class Patch_Actor_SetModelSkin
        {
            private static void Prefix(Actor __instance)
            {
                if (__instance == null || Plugin.LodManager == null) return;
                // ActorManager.ApplyOverrideActorSkin only swaps sharedMesh & materials on the SAME ragdoll skeleton.
                // Never tear down an active/dying/dead Delirium ragdoll when a Gore/Dismemberment mutator swaps skins on death!
                if (__instance.dead) return;
                if (Plugin.LodManager.TryGetController(__instance, out var ctrl) && (ctrl.IsSimulating || ctrl.IsDeadOrFrozen))
                    return;
                Plugin.LodManager.ReleaseActor(__instance, restoreGame: true);
            }
        }

        [HarmonyPatch(typeof(Actor), nameof(Actor.EnterSeat))]
        private static class Patch_Actor_EnterSeat
        {
            private static void Prefix(Actor __instance) => Plugin.LodManager?.ReleaseActor(__instance, restoreGame: true);
        }

        [HarmonyPatch(typeof(Actor), nameof(Actor.Deactivate))]
        private static class Patch_Actor_Deactivate
        {
            private static void Prefix(Actor __instance)
            {
                Plugin.LodManager?.ReleaseActor(__instance, restoreGame: false);
                Plugin.LodManager?.ResetHealthState(__instance);
            }
        }

        // 7. ActorManager.Explode -> wake nearby corpses & catch knocked-down actors (alive hits are already handled by Patch_Actor_Damage!)
        [HarmonyPatch(typeof(ActorManager), nameof(ActorManager.Explode), new[] { typeof(ExplosionInfo), typeof(bool) })]
        private static class Patch_ActorManager_Explode
        {
            private static void Postfix(ExplosionInfo info)
            {
                if (Plugin.LodManager == null || !Plugin.ConfigInstance.Enabled.Value) return;
                var am = ActorManager.instance;
                if (am == null || info.configuration == null) return;

                // Ignore zero-force/zero-damage explosions (smoke grenades, flashbangs, cosmetic blasts)
                if (info.configuration.force <= 1f && info.configuration.damage <= 1f && info.configuration.balanceDamage <= 1f)
                    return;

                float radius = Mathf.Max(info.configuration.balanceRange, info.configuration.damageRange);
                if (radius <= 0.5f) return;

                var nearby = ActorManager.ActorsInRange(info.point, radius);
                if (nearby == null) return;

                float rawForce = info.configuration.force;
                Vector3 blastOrigin = info.point + Vector3.up * 0.25f;
                const int worldMask = 1 << 0;

                for (int i = 0; i < nearby.Count; i++)
                {
                    var actor = nearby[i];
                    if (actor == null || actor.IsSeated()) continue;

                    // Alive actors genuinely hit by the blast already received ApplyExplosion via Patch_Actor_Damage.
                    // Never knock down unhit/behind-wall/friendly-fire-immune alive bots! Only catch corpses or already-fallen bots with clear LOS.
                    if (!actor.dead && !actor.fallenOver) continue;
                    if (actor.dead && !Plugin.ConfigInstance.EnableCorpseShootAndWake.Value) continue;

                    Vector3 targetPos = actor.CenterPosition();
                    if (Physics.Linecast(blastOrigin, targetPos, worldMask, QueryTriggerInteraction.Ignore))
                        continue;

                    var ctrl = actor.dead
                        ? Plugin.LodManager.TryAcquireOrWakeCorpse(actor)
                        : Plugin.LodManager.TryAcquireForFallOrDeath(actor);
                    ctrl?.ApplyExplosion(info.point, radius, rawForce, fatal: actor.dead, isAlreadyNormalizedSpeed: false);
                }
            }
        }

        // 8. Projectile.Travel -> lightweight near-miss flinch detection for nearby standing alive bots
        [HarmonyPatch(typeof(Projectile), "Travel")]
        private static class Patch_Projectile_Travel
        {
            private static readonly System.Reflection.FieldInfo OwnerTeamField =
                AccessTools.Field(typeof(Projectile), "ownerTeam");

            private static void Postfix(Projectile __instance, Vector3 delta, bool __result)
            {
                if (__result || __instance == null || Plugin.LodManager == null) return;
                var cfg = Plugin.ConfigInstance;
                if (!cfg.Enabled.Value || !cfg.EnableNearMissFlinch.Value) return;
                // Don't pull unshot bots into ragdoll if global muscle strength is too low to stay standing
                if (cfg.MuscleStrength.Value < 0.65f) return;

                var cam = Camera.main;
                if (cam == null) return;

                Vector3 tip = __instance.transform.position;
                float camLimit = cfg.NearMissDistanceLimit.Value;
                if ((tip - cam.transform.position).sqrMagnitude > camLimit * camLimit) return;

                float segLen = delta.magnitude;
                if (segLen < 0.05f) return;
                Vector3 start = tip - delta;
                Vector3 dir = delta / segLen;

                var am = ActorManager.instance;
                if (am == null || am.actors == null) return;

                int projTeam = __instance.killCredit != null
                    ? __instance.killCredit.team
                    : (OwnerTeamField != null ? (int)OwnerTeamField.GetValue(__instance) : -1);
                if (projTeam < 0) return;

                float radius = cfg.NearMissRadius.Value;
                float radiusSqr = radius * radius;
                float now = Time.time;
                const int worldMask = 1 << 0;

                for (int i = 0; i < am.actors.Count; i++)
                {
                    var actor = am.actors[i];
                    if (actor == null || actor.dead || actor.fallenOver || actor.IsSeated() || actor == am.player)
                        continue;
                    if (actor.team == projTeam)
                        continue;
                    // Only flinch standing, non-sprinting bots (crouching/proning/sprinting bots pulled into ragdoll trip & collapse!)
                    if (actor.stance != Actor.Stance.Stand)
                        continue;
                    if (actor.Velocity().sqrMagnitude > 2.2f * 2.2f)
                        continue;
                    // Don't interrupt wounded/crawling/surrendering bots with near-miss stagger takeover
                    if (Plugin.LodManager.TryGetHealthState(actor, out var hs) && hs.IsWounded)
                        continue;

                    if (nearMissCooldown.TryGetValue(actor, out float nextOk) && now < nextOk)
                        continue;

                    Vector3 targetPos = actor.CenterPosition() + Vector3.up * 0.35f;
                    Vector3 toTarget = targetPos - start;
                    float proj = Vector3.Dot(toTarget, dir);
                    if (proj < 0f || proj > segLen) continue;

                    Vector3 closest = start + dir * proj;
                    if ((targetPos - closest).sqrMagnitude <= radiusSqr)
                    {
                        // Only flinch bots ALREADY simulating in Delirium — never rip an unshot animated bot
                        // out of Ravenfield's animation controller into a full-body ragdoll on a missed bullet!
                        if (!Plugin.LodManager.TryGetController(actor, out var existingCtrl) || !existingCtrl.IsSimulating)
                            continue;
                        // Ignore bullets passing on the far side of a wall or cover
                        if (Physics.Linecast(closest, targetPos, worldMask, QueryTriggerInteraction.Ignore))
                            continue;
                        nearMissCooldown[actor] = now + 2.5f;
                        existingCtrl.ApplyNearMiss(start, dir);
                    }
                }
            }
        }

        // 9. Dedicated Test Arena & Playroom Mirror Map Picker injection & virtual MapDescriptor interception
        [HarmonyPatch(typeof(MapPicker), "GetBuiltInEntries")]
        private static class Patch_MapPicker_GetBuiltInEntries
        {
            private static void Postfix(ref List<IPickerEntryData> __result)
            {
                if (__result == null) return;
                bool hasArena = false;
                bool hasMirror = false;
                for (int i = 0; i < __result.Count; i++)
                {
                    if (__result[i] is MapEntryData existing)
                    {
                        if (TestArenaConstants.IsVirtualTestMapPath(existing.sceneName)) hasArena = true;
                        if (PlayroomMirrorDefinitions.IsVirtualMirrorMapPath(existing.sceneName)) hasMirror = true;
                    }
                }
                if (!hasArena) __result.Add(TestArenaConstants.CreateMapEntry());
                if (!hasMirror) __result.Add(PlayroomMirrorDefinitions.CreateMapEntry());
            }
        }

        [HarmonyPatch(typeof(MapDescriptor), nameof(MapDescriptor.LoadFile))]
        private static class Patch_MapDescriptor_LoadFile
        {
            private static bool Prefix(string filePath, ref MapDescriptor.ParseResult __result)
            {
                if (TestArenaConstants.IsVirtualTestMapPath(filePath))
                {
                    __result = new MapDescriptor.ParseResult(null, new TestArenaSceneConstructor());
                    return false;
                }
                if (PlayroomMirrorDefinitions.IsVirtualMirrorMapPath(filePath))
                {
                    __result = new MapDescriptor.ParseResult(null, new PlayroomMirrorSceneConstructor());
                    return false;
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(MapEntryData), "LoadOrGenerateMetaData")]
        private static class Patch_MapEntryData_LoadOrGenerateMetaData
        {
            private static bool Prefix(MapEntryData __instance, string fullScenePath)
            {
                if (__instance != null && (TestArenaConstants.IsVirtualTestMapPath(__instance.sceneName) ||
                                           TestArenaConstants.IsVirtualTestMapPath(fullScenePath) ||
                                           PlayroomMirrorDefinitions.IsVirtualMirrorMapPath(__instance.sceneName) ||
                                           PlayroomMirrorDefinitions.IsVirtualMirrorMapPath(fullScenePath)))
                {
                    __instance.hasLoadedMetaData = true;
                    return false;
                }
                return true;
            }
        }

        // 10. Stationary Dummy AI Lock (prevents scanning, crouching/proning, squad orders, vehicle boarding, and firing)
        [HarmonyPatch(typeof(AiActorController), nameof(AiActorController.TickAiCoroutines))]
        private static class Patch_AiActorController_TickAiCoroutines
        {
            private static bool Prefix(AiActorController __instance)
            {
                if (__instance == null || __instance.actor == null || Plugin.LodManager == null) return true;
                return !Plugin.LodManager.IsSuppressingAiBrain(__instance.actor);
            }
        }

        [HarmonyPatch(typeof(AiActorController), "UpdateStance")]
        private static class Patch_AiActorController_UpdateStance
        {
            private static bool Prefix(AiActorController __instance)
            {
                if (__instance == null || __instance.actor == null || Plugin.LodManager == null) return true;
                return !Plugin.LodManager.IsSuppressingAiBrain(__instance.actor);
            }
        }

        [HarmonyPatch(typeof(AiActorController), nameof(AiActorController.WantsToFire))]
        private static class Patch_AiActorController_WantsToFire
        {
            private static bool Prefix(AiActorController __instance, ref bool __result)
            {
                if (__instance == null || __instance.actor == null || Plugin.LodManager == null) return true;
                if (Plugin.LodManager.IsSuppressingWeaponFire(__instance.actor))
                {
                    __result = false;
                    return false;
                }
                return true;
            }
        }
    }
}
