using System;
using System.Collections.Generic;
using GameArchitecture;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace DlcEnemies
{
    /// <summary>
    /// 十字弩（wp5815）村民专属状态、双独立装填事实、三段仰角瞄准及主从双骨架同源同步组件（归属 DLC.Enemies）。
    /// 严禁声明 Update/FixedUpdate/LateUpdate，完全由宿主通过 IEnemyPhaseFourLifecycleParticipant 驱动。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EnemyCrossbowComponent : MonoBehaviour, IEnemyPhaseFourLifecycleParticipant, IEnemyRangedCombatHost
    {
        public enum CrossbowStage
        {
            None = 0,
            CrossbowEmpty = 1,
            CrossbowCock = 2,
            CrossbowLoad = 3,
            CrossbowAim = 4,
            CrossbowFire = 5,
            CrossbowFollowThrough = 6
        }

        [Serializable]
        public struct CrossbowMarkerDefinition
        {
            public string markerName;
            public float sourceTimeSeconds;
        }

        [Header("十字弩武器、从属骨架与投射物绑定")]
        [Tooltip("挂在右手武器骨 R_Wep 下的独立弩机根节点（wp5815_Crossbow）。")]
        [SerializeField] private Transform crossbowRoot;
        [Tooltip("弩机子物体的 Animator（仅由本组件通过 Manual PlayableGraph 同步求值）。")]
        [SerializeField] private Animator crossbowAnimator;
        [Tooltip("弩槽内嵌箭体显示节点或渲染器根节点（装箭后显形、发射瞬间隐藏）。")]
        [SerializeField] private GameObject chamberBoltVisual;
        [SerializeField] private string chamberBoltSlotId = "wp5815_ChamberBolt";
        [Tooltip("弩箭出膛挂点（wp5815_BoltMuzzle）。")]
        [SerializeField] private Transform boltMuzzlePoint;
        [SerializeField] private string boltMuzzleSocketName = "wp5815_BoltMuzzle";
        [Tooltip("左掌心托弩参考点（CrossbowOffHandPoint）。")]
        [SerializeField] private Transform offHandPoint;
        [SerializeField] private GameObject boltProjectilePrefab;
        [SerializeField] private float boltLaunchSpeed = 24f;
        [SerializeField] private float boltGravity = 1.5f;
        [SerializeField] private float boltLifetimeSeconds = 4f;

        [Header("专用层状态与宿主期望源片")]
        [SerializeField] private string emptyStateFullPath = EnemyPhaseFourLayerNames.CrossbowFullBody + ".CrossbowEmpty";
        [SerializeField] private string emptyClipName = "P4_Crossbow_Empty";
        [SerializeField] private string cockStateFullPath = EnemyPhaseFourLayerNames.CrossbowFullBody + ".CrossbowCock";
        [SerializeField] private string cockClipName = "P4_Crossbow_Cock";
        [SerializeField] private string loadStateFullPath = EnemyPhaseFourLayerNames.CrossbowFullBody + ".CrossbowLoad";
        [SerializeField] private string loadClipName = "P4_Crossbow_Load";
        [SerializeField] private string aimStateFullPath = EnemyPhaseFourLayerNames.CrossbowUpper + ".CrossbowAim";
        [SerializeField] private string aimClipName = "P4_Crossbow_AimMid";
        [SerializeField] private string fireStateFullPath = EnemyPhaseFourLayerNames.CrossbowUpper + ".CrossbowFire";
        [SerializeField] private string fireClipName = "P4_Crossbow_FireMid";
        [SerializeField] private string followThroughStateFullPath = EnemyPhaseFourLayerNames.CrossbowFullBody + ".CrossbowFollowThrough";
        [SerializeField] private string followThroughClipName = "P4_Crossbow_FollowThrough";
        [SerializeField] private string aimPitchParameterName = "P4_CrossbowAimPitch";

        [Header("从属弩机同源 Clip（wp5815）")]
        [SerializeField] private AnimationClip slaveIdleClip;
        [SerializeField] private AnimationClip slaveReloadClip;
        [SerializeField] private AnimationClip slaveFireLowClip;
        [SerializeField] private AnimationClip slaveFireMidClip;
        [SerializeField] private AnimationClip slaveFireHighClip;

        [Header("固定交叉混合时长（秒）")]
        [SerializeField] private float naturalBlendSeconds = 0.15f;
        [SerializeField] private float hitInterruptBlendSeconds = 0.12f;

        [Header("源片精确标记配置（秒 @ 60fps）")]
        [SerializeField] private CrossbowMarkerDefinition[] cockMarkers =
        {
            // RE4R wp5815_0140: Frame 75 (1.2500s) String_arm 拉弦锁止到位, Frame 134 (2.2333s) _01 箭体入槽
            new CrossbowMarkerDefinition { markerName = "CrossbowCockCommit", sourceTimeSeconds = 1.2500f },
            new CrossbowMarkerDefinition { markerName = "CrossbowLoadCommit", sourceTimeSeconds = 2.2333f }
        };

        [SerializeField] private CrossbowMarkerDefinition[] loadMarkers =
        {
            new CrossbowMarkerDefinition { markerName = "CrossbowLoadCommit", sourceTimeSeconds = 2.2333f }
        };

        [SerializeField] private CrossbowMarkerDefinition[] fireMarkers =
        {
            // RE4R chc4_0042/0142/0242 Frame 10 (0.1667s) 发射 & wp5815_0335/0336/0337 弦前弹同步
            new CrossbowMarkerDefinition { markerName = "CrossbowFireCommit", sourceTimeSeconds = 0.1667f }
        };

        private IEnemyDedicatedAnimationChannel animationChannel;
        private IEnemyWeaponTransactionHost weaponHost;
        private CrossbowStage currentStage = CrossbowStage.None;
        private bool isCocked;
        private bool isLoaded;
        private float aimPitchNormalized;
        private ActionHandle activeHandle;
        private long activeRentalVersion;
        private bool rangedSlotReserved;
        private float aimDwellElapsedSeconds;
        private string activeLayerName = string.Empty;
        private string activeStateFullPath = string.Empty;
        private int activeStateHash;
        private float activeClipDurationSeconds;
        private float previousSampleTimeSeconds;
        private float currentSampleTimeSeconds;
        private float slaveClipTimeSeconds;
        private int nextMarkerIndex;
        private string lastConsumedMarkerName = string.Empty;
        private float lastConsumedMarkerTime = -1f;
        private string lastBusinessCommitResult = "None";
        private string lastValidationFailure = string.Empty;
        private bool simulateNextBoltSpawnFailure;
        private Transform leftPalm;
        private Transform leftMiddleF1;
        private Transform leftMiddleF2;
        private Transform leftThumb2;
        [Tooltip("装填时跟随右手、入槽后隐藏的箭体。")]
        [SerializeField] private Transform loadingBolt;
        private Transform leftHand;
        private float lastOffHandGripErrorMeters;
        private Transform projectilePoolRoot;
        private readonly List<PhaseFourEnemyProjectile> projectilePool = new List<PhaseFourEnemyProjectile>(4);
        private readonly List<PhaseFourEnemyProjectile> activeProjectiles = new List<PhaseFourEnemyProjectile>(4);
        private PhaseFourEnemyProjectile lastLaunchedBolt;
        private int boltRentalCounter;
        private readonly List<EnemyPhaseFourMarkerRecord> consumedMarkers = new List<EnemyPhaseFourMarkerRecord>(12);

        private PlayableGraph slaveGraph;
        private AnimationPlayableOutput slaveOutput;
        private AnimationMixerPlayable slaveCrossfadeMixer;
        private Playable slaveOutgoingPlayable;
        private Playable slaveCurrentPlayable;
        private bool slaveCurrentIsFireBlender;
        private AnimationClipPlayable slaveFireLowPlayable;
        private AnimationClipPlayable slaveFireMidPlayable;
        private AnimationClipPlayable slaveFireHighPlayable;
        private double slaveOutgoingStartSeconds;
        private float slaveCrossfadeDurationSeconds;
        private float slaveCrossfadeElapsedSeconds;
        private bool slaveInCrossfade;

        public string ParticipantId
        {
            get
            {
                return "Crossbow_wp5815";
            }
        }

        public CrossbowStage CurrentStage
        {
            get
            {
                return currentStage;
            }
        }

        public bool IsCocked
        {
            get
            {
                return isCocked;
            }
        }

        public bool IsLoaded
        {
            get
            {
                return isLoaded;
            }
        }

        public float AimPitchNormalized
        {
            get
            {
                return aimPitchNormalized;
            }
        }

        public float CurrentSampleTimeSeconds
        {
            get
            {
                return currentSampleTimeSeconds;
            }
        }

        public float SlaveClipTimeSeconds
        {
            get
            {
                return slaveClipTimeSeconds;
            }
        }

        public float LastOffHandGripErrorMeters
        {
            get
            {
                return lastOffHandGripErrorMeters;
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

        public PhaseFourEnemyProjectile LastLaunchedBolt
        {
            get
            {
                return lastLaunchedBolt;
            }
        }

        public int ActiveBoltCount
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

        public void ConfigureEditorReferences(
            Transform crossbow,
            Animator weaponAnimator,
            GameObject boltVisual,
            Transform muzzle,
            Transform offHand,
            GameObject boltPrefab,
            AnimationClip idleClip,
            AnimationClip reloadClip,
            AnimationClip fireLowClip,
            AnimationClip fireMidClip,
            AnimationClip fireHighClip)
        {
            crossbowRoot = crossbow;
            crossbowAnimator = weaponAnimator;
            chamberBoltVisual = boltVisual;
            boltMuzzlePoint = muzzle;
            offHandPoint = offHand;
            boltProjectilePrefab = boltPrefab;
            slaveIdleClip = idleClip;
            slaveReloadClip = reloadClip;
            slaveFireLowClip = fireLowClip;
            slaveFireMidClip = fireMidClip;
            slaveFireHighClip = fireHighClip;
        }

        public void SetSimulateNextBoltSpawnFailure(bool simulateFailure)
        {
            simulateNextBoltSpawnFailure = simulateFailure;
        }

        public void BindHostChannel(
            IEnemyDedicatedAnimationChannel channel,
            IEnemyWeaponTransactionHost host)
        {
            animationChannel = channel;
            weaponHost = host;
            ResolveLocalBonesIfNeeded();
        }

        public bool TrySetAimPitch(float normalizedPitch)
        {
            aimPitchNormalized = Mathf.Clamp(normalizedPitch, -1f, 1f);
            if (animationChannel != null)
            {
                string failure;
                if (!animationChannel.TrySetDedicatedFloatParameter(aimPitchParameterName, aimPitchNormalized, out failure))
                {
                    lastValidationFailure = failure;
                    return false;
                }
            }

            UpdateSlaveFirePitchWeights();
            return true;
        }

        public bool TryStartEmpty(ActionHandle handle)
        {
            if (!TryCrossFadeHost(EnemyPhaseFourLayerNames.CrossbowFullBody, emptyStateFullPath, emptyClipName, naturalBlendSeconds, handle))
            {
                return false;
            }

            EnterCrossbowStage(
                CrossbowStage.CrossbowEmpty,
                EnemyPhaseFourLayerNames.CrossbowFullBody,
                emptyStateFullPath,
                handle,
                ReadLayerClipLength(EnemyPhaseFourLayerNames.CrossbowFullBody, 1.4167f),
                "EnterEmpty",
                slaveIdleClip,
                false,
                naturalBlendSeconds);
            return true;
        }

        public bool TryStartCock(ActionHandle handle)
        {
            if (!TryCrossFadeHost(EnemyPhaseFourLayerNames.CrossbowFullBody, cockStateFullPath, cockClipName, naturalBlendSeconds, handle))
            {
                return false;
            }

            isCocked = false;
            isLoaded = false;
            ApplyChamberBoltVisibility(false, handle);
            EnterCrossbowStage(
                CrossbowStage.CrossbowCock,
                EnemyPhaseFourLayerNames.CrossbowFullBody,
                cockStateFullPath,
                handle,
                ReadLayerClipLength(EnemyPhaseFourLayerNames.CrossbowFullBody, 2.5167f),
                "EnterCock",
                slaveReloadClip,
                false,
                naturalBlendSeconds);
            return true;
        }

        public bool TryStartLoad(ActionHandle handle)
        {
            if (!TryCrossFadeHost(EnemyPhaseFourLayerNames.CrossbowFullBody, loadStateFullPath, loadClipName, naturalBlendSeconds, handle))
            {
                return false;
            }

            isCocked = true;
            isLoaded = false;
            ApplyChamberBoltVisibility(false, handle);
            EnterCrossbowStage(
                CrossbowStage.CrossbowLoad,
                EnemyPhaseFourLayerNames.CrossbowFullBody,
                loadStateFullPath,
                handle,
                ReadLayerClipLength(EnemyPhaseFourLayerNames.CrossbowFullBody, 2.5167f),
                "EnterLoad",
                slaveReloadClip,
                false,
                naturalBlendSeconds);
            return true;
        }

        public bool TryStartAim(ActionHandle handle)
        {
            if (!isCocked || !isLoaded)
            {
                lastValidationFailure = "弩机尚未完成上弦与装箭，不能直接进入瞄准。";
                return false;
            }

            TrySetAimPitch(aimPitchNormalized);
            if (!TryCrossFadeHost(EnemyPhaseFourLayerNames.CrossbowUpper, aimStateFullPath, aimClipName, naturalBlendSeconds, handle))
            {
                return false;
            }

            if (currentStage != CrossbowStage.None && currentStage != CrossbowStage.CrossbowAim && currentStage != CrossbowStage.CrossbowFire)
            {
                animationChannel.ReleaseDedicatedLayer(EnemyPhaseFourLayerNames.CrossbowFullBody, naturalBlendSeconds);
            }

            ApplyChamberBoltVisibility(true, handle);
            EnterCrossbowStage(
                CrossbowStage.CrossbowAim,
                EnemyPhaseFourLayerNames.CrossbowUpper,
                aimStateFullPath,
                handle,
                ReadLayerClipLength(EnemyPhaseFourLayerNames.CrossbowUpper, 9.3167f),
                "EnterAim",
                slaveIdleClip,
                false,
                naturalBlendSeconds);
            return true;
        }

        public bool TryStartFire(ActionHandle handle)
        {
            if (!isCocked || !isLoaded)
            {
                lastValidationFailure = "弩机未同时满足 isCocked && isLoaded，禁止发射。";
                return false;
            }

            TrySetAimPitch(aimPitchNormalized);
            if (!TryCrossFadeHost(EnemyPhaseFourLayerNames.CrossbowUpper, fireStateFullPath, fireClipName, naturalBlendSeconds, handle))
            {
                return false;
            }

            EnterCrossbowStage(
                CrossbowStage.CrossbowFire,
                EnemyPhaseFourLayerNames.CrossbowUpper,
                fireStateFullPath,
                handle,
                ReadLayerClipLength(EnemyPhaseFourLayerNames.CrossbowUpper, 1.1500f),
                "EnterFire",
                slaveFireMidClip,
                true,
                naturalBlendSeconds);
            return true;
        }

        public bool TryStartFollowThrough(ActionHandle handle)
        {
            if (!TryCrossFadeHost(EnemyPhaseFourLayerNames.CrossbowFullBody, followThroughStateFullPath, followThroughClipName, naturalBlendSeconds, handle))
            {
                return false;
            }

            animationChannel.ReleaseDedicatedLayer(EnemyPhaseFourLayerNames.CrossbowUpper, naturalBlendSeconds);
            EnterCrossbowStage(
                CrossbowStage.CrossbowFollowThrough,
                EnemyPhaseFourLayerNames.CrossbowFullBody,
                followThroughStateFullPath,
                handle,
                ReadLayerClipLength(EnemyPhaseFourLayerNames.CrossbowFullBody, 1.6667f),
                "EnterFollowThrough",
                slaveIdleClip,
                false,
                naturalBlendSeconds);
            return true;
        }

        public bool TryRecoverAfterInterrupt(ActionHandle nextHandle)
        {
            if (!isCocked)
            {
                bool startedCock = TryStartCock(nextHandle);
                if (startedCock)
                {
                    lastBusinessCommitResult = "RecoverToCock";
                }
                return startedCock;
            }

            if (!isLoaded)
            {
                bool startedLoad = TryStartLoad(nextHandle);
                if (startedLoad)
                {
                    lastBusinessCommitResult = "RecoverToLoad";
                }
                return startedLoad;
            }

            bool startedAim = TryStartAim(nextHandle);
            if (startedAim)
            {
                lastBusinessCommitResult = "RecoverToAim";
            }
            return startedAim;
        }

        public void TickPhaseFour(float deltaTime, float simulationTime, long rentalVersion, bool isPaused)
        {
            lastConsumedMarkerName = string.Empty;
            lastConsumedMarkerTime = -1f;
            lastBusinessCommitResult = "None";

            TickActiveProjectiles(deltaTime, isPaused);

            if (isPaused || deltaTime <= 0f || currentStage == CrossbowStage.None)
            {
                return;
            }

            if (activeHandle.Valid && rentalVersion > 0 && activeHandle.Object.LeaseVersion != rentalVersion)
            {
                OnPhaseFourActionCanceled(activeHandle);
                lastBusinessCommitResult = "RejectedStaleLease";
                return;
            }

            previousSampleTimeSeconds = currentSampleTimeSeconds;
            currentSampleTimeSeconds += deltaTime;
            slaveClipTimeSeconds = currentSampleTimeSeconds;

            EvaluateSlavePlayableGraph(deltaTime, slaveClipTimeSeconds);

            if (currentStage == CrossbowStage.CrossbowEmpty)
            {
                float completionTime = activeClipDurationSeconds - naturalBlendSeconds;
                if (completionTime > 0f && currentSampleTimeSeconds >= completionTime)
                {
                    TryStartCock(activeHandle);
                }
            }
            else if (currentStage == CrossbowStage.CrossbowCock)
            {
                ConsumeMarkersArray(cockMarkers, previousSampleTimeSeconds, currentSampleTimeSeconds, rentalVersion);
                float completionTime = activeClipDurationSeconds - naturalBlendSeconds;
                if (completionTime > 0f && currentSampleTimeSeconds >= completionTime && isCocked && isLoaded)
                {
                    if (TryStartAim(activeHandle))
                    {
                        lastBusinessCommitResult = "NaturalAimAfterCockLoad";
                    }
                }
            }
            else if (currentStage == CrossbowStage.CrossbowLoad)
            {
                ConsumeMarkersArray(loadMarkers, previousSampleTimeSeconds, currentSampleTimeSeconds, rentalVersion);
                float completionTime = activeClipDurationSeconds - naturalBlendSeconds;
                if (completionTime > 0f && currentSampleTimeSeconds >= completionTime && isCocked && isLoaded)
                {
                    if (TryStartAim(activeHandle))
                    {
                        lastBusinessCommitResult = "NaturalAimAfterLoad";
                    }
                }
            }
            else if (currentStage == CrossbowStage.CrossbowFire)
            {
                ConsumeMarkersArray(fireMarkers, previousSampleTimeSeconds, currentSampleTimeSeconds, rentalVersion);
                if (currentStage == CrossbowStage.CrossbowFire)
                {
                    float completionTime = activeClipDurationSeconds - naturalBlendSeconds;
                    if (completionTime > 0f && currentSampleTimeSeconds >= completionTime)
                    {
                        if (TryStartFollowThrough(activeHandle))
                        {
                            lastBusinessCommitResult = "NaturalFollowThroughAfterFire";
                        }
                    }
                }
            }
            else if (currentStage == CrossbowStage.CrossbowFollowThrough)
            {
                float completionTime = activeClipDurationSeconds - naturalBlendSeconds;
                if (completionTime > 0f && currentSampleTimeSeconds >= completionTime)
                {
                    if (TryStartCock(activeHandle))
                    {
                        lastBusinessCommitResult = "NaturalNextCockCycle";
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
            if (crossbowRoot != null)
            {
                crossbowRoot.localPosition = Vector3.zero;
                crossbowRoot.localRotation = Quaternion.identity;
            }
        }

        public void LateTickPhaseFour(float deltaTime, float simulationTime, long rentalVersion, bool isPaused)
        {
            if (!isPaused && crossbowRoot != null && crossbowRoot.parent != null
                && crossbowRoot.parent.name == "R_Wep" && handGripOffset.sqrMagnitude > 0f)
            {
                Transform socket = crossbowRoot.parent;
                float targetWeight = 0f;
                if (currentStage == CrossbowStage.None)
                {
                    targetWeight = 1f;
                }
                if (gripBlend > 0f || targetWeight > 0f)
                {
                    gripBlend = Mathf.MoveTowards(gripBlend, targetWeight, deltaTime / Mathf.Max(0.01f, hitInterruptBlendSeconds));
                    Quaternion inverse = Quaternion.Inverse(socket.localRotation);
                    crossbowRoot.localPosition = Vector3.Lerp(Vector3.zero, inverse * (handGripOffset - socket.localPosition), gripBlend);
                    crossbowRoot.localRotation = Quaternion.Slerp(Quaternion.identity, inverse * handGripRotation, gripBlend);
                }
            }
            ResolveLocalBonesIfNeeded();
            if (offHandPoint == null || leftHand == null)
            {
                lastOffHandGripErrorMeters = 0f;
                return;
            }

            if (loadingBolt != null)
            {
                bool show = !isLoaded && cockMarkers != null && cockMarkers.Length > 1 && currentSampleTimeSeconds < cockMarkers[1].sourceTimeSeconds
                    && (currentStage == CrossbowStage.CrossbowCock || currentStage == CrossbowStage.CrossbowLoad);
                loadingBolt.gameObject.SetActive(show);
                if (show && boltMuzzlePoint != null && crossbowRoot != null)
                {
                    float progress = Mathf.InverseLerp(0f, cockMarkers[0].sourceTimeSeconds, currentSampleTimeSeconds);
                    float seat = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.55f, 1f, progress));
                    Vector3 from = loadingBolt.parent.position + crossbowRoot.forward * 0.16f;
                    Vector3 to = ReadBoltTip();
                    loadingBolt.SetPositionAndRotation(Vector3.Lerp(from, to, seat), crossbowRoot.rotation);
                }
            }
            Vector3 palmCenter = ComputeLeftPalmCenter();
            lastOffHandGripErrorMeters = Vector3.Distance(palmCenter, offHandPoint.position);
        }

        public void OnPhaseFourActionCanceled(ActionHandle canceledHandle)
        {
            if (canceledHandle.Valid && activeHandle.Valid && canceledHandle != activeHandle)
            {
                return;
            }

            currentStage = CrossbowStage.None;
            activeHandle = default;
            ReleaseDedicatedLayersAndSlaveGraph(hitInterruptBlendSeconds);
            lastBusinessCommitResult = "ActionCanceled";
        }

        public void OnPhaseFourHitInterrupted(long rentalVersion)
        {
            // 打断保留 isCocked 与 isLoaded 独立真相，同时立即释放主从播放句柄防弩弦漂移。
            currentStage = CrossbowStage.None;
            activeHandle = default;
            aimDwellElapsedSeconds = 0f;
            ReleaseRangedAttackReservation();
            ReleaseDedicatedLayersAndSlaveGraph(hitInterruptBlendSeconds);
            lastBusinessCommitResult = "HitInterrupted";
        }

        public void OnPhaseFourTerminalDeath(long rentalVersion)
        {
            currentStage = CrossbowStage.None;
            isCocked = false;
            isLoaded = false;
            activeHandle = default;
            aimDwellElapsedSeconds = 0f;
            ReleaseRangedAttackReservation();
            if (chamberBoltVisual != null)
            {
                chamberBoltVisual.SetActive(false);
            }
            ReleaseDedicatedLayersAndSlaveGraph(hitInterruptBlendSeconds);
            if (crossbowRoot != null)
            {
                crossbowRoot.gameObject.SetActive(false);
            }
            lastBusinessCommitResult = "TerminalDeath";
        }

        public void OnPhaseFourResetForPool(long nextRentalVersion)
        {
            if (crossbowRoot != null)
            {
                crossbowRoot.gameObject.SetActive(true);
            }
            RestoreHandContact();
            currentStage = CrossbowStage.None;
            activeHandle = default;
            activeRentalVersion = nextRentalVersion;
            aimDwellElapsedSeconds = 0f;
            ReleaseRangedAttackReservation();
            isCocked = false;
            isLoaded = false;
            aimPitchNormalized = 0f;
            activeLayerName = string.Empty;
            activeStateFullPath = string.Empty;
            activeStateHash = 0;
            activeClipDurationSeconds = 0f;
            previousSampleTimeSeconds = 0f;
            currentSampleTimeSeconds = 0f;
            slaveClipTimeSeconds = 0f;
            nextMarkerIndex = 0;
            simulateNextBoltSpawnFailure = false;
            lastOffHandGripErrorMeters = 0f;
            lastConsumedMarkerName = string.Empty;
            lastConsumedMarkerTime = -1f;
            lastBusinessCommitResult = "PoolReset";
            lastValidationFailure = string.Empty;
            consumedMarkers.Clear();
            lastLaunchedBolt = null;

            if (chamberBoltVisual != null)
            {
                chamberBoltVisual.SetActive(false);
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

            ReleaseDedicatedLayersAndSlaveGraph(hitInterruptBlendSeconds);
        }

        public int ConsumeMarkersBetween(CrossbowStage stageKind, float previousTime, float currentTime, long rentalVersion)
        {
            CrossbowMarkerDefinition[] source = ResolveMarkerArrayForStage(stageKind);
            return ConsumeMarkersArray(source, previousTime, currentTime, rentalVersion);
        }

        private void OnDisable()
        {
            DestroySlaveGraph();
        }

        private void OnDestroy()
        {
            DestroySlaveGraph();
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

        private bool TryCrossFadeHost(
            string layerName,
            string fullStatePath,
            string expectedClipName,
            float blendSeconds,
            ActionHandle handle)
        {
            if (animationChannel == null)
            {
                lastValidationFailure = "缺少 IEnemyDedicatedAnimationChannel 宿主绑定。";
                return false;
            }

            string failure;
            if (!animationChannel.TryCrossFadeDedicatedStateInFixedTime(
                layerName,
                fullStatePath,
                expectedClipName,
                blendSeconds,
                handle,
                out failure))
            {
                lastValidationFailure = failure;
                return false;
            }

            return true;
        }

        private void EnterCrossbowStage(
            CrossbowStage stage,
            string layerName,
            string statePath,
            ActionHandle handle,
            float clipDuration,
            string commitLabel,
            AnimationClip slaveClip,
            bool useFireBlender,
            float blendSeconds)
        {
            currentStage = stage;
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
            slaveClipTimeSeconds = 0f;
            nextMarkerIndex = 0;
            lastValidationFailure = string.Empty;
            lastBusinessCommitResult = commitLabel;

            SwitchSlaveClipWithCrossfade(slaveClip, useFireBlender, blendSeconds);
        }

        private void SwitchSlaveClipWithCrossfade(AnimationClip targetClip, bool useFireBlender, float blendSeconds)
        {
            if (crossbowAnimator == null)
            {
                return;
            }

            if (!useFireBlender && targetClip == null)
            {
                return;
            }

            if (!slaveGraph.IsValid())
            {
                slaveGraph = PlayableGraph.Create("P4_CrossbowSlave_" + GetInstanceID());
                slaveGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                slaveOutput = AnimationPlayableOutput.Create(slaveGraph, "Wp5815Mechanism", crossbowAnimator);
                slaveCrossfadeMixer = AnimationMixerPlayable.Create(slaveGraph, 2);
                slaveOutput.SetSourcePlayable(slaveCrossfadeMixer);
                slaveGraph.Play();
            }

            if (slaveOutgoingPlayable.IsValid())
            {
                slaveGraph.Disconnect(slaveCrossfadeMixer, 0);
                slaveGraph.DestroySubgraph(slaveOutgoingPlayable);
                slaveOutgoingPlayable = default;
            }

            bool hasPrevious = slaveCurrentPlayable.IsValid() && blendSeconds > 0f;
            if (hasPrevious)
            {
                slaveGraph.Disconnect(slaveCrossfadeMixer, 1);
                slaveOutgoingPlayable = slaveCurrentPlayable;
                slaveOutgoingStartSeconds = slaveOutgoingPlayable.GetTime();
                slaveGraph.Connect(slaveOutgoingPlayable, 0, slaveCrossfadeMixer, 0);
                slaveCurrentPlayable = default;
            }
            else if (slaveCurrentPlayable.IsValid())
            {
                slaveGraph.Disconnect(slaveCrossfadeMixer, 1);
                slaveGraph.DestroySubgraph(slaveCurrentPlayable);
                slaveCurrentPlayable = default;
            }

            slaveCurrentIsFireBlender = useFireBlender;
            if (useFireBlender && slaveFireLowClip != null && slaveFireMidClip != null && slaveFireHighClip != null)
            {
                AnimationMixerPlayable fireMixer = AnimationMixerPlayable.Create(slaveGraph, 3);
                slaveFireLowPlayable = CreateZeroSpeedPlayable(slaveFireLowClip);
                slaveFireMidPlayable = CreateZeroSpeedPlayable(slaveFireMidClip);
                slaveFireHighPlayable = CreateZeroSpeedPlayable(slaveFireHighClip);
                slaveGraph.Connect(slaveFireLowPlayable, 0, fireMixer, 0);
                slaveGraph.Connect(slaveFireMidPlayable, 0, fireMixer, 1);
                slaveGraph.Connect(slaveFireHighPlayable, 0, fireMixer, 2);
                fireMixer.SetTime(0d);
                slaveCurrentPlayable = fireMixer;
                UpdateSlaveFirePitchWeights();
            }
            else if (targetClip != null)
            {
                slaveFireLowPlayable = default;
                slaveFireMidPlayable = default;
                slaveFireHighPlayable = default;
                slaveCurrentPlayable = CreateZeroSpeedPlayable(targetClip);
            }

            if (slaveCurrentPlayable.IsValid())
            {
                slaveGraph.Connect(slaveCurrentPlayable, 0, slaveCrossfadeMixer, 1);
            }

            if (hasPrevious)
            {
                slaveInCrossfade = true;
                slaveCrossfadeDurationSeconds = blendSeconds;
                slaveCrossfadeElapsedSeconds = 0f;
                slaveCrossfadeMixer.SetInputWeight(0, 1f);
                slaveCrossfadeMixer.SetInputWeight(1, 0f);
            }
            else
            {
                slaveInCrossfade = false;
                slaveCrossfadeDurationSeconds = 0f;
                slaveCrossfadeElapsedSeconds = 0f;
                slaveCrossfadeMixer.SetInputWeight(0, 0f);
                slaveCrossfadeMixer.SetInputWeight(1, 1f);
            }

            slaveGraph.Evaluate(0f);
        }

        private AnimationClipPlayable CreateZeroSpeedPlayable(AnimationClip clip)
        {
            AnimationClipPlayable playable = AnimationClipPlayable.Create(slaveGraph, clip);
            playable.SetApplyFootIK(false);
            playable.SetApplyPlayableIK(false);
            playable.SetSpeed(0d);
            playable.SetTime(0d);
            return playable;
        }

        private void UpdateSlaveFirePitchWeights()
        {
            if (!slaveGraph.IsValid() || !slaveCurrentIsFireBlender || !slaveCurrentPlayable.IsValid())
            {
                return;
            }

            float lowWeight = 0f;
            float midWeight = 0f;
            float highWeight = 0f;
            if (aimPitchNormalized < 0f)
            {
                lowWeight = Mathf.Clamp01(-aimPitchNormalized);
                midWeight = 1f - lowWeight;
            }
            else
            {
                highWeight = Mathf.Clamp01(aimPitchNormalized);
                midWeight = 1f - highWeight;
            }

            slaveCurrentPlayable.SetInputWeight(0, lowWeight);
            slaveCurrentPlayable.SetInputWeight(1, midWeight);
            slaveCurrentPlayable.SetInputWeight(2, highWeight);
        }

        private void EvaluateSlavePlayableGraph(float deltaTime, float targetSlaveTime)
        {
            if (!slaveGraph.IsValid())
            {
                return;
            }

            if (slaveCurrentIsFireBlender)
            {
                if (slaveFireLowPlayable.IsValid())
                {
                    slaveFireLowPlayable.SetTime(targetSlaveTime);
                }
                if (slaveFireMidPlayable.IsValid())
                {
                    slaveFireMidPlayable.SetTime(targetSlaveTime);
                }
                if (slaveFireHighPlayable.IsValid())
                {
                    slaveFireHighPlayable.SetTime(targetSlaveTime);
                }
                UpdateSlaveFirePitchWeights();
            }
            else if (slaveCurrentPlayable.IsValid())
            {
                slaveCurrentPlayable.SetTime(targetSlaveTime);
            }

            if (slaveInCrossfade && slaveOutgoingPlayable.IsValid())
            {
                slaveCrossfadeElapsedSeconds += deltaTime;
                float t = 1f;
                if (slaveCrossfadeDurationSeconds > 0f)
                {
                    t = Mathf.Clamp01(slaveCrossfadeElapsedSeconds / slaveCrossfadeDurationSeconds);
                }

                slaveOutgoingPlayable.SetTime(slaveOutgoingStartSeconds + slaveCrossfadeElapsedSeconds);
                slaveCrossfadeMixer.SetInputWeight(0, 1f - t);
                slaveCrossfadeMixer.SetInputWeight(1, t);
                if (t >= 1f)
                {
                    slaveInCrossfade = false;
                    slaveGraph.Disconnect(slaveCrossfadeMixer, 0);
                    slaveGraph.DestroySubgraph(slaveOutgoingPlayable);
                    slaveOutgoingPlayable = default;
                    slaveCrossfadeMixer.SetInputWeight(0, 0f);
                    slaveCrossfadeMixer.SetInputWeight(1, 1f);
                }
            }

            slaveGraph.Evaluate(0f);
        }

        private void DestroySlaveGraph()
        {
            slaveInCrossfade = false;
            slaveCurrentIsFireBlender = false;
            slaveOutgoingPlayable = default;
            slaveCurrentPlayable = default;
            slaveFireLowPlayable = default;
            slaveFireMidPlayable = default;
            slaveFireHighPlayable = default;
            if (slaveGraph.IsValid())
            {
                slaveGraph.Destroy();
            }
        }

        // 原始 dummy_ya 位于弩身轴线上，膛内箭头的中心在弩身局部 (0, 0.14, 0.57)。
        private Vector3 ReadBoltTip()
        {
            if (boltMuzzlePoint.name == "dummy_ya" && crossbowRoot != null)
            {
                return boltMuzzlePoint.position + crossbowRoot.TransformVector(new Vector3(0f, 0.14f, -0.03f));
            }
            return boltMuzzlePoint.position;
        }

        private void HideLoadingBolt()
        {
            if (loadingBolt != null)
            {
                loadingBolt.gameObject.SetActive(false);
            }
        }

        private void ReleaseDedicatedLayersAndSlaveGraph(float fadeSeconds)
        {
            HideLoadingBolt();
            DestroySlaveGraph();
            slaveClipTimeSeconds = 0f;
            if (animationChannel != null)
            {
                animationChannel.ReleaseDedicatedLayer(EnemyPhaseFourLayerNames.CrossbowFullBody, fadeSeconds);
                animationChannel.ReleaseDedicatedLayer(EnemyPhaseFourLayerNames.CrossbowUpper, fadeSeconds);
            }
        }

        private CrossbowMarkerDefinition[] ResolveMarkerArrayForStage(CrossbowStage stageKind)
        {
            if (stageKind == CrossbowStage.CrossbowCock)
            {
                return cockMarkers;
            }

            if (stageKind == CrossbowStage.CrossbowLoad)
            {
                return loadMarkers;
            }

            if (stageKind == CrossbowStage.CrossbowFire)
            {
                return fireMarkers;
            }

            return Array.Empty<CrossbowMarkerDefinition>();
        }

        private int ConsumeMarkersArray(
            CrossbowMarkerDefinition[] markers,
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
                CrossbowMarkerDefinition marker = markers[nextMarkerIndex];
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
            if (string.Equals(markerName, "CrossbowCockCommit", StringComparison.Ordinal))
            {
                if (weaponHost != null && activeHandle.Valid && !weaponHost.IsActionHandleValid(activeHandle))
                {
                    lastBusinessCommitResult = "CockRejectedStaleHandle";
                    return;
                }

                isCocked = true;
                lastBusinessCommitResult = "CockCommitted";
            }
            else if (string.Equals(markerName, "CrossbowLoadCommit", StringComparison.Ordinal))
            {
                if (weaponHost != null && activeHandle.Valid && !weaponHost.IsActionHandleValid(activeHandle))
                {
                    lastBusinessCommitResult = "LoadRejectedStaleHandle";
                    return;
                }

                bool visOk = ApplyChamberBoltVisibility(true, activeHandle);
                if (!visOk)
                {
                    lastBusinessCommitResult = "LoadRejectedStaleHandle";
                    return;
                }

                isLoaded = true;
                HideLoadingBolt();
                lastBusinessCommitResult = "LoadCommitted_BoltVisible";
            }
            else if (string.Equals(markerName, "CrossbowFireCommit", StringComparison.Ordinal))
            {
                CommitAtomicCrossbowFire(rentalVersion);
            }
        }

        private void CommitAtomicCrossbowFire(long rentalVersion)
        {
            if (weaponHost != null && activeHandle.Valid && !weaponHost.IsActionHandleValid(activeHandle))
            {
                lastBusinessCommitResult = "FireRejectedStaleHandle";
                return;
            }

            if (simulateNextBoltSpawnFailure)
            {
                simulateNextBoltSpawnFailure = false;
                lastBusinessCommitResult = "FireSpawnFailed_KeepLoaded";
                return;
            }

            if (boltProjectilePrefab == null)
            {
                lastBusinessCommitResult = "FireSpawnFailed_MissingPrefab";
                return;
            }

            Vector3 spawnPos = transform.position + transform.forward * 0.65f + Vector3.up * 1.45f;
            if (boltMuzzlePoint != null)
            {
                spawnPos = ReadBoltTip();
            }
            else if (weaponHost != null && weaponHost.TryReadAttachmentWorldPose(boltMuzzleSocketName, out Vector3 muzzle, out _))
            {
                spawnPos = muzzle;
            }

            Vector3 shootDir = transform.forward + Vector3.up * (aimPitchNormalized * 0.35f);
            if (weaponHost != null && weaponHost.TryReadTargetWorldPosition(out Vector3 target))
            {
                Vector3 flat = Vector3.ProjectOnPlane(target - transform.position, Vector3.up);
                if (Vector3.Angle(transform.forward, flat) > 12f)
                {
                    lastBusinessCommitResult = "FireRejectedFacing";
                    TryStartAim(activeHandle);
                    aimDwellElapsedSeconds = 0f;
                    return;
                }
                shootDir = target + Vector3.up * 1.25f - spawnPos;
                float flightTime = shootDir.magnitude / Mathf.Max(1f, boltLaunchSpeed);
                shootDir.y += 0.5f * boltGravity * flightTime * flightTime;
            }
            shootDir.Normalize();

            PhaseFourEnemyProjectile bolt = AcquireBoltFromPool();
            if (bolt == null)
            {
                lastBusinessCommitResult = "FireSpawnFailed_KeepLoaded";
                return;
            }

            long currentActionId = 0;
            if (activeHandle.Valid)
            {
                currentActionId = activeHandle.Id;
            }

            boltRentalCounter++;
            bolt.ConfigureKind(PhaseFourProjectileKind.CrossbowBolt, true, true);
            bolt.ConfigureCombatSource(transform, 20f);
            bolt.Launch(
                boltRentalCounter,
                currentActionId,
                rentalVersion,
                spawnPos,
                Quaternion.LookRotation(shootDir, Vector3.up),
                shootDir * boltLaunchSpeed,
                boltGravity,
                0f,
                boltLifetimeSeconds);

            bool visOk = ApplyChamberBoltVisibility(false, activeHandle);
            if (!visOk)
            {
                bolt.DeactivateAndReturnToPool();
                activeProjectiles.Remove(bolt);
                lastBusinessCommitResult = "FireVisibilityRejected_Rollback";
                return;
            }

            isLoaded = false;
            isCocked = false;
            lastLaunchedBolt = bolt;
            lastBusinessCommitResult = "FireAtomicCommit_BoltFiredAndCleared";
        }

        private bool ApplyChamberBoltVisibility(bool visible, ActionHandle handle)
        {
            if (weaponHost != null && handle.Valid)
            {
                bool ok = weaponHost.TryCommitWeaponVisibility(chamberBoltSlotId, visible, handle);
                if (!ok)
                {
                    return false;
                }
            }

            if (chamberBoltVisual != null)
            {
                chamberBoltVisual.SetActive(visible);
            }

            return true;
        }

        private PhaseFourEnemyProjectile AcquireBoltFromPool()
        {
            if (projectilePoolRoot == null)
            {
                GameObject rootObj = new GameObject("P4_CrossbowBoltPool_" + GetInstanceID());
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

            GameObject instance = Instantiate(boltProjectilePrefab, projectilePoolRoot);
            instance.name = "P4_CrossbowBolt_Pooled_" + projectilePool.Count;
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

        private void ResolveLocalBonesIfNeeded()
        {
            if (leftHand != null && leftMiddleF1 != null && leftMiddleF2 != null && leftThumb2 != null)
            {
                return;
            }

            Transform[] transforms = GetComponentsInChildren<Transform>(true);
            for (int index = 0; index < transforms.Length; index++)
            {
                Transform candidate = transforms[index];
                if (candidate == null)
                {
                    continue;
                }

                if (leftHand == null && string.Equals(candidate.name, "L_Hand", StringComparison.Ordinal))
                {
                    leftHand = candidate;
                }
                else if (leftPalm == null && string.Equals(candidate.name, "L_Palm", StringComparison.Ordinal))
                {
                    leftPalm = candidate;
                }
                else if (leftMiddleF1 == null && string.Equals(candidate.name, "L_MiddleF1", StringComparison.Ordinal))
                {
                    leftMiddleF1 = candidate;
                }
                else if (leftMiddleF2 == null && string.Equals(candidate.name, "L_MiddleF2", StringComparison.Ordinal))
                {
                    leftMiddleF2 = candidate;
                }
                else if (leftThumb2 == null && string.Equals(candidate.name, "L_Thumb2", StringComparison.Ordinal))
                {
                    leftThumb2 = candidate;
                }
            }
        }

        private Vector3 ComputeLeftPalmCenter()
        {
            if (leftMiddleF1 != null && leftMiddleF2 != null && leftThumb2 != null)
            {
                return (leftMiddleF1.position + leftMiddleF2.position + leftThumb2.position) / 3f;
            }

            if (leftPalm != null)
            {
                return leftPalm.position;
            }

            if (leftHand != null)
            {
                return leftHand.position;
            }

            return Vector3.zero;
        }

        public bool HasLineOfSightToPlayer()
        {
            Vector3 targetPos;
            if (weaponHost == null || !weaponHost.TryReadTargetWorldPosition(out targetPos))
            {
                return false;
            }

            Vector3 eyeOrigin;
            if (boltMuzzlePoint != null)
            {
                eyeOrigin = boltMuzzlePoint.position;
            }
            else
            {
                eyeOrigin = transform.position + Vector3.up * 1.45f;
            }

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
            return distance >= 6.0f && distance <= 22.0f;
        }

        public bool IsRangedAmmoLoaded()
        {
            return isCocked && isLoaded;
        }

        public bool ShouldRetreatFromPlayer()
        {
            Vector3 targetPos;
            if (weaponHost == null || !weaponHost.TryReadTargetWorldPosition(out targetPos))
            {
                return false;
            }

            if (currentStage == CrossbowStage.CrossbowAim || currentStage == CrossbowStage.CrossbowFire)
            {
                return false;
            }

            Vector3 planar = targetPos - transform.position;
            planar.y = 0f;
            return planar.magnitude < 4.5f;
        }

        public bool TryReserveRangedAttack()
        {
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
            aimDwellElapsedSeconds = 0f;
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
                desiredPoint = targetPos + radialDir * 11.0f + sideDir * (2.4f * sideSign);
            }
            else if (!HasLineOfSightToPlayer())
            {
                desiredPoint = targetPos + radialDir * 12.0f + sideDir * (3.6f * sideSign);
            }
            else
            {
                desiredPoint = targetPos + radialDir * 12.5f;
            }

            weaponHost.TryRequestRangedMoveDestination(desiredPoint, 0.9f);
            return false;
        }

        public bool TickRangedReload()
        {
            // 一次完整上弦片段已包含装箭标记，行为树不得在中途重新起播。
            if (currentStage == CrossbowStage.CrossbowCock || currentStage == CrossbowStage.CrossbowLoad
                || currentStage == CrossbowStage.CrossbowFire || currentStage == CrossbowStage.CrossbowFollowThrough)
            {
                return false;
            }
            if (isCocked && isLoaded)
            {
                return true;
            }

            if (weaponHost == null)
            {
                return false;
            }

            if (!isCocked)
            {
                if (currentStage != CrossbowStage.CrossbowCock)
                {
                    ActionHandle handle = weaponHost.IssuePhaseFourActionHandle();
                    TryStartCock(handle);
                }

                return false;
            }

            if (currentStage != CrossbowStage.CrossbowLoad)
            {
                ActionHandle handle = weaponHost.IssuePhaseFourActionHandle();
                TryStartLoad(handle);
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

            weaponHost.RequestRangedFaceTarget(targetPos);
            Vector3 delta = (targetPos + Vector3.up * 1.25f) - (transform.position + Vector3.up * 1.45f);
            float planarDist = Mathf.Max(0.5f, new Vector2(delta.x, delta.z).magnitude);
            float pitchNormalized = Mathf.Clamp(Mathf.Atan2(delta.y, planarDist) * Mathf.Rad2Deg / 35f, -1f, 1f);
            TrySetAimPitch(pitchNormalized);

            if (!isCocked || !isLoaded)
            {
                if (currentStage == CrossbowStage.CrossbowFollowThrough || currentStage == CrossbowStage.None)
                {
                    aimDwellElapsedSeconds = 0f;
                    return true;
                }

                return false;
            }

            if (currentStage == CrossbowStage.CrossbowCock || currentStage == CrossbowStage.CrossbowLoad)
            {
                return false;
            }

            if (currentStage != CrossbowStage.CrossbowAim && currentStage != CrossbowStage.CrossbowFire)
            {
                ActionHandle aimHandle = weaponHost.IssuePhaseFourActionHandle();
                if (!TryStartAim(aimHandle))
                {
                    return true;
                }

                aimDwellElapsedSeconds = 0f;
                return false;
            }

            if (currentStage == CrossbowStage.CrossbowAim)
            {
                if (Vector3.Angle(transform.forward, Vector3.ProjectOnPlane(delta, Vector3.up)) > 7f)
                {
                    aimDwellElapsedSeconds = 0f;
                    return false;
                }
                aimDwellElapsedSeconds += Time.deltaTime;
                if (aimDwellElapsedSeconds >= 0.45f)
                {
                    ActionHandle fireHandle = weaponHost.IssuePhaseFourActionHandle();
                    TryStartFire(fireHandle);
                }

                return false;
            }

            return false;
        }
    }
}
