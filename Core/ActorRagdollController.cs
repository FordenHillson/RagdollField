using System;
using System.Collections.Generic;
using DeliriumRavenfield.Config;
using UnityEngine;
using static Delirium.Native;

namespace DeliriumRavenfield.Core
{
    public enum RagdollPhase
    {
        Animated,
        ActiveStagger,
        ActiveFallen,
        PhysicsGetUp,
        BlendingToStand,
        WoundedStanding,
        WoundedCrawling,
        Surrendering,
        DyingStagger,
        DeadSimulating,
        DeadFrozen
    }

    public sealed class ActorRagdollController : IDisposable
    {
        public Actor Actor { get; }
        public RagdollPhase Phase { get; private set; } = RagdollPhase.Animated;
        public BodyHealthState HealthState { get; set; }
        public SharedWorldEntry WorldEntry { get; private set; }
        public IntPtr Agent { get; private set; }
        public IntPtr BuildPtr => build;
        public RigBuildResult LastRigSnapshot { get; private set; }
        public int BracingVehicleIndex { get; set; } = -1;
        public float BraceTimeLeft { get; set; }
        public string LastRigReport { get; private set; } = "";
        public string LastTakeoverReason { get; private set; } = "";
        public float DyingStaggerElapsed => dyingStaggerElapsed;
        public int DyingWoundPart => dyingWoundPart;
        public int DyingFollowUpHits => dyingFollowUpHits;
        public bool EnginePhysicsActive => enginePhysicsProxy.IsActive;
        public bool IsSyncLockstepControlled { get; set; }
        public Vector3 SyncVisualOffset { get; private set; }
        private bool buildOwnedByController = true;
        private bool worldOwnedByController = true;

        public bool IsSimulating =>
            Agent != IntPtr.Zero &&
            (Phase == RagdollPhase.ActiveStagger ||
             Phase == RagdollPhase.ActiveFallen ||
             Phase == RagdollPhase.PhysicsGetUp ||
             Phase == RagdollPhase.WoundedStanding ||
             Phase == RagdollPhase.WoundedCrawling ||
             Phase == RagdollPhase.Surrendering ||
             Phase == RagdollPhase.DyingStagger ||
             Phase == RagdollPhase.DeadSimulating);

        public bool SuppressMovement =>
            Phase == RagdollPhase.ActiveStagger ||
            Phase == RagdollPhase.ActiveFallen ||
            Phase == RagdollPhase.PhysicsGetUp ||
            Phase == RagdollPhase.BlendingToStand ||
            Phase == RagdollPhase.WoundedCrawling ||
            Phase == RagdollPhase.Surrendering;

        public bool SuppressWeaponFire =>
            Phase == RagdollPhase.ActiveStagger ||
            Phase == RagdollPhase.ActiveFallen ||
            Phase == RagdollPhase.PhysicsGetUp ||
            Phase == RagdollPhase.BlendingToStand ||
            Phase == RagdollPhase.WoundedStanding ||
            Phase == RagdollPhase.WoundedCrawling ||
            Phase == RagdollPhase.Surrendering;

        public bool IsControllingActor => SuppressMovement;

        public bool IsDeadOrFrozen =>
            Phase == RagdollPhase.DyingStagger ||
            Phase == RagdollPhase.DeadSimulating ||
            Phase == RagdollPhase.DeadFrozen;

        public bool TryGetHeadWorldPosition(out Vector3 headPos, out float agentScale)
        {
            headPos = Vector3.zero;
            agentScale = scale > 0.1f ? scale : 1f;
            if (!IsSimulating || Agent == IntPtr.Zero) return false;
            var arr = new float[3];
            if (nm_agent_get_part_transform(Agent, 12, arr, null) < 0) return false;
            headPos = ToUnityVec(arr);
            if (IsSyncLockstepControlled) headPos += SyncVisualOffset;
            return true;
        }

        public float DeadElapsed => deadElapsed;
        public bool IsDeadSafeToFreeze =>
            Phase == RagdollPhase.DeadSimulating &&
            deadRelaxed &&
            deadLastOnGround &&
            deadElapsed >= 0.90f &&
            Mathf.Abs(lastComVel.y) < 0.18f &&
            lastComVel.magnitude < Mathf.Max(config.FreezeDeadVelocityThreshold.Value * 1.5f, 0.35f);

        public bool SuppressVanillaGetUp =>
            Phase == RagdollPhase.ActiveStagger ||
            Phase == RagdollPhase.ActiveFallen ||
            Phase == RagdollPhase.PhysicsGetUp ||
            Phase == RagdollPhase.WoundedStanding ||
            Phase == RagdollPhase.WoundedCrawling ||
            Phase == RagdollPhase.Surrendering;

        public bool IsPlayer => Actor != null && ActorManager.instance != null && Actor == ActorManager.instance.player;

        private readonly DeliriumRuntime runtime;
        private readonly ModConfig config;
        private static readonly System.Reflection.MethodInfo ActorGetUpMethod =
            HarmonyLib.AccessTools.Method(typeof(Actor), "GetUp");
        private static readonly System.Reflection.FieldInfo ForceAnimatorNeverCullField =
            HarmonyLib.AccessTools.Field(typeof(Actor), "forceAnimatorNeverCull");
        private static readonly System.Reflection.FieldInfo ActiveRaggyAnimatedRenderersField =
            HarmonyLib.AccessTools.Field(typeof(ActiveRaggy), "animatedRenderers");
        private static readonly int AnimParRagdolled = Animator.StringToHash("ragdolled");
        private static readonly int AnimParOnBack = Animator.StringToHash("onBack");
        private const int RagdollAnimLayer = 2;

        private IntPtr build;
        private IntPtr rig;
        private float scale = 1f;
        private Transform hips;
        private Transform[] bones;
        private float[] poseBuf;
        private float[] frameBuf;
        private readonly List<Rigidbody> kinematicBodies = new List<Rigidbody>();
        private readonly EnginePhysicsProxy enginePhysicsProxy = new EnginePhysicsProxy();

        // State timers
        private float staggerElapsed;
        private float pendingWoundedTransitionTimer;
        private bool aliveLeanArmed;
        private bool aliveLeanStopSent;
        private Vector3 aliveStaggerDir = Vector3.forward;
        private float aliveLeanAmount = 0.55f;
        private float aliveLeanDuration = 0.45f;
        private float settledElapsed;
        private float fallenElapsed;
        private float fallenStillElapsed;
        private float fallenGroundedElapsed;
        private float fallenLedgeHangElapsed;
        private Vector3 fallenAnchorPos;
        private float fallenAnchorElapsed;
        private bool fallenTaskStopped;
        private bool fallenCatchFallSent;
        private float deadStillElapsed;
        private float deadElapsed;
        private bool deadRelaxed;
        private bool deadLastOnGround;
        private Vector3 deadAnchorPos;
        private float deadAnchorElapsed;
        private float dyingStaggerElapsed;
        private float dyingStaggerDuration;
        private bool dyingRelaxTriggered;
        private bool dyingLeanArmed;
        private Vector3 dyingStaggerDir = Vector3.forward;
        private float dyingLeanAmount = 0.75f;
        private int dyingFollowUpHits;
        private int dyingWoundPart = -1;
        private Vector3 dyingWoundLocalPos;
        private Vector3 dyingWoundLocalNormal = Vector3.forward;
        private float dyingBleedTimer;
        private float dyingBleedNextPulse;
        private float dyingBleedEndTime;
        private int dyingBleedPulseCount;
        private bool dyingCollapseActive;
        private float worldReanchorCooldown;
        private bool deathAgonyScheduled;
        private bool deathAgonyActive;
        private bool deathAgonyDone;
        private int deathAgonyStyle;
        private float deathAgonyDuration;
        private float deathAgonyElapsed;
        private float deathAgonyNextUpdate;
        private float deathAgonyAsymmetry;
        private float lastNearMissTime = -10f;
        private float burstImpulseUsed;
        private float lastShotTaskTime = -10f;
        private float lastShotHitTime = -10f;
        private int consecutiveRapidHits;
        private int consecutiveAliveHits;
        private int lastExplosionFrame = -1;
        private bool wasFallenBeforeTakeover;
        private Vector3 lastComPos;
        private Vector3 lastComVel;
        private readonly float[] partMasses = new float[21];

        // Keep bot's active weapon glued to the ragdoll hand during ActiveStagger / Wounded / BlindFire (prevents floating gun!)
        public static bool IsAllowingDeferredDrop { get; private set; }
        public static void SetAllowDeferredDrop(bool allow) => IsAllowingDeferredDrop = allow;
        private readonly WoundedCombatController woundedCombat;
        private string activeWoundedBehavior;
        private float lastAppliedMuscleStrength = -1f;
        private Vector3 surrenderAnchorPos;
        private float woundedCrawlSyncTimer;
        private float woundedGroundSettledElapsed;
        private readonly byte[] feedbackBuf = new byte[64];
        private Transform[] animatedBones;
        private float[] incomingBuf;
        private bool partialKeyframeActive;
        private string partialKeyframeMask;
        private float hopBouncePhase;
        private Transform trackedWeaponParent;
        private Transform weaponParentSavedParent;
        private Transform weaponRagdollHand;
        private Vector3 weaponParentSavedLocalPos;
        private Quaternion weaponParentSavedLocalRot;
        private Vector3 weaponParentSavedLocalScale = Vector3.one;
        private Vector3 weaponHandOffsetPos;
        private Quaternion weaponHandOffsetRot = Quaternion.identity;
        private bool hasCachedWeaponGripOffset;
        private Vector3 cachedWeaponGripPos;
        private Quaternion cachedWeaponGripRot = Quaternion.identity;
        private bool weaponAttachedToRagdoll;
        private bool weaponHiddenByFallback;

        // Startled reflex accidental discharge ("ปืนลั่น") during stagger / sudden fall / fatal hit
        private Weapon blindFireWeapon;
        private int blindFireDeferredSlot = -1;
        private bool blindFirePendingStart;
        private bool blindFireActive;
        private bool blindFireForcesFall;
        private bool blindFireTriggeredThisStagger;
        private float blindFireElapsed;
        private float blindFireDuration;
        private float blindFireNextShotTime;
        private int blindFireShotsFired;
        private int blindFireMaxShots;
        private Quaternion blindFireTwitchRot = Quaternion.identity;

        // Downed random roll: aim & shoot (supine sit-up / prone push-up) vs natural ground writhing/clutching
        private bool downedFightBackRolled;
        private bool downedFightBackActive;
        private bool downedFightBackClutchLeft;
        private float downedFightBackElapsed;
        private int downedFightBackMaxBursts;
        private float downedWritheDuration;
        private float downedWritheHunch;
        private float downedWritheSide;
        private int downedWritheStyle;
        private bool activeFallenBehaviorActive;
        // Standing stagger / dying stagger defiant fight-back ("ฮึดสู้": left arm clutches wound + right arm aims & shoots back)
        private bool staggerDefiantFightBack;

        // Subtle downed chest breathing animation (localScale on Chest/UpperChest bones)
        private int[] chestBoneIndices;
        private Vector3[] chestBaseLocalScales;
        private float breathingPhase;
        private float breathingWeight;

        // Pure-Delirium physics get-up (getup.net + procedural upright assist fallback)
        private static string resolvedGetUpNetPath;
        private static bool getUpNetPathChecked;
        private float physicsGetUpElapsed;
        private float physicsGetUpStandingElapsed;
        private bool physicsGetUpFallbackActive;
        private float physicsGetUpFallbackElapsed;

        // Smooth blend from gun-holding/aiming animation INTO Delirium stagger (eliminates 1-frame snap)
        private Quaternion entryStartRootRot;
        private Quaternion[] entryStartLocalRot;
        private bool[] boneIsUpperLimb;
        private float entryBlendTimer;
        private float entryBlendDuration;
        private float armFollowTimer;
        private float armFollowDuration;
        private bool hasIncomingArmFollow;

        // Smooth blend back to standing animation (for alive bots that recovered without falling)
        private Transform animBlendHips;
        private Transform[] animBlendBones;
        private Quaternion[] animBlendStartRot;
        private Vector3 animBlendStartHipPos;
        private Quaternion animBlendStartHipRot;
        private float blendTimer;
        private float blendDuration;

        public ActorRagdollController(Actor actor, DeliriumRuntime runtime, ModConfig config)
        {
            Actor = actor;
            this.runtime = runtime;
            this.config = config;
            woundedCombat = new WoundedCombatController(actor, config);
        }

        public static bool IsGroundOrIncapacitatedCondition(WoundedCondition cond)
        {
            return cond == WoundedCondition.CrawlingOneLeg ||
                   cond == WoundedCondition.CrawlingTwoLegs ||
                   cond == WoundedCondition.FallenStomachClutch ||
                   cond == WoundedCondition.SurrenderingGround;
        }

        public static bool IsVanillaGetUpInProgress(Actor actor)
        {
            if (actor == null || actor.dead) return false;
            if (actor.fallenOver && (actor.wantsToGetUp || !actor.getupAction.TrueDone()))
                return true;
            if (actor.ragdoll != null)
            {
                var st = actor.ragdoll.state;
                if (st == ActiveRaggy.State.PreInterpolate || st == ActiveRaggy.State.Interpolate)
                    return true;
            }
            return false;
        }

        public static void CancelVanillaGetUpState(Actor actor)
        {
            if (actor == null) return;
            try
            {
                actor.getupAction.Stop();
                actor.wantsToGetUp = false;
                if (actor.ragdoll != null)
                {
                    var st = actor.ragdoll.state;
                    if (st == ActiveRaggy.State.PreInterpolate || st == ActiveRaggy.State.Interpolate)
                    {
                        actor.ragdoll.StopAllCoroutines();
                    }
                }
            }
            catch { }
        }

        public bool EnsureTakenOver(bool startBalanced, bool alreadyFallen)
        {
            if (IsSimulating) return true;
            if (Actor == null || Actor.ragdoll == null || Actor.ragdoll.ragdollObject == null || !runtime.IsReady)
                return false;

            if (Phase == RagdollPhase.BlendingToStand)
            {
                animBlendBones = null;
            }
            if (Phase == RagdollPhase.DeadFrozen)
            {
                // Re-animating a previously frozen corpse is rare; destroy old state cleanly first
                ReleaseNativeOnly();
            }

            try
            {
                // 1. Capture ActiveRaggy state BEFORE cancelling any in-progress vanilla GetUp so we never
                // overwrite the live fallen/rising ragdollTransforms with animatedObject's standing pose!
                ActiveRaggy.State prevRaggyState = Actor.ragdoll.state;
                CancelVanillaGetUpState(Actor);
                wasFallenBeforeTakeover = alreadyFallen || Actor.fallenOver || prevRaggyState != ActiveRaggy.State.Animate;
                if (prevRaggyState == ActiveRaggy.State.PreInterpolate || prevRaggyState == ActiveRaggy.State.Interpolate)
                {
                    Actor.ragdoll.state = ActiveRaggy.State.Ragdoll;
                    Actor.ragdoll.ragdollObject.SetActive(true);
                    if (Actor.ragdoll.autoDisableColliders && Actor.ragdoll.animatedColliders != null)
                    {
                        for (int ci = 0; ci < Actor.ragdoll.animatedColliders.Length; ci++)
                        {
                            var c = Actor.ragdoll.animatedColliders[ci];
                            if (c != null) c.enabled = false;
                        }
                    }
                    if (Actor.ragdoll.controlRenderers)
                    {
                        if (ActiveRaggyAnimatedRenderersField?.GetValue(Actor.ragdoll) is Renderer[] animRenderers)
                        {
                            for (int ri = 0; ri < animRenderers.Length; ri++)
                            {
                                var r = animRenderers[ri];
                                if (r != null) r.enabled = false;
                            }
                        }
                        if (Actor.skinnedRenderer != null)
                            Actor.skinnedRenderer.enabled = false;
                    }
                    if (Actor.skinnedRendererRagdoll != null)
                        Actor.skinnedRendererRagdoll.enabled = true;
                    Physics.SyncTransforms();
                }
                else if (!Actor.ragdoll.IsRagdoll())
                {
                    Actor.ragdoll.Ragdoll(Actor.Velocity());
                }

                // 2. Freeze Unity PhysX rigidbodies on ragdollObject so ConfigurableJoints never fight Delirium
                FreezeRagdollRigidbodies();
                EnsureRagdollCollidersEnabled();
                EnsureRagdollRenderersNeverCull();

                // Sample ground height ONCE and use the exact same groundY for rig build, world, and agent creation
                Physics.SyncTransforms();
                Vector3 approxHipPos = Actor.hipRigidbody != null ? Actor.hipRigidbody.transform.position : Actor.CenterPosition();
                float groundY = runtime.SampleGroundHeight(approxHipPos, Actor.transform, Actor.transform.position.y);

                // 3. Map Ravenfield ragdoll skeleton & build fitted Delirium body
                var rigBuild = runtime.SkeletonMapper.BuildRigForActor(Actor, runtime.BaseBuild, groundY);
                if (rigBuild == null)
                {
                    bool wake = Actor.dead || Actor.fallenOver || Actor.ragdoll.IsRagdoll();
                    RestoreRagdollRigidbodies(wakeUp: wake, inheritVelocity: wake ? (Vector3?)Actor.Velocity() : null);
                    return false;
                }

                hips = rigBuild.Hips;
                bones = rigBuild.Bones;
                build = rigBuild.Build;
                buildOwnedByController = true;
                scale = rigBuild.Scale;
                LastRigReport = rigBuild.CheckReport ?? "";
                LastRigSnapshot = rigBuild;
                CachePartMasses();

                // 4. Acquire spatial shared Delirium World (static BVH + floor)
                int sceneId = Actor.gameObject.scene.GetHashCode();
                WorldEntry = runtime.AcquireWorld(hips.position, groundY, Actor.transform, scale, sceneId);

                // 5. Create Delirium Agent and Rig
                float[] spawnPos = ToNmVec(new Vector3(hips.position.x, groundY, hips.position.z));
                Agent = nm_agent_create(build, spawnPos, 0f, UnityEngine.Random.value);
                if (Agent == IntPtr.Zero)
                    throw new Exception($"nm_agent_create failed: {LastError()}");

                ApplyAgentConfig();

                rig = nm_rig_create(Agent, bones.Length, rigBuild.Parents, rigBuild.RestFrames, rigBuild.Parts);
                if (rig == IntPtr.Zero)
                    throw new Exception($"nm_rig_create failed: {LastError()}");

                poseBuf = new float[bones.Length * 4 + 3];
                frameBuf = new float[bones.Length * 7];
                incomingBuf = new float[bones.Length * 7];
                animatedBones = new Transform[bones.Length];
                for (int bi = 0; bi < bones.Length; bi++)
                {
                    if (bones[bi] == null) continue;
                    try { animatedBones[bi] = Actor.ragdoll.RagdollToAnimated(bones[bi]); } catch { }
                }
                CacheChestBonesForBreathing(rigBuild.Parts);

                // 6. Seamless takeover from current Unity pose & velocity (zero snap!)
                CaptureCurrentFrames(frameBuf);
                Check(nm_rig_take(rig, Agent, frameBuf, null, 0f), "nm_rig_take");

                // 6b. Build Delirium EnginePhysics kinematic colliders for Unity prop/trigger interaction
                if (config.EnableEnginePhysicsColliders.Value)
                {
                    enginePhysicsProxy.Build(Actor, Agent, build, scale);
                }

                // Snapshot current animated gun-holding pose for smooth entry blend
                // (full smooth blend + upper-arm follow on alive stagger; brief 0.06s anti-pop blend on death)
                CaptureEntryPoseSnapshot(rigBuild.Parts,
                    isAliveStagger: startBalanced && !Actor.dead && !wasFallenBeforeTakeover,
                    isDeathTakeover: Actor.dead);

                Vector3 vel = Actor.Velocity();
                if (vel.sqrMagnitude > 0.01f)
                {
                    if (vel.magnitude > 8f) vel = vel.normalized * 8f;
                    nm_agent_add_velocity(Agent, ToNmVec(vel));
                }

                if (startBalanced)
                {
                    SendSimpleMessage("bodyBalance");
                }

                staggerElapsed = 0f;
                settledElapsed = 0f;
                fallenElapsed = 0f;
                fallenStillElapsed = 0f;
                fallenGroundedElapsed = 0f;
                fallenLedgeHangElapsed = 0f;
                woundedGroundSettledElapsed = 0f;
                fallenAnchorPos = hips != null ? hips.position : Actor.transform.position;
                fallenAnchorElapsed = 0f;
                fallenTaskStopped = false;
                fallenCatchFallSent = false;
                deadStillElapsed = 0f;
                deadElapsed = 0f;
                deadRelaxed = false;
                deadLastOnGround = false;
                deadAnchorElapsed = 0f;
                worldReanchorCooldown = 0.5f;
                ResetDyingStaggerState();
                ResetDeathAgonyState();
                ResetDownedFightBackState();
                staggerDefiantFightBack = false;
                blindFireForcesFall = false;
                blindFireTriggeredThisStagger = false;
                burstImpulseUsed = 0f;
                lastShotTaskTime = -10f;
                lastShotHitTime = -10f;
                consecutiveRapidHits = 0;
                consecutiveAliveHits = 0;
                BracingVehicleIndex = -1;

                // Capture clean standing grip offset right away before Animator/ragdoll layers diverge
                if (!Actor.dead && !wasFallenBeforeTakeover && !IsPlayer)
                {
                    CaptureWeaponForRagdollHand(allowDeadWeapon: false);
                    RestoreWeaponParentTransform();
                }

                if (Actor.dead)
                {
                    if (startBalanced && !wasFallenBeforeTakeover)
                    {
                        // Standing fatal hit that may enter DyingStagger: keep muscles & env reactions alive!
                        nm_agent_set_dead(Agent, 0);
                        Phase = RagdollPhase.DyingStagger;
                    }
                    else
                    {
                        nm_agent_set_dead(Agent, 1);
                        nm_agent_set_reactions(Agent, 0);
                        Phase = RagdollPhase.DeadSimulating;
                    }
                }
                else if (wasFallenBeforeTakeover)
                {
                    Phase = RagdollPhase.ActiveFallen;
                }
                else
                {
                    Phase = RagdollPhase.ActiveStagger;
                    CaptureWeaponForRagdollHand();
                }

                if (config.DebugLog.Value)
                    Plugin.Log.LogInfo($"[Delirium] Takeover {Actor.name} -> {Phase} (src={LastTakeoverReason}, skin={rigBuild.SkinKey}, bones={bones.Length}, scale={scale:F2})");

                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[Delirium] Failed takeover for {Actor?.name}: {ex.Message}");
                ReleaseNativeOnly();
                bool wake = Actor != null && (Actor.dead || Actor.fallenOver || (Actor.ragdoll != null && Actor.ragdoll.IsRagdoll()));
                RestoreRagdollRigidbodies(wakeUp: wake, inheritVelocity: wake ? (Vector3?)Actor.Velocity() : null);
                Phase = RagdollPhase.Animated;
                return false;
            }
        }

        /// <summary>
        /// Deterministic Playroom Lockstep Takeover: binds this actor to the dedicated Playroom mirror NmWorld
        /// at NM origin (z = 0) with visual shift +visualOffset (MirrorOrigin), supporting Exact Homer Parity or
        /// fitted Ravenfield Soldier mode with zero auto-getup / zero extra Ravenfield tasks.
        /// </summary>
        public bool EnsureTakenOverForPlayroomSync(
            SharedWorldEntry mirrorWorld,
            Vector3 visualOffset,
            Sync.SyncParityMode parityMode,
            Vector3 startNm,
            float yaw,
            float seed,
            float strength,
            int reactions,
            float[] initialFrames,
            int initialParts)
        {
            if (Actor == null || Actor.ragdoll == null || Actor.ragdoll.ragdollObject == null || !runtime.IsReady || mirrorWorld == null)
                return false;

            ReleaseNativeOnly();
            animBlendBones = null;

            try
            {
                // Compute EXACT facing mathematically from Playroom's live Thigh_Left (part 1) & Thigh_Right (part 4)
                // so the Soldier's bind pose ALWAYS matches Playroom's exact heading (even after reset_here/rotation!).
                Vector3 syncFacing = Quaternion.Euler(0f, -yaw * Mathf.Rad2Deg, 0f) * TestArena.PlayroomMirrorDefinitions.BotSpawnDir;
                if (initialFrames != null && initialParts >= 7 && initialFrames.Length >= initialParts * 7)
                {
                    Vector3 pL = new Vector3(initialFrames[1 * 7 + 0], initialFrames[1 * 7 + 2], initialFrames[1 * 7 + 1]);
                    Vector3 pR = new Vector3(initialFrames[4 * 7 + 0], initialFrames[4 * 7 + 2], initialFrames[4 * 7 + 1]);
                    Vector3 right = Vector3.ProjectOnPlane(pR - pL, Vector3.up);
                    if (right.sqrMagnitude > 1e-4f)
                    {
                        Vector3 f = Vector3.Cross(right.normalized, Vector3.up);
                        if (f.sqrMagnitude > 1e-4f) syncFacing = f.normalized;
                    }
                }

                // Snap Actor transform cleanly to Playroom's spawn spot & heading BEFORE ragdolling so hitboxes align!
                Vector3 actorSpawnUnity = visualOffset + new Vector3(startNm.x, startNm.z, startNm.y);
                try
                {
                    Actor.SetPositionAndRotation(actorSpawnUnity, Quaternion.LookRotation(syncFacing, Vector3.up));
                }
                catch { }

                if (!Actor.ragdoll.IsRagdoll())
                    Actor.ragdoll.Ragdoll(Vector3.zero);

                // NEVER deactivate Actor.ragdoll.animatedObject (Ravenfield's ActiveRaggy.HumanBoneTransformRagdoll
                // queries animatedObject's Animator.GetBoneTransform every frame!). Only ensure renderer visibility.
                if (Actor.skinnedRenderer != null)
                    Actor.skinnedRenderer.enabled = false;
                if (Actor.skinnedRendererRagdoll != null)
                    Actor.skinnedRendererRagdoll.enabled = true;
                ClearPartialKeyframe();

                FreezeRagdollRigidbodies();
                EnsureRagdollCollidersEnabled();

                // Build Soldier bone hierarchy & upright bind-pose rest frames at groundY=0 facing exact Playroom heading
                var rigBuild = runtime.SkeletonMapper.BuildRigForActor(Actor, runtime.BaseBuild, 0f, syncFacing);
                if (rigBuild == null)
                {
                    RestoreRagdollRigidbodies();
                    return false;
                }

                hips = rigBuild.Hips;
                bones = rigBuild.Bones;
                LastRigReport = rigBuild.CheckReport ?? "";
                LastRigSnapshot = rigBuild;

                if (parityMode == Sync.SyncParityMode.ExactHomer)
                {
                    // Discard fitted soldier build and run Playroom's exact BaseBuild (homer-own.json)
                    if (rigBuild.Build != IntPtr.Zero) nm_build_destroy(rigBuild.Build);
                    build = runtime.BaseBuild;
                    buildOwnedByController = false;
                    scale = 1f;

                    if (initialFrames != null && initialParts > 0 && initialFrames.Length >= initialParts * 7)
                    {
                        Agent = nm_agent_create_exact(build, initialFrames, initialParts, yaw, seed);
                    }
                    else
                    {
                        Agent = nm_agent_create(build, new[] { startNm.x, startNm.y, startNm.z }, yaw, seed);
                    }
                }
                else
                {
                    build = rigBuild.Build;
                    buildOwnedByController = true;
                    scale = rigBuild.Scale;
                    Agent = nm_agent_create(build, new[] { startNm.x, startNm.y, startNm.z }, yaw, seed);
                }

                if (Agent == IntPtr.Zero)
                    throw new Exception($"nm_agent_create(_exact) failed: {LastError()}");

                CachePartMasses();
                nm_agent_set_strength(Agent, strength > 0.01f ? strength : 1f);
                nm_agent_set_reactions(Agent, reactions);
                nm_agent_set_dead(Agent, 0);

                // Align Soldier bind-pose RestFrames horizontally (XY) to Agent pelvis AND vertically (Z) to the
                // Agent's actual floor level under its feet — NEVER force Soldier's low root 'Bone' up onto Buttocks
                // (which sits 18-22 cm higher than 'Bone' and would float the Soldier's boots 20+ cm off the floor!).
                float[] alignedRest = new float[rigBuild.RestFrames.Length];
                Array.Copy(rigBuild.RestFrames, alignedRest, alignedRest.Length);
                var p0 = new float[3];
                if (nm_agent_get_part_transform(Agent, 0, p0, null) >= 0)
                {
                    int hipsBoneIdx = 0;
                    for (int bi = 0; bi < rigBuild.Parts.Length; bi++)
                    {
                        if (rigBuild.Parts[bi] == 0) { hipsBoneIdx = bi; break; }
                    }
                    float dx = p0[0] - alignedRest[hipsBoneIdx * 7 + 0];
                    float dy = p0[1] - alignedRest[hipsBoneIdx * 7 + 1];

                    // Compute exact floor Z under the physics feet (boot soles in alignedRest are already at z = 0)
                    float agentFloorZ = startNm.z;
                    var fL = new float[3];
                    var fR = new float[3];
                    var bL = new float[3];
                    var bR = new float[3];
                    bool hasL = nm_agent_get_part_transform(Agent, 3, fL, null) >= 0;
                    bool hasR = nm_agent_get_part_transform(Agent, 6, fR, null) >= 0;
                    if (hasL && hasR)
                    {
                        float halfZL = (nm_agent_get_part_body(Agent, 3, null, null, bL) == 2 && bL[2] > 0.01f) ? bL[2] : 0.043f;
                        float halfZR = (nm_agent_get_part_body(Agent, 6, null, null, bR) == 2 && bR[2] > 0.01f) ? bR[2] : 0.043f;
                        agentFloorZ = Mathf.Min(fL[2] - halfZL, fR[2] - halfZR);
                    }
                    float dz = agentFloorZ;

                    for (int bi = 0; bi < bones.Length; bi++)
                    {
                        alignedRest[bi * 7 + 0] += dx;
                        alignedRest[bi * 7 + 1] += dy;
                        alignedRest[bi * 7 + 2] += dz;
                    }
                }

                rig = nm_rig_create(Agent, bones.Length, rigBuild.Parents, alignedRest, rigBuild.Parts);
                if (rig == IntPtr.Zero)
                    throw new Exception($"nm_rig_create failed: {LastError()}");

                poseBuf = new float[bones.Length * 4 + 3];
                frameBuf = new float[bones.Length * 7];
                incomingBuf = new float[bones.Length * 7];
                animatedBones = new Transform[bones.Length];

                WorldEntry = mirrorWorld;
                worldOwnedByController = false;
                IsSyncLockstepControlled = true;
                SyncVisualOffset = visualOffset;
                entryBlendDuration = 0f;
                hasIncomingArmFollow = false;
                Phase = RagdollPhase.ActiveStagger;

                // Hide bot weapon cleanly during Playroom parity testing so limbs/joints are unobstructed
                RestoreWeaponParentTransform();
                if (Actor.HasUnholsteredWeapon() && Actor.activeWeapon != null)
                {
                    Actor.activeWeapon.gameObject.SetActive(false);
                    weaponHiddenByFallback = true;
                }

                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[Delirium] PlayroomSync takeover failed: {ex.Message}");
                ReleaseNativeOnly();
                RestoreRagdollRigidbodies();
                Phase = RagdollPhase.Animated;
                return false;
            }
        }

        private void ApplyAgentConfig()
        {
            float strength = config.MuscleStrength.Value;
            if (!Mathf.Approximately(strength, 1f))
                nm_agent_set_strength(Agent, strength);

            if (config.ArmsOutEarlyOnCar.Value)
            {
                nm_agent_set_override(Agent, "braceForImpact", "braceDistance", 1.3f);
                nm_agent_set_override(Agent, "braceForImpact", "targetPredictionTime", 0.45f);
            }

            ApplyEnvironmentReactionsBitmask(enabled: true);

            // Keep GTA IV / RDR2-authentic shockSpin torso twist on hard hits without wild helicopter spins or upward pops
            nm_agent_set_override(Agent, "shot", "shockSpinMax", 36f);
            nm_agent_set_override(Agent, "shot", "shockSpinMin", 12f);
            nm_agent_set_override(Agent, "shot", "shockSpinLiftForceMult", 0f);

            string rawOverrides = config.Overrides.Value;
            if (!string.IsNullOrWhiteSpace(rawOverrides))
            {
                foreach (var item in rawOverrides.Split(','))
                {
                    var kv = item.Split('=');
                    if (kv.Length != 2) continue;
                    var mp = kv[0].Trim().Split('.');
                    if (mp.Length == 2 && float.TryParse(kv[1].Trim(), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out float val))
                    {
                        nm_agent_set_override(Agent, mp[0].Trim(), mp[1].Trim(), val);
                    }
                }
            }
        }

        private void ApplyEnvironmentReactionsBitmask(bool enabled)
        {
            if (Agent == IntPtr.Zero) return;
            if (!enabled)
            {
                nm_agent_set_reactions(Agent, 0);
                return;
            }
            int xr = 0;
            if (config.EnableEnvironmentReactions.Value)
            {
                // Playroom environmental muscle reactions: wall/railing brace, ledge stumble, smart fall, look at hit
                xr |= NM_XR_WALL | NM_XR_LEDGE | NM_XR_SMART_FALL | NM_XR_LOOK_HIT;
            }
            if (config.EnableExtraReactions.Value)
            {
                xr |= NM_XR_WINDMILL | NM_XR_CURL_SHOT;
            }
            nm_agent_set_reactions(Agent, xr);
        }

        public void ApplyShot(DamageInfo info, bool fatal, bool alreadyDeadCorpse = false)
        {
            LastTakeoverReason = fatal ? "Shot(fatal)" : "Shot";
            if (IsSyncLockstepControlled && Plugin.PlayroomSync != null && Plugin.PlayroomSync.IsConnected)
            {
                Plugin.PlayroomSync.ForwardShot(this, info, fatal, null, HealthState);
                return;
            }

            // Check phase BEFORE EnsureTakenOver so 1-shot kills, DyingStagger follow-ups, and DeadFrozen wakes are distinguished cleanly!
            if (Phase == RagdollPhase.PhysicsGetUp)
            {
                CancelPhysicsGetUp(fallIfLow: true);
            }
            bool wasInDyingStagger = Phase == RagdollPhase.DyingStagger;
            bool wasFrozen = Phase == RagdollPhase.DeadFrozen;
            bool wasAlreadyDead = !wasInDyingStagger && (alreadyDeadCorpse || Phase == RagdollPhase.DeadSimulating || wasFrozen);
            bool wasStandingBeforeShot = Phase != RagdollPhase.ActiveFallen &&
                                         Phase != RagdollPhase.DeadSimulating &&
                                         Phase != RagdollPhase.DeadFrozen &&
                                         !Actor.fallenOver;
            bool wantBalancedTakeover = !wasAlreadyDead && (!fatal || (config.EnableDyingStagger.Value && !info.isCriticalHit && wasStandingBeforeShot));

            if (!EnsureTakenOver(startBalanced: wantBalancedTakeover, alreadyFallen: wasAlreadyDead || Actor.fallenOver)) return;

            // Release any active partial-ragdoll keyframe BEFORE applying shot impulses so pinned legs never fight or slingshot
            if (partialKeyframeActive || Phase == RagdollPhase.WoundedStanding)
            {
                ClearPartialKeyframe();
                StopActiveWoundedBehavior();
                ClampExcessRagdollVelocity(maxHorizSpeed: 3.2f, maxUpSpeed: 0.45f);
                if (!fatal && !wasAlreadyDead && Phase == RagdollPhase.WoundedStanding)
                    Phase = RagdollPhase.ActiveStagger;
            }

            Vector3 point = info.point;
            if (point == Vector3.zero && hips != null)
                point = hips.position + Vector3.up * 0.25f;
            var shot = WeaponForceNormalizer.NormalizeShot(info, config, ResolveShotFallbackDirection(info, point));

            int part = nm_agent_nearest_part(Agent, ToNmVec(point));
            if (part < 0 || part >= 21) part = 10; // default chest
            if (info.isCriticalHit) part = 12; // head
            Vector3 safePoint = ClampPointToLivePart(part, point);

            float now = Time.time;
            if (now - lastShotHitTime < 0.16f)
                consecutiveRapidHits++;
            else
                consecutiveRapidHits = 1;

            bool isAlive = !fatal && !Actor.dead;

            if (isAlive)
            {
                if (now - lastShotHitTime < 0.70f)
                    consecutiveAliveHits++;
                else
                    consecutiveAliveHits = 1;
            }
            lastShotHitTime = now;

            // Gentle attenuation only under extreme rapid fire so every round still visibly shoves the body along the bullet path!
            float rapidScale = consecutiveRapidHits <= 1
                ? 1f
                : Mathf.Lerp(0.94f, 0.78f, Mathf.Clamp01((consecutiveRapidHits - 1) / 6f));

            // Case 1: Follow-up bullet hitting a bot mid-DyingStagger (double-tap / finishing shots)
            if (wasInDyingStagger)
            {
                ApplyDyingFollowUpShot(shot, part, safePoint, info.isCriticalHit, rapidScale);
                return;
            }

            // Case 2: Already-dead corpse (including woken DeadFrozen corpses) taking extra bullets
            if (wasAlreadyDead)
            {
                if (wasFrozen || !deadRelaxed)
                {
                    MarkDead(keepEntryBlend: false);
                    GoFullyLimp();
                    deadRelaxed = true;
                }
                else if (deathAgonyActive && deathAgonyElapsed >= 0.35f)
                {
                    CancelDeathAgonyAndGoLimp();
                }

                EmitImpactBlood(safePoint, shot.Direction, heavy: true);

                float corpseDesired = shot.TotalImpulse * (wasFrozen ? 0.82f : 0.74f) * rapidScale;
                float corpseBudgeted = ConsumeBurstBudget(corpseDesired);
                ApplyNaturalDistributedImpulse(part, safePoint, shot.Direction, corpseBudgeted, out float cLocal, out float cTorso);
                WeaponForceNormalizer.RecordTelemetry(shot, corpseBudgeted, cLocal, cTorso, part);
                deadStillElapsed = 0f;
                deadAnchorElapsed = 0f;
                deadAnchorPos = lastComPos;
                return;
            }

            // Case 3: Fresh fatal hit
            if (!isAlive)
            {
                bool canDyingStagger = ShouldEnterDyingStagger(part, info.isCriticalHit, isExplosion: false, wasStandingBeforeShot);
                if (canDyingStagger)
                {
                    StartDyingStagger(shot, part, safePoint, rapidScale);
                    return;
                }

                // Instant-kill fatal shot (headshots, already fallen, or chance miss):
                // Buckle legs immediately and fold upper body with heavy natural joint damping (GTA IV / RDR2 weight).
                MarkDead(keepEntryBlend: true);
                if (info.isCriticalHit || part == 12)
                {
                    StartHeadshotKneeBuckleCollapse(shot.Direction);
                    deadRelaxed = true;
                    ResetDeathAgonyState();
                }
                else
                {
                    StartNaturalDeathCollapse();
                    ScheduleDeathAgonyIfEligible(part, info.isCriticalHit, isExplosion: false);
                }
                TryTriggerReflexBlindFire(isDeathShot: true);

                float fatalBoost = Mathf.Lerp(0.84f, 1.08f, shot.Power01);
                float fatalDesired = shot.TotalImpulse * fatalBoost * rapidScale;
                float fatalBudgeted = ConsumeBurstBudget(fatalDesired);
                ApplyNaturalDistributedImpulse(part, safePoint, shot.Direction, fatalBudgeted, out float fLocal, out float fTorso);
                WeaponForceNormalizer.RecordTelemetry(shot, fatalBudgeted, fLocal, fTorso, part);
                return;
            }

            // Never let Rust independently flag a living Ravenfield actor as dead
            nm_agent_set_dead(Agent, 0);

            float hpRatio = Mathf.Clamp01(Actor.health / Mathf.Max(Actor.maxHealth, 1f));
            bool isStandingAlive = Phase != RagdollPhase.ActiveFallen && !Actor.fallenOver && Actor.balance > 0f && nm_agent_has_fallen(Agent) == 0;

            // Scale alive standing push dynamically with gun power so light SMG/Pistol rounds produce crisp
            // recoverable staggers (~22-36 Ns) while Rifles, Shotguns & Snipers drive heavy multi-step stumbles (~44-76 Ns)!
            float aliveScale = Mathf.Lerp(
                Mathf.Max(config.AliveShotPushScale.Value * 0.85f, 0.72f),
                Mathf.Min(Mathf.Max(config.AliveShotPushScale.Value, 0.78f) * 1.28f, 1.24f),
                shot.Power01);
            float baseAliveImp = shot.TotalImpulse * aliveScale;
            if (isStandingAlive)
                baseAliveImp = Mathf.Max(baseAliveImp, Mathf.Lerp(20f, 56f, shot.Power01) * config.ShotForceScale.Value);
            float desiredImpulse = (isStandingAlive ? baseAliveImp : shot.TotalImpulse * 0.88f) * rapidScale;

            // Apply sliding burst budget (protects against multi-pellet shotguns & extreme modded guns)
            float budgetedImpulse = ConsumeBurstBudget(desiredImpulse);

            // Brake opposing sprint velocity ONLY on the initial hit against a running bot (centered COM impulse, never kicking grounded feet!)
            if (isStandingAlive && consecutiveAliveHits <= 1)
                BrakeCounterRunningVelocity(shot.Direction, shot.Power01);

            // Distribute impulse by hit zone so standing shots drive BOTH localized hit-whip AND coherent COM pushback along bullet direction
            ApplyNaturalDistributedImpulse(part, safePoint, shot.Direction, budgetedImpulse, out float localImp, out float torsoImp, standingAlive: isStandingAlive);
            WeaponForceNormalizer.RecordTelemetry(shot, budgetedImpulse, localImp, torsoImp, part);

            // Consecutive hits progressively amplify backward stagger lean and drop upright resistance so repeated shots push them back naturally
            float followUpLeanBoost = 1f + 0.11f * Mathf.Min(Mathf.Max(consecutiveAliveHits - 1, 0), 3);
            Vector3 staggerDir = ComputeShotStaggerDirection(shot.Direction, part);
            float targetLeanAmount = Mathf.Clamp(Mathf.Lerp(0.18f, 0.60f, shot.Power01) * followUpLeanBoost, 0.16f, 0.70f);

            // Roll defiant fight-back ("ฮึดสู้": clutch wound with left hand, brace upright, visibly raise & aim right gun arm)
            bool suppressCombat = Plugin.LodManager != null && Plugin.LodManager.IsSuppressingWoundedCombat(Actor);
            if (isStandingAlive && !IsPlayer && !suppressCombat && !blindFireActive &&
                (HealthState == null || !HealthState.RightArmRuined) && woundedCombat.HasUsableFirearm())
            {
                if (consecutiveAliveHits <= 1)
                {
                    float chance = (HealthState != null && (HealthState.WoundedPostureStyle == 0 || HealthState.WoundedPostureStyle == 4)) ? 0.65f : 0.45f;
                    staggerDefiantFightBack = UnityEngine.Random.value <= chance;
                    if (staggerDefiantFightBack)
                        woundedCombat.Reset();
                }
            }
            else if (!isStandingAlive)
            {
                staggerDefiantFightBack = false;
            }

            // Delirium shottask.rs health thresholds:
            //   >= 100 : stayUpright + reachForWound + stagger/step to keep balance
            //   50..99 : shotRelax + catchFall (alive knockdown, can get back up)
            //   <  50  : fatal (Rust sets a.dead = true, disables get-up forever)
            float nmHealth;
            string weaponSet = shot.WeaponSet;
            if (isStandingAlive && hpRatio > 0.25f && consecutiveAliveHits < 4)
            {
                nmHealth = Mathf.Lerp(118f, 195f, hpRatio);
                float pwr = shot.Power01;
                float uprightFatigue = Mathf.Lerp(1f, 0.35f, Mathf.Clamp01((consecutiveAliveHits - 1) / 3f));
                nm_agent_set_override(Agent, "leanInDirection", "leanAmount", targetLeanAmount);
                nm_agent_set_override(Agent, "shot", "bodyStiffness", Mathf.Lerp(10.2f, 6.8f, pwr) * Mathf.Lerp(1f, 0.80f, 1f - uprightFatigue));
                nm_agent_set_override(Agent, "stayUpright", "stiffness", Mathf.Lerp(3.6f, 1.2f, pwr) * uprightFatigue);
                nm_agent_set_override(Agent, "shot", "noReachRight", staggerDefiantFightBack ? 1f : 0f);
                nm_agent_set_override(Agent, "shot", "useHeadLook", staggerDefiantFightBack ? 1f : 0f);
                float spinePain = staggerDefiantFightBack
                    ? -UnityEngine.Random.Range(0.55f, 1.05f)
                    : RollSignedSpinePainMultiplier(part, shot.Direction, pwr, isDyingStagger: false);
                nm_agent_set_override(Agent, "shot", "spinePainMultiplier", spinePain);
            }
            else
            {
                // Sustained burst (4+ hits) or low HP / broken balance: drops with catchFall while staying alive
                nmHealth = 82f;
                staggerDefiantFightBack = false;
                nm_agent_set_override(Agent, "shot", "noReachRight", 0f);
            }

            // Batch only same-frame multi-pellet shotgun hits (35ms), so every SMG/AR/LMG round fires ShotTask::next_hit!
            if (now - lastShotTaskTime >= 0.035f)
            {
                lastShotTaskTime = now;
                nm_agent_task_shot_force(Agent, WorldEntry.World, weaponSet, part, ToNmVec(safePoint), ToNmVec(shot.Direction), nmHealth, shot.TaskForce);
                nm_agent_set_dead(Agent, 0);
                // Immediately overwrite shottask's `hit.vel + d` lean vector with our clean bullet stagger direction
                if (isStandingAlive)
                    SendCleanLeanInDirection(staggerDir, targetLeanAmount);
            }
            ApplyLimbInjuryIfApplicable(part, Mathf.Lerp(0.18f, 0.42f, shot.Power01));

            staggerElapsed = 0f;
            settledElapsed = 0f;
            aliveLeanArmed = !isStandingAlive;
            aliveLeanStopSent = !isStandingAlive;
            aliveStaggerDir = staggerDir;
            aliveLeanAmount = targetLeanAmount;
            aliveLeanDuration = Mathf.Lerp(0.32f, 0.56f, shot.Power01);
            if (isStandingAlive && !blindFireActive && !staggerDefiantFightBack)
            {
                TryTriggerReflexBlindFire(isDeathShot: false);
            }
            if (Phase == RagdollPhase.ActiveFallen)
            {
                // Fresh hit while lying down resets settle timer slightly without locking them down forever
                fallenStillElapsed = 0f;
                fallenAnchorElapsed = 0f;
                fallenAnchorPos = lastComPos;
                fallenTaskStopped = false;
            }
        }

        // =========================================================================
        // Locational Health, Bleedout, Hopping, Crawling, Clutching & Surrender
        // =========================================================================

        public void ApplyLocationalShot(DamageInfo info, HitOutcome outcome, BodyHealthState health)
        {
            LastTakeoverReason = $"LocShot({outcome.Zone},L={outcome.Lethal})";
            if (Actor == null || health == null) return;
            HealthState = health;

            if (Phase == RagdollPhase.PhysicsGetUp)
            {
                CancelPhysicsGetUp(fallIfLow: true);
            }

            if (IsSyncLockstepControlled && Plugin.PlayroomSync != null && Plugin.PlayroomSync.IsConnected)
            {
                Plugin.PlayroomSync.ForwardShot(this, info, outcome.Lethal, outcome, health);
                return;
            }

            bool wasGroundPhase = Phase == RagdollPhase.ActiveFallen ||
                                  Phase == RagdollPhase.WoundedCrawling ||
                                  Actor.fallenOver;
            bool wasStandingBeforeShot = !wasGroundPhase &&
                                         Phase != RagdollPhase.DeadSimulating &&
                                         Phase != RagdollPhase.DeadFrozen;

            Vector3 point = info.point;
            if (point == Vector3.zero)
                point = hips != null ? hips.position + Vector3.up * 0.25f : Actor.CenterPosition();
            var shot = WeaponForceNormalizer.NormalizeShot(info, config, ResolveShotFallbackDirection(info, point));

            // 1. Instant Headshot Kill -> heavy knee-buckle crumple, NO dying stagger, NO agony!
            if ((outcome.InstantHeadshot || outcome.Condition == WoundedCondition.DeadHeadshot) && (Actor.dead || IsSyncLockstepControlled))
            {
                if (!EnsureTakenOver(startBalanced: false, alreadyFallen: true)) return;
                ClearPartialKeyframe();
                woundedCombat.StopPointArm(Agent, WorldEntry.World);
                woundedCombat.RestoreActorFlags(health);
                activeWoundedBehavior = null;
                EmitImpactBlood(point, shot.Direction, heavy: true);

                MarkDead(keepEntryBlend: true, keepEnvReactions: false);
                StartHeadshotKneeBuckleCollapse(shot.Direction);
                deadRelaxed = true;
                ResetDeathAgonyState();

                float imp = ConsumeBurstBudget(shot.TotalImpulse * Mathf.Lerp(0.85f, 1.12f, shot.Power01));
                Vector3 headSafePt = ClampPointToLivePart(12, point);
                ApplyNaturalDistributedImpulse(12, headSafePt, shot.Direction, imp, out float hLocal, out float hTorso);
                WeaponForceNormalizer.RecordTelemetry(shot, imp, hLocal, hTorso, 12);
                return;
            }

            // 2. Fatal Left-Chest (Heart) or Ruined Chest -> DyingStagger if standing, immediate collapse if down
            if (Actor.dead || (outcome.Lethal && IsSyncLockstepControlled))
            {
                bool wantDyingStagger = outcome.EnterDyingStagger && config.EnableDyingStagger.Value && wasStandingBeforeShot;
                if (!EnsureTakenOver(startBalanced: wantDyingStagger, alreadyFallen: !wantDyingStagger)) return;
                bool releasedPin = partialKeyframeActive;
                ClearPartialKeyframe();
                woundedCombat.StopPointArm(Agent, WorldEntry.World);
                woundedCombat.RestoreActorFlags(health);
                StopActiveWoundedBehavior();
                if (releasedPin)
                    ClampExcessRagdollVelocity(maxHorizSpeed: 3.2f, maxUpSpeed: 0.45f);

                Vector3 lethalSafePt = ClampPointToLivePart(outcome.Part, point);
                if (wantDyingStagger)
                {
                    StartDyingStagger(shot, outcome.Part, lethalSafePt, rapidScale: 1f);
                }
                else
                {
                    EmitImpactBlood(lethalSafePt, shot.Direction, heavy: true);
                    MarkDead(keepEntryBlend: true, keepEnvReactions: false);
                    StartNaturalDeathCollapse();
                    ScheduleDeathAgonyIfEligible(outcome.Part, isCriticalOrHeadshot: false, isExplosion: false);
                    float imp = ConsumeBurstBudget(Mathf.Max(shot.TotalImpulse * 1.05f, wasStandingBeforeShot ? 18f : 0f));
                    ApplyNaturalDistributedImpulse(outcome.Part, lethalSafePt, shot.Direction, imp, out float fLocal, out float fTorso);
                    WeaponForceNormalizer.RecordTelemetry(shot, imp, fLocal, fTorso, outcome.Part);
                }
                return;
            }

            // 3. Non-lethal locational wound -> take over & transition into exact wounded behavior
            bool isGroundCondition =
                outcome.Condition == WoundedCondition.CrawlingOneLeg ||
                outcome.Condition == WoundedCondition.CrawlingTwoLegs ||
                outcome.Condition == WoundedCondition.FallenStomachClutch ||
                outcome.Condition == WoundedCondition.SurrenderingGround;

            if (!EnsureTakenOver(startBalanced: !isGroundCondition && !wasGroundPhase, alreadyFallen: isGroundCondition || wasGroundPhase))
                return;

            nm_agent_set_dead(Agent, 0);

            // Release partial-ragdoll keyframe BEFORE applying follow-up braking/impulses so pinned legs NEVER fight or slingshot!
            bool wasInWoundedStanding = Phase == RagdollPhase.WoundedStanding || partialKeyframeActive;
            if (wasInWoundedStanding)
            {
                ClearPartialKeyframe();
                StopActiveWoundedBehavior();
                ClampExcessRagdollVelocity(maxHorizSpeed: 3.2f, maxUpSpeed: 0.45f);
                if (!isGroundCondition && !wasGroundPhase)
                {
                    Phase = RagdollPhase.ActiveStagger;
                    SendSimpleMessage("bodyBalance");
                }
            }

            int part = Mathf.Clamp(outcome.Part, 0, 20);
            Vector3 safePoint = ClampPointToLivePart(part, point);
            UpdateWoundLocalFromAgent(health, outcome.Zone, part, safePoint, -shot.Direction);
            EmitImpactBlood(safePoint, shot.Direction, heavy: outcome.NewlyRuined || outcome.Zone == BodyZone.Stomach || outcome.Zone == BodyZone.ChestOther);

            float now = Time.time;
            if (now - lastShotHitTime < 0.16f)
                consecutiveRapidHits++;
            else
                consecutiveRapidHits = 1;
            if (now - lastShotHitTime < 0.75f)
                consecutiveAliveHits++;
            else
                consecutiveAliveHits = 1;
            lastShotHitTime = now;

            float rapidScale = consecutiveRapidHits <= 1
                ? 1f
                : Mathf.Lerp(0.94f, 0.78f, Mathf.Clamp01((consecutiveRapidHits - 1) / 6f));

            // Apply punchy bullet impulse: standing shots drive BOTH localized hit-whip AND coherent COM pushback along bullet direction
            bool standingLocHit = !isGroundCondition && !wasGroundPhase && nm_agent_has_fallen(Agent) == 0;
            if (standingLocHit && consecutiveAliveHits <= 1)
                BrakeCounterRunningVelocity(shot.Direction, shot.Power01);
            float pushScale = (isGroundCondition || wasGroundPhase)
                ? Mathf.Lerp(0.76f, 0.96f, shot.Power01)
                : Mathf.Lerp(0.94f, 1.26f, shot.Power01);
            float rawLocImp = shot.TotalImpulse * pushScale;
            if (standingLocHit)
                rawLocImp = Mathf.Max(rawLocImp, Mathf.Lerp(30f, 54f, shot.Power01) * config.ShotForceScale.Value);
            float budgeted = ConsumeBurstBudget(rawLocImp * rapidScale);
            ApplyNaturalDistributedImpulse(part, safePoint, shot.Direction, budgeted, out float lImp, out float tImp, standingAlive: standingLocHit);
            WeaponForceNormalizer.RecordTelemetry(shot, budgeted, lImp, tImp, part);

            // Progressive Playroom-style limb injury accumulation on every limb hit
            ApplyLimbInjuryIfApplicable(part, outcome.NewlyRuined ? 0.85f : Mathf.Lerp(0.20f, 0.44f, shot.Power01));

            // Physics check for 1-leg ruined: heavy shot or follow-up knock drops hopper cleanly into 1-leg drag crawl!
            if (outcome.Condition == WoundedCondition.HoppingOneLeg)
            {
                bool wasAlreadyHopping = wasInWoundedStanding && health.LeftLegRuined != health.RightLegRuined && !outcome.NewlyRuined;
                bool knockedDown = wasGroundPhase || nm_agent_has_fallen(Agent) == 1 ||
                                   (outcome.NewlyRuined && (shot.Power01 >= 0.68f || budgeted >= 48f)) ||
                                   (wasAlreadyHopping && (shot.Power01 >= 0.45f || budgeted >= 34f));
                if (knockedDown)
                {
                    health.IsFallenWithOneDeadLeg = true;
                    health.ResolveCondition();
                }
            }

            // Ground conditions transition immediately; standing surrender shifts anchor along bullet push so repeated shots
            // visibly shove them back instead of rubber-banding to their old anchor!
            bool isStandingSurrender = health.Condition == WoundedCondition.Surrendering;
            if (isStandingSurrender && Phase == RagdollPhase.Surrendering)
            {
                Vector3 flatPush = Vector3.ProjectOnPlane(shot.Direction, Vector3.up);
                if (flatPush.sqrMagnitude > 1e-4f)
                    surrenderAnchorPos += flatPush.normalized * Mathf.Lerp(0.28f, 0.55f, shot.Power01);
                return;
            }

            bool mustImmediateTransition =
                isStandingSurrender ||
                health.Condition == WoundedCondition.SurrenderingGround ||
                health.Condition == WoundedCondition.CrawlingOneLeg ||
                health.Condition == WoundedCondition.CrawlingTwoLegs ||
                health.Condition == WoundedCondition.FallenStomachClutch;

            if (mustImmediateTransition)
            {
                staggerDefiantFightBack = false;
                pendingWoundedTransitionTimer = 0f;
                TransitionToWoundedBehavior(health);
                return;
            }

            // Roll defiant fight-back ("ฮึดสู้": left arm clutches wound, torso stays braced upright, right arm raises & aims back!)
            bool suppressCombat = Plugin.LodManager != null && Plugin.LodManager.IsSuppressingWoundedCombat(Actor);
            if (standingLocHit && !IsPlayer && !suppressCombat && !health.RightArmRuined && !blindFireActive && woundedCombat.HasUsableFirearm())
            {
                if (consecutiveAliveHits <= 1)
                {
                    float chance = (health.WoundedPostureStyle == 0 || health.WoundedPostureStyle == 4) ? 0.72f : 0.48f;
                    staggerDefiantFightBack = UnityEngine.Random.value <= chance;
                    if (staggerDefiantFightBack)
                        woundedCombat.Reset();
                }
            }
            else if (!standingLocHit)
            {
                staggerDefiantFightBack = false;
            }

            // Drive continuous Playroom ShotTask::next_hit with escalating knockback lean & dropping upright resistance on bursts!
            float followUpLeanBoost = 1f + 0.09f * Mathf.Min(Mathf.Max(consecutiveAliveHits - 1, 0), 3);
            Vector3 staggerDir = ComputeShotStaggerDirection(shot.Direction, part);
            float targetLeanAmount = Mathf.Clamp(Mathf.Lerp(0.32f, 0.66f, shot.Power01) * followUpLeanBoost, 0.28f, 0.72f);

            if (now - lastShotTaskTime >= 0.035f)
            {
                lastShotTaskTime = now;
                float hpRatio = Mathf.Clamp01(health.Blood / 100f);
                float nmHealth = (consecutiveAliveHits >= 5 || hpRatio <= 0.25f)
                    ? 82f
                    : Mathf.Lerp(118f, 185f, hpRatio);
                float pwr = shot.Power01;
                float uprightFatigue = Mathf.Lerp(1f, 0.35f, Mathf.Clamp01((consecutiveAliveHits - 1) / 3f));
                nm_agent_set_override(Agent, "leanInDirection", "leanAmount", targetLeanAmount);
                nm_agent_set_override(Agent, "shot", "bodyStiffness", Mathf.Lerp(10.0f, 6.8f, pwr) * Mathf.Lerp(1f, 0.80f, 1f - uprightFatigue));
                nm_agent_set_override(Agent, "stayUpright", "stiffness", Mathf.Lerp(3.6f, 1.2f, pwr) * uprightFatigue);
                nm_agent_set_override(Agent, "shot", "noReachRight", staggerDefiantFightBack ? 1f : 0f);
                nm_agent_set_override(Agent, "shot", "useHeadLook", staggerDefiantFightBack ? 1f : 0f);
                float spinePain = staggerDefiantFightBack
                    ? -UnityEngine.Random.Range(0.55f, 1.05f)
                    : RollSignedSpinePainMultiplier(part, shot.Direction, pwr, isDyingStagger: false);
                nm_agent_set_override(Agent, "shot", "spinePainMultiplier", spinePain);
                nm_agent_task_shot_force(Agent, WorldEntry.World, shot.WeaponSet, part, ToNmVec(safePoint), ToNmVec(shot.Direction), nmHealth, shot.TaskForce);
                nm_agent_set_dead(Agent, 0);
                // Immediately overwrite shottask's `hit.vel + d` lean vector with our clean bullet stagger direction
                if (standingLocHit)
                    SendCleanLeanInDirection(staggerDir, targetLeanAmount);
            }

            staggerElapsed = 0f;
            settledElapsed = 0f;
            aliveLeanArmed = !standingLocHit;
            aliveLeanStopSent = !standingLocHit;
            aliveStaggerDir = staggerDir;
            aliveLeanAmount = targetLeanAmount;
            aliveLeanDuration = Mathf.Lerp(0.32f, 0.56f, shot.Power01);
            pendingWoundedTransitionTimer = health.IsWounded ? (staggerDefiantFightBack ? 1.55f : 0.78f) : 0f;
            if (!isGroundCondition && !wasGroundPhase && !health.RightArmRuined && !blindFireActive && !blindFireTriggeredThisStagger && !staggerDefiantFightBack)
            {
                TryTriggerReflexBlindFire(isDeathShot: false);
            }
        }

        private bool now_should_stagger(float rawDmg)
        {
            return config.EnableLiveShotStagger.Value && rawDmg >= config.MinDamageForLiveStagger.Value;
        }

        public void SyncFromHealthState(BodyHealthState health)
        {
            if (IsSyncLockstepControlled) return;
            if (Actor == null || health == null || Actor.dead || !health.IsWounded) return;
            HealthState = health;

            bool isGround = IsGroundOrIncapacitatedCondition(health.Condition);
            if (!isGround && IsVanillaGetUpInProgress(Actor))
                return;

            if (!isGround && Actor.fallenOver)
            {
                if (health.Condition == WoundedCondition.HoppingOneLeg)
                {
                    health.IsFallenWithOneDeadLeg = true;
                    health.ResolveCondition();
                    isGround = true;
                }
                else if (health.Condition == WoundedCondition.Surrendering)
                {
                    health.IsFallenWhileSurrendering = true;
                    health.ResolveCondition();
                    isGround = true;
                }
                else
                {
                    if (!EnsureTakenOver(startBalanced: false, alreadyFallen: true)) return;
                    nm_agent_set_dead(Agent, 0);
                    EnterActiveFallenState();
                    return;
                }
            }

            if (!EnsureTakenOver(startBalanced: !isGround, alreadyFallen: isGround)) return;

            nm_agent_set_dead(Agent, 0);
            TransitionToWoundedBehavior(health);
        }

        public void ApplyBleedoutDeath(BodyHealthState health)
        {
            if (IsSyncLockstepControlled) return;
            if (Agent == IntPtr.Zero || WorldEntry == null) return;
            bool wasUpright = Phase == RagdollPhase.WoundedStanding ||
                              (Phase == RagdollPhase.Surrendering && (health == null || health.Condition != WoundedCondition.SurrenderingGround));

            ClearPartialKeyframe();
            woundedCombat.StopPointArm(Agent, WorldEntry.World);
            woundedCombat.RestoreActorFlags(health);
            StopActiveWoundedBehavior();
            RestoreWeaponParentTransform();

            if (wasUpright)
            {
                MarkDead(keepEntryBlend: false, keepEnvReactions: true);
                StartNaturalDeathCollapse();
                ScheduleDeathAgonyIfEligible(10, isCriticalOrHeadshot: false, isExplosion: false);
                Vector3 slumpDir = (Actor != null ? -Actor.transform.forward : Vector3.back) + Vector3.right * UnityEngine.Random.Range(-0.4f, 0.4f);
                Vector3 at = hips != null ? hips.position + Vector3.up * 0.35f : lastComPos;
                ApplyNaturalDistributedImpulse(10, at, slumpDir.normalized, 14f, out _, out _);
            }
            else
            {
                MarkDead(keepEntryBlend: false, keepEnvReactions: false);
                GoFullyLimp();
                deadRelaxed = true;
            }
        }

        private void SetPartialKeyframe(string mask)
        {
            if (Agent == IntPtr.Zero || rig == IntPtr.Zero || bones == null || animatedBones == null) return;
            if (Actor != null)
            {
                ForceAnimatorNeverCullField?.SetValue(Actor, true);
                if (Actor.animator != null)
                    Actor.animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            }
            if (partialKeyframeActive && partialKeyframeMask != mask)
            {
                nm_agent_keyframe(Agent, "fb", 0);
            }
            partialKeyframeActive = true;
            partialKeyframeMask = mask;
            FeedIncomingAnimatedPose(0f);
            nm_agent_keyframe(Agent, mask, 1);
        }

        private void ClearPartialKeyframe()
        {
            if (partialKeyframeActive && Agent != IntPtr.Zero)
            {
                nm_agent_keyframe(Agent, "fb", 0);
                if (rig != IntPtr.Zero)
                    nm_rig_incoming(rig, Agent, null);
            }
            partialKeyframeActive = false;
            partialKeyframeMask = null;
            if (Actor != null)
            {
                ForceAnimatorNeverCullField?.SetValue(Actor, false);
            }
        }

        public void FeedIncomingAnimatedPose(float dt)
        {
            if (!partialKeyframeActive || Phase != RagdollPhase.WoundedStanding) return;
            if (Agent == IntPtr.Zero || rig == IntPtr.Zero || animatedBones == null || incomingBuf == null) return;

            if (Actor != null)
            {
                ForceAnimatorNeverCullField?.SetValue(Actor, true);
                if (Actor.animator != null && Actor.animator.cullingMode != AnimatorCullingMode.AlwaysAnimate)
                    Actor.animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            }

            float hopY = 0f;
            if (HealthState != null && HealthState.Condition == WoundedCondition.HoppingOneLeg && Actor != null)
            {
                Vector3 v = Actor.Velocity();
                float hSpeed = new Vector2(v.x, v.z).magnitude;
                if (hSpeed > 0.12f)
                {
                    hopBouncePhase += dt * (1.45f + 0.20f * Mathf.Min(hSpeed, 2.5f)) * Mathf.PI * 2f;
                    // Smooth cosine wave (zero velocity cusp/jolt compared to |sin|)
                    hopY = 0.055f * (0.5f - 0.5f * Mathf.Cos(hopBouncePhase));
                }
            }

            Vector3 offset = Vector3.up * hopY;
            for (int i = 0; i < animatedBones.Length; i++)
            {
                var ab = animatedBones[i];
                var src = ab != null ? ab : bones[i];
                if (src == null) continue;
                WriteNmVec(src.position + offset, incomingBuf, i * 7);
                WriteNmQuat(src.rotation, incomingBuf, i * 7 + 3);
            }
            nm_rig_incoming(rig, Agent, incomingBuf);
        }

        private void ApplyAllRuinedLimbInjuries(BodyHealthState health)
        {
            if (Agent == IntPtr.Zero || WorldEntry == null || health == null) return;
            if (health.LeftArmRuined) nm_msg_send_text(Agent, WorldEntry.World, "injury mask=ul amount=0.94");
            if (health.RightArmRuined) nm_msg_send_text(Agent, WorldEntry.World, "injury mask=ur amount=0.94");
            if (health.LeftLegRuined) nm_msg_send_text(Agent, WorldEntry.World, "injury mask=ll amount=0.94");
            if (health.RightLegRuined) nm_msg_send_text(Agent, WorldEntry.World, "injury mask=lr amount=0.94");
        }

        private void StopActiveWoundedBehavior()
        {
            if (string.IsNullOrEmpty(activeWoundedBehavior) || Agent == IntPtr.Zero || WorldEntry == null)
            {
                activeWoundedBehavior = null;
                return;
            }
            nm_msg_begin(Agent, activeWoundedBehavior);
            nm_msg_set_bool(Agent, "start", 0);
            nm_msg_send(Agent, WorldEntry.World);
            activeWoundedBehavior = null;
        }

        private void TransitionToWoundedBehavior(BodyHealthState health)
        {
            if (Agent == IntPtr.Zero || WorldEntry == null || health == null) return;

            ClearIncomingArmFollow();
            entryBlendDuration = 0f;
            nm_agent_task_stop(Agent);
            ApplyAllRuinedLimbInjuries(health);

            Vector3 anchor = Actor != null ? Actor.transform.position : lastComPos;
            Vector3 facing = Actor != null ? Vector3.ProjectOnPlane(Actor.transform.forward, Vector3.up).normalized : Vector3.forward;
            if (facing.sqrMagnitude < 1e-4f) facing = Vector3.forward;
            Vector3 threat = health.LastThreatPos != Vector3.zero ? health.LastThreatPos : (anchor + facing * 8f + Vector3.up * 1.4f);
            Vector3 hipsAnchor = hips != null ? hips.position : anchor;
            float safeGroundY = runtime.SampleGroundHeight(hipsAnchor + Vector3.up * 0.35f, Actor != null ? Actor.transform : null, hipsAnchor.y - 0.15f);

            switch (health.Condition)
            {
                case WoundedCondition.Surrendering:
                case WoundedCondition.SurrenderingGround:
                {
                    ClearPartialKeyframe();
                    StopActiveWoundedBehavior();
                    woundedCombat.StopPointArm(Agent, WorldEntry.World);
                    RestoreWeaponParentTransform();
                    woundedCombat.HandleSurrenderSetup(health);

                    bool onGround = health.Condition == WoundedCondition.SurrenderingGround;
                    surrenderAnchorPos = hips != null ? new Vector3(hips.position.x, safeGroundY, hips.position.z) : new Vector3(anchor.x, safeGroundY, anchor.z);

                    nm_msg_begin(Agent, "surrender");
                    nm_msg_set_bool(Agent, "start", 1);
                    nm_msg_set_vec3(Agent, "threatPos", ToNmVec(threat));
                    nm_msg_set_int(Agent, "injuredArm", 1);
                    nm_msg_set_bool(Agent, "otherArmInjured", health.LeftArmRuined ? 1 : 0);
                    nm_msg_set_float(Agent, "kneelAmount", health.SurrenderKneel01);
                    nm_msg_set_bool(Agent, "onGround", onGround ? 1 : 0);
                    nm_msg_set_vec3(Agent, "anchorPos", ToNmVec(surrenderAnchorPos));
                    nm_msg_set_float(Agent, "weakness", health.Weakness01);
                    nm_msg_set_float(Agent, "postureBias", health.SurrenderPostureBias);
                    nm_msg_send(Agent, WorldEntry.World);

                    activeWoundedBehavior = "surrender";
                    Phase = RagdollPhase.Surrendering;
                    break;
                }

                case WoundedCondition.CrawlingOneLeg:
                case WoundedCondition.CrawlingTwoLegs:
                {
                    ClearPartialKeyframe();
                    woundedCombat.StopPointArm(Agent, WorldEntry.World);
                    woundedCombat.Reset();
                    woundedGroundSettledElapsed = 0f;
                    EnsureDownedBehaviorRolled(isIncapacitated: true);
                    bool initGrounded = CheckLivePelvisFloorSupport(0.75f * scale, out _, out float initFloorY, out float initHipH) &&
                                        initHipH > -0.25f * scale && initHipH < 0.58f * scale;
                    float initGroundZ = initGrounded ? initFloorY : -100000f;
                    if (activeWoundedBehavior != "woundedCrawl")
                    {
                        StopActiveWoundedBehavior();
                        nm_msg_begin(Agent, "woundedCrawl");
                        nm_msg_set_bool(Agent, "start", 1);
                        nm_msg_set_bool(Agent, "deadLeftLeg", health.LeftLegRuined ? 1 : 0);
                        nm_msg_set_bool(Agent, "deadRightLeg", health.RightLegRuined ? 1 : 0);
                        nm_msg_set_bool(Agent, "leftArmInjured", health.LeftArmRuined ? 1 : 0);
                        nm_msg_set_vec3(Agent, "targetPosition", ToNmVec(anchor + facing * 6f));
                        nm_msg_set_vec3(Agent, "aimTarget", ToNmVec(Vector3.zero));
                        nm_msg_set_bool(Agent, "shooting", 0);
                        nm_msg_set_float(Agent, "speed", health.BothLegsRuined ? 0.75f : 0.95f);
                        nm_msg_set_float(Agent, "weakness", health.Weakness01);
                        nm_msg_set_float(Agent, "groundZ", initGroundZ);
                        nm_msg_send(Agent, WorldEntry.World);
                        activeWoundedBehavior = "woundedCrawl";
                    }
                    if (downedFightBackActive)
                        EnsureWeaponVisibleInRagdollHand();
                    Phase = RagdollPhase.WoundedCrawling;
                    break;
                }

                case WoundedCondition.FallenStomachClutch:
                {
                    ClearPartialKeyframe();
                    StopActiveWoundedBehavior();
                    woundedCombat.StopPointArm(Agent, WorldEntry.World);
                    woundedCombat.Reset();
                    woundedGroundSettledElapsed = 0f;
                    EnsureDownedBehaviorRolled(isIncapacitated: true);
                    bool initGrounded = CheckLivePelvisFloorSupport(0.75f * scale, out _, out float initFloorY, out float initHipH) &&
                                        initHipH > -0.25f * scale && initHipH < 0.58f * scale;
                    float initGroundZ = initGrounded ? initFloorY : -100000f;
                    nm_msg_begin(Agent, "woundedClutch");
                    nm_msg_set_bool(Agent, "start", 1);
                    nm_msg_set_int(Agent, "woundPart", health.PrimaryTorsoWoundPart);
                    nm_msg_set_bool(Agent, "onGround", 1);
                    nm_msg_set_vec3(Agent, "aimTarget", ToNmVec(Vector3.zero));
                    nm_msg_set_float(Agent, "hunchAmount", health.WoundedHunchBias);
                    nm_msg_set_float(Agent, "sideBias", health.WoundedSideBias);
                    nm_msg_set_float(Agent, "woundSide", health.WoundedLocalSide);
                    nm_msg_set_int(Agent, "postureStyle", health.WoundedPostureStyle);
                    nm_msg_set_float(Agent, "weakness", health.Weakness01);
                    nm_msg_set_bool(Agent, "useLeftArm", health.LeftArmRuined ? 0 : 1);
                    nm_msg_set_bool(Agent, "writhing", 1);
                    nm_msg_set_float(Agent, "groundZ", initGroundZ);
                    nm_msg_send(Agent, WorldEntry.World);

                    activeWoundedBehavior = "woundedClutch";
                    if (downedFightBackActive)
                        EnsureWeaponVisibleInRagdollHand();
                    Phase = RagdollPhase.WoundedCrawling;
                    break;
                }

                case WoundedCondition.HoppingOneLeg:
                {
                    // Partial ragdoll: pin Pelvis + HEALTHY leg to Ravenfield NavMesh hop animation;
                    // BROKEN leg & ENTIRE UPPER BODY stay in smooth Delirium physics (zero jitter!)
                    Phase = RagdollPhase.WoundedStanding;
                    woundedCombat.Reset();
                    SetPartialKeyframe(health.LeftLegRuined ? "lr" : "ll");
                    if (activeWoundedBehavior != "woundedHop")
                    {
                        StopActiveWoundedBehavior();
                        int deadLeg = health.LeftLegRuined ? 0 : 1;
                        int clutchPart = (health.StomachDamaged || health.ChestDamaged) ? health.PrimaryTorsoWoundPart : -1;

                        nm_msg_begin(Agent, "woundedHop");
                        nm_msg_set_bool(Agent, "start", 1);
                        nm_msg_set_int(Agent, "deadLeg", deadLeg);
                        nm_msg_set_vec3(Agent, "anchorPos", ToNmVec(Vector3.zero));
                        nm_msg_set_vec3(Agent, "moveVel", ToNmVec(Actor != null ? Actor.Velocity() : Vector3.zero));
                        nm_msg_set_vec3(Agent, "facingDir", ToNmVec(facing));
                        nm_msg_set_float(Agent, "weakness", health.Weakness01);
                        nm_msg_set_int(Agent, "clutchPart", clutchPart);
                        nm_msg_set_bool(Agent, "leftArmInjured", health.LeftArmRuined ? 1 : 0);
                        nm_msg_set_float(Agent, "postureBias", health.WoundedHunchBias);
                        nm_msg_set_float(Agent, "sideBias", health.WoundedSideBias);
                        nm_msg_set_int(Agent, "postureStyle", health.WoundedPostureStyle);
                        nm_msg_send(Agent, WorldEntry.World);
                        activeWoundedBehavior = "woundedHop";
                    }
                    EnsureWeaponVisibleInRagdollHand();
                    break;
                }

                case WoundedCondition.StomachHurt:
                case WoundedCondition.ChestHurt:
                case WoundedCondition.ArmOffhandDisabled:
                {
                    // Partial ragdoll: pin Pelvis + Both Legs ("lb") to Ravenfield's smooth real walking animation;
                    // UPPER BODY runs Delirium physics (varied upright/defiant/lean-back/side-guard clutch + pointArm shooting!)
                    Phase = RagdollPhase.WoundedStanding;
                    woundedCombat.Reset();
                    SetPartialKeyframe("lb");
                    StopActiveWoundedBehavior();
                    bool clutchTorso = !health.LeftArmRuined && (health.StomachDamaged || health.ChestDamaged);
                    float hunch = health.WoundedHunchBias;
                    float stag = health.Condition == WoundedCondition.ChestHurt ? 0.36f : 0.22f;

                    nm_msg_begin(Agent, "woundedClutch");
                    nm_msg_set_bool(Agent, "start", 1);
                    nm_msg_set_int(Agent, "woundPart", health.PrimaryTorsoWoundPart);
                    nm_msg_set_bool(Agent, "onGround", 0);
                    nm_msg_set_vec3(Agent, "anchorPos", ToNmVec(Vector3.zero));
                    nm_msg_set_vec3(Agent, "moveVel", ToNmVec(Actor != null ? Actor.Velocity() : Vector3.zero));
                    nm_msg_set_vec3(Agent, "facingDir", ToNmVec(facing));
                    nm_msg_set_vec3(Agent, "aimTarget", ToNmVec(Vector3.zero));
                    nm_msg_set_float(Agent, "hunchAmount", hunch);
                    nm_msg_set_float(Agent, "sideBias", health.WoundedSideBias);
                    nm_msg_set_float(Agent, "woundSide", health.WoundedLocalSide);
                    nm_msg_set_int(Agent, "postureStyle", health.WoundedPostureStyle);
                    nm_msg_set_float(Agent, "staggerAmount", stag);
                    nm_msg_set_float(Agent, "weakness", health.Weakness01);
                    nm_msg_set_bool(Agent, "useLeftArm", clutchTorso ? 1 : 0);
                    nm_msg_send(Agent, WorldEntry.World);

                    activeWoundedBehavior = "woundedClutch";
                    EnsureWeaponVisibleInRagdollHand();
                    break;
                }
            }
        }

        private void EnsureWeaponVisibleInRagdollHand()
        {
            if (Actor == null || Actor.dead) return;
            if (!weaponAttachedToRagdoll)
                CaptureWeaponForRagdollHand(allowDeadWeapon: false);
            if (Actor.activeWeapon != null && Actor.activeWeapon.gameObject != null && !Actor.activeWeapon.gameObject.activeSelf)
                Actor.activeWeapon.gameObject.SetActive(true);
        }

        private void UpdateWoundedPhaseLogic(float dt)
        {
            var health = HealthState;
            if (health == null || !health.IsWounded)
            {
                BeginBlendBackToStanding();
                return;
            }

            if (nm_agent_is_dead(Agent) == 1)
                nm_agent_set_dead(Agent, 0);

            // Progressive muscle weakening as blood drops below 35%
            float wantStrength = Mathf.Clamp(config.MuscleStrength.Value * (1f - 0.55f * health.Weakness01), 0.25f, 3.0f);
            if (Mathf.Abs(wantStrength - lastAppliedMuscleStrength) > 0.04f)
            {
                lastAppliedMuscleStrength = wantStrength;
                nm_agent_set_strength(Agent, wantStrength);
            }

            // Read native feedback from Rust wounded behaviors (fall transitions!)
            PollWoundedFeedback(health);

            // Emit arterial wound blood spurts & ground drops across all ruined wounds
            TickLocationalBleeding();

            // Use IsSuppressingWoundedCombat (only suppresses PureDummy, NEVER suppresses WoundedAiActive!)
            bool suppressWoundedCombat = Plugin.LodManager != null && Plugin.LodManager.IsSuppressingWoundedCombat(Actor);
            Vector3 actorPos = Actor.transform.position;
            Vector3 actorVel = Actor.Velocity();
            Vector3 facing = Vector3.ProjectOnPlane(Actor.transform.forward, Vector3.up).normalized;
            if (facing.sqrMagnitude < 1e-4f) facing = Vector3.forward;

            if (Phase == RagdollPhase.Surrendering)
            {
                woundedCombat.HandleSurrenderSetup(health);
                Vector3 threat = health.LastAttacker != null && !health.LastAttacker.dead
                    ? health.LastAttacker.CenterPosition()
                    : (health.LastThreatPos != Vector3.zero ? health.LastThreatPos : actorPos + facing * 6f + Vector3.up * 1.4f);

                nm_msg_begin(Agent, "surrender");
                nm_msg_set_vec3(Agent, "threatPos", ToNmVec(threat));
                nm_msg_set_bool(Agent, "otherArmInjured", health.LeftArmRuined ? 1 : 0);
                nm_msg_set_float(Agent, "kneelAmount", health.SurrenderKneel01);
                nm_msg_set_bool(Agent, "onGround", health.Condition == WoundedCondition.SurrenderingGround ? 1 : 0);
                nm_msg_set_vec3(Agent, "anchorPos", ToNmVec(surrenderAnchorPos));
                nm_msg_set_float(Agent, "weakness", health.Weakness01);
                nm_msg_set_float(Agent, "postureBias", health.SurrenderPostureBias);
                nm_msg_send(Agent, WorldEntry.World);
                return;
            }

            if (Phase == RagdollPhase.WoundedStanding)
            {
                // If Ravenfield triggered FallOver (e.g. walked/pushed off a ledge) or pelvis is now over a drop,
                // immediately release partial keyframe so the bot genuinely falls off the edge instead of snapping back!
                if (Actor.fallenOver || !CheckLivePelvisFloorSupport(1.65f * scale, out _, out _, out _))
                {
                    OnVanillaFallOverDuringWoundedStanding();
                    return;
                }

                woundedCombat.TickStandingWounded(health, Agent, WorldEntry.World, dt, weaponRagdollHand, allowFire: !suppressWoundedCombat);

                if (woundedCombat.CurrentAimTarget != Vector3.zero)
                {
                    Vector3 toAim = Vector3.ProjectOnPlane(woundedCombat.CurrentAimTarget - actorPos, Vector3.up);
                    if (toAim.sqrMagnitude > 0.04f) facing = toAim.normalized;
                }

                if (activeWoundedBehavior == "woundedHop")
                {
                    nm_msg_begin(Agent, "woundedHop");
                    nm_msg_set_vec3(Agent, "anchorPos", ToNmVec(Vector3.zero));
                    nm_msg_set_vec3(Agent, "moveVel", ToNmVec(actorVel));
                    nm_msg_set_vec3(Agent, "facingDir", ToNmVec(facing));
                    nm_msg_set_float(Agent, "weakness", health.Weakness01);
                    nm_msg_set_float(Agent, "postureBias", health.WoundedHunchBias);
                    nm_msg_set_float(Agent, "sideBias", health.WoundedSideBias);
                    nm_msg_set_int(Agent, "postureStyle", health.WoundedPostureStyle);
                    nm_msg_send(Agent, WorldEntry.World);
                }
                else if (activeWoundedBehavior == "woundedClutch")
                {
                    Vector3 standAim = (!suppressWoundedCombat && woundedCombat.IsPointingArmActive) ? woundedCombat.CurrentAimTarget : Vector3.zero;
                    nm_msg_begin(Agent, "woundedClutch");
                    nm_msg_set_vec3(Agent, "anchorPos", ToNmVec(Vector3.zero));
                    nm_msg_set_vec3(Agent, "moveVel", ToNmVec(actorVel));
                    nm_msg_set_vec3(Agent, "facingDir", ToNmVec(facing));
                    nm_msg_set_vec3(Agent, "aimTarget", ToNmVec(standAim));
                    nm_msg_set_float(Agent, "hunchAmount", health.WoundedHunchBias);
                    nm_msg_set_float(Agent, "sideBias", health.WoundedSideBias);
                    nm_msg_set_float(Agent, "woundSide", health.WoundedLocalSide);
                    nm_msg_set_int(Agent, "postureStyle", health.WoundedPostureStyle);
                    nm_msg_set_float(Agent, "weakness", health.Weakness01);
                    nm_msg_set_bool(Agent, "useLeftArm", (!health.LeftArmRuined && (health.StomachDamaged || health.ChestDamaged)) ? 1 : 0);
                    nm_msg_send(Agent, WorldEntry.World);
                }
                return;
            }

            if (Phase == RagdollPhase.WoundedCrawling)
            {
                bool isStomachClutch = health.Condition == WoundedCondition.FallenStomachClutch;
                bool isGrounded = TryCheckGroundedForDownedAction(out Vector3 pelvisPos, out float realFloorY);
                if (isGrounded)
                    woundedGroundSettledElapsed += dt;
                else
                    woundedGroundSettledElapsed = 0f;

                // Wait until the bot has actually landed and settled on the floor (>=0.65s) before starting prop-up & aim!
                bool allowDownedFire = !suppressWoundedCombat && downedFightBackActive && isGrounded && woundedGroundSettledElapsed >= 0.65f;
                woundedCombat.TickGroundWounded(health, Agent, WorldEntry.World, dt, pelvisPos, weaponRagdollHand, isStomachClutch, allowFire: allowDownedFire, floorY: isGrounded ? realFloorY : float.NaN);

                float groundZParam = isGrounded ? realFloorY : -100000f;

                // Keep Ravenfield Actor root aligned with crawling pelvis ONLY while actually on solid floor
                woundedCrawlSyncTimer += dt;
                if (isGrounded && woundedCrawlSyncTimer >= 0.12f && hips != null)
                {
                    woundedCrawlSyncTimer = 0f;
                    Vector3 wantRoot = new Vector3(pelvisPos.x, realFloorY, pelvisPos.z);
                    if ((wantRoot - Actor.transform.position).sqrMagnitude > 0.04f)
                    {
                        SyncActorRootToFloor(wantRoot);
                    }
                }

                if (activeWoundedBehavior == "woundedCrawl")
                {
                    nm_msg_begin(Agent, "woundedCrawl");
                    nm_msg_set_bool(Agent, "deadLeftLeg", health.LeftLegRuined ? 1 : 0);
                    nm_msg_set_bool(Agent, "deadRightLeg", health.RightLegRuined ? 1 : 0);
                    nm_msg_set_bool(Agent, "leftArmInjured", health.LeftArmRuined ? 1 : 0);
                    if (woundedCombat.CurrentCoverWaypoint != Vector3.zero)
                        nm_msg_set_vec3(Agent, "targetPosition", ToNmVec(woundedCombat.CurrentCoverWaypoint));
                    nm_msg_set_vec3(Agent, "aimTarget", ToNmVec(allowDownedFire ? woundedCombat.CurrentAimTarget : Vector3.zero));
                    nm_msg_set_bool(Agent, "shooting", (allowDownedFire && woundedCombat.IsShootingBurst) ? 1 : 0);
                    nm_msg_set_float(Agent, "weakness", health.Weakness01);
                    nm_msg_set_float(Agent, "groundZ", groundZParam);
                    nm_msg_send(Agent, WorldEntry.World);
                }
                else if (activeWoundedBehavior == "woundedClutch")
                {
                    bool aimingNow = allowDownedFire && woundedCombat.CurrentAimTarget != Vector3.zero;
                    nm_msg_begin(Agent, "woundedClutch");
                    nm_msg_set_vec3(Agent, "aimTarget", ToNmVec(aimingNow ? woundedCombat.CurrentAimTarget : Vector3.zero));
                    nm_msg_set_float(Agent, "hunchAmount", health.WoundedHunchBias);
                    nm_msg_set_float(Agent, "sideBias", health.WoundedSideBias);
                    nm_msg_set_float(Agent, "woundSide", health.WoundedLocalSide);
                    nm_msg_set_int(Agent, "postureStyle", health.WoundedPostureStyle);
                    nm_msg_set_float(Agent, "weakness", health.Weakness01);
                    nm_msg_set_bool(Agent, "useLeftArm", health.LeftArmRuined ? 0 : 1);
                    nm_msg_set_bool(Agent, "writhing", aimingNow ? 0 : 1);
                    nm_msg_set_float(Agent, "groundZ", groundZParam);
                    nm_msg_send(Agent, WorldEntry.World);
                }
            }
        }

        private void PollWoundedFeedback(BodyHealthState health)
        {
            int count = nm_agent_feedback_count(Agent);
            for (int i = 0; i < count; i++)
            {
                int len = nm_agent_feedback_get(Agent, i, feedbackBuf, feedbackBuf.Length, out _, null);
                if (len <= 1) continue;
                int strLen = Mathf.Min(len - 1, feedbackBuf.Length - 1);
                string fb = System.Text.Encoding.UTF8.GetString(feedbackBuf, 0, strLen);

                if (fb == "woundedHopFell")
                {
                    health.IsFallenWithOneDeadLeg = true;
                    health.ResolveCondition();
                    TransitionToWoundedBehavior(health);
                    return;
                }
                if (fb == "surrenderFell")
                {
                    health.IsFallenWhileSurrendering = true;
                    health.ResolveCondition();
                    TransitionToWoundedBehavior(health);
                    return;
                }
                if (fb == "woundedClutchFell")
                {
                    if (health.AnyLegRuined)
                    {
                        health.IsFallenWithOneDeadLeg = true;
                        health.ResolveCondition();
                        TransitionToWoundedBehavior(health);
                    }
                    else
                    {
                        StopActiveWoundedBehavior();
                        EnterActiveFallenState();
                    }
                    return;
                }
            }
        }

        private void UpdateWoundLocalFromAgent(BodyHealthState health, BodyZone zone, int part, Vector3 worldPoint, Vector3 worldNormal)
        {
            Vector3 localPos = Vector3.zero;
            Vector3 localNrm = Vector3.forward;
            var outLocal = new float[3];
            if (Agent != IntPtr.Zero && nm_agent_part_local_point(Agent, part, ToNmVec(worldPoint), outLocal) == 0)
            {
                localPos = ToUnityVec(outLocal);
                if (localPos.magnitude > 0.22f) localPos = localPos.normalized * 0.10f;
            }
            var q = new float[4];
            if (Agent != IntPtr.Zero && nm_agent_get_part_transform(Agent, part, null, q) >= 0)
            {
                Quaternion partRot = ToUnityQuat(q);
                Vector3 nrm = worldNormal.sqrMagnitude > 1e-4f ? worldNormal.normalized : Vector3.forward;
                localNrm = Quaternion.Inverse(partRot) * nrm;
            }

            health.UpdateWoundLocalAnchor(zone, part, localPos, localNrm);
            if (zone == BodyZone.Stomach || zone == BodyZone.ChestOther || zone == BodyZone.ChestLeft)
            {
                health.SetTorsoWoundLocalAnchor(part, localPos, localNrm);
            }
        }

        private void TickLocationalBleeding()
        {
            if (!config.EnableDyingBleed.Value || Agent == IntPtr.Zero || Actor == null || HealthState == null)
                return;
            if (!HealthState.IsBleeding) return;

            float now = Time.time;
            var wounds = HealthState.ActiveWounds;
            var p = new float[3];
            var q = new float[4];

            for (int i = 0; i < wounds.Count; i++)
            {
                if (!HealthState.TryConsumeBloodPulse(i, now, out ActiveWound w))
                    continue;
                if (nm_agent_get_part_transform(Agent, w.Part, p, q) < 0)
                    continue;

                Vector3 partPos = ToUnityVec(p);
                Quaternion partRot = ToUnityQuat(q);
                Vector3 worldPos = partPos + partRot * w.LocalPos;
                Vector3 worldNrm = (partRot * w.LocalNormal).normalized;

                try
                {
                    Vector3 dropVel = (worldNrm * 0.55f + Vector3.down * 0.65f) + UnityEngine.Random.insideUnitSphere * 0.30f;
                    DecalManager.CreateBloodDrop(worldPos, dropVel, Actor.team);
                    if (w.BleedRate >= 8f || UnityEngine.Random.value < 0.35f)
                    {
                        DecalManager.EmitBloodEffect(worldPos, worldNrm * 0.9f, Actor.team);
                    }
                }
                catch { }
            }
        }

        public void ApplyMelee(DamageInfo info, bool fatal)
        {
            LastTakeoverReason = fatal ? "Melee(fatal)" : "Melee";
            if (Phase == RagdollPhase.PhysicsGetUp)
            {
                CancelPhysicsGetUp(fallIfLow: true);
            }
            if (IsSyncLockstepControlled && Plugin.PlayroomSync != null && Plugin.PlayroomSync.IsConnected)
            {
                Plugin.PlayroomSync.ForwardMelee(this, info, fatal);
                return;
            }

            bool wasInDyingStagger = Phase == RagdollPhase.DyingStagger;
            bool wasStandingBefore = Phase != RagdollPhase.ActiveFallen &&
                                     Phase != RagdollPhase.DeadSimulating &&
                                     Phase != RagdollPhase.DeadFrozen &&
                                     !Actor.fallenOver;
            bool wantBalanced = !fatal || (config.EnableDyingStagger.Value && !info.isCriticalHit && wasStandingBefore);

            if (!EnsureTakenOver(startBalanced: wantBalanced, alreadyFallen: Actor.fallenOver && !wantBalanced)) return;

            Vector3 dir = info.direction.sqrMagnitude > 1e-4f
                ? info.direction.normalized
                : (info.impactForce.sqrMagnitude > 1e-4f ? info.impactForce.normalized : -Actor.transform.forward);

            Vector3 point = info.point != Vector3.zero ? info.point : (hips != null ? hips.position + Vector3.up * 0.3f : Actor.transform.position + Vector3.up);
            float mag = ConsumeBurstBudget(WeaponForceNormalizer.NormalizeMeleeImpulse(info, config));
            Vector3 impulse = dir * mag;

            if (wasInDyingStagger)
            {
                int part = Mathf.Clamp(nm_agent_nearest_part(Agent, ToNmVec(point)), 0, 20);
                EmitImpactBlood(point, dir, heavy: true);
                TransitionDyingStaggerToCollapse(immediateLimp: true, cancelAgony: info.isCriticalHit || part == 12);
                ApplyNaturalDistributedImpulse(part, point, dir, mag, out _, out _);
                return;
            }

            if (fatal || Actor.dead)
            {
                int part = Mathf.Clamp(nm_agent_nearest_part(Agent, ToNmVec(point)), 0, 20);
                if (ShouldEnterDyingStagger(part, info.isCriticalHit, isExplosion: false, wasStandingBefore))
                {
                    var meleeShot = new NormalizedShot
                    {
                        TotalImpulse = mag,
                        TaskForce = 360f,
                        Power01 = Mathf.Clamp01((mag - 30f) / 60f),
                        WeaponSet = "MELEE",
                        Direction = dir,
                        RawDamage = info.healthDamage,
                        RawBalance = info.balanceDamage,
                        RawForce = info.impactForce.magnitude
                    };
                    StartDyingStagger(meleeShot, part, point, rapidScale: 1f);
                    return;
                }

                MarkDead();
                StartNaturalDeathCollapse();
                ScheduleDeathAgonyIfEligible(part, info.isCriticalHit, isExplosion: false);
                ApplyNaturalDistributedImpulse(part, point, dir, mag, out _, out _);
                if (!deathAgonyScheduled)
                {
                    GoFullyLimp();
                    deadRelaxed = true;
                }
            }
            else
            {
                Vector3 attackerHead = info.sourceActor != null
                    ? info.sourceActor.CenterPosition() + Vector3.up * 0.45f
                    : point - dir * 1.2f + Vector3.up * 0.3f;
                nm_agent_task_melee_hit(Agent, WorldEntry.World, ToNmVec(point), ToNmVec(impulse), ToNmVec(attackerHead), 0);
                staggerElapsed = 0f;
                settledElapsed = 0f;
            }
        }

        public void ApplyExplosion(Vector3 origin, float radius, float rawForceOrSpeed, bool fatal, bool isAlreadyNormalizedSpeed = false)
        {
            LastTakeoverReason = fatal ? "Explosion(fatal)" : "Explosion";
            if (Phase == RagdollPhase.PhysicsGetUp)
            {
                CancelPhysicsGetUp(fallIfLow: false);
            }
            if (IsSyncLockstepControlled && Plugin.PlayroomSync != null && Plugin.PlayroomSync.IsConnected)
            {
                Plugin.PlayroomSync.ForwardExplosion(this, origin, radius, rawForceOrSpeed, fatal, isAlreadyNormalizedSpeed);
                return;
            }

            if (Time.frameCount == lastExplosionFrame) return;
            lastExplosionFrame = Time.frameCount;

            if (!EnsureTakenOver(startBalanced: false, alreadyFallen: true)) return;

            float scaledSpeed = isAlreadyNormalizedSpeed
                ? Mathf.Clamp(rawForceOrSpeed * config.ExplosionForceScale.Value, 5f, config.MaxExplosionSpeed.Value * 1.25f)
                : WeaponForceNormalizer.NormalizeExplosionSpeed(rawForceOrSpeed, config);
            float clampedRadius = Mathf.Clamp(radius, 2f, 25f);
            nm_agent_task_explosion(Agent, WorldEntry.World, ToNmVec(origin), clampedRadius, scaledSpeed);

            if (fatal || Actor.dead)
            {
                MarkDead();
            }
            else
            {
                // Keep wall-brace, ledge, and smartFall active so alive blast victims catch the floor/walls & roll naturally!
                ApplyEnvironmentReactionsBitmask(enabled: true);
                EnterActiveFallenState();
                fallenCatchFallSent = true;
                staggerElapsed = 0f;
                settledElapsed = 0f;
            }
        }

        public void ApplyFallOver(Vector3 extraForce, string caller = null)
        {
            if (IsSyncLockstepControlled) return;
            string via = !string.IsNullOrEmpty(caller) ? $"/{caller}" : "";
            LastTakeoverReason = extraForce.sqrMagnitude > 0.01f
                ? $"KnockOver(F={extraForce.magnitude:F0}{via})"
                : $"FallOver{via}";
            Vector3 actorVel = Actor.Velocity();
            bool highFall = actorVel.y < -4.5f;
            float normMag = extraForce.sqrMagnitude > 0.01f
                ? ConsumeBurstBudget(WeaponForceNormalizer.NormalizeKnockOverImpulse(extraForce.magnitude, config))
                : 0f;

            if (!EnsureTakenOver(startBalanced: false, alreadyFallen: true)) return;

            ApplyEnvironmentReactionsBitmask(enabled: true);

            if (normMag > 0.5f)
            {
                Vector3 dir = extraForce.normalized;
                if (dir.y > 0.22f) { dir.y = 0.22f; dir.Normalize(); }
                Vector3 point = hips != null ? hips.position + Vector3.up * 0.28f : Actor.transform.position + Vector3.up * 0.95f;
                ApplyNaturalDistributedImpulse(10, point, dir, normMag, out _, out _);
            }

            if (Actor.dead)
            {
                MarkDead();
                return;
            }

            EnterActiveFallenState();

            if (highFall)
            {
                nm_agent_task_high_fall(Agent, WorldEntry.World, null, IsPlayer ? 1 : 0);
                fallenCatchFallSent = true;
            }
            else if (normMag >= 38f)
            {
                // Medium/hard knockdown (grenade dive, vehicle bump, heavy knock):
                // Hands actively reach for floor/walls to break impact, knees bend, spin damped (GTA IV / RDR2 weight).
                nm_msg_send_text(Agent, WorldEntry.World,
                    "catchFall start=true armsStiffness=11.5 torsoStiffness=9.0 legsStiffness=5.5 forwardMaxArmOffset=0.82 backwardsMinArmOffset=-0.22 zAxisSpinReduction=0.65 useHeadLook=true");
                fallenCatchFallSent = true;
            }
            else
            {
                // Trip / low-speed fall: stumble with forward arm brace & natural forward/sideways momentum,
                // then transition seamlessly into catchFall as they drop onto the floor!
                Vector3 tripDir = Vector3.ProjectOnPlane(actorVel.sqrMagnitude > 0.25f ? actorVel : Actor.transform.forward, Vector3.up);
                if (tripDir.sqrMagnitude < 1e-4f) tripDir = Actor.transform.forward;
                tripDir = (tripDir.normalized + Actor.transform.right * UnityEngine.Random.Range(-0.35f, 0.35f)).normalized;
                Vector3 chestPt = hips != null ? hips.position + Vector3.up * 0.25f : Actor.transform.position + Vector3.up * 0.95f;
                ApplyNaturalDistributedImpulse(10, chestPt, tripDir, 15f, out _, out _);

                nm_msg_send_text(Agent, WorldEntry.World,
                    "stumble start=true legsStiffness=9.2 torsoStiffness=8.4 armsStiffness=10.8 useArmsBrace=true twistSpine=true useHeadLook=true zAxisSpinReduction=0.55 staggerTime=0.55 dropVal=0.26");
                fallenCatchFallSent = false;
            }
        }

        public void ApplyHighFall()
        {
            if (IsSyncLockstepControlled) return;
            LastTakeoverReason = "HighFall";
            if (!EnsureTakenOver(startBalanced: false, alreadyFallen: true)) return;
            nm_agent_task_high_fall(Agent, WorldEntry.World, null, IsPlayer ? 1 : 0);
            if (Actor.dead)
                MarkDead();
            else
            {
                EnterActiveFallenState();
            }
        }

        public void ApplyPush(Vector3 impulse, bool balance = true)
        {
            if (IsSyncLockstepControlled && Plugin.PlayroomSync != null && Plugin.PlayroomSync.IsConnected)
            {
                Plugin.PlayroomSync.ForwardPush(this, impulse);
                return;
            }

            if (!EnsureTakenOver(startBalanced: balance, alreadyFallen: false)) return;
            Vector3 at = hips != null ? hips.position + Vector3.up * 0.35f * scale : Actor.transform.position + Vector3.up;
            nm_agent_apply_push(Agent, ToNmVec(at), ToNmVec(impulse));
            staggerElapsed = 0f;
            settledElapsed = 0f;
            aliveLeanArmed = true;
        }

        public void ApplyNearMiss(Vector3 from, Vector3 dir)
        {
            if (IsSyncLockstepControlled) return;
            if (Actor == null || Actor.dead || IsPlayer || Actor.IsSeated()) return;
            // Never freshly ragdoll an unshot animated bot from a near-miss bullet
            if (!IsSimulating || Agent == IntPtr.Zero || WorldEntry == null) return;
            if (Time.time - lastNearMissTime < 2.0f) return;
            lastNearMissTime = Time.time;

            nm_agent_near_miss(Agent, WorldEntry.World, ToNmVec(from), ToNmVec(dir.normalized));
            staggerElapsed = 0f;
            settledElapsed = 0f;
            aliveLeanArmed = true;
        }

        public void ApplyDeath(DamageInfo info)
        {
            LastTakeoverReason = $"Death({info.type})";
            if (IsSyncLockstepControlled)
            {
                if (Plugin.PlayroomSync != null && Plugin.PlayroomSync.IsConnected)
                    Plugin.PlayroomSync.ForwardShot(this, info, fatal: true, null, HealthState);
                return;
            }
            if (info.type == DamageInfo.DamageSourceType.Explosion || info.type == DamageInfo.DamageSourceType.StickyExplosive)
            {
                float rawF = info.impactForce.magnitude > 1f ? info.impactForce.magnitude : (info.healthDamage * 4f);
                ApplyExplosion(info.point != Vector3.zero ? info.point : Actor.CenterPosition(), 6f, rawF, fatal: true, isAlreadyNormalizedSpeed: false);
                return;
            }
            else if (info.type == DamageInfo.DamageSourceType.Projectile || info.type == DamageInfo.DamageSourceType.ProjectileShatter)
            {
                ApplyShot(info, fatal: true);
                return;
            }
            else if (info.type == DamageInfo.DamageSourceType.Melee || info.isKick)
            {
                ApplyMelee(info, fatal: true);
                return;
            }

            if (!EnsureTakenOver(startBalanced: false, alreadyFallen: true)) return;

            if (info.impactForce.sqrMagnitude > 0.1f)
            {
                Vector3 at = info.point != Vector3.zero ? info.point : (hips != null ? hips.position + Vector3.up * 0.25f : Actor.CenterPosition());
                float mag = ConsumeBurstBudget(WeaponForceNormalizer.NormalizeKnockOverImpulse(info.impactForce.magnitude, config));
                int part = Mathf.Clamp(nm_agent_nearest_part(Agent, ToNmVec(at)), 0, 20);
                ApplyNaturalDistributedImpulse(part, at, info.impactForce.normalized, mag, out _, out _);
                MarkDead();
                GoFullyLimp();
                deadRelaxed = true;
                return;
            }
            else
            {
                // Silent/scripted death (zero bullet/explosion force): add a tiny natural slump push so they crumple instead of falling straight like a statue
                Vector3 slumpDir = (-Actor.transform.forward + Actor.transform.right * UnityEngine.Random.Range(-0.45f, 0.45f)).normalized;
                Vector3 at = hips != null ? hips.position + Vector3.up * 0.35f : Actor.CenterPosition();
                MarkDead();
                StartNaturalDeathCollapse();
                ScheduleDeathAgonyIfEligible(10, isCriticalOrHeadshot: false, isExplosion: false);
                ApplyNaturalDistributedImpulse(10, at, slumpDir, 12f, out _, out _);
                if (!deathAgonyScheduled)
                {
                    GoFullyLimp();
                    deadRelaxed = true;
                }
            }
        }

        public void MarkDead(bool keepEntryBlend = false, bool keepEnvReactions = false)
        {
            staggerDefiantFightBack = false;
            CancelPhysicsGetUp(fallIfLow: false);
            ClearPartialKeyframe();
            StopActiveWoundedBehavior();
            if (Agent != IntPtr.Zero && WorldEntry != null)
                woundedCombat.StopPointArm(Agent, WorldEntry.World);
            if (!blindFirePendingStart && !blindFireActive)
                RestoreWeaponParentTransform();
            ClearIncomingArmFollow();
            if (!keepEntryBlend)
                entryBlendDuration = 0f;
            if (Agent != IntPtr.Zero)
            {
                // Always unkeyframe all body parts on death so pelvis/legs can NEVER remain pinned upright!
                nm_agent_keyframe(Agent, "fb", 0);
                if (rig != IntPtr.Zero)
                    nm_rig_incoming(rig, Agent, null);

                if (keepEnvReactions)
                {
                    nm_agent_set_dead(Agent, 0);
                    ApplyEnvironmentReactionsBitmask(enabled: true);
                }
                else
                {
                    nm_agent_set_dead(Agent, 1);
                    nm_agent_set_reactions(Agent, 0);
                }
            }
            if (Phase != RagdollPhase.DeadSimulating)
            {
                deadElapsed = 0f;
                deadStillElapsed = 0f;
                deadRelaxed = false;
                deadLastOnGround = false;
                deadAnchorElapsed = 0f;
                deadAnchorPos = lastComPos;
                if (!keepEnvReactions)
                {
                    dyingCollapseActive = false;
                    ResetDeathAgonyState();
                }
            }
            Phase = RagdollPhase.DeadSimulating;
        }

        public void SendTextReaction(string line)
        {
            if (!EnsureTakenOver(startBalanced: true, alreadyFallen: false)) return;
            nm_msg_send_text(Agent, WorldEntry.World, line);
        }

        public void TriggerElectrocute(float seconds = 3.0f)
        {
            if (!EnsureTakenOver(startBalanced: true, alreadyFallen: false)) return;
            nm_agent_tase(Agent, WorldEntry.World, seconds);
        }

        public void TriggerRelax()
        {
            if (!EnsureTakenOver(startBalanced: false, alreadyFallen: true)) return;
            GoFullyLimp();
        }

        private void StartHeadshotKneeBuckleCollapse(Vector3 shotDir)
        {
            if (Agent == IntPtr.Zero || WorldEntry == null) return;
            // GTA IV / RDR2 instant headshot crumple:
            // 1) Legs & neck lose 99% muscle tone immediately with natural heavy joint damping (0.20..0.24) so knees
            //    buckle straight under body weight instead of tipping over stiff like a plank!
            // 2) Upper torso drops to 95% relaxed with 0.30 damping so arms & spine fold heavily without rubbery bounce.
            ClearPartialKeyframe();
            nm_agent_keyframe(Agent, "fb", 0);
            dyingCollapseActive = false;
            nm_agent_task_stop(Agent);
            nm_msg_send_text(Agent, WorldEntry.World, "stopAllBehaviours");
            nm_msg_send_text(Agent, WorldEntry.World, "bodyRelax mask=lb relaxation=99 damping=0.24 holdPose=true");
            nm_msg_send_text(Agent, WorldEntry.World, "bodyRelax mask=un relaxation=99 damping=0.20 holdPose=true");
            nm_msg_send_text(Agent, WorldEntry.World, "bodyRelax mask=ub relaxation=95 damping=0.30 holdPose=true");

            // Subtle downward + knee-buckle pelvis shear so upright bodies reliably fold at the knees
            var pelv = new float[3];
            if (nm_agent_get_part_transform(Agent, 0, pelv, null) >= 0)
            {
                Vector3 flat = Vector3.ProjectOnPlane(shotDir.sqrMagnitude > 1e-4f ? shotDir : -Actor.transform.forward, Vector3.up);
                if (flat.sqrMagnitude < 1e-4f) flat = -Actor.transform.forward;
                Vector3 buckleDir = (flat.normalized * 0.45f + Vector3.down * 0.89f).normalized;
                nm_agent_apply_impulse(Agent, 0, pelv, ToNmVec(buckleDir * 14f));
            }
            if (Actor != null && Actor.dead)
            {
                nm_agent_set_dead(Agent, 1);
                nm_agent_set_reactions(Agent, 0);
            }
        }

        private void StartNaturalDeathCollapse()
        {
            if (Agent == IntPtr.Zero || WorldEntry == null) return;
            // Stage 1 (0..0.30s): drop legs to 97% relaxed immediately so knees buckle under gravity,
            // while torso/arms fold with heavier muscular damping (0.32) before settling fully limp!
            nm_agent_task_stop(Agent);
            nm_msg_send_text(Agent, WorldEntry.World, "stopAllBehaviours");
            nm_msg_send_text(Agent, WorldEntry.World, "bodyRelax mask=lb relaxation=97 damping=0.24 holdPose=true");
            nm_msg_send_text(Agent, WorldEntry.World, "bodyRelax mask=un relaxation=95 damping=0.24 holdPose=true");
            nm_msg_send_text(Agent, WorldEntry.World, "bodyRelax mask=ub relaxation=88 damping=0.32 holdPose=true");
        }

        private void GoFullyLimp()
        {
            if (Agent == IntPtr.Zero || WorldEntry == null) return;
            // Stage 2: relax 99% with weighted tendon damping (0.26x instead of frictionless 0.12x) and holdPose=true
            // so corpses drape with genuine GTA IV / RDR2 weight on the floor instead of bouncing or flopping wildly.
            ClearPartialKeyframe();
            nm_agent_keyframe(Agent, "fb", 0);
            dyingCollapseActive = false;
            nm_agent_task_stop(Agent);
            nm_msg_send_text(Agent, WorldEntry.World, "stopAllBehaviours");
            nm_msg_send_text(Agent, WorldEntry.World, "bodyRelax relaxation=99 damping=0.26 holdPose=true");
            if (Actor != null && Actor.dead)
            {
                nm_agent_set_dead(Agent, 1);
                nm_agent_set_reactions(Agent, 0);
            }
        }

        public void TriggerFlinch(Vector3 from)
        {
            if (!EnsureTakenOver(startBalanced: true, alreadyFallen: false)) return;
            nm_agent_task_flinch(Agent, WorldEntry.World, null, ToNmVec(from));
        }

        public void UpdateLogic(float dt)
        {
            if (Actor == null)
            {
                ReleaseImmediate(restoreGame: false);
                return;
            }

            if (Phase == RagdollPhase.BlendingToStand)
            {
                blendTimer += dt;
                if (blendTimer >= blendDuration)
                {
                    animBlendBones = null;
                    Phase = RagdollPhase.Animated;
                }
                return;
            }

            if (!IsSimulating) return;

            if (IsSyncLockstepControlled)
            {
                var pArr = new float[3];
                var vArr = new float[3];
                nm_agent_get_com(Agent, pArr, vArr);
                lastComPos = ToUnityVec(pArr) + SyncVisualOffset;
                lastComVel = ToUnityVec(vArr);
                return;
            }

            // Decay burst impulse budget swiftly (~0.18s window) so rapid gunfire keeps full pushback punch on every round
            if (burstImpulseUsed > 0f)
            {
                float decayRate = Mathf.Max(config.MaxBurstImpulse.Value, 120f) / 0.18f;
                burstImpulseUsed = Mathf.Max(0f, burstImpulseUsed - decayRate * dt);
            }

            // Keep alive/dead state synced with Ravenfield (preserve DyingStagger while the bot clutches wound & stumbles!)
            if (Actor.dead && Phase != RagdollPhase.DeadSimulating && Phase != RagdollPhase.DyingStagger)
            {
                MarkDead();
                GoFullyLimp();
                deadRelaxed = true;
            }
            if (IsDeadOrFrozen && !Actor.dead && !IsSyncLockstepControlled)
            {
                if (HealthState != null && HealthState.IsDeadByLocational && !Actor.hasHeroArmor && !Actor.isInvulnerable && Plugin.LodManager != null)
                {
                    Plugin.LodManager.KillActorFromBleedout(Actor, HealthState);
                    return;
                }
                EnterActiveFallenState();
            }

            // Read COM position & velocity for state logic and diagnostics
            var posArr = new float[3];
            var velArr = new float[3];
            nm_agent_get_com(Agent, posArr, velArr);
            lastComPos = ToUnityVec(posArr);
            lastComVel = ToUnityVec(velArr);

            // Keep Ravenfield's parachute countdown reset while Delirium owns a grounded/non-skydiving alive bot
            // (since Patch_Actor_UpdateRagdollStates suppresses Actor.UpdateRagdollStates which normally resets it!)
            if (!Actor.dead && !IsPlayer && lastComVel.y > -4.0f)
            {
                Patches.RavenfieldPatches.KeepParachuteCountdownReset(Actor);
            }

            // Re-anchor Delirium static world geometry if the ragdoll moved far from its spawn world (e.g. blasted / dragged / hill tumble)
            worldReanchorCooldown -= dt;
            if (worldReanchorCooldown <= 0f)
            {
                worldReanchorCooldown = 0.5f;
                ReanchorWorldIfNeeded();
            }

            // Sync Ravenfield WaterLevel -> Delirium buoyancy
            if (config.EnableWaterBuoyancy.Value && WaterLevel.instance != null)
            {
                if (WaterLevel.IsInWater(lastComPos, out float depth))
                {
                    nm_agent_set_water(Agent, WorldEntry.World, lastComPos.y + depth);
                }
                else
                {
                    nm_agent_set_water(Agent, WorldEntry.World, float.NaN);
                }
            }

            // Smoothly fade upper-arm gun-holding carry-through so arms peel off the rifle fluidly into wound reaction
            if (hasIncomingArmFollow)
            {
                armFollowTimer += dt;
                if (armFollowTimer >= armFollowDuration || Phase != RagdollPhase.ActiveStagger)
                {
                    ClearIncomingArmFollow();
                }
                else
                {
                    float u = Mathf.SmoothStep(0f, 1f, armFollowTimer / armFollowDuration);
                    nm_agent_follow(Agent, "ua", 0.72f * (1f - u));
                }
            }

            // Pulsing wound bleeding during DyingStagger & early DeadSimulating (mirrors Playroom wounds_frame)
            if (dyingWoundPart >= 0 && (Phase == RagdollPhase.DyingStagger || Phase == RagdollPhase.DeadSimulating))
            {
                TickWoundBleeding(dt);
            }

            // Startled reflex blind-fire discharge ("ปืนลั่น") during stagger, sudden fall, or dying collapse
            if (blindFireActive || blindFirePendingStart)
            {
                TickBlindFire(dt);
            }

            // Wounded standing (1-leg hop, stomach/chest clutch, disabled off-hand), crawling (1/2-leg, fallen stomach), and surrendering
            if (Phase == RagdollPhase.WoundedStanding || Phase == RagdollPhase.WoundedCrawling || Phase == RagdollPhase.Surrendering)
            {
                UpdateWoundedPhaseLogic(dt);
                return;
            }

            // DyingStagger: bot is fatally wounded, clutching wound, bleeding, staggering & bracing walls before collapsing
            if (Phase == RagdollPhase.DyingStagger)
            {
                dyingStaggerElapsed += dt;
                // Keep native dead=0 during DyingStagger so NM_XR_WALL, NM_XR_LEDGE, rollDownStairs & ShotTask stay alive!
                if (nm_agent_is_dead(Agent) == 1)
                    nm_agent_set_dead(Agent, 0);

                // Re-arm leanInDirection after tick 1 (nm.rs clears self.lean when shot first activates dbm!)
                // ONLY while still upright and balancing so we never push a falling body sideways/wrong-way.
                if (!dyingLeanArmed && dyingStaggerElapsed >= 0.04f && !dyingRelaxTriggered)
                {
                    dyingLeanArmed = true;
                    if (nm_agent_has_fallen(Agent) == 0 && nm_agent_is_balancing(Agent) == 1)
                        SendCleanLeanInDirection(dyingStaggerDir, dyingLeanAmount);
                }

                // Defiant last-stand ("ฮึดสู้"): while clutching wound upright in DyingStagger, visibly raise gun & fire back!
                if (staggerDefiantFightBack && !dyingRelaxTriggered && !blindFireActive &&
                    nm_agent_has_fallen(Agent) == 0 && nm_agent_is_balancing(Agent) == 1)
                {
                    woundedCombat.TickDefiantStaggerFightBack(HealthState, Agent, WorldEntry.World, dt, weaponRagdollHand, allowFire: true);
                    if (woundedCombat.CurrentAimTarget != Vector3.zero)
                    {
                        nm_msg_begin(Agent, "headLook");
                        nm_msg_set_bool(Agent, "start", 1);
                        nm_msg_set_vec3(Agent, "pos", ToNmVec(woundedCombat.CurrentAimTarget));
                        nm_msg_set_float(Agent, "stiffness", 9.0f);
                        nm_msg_set_float(Agent, "damping", 1.25f);
                        nm_msg_set_bool(Agent, "alwaysLook", 1);
                        nm_msg_send(Agent, WorldEntry.World);
                    }
                }
                else if (staggerDefiantFightBack && dyingRelaxTriggered)
                {
                    staggerDefiantFightBack = false;
                    woundedCombat.StopPointArm(Agent, WorldEntry.World);
                }

                // Mid-stagger muscle fade: after clutching & staggering upright for ~45% of the window,
                // drop stayUpright and trigger native shotRelax so knees buckle and body collapses naturally.
                if (!dyingRelaxTriggered && dyingStaggerElapsed >= dyingStaggerDuration * 0.45f)
                {
                    dyingRelaxTriggered = true;
                    staggerDefiantFightBack = false;
                    woundedCombat.StopPointArm(Agent, WorldEntry.World);
                    float rem = Mathf.Max(dyingStaggerDuration - dyingStaggerElapsed, 0.45f);
                    var ic = System.Globalization.CultureInfo.InvariantCulture;
                    nm_msg_send_text(Agent, WorldEntry.World, "stayUpright start=false");
                    nm_msg_send_text(Agent, WorldEntry.World, string.Format(ic, "shotRelax relaxPeriod={0:F2}", rem));
                }

                bool dyingFallen = nm_agent_has_fallen(Agent) == 1;
                bool dyingBal = nm_agent_is_balancing(Agent) == 1;
                bool expired = dyingStaggerElapsed >= dyingStaggerDuration;
                bool collapsedLow = dyingStaggerElapsed >= 0.40f && !dyingBal && lastComVel.y < -0.5f;

                if (dyingFallen || expired || collapsedLow)
                {
                    TransitionDyingStaggerToCollapse(immediateLimp: false, cancelAgony: false);
                }
                return;
            }

            // Dead corpse dying collapse, agony, relaxation & settling check (frees LOD slot once limp and settled)
            if (Phase == RagdollPhase.DeadSimulating)
            {
                deadElapsed += dt;

                // Use live Delirium part transforms (not stale pre-LateUpdate Unity bones) and a strict floor-normal
                // sampler so vertical walls / moldings / props never spoof groundY and freeze a corpse mid-air!
                Vector3 pelvisPos = hips != null ? hips.position : lastComPos;
                var deadPelvisPos = new float[3];
                if (nm_agent_get_part_transform(Agent, 0, deadPelvisPos, null) >= 0)
                    pelvisPos = ToUnityVec(deadPelvisPos);

                float groundY = runtime.SampleFloorHeightBelow(pelvisPos, Actor.transform, pelvisPos.y - 4f);
                float hipsHeightAboveGround = pelvisPos.y - groundY;
                float headHeightAboveGround = hipsHeightAboveGround;
                var deadHeadPos = new float[3];
                if (nm_agent_get_part_transform(Agent, 12, deadHeadPos, null) >= 0)
                    headHeightAboveGround = ToUnityVec(deadHeadPos).y - groundY;

                bool hasContact = false;
                for (int k = 0; k < 21; k++)
                {
                    if (nm_agent_get_part_contact(Agent, k) != 0)
                    {
                        hasContact = true;
                        break;
                    }
                }

                // Measure real height of BOTH hips and head above a true floor surface so a crouching/squatting/
                // wall-leaning or mid-air falling corpse is NEVER mistakenly frozen before finishing its ragdoll!
                bool onGroundOrLow = hipsHeightAboveGround > -0.25f * scale &&
                                     hipsHeightAboveGround < 0.46f * scale &&
                                     headHeightAboveGround < 0.65f * scale;
                deadLastOnGround = onGroundOrLow && hasContact;
                bool verticalSettled = Mathf.Abs(lastComVel.y) < 0.18f;

                // Muscle-driven dying collapse phase: weakened catchFall + NM_XR_WALL/LEDGE/stairs active while going down
                if (dyingCollapseActive)
                {
                    bool hitFloor = (deadElapsed >= 0.45f && onGroundOrLow) || deadElapsed >= 1.15f;
                    if (!hitFloor)
                    {
                        return;
                    }
                    dyingCollapseActive = false;
                }

                // Optional dying movement before expiring (visible writhe / curl / weak reach on the ground)
                if (deathAgonyScheduled && !deathAgonyDone)
                {
                    if (!deathAgonyActive)
                    {
                        // Wait until corpse actually reaches the floor before starting ground agony!
                        if (onGroundOrLow && hasContact && deadElapsed >= 0.35f)
                        {
                            deathAgonyActive = true;
                            deathAgonyElapsed = 0f;
                            // Fade once at halfway so the writhe wave runs uninterrupted through its full cycle
                            deathAgonyNextUpdate = deathAgonyDuration * 0.55f;
                            ApplyDeathAgonyWave(0f);
                            if (config.DebugLog.Value)
                                Plugin.Log.LogInfo($"[Delirium] Death agony started for {Actor.name} (style={deathAgonyStyle}, dur={deathAgonyDuration:F2}s)");
                        }
                        else if (deadElapsed >= 1.8f && !onGroundOrLow)
                        {
                            // Still falling or snagged upright -> cancel agony and go fully limp so gravity drops them
                            CancelDeathAgonyAndGoLimp();
                        }
                        return;
                    }

                    deathAgonyElapsed += dt;
                    if (deathAgonyElapsed >= deathAgonyDuration)
                    {
                        // Final breath finished: smoothly drain all remaining muscle tension into full limp
                        CancelDeathAgonyAndGoLimp();
                    }
                    else
                    {
                        if (deathAgonyElapsed >= deathAgonyNextUpdate)
                        {
                            deathAgonyNextUpdate = deathAgonyDuration + 1f;
                            ApplyDeathAgonyWave(0.65f);
                        }
                        return;
                    }
                }

                // Transition from Stage 1 dying crumple into Stage 2 full 99% floppy limp
                if (!deadRelaxed && ((onGroundOrLow && deadElapsed >= 0.25f) || deadElapsed >= 0.32f))
                {
                    GoFullyLimp();
                    deadRelaxed = true;
                    deadAnchorPos = lastComPos;
                    deadAnchorElapsed = 0f;
                    deadStillElapsed = 0f;
                }

                float hardFreezeLimit = 8.0f + (deathAgonyDone ? deathAgonyDuration : 0f);
                if (deadRelaxed)
                {
                    bool resting = nm_agent_is_resting(Agent, WorldEntry.World) == 1;

                    // Prevent dead corpses from staying balanced upright, squatting, or propped against a wall
                    if (!onGroundOrLow && deadElapsed >= 0.40f && lastComVel.magnitude < 0.40f && (hipsHeightAboveGround > 0.48f * scale || headHeightAboveGround > 0.68f * scale))
                    {
                        Vector3 slumpDir = (Actor.transform.forward * (UnityEngine.Random.value < 0.5f ? 1f : -1f) + Actor.transform.right * UnityEngine.Random.Range(-0.75f, 0.75f)).normalized;
                        Vector3 at = pelvisPos + Vector3.up * 0.35f;
                        ApplyNaturalDistributedImpulse(10, at, slumpDir, 22f, out _, out _);
                    }

                    bool groundedContact = onGroundOrLow && (hasContact || resting);
                    if (groundedContact && verticalSettled && (resting || lastComVel.magnitude < config.FreezeDeadVelocityThreshold.Value))
                        deadStillElapsed += dt;
                    else
                        deadStillElapsed = 0f;

                    // Displacement-based settling: ONLY count while actually on the floor with contact and not falling!
                    if (groundedContact && verticalSettled && (lastComPos - deadAnchorPos).sqrMagnitude < 0.08f * 0.08f)
                    {
                        deadAnchorElapsed += dt;
                    }
                    else
                    {
                        deadAnchorPos = lastComPos;
                        deadAnchorElapsed = 0f;
                    }

                    bool canNormalFreeze = groundedContact && verticalSettled && deadElapsed >= 0.90f &&
                        (deadStillElapsed >= config.FreezeDeadAfterSeconds.Value ||
                         deadAnchorElapsed >= 1.4f ||
                         (resting && deadStillElapsed >= 0.45f));
                    bool canHardFreezeOnGround = deadElapsed >= hardFreezeLimit && verticalSettled && groundedContact;

                    if (canNormalFreeze || canHardFreezeOnGround)
                    {
                        FreezeDeadCorpse();
                    }
                    else if (deadElapsed >= hardFreezeLimit + 4.0f && !groundedContact)
                    {
                        // Snagged/airborne past hard timeout: hand off to live Unity PhysX gravity instead of freezing mid-air!
                        ReleaseDeadToVanillaPhysics();
                    }
                }
                else if (deadElapsed >= hardFreezeLimit && verticalSettled && onGroundOrLow && hasContact)
                {
                    FreezeDeadCorpse();
                }
                return;
            }

            // Alive bot/player state transitions
            bool hasFallen = nm_agent_has_fallen(Agent) == 1;
            bool balancing = nm_agent_is_balancing(Agent) == 1;
            bool settled = nm_agent_is_settled(Agent) == 1;

            if (Phase == RagdollPhase.ActiveStagger)
            {
                staggerElapsed += dt;
                if (!aliveLeanArmed && staggerElapsed >= 0.04f && staggerElapsed < 0.25f)
                {
                    aliveLeanArmed = true;
                    aliveLeanStopSent = false;
                    if (nm_agent_has_fallen(Agent) == 0 && nm_agent_is_balancing(Agent) == 1)
                        SendCleanLeanInDirection(aliveStaggerDir, aliveLeanAmount);
                    else
                        aliveLeanStopSent = true;
                }
                else if (aliveLeanArmed && !aliveLeanStopSent && staggerElapsed >= aliveLeanDuration)
                {
                    aliveLeanStopSent = true;
                    nm_msg_send_text(Agent, WorldEntry.World, "leanInDirection start=false");
                }

                // Check direct floor support beneath live pelvis so a bot staggered off a ledge/roof/balcony
                // NEVER snaps back to WoundedStanding or standing animation on the old edge!
                bool hasFloorUnderPelvis = CheckLivePelvisFloorSupport(1.60f * scale, out Vector3 staggerPelvis, out float staggerFloorY, out float staggerHipH);
                bool droppingOffEdge = (!hasFloorUnderPelvis && staggerElapsed >= 0.08f) || lastComVel.y < -1.35f;
                bool safelyStandingOnFloor = hasFloorUnderPelvis &&
                                             staggerHipH >= 0.68f * scale &&
                                             staggerHipH <= 1.35f * scale &&
                                             Mathf.Abs(lastComVel.y) < 0.45f &&
                                             IsHeadUprightAbovePelvis(staggerPelvis);

                if (hasFallen || droppingOffEdge)
                {
                    staggerDefiantFightBack = false;
                    woundedCombat.StopPointArm(Agent, WorldEntry.World);
                    pendingWoundedTransitionTimer = 0f;
                    settledElapsed = 0f;
                    if (HealthState != null && HealthState.IsWounded)
                    {
                        if (HealthState.Condition == WoundedCondition.HoppingOneLeg)
                        {
                            HealthState.IsFallenWithOneDeadLeg = true;
                            HealthState.ResolveCondition();
                        }
                        if (HealthState.Condition == WoundedCondition.CrawlingOneLeg ||
                            HealthState.Condition == WoundedCondition.CrawlingTwoLegs ||
                            HealthState.Condition == WoundedCondition.FallenStomachClutch ||
                            HealthState.Condition == WoundedCondition.SurrenderingGround)
                        {
                            TransitionToWoundedBehavior(HealthState);
                            return;
                        }
                    }
                    EnterActiveFallenState();
                    if (droppingOffEdge && !hasFloorUnderPelvis && Agent != IntPtr.Zero && WorldEntry != null)
                    {
                        nm_msg_send_text(Agent, WorldEntry.World, "stayUpright start=false");
                        nm_agent_task_high_fall(Agent, WorldEntry.World, null, IsPlayer ? 1 : 0);
                        fallenCatchFallSent = true;
                    }
                    return;
                }

                // While startled blind-fire is actively discharging, let it finish before transitioning or recovering
                if (blindFireActive)
                    return;

                // Defiant fight-back ("ฮึดสู้"): left arm clutches wound via Shot (noReachRight=true), right arm visibly
                // raises & aims gun at the shooter and fires back only once physically aligned!
                if (staggerDefiantFightBack && !IsPlayer && safelyStandingOnFloor && balancing)
                {
                    bool suppressCombat = Plugin.LodManager != null && Plugin.LodManager.IsSuppressingWoundedCombat(Actor);
                    woundedCombat.TickDefiantStaggerFightBack(HealthState, Agent, WorldEntry.World, dt, weaponRagdollHand, allowFire: !suppressCombat);
                    if (woundedCombat.CurrentAimTarget != Vector3.zero)
                    {
                        nm_msg_begin(Agent, "headLook");
                        nm_msg_set_bool(Agent, "start", 1);
                        nm_msg_set_vec3(Agent, "pos", ToNmVec(woundedCombat.CurrentAimTarget));
                        nm_msg_set_float(Agent, "stiffness", 9.0f);
                        nm_msg_set_float(Agent, "damping", 1.25f);
                        nm_msg_set_bool(Agent, "alwaysLook", 1);
                        nm_msg_send(Agent, WorldEntry.World);
                    }
                }
                else if (staggerDefiantFightBack && (!safelyStandingOnFloor || !balancing))
                {
                    woundedCombat.StopPointArm(Agent, WorldEntry.World);
                }

                // After a rapid-fire burst pauses while still standing wounded, smoothly enter WoundedStanding ONLY
                // when genuinely supported on solid floor (syncing Actor root to current floor spot first so SetPartialKeyframe
                // never teleports the bot back onto an edge!).
                if (pendingWoundedTransitionTimer > 0f)
                {
                    pendingWoundedTransitionTimer -= dt;
                    if (pendingWoundedTransitionTimer <= 0f && HealthState != null && HealthState.IsWounded)
                    {
                        if (safelyStandingOnFloor && balancing)
                        {
                            SyncActorRootToFloor(new Vector3(staggerPelvis.x, staggerFloorY, staggerPelvis.z));
                            TransitionToWoundedBehavior(HealthState);
                            return;
                        }
                        // Still unsteady or tipping near an edge: wait briefly instead of snapping back
                        pendingWoundedTransitionTimer = 0.15f;
                    }
                }

                bool standingStill = safelyStandingOnFloor && (settled || (balancing && lastComVel.magnitude < 0.35f)) && staggerElapsed > 0.35f;
                if (standingStill)
                    settledElapsed += dt;
                else
                    settledElapsed = 0f;

                if (settledElapsed >= config.StaggerRecoverSeconds.Value ||
                    staggerElapsed >= config.MaxStaggerTimeBeforeForceRecover.Value)
                {
                    if (safelyStandingOnFloor)
                    {
                        if (HealthState != null && HealthState.IsWounded)
                        {
                            if (IsGroundOrIncapacitatedCondition(HealthState.Condition))
                            {
                                TransitionToWoundedBehavior(HealthState);
                            }
                            else if (!Actor.fallenOver)
                            {
                                SyncActorRootToFloor(new Vector3(staggerPelvis.x, staggerFloorY, staggerPelvis.z));
                                TransitionToWoundedBehavior(HealthState);
                            }
                            else
                            {
                                BeginBlendBackToStanding();
                            }
                        }
                        else
                        {
                            BeginBlendBackToStanding();
                        }
                    }
                    else
                    {
                        EnterActiveFallenState();
                    }
                }
            }
            else if (Phase == RagdollPhase.ActiveFallen)
            {
                // Make sure Rust never considers an alive fallen actor dead
                if (nm_agent_is_dead(Agent) == 1)
                    nm_agent_set_dead(Agent, 0);

                fallenElapsed += dt;

                // Check live pelvis support directly above a real floor surface (no radial ledge pull!)
                bool hasFloorNear = CheckLivePelvisFloorSupport(0.75f * scale, out Vector3 fallenPelvis, out float fallenFloorY, out float fallenHipH);
                bool restingOnFloor = hasFloorNear &&
                                      fallenHipH > -0.25f * scale &&
                                      fallenHipH < 0.62f * scale &&
                                      Mathf.Abs(lastComVel.y) < 0.38f;
                bool settledForDownedAction = restingOnFloor && lastComVel.magnitude < 1.15f;

                if (settledForDownedAction)
                    fallenGroundedElapsed += dt;
                else
                    fallenGroundedElapsed = 0f;

                // If the ragdoll is hanging/snagged at a ledge lip with its pelvis over empty air, never force get-up
                // back onto the ledge; relax lingering tasks gently so gravity pulls it naturally off the edge!
                if (!hasFloorNear && lastComVel.magnitude < 0.60f && fallenElapsed >= 0.45f)
                {
                    fallenLedgeHangElapsed += dt;
                    if (fallenLedgeHangElapsed >= 0.55f)
                    {
                        fallenLedgeHangElapsed = 0f;
                        if (activeFallenBehaviorActive)
                        {
                            woundedCombat.StopPointArm(Agent, WorldEntry.World);
                            StopActiveWoundedBehavior();
                            activeFallenBehaviorActive = false;
                        }
                        nm_agent_task_stop(Agent);
                        nm_msg_send_text(Agent, WorldEntry.World, "stopAllBehaviours");
                        nm_msg_send_text(Agent, WorldEntry.World, "bodyRelax relaxation=80 damping=0.35 holdPose=false");
                        fallenTaskStopped = true;
                    }
                }
                else
                {
                    fallenLedgeHangElapsed = 0f;
                }

                // If actively running downed fight-back / writhing and knocked off a ledge into mid-air, cancel immediately!
                if (activeFallenBehaviorActive && (!hasFloorNear || lastComVel.y < -0.95f))
                {
                    woundedCombat.StopPointArm(Agent, WorldEntry.World);
                    StopActiveWoundedBehavior();
                    activeFallenBehaviorActive = false;
                    downedFightBackElapsed = 0f;
                }

                // Transition stumbling / newly-fallen alive bots into active hand-bracing catchFall as they drop
                if (!fallenCatchFallSent && !activeFallenBehaviorActive && (hasFallen || fallenElapsed >= 0.32f))
                {
                    fallenCatchFallSent = true;
                    nm_msg_send_text(Agent, WorldEntry.World,
                        "catchFall start=true armsStiffness=10.8 torsoStiffness=8.4 legsStiffness=4.8 forwardMaxArmOffset=0.82 backwardsMinArmOffset=-0.22 zAxisSpinReduction=0.60 useHeadLook=true");
                }

                // If somehow recovered onto feet without falling AND actually standing tall upright on solid ground, allow stand recovery
                if (!hasFallen && settled && !wasFallenBeforeTakeover && !activeFallenBehaviorActive &&
                    !(HealthState != null && IsGroundOrIncapacitatedCondition(HealthState.Condition)) &&
                    fallenElapsed >= 0.35f &&
                    Mathf.Abs(lastComVel.y) < 0.35f &&
                    CheckLivePelvisFloorSupport(1.35f * scale, out Vector3 standPelvis, out _, out float standHipH) &&
                    standHipH >= 0.72f * scale && standHipH <= 1.35f * scale &&
                    IsHeadUprightAbovePelvis(standPelvis))
                {
                    BeginBlendBackToStanding();
                    return;
                }

                // Wait until actually landed & settled on the floor (~0.35s settled, >=0.50s fallen), then run rolled
                // downed fight-back (supine/prone aim with deliberate slow raise) OR natural writhing.
                // Skip injury-writhing for unshot trips / FallOver events (only writhe when actually wounded or shot/blasted!)
                bool fromCombatHit = !string.IsNullOrEmpty(LastTakeoverReason) &&
                                     (LastTakeoverReason.StartsWith("LocShot", StringComparison.Ordinal) ||
                                      LastTakeoverReason.StartsWith("Shot", StringComparison.Ordinal) ||
                                      LastTakeoverReason.StartsWith("Explosion", StringComparison.Ordinal) ||
                                      LastTakeoverReason.StartsWith("Melee", StringComparison.Ordinal));
                bool isHurtOrWounded = (HealthState != null && HealthState.IsWounded) ||
                                       (fromCombatHit && Actor != null && Actor.health < Actor.maxHealth * 0.95f);
                if (!IsPlayer && isHurtOrWounded && fallenElapsed >= 0.72f && !blindFireActive &&
                    (activeFallenBehaviorActive || (settledForDownedAction && fallenGroundedElapsed >= 0.45f)))
                {
                    EnsureDownedBehaviorRolled(isIncapacitated: false);
                    bool suppressDownedCombat = Plugin.LodManager != null && Plugin.LodManager.IsSuppressingWoundedCombat(Actor);
                    Vector3 pelvisPos = fallenPelvis;
                    float safeGroundY = hasFloorNear ? fallenFloorY : -100000f;
                    float weakness = HealthState != null ? HealthState.Weakness01 : 0.15f;
                    int woundPart = HealthState != null ? HealthState.LastHitPart : 8;
                    int pStyle = HealthState != null ? HealthState.WoundedPostureStyle : downedWritheStyle;
                    float wHunch = HealthState != null ? HealthState.WoundedHunchBias : downedWritheHunch;
                    float wSide = HealthState != null ? HealthState.WoundedSideBias : downedWritheSide;
                    float wLocalSide = HealthState != null ? HealthState.WoundedLocalSide : downedWritheSide;
                    bool clutchLeft = downedFightBackClutchLeft && (HealthState == null || !HealthState.LeftArmRuined);

                    if (downedFightBackActive && !suppressDownedCombat)
                    {
                        if (!activeFallenBehaviorActive)
                        {
                            // Fresh ground aim state: guarantees full prop-up + visible arm raise + alignment hold before any shot!
                            woundedCombat.Reset();
                        }
                        downedFightBackElapsed += dt;
                        EnsureWeaponVisibleInRagdollHand();
                        woundedCombat.TickGroundWounded(HealthState, Agent, WorldEntry.World, dt, pelvisPos, weaponRagdollHand, isStomachGroundClutch: true, allowFire: restingOnFloor, floorY: hasFloorNear ? fallenFloorY : float.NaN);

                        bool hasTarget = restingOnFloor && woundedCombat.CurrentAimTarget != Vector3.zero;
                        if (!activeFallenBehaviorActive)
                        {
                            nm_agent_task_stop(Agent);
                            fallenTaskStopped = true;
                            activeFallenBehaviorActive = true;
                            activeWoundedBehavior = "woundedClutch";
                            nm_msg_begin(Agent, "woundedClutch");
                            nm_msg_set_bool(Agent, "start", 1);
                            nm_msg_set_int(Agent, "woundPart", woundPart);
                            nm_msg_set_bool(Agent, "onGround", 1);
                            nm_msg_set_vec3(Agent, "aimTarget", ToNmVec(hasTarget ? woundedCombat.CurrentAimTarget : Vector3.zero));
                            nm_msg_set_float(Agent, "hunchAmount", wHunch);
                            nm_msg_set_float(Agent, "sideBias", wSide);
                            nm_msg_set_float(Agent, "woundSide", wLocalSide);
                            nm_msg_set_int(Agent, "postureStyle", pStyle);
                            nm_msg_set_float(Agent, "weakness", weakness);
                            nm_msg_set_bool(Agent, "useLeftArm", clutchLeft ? 1 : 0);
                            nm_msg_set_bool(Agent, "writhing", hasTarget ? 0 : 1);
                            nm_msg_set_float(Agent, "groundZ", safeGroundY);
                            nm_msg_send(Agent, WorldEntry.World);
                        }
                        else
                        {
                            nm_msg_begin(Agent, "woundedClutch");
                            nm_msg_set_vec3(Agent, "aimTarget", ToNmVec(hasTarget ? woundedCombat.CurrentAimTarget : Vector3.zero));
                            nm_msg_set_float(Agent, "hunchAmount", wHunch);
                            nm_msg_set_float(Agent, "sideBias", wSide);
                            nm_msg_set_float(Agent, "woundSide", wLocalSide);
                            nm_msg_set_int(Agent, "postureStyle", pStyle);
                            nm_msg_set_float(Agent, "weakness", weakness);
                            nm_msg_set_bool(Agent, "useLeftArm", clutchLeft ? 1 : 0);
                            nm_msg_set_bool(Agent, "writhing", hasTarget ? 0 : 1);
                            nm_msg_set_float(Agent, "groundZ", safeGroundY);
                            nm_msg_send(Agent, WorldEntry.World);
                        }

                        bool finishedBursts = woundedCombat.CompletedBurstCount >= downedFightBackMaxBursts;
                        bool lostTargetTimeout = !hasTarget && downedFightBackElapsed >= 1.35f;
                        bool maxFightTime = downedFightBackElapsed >= 6.5f;
                        if ((finishedBursts || lostTargetTimeout || maxFightTime) && restingOnFloor)
                        {
                            woundedCombat.StopPointArm(Agent, WorldEntry.World);
                            StopActiveWoundedBehavior();
                            activeFallenBehaviorActive = false;
                            RequestGetUpFromFallen();
                        }
                        return;
                    }
                    else if (config.EnableDownedFightBack.Value)
                    {
                        // Roll failed: natural ground writhing & wound clutching for downedWritheDuration before getting up
                        downedFightBackElapsed += dt;
                        if (!activeFallenBehaviorActive)
                        {
                            nm_agent_task_stop(Agent);
                            fallenTaskStopped = true;
                            activeFallenBehaviorActive = true;
                            activeWoundedBehavior = "woundedClutch";
                            nm_msg_begin(Agent, "woundedClutch");
                            nm_msg_set_bool(Agent, "start", 1);
                            nm_msg_set_int(Agent, "woundPart", woundPart);
                            nm_msg_set_bool(Agent, "onGround", 1);
                            nm_msg_set_vec3(Agent, "aimTarget", ToNmVec(Vector3.zero));
                            nm_msg_set_float(Agent, "hunchAmount", wHunch);
                            nm_msg_set_float(Agent, "sideBias", wSide);
                            nm_msg_set_float(Agent, "woundSide", wLocalSide);
                            nm_msg_set_int(Agent, "postureStyle", pStyle);
                            nm_msg_set_float(Agent, "weakness", weakness);
                            nm_msg_set_bool(Agent, "useLeftArm", (HealthState != null && HealthState.LeftArmRuined) ? 0 : 1);
                            nm_msg_set_bool(Agent, "writhing", 1);
                            nm_msg_set_float(Agent, "groundZ", safeGroundY);
                            nm_msg_send(Agent, WorldEntry.World);
                        }
                        else
                        {
                            nm_msg_begin(Agent, "woundedClutch");
                            nm_msg_set_vec3(Agent, "aimTarget", ToNmVec(Vector3.zero));
                            nm_msg_set_float(Agent, "hunchAmount", wHunch);
                            nm_msg_set_float(Agent, "sideBias", wSide);
                            nm_msg_set_float(Agent, "woundSide", wLocalSide);
                            nm_msg_set_int(Agent, "postureStyle", pStyle);
                            nm_msg_set_float(Agent, "weakness", weakness);
                            nm_msg_set_bool(Agent, "writhing", 1);
                            nm_msg_set_float(Agent, "groundZ", safeGroundY);
                            nm_msg_send(Agent, WorldEntry.World);
                        }

                        if ((downedFightBackElapsed >= downedWritheDuration || fallenElapsed >= config.MaxFallenBeforeGetUp.Value + 1.5f) && restingOnFloor)
                        {
                            StopActiveWoundedBehavior();
                            activeFallenBehaviorActive = false;
                            RequestGetUpFromFallen();
                        }
                        return;
                    }
                }

                // After ~0.9s on the floor, stop lingering shot/writhe tasks so limbs settle cleanly for get-up
                if (!fallenTaskStopped && restingOnFloor && fallenElapsed >= 0.9f)
                {
                    nm_agent_task_stop(Agent);
                    fallenTaskStopped = true;
                }

                float stillTarget = config.LyingStillBeforeGetUp.Value;
                if (restingOnFloor && lastComVel.magnitude < 0.28f)
                    fallenStillElapsed += dt;
                else
                    fallenStillElapsed = 0f;

                if (restingOnFloor && (lastComPos - fallenAnchorPos).sqrMagnitude < 0.12f * 0.12f)
                {
                    fallenAnchorElapsed += dt;
                }
                else
                {
                    fallenAnchorPos = lastComPos;
                    fallenAnchorElapsed = 0f;
                }

                // Trigger pure-Delirium get-up (AI bots) or Ravenfield GetUp (player / when toggle off)
                // STRICTLY ONLY when resting on a real floor directly beneath the pelvis — NEVER mid-air or hanging off a ledge!
                if (restingOnFloor &&
                    (nm_agent_should_get_up(Agent, stillTarget) == 1 ||
                     fallenStillElapsed >= stillTarget ||
                     (fallenElapsed >= 1.1f && fallenAnchorElapsed >= stillTarget) ||
                     fallenElapsed >= config.MaxFallenBeforeGetUp.Value))
                {
                    RequestGetUpFromFallen();
                }
            }
            else if (Phase == RagdollPhase.PhysicsGetUp)
            {
                if (nm_agent_is_dead(Agent) == 1)
                    nm_agent_set_dead(Agent, 0);

                physicsGetUpElapsed += dt;
                bool hasGetUpFloor = CheckLivePelvisFloorSupport(1.45f * scale, out Vector3 hipPos, out float groundY, out float hipHeight);
                if (!hasGetUpFloor || lastComVel.y < -1.4f)
                {
                    // Slid or fell off a ledge while getting up -> abort get-up and fall cleanly!
                    CancelPhysicsGetUp(fallIfLow: false);
                    EnterActiveFallenState();
                    return;
                }

                float headAboveHips = 0f;
                var headPosArr = new float[3];
                if (nm_agent_get_part_transform(Agent, 12, headPosArr, null) >= 0)
                    headAboveHips = ToUnityVec(headPosArr).y - hipPos.y;
                else
                    headAboveHips = 0.50f * scale;

                bool learnedRunning = nm_agent_learned_getup_running(Agent) == 1;
                bool isHighEnough = hipHeight >= 0.76f * scale &&
                                    hipHeight <= 1.35f * scale &&
                                    headAboveHips >= 0.44f * scale &&
                                    Mathf.Abs(lastComVel.y) < 0.45f;

                if (isHighEnough && !physicsGetUpFallbackActive && (!learnedRunning || balancing))
                {
                    physicsGetUpStandingElapsed += dt;
                    if (physicsGetUpStandingElapsed >= 0.18f || !learnedRunning)
                    {
                        CancelPhysicsGetUp(fallIfLow: false);
                        BeginBlendBackToStanding(fromPhysicsGetUp: true);
                        return;
                    }
                }
                else
                {
                    physicsGetUpStandingElapsed = 0f;
                }

                if (!physicsGetUpFallbackActive)
                {
                    // If getup.net finished without reaching standing (e.g. tight corner / extreme skin) or timed out -> smooth Delirium upright assist!
                    if ((!learnedRunning && physicsGetUpElapsed >= 0.35f) || physicsGetUpElapsed >= 3.2f)
                    {
                        nm_agent_learned_getup(Agent, null);
                        physicsGetUpFallbackActive = true;
                        physicsGetUpFallbackElapsed = 0f;
                        Vector3 face = hips != null ? Vector3.ProjectOnPlane(hips.forward, Vector3.up) : Actor.transform.forward;
                        if (face.sqrMagnitude < 1e-4f) face = Actor.transform.forward;
                        nm_msg_begin(Agent, "physicsGetUp");
                        nm_msg_set_bool(Agent, "start", 1);
                        nm_msg_set_float(Agent, "groundZ", groundY);
                        nm_msg_set_vec3(Agent, "facingDir", ToNmVec(face.normalized));
                        nm_msg_send(Agent, WorldEntry.World);
                        activeWoundedBehavior = "physicsGetUp";
                    }
                }
                else
                {
                    physicsGetUpFallbackElapsed += dt;
                    if ((isHighEnough && physicsGetUpFallbackElapsed >= 1.45f) || physicsGetUpFallbackElapsed >= 2.45f)
                    {
                        CancelPhysicsGetUp(fallIfLow: false);
                        BeginBlendBackToStanding(fromPhysicsGetUp: true);
                        return;
                    }
                }
            }
        }

        private bool IsHeadUprightAbovePelvis(Vector3 pelvisPos)
        {
            if (Agent == IntPtr.Zero) return true;
            var headArr = new float[3];
            if (nm_agent_get_part_transform(Agent, 12, headArr, null) >= 0)
            {
                return (ToUnityVec(headArr).y - pelvisPos.y) >= 0.42f * scale;
            }
            return true;
        }

        public bool IsHighAltitudeFreefallForParachute()
        {
            if (!IsSimulating || Actor == null || Actor.dead) return false;
            if (lastComVel.y >= -7.5f) return false;
            return !CheckLivePelvisFloorSupport(12.0f * scale, out _, out _, out _);
        }

        private bool CheckLivePelvisFloorSupport(float maxDrop, out Vector3 pelvisPos, out float floorY, out float heightAboveFloor)
        {
            pelvisPos = hips != null ? hips.position : lastComPos;
            if (Agent != IntPtr.Zero)
            {
                var p = new float[3];
                if (nm_agent_get_part_transform(Agent, 0, p, null) >= 0)
                    pelvisPos = ToUnityVec(p);
            }
            if (runtime.TrySampleExactFloorBelow(pelvisPos, Actor != null ? Actor.transform : null, maxDrop, out floorY))
            {
                heightAboveFloor = pelvisPos.y - floorY;
                return true;
            }
            heightAboveFloor = maxDrop + 1f;
            return false;
        }

        private bool TryCheckGroundedForDownedAction(out Vector3 pelvisPos, out float floorY)
        {
            if (CheckLivePelvisFloorSupport(0.75f * scale, out pelvisPos, out floorY, out float hipH))
            {
                return hipH > -0.25f * scale &&
                       hipH < 0.56f * scale &&
                       Mathf.Abs(lastComVel.y) < 0.42f &&
                       lastComVel.magnitude < 1.15f;
            }
            return false;
        }

        private void SyncActorRootToFloor(Vector3 floorPoint)
        {
            if (Actor == null) return;
            Transform ragObjTf = Actor.ragdoll != null && Actor.ragdoll.ragdollObject != null ? Actor.ragdoll.ragdollObject.transform : null;
            Transform origParent = ragObjTf != null ? ragObjTf.parent : null;
            if (ragObjTf != null) ragObjTf.SetParent(null, true);
            Actor.transform.position = floorPoint;
            if (ragObjTf != null) ragObjTf.SetParent(origParent, true);
        }

        public void OnVanillaFallOverDuringWoundedStanding()
        {
            if (Actor == null || Actor.dead || !IsSimulating) return;
            if (Phase != RagdollPhase.WoundedStanding) return;

            ClearPartialKeyframe();
            StopActiveWoundedBehavior();
            if (Agent != IntPtr.Zero && WorldEntry != null)
                woundedCombat.StopPointArm(Agent, WorldEntry.World);

            if (HealthState != null && HealthState.IsWounded)
            {
                if (HealthState.Condition == WoundedCondition.HoppingOneLeg)
                {
                    HealthState.IsFallenWithOneDeadLeg = true;
                    HealthState.ResolveCondition();
                }
                if (HealthState.Condition == WoundedCondition.CrawlingOneLeg ||
                    HealthState.Condition == WoundedCondition.CrawlingTwoLegs ||
                    HealthState.Condition == WoundedCondition.FallenStomachClutch ||
                    HealthState.Condition == WoundedCondition.SurrenderingGround)
                {
                    TransitionToWoundedBehavior(HealthState);
                    return;
                }
            }

            EnterActiveFallenState();
            if (Agent != IntPtr.Zero && WorldEntry != null && !CheckLivePelvisFloorSupport(1.60f * scale, out _, out _, out _))
            {
                nm_msg_send_text(Agent, WorldEntry.World, "stayUpright start=false");
                nm_agent_task_high_fall(Agent, WorldEntry.World, null, IsPlayer ? 1 : 0);
                fallenCatchFallSent = true;
            }
        }

        private void EnterActiveFallenState()
        {
            staggerDefiantFightBack = false;
            ClearPartialKeyframe();
            StopActiveWoundedBehavior();
            ResetDownedFightBackState();
            EnsureDownedBehaviorRolled(isIncapacitated: false);
            bool keepWeaponVisible = blindFireActive || downedFightBackActive;
            if (!keepWeaponVisible)
                RestoreWeaponParentTransform();
            ClearIncomingArmFollow();
            entryBlendDuration = 0f;
            Phase = RagdollPhase.ActiveFallen;
            fallenElapsed = 0f;
            fallenStillElapsed = 0f;
            fallenGroundedElapsed = 0f;
            fallenLedgeHangElapsed = 0f;
            fallenAnchorPos = lastComPos != Vector3.zero ? lastComPos : (hips != null ? hips.position : Actor.transform.position);
            fallenAnchorElapsed = 0f;
            fallenTaskStopped = false;

            if (Actor == null || Actor.dead) return;
            CancelVanillaGetUpState(Actor);
            if (Actor.animator != null)
            {
                Actor.animator.SetBool(AnimParRagdolled, true);
                Actor.animator.SetLayerWeight(RagdollAnimLayer, 1f);
            }
            if (!Actor.fallenOver)
            {
                Actor.fallenOver = true;
                try { Actor.controller?.StartRagdoll(); } catch { }
                if (!keepWeaponVisible && Actor.HasUnholsteredWeapon() && Actor.activeWeapon != null)
                    Actor.activeWeapon.gameObject.SetActive(false);
            }
            if (downedFightBackActive)
            {
                EnsureWeaponVisibleInRagdollHand();
            }
        }

        public void ApplyPoseLateUpdate()
        {
            if (Phase == RagdollPhase.BlendingToStand)
            {
                ApplyStandingBlendLateUpdate();
                return;
            }

            if (!IsSimulating || rig == IntPtr.Zero || Agent == IntPtr.Zero || bones == null || bones.Length == 0)
                return;

            int hipsIdx = nm_rig_pose(rig, Agent, poseBuf);
            if (hipsIdx < 0 || hipsIdx >= bones.Length) return;

            bool blendingEntry = (Phase == RagdollPhase.ActiveStagger || Phase == RagdollPhase.DyingStagger || Phase == RagdollPhase.DeadSimulating) &&
                                 entryBlendDuration > 0.005f &&
                                 entryBlendTimer < entryBlendDuration &&
                                 entryStartLocalRot != null &&
                                 entryStartLocalRot.Length == bones.Length;

            if (blendingEntry)
            {
                entryBlendTimer += Time.deltaTime;
                float tArm = Mathf.Clamp01(entryBlendTimer / entryBlendDuration);
                float tCore = Mathf.Clamp01(entryBlendTimer / Mathf.Max(entryBlendDuration * 0.62f, 0.01f));
                // Core/hips respond immediately (ease-out quad) while arms/shoulders peel smoothly off the rifle pose
                float kCore = 1f - (1f - tCore) * (1f - tCore);
                float kArm = Mathf.SmoothStep(0f, 1f, tArm);

                if (bones[0] != null)
                    bones[0].rotation = Quaternion.Slerp(entryStartRootRot, ToUnityQuat(poseBuf, 0), kCore);

                for (int b = 1; b < bones.Length; b++)
                {
                    if (bones[b] != null)
                    {
                        float k = (boneIsUpperLimb != null && boneIsUpperLimb[b]) ? kArm : kCore;
                        bones[b].localRotation = Quaternion.Slerp(entryStartLocalRot[b], ToUnityQuat(poseBuf, b * 4), k);
                    }
                }
            }
            else
            {
                if (bones[0] != null)
                    bones[0].rotation = ToUnityQuat(poseBuf, 0);

                for (int b = 1; b < bones.Length; b++)
                {
                    if (bones[b] != null)
                        bones[b].localRotation = ToUnityQuat(poseBuf, b * 4);
                }
            }

            Vector3 hipsWorldPos = ToUnityVec(poseBuf, bones.Length * 4);
            if (IsSyncLockstepControlled)
                hipsWorldPos += SyncVisualOffset;
            if (bones[hipsIdx] != null)
                bones[hipsIdx].position = hipsWorldPos;

            // Keep Actor's root synchronized horizontally for non-dead/player camera tracking without snapping ragdollObject
            if (Actor != null && Actor.ragdoll != null && Actor.ragdoll.ragdollObject != null)
            {
                // Keep hipRigidbody position synced (it is kinematic)
                if (Actor.hipRigidbody != null && Actor.hipRigidbody.transform != bones[hipsIdx])
                {
                    Actor.hipRigidbody.transform.position = hipsWorldPos;
                }
                if (Actor.skinnedRendererRagdoll != null && !Actor.skinnedRendererRagdoll.enabled)
                {
                    Actor.skinnedRendererRagdoll.enabled = true;
                }
            }

            // Subtle chest breathing expansion/contraction while downed & alive (fading out during DeathAgony)
            UpdateAndApplyBreathing(Time.deltaTime);

            // Keep bot's active weapon glued to the ragdoll hand ONLY when actively holding/firing,
            // and hide it whenever fallen/writhing/dying without blind-fire/defiant-last-stand so it NEVER floats on animatedObject!
            bool holdWeaponOnHand = Phase == RagdollPhase.ActiveStagger ||
                                    Phase == RagdollPhase.WoundedStanding ||
                                    (Phase == RagdollPhase.DyingStagger && staggerDefiantFightBack) ||
                                    (Phase == RagdollPhase.WoundedCrawling && downedFightBackActive) ||
                                    (Phase == RagdollPhase.ActiveFallen && downedFightBackActive) ||
                                    blindFireActive;

            if (!IsSyncLockstepControlled && Actor != null && !IsPlayer)
            {
                if (holdWeaponOnHand)
                {
                    if (!weaponAttachedToRagdoll && (!Actor.dead || staggerDefiantFightBack) && Actor.HasUnholsteredWeapon() && Actor.activeWeapon != null)
                    {
                        CaptureWeaponForRagdollHand(allowDeadWeapon: staggerDefiantFightBack);
                    }
                    if (weaponAttachedToRagdoll && trackedWeaponParent != null && weaponRagdollHand != null)
                    {
                        if (trackedWeaponParent.parent != weaponRagdollHand)
                            trackedWeaponParent.SetParent(weaponRagdollHand, false);
                        trackedWeaponParent.localPosition = weaponHandOffsetPos;
                        trackedWeaponParent.localRotation = weaponHandOffsetRot * (blindFireActive ? blindFireTwitchRot : Quaternion.identity);

                        // Visually align the gun barrel toward CurrentAimTarget during deliberate wounded aiming (clamped to
                        // anatomical wrist twist <= 48 deg) so the player unmistakably sees the barrel swing & aim before shots fire!
                        if (!blindFireActive && woundedCombat.IsPointingArmActive &&
                            woundedCombat.VisualAimWeight01 > 0.01f && woundedCombat.CurrentAimTarget != Vector3.zero &&
                            Actor.activeWeapon != null)
                        {
                            Transform muzzle = null;
                            try { muzzle = Actor.activeWeapon.CurrentMuzzle(); } catch { }
                            Vector3 barrelFwd = muzzle != null ? muzzle.forward : trackedWeaponParent.forward;
                            Vector3 fromPos = muzzle != null ? muzzle.position : trackedWeaponParent.position;
                            Vector3 wantDir = woundedCombat.CurrentAimTarget - fromPos;
                            if (barrelFwd.sqrMagnitude > 1e-4f && wantDir.sqrMagnitude > 0.04f)
                            {
                                barrelFwd.Normalize();
                                wantDir.Normalize();
                                float ang = Vector3.Angle(barrelFwd, wantDir);
                                if (ang > 1f && ang < 115f)
                                {
                                    float clampedAng = Mathf.Min(ang, 48f) * woundedCombat.VisualAimWeight01;
                                    Quaternion delta = Quaternion.FromToRotation(barrelFwd, wantDir);
                                    Quaternion blended = Quaternion.Slerp(Quaternion.identity, delta, clampedAng / ang);
                                    trackedWeaponParent.rotation = blended * trackedWeaponParent.rotation;
                                }
                            }
                        }
                    }
                }
                else
                {
                    if (weaponAttachedToRagdoll)
                        RestoreWeaponParentTransform();
                    if (!Actor.dead && Actor.HasUnholsteredWeapon() && Actor.activeWeapon != null && Actor.activeWeapon.gameObject.activeSelf)
                    {
                        Actor.activeWeapon.gameObject.SetActive(false);
                        weaponHiddenByFallback = true;
                    }
                }
            }
        }

        public void SyncEnginePhysicsFixedUpdate()
        {
            if (!IsSimulating || Agent == IntPtr.Zero) return;

            if (config.EnableEnginePhysicsColliders.Value)
            {
                if (!enginePhysicsProxy.IsActive && build != IntPtr.Zero)
                    enginePhysicsProxy.Build(Actor, Agent, build, scale);
                enginePhysicsProxy.SyncFixedUpdate(Agent);
            }
            else if (enginePhysicsProxy.IsActive)
            {
                enginePhysicsProxy.Dispose();
            }
        }

        private void BeginBlendBackToStanding(bool fromPhysicsGetUp = false)
        {
            staggerDefiantFightBack = false;
            if (Actor == null || Actor.ragdoll == null)
            {
                ReleaseImmediate(restoreGame: true);
                return;
            }

            // Snapshot current Delirium ragdoll bone orientations mapped to animated transforms
            Vector3 hipPos = hips != null ? hips.position : Actor.transform.position;
            if (Agent != IntPtr.Zero)
            {
                var p = new float[3];
                if (nm_agent_get_part_transform(Agent, 0, p, null) >= 0)
                    hipPos = ToUnityVec(p);
            }
            if (!runtime.FindSafeStandPosition(hipPos, Actor.transform, out Vector3 standPos) &&
                runtime.TrySampleExactFloorBelow(hipPos + Vector3.up * 0.25f, Actor.transform, 1.50f, out float propFloorY))
            {
                standPos = new Vector3(hipPos.x, propFloorY, hipPos.z);
            }
            Vector3 forward = hips != null ? Vector3.ProjectOnPlane(hips.forward, Vector3.up) : Actor.transform.forward;
            if (forward.sqrMagnitude < 1e-4f) forward = Actor.transform.forward;

            var ragdollRotMap = new Dictionary<Transform, Quaternion>();
            Transform animHips = null;
            Quaternion startHipRot = hips != null ? hips.rotation : Quaternion.identity;

            try
            {
                animHips = Actor.ragdoll.HumanBoneTransformAnimated(HumanBodyBones.Hips);
            }
            catch { }

            if (bones != null)
            {
                for (int i = 0; i < bones.Length; i++)
                {
                    if (bones[i] == null) continue;
                    Transform animBone = null;
                    try { animBone = Actor.ragdoll.RagdollToAnimated(bones[i]); } catch { }
                    if (animBone != null)
                        ragdollRotMap[animBone] = bones[i].localRotation;
                }
            }

            // Release Delirium native state and switch ActiveRaggy back to animated
            RestoreChestBaseScales();
            StopBlindFire(dropIfDead: false);
            ResetDownedFightBackState();
            RestoreWeaponParentTransform();
            ReleaseNativeOnly();
            RestoreRagdollRigidbodies();

            CancelVanillaGetUpState(Actor);
            Actor.SetPositionAndRotation(standPos, Quaternion.LookRotation(forward.normalized, Vector3.up));
            Patches.RavenfieldPatches.ResetActorFallAndParachuteState(Actor, standPos.y);
            if (!IsPlayer)
                Patches.RavenfieldPatches.RecordPostRecoveryFireBlock(Actor, fromPhysicsGetUp ? 0.65f : 0.48f);
            if (Actor.ragdoll.transform != null && Actor.ragdoll.transform != Actor.transform)
            {
                Actor.ragdoll.transform.localPosition = Vector3.zero;
                Actor.ragdoll.transform.localRotation = Quaternion.identity;
            }
            Actor.ragdoll.InstantAnimate();
            Actor.fallenOver = false;
            Actor.wantsToGetUp = false;
            if (Actor.animator != null)
            {
                Actor.animator.SetBool(AnimParRagdolled, false);
                Actor.animator.SetLayerWeight(RagdollAnimLayer, 0f);
            }
            try { Actor.controller?.EndRagdoll(); } catch { }
            if (Actor.HasUnholsteredWeapon() && Actor.activeWeapon != null)
                Actor.activeWeapon.gameObject.SetActive(true);

            // Set up smooth post-animation blend over GetUpBlendSeconds (including root hips pos + world rot!)
            if (animHips != null && ragdollRotMap.Count > 0)
            {
                animBlendHips = animHips;
                animBlendBones = new Transform[ragdollRotMap.Count];
                animBlendStartRot = new Quaternion[ragdollRotMap.Count];
                int idx = 0;
                foreach (var kv in ragdollRotMap)
                {
                    animBlendBones[idx] = kv.Key;
                    animBlendStartRot[idx] = kv.Value;
                    idx++;
                }
                animBlendStartHipPos = hipPos;
                animBlendStartHipRot = startHipRot;
                blendTimer = 0f;
                blendDuration = fromPhysicsGetUp
                    ? Mathf.Max(config.GetUpBlendSeconds.Value, 0.28f)
                    : Mathf.Max(config.GetUpBlendSeconds.Value, 0.05f);
                Phase = RagdollPhase.BlendingToStand;
            }
            else
            {
                animBlendHips = null;
                Phase = RagdollPhase.Animated;
            }
        }

        private void ApplyStandingBlendLateUpdate()
        {
            if (animBlendBones == null || Actor == null || Actor.dead)
            {
                animBlendHips = null;
                animBlendBones = null;
                Phase = RagdollPhase.Animated;
                return;
            }

            float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(blendTimer / blendDuration));
            if (animBlendHips != null)
            {
                animBlendHips.position = Vector3.Lerp(animBlendStartHipPos, animBlendHips.position, k);
                animBlendHips.rotation = Quaternion.Slerp(animBlendStartHipRot, animBlendHips.rotation, k);
            }
            for (int i = 0; i < animBlendBones.Length; i++)
            {
                var b = animBlendBones[i];
                if (b == null || b == animBlendHips) continue;
                b.localRotation = Quaternion.Slerp(animBlendStartRot[i], b.localRotation, k);
            }
        }

        public void HandBackToRavenfieldGetUp()
        {
            if (Actor == null || Actor.ragdoll == null)
            {
                ReleaseImmediate(restoreGame: true);
                return;
            }

            bool faceUp = false;
            Vector3 desiredFacing = Actor.transform.forward;
            if (Agent != IntPtr.Zero)
            {
                var headArr = new float[3];
                nm_agent_get_lying(Agent, headArr, out int faceUpInt);
                faceUp = faceUpInt == 1;
                Vector3 headDir = ToUnityVec(headArr);
                Vector3 cand = headDir * (faceUp ? -1f : 1f);
                cand.y = 0f;
                if (cand.sqrMagnitude > 1e-4f) desiredFacing = cand.normalized;
            }

            Vector3 hipPos = hips != null ? hips.position : Actor.transform.position;
            if (Agent != IntPtr.Zero)
            {
                var p = new float[3];
                if (nm_agent_get_part_transform(Agent, 0, p, null) >= 0)
                    hipPos = ToUnityVec(p);
            }
            if (!runtime.FindSafeStandPosition(hipPos, Actor.transform, out Vector3 standPos) &&
                runtime.TrySampleExactFloorBelow(hipPos + Vector3.up * 0.25f, Actor.transform, 1.50f, out float propFloorY))
            {
                standPos = new Vector3(hipPos.x, propFloorY, hipPos.z);
            }

            // Release Delirium FIRST and restore non-kinematic rigidbodies with zero velocity
            RestoreChestBaseScales();
            if (activeFallenBehaviorActive)
            {
                woundedCombat.StopPointArm(Agent, WorldEntry != null ? WorldEntry.World : IntPtr.Zero);
                StopActiveWoundedBehavior();
                activeFallenBehaviorActive = false;
            }
            ResetDownedFightBackState();
            StopBlindFire(dropIfDead: false);
            RestoreWeaponParentTransform();
            ReleaseNativeOnly();
            RestoreRagdollRigidbodies();
            Phase = RagdollPhase.Animated;

            if (Actor.animator != null)
            {
                Actor.animator.SetBool(AnimParRagdolled, true);
                Actor.animator.SetBool(AnimParOnBack, faceUp);
                Actor.animator.SetLayerWeight(RagdollAnimLayer, 1f);
                try { Actor.animator.Update(0f); } catch { }
            }

            Actor.fallenOver = true;
            Actor.wantsToGetUp = false;

            // Invoke Ravenfield's native GetUp FIRST (before enabling standing hitboxes), then immediately enforce
            // a valid PROJECT_TO_GROUND_MASK + NavMesh standPos so Actor.UpdateMovement never loop-falls!
            ActorGetUpMethod?.Invoke(Actor, null);
            if (!Actor.dead && Actor.HasUnholsteredWeapon() && Actor.activeWeapon != null && !Actor.activeWeapon.gameObject.activeSelf)
                Actor.activeWeapon.gameObject.SetActive(true);

            Transform ragObjTf = Actor.ragdoll.ragdollObject != null ? Actor.ragdoll.ragdollObject.transform : null;
            Transform origParent = ragObjTf != null ? ragObjTf.parent : null;
            if (ragObjTf != null) ragObjTf.SetParent(null, true);

            Actor.SetPositionAndRotation(standPos, Quaternion.LookRotation(desiredFacing, Vector3.up));
            Patches.RavenfieldPatches.ResetActorFallAndParachuteState(Actor, standPos.y);
            if (!IsPlayer)
                Patches.RavenfieldPatches.RecordPostRecoveryFireBlock(Actor, 1.45f);
            if (Actor.ragdoll.transform != null && Actor.ragdoll.transform != Actor.transform)
            {
                Actor.ragdoll.transform.localPosition = Vector3.zero;
                Actor.ragdoll.transform.localRotation = Quaternion.identity;
            }

            if (ragObjTf != null) ragObjTf.SetParent(origParent, true);

            if (config.DebugLog.Value)
                Plugin.Log.LogInfo($"[Delirium] HandBackToRavenfieldGetUp {Actor.name} (faceUp={faceUp}, standPos={standPos:F2}, fallenElapsed={fallenElapsed:F2}s)");
        }

        public void FreezeDeadCorpse()
        {
            if (Phase == RagdollPhase.DeadFrozen) return;
            RestoreChestBaseScales();
            StopBlindFire(dropIfDead: true);
            // Keep ragdollObject & ragdollColliders enabled in their final Delirium pose so bullets/explosions/cars
            // can still hit and wake this corpse back into active simulation, while freeing native Rust memory!
            EnsureRagdollCollidersEnabled();
            Physics.SyncTransforms();
            ReleaseNativeOnly();
            Phase = RagdollPhase.DeadFrozen;
        }

        /// <summary>
        /// Hands an unfinished / mid-air dead ragdoll back to live Unity PhysX (non-kinematic + woken with inherited velocity)
        /// instead of freezing it floating in mid-air when evicted by LOD or hard-timeout.
        /// </summary>
        public void ReleaseDeadToVanillaPhysics()
        {
            Vector3 carryVel = lastComVel;
            CancelPhysicsGetUp(fallIfLow: false);
            RestoreChestBaseScales();
            ClearPartialKeyframe();
            ResetDownedFightBackState();
            StopBlindFire(dropIfDead: Actor != null && Actor.dead);
            woundedCombat.StopPointArm(Agent, WorldEntry != null ? WorldEntry.World : IntPtr.Zero);
            woundedCombat.RestoreActorFlags(HealthState);
            woundedCombat.Reset();
            activeWoundedBehavior = null;
            lastAppliedMuscleStrength = -1f;
            RestoreWeaponParentTransform();
            ReleaseNativeOnly();
            EnsureRagdollCollidersEnabled();
            RestoreRagdollRigidbodies(wakeUp: true, inheritVelocity: carryVel);
            Physics.SyncTransforms();
            animBlendBones = null;
            BracingVehicleIndex = -1;
            Phase = RagdollPhase.Animated;
        }

        public void ReleaseImmediate(bool restoreGame)
        {
            Vector3 carryVel = lastComVel;
            bool shouldWakeDeadRagdoll = Actor != null && (Actor.dead || Actor.fallenOver) &&
                                         Actor.ragdoll != null && Actor.ragdoll.IsRagdoll() &&
                                         Phase != RagdollPhase.DeadFrozen;
            CancelPhysicsGetUp(fallIfLow: false);
            RestoreChestBaseScales();
            ClearPartialKeyframe();
            ResetDownedFightBackState();
            StopBlindFire(dropIfDead: Actor != null && Actor.dead);
            woundedCombat.StopPointArm(Agent, WorldEntry != null ? WorldEntry.World : IntPtr.Zero);
            woundedCombat.RestoreActorFlags(HealthState);
            woundedCombat.Reset();
            activeWoundedBehavior = null;
            lastAppliedMuscleStrength = -1f;
            RestoreWeaponParentTransform();
            ReleaseNativeOnly();
            RestoreRagdollRigidbodies(wakeUp: shouldWakeDeadRagdoll, inheritVelocity: shouldWakeDeadRagdoll ? (Vector3?)carryVel : null);
            animBlendBones = null;
            BracingVehicleIndex = -1;

            if (restoreGame && Actor != null && Actor.ragdoll != null && !Actor.dead && Actor.ragdoll.IsRagdoll())
            {
                if (!Actor.fallenOver)
                {
                    Actor.ragdoll.InstantAnimate();
                    if (Actor.animator != null)
                    {
                        Actor.animator.SetBool(AnimParRagdolled, false);
                        Actor.animator.SetLayerWeight(RagdollAnimLayer, 0f);
                    }
                    try { Actor.controller?.EndRagdoll(); } catch { }
                }
            }

            Phase = RagdollPhase.Animated;
        }

        public string GetDiagnosticSummary()
        {
            if (Agent == IntPtr.Zero) return $"Phase={Phase}";
            bool bal = nm_agent_is_balancing(Agent) == 1;
            bool fall = nm_agent_has_fallen(Agent) == 1;
            bool cf = nm_agent_is_catching_fall(Agent) == 1;
            bool dead = nm_agent_is_dead(Agent) == 1;
            int contacts = 0;
            for (int k = 0; k < 21; k++)
                if (nm_agent_get_part_contact(Agent, k) != 0) contacts++;
            string dyingTag = Phase == RagdollPhase.DyingStagger
                ? $" Stagger({dyingStaggerElapsed:F1}/{dyingStaggerDuration:F1}s w={dyingWoundPart} h={dyingFollowUpHits})"
                : "";
            string woundTag = !string.IsNullOrEmpty(activeWoundedBehavior) ? $" Beh={activeWoundedBehavior}" : "";
            string agonyTag = deathAgonyActive ? $" Agony=S{deathAgonyStyle}({deathAgonyElapsed:F1}/{deathAgonyDuration:F1}s)" : "";
            string srcTag = !string.IsNullOrEmpty(LastTakeoverReason) ? $" Src={LastTakeoverReason}" : "";
            return $"Phase={Phase}{srcTag}{woundTag}{dyingTag}{agonyTag} | Bal={bal} Fall={fall} Catch={cf} Cnt={contacts} Dead={dead} | v={lastComVel.magnitude:F2}m/s";
        }

        public string RunSetupCheck()
        {
            if (Agent == IntPtr.Zero) return LastRigReport;
            string agentCheck = Str((b, n) => nm_agent_check(Agent, b, n)) ?? "";
            if (string.IsNullOrEmpty(LastRigReport)) return string.IsNullOrEmpty(agentCheck) ? "OK (no issues)" : agentCheck;
            if (string.IsNullOrEmpty(agentCheck)) return LastRigReport;
            return LastRigReport + "\n" + agentCheck;
        }

        private void FreezeRagdollRigidbodies()
        {
            if (Actor?.ragdoll?.rigidbodies == null) return;
            foreach (var rb in Actor.ragdoll.rigidbodies)
            {
                if (rb == null) continue;
                if (!kinematicBodies.Contains(rb))
                    kinematicBodies.Add(rb);
                if (!rb.isKinematic)
                {
                    rb.velocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                    rb.isKinematic = true;
                    rb.Sleep();
                }
            }
        }

        private void RestoreRagdollRigidbodies(bool wakeUp = false, Vector3? inheritVelocity = null)
        {
            Vector3 clampedVel = Vector3.zero;
            if (inheritVelocity.HasValue)
            {
                Vector3 v = inheritVelocity.Value;
                if (!float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z))
                    clampedVel = Vector3.ClampMagnitude(v, 10f);
            }

            // Include all rigidbodies on the ragdoll in case a prior DeadFrozen wake or external mod left any kinematic
            if (Actor?.ragdoll?.rigidbodies != null)
            {
                foreach (var rb in Actor.ragdoll.rigidbodies)
                {
                    if (rb != null && rb.isKinematic && !kinematicBodies.Contains(rb))
                        kinematicBodies.Add(rb);
                }
            }

            for (int i = 0; i < kinematicBodies.Count; i++)
            {
                var rb = kinematicBodies[i];
                if (rb == null) continue;
                rb.isKinematic = false;
                if (wakeUp)
                {
                    rb.velocity = clampedVel;
                    rb.angularVelocity = Vector3.zero;
                    rb.WakeUp();
                }
                else
                {
                    rb.velocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                    rb.Sleep();
                }
            }
            kinematicBodies.Clear();
        }

        private void CaptureWeaponForRagdollHand(bool allowDeadWeapon = false)
        {
            RestoreWeaponParentTransform();
            if (Actor == null || IsPlayer || (!allowDeadWeapon && Actor.dead) || Actor.ragdoll == null || Actor.controller == null)
                return;

            Transform wp = null;
            try { wp = Actor.controller.WeaponParent(); } catch { }
            if (wp == null) return;

            // Walk up from weaponParent to find the animated hand bone that maps to a ragdoll bone
            Transform animBone = null;
            Transform ragBone = null;
            for (Transform cur = wp.parent; cur != null; cur = cur.parent)
            {
                try { ragBone = Actor.ragdoll.AnimatedToRagdoll(cur); } catch { ragBone = null; }
                if (ragBone != null)
                {
                    animBone = cur;
                    break;
                }
            }

            if (ragBone == null)
            {
                try
                {
                    ragBone = Actor.ragdoll.HumanBoneTransformRagdoll(HumanBodyBones.RightHand);
                    animBone = Actor.ragdoll.HumanBoneTransformAnimated(HumanBodyBones.RightHand);
                }
                catch { }
            }

            if (ragBone == null || animBone == null)
            {
                // Fallback if a custom skin lacks a mapped hand bone: hide active weapon during stagger so it never floats
                if (Actor.HasUnholsteredWeapon() && Actor.activeWeapon != null && Actor.activeWeapon.gameObject.activeSelf)
                {
                    Actor.activeWeapon.gameObject.SetActive(false);
                    weaponHiddenByFallback = true;
                }
                return;
            }

            trackedWeaponParent = wp;
            weaponParentSavedParent = wp.parent;
            weaponRagdollHand = ragBone;
            weaponParentSavedLocalPos = wp.localPosition;
            weaponParentSavedLocalRot = wp.localRotation;
            weaponParentSavedLocalScale = wp.localScale;

            bool wpIsChildOfAnim = wp.IsChildOf(animBone);
            Vector3 liveOffsetPos = animBone.InverseTransformPoint(wp.position);
            Quaternion liveOffsetRot = Quaternion.Inverse(animBone.rotation) * wp.rotation;

            // Capture clean standing grip offset once when animatedObject is still aligned; reuse on subsequent ground re-attaches!
            if (!hasCachedWeaponGripOffset && wpIsChildOfAnim && liveOffsetPos.magnitude < 0.25f)
            {
                cachedWeaponGripPos = liveOffsetPos;
                cachedWeaponGripRot = liveOffsetRot;
                hasCachedWeaponGripOffset = true;
            }

            if (hasCachedWeaponGripOffset)
            {
                weaponHandOffsetPos = cachedWeaponGripPos;
                weaponHandOffsetRot = cachedWeaponGripRot;
            }
            else
            {
                weaponHandOffsetPos = liveOffsetPos.magnitude < 0.25f
                    ? liveOffsetPos
                    : (liveOffsetPos.sqrMagnitude > 1e-6f ? liveOffsetPos.normalized * 0.08f : Vector3.zero);
                weaponHandOffsetRot = liveOffsetRot;
            }

            // Reparent directly onto the ragdoll right hand so Unity's transform hierarchy locks the gun to the palm with zero lag or Animator fighting
            trackedWeaponParent.SetParent(weaponRagdollHand, false);
            trackedWeaponParent.localPosition = weaponHandOffsetPos;
            trackedWeaponParent.localRotation = weaponHandOffsetRot;
            trackedWeaponParent.localScale = weaponParentSavedLocalScale;
            weaponAttachedToRagdoll = true;
        }

        private void RestoreWeaponParentTransform()
        {
            if (weaponAttachedToRagdoll && trackedWeaponParent != null)
            {
                if (weaponParentSavedParent != null && trackedWeaponParent.parent != weaponParentSavedParent)
                    trackedWeaponParent.SetParent(weaponParentSavedParent, false);
                trackedWeaponParent.localPosition = weaponParentSavedLocalPos;
                trackedWeaponParent.localRotation = weaponParentSavedLocalRot;
                trackedWeaponParent.localScale = weaponParentSavedLocalScale;
            }
            if (weaponHiddenByFallback && Actor != null && !Actor.dead && !Actor.fallenOver &&
                Actor.HasUnholsteredWeapon() && Actor.activeWeapon != null)
            {
                Actor.activeWeapon.gameObject.SetActive(true);
            }
            trackedWeaponParent = null;
            weaponParentSavedParent = null;
            weaponRagdollHand = null;
            weaponAttachedToRagdoll = false;
            weaponHiddenByFallback = false;
        }

        private void CaptureCurrentFrames(float[] dst)
        {
            for (int i = 0; i < bones.Length; i++)
            {
                var b = bones[i];
                if (b == null) continue;
                WriteNmVec(b.position, dst, i * 7);
                WriteNmQuat(b.rotation, dst, i * 7 + 3);
            }
        }

        private void SendSimpleMessage(string name)
        {
            if (Agent == IntPtr.Zero || WorldEntry == null) return;
            nm_msg_begin(Agent, name);
            nm_msg_set_bool(Agent, "start", 1);
            nm_msg_send(Agent, WorldEntry.World);
        }

        private void CachePartMasses()
        {
            var m = new float[1];
            for (int i = 0; i < 21; i++)
            {
                if (build != IntPtr.Zero && nm_build_part_info(build, i, m, null, null, out _) >= 0 && m[0] > 0.05f)
                    partMasses[i] = m[0];
                else
                    partMasses[i] = (i == 0 || i == 10) ? 10f : 2.5f;
            }
        }

        private float ConsumeBurstBudget(float desiredImpulse)
        {
            float cap = Mathf.Max(config.MaxBurstImpulse.Value, 180f);
            float remaining = Mathf.Max(0f, cap - burstImpulseUsed);
            if (remaining < desiredImpulse)
            {
                // Generous soft-knee floor (55%, up to 28 Ns) so rapid follow-up rounds visibly push the body back without flinging
                float floorImp = Mathf.Min(desiredImpulse * 0.55f, 28f);
                float granted = Mathf.Max(remaining, floorImp);
                burstImpulseUsed = Mathf.Min(cap, burstImpulseUsed + granted);
                return granted;
            }

            burstImpulseUsed += desiredImpulse;
            return desiredImpulse;
        }

        /// <summary>
        /// Clamps a reported Unity hit point to the live Delirium part's physical capsule radius.
        /// Prevents stale/offset standing hitboxes on staggering or fallen bots from creating massive phantom
        /// lever-arm torques (r x I) or 10x shock_spin spikes that fling the body in the wrong direction.
        /// </summary>
        private Vector3 ClampPointToLivePart(int hitPart, Vector3 worldPoint)
        {
            if (Agent == IntPtr.Zero) return worldPoint;
            int k = Mathf.Clamp(hitPart, 0, 20);
            var pArr = new float[3];
            if (nm_agent_get_part_transform(Agent, k, pArr, null) < 0)
                return worldPoint;

            Vector3 partCenter = ToUnityVec(pArr);
            bool isCore = k == 0 || (k >= 7 && k <= 10);
            float maxRadius = (isCore ? 0.13f : 0.085f) * Mathf.Max(scale, 0.5f);
            Vector3 offset = worldPoint - partCenter;
            float sqr = offset.sqrMagnitude;
            if (sqr > maxRadius * maxRadius)
            {
                return partCenter + offset * (maxRadius / Mathf.Sqrt(sqr));
            }
            return worldPoint;
        }

        /// <summary>
        /// Damps any abnormal pin-release residual COM velocity spike when transitioning out of partial-ragdoll keyframing.
        /// </summary>
        private void ClampExcessRagdollVelocity(float maxHorizSpeed, float maxUpSpeed)
        {
            if (Agent == IntPtr.Zero) return;
            var comV = new float[3];
            nm_agent_get_com(Agent, null, comV);
            Vector3 v = ToUnityVec(comV);
            Vector3 horiz = new Vector3(v.x, 0f, v.z);
            Vector3 dv = Vector3.zero;
            float hSpeed = horiz.magnitude;
            if (hSpeed > maxHorizSpeed)
                dv += horiz * ((maxHorizSpeed / hSpeed) - 1f);
            if (v.y > maxUpSpeed)
                dv.y = maxUpSpeed - v.y;
            if (dv.sqrMagnitude > 1e-4f)
                nm_agent_add_velocity(Agent, ToNmVec(dv));
        }

        private void SendCleanLeanInDirection(Vector3 unityDir, float leanAmount)
        {
            if (Agent == IntPtr.Zero || WorldEntry == null || leanAmount <= 0.01f) return;
            Vector3 flatDir = Vector3.ProjectOnPlane(unityDir, Vector3.up);
            if (flatDir.sqrMagnitude < 1e-4f) return;
            flatDir.Normalize();
            float clampedLean = Mathf.Clamp(leanAmount, 0.10f, 0.72f);
            var icL = System.Globalization.CultureInfo.InvariantCulture;
            nm_msg_send_text(Agent, WorldEntry.World, string.Format(icL,
                "leanInDirection start=true applyAsForce=true dir={0:F3},{1:F3},0 leanAmount={2:F2}",
                flatDir.x, flatDir.z, clampedLean));
        }

        private Vector3 ResolveShotFallbackDirection(DamageInfo info, Vector3 hitPoint)
        {
            if (info.sourceActor != null)
            {
                Vector3 fromShooter = hitPoint - info.sourceActor.CenterPosition();
                if (fromShooter.sqrMagnitude > 1e-4f)
                    return fromShooter.normalized;
            }
            return Actor != null ? -Actor.transform.forward : Vector3.back;
        }

        private Vector3 ComputeShotStaggerDirection(Vector3 bulletDir, int hitPart)
        {
            Vector3 flat = Vector3.ProjectOnPlane(bulletDir, Vector3.up);
            if (flat.sqrMagnitude < 1e-4f)
                flat = Actor != null ? -Vector3.ProjectOnPlane(Actor.transform.forward, Vector3.up) : Vector3.back;
            if (flat.sqrMagnitude < 1e-4f) flat = Vector3.forward;
            flat.Normalize();

            // Natural anatomical deflection from off-center limb/shoulder impacts:
            // - Left shoulder/arm (13..16): twists left side back -> slight stumble deflection right (+yaw)
            // - Right shoulder/arm (17..20): twists right side back -> slight stumble deflection left (-yaw)
            // - Left leg (1..3): weight shifts toward buckling left leg
            // - Right leg (4..6): weight shifts toward buckling right leg
            float yawOffsetDeg = 0f;
            if (hitPart >= 13 && hitPart <= 16)
                yawOffsetDeg = UnityEngine.Random.Range(8f, 15f);
            else if (hitPart >= 17 && hitPart <= 20)
                yawOffsetDeg = -UnityEngine.Random.Range(8f, 15f);
            else if (hitPart >= 1 && hitPart <= 6 && Actor != null)
            {
                Vector3 sideVec = Vector3.ProjectOnPlane(Actor.transform.right, Vector3.up);
                if (sideVec.sqrMagnitude > 1e-4f)
                {
                    sideVec.Normalize();
                    Vector3 buckleSide = (hitPart <= 3) ? -sideVec : sideVec;
                    flat = (flat + buckleSide * 0.24f).normalized;
                }
            }

            if (Mathf.Abs(yawOffsetDeg) > 0.1f)
            {
                flat = (Quaternion.Euler(0f, yawOffsetDeg, 0f) * flat).normalized;
            }
            return flat;
        }

        /// <summary>
        /// Smoothly brakes opposing sprint momentum on the INITIAL standing hit via centered pelvis+chest impulse
        /// (never kicking grounded feet via nm_agent_add_velocity, which caused floor-friction catapult bounces).
        /// </summary>
        private void BrakeCounterRunningVelocity(Vector3 bulletDir, float power01)
        {
            if (Agent == IntPtr.Zero || power01 < 0.22f) return;
            Vector3 flatBullet = Vector3.ProjectOnPlane(bulletDir, Vector3.up);
            if (flatBullet.sqrMagnitude < 1e-4f) return;
            flatBullet.Normalize();

            var comV = new float[3];
            nm_agent_get_com(Agent, null, comV);
            Vector3 curFlatVel = Vector3.ProjectOnPlane(ToUnityVec(comV), Vector3.up);
            float alongBullet = Vector3.Dot(curFlatVel, flatBullet);
            if (alongBullet < -1.10f)
            {
                float brakeFrac = Mathf.Lerp(0.22f, 0.55f, Mathf.Clamp01(power01));
                float brakeImp = Mathf.Min((-alongBullet) * brakeFrac * 24f, 28f);
                var pPelvis = new float[3];
                var pChest = new float[3];
                if (nm_agent_get_part_transform(Agent, 0, pPelvis, null) >= 0)
                    nm_agent_apply_impulse(Agent, 0, pPelvis, ToNmVec(flatBullet * (brakeImp * 0.55f)));
                if (nm_agent_get_part_transform(Agent, 10, pChest, null) >= 0)
                    nm_agent_apply_impulse(Agent, 10, pChest, ToNmVec(flatBullet * (brakeImp * 0.45f)));
            }
        }

        private float RollSignedSpinePainMultiplier(int hitPart, Vector3 bulletDir, float power01, bool isDyingStagger)
        {
            bool fromFront = true;
            if (Actor != null)
            {
                Vector3 fwd = Vector3.ProjectOnPlane(Actor.transform.forward, Vector3.up);
                Vector3 flatDir = Vector3.ProjectOnPlane(bulletDir, Vector3.up);
                if (fwd.sqrMagnitude > 1e-4f && flatDir.sqrMagnitude > 1e-4f)
                    fromFront = Vector3.Dot(-flatDir.normalized, fwd.normalized) >= -0.15f;
            }

            float r = UnityEngine.Random.value;
            bool isUpperChestOrShoulder = hitPart == 9 || hitPart == 10 || (hitPart >= 13 && hitPart <= 20);
            bool isStomach = hitPart == 7 || hitPart == 8;

            if (isUpperChestOrShoulder && fromFront)
            {
                // Front chest/heart/shoulder shot: ~55% unmistakable backward chest arch, ~25% upright shock brace, ~20% forward hunch
                if (r < 0.55f)
                    return -Mathf.Lerp(isDyingStagger ? 1.35f : 1.15f, isDyingStagger ? 2.15f : 1.95f, power01);
                if (r < 0.80f)
                    return UnityEngine.Random.Range(-0.45f, 0.12f);
                return Mathf.Lerp(isDyingStagger ? 1.05f : 0.85f, isDyingStagger ? 1.85f : 1.65f, power01);
            }
            if (isStomach)
            {
                // Stomach shot: ~45% gut-fold forward, ~30% upright side-guard/grit, ~25% startled arch-back gasp
                if (r < 0.25f && fromFront)
                    return -Mathf.Lerp(0.95f, 1.55f, power01);
                if (r < 0.55f)
                    return UnityEngine.Random.Range(-0.30f, 0.15f);
                return Mathf.Lerp(1.10f, 2.05f, power01);
            }
            // Limb / back hits: varied upright shock, subtle lean-back, or mild forward stagger (never hunched every time!)
            if (r < 0.45f)
                return -Mathf.Lerp(0.65f, 1.35f, power01);
            if (r < 0.78f)
                return UnityEngine.Random.Range(-0.25f, 0.20f);
            return Mathf.Lerp(0.75f, 1.45f, power01);
        }

        private void ApplyNaturalDistributedImpulse(int hitPart, Vector3 hitPoint, Vector3 dir, float totalImpulse, out float localImpulse, out float torsoImpulse, bool standingAlive = false)
        {
            localImpulse = 0f;
            torsoImpulse = 0f;
            if (Agent == IntPtr.Zero || totalImpulse <= 0.01f) return;

            hitPart = Mathf.Clamp(hitPart, 0, 20);
            if (dir.sqrMagnitude < 1e-4f) dir = Vector3.forward;
            dir.Normalize();

            // On grounded / fallen / dead bodies, prevent steep downward shots from hammering into the floor plane
            // (deep floor penetration resolution causes unrealistic upward/sideways rubber-ball pops!).
            if (!standingAlive && dir.y < -0.18f)
            {
                Vector3 horiz = new Vector3(dir.x, 0f, dir.z);
                if (horiz.sqrMagnitude > 1e-4f)
                {
                    dir = (horiz.normalized + Vector3.up * -0.18f).normalized;
                }
                else
                {
                    dir = Vector3.down * 0.35f;
                    totalImpulse *= 0.45f;
                }
            }

            // Clamp hit point to the live Delirium part's capsule so stale hitboxes NEVER create phantom lever-arm flings
            Vector3 safeHitPoint = ClampPointToLivePart(hitPart, hitPoint);

            // Soft velocity-saturation cap: keeps repeated gunfire visibly pushing the body back along `dir` up to natural
            // knockback speeds (~5.6 m/s standing, ~4.4 m/s fallen) while still preventing extreme modded-gun launches.
            var comV = new float[3];
            nm_agent_get_com(Agent, null, comV);
            Vector3 curVel = ToUnityVec(comV);
            float alongDir = Vector3.Dot(curVel, dir);
            float curHorizSpeed = new Vector2(curVel.x, curVel.z).magnitude;
            float speedCap = standingAlive ? 5.6f : 4.4f;
            float satT = Mathf.Clamp01(Mathf.Max((alongDir - speedCap * 0.65f) / (speedCap * 0.65f), (curHorizSpeed - 6.8f) / 3.5f));

            float partMass = partMasses[hitPart] > 0.05f ? partMasses[hitPart] : 3f;
            bool isCore = hitPart == 0 || (hitPart >= 7 && hitPart <= 10);
            bool isLeg = hitPart >= 1 && hitPart <= 6;

            // Balance localized hit-whip against strong coherent COM pushback (45-50% standing, 32-35% fallen/dead)
            // so repeated shots unmistakably shove the whole body back along the bullet travel direction!
            float maxDeltaV = isCore ? config.MaxLimbDeltaV.Value * 0.92f : config.MaxLimbDeltaV.Value * 0.95f;
            float maxLocalByMass = partMass * maxDeltaV;
            float preferredLocalShare;
            if (standingAlive)
            {
                preferredLocalShare = hitPart == 12 ? 0.54f : (isCore ? 0.50f : (isLeg ? 0.54f : 0.56f));
            }
            else
            {
                preferredLocalShare = hitPart == 12 ? 0.66f : (isCore ? 0.68f : 0.66f);
            }

            localImpulse = Mathf.Min(totalImpulse * preferredLocalShare, maxLocalByMass) * Mathf.Lerp(1f, 0.72f, satT);
            torsoImpulse = Mathf.Max(0f, totalImpulse - Mathf.Min(totalImpulse * preferredLocalShare, maxLocalByMass)) * Mathf.Lerp(1f, 0.48f, satT);

            if (localImpulse > 0.1f)
            {
                nm_agent_apply_impulse(Agent, hitPart, ToNmVec(safeHitPoint), ToNmVec(dir * localImpulse));
            }

            if (torsoImpulse > 0.1f)
            {
                // Route transferred momentum by hit zone to produce BOTH natural torso pitch AND whole-body directional stagger steps:
                // - Upper body (chest/shoulders/arms/head): 55% Chest (10) + 45% Pelvis (0) so COM accelerates along bullet dir!
                // - Gut / pelvis (0, 7, 8): 65% Pelvis (0) + 35% MidSpine (9) so the soldier doubles over and stumbles along bullet dir.
                // - Legs (1..6): 80% Pelvis (0) + 20% Spine0 (7) to sweep legs out naturally.
                var pA = new float[3];
                var pB = new float[3];
                int partA, partB;
                float shareA;
                if (hitPart >= 9)
                {
                    partA = 10; partB = 0; shareA = standingAlive ? 0.55f : 0.60f;
                }
                else if (isLeg)
                {
                    partA = 0; partB = 7; shareA = 0.80f;
                }
                else
                {
                    partA = 0; partB = 9; shareA = 0.65f;
                }

                float impA = torsoImpulse * shareA;
                float impB = torsoImpulse * (1f - shareA);

                if (nm_agent_get_part_transform(Agent, partA, pA, null) >= 0)
                    nm_agent_apply_impulse(Agent, partA, pA, ToNmVec(dir * impA));
                else
                    nm_agent_apply_push(Agent, ToNmVec(safeHitPoint), ToNmVec(dir * impA));

                if (impB > 0.1f && nm_agent_get_part_transform(Agent, partB, pB, null) >= 0)
                    nm_agent_apply_impulse(Agent, partB, pB, ToNmVec(dir * impB));
            }
        }

        private void CaptureEntryPoseSnapshot(int[] boneParts, bool isAliveStagger, bool isDeathTakeover)
        {
            entryBlendTimer = 0f;
            entryBlendDuration = 0f;
            hasIncomingArmFollow = false;
            armFollowTimer = 0f;
            armFollowDuration = 0.26f;

            if ((!isAliveStagger && !isDeathTakeover) || bones == null || bones.Length == 0) return;

            float blendSec = isAliveStagger
                ? config.EntryBlendSeconds.Value
                : Mathf.Min(config.EntryBlendSeconds.Value, 0.07f);

            if (blendSec > 0.005f)
            {
                entryStartRootRot = bones[0] != null ? bones[0].rotation : Quaternion.identity;
                entryStartLocalRot = new Quaternion[bones.Length];
                boneIsUpperLimb = new bool[bones.Length];
                for (int i = 0; i < bones.Length; i++)
                {
                    entryStartLocalRot[i] = bones[i] != null ? bones[i].localRotation : Quaternion.identity;
                    int p = (boneParts != null && i < boneParts.Length) ? boneParts[i] : -1;
                    // NM parts 11..20: Neck, Head, Clavicle/UpperArm/Forearm/Hand (L & R)
                    boneIsUpperLimb[i] = (p >= 11 && p <= 20);
                }
                entryBlendDuration = blendSec;
            }

            // On alive stagger, also feed the initial gun-holding pose into Delirium's native upper-arm follow
            // so shoulders smoothly release from aiming into clutching the wound instead of flashing toward A-pose
            if (isAliveStagger && Agent != IntPtr.Zero)
            {
                int partCount = nm_agent_part_count(Agent);
                if (partCount > 0 && partCount <= 21)
                {
                    var incoming = new float[partCount * 7];
                    if (nm_agent_get_part_transforms(Agent, incoming, partCount) >= 0)
                    {
                        nm_agent_set_incoming_transforms(Agent, incoming, partCount);
                        nm_agent_follow(Agent, "ua", 0.72f);
                        hasIncomingArmFollow = true;
                    }
                }
            }
        }

        private void ClearIncomingArmFollow()
        {
            if (hasIncomingArmFollow && Agent != IntPtr.Zero)
            {
                nm_agent_follow(Agent, "ua", 0f);
                nm_agent_set_incoming_transforms(Agent, null, 0);
            }
            hasIncomingArmFollow = false;
        }

        private void ResetDeathAgonyState()
        {
            deathAgonyScheduled = false;
            deathAgonyActive = false;
            deathAgonyDone = false;
            deathAgonyStyle = 0;
            deathAgonyDuration = 0f;
            deathAgonyElapsed = 0f;
            deathAgonyNextUpdate = 0f;
            deathAgonyAsymmetry = 0f;
        }

        private void ScheduleDeathAgonyIfEligible(int hitPart, bool isCriticalOrHeadshot, bool isExplosion)
        {
            ResetDeathAgonyState();
            if (!config.EnableDeathAgony.Value || isCriticalOrHeadshot || hitPart == 12 || isExplosion)
                return;
            if (UnityEngine.Random.value > config.DeathAgonyChance.Value)
                return;

            float minSec = Mathf.Max(config.DeathAgonyMinSeconds.Value, 0.5f);
            float maxSec = Mathf.Max(config.DeathAgonyMaxSeconds.Value, minSec);
            deathAgonyScheduled = true;
            deathAgonyDuration = UnityEngine.Random.Range(minSec, maxSec);
            deathAgonyAsymmetry = UnityEngine.Random.Range(-0.55f, 0.55f);

            bool torsoHit = hitPart == 0 || (hitPart >= 7 && hitPart <= 10);
            float r = UnityEngine.Random.value;
            if (torsoHit)
                deathAgonyStyle = r < 0.40f ? 0 : (r < 0.75f ? 1 : 2);
            else
                deathAgonyStyle = r < 0.60f ? 0 : (r < 0.80f ? 1 : 2);
        }

        private void ApplyDeathAgonyWave(float progress01)
        {
            if (Agent == IntPtr.Zero || WorldEntry == null) return;

            // Two-stage agony strength: clearly visible natural dying movement on stage 1 (progress01=0),
            // then noticeably weaker & slower fading breath on stage 2 (progress01=0.65) before going fully limp.
            bool fading = progress01 > 0.3f;
            float inten = Mathf.Clamp(config.DeathAgonyIntensity.Value, 0.3f, 1.5f);
            var ic = System.Globalization.CultureInfo.InvariantCulture;

            if (deathAgonyStyle == 1)
            {
                // Style 1: Heavy subtle fetal curl / knee draw-in (GTA IV / RDR2 grounded weight, no thrashing)
                float stiff = (fading ? 3.2f : 5.6f) * Mathf.Lerp(0.70f, 1.15f, (inten - 0.3f) / 1.2f);
                float damp = fading ? 1.20f : 1.05f;
                float twist = (fading ? 0.16f : 0.34f) * inten;
                string cmd = string.Format(ic,
                    "bodyFoetal start=true stiffness={0:F2} dampingFactor={1:F2} asymmetry={2:F2} backTwist={3:F2}",
                    stiff, damp, deathAgonyAsymmetry, twist);
                nm_msg_send_text(Agent, WorldEntry.World, cmd);
            }
            else if (deathAgonyStyle == 2)
            {
                // Style 2: Legs heavy & still while upper torso, head & arms shift visibly on Wave 1, then fade out on Wave 2
                float armS = fading ? 2.4f : 6.2f;
                float backS = fading ? 2.2f : 5.2f;
                float armP = fading ? 3.40f : 1.55f;
                float backP = fading ? 3.80f : 1.90f;
                float armA = (fading ? 0.12f : 0.48f) * inten;
                float elbA = (fading ? 0.14f : 0.56f) * inten;
                float backA = (fading ? 0.06f : 0.28f) * inten;
                float damp = fading ? 1.38f : 1.02f;
                string cmd = string.Format(ic,
                    "bodyWrithe start=true armStiffness={0:F2} backStiffness={1:F2} legStiffness=1.8 armDamping={7:F2} backDamping={7:F2} legDamping=1.35 armPeriod={2:F2} backPeriod={3:F2} legPeriod=4.0 armAmplitude={4:F2} elbowAmplitude={5:F2} backAmplitude={6:F2} legAmplitude=0.03 kneeAmplitude=0.04 rollOverFlag=false mask=ub",
                    armS, backS, armP, backP, armA, elbA, backA, damp);
                nm_msg_send_text(Agent, WorldEntry.World, cmd);
            }
            else
            {
                // Style 0: Distinct dying breath / knee & arm shift on Wave 1, smoothly fading to stillness on Wave 2
                float armS = fading ? 2.3f : 6.0f;
                float backS = fading ? 2.1f : 5.2f;
                float legS = fading ? 2.0f : 4.8f;
                float armP = fading ? 3.50f : 1.60f;
                float backP = fading ? 3.80f : 1.95f;
                float legP = fading ? 3.90f : 2.05f;
                float armA = (fading ? 0.11f : 0.44f) * inten;
                float elbA = (fading ? 0.13f : 0.54f) * inten;
                float backA = (fading ? 0.06f : 0.26f) * inten;
                float legA = (fading ? 0.05f : 0.22f) * inten;
                float kneeA = (fading ? 0.08f : 0.36f) * inten;
                float damp = fading ? 1.38f : 1.02f;
                string cmd = string.Format(ic,
                    "bodyWrithe start=true armStiffness={0:F2} backStiffness={1:F2} legStiffness={2:F2} armDamping={11:F2} backDamping={11:F2} legDamping={11:F2} armPeriod={3:F2} backPeriod={4:F2} legPeriod={5:F2} armAmplitude={6:F2} elbowAmplitude={7:F2} backAmplitude={8:F2} legAmplitude={9:F2} kneeAmplitude={10:F2} rollOverFlag=false mask=fb",
                    armS, backS, legS, armP, backP, legP, armA, elbA, backA, legA, kneeA, damp);
                nm_msg_send_text(Agent, WorldEntry.World, cmd);
            }
        }

        private void CancelDeathAgonyAndGoLimp()
        {
            deathAgonyScheduled = false;
            deathAgonyActive = false;
            deathAgonyDone = true;
            GoFullyLimp();
            deadRelaxed = true;
            deadAnchorPos = lastComPos;
            deadAnchorElapsed = 0f;
            deadStillElapsed = 0f;
        }

        public void TriggerTestDyingShot(Vector3 shotDir)
        {
            if (Actor == null) return;
            Vector3 dir = shotDir.sqrMagnitude > 1e-4f ? shotDir.normalized : -Actor.transform.forward;
            if (!EnsureTakenOver(startBalanced: true, alreadyFallen: false)) return;

            Vector3 chestPos = hips != null ? hips.position + Vector3.up * 0.35f * scale : Actor.CenterPosition() + Vector3.up * 0.25f;
            var p = new float[3];
            if (nm_agent_get_part_transform(Agent, 10, p, null) >= 0)
                chestPos = ToUnityVec(p);

            var testShot = new NormalizedShot
            {
                TotalImpulse = Mathf.Clamp(38f * config.ShotForceScale.Value, 22f, 65f),
                TaskForce = 420f,
                Power01 = 0.55f,
                WeaponSet = "POWERFUL_WEAPON",
                Direction = dir,
                RawDamage = 55f,
                RawBalance = 45f,
                RawForce = 180f
            };
            StartDyingStagger(testShot, 10, chestPos, rapidScale: 1f);
        }

        private bool ShouldEnterDyingStagger(int part, bool isCriticalOrHeadshot, bool isExplosion, bool wasStanding)
        {
            if (!config.EnableDyingStagger.Value) return false;
            if (isCriticalOrHeadshot || part == 12 || isExplosion) return false;
            if (!wasStanding) return false;
            return UnityEngine.Random.value <= config.DyingStaggerChance.Value;
        }

        private void StartDyingStagger(NormalizedShot shot, int part, Vector3 point, float rapidScale)
        {
            ClearPartialKeyframe();
            StopActiveWoundedBehavior();
            if (Agent != IntPtr.Zero && WorldEntry != null)
            {
                woundedCombat.StopPointArm(Agent, WorldEntry.World);
                nm_agent_keyframe(Agent, "fb", 0);
            }
            if (!blindFirePendingStart && !blindFireActive)
                RestoreWeaponParentTransform();
            ClearIncomingArmFollow();

            float minSec = Mathf.Max(config.DyingStaggerMinSeconds.Value, 0.5f);
            float maxSec = Mathf.Max(config.DyingStaggerMaxSeconds.Value, minSec);
            // Leg shots buckle faster than torso shots
            bool isLegHit = part >= 1 && part <= 6;
            bool isArmHit = part >= 13 && part <= 20;
            float baseDuration = UnityEngine.Random.Range(minSec, maxSec);
            if (isLegHit) baseDuration *= 0.65f;

            ResetDyingStaggerState();
            dyingStaggerDuration = Mathf.Max(baseDuration, 0.55f);
            dyingCollapseActive = false;

            // Keep native dead=0 and environmental reactions ON throughout DyingStagger!
            nm_agent_set_dead(Agent, 0);
            ApplyEnvironmentReactionsBitmask(enabled: true);

            // Configure GTA IV / RDR2-style heavy ShotTask parameters: reachForWound, signed spine pain, directional stumble, wall slump
            float pwr = shot.Power01;
            Vector3 safePoint = ClampPointToLivePart(part, point);
            dyingStaggerDir = ComputeShotStaggerDirection(shot.Direction, part);
            dyingLeanAmount = Mathf.Lerp(0.26f, 0.48f, pwr);
            dyingLeanArmed = false;

            BrakeCounterRunningVelocity(shot.Direction, pwr);

            // Roll defiant last-stand ("ฮึดสู้"): clutch fatal chest/stomach wound with left hand while raising gun arm to fire back!
            bool suppressCombat = Plugin.LodManager != null && Plugin.LodManager.IsSuppressingWoundedCombat(Actor);
            bool canDefiantLastStand = !IsPlayer && !suppressCombat && !isLegHit && !blindFireActive &&
                                       (HealthState == null || !HealthState.RightArmRuined) &&
                                       woundedCombat.HasUsableFirearm(allowDead: true);
            staggerDefiantFightBack = canDefiantLastStand && (UnityEngine.Random.value <= 0.42f);
            if (staggerDefiantFightBack)
            {
                // Cancel pending startled blind-fire so the deferred weapon stays in hand for defiant aimed last-stand!
                blindFirePendingStart = false;
                woundedCombat.Reset();
                dyingStaggerDuration = Mathf.Max(dyingStaggerDuration, 2.3f);
                if (!weaponAttachedToRagdoll)
                    CaptureWeaponForRagdollHand(allowDeadWeapon: true);
            }

            nm_agent_set_override(Agent, "shot", "reachForWound", 1f);
            nm_agent_set_override(Agent, "shot", "timeBeforeReachForWound", 0.08f);
            nm_agent_set_override(Agent, "shot", "grabHoldTime", dyingStaggerDuration + 1.5f);
            nm_agent_set_override(Agent, "shot", "bodyStiffness", Mathf.Lerp(10.4f, 8.8f, pwr));
            nm_agent_set_override(Agent, "shot", "noReachRight", staggerDefiantFightBack ? 1f : 0f);
            nm_agent_set_override(Agent, "shot", "useHeadLook", staggerDefiantFightBack ? 1f : 0f);
            float dyingPain = staggerDefiantFightBack
                ? -UnityEngine.Random.Range(0.65f, 1.15f)
                : RollSignedSpinePainMultiplier(part, shot.Direction, pwr, isDyingStagger: true);
            nm_agent_set_override(Agent, "shot", "spinePainMultiplier", dyingPain);
            nm_agent_set_override(Agent, "shot", "useCatchFallOnFall", config.EnableEnvironmentReactions.Value ? 1f : 0f);
            nm_agent_set_override(Agent, "shot", "timeBeforeCollapseWoundLeg", isLegHit ? 0.20f : 0.85f);
            nm_agent_set_override(Agent, "stayUpright", "stiffness", isLegHit ? 0.90f : Mathf.Lerp(3.2f, 1.8f, pwr));
            nm_agent_set_override(Agent, "leanInDirection", "leanAmount", dyingLeanAmount);
            nm_agent_set_override(Agent, "shotRelax", "relaxPeriod", dyingStaggerDuration * 0.65f);

            // Grounded directional stagger impulse (30..48 N*s scaled by ShotForceScale) so the dying soldier genuinely
            // stumbles 2-3 heavy steps over 1.4-2.2s clutching the wound & slumping into walls instead of toppling in 0.7s!
            float targetStaggerImp = Mathf.Lerp(30f, 48f, pwr) * config.ShotForceScale.Value;
            float desiredImpulse = Mathf.Min(Mathf.Max(shot.TotalImpulse * 0.86f, targetStaggerImp * 0.92f), targetStaggerImp * 1.12f) * rapidScale;
            float budgeted = ConsumeBurstBudget(desiredImpulse);
            ApplyNaturalDistributedImpulse(part, safePoint, shot.Direction, budgeted, out float sLocal, out float sTorso, standingAlive: true);
            WeaponForceNormalizer.RecordTelemetry(shot, budgeted, sLocal, sTorso, part);

            // Launch native NM ShotTask:
            // - Torso/arm hits start at nmHealth=145 (strong enough stayUpright + reachForWound + bodyBalance steps) so the
            //   soldier visibly clutches the wound and staggers 1.4-2.2s before mid-stagger shotRelax buckles their knees!
            // - Leg hits start at nmHealth=78 + shotRelax + injury so the wounded leg buckles immediately.
            lastShotTaskTime = Time.time;
            float initNmHealth = isLegHit ? 78f : 145f;
            nm_agent_task_shot_force(Agent, WorldEntry.World, shot.WeaponSet, part, ToNmVec(safePoint), ToNmVec(shot.Direction), initNmHealth, shot.TaskForce);
            nm_agent_set_dead(Agent, 0);
            SendCleanLeanInDirection(dyingStaggerDir, dyingLeanAmount);

            // Enable RDR2/GTA IV wall/obstacle slump ONLY when a real wall/obstacle actually exists behind the soldier!
            // NOTE: Sending balancerCollisionsReaction with default zero objectBehindVictimPos tells Rust extras_fall.rs
            // to invent a phantom hip-high wall 0.4m behind the soldier, prematurely collapsing DyingStagger in 0.7s in open fields!
            if (config.EnableEnvironmentReactions.Value)
            {
                Vector3 probeOrigin = safePoint;
                Vector3 probeDir = Vector3.ProjectOnPlane(dyingStaggerDir, Vector3.up);
                if (probeDir.sqrMagnitude > 1e-4f &&
                    Physics.Raycast(probeOrigin, probeDir.normalized, out RaycastHit wallHit, 2.2f * scale, DeliriumRuntime.RavenfieldGroundMask, QueryTriggerInteraction.Ignore) &&
                    Mathf.Abs(wallHit.normal.y) < 0.45f)
                {
                    var icW = System.Globalization.CultureInfo.InvariantCulture;
                    float[] wPos = ToNmVec(wallHit.point);
                    float[] wNorm = ToNmVec(wallHit.normal);
                    nm_msg_send_text(Agent, WorldEntry.World, string.Format(icW,
                        "balancerCollisionsReaction start=true objectBehindVictimPos={0:F3},{1:F3},{2:F3} objectBehindVictimNormal={3:F3},{4:F3},{5:F3} numStepsTillSlump=2 stable2SlumpTime=0.75 impactLegStiffReduction=0.45 slumpLegStiffReduction=0.85 slumpLegStiffRate=1.4",
                        wPos[0], wPos[1], wPos[2], wNorm[0], wNorm[1], wNorm[2]));
                }
            }

            if (isLegHit)
            {
                dyingRelaxTriggered = true;
                var ic = System.Globalization.CultureInfo.InvariantCulture;
                nm_msg_send_text(Agent, WorldEntry.World, string.Format(ic, "shotRelax relaxPeriod={0:F2}", dyingStaggerDuration));
            }

            // Apply Playroom-style limb injury so wounded arms droop and wounded legs buckle realistically
            if (isLegHit)
                ApplyLimbInjuryIfApplicable(part, 0.58f);
            else if (isArmHit)
                ApplyLimbInjuryIfApplicable(part, 0.45f);

            // Anchor bleeding wound to the exact hit part & start pulsing blood drops/spurts
            CaptureWoundLocalAnchor(part, point, -shot.Direction);
            EmitImpactBlood(point, shot.Direction, heavy: true);
            dyingBleedTimer = 0f;
            dyingBleedNextPulse = 0.14f;
            dyingBleedEndTime = dyingStaggerDuration + 1.4f;
            dyingBleedPulseCount = 0;

            // Schedule ground DeathAgony for after the bot collapses
            ScheduleDeathAgonyIfEligible(part, isCriticalOrHeadshot: false, isExplosion: false);

            Phase = RagdollPhase.DyingStagger;
            if (!staggerDefiantFightBack)
                TryTriggerReflexBlindFire(isDeathShot: true);
            if (config.DebugLog.Value)
                Plugin.Log.LogInfo($"[Delirium] DyingStagger started for {Actor.name} (part={part}, dur={dyingStaggerDuration:F2}s, imp={budgeted:F1} Ns)");
        }

        private void ApplyDyingFollowUpShot(NormalizedShot shot, int part, Vector3 point, bool isCritical, float rapidScale)
        {
            dyingFollowUpHits++;
            Vector3 safePoint = ClampPointToLivePart(part, point);
            EmitImpactBlood(safePoint, shot.Direction, heavy: true);

            bool fatalHeadshot = isCritical || part == 12;
            bool exceededHits = dyingFollowUpHits >= Mathf.Max(config.DyingStaggerMaxFollowUpHits.Value, 1);

            if (fatalHeadshot || exceededHits)
            {
                // Finishing shot or headshot: cut DyingStagger short and collapse immediately with clean directional impulse!
                TransitionDyingStaggerToCollapse(immediateLimp: true, cancelAgony: fatalHeadshot);
                float finishDesired = shot.TotalImpulse * Mathf.Lerp(0.82f, 1.05f, shot.Power01) * rapidScale;
                float finishBudgeted = ConsumeBurstBudget(finishDesired);
                ApplyNaturalDistributedImpulse(part, safePoint, shot.Direction, finishBudgeted, out float fLocal, out float fTorso);
                WeaponForceNormalizer.RecordTelemetry(shot, finishBudgeted, fLocal, fTorso, part);
                return;
            }

            // Additional stagger/recoil mid-dying: punchy knockback + cleanly redirect stumble along follow-up shot!
            bool stillStanding = nm_agent_has_fallen(Agent) == 0 && nm_agent_is_balancing(Agent) == 1;
            float recoilDesired = Mathf.Max(shot.TotalImpulse * 0.96f, Mathf.Lerp(32f, 54f, shot.Power01) * config.ShotForceScale.Value) * rapidScale;
            float recoilBudgeted = ConsumeBurstBudget(recoilDesired);
            ApplyNaturalDistributedImpulse(part, safePoint, shot.Direction, recoilBudgeted, out float rLocal, out float rTorso, standingAlive: stillStanding);
            WeaponForceNormalizer.RecordTelemetry(shot, recoilBudgeted, rLocal, rTorso, part);

            dyingStaggerDir = ComputeShotStaggerDirection(shot.Direction, part);
            dyingLeanAmount = Mathf.Lerp(0.38f, 0.66f, shot.Power01);
            dyingLeanArmed = !stillStanding;

            float now = Time.time;
            if (now - lastShotTaskTime >= 0.035f)
            {
                lastShotTaskTime = now;
                nm_agent_set_override(Agent, "leanInDirection", "leanAmount", dyingLeanAmount);
                nm_agent_set_override(Agent, "shot", "spinePainMultiplier", RollSignedSpinePainMultiplier(part, shot.Direction, shot.Power01, isDyingStagger: true));
                nm_agent_task_shot_force(Agent, WorldEntry.World, shot.WeaponSet, part, ToNmVec(safePoint), ToNmVec(shot.Direction), 64f, shot.TaskForce);
                nm_agent_set_dead(Agent, 0);
                if (stillStanding)
                    SendCleanLeanInDirection(dyingStaggerDir, dyingLeanAmount);
            }

            ApplyLimbInjuryIfApplicable(part, 0.35f);
            CaptureWoundLocalAnchor(part, safePoint, -shot.Direction);
            dyingBleedNextPulse = Mathf.Min(dyingBleedNextPulse, dyingBleedTimer + 0.06f);
            // Slightly shorten remaining stagger time on each follow-up hit
            dyingStaggerDuration = Mathf.Min(dyingStaggerDuration, dyingStaggerElapsed + 0.95f);
        }

        private void TransitionDyingStaggerToCollapse(bool immediateLimp, bool cancelAgony)
        {
            if (staggerDefiantFightBack)
            {
                staggerDefiantFightBack = false;
                if (Agent != IntPtr.Zero && WorldEntry != null)
                    woundedCombat.StopPointArm(Agent, WorldEntry.World);
                if (blindFireDeferredSlot >= 0)
                    StopBlindFire(dropIfDead: true);
                else
                    RestoreWeaponParentTransform();
            }
            if (cancelAgony)
            {
                ResetDeathAgonyState();
            }

            if (immediateLimp || !config.EnableEnvironmentReactions.Value)
            {
                dyingCollapseActive = false;
                MarkDead(keepEntryBlend: false, keepEnvReactions: false);
                if (cancelAgony || !deathAgonyScheduled)
                {
                    GoFullyLimp();
                    deadRelaxed = true;
                }
                else
                {
                    StartNaturalDeathCollapse();
                }
                return;
            }

            // Muscle-driven collapse: keep env reactions (NM_XR_WALL / NM_XR_LEDGE / rollDownStairs) alive while falling,
            // buckle legs (legsStiffness=2.8) while hands instinctively catch the wall/floor as strength drains smoothly!
            dyingCollapseActive = true;
            MarkDead(keepEntryBlend: false, keepEnvReactions: true);
            if (Agent != IntPtr.Zero && WorldEntry != null)
            {
                nm_msg_send_text(Agent, WorldEntry.World,
                    "catchFall start=true armsStiffness=8.4 torsoStiffness=6.6 legsStiffness=2.8 forwardMaxArmOffset=0.80 backwardsMinArmOffset=-0.20 zAxisSpinReduction=0.65 useHeadLook=true");
                nm_msg_send_text(Agent, WorldEntry.World, "shotRelax relaxPeriod=0.85");
            }
            if (config.DebugLog.Value)
                Plugin.Log.LogInfo($"[Delirium] DyingStagger -> Muscle Collapse for {Actor?.name} (staggered {dyingStaggerElapsed:F2}s)");
        }

        private void ApplyLimbInjuryIfApplicable(int part, float amount)
        {
            if (Agent == IntPtr.Zero || WorldEntry == null) return;
            string mask = null;
            if (part >= 13 && part <= 16) mask = "ul";
            else if (part >= 17 && part <= 20) mask = "ur";
            else if (part >= 1 && part <= 3) mask = "ll";
            else if (part >= 4 && part <= 6) mask = "lr";
            if (mask == null) return;

            var ic = System.Globalization.CultureInfo.InvariantCulture;
            nm_msg_send_text(Agent, WorldEntry.World, string.Format(ic, "injury mask={0} amount={1:F2}", mask, Mathf.Clamp(amount, 0.1f, 0.85f)));
        }

        private void CaptureWoundLocalAnchor(int part, Vector3 worldPoint, Vector3 worldNormal)
        {
            dyingWoundPart = Mathf.Clamp(part, 0, 20);
            var p = new float[3];
            var q = new float[4];
            if (Agent != IntPtr.Zero && nm_agent_get_part_transform(Agent, dyingWoundPart, p, q) >= 0)
            {
                Vector3 partPos = ToUnityVec(p);
                Quaternion partRot = ToUnityQuat(q);
                Quaternion invRot = Quaternion.Inverse(partRot);
                Vector3 localOff = invRot * (worldPoint - partPos);
                if (localOff.magnitude > 0.25f) localOff = localOff.normalized * 0.12f;
                dyingWoundLocalPos = localOff;
                Vector3 nrm = worldNormal.sqrMagnitude > 1e-4f ? worldNormal.normalized : Vector3.forward;
                dyingWoundLocalNormal = invRot * nrm;
            }
            else
            {
                dyingWoundLocalPos = Vector3.zero;
                dyingWoundLocalNormal = Vector3.forward;
            }
        }

        private void TickWoundBleeding(float dt)
        {
            if (!config.EnableDyingBleed.Value || Agent == IntPtr.Zero || Actor == null) return;
            dyingBleedTimer += dt;
            if (dyingBleedTimer > dyingBleedEndTime)
            {
                dyingWoundPart = -1;
                return;
            }
            if (dyingBleedTimer < dyingBleedNextPulse) return;

            float lifeFrac = Mathf.Clamp01(1f - dyingBleedTimer / Mathf.Max(dyingBleedEndTime, 0.1f));
            dyingBleedNextPulse = dyingBleedTimer + Mathf.Lerp(0.32f, 0.18f, lifeFrac);
            dyingBleedPulseCount++;

            var p = new float[3];
            var q = new float[4];
            if (nm_agent_get_part_transform(Agent, dyingWoundPart, p, q) < 0) return;

            Vector3 partPos = ToUnityVec(p);
            Quaternion partRot = ToUnityQuat(q);
            Vector3 worldPos = partPos + partRot * dyingWoundLocalPos;
            Vector3 worldNrm = (partRot * dyingWoundLocalNormal).normalized;

            try
            {
                Vector3 spurtVel = (worldNrm + Vector3.up * 0.25f) * (0.7f + 1.8f * lifeFrac) +
                                   UnityEngine.Random.insideUnitSphere * 0.35f;
                DecalManager.CreateBloodDrop(worldPos, spurtVel, Actor.team);
                if (Phase == RagdollPhase.DyingStagger && (dyingBleedPulseCount % 2 == 1))
                {
                    DecalManager.EmitBloodEffect(worldPos, spurtVel * 0.8f, Actor.team);
                }
            }
            catch { }
        }

        private void EmitImpactBlood(Vector3 point, Vector3 dir, bool heavy)
        {
            if (Actor == null) return;
            Vector3 vel = (dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector3.up) * (heavy ? 2.4f : 1.4f);
            try
            {
                DecalManager.EmitBloodEffect(point, vel, Actor.team);
                DecalManager.CreateBloodDrop(point, vel * 0.85f + UnityEngine.Random.insideUnitSphere * 0.4f, Actor.team);
                if (heavy)
                    DecalManager.CreateBloodDrop(point, -vel * 0.5f + Vector3.up * 0.6f + UnityEngine.Random.insideUnitSphere * 0.4f, Actor.team);
            }
            catch { }
        }

        private void ResetDyingStaggerState()
        {
            staggerDefiantFightBack = false;
            dyingStaggerElapsed = 0f;
            dyingStaggerDuration = 0f;
            dyingRelaxTriggered = false;
            dyingLeanArmed = false;
            dyingStaggerDir = Vector3.forward;
            dyingLeanAmount = 0.75f;
            dyingFollowUpHits = 0;
            dyingWoundPart = -1;
            dyingWoundLocalPos = Vector3.zero;
            dyingWoundLocalNormal = Vector3.forward;
            dyingBleedTimer = 0f;
            dyingBleedNextPulse = 0f;
            dyingBleedEndTime = 0f;
            dyingBleedPulseCount = 0;
            dyingCollapseActive = false;
        }

        private void EnsureRagdollCollidersEnabled()
        {
            if (Actor?.ragdoll?.ragdollObject == null) return;
            var cols = Actor.ragdoll.ragdollObject.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                var c = cols[i];
                if (c != null && !c.enabled) c.enabled = true;
            }
        }

        private void EnsureRagdollRenderersNeverCull()
        {
            if (Actor == null) return;
            if (Actor.skinnedRendererRagdoll != null)
            {
                Actor.skinnedRendererRagdoll.enabled = true;
                Actor.skinnedRendererRagdoll.updateWhenOffscreen = true;
                Actor.skinnedRendererRagdoll.allowOcclusionWhenDynamic = false;
            }
            if (Actor.ragdoll?.ragdollObject != null)
            {
                var smrs = Actor.ragdoll.ragdollObject.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                for (int i = 0; i < smrs.Length; i++)
                {
                    if (smrs[i] == null) continue;
                    smrs[i].updateWhenOffscreen = true;
                    smrs[i].allowOcclusionWhenDynamic = false;
                }
                var mrs = Actor.ragdoll.ragdollObject.GetComponentsInChildren<MeshRenderer>(true);
                for (int i = 0; i < mrs.Length; i++)
                {
                    if (mrs[i] == null) continue;
                    mrs[i].allowOcclusionWhenDynamic = false;
                }
            }
        }

        private void ReanchorWorldIfNeeded()
        {
            if (WorldEntry == null || Actor == null || !IsSimulating) return;
            Vector3 anchor = WorldEntry.Anchor;
            float horizDist = Vector2.Distance(new Vector2(lastComPos.x, lastComPos.z), new Vector2(anchor.x, anchor.z));
            float dropBelowAnchor = anchor.y - lastComPos.y;
            // Re-anchor when traveling near the edge of the sampled BVH bubble (e.g. rolling down long stairs or blown off a tower)
            if (horizDist < 8.5f * scale && dropBelowAnchor < 3.5f * scale) return;

            float groundY = runtime.SampleGroundHeight(lastComPos + Vector3.up * 0.4f, Actor.transform, anchor.y);
            int sceneId = Actor.gameObject.scene.GetHashCode();
            var newWorld = runtime.AcquireWorld(lastComPos, groundY, Actor.transform, scale, sceneId);
            if (newWorld != null && newWorld != WorldEntry)
            {
                var old = WorldEntry;
                WorldEntry = newWorld;
                runtime.ReleaseWorld(old);
                if (config.DebugLog.Value)
                    Plugin.Log.LogInfo($"[Delirium] Re-anchored world for {Actor.name} at {lastComPos} (moved h={horizDist:F1}m, drop={dropBelowAnchor:F1}m)");
            }
        }

        public static bool IsEligibleBlindFireWeapon(Weapon w)
        {
            if (w == null || w.gameObject == null || !w.gameObject.activeInHierarchy) return false;
            if (w.configuration == null || w.configuration.projectilePrefab == null) return false;
            if (w.IsMeleeWeapon() || w.IsMountedWeapon() || w.reloading || w.ammo <= 0 || !w.HasLoadedAmmo()) return false;
            if (w is ThrowableWeapon) return false;
            return true;
        }

        public bool TryDeferWeaponDropForBlindFire(Weapon w, int slot)
        {
            bool allowForDyingStand = config.EnableDyingStagger.Value && !IsPlayer;
            if ((!config.EnableBlindFire.Value && !allowForDyingStand) || IsPlayer || !IsEligibleBlindFireWeapon(w))
                return false;
            if (blindFireActive || blindFireWeapon != null)
                return false;
            float deferChance = Mathf.Max(
                config.EnableBlindFire.Value ? config.BlindFireChance.Value : 0f,
                allowForDyingStand ? 0.45f : 0f);
            if (UnityEngine.Random.value > deferChance)
                return false;

            blindFireWeapon = w;
            blindFireDeferredSlot = slot;
            blindFirePendingStart = true;
            blindFireElapsed = 0f;
            return true;
        }

        private void TryTriggerReflexBlindFire(bool isDeathShot)
        {
            if (!config.EnableBlindFire.Value || IsPlayer || Actor == null)
            {
                if (isDeathShot && blindFirePendingStart && !staggerDefiantFightBack)
                    StopBlindFire(dropIfDead: true);
                return;
            }
            if (blindFireActive) return;
            if (!isDeathShot && blindFireTriggeredThisStagger) return;

            Weapon w = null;
            if (blindFirePendingStart && blindFireWeapon != null)
            {
                blindFirePendingStart = false;
                if (UnityEngine.Random.value > config.BlindFireChance.Value)
                {
                    StopBlindFire(dropIfDead: true);
                    return;
                }
                w = blindFireWeapon;
            }
            else if (!isDeathShot && !Actor.dead)
            {
                Weapon cand = Actor.activeWeapon;
                if (!IsEligibleBlindFireWeapon(cand)) return;
                if (UnityEngine.Random.value > config.BlindFireChance.Value) return;
                w = cand;
            }

            if (!IsEligibleBlindFireWeapon(w))
            {
                if (blindFireDeferredSlot >= 0) StopBlindFire(dropIfDead: true);
                return;
            }

            blindFireWeapon = w;
            blindFireActive = true;
            blindFireTriggeredThisStagger = true;
            blindFireForcesFall = Phase == RagdollPhase.ActiveStagger || Phase == RagdollPhase.DyingStagger;
            blindFireElapsed = 0f;
            blindFireShotsFired = 0;

            bool isAuto = w.configuration.auto;
            int minShots = Mathf.Clamp(config.BlindFireMinShots.Value, 1, 6);
            int maxShots = Mathf.Clamp(config.BlindFireMaxShots.Value, minShots, 8);
            blindFireMaxShots = Mathf.Min(UnityEngine.Random.Range(minShots, maxShots + 1), Mathf.Max(1, w.ammo));

            float cd = w.configuration != null ? Mathf.Max(w.configuration.cooldown, 0.08f) : 0.12f;
            float neededSec = blindFireMaxShots * cd * 1.45f + 0.18f;
            float maxSec = Mathf.Clamp(config.BlindFireMaxSeconds.Value, 0.15f, 1.5f);
            blindFireDuration = Mathf.Max(maxSec, Mathf.Min(neededSec, 1.45f));

            // Immediate startled reflex trigger pull (0.02..0.09s after impact)
            blindFireNextShotTime = UnityEngine.Random.Range(0.02f, 0.09f);

            // Sudden startled wrist/gun jerk biased upward & sideways so barrel whips off-target immediately
            float spread = Mathf.Clamp(config.BlindFireWildSpreadDegrees.Value, 10f, 80f);
            blindFireTwitchRot = Quaternion.Euler(
                UnityEngine.Random.Range(-spread * 0.85f, -spread * 0.25f),
                UnityEngine.Random.Range(-spread * 0.95f, spread * 0.95f),
                UnityEngine.Random.Range(-25f, 25f));

            // Glue weapon to ragdoll hand so the player visually sees the flailing gun discharge!
            if (!weaponAttachedToRagdoll)
            {
                CaptureWeaponForRagdollHand(allowDeadWeapon: isDeathShot || Actor.dead);
            }
            if (w.gameObject != null && !w.gameObject.activeSelf)
                w.gameObject.SetActive(true);

            if (config.DebugLog.Value)
                Plugin.Log.LogInfo($"[Delirium] Reflex blind-fire triggered on {Actor.name} (auto={isAuto}, maxShots={blindFireMaxShots}, dur={blindFireDuration:F2}s, forceFall={blindFireForcesFall})");
        }

        private void TickBlindFire(float dt)
        {
            blindFireElapsed += dt;

            // Safety cleanup if a deferred death weapon drop was scheduled (e.g. explosion) without starting a burst
            if (blindFirePendingStart && !blindFireActive)
            {
                if (blindFireElapsed >= 0.15f)
                    StopBlindFire(dropIfDead: true);
                return;
            }

            if (!blindFireActive) return;

            if (blindFireWeapon == null || !IsEligibleBlindFireWeapon(blindFireWeapon) ||
                blindFireElapsed >= blindFireDuration ||
                blindFireShotsFired >= blindFireMaxShots)
            {
                StopBlindFire(dropIfDead: Actor != null && Actor.dead);
                return;
            }

            if (blindFireElapsed < blindFireNextShotTime) return;

            try
            {
                if (blindFireWeapon.reloading || blindFireWeapon.ammo <= 0 || !blindFireWeapon.HasLoadedAmmo())
                {
                    StopBlindFire(dropIfDead: Actor != null && Actor.dead);
                    return;
                }

                Vector3 wildDir = ComputeWildBlindFireDirection(blindFireWeapon);
                int ammoBefore = blindFireWeapon.ammo;
                bool fired = blindFireWeapon.Fire(wildDir, useMuzzleDirection: false, ignoreCanFireCheck: true);
                if (fired)
                {
                    if (blindFireWeapon.ammo >= ammoBefore)
                        blindFireWeapon.ammo = Mathf.Max(0, ammoBefore - 1);
                    blindFireShotsFired++;
                    // Kick the ragdoll gun hand backward from the accidental shot's recoil!
                    if (Agent != IntPtr.Zero)
                    {
                        var hp = new float[3];
                        int gunPart = nm_agent_get_part_transform(Agent, 20, hp, null) >= 0 ? 20 : 19;
                        if (gunPart == 20 || nm_agent_get_part_transform(Agent, gunPart, hp, null) >= 0)
                        {
                            float kick = blindFireWeapon.configuration.auto ? 5.5f : 8.5f;
                            nm_agent_apply_impulse(Agent, gunPart, hp, ToNmVec(-wildDir * kick));
                        }
                    }

                    // Further wild wrist jerk on each accidental round
                    float spread = Mathf.Clamp(config.BlindFireWildSpreadDegrees.Value, 10f, 80f);
                    blindFireTwitchRot *= Quaternion.Euler(
                        UnityEngine.Random.Range(-14f, 6f),
                        UnityEngine.Random.Range(-18f, 18f),
                        UnityEngine.Random.Range(-10f, 10f));
                    // Clamp twitch so weapon doesn't flip backwards into wrist
                    if (Quaternion.Angle(Quaternion.identity, blindFireTwitchRot) > spread * 1.4f)
                        blindFireTwitchRot = Quaternion.Slerp(Quaternion.identity, blindFireTwitchRot, 0.7f);
                }

                float cd = blindFireWeapon.configuration != null ? blindFireWeapon.configuration.cooldown : 0.12f;
                blindFireNextShotTime = blindFireElapsed + Mathf.Max(cd, 0.065f) * UnityEngine.Random.Range(0.95f, 1.25f);

                if (blindFireShotsFired >= blindFireMaxShots || !blindFireWeapon.HasLoadedAmmo())
                {
                    StopBlindFire(dropIfDead: Actor != null && Actor.dead);
                }
            }
            catch (Exception ex)
            {
                if (config.DebugLog.Value)
                    Plugin.Log.LogWarning($"[Delirium] BlindFire exception on {Actor?.name}: {ex.Message}");
                StopBlindFire(dropIfDead: Actor != null && Actor.dead);
            }
        }

        private Vector3 ComputeWildBlindFireDirection(Weapon w)
        {
            Transform muzzle = null;
            try { muzzle = w.CurrentMuzzle(); } catch { }

            Vector3 baseDir;
            Vector3 muzzlePos;
            if (muzzle != null)
            {
                baseDir = muzzle.forward;
                muzzlePos = muzzle.position;
            }
            else if (weaponRagdollHand != null)
            {
                baseDir = weaponRagdollHand.forward;
                muzzlePos = weaponRagdollHand.position;
            }
            else
            {
                baseDir = Actor != null ? Actor.transform.forward : Vector3.forward;
                muzzlePos = lastComPos + Vector3.up * 0.25f;
            }

            if (baseDir.sqrMagnitude < 1e-4f) baseDir = Vector3.forward;
            baseDir.Normalize();

            // Add erratic reflex deflection (even wilder if already falling!)
            float spread = Mathf.Clamp(config.BlindFireWildSpreadDegrees.Value, 10f, 80f);
            if (Phase == RagdollPhase.ActiveFallen || Phase == RagdollPhase.DeadSimulating)
                spread *= 1.35f;

            float yaw = UnityEngine.Random.Range(-spread, spread);
            // Bias slightly upward like a startled pull on the trigger, while still allowing downward/sideways sprays
            float pitch = UnityEngine.Random.Range(-spread * 0.95f, spread * 0.55f);
            Vector3 wild = (Quaternion.Euler(pitch, yaw, 0f) * baseDir).normalized;

            // Never aim startled accidental discharge near the player (or attacker): deflect strongly outward & skyward (>= 58 deg)
            // so accidental misfires are unmistakably startled sky/ground shots and NEVER look like instant un-aimed shooting at you!
            Actor avoid = null;
            if (ActorManager.instance != null && ActorManager.instance.player != null && !ActorManager.instance.player.dead)
                avoid = ActorManager.instance.player;
            else if (HealthState != null && HealthState.LastAttacker != null && !HealthState.LastAttacker.dead)
                avoid = HealthState.LastAttacker;

            if (avoid != null)
            {
                Vector3 toAvoid = avoid.CenterPosition() - muzzlePos;
                if (toAvoid.sqrMagnitude > 0.04f)
                {
                    toAvoid.Normalize();
                    if (Vector3.Angle(wild, toAvoid) < 58f)
                    {
                        Vector3 side = Vector3.Cross(Vector3.up, toAvoid);
                        if (side.sqrMagnitude < 1e-4f) side = Vector3.right;
                        side.Normalize();
                        float sideSign = (UnityEngine.Random.value < 0.5f) ? -1f : 1f;
                        Vector3 safeTarget = (side * (sideSign * UnityEngine.Random.Range(0.75f, 1.25f)) + Vector3.up * UnityEngine.Random.Range(0.60f, 1.05f)).normalized;
                        wild = safeTarget;
                    }
                }
            }

            // Avoid muzzle somehow pointing straight back into the bot's own torso
            Vector3 awayFromBody = muzzlePos - lastComPos;
            if (awayFromBody.sqrMagnitude > 0.02f && Vector3.Dot(wild, awayFromBody.normalized) < -0.15f)
            {
                wild = Vector3.Slerp(wild, awayFromBody.normalized + Vector3.up * 0.35f, 0.7f).normalized;
            }
            return wild;
        }

        private void StopBlindFire(bool dropIfDead)
        {
            Weapon w = blindFireWeapon;
            int deferredSlot = blindFireDeferredSlot;
            bool forceFall = blindFireForcesFall;

            blindFireActive = false;
            blindFirePendingStart = false;
            blindFireForcesFall = false;
            blindFireWeapon = null;
            blindFireDeferredSlot = -1;
            blindFireTwitchRot = Quaternion.identity;

            if (w != null)
            {
                try { w.StopFire(); } catch { }
            }

            // After finishing startled shots: only force collapse if dying, critically low HP, or already losing balance
            // (never artificially shove a lightly-grazed alive bot onto the floor when its legs can naturally hold!)
            if (forceFall && Agent != IntPtr.Zero && WorldEntry != null)
            {
                if (Phase == RagdollPhase.ActiveStagger && Actor != null && !Actor.dead)
                {
                    float hpFrac = Actor.health / Mathf.Max(Actor.maxHealth, 1f);
                    bool losingBalance = nm_agent_is_balancing(Agent) == 0 || nm_agent_has_fallen(Agent) == 1;
                    if (hpFrac < 0.30f || losingBalance)
                    {
                        nm_msg_send_text(Agent, WorldEntry.World, "stayUpright start=false");
                        nm_msg_send_text(Agent, WorldEntry.World, "shotRelax relaxPeriod=0.45");
                        nm_msg_send_text(Agent, WorldEntry.World,
                            "catchFall start=true armsStiffness=9.5 torsoStiffness=7.4 legsStiffness=3.4 zAxisSpinReduction=0.60 useHeadLook=true");
                    }
                }
                else if (Phase == RagdollPhase.DyingStagger && !dyingRelaxTriggered)
                {
                    dyingRelaxTriggered = true;
                    nm_msg_send_text(Agent, WorldEntry.World, "stayUpright start=false");
                    nm_msg_send_text(Agent, WorldEntry.World, "shotRelax relaxPeriod=0.45");
                    dyingStaggerDuration = Mathf.Min(dyingStaggerDuration, dyingStaggerElapsed + 0.50f);
                }
            }

            if (dropIfDead && deferredSlot >= 0)
            {
                RestoreWeaponParentTransform();
                bool dropped = false;
                if (Actor != null)
                {
                    IsAllowingDeferredDrop = true;
                    try
                    {
                        Actor.DropWeapon(deferredSlot);
                        dropped = true;
                    }
                    catch { }
                    finally
                    {
                        IsAllowingDeferredDrop = false;
                    }
                }
                if (!dropped && w != null)
                {
                    try { w.Drop(); } catch { }
                }
            }
            else if (Actor != null && !Actor.dead && Actor.fallenOver && Phase == RagdollPhase.ActiveFallen && !downedFightBackActive)
            {
                // Alive bot finished blind-firing mid-fall without downed fight-back: hide weapon cleanly until get-up
                RestoreWeaponParentTransform();
                if (Actor.HasUnholsteredWeapon() && Actor.activeWeapon != null)
                    Actor.activeWeapon.gameObject.SetActive(false);
            }
        }

        private static string ResolveGetUpNetPath()
        {
            if (getUpNetPathChecked) return resolvedGetUpNetPath;
            getUpNetPathChecked = true;
            try
            {
                string asmDir = System.IO.Path.GetDirectoryName(typeof(ActorRagdollController).Assembly.Location);
                if (!string.IsNullOrEmpty(asmDir))
                {
                    string cand = System.IO.Path.Combine(asmDir, "getup.net");
                    if (System.IO.File.Exists(cand))
                    {
                        resolvedGetUpNetPath = cand;
                        return resolvedGetUpNetPath;
                    }
                }
            }
            catch { }
            return null;
        }

        private void RequestGetUpFromFallen()
        {
            if (HealthState != null && HealthState.IsWounded)
            {
                if (HealthState.Condition == WoundedCondition.HoppingOneLeg)
                {
                    HealthState.IsFallenWithOneDeadLeg = true;
                    HealthState.ResolveCondition();
                }
                else if (HealthState.Condition == WoundedCondition.Surrendering)
                {
                    HealthState.IsFallenWhileSurrendering = true;
                    HealthState.ResolveCondition();
                }
                if (IsGroundOrIncapacitatedCondition(HealthState.Condition))
                {
                    TransitionToWoundedBehavior(HealthState);
                    return;
                }
            }

            if (!IsPlayer && config.EnablePureDeliriumGetUp.Value && Agent != IntPtr.Zero && WorldEntry != null)
            {
                StartPureDeliriumGetUp();
            }
            else
            {
                HandBackToRavenfieldGetUp();
            }
        }

        private void StartPureDeliriumGetUp()
        {
            if (Actor == null || Actor.dead || Agent == IntPtr.Zero || WorldEntry == null)
            {
                HandBackToRavenfieldGetUp();
                return;
            }

            woundedCombat.StopPointArm(Agent, WorldEntry.World);
            StopActiveWoundedBehavior();
            StopBlindFire(dropIfDead: false);
            RestoreWeaponParentTransform();
            ResetDownedFightBackState();

            // Keep weapon hidden while both hands push off the floor; BeginBlendBackToStanding re-enables it cleanly!
            if (Actor.HasUnholsteredWeapon() && Actor.activeWeapon != null && Actor.activeWeapon.gameObject.activeSelf)
            {
                Actor.activeWeapon.gameObject.SetActive(false);
                weaponHiddenByFallback = true;
            }

            nm_agent_task_stop(Agent);
            nm_msg_send_text(Agent, WorldEntry.World, "stopAllBehaviours");
            nm_agent_set_dead(Agent, 0);

            physicsGetUpElapsed = 0f;
            physicsGetUpStandingElapsed = 0f;
            physicsGetUpFallbackActive = false;
            physicsGetUpFallbackElapsed = 0f;

            // Use our upgraded 2-stage Delirium physicsGetUp (rolls supine->prone, pushes off floor with both hands,
            // rises into bodyBalance) — 100% reliable on every map elevation and Workshop skin, zero Ravenfield Actor.GetUp!
            Vector3 hipPos = hips != null ? hips.position : lastComPos;
            float groundY = runtime.SampleGroundHeight(hipPos + Vector3.up * 0.4f, Actor.transform, hipPos.y - 2.5f);
            Vector3 face = hips != null ? Vector3.ProjectOnPlane(hips.forward, Vector3.up) : Actor.transform.forward;
            if (face.sqrMagnitude < 1e-4f) face = Actor.transform.forward;
            nm_msg_begin(Agent, "physicsGetUp");
            nm_msg_set_bool(Agent, "start", 1);
            nm_msg_set_float(Agent, "groundZ", groundY);
            nm_msg_set_vec3(Agent, "facingDir", ToNmVec(face.normalized));
            nm_msg_send(Agent, WorldEntry.World);
            activeWoundedBehavior = "physicsGetUp";
            physicsGetUpFallbackActive = true;
            Phase = RagdollPhase.PhysicsGetUp;
            if (config.DebugLog.Value)
                Plugin.Log.LogInfo($"[Delirium] Started 2-stage pure-Delirium physicsGetUp for {Actor.name}");
        }

        private void CancelPhysicsGetUp(bool fallIfLow)
        {
            if (Agent != IntPtr.Zero && nm_agent_learned_getup_running(Agent) == 1)
            {
                nm_agent_learned_getup(Agent, null);
            }
            if (activeWoundedBehavior == "physicsGetUp")
            {
                StopActiveWoundedBehavior();
            }
            physicsGetUpFallbackActive = false;
            physicsGetUpElapsed = 0f;
            physicsGetUpStandingElapsed = 0f;
            physicsGetUpFallbackElapsed = 0f;

            if (fallIfLow && Phase == RagdollPhase.PhysicsGetUp && Actor != null && !Actor.dead)
            {
                Vector3 hipPos = hips != null ? hips.position : lastComPos;
                float groundY = runtime.SampleGroundHeight(hipPos + Vector3.up * 0.4f, Actor.transform, hipPos.y - 2.5f);
                bool stillLow = (hipPos.y - groundY) < 0.58f * scale;
                Phase = stillLow ? RagdollPhase.ActiveFallen : RagdollPhase.ActiveStagger;
            }
        }

        private void ResetDownedFightBackState()
        {
            downedFightBackRolled = false;
            downedFightBackActive = false;
            downedFightBackClutchLeft = false;
            downedFightBackElapsed = 0f;
            downedFightBackMaxBursts = 1;
            downedWritheDuration = 2.0f;
            downedWritheStyle = 0;
            activeFallenBehaviorActive = false;
            woundedCombat.Reset();
        }

        private void EnsureDownedBehaviorRolled(bool isIncapacitated)
        {
            if (downedFightBackRolled) return;
            downedFightBackRolled = true;
            downedFightBackElapsed = 0f;
            downedWritheDuration = UnityEngine.Random.Range(1.8f, 2.8f);
            downedWritheStyle = UnityEngine.Random.Range(0, 5);
            downedWritheHunch = downedWritheStyle == 1 ? UnityEngine.Random.Range(-0.85f, -0.40f)
                : (downedWritheStyle == 3 ? UnityEngine.Random.Range(0.30f, 0.65f) : UnityEngine.Random.Range(-0.45f, 0.25f));
            downedWritheSide = UnityEngine.Random.Range(-0.75f, 0.75f);
            downedFightBackMaxBursts = isIncapacitated ? 999 : UnityEngine.Random.Range(1, 3);

            bool rightArmRuined = HealthState != null && HealthState.RightArmRuined;
            bool leftArmRuined = HealthState != null && HealthState.LeftArmRuined;
            bool eligible = config.EnableDownedFightBack.Value &&
                            !IsPlayer &&
                            Actor != null && !Actor.dead &&
                            !rightArmRuined &&
                            woundedCombat.HasUsableFirearm();

            downedFightBackActive = eligible && (UnityEngine.Random.value <= config.DownedFightBackChance.Value);
            downedFightBackClutchLeft = downedFightBackActive && !leftArmRuined && (UnityEngine.Random.value <= 0.72f);
            if (config.DebugLog.Value)
                Plugin.Log.LogInfo($"[Delirium] Downed roll on {Actor?.name}: fightBack={downedFightBackActive} clutchL={downedFightBackClutchLeft} style={downedWritheStyle} (incap={isIncapacitated}, maxBursts={downedFightBackMaxBursts})");
        }

        private void CacheChestBonesForBreathing(int[] parts)
        {
            RestoreChestBaseScales();
            chestBoneIndices = null;
            chestBaseLocalScales = null;
            breathingPhase = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
            breathingWeight = 0f;

            if (bones == null || parts == null) return;
            var idxList = new List<int>(2);
            var scaleList = new List<Vector3>(2);
            int n = Mathf.Min(bones.Length, parts.Length);
            for (int i = 0; i < n; i++)
            {
                if (bones[i] == null) continue;
                // NM parts 9 (Spine2 / Chest) and 10 (Spine3 / UpperChest)
                if (parts[i] == 9 || parts[i] == 10)
                {
                    idxList.Add(i);
                    scaleList.Add(bones[i].localScale);
                }
            }
            if (idxList.Count > 0)
            {
                chestBoneIndices = idxList.ToArray();
                chestBaseLocalScales = scaleList.ToArray();
            }
        }

        private void UpdateAndApplyBreathing(float dt)
        {
            if (chestBoneIndices == null || chestBaseLocalScales == null || bones == null) return;

            float targetWeight = 0f;
            float rateHz = 0.36f;

            if (config.EnableDownedBreathing.Value && !IsSyncLockstepControlled)
            {
                bool isAliveGrounded = Actor != null && !Actor.dead &&
                    (Phase == RagdollPhase.ActiveFallen ||
                     Phase == RagdollPhase.WoundedCrawling ||
                     (Phase == RagdollPhase.Surrendering && HealthState != null && HealthState.Condition == WoundedCondition.SurrenderingGround));

                if (isAliveGrounded)
                {
                    targetWeight = 1f;
                    float weakness = HealthState != null ? HealthState.Weakness01 : 0.1f;
                    bool bleeding = HealthState != null && HealthState.IsBleeding;
                    // Faster, slightly more labored breathing when bleeding or losing blood
                    rateHz = Mathf.Lerp(bleeding ? 0.50f : 0.36f, 0.72f, weakness);
                }
                else if (Phase == RagdollPhase.DeadSimulating && deathAgonyActive && deathAgonyDuration > 0.1f)
                {
                    // Gradually fade breathing out during final-breath DeathAgony until completely still
                    float rem01 = Mathf.Clamp01(1f - deathAgonyElapsed / deathAgonyDuration);
                    targetWeight = rem01 * 0.85f;
                    rateHz = Mathf.Lerp(0.18f, 0.42f, rem01);
                }
            }

            breathingWeight = Mathf.MoveTowards(breathingWeight, targetWeight, dt * 1.8f);
            if (breathingWeight <= 0.001f)
            {
                RestoreChestBaseScales();
                return;
            }

            breathingPhase += dt * rateHz * Mathf.PI * 2f;
            if (breathingPhase > Mathf.PI * 200f) breathingPhase -= Mathf.PI * 200f;

            // Organic asymmetric breath curve (slightly sharper inhale, relaxed exhale)
            float wave = 0.5f - 0.5f * Mathf.Cos(breathingPhase);
            wave = Mathf.Pow(wave, 1.35f);

            float weaknessBoost = (HealthState != null && HealthState.IsBleeding) ? 1.20f : 1.0f;
            float amp = 0.028f * Mathf.Clamp(config.DownedBreathingIntensity.Value, 0.2f, 2.5f) * weaknessBoost * breathingWeight * wave;

            for (int i = 0; i < chestBoneIndices.Length; i++)
            {
                int bi = chestBoneIndices[i];
                if (bi < 0 || bi >= bones.Length || bones[bi] == null) continue;
                Vector3 baseS = chestBaseLocalScales[i];
                bones[bi].localScale = new Vector3(
                    baseS.x * (1f + amp),
                    baseS.y * (1f + amp * 0.35f),
                    baseS.z * (1f + amp));
            }
        }

        private void RestoreChestBaseScales()
        {
            if (chestBoneIndices == null || chestBaseLocalScales == null || bones == null) return;
            for (int i = 0; i < chestBoneIndices.Length; i++)
            {
                int bi = chestBoneIndices[i];
                if (bi >= 0 && bi < bones.Length && bones[bi] != null)
                {
                    bones[bi].localScale = chestBaseLocalScales[i];
                }
            }
            breathingWeight = 0f;
        }

        private void ReleaseNativeOnly()
        {
            enginePhysicsProxy.Dispose();
            hasIncomingArmFollow = false;
            entryBlendDuration = 0f;
            if (rig != IntPtr.Zero)
            {
                nm_rig_destroy(rig);
                rig = IntPtr.Zero;
            }
            if (Agent != IntPtr.Zero)
            {
                nm_agent_destroy(Agent);
                Agent = IntPtr.Zero;
            }
            if (build != IntPtr.Zero)
            {
                if (buildOwnedByController)
                    nm_build_destroy(build);
                build = IntPtr.Zero;
            }
            buildOwnedByController = true;
            if (WorldEntry != null)
            {
                if (worldOwnedByController)
                    runtime.ReleaseWorld(WorldEntry);
                WorldEntry = null;
            }
            worldOwnedByController = true;
            IsSyncLockstepControlled = false;
            SyncVisualOffset = Vector3.zero;
        }

        public void Dispose()
        {
            ReleaseImmediate(restoreGame: false);
        }
    }
}
