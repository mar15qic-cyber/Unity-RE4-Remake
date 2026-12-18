using System;
using System.Collections.Generic;
using GameArchitecture;
using UnityEngine;

namespace DlcEnemies
{
    /// <summary>
    /// 投斧（wp5801）村民专属状态与无限腰间补拔/投掷原子事务驱动组件（归属 DLC.Enemies）。
    /// 严禁声明 Update/FixedUpdate/LateUpdate，完全由宿主通过 IEnemyPhaseFourLifecycleParticipant 驱动。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EnemyAxeComponent : MonoBehaviour, IEnemyPhaseFourLifecycleParticipant, IEnemyRangedCombatHost, IEnemyPhaseFourMeleeHost
    {
        public enum AxeStage
        {
            None = 0,
            AxeCarry = 1,
            AxeThrow = 2,
            AxeFollowThrough = 3,
            AxeDraw = 4,
            AxeMelee = 5
        }

        [Serializable]
        public struct AxeMarkerDefinition
        {
            public string markerName;
            public float sourceTimeSeconds;
        }

        [Header("投斧武器与投射物绑定")]
        [Tooltip("手持手斧节点（通常挂在右手武器骨 R_Wep 下，命名 wp5801_Axe）。")]
        [SerializeField] private Transform axeAttachmentRoot;
        [SerializeField] private string axeWeaponSlotId = "wp5801_Axe";
        [Tooltip("飞斧投射物预制件（挂有 PhaseFourEnemyProjectile）。")]
        [SerializeField] private GameObject axeProjectilePrefab;
        [SerializeField] private float projectileLaunchSpeed = 16f;
        [SerializeField] private float projectileGravity = 9.8f;
        [SerializeField] private float projectileSpinDegreesPerSecond = 720f;
        [SerializeField] private float projectileLifetimeSeconds = 4f;

        [Header("专用状态与期望源片")]
        [SerializeField] private string carryStateFullPath = EnemyPhaseFourLayerNames.AxeUpper + ".AxeCarry";
        [SerializeField] private string carryClipName = "P4_Axe_Carry";
        [SerializeField] private string carryWalkStateFullPath = EnemyPhaseFourLayerNames.AxeUpper + ".AxeCarryWalk";
        [SerializeField] private string carryWalkClipName = "P4_Axe_CarryWalk";
        [SerializeField] private string throwStateFullPath = EnemyPhaseFourLayerNames.AxeFullBody + ".AxeThrow";
        [SerializeField] private string throwClipName = "P4_Axe_Throw";
        [SerializeField] private string followThroughStateFullPath = EnemyPhaseFourLayerNames.AxeFullBody + ".AxeFollowThrough";
        [SerializeField] private string followThroughClipName = "P4_Axe_FollowThrough";
        [SerializeField] private string drawStateFullPath = EnemyPhaseFourLayerNames.AxeFullBody + ".AxeDraw";
        [SerializeField] private string drawClipName = "P4_Axe_Draw";
        [SerializeField] private string meleeStateFullPath = EnemyPhaseFourLayerNames.AxeFullBody + ".AxeMelee";
        [SerializeField] private string meleeClipName = "P4_Axe_Melee";

        [Header("固定交叉混合时长（秒）")]
        [SerializeField] private float naturalBlendSeconds = 0.15f;
        [SerializeField] private float hitInterruptBlendSeconds = 0.12f;

        [Header("源片精确标记配置（秒 @ 60fps）")]
        [SerializeField] private AxeMarkerDefinition[] throwMarkers =
        {
            // RE4R 1030_weapon_throwing_to_walk_verA: Frame 105 (1.750s) 脱手, Frame 211 (3.517s) 收势取消点
            new AxeMarkerDefinition { markerName = "AxeReleaseCommit", sourceTimeSeconds = 1.7500f },
            new AxeMarkerDefinition { markerName = "AxeFollowThroughEnter", sourceTimeSeconds = 3.5167f }
        };

        [SerializeField] private AxeMarkerDefinition[] drawMarkers =
        {
            // RE4R 1035_weapon_throwing_get_wep_verA: Frame 59 (0.9833s) 腰间补拔手斧显形
            new AxeMarkerDefinition { markerName = "AxeDrawCommit", sourceTimeSeconds = 0.9833f }
        };

        [SerializeField] private AxeMarkerDefinition[] meleeMarkers =
        {
            new AxeMarkerDefinition { markerName = "AxeMeleeHitWindowBegin", sourceTimeSeconds = 1.3500f },
            new AxeMarkerDefinition { markerName = "AxeMeleeHitWindowEnd", sourceTimeSeconds = 2.0500f }
        };

        private IEnemyDedicatedAnimationChannel animationChannel;
        private IEnemyWeaponTransactionHost weaponHost;
        private AxeStage currentStage = AxeStage.None;
        private bool axeInHand = true;
        private bool hitWindowOpen;
        private bool hitCommittedForAttack;
        private ActionHandle activeHandle;
        private long activeRentalVersion;
        private bool rangedSlotReserved;
        private bool aimedThrow;
        private Transform drawSpine;
        private bool showingBackPose;
        private Vector3 gripPosition;
        private Quaternion gripRotation;
        private float recoveryRemaining;
        private float alignedSeconds;
        private float lostTargetSeconds;
        [Tooltip("取消投掷时专用层自然退出时长（秒）")]
        [SerializeField] private float cancelThrowBlendSeconds = 0.42f;
        private Vector3 lastFacing;
        [Tooltip("从出手到下一次允许起手的最短间隔（秒）")]
        [SerializeField] private float throwRecoverySeconds = 6f;
        private string activeLayerName = string.Empty;
        private string activeStateFullPath = string.Empty;
        private int activeStateHash;
        private float activeClipDurationSeconds;
        private float previousSampleTimeSeconds;
        private float currentSampleTimeSeconds;
        private int nextMarkerIndex;
        private string lastConsumedMarkerName = string.Empty;
        private float lastConsumedMarkerTime = -1f;
        private string lastBusinessCommitResult = "None";
        private string lastValidationFailure = string.Empty;
        private bool simulateNextProjectileSpawnFailure;
        private Transform projectilePoolRoot;
        private readonly List<PhaseFourEnemyProjectile> projectilePool = new List<PhaseFourEnemyProjectile>(4);
        private readonly List<PhaseFourEnemyProjectile> activeProjectiles = new List<PhaseFourEnemyProjectile>(4);
        private PhaseFourEnemyProjectile lastLaunchedProjectile;
        private int projectileRentalCounter;
        private readonly List<EnemyPhaseFourMarkerRecord> consumedMarkers = new List<EnemyPhaseFourMarkerRecord>(12);

        public string ParticipantId
        {
            get
            {
                return "Axe_wp5801";
            }
        }

        public AxeStage CurrentStage
        {
            get
            {
                return currentStage;
            }
        }

        public bool AxeInHand
        {
            get
            {
                return axeInHand;
            }
        }

        public bool HitWindowOpen
        {
            get
            {
                return hitWindowOpen;
            }
        }

        public float ParryContactSeconds => 0f;

        public bool IsPhaseFourMeleeAttackActive
        {
            get
            {
                return currentStage == AxeStage.AxeMelee;
            }
        }

        public bool TryStartPhaseFourMeleeAttack(float targetDistance, ActionHandle handle)
        {
            if (targetDistance > 2.8f || currentStage == AxeStage.AxeDraw || currentStage == AxeStage.AxeThrow)
            {
                return false;
            }

            bool started = TryStartMelee(handle);
            if (started)
            {
                hitCommittedForAttack = false;
            }

            return started;
        }

        public float CurrentSampleTimeSeconds
        {
            get
            {
                return currentSampleTimeSeconds;
            }
        }

        public string LastConsumedMarkerName
        {
            get
            {
                return lastConsumedMarkerName;
            }
        }

        public float LastConsumedMarkerTime
        {
            get
            {
                return lastConsumedMarkerTime;
            }
        }

        public string LastBusinessCommitResult
        {
            get
            {
                return lastBusinessCommitResult;
            }
        }

        public string LastValidationFailure
        {
            get
            {
                return lastValidationFailure;
            }
        }

        public string ActiveLayerName
        {
            get
            {
                return activeLayerName;
            }
        }

        public string ActiveStateFullPath
        {
            get
            {
                return activeStateFullPath;
            }
        }

        public PhaseFourEnemyProjectile LastLaunchedProjectile
        {
            get
            {
                return lastLaunchedProjectile;
            }
        }

        public int ActiveProjectileCount
        {
            get
            {
                int count = 0;
                for (int index = 0; index < activeProjectiles.Count; index++)
                {
                    PhaseFourEnemyProjectile proj = activeProjectiles[index];
                    if (proj != null && proj.InFlight)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        public IReadOnlyList<EnemyPhaseFourMarkerRecord> ConsumedMarkers
        {
            get
            {
                return consumedMarkers;
            }
        }

        public void ConfigureEditorReferences(Transform axeRoot, GameObject projectilePrefab)
        {
            axeAttachmentRoot = axeRoot;
            axeProjectilePrefab = projectilePrefab;
        }

        public void SetSimulateNextProjectileSpawnFailure(bool simulateFailure)
        {
            simulateNextProjectileSpawnFailure = simulateFailure;
        }

        public void BindHostChannel(
            IEnemyDedicatedAnimationChannel channel,
            IEnemyWeaponTransactionHost host)
        {
            animationChannel = channel;
            weaponHost = host;
            drawSpine = FindChildTransformByName(transform, "Spine_2");
            if (axeAttachmentRoot == null)
            {
                Transform found = FindChildTransformByName(transform, axeWeaponSlotId);
                if (found != null)
                {
                    axeAttachmentRoot = found;
                }
            }
        }

        public bool TryStartCarry(ActionHandle handle)
        {
            return TryStartCarryInternal(handle, false);
        }

        public bool TryStartCarryWalk(ActionHandle handle)
        {
            return TryStartCarryInternal(handle, true);
        }

        public bool TryStartThrow(ActionHandle handle)
        {
            if (animationChannel == null)
            {
                lastValidationFailure = "缺少 IEnemyDedicatedAnimationChannel 宿主绑定。";
                return false;
            }

            if (!axeInHand)
            {
                lastValidationFailure = "当前手中无投斧，必须先执行 AxeDraw 补拔后再投掷。";
                return false;
            }

            string failure;
            if (!animationChannel.TryCrossFadeDedicatedStateInFixedTime(
                EnemyPhaseFourLayerNames.AxeFullBody,
                throwStateFullPath,
                throwClipName,
                naturalBlendSeconds,
                handle,
                out failure))
            {
                lastValidationFailure = failure;
                return false;
            }

            EnterStageState(
                AxeStage.AxeThrow,
                EnemyPhaseFourLayerNames.AxeFullBody,
                throwStateFullPath,
                handle,
                ReadLayerClipLength(EnemyPhaseFourLayerNames.AxeFullBody, 4.9000f),
                "EnterThrow");
            return true;
        }

        public bool TryStartFollowThrough(ActionHandle handle)
        {
            if (animationChannel == null)
            {
                lastValidationFailure = "缺少 IEnemyDedicatedAnimationChannel 宿主绑定。";
                return false;
            }

            string failure;
            if (!animationChannel.TryCrossFadeDedicatedStateInFixedTime(
                EnemyPhaseFourLayerNames.AxeFullBody,
                followThroughStateFullPath,
                followThroughClipName,
                naturalBlendSeconds,
                handle,
                out failure))
            {
                lastValidationFailure = failure;
                return false;
            }

            EnterStageState(
                AxeStage.AxeFollowThrough,
                EnemyPhaseFourLayerNames.AxeFullBody,
                followThroughStateFullPath,
                handle,
                ReadLayerClipLength(EnemyPhaseFourLayerNames.AxeFullBody, 1.8667f),
                "EnterFollowThrough");
            return true;
        }

        public bool TryStartDraw(ActionHandle handle)
        {
            RestoreHandContact();
            if (animationChannel == null)
            {
                lastValidationFailure = "缺少 IEnemyDedicatedAnimationChannel 宿主绑定。";
                return false;
            }

            string failure;
            if (!animationChannel.TryCrossFadeDedicatedStateInFixedTime(
                EnemyPhaseFourLayerNames.AxeFullBody,
                drawStateFullPath,
                drawClipName,
                naturalBlendSeconds,
                handle,
                out failure))
            {
                lastValidationFailure = failure;
                return false;
            }

            axeInHand = false;
            ApplyHandAxeVisibility(false, handle);
            EnterStageState(
                AxeStage.AxeDraw,
                EnemyPhaseFourLayerNames.AxeFullBody,
                drawStateFullPath,
                handle,
                ReadLayerClipLength(EnemyPhaseFourLayerNames.AxeFullBody, 5.8833f),
                "EnterDraw");
            return true;
        }

        public bool TryStartMelee(ActionHandle handle)
        {
            if (animationChannel == null)
            {
                lastValidationFailure = "缺少 IEnemyDedicatedAnimationChannel 宿主绑定。";
                return false;
            }

            if (!axeInHand)
            {
                lastValidationFailure = "当前手中无投斧，无法执行斧头近战。";
                return false;
            }

            string failure;
            if (!animationChannel.TryCrossFadeDedicatedStateInFixedTime(
                EnemyPhaseFourLayerNames.AxeFullBody,
                meleeStateFullPath,
                meleeClipName,
                naturalBlendSeconds,
                handle,
                out failure))
            {
                lastValidationFailure = failure;
                return false;
            }

            EnterStageState(
                AxeStage.AxeMelee,
                EnemyPhaseFourLayerNames.AxeFullBody,
                meleeStateFullPath,
                handle,
                ReadLayerClipLength(EnemyPhaseFourLayerNames.AxeFullBody, 5.6000f),
                "EnterMelee");
            return true;
        }

        public bool TryRecoverAfterInterrupt(ActionHandle nextHandle)
        {
            if (!axeInHand)
            {
                bool startedDraw = TryStartDraw(nextHandle);
                if (startedDraw)
                {
                    lastBusinessCommitResult = "RecoverToDraw";
                }
                return startedDraw;
            }

            bool startedCarry = TryStartCarry(nextHandle);
            if (startedCarry)
            {
                lastBusinessCommitResult = "RecoverToCarry";
            }
            return startedCarry;
        }

        public void TickPhaseFour(float deltaTime, float simulationTime, long rentalVersion, bool isPaused)
        {
            lastConsumedMarkerName = string.Empty;
            lastConsumedMarkerTime = -1f;
            lastBusinessCommitResult = "None";

            TickActiveProjectiles(deltaTime, isPaused);
            if (!isPaused && deltaTime > 0f)
            {
                recoveryRemaining = Mathf.Max(0f, recoveryRemaining - deltaTime);
            }

            if (isPaused || deltaTime <= 0f || currentStage == AxeStage.None)
            {
                return;
            }

            if (activeHandle.Valid && rentalVersion > 0 && activeHandle.Object.LeaseVersion != rentalVersion)
            {
                OnPhaseFourActionCanceled(activeHandle);
                lastBusinessCommitResult = "RejectedStaleLease";
                return;
            }

            if (currentStage == AxeStage.AxeDraw && weaponHost != null && !weaponHost.IsActionHandleValid(activeHandle))
            {
                OnPhaseFourActionCanceled(activeHandle);
                return;
            }
            previousSampleTimeSeconds = currentSampleTimeSeconds;
            currentSampleTimeSeconds += deltaTime;

            if (currentStage == AxeStage.AxeThrow)
            {
                if (aimedThrow && axeInHand)
                {
                    // 预备阶段持续确认目标，容忍短暂经过的遮挡，不等到出手帧才突然切回待机。
                    Vector3 target;
                    if (weaponHost != null && weaponHost.TryReadTargetWorldPosition(out target)
                        && IsInRangedAttackBand() && FacesTarget(target, 18f) && HasLineOfSightToPlayer())
                    {
                        lostTargetSeconds = 0f;
                    }
                    else
                    {
                        lostTargetSeconds += deltaTime;
                    }
                    if (lostTargetSeconds > 0.2f || !rangedSlotReserved)
                    {
                        FadeCanceledThrow();
                        return;
                    }
                    float turn = Vector3.Angle(lastFacing, transform.forward);
                    lastFacing = transform.forward;
                    if (turn > 20f * deltaTime)
                    {
                        alignedSeconds = 0f;
                    }
                    else
                    {
                        alignedSeconds += deltaTime;
                    }
                }
                ConsumeMarkersArray(throwMarkers, previousSampleTimeSeconds, currentSampleTimeSeconds, rentalVersion);
                if (currentStage == AxeStage.AxeThrow)
                {
                    float completionTime = activeClipDurationSeconds - naturalBlendSeconds;
                    if (completionTime > 0f && currentSampleTimeSeconds >= completionTime)
                    {
                        ActionHandle nextHandle = activeHandle;
                        // 投掷源片自身已含收招，1040 是另一套完整投掷。
                        if (axeInHand)
                        {
                            TryStartCarry(nextHandle);
                        }
                        else if (TryStartDraw(nextHandle))
                        {
                            lastBusinessCommitResult = "NaturalDrawTransition";
                        }
                    }
                }
            }
            else if (currentStage == AxeStage.AxeFollowThrough)
            {
                float completionTime = activeClipDurationSeconds - naturalBlendSeconds;
                if (completionTime > 0f && currentSampleTimeSeconds >= completionTime)
                {
                    ActionHandle nextHandle = activeHandle;
                    if (TryStartDraw(nextHandle))
                    {
                        lastBusinessCommitResult = "NaturalDrawTransition";
                    }
                }
            }
            else if (currentStage == AxeStage.AxeDraw)
            {
                ConsumeMarkersArray(drawMarkers, previousSampleTimeSeconds, currentSampleTimeSeconds, rentalVersion);
                float completionTime = activeClipDurationSeconds - naturalBlendSeconds;
                if (completionTime > 0f && currentSampleTimeSeconds >= completionTime)
                {
                    ActionHandle nextHandle = activeHandle;
                    if (TryStartCarry(nextHandle))
                    {
                        lastBusinessCommitResult = "NaturalCarryReturn";
                    }
                }
            }
            else if (currentStage == AxeStage.AxeMelee)
            {
                ConsumeMarkersArray(meleeMarkers, previousSampleTimeSeconds, currentSampleTimeSeconds, rentalVersion);
                if (hitWindowOpen && !hitCommittedForAttack && weaponHost != null)
                {
                    hitCommittedForAttack = weaponHost.TryCommitPhaseFourMeleeHit(20f, transform.position + transform.forward * 0.5f, 2.8f, activeHandle);
                }

                float completionTime = activeClipDurationSeconds - naturalBlendSeconds;
                if (completionTime > 0f && currentSampleTimeSeconds >= completionTime)
                {
                    ActionHandle nextHandle = activeHandle;
                    if (TryStartCarry(nextHandle))
                    {
                        lastBusinessCommitResult = "NaturalCarryReturn";
                    }
                }
            }
        }

        [Tooltip("原生持握片段采样得到的右手相对位姿，受击时保持掌心接触。")]
        [SerializeField] private Vector3 handGripOffset;
        [SerializeField] private Quaternion handGripRotation = Quaternion.identity;
        private float gripBlend;

        private void RestoreHandContact()
        {
            gripBlend = 0f;
            if (axeAttachmentRoot != null)
            {
                axeAttachmentRoot.localPosition = Vector3.zero;
                axeAttachmentRoot.localRotation = Quaternion.identity;
            }
        }

        public void LateTickPhaseFour(float deltaTime, float simulationTime, long rentalVersion, bool isPaused)
        {
            if (!isPaused && axeAttachmentRoot != null && axeAttachmentRoot.parent != null
                && axeAttachmentRoot.parent.name == "R_Wep" && handGripOffset.sqrMagnitude > 0f)
            {
                Transform socket = axeAttachmentRoot.parent;
                float targetWeight = 0f;
                if (currentStage == AxeStage.None && axeInHand)
                {
                    targetWeight = 1f;
                }
                if (gripBlend > 0f || targetWeight > 0f)
                {
                    gripBlend = Mathf.MoveTowards(gripBlend, targetWeight, deltaTime / Mathf.Max(0.01f, hitInterruptBlendSeconds));
                    Quaternion inverse = Quaternion.Inverse(socket.localRotation);
                    axeAttachmentRoot.localPosition = Vector3.Lerp(Vector3.zero, inverse * (handGripOffset - socket.localPosition), gripBlend);
                    axeAttachmentRoot.localRotation = Quaternion.Slerp(Quaternion.identity, inverse * handGripRotation, gripBlend);
                }
            }
            if (isPaused || currentStage != AxeStage.AxeDraw || axeInHand || drawSpine == null
                || axeAttachmentRoot == null || weaponHost == null || !weaponHost.IsActionHandleValid(activeHandle))
            {
                return;
            }

            if (!showingBackPose)
            {
                gripPosition = axeAttachmentRoot.localPosition;
                gripRotation = axeAttachmentRoot.localRotation;
                showingBackPose = ApplyHandAxeVisibility(true, activeHandle);
                if (!showingBackPose)
                {
                    return;
                }
            }
            // 原生 1035 右手到达背部时的武器姿态，坐标相对于 Spine_2。
            Vector3 back = drawSpine.TransformPoint(new Vector3(0.0038893f, 0.0057896f, 0.0010588f));
            Quaternion rotation = drawSpine.rotation * new Quaternion(-0.646745f, -0.719676f, 0.172084f, 0.184865f);
            axeAttachmentRoot.SetPositionAndRotation(back, rotation);
        }

        private void RestoreGrip()
        {
            if (showingBackPose && axeAttachmentRoot != null)
            {
                axeAttachmentRoot.localPosition = gripPosition;
                axeAttachmentRoot.localRotation = gripRotation;
                axeAttachmentRoot.gameObject.SetActive(axeInHand);
            }
            showingBackPose = false;
        }

        public void OnPhaseFourActionCanceled(ActionHandle canceledHandle)
        {
            if (canceledHandle.Valid && activeHandle.Valid && canceledHandle != activeHandle)
            {
                return;
            }

            hitWindowOpen = false;
            RestoreGrip();
            currentStage = AxeStage.None;
            activeHandle = default;
            if (animationChannel != null)
            {
                animationChannel.ReleaseDedicatedLayer(EnemyPhaseFourLayerNames.AxeFullBody, hitInterruptBlendSeconds);
                animationChannel.ReleaseDedicatedLayer(EnemyPhaseFourLayerNames.AxeUpper, hitInterruptBlendSeconds);
            }

            lastBusinessCommitResult = "ActionCanceled";
        }

        public void OnPhaseFourHitInterrupted(long rentalVersion)
        {
            // 受击打断只中止当前手部状态，保留已脱手飞行中的飞斧；手持态严格维持提交前/后真相。
            hitWindowOpen = false;
            RestoreGrip();
            currentStage = AxeStage.None;
            activeHandle = default;
            ReleaseRangedAttackReservation();
            if (animationChannel != null)
            {
                animationChannel.ReleaseDedicatedLayer(EnemyPhaseFourLayerNames.AxeFullBody, hitInterruptBlendSeconds);
                animationChannel.ReleaseDedicatedLayer(EnemyPhaseFourLayerNames.AxeUpper, hitInterruptBlendSeconds);
            }

            lastBusinessCommitResult = "HitInterrupted";
        }

        public void OnPhaseFourTerminalDeath(long rentalVersion)
        {
            hitWindowOpen = false;
            axeInHand = false;
            RestoreGrip();
            currentStage = AxeStage.None;
            ReleaseRangedAttackReservation();
            if (axeAttachmentRoot != null)
            {
                axeAttachmentRoot.gameObject.SetActive(false);
            }

            activeHandle = default;
            if (animationChannel != null)
            {
                animationChannel.ReleaseDedicatedLayer(EnemyPhaseFourLayerNames.AxeFullBody, hitInterruptBlendSeconds);
                animationChannel.ReleaseDedicatedLayer(EnemyPhaseFourLayerNames.AxeUpper, hitInterruptBlendSeconds);
            }

            lastBusinessCommitResult = "TerminalDeath";
        }

        public void OnPhaseFourResetForPool(long nextRentalVersion)
        {
            RestoreHandContact();
            RestoreGrip();
            currentStage = AxeStage.None;
            activeHandle = default;
            activeRentalVersion = nextRentalVersion;
            ReleaseRangedAttackReservation();
            activeLayerName = string.Empty;
            activeStateFullPath = string.Empty;
            activeStateHash = 0;
            activeClipDurationSeconds = 0f;
            previousSampleTimeSeconds = 0f;
            currentSampleTimeSeconds = 0f;
            nextMarkerIndex = 0;
            hitWindowOpen = false;
            axeInHand = true;
            simulateNextProjectileSpawnFailure = false;
            lastConsumedMarkerName = string.Empty;
            lastConsumedMarkerTime = -1f;
            recoveryRemaining = 0f;
            alignedSeconds = 0f;
            aimedThrow = false;
            lastBusinessCommitResult = "PoolReset";
            lastValidationFailure = string.Empty;
            consumedMarkers.Clear();
            lastLaunchedProjectile = null;

            if (axeAttachmentRoot != null)
            {
                axeAttachmentRoot.gameObject.SetActive(true);
            }

            for (int index = 0; index < activeProjectiles.Count; index++)
            {
                PhaseFourEnemyProjectile proj = activeProjectiles[index];
                if (proj != null)
                {
                    proj.ResetForPool((int)nextRentalVersion);
                }
            }
            activeProjectiles.Clear();

            if (animationChannel != null)
            {
                animationChannel.ReleaseDedicatedLayer(EnemyPhaseFourLayerNames.AxeFullBody, hitInterruptBlendSeconds);
                animationChannel.ReleaseDedicatedLayer(EnemyPhaseFourLayerNames.AxeUpper, hitInterruptBlendSeconds);
            }
        }

        /// <summary>供测试校验：按源时间顺序一次性消费跨越的所有标记。</summary>
        public int ConsumeMarkersBetween(AxeStage stageKind, float previousTime, float currentTime, long rentalVersion)
        {
            AxeMarkerDefinition[] source = ResolveMarkerArrayForStage(stageKind);
            return ConsumeMarkersArray(source, previousTime, currentTime, rentalVersion);
        }

        /// <summary>供测试或外部动画标记回调校验：拒绝迟到或失效的旧句柄与旧租用版本。</summary>
        public bool TryHandleExternalMarkerCallback(
            string markerName,
            int stateHash,
            ActionHandle handle,
            long rentalVersion)
        {
            if (currentStage == AxeStage.None || !activeHandle.Valid || !handle.Valid)
            {
                lastBusinessCommitResult = "RejectedInactiveOrInvalidHandle";
                return false;
            }

            if (activeRentalVersion > 0 && rentalVersion != activeRentalVersion)
            {
                lastBusinessCommitResult = "RejectedStaleRentalVersion";
                return false;
            }

            if (handle != activeHandle)
            {
                lastBusinessCommitResult = "RejectedMismatchedActionHandle";
                return false;
            }

            if (stateHash != 0 && stateHash != activeStateHash)
            {
                lastBusinessCommitResult = "RejectedMismatchedStateHash";
                return false;
            }

            if (weaponHost != null && !weaponHost.IsActionHandleValid(handle))
            {
                lastBusinessCommitResult = "RejectedExpiredHostHandle";
                return false;
            }

            ApplyMarkerBusinessEffect(markerName, rentalVersion);
            return true;
        }

        private void OnDestroy()
        {
            if (projectilePoolRoot != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(projectilePoolRoot.gameObject);
                }
                else
                {
                    DestroyImmediate(projectilePoolRoot.gameObject);
                }
                projectilePoolRoot = null;
            }

            projectilePool.Clear();
            activeProjectiles.Clear();
        }

        private bool TryStartCarryInternal(ActionHandle handle, bool walking)
        {
            if (animationChannel == null)
            {
                lastValidationFailure = "缺少 IEnemyDedicatedAnimationChannel 宿主绑定。";
                return false;
            }

            string targetState = carryStateFullPath;
            string targetClip = carryClipName;
            float defaultLen = 7.4167f;
            if (walking)
            {
                targetState = carryWalkStateFullPath;
                targetClip = carryWalkClipName;
                defaultLen = 1.4000f;
            }

            string failure;
            if (!animationChannel.TryCrossFadeDedicatedStateInFixedTime(
                EnemyPhaseFourLayerNames.AxeUpper,
                targetState,
                targetClip,
                naturalBlendSeconds,
                handle,
                out failure))
            {
                lastValidationFailure = failure;
                return false;
            }

            if (currentStage != AxeStage.None && currentStage != AxeStage.AxeCarry)
            {
                animationChannel.ReleaseDedicatedLayer(EnemyPhaseFourLayerNames.AxeFullBody, naturalBlendSeconds);
            }

            ApplyHandAxeVisibility(axeInHand, handle);
            EnterStageState(
                AxeStage.AxeCarry,
                EnemyPhaseFourLayerNames.AxeUpper,
                targetState,
                handle,
                ReadLayerClipLength(EnemyPhaseFourLayerNames.AxeUpper, defaultLen),
                "EnterCarry");
            return true;
        }

        private void EnterStageState(
            AxeStage stage,
            string layerName,
            string statePath,
            ActionHandle handle,
            float clipDuration,
            string commitLabel)
        {
            RestoreGrip();
            currentStage = stage;
            aimedThrow = false;
            alignedSeconds = 0f;
            lostTargetSeconds = 0f;
            activeHandle = handle;
            if (handle.Valid)
            {
                activeRentalVersion = handle.Object.LeaseVersion;
            }
            activeLayerName = layerName;
            activeStateFullPath = statePath;
            activeStateHash = Animator.StringToHash(statePath);
            activeClipDurationSeconds = clipDuration;
            previousSampleTimeSeconds = 0f;
            currentSampleTimeSeconds = 0f;
            nextMarkerIndex = 0;
            hitWindowOpen = false;
            lastValidationFailure = string.Empty;
            lastBusinessCommitResult = commitLabel;
        }

        private AxeMarkerDefinition[] ResolveMarkerArrayForStage(AxeStage stageKind)
        {
            if (stageKind == AxeStage.AxeThrow)
            {
                return throwMarkers;
            }

            if (stageKind == AxeStage.AxeDraw)
            {
                return drawMarkers;
            }

            if (stageKind == AxeStage.AxeMelee)
            {
                return meleeMarkers;
            }

            return Array.Empty<AxeMarkerDefinition>();
        }

        private int ConsumeMarkersArray(
            AxeMarkerDefinition[] markers,
            float previousTime,
            float currentTime,
            long rentalVersion)
        {
            if (markers == null || markers.Length == 0 || currentTime < previousTime)
            {
                return 0;
            }

            int consumedCount = 0;
            while (nextMarkerIndex < markers.Length)
            {
                AxeMarkerDefinition marker = markers[nextMarkerIndex];
                if (marker.sourceTimeSeconds > currentTime)
                {
                    break;
                }

                if (marker.sourceTimeSeconds >= previousTime)
                {
                    long actionId = 0;
                    if (activeHandle.Valid)
                    {
                        actionId = activeHandle.Id;
                    }

                    EnemyPhaseFourMarkerRecord record = new EnemyPhaseFourMarkerRecord(
                        marker.markerName,
                        marker.sourceTimeSeconds,
                        activeStateHash,
                        actionId,
                        rentalVersion);
                    consumedMarkers.Add(record);
                    lastConsumedMarkerName = marker.markerName;
                    lastConsumedMarkerTime = marker.sourceTimeSeconds;
                    ApplyMarkerBusinessEffect(marker.markerName, rentalVersion);
                    consumedCount++;
                }

                nextMarkerIndex++;
            }

            return consumedCount;
        }

        private void ApplyMarkerBusinessEffect(string markerName, long rentalVersion)
        {
            if (string.Equals(markerName, "AxeReleaseCommit", StringComparison.Ordinal))
            {
                CommitAtomicThrowRelease(rentalVersion);
            }
            else if (string.Equals(markerName, "AxeFollowThroughEnter", StringComparison.Ordinal))
            {
                lastBusinessCommitResult = "MarkerFollowThroughPhase";
            }
            else if (string.Equals(markerName, "AxeDrawCommit", StringComparison.Ordinal))
            {
                CommitDrawVisibility();
            }
            else if (string.Equals(markerName, "AxeMeleeHitWindowBegin", StringComparison.Ordinal))
            {
                hitWindowOpen = true;
                lastBusinessCommitResult = "MeleeHitWindowOpened";
            }
            else if (string.Equals(markerName, "AxeMeleeHitWindowEnd", StringComparison.Ordinal))
            {
                hitWindowOpen = false;
                lastBusinessCommitResult = "MeleeHitWindowClosed";
            }
        }

        private void CommitAtomicThrowRelease(long rentalVersion)
        {
            if (weaponHost != null && activeHandle.Valid && !weaponHost.IsActionHandleValid(activeHandle))
            {
                if (aimedThrow)
                {
                    FadeCanceledThrow();
                }
                lastBusinessCommitResult = "ThrowRejectedStaleHandle";
                return;
            }

            if (aimedThrow && (!rangedSlotReserved || alignedSeconds < 0.25f || !CanReleaseAtTarget()))
            {
                FadeCanceledThrow();
                return;
            }

            if (simulateNextProjectileSpawnFailure)
            {
                simulateNextProjectileSpawnFailure = false;
                axeInHand = true;
                ApplyHandAxeVisibility(true, activeHandle);
                lastBusinessCommitResult = "ThrowSpawnFailed_KeepHeld";
                TryStartCarryInternal(activeHandle, false);
                lastBusinessCommitResult = "ThrowSpawnFailed_KeepHeld";
                return;
            }

            if (axeProjectilePrefab == null)
            {
                axeInHand = true;
                ApplyHandAxeVisibility(true, activeHandle);
                lastBusinessCommitResult = "ThrowSpawnFailed_MissingPrefab";
                TryStartCarryInternal(activeHandle, false);
                lastBusinessCommitResult = "ThrowSpawnFailed_MissingPrefab";
                return;
            }

            Vector3 spawnPos = transform.position + transform.forward * 0.45f + Vector3.up * 1.45f;
            Quaternion spawnRot = transform.rotation;
            if (weaponHost != null)
            {
                Vector3 hostPos;
                Quaternion hostRot;
                if (weaponHost.TryReadAttachmentWorldPose(axeWeaponSlotId, out hostPos, out hostRot))
                {
                    spawnPos = hostPos;
                    spawnRot = hostRot;
                }
            }
            else if (axeAttachmentRoot != null)
            {
                spawnPos = axeAttachmentRoot.position;
                spawnRot = axeAttachmentRoot.rotation;
            }

            PhaseFourEnemyProjectile projectile = AcquireProjectileFromPool();
            if (projectile == null)
            {
                axeInHand = true;
                ApplyHandAxeVisibility(true, activeHandle);
                lastBusinessCommitResult = "ThrowSpawnFailed_KeepHeld";
                return;
            }

            long currentActionId = 0;
            if (activeHandle.Valid)
            {
                currentActionId = activeHandle.Id;
            }

            projectileRentalCounter++;
            Vector3 aimDir = transform.forward;
            Vector3 targetPos = spawnPos;
            if (weaponHost != null && weaponHost.TryReadTargetWorldPosition(out targetPos))
            {
                Vector3 toTarget = (targetPos + Vector3.up * 1.25f) - spawnPos;
                if (toTarget.sqrMagnitude > 0.04f)
                {
                    aimDir = toTarget.normalized;
                }
            }

            Vector3 initialVel = aimDir * projectileLaunchSpeed;
            if (aimedThrow && projectileLaunchSpeed > 0.01f)
            {
                float flightSeconds = Vector3.Distance(spawnPos, targetPos + Vector3.up * 1.25f) / projectileLaunchSpeed;
                initialVel.y += 0.5f * projectileGravity * flightSeconds;
            }
            projectile.ConfigureKind(PhaseFourProjectileKind.ThrowingAxe, true, true);
            projectile.ConfigureCombatSource(transform, 18f);
            projectile.Launch(
                projectileRentalCounter,
                currentActionId,
                rentalVersion,
                spawnPos,
                spawnRot,
                initialVel,
                projectileGravity,
                projectileSpinDegreesPerSecond,
                projectileLifetimeSeconds);

            bool visibilityCommitted = ApplyHandAxeVisibility(false, activeHandle);
            if (!visibilityCommitted)
            {
                projectile.DeactivateAndReturnToPool();
                activeProjectiles.Remove(projectile);
                axeInHand = true;
                lastBusinessCommitResult = "ThrowVisibilityRejected_Rollback";
                return;
            }

            axeInHand = false;
            lastLaunchedProjectile = projectile;
            recoveryRemaining = throwRecoverySeconds;
            lastBusinessCommitResult = "ThrowAtomicCommit_SpawnedAndHidden";
        }

        private void CommitDrawVisibility()
        {
            if (weaponHost != null && activeHandle.Valid && !weaponHost.IsActionHandleValid(activeHandle))
            {
                lastBusinessCommitResult = "DrawRejectedStaleHandle";
                return;
            }

            RestoreGrip();
            bool committed = ApplyHandAxeVisibility(true, activeHandle);
            if (!committed)
            {
                lastBusinessCommitResult = "DrawRejectedStaleHandle";
                return;
            }

            axeInHand = true;
            lastBusinessCommitResult = "DrawCommitted_Visible";
        }

        private bool ApplyHandAxeVisibility(bool visible, ActionHandle handle)
        {
            if (weaponHost != null && handle.Valid)
            {
                bool ok = weaponHost.TryCommitWeaponVisibility(axeWeaponSlotId, visible, handle);
                if (!ok)
                {
                    return false;
                }
            }

            if (axeAttachmentRoot != null)
            {
                axeAttachmentRoot.gameObject.SetActive(visible);
            }

            return true;
        }

        private PhaseFourEnemyProjectile AcquireProjectileFromPool()
        {
            if (projectilePoolRoot == null)
            {
                GameObject rootObj = new GameObject("P4_AxeProjectilePool_" + GetInstanceID());
                projectilePoolRoot = rootObj.transform;
            }

            for (int index = 0; index < projectilePool.Count; index++)
            {
                PhaseFourEnemyProjectile candidate = projectilePool[index];
                if (candidate != null && !candidate.NeedsSimulation)
                {
                    if (!activeProjectiles.Contains(candidate))
                    {
                        activeProjectiles.Add(candidate);
                    }
                    return candidate;
                }
            }

            GameObject instance = Instantiate(axeProjectilePrefab, projectilePoolRoot);
            instance.name = "P4_ThrowingAxe_Pooled_" + projectilePool.Count;
            PhaseFourEnemyProjectile proj = instance.GetComponent<PhaseFourEnemyProjectile>();
            if (proj == null)
            {
                proj = instance.AddComponent<PhaseFourEnemyProjectile>();
            }

            projectilePool.Add(proj);
            activeProjectiles.Add(proj);
            return proj;
        }

        private void TickActiveProjectiles(float deltaTime, bool isPaused)
        {
            for (int index = activeProjectiles.Count - 1; index >= 0; index--)
            {
                PhaseFourEnemyProjectile proj = activeProjectiles[index];
                if (proj == null)
                {
                    activeProjectiles.RemoveAt(index);
                    continue;
                }

                proj.TickProjectile(deltaTime, isPaused);
                if (!proj.NeedsSimulation)
                {
                    activeProjectiles.RemoveAt(index);
                }
            }
        }

        private float ReadLayerClipLength(string layerName, float fallbackSeconds)
        {
            if (animationChannel != null)
            {
                EnemyDedicatedLayerTelemetry telemetry;
                if (animationChannel.TryReadDedicatedTelemetry(layerName, out telemetry) && telemetry.ActiveClipLength > 0.01f)
                {
                    return telemetry.ActiveClipLength;
                }
            }

            return fallbackSeconds;
        }

        private static Transform FindChildTransformByName(Transform root, string targetName)
        {
            if (root == null || string.IsNullOrWhiteSpace(targetName))
            {
                return null;
            }

            Transform[] children = root.GetComponentsInChildren<Transform>(true);
            for (int index = 0; index < children.Length; index++)
            {
                if (children[index] != null && string.Equals(children[index].name, targetName, StringComparison.Ordinal))
                {
                    return children[index];
                }
            }

            return null;
        }

        public bool HasLineOfSightToPlayer()
        {
            Vector3 targetPos;
            if (weaponHost == null || !weaponHost.TryReadTargetWorldPosition(out targetPos))
            {
                return false;
            }

            Vector3 eyeOrigin = transform.position + Vector3.up * 1.45f;
            Vector3 targetChest = targetPos + Vector3.up * 1.25f;
            Vector3 delta = targetChest - eyeOrigin;
            float distance = delta.magnitude;
            if (distance <= 0.1f)
            {
                return true;
            }

            RaycastHit[] hits = Physics.RaycastAll(eyeOrigin, delta / distance, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int index = 0; index < hits.Length; index++)
            {
                Collider col = hits[index].collider;
                if (col == null || col.transform.IsChildOf(transform))
                {
                    continue;
                }

                if (col.GetComponentInParent<IPlayerProjectileImpactReceiver>() != null)
                {
                    continue;
                }

                return false;
            }

            return true;
        }

        public bool IsInRangedAttackBand()
        {
            Vector3 targetPos;
            if (weaponHost == null || !weaponHost.TryReadTargetWorldPosition(out targetPos))
            {
                return false;
            }

            Vector3 planar = targetPos - transform.position;
            planar.y = 0f;
            float distance = planar.magnitude;
            if (currentStage != AxeStage.AxeThrow)
            {
                return distance >= 5.25f && distance <= 15.5f;
            }
            return distance >= 4.5f && distance <= 16.0f;
        }

        public bool IsRangedAmmoLoaded()
        {
            return axeInHand;
        }

        public bool ShouldRetreatFromPlayer()
        {
            Vector3 targetPos;
            if (weaponHost == null || !weaponHost.TryReadTargetWorldPosition(out targetPos))
            {
                return false;
            }

            if (currentStage == AxeStage.AxeThrow || currentStage == AxeStage.AxeMelee)
            {
                return false;
            }

            Vector3 planar = targetPos - transform.position;
            planar.y = 0f;
            return planar.magnitude < 3.5f;
        }

        public bool TryReserveRangedAttack()
        {
            if (currentStage == AxeStage.AxeDraw || recoveryRemaining > 0f)
            {
                return false;
            }
            if (rangedSlotReserved)
            {
                return true;
            }

            if (weaponHost == null)
            {
                rangedSlotReserved = true;
                return true;
            }

            rangedSlotReserved = weaponHost.TryReserveRangedCombatSlot();
            return rangedSlotReserved;
        }

        public void ReleaseRangedAttackReservation()
        {
            if (rangedSlotReserved && weaponHost != null)
            {
                weaponHost.ReleaseRangedCombatSlot();
            }

            rangedSlotReserved = false;
            alignedSeconds = 0f;
        }

        public bool TickMoveToRangedVantagePoint()
        {
            Vector3 targetPos;
            if (weaponHost == null || !weaponHost.TryReadTargetWorldPosition(out targetPos))
            {
                return false;
            }

            if (IsInRangedAttackBand() && HasLineOfSightToPlayer())
            {
                weaponHost.StopRangedMove();
                weaponHost.RequestRangedFaceTarget(targetPos);
                return true;
            }

            Vector3 fromTarget = transform.position - targetPos;
            fromTarget.y = 0f;
            if (fromTarget.sqrMagnitude < 0.01f)
            {
                fromTarget = -transform.forward;
                fromTarget.y = 0f;
            }

            Vector3 radialDir = fromTarget.normalized;
            Vector3 sideDir = new Vector3(-radialDir.z, 0f, radialDir.x);
            float sideSign;
            if (Mathf.Abs(GetInstanceID()) % 2 == 0)
            {
                sideSign = 1f;
            }
            else
            {
                sideSign = -1f;
            }

            Vector3 desiredPoint;
            if (ShouldRetreatFromPlayer())
            {
                desiredPoint = targetPos + radialDir * 8.5f + sideDir * (1.8f * sideSign);
            }
            else if (!HasLineOfSightToPlayer())
            {
                desiredPoint = targetPos + radialDir * 9.5f + sideDir * (3.2f * sideSign);
            }
            else
            {
                desiredPoint = targetPos + radialDir * 10.5f;
            }

            weaponHost.TryRequestRangedMoveDestination(desiredPoint, 0.75f);
            return false;
        }

        public bool TickRangedReload()
        {
            if (currentStage == AxeStage.AxeThrow || currentStage == AxeStage.AxeFollowThrough || currentStage == AxeStage.AxeDraw)
            {
                return false;
            }
            if (axeInHand)
            {
                return true;
            }

            if (weaponHost != null)
            {
                ActionHandle handle = weaponHost.IssuePhaseFourActionHandle();
                TryStartDraw(handle);
            }

            return false;
        }

        public bool TickRangedAimAndFire()
        {
            Vector3 targetPos;
            if (weaponHost == null || !weaponHost.TryReadTargetWorldPosition(out targetPos))
            {
                return true;
            }

            if (currentStage == AxeStage.AxeThrow)
            {
                if (!weaponHost.IsActionHandleValid(activeHandle))
                {
                    if (axeInHand)
                    {
                        FadeCanceledThrow();
                    }
                    else
                    {
                        OnPhaseFourActionCanceled(activeHandle);
                    }
                    return true;
                }
                return !axeInHand;
            }
            if (!axeInHand || currentStage == AxeStage.AxeDraw || recoveryRemaining > 0f)
            {
                return true;
            }

            if (!IsInRangedAttackBand() || !HasLineOfSightToPlayer())
            {
                alignedSeconds = 0f;
                return true;
            }

            weaponHost.RequestRangedFaceTarget(targetPos);
            Vector3 facing = transform.forward;
            float turn = Vector3.Angle(lastFacing, facing);
            lastFacing = facing;
            if (turn > 20f * Time.deltaTime || !FacesTarget(targetPos, 6f))
            {
                alignedSeconds = 0f;
                return false;
            }
            alignedSeconds += Time.deltaTime;
            if (alignedSeconds < 0.25f)
            {
                return false;
            }

            ActionHandle handle = weaponHost.IssuePhaseFourActionHandle();
            if (!TryStartThrow(handle))
            {
                return true;
            }
            aimedThrow = true;
            return false;
        }

        private void FadeCanceledThrow()
        {
            recoveryRemaining = Mathf.Max(1f, cancelThrowBlendSeconds);
            if (animationChannel != null)
            {
                // 保留底下正在采样的持握层，不重播它的首帧。
                animationChannel.TryFadeDedicatedLayerWeight(EnemyPhaseFourLayerNames.AxeFullBody,
                    0f, cancelThrowBlendSeconds, activeHandle, out _);
            }
            currentStage = AxeStage.AxeCarry;
            aimedThrow = false;
            activeHandle = default;
            alignedSeconds = 0f;
            lastBusinessCommitResult = "ThrowCanceledTargetLost";
        }

        private bool FacesTarget(Vector3 target, float maximumAngle)
        {
            Vector3 direction = target - transform.position;
            direction.y = 0f;
            return direction.sqrMagnitude > 0.01f && Vector3.Angle(transform.forward, direction) <= maximumAngle;
        }

        private bool CanReleaseAtTarget()
        {
            Vector3 target;
            return weaponHost != null && weaponHost.TryReadTargetWorldPosition(out target)
                && FacesTarget(target, 12f) && IsInRangedAttackBand() && HasLineOfSightToPlayer();
        }
    }
}
