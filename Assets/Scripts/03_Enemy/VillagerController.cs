using System;
using System.Collections;
using System.Collections.Generic;
using BehaviorDesigner.Runtime;
using Pathfinding;
using UnityEngine;

/// <summary>
/// 敌人单体外壳与兼容入口：负责在每帧将采样数据交由生命、感知、战斗、动作、动画及局部运动等子模块决策，
/// 并由 CharacterMotionExecutor 凭授权统一提交根对象位姿。
/// </summary>
[RequireComponent(typeof(PathAgent))]
[RequireComponent(typeof(Animator))]
public partial class VillagerController : MonoBehaviour, IDamageable
{
    // 门洞通行必须是独立的短生命周期流程，不能仅靠“是否正在穿门”
    // 一个布尔值与普通追击互相猜测。三号屋上楼入口仍使用同一阶段名，
    // 但由其专用路线负责目标点与楼梯交接。
    private enum PursuitIngressPhase
    {
        None,
        Approach,
        WaitingForPassage,
        Crossing,
        ClearingEntrance
    }

    private const float attackRangeEpsilon = 0.02f;
    private DoorController hasRegisterDoorway;
    private GameArchitecture.TraversalToken doorwayTraversalToken;
    internal DoorController CurrentDoorway => pursuitIngressDoor;
    internal int DoorwaySourceSide => pursuitIngressSourceSide;
    internal bool DoorwayTraverseMiddle => pursuitIngressCrossing;
    internal HouseThreeTraversalGeometry CurrentStairTraversal => door03TraversalRoute;

    private static readonly int HashMoveSpeed = Animator.StringToHash("MoveSpeed");
    private static readonly int HashLocomotionPlaybackRate = Animator.StringToHash("LocomotionPlaybackRate");
    private bool hasLocomotionPlaybackRate
    {
        get
        {
            if (animationPresenter != null)
            {
                return animationPresenter.ReadHasLocomotionPlaybackRate;
            }
            else
            {
                return default;
            }
        }
    }

    private float locomotionPlaybackRate
    {
        get
        {
            if (animationPresenter != null)
            {
                return animationPresenter.ReadLocomotionPlaybackRate;
            }
            else
            {
                return default;
            }
        }
    }

    private static readonly int HashMoveX = Animator.StringToHash("MoveX");
    private static readonly int HashMoveY = Animator.StringToHash("MoveY");
    private static readonly int HashWALK = Animator.StringToHash("WALK");
    private static readonly int HashHealthRatio = Animator.StringToHash("HealthRatio");
    private static readonly int HashSearchMode = Animator.StringToHash("SearchMode");
    private static readonly int HashIdleBlend = Animator.StringToHash("IdleBlend");
    private static readonly int HashTurnDir = Animator.StringToHash("TurnDir");
    private static readonly int HashAttackIndex = Animator.StringToHash("AttackIndex");
    private static readonly int HashCrawlIdleState = Animator.StringToHash("CrawlIdle");
    private static readonly int HashCrawlIdlePath = Animator.StringToHash("Base Layer.Crawl.CrawlIdle");
    private static readonly int HashCrawlSubStatePath = Animator.StringToHash("Crawl.CrawlIdle");
    private static readonly int HashHitDir = Animator.StringToHash("HitDir");
    private static readonly int HashStaggerDirection = Animator.StringToHash("StaggerDirection");
    private static readonly int HashStaggerLevel = Animator.StringToHash("StaggerLevel");
    private static readonly int HashIsCrawl = Animator.StringToHash("IsCrawl");
    private static readonly int HashCanTripOver = Animator.StringToHash("CanTripOver");
    private static readonly int HashATK = Animator.StringToHash("ATK");
    private static readonly int HashHIT = Animator.StringToHash("HIT");
    private static readonly int HashDIE = Animator.StringToHash("DIE");
    private static readonly int HashHitTrigger = Animator.StringToHash("HitTrigger");
    private static readonly int HashHitDiagnostic = Animator.StringToHash("HIT");
    private static readonly int HashStaggerTrigger = Animator.StringToHash("StaggerTrigger");
    private static readonly int HashAttack01State = Animator.StringToHash("Attack01");
    private static readonly int HashAttack02State = Animator.StringToHash("Attack02");
    private static readonly int HashAttack03State = Animator.StringToHash("Attack03");
    [Header("属性")]
    public float maxHealth = 50f;
    public float currentHealth
    {
        get
        {
            if (healthModule != null)
            {
                return healthModule.CurrentHealth;
            }
            else
            {
                return 0f;
            }
        }
    }

    public float attackDamage = 10f;
    public float attackCooldown = 2f;
    public float chaseSpeed = EnemyContext.StandingChaseMoveParameter;
    public float patrolSpeed = 0.35f;
    [Header("架构模块引用")]
    [UnityEngine.Serialization.FormerlySerializedAs("生命模块")]
    [UnityEngine.InspectorName("生命模块")]
    public CharacterHealthModule healthModule;
    [UnityEngine.Serialization.FormerlySerializedAs("战斗模块")]
    [UnityEngine.InspectorName("战斗模块")]
    public EnemyCombatModule combatModule;
    [UnityEngine.Serialization.FormerlySerializedAs("感知模块")]
    [UnityEngine.InspectorName("感知模块")]
    public EnemyPerceptionModule perceptionModule;
    [UnityEngine.Serialization.FormerlySerializedAs("动作协调")]
    [UnityEngine.InspectorName("动作协调")]
    public EnemyActionCoordinator actionCoordinator;
    [UnityEngine.Serialization.FormerlySerializedAs("动画表现")]
    [UnityEngine.InspectorName("动画表现")]
    public EnemyAnimationAdapter animationPresenter;
    [UnityEngine.Serialization.FormerlySerializedAs("运动执行")]
    [UnityEngine.InspectorName("运动执行")]
    public CharacterMotionExecutor motionExecutor;

    private VillagerBellWithdrawalModule bellWithdrawalModule;

    private VillagerBellWithdrawalModule BellWithdrawalModule
    {
        get
        {
            if (bellWithdrawalModule == null)
            {
                bellWithdrawalModule = new VillagerBellWithdrawalModule(this);
            }

            return bellWithdrawalModule;
        }
    }

    internal static float HorizontalDistanceForModule(Vector3 a, Vector3 b) => HorizontalDistance(a, b);
    internal bool IsBellLookReady => BellWithdrawalModule.IsBellLookReady;
    internal void BeginBellWithdrawal(Vector3 destination, VillageSoundscape cover, DoorController[] doors)
        => BellWithdrawalModule.BeginBellWithdrawal(destination, cover, doors);

    internal void ResumeAfterQTE(bool needsGroundRecovery)
    {
        if (IsDead || IsQTEControlled)
        {
            return;
        }

        combatModule.EndAttack();
        if (!needsGroundRecovery && combatModule.HasUnfinishedStandingHit)
        {
            combatModule.MaintainPairedSurvivorStaggerState(true);
            return;
        }

        if (needsGroundRecovery && combatModule.TryBeginPairedGroundRecovery())
        {
            return;
        }

        if (BellWithdrawalModule.IsWithdrawing)
        {
            BellWithdrawalModule.TryStartBellRoute();
            return;
        }

        if (Agent != null)
        {
            Agent.ResetPath();
            Agent.InvalidatePursuitResolutionCache();
        }

        if (EnemyAIManager.HasInstance)
        {
            EnemyAIManager.Instance.InvalidatePursuitDestination(this);
        }

        actionCoordinator.ResumeAfterStandUp();
    }
    [Header("任务分类")]
    public MissionEnemyType missionEnemyType = MissionEnemyType.Ganado;
    /// <summary>是否暗杀展示待机。仅用于入村刺杀镜头展示。启用后保持待机，不参与行为树、追击和任务敌人统计。</summary>
    [Header("展示模式")]
    [Tooltip("仅用于入村刺杀镜头展示。启用后保持待机，不参与行为树、追击和任务敌人统计。")]
    public bool assassinationShowcaseIdle;
    [Header("攻击判定")]
    [Min(0f)]
    public float attackContactPadding = 0.05f;
    [Min(0.1f)]
    public float attackStartRange = 1.2f;
    [Min(0.1f)]
    public float attackHitRange = 1.25f;
    [Min(0.1f)]
    public float combatHoldExitRange = 1.6f;
    [Range(10f, 180f)]
    public float attackHitAngle = 100f;
    [Range(10f, 180f)]
    public float crawlAttackStartAngle = 145f;
    /// <summary>站立攻击后备命中归一化时间。</summary>
    [Range(0.05f, 0.95f)]
    public float standingAttackFallbackHitNormalizedTime = 0.55f;
    [Header("小刀弹反")]
    public bool enableKnifeParry = true;
    [Header("小刀接触停顿")]
    [UnityEngine.Serialization.FormerlySerializedAs("小刀局部停顿")]
    [UnityEngine.InspectorName("小刀局部停顿")]
    public KnifeHitStop knifeLocalHitStop;
    [Header("近战路径约束")]
    [Min(0.1f)]
    public float standingCombatVerticalTolerance = 0.75f;
    [Min(0.1f)]
    public float crawlCombatVerticalTolerance = 0.55f;
    [Min(0.1f)]
    public float directApproachStoppingDistance = 0.9f;
    [Range(1f, 89f)]
    public float stableAttackSurfaceSlope = 28f;
    [Header("电锯误伤")]
    public bool enableChainsawFriendlyFire = true;
    [Min(0.1f)]
    public float chainsawFriendlyFireRange = 1.85f;
    [Range(10f, 180f)]
    public float chainsawFriendlyFireAngle = 125f;
    [Min(0f)]
    public float chainsawFriendlyFireDamageMultiplier = 0.8f;
    /// <summary>电锯友伤最多命中目标数。</summary>
    [Min(0)]
    public int chainsawFriendlyFireMaxTargets = 3;
    [Min(0f)]
    public float chainsawFriendlyFireHeightTolerance = 1.45f;
    [Min(0f)]
    public float deadChainsawDangerDuration = 2f;
    [Min(0.1f)]
    public float deadChainsawDangerRadius = 1.25f;
    [Min(0.05f)]
    public float deadChainsawDamageInterval = 0.35f;
    [Min(0f)]
    public float deadChainsawDamageMultiplier = 0.45f;
    [Header("敌人误伤")]
    public bool enableEnemyFriendlyFire = true;
    [Min(0.1f)]
    public float enemyFriendlyFireRange = 1.25f;
    [Range(10f, 180f)]
    public float enemyFriendlyFireAngle = 85f;
    [Min(0f)]
    public float enemyFriendlyFireDamageMultiplier = 0.35f;
    /// <summary>单次敌人友伤最多命中的目标数。</summary>
    [Min(0)]
    public int enemyFriendlyFireMaxTargets = 1;
    [Min(0f)]
    public float enemyFriendlyFireHeightTolerance = 1.1f;
    [Header("动画配置")]
    [Min(1)]
    public int standingAttackAnimationCount = 3;
    public bool supportsCrawl = true;
    public bool supportsTripOver = true;
    [Header("巡逻")]
    public float patrolRadius = 10f;
    [Min(0.1f)]
    public float stationaryPatrolMinDuration = 1.5f;
    [Min(0.1f)]
    public float stationaryPatrolMaxDuration = 3f;
    [Range(0f, 180f)]
    public float stationaryPatrolMaxTurnAngle = 75f;
    [Min(1f)]
    public float stationaryPatrolTurnSpeed = 55f;
    [Header("语音")]
    [Tooltip("敌人语音配置资产")]
    public ZombieAudioProfile voiceProfile;
    /// <summary>语音播放最小间隔（秒），防止多个敌人同时持续播放。</summary>
    [Tooltip("语音播放最小间隔（秒），防止多个敌人同时持续播放")]
    public float voiceMinInterval = 1.5f;
    [Header("根运动")]
    public bool useRootMotion = true;
    [Header("地面贴合")]
    [Min(0.1f)]
    public float groundProbeHeight = 0.6f;
    [Min(0.1f)]
    public float groundProbeDistance = 2f;
    public float groundOffset;
    [Min(0.05f)]
    public float maximumGroundStepUp = 0.45f;
    [Min(0.05f)]
    public float maximumGroundDrop = 0.8f;
    [Range(1f, 89f)]
    public float maximumGroundSlope = 50f;
    [Min(0.001f)]
    public float movementCollisionSkin = 0.03f;
    /// <summary>楼梯视觉表现步进高度。导航斜桥没有命中真实踏面时，按此高度离散贴合台阶，避免沿斜面滑行。</summary>
    [Tooltip("导航斜桥没有命中真实踏面时，按此高度离散贴合台阶，避免沿斜面滑行")]
    [Min(0.05f)]
    public float stairVisualStepHeight = 0.18f;
    [Header("局部避障")]
    public bool enableLocalAvoidance = true;
    [Min(0.1f)]
    public float enemyAvoidanceRadius = 1.1f;
    [Min(0f)]
    public float enemyAvoidanceStrength = 1.25f;
    [Min(0f)]
    public float enemyAvoidanceSideBias = 0.35f;
    /// <summary>敌人避障侧边保持持续时间。</summary>
    [Min(0.1f)]
    public float enemyAvoidanceSideHoldDuration = 0.8f;
    [Range(0f, 0.45f)]
    public float enemyAvoidanceMaximumWeight = 0.32f;
    [Range(5f, 60f)]
    public float enemyAvoidanceMaximumAngle = 32f;
    [Min(0.1f)]
    public float blockedRepathDelay = 0.65f;
    [Min(0.1f)]
    public float blockedRepathInterval = 0.8f;
    [Min(0.01f)]
    public float overlapRecoveryDistance = 0.08f;
    [Header("追击停滞恢复")]
    [Min(0.2f)]
    public float chaseProgressTimeout = 1f;
    [Min(0.01f)]
    public float chaseProgressDistance = 0.06f;
    [Min(0.1f)]
    public float chaseRecoveryInterval = 0.65f;
    /// <summary>行为树在路径失败状态下重新解析可达追击点的间隔。</summary>
    [Tooltip("行为树在路径失败状态下重新解析可达追击点的间隔。")]
    [Min(0.2f)]
    public float chasePathRecoveryInterval = 0.75f;
    /// <summary>路径抵达点距里昂超过此值时，不能视为已完成追击。</summary>
    [Header("追击终点校验")]
    [Tooltip("路径抵达点距里昂超过此值时，不能视为已完成追击。")]
    [Min(0.1f)]
    public float incompletePursuitArrivalDistance = 1.7f;
    /// <summary>未完成追击时的重算间隔，避免每帧提交相同路径。</summary>
    [Tooltip("未完成追击时的重算间隔，避免每帧提交相同路径。")]
    [Min(0.2f)]
    public float incompletePursuitRepathInterval = 0.75f;
    [Header("行为设置")]
    public float sightRange = 30f;
    public float crawlDuration = 8f;
    [Min(0.1f)]
    public float crawlTurnSpeed = 7f;
    [Min(1f)]
    public float crawlDirectionTurnRate = 140f;
    public float actionSafetyTimeout = 4.5f;
    [Min(0f)]
    public float standUpStabilizationDuration = 0.18f;
    [Header("敌人开门")]
    public bool enableAIDoorOpening = true;
    [Min(0.1f)]
    public float doorOpenProbeDistance = 1.15f;
    [Min(0.1f)]
    public float doorOpenProbeRadius = 1.35f;
    [Range(1f, 180f)]
    public float doorOpenProbeAngle = 115f;
    [Min(0.05f)]
    public float doorOpenProbeInterval = 0.35f;
    /// <summary>队首越过门洞平面后，至少离开此深度才释放下一名敌人。</summary>
    [Header("门洞通行")]
    [Tooltip("队首越过门洞平面后，至少离开此深度才释放下一名敌人。")]
    [Min(0.2f)]
    public float pursuitIngressReleaseDepth = 0.42f;
    [Header("感知与警觉")]
    [Range(30f, 180f)]
    public float sightAngle = 110f;
    [Min(0.1f)]
    public float closeAwarenessRange = 1.25f;
    [Min(0.1f)]
    public float awarenessBuildDuration = 0.8f;
    [Min(0.1f)]
    public float awarenessDecayDuration = 1.5f;
    [Min(0f)]
    public float awarenessMemoryDuration = 5f;
    [Range(0f, 1f)]
    public float gunshotAwareness = 0.45f;
    [Min(0.1f)]
    public float investigationSearchDuration = 3f;
    [Min(0.1f)]
    public float investigationArrivalDistance = 0.8f;
    [Min(0.1f)]
    public float alertTurnSpeed = 4f;
    [Header("战斗锁定")]
    [Min(1f)]
    public float chaseDisengageRange = 35f;
    [Min(0f)]
    public float disengageConfirmationDuration = 0.6f;
    [Header("追击过渡")]
    [Range(0f, 1f)]
    public float chaseStartMoveSpeed = 0.3f;
    [Min(0.1f)]
    public float chaseAccelerationDuration = 1.4f;
    [Min(0.1f)]
    public float movementBlendSpeed = 4f;
    [Min(0f)]
    public float staggerRecoveryMovementDelay = 0.1f;
    /// <summary>硬直恢复加速度持续时间。</summary>
    [Min(0.1f)]
    public float staggerRecoveryAccelerationDuration = 0.35f;
    [Min(0f)]
    public float movementDirectionBlendTime = .1f;
    private int standingFacingWriteFrame = -1;
    /// <summary>是否站立直接追击用于帧。</summary>
    private bool standingDirectPursuitForFrame;
    [Min(1f)]
    public float standingDirectionTurnRate = 300f;
    [Range(0f, 20f)]
    public float standingDirectionDeadZone = 4f;
    [Min(1f)]
    public float localAvoidanceTurnRate = 480f;
    /// <summary>移动朝向停止角度。最终移动方向与身体前方超过该角度时降低平移速度，优先完成转身。</summary>
    [Tooltip("最终移动方向与身体前方超过该角度时降低平移速度，优先完成转身。")]
    [Range(5f, 89f)]
    public float movementFacingStopAngle = 35f;
    /// <summary>最终移动方向与身体前方进入该角度内后恢复完整追击速度。</summary>
    [Tooltip("最终移动方向与身体前方进入该角度内后恢复完整追击速度。")]
    [Range(0f, 89f)]
    public float movementFacingFullSpeedAngle = 20f;
    /// <summary>进入该距离后优先直接追击玩家，不再停在战术环绕点等待。</summary>
    [Tooltip("进入该距离后优先直接追击玩家，不再停在战术环绕点等待")]
    [Min(1f)]
    public float closeDirectPursuitRange = 8f;
    /// <summary>实际移动速度响应。真实水平速度的平滑响应速度，避免单帧碰撞变化直接传入脚步动画。</summary>
    [Header("移动动画同步")]
    [Tooltip("真实水平速度的平滑响应速度，避免单帧碰撞变化直接传入脚步动画。")]
    [Min(1f)]
    public float actualMovementSpeedResponse = 12f;
    /// <summary>移动动画起始宽限持续时间。开始移动后的短暂预启动时间，避免首帧已有位移但脚步仍停在待机。</summary>
    [Tooltip("开始移动后的短暂预启动时间，避免首帧已有位移但脚步仍停在待机。")]
    [Min(0f)]
    public float movementAnimationStartGraceDuration = 0.12f;
    /// <summary>低于该真实速度时视为没有产生有效位移，脚步会平滑停止。</summary>
    [Tooltip("低于该真实速度时视为没有产生有效位移，脚步会平滑停止。")]
    [Min(0f)]
    public float locomotionStopSpeed = 0.03f;
    /// <summary>移动行为停止确认持续时间。真实位移持续不足达到该时间后才停止脚步，避免碰撞隔帧造成动画反复启停。</summary>
    [Tooltip("真实位移持续不足达到该时间后才停止脚步，避免碰撞隔帧造成动画反复启停。")]
    [Min(0.05f)]
    public float locomotionStopConfirmationDuration = 0.22f;
    /// <summary>停止后必须持续产生有效位移达到该时间，才重新进入走路动画。</summary>
    [Tooltip("停止后必须持续产生有效位移达到该时间，才重新进入走路动画。")]
    [Min(0.05f)]
    public float locomotionStartConfirmationDuration = 0.12f;
    /// <summary>移动行为重新开始速度。已停止的脚步重新启动所需的真实水平速度，必须高于停止阈值形成迟滞。</summary>
    [Tooltip("已停止的脚步重新启动所需的真实水平速度，必须高于停止阈值形成迟滞。")]
    [Min(0f)]
    public float locomotionRestartSpeed = 0.08f;
    /// <summary>是否使用站立动画速度用于路径。站立追击是否使用动画根位移采样决定代码推进速度。关闭后始终使用寻路速度，避免动画、碰撞与位移互相等待。</summary>
    [Tooltip("站立追击是否使用动画根位移采样决定代码推进速度。关闭后始终使用寻路速度，避免动画、碰撞与位移互相等待。")]
    public bool useStandingAnimationSpeedForPath;
    internal bool UsesNativeStandingStride => useStandingAnimationSpeedForPath && anim != null && !anim.isHuman;
    internal float NativeGaitDistanceToStop
    {
        get
        {
            if (IsCrowdBypassing)
            {
                return HorizontalDistance(transform.position, localAvoidanceModule.CrowdBypassDestination);
            }

            float remaining = float.PositiveInfinity;
            if (agent != null && agent.hasPath)
            {
                remaining = Mathf.Max(0f, agent.remainingDistance - Mathf.Min(0.35f, agent.waypointReachedRadius));
            }
            if (standingDirectPursuitForFrame && CurrentState == VillagerState.Chase)
            {
                remaining = Mathf.Min(remaining, Mathf.Max(0f, PlayerDistance - combatModule.StandingApproachRange));
            }
            return remaining;
        }
    }

    /// <summary>只读查询是否采用持械原版体术姿态（转发自战斗模块，供动画适配器避免直接依赖战斗组件）。</summary>
    internal bool UsesArmedNativeBodyTechnique
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.UsesArmedNativeBodyTechnique;
            }

            return false;
        }
    }

    /// <summary>只读查询站立近战接敌距离阈值（转发自战斗模块，供步态适配器使用）。</summary>
    internal float StandingApproachRange
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.StandingApproachRange;
            }

            return 0f;
        }
    }

    /// <summary>只读查询当前是否处于原版战斗轨道控制中（转发自战斗模块，供复活步态适配器使用）。</summary>
    internal bool IsNativeCombatActive
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.NativeCombatActive;
            }

            return false;
        }
    }

    /// <summary>向敌群调度器提供单敌只读战术能力视图，避免暴露具体战斗组件类型。</summary>
    internal IEnemyTacticalCombatView TacticalCombatView
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule;
            }

            return null;
        }
    }
    /// <summary>保持站立移动行为期间是否受阻。存在明确追击位移意图时保持行走动画，避免碰撞的短暂阻塞反复切换走路与待机。</summary>
    [Tooltip("存在明确追击位移意图时保持行走动画，避免碰撞的短暂阻塞反复切换走路与待机。")]
    public bool keepStandingLocomotionWhileBlocked = true;
    [Header("腿部破坏")]
    [Min(0f)]
    public float legCollapseDamage = 36f;
    [Min(0f)]
    public float permanentCrawlLegDamage = 54f;
    [Range(0.1f, 1f)]
    public float permanentCrawlHealthRatio = 0.55f;
    [Header("受击韧性")]
    [Min(0.1f)]
    public float staggerThreshold = 20f;
    [Min(0f)]
    public float hitReactionImmunity = 0.4f;
    [Min(0f)]
    public float poiseDecayDelay = 1.5f;
    [Min(0f)]
    public float poiseDecayPerSecond = 8f;
    [Header("枪械暴击硬直")]
    public bool enableCriticalStagger = true;
    [Range(0f, 1f)]
    public float headCriticalStaggerChance = 0.2f;
    [Range(0f, 1f)]
    public float bodyCriticalStaggerChance = 0.06f;
    [Min(0f)]
    public float criticalStaggerDamageFloor = 12f;
    [Min(0f)]
    public float criticalStaggerCooldown = 0.35f;
    public bool criticalStaggerOpensBodyTechnique = true;
    [Header("体术硬直窗口")]
    [Min(0.2f)]
    public float normalBodyTechniqueWindow = 1.35f;
    [Min(0.2f)]
    public float eliteBodyTechniqueWindow = 1.05f;
    /// <summary>是否使用电锯敌人命中韧性。</summary>
    [Header("电锯人受击抗性")]
    public bool useSawmanHitToughness = true;
    /// <summary>电锯敌人受击反应阈值倍率。</summary>
    [Min(1f)]
    public float sawmanHitReactionThresholdMultiplier = 1.5f;
    [Range(0f, 1f)]
    public float sawmanPoiseDamageMultiplier = 0.75f;
    /// <summary>电锯敌人头部暴击硬直概率倍率。</summary>
    [Range(0f, 1f)]
    public float sawmanHeadCriticalStaggerChanceMultiplier = 0.75f;
    /// <summary>电锯敌人身体暴击硬直概率倍率。</summary>
    [Range(0f, 1f)]
    public float sawmanBodyCriticalStaggerChanceMultiplier = 0.4f;
    /// <summary>电锯敌人暴击伤害楼层额外加成。</summary>
    [Min(0f)]
    public float sawmanCriticalDamageFloorBonus = 8f;
    [HideInInspector]
    public bool IsActive = true;
    /// <summary>是否启用移动诊断。开启后仅记录状态变化、关键函数进入退出及每0.2秒采样，关闭时无任何日志。</summary>
    [Header("移动诊断")]
    [Tooltip("开启后仅记录状态变化、关键函数进入退出及每0.2秒采样，关闭时无任何日志")]
    public bool enableMovementDiagnostic;
    [Header("时间轴测试身份")]
    [HideInInspector]
    public int diagnosticEnemyNumber;
    [HideInInspector]
    public int diagnosticWave;
    /// <summary>时间轴动画是否已初始化。</summary>
    private bool timelineAnimationInitialized;
    private int timelineBaseAnimation;
    private int timelineNextAnimation;
    private bool timelineAnimationTransition;
    /// <summary>局部避让、人群绕行与移动阻塞状态模块。</summary>
    private readonly VillagerLocalAvoidanceModule localAvoidanceModule = new VillagerLocalAvoidanceModule();
    /// <summary>只读暴露局部避让模块供同伴状态读取与边界验证。</summary>
    internal VillagerLocalAvoidanceModule LocalAvoidance
    {
        get { return localAvoidanceModule; }
    }
    /// <summary>同帧刷新追击目标的幂等缓存帧号，避免多处调用重复重算并覆盖目标。</summary>
    private int lastRefreshChaseFrame = -1;
    /// <summary>同帧刷新追击目标的缓存返回值。</summary>
    private bool lastRefreshChaseResult;
    /// <summary>外部状态切换后标记需要强制重算本帧追击目标。</summary>
    private bool chaseRefreshDirty;
    /// <summary>候场战术待命低频恐吓语音的个体冷却时刻。</summary>
    private float nextTacticalStandbyVoiceTime = -1f;
    /// <summary>全体候场低频恐吓语音的错峰门限，防止同秒多人齐吼。</summary>
    private static float nextGlobalTacticalStandbyVoiceTime;
    private bool hasDroppedLoot
    {
        get
        {
            if (actionCoordinator != null)
            {
                return actionCoordinator.ReadHasDroppedLoot;
            }
            else
            {
                return default;
            }
        }
    }

    // 只保护死亡执行流程的一次性提交；死亡事实由生命模块持有。
    private bool DeathExecuteHasBegin
    {
        get
        {
            if (actionCoordinator != null)
            {
                return actionCoordinator.ReadDeathExecuteHasBegin;
            }
            else
            {
                return default;
            }
        }
    }

    private bool pendingHit
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadPendingHit;
            }
            else
            {
                return default;
            }
        }
    }

    private bool pendingCrawl
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadPendingCrawl;
            }
            else
            {
                return default;
            }
        }
    }

    private bool pendingStandUp
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadPendingStandUp;
            }
            else
            {
                return default;
            }
        }
    }

    private bool pendingTripOver
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadPendingTripOver;
            }
            else
            {
                return default;
            }
        }
    }

    private bool attackFinished
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadAttackFinished;
            }
            else
            {
                return default;
            }
        }
    }

    private bool hitFinished
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadHitFinished;
            }
            else
            {
                return default;
            }
        }
    }

    private bool standUpFinished
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadStandUpFinished;
            }
            else
            {
                return default;
            }
        }
    }

    private int pendingHitDirection
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadPendingHitDirection;
            }
            else
            {
                return default;
            }
        }
    }

    private int pendingStaggerDirection
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadPendingStaggerDirection;
            }
            else
            {
                return default;
            }
        }
    }

    private int pendingStaggerLevel
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadPendingStaggerLevel;
            }
            else
            {
                return default;
            }
        }
    }

    private bool pendingStandingStagger
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadPendingStandingStagger;
            }
            else
            {
                return default;
            }
        }
    }

    private bool pendingStandingStaggerBodyTechnique
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadPendingStandingStaggerBodyTechnique;
            }
            else
            {
                return default;
            }
        }
    }

    /// <summary>是否当前站立身体硬直体术。</summary>
    private bool currentStandingStaggerBodyTechnique
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadCurrentStandingStaggerBodyTechnique;
            }
            else
            {
                return default;
            }
        }
    }

    private float bodyTechniqueWindowEndTime
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadBodyTechniqueWindowEndTime;
            }
            else
            {
                return default;
            }
        }
    }

    private bool deferredStandingHitCompletion
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadDeferredStandingHitCompletion;
            }
            else
            {
                return default;
            }
        }
    }

    private float lastAttackTime
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadLastAttackTime;
            }
            else
            {
                return float.NegativeInfinity;
            }
        }
    }

    private float lastVoiceTime
    {
        get
        {
            if (animationPresenter != null)
            {
                return animationPresenter.ReadLastVoiceTime;
            }
            else
            {
                return default;
            }
        }
    }

    /// <summary>下一次 PlayVoice 调用是否绕过全局语音间隔（体术命中反馈专用）。</summary>
    private bool bypassVoiceCooldownNextCall
    {
        get
        {
            if (animationPresenter != null)
            {
                return animationPresenter.ReadBypassVoiceCooldownNextCall;
            }
            else
            {
                return default;
            }
        }
    }

    private AudioPlayHandle currentVoiceHandle
    {
        get
        {
            if (animationPresenter != null)
            {
                return animationPresenter.ReadCurrentVoiceHandle;
            }
            else
            {
                return default;
            }
        }
    }

    private float accumulatedLegDamage
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadAccumulatedLegDamage;
            }
            else
            {
                return default;
            }
        }
    }

    private float accumulatedPoiseDamage
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadAccumulatedPoiseDamage;
            }
            else
            {
                return default;
            }
        }
    }

    private float lastPoiseDamageTime
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadLastPoiseDamageTime;
            }
            else
            {
                return default;
            }
        }
    }

    private float hitReactionImmuneUntil
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadHitReactionImmuneUntil;
            }
            else
            {
                return default;
            }
        }
    }

    private float nextCriticalStaggerAllowedTime
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadNextCriticalStaggerAllowedTime;
            }
            else
            {
                return default;
            }
        }
    }

    private bool permanentCrawl
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadPermanentCrawl;
            }
            else
            {
                return default;
            }
        }
    }

    private float awareness
    {
        get
        {
            if (perceptionModule != null)
            {
                return perceptionModule.ReadAwareness;
            }
            else
            {
                return default;
            }
        }
    }

    private bool fullyAwareOfPlayer
    {
        get
        {
            if (perceptionModule != null)
            {
                return perceptionModule.ReadFullyAwareOfPlayer;
            }
            else
            {
                return default;
            }
        }
    }

    private bool combatEngaged
    {
        get
        {
            if (perceptionModule != null)
            {
                return perceptionModule.ReadCombatEngaged;
            }
            else
            {
                return default;
            }
        }
    }

    /// <summary>当前敌人本人是否已经真正发现过玩家。</summary>
    internal bool HasPersonallyDetectedPlayer
    {
        get
        {
            if (perceptionModule != null)
            {
                return perceptionModule.ReadHasPersonallyDetectedPlayer;
            }
            else
            {
                return false;
            }
        }
    }

    private float outsideDisengageSince
    {
        get
        {
            if (perceptionModule != null)
            {
                return perceptionModule.ReadOutsideDisengageSince;
            }
            else
            {
                return default;
            }
        }
    }

    private bool playerVisible
    {
        get
        {
            if (perceptionModule != null)
            {
                return perceptionModule.ReadPlayerVisible;
            }
            else
            {
                return default;
            }
        }
    }

    private float lastSeenTime
    {
        get
        {
            if (perceptionModule != null)
            {
                return perceptionModule.ReadLastSeenTime;
            }
            else
            {
                return float.NegativeInfinity;
            }
        }
    }

    private Vector3 lastKnownPlayerPosition
    {
        get
        {
            if (perceptionModule != null)
            {
                return perceptionModule.ReadLastKnownPlayerPosition;
            }
            else
            {
                return default;
            }
        }
    }

    private bool hasInvestigationTarget
    {
        get
        {
            if (perceptionModule != null)
            {
                return perceptionModule.ReadHasInvestigationTarget;
            }
            else
            {
                return default;
            }
        }
    }

    private bool investigationSearching
    {
        get
        {
            if (perceptionModule != null)
            {
                return perceptionModule.ReadInvestigationSearching;
            }
            else
            {
                return default;
            }
        }
    }

    private float investigationSearchEndTime
    {
        get
        {
            if (perceptionModule != null)
            {
                return perceptionModule.ReadInvestigationSearchEndTime;
            }
            else
            {
                return default;
            }
        }
    }

    private float nextInvestigationTurnTime
    {
        get
        {
            if (perceptionModule != null)
            {
                return perceptionModule.ReadNextInvestigationTurnTime;
            }
            else
            {
                return default;
            }
        }
    }

    private Vector3 investigationLookTarget
    {
        get
        {
            if (perceptionModule != null)
            {
                return perceptionModule.ReadInvestigationLookTarget;
            }
            else
            {
                return default;
            }
        }
    }

    private int visibilityEvaluationFrame
    {
        get
        {
            if (perceptionModule != null)
            {
                return perceptionModule.ReadVisibilityEvaluationFrame;
            }
            else
            {
                return default;
            }
        }
    }

    private float chaseStartedTime
    {
        get
        {
            if (actionCoordinator != null)
            {
                return actionCoordinator.ReadChaseStartedTime;
            }
            else
            {
                return default;
            }
        }
    }

    private float staggerRecoveryStartedTime
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadStaggerRecoveryStartedTime;
            }
            else
            {
                return default;
            }
        }
    }

    private VillagerState observableState
    {
        get
        {
            if (actionCoordinator != null)
            {
                return actionCoordinator.ReadObservableState;
            }
            else
            {
                return VillagerState.Idle;
            }
        }
    }

    private Vector3 patrolCenter
    {
        get
        {
            if (actionCoordinator != null)
            {
                return actionCoordinator.ReadPatrolCenter;
            }
            else
            {
                return default;
            }
        }
    }

    private Vector3 patrolTarget
    {
        get
        {
            if (actionCoordinator != null)
            {
                return actionCoordinator.ReadPatrolTarget;
            }
            else
            {
                return default;
            }
        }
    }

    private bool hasPatrolTarget
    {
        get
        {
            if (actionCoordinator != null)
            {
                return actionCoordinator.ReadHasPatrolTarget;
            }
            else
            {
                return default;
            }
        }
    }

    private int attackHitMask
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadAttackHitMask;
            }
            else
            {
                return default;
            }
        }
    }

    private bool standingParryWindowOpen
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadStandingParryWindowOpen;
            }
            else
            {
                return default;
            }
        }
    }

    private bool combatHoldActive
    {
        get
        {
            if (actionCoordinator != null)
            {
                return actionCoordinator.ReadCombatHoldActive;
            }
            else
            {
                return default;
            }
        }
    }

    private bool healthRatioParameterAvailable
    {
        get
        {
            if (animationPresenter != null)
            {
                return animationPresenter.ReadHealthRatioParameterAvailable;
            }
            else
            {
                return default;
            }
        }
    }

    private bool staggerTriggerParameterAvailable
    {
        get
        {
            if (animationPresenter != null)
            {
                return animationPresenter.ReadStaggerTriggerParameterAvailable;
            }
            else
            {
                return default;
            }
        }
    }

    private bool qteGroundLocked;
    private float qteGroundY;
    private int forcedNextHitDirection
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadForcedNextHitDirection;
            }
            else
            {
                return default;
            }
        }
    }

    private LeonController cachedPlayer;
    private float nextPlayerRecoveryTime;
    private float nextManagerRegistrationTime;
    private float nextDoorOpenProbeTime;
    private Coroutine externalKnockbackRoutine;
    /// <summary>上一次稳定站立移动方向。</summary>
    private Vector3 lastStableStandingMoveDirection;
    private int standingPathDirectionFrame = -1;
    private Vector3 standingPathDirectionForFrame;
    private DoorController pursuitIngressDoor;
    private DoorController completedPursuitIngressDoor;
    private int pursuitIngressSourceSide;
    private bool pursuitIngressCrossing;
    private PursuitIngressPhase pursuitIngressPhase;
    private DoorController pursuitIngressProgressDoor;
    private Vector3 pursuitIngressProgressPosition;
    /// <summary>追击入口上一次进度时间。</summary>
    private float pursuitIngressLastProgressTime = float.NegativeInfinity;
    /// <summary>是否门03室内转向通过的。</summary>
    private bool door03InteriorTurnPassed;
    private int pendingPursuitRegionVersion = -1;
    private int appliedPursuitRegionVersion = -1;
    /// <summary>待处理追击区域玩家位置。</summary>
    private Vector3 pendingPursuitRegionPlayerPosition;
    /// <summary>上一次稳定爬行移动方向。</summary>
    private Vector3 lastStableCrawlMoveDirection;
    private bool crawlFacingInitialized;
    private Vector3 attackRecoveryPosition
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadAttackRecoveryPosition;
            }
            else
            {
                return default;
            }
        }
    }

    private Quaternion attackRecoveryRotation
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadAttackRecoveryRotation;
            }
            else
            {
                return default;
            }
        }
    }

    private bool attackRecoveryPending
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadAttackRecoveryPending;
            }
            else
            {
                return default;
            }
        }
    }

    private Vector3 actualMovementSamplePosition;
    private float actualHorizontalMovementSpeed;
    private float requestedStandingMoveParameter
    {
        get
        {
            if (animationPresenter != null)
            {
                return animationPresenter.ReadRequestedStandingMoveParameter;
            }
            else
            {
                return default;
            }
        }
    }

    /// <summary>上一次站立指令指定的速度。</summary>
    private float lastStandingCommandedSpeed
    {
        get
        {
            if (animationPresenter != null)
            {
                return animationPresenter.ReadLastStandingCommandedSpeed;
            }
            else
            {
                return default;
            }
        }
    }

    // 可选地记录站立动画根位移速度，用于兼容旧配置与移动诊断。
    // 默认由寻路速度驱动代码位移，避免动画、碰撞与位移形成反馈闭环。
    private float standingRootMotionSpeed;
    /// <summary>是否具有站立根运动速度。</summary>
    private bool hasStandingRootMotionSpeed;
    private float standingMoveIntentStartedTime
    {
        get
        {
            if (animationPresenter != null)
            {
                return animationPresenter.ReadStandingMoveIntentStartedTime;
            }
            else
            {
                return default;
            }
        }
    }

    /// <summary>实际移动采样是否已初始化。</summary>
    private bool actualMovementSampleInitialized;
    private bool hadStandingMoveIntent
    {
        get
        {
            if (animationPresenter != null)
            {
                return animationPresenter.ReadHadStandingMoveIntent;
            }
            else
            {
                return default;
            }
        }
    }

    private bool standingLocomotionVisible
    {
        get
        {
            if (animationPresenter != null)
            {
                return animationPresenter.ReadStandingLocomotionVisible;
            }
            else
            {
                return default;
            }
        }
    }

    private float locomotionBlockedDuration
    {
        get
        {
            if (animationPresenter != null)
            {
                return animationPresenter.ReadLocomotionBlockedDuration;
            }
            else
            {
                return default;
            }
        }
    }

    private float locomotionMovingDuration
    {
        get
        {
            if (animationPresenter != null)
            {
                return animationPresenter.ReadLocomotionMovingDuration;
            }
            else
            {
                return default;
            }
        }
    }

    // --- 移动诊断私有状态 ---
    private float diagSampleTimer;
    private Vector3 diagLastSamplePos;
    private bool diagFirstSample = true;
    /// <summary>诊断前一次动画哈希编号集合。</summary>
    private int[] diagPrevAnimHashes = new int[4];
    /// <summary>是否诊断前一次动画初始化。</summary>
    private bool diagPrevAnimInit;
    // 每帧缓冲，仅在0.2s采样时输出
    /// <summary>诊断事件动画移动增量位置。</summary>
    private Vector3 diagOnAnimMoveDeltaPos;
    /// <summary>诊断事件动画移动前置位置。</summary>
    private Vector3 diagOnAnimMovePrePos;
    /// <summary>诊断事件动画移动柱位置。</summary>
    private Vector3 diagOnAnimMovePostPos;
    private EnemyMovementMode diagOnAnimMoveMode;
    /// <summary>是否诊断事件动画移动已调用。</summary>
    private bool diagOnAnimMoveCalled;
    private Vector3 diagUpdateCDPrePos;
    private Vector3 diagUpdateCDPostPos;
    private Vector3 diagUpdateCDDesiredDir;
    private float diagUpdateCDSpeed;
    private string diagUpdateCDTag;
    private bool diagStandingPathIntent;
    private Vector3 diagStandingRequestedDisplacement;
    private Vector3 diagStandingAvoidanceDisplacement;
    private Vector3 diagStandingFacingLimitedDisplacement;
    private PathAgent agent;
    private EnemyWindowTraversal specialTraversal;
    private Animator anim;
    private BehaviorTree behaviorTree;
    private EnemyContext ctx;
    private EnemyColliderController colliderCtrl;
    private ChainsawManAnimationBridge chainsawBridge;
    private VillagerQTEParticipant qteParticipant;
    private CapsuleCollider movementCollider;
    [Header("场景通路引用")]
    public HouseThreeTraversalGeometry door03TraversalRoute;
    private float standUpStabilizationEndsAt
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.ReadStandUpStabilizationEndsAt;
            }
            else
            {
                return default;
            }
        }
    }

    /// <summary>胶囊探测、台阶攀升与贴地求解模块。</summary>
    private VillagerGroundMovementSolver groundMovementSolver;

    /// <summary>获取胶囊与贴地求解模块实例。</summary>
    internal VillagerGroundMovementSolver GroundMovementSolver
    {
        get
        {
            if (groundMovementSolver == null)
            {
                groundMovementSolver = new VillagerGroundMovementSolver(this);
            }

            return groundMovementSolver;
        }
    }

    /// <summary>只读提供移动胶囊碰撞体给贴地求解模块。</summary>
    internal CapsuleCollider MovementColliderForSolver
    {
        get { return movementCollider; }
    }

    /// <summary>追击停滞进度与恢复决策模块。</summary>
    private readonly VillagerPursuitProgress pursuitProgress = new VillagerPursuitProgress();
    /// <summary>缓存的瓶颈空间查询委托，避免追击更新期间逐帧分配。</summary>
    private Func<bool> cachedInsideBottleneckQuery;
    /// <summary>缓存的平台出口净空查询委托，避免追击更新期间逐帧分配。</summary>
    private Func<bool> cachedWaitingPlatformExitQuery;
    /// <summary>只读暴露追击停滞进度模块供诊断与边界测试检验。</summary>
    internal VillagerPursuitProgress PursuitProgress
    {
        get { return pursuitProgress; }
    }
    /// <summary>下一次未完成追击重新寻路时间。</summary>
    private float nextIncompletePursuitRepathTime;
    public EnemyMovementMode CurrentMovementMode
    {
        get
        {
            if (motionExecutor != null)
            {
                return motionExecutor.Mode;
            }
            else
            {
                return EnemyMovementMode.FullyStopped;
            }
        }
    }

    public VillagerState CurrentState { get => observableState; }
    public bool IsDead => healthModule == null || healthModule.HasDeath;
    public bool IsRuntimeInitialized => ctx != null && agent != null && anim != null;
    public bool HasPendingHit => pendingHit;
    public bool HasPendingCrawl => pendingCrawl;
    public bool HasPendingStandUp => pendingStandUp;
    public bool IsPermanentlyCrawling => permanentCrawl;
    public bool AttackFinished => attackFinished;
    public bool HitFinished => hitFinished;
    public bool StandUpFinished => standUpFinished;
    /// <summary>是否可以打开体术来源当前硬直。</summary>
    public bool CanOpenBodyTechniqueFromCurrentStagger => currentStandingStaggerBodyTechnique && Time.time < bodyTechniqueWindowEndTime;
    /// <summary>是否可以评估站立战斗动作。</summary>
    public bool CanEvaluateStandingCombatAction => !IsDead && (specialTraversal == null || !specialTraversal.IsMovementProtected) && !pendingHit && !pendingCrawl && !pendingStandUp && fullyAwareOfPlayer && Player != null && IsCombatEngaged;
    /// <summary>是否可以评估站立配对动作动作。</summary>
    public bool CanEvaluateStandingQTEAction => CanEvaluateStandingCombatAction && !IsNavigationTraversalProtected && CanSeePlayer();
    /// <summary>是否可以评估爬行战斗动作。</summary>
    public bool CanEvaluateCrawlCombatAction => supportsCrawl && !IsDead && pendingCrawl && !pendingHit && !pendingStandUp && fullyAwareOfPlayer && Player != null && IsCombatEngaged;
    public Vector3 PatrolCenter => patrolCenter;
    public bool HasPatrolTarget => hasPatrolTarget;
    public Vector3 PatrolTarget => patrolTarget;

    public PathAgent Agent
    {
        get
        {
            if (agent == null)
            {
                agent = GetComponent<PathAgent>();
            }

            return agent;
        }
    }

    public bool TryResolveReachableNavigationPoint(Vector3 rawTarget, out Vector3 resolvedTarget)
    {
        resolvedTarget = rawTarget;
        if (agent == null)
        {
            agent = GetComponent<PathAgent>();
        }

        return agent != null && agent.TryResolveReachableDestination(rawTarget, out resolvedTarget);
    }

    public bool TryResolvePursuitNavigationPoint(Vector3 rawTarget, out Vector3 resolvedTarget)
    {
        resolvedTarget = rawTarget;
        if (agent == null)
        {
            agent = GetComponent<PathAgent>();
        }

        return agent != null && agent.TryResolvePursuitDestination(rawTarget, out resolvedTarget);
    }

    public LeonController Player => ResolvePlayer();

    public float PlayerDistance
    {
        get
        {
            if (Player != null)
            {
                return Vector3.Distance(transform.position, Player.transform.position);
            }
            else
            {
                return float.MaxValue;
            }
        }
    }

    public bool IsPlayerInAttackRange => IsPlayerWithinBodyContactRange();
    public bool IsAttackReady => Time.time - lastAttackTime >= attackCooldown;
    public float Awareness => awareness;
    public bool IsFullyAwareOfPlayer => fullyAwareOfPlayer;
    public bool IsCombatEngaged => combatEngaged;

    public bool HasChasePathFailure
    {
        get
        {
            if (agent == null)
            {
                agent = GetComponent<PathAgent>();
            }

            return agent != null && (agent.HasPursuitResolutionFailure || agent.CurrentPathState == PathAgentState.Failed);
        }
    }

    /// <summary>是否具有未完成追击抵达。</summary>
    public bool HasIncompletePursuitArrival
    {
        get
        {
            if (agent == null)
            {
                agent = GetComponent<PathAgent>();
            }

            LeonController player = Player;
            if (agent == null || player == null || !ShouldChasePlayer || agent.CurrentPathState != PathAgentState.Arrived)
            {
                return false;
            }

            EnemyAIManager tacticalManager = EnemyAIManager.Instance;
            if (tacticalManager != null &&
                (tacticalManager.TryReadTacticalMovement(this, out _) || tacticalManager.TryGetInterceptionDestination(this, out _)))
            {
                return false;
            }

            if (specialTraversal != null && specialTraversal.ShouldDeferIncompletePursuitRecovery)
            {
                // 正在特殊通路排队或清场离窗时，推进和超时由通路协调器统一管理，避免中途作废排队位置。
                return false;
            }

            float acceptedDistance = Mathf.Max(incompletePursuitArrivalDistance, attackStartRange + agent.waypointReachedRadius + 0.15f);
            EnemyAIManager manager = EnemyAIManager.Instance;
            bool arrivedAtAssignedSurroundSlot = manager != null && manager.IsStableSurroundArrival(this, player.transform.position, agent.Destination, Mathf.Max(agent.waypointReachedRadius, agent.arrivedDestinationChangeThreshold));
            bool destinationStillFar = HorizontalDistance(agent.Destination, player.transform.position) > acceptedDistance;
            bool enemyStillFar = HorizontalDistance(transform.position, player.transform.position) > acceptedDistance;
            // 玩家可能位于二楼平台正下方或外墙另一侧。此时水平距离很小，
            // 但“已到达”只代表抵达了投影节点，并不代表已经能够接近玩家。
            // 继续使用近身可达性校验，避免已到达状态绕过所有恢复分支。
            bool requiresTraversal = RequiresNavigationTraversalToPlayer();
            if (arrivedAtAssignedSurroundSlot && !requiresTraversal)
            {
                return false;
            }

            return destinationStillFar || enemyStillFar || requiresTraversal;
        }
    }

    private bool IsVillageEntranceCombatLocked
    {
        get
        {
            EnemyAIManager manager = EnemyAIManager.Instance;
            return manager != null && !manager.IsCombatUnlocked;
        }
    }

    public bool IsQTEControlled => qteParticipant != null && qteParticipant.IsControllingEnemyAI;
    public bool IsNavigationTraversalProtected => (specialTraversal != null && specialTraversal.IsMovementProtected) || pursuitIngressCrossing;
    internal bool NeedsCombatTraversal()
    {
        LeonController player = Player;
        if (player == null)
        {
            return false;
        }

        if (IsNavigationTraversalProtected || pursuitIngressDoor != null ||
            (specialTraversal != null && specialTraversal.HasPendingTraversalPlan) ||
            !IsPlayerWithinCombatVerticalRange(player))
        {
            return true;
        }

        return TryResolveCurrentPursuitRegions(player.transform.position, out int enemyRegion, out int targetRegion) &&
            enemyRegion != targetRegion;
    }

    public bool IsInAttackStartRange => IsPlayerWithinAttackStartRange();
    public bool HasAnyPlayerAwareness => combatEngaged || fullyAwareOfPlayer || awareness > 0.01f;

    internal bool HasVillageVisualSuspicion
    {
        get
        {
            if (perceptionModule != null)
            {
                return perceptionModule.ReadVillageVisualSuspicious;
            }
            else
            {
                return false;
            }
        }
    }

    internal bool HasVillageInvestigationTarget
    {
        get
        {
            if (perceptionModule != null)
            {
                return perceptionModule.HasVillageFootstepTarget;
            }
            else
            {
                return false;
            }
        }
    }

    public bool CanBeAssassinatedBy(LeonController leon)
    {
        if (CanBeStealthAssassinatedBy(leon))
        {
            return true;
        }

        return CanBeStaggerBackstabbedBy(leon);
    }

    /// <summary>判断当前敌人是否满足 RE4R 潜行暗杀条件：仅要求该个体完全未发现玩家，不被全局交战状态一刀切拦截。</summary>
    internal bool CanBeStealthAssassinatedBy(LeonController leon)
    {
        if (leon == null || IsDead || !IsActive || IsQTEControlled || pendingHit || pendingCrawl || pendingStandUp || pendingTripOver)
        {
            return false;
        }

        if (CurrentState == VillagerState.Crawl || CurrentState == VillagerState.CrawlAttack
            || CurrentState == VillagerState.Staggered || CurrentState == VillagerState.Dead
            || CurrentState == VillagerState.Attack || CurrentState == VillagerState.StandUp)
        {
            return false;
        }

        return !HasPersonallyDetectedPlayer && !playerVisible;
    }

    /// <summary>判断当前敌人是否处于可触发背后站姿背刺（1101）的战斗站立大硬直窗口，并严格与跪地补刀通道互斥。</summary>
    internal bool CanBeStaggerBackstabbedBy(LeonController leon)
    {
        if (leon == null || IsDead || !IsActive || IsQTEControlled || CurrentState != VillagerState.Staggered
            || pendingCrawl || pendingStandUp || pendingTripOver)
        {
            return false;
        }

        if (qteParticipant == null || qteParticipant.TryReadGroundFinisher(out _))
        {
            return false;
        }

        if (missionEnemyType == MissionEnemyType.Ganado)
        {
            if (combatModule == null)
            {
                return false;
            }

            if (combatModule.UsesNativeBodyTechnique)
            {
                if (!combatModule.TryReadNativeBodyReaction(out NativeBodyReaction reaction, out _))
                {
                    return false;
                }

                bool standingReaction = reaction == NativeBodyReaction.HeadStagger || reaction == NativeBodyReaction.PerfectParry;
                if (!standingReaction)
                {
                    return false;
                }

                if (animationPresenter == null || !animationPresenter.IsNativeBodyTechniquePoseReady(reaction))
                {
                    return false;
                }

                return true;
            }

            return qteParticipant.TryReadBodyTechniqueOpportunity(out _);
        }

        if (missionEnemyType == MissionEnemyType.Sawman)
        {
            if (qteParticipant.TryReadBodyTechniqueOpportunity(out _))
            {
                return true;
            }

            if (combatModule != null && combatModule.ReadCurrentStandingStaggerBodyTechnique
                && Time.time < combatModule.ReadBodyTechniqueWindowEndTime)
            {
                return true;
            }

            return false;
        }

        return false;
    }

    public bool ShouldInvestigatePlayer => false;

    public bool ShouldHoldCombatPosition
    {
        get
        {
            if (IsCrowdBypassing || !CanEvaluateStandingCombatAction || RequiresNavigationTraversalToPlayer() || !IsStandingAttackSurfaceStable())
            {
                return false;
            }

            EnemyAIManager manager = EnemyAIManager.Instance;
            bool atAssignedSurroundPosition = manager != null && manager.IsAtStableSurroundPosition(this, Player.transform.position);
            bool insideHoldRange;
            if (combatHoldActive)
            {
                insideHoldRange = IsPlayerWithinCombatHoldRange();
            }
            else
            {
                insideHoldRange = IsPlayerWithinAttackStartRange();
            }

            insideHoldRange |= atAssignedSurroundPosition;
            if (!insideHoldRange)
            {
                return false;
            }

            bool insideAttackStartRange = IsPlayerWithinAttackStartRange();
            if (insideAttackStartRange && (!CanEngagePlayerAtCloseRange()
                || (!atAssignedSurroundPosition && !combatModule.CanReachWithStandingPose())))
            {
                return false;
            }

            if (manager == null || manager.HasAttackReservation(this))
            {
                return false;
            }

            if (!insideAttackStartRange)
            {
                return atAssignedSurroundPosition;
            }

            return !IsAttackReady || !manager.CanAcquireAttackReservation(this);
        }
    }

    public bool ShouldChasePlayer => combatEngaged && Player != null && !IsDead && !pendingHit && !pendingCrawl && !pendingStandUp && !IsQTEControlled && CurrentState != VillagerState.Attack && CurrentState != VillagerState.CrawlAttack && CurrentState != VillagerState.Staggered && CurrentState != VillagerState.StandUp && CurrentState != VillagerState.Dead;
    public bool RequiresNavigationToPlayer => RequiresNavigationTraversalToPlayer();
    public bool RequiresDirectTraversalToPlayer => RequiresDirectNavigationTraversalToPlayer();
    public Vector3 CurrentChaseTarget => GetCurrentCombatTarget();
    public EnemyStateSnapshot StateSnapshot => new EnemyStateSnapshot(this);

    /// <summary>已死亡。</summary>
    public event Action<VillagerController> Died;
    void Start()
    {
        if (knifeLocalHitStop == null)
        {
            knifeLocalHitStop = GetComponent<KnifeHitStop>();
        }

        if (healthModule == null || healthModule.gameObject != gameObject || combatModule == null || perceptionModule == null || actionCoordinator == null || animationPresenter == null || motionExecutor == null || motionExecutor.host != this || combatModule.host != this || perceptionModule.host != this || actionCoordinator.host != this || animationPresenter.host != this)
        {
            Debug.LogError("敌人模块引用不完整或绑定到其他角色，停止开放该角色：" + name + ".生命模块", this);
            enabled = false;
            return;
        }

        healthModule.Initialize(maxHealth);
        EnemyCombatTimeline.Register(this);
        agent = GetComponent<PathAgent>();
        specialTraversal = GetComponent<EnemyWindowTraversal>();
        anim = GetComponent<Animator>();
        animationPresenter.InitializeAnimationParameter();
        behaviorTree = GetComponent<BehaviorTree>();
        colliderCtrl = GetComponent<EnemyColliderController>();
        chainsawBridge = GetComponent<ChainsawManAnimationBridge>();
        qteParticipant = GetComponent<VillagerQTEParticipant>();
        movementCollider = GetComponent<CapsuleCollider>();
        BindingTraversalGeometry();
        if (colliderCtrl == null)
        {
            colliderCtrl = gameObject.AddComponent<EnemyColliderController>();
        }

        EnsureRuntimeHitboxCoverage();
        LeonPlayerStairRampRuntime.RegisterCharacter(this);
        if (BipedFootPlanting.EnemyGroundIKEnabled && anim && anim.isHuman && !GetComponent<EnemyFootAction>())
        {
            gameObject.AddComponent<EnemyFootAction>();
        }

        var rb = GetComponent<Rigidbody>();
        motionExecutor.BindingRigidbody(rb);
        if (rb != null)
        {
            rb.isKinematic = true;
            rb.useGravity = false;
            rb.interpolation = RigidbodyInterpolation.None;
        }

        UpdateHealthAnimationParameter();
        actionCoordinator.ApproveMotionMode(EnemyMovementMode.FullyStopped);
        SnapToGround(groundProbeHeight, Mathf.Max(groundProbeDistance, 5f), true);
        RecoverInvalidNavigationSpawn();
        actionCoordinator.InitializeAction();
        actualMovementSamplePosition = transform.position;
        actualMovementSampleInitialized = true;
        global::EnemyContext createdValue70 = new EnemyContext(healthModule, combatModule);
        global::EnemyAIManager receiverValue71 = EnemyAIManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue71, null))
        {
            createdValue70.Player = receiverValue71.PlayerTarget;
        }
        else
        {
            createdValue70.Player = default;
        }

        if (missionEnemyType == MissionEnemyType.Sawman)
        {
            createdValue70.MaximumStandingMoveParameter = EnemyContext.StandingWalkMoveParameter;
        }
        else
        {
            createdValue70.MaximumStandingMoveParameter = EnemyContext.StandingChaseMoveParameter;
        }

        ctx = createdValue70;
        perceptionModule.SampleLineOfSight();
        if (behaviorTree != null)
        {
            if (assassinationShowcaseIdle)
            {
                behaviorTree.DisableBehavior();
            }
            else
            {
                behaviorTree.StartWhenEnabled = true;
                behaviorTree.RestartWhenComplete = true;
                behaviorTree.EnableBehavior();
            }
        }
        else
        {
            Debug.LogError("敌人缺少行为设计器运行组件，无法启动智能决策。", this);
        }

        SetMovementMode(EnemyMovementMode.FullyStopped);
        if (assassinationShowcaseIdle)
        {
            BeginIdle();
        }
        else
        {
            global::EnemyAIManager receiverValue74 = EnemyAIManager.Instance;
            if (!global::System.Object.ReferenceEquals(receiverValue74, null))
            {
                receiverValue74.RegisterEnemy(this);
            }
        }
    }

    void OnEnable()
    {
        ResetPursuitProgress();
        localAvoidanceModule.ResetForPool();
        if (IsRuntimeInitialized && !IsDead)
        {
            global::EnemyActionCoordinator receiverValue75 = actionCoordinator;
            if (!global::System.Object.ReferenceEquals(receiverValue75, null))
            {
                receiverValue75.RestoreRequest();
            }

            EnemyCombatTimeline.Register(this, diagnosticWave);
        }
    }

    void OnDestroy()
    {
        LeonPlayerStairRampRuntime.RemoveCharacter(this);
        UnregisterPursuitIngressWaiter();
        global::HouseThreeRegionNavigation receiverValue76 = HouseThreeRegionNavigation.Current;
        if (!global::System.Object.ReferenceEquals(receiverValue76, null))
        {
            receiverValue76.ReleaseCharacter(this);
        }

        // 场景卸载时管理器可能先被销毁，禁止通过单例访问器重新创建管理器。
        if (EnemyAIManager.HasInstance)
        {
            EnemyAIManager.Instance.UnregisterEnemy(this);
        }
    }

    void OnDisable()
    {
        ResetPursuitProgress();
        localAvoidanceModule.ResetForPool();
        corpsePhysics.Release();
        corpseSupportApplied = false;
        orderedToBreach = false;
        ClearCombatGroundMotion();
        if (externalKnockbackRoutine != null)
        {
            StopCoroutine(externalKnockbackRoutine);
            externalKnockbackRoutine = null;
        }
        if (animationPresenter != null)
        {
            animationPresenter.ResetNativeFootContacts();
            animationPresenter.ReleaseVoice();
        }

        if (EnemyCombatTimeline.IsRecord(this))
        {
            EnemyCombatTimeline.Record(this, "组件停用", CombatDiagnosticFields.Text("状态", EnemyCombatTimeline.Describe(CurrentState)));
        }

        EnemyCombatTimeline.Unregister(this);
        NavigationCollisionCache.InvalidateHierarchy(transform);
        EnemyAIManager manager = EnemyAIManager.Instance;
        if (manager != null)
        {
            manager.ReleaseCombatReservation(this);
            manager.InvalidatePursuitDestination(this);
        }

        global::EnemyActionCoordinator receiverValue77 = actionCoordinator;
        if (!global::System.Object.ReferenceEquals(receiverValue77, null))
        {
            receiverValue77.CloseAction();
        }

        global::CharacterMotionExecutor receiverValue78 = motionExecutor;
        if (!global::System.Object.ReferenceEquals(receiverValue78, null))
        {
            receiverValue78.Revoke();
        }

        if (combatModule != null && IsRuntimeInitialized)
        {
            EndAttack();
        }

        UnregisterPursuitIngressWaiter();
        global::HouseThreeRegionNavigation receiverValue79 = HouseThreeRegionNavigation.Current;
        if (!global::System.Object.ReferenceEquals(receiverValue79, null))
        {
            receiverValue79.ReleaseCharacter(this);
        }
    }

    void Update()
    {
        if (animationPresenter != null && Time.deltaTime > 0f)
        {
            animationPresenter.RestoreNativeFootPose();
        }

        if (IsRuntimeInitialized && IsDead && combatModule != null)
        {
            combatModule.TickNativeDeathPresentation();
        }
        if (IsRuntimeInitialized && !corpsePhysics.Active && externalKnockbackRoutine == null && GroundMovementSolver.HasCombatSupportLoss
            && !IsNavigationTraversalProtected && !IsQTEControlled && !combatModule.NativeCombatActive && !combatModule.NativeDeathActive)
        {
            CommitCombatGroundMotion(transform.rotation, 0f, out bool landed);
            if (landed && !IsDead && ShouldChasePlayer)
            {
                RefreshChaseDestination();
            }
            if (!landed)
            {
                return;
            }
        }
        if (!IsActive || IsDead || !IsRuntimeInitialized)
        {
            return;
        }

        if (BellWithdrawalModule.IsWithdrawing)
        {
            // 让已开始的倒地、起身及复起先结算，随后才能交给撤离路线。
            if (combatModule.TickNativeCombat())
            {
                return;
            }
            combatModule.UpdateStandingHitCompletion();
            BellWithdrawalModule.TryStartBellRoute();
            UpdateActualMovementSample();
            BellWithdrawalModule.TickBellReaction();
            UpdateAnimator();
            animationPresenter.UpdateNativeStandingGait();
            if (!UsesNativeStandingStride)
            {
                UpdateCodeDrivenMovement();
            }
            return;
        }

        if (knifeLocalHitStop != null && knifeLocalHitStop.IsHitStop)
        {
            return;
        }

        if (combatModule != null && combatModule.TickNativeCombat())
        {
            return;
        }

        if (waitingSpawnNavigationRestore && EnemyAIManager.HasInstance && EnemyAIManager.Instance.NavigationQuery != null && EnemyAIManager.Instance.NavigationQuery.CanQuery)
        {
            waitingSpawnNavigationRestore = false;
            RecoverInvalidNavigationSpawn();
        }

        if (assassinationShowcaseIdle && !IsQTEControlled)
        {
            MaintainAssassinationShowcaseIdle();
            return;
        }

        RecoverManagerRegistration();
        perceptionModule.SampleLineOfSight();
        EnsureBehaviorTreeRunning();
        ctx.Player = Player;
        ctx.IsActive = IsActive;
        UpdateCrowdBypass();
        UpdateAwareness();
        combatModule.AdvanceStaggerRestore();
        UpdateActualMovementSample();
        ApplyPendingPursuitRegionChange();
        UpdateChaseExecution();
        UpdateStandingHitCompletion();
        UpdateCrawlFacingBeforeAnimator();
        UpdateAnimator();
        animationPresenter.UpdateNativeStandingGait();
        UpdateStandingAttackHitFallback();
        Vector3 movementStartPosition = transform.position;
        if (!UsesNativeStandingStride || CurrentMovementMode != EnemyMovementMode.StandingPathRootMotion)
        {
            UpdateCodeDrivenMovement();
        }
        UpdateLocomotionPlaybackRate(movementStartPosition);
        UpdateChaseProgressRecovery();
        DiagUpdate();
    }

    private static readonly int CorpseDeathState = Animator.StringToHash("Death");
    private bool corpseSupportApplied;
    private readonly CorpseBodyPhysics corpsePhysics = new CorpseBodyPhysics();

    void LateUpdate()
    {
        if (!IsDead)
        {
            corpsePhysics.Release();
            corpseSupportApplied = false;
        }
        else if (!IsQTEControlled && !IsNavigationTraversalProtected && externalKnockbackRoutine == null &&
            anim != null && motionExecutor != null && motionExecutor.CurrentToken.Source == GameArchitecture.MotionSource.Death)
        {
            if (!corpseSupportApplied && !corpsePhysics.Active)
            {
                AnimatorStateInfo death = anim.GetCurrentAnimatorStateInfo(0);
                bool ordinaryDeath = !anim.IsInTransition(0) && death.shortNameHash == CorpseDeathState;
                bool ready = ordinaryDeath && death.normalizedTime >= .99f;
                if (combatModule != null && combatModule.NativeDeathActive)
                {
                    ready = combatModule.NativeDeathPoseReady;
                }
                else if (!ready && ordinaryDeath)
                {
                    corpsePhysics.TryBegin(anim, transform, true);
                }
                if (ready && !corpsePhysics.TryBegin(anim, transform, false))
                {
                    FitCorpseToGround();
                }
            }
            if (corpsePhysics.Active)
            {
                Pose pose = corpsePhysics.ReadPose();
                corpseSupportApplied = motionExecutor.CommitPose(motionExecutor.CurrentToken, pose.position, pose.rotation, true);
            }
        }

        ReconcileStandingPursuitFacingAfterAnimation();
        if (animationPresenter != null)
        {
            animationPresenter.UpdateNativeFootContacts(diagStandingPathIntent, diagStandingRequestedDisplacement);
        }
        if (BellWithdrawalModule.IsWithdrawing && animationPresenter != null)
        {
            bool looking = BellWithdrawalModule.IsLooking && !IsDead && !IsQTEControlled && !IsNavigationTraversalProtected
                && !HasPendingHit && !combatModule.NativeCombatActive;
            animationPresenter.ApplyBellHeadPose(looking, BellWithdrawalModule.Destination);
        }

        if (combatModule != null)
        {
            combatModule.ApplyLegTrapFootPin();
        }
    }

    /// <summary>
    /// 站立追击的位移由代码驱动，但动画评估发生在普通更新之后，可能把本帧
    /// 已经对齐的身体朝向重新写回旧动画朝向。这里在动画完成后只校正追击朝向，
    /// 使下一帧的朝向限速与实际路径使用同一个方向。
    /// </summary>
    private void FitCorpseToGround()
    {
        if (GroundMovementSolver.TrySolveCorpseGroundFitPose(anim, out Vector3 fittedPosition, out Quaternion fittedRotation))
        {
            corpseSupportApplied = motionExecutor.CommitActionPose(fittedPosition, fittedRotation);
        }
    }

    private void ReconcileStandingPursuitFacingAfterAnimation()
    {
        if (CurrentMovementMode != EnemyMovementMode.StandingPathRootMotion || CurrentState != VillagerState.Chase || !ShouldChasePlayer || agent == null || !agent.enabled || agent.isStopped)
        {
            return;
        }

        // 普通更新已经为本帧冻结了追击方向。动画结束后不能再直接读取
        // 原始寻路拐点，否则一个刚完成的重算会在同一帧重新覆盖平滑方向。
        Vector3 pathDirection;
        if (standingPathDirectionFrame == Time.frameCount)
        {
            pathDirection = standingPathDirectionForFrame;
        }
        else
        {
            pathDirection = lastStableStandingMoveDirection;
        }

        pathDirection.y = 0f;
        if (pathDirection.sqrMagnitude <= 0.0001f)
        {
            return;
        }

        pathDirection.Normalize();
        Vector3 avoidanceFacing = localAvoidanceModule.LastStableAvoidanceDirection;
        if (standingDirectPursuitForFrame && avoidanceFacing.sqrMagnitude <= 0.0001f)
        {
            // 尚未产生避让方向时，沿本帧追击方向恢复朝向。
            // 不能沿用上一帧的同伴避让方向，否则动画完成后仍会把
            // 敌人重新扭向左右，形成看似在搜寻目标的晃动。
            RotateTowardsDirection(pathDirection, ResolveStandingPursuitFacingTurnRate());
            return;
        }

        Vector3 facingDirection = avoidanceFacing;
        facingDirection.y = 0f;
        if (facingDirection.sqrMagnitude <= 0.0001f || Vector3.Dot(facingDirection.normalized, pathDirection) < ResolveLocalAvoidanceMinimumForwardAlignment())
        {
            facingDirection = pathDirection;
        }

        RotateTowardsDirection(facingDirection, ResolveStandingPursuitFacingTurnRate());
    }

    private void UpdateChaseExecution()
    {
        if (CurrentState != VillagerState.Chase || !ShouldChasePlayer || agent == null || !agent.enabled)
        {
            return;
        }

        // 行为树是追击和近身占位的唯一决策者；控制器只在已进入追击后
        // 维护目标位置，避免同一帧重新进入追击并覆盖占位或攻击状态。
        RefreshChaseDestination();
        if (HasIncompletePursuitArrival)
        {
            // 抵达的只是投影节点，不是里昂附近。保持追击状态并交给低频
            // 重投影恢复，禁止把它当作正常的近身待机。
            MaintainIncompletePursuitArrival();
            return;
        }

        // 实际抵达后再转向目标，楼梯途中保持路径朝向。
        if (agent.CurrentPathState == PathAgentState.Arrived)
        {
            UpdateCombatFacing();
            UpdateTacticalStandbyVoiceFeedback();
        }
    }

    private void UpdateTacticalStandbyVoiceFeedback()
    {
        if (IsDead || HasPendingHit || CurrentState != VillagerState.Chase || (specialTraversal != null && specialTraversal.IsMovementProtected))
        {
            return;
        }

        EnemyAIManager manager = EnemyAIManager.Instance;
        if (manager == null || manager.HasAttackReservation(this) || !manager.TryReadTacticalMovement(this, out _))
        {
            return;
        }

        if (nextTacticalStandbyVoiceTime < 0f)
        {
            nextTacticalStandbyVoiceTime = Time.time + 1.4f + ((GetInstanceID() & 7) * 0.45f);
            return;
        }

        if (Time.time < nextTacticalStandbyVoiceTime || Time.time < nextGlobalTacticalStandbyVoiceTime)
        {
            return;
        }

        nextTacticalStandbyVoiceTime = Time.time + 3.4f + ((GetInstanceID() & 3) * 0.45f);
        nextGlobalTacticalStandbyVoiceTime = Time.time + 1.8f;
        int variant = Mathf.Abs(GetInstanceID() + Time.frameCount) % 3;
        ZombieVoiceType voiceType;
        if (variant == 0)
        {
            voiceType = ZombieVoiceType.Grunt;
        }
        else if (variant == 1)
        {
            voiceType = ZombieVoiceType.Throat;
        }
        else
        {
            voiceType = ZombieVoiceType.Detection;
        }

        PlayVoice(voiceType);
    }

    internal void InvalidateChaseRefreshFrame()
    {
        chaseRefreshDirty = true;
    }

    public bool RefreshChaseDestination()
    {
        if (!isActiveAndEnabled || IsDead || actionCoordinator == null || !actionCoordinator.CanReceiveRequest || agent == null || !agent.enabled)
        {
            return false;
        }

        if (lastRefreshChaseFrame == Time.frameCount && !chaseRefreshDirty && agent.HasDestination)
        {
            return lastRefreshChaseResult;
        }

        lastRefreshChaseFrame = Time.frameCount;
        chaseRefreshDirty = false;
        lastRefreshChaseResult = RefreshChaseDestinationCore();
        return lastRefreshChaseResult;
    }

    private bool RefreshChaseDestinationCore()
    {

        // 翻窗曲线及落地交接期间，普通追击不能重新写入路径或抢回移动。
        if (specialTraversal != null && specialTraversal.IsMovementProtected)
        {
            return false;
        }

        if (HasSiegeBreachOrder)
        {
            return ApproachSiegeDoor();
        }

        if (specialTraversal != null && specialTraversal.TryResolvePreDoorPursuitDestination(out Vector3 preDoorDestination))
        {
            agent.isStopped = false;
            return agent.SetDestination(preDoorDestination);
        }

        LeonController player = Player;
        EnemyAIManager tacticalManager = EnemyAIManager.Instance;
        if (chainsawBridge != null && player != null && door03TraversalRoute != null &&
            door03TraversalRoute.entranceDoor != null &&
            door03TraversalRoute.entranceDoor.IsSiegeDoorBetween(transform.position, player.transform.position) &&
            TryGetSameLevelPursuitIngressDestination(player.transform.position, out Vector3 siegeApproach))
        {
            if (CurrentState == VillagerState.Attack)
            {
                return false;
            }

            agent.isStopped = false;
            return agent.SetPursuitDestination(siegeApproach);
        }

        if (specialTraversal != null && player != null)
        {
            Vector3 playerPosition = player.transform.position;
            if (specialTraversal.TryResolveSamePlatformPursuitDestination(playerPosition, out Vector3 platformDestination))
            {
                // 仅允许未接战或持有直接压迫权的角色直追平台玩家，其余角色交由战术槽位分散候场并保持禁止每帧清空攻击/QTE占用。
                if (tacticalManager == null || !tacticalManager.CanEngage(this) || tacticalManager.ShouldFollowPlayerDirectly(this))
                {
                    if (tacticalManager != null && tacticalManager.ShouldFollowPlayerDirectly(this))
                    {
                        platformDestination = tacticalManager.ResolveOuterPlatformDirectPursuitTarget(this, playerPosition, platformDestination);
                    }

                    agent.isStopped = false;
                    return agent.SetDestination(platformDestination);
                }
            }
            else if (specialTraversal.TryResolveSpecialPursuitDestination(playerPosition, out Vector3 /* 通行目的地。 */ traversalDestination))
            {
                // 特殊通行入口已按可达表面精确投影，不能再次投影到导航节点中心。
                // 二次投影叠加抵达半径，会让敌人停在翻窗捕获范围以外。
                agent.isStopped = false;
                return agent.SetDestination(traversalDestination);
            }
        }

        if (!IsCrowdBypassing && tacticalManager != null && tacticalManager.TryGetInterceptionDestination(this, out var interceptionPoint))
        {
            float arrivalRadius = Mathf.Max(agent.waypointReachedRadius + 0.25f, 0.55f);
            if (HorizontalDistance(transform.position, interceptionPoint) <= arrivalRadius)
            {
                agent.isStopped = true;
                UpdateCombatFacing();
                return false;
            }

            if (agent.HasDestination && HasChasePathFailure &&
                HorizontalDistance(agent.Destination, interceptionPoint) < arrivalRadius)
            {
                tacticalManager.RejectInterception(this);
            }
            else
            {
                agent.isStopped = false;
                return agent.SetDestination(interceptionPoint);
            }
        }

        var region = HouseThreeRegionNavigation.Current;
        if (region != null && player != null && NeedsCombatTraversal() &&
            region.CrossLayerOrIndoorsChase(transform.position, player.transform.position))
        {
            if (pursuitIngressDoor != null)
            {
                ClearPursuitIngress();
            }

            // 正在比较窗口或等待梯位时，只提交当前图上确实可到达的追击目标。
            if (agent.TryResolveReachableDestination(player.transform.position, out Vector3 reachableTarget))
            {
                agent.isStopped = false;
                return agent.SetDestination(reachableTarget);
            }
            return false;
        }

        Vector3 chaseTarget = CurrentChaseTarget;
        Vector3 passageReference;
        if (player != null)
        {
            passageReference = player.transform.position;
        }
        else
        {
            passageReference = chaseTarget;
        }

        if (TryGetSameLevelPursuitIngressDestination(passageReference, out Vector3 /* 相同级别入口目的地。 */ sameLevelIngressDestination))
        {
            agent.isStopped = false;
            return agent.SetPursuitDestination(sameLevelIngressDestination);
        }

        if (!IsCrowdBypassing && tacticalManager != null && tacticalManager.ShouldPressAtCloseRange(this) &&
            IsInAttackStartRange && IsStandingAttackSurfaceStable())
        {
            agent.isStopped = true;
            UpdateCombatFacing();
            return false;
        }

        if (!IsCrowdBypassing && tacticalManager != null && tacticalManager.TryReadTacticalMovement(this, out var movement))
        {
            if (movement != EnemyAIManager.TacticalMovement.Blocked && player != null &&
                agent.TryGetCurrentWaypoint(out var waypoint) &&
                !EnemyAIManager.IsSafeTacticalSegment(transform.position, waypoint, player.transform.position,
                    EnemyAIManager.GetMovementExclusionRadius(this)))
            {
                float oldTargetTolerance = agent.arrivedDestinationChangeThreshold;
                bool failedCurrentTarget = (agent.Destination - chaseTarget).sqrMagnitude < oldTargetTolerance * oldTargetTolerance;
                agent.CancelPath();
                if (failedCurrentTarget)
                {
                    tacticalManager.RejectCurrentTacticalRoute(this);
                    chaseTarget = tacticalManager.GetCombatDestination(this, player.transform.position);
                    tacticalManager.TryReadTacticalMovement(this, out movement);
                }
            }

            if (movement == EnemyAIManager.TacticalMovement.Blocked)
            {
                bool farFromAttackRange = player == null
                    || (!IsInAttackStartRange && HorizontalDistance(transform.position, player.transform.position) > 2.6f);
                if (farFromAttackRange)
                {
                    if (tacticalBlockedSince <= 0f)
                    {
                        tacticalBlockedSince = Time.time;
                    }
                }
                else
                {
                    tacticalBlockedSince = 0f;
                }

                if (!farFromAttackRange || Time.time - tacticalBlockedSince < 0.65f)
                {
                    agent.isStopped = true;
                    UpdateCombatFacing();
                    return false;
                }

                tacticalBlockedSince = 0f;
                tacticalManager.RejectCurrentTacticalRoute(this);
                agent.isStopped = false;
                if (player != null)
                {
                    return agent.SetPursuitDestination(player.transform.position);
                }

                return agent.SetPursuitDestination(chaseTarget);
            }

            tacticalBlockedSince = 0f;

            agent.isStopped = false;
            float tolerance = agent.arrivedDestinationChangeThreshold;
            if (agent.HasDestination && (agent.Destination - chaseTarget).sqrMagnitude < tolerance * tolerance)
            {
                if (agent.CurrentPathState == PathAgentState.Cancelled || agent.CurrentPathState == PathAgentState.Failed)
                {
                    return agent.ForceRepath();
                }

                return false;
            }

            return agent.SetDestination(chaseTarget);
        }

        agent.isStopped = false;
        return agent.SetPursuitDestination(chaseTarget);
    }

    /// <summary>
    /// 玩家与敌人处于同一楼层但分居门两侧时，也必须沿用完整的门洞阶段。
    /// 包围槽位只负责进屋后的站位，不能让敌人隔着墙直接朝槽位移动。
    /// </summary>
    /// <param name="ingressDestination">入口目的地。输出参数，由本入口写入并交给调用方。</param>
    private bool TryGetSameLevelPursuitIngressDestination(Vector3 targetPosition, out Vector3 ingressDestination)
    {
        ingressDestination = targetPosition;
        // 只要真实区域已经不同，旧的“完成过某扇门”记录就不再具有
        // 路由权威性。由区域拓扑重新选择第一道通道，避免多门建筑中
        // 反向复用旧门或继续追逐另一房间的包围点。
        bool hasPursuitRegions = TryResolveCurrentPursuitRegions(targetPosition, out int /* 敌人区域。 */ enemyRegion, out int /* 目标区域。 */ targetRegion);
        if (completedPursuitIngressDoor != null && hasPursuitRegions && enemyRegion != targetRegion)
        {
            completedPursuitIngressDoor = null;
        }

        if (pursuitIngressDoor == null && completedPursuitIngressDoor != null)
        {
            if (!completedPursuitIngressDoor.isActiveAndEnabled)
            {
                completedPursuitIngressDoor = null;
            }
            else
            {
                Vector3 completedCenter = completedPursuitIngressDoor.PassageCenter;
                Vector3 completedNormal = completedPursuitIngressDoor.PassageNormal;
                float enemySide = Vector3.Dot(transform.position - completedCenter, completedNormal);
                float targetSide = Vector3.Dot(targetPosition - completedCenter, completedNormal);
                bool remainsInTargetRegion;
                if (hasPursuitRegions)
                {
                    remainsInTargetRegion = enemyRegion == targetRegion;
                }
                else
                {
                    remainsInTargetRegion = Mathf.Abs(enemySide) <= 0.12f || Mathf.Abs(targetSide) <= 0.12f || Mathf.Sign(enemySide) == Mathf.Sign(targetSide);
                }

                if (remainsInTargetRegion)
                {
                    Vector3 combatTarget = CurrentChaseTarget;
                    if (DoorController.TryFindPassageTowardDestination(targetPosition, combatTarget, out _))
                    {
                        // 敌人与里昂已经处于门的同一侧，但缓存的包围
                        // 点仍落在另一房间。该点绝不能覆盖当前追击：
                        // 先直追里昂并使管理器下帧重建同侧包围点，避免
                        // 敌人刚出门又被旧室内站位拉回去。
                        global::EnemyAIManager receiverValue84 = // 敌人与里昂已经处于门的同一侧，但缓存的包围
 // 点仍落在另一房间。该点绝不能覆盖当前追击：
                        // 先直追里昂并使管理器下帧重建同侧包围点，避免
                        // 敌人刚出门又被旧室内站位拉回去。
                        EnemyAIManager.Instance;
                        if (!global::System.Object.ReferenceEquals(receiverValue84, null))
                        {
                            receiverValue84.InvalidatePursuitDestination(this);
                        }

                        ingressDestination = targetPosition;
                        return true;
                    }

                    // 敌人与里昂仍位于刚穿过门的同一侧时，当前建筑入口
                    // 已经完成。此时继续遍历其他门的无限法线平面会把远处
                    // 建筑误判为下一道入口，导致敌人刚进门便转身离开。
                    // 返回当前战斗站位作为有效目标，同时保留入口完成记录，
                    // 避免外层的无入口清理分支在下一帧重新启用错误选门。
                    ingressDestination = CurrentChaseTarget;
                    return true;
                }

                // 里昂重新移动到已完成门的另一侧时，必须先复用刚刚
                // 穿过的同一扇门进行反向通行。不能先清除记录再在全部
                // 门中重新猜测：屋内敌人的目标线可能恰好穿过别的门面，
                // 于是会先朝错误方向折返，表现为里昂已出门而敌人又退回
                // 屋内。三号屋由既有楼梯专用流程处理，不能在此接管。
                if (door03TraversalRoute == null)
                {
                    door03TraversalRoute = HouseThreeTraversalGeometry.Active;
                }

                // 计算前缓存的左侧已完成追击入口门。
                global::UnityEngine.Object leftOperand86 = completedPursuitIngressDoor;
                // 分支选出的门03通行路线的入口门。
                global::DoorController selectedValue85;
                if (door03TraversalRoute != null)
                {
                    selectedValue85 = door03TraversalRoute.entranceDoor;
                }
                else
                {
                    selectedValue85 = null;
                }

                if (leftOperand86 != (selectedValue85))
                {
                    pursuitIngressDoor = completedPursuitIngressDoor;
                    completedPursuitIngressDoor = null;
                    pursuitIngressCrossing = false;
                    pursuitIngressPhase = PursuitIngressPhase.Approach;
                    if (enemySide >= 0f)
                    {
                        pursuitIngressSourceSide = 1;
                    }
                    else
                    {
                        pursuitIngressSourceSide = -1;
                    }

                    door03InteriorTurnPassed = false;
                    ResetPursuitIngressHeadProgress();
                    return TryGetPursuitIngressDestination(targetPosition, out ingressDestination);
                }

                completedPursuitIngressDoor = null;
            }
        }

        if (pursuitIngressDoor != null)
        {
            if (!pursuitIngressDoor.isActiveAndEnabled)
            {
                ClearPursuitIngress();
                return false;
            }

            // 同层追击中里昂已经回到敌人所在一侧时，门洞阶段必须立即
            // 失效。不能因为敌人上一帧刚切为穿门就继续把目标锁在门内；
            // 那会造成里昂在屋外而敌人仍被门洞吸附。
            {
                Vector3 targetOffset = targetPosition - pursuitIngressDoor.PassageCenter;
                targetOffset.y = 0f;
                float targetSide = Vector3.Dot(targetOffset, pursuitIngressDoor.PassageNormal);
                bool targetReturnedToSource = (!hasPursuitRegions || enemyRegion == targetRegion) && Mathf.Abs(targetSide) > 0.12f && Mathf.Sign(targetSide) == pursuitIngressSourceSide;
                if (hasPursuitRegions && PursuitNavigationTopology.TryGetDoorRegions(pursuitIngressDoor, out int /* 正向区域。 */ positiveRegion, out int /* 负值区域。 */ negativeRegion))
                {
                    // 屋后地面与室内可能处于门平面的同侧，必须比较门的真实来源区域。
                    // 敌人刚跨过门平面也不能取消出门，否则会丢掉出口清场阶段并倒退。
                    int sourceRegion;
                    if (pursuitIngressSourceSide > 0)
                    {
                        sourceRegion = positiveRegion;
                    }
                    else
                    {
                        sourceRegion = negativeRegion;
                    }

                    targetReturnedToSource = targetRegion == sourceRegion;
                }

                if (targetReturnedToSource)
                {
                    ClearPursuitIngress();
                    return false;
                }
            }

            return TryGetPursuitIngressDestination(targetPosition, out ingressDestination);
        }

        DoorController passageDoor;
        int topologySourceSide;
        if (hasPursuitRegions)
        {
            if (enemyRegion == targetRegion || !PursuitNavigationTopology.TryFindFirstPortal(enemyRegion, targetRegion, out passageDoor, out topologySourceSide))
            {
                return false;
            }
        }
        else if (!DoorController.TryFindPassageTowardDestination(transform.position, targetPosition, out passageDoor, out topologySourceSide))
        {
            return false;
        }

        pursuitIngressDoor = passageDoor;
        completedPursuitIngressDoor = null;
        pursuitIngressCrossing = false;
        pursuitIngressPhase = PursuitIngressPhase.Approach;
        door03InteriorTurnPassed = false;
        Vector3 targetFromDoor = targetPosition - pursuitIngressDoor.PassageCenter;
        targetFromDoor.y = 0f;
        float destinationSide = Vector3.Dot(targetFromDoor, pursuitIngressDoor.PassageNormal);
        if (Mathf.Abs(destinationSide) <= 0.12f)
        {
            ClearPursuitIngress();
            return false;
        }

        if (topologySourceSide != 0)
        {
            pursuitIngressSourceSide = topologySourceSide;
        }
        else
        {
            if (destinationSide >= 0f)
            {
                pursuitIngressSourceSide = -1;
            }
            else
            {
                pursuitIngressSourceSide = 1;
            }
        }

        return TryGetPursuitIngressDestination(targetPosition, out ingressDestination);
    }

    private bool TryResolveCurrentPursuitRegions(Vector3 targetPosition, out int enemyRegion, out int targetRegion)
    {
        enemyRegion = -1;
        targetRegion = -1;
        if (!PursuitNavigationTopology.TryGetRegion(transform.position, out enemyRegion))
        {
            return false;
        }

        LeonController player = Player;
        EnemyAIManager manager = EnemyAIManager.Instance;
        bool targetsPlayer = player != null && HorizontalDistance(targetPosition, player.transform.position) <= 0.1f && Mathf.Abs(targetPosition.y - player.transform.position.y) <= 0.1f;
        if (targetsPlayer && manager != null && manager.TryGetCurrentPlayerPursuitRegion(out targetRegion))
        {
            return true;
        }

        return PursuitNavigationTopology.TryGetRegion(targetPosition, out targetRegion);
    }

    private bool TryGetPursuitIngressDestination(Vector3 stairApproachDestination, out Vector3 ingressDestination)
    {
        ingressDestination = stairApproachDestination;
        if (door03TraversalRoute == null)
        {
            door03TraversalRoute = HouseThreeTraversalGeometry.Active;
        }

        // 是否目标列表门03楼梯路线。
        bool targetsDoor03StairRoute = door03TraversalRoute != null && door03TraversalRoute.IsReady && HorizontalDistance(stairApproachDestination, door03TraversalRoute.LowerEntry) <= 1.25f;
        // 是否持有门03入口。
        bool holdsDoor03Entrance = door03TraversalRoute != null && door03TraversalRoute.IsReady && pursuitIngressDoor == door03TraversalRoute.entranceDoor;
        // 是否使用次数门03路线。
        bool usesDoor03Route = targetsDoor03StairRoute || holdsDoor03Entrance && pursuitIngressSourceSide == ResolveDoor03ExteriorSourceSide(door03TraversalRoute);
        if (usesDoor03Route && door03TraversalRoute.IsOnInteriorSide(transform.position, 0.16f))
        {
            // 仅“已进入门洞穿越阶段后到达门内侧”才算真实进屋。不能只以
            // 当前位于门内侧判定，否则初始就在室内或被路径投影到门内的
            bool completedDoorCrossing = pursuitIngressDoor == door03TraversalRoute.entranceDoor && pursuitIngressCrossing;
            if (completedDoorCrossing)
            {
                UnregisterPursuitIngressWaiter();
            }

            completedPursuitIngressDoor = door03TraversalRoute.entranceDoor;
            pursuitIngressDoor = null;
            pursuitIngressSourceSide = 0;
            pursuitIngressCrossing = false;
            pursuitIngressPhase = PursuitIngressPhase.None;
            return false;
        }

        if (pursuitIngressDoor == null || !pursuitIngressDoor.isActiveAndEnabled)
        {
            // 楼梯入口属于固定建筑，先按入口反查唯一最近的门。首次跨层
            // 追击一律从该门的外侧进入，不能让出生在屋后或路口的敌人
            // 因与入口恰好落在同一法线侧而绕过进门阶段。
            if (usesDoor03Route)
            {
                pursuitIngressDoor = door03TraversalRoute.entranceDoor;
                pursuitIngressSourceSide = -1;
                pursuitIngressPhase = PursuitIngressPhase.Approach;
                door03InteriorTurnPassed = false;
            }
            else
            {
                if (!DoorController.TryFindNearestPassageToDestination(stairApproachDestination, out pursuitIngressDoor))
                {
                    return false;
                }

                pursuitIngressPhase = PursuitIngressPhase.Approach;
            }

            if (completedPursuitIngressDoor == pursuitIngressDoor)
            {
                UnregisterPursuitIngressWaiter();
                pursuitIngressDoor = null;
                pursuitIngressPhase = PursuitIngressPhase.None;
                return false;
            }

            completedPursuitIngressDoor = null;
            Vector3 passageNormal;
            if (usesDoor03Route)
            {
                passageNormal = door03TraversalRoute.InteriorGate - door03TraversalRoute.DoorGate;
            }
            else
            {
                passageNormal = pursuitIngressDoor.PassageNormal;
            }

            passageNormal.y = 0f;
            if (passageNormal.sqrMagnitude <= 0.0001f)
            {
                ClearPursuitIngress();
                return false;
            }

            passageNormal.Normalize();
            if (!usesDoor03Route)
            {
                Vector3 destinationOffset = stairApproachDestination - pursuitIngressDoor.PassageCenter;
                destinationOffset.y = 0f;
                float destinationSide = Vector3.Dot(destinationOffset, passageNormal);
                if (Mathf.Abs(destinationSide) <= 0.12f)
                {
                    ClearPursuitIngress();
                    return false;
                }

                if (destinationSide >= 0f)
                {
                    pursuitIngressSourceSide = -1;
                }
                else
                {
                    pursuitIngressSourceSide = 1;
                }
            }

            pursuitIngressCrossing = false;
            pursuitIngressPhase = PursuitIngressPhase.Approach;
        }

        Vector3 center;
        if (usesDoor03Route)
        {
            center = door03TraversalRoute.DoorGate;
        }
        else
        {
            center = pursuitIngressDoor.PassageCenter;
        }

        Vector3 normal;
        if (usesDoor03Route)
        {
            normal = door03TraversalRoute.InteriorGate - center;
        }
        else
        {
            normal = pursuitIngressDoor.PassageNormal;
        }

        normal.y = 0f;
        if (normal.sqrMagnitude <= 0.0001f)
        {
            ClearPursuitIngress();
            return false;
        }

        normal.Normalize();
        Vector3 currentOffset = transform.position - center;
        currentOffset.y = 0f;
        float currentSide = Vector3.Dot(currentOffset, normal);
        float distanceToDoor = currentOffset.magnitude;
        Vector3 passageTangent;
        if (usesDoor03Route)
        {
            passageTangent = new Vector3(-normal.z, 0f, normal.x);
        }
        else
        {
            passageTangent = pursuitIngressDoor.PassageTangent;
        }

        float lateralDistance = Mathf.Abs(Vector3.Dot(currentOffset, passageTangent));
        float approachDistance;
        if (usesDoor03Route)
        {
            approachDistance = HorizontalDistance(center, door03TraversalRoute.ExteriorGate);
        }
        else
        {
            approachDistance = Mathf.Max(0.35f, doorOpenProbeDistance * 0.65f);
        }

        float crossingDistance = Mathf.Max(approachDistance + 0.2f, doorOpenProbeRadius);
        float bodyRadius = ResolveMovementHazardRadius();
        float passageHalfWidth;
        if (usesDoor03Route)
        {
            passageHalfWidth = door03TraversalRoute.entranceHalfWidth;
        }
        else
        {
            passageHalfWidth = pursuitIngressDoor.PassageHalfWidth;
        }

        float safePassageHalfWidth = Mathf.Max(0.08f, passageHalfWidth - bodyRadius - Mathf.Max(0.01f, movementCollisionSkin));
        System.Collections.ObjectModel.ReadOnlyCollection<VillagerController> ingressQueue = RegisterPursuitIngressWaiter(pursuitIngressDoor);
        int queueIndex = Mathf.Max(0, ingressQueue.IndexOf(this));
        bool isQueueHead = queueIndex == 0;
        float queueSeparation;
        if (usesDoor03Route)
        {
            queueSeparation = Mathf.Max(door03TraversalRoute.entranceQueueSpacing, bodyRadius * 2f + 0.18f);
        }
        else
        {
            queueSeparation = Mathf.Max(0.75f, bodyRadius * 2f + 0.18f);
        }

        if (!pursuitIngressCrossing)
        {
            if (isQueueHead)
            {
                pursuitIngressPhase = PursuitIngressPhase.Approach;
            }
            else
            {
                pursuitIngressPhase = PursuitIngressPhase.WaitingForPassage;
            }

            if (usesDoor03Route)
            {
                ingressDestination = door03TraversalRoute.ExteriorGate - normal * (queueIndex * queueSeparation);
            }
            else
            {
                ingressDestination = center + normal * pursuitIngressSourceSide * (approachDistance + queueIndex * queueSeparation);
            }

            if (isQueueHead && distanceToDoor <= crossingDistance && !pursuitIngressDoor.IsOpen)
            {
                if (pursuitIngressDoor.IsSiegeLatched && chainsawBridge != null && combatModule.CanAttack())
                {
                    actionCoordinator.RequestAction(GameArchitecture.ActionKind.Attack, "电锯破门");
                }
                else
                {
                    pursuitIngressDoor.TryOpenForAI(transform);
                }
            }

            float sourceDepth = currentSide * pursuitIngressSourceSide;
            bool isAlignedWithPassage = lateralDistance <= safePassageHalfWidth && sourceDepth >= -0.08f && sourceDepth <= approachDistance + 0.12f;
            bool headProgressTimedOut = UpdatePursuitIngressHeadProgress(pursuitIngressDoor, isQueueHead);
            if (!usesDoor03Route && headProgressTimedOut && TryPromoteBlockingPursuitIngressWaiter(ingressQueue))
            {
                queueIndex = Mathf.Max(0, ingressQueue.IndexOf(this));
                isQueueHead = queueIndex == 0;
                if (isQueueHead)
                {
                    pursuitIngressPhase = PursuitIngressPhase.Approach;
                }
                else
                {
                    pursuitIngressPhase = PursuitIngressPhase.WaitingForPassage;
                }

                ingressDestination = center + normal * pursuitIngressSourceSide * (approachDistance + queueIndex * queueSeparation);
                headProgressTimedOut = false;
            }

            bool isInsideRecoveryCapture = lateralDistance <= Mathf.Max(passageHalfWidth, safePassageHalfWidth + 0.2f) && sourceDepth >= -0.16f && sourceDepth <= approachDistance + bodyRadius + 0.2f;
            if (isQueueHead && (isAlignedWithPassage || headProgressTimedOut && isInsideRecoveryCapture) && IsPursuitIngressDirectionAvailable(pursuitIngressDoor, pursuitIngressSourceSide) && pursuitIngressDoor.IsPassageReady)
            {
                var doorwayRequest = pursuitIngressDoor.TraversalOccupancy.RequestTraversal(this, pursuitIngressSourceSide, new GameArchitecture.RequestContext("追击门洞通行", actionCoordinator.Identity, pursuitIngressDoor.TraversalOccupancy.TraversalIdentity, actionCoordinator.CurrentHandle.Id));
                if (!doorwayRequest.HasAccept)
                {
                    return false;
                }

                doorwayTraversalToken = doorwayRequest.Token;
                pursuitIngressCrossing = true;
                pursuitIngressPhase = PursuitIngressPhase.Crossing;
                ResetPursuitIngressHeadProgress();
                if (usesDoor03Route)
                {
                    ingressDestination = door03TraversalRoute.InteriorGate;
                }
                else
                {
                    ingressDestination = center - normal * pursuitIngressSourceSide * Mathf.Max(0.45f, approachDistance + 0.2f);
                }
            }

            if (!isQueueHead && !usesDoor03Route)
            {
                Vector3 laneSide = Vector3.Cross(Vector3.up, normal);
                if (queueIndex % 2 == 0)
                {
                    laneSide = -laneSide;
                }

                Vector3 offsetPoint = ingressDestination + laneSide * Mathf.Min(0.5f, bodyRadius + 0.1f);
                if (TryResolveReachableNavigationPoint(offsetPoint, out var staggeredPoint) &&
                    HorizontalDistance(offsetPoint, staggeredPoint) < 0.25f &&
                    Mathf.Abs(staggeredPoint.y - ingressDestination.y) < 0.18f &&
                    Vector3.Dot(staggeredPoint - center, normal) * pursuitIngressSourceSide > approachDistance &&
                    CanMoveDirectlyToNavigationPoint(staggeredPoint))
                {
                    // 窄台阶门前需核实偏移点物理支撑高度，避免队列把敌人推下台阶侧缘。
                    Vector3 supportProbeOrigin = staggeredPoint + Vector3.up * 0.45f;
                    bool hasPhysicalSupport = Physics.Raycast(
                        supportProbeOrigin,
                        Vector3.down,
                        out RaycastHit supportHit,
                        0.75f,
                        Physics.DefaultRaycastLayers,
                        QueryTriggerInteraction.Ignore);
                    if (hasPhysicalSupport && Mathf.Abs(supportHit.point.y - ingressDestination.y) <= 0.18f)
                    {
                        ingressDestination = staggeredPoint;
                    }
                }
            }

            return true;
        }

        float exitDistance = Mathf.Max(0.45f, approachDistance + 0.2f);
        if (usesDoor03Route)
        {
            ingressDestination = door03TraversalRoute.InteriorGate;
        }
        else
        {
            ingressDestination = center - normal * pursuitIngressSourceSide * exitDistance;
        }

        bool passedEntrance;
        if (usesDoor03Route)
        {
            passedEntrance = door03TraversalRoute.IsOnInteriorSide(transform.position, 0.16f);
        }
        else
        {
            passedEntrance = currentSide * pursuitIngressSourceSide < -0.2f;
        }

        if (passedEntrance)
        {
            pursuitIngressPhase = PursuitIngressPhase.ClearingEntrance;
        }

        // 普通平层门洞的队首若已取得穿门权却长期没有实际位移，说明
        // 门叶、门框或门内的人体碰撞正在阻塞它。此时不能永久持有队首，
        // 应退回外侧重新接近；有后续敌人时同时把自己让到队尾，避免整队
        // 被一个卡住的敌人锁死。三号屋入口仍沿用既有专用流程，确保
        // 已验证的进屋上楼与下楼分支不改变。
        bool crossingTimedOut = !usesDoor03Route && !passedEntrance && UpdatePursuitIngressHeadProgress(pursuitIngressDoor, isQueueHead);
        if (crossingTimedOut)
        {
            pursuitIngressCrossing = false;
            pursuitIngressPhase = PursuitIngressPhase.Approach;
            YieldPursuitIngressQueueHead(pursuitIngressDoor);
            queueIndex = Mathf.Max(0, ingressQueue.IndexOf(this));
            ingressDestination = center + normal * pursuitIngressSourceSide * (approachDistance + queueIndex * queueSeparation);
            ResetPursuitIngressHeadProgress();
            return true;
        }

        float interiorDepth = -currentSide * pursuitIngressSourceSide;
        float releaseDepth = Mathf.Max(Mathf.Max(0.2f, pursuitIngressReleaseDepth), bodyRadius + movementCollisionSkin);
        if (passedEntrance && interiorDepth >= releaseDepth && lateralDistance <= passageHalfWidth + bodyRadius)
        {
            UnregisterPursuitIngressWaiter();
            completedPursuitIngressDoor = pursuitIngressDoor;
            pursuitIngressDoor = null;
            pursuitIngressSourceSide = 0;
            pursuitIngressCrossing = false;
            pursuitIngressPhase = PursuitIngressPhase.None;
            return false;
        }

        return true;
    }

    private void ClearPursuitIngress()
    {
        UnregisterPursuitIngressWaiter();
        pursuitIngressDoor = null;
        completedPursuitIngressDoor = null;
        pursuitIngressSourceSide = 0;
        pursuitIngressCrossing = false;
        pursuitIngressPhase = PursuitIngressPhase.None;
        door03InteriorTurnPassed = false;
        ResetPursuitIngressHeadProgress();
    }

    internal static int ResolveDoor03ExteriorSourceSide(HouseThreeTraversalGeometry route)
    {
        if (route == null || !route.IsReady || route.entranceDoor == null)
        {
            return -1;
        }

        Vector3 inward = route.InteriorGate - route.DoorGate;
        inward.y = 0f;
        if (inward.sqrMagnitude <= 0.0001f)
        {
            return -1;
        }

        float interiorSide = Vector3.Dot(inward.normalized, route.entranceDoor.PassageNormal);
        if (interiorSide >= 0f)
        {
            return -1;
        }
        else
        {
            return 1;
        }
    }

    private System.Collections.ObjectModel.ReadOnlyCollection<VillagerController> RegisterPursuitIngressWaiter(DoorController door)
    {
        if (hasRegisterDoorway != door)
        {
            UnregisterPursuitIngressWaiter();
        }

        hasRegisterDoorway = door;
        return door.TraversalOccupancy.Register(this, pursuitIngressSourceSide);
    }

    private bool TryPromoteBlockingPursuitIngressWaiter(System.Collections.ObjectModel.ReadOnlyCollection<VillagerController> waiters)
    {
        VillagerController blocker = localAvoidanceModule.LastMovementBlockerEnemy;
        if (pursuitIngressDoor == null || !pursuitIngressDoor.TraversalOccupancy.TryPromoteForwardBlocker(this, blocker, pursuitIngressSourceSide))
        {
            return false;
        }

        ResetPursuitIngressHeadProgress();
        blocker.ResetPursuitIngressHeadProgress();
        if (EnemyCombatTimeline.IsRecord(this))
        {
            global::VillagerController argumentValue108 = this;
            // 按原顺序缓存的实参文字“门洞队首恢复”。
            string argumentValue109 = "门洞队首恢复";
            // 按原顺序缓存的实参文字“前方队员”。
            string argumentValue107 = "前方队员";
            // 分支选出的阻挡者的诊断敌人数量。
            int selectedValue106;
            if (blocker != null)
            {
                selectedValue106 = blocker.diagnosticEnemyNumber;
            }
            else
            {
                selectedValue106 = 0;
            }

            EnemyCombatTimeline.Record(argumentValue108, argumentValue109, CombatDiagnosticFields.Count(argumentValue107, selectedValue106));
        }

        return true;
    }

    private void YieldPursuitIngressQueueHead(DoorController door)
    {
        if (door != null)
        {
            door.TraversalOccupancy.QueueFirstYieldRow(this, pursuitIngressSourceSide);
        }
    }

    private void UnregisterPursuitIngressWaiter()
    {
        if (hasRegisterDoorway != null)
        {
            bool hasRelease = hasRegisterDoorway.ReleaseTraversal(doorwayTraversalToken, GameArchitecture.ReleaseReason.Cancel);
            // 旧占用可能已由通路清理，但角色后来又进入了等候队列。
            // 仅撤销没有新占用的等候登记，旧凭证不能误删新占用。
            if (!hasRelease && !hasRegisterDoorway.TraversalOccupancy.QueryToken(this).Valid)
            {
                hasRegisterDoorway.TraversalOccupancy.Release(this);
            }
        }

        doorwayTraversalToken = default;
        hasRegisterDoorway = null;
    }

    private void CleanupPursuitIngressWaiters()
    {
        if (pursuitIngressDoor != null)
        {
            pursuitIngressDoor.TraversalOccupancy.CleanupInvalidate();
        }
    }

    private static bool IsPursuitIngressDirectionAvailable(DoorController door, int sourceSide)
    {
        return door != null && door.TraversalOccupancy.DirectionAvailable(sourceSide);
    }

    /// <summary>
    /// 门洞方向锁只属于正在穿门的敌人，不能属于整条等候队列。
    /// 玩家反向离屋后，旧方向队列可能仍有尚未完成状态清理的成员；
    /// 若继续用“队列非空”维持方向锁，门内的新队首会永久停在门口。
    /// </summary>
    private bool UpdatePursuitIngressHeadProgress(DoorController door, bool isQueueHead)
    {
        if (!isQueueHead || door == null)
        {
            ResetPursuitIngressHeadProgress();
            return false;
        }

        if (pursuitIngressProgressDoor != door || float.IsNegativeInfinity(pursuitIngressLastProgressTime))
        {
            pursuitIngressProgressDoor = door;
            pursuitIngressProgressPosition = transform.position;
            pursuitIngressLastProgressTime = Time.time;
            return false;
        }

        float requiredProgress = Mathf.Max(0.02f, chaseProgressDistance);
        if (HorizontalDistance(transform.position, pursuitIngressProgressPosition) >= requiredProgress)
        {
            pursuitIngressProgressPosition = transform.position;
            pursuitIngressLastProgressTime = Time.time;
            return false;
        }

        return Time.time - pursuitIngressLastProgressTime >= Mathf.Max(1f, chaseProgressTimeout);
    }

    private void ResetPursuitIngressHeadProgress()
    {
        pursuitIngressProgressDoor = null;
        pursuitIngressProgressPosition = transform.position;
        pursuitIngressLastProgressTime = float.NegativeInfinity;
    }

    private bool IsPursuitIngressQueueHead()
    {
        if (pursuitIngressDoor == null)
        {
            return false;
        }

        CleanupPursuitIngressWaiters();
        var waiters = pursuitIngressDoor.TraversalOccupancy.ReadQueue(pursuitIngressSourceSide);
        return waiters.Count > 0 && waiters[0] == this;
    }

    public void MaintainChasePathRecoveryFacing()
    {
        if (!ShouldChasePlayer || agent == null)
        {
            return;
        }

        actionCoordinator.ExitCombatOccupancy();
        if (CurrentState != VillagerState.Chase)
        {
            BeginChase();
        }

        agent.isStopped = false;
        if (ctx != null)
        {
            ctx.TargetMoveSpeed = 0f;
        }

        UpdateCombatFacing();
    }

    public void MaintainIncompletePursuitArrival()
    {
        if (!ShouldChasePlayer || agent == null)
        {
            return;
        }

        actionCoordinator.ExitCombatOccupancy();
        if (CurrentState != VillagerState.Chase || CurrentMovementMode != EnemyMovementMode.StandingPathRootMotion)
        {
            BeginChase();
        }

        agent.isStopped = false;
        if (ctx != null)
        {
            ctx.TargetMoveSpeed = 0f;
        }

        UpdateCombatFacing();
    }

    private float tacticalBlockedSince;
    private float incompletePursuitStallSince;

    private bool TryRecoverIncompletePursuitArrival()
    {
        if (!HasIncompletePursuitArrival || agent == null)
        {
            incompletePursuitStallSince = 0f;
            return false;
        }

        if (incompletePursuitStallSince <= 0f)
        {
            incompletePursuitStallSince = Time.time;
        }

        if (Time.time < nextIncompletePursuitRepathTime)
        {
            return false;
        }

        nextIncompletePursuitRepathTime = Time.time + Mathf.Max(0.2f, incompletePursuitRepathInterval);
        agent.InvalidatePursuitResolutionCache();
        global::EnemyAIManager receiverValue110 = EnemyAIManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue110, null))
        {
            receiverValue110.InvalidatePursuitDestination(this);
        }

        bool stalledTooLong = Time.time - incompletePursuitStallSince >= 0.75f;
        if (stalledTooLong)
        {
            // 长时间停在追踪中待机时，清理卡死的入口缓存；正在主动排队的特殊通路由其队列超时逻辑接管。
            incompletePursuitStallSince = Time.time;
            ClearPursuitIngress();
            if (specialTraversal != null)
            {
                specialTraversal.NotifyStalledPursuitRecovery();
            }

            agent.CancelPath();
        }

        InvalidateChaseRefreshFrame();
        bool requested = RefreshChaseDestination();
        if (requested)
        {
            return true;
        }

        LeonController currentPlayer = Player;
        if (stalledTooLong && currentPlayer != null && agent.TryResolveReachableDestination(currentPlayer.transform.position, out Vector3 fallbackReachable))
        {
            agent.isStopped = false;
            return agent.SetDestination(fallbackReachable);
        }

        return agent.ForceRepath();
    }

    internal void ContinueTacticalCombat()
    {
        if (!ShouldChasePlayer || IsNavigationTraversalProtected)
        {
            return;
        }

        if (CurrentState != VillagerState.Chase || CurrentMovementMode != EnemyMovementMode.StandingPathRootMotion)
        {
            actionCoordinator.RequestAction(GameArchitecture.ActionKind.Chase, nameof(ContinueTacticalCombat));
        }

        UpdateChaseExecution();
    }

    public bool TryRecoverChasePath()
    {
        if (!ShouldChasePlayer || agent == null || !agent.enabled)
        {
            return false;
        }

        agent.InvalidatePursuitResolutionCache();
        global::EnemyAIManager receiverValue111 = EnemyAIManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue111, null))
        {
            receiverValue111.InvalidatePursuitDestination(this);
        }

        InvalidateChaseRefreshFrame();
        return RefreshChaseDestination();
    }

    private void EnsureBehaviorTreeRunning()
    {
        if (assassinationShowcaseIdle || behaviorTree == null || !behaviorTree.isActiveAndEnabled || behaviorTree.ExecutionStatus != BehaviorDesigner.Runtime.Tasks.TaskStatus.Inactive || (qteParticipant != null && qteParticipant.IsControllingEnemyAI))
        {
            return;
        }

        behaviorTree.EnableBehavior();
    }

    private void MaintainAssassinationShowcaseIdle()
    {
        if (behaviorTree != null && behaviorTree.ExecutionStatus != BehaviorDesigner.Runtime.Tasks.TaskStatus.Inactive)
        {
            behaviorTree.DisableBehavior();
        }

        if (CurrentState != VillagerState.Idle || CurrentMovementMode != EnemyMovementMode.FullyStopped)
        {
            BeginIdle();
        }

        animationPresenter.SetFloatValue(HashMoveX, 0f);
        animationPresenter.SetFloatValue(HashMoveY, 0f);
        animationPresenter.SetBoolean(HashSearchMode, false);
    }

    private LeonController ResolvePlayer()
    {
        global::EnemyAIManager receiverValue112 = EnemyAIManager.Instance;
        LeonController managerTarget;
        if (!global::System.Object.ReferenceEquals(receiverValue112, null))
        {
            managerTarget = receiverValue112.PlayerTarget;
        }
        else
        {
            managerTarget = default;
        }

        if (managerTarget != null)
        {
            cachedPlayer = managerTarget;
            return cachedPlayer;
        }

        if (cachedPlayer == null && Time.time >= nextPlayerRecoveryTime)
        {
            nextPlayerRecoveryTime = Time.time + 0.5f;
            cachedPlayer = FindFirstObjectByType<LeonController>();
        }

        return cachedPlayer;
    }

    private readonly List<GraphNode> spawnCandidate = new(128);
    /// <summary>是否等待中生成导航恢复。</summary>
    private bool waitingSpawnNavigationRestore;
    private void RecoverInvalidNavigationSpawn()
    {
        if (movementCollider == null || AstarPath.active == null || AstarPath.active.data == null || IsNavigationTorsoClear(transform.position))
        {
            return;
        }

        NNInfo nearest = AstarPath.active.GetNearest(transform.position, NearestNodeConstraint.Walkable);
        if (nearest.node == null)
        {
            return;
        }

        Vector3 origin = transform.position;
        // 按原顺序缓存的实参2f。
        float argumentValue115 = 2f;
        // 分支选出的寻路代理的导航图吸附距离。
        float selectedValue114;
        if (agent != null)
        {
            selectedValue114 = agent.graphSnapDistance;
        }
        else
        {
            selectedValue114 = 3f;
        }

        float maximumDistance = Mathf.Max(argumentValue115, selectedValue114);
        float bestDistanceSqr = maximumDistance * maximumDistance;
        Vector3 bestPosition = origin;
        bool found = false;
        global::NavigationQueryService query;
        if (EnemyAIManager.HasInstance)
        {
            query = EnemyAIManager.Instance.NavigationQuery;
        }
        else
        {
            query = null;
        }

        if (query == null || !query.RecoverCollection(origin, maximumDistance, spawnCandidate))
        {
            waitingSpawnNavigationRestore = true;
            return;
        }

        foreach (var node in spawnCandidate)
        {
            if (node == null || !node.Walkable || node.Area != nearest.node.Area)
            {
                continue;
            }

            Vector3 point = (Vector3)node.position;
            Vector3 offset = point - origin;
            if (Mathf.Abs(offset.y) > Mathf.Max(0.8f, groundProbeDistance))
            {
                continue;
            }

            float distanceSqr = offset.sqrMagnitude;
            if (distanceSqr >= bestDistanceSqr || !IsNavigationTorsoClear(point))
            {
                continue;
            }

            bestDistanceSqr = distanceSqr;
            bestPosition = point;
            found = true;
        }

        if (!found)
        {
            return;
        }

        motionExecutor.CommitPose(motionExecutor.CurrentToken, bestPosition, transform.rotation, true);
        Physics.SyncTransforms();
        SnapToGround();
    }

    private bool IsNavigationTorsoClear(Vector3 position)
    {
        return GroundMovementSolver.HasClearSpawnSpace(position);
    }

    private void RecoverManagerRegistration()
    {
        if (Time.time < nextManagerRegistrationTime)
        {
            return;
        }

        nextManagerRegistrationTime = Time.time + 0.5f;
        global::EnemyAIManager receiverValue117 = EnemyAIManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue117, null))
        {
            receiverValue117.RegisterEnemy(this);
        }
    }

    private void UpdateCrawlFacingBeforeAnimator()
    {
        if (CurrentMovementMode != EnemyMovementMode.CrawlCodeDriven || CurrentState != VillagerState.Crawl || ctx == null || !ctx.HasCrawlMoveIntent)
        {
            return;
        }

        Vector3 direction = lastStableCrawlMoveDirection;
        if (direction.sqrMagnitude <= 0.0001f && agent != null && agent.enabled && !agent.isStopped && agent.desiredDirection.sqrMagnitude > 0.0001f)
        {
            direction = agent.desiredDirection;
        }

        if (direction.sqrMagnitude <= 0.0001f && ctx.Player != null)
        {
            direction = ctx.Player.transform.position - transform.position;
        }

        direction.y = 0f;
        if (direction.sqrMagnitude <= 0.0001f)
        {
            return;
        }

        direction.Normalize();
        // 首次获得匍匐追击方向时先对齐身体，确保动画不会因进入状态
        // 时的旧朝向切入匍匐后退；之后的目标绕背只按速率平滑转向。
        if (!crawlFacingInitialized)
        {
            motionExecutor.CommitNormalOrientation(Quaternion.LookRotation(direction));
            crawlFacingInitialized = true;
            return;
        }

        RotateTowardsDirection(direction, ResolveCrawlFacingTurnRate());
    }

    void UpdateAnimator()
    {
        animationPresenter.UpdateAnimator();
    }

    private void UpdateActualMovementSample()
    {
        Vector3 currentPosition = transform.position;
        if (!actualMovementSampleInitialized)
        {
            actualMovementSamplePosition = currentPosition;
            actualMovementSampleInitialized = true;
            actualHorizontalMovementSpeed = 0f;
            return;
        }

        Vector3 displacement = currentPosition - actualMovementSamplePosition;
        displacement.y = 0f;
        float rawSpeed;
        if (Time.deltaTime > 0.0001f)
        {
            rawSpeed = displacement.magnitude / Time.deltaTime;
        }
        else
        {
            rawSpeed = 0f;
        }

        float response = 1f - Mathf.Exp(-Mathf.Max(1f, actualMovementSpeedResponse) * Time.deltaTime);
        actualHorizontalMovementSpeed = Mathf.Lerp(actualHorizontalMovementSpeed, rawSpeed, response);
        actualMovementSamplePosition = currentPosition;
    }

    private void UpdateStandingLocomotionVisibility(bool hasMoveIntent)
    {
        animationPresenter.UpdateStandingLocomotionVisibility(hasMoveIntent);
    }

    private void SetMovementDirection(float moveX, float moveY)
    {
        animationPresenter.SetMovementDirection(moveX, moveY);
    }

    private void UpdateHealthAnimationParameter()
    {
        animationPresenter.UpdateHealthAnimationParameter();
    }

    public void SetLODActive(bool active)
    {
        if (IsDead && active)
        {
            return;
        }

        if (IsActive == active)
        {
            return;
        }

        IsActive = active;
        if (!active)
        {
            global::EnemyAIManager receiverValue119 = EnemyAIManager.Instance;
            if (!global::System.Object.ReferenceEquals(receiverValue119, null))
            {
                receiverValue119.ReleaseCombatReservation(this);
            }

            ClearCombatEngagement(false);
        }

        if (agent != null)
        {
            if (!active)
            {
                agent.CancelPath();
            }

            agent.enabled = active;
        }

        if (anim != null)
        {
            animationPresenter.SetEnable(active);
        }

        if (behaviorTree != null)
        {
            if (active && !assassinationShowcaseIdle)
            {
                behaviorTree.EnableBehavior();
            }
            else
            {
                behaviorTree.DisableBehavior();
            }
        }
    }

    public void TakeDamage(float damage)
    {
        combatModule.TakeDamage(damage);
    }

    public void TakeDamage(float damage, Vector3 hitPoint)
    {
        combatModule.TakeDamage(damage, hitPoint);
    }

    public void TakeDamage(float damage, Vector3 hitPoint, HitboxType hitboxType)
    {
        combatModule.TakeDamage(damage, hitPoint, hitboxType);
    }

    public void TakeDamage(float damage, Vector3 hitPoint, HitboxType hitboxType, Vector3 hitNormal)
    {
        combatModule.TakeDamage(damage, hitPoint, hitboxType, hitNormal);
    }

    public void TakeBodyTechniqueDamage(float damage, Vector3 hitPoint)
    {
        combatModule.TakeBodyTechniqueDamage(damage, hitPoint);
    }

    public void BeginExternalKnockback(Vector3 direction, float distance, float duration)
    {
        direction.y = 0f;
        if (direction.sqrMagnitude <= 0.0001f || distance <= 0f || duration <= 0f)
        {
            return;
        }

        direction.Normalize();
        if (externalKnockbackRoutine != null)
        {
            StopCoroutine(externalKnockbackRoutine);
        }

        externalKnockbackRoutine = StartCoroutine(DriveExternalKnockback(direction, distance, duration));
    }

    private IEnumerator DriveExternalKnockback(Vector3 direction, float distance, float duration)
    {
        StopAndClearMovement();
        float elapsed = 0f;
        float previousDistance = 0f;
        while (elapsed < duration)
        {
            if (IsQTEControlled || IsNavigationTraversalProtected)
            {
                ClearCombatGroundMotion();
                break;
            }
            elapsed += Time.deltaTime;
            float normalized = Mathf.Clamp01(elapsed / duration);
            float eased = 1f - (1f - normalized) * (1f - normalized);
            float currentDistance = distance * eased;
            float deltaDistance = currentDistance - previousDistance;
            previousDistance = currentDistance;
            if (deltaDistance > 0f)
            {
                // 位移。体术/外部击退在贴身距离触发，忽略玩家胶囊避免被里昂挡住导致零位移。
                Vector3 displacement = direction * deltaDistance;
                ResetLastWallContact();
                MoveWithCollision(displacement, true, false, true);
                NativeWallContactInfo wallContact = GroundMovementSolver.LastWallContact;
                if (wallContact.hitWall && combatModule != null && !IsDead && !combatModule.NativeCombatActive)
                {
                    if (combatModule.TryBeginStandingWallImpact(wallContact))
                    {
                        CommitCombatGroundMotion(transform.rotation, 0f, out _);
                        externalKnockbackRoutine = null;
                        yield break;
                    }
                }
            }
            CommitCombatGroundMotion(transform.rotation, 0f, out _);

            yield return null;
        }

        externalKnockbackRoutine = null;
    }

    public void TakeHeavyFrontDamage(float damage, Vector3 hitPoint)
    {
        combatModule.TakeHeavyFrontDamage(damage, hitPoint);
    }

    private int ResolveStaggerLevel(HitboxType hitboxType, bool forcedHeavyStagger)
    {
        return combatModule.ResolveStaggerLevel(hitboxType, forcedHeavyStagger);
    }

    private bool ShouldTriggerCriticalStagger(HitboxType hitboxType, float damage)
    {
        return combatModule.ShouldTriggerCriticalStagger(hitboxType, damage);
    }

    private bool UsesSawmanHitToughness()
    {
        return combatModule.UsesSawmanHitToughness();
    }

    private float ResolveHitPoiseResistanceMultiplier()
    {
        return combatModule.ResolveHitPoiseResistanceMultiplier();
    }

    private float ResolveHitReactionThreshold()
    {
        return combatModule.ResolveHitReactionThreshold();
    }

    private int ResolveStaggerDirection(Vector3 hitNormal, Vector3 hitPoint)
    {
        return combatModule.ResolveStaggerDirection(hitNormal, hitPoint);
    }

    public bool CanSeePlayer()
    {
        return perceptionModule.CanSeePlayer();
    }

    private bool EvaluatePlayerVisibility()
    {
        return perceptionModule.EvaluatePlayerVisibility();
    }

    public bool CanAttack()
    {
        return combatModule.CanAttack();
    }

    public bool CanCrawlAttack()
    {
        return combatModule.CanCrawlAttack();
    }

    private void SetObservableState(VillagerState state, [System.Runtime.CompilerServices.CallerMemberName] string source = "", [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        actionCoordinator.SetObservableState(state, source, line);
    }

    public void PrepareForSpecialTraversal()
    {
        ClearCombatGroundMotion();
        // 特殊动作离开普通行走，立即释放入口让行登记与门洞占用。
        global::HouseThreeRegionNavigation receiverValue120 = // 特殊动作离开普通行走，立即释放入口让行登记与门洞占用。
 HouseThreeRegionNavigation.Current;
        if (!global::System.Object.ReferenceEquals(receiverValue120, null))
        {
            receiverValue120.ReleaseCharacter(this);
        }

        ClearPursuitIngress();
        // 旧攻击的结束回调不得恢复跨窗前的世界坐标。
        combatModule.AbandonAttackRestore();
        StopAndClearMovement();
    }

    public void CompleteTraversalAndResumeChase()
    {
        if (IsDead)
        {
            return;
        }

        if (IsQTEControlled || pendingHit || pendingCrawl || pendingStandUp)
        {
            SetMovementMode(EnemyMovementMode.FullyStopped);
            if (agent != null && agent.enabled)
            {
                agent.isStopped = true;
            }

            return;
        }

        if (BellWithdrawalModule.IsWithdrawing)
        {
            BellWithdrawalModule.RestartRouteAfterInterrupt();
            return;
        }

        SetObservableState(VillagerState.Chase);
        SetMovementMode(EnemyMovementMode.StandingPathRootMotion);
        if (agent != null && agent.enabled)
        {
            agent.isStopped = false;
        }

        InvalidateChaseRefreshFrame();
        RefreshChaseDestination();
    }

    public void StopAndClearMovement()
    {
        if (EnemyCombatTimeline.IsRecord(this))
        {
            EnemyCombatTimeline.Record(this, "停止并清路径", CombatDiagnosticFields.Text("原状态", EnemyCombatTimeline.Describe(CurrentState)), CombatDiagnosticFields.Text("原移动", EnemyCombatTimeline.Describe(CurrentMovementMode)));
        }

        if (CanLogMovementDiagnostic)
        {
            DiagLog("StopAndClear", "进入");
        }

        // 停止当前移动不等于放弃楼梯排队资格。电锯启动、威慑、攻击收尾等
        // 短动作都会调用本方法；若在这里注销，敌人会每次动作切换都掉到队尾，
        // 形成入口原地不动、后来者越过以及电锯敌人始终无法上楼的循环。
        if (agent != null)
        {
            agent.isStopped = true;
            agent.CancelPath();
        }

        if (ctx != null)
        {
            ctx.HasCrawlMoveIntent = false;
        }

        lastStableStandingMoveDirection = Vector3.zero;
        localAvoidanceModule.ClearDirectionAndSideState();
        lastStableCrawlMoveDirection = Vector3.zero;
        crawlFacingInitialized = false;
        animationPresenter.ResetMovementPresentationCache();
        standingRootMotionSpeed = 0f;
        hasStandingRootMotionSpeed = false;
        if (anim != null)
        {
            animationPresenter.SetFloatValue(HashMoveSpeed, 0f);
            animationPresenter.SetFloatValue(HashMoveX, 0f);
            animationPresenter.SetFloatValue(HashMoveY, 0f);
            animationPresenter.SetBoolean(HashWALK, false);
            animationPresenter.SetIntegerValue(HashTurnDir, 0);
        }
    }

    /// <summary>
    /// 停止寻路，但保留当前移动参数交给动画在后续帧平滑减速。
    /// 用于追击进入近战待命，避免行为树切换时跑步动画被瞬间切回待机。
    /// </summary>
    public void StopPathMovementWithAnimationBlend()
    {
        if (EnemyCombatTimeline.IsRecord(this))
        {
            EnemyCombatTimeline.Record(this, "淡出停步", CombatDiagnosticFields.Text("状态", EnemyCombatTimeline.Describe(CurrentState)));
        }

        if (CanLogMovementDiagnostic)
        {
            DiagLog("StopPathBlend", "进入");
        }

        if (agent != null)
        {
            agent.isStopped = true;
            agent.CancelPath();
        }

        if (ctx != null)
        {
            ctx.HasCrawlMoveIntent = false;
        }
    }

    public void BeginHit()
    {
        actionCoordinator.RequestAction(GameArchitecture.ActionKind.HitReaction, "兼容动作入口");
    }

    public void ConsumeHit()
    {
        combatModule.ConsumeHit();
    }

    public void BeginCrawl()
    {
        actionCoordinator.RequestAction(GameArchitecture.ActionKind.Crawl, "兼容动作入口");
    }

    public void RequestStandUp()
    {
        combatModule.RequestStandUp();
    }

    public void BeginStandUp()
    {
        actionCoordinator.RequestAction(GameArchitecture.ActionKind.GetUp, "兼容动作入口");
    }

    public void CompleteStandUp()
    {
        combatModule.CompleteStandUp();
    }

    public void CancelStandUpAndResumeCrawl()
    {
        combatModule.CancelStandUpAndResumeCrawl();
    }

    public void ForceCrawlPoseAfterQTE()
    {
        combatModule.ForceCrawlPoseAfterQTE();
    }

    private void PlayCrawlIdleImmediately()
    {
        animationPresenter.PlayCrawlIdleImmediately();
    }

    public bool BeginAttack()
    {
        return actionCoordinator.RequestAction(GameArchitecture.ActionKind.Attack, "兼容动作入口").HasAccept;
    }

    public bool BeginCrawlAttack()
    {
        return actionCoordinator.RequestAction(GameArchitecture.ActionKind.Attack, "兼容动作入口", true).HasAccept;
    }

    public void EndAttack()
    {
        combatModule.EndAttack();
    }

    public void EndCrawlAttack()
    {
        combatModule.EndCrawlAttack();
    }

    public void RestoreCrawlAfterAttack()
    {
        combatModule.RestoreCrawlAfterAttack();
    }

    public void BeginChase(bool notifyCombatEngaged = true)
    {
        actionCoordinator.BeginChase(notifyCombatEngaged);
    }

    public void BeginAlert()
    {
        actionCoordinator.BeginAlert();
    }

    public void UpdateAlertFacing()
    {
        perceptionModule.UpdateAlertFacing();
    }

    public void BeginCombatHold()
    {
        actionCoordinator.BeginCombatHold();
    }

    public void UpdateCombatFacing()
    {
        actionCoordinator.UpdateCombatFacing();
    }

    public void BeginPatrol()
    {
        actionCoordinator.BeginPatrol();
    }

    public void BeginStationaryPatrol(float signedTurnAngle)
    {
        actionCoordinator.BeginStationaryPatrol(signedTurnAngle);
    }

    public void ReleaseStationaryPatrolTurn()
    {
        actionCoordinator.ReleaseStationaryPatrolTurn();
    }

    public void UpdateStationaryPatrolFacing(Quaternion targetRotation)
    {
        actionCoordinator.UpdateStationaryPatrolFacing(targetRotation);
    }

    public void EndStationaryPatrol()
    {
        actionCoordinator.EndStationaryPatrol();
    }

    public void BeginIdle()
    {
        actionCoordinator.BeginIdle();
    }

    public void SetPatrolTarget(Vector3 target)
    {
        actionCoordinator.SetPatrolTarget(target);
    }

    public void ClearPatrolTarget()
    {
        actionCoordinator.ClearPatrolTarget();
    }

    internal void ConfigureVillagePatrolPost(ChapterWaveConfiguration.VillagePatrolPost post, Vector3 resolvedSpawnPosition, Quaternion resolvedSpawnRotation)
    {
        if (actionCoordinator != null)
        {
            actionCoordinator.ConfigureVillagePatrolPost(post, resolvedSpawnPosition, resolvedSpawnRotation);
        }
    }

    internal void UpdateVillageSuspicionFacing()
    {
        if (perceptionModule != null)
        {
            perceptionModule.UpdateVillageSuspicionFacing();
        }
    }

    internal void FaceLookPosition(Vector3 targetPosition, float turnSpeed)
    {
        FacePosition(targetPosition, turnSpeed);
    }

    public void BeginDeath()
    {
        actionCoordinator.BeginDeath();
    }

    private void ApplyDeathAnimatorParameters()
    {
        animationPresenter.ApplyDeathAnimatorParameters();
    }

    public void ClearActionParameters()
    {
        combatModule.ClearActionParameters();
    }

    private static int GetPatrolTurnDirection(float signedTurnAngle)
    {
        if (Mathf.Abs(signedTurnAngle) >= 135f)
        {
            return 3;
        }

        if (signedTurnAngle < 0f)
        {
            return 1;
        }
        else
        {
            return 2;
        }
    }

    private bool IsPlayerWithinBodyContactRange()
    {
        return combatModule.IsPlayerWithinBodyContactRange();
    }

    private bool CanEngagePlayerAtCloseRange()
    {
        return combatModule.CanEngagePlayerAtCloseRange();
    }

    private bool IsPlayerWithinAttackStartRange()
    {
        return combatModule.IsPlayerWithinAttackStartRange();
    }

    private bool IsPlayerWithinCombatHoldRange()
    {
        return combatModule.IsPlayerWithinCombatHoldRange();
    }

    private bool IsPlayerWithinCombatVerticalRange(LeonController player)
    {
        return combatModule.IsPlayerWithinCombatVerticalRange(player);
    }

    private bool RequiresNavigationTraversalToPlayer()
    {
        LeonController player = Player;
        if (player == null)
        {
            return false;
        }

        // 隔着已打开的门能看见玩家，不代表已经完成出门。
        // 门洞队员和跨区域敌人必须先完成通路，不能把室内兜底位置
        // 当作稳定包围槽而切到待命，停住后便不会再刷新队首阶段。
        if (pursuitIngressDoor != null || TryResolveCurrentPursuitRegions(player.transform.position, out int /* 敌人区域。 */ enemyRegion, out int /* 目标区域。 */ targetRegion) && enemyRegion != targetRegion)
        {
            return true;
        }

        if (specialTraversal != null && specialTraversal.RequiresNavigationTraversal)
        {
            return true;
        }

        if (!IsPlayerWithinCombatVerticalRange(player))
        {
            return true;
        }

        float lineCheckDistance = Mathf.Max(sightRange, Vector3.Distance(transform.position, player.transform.position) + 1f);
        if (fullyAwareOfPlayer && !HasClearLineToPlayer(false, lineCheckDistance))
        {
            return true;
        }

        if (IsPlayerWithinBodyContactRange())
        {
            return false;
        }

        float passageProbeRadius = Mathf.Max(doorOpenProbeRadius + 0.6f, directApproachStoppingDistance);
        if (DoorController.IsInsideOpenPassage(transform.position, passageProbeRadius) || DoorController.IsInsideOpenPassage(player.transform.position, passageProbeRadius))
        {
            return true;
        }

        Vector3 offset = player.transform.position - transform.position;
        offset.y = 0f;
        float distance = offset.magnitude;
        float stoppingDistance = Mathf.Max(0.1f, directApproachStoppingDistance);
        if (distance <= stoppingDistance)
        {
            return false;
        }

        Vector3 approachPoint = transform.position + offset / distance * (distance - stoppingDistance);
        approachPoint.y = Mathf.Lerp(transform.position.y, player.transform.position.y, (distance - stoppingDistance) / distance);
        return !CanMoveDirectlyToNavigationPoint(approachPoint);
    }

    private bool RequiresDirectNavigationTraversalToPlayer()
    {
        LeonController player = Player;
        if (player == null)
        {
            return false;
        }

        if (!IsPlayerWithinCombatVerticalRange(player))
        {
            return true;
        }

        float passageProbeRadius = Mathf.Max(doorOpenProbeRadius + 0.6f, directApproachStoppingDistance);
        return DoorController.IsInsideOpenPassage(transform.position, passageProbeRadius) || DoorController.IsInsideOpenPassage(player.transform.position, passageProbeRadius);
    }

    private bool IsStandingAttackSurfaceStable()
    {
        return GroundMovementSolver.IsStandingAttackSurfaceStable();
    }

    private bool HasAttackRecoveryGroundSupport()
    {
        return GroundMovementSolver.HasAttackRecoveryGroundSupport();
    }

    private void CaptureAttackRecoveryAnchor()
    {
        combatModule.CaptureAttackRecoveryAnchor();
    }

    private bool IsFacingPlayerForAttack()
    {
        return combatModule.IsFacingPlayerForAttack();
    }

    private bool IsFacingPlayerForCrawlAttack()
    {
        return combatModule.IsFacingPlayerForCrawlAttack();
    }

    private Vector3 GetHorizontalVectorToPlayerBody(LeonController player)
    {
        return combatModule.GetHorizontalVectorToPlayerBody(player);
    }

    private bool HasClearLineToPlayer(bool requireSightAngle, float maximumDistance)
    {
        return perceptionModule.HasClearLineToPlayer(requireSightAngle, maximumDistance);
    }

    public HitboxType ResolveFallbackHitboxType(Vector3 hitPoint)
    {
        return combatModule.ResolveFallbackHitboxType(hitPoint);
    }

    private bool IsPlayerWithinChaseDisengageRange(LeonController player)
    {
        if (player == null)
        {
            return false;
        }

        Vector3 offset = player.transform.position - transform.position;
        offset.y = 0f;
        return offset.sqrMagnitude <= chaseDisengageRange * chaseDisengageRange;
    }

    private void ClearCombatEngagement(bool preserveInvestigation)
    {
        perceptionModule.ClearCombatEngagement(preserveInvestigation);
    }

    private void UpdateAwareness()
    {
        perceptionModule.UpdateAwareness();
    }

    private void BecomeFullyAwareOfPlayer()
    {
        perceptionModule.BecomeFullyAwareOfPlayer();
    }

    public void ReceiveSharedCombatAlert(Vector3 playerPosition)
    {
        perceptionModule.ReceiveSharedCombatAlert(playerPosition);
    }

    /// <summary>
    /// 记录玩家跨区域版本。真正的路径切换在敌人自己的更新中执行，
    /// 这样三号门与楼梯专用流程可以把刷新延迟到安全出口，而不会被
    /// 管理器更新顺序从中间打断。
    /// </summary>
    public void ReceivePursuitRegionChange(int regionVersion, Vector3 playerPosition)
    {
        if (regionVersion <= pendingPursuitRegionVersion || IsDead)
        {
            return;
        }

        pendingPursuitRegionVersion = regionVersion;
        pendingPursuitRegionPlayerPosition = playerPosition;
    }

    private void ApplyPendingPursuitRegionChange()
    {
        if (pendingPursuitRegionVersion <= appliedPursuitRegionVersion || IsDead || IsQTEControlled)
        {
            return;
        }

        if (!combatEngaged || IsVillageEntranceCombatLocked)
        {
            appliedPursuitRegionVersion = pendingPursuitRegionVersion;
            return;
        }

        // 普通门已经取得穿越权时先完成到另一侧的释放，避免在门洞
        // 中央反向后同时占用两个方向。下一帧会从真实区域重建路线。
        if (pursuitIngressDoor != null && pursuitIngressCrossing)
        {
            return;
        }

        appliedPursuitRegionVersion = pendingPursuitRegionVersion;
        perceptionModule.UpdateRegionMemory(pendingPursuitRegionPlayerPosition);
        if (pursuitIngressDoor != null || completedPursuitIngressDoor != null)
        {
            ClearPursuitIngress();
        }

        global::EnemyAIManager receiverValue125 = EnemyAIManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue125, null))
        {
            receiverValue125.InvalidatePursuitDestination(this);
        }

        if (agent == null)
        {
            agent = GetComponent<PathAgent>();
        }

        if (agent != null && agent.enabled)
        {
            agent.InvalidatePursuitResolutionCache();
            agent.isStopped = false;
        }

        if (combatEngaged && (combatHoldActive || CurrentState != VillagerState.Chase || CurrentMovementMode != EnemyMovementMode.StandingPathRootMotion))
        {
            BeginChase(false);
        }
    }

    public void ReceiveVillagePursuitOrder(Vector3 playerPosition)
    {
        perceptionModule.ReceiveVillagePursuitOrder(playerPosition);
    }

    public void ReceiveGunshot(Vector3 position)
    {
        perceptionModule.ReceiveGunshot(position);
    }

    public bool UpdateInvestigation()
    {
        return perceptionModule.UpdateInvestigation();
    }

    private Vector3 GetCurrentCombatTarget()
    {
        if (HasSiegeBreachOrder)
        {
            return door03TraversalRoute.ExteriorGate;
        }
        LeonController player = Player;
        if (player == null)
        {
            return lastKnownPlayerPosition;
        }

        Vector3 targetPosition;
        if (combatEngaged || fullyAwareOfPlayer)
        {
            targetPosition = player.transform.position;
        }
        else
        {
            targetPosition = lastKnownPlayerPosition;
        }

        EnemyAIManager manager = EnemyAIManager.Instance;
        if (IsCrowdBypassing)
        {
            return localAvoidanceModule.CrowdBypassDestination;
        }

        if (fullyAwareOfPlayer && manager != null)
        {
            if (ShouldUseCloseDirectPursuitTarget())
            {
                return player.transform.position;
            }

            return manager.GetCombatDestination(this, targetPosition);
        }

        if (fullyAwareOfPlayer && ShouldUseCloseDirectPursuitTarget())
        {
            return player.transform.position;
        }

        return targetPosition;
    }

    private bool TryResolveCloseDirectPursuitDirection(out Vector3 direction)
    {
        direction = Vector3.zero;
        if (HasSiegeBreachOrder || pursuitIngressDoor != null || !ShouldUseCloseDirectPursuitTarget() || RequiresNavigationTraversalToPlayer())
        {
            return false;
        }

        LeonController player = Player;
        if (player == null)
        {
            return false;
        }

        Vector3 offset = player.transform.position - transform.position;
        offset.y = 0f;
        float distance = offset.magnitude;
        if (distance <= 0.0001f)
        {
            return false;
        }

        direction = offset / distance;
        return true;
    }

    private bool ShouldUseCloseDirectPursuitTarget()
    {
        LeonController player = Player;
        if (player == null || IsCrowdBypassing || !combatEngaged || !IsPlayerWithinCombatVerticalRange(player) || IsPlayerWithinAttackStartRange())
        {
            return false;
        }

        // 外平台的木板接缝必须由当前导航段持续控制。接缝高度和视线的微小
        // 变化会让近距离直追逐帧开关，清空路径后又回头追旧入口，导致反复转身。
        // 到达导航末端后仍可按原有实体支撑检查接近目标。
        var region = HouseThreeRegionNavigation.Current;
        if (region != null && region.TreadRegion(transform.position) == VillageTraversalRegion.SecondFloorOuterPlatform)
        {
            if (agent != null && agent.CurrentPathState != PathAgentState.Arrived)
            {
                return false;
            }

            float platformDirectRange = Mathf.Max(1.6f, attackStartRange + 0.25f);
            if (HorizontalDistance(transform.position, player.transform.position) > platformDirectRange ||
                !HasContinuousSteppedNavigationGround(player.transform.position))
            {
                return false;
            }
        }

        Vector3 offset = player.transform.position - transform.position;
        offset.y = 0f;
        float directRange = Mathf.Max(1f, closeDirectPursuitRange);
        if (offset.sqrMagnitude > directRange * directRange)
        {
            return false;
        }

        EnemyAIManager manager = EnemyAIManager.Instance;
        return manager == null || manager.ShouldUseDirectPressurePursuit(this, player.transform.position);
    }

    internal float CalculateStandingAdvanceSpeed(float animationParameter)
    {
        float baseline = ctx.MoveSpeedToAgentSpeed(animationParameter);
        var player = ctx.Player;
        if (!player || CurrentState != VillagerState.Chase)
        {
            return baseline;
        }

        Vector3 interval = player.transform.position - transform.position;
        interval.y = 0f;
        float pullOpenSpeed = Mathf.Max(0f, Vector3.Dot(player.HorizontalSpeed, interval.normalized));
        float walkCatchUpSpeed = Mathf.Max(2.05f, Mathf.Min(3.45f, pullOpenSpeed + .22f));
        float cruiseSpeed;
        if (player.IsEffectiveSprinting)
        {
            cruiseSpeed = Mathf.Lerp(2.05f, Mathf.Clamp(pullOpenSpeed + .18f, 2.05f, player.runSpeed + .18f), Mathf.InverseLerp(3f, 8f, interval.magnitude));
        }
        else
        {
            cruiseSpeed = walkCatchUpSpeed;
        }

        return baseline * cruiseSpeed / EnemyContext.StandingChaseAgentSpeed;
    }

    private float GetTargetMoveSpeed()
    {
        if (CurrentState != VillagerState.Chase && CurrentState != VillagerState.Alert)
        {
            return ctx.TargetMoveSpeed;
        }

        float normalizedTime = Mathf.Clamp01((Time.time - chaseStartedTime) / chaseAccelerationDuration);
        float requestedSpeed = ctx.ClampStandingMoveParameter(chaseSpeed);
        if (chainsawBridge != null)
        {
            float healthRatio;
            if (maxHealth > 0f)
            {
                healthRatio = Mathf.Clamp01(currentHealth / maxHealth);
            }
            else
            {
                healthRatio = 0f;
            }

            requestedSpeed = ctx.ClampStandingMoveParameter(chainsawBridge.ResolveChaseMoveSpeed(requestedSpeed, PlayerDistance, healthRatio));
        }

        float startSpeed = ctx.ClampStandingMoveParameter(chaseStartMoveSpeed);
        float targetSpeed = Mathf.SmoothStep(startSpeed, Mathf.Clamp(requestedSpeed, 0.1f, ctx.MaximumStandingMoveParameter), normalizedTime);
        EnemyAIManager manager = EnemyAIManager.Instance;
        if (manager != null && manager.TryReadTacticalMovement(this, out var movement) &&
            (movement == EnemyAIManager.TacticalMovement.Circle || movement == EnemyAIManager.TacticalMovement.Yield))
        {
            targetSpeed = Mathf.Min(targetSpeed, Mathf.Max(patrolSpeed, 0.35f));
        }

        targetSpeed *= combatModule.CalculateStaggerRestoreMultiplier();
        targetSpeed = ctx.ClampStandingMoveParameter(targetSpeed);
        ctx.TargetMoveSpeed = targetSpeed;
        return targetSpeed;
    }

    private void FacePlayerImmediately()
    {
        if (Player == null)
        {
            return;
        }

        Vector3 direction = Player.transform.position - transform.position;
        direction.y = 0f;
        if (direction.sqrMagnitude > 0.01f)
        {
            motionExecutor.CommitNormalOrientation(Quaternion.LookRotation(direction.normalized));
        }
    }

    private void FacePosition(Vector3 targetPosition, float turnSpeed)
    {
        Vector3 direction = targetPosition - transform.position;
        direction.y = 0f;
        if (direction.sqrMagnitude <= 0.01f)
        {
            return;
        }

        Quaternion targetRotation = Quaternion.LookRotation(direction.normalized);
        motionExecutor.CommitNormalOrientation(Quaternion.Slerp(transform.rotation, targetRotation, Time.deltaTime * turnSpeed));
    }

    internal void EnsureRuntimeHitboxCoverage()
    {
        if (anim == null)
        {
            anim = GetComponent<Animator>();
        }
        if (AnimatorBoneBindings.Resolve(anim, HumanBodyBones.Head) == null)
        {
            return;
        }

        int hitboxLayer = LayerMask.NameToLayer("EnemyHitbox");
        if (hitboxLayer < 0)
        {
            return;
        }

        Vector3 headCenter = Vector3.zero;
        if (!anim.isHuman)
        {
            Transform head = AnimatorBoneBindings.Resolve(anim, HumanBodyBones.Head);
            Transform neck = AnimatorBoneBindings.Resolve(anim, HumanBodyBones.Neck);
            if (neck != null)
            {
                headCenter = head.InverseTransformVector((head.position - neck.position).normalized * 0.06f);
            }
            HumanBodyBones chestEnd = HumanBodyBones.Head;
            if (neck != null)
            {
                chestEnd = HumanBodyBones.Neck;
            }
            ConfigureRuntimeBoneCapsule(HumanBodyBones.Chest, chestEnd, HitboxType.Chest, 0.18f, hitboxLayer);
        }
        else
        {
            ConfigureRuntimeCapsule(HumanBodyBones.Chest, HitboxType.Chest, 0.18f, 0.35f, new Vector3(0f, 0.1f, 0f), hitboxLayer);
        }

        ConfigureRuntimeSphere(HumanBodyBones.Head, HitboxType.Head, 0.12f, headCenter, hitboxLayer);
        ConfigureRuntimeCapsule(HumanBodyBones.Hips, HitboxType.Pelvis, 0.16f, 0.25f, Vector3.zero, hitboxLayer);
        ConfigureRuntimeBoneCapsule(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HitboxType.LeftArm, 0.10f, hitboxLayer);
        ConfigureRuntimeBoneCapsule(HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, HitboxType.LeftArm, 0.10f, hitboxLayer);
        ConfigureRuntimeBoneCapsule(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HitboxType.RightArm, 0.10f, hitboxLayer);
        ConfigureRuntimeBoneCapsule(HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, HitboxType.RightArm, 0.10f, hitboxLayer);
        ConfigureRuntimeHandSphere(HumanBodyBones.LeftHand, HitboxType.LeftArm, 0.09f, hitboxLayer);
        ConfigureRuntimeHandSphere(HumanBodyBones.RightHand, HitboxType.RightArm, 0.09f, hitboxLayer);
        if (!anim.isHuman)
        {
            ConfigureRuntimeBoneCapsule(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HitboxType.LeftLeg, 0.1f, hitboxLayer);
            ConfigureRuntimeBoneCapsule(HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HitboxType.LeftLeg, 0.095f, hitboxLayer);
            ConfigureRuntimeBoneCapsule(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HitboxType.RightLeg, 0.1f, hitboxLayer);
            ConfigureRuntimeBoneCapsule(HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HitboxType.RightLeg, 0.095f, hitboxLayer);
            return;
        }
        ConfigureRuntimeLimb(HumanBodyBones.LeftUpperLeg, HitboxType.LeftLeg, 0.1f, 0.38f, -0.1f, hitboxLayer);
        ConfigureRuntimeLimb(HumanBodyBones.LeftLowerLeg, HitboxType.LeftLeg, 0.095f, 0.4f, -0.12f, hitboxLayer);
        ConfigureRuntimeLimb(HumanBodyBones.RightUpperLeg, HitboxType.RightLeg, 0.1f, 0.38f, -0.1f, hitboxLayer);
        ConfigureRuntimeLimb(HumanBodyBones.RightLowerLeg, HitboxType.RightLeg, 0.095f, 0.4f, -0.12f, hitboxLayer);
    }

    private void ConfigureRuntimeSphere(HumanBodyBones bone, HitboxType type, float radius, Vector3 center, int layer)
    {
        Transform target = AnimatorBoneBindings.Resolve(anim, bone);
        if (target == null)
        {
            return;
        }

        SphereCollider hitCollider = target.GetComponent<SphereCollider>();
        if (hitCollider == null)
        {
            hitCollider = target.gameObject.AddComponent<SphereCollider>();
        }

        hitCollider.radius = ToBoneColliderRadius(target, radius);
        hitCollider.center = center;
        hitCollider.isTrigger = true;
        ConfigureRuntimeHitbox(target, type, layer);
    }

    private void ConfigureRuntimeCapsule(HumanBodyBones bone, HitboxType type, float radius, float height, Vector3 center, int layer)
    {
        Transform target = AnimatorBoneBindings.Resolve(anim, bone);
        if (target == null)
        {
            return;
        }

        CapsuleCollider hitCollider = target.GetComponent<CapsuleCollider>();
        if (hitCollider == null)
        {
            hitCollider = target.gameObject.AddComponent<CapsuleCollider>();
        }

        float localRadius = ToBoneColliderRadius(target, radius);
        float axisScale = Mathf.Max(0.0001f, Mathf.Abs(target.lossyScale.y));
        hitCollider.radius = localRadius;
        hitCollider.height = Mathf.Max(height / axisScale, localRadius * 2f);
        hitCollider.center = center;
        hitCollider.direction = 1;
        hitCollider.isTrigger = true;
        ConfigureRuntimeHitbox(target, type, layer);
    }

    private void ConfigureRuntimeLimb(HumanBodyBones bone, HitboxType type, float radius, float height, float centerY, int layer)
    {
        ConfigureRuntimeCapsule(bone, type, radius, height, new Vector3(0f, centerY, 0f), layer);
    }

    private void ConfigureRuntimeBoneCapsule(HumanBodyBones bone, HumanBodyBones nextBone, HitboxType type, float radius, int layer)
    {
        Transform current = AnimatorBoneBindings.Resolve(anim, bone);
        Transform next = AnimatorBoneBindings.Resolve(anim, nextBone);
        if (current == null || next == null)
        {
            return;
        }

        Vector3 localOffset = current.InverseTransformPoint(next.position);
        float boneLength = localOffset.magnitude;
        if ((next.position - current.position).sqrMagnitude < 0.000001f)
        {
            return;
        }

        Vector3 center = localOffset * 0.5f;
        float absX = Mathf.Abs(localOffset.x);
        float absY = Mathf.Abs(localOffset.y);
        float absZ = Mathf.Abs(localOffset.z);
        int direction;
        if (absX >= absY && absX >= absZ)
        {
            direction = 0;
        }
        else
        {
            // 分支选出的1。
            int selectedValue129;
            if (absY >= absZ)
            {
                selectedValue129 = 1;
            }
            else
            {
                selectedValue129 = 2;
            }

            direction = (selectedValue129);
        }

        // height（高度）：使用位置：作为 Mathf.Max(float, float) 的参数。
        float localRadius = ToBoneColliderRadius(current, radius);
        float height = boneLength + localRadius;
        CapsuleCollider hitCollider = current.GetComponent<CapsuleCollider>();
        if (hitCollider == null)
        {
            hitCollider = current.gameObject.AddComponent<CapsuleCollider>();
        }

        hitCollider.radius = localRadius;
        hitCollider.height = Mathf.Max(height, localRadius * 2f);
        hitCollider.center = center;
        hitCollider.direction = direction;
        hitCollider.isTrigger = true;
        ConfigureRuntimeHitbox(current, type, layer);
    }

    private void ConfigureRuntimeHandSphere(HumanBodyBones bone, HitboxType type, float radius, int layer)
    {
        Transform target = AnimatorBoneBindings.Resolve(anim, bone);
        if (target == null)
        {
            return;
        }

        SphereCollider hitCollider = target.GetComponent<SphereCollider>();
        if (hitCollider == null)
        {
            hitCollider = target.gameObject.AddComponent<SphereCollider>();
        }

        hitCollider.radius = ToBoneColliderRadius(target, radius);
        hitCollider.center = Vector3.zero;
        hitCollider.isTrigger = true;
        ConfigureRuntimeHitbox(target, type, layer);
    }

    private static float ToBoneColliderRadius(Transform bone, float radius)
    {
        // 原版骨架节点的缩放可能为 100，命中尺寸按场景米数配置。
        Vector3 scale = bone.lossyScale;
        float largestAxis = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
        return radius / Mathf.Max(0.0001f, largestAxis);
    }

    private static void ConfigureRuntimeHitbox(Transform target, HitboxType type, int layer)
    {
        target.gameObject.layer = layer;
        EnemyHitbox hitbox = target.GetComponent<EnemyHitbox>();
        if (hitbox == null)
        {
            hitbox = target.gameObject.AddComponent<EnemyHitbox>();
        }

        hitbox.hitboxType = type;
    }

    /// <summary>
    /// 播放敌人语音（带冷却和并发限制）
    /// 死亡语音可以抢占普通受击冷却
    /// </summary>
    private void PlayVoice(ZombieVoiceType voiceType)
    {
        animationPresenter.PlayVoice(voiceType);
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.red;
        float bodyReach;
        if (colliderCtrl != null)
        {
            bodyReach = colliderCtrl.GetMaximumHorizontalReach();
        }
        else
        {
            bodyReach = 0.35f;
        }

        Gizmos.DrawWireSphere(transform.position, bodyReach + attackContactPadding);
        Gizmos.color = Color.magenta;
        Gizmos.DrawWireSphere(transform.position, attackStartRange);
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(transform.position, patrolRadius);
    }

    void OnAttackComplete()
    {
        combatModule.HandleOnAttackComplete();
    }

    public void NotifyAttackStateMachineExited()
    {
        combatModule.NotifyAttackStateMachineExited();
    }

    public void NotifyCrawlAttackStateExited()
    {
        combatModule.NotifyCrawlAttackStateExited();
    }

    void OnAttackStateMachineExit()
    {
        combatModule.HandleOnAttackStateMachineExit();
    }

    void OnCrawlAttackExit()
    {
        combatModule.HandleOnCrawlAttackExit();
    }

    void OnColliderStand()
    {
        combatModule.HandleOnColliderStand();
    }

    void OnColliderCrawl()
    {
        combatModule.HandleOnColliderCrawl();
    }

    void OnColliderDisable()
    {
        combatModule.HandleOnColliderDisable();
    }

    void OnHitComplete()
    {
        combatModule.HandleOnHitComplete();
    }

    private void UpdateStandingHitCompletion()
    {
        combatModule.UpdateStandingHitCompletion();
    }

    public void NotifyHitStateMachineExited()
    {
        combatModule.NotifyHitStateMachineExited();
    }

    void OnHitStateMachineExit()
    {
        combatModule.HandleOnHitStateMachineExit();
    }

    void OnStandUpComplete()
    {
        combatModule.HandleOnStandUpComplete();
    }

    public void NotifyStandUpStateExited()
    {
        combatModule.NotifyStandUpStateExited();
    }

    void OnStandUpStateExit()
    {
        combatModule.HandleOnStandUpStateExit();
    }

    void OnAttackHit()
    {
        combatModule.HandleOnAttackHit();
    }

    void OnParryWindowOpen()
    {
        combatModule.HandleOnParryWindowOpen();
    }

    void OnParryWindowClose()
    {
        combatModule.HandleOnParryWindowClose();
    }

    void OnAttackFirstHit()
    {
        combatModule.HandleOnAttackFirstHit();
    }

    void OnAttackSecondHit()
    {
        combatModule.HandleOnAttackSecondHit();
    }

    void TryApplyAttackHit(int hitIndex)
    {
        combatModule.TryApplyAttackHit(hitIndex);
    }

    private void ApplyKnifeParryStagger(bool perfect)
    {
        combatModule.ApplyKnifeParryStagger(perfect);
    }

    private void UpdateStandingAttackHitFallback()
    {
        combatModule.UpdateStandingAttackHitFallback();
    }

    private static bool IsStandingAttackAnimation(AnimatorStateInfo stateInfo)
    {
        return EnemyCombatModule.IsStandingAttackAnimation(stateInfo);
    }

    private bool TryApplyFriendlyFire(Vector3 origin, Vector3 forward, float baseDamage)
    {
        return combatModule.TryApplyFriendlyFire(origin, forward, baseDamage);
    }

    void OnAnimatorMove()
    {
        if (combatModule != null && (combatModule.NativeCombatActive || combatModule.NativeDeathActive))
        {
            return;
        }
        if (anim == null)
        {
            return;
        }
        if (IsCombatFalling && !IsQTEControlled)
        {
            return;
        }

        Vector3 deltaPos = anim.deltaPosition;
        // 刺杀时只消费动画提供的水平位移，垂直方向仍由贴地锁定负责。
        // 其他快速反应事件继续由配对协调器完全控制位置。
        if (qteGroundLocked)
        {
            if (qteParticipant != null && qteParticipant.ShouldConsumeAssassinationRootMotion)
            {
                deltaPos.y = 0f;
                motionExecutor.CommitNormalPosition(transform.position + deltaPos);
            }

            MaintainGroundContact();
            return;
        }

        Vector3 diagPrePos = transform.position;
        switch (CurrentMovementMode)
        {
            case EnemyMovementMode.FullyStopped:
                MaintainGroundContact();
                break;
            case EnemyMovementMode.StandingPathRootMotion:
            {
                Vector3 standingDelta = deltaPos;
                standingDelta.y = 0f;
                if (UsesNativeStandingStride)
                {
                    // 根位移与支撑脚使用同一帧姿势，避开上一帧步幅滞后造成的滑动。
                    float stride = standingDelta.magnitude;
                    if (animationPresenter.HasRevivedGait)
                    {
                        stride = animationPresenter.RevivedGaitStride;
                    }
                    UpdateCodeDrivenMovement(stride);
                    break;
                }
                float sampledSpeed;
                if (Time.deltaTime > 0.0001f)
                {
                    sampledSpeed = standingDelta.magnitude / Time.deltaTime;
                }
                else
                {
                    sampledSpeed = 0f;
                }

                if (sampledSpeed > 0.001f && !float.IsNaN(sampledSpeed) && !float.IsInfinity(sampledSpeed))
                {
                    standingRootMotionSpeed = Mathf.Lerp(standingRootMotionSpeed, sampledSpeed, 1f - Mathf.Exp(-16f * Time.deltaTime));
                    hasStandingRootMotionSpeed = true;
                }
                else if (hasStandingRootMotionSpeed)
                {
                    standingRootMotionSpeed = Mathf.MoveTowards(standingRootMotionSpeed, 0f, 12f * Time.deltaTime);
                }

                break;
            }

            case EnemyMovementMode.ActionRootMotion:
                deltaPos.y = 0f;
                bool strictAttackCollision = CurrentState == VillagerState.Attack || CurrentState == VillagerState.CrawlAttack
                    || CurrentState == VillagerState.Staggered;
                if (CurrentState == VillagerState.Attack)
                {
                    deltaPos = combatModule.AdjustStandingKnifeRootMotion(deltaPos);
                }

                bool checkStaggerWallImpact = CurrentState == VillagerState.Staggered && !IsDead;
                if (checkStaggerWallImpact)
                {
                    ResetLastWallContact();
                }

                if (!TryExecuteStairActionDisplacement(deltaPos))
                {
                    MoveWithCollision(deltaPos, strictAttackCollision);
                }

                NativeWallContactInfo staggerWallContact = GroundMovementSolver.LastWallContact;
                if (checkStaggerWallImpact && staggerWallContact.hitWall && combatModule != null && !combatModule.NativeCombatActive)
                {
                    combatModule.TryBeginStandingWallImpact(staggerWallContact);
                }

                MaintainGroundContact();
                break;
            case EnemyMovementMode.CrawlCodeDriven:
                break;
            case EnemyMovementMode.FullRootMotion:
                if (IsDead)
                {
                    if (!corpseSupportApplied)
                    {
                        Vector3 step = Vector3.ProjectOnPlane(deltaPos, Vector3.up);
                        float distance = step.magnitude;
                        if (distance > 0.0001f && TryGetMovementCapsule(out Vector3 top, out Vector3 bottom, out float radius, true)
                            && TryFindMovementBlocker(top, bottom, radius, step / distance, distance + movementCollisionSkin,
                                out RaycastHit hit, false, true, true))
                        {
                            step = step / distance * Mathf.Clamp(hit.distance - movementCollisionSkin, 0f, distance);
                        }
                        motionExecutor.CommitNormalPosition(transform.position + step);
                        CommitCombatGroundMotion(transform.rotation, 0f, out _);
                    }
                }
                else if (!TryExecuteStairActionDisplacement(deltaPos))
                {
                    // 倒地受击的根轨含俯身和后退。水平位移受墙面阻挡，脚底高度由踏面接管。
                    MoveWithCollision(deltaPos, true, false);
                    MaintainGroundContact();
                }
                break;
        }

        // 缓冲到采样时输出，不每帧打印
        if (enableMovementDiagnostic)
        {
            diagOnAnimMoveCalled = true;
            diagOnAnimMoveMode = CurrentMovementMode;
            diagOnAnimMoveDeltaPos = deltaPos;
            diagOnAnimMovePrePos = diagPrePos;
            diagOnAnimMovePostPos = transform.position;
        }
    }

    /// <summary>
    /// 站立敌人仍通过代码完成碰撞与避让，但每帧推进距离取自动画根位移采样。
    /// 若动画尚未产出首帧根位移才使用寻路速度，避免状态切换首帧原地停顿。
    /// </summary>
    private float ResolveStandingRootMotionSpeed(float fallbackSpeed)
    {
        if (!useStandingAnimationSpeedForPath)
        {
            return Mathf.Max(0f, fallbackSpeed);
        }

        if (!hasStandingRootMotionSpeed || float.IsNaN(standingRootMotionSpeed) || float.IsInfinity(standingRootMotionSpeed))
        {
            return fallbackSpeed;
        }

        // 停步动画可能短暂给出零速度；有效追击不能反过来永远等待动画起步。
        if (CurrentState == VillagerState.Chase && fallbackSpeed > 0f)
        {
            return Mathf.Clamp(standingRootMotionSpeed, fallbackSpeed * .9f, fallbackSpeed);
        }

        return Mathf.Max(standingRootMotionSpeed, Mathf.Max(0f, fallbackSpeed) * 0.15f);
    }

    private void UpdateLocomotionPlaybackRate(Vector3 movementStartPosition)
    {
        animationPresenter.UpdateLocomotionPlaybackRate(movementStartPosition);
    }

    private void UpdateCodeDrivenMovement(float nativeStandingDistance = 0f)
    {
        actionCoordinator.ApproveMotionMode(CurrentMovementMode);
        Vector3 diagPrePos = transform.position;
        if (CurrentMovementMode == EnemyMovementMode.StandingPathRootMotion)
        {
            if (chainsawBridge && chainsawBridge.InPlaceIntimidationMiddle)
            {
                MaintainGroundContact();
                return;
            }

            ResolveCrowdOverlap();
            Vector3 moveDirection = ResolveStandingPathDirectionForCurrentFrame();
            TryOpenDoorOnPath(moveDirection);
            if (agent != null && agent.enabled)
            {
                bool hasPathDirection = !agent.isStopped && moveDirection.sqrMagnitude > 0.01f;
                float movementSpeed = ResolveStandingRootMotionSpeed(agent.speed);
                bool pursuitIngressNeedsMovement = pursuitIngressDoor != null && hasPathDirection;
                if (pursuitIngressNeedsMovement && movementSpeed <= 0.001f && !UsesNativeStandingStride)
                {
                    // 门框碰撞可能让行走动画暂时隐藏，而站立位移速度又读取
                    // 动画根运动。若不在门洞阶段补回追击速度，动画与位移会
                    // 相互等待并永久停在门前。仅对仍有门洞方向的敌人生效，
                    // 已抵达排队点的后续敌人继续保持原位。
                    movementSpeed = ctx.MoveSpeedToAgentSpeed(ctx.ClampStandingMoveParameter(GetTargetMoveSpeed()));
                }

                if (!UsesNativeStandingStride)
                {
                    movementSpeed = Mathf.Max(0f, movementSpeed - EnemyContext.groundDecelerationAmount);
                }
                global::UnityEngine.Vector3 selectedValue133;
                if (hasPathDirection)
                {
                    selectedValue133 = moveDirection;
                }
                else
                {
                    selectedValue133 = transform.forward;
                }

                // displacement（位移）：使用位置：VillagerController.UpdateCodeDrivenMovement()。
                float distance = movementSpeed * Time.deltaTime;
                if (UsesNativeStandingStride)
                {
                    distance = nativeStandingDistance;
                }
Vector3 displacement = (selectedValue133) * distance;
                {
                    // 这些向量同时供低频时间轴使用，避免停滞时只看到意图速度。
                    diagStandingPathIntent = hasPathDirection;
                    diagStandingRequestedDisplacement = displacement;
                    diagStandingAvoidanceDisplacement = Vector3.zero;
                    diagStandingFacingLimitedDisplacement = Vector3.zero;
                }

                if (hasPathDirection)
                {
                    // 门洞队首和正在穿门的敌人必须沿门洞中心推进。此时若再
                    // 叠加侧向避让，会在门框前反复换边并堵住后续整条队列。
                    bool ownsPursuitIngressLane = pursuitIngressDoor != null && (pursuitIngressCrossing || IsPursuitIngressQueueHead());
                    bool isCloseDirectPursuit = standingDirectPursuitForFrame;
                    Vector3 directPursuitDirection = moveDirection;
                    // 窄通路沿中心推进，开阔处允许同伴避让。
                    // 身体朝向跟随本帧真实移动方向，短暂侧向目标完成后恢复直追，
                    // 避免后方一直朝同一条直线挤压停步的同伴。
                    bool bypassLateralAvoidance = ownsPursuitIngressLane || (agent != null && agent.RequiresPrecisePathFollowing);
                    Vector3 pursuitDisplacement;
                    if (isCloseDirectPursuit)
                    {
                        pursuitDisplacement = directPursuitDirection * displacement.magnitude;
                    }
                    else
                    {
                        pursuitDisplacement = displacement;
                    }

                    Vector3 avoidanceDisplacement;
                    if (bypassLateralAvoidance)
                    {
                        avoidanceDisplacement = pursuitDisplacement;
                    }
                    else
                    {
                        avoidanceDisplacement = ResolveLocalAvoidanceDisplacement(pursuitDisplacement);
                    }

                    if (!bypassLateralAvoidance)
                    {
                        avoidanceDisplacement = ConstrainAvoidanceToPursuitDirection(avoidanceDisplacement, moveDirection);
                    }

                    // 身体必须持续对齐实际追击方向，再计算前进限速。
                    // 仅在完全没有位移时才转向，会长期保留侧移或后退姿态。
                    Vector3 facingDirection = avoidanceDisplacement.normalized;
                    RotateTowardsDirection(facingDirection, ResolveStandingPursuitFacingTurnRate());
                    Vector3 facingLimitedDisplacement = ResolveFacingLimitedStandingDisplacement(avoidanceDisplacement);
                    // 高速追击时也必须准确落到窄通路端点，避免跨过端点后反复折返。
                    if (agent.RequiresPrecisePathFollowing && agent.TryGetCurrentWaypoint(out Vector3 /* 精确路径点。 */ preciseWaypoint))
                    {
                        Vector3 waypointOffset = preciseWaypoint - transform.position;
                        waypointOffset.y = 0f;
                        facingLimitedDisplacement = Vector3.ClampMagnitude(facingLimitedDisplacement, waypointOffset.magnitude);
                    }

                    {
                        diagStandingAvoidanceDisplacement = avoidanceDisplacement;
                        diagStandingFacingLimitedDisplacement = facingLimitedDisplacement;
                    }

                    if (HouseThreeRegionNavigation.Current != null && !HouseThreeRegionNavigation.Current.StairAllowFrontEnter(this, facingLimitedDisplacement))
                    {
                        facingLimitedDisplacement = Vector3.zero;
                    }

                    Vector3 actualDisplacement = MoveWithCollision(facingLimitedDisplacement, false, false);
                    if (actualDisplacement.sqrMagnitude > 0.000001f)
                    {
                        UpdateStandingFacingFromActualDisplacement(actualDisplacement);
                    }
                    else
                    {
                        RotateTowardsDirection(facingDirection, ResolveStandingPursuitFacingTurnRate());
                    }
                }
            }

            MaintainGroundContact();
            if (enableMovementDiagnostic && agent != null)
            {
                diagUpdateCDPrePos = diagPrePos;
                diagUpdateCDPostPos = transform.position;
                diagUpdateCDDesiredDir = agent.desiredDirection;
                diagUpdateCDSpeed = agent.speed;
                diagUpdateCDTag = "StandingPathRootMotion";
            }

            return;
        }

        if (CurrentMovementMode != EnemyMovementMode.CrawlCodeDriven)
        {
            return;
        }

        Vector3 moveDir = ResolveStableCrawlMoveDirection();
        TryOpenDoorOnPath(moveDir);
        if (moveDir != Vector3.zero)
        {
            RotateTowardsDirection(moveDir, ResolveCrawlFacingTurnRate());
            Vector3 finalDisplacement = ResolveLocalAvoidanceDisplacement(moveDir * ctx.CrawlSpeed * Time.deltaTime);
            MoveWithCollision(finalDisplacement, false, false);
        }

        MaintainGroundContact();
        if (enableMovementDiagnostic)
        {
            diagUpdateCDPrePos = diagPrePos;
            diagUpdateCDPostPos = transform.position;
            diagUpdateCDDesiredDir = moveDir;
            if (ctx != null)
            {
                diagUpdateCDSpeed = ctx.CrawlSpeed;
            }
            else
            {
                diagUpdateCDSpeed = 0f;
            }

            diagUpdateCDTag = "CrawlCodeDriven";
        }
    }

    private bool QueryIsInsidePursuitBottleneck()
    {
        return IsInsideTraversalBottleneck(Vector3.zero);
    }

    private bool QueryIsWaitingPlatformExitClearance()
    {
        return specialTraversal != null && specialTraversal.IsWaitingForPlatformExitClearance();
    }

    private void ResetPursuitProgress()
    {
        pursuitProgress.Reset();
    }

    private void UpdateChaseProgressRecovery()
    {
        bool inPlaceIntimidation = false;
        if (chainsawBridge != null && chainsawBridge.InPlaceIntimidationMiddle)
        {
            inPlaceIntimidation = true;
        }

        bool hasIncompleteArrival = false;
        bool hasValidPath = false;
        bool expectsMovement = false;
        Vector3 destination = Vector3.zero;
        float remainingDistance = 0f;
        float destinationChangeThreshold = 0f;

        if (!inPlaceIntimidation)
        {
            bool baseChaseActive = CurrentState == VillagerState.Chase
                && CurrentMovementMode == EnemyMovementMode.StandingPathRootMotion
                && ShouldChasePlayer
                && agent != null
                && agent.enabled
                && !agent.isStopped
                && agent.HasDestination;

            if (baseChaseActive)
            {
                hasValidPath = agent.CurrentPathState == PathAgentState.Valid;
                bool hasRemainingPathDistance = hasValidPath && agent.remainingDistance > Mathf.Max(0.2f, agent.waypointReachedRadius);
                if (hasRemainingPathDistance)
                {
                    expectsMovement = true;
                }
                else
                {
                    hasIncompleteArrival = HasIncompletePursuitArrival;
                    expectsMovement = hasIncompleteArrival;
                }

                if (expectsMovement)
                {
                    destination = agent.Destination;
                    remainingDistance = agent.remainingDistance;
                    destinationChangeThreshold = agent.destinationChangeThreshold;
                }
            }
        }

        if (cachedInsideBottleneckQuery == null)
        {
            cachedInsideBottleneckQuery = QueryIsInsidePursuitBottleneck;
        }

        if (cachedWaitingPlatformExitQuery == null)
        {
            cachedWaitingPlatformExitQuery = QueryIsWaitingPlatformExitClearance;
        }

        VillagerPursuitProgressSample sample = new VillagerPursuitProgressSample(
            inPlaceIntimidation,
            expectsMovement,
            transform.position,
            destination,
            remainingDistance,
            destinationChangeThreshold,
            hasValidPath,
            hasIncompleteArrival,
            Time.deltaTime,
            Time.time);
        VillagerPursuitProgressSettings settings = new VillagerPursuitProgressSettings(
            chaseProgressTimeout,
            chaseProgressDistance,
            chaseRecoveryInterval);

        VillagerPursuitRecoveryAction action = pursuitProgress.Evaluate(
            sample,
            settings,
            cachedInsideBottleneckQuery,
            cachedWaitingPlatformExitQuery);

        if (action == VillagerPursuitRecoveryAction.None)
        {
            return;
        }

        if (action == VillagerPursuitRecoveryAction.RecoverIncompleteArrival)
        {
            // 到达了错误投影点时，remainingDistance 为零，不能沿用
            // 正常路径的进度判定；低频重投影后继续保持追击意图。
            TryRecoverIncompletePursuitArrival();
            pursuitProgress.RecordPostRecoverySample(transform.position, agent.remainingDistance, agent.Destination);
            return;
        }

        // 有效路径不等于真实追击。超过时限没有缩短路径时，立即废弃
        // 旧目标缓存并重新请求以里昂为终点的路径，不能只重置计时。
        lastStableStandingMoveDirection = Vector3.zero;
        agent.InvalidatePursuitResolutionCache();
        global::EnemyAIManager receiverValue137 = EnemyAIManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue137, null))
        {
            receiverValue137.InvalidatePursuitDestination(this);
        }

        InvalidateChaseRefreshFrame();
        bool targetChanged = RefreshChaseDestination();
        bool requested = targetChanged || agent.ForceRepath();
        if (EnemyCombatTimeline.IsRecord(this))
        {
            EnemyCombatTimeline.Record(
                this,
                "停滞路径重算",
                CombatDiagnosticFields.Text("目标变化", EnemyCombatTimeline.Describe(targetChanged)),
                CombatDiagnosticFields.Text("请求已发起", EnemyCombatTimeline.Describe(requested)));
        }

        pursuitProgress.RecordPostRecoverySample(transform.position, agent.remainingDistance, agent.Destination);
    }

    private Vector3 ResolveStableCrawlMoveDirection()
    {
        if (ctx == null || !ctx.HasCrawlMoveIntent)
        {
            lastStableCrawlMoveDirection = Vector3.zero;
            crawlFacingInitialized = false;
            return Vector3.zero;
        }

        Vector3 candidate = Vector3.zero;
        bool shouldFacePlayerForCloseCombat = CanEvaluateCrawlCombatAction && IsPlayerWithinAttackStartRange() && ctx.Player != null;
        bool hasReliablePathDirection = agent != null && agent.enabled && !agent.isStopped && agent.CurrentPathState == PathAgentState.Valid && agent.desiredDirection.sqrMagnitude > 0.01f;
        // 进入攻击距离后，朝向必须直接追随里昂。此时若继续沿用路径
        // 最后一个切线方向，爬行敌人会停在里昂脚边却始终达不到攻击
        // 朝向条件，行为树也就无法切入爬行攻击或咬腿交互。
        if (shouldFacePlayerForCloseCombat)
        {
            candidate = ctx.Player.transform.position - transform.position;
            candidate.y = 0f;
        }
        else if (hasReliablePathDirection)
        {
            candidate = agent.desiredDirection;
        }
        else if (ctx.Player != null)
        {
            candidate = ctx.Player.transform.position - transform.position;
            candidate.y = 0f;
        }

        candidate.y = 0f;
        if (candidate.sqrMagnitude <= 0.01f)
        {
            return Vector3.zero;
        }

        candidate.Normalize();
        if (lastStableCrawlMoveDirection.sqrMagnitude <= 0.01f)
        {
            lastStableCrawlMoveDirection = candidate;
            return lastStableCrawlMoveDirection;
        }

        float maxRadians = Mathf.Deg2Rad * Mathf.Max(1f, crawlDirectionTurnRate) * Time.deltaTime;
        lastStableCrawlMoveDirection = Vector3.RotateTowards(lastStableCrawlMoveDirection, candidate, maxRadians, 0f);
        if (lastStableCrawlMoveDirection.sqrMagnitude > 0.01f)
        {
            lastStableCrawlMoveDirection.Normalize();
        }

        return lastStableCrawlMoveDirection;
    }

    public void SetMovementMode(EnemyMovementMode movementMode, [System.Runtime.CompilerServices.CallerMemberName] string source = "", [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        EnemyMovementMode prev = CurrentMovementMode;
        actionCoordinator.ApproveMotionMode(movementMode);
        if (prev != movementMode)
        {
            if (EnemyCombatTimeline.IsRecord(this))
            {
                EnemyCombatTimeline.Record(this, "移动模式切换", CombatDiagnosticFields.Text("原移动", EnemyCombatTimeline.Describe(prev)), CombatDiagnosticFields.Text("新移动", EnemyCombatTimeline.Describe(movementMode)), CombatDiagnosticFields.Text("入口", EnemyCombatTimeline.Describe(source)), CombatDiagnosticFields.Count("调用行号", line));
            }
        }

        standingPathDirectionFrame = -1;
        standingPathDirectionForFrame = Vector3.zero;
        if (anim != null)
        {
            // 站立追击的位置和朝向都由代码与路径共同驱动。保留动画根旋转
            // 会在脚本校正后再次覆盖身体方向，造成侧移、抽动或原地转圈。
            // 攻击、受击、死亡等动作状态仍保留原有根运动。
            animationPresenter.SetRootMotion(useRootMotion &&
                (movementMode != EnemyMovementMode.StandingPathRootMotion || UsesNativeStandingStride));
        }

        if (enableMovementDiagnostic && prev != movementMode)
        {
            if (CanLogMovementDiagnostic)
            {
                DiagLog("移动模式切换", $"{prev} → {movementMode}, 状态={observableState}");
            }
        }
    }

    private bool RotateTowardsPath()
    {
        if (agent == null || !agent.enabled)
        {
            return false;
        }

        Vector3 desired = agent.desiredDirection;
        desired.y = 0f;
        if (desired.sqrMagnitude <= 0.01f)
        {
            return false;
        }

        RotateTowardsDirection(desired, ResolveStandingPursuitFacingTurnRate());
        return true;
    }

    private Vector3 ResolveStandingPathDirection()
    {
        if (agent == null || !agent.enabled || agent.isStopped)
        {
            lastStableStandingMoveDirection = Vector3.zero;
            return Vector3.zero;
        }

        Vector3 desired = agent.desiredDirection;
        desired.y = 0f;
        if (desired.sqrMagnitude <= 0.0001f)
        {
            if (TryResolvePursuitIngressFinalSteering(out Vector3 /* 入口转向方向。 */ ingressSteeringDirection))
            {
                lastStableStandingMoveDirection = ingressSteeringDirection;
                return ingressSteeringDirection;
            }

            if (TryResolveCloseDirectPursuitDirection(out Vector3 /* 直接追击方向。 */ directPursuitDirection))
            {
                return StabilizeStandingDirection(directPursuitDirection);
            }

            lastStableStandingMoveDirection = Vector3.zero;
            return Vector3.zero;
        }

        desired.Normalize();
        // 固定入口队列和穿门阶段已经把目标限制在门外、门洞、门内三点。
        // 此时通用门洞推算会再次按门模型朝向生成一个侧向向量，覆盖正确的
        // 寻路方向，造成队首在门外横移、反复摆动并永久占用队列。专用入口
        // 必须独占方向控制，后续敌人才会在队首穿门后依次推进。
        if (pursuitIngressDoor != null)
        {
            lastStableStandingMoveDirection = desired;
            return desired;
        }

        if (DoorController.TryResolveOpenPassageDirection(transform.position, agent.Destination, Mathf.Max(1.25f, doorOpenProbeRadius + 0.35f), out Vector3 /* 通道方向。 */ passageDirection))
        {
            lastStableStandingMoveDirection = passageDirection;
            return passageDirection;
        }

        // 追击方向只能来自已经确认的路径。旧的贴墙侧移会在同一帧用碰撞
        // 法线覆盖路径方向，进而与高代价重算交替改向，造成原地打转。
        // 真实受阻由 MoveWithCollision 登记危险区，路径完成前保持这一追击朝向。
        return StabilizeStandingDirection(desired);
    }

    /// <summary>
    /// 寻路代理会在门外排队点的抵达半径边缘提前结束路径。
    /// 此后沿当前门洞阶段的精确目标继续短距离推进，直到真正对齐并穿门。
    /// </summary>
    /// <param name="direction">方向。输出参数，由本入口写入并交给调用方。</param>
    private bool TryResolvePursuitIngressFinalSteering(out Vector3 direction)
    {
        direction = Vector3.zero;
        if (pursuitIngressDoor == null || agent == null || agent.CurrentPathState != PathAgentState.Arrived)
        {
            return false;
        }

        if (TryResolveDoor03IngressFinalSteering(out direction))
        {
            return true;
        }

        LeonController player = Player;
        Vector3 targetPosition;
        if (player != null)
        {
            targetPosition = player.transform.position;
        }
        else
        {
            targetPosition = CurrentChaseTarget;
        }

        if (!TryGetPursuitIngressDestination(targetPosition, out Vector3 /* 入口目的地。 */ ingressDestination))
        {
            return false;
        }

        direction = ingressDestination - transform.position;
        direction.y = 0f;
        if (direction.sqrMagnitude <= 0.01f)
        {
            return false;
        }

        direction.Normalize();
        return true;
    }

    private bool TryResolveDoor03IngressFinalSteering(out Vector3 direction)
    {
        direction = Vector3.zero;
        if (pursuitIngressDoor == null || agent == null || agent.CurrentPathState != PathAgentState.Arrived)
        {
            return false;
        }

        if (door03TraversalRoute == null)
        {
            door03TraversalRoute = HouseThreeTraversalGeometry.Active;
        }

        if (door03TraversalRoute == null || !door03TraversalRoute.IsReady || door03TraversalRoute.entranceDoor != pursuitIngressDoor || pursuitIngressSourceSide != ResolveDoor03ExteriorSourceSide(door03TraversalRoute))
        {
            return false;
        }

        Vector3 target;
        if (pursuitIngressCrossing)
        {
            target = door03TraversalRoute.InteriorGate;
        }
        else
        {
            CleanupPursuitIngressWaiters();
            var waiters = pursuitIngressDoor.TraversalOccupancy.ReadQueue(pursuitIngressSourceSide);
            int queueIndex = waiters.IndexOf(this);
            if (queueIndex < 0)
            {
                return false;
            }

            Vector3 inward = door03TraversalRoute.InteriorGate - door03TraversalRoute.DoorGate;
            inward.y = 0f;
            if (inward.sqrMagnitude <= 0.0001f)
            {
                return false;
            }

            inward.Normalize();
            float queueSeparation = Mathf.Max(door03TraversalRoute.entranceQueueSpacing, ResolveMovementHazardRadius() * 2f + 0.18f);
            target = door03TraversalRoute.ExteriorGate - inward * (queueIndex * queueSeparation);
        }

        direction = target - transform.position;
        direction.y = 0f;
        if (direction.sqrMagnitude <= 0.01f)
        {
            return false;
        }

        direction.Normalize();
        return true;
    }

    /// <summary>
    /// 动画参数和代码位移必须读取同一帧的追击方向。否则新路径在本帧
    /// 生效后，动画仍使用上一帧方向，脚步与位移会交替错位。
    /// </summary>
    private Vector3 ResolveStandingPathDirectionForCurrentFrame()
    {
        if (standingPathDirectionFrame == Time.frameCount)
        {
            return standingPathDirectionForFrame;
        }

        standingPathDirectionFrame = Time.frameCount;
        bool wasDirectPursuit = standingDirectPursuitForFrame;
        if (IsCrowdBypassing)
        {
            // 侧向目标已完整验证踏面和身体空间，短距离直接推进，不能再追公共旧拐点。
            standingDirectPursuitForFrame = false;
            Vector3 bypassDirection = localAvoidanceModule.CrowdBypassDestination - transform.position;
            bypassDirection.y = 0f;
            standingPathDirectionForFrame = StabilizeStandingDirection(bypassDirection);
            return standingPathDirectionForFrame;
        }

        standingDirectPursuitForFrame = agent != null && agent.enabled && !agent.isStopped && !agent.RequiresPrecisePathFollowing && CurrentState == VillagerState.Chase && TryResolveCloseDirectPursuitDirection(out _);
        if (standingDirectPursuitForFrame)
        {
            Vector3 direction = Player.transform.position - transform.position;
            direction.y = 0f;
            standingPathDirectionForFrame = StabilizeStandingDirection(direction);
        }
        else
        {
            // 直追可能已经越过旧路径的拐点，退出直追时不能回头追旧点。
            // 清除旧请求并从当前位置重建路径，窗口和门洞仍按原优先级选目标。
            if (wasDirectPursuit && agent != null && agent.enabled && !agent.isStopped && CurrentState == VillagerState.Chase)
            {
                agent.ResetPath();
                InvalidateChaseRefreshFrame();
                RefreshChaseDestination();
            }

            standingPathDirectionForFrame = ResolveStandingPathDirection();
        }

        return standingPathDirectionForFrame;
    }

    private Vector3 StabilizeStandingDirection(Vector3 desired)
    {
        desired.y = 0f;
        if (desired.sqrMagnitude <= 0.0001f)
        {
            lastStableStandingMoveDirection = Vector3.zero;
            return Vector3.zero;
        }

        desired.Normalize();
        // 位移意图始终指向当前路径。若先平滑位移方向，再让避让结果回写
        // 这个缓存，近路点会落在转弯半径以内，形成路径有效却持续绕点的循环。
        // 身体朝向仍由统一转身函数平滑，位移限速负责等待身体对齐。
        lastStableStandingMoveDirection = desired;
        return lastStableStandingMoveDirection;
    }

    private void TryOpenDoorOnPath()
    {
        Vector3 direction;
        if (agent != null && agent.desiredDirection.sqrMagnitude > 0.0001f)
        {
            direction = agent.desiredDirection;
        }
        else
        {
            direction = transform.forward;
        }

        TryOpenDoorOnPath(direction);
    }

    private void TryOpenDoorOnPath(Vector3 direction)
    {
        if (!enableAIDoorOpening || Time.time < nextDoorOpenProbeTime || IsDead)
        {
            return;
        }

        nextDoorOpenProbeTime = Time.time + Mathf.Max(0.05f, doorOpenProbeInterval);
        direction.y = 0f;
        if (direction.sqrMagnitude <= 0.0001f)
        {
            direction = transform.forward;
        }

        direction.y = 0f;
        if (direction.sqrMagnitude <= 0.0001f)
        {
            return;
        }

        direction.Normalize();
        Vector3 probePosition = transform.position + direction * doorOpenProbeDistance;
        DoorController.TryOpenNearestForAI(probePosition, direction, doorOpenProbeRadius, doorOpenProbeAngle, transform);
    }

    private bool HasCrawlMovementDirection()
    {
        if (ctx == null || !ctx.HasCrawlMoveIntent)
        {
            return false;
        }

        if (agent != null && agent.enabled && !agent.isStopped && agent.desiredDirection.sqrMagnitude > 0.0001f)
        {
            return true;
        }

        if (ctx.Player == null)
        {
            return false;
        }

        Vector3 direction = ctx.Player.transform.position - transform.position;
        direction.y = 0f;
        return direction.sqrMagnitude > 0.01f;
    }

    private void RotateTowardsDirection(Vector3 direction, float turnSpeed)
    {
        direction.y = 0f;
        if (direction.sqrMagnitude <= 0.01f)
        {
            return;
        }

        if (CurrentMovementMode == EnemyMovementMode.StandingPathRootMotion)
        {
            if (standingFacingWriteFrame == Time.frameCount)
            {
                return;
            }

            standingFacingWriteFrame = Time.frameCount;
            turnSpeed = ResolveStandingPursuitFacingTurnRate();
        }

        Quaternion targetRotation = Quaternion.LookRotation(direction.normalized);
        motionExecutor.CommitNormalOrientation(Quaternion.RotateTowards(transform.rotation, targetRotation, Mathf.Max(1f, turnSpeed) * Time.deltaTime));
    }

    private float ResolveCrawlFacingTurnRate()
    {
        // 匍匐移动方向的平滑速率已经用于追击路径拐弯，身体转向至少
        // 使用同一速率，避免移动方向已经改变而身体仍长时间背对目标。
        return Mathf.Max(1f, Mathf.Max(crawlTurnSpeed, crawlDirectionTurnRate));
    }

    private float ResolveStandingPursuitFacingTurnRate()
    {
        // 局部避让可以快速让开同伴，但不能直接决定身体转向速度；否则
        // 路径拐点轻微切换就会被放大成高频左右甩身。
        return Mathf.Min(180f, Mathf.Max(1f, standingDirectionTurnRate));
    }

    private Vector3 ResolveFacingLimitedStandingDisplacement(Vector3 displacement)
    {
        displacement.y = 0f;
        if (displacement.sqrMagnitude <= 0.000001f)
        {
            return Vector3.zero;
        }

        Vector3 direction = displacement.normalized;
        float angle = Vector3.Angle(transform.forward, direction);
        float fullSpeedAngle = Mathf.Min(movementFacingFullSpeedAngle, movementFacingStopAngle);
        float stopAngle = Mathf.Max(fullSpeedAngle + 0.01f, movementFacingStopAngle);
        float alignment = 1f - Mathf.InverseLerp(fullSpeedAngle, stopAngle, angle);
        // 大角度换向时先转身。转向在位移之前每帧执行，不依赖成功移动；
        // 因此无需保底侧移或后退，也不会为了绕过身后路点而画圆。
        return displacement * alignment;
    }

    private void UpdateStandingFacingFromActualDisplacement(Vector3 actualDisplacement)
    {
        actualDisplacement.y = 0f;
        if (actualDisplacement.sqrMagnitude <= 0.000001f)
        {
            return;
        }

        Vector3 actualDirection = actualDisplacement.normalized;
        // 碰撞滑动和同伴避让只能影响本帧身体朝向，不能改写下一帧路径意图。
        RotateTowardsDirection(actualDirection, ResolveStandingPursuitFacingTurnRate());
    }

    public void SnapToGround()
    {
        SnapToGround(groundProbeHeight, groundProbeDistance, false);
    }

    public void BeginQTEGroundLock()
    {
        qteGroundY = transform.position.y;
        qteGroundLocked = true;
    }

    public void EndQTEGroundLock()
    {
        qteGroundLocked = false;
        SnapToGround();
    }

    private void MaintainGroundContact()
    {
        if (GroundMovementSolver.HasCombatSupportLoss || externalKnockbackRoutine != null)
        {
            return;
        }

        SnapToGround(groundProbeHeight, groundProbeDistance, false);
    }

    private void SnapToGround(float probeHeight, float probeDistance, bool allowLargeDrop)
    {
        if (GroundMovementSolver.TrySolveGroundSnapPosition(
            probeHeight,
            probeDistance,
            allowLargeDrop,
            IsNavigationTraversalProtected,
            IsQTEControlled,
            out Vector3 snappedPosition))
        {
            motionExecutor.CommitNormalPosition(snappedPosition);
        }
    }

    private bool IsCrowdMovementStalled()
    {
        if (!enabled || CurrentMovementMode == EnemyMovementMode.FullyStopped || CurrentState == VillagerState.Staggered)
        {
            return true;
        }

        if (CurrentMovementMode == EnemyMovementMode.StandingPathRootMotion && actualHorizontalMovementSpeed < 0.05f)
        {
            if (pursuitProgress.NoProgressDuration > 0.35f || localAvoidanceModule.MovementBlockedDuration > 0.35f)
            {
                return true;
            }
        }

        return false;
    }

    private int ReadCrowdNeighbors(Vector3 center, float radius, out IReadOnlyList<VillagerController> neighbors)
    {
        EnemyAIManager manager = EnemyAIManager.Instance;
        if (manager != null)
        {
            neighbors = manager.ReadEnemies;
            return neighbors.Count;
        }

        neighbors = null;
        return GroundMovementSolver.OverlapBodySphere(center, radius);
    }

    private VillagerController ReadCrowdNeighbor(IReadOnlyList<VillagerController> neighbors, int index,
        Vector3 center, float radius, bool requireMovementCollider = true)
    {
        VillagerController other;
        if (neighbors != null)
        {
            other = neighbors[index];
        }
        else
        {
            Collider overlap = GroundMovementSolver.GetMovementOverlap(index);
            if (overlap == null)
            {
                return null;
            }

            other = overlap.GetComponentInParent<VillagerController>();
            if (requireMovementCollider && (other == null || overlap != other.movementCollider))
            {
                return null;
            }
        }

        if (other == null || other == this || other.IsDead || !other.gameObject.activeInHierarchy
            || Mathf.Abs(other.transform.position.y - transform.position.y) > 0.75f)
        {
            return null;
        }
        Collider otherBody = other.movementCollider;
        if (requireMovementCollider && (otherBody == null || !otherBody.enabled || otherBody.isTrigger
            || !otherBody.gameObject.activeInHierarchy))
        {
            return null;
        }
        if (neighbors != null)
        {
            Vector3 offset = other.transform.position - center;
            offset.y = 0f;
            if (offset.sqrMagnitude > radius * radius)
            {
                return null;
            }
        }

        return other;
    }

    private Vector3 ConstrainCrowdDisplacement(Vector3 displacement, out VillagerController blocker)
    {
        blocker = null;
        if (CurrentMovementMode != EnemyMovementMode.StandingPathRootMotion || IsNavigationTraversalProtected || displacement.sqrMagnitude <= 0.000001f)
        {
            return displacement;
        }

        float distance = displacement.magnitude;
        Vector3 direction = displacement / distance;
        float bodyRadius = ResolveMovementHazardRadius();
        Vector3 queryCenter = transform.position;
        float queryRadius = bodyRadius * 4f + distance;
        int count = ReadCrowdNeighbors(queryCenter, queryRadius, out var neighbors);
        float allowed = distance;
        for (int i = 0; i < count; i++)
        {
            VillagerController other = ReadCrowdNeighbor(neighbors, i, queryCenter, queryRadius);
            if (other == null)
            {
                continue;
            }

            Vector3 offset = other.transform.position - transform.position;
            offset.y = 0f;
            float separation = bodyRadius + other.ResolveMovementHazardRadius() + Mathf.Max(0.01f, movementCollisionSkin);
            float toward = Vector3.Dot(offset, direction);
            if (toward <= 0f)
            {
                continue;
            }

            float sideSquared = Mathf.Max(0f, offset.sqrMagnitude - toward * toward);
            if (sideSquared >= separation * separation)
            {
                continue;
            }

            float contact = Mathf.Max(0f, toward - Mathf.Sqrt(separation * separation - sideSquared));
            if (contact >= allowed)
            {
                continue;
            }

            allowed = contact;
            blocker = other;
        }

        return direction * allowed;
    }

    private void ResolveCrowdOverlap()
    {
        if (CurrentState != VillagerState.Chase || IsNavigationTraversalProtected || (agent != null && agent.RequiresPrecisePathFollowing) || IsInsideTraversalBottleneck(Vector3.zero))
        {
            return;
        }

        float radius = ResolveMovementHazardRadius();
        Vector3 queryCenter = transform.position;
        float queryRadius = radius * 4f;
        int count = ReadCrowdNeighbors(queryCenter, queryRadius, out var neighbors);
        Vector3 recovery = Vector3.zero;
        float deepest = 0f;
        for (int i = 0; i < count; i++)
        {
            VillagerController other = ReadCrowdNeighbor(neighbors, i, queryCenter, queryRadius);
            if (other == null || other.IsNavigationTraversalProtected || other.IsQTEControlled)
            {
                continue;
            }

            Vector3 away = transform.position - other.transform.position;
            away.y = 0f;
            float distance = away.magnitude;
            float overlap = radius + other.ResolveMovementHazardRadius() - distance;
            if (overlap <= deepest)
            {
                continue;
            }

            deepest = overlap;
            if (distance < 0.001f)
            {
                // 完全同位时按固定身份确定相反的分离方向，不用随机数逐帧换边。
                int first = Mathf.Min(GetInstanceID(), other.GetInstanceID());
                int second = Mathf.Max(GetInstanceID(), other.GetInstanceID());
                float angle = ((first ^ second) & 1023) * (Mathf.PI * 2f / 1024f);
                global::UnityEngine.Vector3 leftOperand143 = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                // 分支选出的1f。
                float selectedValue142;
                if (GetInstanceID() == first)
                {
                    selectedValue142 = 1f;
                }
                else
                {
                    selectedValue142 = -1f;
                }

                away = leftOperand143 * (selectedValue142);
            }

            recovery = away.normalized * Mathf.Min(overlap * 0.5f, Mathf.Min(overlapRecoveryDistance, Time.deltaTime * 0.5f));
        }

        if (recovery.sqrMagnitude <= 0.000001f || !TryResolveSupportedNavigationPosition(transform.position + recovery, transform.position.y, out Vector3 /* 支持的。 */ supported) || !CanMoveDirectlyToNavigationPoint(supported))
        {
            return;
        }

        HouseThreeRegionNavigation outerRegion = HouseThreeRegionNavigation.Current;
        if (outerRegion != null && outerRegion.IsOnSecondFloorOuterPlatform(transform.position) &&
            outerRegion.IsInsideOuterPlatformWindowExclusionZone(supported, 1.35f))
        {
            // 禁止挤压恢复把角色退回二楼外平台窗外落脚禁区，防止持续堵塞后续翻窗同伴。
            return;
        }

        // 分离先验证真实踏面和墙体，只在可站立空间内渐进恢复，不能推离屋顶边缘。
        motionExecutor.CommitNormalPosition(supported);
    }

    private bool IsCrowdBypassDestinationOccupied(Vector3 candidate)
    {
        Vector3 queryCenter = candidate;
        float queryRadius = 3f;
        int count = ReadCrowdNeighbors(queryCenter, queryRadius, out var neighbors);
        for (int i = 0; i < count; i++)
        {
            VillagerController other = ReadCrowdNeighbor(neighbors, i, queryCenter, queryRadius);
            if (other == null)
            {
                continue;
            }

            float separation = ResolveMovementHazardRadius() + other.ResolveMovementHazardRadius() + 0.1f;
            if (HorizontalDistance(candidate, other.transform.position) < separation
                || (other.IsCrowdBypassing && HorizontalDistance(candidate, other.localAvoidanceModule.CrowdBypassDestination) < separation))
            {
                return true;
            }
        }

        return false;
    }

    private Vector3 ResolveLocalAvoidanceDisplacement(Vector3 displacement)
    {
        if (!enableLocalAvoidance || displacement.sqrMagnitude <= 0.000001f)
        {
            return displacement;
        }

        if (IsInsideTraversalBottleneck(displacement) || IsOnSecondFloorOuterPlatformArea(displacement))
        {
            localAvoidanceModule.SetDirectBottleneckDirection(displacement);
            return displacement;
        }

        Vector3 direction = displacement.normalized;
        Vector3 queryCenter = transform.position;
        float queryRadius = enemyAvoidanceRadius;
        int overlapCount = ReadCrowdNeighbors(queryCenter, queryRadius, out var neighbors);
        VillagerController dominantNeighbor = null;
        float dominantWeight = 0f;
        for (int i = 0; i < overlapCount; i++)
        {
            VillagerController nearbyEnemy = ReadCrowdNeighbor(neighbors, i, queryCenter, queryRadius, false);
            if (nearbyEnemy == null)
            {
                continue;
            }

            Vector3 offset = transform.position - nearbyEnemy.transform.position;
            offset.y = 0f;
            float distance = offset.magnitude;
            if (distance >= enemyAvoidanceRadius || Mathf.Abs(transform.position.y - nearbyEnemy.transform.position.y) > 0.75f)
            {
                continue;
            }

            if (distance > 0.001f)
            {
                Vector3 towardEnemy = -offset / distance;
                if (Vector3.Dot(direction, towardEnemy) < -0.25f)
                {
                    continue;
                }
            }

            float weight = 1f - distance / enemyAvoidanceRadius;
            if (weight > dominantWeight)
            {
                dominantWeight = weight;
                dominantNeighbor = nearbyEnemy;
            }
        }

        bool shouldAttemptBypass = false;
        if (dominantNeighbor != null && dominantWeight > 0.25f)
        {
            Vector3 towardStoppedNeighbor = dominantNeighbor.transform.position - transform.position;
            towardStoppedNeighbor.y = 0f;
            if (towardStoppedNeighbor.sqrMagnitude > 0.0001f
                && Vector3.Dot(direction, towardStoppedNeighbor.normalized) > 0.7f
                && dominantNeighbor.IsCrowdMovementStalled())
            {
                shouldAttemptBypass = true;
            }
        }

        LocalAvoidanceSettings settings = new LocalAvoidanceSettings(
            enemyAvoidanceRadius,
            enemyAvoidanceSideHoldDuration,
            enemyAvoidanceSideBias,
            enemyAvoidanceStrength,
            enemyAvoidanceMaximumWeight,
            localAvoidanceTurnRate,
            ResolveLocalAvoidanceMaximumAngle(),
            ResolveLocalAvoidanceMinimumForwardAlignment());

        Vector3 result = localAvoidanceModule.ComputeAvoidanceDisplacement(
            displacement,
            transform.position,
            GetInstanceID(),
            dominantNeighbor,
            dominantWeight,
            shouldAttemptBypass,
            Time.deltaTime,
            Time.time,
            settings,
            out VillagerController bypassCandidate);

        if (bypassCandidate != null)
        {
            // 前方同伴停步时先选可达侧向目标，避免后方继续压向同一条直线。
            TryStartCrowdBypass(bypassCandidate);
        }

        return result;
    }

    private Vector3 StabilizeLocalAvoidanceDirection(Vector3 desired, float distance, Vector3 forwardConstraint = default)
    {
        LocalAvoidanceSettings settings = new LocalAvoidanceSettings(
            enemyAvoidanceRadius,
            enemyAvoidanceSideHoldDuration,
            enemyAvoidanceSideBias,
            enemyAvoidanceStrength,
            enemyAvoidanceMaximumWeight,
            localAvoidanceTurnRate,
            ResolveLocalAvoidanceMaximumAngle(),
            ResolveLocalAvoidanceMinimumForwardAlignment());

        return localAvoidanceModule.StabilizeDirection(desired, distance, Time.deltaTime, settings, forwardConstraint);
    }

    /// <summary>
    /// 局部避让只允许在身体仍能完成转向的扇区内修正路径。追击是主线，
    /// 避让只负责让开相邻敌人，不能把位移改成侧走或后退。
    /// </summary>
    private float ResolveLocalAvoidanceMaximumAngle()
    {
        float facingSafeAngle = Mathf.Max(5f, movementFacingStopAngle - 5f);
        return Mathf.Min(Mathf.Clamp(enemyAvoidanceMaximumAngle, 5f, 60f), facingSafeAngle);
    }

    private float ResolveLocalAvoidanceMinimumForwardAlignment()
    {
        return Mathf.Cos(ResolveLocalAvoidanceMaximumAngle() * Mathf.Deg2Rad);
    }

    /// <summary>
    /// 这是站立追击写入位移前的最后一道约束。局部避让的内部稳定缓存可能
    /// 仍保留上一段路径的侧向方向；不能让它越过本帧追击方向的安全扇区，
    /// 否则朝向限速会把有效追击路径错误地压成零位移。
    /// </summary>
    private Vector3 ConstrainAvoidanceToPursuitDirection(Vector3 avoidanceDisplacement, Vector3 pursuitDirection)
    {
        avoidanceDisplacement.y = 0f;
        pursuitDirection.y = 0f;
        if (avoidanceDisplacement.sqrMagnitude <= 0.000001f || pursuitDirection.sqrMagnitude <= 0.000001f)
        {
            return avoidanceDisplacement;
        }

        float distance = avoidanceDisplacement.magnitude;
        Vector3 avoidanceDirection = avoidanceDisplacement / distance;
        pursuitDirection.Normalize();
        if (Vector3.Dot(avoidanceDirection, pursuitDirection) >= ResolveLocalAvoidanceMinimumForwardAlignment())
        {
            return avoidanceDisplacement;
        }

        Vector3 constrainedDirection = Vector3.RotateTowards(pursuitDirection, avoidanceDirection, Mathf.Deg2Rad * ResolveLocalAvoidanceMaximumAngle(), 0f);
        return constrainedDirection.normalized * distance;
    }

    internal bool HasActivePlatformExitClearance
    {
        get
        {
            if (specialTraversal != null && specialTraversal.HasActivePlatformExitClearance)
            {
                return true;
            }

            return false;
        }
    }

    internal void ClearStaleSawmanIntroTauntAfterTraversal()
    {
        if (chainsawBridge != null)
        {
            chainsawBridge.MarkIntroTauntResolvedAfterTraversal();
        }
    }

    private bool IsOnSecondFloorOuterPlatformArea(Vector3 displacement)
    {
        HouseThreeRegionNavigation region = HouseThreeRegionNavigation.Current;
        if (region == null)
        {
            return false;
        }

        if (region.IsOnSecondFloorOuterPlatform(transform.position))
        {
            return true;
        }

        Vector3 direction = displacement;
        direction.y = 0f;
        if (direction.sqrMagnitude > 0.0001f)
        {
            direction.Normalize();
        }

        Vector3 probe = transform.position + direction * Mathf.Max(0.35f, doorOpenProbeDistance);
        return region.IsOnSecondFloorOuterPlatform(probe);
    }

    private bool IsInsideTraversalBottleneck(Vector3 displacement)
    {
        Vector3 direction = displacement;
        direction.y = 0f;
        if (direction.sqrMagnitude > 0.0001f)
        {
            direction.Normalize();
        }

        Vector3 probe = transform.position + direction * Mathf.Max(0.35f, doorOpenProbeDistance);
        return DoorController.IsInsideOpenPassage(transform.position, 2.75f) || DoorController.IsInsideOpenPassage(probe, 2.75f);
    }

    private Vector3 MoveWithCollision(Vector3 displacement, bool strictActionCollision = false, bool applyLocalAvoidance = true, bool ignorePlayer = false)
    {
        displacement.y = 0f;
        if (!strictActionCollision && CurrentMovementMode == EnemyMovementMode.StandingPathRootMotion && !standingDirectPursuitForFrame && !IsCrowdBypassing && PlantNearHouseThreeTread(transform.position) && agent != null && agent.TryGetCurrentWaypoint(out Vector3 /* 当前路径点。 */ currentWaypoint))
        {
            Vector3 toWaypoint = Vector3.ProjectOnPlane(currentWaypoint - transform.position, Vector3.up);
            // 长帧的整步可能越过近路点，再跨数级台阶返回，永远无法满足
            // 同时到达的高度条件。先实际踩到当前路点，再由寻路代理推进。
            if (toWaypoint.sqrMagnitude > .000001f && Vector3.Dot(toWaypoint.normalized, displacement.normalized) > .8f)
            {
                displacement = Vector3.ClampMagnitude(displacement, toWaypoint.magnitude);
            }
        }

        float distance = displacement.magnitude;
        bool useSubsteps = PlantNearHouseThreeTread(transform.position) || OwnsImpactGroundMotion || strictActionCollision;
        if (distance <= .12f || !useSubsteps)
        {
            return ExecuteCollisionMovement(displacement, strictActionCollision, applyLocalAvoidance, Time.deltaTime, ignorePlayer);
        }

        // 一帧较长时仍沿实体踏面连续移动，避免先横跨数阶再失去高度归属。
        // 高速击飞/受击同样拆分短步，防止单帧跨越墙面厚度，并保留首次撞墙接触。
        Vector3 startPoint = transform.position;
        int count = Mathf.CeilToInt(distance / .12f);
        Vector3 shortStep = displacement / count;
        for (int i = 0; i < count; i++)
        {
            var actual = ExecuteCollisionMovement(shortStep, strictActionCollision, applyLocalAvoidance, Time.deltaTime / count, ignorePlayer);
            if (!OwnsImpactGroundMotion)
            {
                MaintainGroundContact();
            }
            if (OwnsImpactGroundMotion && GroundMovementSolver.LastWallContact.hitWall)
            {
                break;
            }
            if (actual.sqrMagnitude < .00000001f)
            {
                break;
            }
        }

        return GetHorizontalMovementSince(startPoint);
    }

    private void ResetLastWallContact()
    {
        GroundMovementSolver.ResetLastWallContact();
    }

    internal bool IsQualifiedWallImpactCollider(RaycastHit hit, Vector3 moveDirection, out Vector3 horizontalNormal)
    {
        return GroundMovementSolver.IsQualifiedWallImpactCollider(hit, moveDirection, out horizontalNormal);
    }

    private bool TryRecordWallContact(RaycastHit hit, Vector3 moveDirection)
    {
        return GroundMovementSolver.TryRecordWallContact(hit, moveDirection);
    }

    private Vector3 ExecuteCollisionMovement(Vector3 displacement, bool strictActionCollision, bool applyLocalAvoidance, float timeSlice, bool ignorePlayer = false)
    {
        displacement.y = 0f;
        float requestedDistance = displacement.magnitude;
        if (requestedDistance <= 0.0001f)
        {
            return Vector3.zero;
        }

        Vector3 startPosition = transform.position;
        ResolveMovementOverlap(strictActionCollision);
        if (!strictActionCollision && applyLocalAvoidance)
        {
            displacement = ResolveLocalAvoidanceDisplacement(displacement);
        }

        VillagerController crowdBlocker = null;
        if (!strictActionCollision)
        {
            displacement = ConstrainCrowdDisplacement(displacement, out crowdBlocker);
            if (crowdBlocker != null && displacement.sqrMagnitude < requestedDistance * requestedDistance * .01f && CurrentMovementMode == EnemyMovementMode.StandingPathRootMotion && agent != null && agent.hasPath)
            {
                // 侧向避让可能偏向紧贴身后的同伴，再被人群碰撞截停。
                // 当前路点方向若仍有净空，就使用它；同样检测人群和墙体，不能穿过堵路者。
                Vector3 pathDisplacement = ResolveFacingLimitedStandingDisplacement(agent.desiredDirection * requestedDistance);
                Vector3 canWalkDisplacement = ConstrainCrowdDisplacement(pathDisplacement, out var /* 路径阻挡者。 */ pathBlocker);
                if (pathBlocker != null)
                {
                    // 紧贴安全间距时，极小的朝内分量也会令圆形人群检测截停。
                    // 沿接触切线滑动并略微分离，避免转弯时被身后角色锁死。
                    Vector3 separateDirection = Vector3.ProjectOnPlane(transform.position - pathBlocker.transform.position, Vector3.up).normalized;
                    Vector3 tangentialDisplacement = Vector3.ProjectOnPlane(pathDisplacement, separateDirection);
                    if (tangentialDisplacement.sqrMagnitude > .000001f && Vector3.Dot(tangentialDisplacement.normalized, agent.desiredDirection) >= .85f)
                    {
                        tangentialDisplacement = Vector3.ClampMagnitude(tangentialDisplacement + separateDirection * requestedDistance * .05f, requestedDistance);
                        var sliding = ConstrainCrowdDisplacement(tangentialDisplacement, out var /* 滑移中阻挡者。 */ slidingBlocker);
                        if (sliding.sqrMagnitude > canWalkDisplacement.sqrMagnitude)
                        {
                            canWalkDisplacement = sliding;
                            pathBlocker = slidingBlocker;
                        }
                    }
                }

                if (canWalkDisplacement.sqrMagnitude > displacement.sqrMagnitude + .000004f)
                {
                    displacement = canWalkDisplacement;
                    crowdBlocker = pathBlocker;
                }
            }
        }

        float distance = displacement.magnitude;
        if (distance <= 0.0001f)
        {
            if (strictActionCollision)
            {
                ResetBlockedMovement();
            }
            else
            {
                UpdateBlockedMovement(requestedDistance, startPosition, default, crowdBlocker, timeSlice);
            }

            return GetHorizontalMovementSince(startPosition);
        }

        Vector3 direction = displacement / distance;
        if (!TryGetMovementCapsule(out Vector3 /* 顶部。 */ top, out Vector3 /* 底部。 */ bottom, out float /* 半径。 */ radius, IsDead))
        {
            if (!strictActionCollision)
            {
                motionExecutor.CommitNormalPosition(transform.position + displacement);
            }

            ResetBlockedMovement();
            return GetHorizontalMovementSince(startPosition);
        }

        if (!TryFindMovementBlocker(top, bottom, radius, direction, distance + movementCollisionSkin, out RaycastHit /* 命中。 */ hit, strictActionCollision, ignorePlayer))
        {
            motionExecutor.CommitNormalPosition(transform.position + displacement);
            if (strictActionCollision)
            {
                ResetBlockedMovement();
            }
            else
            {
                // 支撑校验也会在胶囊无阻挡时裁短位移，交给同一个卡路计时处理。
                UpdateBlockedMovement(requestedDistance, startPosition, default, crowdBlocker, timeSlice);
            }

            return GetHorizontalMovementSince(startPosition);
        }

        if (!strictActionCollision && CurrentMovementMode == EnemyMovementMode.StandingPathRootMotion && TryStepOntoWalkableSeam(displacement, hit))
        {
            UpdateBlockedMovement(requestedDistance, startPosition, hit, null, timeSlice);
            return GetHorizontalMovementSince(startPosition);
        }

        float collisionClearance;
        if (strictActionCollision)
        {
            collisionClearance = Mathf.Max(0.002f, movementCollisionSkin * 2f);
        }
        else
        {
            collisionClearance = Mathf.Max(0.001f, movementCollisionSkin);
        }

        float allowedDistance = Mathf.Max(0f, hit.distance - collisionClearance);
        if (allowedDistance > 0f)
        {
            motionExecutor.CommitNormalPosition(transform.position + direction * Mathf.Min(distance, allowedDistance));
        }

        float consumedDistance = Mathf.Min(distance, allowedDistance);
        bool recordedWall = TryRecordWallContact(hit, direction);
        if (strictActionCollision || (recordedWall && (IsCombatFalling || OwnsImpactGroundMotion)))
        {
            ResetBlockedMovement();
            return GetHorizontalMovementSince(startPosition);
        }

        Vector3 remaining = displacement - direction * consumedDistance;
        Vector3 horizontalNormal = hit.normal;
        horizontalNormal.y = 0f;
        if (remaining.sqrMagnitude > 0.000001f && horizontalNormal.sqrMagnitude > 0.0001f)
        {
            horizontalNormal.Normalize();
            Vector3 slide = Vector3.ProjectOnPlane(remaining, horizontalNormal);
            slide.y = 0f;
            slide = ConstrainCrowdDisplacement(slide, out _);
            if (slide.sqrMagnitude > 0.000001f && Vector3.Dot(slide, displacement) > 0f && TryGetMovementCapsule(out top, out bottom, out radius, IsDead))
            {
                float slideDistance = slide.magnitude;
                Vector3 slideDirection = slide / slideDistance;
                if (TryFindMovementBlocker(top, bottom, radius, slideDirection, slideDistance + movementCollisionSkin, out RaycastHit /* 滑移命中。 */ slideHit, strictActionCollision, ignorePlayer))
                {
                    slideDistance = Mathf.Max(0f, slideHit.distance - collisionClearance);
                }

                if (slideDistance > 0f)
                {
                    motionExecutor.CommitNormalPosition(transform.position + slideDirection * Mathf.Min(slide.magnitude, slideDistance));
                }
            }
        }

        UpdateBlockedMovement(requestedDistance, startPosition, hit, null, timeSlice);
        return GetHorizontalMovementSince(startPosition);
    }

    private Vector3 GetHorizontalMovementSince(Vector3 startPosition)
    {
        Vector3 result = transform.position - startPosition;
        result.y = 0f;
        return result;
    }

    private bool CanRaiseRaiseMovementCapsule(float heightDifference)
    {
        return GroundMovementSolver.CanRaiseMovementCapsule(heightDifference);
    }

    private bool TryStepOntoWalkableSeam(Vector3 displacement, RaycastHit blocker)
    {
        if (GroundMovementSolver.TrySolveWalkableSeamPosition(displacement, blocker, out Vector3 landPoint))
        {
            return motionExecutor.CommitNormalPosition(landPoint);
        }

        return false;
    }

    internal bool PlantNearHouseThreeTread(Vector3 position)
    {
        return GroundMovementSolver.PlantNearHouseThreeTread(position);
    }

    private bool TryExecuteStairActionDisplacement(Vector3 displacement)
    {
        if (!PlantNearHouseThreeTread(transform.position))
        {
            return false;
        }

        displacement.y = 0f;
        bool strictCollision = CurrentState == VillagerState.Attack || CurrentState == VillagerState.CrawlAttack
            || CurrentState == VillagerState.Staggered;
        MoveWithCollision(displacement, strictCollision, false);
        MaintainGroundContact();
        return true;
    }

    private bool TryReadStairSupportHeight(Vector3 position, out float resolvedY)
    {
        return GroundMovementSolver.TryReadStairSupportHeight(position, out resolvedY);
    }

    private static float HorizontalDistance(Vector3 a, Vector3 b)
    {
        a.y = 0f;
        b.y = 0f;
        return Vector3.Distance(a, b);
    }

    private static float DistanceToSegmentHorizontal(Vector3 point, Vector3 start, Vector3 end)
    {
        point.y = 0f;
        start.y = 0f;
        end.y = 0f;
        Vector3 segment = end - start;
        float segmentLengthSquared = segment.sqrMagnitude;
        if (segmentLengthSquared <= 0.0001f)
        {
            return Vector3.Distance(point, start);
        }

        float progress = Mathf.Clamp01(Vector3.Dot(point - start, segment) / segmentLengthSquared);
        return Vector3.Distance(point, start + segment * progress);
    }

    private void BindingTraversalGeometry()
    {
        if (door03TraversalRoute == null)
        {
            door03TraversalRoute = HouseThreeTraversalGeometry.Active;
        }
    }

    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "VillagerController+通行查询项")]
    private struct TraversalQueryEntry
    {
        internal int frame, collisionVersion, pathVersion;
        internal Vector3 startPoint, endPoint, scale;
        internal Quaternion orientation;
        internal EnemyMovementMode mode;
        internal bool result;
    }

    private readonly TraversalQueryEntry[] traversalQueryCache = new TraversalQueryEntry[8];
    private int traversalQueryCursor;
    public bool CanMoveDirectlyToNavigationPoint(Vector3 target, bool ignoreAlly = false)
    {
        // 图上起点和路线裁剪只检查静态可达性。同伴的暂时占位由逐帧
        // 人群碰撞处理，不能据此把接入起点改到身后，制造对向互堵。
        if (ignoreAlly)
        {
            return DetectNavigationTraversal(target, true);
        }

        Vector3 startPoint = transform.position, scale = transform.lossyScale;
        Quaternion orientation = transform.rotation;
        int version = NavigationCollisionCache.Version;
        int pathVersion;
        if (agent != null)
        {
            pathVersion = agent.PathRequestVersion;
        }
        else
        {
            pathVersion = 0;
        }

        for (int sequence = 0; sequence < traversalQueryCache.Length; sequence++)
        {
            ref var item = ref traversalQueryCache[sequence];
            if (item.frame == Time.frameCount && item.collisionVersion == version && item.pathVersion == pathVersion && item.startPoint.Equals(startPoint) && item.endPoint.Equals(target) && item.scale.Equals(scale) && item.orientation.Equals(orientation) && item.mode == CurrentMovementMode)
            {
                CombatPerformanceCounters.traversalCacheHit++;
                return item.result;
            }
        }

        bool result = DetectNavigationTraversal(target);
        traversalQueryCache[traversalQueryCursor] = new TraversalQueryEntry
        {
            frame = Time.frameCount,
            collisionVersion = version,
            pathVersion = pathVersion,
            startPoint = startPoint,
            endPoint = target,
            scale = scale,
            orientation = orientation,
            mode = CurrentMovementMode,
            result = result
        };
        traversalQueryCursor = (traversalQueryCursor + 1) % traversalQueryCache.Length;
        return result;
    }

    private bool DetectNavigationTraversal(Vector3 target, bool ignoreAlly = false)
    {
        return GroundMovementSolver.DetectNavigationTraversal(target, ignoreAlly);
    }

    internal bool TryResolveSupportedNavigationPosition(Vector3 samplePosition, float previousHeight, out Vector3 supportedPosition)
    {
        return GroundMovementSolver.TryResolveSupportedNavigationPosition(samplePosition, previousHeight, out supportedPosition);
    }

    private float NavigationFootBottomRadius()
    {
        return GroundMovementSolver.NavigationFootBottomRadius();
    }

    private bool CanTraverseSupportedNavigationSegment(Vector3 target, bool ignoreAlly = false)
    {
        return GroundMovementSolver.CanTraverseSupportedNavigationSegment(target, ignoreAlly);
    }

    public bool CanAdvancePastCompressedSteppedWaypoint(Vector3 compressedWaypoint, Vector3 followingWaypoint)
    {
        if (agent == null)
        {
            return false;
        }

        float horizontalDistance = HorizontalDistance(transform.position, compressedWaypoint);
        if (horizontalDistance > Mathf.Max(0.05f, agent.waypointReachedRadius) || Mathf.Abs(transform.position.y - compressedWaypoint.y) <= Mathf.Max(0.05f, agent.waypointVerticalReachedTolerance))
        {
            return false;
        }

        Vector3 followingOffset = followingWaypoint - transform.position;
        followingOffset.y = 0f;
        if (followingOffset.sqrMagnitude <= 0.01f || !HasContinuousSteppedNavigationGround(followingWaypoint))
        {
            return false;
        }

        return CanMoveDirectlyToNavigationPoint(followingWaypoint);
    }

    public bool HasContinuousSteppedNavigationGround(Vector3 target)
    {
        return GroundMovementSolver.HasContinuousSteppedNavigationGround(target);
    }

    private bool HasContinuousNavigationGround(Vector3 target)
    {
        return GroundMovementSolver.HasContinuousNavigationGround(target);
    }

    private void ResolveMovementOverlap(bool strictActionCollision = false)
    {
        Vector3 desiredDirection;
        if (agent != null)
        {
            desiredDirection = agent.desiredDirection;
        }
        else
        {
            desiredDirection = transform.forward;
        }

        Vector3 recovery = GroundMovementSolver.SolveMovementOverlapRecovery(strictActionCollision, desiredDirection);
        if (recovery.sqrMagnitude > 0.000001f)
        {
            motionExecutor.CommitNormalPosition(transform.position + recovery);
        }
    }

    private void UpdateBlockedMovement(float requestedDistance, Vector3 startPosition, RaycastHit blocker = default, VillagerController crowdBlocker = null, float timeSlice = -1f)
    {
        Vector3 actual = transform.position - startPosition;
        actual.y = 0f;
        Vector3 expectedDirection;
        if (IsCrowdBypassing)
        {
            expectedDirection = localAvoidanceModule.CrowdBypassDestination - transform.position;
        }
        else if (agent != null)
        {
            expectedDirection = agent.desiredDirection;
        }
        else
        {
            expectedDirection = transform.forward;
        }

        expectedDirection.y = 0f;
        if (expectedDirection.sqrMagnitude > 0.0001f)
        {
            expectedDirection.Normalize();
        }

        float forwardProgress;
        if (expectedDirection.sqrMagnitude > 0.0001f)
        {
            forwardProgress = Vector3.Dot(actual, expectedDirection);
        }
        else
        {
            forwardProgress = actual.magnitude;
        }

        bool progressedEnough = forwardProgress >= Mathf.Max(0.0005f, requestedDistance * 0.25f);
        VillagerController resolvedBlockerEnemy = null;
        if (!progressedEnough)
        {
            if (crowdBlocker != null)
            {
                resolvedBlockerEnemy = crowdBlocker;
            }
            else if (blocker.collider != null)
            {
                resolvedBlockerEnemy = NavigationCollisionCache.Enemy(blocker.collider);
            }
        }

        float effectiveDeltaTime;
        if (timeSlice >= 0f)
        {
            effectiveDeltaTime = timeSlice;
        }
        else
        {
            effectiveDeltaTime = Time.deltaTime;
        }

        BlockedMovementRecoveryAction recoveryAction = localAvoidanceModule.EvaluateBlockedMovement(
            progressedEnough,
            resolvedBlockerEnemy,
            effectiveDeltaTime,
            Time.time,
            blockedRepathDelay,
            blockedRepathInterval);

        if (recoveryAction == BlockedMovementRecoveryAction.None || recoveryAction == BlockedMovementRecoveryAction.Cleared)
        {
            return;
        }

        if (recoveryAction == BlockedMovementRecoveryAction.TryCrowdBypass)
        {
            VillagerController currentBlocker = localAvoidanceModule.LastMovementBlockerEnemy;
            if (currentBlocker != null && TryStartCrowdBypass(currentBlocker))
            {
                return;
            }
        }

        bool registeredHazard = agent != null && blocker.collider != null && agent.RegisterStaticObstacleHazard(blocker, ResolveMovementHazardRadius());
        HouseThreeRegionNavigation region = HouseThreeRegionNavigation.Current;
        bool blockedOnPlatform = region != null
            && region.TreadRegion(transform.position) == VillageTraversalRegion.SecondFloorOuterPlatform
            && localAvoidanceModule.LastMovementBlockerEnemy == null;
        if (!registeredHazard && agent != null && (agent.CurrentPathState == PathAgentState.Failed || blockedOnPlatform))
        {
            agent.ForceRepath();
        }
    }

    private void ResetBlockedMovement()
    {
        localAvoidanceModule.ResetBlockedMovement();
    }

    private float ResolveMovementHazardRadius()
    {
        return GroundMovementSolver.ResolveMovementHazardRadius();
    }

    private bool TryGetMovementCapsule(out Vector3 top, out Vector3 bottom, out float radius, bool includeDisabled = false)
    {
        return GroundMovementSolver.TryGetMovementCapsule(out top, out bottom, out radius, includeDisabled);
    }

    internal Vector3 PreviewStandingAttackDisplacement(Vector3 displacement)
    {
        float distance = displacement.magnitude;
        if (distance <= .0001f || !TryGetMovementCapsule(out Vector3 top, out Vector3 bottom, out float radius))
        {
            return Vector3.zero;
        }

        Vector3 direction = displacement / distance;
        if (!TryFindMovementBlocker(top, bottom, radius, direction, distance + movementCollisionSkin,
            out RaycastHit hit, strictActionCollision: true))
        {
            return displacement;
        }

        float clearance = Mathf.Max(.002f, movementCollisionSkin * 2f);
        return direction * Mathf.Clamp(hit.distance - clearance, 0f, distance);
    }

    private bool TryFindMovementBlocker(Vector3 top, Vector3 bottom, float radius, Vector3 direction, float distance, out RaycastHit nearestHit, bool strictActionCollision = false, bool ignorePlayer = false, bool ignoreAlly = false)
    {
        return GroundMovementSolver.TryFindMovementBlocker(top, bottom, radius, direction, distance, out nearestHit, strictActionCollision, ignorePlayer, ignoreAlly);
    }

    private bool ShouldDeferCurrentIngressDoorBlocker(Collider collider)
    {
        return GroundMovementSolver.ShouldDeferCurrentIngressDoorBlocker(collider);
    }

    private bool IsInvalidInitialMovementHit(RaycastHit hit, float radius, float castDistance, Vector3? castOrigin = null)
    {
        return GroundMovementSolver.IsInvalidInitialMovementHit(hit, radius, castDistance, castOrigin);
    }

    private bool HasRaisedMovementBlocker(Collider expectedCollider, Vector3 top, Vector3 bottom, float radius, Vector3 direction, float distance)
    {
        return GroundMovementSolver.HasRaisedMovementBlocker(expectedCollider, top, bottom, radius, direction, distance);
    }

    private bool IsSupportingGroundContact(Collider collider)
    {
        return GroundMovementSolver.IsSupportingGroundContact(collider);
    }

    private float ResolveAllowedPathStepUp()
    {
        return GroundMovementSolver.ResolveAllowedPathStepUp();
    }

    private bool CanTraverseCurrentPathGround(Collider expectedCollider, Vector3 direction, float forwardDistance)
    {
        return GroundMovementSolver.CanTraverseCurrentPathGround(expectedCollider, direction, forwardDistance);
    }

    private bool IgnoreWindowImpactCollider(Collider other)
    {
        return GroundMovementSolver.IgnoreWindowImpactCollider(other);
    }

    private bool ShouldIgnoreMovementCollider(Collider collider, Vector3 contactPoint, bool strictActionCollision = false)
    {
        return GroundMovementSolver.ShouldIgnoreMovementCollider(collider, contactPoint, strictActionCollision);
    }

    private static bool IsNavigationObstacle(Collider collider) => NavigationCollisionCache.IsObstacle(collider);
    // ================================================================
    //  移动诊断
    // ================================================================
    public bool IsCrowdBypassing
    {
        get { return localAvoidanceModule.IsCrowdBypassing(Time.time); }
    }

    private void UpdateCrowdBypass()
    {
        bool interrupted = IsDead || pendingHit || pendingCrawl || pendingStandUp || IsQTEControlled;
        LeonController currentPlayer = Player;
        bool hasPlayer = currentPlayer != null;
        Vector3 playerPosition = Vector3.zero;
        if (hasPlayer)
        {
            playerPosition = currentPlayer.transform.position;
        }

        CrowdBypassEndReason endReason = localAvoidanceModule.EvaluateBypassUpdate(
            transform.position,
            interrupted,
            hasPlayer,
            playerPosition,
            Time.time);

        if (endReason == CrowdBypassEndReason.None || endReason == CrowdBypassEndReason.StillActive)
        {
            return;
        }

        if (EnemyCombatTimeline.IsRecord(this))
        {
            string reasonText;
            if (endReason == CrowdBypassEndReason.Arrived)
            {
                reasonText = "抵达侧向目标，恢复追击玩家";
            }
            else if (endReason == CrowdBypassEndReason.Interrupted)
            {
                reasonText = "角色动作接管";
            }
            else if (endReason == CrowdBypassEndReason.PlayerMoved)
            {
                reasonText = "玩家目标变化";
            }
            else
            {
                reasonText = "短暂绕行到期";
            }

            EnemyCombatTimeline.Record(this, "绕行结束", reasonText);
        }

        if (EnemyAIManager.HasInstance)
        {
            EnemyAIManager.Instance.InvalidatePursuitDestination(this);
        }

        if (!interrupted && CurrentState == VillagerState.Chase && agent != null)
        {
            agent.ResetPath();
            agent.InvalidatePursuitResolutionCache();
            InvalidateChaseRefreshFrame();
            RefreshChaseDestination();
        }
    }

    private bool TryStartCrowdBypass(VillagerController blocker)
    {
        if (blocker == null || blocker.IsDead || Player == null || CurrentState != VillagerState.Chase || !ShouldChasePlayer || !localAvoidanceModule.CanAttemptCrowdBypass(Time.time))
        {
            return false;
        }

        HouseThreeRegionNavigation outerRegion = HouseThreeRegionNavigation.Current;
        bool onOuterPlatform = outerRegion != null && outerRegion.IsOnSecondFloorOuterPlatform(transform.position);
        if (onOuterPlatform && outerRegion.IsInsideOuterPlatformWindowExclusionZone(transform.position, 1.35f))
        {
            return false;
        }

        localAvoidanceModule.MarkCrowdBypassAttemptCooldown(Time.time, 0.8f);
        // forward（前向）：在通道或桥面上优先按当前寻路方向错身，避免垂直玩家方向把角色挤向悬崖或窗口。
        Vector3 forward = Vector3.zero;
        if (agent != null && agent.hasPath && agent.desiredDirection.sqrMagnitude > 0.01f)
        {
            forward = agent.desiredDirection;
        }
        else
        {
            forward = Player.transform.position - transform.position;
        }
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.01f)
        {
            return false;
        }

        forward.Normalize();
        if (IsInsideTraversalBottleneck(forward) || IsNavigationTraversalProtected || (agent != null && agent.RequiresPrecisePathFollowing))
        {
            if (EnemyCombatTimeline.IsRecord(this))
            {
                global::VillagerController argumentValue183 = this;
                // 按原顺序缓存的实参文字“绕行受限”。
                string argumentValue184 = "绕行受限";
                // 按原顺序缓存的实参文字的返回结果。
                global::CombatDiagnosticFields argumentValue185 = CombatDiagnosticFields.Text("原因", "保留特殊通路队列");
                // 按原顺序缓存的实参文字“前方”。
                string argumentValue182 = "前方";
                // 分支选出的阻挡者的诊断敌人数量。
                int selectedValue181;
                if (blocker != null)
                {
                    selectedValue181 = blocker.diagnosticEnemyNumber;
                }
                else
                {
                    selectedValue181 = 0;
                }

                EnemyCombatTimeline.Record(argumentValue183, argumentValue184, argumentValue185, CombatDiagnosticFields.Count(argumentValue182, selectedValue181));
            }

            return false;
        }

        Vector3 side = Vector3.Cross(Vector3.up, forward);
        float offset = Vector3.Dot(transform.position - blocker.transform.position, side);
        int sign;
        if (Mathf.Abs(offset) > 0.05f)
        {
            // 分支选出的1。
            int selectedValue186;
            if (offset > 0f)
            {
                selectedValue186 = 1;
            }
            else
            {
                selectedValue186 = -1;
            }

            sign = (selectedValue186);
        }
        else
        {
            if ((((GetInstanceID() >> 2) ^ (GetInstanceID() >> 5)) & 1) == 0)
            {
                sign = 1;
            }
            else
            {
                sign = -1;
            }
        }

        if (onOuterPlatform)
        {
            // 二楼外平台木板桥优先向可走宽度更大的一侧（例如右侧橙色踏板）错身绕行。
            float positiveWidth = MeasureOuterPlatformLateralClearance(outerRegion, forward, side, 1);
            float negativeWidth = MeasureOuterPlatformLateralClearance(outerRegion, forward, side, -1);
            if (positiveWidth > negativeWidth + 0.15f)
            {
                sign = 1;
            }
            else if (negativeWidth > positiveWidth + 0.15f)
            {
                sign = -1;
            }
        }

        int maxAttempts = 6;
        if (onOuterPlatform)
        {
            maxAttempts = 8;
        }

        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            int trialSign;
            if (attempt % 2 == 0)
            {
                trialSign = sign;
            }
            else
            {
                trialSign = -sign;
            }

            float width;
            if (onOuterPlatform)
            {
                int tier = attempt / 2;
                if (tier == 0)
                {
                    width = 0.85f;
                }
                else if (tier == 1)
                {
                    width = 1.25f;
                }
                else if (tier == 2)
                {
                    width = 1.65f;
                }
                else
                {
                    width = 2.0f;
                }
            }
            else
            {
                width = Mathf.Max(0.9f, ResolveMovementHazardRadius() * 2f + 0.2f) + (attempt / 2) * 0.35f;
            }

            Vector3 candidate = transform.position + side * trialSign * width + forward * 0.3f;
            if (!TryResolveReachableNavigationPoint(candidate, out Vector3 /* 解算后的。 */ resolved) || HorizontalDistance(candidate, resolved) > 0.35f || (Mathf.Abs(resolved.y - transform.position.y) > 0.35f && !HasContinuousSteppedNavigationGround(resolved)) || IsCrowdBypassDestinationOccupied(resolved))
            {
                continue;
            }

            if (onOuterPlatform && (!outerRegion.IsOnSecondFloorOuterPlatform(resolved) || outerRegion.IsInsideOuterPlatformWindowExclusionZone(resolved, 1.35f)))
            {
                continue;
            }

            if (!CanMoveDirectlyToNavigationPoint(resolved))
            {
                continue;
            }

            BeginTemporaryAvoidance(resolved);
            if (EnemyCombatTimeline.IsRecord(this))
            {
                global::VillagerController argumentValue194 = this;
                // 按原顺序缓存的实参文字“绕行开始”。
                string argumentValue195 = "绕行开始";
                // 按原顺序缓存的实参文字“前方”。
                string argumentValue191 = "前方";
                // 分支选出的阻挡者的诊断敌人数量。
                int selectedValue190;
                if (blocker != null)
                {
                    selectedValue190 = blocker.diagnosticEnemyNumber;
                }
                else
                {
                    selectedValue190 = 0;
                }

                // 按原顺序缓存的实参数量的返回结果。
                global::CombatDiagnosticFields argumentValue196 = CombatDiagnosticFields.Count(argumentValue191, selectedValue190);
                // 按原顺序缓存的实参文字“选择”。
                string argumentValue193 = "选择";
                string selectedValue192;
                if (trialSign > 0)
                {
                    selectedValue192 = "右侧";
                }
                else
                {
                    selectedValue192 = "左侧";
                }

                EnemyCombatTimeline.Record(argumentValue194, argumentValue195, argumentValue196, CombatDiagnosticFields.Text(argumentValue193, selectedValue192), CombatDiagnosticFields.Position("目标", resolved));
            }

            return true;
        }

        if (TryMutualBlockingYield(blocker))
        {
            return true;
        }

        if (EnemyCombatTimeline.IsRecord(this))
        {
            global::VillagerController argumentValue199 = this;
            // 按原顺序缓存的实参文字“绕行受限”。
            string argumentValue200 = "绕行受限";
            // 按原顺序缓存的实参文字的返回结果。
            global::CombatDiagnosticFields argumentValue201 = CombatDiagnosticFields.Text("原因", "两侧没有同层可达空间");
            // 按原顺序缓存的实参文字“前方”。
            string argumentValue198 = "前方";
            // 分支选出的阻挡者的诊断敌人数量。
            int selectedValue197;
            if (blocker != null)
            {
                selectedValue197 = blocker.diagnosticEnemyNumber;
            }
            else
            {
                selectedValue197 = 0;
            }

            EnemyCombatTimeline.Record(argumentValue199, argumentValue200, argumentValue201, CombatDiagnosticFields.Count(argumentValue198, selectedValue197));
        }

        return false;
    }

    private void BeginTemporaryAvoidance(Vector3 target)
    {
        float expiresAt = Time.time + Mathf.Max(.75f, HorizontalDistance(transform.position, target) / Mathf.Max(.5f, agent.speed) + .35f);
        localAvoidanceModule.BeginTemporaryAvoidance(target, Player.transform.position, expiresAt);
        standingPathDirectionFrame = -1;
        if (EnemyAIManager.HasInstance)
        {
            EnemyAIManager.Instance.InvalidatePursuitDestination(this);
        }

        agent.ResetPath();
        agent.isStopped = false;
        InvalidateChaseRefreshFrame();
        RefreshChaseDestination();
    }

    private bool TryMutualBlockingYield(VillagerController blocker)
    {
        // 双方都有有效路线也可能相互堵住。固定由离追击目标较远的一方
        // 先腾出真实空间，不创建通路票据，也不取消身体碰撞。
        HouseThreeRegionNavigation outerRegion = HouseThreeRegionNavigation.Current;
        bool onOuterPlatform = outerRegion != null && outerRegion.IsOnSecondFloorOuterPlatform(transform.position);
        if (onOuterPlatform && outerRegion.IsInsideOuterPlatformWindowExclusionZone(transform.position, 1.35f))
        {
            return false;
        }

        if (localAvoidanceModule.MovementBlockedDuration < .6f
            || blocker.localAvoidanceModule.LastMovementBlockerEnemy != this
            || blocker.localAvoidanceModule.MovementBlockedDuration < .6f
            || blocker.IsCrowdBypassing
            || blocker.CurrentState != VillagerState.Chase
            || blocker.IsNavigationTraversalProtected)
        {
            return false;
        }

        float gap;
        if (onOuterPlatform && agent != null && agent.HasDestination && blocker.Agent != null && blocker.Agent.HasDestination)
        {
            gap = HorizontalDistance(transform.position, agent.Destination) - HorizontalDistance(blocker.transform.position, blocker.Agent.Destination);
        }
        else
        {
            gap = HorizontalDistance(transform.position, Player.transform.position) - HorizontalDistance(blocker.transform.position, Player.transform.position);
        }
        if (gap < -.1f || Mathf.Abs(gap) <= .1f && GetInstanceID() < blocker.GetInstanceID())
        {
            return false;
        }

        Vector3 farAway = Vector3.ProjectOnPlane(transform.position - blocker.transform.position, Vector3.up).normalized;
        Vector3 sideDirection = Vector3.Cross(Vector3.up, farAway);
        for (int distanceLevel = 0; distanceLevel < 3; distanceLevel++)
        {
            // 优先尝试侧向错身让路，避免先笔直倒退堵死后排追兵。
            int[] sideOrder = { 1, 2, 3, 4, 0 };
            for (int orderIndex = 0; orderIndex < sideOrder.Length; orderIndex++)
            {
                int sideLevel = sideOrder[orderIndex];
                float strafe;
                float backwardScale = 1f;
                if (sideLevel == 0)
                {
                    strafe = 0f;
                }
                else
                {
                    float lateralStep;
                    if (onOuterPlatform)
                    {
                        if (sideLevel <= 2)
                        {
                            lateralStep = 0.85f;
                        }
                        else
                        {
                            lateralStep = 1.45f;
                        }
                    }
                    else
                    {
                        lateralStep = ((sideLevel + 1) / 2) * 0.45f;
                    }

                    int selectedValue202;
                    if (sideLevel % 2 == 0)
                    {
                        selectedValue202 = -1;
                    }
                    else
                    {
                        selectedValue202 = 1;
                    }

                    strafe = lateralStep * selectedValue202;
                    backwardScale = 0.45f;
                }

                Vector3 candidate = transform.position + farAway * ((.65f + distanceLevel * .35f) * backwardScale) + sideDirection * strafe;
                if (!TryResolveSupportedNavigationPosition(candidate, transform.position.y, out Vector3 /* 支撑。 */ support) || Mathf.Abs(support.y - transform.position.y) > .35f || IsCrowdBypassDestinationOccupied(support) || !CanMoveDirectlyToNavigationPoint(support))
                {
                    continue;
                }

                if (onOuterPlatform && (!outerRegion.IsOnSecondFloorOuterPlatform(support) || outerRegion.IsInsideOuterPlatformWindowExclusionZone(support, 1.35f)))
                {
                    continue;
                }

                BeginTemporaryAvoidance(support);
                return true;
            }
        }

        return false;
    }

    private float MeasureOuterPlatformLateralClearance(HouseThreeRegionNavigation outerRegion, Vector3 forward, Vector3 side, int sideSign)
    {
        if (outerRegion == null)
        {
            return 0f;
        }

        float furthest = 0f;
        float[] probes = { 0.85f, 1.25f, 1.65f };
        for (int index = 0; index < probes.Length; index++)
        {
            float distance = probes[index];
            Vector3 probe = transform.position + side * (sideSign * distance) + forward * 0.3f;
            if (!TryResolveReachableNavigationPoint(probe, out Vector3 resolved))
            {
                continue;
            }

            if (HorizontalDistance(probe, resolved) <= 0.35f &&
                outerRegion.IsOnSecondFloorOuterPlatform(resolved) &&
                !outerRegion.IsInsideOuterPlatformWindowExclusionZone(resolved, 1.35f) &&
                !IsCrowdBypassDestinationOccupied(resolved))
            {
                furthest = distance;
            }
        }

        return furthest;
    }

    internal void RecordTimelineAnimationChanges()
    {
        if (!EnemyCombatTimeline.IsRecord(this) || anim == null)
        {
            return;
        }

        var current = anim.GetCurrentAnimatorStateInfo(0);
        bool transition = anim.IsInTransition(0);
        int next;
        if (transition)
        {
            next = anim.GetNextAnimatorStateInfo(0).shortNameHash;
        }
        else
        {
            next = 0;
        }

        if (timelineAnimationInitialized && timelineBaseAnimation == current.shortNameHash && timelineNextAnimation == next && timelineAnimationTransition == transition)
        {
            return;
        }

        int previous = timelineBaseAnimation;
        timelineBaseAnimation = current.shortNameHash;
        timelineNextAnimation = next;
        timelineAnimationTransition = transition;
        timelineAnimationInitialized = true;
        if (EnemyCombatTimeline.IsRecord(this))
        {
            EnemyCombatTimeline.Record(this, "动画状态切换", CombatDiagnosticFields.Count("前动画标识", previous), CombatDiagnosticFields.Count("基础标识", current.shortNameHash), CombatDiagnosticFields.Count("过渡目标标识", next), CombatDiagnosticFields.Text("处于过渡", EnemyCombatTimeline.Describe(transition)), CombatDiagnosticFields.Count("动画进度", current.normalizedTime), CombatDiagnosticFields.Count("动画移动参数", anim.GetFloat(HashMoveSpeed)), CombatDiagnosticFields.Text("角色状态", EnemyCombatTimeline.Describe(CurrentState)));
        }
    }

    internal string BuildCombatTimelineSnapshot()
    {
        if (!EnemyCombatTimeline.IsRecord(this))
        {
            return string.Empty;
        }

        var text = new System.Text.StringBuilder(2048);
        CollectCombatTimelineSnapshot().AppendValue(text);
        return text.ToString();
    }

    internal CombatTimelineSnapshot CollectCombatTimelineSnapshot()
    {
        string reason;
        if (!gameObject.activeInHierarchy || !enabled || !IsActive)
        {
            reason = "对象或模拟停用";
        }
        else if (!IsRuntimeInitialized)
        {
            reason = "初始化尚未完成";
        }
        else if (IsDead)
        {
            reason = "死亡";
        }
        else if (IsQTEControlled)
        {
            reason = "配对动作接管";
        }
        else if (pendingHit)
        {
            reason = "受击优先级接管";
        }
        else if (pendingCrawl || pendingStandUp)
        {
            reason = "倒地或起身接管";
        }
        else if (IsVillageEntranceCombatLocked)
        {
            reason = "尚未触发入村战斗";
        }
        else if (pursuitIngressPhase == PursuitIngressPhase.WaitingForPassage)
        {
            reason = "门洞通行排队";
        }
        else if (CurrentState == VillagerState.Attack || CurrentState == VillagerState.CrawlAttack)
        {
            reason = "攻击动作进行中";
        }
        else if (combatHoldActive)
        {
            reason = "近战或包围槽待命";
        }
        else if (IsCrowdBypassing)
        {
            reason = "绕过前方同伴";
        }
        else if (agent == null || !agent.enabled)
        {
            reason = "寻路组件未启用";
        }
        else if (agent.isStopped)
        {
            reason = "路径被停止";
        }
        else if (agent.CurrentPathState == PathAgentState.Failed)
        {
            reason = "路径计算失败";
        }
        else if (agent.CurrentPathState == PathAgentState.Calculating)
        {
            reason = "等待路径计算";
        }
        else if (agent.CurrentPathState == PathAgentState.Arrived)
        {
            reason = "抵达路径终点";
        }
        else if (localAvoidanceModule.MovementBlockedDuration > 0.15f)
        {
            reason = "碰撞或前方同伴阻塞";
        }
        else if (lastStableStandingMoveDirection.sqrMagnitude < 0.001f)
        {
            reason = "尚无本帧路径方向";
        }
        else if (Vector3.Angle(transform.forward, lastStableStandingMoveDirection) > movementFacingStopAngle)
        {
            reason = "转身对齐后才能前进";
        }
        else if (hasStandingRootMotionSpeed && standingRootMotionSpeed < 0.02f)
        {
            reason = "动画速度近零，保留追击最低推进速度";
        }
        else
        {
            reason = "路径追击中";
        }

        global::CombatTimelineSnapshot createdValue206 = new CombatTimelineSnapshot();
        createdValue206.state = CurrentState;
        createdValue206.movement = CurrentMovementMode;
        createdValue206.reason = reason;
        createdValue206.position = transform.position;
        createdValue206.joinCombat = combatEngaged;
        createdValue206.hitReaction = pendingHit;
        createdValue206.attackComplete = attackFinished;
        createdValue206.attackCooldown = Mathf.Max(0, lastAttackTime + attackCooldown - Time.time);
        createdValue206.hasPath = agent != null;
        createdValue206.stop = agent == null || agent.isStopped;
        createdValue206.rootSpeed = standingRootMotionSpeed;
        createdValue206.requestSpeed = lastStandingCommandedSpeed;
        VillagerController blockerEnemy = localAvoidanceModule.LastMovementBlockerEnemy;
        if (blockerEnemy != null)
        {
            createdValue206.blockingPathAlly = blockerEnemy.diagnosticEnemyNumber;
        }
        else
        {
            createdValue206.blockingPathAlly = 0;
        }

        createdValue206.blockedTime = localAvoidanceModule.MovementBlockedDuration;
        createdValue206.doorway = EnemyCombatTimeline.Describe(pursuitIngressPhase);
        if (HouseThreeRegionNavigation.Current != null)
        {
            createdValue206.stair = HouseThreeRegionNavigation.Current.TreadRegion(transform.position).ToString();
        }
        else
        {
            createdValue206.stair = "未配置";
        }

        var snapshot = createdValue206;
        var player = Player;
        if (player != null)
        {
            snapshot.hasPlayer = true;
            snapshot.playerPosition = player.transform.position;
            snapshot.distance = HorizontalDistance(snapshot.position, snapshot.playerPosition);
            snapshot.heightDifference = Mathf.Abs(snapshot.position.y - snapshot.playerPosition.y);
        }

        if (agent != null)
        {
            snapshot.path = agent.CurrentPathState;
            snapshot.target = agent.Destination;
            snapshot.hasWaypoint = agent.TryGetCurrentWaypoint(out snapshot.waypoint);
            snapshot.requestVersion = agent.PathRequestVersion;
            snapshot.waypointSequence = agent.CurrentWaypointIndex;
            snapshot.pathDirection = agent.desiredDirection;
            snapshot.chaseDirection = lastStableStandingMoveDirection;
            snapshot.angle = Vector3.Angle(transform.forward, lastStableStandingMoveDirection);
            snapshot.intentDisplacement = diagStandingRequestedDisplacement;
            snapshot.avoidanceDisplacement = diagStandingAvoidanceDisplacement;
            snapshot.speedLimitDisplacement = diagStandingFacingLimitedDisplacement;
        }

        if (anim != null)
        {
            var state = anim.GetCurrentAnimatorStateInfo(0);
            snapshot.hasAnimation = true;
            snapshot.animationIdentifier = state.shortNameHash;
            snapshot.animationProgress = state.normalizedTime;
            snapshot.animationSpeed = anim.GetFloat(HashMoveSpeed);
            snapshot.animationTransition = anim.IsInTransition(0);
        }

        if (EnemyAIManager.HasInstance)
        {
            EnemyAIManager.Instance.FillCombatTimelineSnapshot(this, ref snapshot);
        }

        return snapshot;
    }

    private float nextMovementDiagnosticTime;
    internal bool CanLogMovementDiagnostic => enableMovementDiagnostic && Time.time >= nextMovementDiagnosticTime;

    private void DiagLog(string tag, string msg)
    {
        if (!CanLogMovementDiagnostic)
        {
            return;
        }

        nextMovementDiagnosticTime = Time.time + 1f;
        Debug.Log($"[移动诊断][{gameObject.name}][F{Time.frameCount}][T{Time.time:F3}] [{tag}] {msg}", this);
    }

    public void DiagLogBT(string phase, string taskName)
    {
        if (!CanLogMovementDiagnostic)
        {
            return;
        }

        if (CanLogMovementDiagnostic)
        {
            DiagLog("行为树", $"{phase}: {taskName}, 状态={observableState}, 移动模式={CurrentMovementMode}");
        }
    }

    private void DiagLogAnimParams()
    {
        if (!CanLogMovementDiagnostic || anim == null)
        {
            return;
        }

        if (CanLogMovementDiagnostic)
        {
            DiagLog("动画参数", $"MoveSpeed={anim.GetFloat(HashMoveSpeed):F3}, " + $"MoveX={anim.GetFloat(HashMoveX):F3}, " + $"MoveY={anim.GetFloat(HashMoveY):F3}, " + $"HIT={anim.GetBool(HashHitDiagnostic)}, " + $"IsCrawl={anim.GetBool(HashIsCrawl)}, " + $"CanTripOver={anim.GetBool(HashCanTripOver)}, " + $"HealthRatio={anim.GetFloat(HashHealthRatio):F3}, " + $"ATK={anim.GetBool(HashATK)}, " + $"HitDir={anim.GetInteger(HashHitDir)}");
        }
    }

    private string DiagBuildSnapshot()
    {
        System.Text.StringBuilder sb = new System.Text.StringBuilder(512);
        // 位置与位移
        Vector3 pos = transform.position;
        Vector3 disp;
        if (diagFirstSample)
        {
            disp = Vector3.zero;
        }
        else
        {
            disp = pos - diagLastSamplePos;
        }

        sb.Append($"位置=({pos.x:F3},{pos.y:F3},{pos.z:F3}), ");
        sb.Append($"位移=({disp.x:F4},{disp.y:F4},{disp.z:F4}), 幅度={disp.magnitude:F4}, ");
        // 玩家信息
        LeonController player = Player;
        if (player != null)
        {
            Vector3 ppos = player.transform.position;
            float dist = PlayerDistance;
            Vector3 dirToPlayer = ppos - pos;
            dirToPlayer.y = 0f;
            float facingAngle;
            if (dirToPlayer.sqrMagnitude > 0.001f)
            {
                facingAngle = Vector3.Angle(transform.forward, dirToPlayer.normalized);
            }
            else
            {
                facingAngle = 0f;
            }

            sb.Append($"玩家=({ppos.x:F3},{ppos.y:F3},{ppos.z:F3}), 距离={dist:F2}, 朝向角={facingAngle:F1}, ");
        }
        else
        {
            sb.Append("玩家=null, ");
        }

        // 状态与标记
        sb.Append($"状态={observableState}, 移动模式={CurrentMovementMode}, ");
        sb.Append($"pendingHit={pendingHit}, pendingCrawl={pendingCrawl}, ");
        sb.Append($"pendingStandUp={pendingStandUp}, pendingTripOver={pendingTripOver}, ");
        sb.Append($"permanentCrawl={permanentCrawl}, ");
        // 动画参数
        if (anim != null)
        {
            sb.Append($"MoveSpeed={anim.GetFloat("MoveSpeed"):F3}, ");
            sb.Append($"HIT={anim.GetBool("HIT")}, ");
            sb.Append($"IsCrawl={anim.GetBool("IsCrawl")}, ");
            sb.Append($"CanTripOver={anim.GetBool("CanTripOver")}, ");
            sb.Append($"ATK={anim.GetBool("ATK")}, ");
        }

        // 寻路
        if (agent != null)
        {
            sb.Append($"寻路状态={agent.CurrentPathState}, ");
            sb.Append($"isStopped={agent.isStopped}, ");
            sb.Append($"hasDestination={agent.HasDestination}, ");
            sb.Append($"hasPath={agent.hasPath}, ");
            sb.Append($"desiredDir=({agent.desiredDirection.x:F3},{agent.desiredDirection.y:F3},{agent.desiredDirection.z:F3}), ");
            sb.Append($"desiredVel=({agent.desiredVelocity.x:F3},{agent.desiredVelocity.y:F3},{agent.desiredVelocity.z:F3}), ");
            sb.Append($"agentSpeed={agent.speed:F3}, ");
            sb.Append($"remainingDist={agent.remainingDistance:F2}");
        }
        else
        {
            sb.Append("agent=null");
        }

        // 同时记录门洞动作与实际踏面区域，便于定位追击停滞。
        sb.Append($", 战斗={combatEngaged}, 完全警觉={fullyAwareOfPlayer}, ");
        global::System.Text.StringBuilder callReceiver212 = sb;
        string selectedValue211;
        if (pursuitIngressDoor != null)
        {
            selectedValue211 = pursuitIngressDoor.name;
        }
        else
        {
            selectedValue211 = "无";
        }

        callReceiver212.Append($"门洞={(selectedValue211)}, ");
        sb.Append($"门洞阶段={pursuitIngressPhase}, 门洞穿越={pursuitIngressCrossing}, 室内转折完成={door03InteriorTurnPassed}, ");
        global::System.Text.StringBuilder callReceiver215 = sb;
        global::HouseThreeRegionNavigation receiverValue213 = HouseThreeRegionNavigation.Current;
        global::VillageTraversalRegion? optionalValue214;
        if (!global::System.Object.ReferenceEquals(receiverValue213, null))
        {
            optionalValue214 = receiverValue213.TreadRegion(transform.position);
        }
        else
        {
            optionalValue214 = default;
        }

        callReceiver215.Append($"踏面区域={optionalValue214}");
        return sb.ToString();
    }

    private void DiagTrackAnimationState()
    {
        if (!CanLogMovementDiagnostic || anim == null)
        {
            return;
        }

        if (!diagPrevAnimInit)
        {
            for (int i = 0; i < diagPrevAnimHashes.Length; i++)
            {
                diagPrevAnimHashes[i] = -1;
            }

            diagPrevAnimInit = true;
        }

        int layerCount = anim.layerCount;
        for (int layer = 0; layer < layerCount && layer < diagPrevAnimHashes.Length; layer++)
        {
            if (!CanLogMovementDiagnostic)
            {
                break;
            }

            AnimatorStateInfo stateInfo = anim.GetCurrentAnimatorStateInfo(layer);
            if (stateInfo.fullPathHash == diagPrevAnimHashes[layer])
            {
                continue;
            }

            // 状态变化
            string clipNames = "";
            var clips = anim.GetCurrentAnimatorClipInfo(layer);
            if (clips.Length > 0)
            {
                clipNames = string.Join(", ", System.Array.ConvertAll(clips, /* 中文含义：当前动画控制器动画片段信息。 */ c =>
                {
                    if (c.clip != null)
                    {
                        return c.clip.name;
                    }
                    else
                    {
                        return "null";
                    }
                }));
            }

            bool inTransition = anim.IsInTransition(layer);
            string nextStateStr = "";
            if (inTransition)
            {
                AnimatorStateInfo nextInfo = anim.GetNextAnimatorStateInfo(layer);
                string nextClips = "";
                var nextClipArr = anim.GetNextAnimatorClipInfo(layer);
                if (nextClipArr.Length > 0)
                {
                    nextClips = string.Join(", ", System.Array.ConvertAll(nextClipArr, /* 中文含义：当前动画控制器动画片段信息。 */ c =>
                    {
                        if (c.clip != null)
                        {
                            return c.clip.name;
                        }
                        else
                        {
                            return "null";
                        }
                    }));
                }

                nextStateStr = $", 下一状态Hash={nextInfo.fullPathHash}, 下一剪辑={nextClips}";
            }

            if (CanLogMovementDiagnostic)
            {
                DiagLog("动画状态", $"层{layer} 状态Hash={stateInfo.fullPathHash} " + $"剪辑=[{clipNames}] 标准化时间={stateInfo.normalizedTime:F3}" + $" 过渡中={inTransition}{nextStateStr}");
            }

            DiagLogAnimParams();
            diagPrevAnimHashes[layer] = stateInfo.fullPathHash;
        }
    }

    private void DiagUpdate()
    {
        if (!CanLogMovementDiagnostic)
        {
            return;
        }

        DiagTrackAnimationState();
        diagSampleTimer += Time.deltaTime;
        if (diagSampleTimer >= 1f)
        {
            diagSampleTimer = 0f;
            DiagSample();
        }
    }

    private void DiagSample()
    {
        if (!CanLogMovementDiagnostic)
        {
            return;
        }

        Vector3 currentPos = transform.position;
        Vector3 displacement;
        if (diagFirstSample)
        {
            displacement = Vector3.zero;
        }
        else
        {
            displacement = currentPos - diagLastSamplePos;
        }

        float dispMag = displacement.magnitude;
        float moveSpeed;
        if (anim != null)
        {
            moveSpeed = anim.GetFloat("MoveSpeed");
        }
        else
        {
            moveSpeed = 0f;
        }

        // 输出本轮采样的快照
        if (CanLogMovementDiagnostic)
        {
            DiagLog("采样", DiagBuildSnapshot());
        }

        // 输出本0.2s窗口内OnAnimatorMove缓冲
        if (diagOnAnimMoveCalled)
        {
            if (CanLogMovementDiagnostic)
            {
                DiagLog("OnAnimatorMove", $"模式={diagOnAnimMoveMode}, " + $"deltaPos=({diagOnAnimMoveDeltaPos.x:F4},{diagOnAnimMoveDeltaPos.y:F4},{diagOnAnimMoveDeltaPos.z:F4}), " + $"前=({diagOnAnimMovePrePos.x:F3},{diagOnAnimMovePrePos.y:F3},{diagOnAnimMovePrePos.z:F3}), " + $"后=({diagOnAnimMovePostPos.x:F3},{diagOnAnimMovePostPos.y:F3},{diagOnAnimMovePostPos.z:F3})");
            }

            diagOnAnimMoveCalled = false;
        }

        // 输出本0.2s窗口内UpdateCodeDrivenMovement缓冲
        if (diagUpdateCDTag != null)
        {
            if (CanLogMovementDiagnostic)
            {
                DiagLog("UpdateCodeDriven", $"{diagUpdateCDTag}: " + $"前=({diagUpdateCDPrePos.x:F3},{diagUpdateCDPrePos.y:F3},{diagUpdateCDPrePos.z:F3}), " + $"后=({diagUpdateCDPostPos.x:F3},{diagUpdateCDPostPos.y:F3},{diagUpdateCDPostPos.z:F3}), " + $"dir=({diagUpdateCDDesiredDir.x:F3},{diagUpdateCDDesiredDir.y:F3},{diagUpdateCDDesiredDir.z:F3}), " + $"speed={diagUpdateCDSpeed:F3}");
            }

            diagUpdateCDTag = null;
        }

        // 高优先级诊断：动画有速度但实际位移极小
        if (!diagFirstSample && moveSpeed > 0.1f && dispMag < 0.01f)
        {
            if (CanLogMovementDiagnostic)
            {
                DiagLog("⚠高优先级", $"MoveSpeed={moveSpeed:F3} 但位移幅度={dispMag:F4} < 0.01！疑似原地跑步！\n" + DiagBuildSnapshot());
            }
        }

        diagLastSamplePos = currentPos;
        diagFirstSample = false;
    }

    // 阶段二组装端口：只读上下文与原运动执行方法，下一阶段再迁移运动职责。
    /// <summary>架构读取是否可以日志移动诊断。</summary>
    internal bool ArchitectureReadCanLogMovementDiagnostic => CanLogMovementDiagnostic;
    internal EnemyMovementMode ArchitectureReadCurrentMovementMode => CurrentMovementMode;
    internal VillagerState ArchitectureReadCurrentState => CurrentState;
    internal static int ArchitectureReadHashATK => HashATK;
    /// <summary>架构只读哈希编号攻击01状态。</summary>
    internal static int ArchitectureReadHashAttack01State => HashAttack01State;
    /// <summary>架构只读哈希编号攻击02状态。</summary>
    internal static int ArchitectureReadHashAttack02State => HashAttack02State;
    /// <summary>架构只读哈希编号攻击03状态。</summary>
    internal static int ArchitectureReadHashAttack03State => HashAttack03State;
    /// <summary>架构只读哈希编号攻击索引。</summary>
    internal static int ArchitectureReadHashAttackIndex => HashAttackIndex;
    /// <summary>架构只读哈希编号是否可以绊倒。</summary>
    internal static int ArchitectureReadHashCanTripOver => HashCanTripOver;
    internal static int ArchitectureReadHashHIT => HashHIT;
    /// <summary>架构只读哈希编号命中方向。</summary>
    internal static int ArchitectureReadHashHitDir => HashHitDir;
    /// <summary>架构只读哈希编号命中触发器。</summary>
    internal static int ArchitectureReadHashHitTrigger => HashHitTrigger;
    /// <summary>架构只读哈希编号是否爬行。</summary>
    internal static int ArchitectureReadHashIsCrawl => HashIsCrawl;
    /// <summary>架构只读哈希编号移动速度。</summary>
    internal static int ArchitectureReadHashMoveSpeed => HashMoveSpeed;
    /// <summary>架构只读哈希编号搜索模式。</summary>
    internal static int ArchitectureReadHashSearchMode => HashSearchMode;
    /// <summary>架构只读哈希编号硬直方向。</summary>
    internal static int ArchitectureReadHashStaggerDirection => HashStaggerDirection;
    /// <summary>架构只读哈希编号硬直级别。</summary>
    internal static int ArchitectureReadHashStaggerLevel => HashStaggerLevel;
    /// <summary>架构只读哈希编号硬直触发器。</summary>
    internal static int ArchitectureReadHashStaggerTrigger => HashStaggerTrigger;
    /// <summary>架构只读哈希编号转向方向。</summary>
    internal static int ArchitectureReadHashTurnDir => HashTurnDir;
    internal PathAgent ArchitectureReadAgent => agent;
    internal Animator ArchitectureReadAnim => anim;
    /// <summary>架构读取攻击范围极小容差。</summary>
    internal static float ArchitectureReadAttackRangeEpsilon => attackRangeEpsilon;
    internal BehaviorTree ArchitectureReadBehaviorTree => behaviorTree;
    internal LeonController ArchitectureReadCachedPlayer => cachedPlayer;
    internal ChainsawManAnimationBridge ArchitectureReadChainsawBridge => chainsawBridge;
    internal EnemyColliderController ArchitectureReadColliderCtrl => colliderCtrl;
    internal EnemyContext ArchitectureReadCtx => ctx;
    internal EnemyWindowTraversal ArchitectureReadSpecialTraversal => specialTraversal;

    internal void ArchitectureInvokeBecomeFullyAwareOfPlayer()
    {
        BecomeFullyAwareOfPlayer();
    }

    internal void ArchitectureInvokeBeginChase(bool notifyCombatEngaged = true)
    {
        BeginChase(notifyCombatEngaged);
    }

    internal void ArchitectureInvokeBeginDeath()
    {
        BeginDeath();
    }

    internal bool ArchitectureInvokeCanSeePlayer()
    {
        return CanSeePlayer();
    }

    internal void ArchitectureInvokeDiagLog(string tag, string msg)
    {
        DiagLog(tag, msg);
    }

    internal void ArchitectureInvokeFacePlayerImmediately()
    {
        FacePlayerImmediately();
    }

    internal bool ArchitectureInvokeHasAttackRecoveryGroundSupport()
    {
        return HasAttackRecoveryGroundSupport();
    }

    internal bool ArchitectureInvokeHasClearLineToPlayer(bool requireSightAngle, float maximumDistance)
    {
        return HasClearLineToPlayer(requireSightAngle, maximumDistance);
    }

    internal bool ArchitectureInvokeIsStandingAttackSurfaceStable()
    {
        return IsStandingAttackSurfaceStable();
    }

    internal void ArchitectureInvokePlayCrawlIdleImmediately()
    {
        PlayCrawlIdleImmediately();
    }

    internal void ArchitectureInvokePlayVoice(ZombieVoiceType voiceType)
    {
        PlayVoice(voiceType);
    }

    internal bool ArchitectureInvokeRefreshChaseDestination()
    {
        InvalidateChaseRefreshFrame();
        return RefreshChaseDestination();
    }

    internal bool ArchitectureInvokeRequiresNavigationTraversalToPlayer()
    {
        return RequiresNavigationTraversalToPlayer();
    }

    internal void ArchitectureInvokeSetMovementMode(EnemyMovementMode movementMode, [System.Runtime.CompilerServices.CallerMemberName] string source = "", [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        SetMovementMode(movementMode, source, line);
    }

    internal void ArchitectureInvokeSetObservableState(VillagerState state, [System.Runtime.CompilerServices.CallerMemberName] string source = "", [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        SetObservableState(state, source, line);
    }

    internal void ArchitectureInvokeSnapToGround()
    {
        SnapToGround();
    }

    internal void ArchitectureInvokeSnapToGround(float probeHeight, float probeDistance, bool allowLargeDrop)
    {
        SnapToGround(probeHeight, probeDistance, allowLargeDrop);
    }

    internal void ArchitectureInvokeStopAndClearMovement()
    {
        StopAndClearMovement();
    }

    internal void ArchitectureInvokeUpdateHealthAnimationParameter()
    {
        UpdateHealthAnimationParameter();
    }

    /// <summary>架构读取是否村庄入口战斗锁定。</summary>
    internal bool ArchitectureReadIsVillageEntranceCombatLocked => IsVillageEntranceCombatLocked;

    internal void ArchitectureInvokeFacePosition(Vector3 targetPosition, float turnSpeed)
    {
        FacePosition(targetPosition, turnSpeed);
    }

    /// <summary>架构只读哈希编号待机混合。</summary>
    internal static int ArchitectureReadHashIdleBlend => HashIdleBlend;
    /// <summary>架构读取配对动作参与者。</summary>
    internal VillagerQTEParticipant ArchitectureReadQteParticipant => qteParticipant;
    internal int CrowdRegistrationVersion { get; private set; }

    internal void AdvanceCrowdRegistration()
    {
        CrowdRegistrationVersion++;
    }

    internal void ArchitectureInvokeApplyDeathAnimatorParameters()
    {
        ApplyDeathAnimatorParameters();
    }

    internal string ArchitectureInvokeBuildCombatTimelineSnapshot()
    {
        return BuildCombatTimelineSnapshot();
    }

    internal void ArchitectureInvokeClearCombatEngagement(bool preserveInvestigation)
    {
        ClearCombatEngagement(preserveInvestigation);
    }

    internal static int ArchitectureInvokeGetPatrolTurnDirection(float signedTurnAngle)
    {
        return GetPatrolTurnDirection(signedTurnAngle);
    }

    internal void ArchitectureInvokeStopPathMovementWithAnimationBlend()
    {
        StopPathMovementWithAnimationBlend();
    }

    /// <summary>架构只读哈希编号爬行待机路径。</summary>
    internal static int ArchitectureReadHashCrawlIdlePath => HashCrawlIdlePath;
    /// <summary>架构只读哈希编号爬行待机状态。</summary>
    internal static int ArchitectureReadHashCrawlIdleState => HashCrawlIdleState;
    /// <summary>架构只读哈希编号爬行子级状态路径。</summary>
    internal static int ArchitectureReadHashCrawlSubStatePath => HashCrawlSubStatePath;
    internal static int ArchitectureReadHashDIE => HashDIE;
    /// <summary>架构只读哈希编号生命比例。</summary>
    internal static int ArchitectureReadHashHealthRatio => HashHealthRatio;
    /// <summary>架构只读哈希编号移动行为播放速率。</summary>
    internal static int ArchitectureReadHashLocomotionPlaybackRate => HashLocomotionPlaybackRate;
    /// <summary>架构只读哈希编号移动横向。</summary>
    internal static int ArchitectureReadHashMoveX => HashMoveX;
    /// <summary>架构只读哈希编号移动纵向。</summary>
    internal static int ArchitectureReadHashMoveY => HashMoveY;
    internal static int ArchitectureReadHashWALK => HashWALK;
    /// <summary>架构读取实际水平移动速度。</summary>
    internal float ArchitectureReadActualHorizontalMovementSpeed => actualHorizontalMovementSpeed;
    /// <summary>架构读取上一次稳定爬行移动方向。</summary>
    internal Vector3 ArchitectureReadLastStableCrawlMoveDirection => lastStableCrawlMoveDirection;
    /// <summary>架构读取上一次稳定站立移动方向。</summary>
    internal Vector3 ArchitectureReadLastStableStandingMoveDirection => lastStableStandingMoveDirection;

    internal float ArchitectureInvokeGetTargetMoveSpeed()
    {
        return GetTargetMoveSpeed();
    }

    internal bool ArchitectureInvokeHasCrawlMovementDirection()
    {
        return HasCrawlMovementDirection();
    }

    internal Vector3 ArchitectureInvokeResolveStandingPathDirectionForCurrentFrame()
    {
        return ResolveStandingPathDirectionForCurrentFrame();
    }

    internal void ResetCrawlOrientationCache()
    {
        lastStableCrawlMoveDirection = Vector3.zero;
        crawlFacingInitialized = false;
    }

    internal void PublishDeathFact()
    {
        ResetPursuitProgress();
        localAvoidanceModule.ResetForPool();
        global::System.Action<global::VillagerController> receiverValue220 = Died;
        if (!global::System.Object.ReferenceEquals(receiverValue220, null))
        {
            receiverValue220.Invoke(this);
        }
    }

    /// <summary>归还对象池停用前清空运行状态，保证下次出池启用时可重新接收动作请求与感知更新。</summary>
    internal void ResetForPoolBeforeDisable()
    {
        ResetPursuitProgress();
        BellWithdrawalModule.ResetForPool();
        orderedToBreach = false;
        corpsePhysics.Release();
        corpseSupportApplied = false;
        GroundMovementSolver.ResetForPool();
        if (externalKnockbackRoutine != null)
        {
            StopCoroutine(externalKnockbackRoutine);
            externalKnockbackRoutine = null;
        }

        if (behaviorTree != null && behaviorTree.ExecutionStatus != BehaviorDesigner.Runtime.Tasks.TaskStatus.Inactive)
        {
            behaviorTree.DisableBehavior();
        }

        if (knifeLocalHitStop != null)
        {
            knifeLocalHitStop.Restore();
        }

        VillagerDismemberment dismemberment = GetComponent<VillagerDismemberment>();
        if (dismemberment != null)
        {
            dismemberment.ResetForPool();
        }

        EnemyHeldWeapon heldWeapon = GetComponent<EnemyHeldWeapon>();
        if (heldWeapon != null)
        {
            heldWeapon.ResetForPool();
        }

        if (combatModule != null)
        {
            combatModule.ResetForPool();
        }

        if (perceptionModule != null)
        {
            perceptionModule.ResetForPool();
        }

        if (animationPresenter != null)
        {
            animationPresenter.ResetForPool();
        }

        if (agent != null)
        {
            agent.ResetForPool();
        }

        if (specialTraversal != null)
        {
            specialTraversal.ResetForPool();
        }

        if (actionCoordinator != null)
        {
            actionCoordinator.ResetForPool();
        }

        if (healthModule != null)
        {
            healthModule.ResetForPool(maxHealth);
        }

        if (qteParticipant != null)
        {
            qteParticipant.ResetForPool();
        }

        if (EnemyAIManager.HasInstance)
        {
            EnemyAIManager.Instance.UnregisterEnemy(this);
        }

        HouseThreeRegionNavigation outerRegion = HouseThreeRegionNavigation.Current;
        if (outerRegion != null)
        {
            outerRegion.ReleaseCharacter(this);
        }

        LeonPlayerStairRampRuntime.RemoveCharacter(this);
        qteGroundLocked = false;
        standingRootMotionSpeed = 0f;
        hasStandingRootMotionSpeed = false;
        lastRefreshChaseFrame = -1;
        chaseRefreshDirty = true;
        waitingSpawnNavigationRestore = false;
        nextManagerRegistrationTime = 0f;
        nextTacticalStandbyVoiceTime = -1f;

        ClearPursuitIngress();
        ResetCrawlOrientationCache();
        localAvoidanceModule.ResetForPool();
    }

    /// <summary>二次出池激活后恢复动画、碰撞、地面贴合与行为树，使复用的敌人拥有全新生命周期。</summary>
    internal void ResetForPoolAfterEnable()
    {
        ResetPursuitProgress();
        localAvoidanceModule.ResetForPool();
        GroundMovementSolver.ResetForPool();
        if (!IsRuntimeInitialized)
        {
            return;
        }

        IsActive = true;
        qteGroundLocked = false;
        standingRootMotionSpeed = 0f;
        hasStandingRootMotionSpeed = false;
        lastRefreshChaseFrame = -1;
        chaseRefreshDirty = true;
        waitingSpawnNavigationRestore = false;
        nextManagerRegistrationTime = 0f;
        nextTacticalStandbyVoiceTime = -1f;

        LeonPlayerStairRampRuntime.RegisterCharacter(this);
        EnemyCombatTimeline.Register(this, diagnosticWave);

        if (animationPresenter != null)
        {
            animationPresenter.RebindAnimatorForPool();
        }

        Rigidbody rb = GetComponent<Rigidbody>();
        if (rb != null)
        {
            rb.isKinematic = true;
            rb.useGravity = false;
            rb.interpolation = RigidbodyInterpolation.None;
        }

        if (colliderCtrl != null)
        {
            colliderCtrl.SetStanding();
        }

        if (movementCollider != null)
        {
            movementCollider.enabled = true;
        }

        if (agent != null)
        {
            agent.enabled = true;
            agent.ResetForPool();
            agent.isStopped = false;
        }

        UpdateHealthAnimationParameter();
        if (actionCoordinator != null)
        {
            actionCoordinator.ApproveMotionMode(EnemyMovementMode.FullyStopped);
        }

        SnapToGround(groundProbeHeight, Mathf.Max(groundProbeDistance, 5f), true);
        RecoverInvalidNavigationSpawn();
        if (actionCoordinator != null)
        {
            actionCoordinator.InitializeAction();
        }

        actualMovementSamplePosition = transform.position;
        actualMovementSampleInitialized = true;

        if (ctx != null)
        {
            if (missionEnemyType == MissionEnemyType.Sawman)
            {
                ctx.MaximumStandingMoveParameter = EnemyContext.StandingWalkMoveParameter;
            }
            else
            {
                ctx.MaximumStandingMoveParameter = EnemyContext.StandingChaseMoveParameter;
            }
        }

        if (perceptionModule != null)
        {
            perceptionModule.SampleLineOfSight();
        }

        SetMovementMode(EnemyMovementMode.FullyStopped);

        if (behaviorTree != null)
        {
            if (assassinationShowcaseIdle)
            {
                behaviorTree.DisableBehavior();
            }
            else
            {
                behaviorTree.StartWhenEnabled = true;
                behaviorTree.RestartWhenComplete = true;
                behaviorTree.DisableBehavior();
                behaviorTree.EnableBehavior();
            }
        }

        if (assassinationShowcaseIdle)
        {
            BeginIdle();
        }
        else
        {
            EnemyAIManager aiManager = EnemyAIManager.Instance;
            if (aiManager != null)
            {
                aiManager.RegisterEnemy(this);
            }
        }
    }
}
