using System;
using UnityEngine;

namespace GameArchitecture
{
    /// <summary>Phase 4 专用动画层名称常量表。</summary>
    public static class EnemyPhaseFourLayerNames
    {
        public const string PitchforkUpper = "P4_Pitchfork_Upper";
        public const string PitchforkFullBody = "P4_Pitchfork_FullBody";
        public const string AxeUpper = "P4_Axe_Upper";
        public const string AxeFullBody = "P4_Axe_FullBody";
        public const string CrossbowUpper = "P4_Crossbow_Upper";
        public const string CrossbowFullBody = "P4_Crossbow_FullBody";
        public const string PlagaChe2FullBody = "P4_Plaga_Che2_FullBody";
        public const string PlagaChe3FullBody = "P4_Plaga_Che3_FullBody";
    }

    /// <summary>致死伤害来源类别，用于仲裁爆虫变异与终局死亡。</summary>
    public enum EnemyLethalDamageSourceKind
    {
        Standard = 0,
        Headshot = 1,
        KnifeExecution = 2,
        QteFinisher = 3,
        Explosive = 4,
        Flashbang = 5
    }

    /// <summary>Phase 4 专用动画层逐帧遥测只读快照。</summary>
    public readonly struct EnemyDedicatedLayerTelemetry
    {
        public readonly string LayerName;
        public readonly int LayerIndex;
        public readonly float LayerWeight;
        public readonly string CurrentStateFullPath;
        public readonly string TargetStateFullPath;
        public readonly string ActiveClipName;
        public readonly float ActiveClipLength;
        public readonly float SourceClipTime;
        public readonly float EffectiveSpeed;
        public readonly bool InTransition;
        public readonly float TransitionDurationSeconds;
        public readonly float PlayablesOutputWeight;
        public readonly long ActionId;
        public readonly long RentalVersion;

        public EnemyDedicatedLayerTelemetry(
            string layerName,
            int layerIndex,
            float layerWeight,
            string currentStateFullPath,
            string targetStateFullPath,
            string activeClipName,
            float activeClipLength,
            float sourceClipTime,
            float effectiveSpeed,
            bool inTransition,
            float transitionDurationSeconds,
            float playablesOutputWeight,
            long actionId,
            long rentalVersion)
        {
            LayerName = layerName;
            LayerIndex = layerIndex;
            LayerWeight = layerWeight;
            CurrentStateFullPath = currentStateFullPath;
            TargetStateFullPath = targetStateFullPath;
            ActiveClipName = activeClipName;
            ActiveClipLength = activeClipLength;
            SourceClipTime = sourceClipTime;
            EffectiveSpeed = effectiveSpeed;
            InTransition = inTransition;
            TransitionDurationSeconds = transitionDurationSeconds;
            PlayablesOutputWeight = playablesOutputWeight;
            ActionId = actionId;
            RentalVersion = rentalVersion;
        }
    }

    /// <summary>Phase 4 动画标记消费记录，包含租用版本、动作编号与来源状态哈希。</summary>
    public readonly struct EnemyPhaseFourMarkerRecord
    {
        public readonly string MarkerName;
        public readonly float SourceTime;
        public readonly int StateHash;
        public readonly long ActionId;
        public readonly long RentalVersion;

        public EnemyPhaseFourMarkerRecord(
            string markerName,
            float sourceTime,
            int stateHash,
            long actionId,
            long rentalVersion)
        {
            MarkerName = markerName;
            SourceTime = sourceTime;
            StateHash = stateHash;
            ActionId = actionId;
            RentalVersion = rentalVersion;
        }
    }

    /// <summary>主包动画适配器对 DLC 敌人暴露的受控专用层操作契约。</summary>
    public interface IEnemyDedicatedAnimationChannel
    {
        bool ValidateDedicatedBinding(
            string layerName,
            string fullStatePath,
            string expectedClipName,
            out string failureReason);

        bool TryCrossFadeDedicatedStateInFixedTime(
            string layerName,
            string fullStatePath,
            string expectedClipName,
            float fixedTransitionSeconds,
            ActionHandle actionHandle,
            out string failureReason);

        bool TryFadeDedicatedLayerWeight(
            string layerName,
            float targetWeight,
            float fixedDurationSeconds,
            ActionHandle actionHandle,
            out string failureReason);

        bool TryReadDedicatedTelemetry(string layerName, out EnemyDedicatedLayerTelemetry telemetry);

        void ReleaseDedicatedLayer(string layerName, float fadeOutSeconds);

        bool IsControllerBaselineOnly();

        bool TrySetDedicatedFloatParameter(string parameterName, float value, out string failureReason);

        bool TryReadDedicatedFloatParameter(string parameterName, out float value);
    }

    /// <summary>致死伤害拦截契约，用于在常规死亡与歪脖复起之前仲裁爆虫变异。</summary>
    public interface IEnemyLethalMutationInterceptor
    {
        bool CanStartAcidSpit(float distance);
        // 宿主在追击切换动作后，用当前凭证补交本次租用已经显露的头部和弱点状态。
        void SyncRevealedHitboxes(ActionHandle current);
        bool BeginJawPair(int session);
        bool SampleJawPair(int session, AnimationClip clip, float time);
        void EndJawPair(int session);

        bool TryInterceptLethalDamage(
            float incomingDamage,
            EnemyLethalDamageSourceKind sourceKind,
            bool isStanding,
            bool isDownFaceUp,
            long rentalVersion,
            out bool suppressDismemberment);
    }

    /// <summary>武器显隐、挂点世界位姿采样与根位移拥有者查询窄契约。</summary>
    public interface IEnemyWeaponTransactionHost
    {
        /// <summary>当前获准受击动作的命中部位，供从属动画选片。</summary>
        HitboxType PhaseFourHitRegion { get; }
        /// <summary>获准反应的水平来源角度，右侧为正。无来源时按正面处理。</summary>
        float PhaseFourHitAngle { get; }
        bool PhaseFourHeavyHit { get; }

        bool TryReadAttachmentWorldPose(
            string socketName,
            out Vector3 worldPosition,
            out Quaternion worldRotation);

        bool TryCommitWeaponVisibility(string weaponSlotId, bool visible, ActionHandle handle);

        string ReadMotionOwnerName();

        ActionHandle IssuePhaseFourActionHandle();

        void InvalidatePhaseFourActionHandle();

        bool IsActionHandleValid(ActionHandle handle);

        bool TryCommitPlagaHeadState(bool hideHostHead, bool showNeckWound, ActionHandle handle);

        bool TrySetWeakPointHitboxActive(string weakPointRootName, bool active, ActionHandle handle);

        bool TryCommitPlagaSurvivalHealth(float mutatedHealth, ActionHandle handle);

        void RequestPhaseFourTerminalDeath(EnemyLethalDamageSourceKind sourceKind, ActionHandle handle);

        void NotifyPlagaMutationActive(bool active);

        bool IsHostInProtectedAction();

        bool TryReadTargetWorldPosition(out Vector3 targetPosition);

        bool TryReserveRangedCombatSlot();

        void ReleaseRangedCombatSlot();

        bool TryRequestRangedMoveDestination(Vector3 worldDestination, float stopDistance);

        void StopRangedMove();

        void RequestRangedFaceTarget(Vector3 worldTarget);

        bool TryCommitPhaseFourMeleeHit(float damage, Vector3 attackOrigin, float reachMeters, ActionHandle handle);

        bool TryCommitMovingWhip(long lease, float damage, Vector3[] start, Vector3[] end, float interval);

        // 鞭条按源帧分段提交，两组世界坐标仅在本次调用内有效。
        bool TryCommitPhaseFourWhipHit(ActionHandle handle, float damage, Vector3[] start, Vector3[] end,
            float startFraction, float endFraction, float deltaTime, bool canParry);

        bool TryCommitPhaseFourJawHit(ActionHandle handle, float damage, Vector3[] start, Vector3[] end,
            float startFraction, float endFraction, float deltaTime);
    }

    /// <summary>Phase 4 独立闪光弹拦截契约：用于已展开爆虫触发畏光一击必杀。</summary>
    public interface IEnemyPhaseFourFlashInterceptor
    {
        bool TryInterceptFlashbangHit(float blindDurationSeconds, bool hasDirectLineOfSight, long rentalVersion);
    }

    /// <summary>Phase 4 独立模块统一生命周期参与者契约（零自驱 Update，由宿主驱动与统一复位）。</summary>
    public interface IEnemyPhaseFourLifecycleParticipant
    {
        string ParticipantId { get; }

        void BindHostChannel(
            IEnemyDedicatedAnimationChannel animationChannel,
            IEnemyWeaponTransactionHost weaponHost);

        void TickPhaseFour(float deltaTime, float simulationTime, long rentalVersion, bool isPaused);

        void LateTickPhaseFour(float deltaTime, float simulationTime, long rentalVersion, bool isPaused);

        void OnPhaseFourActionCanceled(ActionHandle canceledHandle);

        void OnPhaseFourHitInterrupted(long rentalVersion);

        void OnPhaseFourTerminalDeath(long rentalVersion);

        void OnPhaseFourResetForPool(long nextRentalVersion);
    }

    /// <summary>Phase Four 敌人专属近战动作的窄契约，由战斗宿主选择并启动。</summary>
    public interface IEnemyPhaseFourMeleeHost
    {
        bool IsPhaseFourMeleeAttackActive { get; }
        // 当前可招架动作从起手到接触标记的秒数，无提示时为零。
        float ParryContactSeconds { get; }
        bool TryStartPhaseFourMeleeAttack(float targetDistance, ActionHandle handle);
    }
}
