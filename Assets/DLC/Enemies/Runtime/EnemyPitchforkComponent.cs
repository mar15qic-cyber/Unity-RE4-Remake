using System;
using System.Collections.Generic;
using GameArchitecture;
using UnityEngine;

namespace DlcEnemies
{
    /// <summary>
    /// 草叉（wp5804）村民专属状态与双手握持驱动组件（归属 DLC.Enemies）。
    /// 严禁声明 Update/FixedUpdate/LateUpdate，完全由宿主通过 IEnemyPhaseFourLifecycleParticipant 驱动。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EnemyPitchforkComponent : MonoBehaviour, IEnemyPhaseFourLifecycleParticipant, IEnemyPhaseFourMeleeHost
    {
        public enum PitchforkStage
        {
            None = 0,
            PitchforkCarry = 1,
            PitchforkThrust = 2,
            PitchforkRecovery = 3
        }

        [Serializable]
        public struct PitchforkMarkerDefinition
        {
            public string markerName;
            public float sourceTimeSeconds;
        }

        [Header("草叉武器与骨骼绑定")]
        [Tooltip("草叉模型根节点（通常挂在右手武器骨 R_Wep 下）。")]
        [SerializeField] private Transform pitchforkRoot;
        [Tooltip("左手辅手在草叉叉柄上的目标握点。")]
        [SerializeField] private Transform offHandGripPoint;
        [Tooltip("草叉叉头前端点，用于记录近战轨迹。")]
        [SerializeField] private Transform tineTipPoint;
        [Tooltip("左臂上臂骨骼（缺省时自动按 L_UpperArm 解析）。")]
        [SerializeField] private Transform leftUpperArm;
        [Tooltip("左臂前臂骨骼（缺省时自动按 L_Forearm 解析）。")]
        [SerializeField] private Transform leftForearm;
        [Tooltip("左手腕骨骼（缺省时自动按 L_Hand 解析）。")]
        [SerializeField] private Transform leftHand;
        private Transform leftPalm;
        private Transform leftMiddleF1;
        private Transform leftMiddleF2;
        private Transform leftThumb2;

        [Header("专用状态与期望源片")]
        [SerializeField] private string carryStateFullPath = EnemyPhaseFourLayerNames.PitchforkUpper + ".PitchforkCarry";
        [SerializeField] private string carryClipName = "P4_Pitchfork_Carry";
        [SerializeField] private string thrustStateFullPath = EnemyPhaseFourLayerNames.PitchforkFullBody + ".PitchforkThrust";
        [SerializeField] private string thrustClipName = "P4_Pitchfork_Thrust";
        [SerializeField] private string thrustLargeStateFullPath = EnemyPhaseFourLayerNames.PitchforkFullBody + ".PitchforkThrustLarge";
        [SerializeField] private string thrustLargeClipName = "P4_Pitchfork_ThrustLarge";
        [SerializeField] private string recoveryStateFullPath = EnemyPhaseFourLayerNames.PitchforkFullBody + ".PitchforkRecovery";
        [SerializeField] private string recoveryClipName = "P4_Pitchfork_Recovery";

        [Header("固定交叉混合时长（秒）")]
        [SerializeField] private float naturalBlendSeconds = 0.15f;
        [SerializeField] private float hitInterruptBlendSeconds = 0.12f;

        [Header("局部 IK 残差修正")]
        [Range(0f, 1f)]
        [SerializeField] private float offHandIkResidualWeight = 1f;
        [SerializeField] private float ikWeightBlendSpeed = 12f;

        [Header("突刺阶段标记配置（秒）")]
        [SerializeField] private PitchforkMarkerDefinition[] thrustMarkers =
        {
            new PitchforkMarkerDefinition { markerName = "PitchforkHitWindowBegin", sourceTimeSeconds = 1.60f },
            new PitchforkMarkerDefinition { markerName = "PitchforkHitWindowEnd", sourceTimeSeconds = 2.40f },
            new PitchforkMarkerDefinition { markerName = "PitchforkRecoveryEnter", sourceTimeSeconds = 5.20f }
        };

        private IEnemyDedicatedAnimationChannel animationChannel;
        private IEnemyWeaponTransactionHost weaponHost;
        private PitchforkStage currentStage = PitchforkStage.None;
        private ActionHandle activeHandle;
        private string activeLayerName = string.Empty;
        private string activeStateFullPath = string.Empty;
        private int activeStateHash;
        private float activeClipDurationSeconds;
        private float previousSampleTimeSeconds;
        private float currentSampleTimeSeconds;
        private int nextMarkerIndex;
        private bool hitWindowOpen;
        private bool hitCommittedForAttack;
        private bool offHandGripEnabled = true;
        private float currentOffHandIkWeight;
        private float lastOffHandGripErrorMeters;
        private string lastConsumedMarkerName = string.Empty;
        private float lastConsumedMarkerTime = -1f;
        private string lastBusinessCommitResult = "None";
        private string lastValidationFailure = string.Empty;
        private readonly List<EnemyPhaseFourMarkerRecord> consumedMarkers = new List<EnemyPhaseFourMarkerRecord>(8);
        private bool bonesResolved;

        public string ParticipantId
        {
            get
            {
                return "Pitchfork_wp5804";
            }
        }

        public PitchforkStage CurrentStage
        {
            get
            {
                return currentStage;
            }
        }

        public bool HitWindowOpen
        {
            get
            {
                return hitWindowOpen;
            }
        }

        public float ParryContactSeconds
        {
            get
            {
                if (currentStage == PitchforkStage.PitchforkThrust && thrustMarkers != null)
                {
                    foreach (var marker in thrustMarkers)
                    {
                        if (marker.markerName == "PitchforkHitWindowBegin")
                        {
                            return marker.sourceTimeSeconds;
                        }
                    }
                }
                return 0f;
            }
        }

        public bool IsPhaseFourMeleeAttackActive
        {
            get
            {
                return currentStage == PitchforkStage.PitchforkThrust;
            }
        }

        public bool TryStartPhaseFourMeleeAttack(float targetDistance, ActionHandle handle)
        {
            bool largeVariant = targetDistance > 1.8f;
            bool started = TryStartThrust(handle, largeVariant);
            if (started)
            {
                hitCommittedForAttack = false;
            }

            return started;
        }

        public bool OffHandGripEnabled
        {
            get
            {
                return offHandGripEnabled;
            }
        }

        public float CurrentSampleTimeSeconds
        {
            get
            {
                return currentSampleTimeSeconds;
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

        public IReadOnlyList<EnemyPhaseFourMarkerRecord> ConsumedMarkers
        {
            get
            {
                return consumedMarkers;
            }
        }

        public void ConfigureEditorReferences(
            Transform pitchfork,
            Transform gripPoint,
            Transform tipPoint,
            Transform upperArm,
            Transform forearm,
            Transform hand)
        {
            pitchforkRoot = pitchfork;
            offHandGripPoint = gripPoint;
            tineTipPoint = tipPoint;
            leftUpperArm = upperArm;
            leftForearm = forearm;
            leftHand = hand;
            bonesResolved = upperArm != null && forearm != null && hand != null;
        }

        public void BindHostChannel(
            IEnemyDedicatedAnimationChannel channel,
            IEnemyWeaponTransactionHost host)
        {
            animationChannel = channel;
            weaponHost = host;
            ResolveLeftArmBonesIfNeeded();
        }

        public bool TryStartCarry(ActionHandle handle)
        {
            if (animationChannel == null)
            {
                lastValidationFailure = "缺少 IEnemyDedicatedAnimationChannel 宿主绑定。";
                return false;
            }

            string failure;
            if (!animationChannel.TryCrossFadeDedicatedStateInFixedTime(
                EnemyPhaseFourLayerNames.PitchforkUpper,
                carryStateFullPath,
                carryClipName,
                naturalBlendSeconds,
                handle,
                out failure))
            {
                lastValidationFailure = failure;
                return false;
            }

            if (currentStage == PitchforkStage.PitchforkThrust || currentStage == PitchforkStage.PitchforkRecovery)
            {
                animationChannel.ReleaseDedicatedLayer(EnemyPhaseFourLayerNames.PitchforkFullBody, naturalBlendSeconds);
            }

            currentStage = PitchforkStage.PitchforkCarry;
            activeHandle = handle;
            activeLayerName = EnemyPhaseFourLayerNames.PitchforkUpper;
            activeStateFullPath = carryStateFullPath;
            activeStateHash = Animator.StringToHash(carryStateFullPath);
            activeClipDurationSeconds = ReadLayerClipLength(EnemyPhaseFourLayerNames.PitchforkUpper, 12.033334f);
            previousSampleTimeSeconds = 0f;
            currentSampleTimeSeconds = 0f;
            nextMarkerIndex = 0;
            hitWindowOpen = false;
            offHandGripEnabled = true;
            lastValidationFailure = string.Empty;
            lastBusinessCommitResult = "EnterCarry";
            return true;
        }

        public bool TryStartThrust(ActionHandle handle, bool largeVariant)
        {
            if (animationChannel == null)
            {
                lastValidationFailure = "缺少 IEnemyDedicatedAnimationChannel 宿主绑定。";
                return false;
            }

            string targetState = thrustStateFullPath;
            string targetClip = thrustClipName;
            if (largeVariant)
            {
                targetState = thrustLargeStateFullPath;
                targetClip = thrustLargeClipName;
            }

            string failure;
            if (!animationChannel.TryCrossFadeDedicatedStateInFixedTime(
                EnemyPhaseFourLayerNames.PitchforkFullBody,
                targetState,
                targetClip,
                naturalBlendSeconds,
                handle,
                out failure))
            {
                lastValidationFailure = failure;
                return false;
            }

            currentStage = PitchforkStage.PitchforkThrust;
            activeHandle = handle;
            activeLayerName = EnemyPhaseFourLayerNames.PitchforkFullBody;
            activeStateFullPath = targetState;
            activeStateHash = Animator.StringToHash(targetState);
            activeClipDurationSeconds = ReadLayerClipLength(EnemyPhaseFourLayerNames.PitchforkFullBody, 6.45f);
            previousSampleTimeSeconds = 0f;
            currentSampleTimeSeconds = 0f;
            nextMarkerIndex = 0;
            hitWindowOpen = false;
            offHandGripEnabled = true;
            lastValidationFailure = string.Empty;
            lastBusinessCommitResult = "EnterThrust";
            return true;
        }

        public bool TryStartRecovery(ActionHandle handle)
        {
            if (animationChannel == null)
            {
                lastValidationFailure = "缺少 IEnemyDedicatedAnimationChannel 宿主绑定。";
                return false;
            }

            string failure;
            if (!animationChannel.TryCrossFadeDedicatedStateInFixedTime(
                EnemyPhaseFourLayerNames.PitchforkFullBody,
                recoveryStateFullPath,
                recoveryClipName,
                naturalBlendSeconds,
                handle,
                out failure))
            {
                lastValidationFailure = failure;
                return false;
            }

            currentStage = PitchforkStage.PitchforkRecovery;
            activeHandle = handle;
            activeLayerName = EnemyPhaseFourLayerNames.PitchforkFullBody;
            activeStateFullPath = recoveryStateFullPath;
            activeStateHash = Animator.StringToHash(recoveryStateFullPath);
            activeClipDurationSeconds = ReadLayerClipLength(EnemyPhaseFourLayerNames.PitchforkFullBody, 2.666667f);
            previousSampleTimeSeconds = 0f;
            currentSampleTimeSeconds = 0f;
            nextMarkerIndex = 0;
            hitWindowOpen = false;
            offHandGripEnabled = true;
            lastValidationFailure = string.Empty;
            lastBusinessCommitResult = "EnterRecovery";
            return true;
        }

        public void TickPhaseFour(float deltaTime, float simulationTime, long rentalVersion, bool isPaused)
        {
            lastConsumedMarkerName = string.Empty;
            lastConsumedMarkerTime = -1f;
            lastBusinessCommitResult = "None";

            if (isPaused || deltaTime <= 0f || currentStage == PitchforkStage.None)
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

            if (currentStage == PitchforkStage.PitchforkThrust)
            {
                ConsumeThrustMarkers(previousSampleTimeSeconds, currentSampleTimeSeconds, rentalVersion);

                if (hitWindowOpen && !hitCommittedForAttack && weaponHost != null)
                {
                    hitCommittedForAttack = weaponHost.TryCommitPhaseFourMeleeHit(18f, transform.position + transform.forward * 0.55f, 2.6f, activeHandle);
                }

                float completionTime = activeClipDurationSeconds - naturalBlendSeconds;
                if (completionTime > 0f && currentSampleTimeSeconds >= completionTime)
                {
                    ActionHandle nextHandle = activeHandle;
                    if (TryStartRecovery(nextHandle))
                    {
                        lastBusinessCommitResult = "NaturalRecoveryTransition";
                    }
                }
            }
            else if (currentStage == PitchforkStage.PitchforkRecovery)
            {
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

        public void LateTickPhaseFour(float deltaTime, float simulationTime, long rentalVersion, bool isPaused)
        {
            ResolveLeftArmBonesIfNeeded();
            if (leftHand == null || pitchforkRoot == null)
            {
                lastOffHandGripErrorMeters = 0f;
                return;
            }

            Vector3 palmCenter = ComputeLeftPalmCenter();
            Vector3 localPalm = pitchforkRoot.InverseTransformPoint(palmCenter);
            float radialError = Mathf.Sqrt(localPalm.x * localPalm.x + localPalm.y * localPalm.y);
            float shaftZ = Mathf.Clamp(localPalm.z, -0.35f, 1.05f);
            bool withinGripEnvelope = offHandGripEnabled
                && localPalm.z >= -0.35f
                && localPalm.z <= 1.05f
                && radialError <= 0.15f;

            if (offHandGripPoint != null)
            {
                offHandGripPoint.localPosition = new Vector3(0f, 0f, shaftZ);
            }

            Vector3 shaftTargetWorld = pitchforkRoot.TransformPoint(new Vector3(0f, 0f, shaftZ));

            if (!isPaused && deltaTime > 0f)
            {
                float targetWeight = 0f;
                if (withinGripEnvelope)
                {
                    targetWeight = offHandIkResidualWeight;
                }

                currentOffHandIkWeight = Mathf.MoveTowards(
                    currentOffHandIkWeight,
                    targetWeight,
                    ikWeightBlendSpeed * deltaTime);
            }

            if (currentOffHandIkWeight > 0.001f && withinGripEnvelope)
            {
                // 保留原片松手动作，靠近握持边界时平滑解除修正，避免手掌跳到叉杆上。
                float radialBlend = Mathf.InverseLerp(0.15f, 0.045f, radialError);
                float endBlend = Mathf.InverseLerp(-0.35f, -0.25f, localPalm.z);
                float tipBlend = Mathf.InverseLerp(1.05f, 0.95f, localPalm.z);
                float envelope = Mathf.SmoothStep(0f, 1f, Mathf.Min(radialBlend, Mathf.Min(endBlend, tipBlend)));
                ApplyTwoBonePalmResidualIk(shaftTargetWorld, currentOffHandIkWeight * envelope);
            }

            Vector3 finalPalmCenter = ComputeLeftPalmCenter();
            lastOffHandGripErrorMeters = Vector3.Distance(finalPalmCenter, shaftTargetWorld);
        }

        public void OnPhaseFourActionCanceled(ActionHandle canceledHandle)
        {
            if (canceledHandle.Valid && activeHandle.Valid && canceledHandle != activeHandle)
            {
                return;
            }

            hitWindowOpen = false;
            offHandGripEnabled = true;
            currentStage = PitchforkStage.None;
            activeHandle = default;
            if (animationChannel != null)
            {
                animationChannel.ReleaseDedicatedLayer(EnemyPhaseFourLayerNames.PitchforkFullBody, hitInterruptBlendSeconds);
                animationChannel.ReleaseDedicatedLayer(EnemyPhaseFourLayerNames.PitchforkUpper, hitInterruptBlendSeconds);
            }

            lastBusinessCommitResult = "ActionCanceled";
        }

        public void OnPhaseFourHitInterrupted(long rentalVersion)
        {
            hitWindowOpen = false;
            offHandGripEnabled = true;
            currentStage = PitchforkStage.None;
            activeHandle = default;
            if (animationChannel != null)
            {
                animationChannel.ReleaseDedicatedLayer(EnemyPhaseFourLayerNames.PitchforkFullBody, hitInterruptBlendSeconds);
                animationChannel.ReleaseDedicatedLayer(EnemyPhaseFourLayerNames.PitchforkUpper, hitInterruptBlendSeconds);
            }

            lastBusinessCommitResult = "HitInterrupted";
        }

        public void OnPhaseFourTerminalDeath(long rentalVersion)
        {
            hitWindowOpen = false;
            offHandGripEnabled = false;
            if (pitchforkRoot != null)
            {
                pitchforkRoot.gameObject.SetActive(false);
            }
            currentOffHandIkWeight = 0f;
            currentStage = PitchforkStage.None;
            activeHandle = default;
            if (animationChannel != null)
            {
                animationChannel.ReleaseDedicatedLayer(EnemyPhaseFourLayerNames.PitchforkFullBody, hitInterruptBlendSeconds);
                animationChannel.ReleaseDedicatedLayer(EnemyPhaseFourLayerNames.PitchforkUpper, hitInterruptBlendSeconds);
            }

            lastBusinessCommitResult = "TerminalDeath";
        }

        public void OnPhaseFourResetForPool(long nextRentalVersion)
        {
            if (pitchforkRoot != null)
            {
                pitchforkRoot.gameObject.SetActive(true);
            }
            currentStage = PitchforkStage.None;
            activeHandle = default;
            activeLayerName = string.Empty;
            activeStateFullPath = string.Empty;
            activeStateHash = 0;
            activeClipDurationSeconds = 0f;
            previousSampleTimeSeconds = 0f;
            currentSampleTimeSeconds = 0f;
            nextMarkerIndex = 0;
            hitWindowOpen = false;
            offHandGripEnabled = true;
            currentOffHandIkWeight = 0f;
            lastOffHandGripErrorMeters = 0f;
            lastConsumedMarkerName = string.Empty;
            lastConsumedMarkerTime = -1f;
            lastBusinessCommitResult = "PoolReset";
            lastValidationFailure = string.Empty;
            consumedMarkers.Clear();
            if (animationChannel != null)
            {
                animationChannel.ReleaseDedicatedLayer(EnemyPhaseFourLayerNames.PitchforkFullBody, hitInterruptBlendSeconds);
                animationChannel.ReleaseDedicatedLayer(EnemyPhaseFourLayerNames.PitchforkUpper, hitInterruptBlendSeconds);
            }
        }

        /// <summary>供测试或慢帧测试直接校验：按源时间顺序一次性消费跨越的所有标记。</summary>
        public int ConsumeMarkersBetween(float previousTime, float currentTime, long rentalVersion)
        {
            return ConsumeThrustMarkers(previousTime, currentTime, rentalVersion);
        }

        private int ConsumeThrustMarkers(float previousTime, float currentTime, long rentalVersion)
        {
            if (thrustMarkers == null || thrustMarkers.Length == 0 || currentTime < previousTime)
            {
                return 0;
            }

            int consumedCount = 0;
            while (nextMarkerIndex < thrustMarkers.Length)
            {
                PitchforkMarkerDefinition marker = thrustMarkers[nextMarkerIndex];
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
                    ApplyMarkerBusinessEffect(marker.markerName);
                    consumedCount++;
                }

                nextMarkerIndex++;
            }

            return consumedCount;
        }

        private void ApplyMarkerBusinessEffect(string markerName)
        {
            if (string.Equals(markerName, "PitchforkHitWindowBegin", StringComparison.Ordinal))
            {
                hitWindowOpen = true;
                lastBusinessCommitResult = "HitWindowOpened";
            }
            else if (string.Equals(markerName, "PitchforkHitWindowEnd", StringComparison.Ordinal))
            {
                hitWindowOpen = false;
                lastBusinessCommitResult = "HitWindowClosed";
            }
            else if (string.Equals(markerName, "PitchforkRecoveryEnter", StringComparison.Ordinal))
            {
                hitWindowOpen = false;
                lastBusinessCommitResult = "MarkerRecoveryPhase";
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

        private void ResolveLeftArmBonesIfNeeded()
        {
            if (bonesResolved && leftUpperArm != null && leftForearm != null && leftHand != null
                && leftMiddleF1 != null && leftMiddleF2 != null && leftThumb2 != null)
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

                if (leftUpperArm == null && string.Equals(candidate.name, "L_UpperArm", StringComparison.Ordinal))
                {
                    leftUpperArm = candidate;
                }
                else if (leftForearm == null && string.Equals(candidate.name, "L_Forearm", StringComparison.Ordinal))
                {
                    leftForearm = candidate;
                }
                else if (leftHand == null && string.Equals(candidate.name, "L_Hand", StringComparison.Ordinal))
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

            bonesResolved = leftUpperArm != null && leftForearm != null && leftHand != null;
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

        private void ApplyTwoBonePalmResidualIk(Vector3 shaftTargetWorld, float weight)
        {
            if (leftUpperArm == null || leftForearm == null || leftHand == null)
            {
                return;
            }

            Vector3 palmBefore = ComputeLeftPalmCenter();
            Vector3 targetPos = Vector3.Lerp(palmBefore, shaftTargetWorld, weight);

            Vector3 upperPos = leftUpperArm.position;
            Vector3 forePos = leftForearm.position;
            float a = Vector3.Distance(upperPos, forePos);
            float b = Vector3.Distance(forePos, palmBefore);
            if (a <= 0.001f || b <= 0.001f)
            {
                return;
            }

            float minReach = Mathf.Abs(a - b) + 0.001f;
            float maxReach = a + b - 0.001f;
            float currentReach = Vector3.Distance(upperPos, palmBefore);
            float targetReach = Mathf.Clamp(Vector3.Distance(upperPos, targetPos), minReach, maxReach);

            // 第一步：按余弦定理绕自然屈肘轴微调前臂旋转，使上臂到掌心的臂展长度匹配目标距离。
            float cosCurrent = Mathf.Clamp((a * a + b * b - currentReach * currentReach) / (2f * a * b), -1f, 1f);
            float cosTarget = Mathf.Clamp((a * a + b * b - targetReach * targetReach) / (2f * a * b), -1f, 1f);
            float angleCurrent = Mathf.Acos(cosCurrent) * Mathf.Rad2Deg;
            float angleTarget = Mathf.Acos(cosTarget) * Mathf.Rad2Deg;
            // 余弦定理求得肘内角，沿上臂叉乘前臂的轴旋转时取补角的增量。
            float deltaElbowDegrees = angleCurrent - angleTarget;

            Vector3 upperDir = forePos - upperPos;
            Vector3 foreDir = palmBefore - forePos;
            Vector3 bendAxis = Vector3.Cross(upperDir, foreDir);
            if (bendAxis.sqrMagnitude > 0.000001f && Mathf.Abs(deltaElbowDegrees) > 0.01f)
            {
                bendAxis.Normalize();
                leftForearm.rotation = Quaternion.AngleAxis(deltaElbowDegrees, bendAxis) * leftForearm.rotation;
            }

            // 第二步：读取更新后的掌心位置，仅微调上臂旋转使掌心精准贴合叉柄（保留原版手腕和手指握姿）。
            Vector3 palmAfterElbow = ComputeLeftPalmCenter();
            Vector3 armVecAfter = palmAfterElbow - upperPos;
            Vector3 desiredArmVec = targetPos - upperPos;
            if (armVecAfter.sqrMagnitude > 0.00001f && desiredArmVec.sqrMagnitude > 0.00001f)
            {
                Quaternion aimDelta = Quaternion.FromToRotation(armVecAfter.normalized, desiredArmVec.normalized);
                leftUpperArm.rotation = aimDelta * leftUpperArm.rotation;
            }
        }
    }
}
