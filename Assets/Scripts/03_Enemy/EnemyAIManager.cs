using System.Collections.Generic;
using GameArchitecture;
using Pathfinding;
using UnityEngine;

/// <summary>
/// 敌群战术总控（全场单例）：管理敌人登记、包围站位槽位、拦截协同，
/// 并通过 EnemyAttackReservationModule 统一审批并发攻击名额。
/// </summary>
public partial class EnemyAIManager : Singleton<EnemyAIManager>, IManualSingleton, IEnemyAttackReservationHost
{
    protected override bool Persistent => false;

    private const float BellReactionViewportMargin = 0.02f;

    [Header("远距离启停")]
    public float maxActiveDistance = 80f;
    public float updateInterval = 0.2f;
    [Header("敌群战斗协调")]
    [Min(0.1f)]
    public float surroundDistance = 1.75f;
    [Min(0.1f)]
    public float surroundFormationStartDistance = 3f;
    [Min(0.1f)]
    public float minimumSlotSeparation = 0.85f;
    [Min(0f)]
    public float attackRecoveryDelay = 0.8f;
    [Range(1, 4)]
    public int maximumConcurrentAttackers = 2;
    [Tooltip("开放地面允许动作交叠的近战人数上限")]
    [Range(1, 3)] public int openGroundAttackers = 3;
    [Range(0f, 180f)]
    public float minimumConcurrentAttackAngle = 75f;
    [Min(0f)]
    public float frontGrabGlobalCooldown = 9f;
    [Min(0f)]
    public float legBiteGlobalCooldown = 6f;
    [Min(0f)]
    public float chainsawExecutionGlobalCooldown = 8f;
    /// <summary>配对动作优先级预约窗口。近身交互资格成立后，为它短暂封住新的普通攻击名额，避免现有攻击者结束后又被下一名普通攻击者抢占。</summary>
    [Tooltip("近身交互资格成立后，为它短暂封住新的普通攻击名额，避免现有攻击者结束后又被下一名普通攻击者抢占。")]
    [Min(0.1f)]
    public float qtePriorityReservationWindow = 1.25f;
    [Range(4, 16)]
    public int surroundSlotCount = 16;
    [Min(0.25f)]
    public float surroundSlotHoldDuration = 2f;
    [Min(0.1f)]
    public float surroundSlotArrivalDistance = 0.65f;
    [Min(0.1f)]
    public float surroundSlotPlayerMoveThreshold = 0.75f;
    [Min(0f)]
    public float surroundSlotSwitchPenalty = 8f;
    [Header("共享战斗警报")]
    [Min(1f)]
    public float sharedCombatAlertRadius = 24f;
    [Min(0.05f)]
    public float sharedCombatAlertInterval = 0.25f;
    [Min(0.1f)]
    public float sharedCombatAlertDuration = 2.5f;
    [Min(1f)]
    public float movementHearingRadius = 7f;
    [Min(0.1f)]
    public float movementHearingSpeedThreshold = 3.8f;
    [Min(1f)]
    public float doorDisturbanceRadius = 30f;

    public enum VillageStealthSoundKind
    {
        WalkFootstep = 0,
        SprintFootstep = 1,
        WindowBreak = 2,
        CrateBreak = 3
    }

    [Header("非战斗潜行听觉")]
    [Min(0.2f), Tooltip("非战斗阶段站立步行脚步的无遮挡听觉半径。")]
    public float villageWalkHearingRadius = 1.8f;
    [Min(0.2f), Tooltip("非战斗阶段站立步行脚步隔墙衰减后的听觉半径。")]
    public float villageWalkBlockedRadius = 0.8f;
    [Min(0.5f), Tooltip("非战斗阶段冲刺脚步的无遮挡听觉半径。")]
    public float villageSprintHearingRadius = 4.5f;
    [Min(0.2f), Tooltip("非战斗阶段冲刺脚步隔墙衰减后的听觉半径。")]
    public float villageSprintBlockedRadius = 1.8f;
    [Min(0.5f), Tooltip("非战斗阶段破窗声的无遮挡听觉半径。")]
    public float villageWindowBreakHearingRadius = 5.5f;
    [Min(0.2f), Tooltip("非战斗阶段破窗声隔墙衰减后的听觉半径。")]
    public float villageWindowBreakBlockedRadius = 2.0f;
    [Min(0.5f), Tooltip("非战斗阶段砸木箱声的无遮挡听觉半径。")]
    public float villageCrateBreakHearingRadius = 5.5f;
    [Min(0.2f), Tooltip("非战斗阶段砸木箱声隔墙衰减后的听觉半径。")]
    public float villageCrateBreakBlockedRadius = 2.0f;
    [Min(0.5f), Tooltip("非战斗阶段潜行声源的垂直楼层容差。")]
    public float villageSoundVerticalTolerance = 2.8f;
    [Range(1, 2), Tooltip("非战斗阶段单次或连续非枪声源同时吸引前去查看的敌人上限。")]
    public int maximumConcurrentVillageInvestigators = 1;
    [Header("追击目标稳定")]
    [Min(0f)]
    public float formationDistanceHysteresis = 0.6f;
    [Min(0.1f)]
    public float pursuitTargetHoldDuration = 0.8f;
    [Min(0.1f)]
    public float pursuitTargetPlayerMoveThreshold = 0.9f;
    /// <summary>追击目标玩家高度阈值。玩家高度变化超过该值时立即废弃追击缓存，防止跨楼层沿用旧目标。</summary>
    [Tooltip("玩家高度变化超过该值时立即废弃追击缓存，防止跨楼层沿用旧目标")]
    [Min(0.1f)]
    public float pursuitTargetPlayerHeightThreshold = 0.5f;
    [Header("战术包围")]
    [Min(2f)]
    public float tacticalFlankRadius = 6f;
    [Min(4f)]
    public float tacticalFlankActivationDistance = 6f;
    /// <summary>最大战术侧翼激活距离。侧翼预备位的启用距离上限。过大的旧场景数值会让敌人过早放弃包围并排成直线。</summary>
    [Tooltip("侧翼预备位的启用距离上限。过大的旧场景数值会让敌人过早放弃包围并排成直线。")]
    [Min(4f)]
    public float maximumTacticalFlankActivationDistance = 12f;
    [Min(0.1f)]
    public float tacticalFlankArrivalDistance = 1.15f;
    [Min(0.1f)]
    public float tacticalFlankPlayerMoveThreshold = 2f;
    [Range(0, 3)]
    public int directPressureEnemyCount = 2;
    /// <summary>追击目标占零点七八，包围位置最多占零点二二，确保追击玩家始终是主目标。</summary>
    [Tooltip("追击目标占零点七八，包围位置最多占零点二二，确保追击玩家始终是主目标。")]
    [Range(0f, 0.45f)]
    public float formationObjectiveWeight = 0.22f;
    /// <summary>是否需要村庄入口触发器。</summary>
    [Header("入村追击触发")]
    public bool requireVillageEntranceTrigger = true;
    /// <summary>是否显示村庄入口触发器辅助线。</summary>
    public bool showVillageEntranceTriggerGizmo = true;
    /// <summary>优先使用场景中名为 start 的物体作为追击触发中心。</summary>
    [Tooltip("优先使用场景中名为 start 的物体作为追击触发中心。")]
    public bool useNamedVillageEntranceAnchor = true;
    private readonly List<VillagerController> enemies = new();
    private readonly List<VillagerQTEParticipant> promptCandidates = new();
    internal IReadOnlyList<VillagerQTEParticipant> PromptCandidates => promptCandidates;

    internal void RegisterPromptCandidate(VillagerQTEParticipant candidate)
    {
        if (candidate != null && candidate.isActiveAndEnabled && !promptCandidates.Contains(candidate))
        {
            promptCandidates.Add(candidate);
        }
    }

    internal void UnregisterPromptCandidate(VillagerQTEParticipant candidate) => promptCandidates.Remove(candidate);
    private readonly Dictionary<VillagerController, CombatSlotAssignment> combatSlots = new();
    private readonly Dictionary<VillagerController, PursuitTargetAssignment> pursuitTargets = new();
    private readonly HashSet<VillagerController> directPressureEnemies = new();
    /// <summary>敌群并发攻击名额与候选择优拥有者。</summary>
    private EnemyAttackReservationModule attackReservationModule;
    private VillagerController qteReservedEnemy;
    private VillagerController pendingQTEEnemy;
    private QTEKind pendingQTEKind;
    /// <summary>待处理配对动作到期时间。</summary>
    private float pendingQTEExpiresAt;
    /// <summary>下一次配对动作优先级允许的时间。</summary>
    private float nextQTEPriorityAllowedTime;
    /// <summary>配对动作预约已取得所在。</summary>
    private float qteReservationAcquiredAt;
    /// <summary>下一次正面抓取允许的时间。</summary>
    private float nextFrontGrabAllowedTime;
    /// <summary>下一次腿部撕咬允许的时间。</summary>
    private float nextLegBiteAllowedTime;
    /// <summary>下一次电锯执行允许的时间。</summary>
    private float nextChainsawExecutionAllowedTime;
    private float updateTimer;
    private bool sharedCombatAlertActive;
    /// <summary>下一次共享战斗警戒时间。</summary>
    private float nextSharedCombatAlertTime;
    private float sharedCombatAlertExpiresAt;
    private Vector3 previousPlayerPosition;
    /// <summary>是否具有前一次玩家位置。</summary>
    private bool hasPreviousPlayerPosition;
    private bool started;
    private bool hasPlayerPursuitRegion;
    private int playerPursuitRegion = -1;
    private int pursuitRegionVersion;
    /// <summary>是否具有前一次追击区域玩家位置。</summary>
    private bool hasPreviousPursuitRegionPlayerPosition;
    /// <summary>前一次追击区域玩家位置。</summary>
    private Vector3 previousPursuitRegionPlayerPosition;
    private int pendingSupportedPlayerRegion = -1;
    /// <summary>待处理支持的玩家区域自从。</summary>
    private float pendingSupportedPlayerRegionSince;
    public int ActiveEnemyCount => enemies.Count;

    internal IReadOnlyList<VillagerController> ReadEnemies => enemies;
    private readonly HitQueryBuffer villageHearingHits = new();
    private VillagerController activeVillageInvestigator;
    private LeonController qteCachePlayer;
    private IPlayerQTEGateway playerQteCoordinator;

    internal IPlayerQTEGateway PlayerQteCoordinator => ReadPlayerQte(PlayerTarget);

    internal IPlayerQTEGateway ReadPlayerQte(LeonController player)
    {
        if (!ReferenceEquals(qteCachePlayer, player))
        {
            qteCachePlayer = player;
            playerQteCoordinator = null;
            if (player != null)
            {
                playerQteCoordinator = player.GetComponent<IPlayerQTEGateway>();
            }
        }
        return playerQteCoordinator;
    }

    internal bool HasLocalCombatThreat(LeonController player)
    {
        if (!IsCombatUnlocked || player == null)
        {
            return false;
        }

        const float combatMusicDistance = 16f;
        foreach (var enemy in enemies)
        {
            if (enemy == null || !enemy.isActiveAndEnabled || !enemy.IsActive || enemy.IsDead ||
                !enemy.IsCombatEngaged || enemy.Player != player ||
                (enemy.transform.position - player.transform.position).sqrMagnitude > combatMusicDistance * combatMusicDistance)
            {
                continue;
            }

            if (enemy.CurrentState == VillagerState.Attack ||
                enemy.perceptionModule != null && enemy.perceptionModule.ReadPlayerVisible)
            {
                return true;
            }
        }

        return false;
    }

    internal bool HasEngagedEnemy()
    {
        foreach (var enemy in enemies)
        {
            if (enemy != null && enemy.isActiveAndEnabled && enemy.IsActive && !enemy.IsDead && enemy.IsCombatEngaged)
            {
                return true;
            }
        }
        return false;
    }

    public LeonController PlayerTarget
    {
        get
        {
            if (chasePlayer != null)
            {
                return chasePlayer;
            }
            else
            {
                return scenePlayer;
            }
        }

        private set => chasePlayer = value;
    }

    private LeonController chasePlayer;
    public VillagerController AttackingEnemy => GetFirstReservedAttacker();
    public VillagerController PreparingEnemy => null;
    public bool IsCombatUnlocked { get; private set; }
    internal bool AwaitsVillageDiscovery => requireVillageDiscovery && !IsCombatUnlocked && !IsBellWithdrawal;
    private bool requireVillageDiscovery;
    private float nextVillageFootstep;
    internal bool CanObserveVillagePlayer => PlayerTarget != null && PlayerTarget.currentState != LeonState.Traversing
        && PlayerTarget.currentState != LeonState.Dead && (Time.deltaTime > 0f || (!Application.isPlaying && Time.timeScale > 0f));
    internal bool IsBellWithdrawal { get; private set; }
    public int PursuitRegionVersion => pursuitRegionVersion;

    public bool TryGetCurrentPlayerPursuitRegion(out int region)
    {
        region = playerPursuitRegion;
        return hasPlayerPursuitRegion && region >= 0;
    }

    [Header("本局玩家与入村触发器")]
    [UnityEngine.Serialization.FormerlySerializedAs("场景玩家")]
    [UnityEngine.InspectorName("场景玩家")]
    public LeonController scenePlayer;
    [UnityEngine.Serialization.FormerlySerializedAs("入村触发器")]
    [UnityEngine.InspectorName("入村触发器")]
    public VillageEntranceCombatTrigger enterVillageTrigger;
    [UnityEngine.Serialization.FormerlySerializedAs("精确通路")]
    [UnityEngine.InspectorName("精确通路")]
    public EnemyNavigationPreciseLink[] preciseTraversal;
    internal string ValidateSceneConfiguration()
    {
        if (!(maxActiveDistance >= 80f))
        {
            return nameof(maxActiveDistance);
        }

        if (!(sharedCombatAlertRadius >= 8f && sharedCombatAlertRadius <= 35f))
        {
            return nameof(sharedCombatAlertRadius);
        }

        if (!(movementHearingRadius >= 3f && movementHearingRadius <= 10f))
        {
            return nameof(movementHearingRadius);
        }

        if (!(movementHearingSpeedThreshold >= 3.5f))
        {
            return nameof(movementHearingSpeedThreshold);
        }

        if (!(doorDisturbanceRadius >= 30f))
        {
            return nameof(doorDisturbanceRadius);
        }

        if (maximumConcurrentAttackers < 1 || maximumConcurrentAttackers > 4)
        {
            return nameof(maximumConcurrentAttackers);
        }

        if (!(minimumConcurrentAttackAngle >= 0f && minimumConcurrentAttackAngle <= 180f))
        {
            return nameof(minimumConcurrentAttackAngle);
        }

        if (!(surroundSlotArrivalDistance >= .1f))
        {
            return nameof(surroundSlotArrivalDistance);
        }

        if (directPressureEnemyCount < Mathf.Min(maximumConcurrentAttackers, 3) || directPressureEnemyCount > 3)
        {
            return nameof(directPressureEnemyCount);
        }

        if (surroundSlotCount < 16)
        {
            return nameof(surroundSlotCount);
        }

        if (!(tacticalFlankRadius >= surroundDistance + 3.5f))
        {
            return nameof(tacticalFlankRadius);
        }

        float minimumDistance = Mathf.Max(4f, surroundFormationStartDistance + 1f);
        if (!(tacticalFlankActivationDistance >= minimumDistance && tacticalFlankActivationDistance <= Mathf.Max(minimumDistance, maximumTacticalFlankActivationDistance)))
        {
            return nameof(tacticalFlankActivationDistance);
        }

        if (!(tacticalFlankArrivalDistance >= .75f))
        {
            return nameof(tacticalFlankArrivalDistance);
        }

        if (requireVillageEntranceTrigger)
        {
            if (enterVillageTrigger == null || !enterVillageTrigger.isActiveAndEnabled || enterVillageTrigger.manager != this || enterVillageTrigger.gameObject.scene != gameObject.scene)
            {
                return nameof(enterVillageTrigger);
            }

            var collision = enterVillageTrigger.GetComponent<BoxCollider>();
            if (collision == null || !collision.enabled || !collision.isTrigger || collision.size.x <= 0f || collision.size.y <= 0f || collision.size.z <= 0f)
            {
                return "入村触发器.碰撞范围";
            }
        }

        return null;
    }

    internal NavigationQueryService NavigationQuery { get; private set; }

    internal void BindingCurrentSession(bool discoverVillageCombat = false)
    {
        global::NavigationQueryService receiverValue2 = NavigationQuery;
        if (!global::System.Object.ReferenceEquals(receiverValue2, null))
        {
            receiverValue2.Dispose();
        }

        NavigationQuery = new NavigationQueryService();
        ResetTacticalCombat();
        requireVillageDiscovery = discoverVillageCombat;
        IsCombatUnlocked = !requireVillageDiscovery && !requireVillageEntranceTrigger;
        sharedCombatAlertActive = false;
        PlayerTarget = scenePlayer;
        if (IsCombatUnlocked)
        {
            BeginVillageEngagement();
        }

        started = true;
        BindEvents();
    }

    void OnEnable()
    {
        if (started)
        {
            BindEvents();
        }
    }

    void OnDisable()
    {
        standingImpacts.Clear();
        UnbindEvents();
    }

    private readonly List<EnemyStandingImpact> standingImpacts = new();
    internal IReadOnlyList<VillagerController> StandingContactEnemies => enemies;

    internal void QueueStandingImpact(EnemyStandingImpact impact)
    {
        standingImpacts.Add(impact);
    }

    internal void ResolveStandingImpacts()
    {
        standingImpacts.Sort(CompareStandingImpact);
        foreach (EnemyStandingImpact impact in standingImpacts)
        {
            if (impact.attacker != null && impact.attacker.IsResolverValid)
            {
                impact.attacker.ResolveStandingImpact(impact);
            }
        }

        standingImpacts.Clear();
    }

    private static int CompareStandingImpact(EnemyStandingImpact first, EnemyStandingImpact second)
    {
        int order = first.time.CompareTo(second.time);
        if (order != 0)
        {
            return order;
        }

        return first.action.Object.InstanceId.CompareTo(second.action.Object.InstanceId);
    }

    /// <summary>实现基类的 OnDestroy 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    protected override void OnDestroy()
    {
        global::NavigationQueryService receiverValue3 = NavigationQuery;
        if (!global::System.Object.ReferenceEquals(receiverValue3, null))
        {
            receiverValue3.Dispose();
        }

        UnbindEvents();
        base.OnDestroy();
    }

    void BindEvents()
    {
        CombatEventDispatcher.OnWeaponFired -= HandleWeaponFired;
        CombatEventDispatcher.OnWeaponFired += HandleWeaponFired;
    }

    void UnbindEvents()
    {
        CombatEventDispatcher.OnWeaponFired -= HandleWeaponFired;
    }

    void LateUpdate()
    {
        if (started)
        {
            global::NavigationQueryService receiverValue4 = NavigationQuery;
            if (!global::System.Object.ReferenceEquals(receiverValue4, null))
            {
                receiverValue4.CommitRequest();
            }
        }
    }

    void Update()
    {
        if (!started)
        {
            return;
        }

        global::NavigationQueryService receiverValue5 = NavigationQuery;
        if (!global::System.Object.ReferenceEquals(receiverValue5, null))
        {
            receiverValue5.Update();
        }

        if (IsBellWithdrawal)
        {
            return;
        }

        UpdatePlayerPursuitRegion();
        updateTimer += Time.deltaTime;
        if (updateTimer < updateInterval)
        {
            return;
        }

        updateTimer = 0f;
        UpdateEnemyStates();
        ValidateCombatReservations();
        ReleaseQueuedEngagements(2);
        SampleEscapeVelocity();
        SelectAttackApproach();
        UpdateEscapeInterception();
        UpdateMovementNoiseAwareness();
        UpdateSharedCombatAlert();
    }

    /// <summary>
    /// 玩家跨越门洞后立即废弃整群敌人的旧包围站位和稳定目标。
    /// 区域来自寻路图切分结果，不依赖开门音效，也不依赖玩家继续
    /// 走进另一间房屋。敌人控制器会在安全阶段应用本次版本变化。
    /// </summary>
    private void UpdatePlayerPursuitRegion()
    {
        if (PlayerTarget == null)
        {
            return;
        }

        Vector3 playerPosition = PlayerTarget.transform.position;
        if (!hasPreviousPursuitRegionPlayerPosition)
        {
            hasPreviousPursuitRegionPlayerPosition = true;
            previousPursuitRegionPlayerPosition = playerPosition;
        }

        if (!hasPlayerPursuitRegion)
        {
            if (!PursuitNavigationTopology.TryGetRegion(playerPosition, out int /* 初始区域。 */ initialRegion))
            {
                return;
            }

            hasPlayerPursuitRegion = true;
            playerPursuitRegion = initialRegion;
            previousPursuitRegionPlayerPosition = playerPosition;
            return;
        }

        int currentRegion = playerPursuitRegion;
        string regionChangeReason = "穿过门洞";
        if (PursuitNavigationTopology.TryFindCrossedPortal(previousPursuitRegionPlayerPosition, playerPosition, playerPursuitRegion, out int /* 已越过区域。 */ crossedRegion))
        {
            currentRegion = crossedRegion;
            pendingSupportedPlayerRegion = -1;
        }
        else if (PursuitNavigationTopology.TryGetRegion(playerPosition, out int /* 采样到的区域。 */ sampledRegion) && sampledRegion != playerPursuitRegion)
        {
            if (!PursuitNavigationTopology.AreRegionsDirectlyConnected(playerPursuitRegion, sampledRegion))
            {
                currentRegion = sampledRegion;
                regionChangeReason = "非门洞区域变化";
                pendingSupportedPlayerRegion = -1;
            }
            else if (PursuitNavigationTopology.IsSupportedRegionAwayFromPortals(playerPosition, sampledRegion))
            {
                // 屋顶和一楼可能共用区域，跳落、翻窗也能到达门外。
                // 不能把真实穿门当成唯一出口。远离门洞且有同区域踏面
                // 支撑时，连续确认落地后更新区域；门边仍保留穿门判定。
                if (pendingSupportedPlayerRegion != sampledRegion)
                {
                    pendingSupportedPlayerRegion = sampledRegion;
                    pendingSupportedPlayerRegionSince = Time.time;
                }

                if (Time.time - pendingSupportedPlayerRegionSince >= 0.2f)
                {
                    currentRegion = sampledRegion;
                    regionChangeReason = "门洞外落地确认";
                    pendingSupportedPlayerRegion = -1;
                }
            }
            else
            {
                pendingSupportedPlayerRegion = -1;
            }
        }
        else
        {
            pendingSupportedPlayerRegion = -1;
        }

        previousPursuitRegionPlayerPosition = playerPosition;
        if (playerPursuitRegion == currentRegion)
        {
            return;
        }

        int previousRegion = playerPursuitRegion;
        playerPursuitRegion = currentRegion;
        pursuitRegionVersion++;
        pursuitTargets.Clear();
        combatSlots.Clear();
        directPressureEnemies.Clear();
        if (!IsCombatUnlocked)
        {
            return;
        }

        for (int index = 0; index < enemies.Count; index++)
        {
            VillagerController enemy = enemies[index];
            if (!IsEnemyUsable(enemy) || enemy.IsQTEControlled || !enemy.IsCombatEngaged)
            {
                continue;
            }

            enemy.ReceivePursuitRegionChange(pursuitRegionVersion, playerPosition);
            if (EnemyCombatTimeline.IsRecord(enemy))
            {
                EnemyCombatTimeline.Record(enemy, "玩家追击区域切换", CombatDiagnosticFields.Count("来源区域", previousRegion), CombatDiagnosticFields.Count("目标区域", currentRegion), CombatDiagnosticFields.Count("区域版本", pursuitRegionVersion), CombatDiagnosticFields.Text("依据", regionChangeReason), CombatDiagnosticFields.Position("玩家位置", playerPosition));
            }
        }
    }

    public void UnlockCombatAtVillageEntrance(LeonController enteringPlayer)
    {
        UnlockVillageCombat(enteringPlayer, null);
    }

    internal void DiscoverVillageCombat(VillagerController observer)
    {
        if (AwaitsVillageDiscovery && CanObserveVillagePlayer && IsEnemyUsable(observer) && !observer.IsQTEControlled)
        {
            UnlockVillageCombat(PlayerTarget, observer);
        }
    }

    private void UnlockVillageCombat(LeonController enteringPlayer, VillagerController observer)
    {
        if (IsCombatUnlocked || IsBellWithdrawal)
        {
            return;
        }

        if (enteringPlayer != null)
        {
            PlayerTarget = enteringPlayer;
        }

        if (PlayerTarget == null)
        {
            return;
        }

        IsCombatUnlocked = true;
        activeVillageInvestigator = null;
        previousPlayerPosition = PlayerTarget.transform.position;
        hasPreviousPlayerPosition = true;
        sharedCombatAlertActive = false;
        nextSharedCombatAlertTime = 0f;
        sharedCombatAlertExpiresAt = 0f;
        if (observer != null)
        {
            ReleaseEngagementOnHit(observer);
            observer.ReceiveVillagePursuitOrder(PlayerTarget.transform.position);
            releasedFirstEngagement = true;
            nextEngagementBatch = Time.time + EngagementBatchInterval;
        }

        BeginVillageEngagement();
    }

    /// <summary>村口解锁后开始分批接战。</summary>
    private void BeginVillageEngagement()
    {
        ReleaseQueuedEngagements(1);
        SelectAttackApproach();
    }

    internal void BeginBellWithdrawal(Vector3 destination, VillageSoundscape cover)
    {
        if (IsBellWithdrawal)
        {
            return;
        }

        IsBellWithdrawal = true;
        IsCombatUnlocked = false;
        activeVillageInvestigator = null;
        sharedCombatAlertActive = false;
        var doors = FindObjectsByType<DoorController>(FindObjectsSortMode.None);
        var actors = new List<VillagerController>(enemies);
        foreach (var actor in actors)
        {
            if (actor != null && actor.isActiveAndEnabled && actor.IsRuntimeInitialized && !actor.IsDead)
            {
                actor.BeginBellWithdrawal(destination, cover, doors);
            }
        }
    }

    internal bool HasNearbyBellReaction(LeonController player)
    {
        if (player == null || player.playerCamera == null)
        {
            return false;
        }

        foreach (var actor in enemies)
        {
            if (actor == null || !actor.isActiveAndEnabled || !actor.IsBellLookReady
                || (actor.transform.position - player.transform.position).sqrMagnitude > 12f * 12f)
            {
                continue;
            }

            if (CameraTargetVisibilityUtility.IsTargetVisibleFromCamera(
                player.playerCamera,
                actor.transform,
                actor.transform.position + Vector3.up * 1.6f,
                player.transform,
                BellReactionViewportMargin))
            {
                return true;
            }
        }
        return false;
    }

    public void RegisterEnemy(VillagerController enemy)
    {
        if (enemy != null)
        {
            RegisterPromptCandidate(enemy.ArchitectureReadQteParticipant);
        }

        if (enemy == null || enemy.assassinationShowcaseIdle || enemies.Contains(enemy))
        {
            return;
        }

        enemies.Add(enemy);
        enemy.AdvanceCrowdRegistration();
        tactics[enemy] = new EnemyTactics();
    }

    public void UnregisterEnemy(VillagerController enemy)
    {
        if (enemy == null)
        {
            return;
        }

        UnregisterPromptCandidate(enemy.ArchitectureReadQteParticipant);
        ReleaseCombatReservation(enemy);
        combatSlots.Remove(enemy);
        pursuitTargets.Remove(enemy);
        directPressureEnemies.Remove(enemy);
        if (pendingQTEEnemy == enemy)
        {
            FinishQTEWait();
        }

        if (activeVillageInvestigator == enemy)
        {
            activeVillageInvestigator = null;
        }

        enemies.Remove(enemy);
        tactics.Remove(enemy);
        ForgetInterception(enemy);
    }

    /// <summary>只读访问攻击名额策略模块（按需懒初始化）。</summary>
    internal EnemyAttackReservationModule AttackReservation
    {
        get { return EnsureAttackReservation(); }
    }

    private EnemyAttackReservationModule EnsureAttackReservation()
    {
        if (attackReservationModule == null)
        {
            attackReservationModule = new EnemyAttackReservationModule(this);
        }

        return attackReservationModule;
    }

    bool IEnemyAttackReservationHost.IsCombatUnlockedState
    {
        get { return IsCombatUnlocked; }
    }

    LeonController IEnemyAttackReservationHost.PlayerTargetReference
    {
        get { return PlayerTarget; }
    }

    IReadOnlyList<VillagerController> IEnemyAttackReservationHost.RegisteredEnemies
    {
        get { return enemies; }
    }

    int IEnemyAttackReservationHost.MaximumConcurrentAttackersSetting
    {
        get
        {
            if (maximumConcurrentAttackers == 2 && pressureSelectionPool.Count >= 4)
            {
                foreach (var actor in pressureSelectionPool)
                {
                    if (actor != null && tactics.TryGetValue(actor, out var state) && state.openApproach)
                    {
                        return openGroundAttackers;
                    }
                }
            }
            return maximumConcurrentAttackers;
        }
    }

    float IEnemyAttackReservationHost.MinimumConcurrentAttackAngleSetting
    {
        get { return minimumConcurrentAttackAngle; }
    }

    float IEnemyAttackReservationHost.AttackRecoveryDelaySetting
    {
        get { return attackRecoveryDelay; }
    }

    VillagerController IEnemyAttackReservationHost.ActiveQTEReservedEnemy
    {
        get { return qteReservedEnemy; }
    }

    bool IEnemyAttackReservationHost.IsPlayerQTEActive
    {
        get
        {
            IPlayerQTEGateway activePair = PlayerQteCoordinator;
            return activePair != null && activePair.IsActive;
        }
    }

    bool IEnemyAttackReservationHost.IsPlayerQTERearHelper(VillagerController enemy)
    {
        IPlayerQTEGateway activePair = PlayerQteCoordinator;
        return activePair != null && activePair.IsRearHelper(enemy);
    }

    bool IEnemyAttackReservationHost.HasPendingQTERequestWindow(bool validate)
    {
        if (validate)
        {
            return HasPendingQTERequest();
        }

        return pendingQTEEnemy != null && Time.time <= pendingQTEExpiresAt;
    }

    bool IEnemyAttackReservationHost.CanEnemyEngage(VillagerController enemy)
    {
        return CanEngage(enemy);
    }

    bool IEnemyAttackReservationHost.IsEnemyUsableForReservation(VillagerController enemy)
    {
        return IsEnemyUsable(enemy);
    }

    float IEnemyAttackReservationHost.ReadTacticsWaitingSince(VillagerController enemy)
    {
        if (enemy != null && tactics.TryGetValue(enemy, out var state))
        {
            if (state.noticedAt >= 0f && Time.time >= state.noticedAt)
            {
                return state.waitingSince - 2f;
            }
            return state.waitingSince;
        }

        return Time.time;
    }

    float IEnemyAttackReservationHost.ReadTacticsNextAttackCandidateTime(VillagerController enemy)
    {
        if (enemy != null && tactics.TryGetValue(enemy, out var state))
        {
            return state.nextAttackCandidateTime;
        }

        return float.PositiveInfinity;
    }

    void IEnemyAttackReservationHost.RecordTacticsAttackConfirmed(VillagerController enemy, float currentTime)
    {
        if (enemy != null && tactics.TryGetValue(enemy, out var state))
        {
            state.waitingSince = currentTime;
        }
    }

    void IEnemyAttackReservationHost.DelayTacticsAttackCandidate(VillagerController enemy, float nextAllowedTime)
    {
        if (enemy != null && tactics.TryGetValue(enemy, out var state))
        {
            state.nextAttackCandidateTime = nextAllowedTime;
        }
    }

    bool IEnemyAttackReservationHost.IsTacticsBlocked(VillagerController enemy)
    {
        return enemy != null && tactics.TryGetValue(enemy, out var state) && state.movement == TacticalMovement.Blocked;
    }

    /// <summary>为即将启动的动作临时占用攻击名额。</summary>
    private readonly HashSet<VillagerController> rangedOwners = new();
    private float nextRangedAt;

    internal bool TryReserveRanged(VillagerController actor)
    {
        if (rangedOwners.Contains(actor))
        {
            return true;
        }
        if (!IsReservationCandidateValid(actor) || Time.time < nextRangedAt || rangedOwners.Count >= 2 ||
            qteReservedEnemy != null || HasPendingQTERequest() || PlayerTarget == null ||
            PlayerTarget.ReserveRecovery || PlayerTarget.ExecutionWarning || PlayerTarget.currentState == LeonState.QTE)
        {
            return false;
        }
        rangedOwners.Add(actor);
        nextRangedAt = Time.time + .85f;
        return true;
    }

    internal void ReleaseRanged(VillagerController actor)
    {
        rangedOwners.Remove(actor);
    }

    public bool TryAcquireAttackReservation(VillagerController enemy)
    {
        return EnsureAttackReservation().TryAcquire(enemy);
    }

    /// <summary>核对近身资格和当前起手条件。</summary>
    public bool CanAcquireAttackReservation(VillagerController enemy)
    {
        return EnsureAttackReservation().CanAcquire(enemy);
    }

    public bool TryAcquirePreparationReservation(VillagerController enemy)
    {
        return false;
    }

    public void NotifyCombatEngaged(VillagerController source)
    {
        if (!IsCombatUnlocked || !IsEnemyUsable(source) || PlayerTarget == null)
        {
            return;
        }

        sharedCombatAlertActive = true;
        nextSharedCombatAlertTime = 0f;
        sharedCombatAlertExpiresAt = Time.time + Mathf.Max(0.1f, sharedCombatAlertDuration);
        UpdateSharedCombatAlert();
    }

    public void NotifyEnvironmentalDisturbance(Vector3 position, float radius)
    {
        if (!IsCombatUnlocked)
        {
            return;
        }

        if (PlayerTarget == null)
        {
            return;
        }

        bool alertedAnyEnemy = false;
        float radiusSqr = Mathf.Max(1f, radius) * Mathf.Max(1f, radius);
        Vector3 playerPosition = PlayerTarget.transform.position;
        foreach (VillagerController enemy in enemies)
        {
            if (!IsEnemyUsable(enemy) || enemy.IsQTEControlled)
            {
                continue;
            }

            Vector3 offset = enemy.transform.position - position;
            offset.y = 0f;
            if (offset.sqrMagnitude > radiusSqr)
            {
                continue;
            }

            enemy.ReceiveSharedCombatAlert(playerPosition);
            alertedAnyEnemy = true;
        }

        if (!alertedAnyEnemy)
        {
            return;
        }

        sharedCombatAlertActive = true;
        sharedCombatAlertExpiresAt = Time.time + Mathf.Max(0.1f, sharedCombatAlertDuration);
        nextSharedCombatAlertTime = Time.time + Mathf.Max(0.05f, sharedCombatAlertInterval);
    }

    public bool TryAcquireFrontGrabReservation(VillagerController enemy)
    {
        return TryAcquireQTEReservation(enemy, QTEKind.FrontGrab);
    }

    public bool CanAcquireFrontGrabReservation(VillagerController enemy)
    {
        return CanAcquireQTEReservation(enemy, QTEKind.FrontGrab);
    }

    public void CompleteFrontGrabAttempt(VillagerController enemy, bool sessionStarted)
    {
        CompleteQTEAttempt(enemy, QTEKind.FrontGrab, sessionStarted);
    }

    public bool TryAcquireQTEReservation(VillagerController enemy, QTEKind kind)
    {
        if ((kind == QTEKind.RearGrab || kind == QTEKind.FrontGrab) && PlayerTarget != null &&
            (PlayerTarget.ReserveRecovery || PlayerTarget.ExecutionWarning))
        {
            return false;
        }
        if (kind == QTEKind.LegBite || !IsReservationCandidateValid(enemy) || Time.time < GetNextQTEAllowedTime(kind))
        {
            return false;
        }

        ValidateCombatReservations();
        if (qteReservedEnemy == enemy)
        {
            return true;
        }

        EnemyAttackReservationModule reservation = EnsureAttackReservation();
        // 吞头只接管当前唯一攻击者已经取得的名额，不排队抢占其他敌人的抓取。
        if (kind == QTEKind.PlagaSwallow)
        {
            if (!enemy.HasActiveJaws || qteReservedEnemy != null || pendingQTEEnemy != null
                || reservation.ActiveAttackerCount != 1 || !reservation.ContainsAttacker(enemy))
            {
                return false;
            }
            qteReservedEnemy = enemy;
            qteReservationAcquiredAt = Time.time;
            return true;
        }
        RegisterPendingQTERequest(enemy, kind);
        if (qteReservedEnemy != null || pendingQTEEnemy != enemy || pendingQTEKind != kind
            || reservation.ActiveAttackerCount > 0 || Time.time < reservation.NextAttackAllowedTime)
        {
            return false;
        }

        qteReservedEnemy = enemy;
        qteReservationAcquiredAt = Time.time;
        ClearPendingQTERequest();
        return true;
    }

    public bool CanAcquireQTEReservation(VillagerController enemy, QTEKind kind)
    {
        if ((kind == QTEKind.RearGrab || kind == QTEKind.FrontGrab) && PlayerTarget != null &&
            (PlayerTarget.ReserveRecovery || PlayerTarget.ExecutionWarning))
        {
            return false;
        }
        if (kind == QTEKind.LegBite || !IsReservationCandidateValid(enemy))
        {
            return false;
        }

        ValidateCombatReservations();
        if (Time.time < GetNextQTEAllowedTime(kind))
        {
            return false;
        }

        if (qteReservedEnemy == enemy)
        {
            return true;
        }

        RegisterPendingQTERequest(enemy, kind);
        EnemyAttackReservationModule reservation = EnsureAttackReservation();
        return qteReservedEnemy == null && pendingQTEEnemy == enemy && pendingQTEKind == kind
            && reservation.ActiveAttackerCount == 0 && Time.time >= reservation.NextAttackAllowedTime;
    }

    public void CompleteQTEAttempt(VillagerController enemy, QTEKind kind, bool sessionStarted)
    {
        if (sessionStarted)
        {
            if (kind == QTEKind.LegBite)
            {
                nextLegBiteAllowedTime = Time.time + legBiteGlobalCooldown;
            }
            else if (kind == QTEKind.ChainsawExecution)
            {
                nextChainsawExecutionAllowedTime = Time.time + chainsawExecutionGlobalCooldown;
            }
            else
            {
                nextFrontGrabAllowedTime = Time.time + frontGrabGlobalCooldown;
            }
        }

        if (kind == QTEKind.RearGrab && tactics.TryGetValue(enemy, out var state))
        {
            state.flankUntil = 0f;
            if (!sessionStarted)
            {
                state.failedCooperationUntil = Time.time + 2f;
            }
            else if (enemy.IsMercenarySpawn)
            {
                nextFrontGrabAllowedTime = Time.time + frontGrabGlobalCooldown / Mathf.Max(.5f, mercenaryCooperation);
            }
        }
        ReleaseQTEReservation(enemy, sessionStarted);
        if (!sessionStarted)
        {
            FinishQTEWait();
        }
    }

    private float GetNextQTEAllowedTime(QTEKind kind)
    {
        if (kind == QTEKind.LegBite)
        {
            return nextLegBiteAllowedTime;
        }

        if (kind == QTEKind.ChainsawExecution)
        {
            return nextChainsawExecutionAllowedTime;
        }

        return nextFrontGrabAllowedTime;
    }

    private void ReleaseQTEReservation(VillagerController enemy, bool applyAttackRecovery)
    {
        if (qteReservedEnemy == enemy)
        {
            qteReservedEnemy = null;
            if (applyAttackRecovery)
            {
                EnsureAttackReservation().EnforceRecoveryDelay(Time.time, attackRecoveryDelay);
            }
        }

        if (pendingQTEEnemy == enemy)
        {
            ClearPendingQTERequest();
        }
    }

    public bool HasAttackReservation(VillagerController enemy)
    {
        ValidateCombatReservations();
        return EnsureAttackReservation().ContainsAttacker(enemy) || qteReservedEnemy == enemy;
    }

    public bool HasPreparationReservation(VillagerController enemy)
    {
        return false;
    }

    /// <summary>在受击、停用等生命周期切换时释放当前战斗占用。</summary>
    public void ReleaseCombatReservation(VillagerController enemy)
    {
        if (enemy == null)
        {
            return;
        }

        ReleaseRanged(enemy);
        EnsureAttackReservation().ReleaseOwner(enemy);

        if (qteReservedEnemy == enemy)
        {
            ReleaseQTEReservation(enemy, true);
        }
    }

    internal void FillCombatTimelineSnapshot(VillagerController enemy, ref CombatTimelineSnapshot snapshot)
    {
        EnemyAttackReservationModule reservation = EnsureAttackReservation();
        snapshot.permission = DescribeAttackPermission(enemy);
        snapshot.attackCharacterCount = reservation.ActiveAttackerCount;
        int sequence = 0;
        foreach (var attacker in reservation.ActiveAttackers)
        {
            int id;
            if (attacker != null)
            {
                id = attacker.diagnosticEnemyNumber;
            }
            else
            {
                id = 0;
            }

            switch (sequence++)
            {
                case 0:
                    snapshot.attackerOne = id;
                    break;
                case 1:
                    snapshot.attackerTwo = id;
                    break;
                case 2:
                    snapshot.attackerThree = id;
                    break;
                case 3:
                    snapshot.attackerFour = id;
                    break;
            }
        }

        if (qteReservedEnemy != null)
        {
            snapshot.grabHolder = qteReservedEnemy.diagnosticEnemyNumber;
        }
        else
        {
            snapshot.grabHolder = 0;
        }

        if (pendingQTEEnemy != null)
        {
            snapshot.grabWaitingActor = pendingQTEEnemy.diagnosticEnemyNumber;
        }
        else
        {
            snapshot.grabWaitingActor = 0;
        }

        snapshot.grabWaiting = Mathf.Max(0, pendingQTEExpiresAt - Time.time);
        snapshot.attackInterval = Mathf.Max(0, reservation.NextAttackAllowedTime - Time.time);
        snapshot.directChase = directPressureEnemies.Contains(enemy);
        snapshot.hasSurroundSlot = combatSlots.TryGetValue(enemy, out var /* 槽位。 */ slot);
        if (snapshot.hasSurroundSlot)
        {
            snapshot.surroundSlot = slot.slotIndex;
            snapshot.surroundTarget = slot.destination;
        }
    }

    internal string BuildCombatTimelineSummary(VillagerController enemy)
    {
        if (!EnemyCombatTimeline.IsRecord(enemy))
        {
            return string.Empty;
        }

        // 诊断不能验证或清理许可，否则记录器本身会改变待测行为。
        EnemyAttackReservationModule reservation = EnsureAttackReservation();
        string wait = DescribeAttackPermission(enemy);
        string result = "许可情况=" + wait + "，当前攻击人数=" + reservation.ActiveAttackerCount + "，攻击者序号=";
        foreach (VillagerController attacker in reservation.ActiveAttackers)
        {
            result += EnemyCombatTimeline.Number(attacker) + " ";
        }

        result += "，抓取持有者=" + EnemyCombatTimeline.Number(qteReservedEnemy) + "，抓取等待者=" + EnemyCombatTimeline.Number(pendingQTEEnemy) + "，等待剩余=" + Mathf.Max(0f, pendingQTEExpiresAt - Time.time).ToString("F3") + "，全局攻击间隔剩余=" + Mathf.Max(0f, reservation.NextAttackAllowedTime - Time.time).ToString("F3") + "，直接追击名额=" + EnemyCombatTimeline.Describe(directPressureEnemies.Contains(enemy));
        if (combatSlots.TryGetValue(enemy, out CombatSlotAssignment /* 槽位。 */ slot))
        {
            result += "，包围槽=" + slot.slotIndex + "，包围目标=" + slot.destination.ToString("F3");
        }

        return result;
    }

    /// <summary>路径失效时清理旧目标并安排重新选点。</summary>
    public void InvalidatePursuitDestination(VillagerController enemy)
    {
        if (enemy == null)
        {
            return;
        }

        pursuitTargets.Remove(enemy);
        InvalidateTacticalDestination(enemy);
        if (interceptionEnemies[0] == enemy || interceptionEnemies[1] == enemy)
        {
            RejectInterception(enemy);
        }
    }

    /// <summary>根据通行、近身进攻或外围走位选择当前目标。</summary>
    public Vector3 GetCombatDestination(VillagerController enemy, Vector3 playerPosition)
    {
        if (enemy == null)
        {
            return playerPosition;
        }

        if (!CanEngage(enemy))
        {
            return enemy.transform.position;
        }

        if (ShouldPressAtCloseRange(enemy) || directPressureEnemies.Contains(enemy))
        {
            return ResolvePursuitDestination(enemy, playerPosition);
        }

        if (TryGetInterceptionDestination(enemy, out var interceptionPoint))
        {
            return interceptionPoint;
        }

        if (enemy.NeedsCombatTraversal())
        {
            return ResolvePursuitDestination(enemy, playerPosition);
        }

        if (tactics.TryGetValue(enemy, out var approach) && approach.openApproach &&
            Mathf.Abs(approach.routeAnchor.y - playerPosition.y) < .55f)
        {
            if (approach.routeTarget == approach.routeAnchor)
            {
                return ResolvePursuitDestination(enemy, playerPosition);
            }
            return approach.routeTarget;
        }
        return GetTacticalDestination(enemy, playerPosition);
    }

    /// <summary>
    /// 判断敌人当前抵达的寻路终点是否就是管理器分配的近身包围槽。
    /// 包围槽本来就位于普通攻击距离之外，不能再被控制器当成“错误投影点”
    /// 触发停滞恢复，否则槽位会被周期清除并重新分配，敌人便会围着静止的
    /// 里昂反复换边打转。
    /// </summary>
    public bool IsStableSurroundArrival(VillagerController enemy, Vector3 playerPosition, Vector3 navigationDestination, float destinationTolerance)
    {
        if (!TryGetStableSurroundAssignment(enemy, playerPosition, out CombatSlotAssignment /* 赋值。 */ assignment))
        {
            return false;
        }

        float tolerance = Mathf.Max(0.1f, destinationTolerance);
        return HorizontalDistance(assignment.destination, navigationDestination) <= tolerance && Mathf.Abs(assignment.destination.y - navigationDestination.y) <= Mathf.Max(0.35f, tolerance);
    }

    /// <summary>
    /// 判断敌人是否已经进入自己的稳定包围槽。该判定使用敌人的实际位置，
    /// 因而即使拥挤碰撞使寻路组件没有切换为到达状态，也能结束无意义的
    /// 局部避让并稳定面向里昂等待攻击机会。
    /// </summary>
    public bool IsAtStableSurroundPosition(VillagerController enemy, Vector3 playerPosition)
    {
        if (!TryGetStableSurroundAssignment(enemy, playerPosition, out CombatSlotAssignment /* 赋值。 */ assignment))
        {
            return false;
        }

        float arrivalDistance = Mathf.Max(0.1f, surroundSlotArrivalDistance);
        return HorizontalDistance(enemy.transform.position, assignment.destination) <= arrivalDistance && Mathf.Abs(enemy.transform.position.y - assignment.destination.y) <= Mathf.Max(0.35f, arrivalDistance);
    }

    private bool TryGetStableSurroundAssignment(VillagerController enemy, Vector3 playerPosition, out CombatSlotAssignment assignment)
    {
        assignment = default;
        if (enemy == null)
        {
            return false;
        }

        // 直接追击名额变更后，旧包围槽不能继续让新追击者原地等待。
        if (directPressureEnemies.Contains(enemy))
        {
            return false;
        }

        if (!combatSlots.TryGetValue(enemy, out assignment) || assignment.isFlankStaging || assignment.slotIndex < 0 || !IsFormationSlotOnPlayerSide(playerPosition, assignment.destination))
        {
            return false;
        }

        return HorizontalDistance(assignment.playerAnchor, playerPosition) < Mathf.Max(0.1f, surroundSlotPlayerMoveThreshold) && Mathf.Abs(assignment.playerAnchor.y - playerPosition.y) < Mathf.Max(0.1f, pursuitTargetPlayerHeightThreshold);
    }

    /// <summary>读取当前敌人的近身进攻资格。</summary>
    public bool ShouldUseDirectPressurePursuit(VillagerController enemy, Vector3 playerPosition)
    {
        return CanEngage(enemy) && ShouldFollowPlayerDirectly(enemy);
    }

    private Vector3 ResolvePursuitDestination(VillagerController enemy, Vector3 playerPosition)
    {
        bool hasAssignment = pursuitTargets.TryGetValue(enemy, out PursuitTargetAssignment /* 赋值。 */ assignment);
        if (hasAssignment && Mathf.Abs(assignment.playerAnchor.y - playerPosition.y) >= Mathf.Max(0.1f, pursuitTargetPlayerHeightThreshold))
        {
            pursuitTargets.Remove(enemy);
            hasAssignment = false;
        }

        if (hasAssignment && Time.time < assignment.expiresAt && HorizontalDistance(assignment.playerAnchor, playerPosition) < Mathf.Max(0.1f, pursuitTargetPlayerMoveThreshold))
        {
            return assignment.destination;
        }

        // 管理器只负责稳定追击意图，目标投影和路径可达性由敌人的
        // 路径组件统一处理。这里再次投影会让跨层失败被错误地降级为原地。
        pursuitTargets[enemy] = new PursuitTargetAssignment
        {
            playerAnchor = playerPosition,
            destination = playerPosition,
            expiresAt = Time.time + Mathf.Max(0.1f, pursuitTargetHoldDuration)
        };
        return playerPosition;
    }

    public Transform GetNearestEnemy(Vector3 position)
    {
        float nearest = float.MaxValue;
        VillagerController nearestEnemy = null;
        foreach (VillagerController enemy in enemies)
        {
            if (!IsEnemyUsable(enemy))
            {
                continue;
            }

            float distance = Vector3.Distance(position, enemy.transform.position);
            if (distance < nearest)
            {
                nearest = distance;
                nearestEnemy = enemy;
            }
        }

        global::VillagerController receiverValue29 = nearestEnemy;
        if (!global::System.Object.ReferenceEquals(receiverValue29, null))
        {
            return receiverValue29.transform;
        }
        else
        {
            return default;
        }
    }

    private bool CanHearVillageShot(VillagerController enemy, Vector3 origin, float radius, float squareDistance)
    {
        float blockedRadius = radius * .6f;
        if (squareDistance <= blockedRadius * blockedRadius)
        {
            return true;
        }

        Vector3 direction = enemy.transform.position + Vector3.up * 1.4f - origin;
        RaycastHit[] hits = villageHearingHits.Raycast(origin, direction.normalized, direction.magnitude,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore, out int hitCount);
        for (int index = 0; index < hitCount; index++)
        {
            RaycastHit hit = hits[index];
            bool onPlayer = PlayerTarget != null && hit.transform.IsChildOf(PlayerTarget.transform);
            if (!hit.transform.IsChildOf(enemy.transform) && !onPlayer
                && hit.collider.GetComponentInParent<VillagerController>() == null)
            {
                return false;
            }
        }
        return true;
    }

    internal bool IsVillageInvestigator(VillagerController enemy)
    {
        RefreshActiveVillageInvestigator();
        return enemy != null && activeVillageInvestigator == enemy;
    }

    internal bool TryClaimVillageInvestigation(VillagerController enemy)
    {
        if (!AwaitsVillageDiscovery || !IsEnemyUsable(enemy) || enemy.IsQTEControlled)
        {
            return false;
        }

        RefreshActiveVillageInvestigator();
        if (activeVillageInvestigator == null || activeVillageInvestigator == enemy)
        {
            activeVillageInvestigator = enemy;
            return true;
        }

        return false;
    }

    internal void ReleaseVillageInvestigation(VillagerController enemy)
    {
        if (enemy != null && activeVillageInvestigator == enemy)
        {
            activeVillageInvestigator = null;
        }
    }

    private void RefreshActiveVillageInvestigator()
    {
        if (activeVillageInvestigator == null)
        {
            return;
        }

        if (!IsEnemyUsable(activeVillageInvestigator) || activeVillageInvestigator.IsQTEControlled ||
            activeVillageInvestigator.perceptionModule == null || !activeVillageInvestigator.perceptionModule.HasVillageFootstepTarget)
        {
            activeVillageInvestigator = null;
        }
    }

    private void ResolveVillageStealthSoundRadii(VillageStealthSoundKind kind, out float openRadius, out float blockedRadius)
    {
        if (kind == VillageStealthSoundKind.WalkFootstep)
        {
            openRadius = Mathf.Max(0.2f, villageWalkHearingRadius);
            blockedRadius = Mathf.Clamp(villageWalkBlockedRadius, 0.2f, openRadius);
        }
        else if (kind == VillageStealthSoundKind.SprintFootstep)
        {
            openRadius = Mathf.Max(0.5f, villageSprintHearingRadius);
            blockedRadius = Mathf.Clamp(villageSprintBlockedRadius, 0.2f, openRadius);
        }
        else if (kind == VillageStealthSoundKind.WindowBreak)
        {
            openRadius = Mathf.Max(0.5f, villageWindowBreakHearingRadius);
            blockedRadius = Mathf.Clamp(villageWindowBreakBlockedRadius, 0.2f, openRadius);
        }
        else
        {
            openRadius = Mathf.Max(0.5f, villageCrateBreakHearingRadius);
            blockedRadius = Mathf.Clamp(villageCrateBreakBlockedRadius, 0.2f, openRadius);
        }
    }

    private bool CanEnemyHearVillageStealthSound(VillagerController enemy, Vector3 soundPosition, float openRadius, float blockedRadius)
    {
        if (!IsEnemyUsable(enemy) || enemy.IsQTEControlled || enemy.perceptionModule == null)
        {
            return false;
        }

        if (Mathf.Abs(enemy.transform.position.y - soundPosition.y) > Mathf.Max(0.5f, villageSoundVerticalTolerance))
        {
            return false;
        }

        Vector3 offset = enemy.transform.position - soundPosition;
        offset.y = 0f;
        float sqrHorizontal = offset.sqrMagnitude;
        if (sqrHorizontal > openRadius * openRadius)
        {
            return false;
        }

        bool blocked = false;
        if (PursuitNavigationTopology.TryGetRegion(soundPosition, out int soundRegion) &&
            PursuitNavigationTopology.TryGetRegion(enemy.transform.position, out int enemyRegion) &&
            soundRegion != enemyRegion)
        {
            blocked = true;
        }

        if (!blocked)
        {
            Vector3 rayOrigin = soundPosition + Vector3.up * 0.6f;
            Vector3 rayTarget = enemy.transform.position + Vector3.up * 1.4f;
            Vector3 rayDirection = rayTarget - rayOrigin;
            float rayDistance = rayDirection.magnitude;
            if (rayDistance > 0.05f)
            {
                RaycastHit[] hits = villageHearingHits.Raycast(
                    rayOrigin,
                    rayDirection / rayDistance,
                    rayDistance,
                    Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore,
                    out int hitCount);
                for (int index = 0; index < hitCount; index++)
                {
                    Collider hitCollider = hits[index].collider;
                    if (hitCollider == null)
                    {
                        continue;
                    }

                    if (hitCollider.transform.IsChildOf(enemy.transform))
                    {
                        continue;
                    }

                    if (PlayerTarget != null && hitCollider.transform.IsChildOf(PlayerTarget.transform))
                    {
                        continue;
                    }

                    if (hitCollider.GetComponentInParent<VillagerController>() != null)
                    {
                        continue;
                    }

                    if (hitCollider.GetComponentInParent<WindowFracture>() != null)
                    {
                        continue;
                    }

                    blocked = true;
                    break;
                }
            }
        }

        if (blocked && sqrHorizontal > blockedRadius * blockedRadius)
        {
            return false;
        }

        if (AstarPath.active != null && sqrHorizontal > blockedRadius * blockedRadius)
        {
            NNInfo soundNode = AstarPath.active.GetNearest(soundPosition, NearestNodeConstraint.Walkable);
            NNInfo enemyNode = AstarPath.active.GetNearest(enemy.transform.position, NearestNodeConstraint.Walkable);
            if (soundNode.node != null && enemyNode.node != null && soundNode.node.Area != enemyNode.node.Area)
            {
                return false;
            }
        }

        return true;
    }

    public void NotifyVillageStealthSound(Vector3 position, VillageStealthSoundKind kind)
    {
        if (!AwaitsVillageDiscovery || !CanObserveVillagePlayer)
        {
            return;
        }

        ResolveVillageStealthSoundRadii(kind, out float openRadius, out float blockedRadius);
        RefreshActiveVillageInvestigator();
        if (activeVillageInvestigator != null)
        {
            if (CanEnemyHearVillageStealthSound(activeVillageInvestigator, position, openRadius, blockedRadius))
            {
                activeVillageInvestigator.perceptionModule.NoticeVillageSound(position);
            }

            return;
        }

        VillagerController nearest = null;
        float nearestSqrDistance = float.PositiveInfinity;
        for (int index = 0; index < enemies.Count; index++)
        {
            VillagerController enemy = enemies[index];
            if (!CanEnemyHearVillageStealthSound(enemy, position, openRadius, blockedRadius))
            {
                continue;
            }

            Vector3 offset = enemy.transform.position - position;
            offset.y = 0f;
            float sqrDistance = offset.sqrMagnitude;
            if (sqrDistance < nearestSqrDistance)
            {
                nearest = enemy;
                nearestSqrDistance = sqrDistance;
            }
        }

        if (nearest != null && TryClaimVillageInvestigation(nearest))
        {
            nearest.perceptionModule.NoticeVillageSound(position);
        }
    }

    private void UpdateVillageFootsteps(Vector3 position)
    {
        if (!AwaitsVillageDiscovery || !CanObserveVillagePlayer || !PlayerTarget.IsGrounded || PlayerTarget.IsCrouching
            || PlayerTarget.MoveInput.sqrMagnitude < .025f || Time.time < nextVillageFootstep
            || !hasPreviousPlayerPosition || HorizontalDistance(previousPlayerPosition, position) < .035f)
        {
            return;
        }

        nextVillageFootstep = Time.time + .32f;
        VillageStealthSoundKind kind;
        if (PlayerTarget.IsEffectiveSprinting)
        {
            kind = VillageStealthSoundKind.SprintFootstep;
        }
        else
        {
            kind = VillageStealthSoundKind.WalkFootstep;
        }

        NotifyVillageStealthSound(position, kind);
    }

    private void HandleWeaponFired(CombatEventDispatcher.WeaponNoiseEvent noise)
    {
        if (AwaitsVillageDiscovery)
        {
            VillagerController listener = null;
            float closestDistance = noise.Radius * noise.Radius;
            foreach (VillagerController enemy in enemies)
            {
                if (!IsEnemyUsable(enemy))
                {
                    continue;
                }

                if (enemy.IsQTEControlled)
                {
                    continue;
                }

                float distance = (enemy.transform.position - noise.Position).sqrMagnitude;
                if (distance <= closestDistance && CanHearVillageShot(enemy, noise.Position, noise.Radius, distance))
                {
                    listener = enemy;
                    closestDistance = distance;
                }
            }

            DiscoverVillageCombat(listener);
        }

        if (!IsCombatUnlocked)
        {
            return;
        }

        float radiusSqr = noise.Radius * noise.Radius;
        foreach (VillagerController enemy in enemies)
        {
            if (!IsEnemyUsable(enemy))
            {
                continue;
            }

            Vector3 offset = enemy.transform.position - noise.Position;
            offset.y = 0f;
            if (offset.sqrMagnitude <= radiusSqr)
            {
                enemy.ReceiveGunshot(noise.Position);
            }
        }

        if (PlayerTarget != null)
        {
            sharedCombatAlertActive = true;
            nextSharedCombatAlertTime = 0f;
            sharedCombatAlertExpiresAt = Time.time + Mathf.Max(0.1f, sharedCombatAlertDuration);
            UpdateSharedCombatAlert();
        }
    }

    private void UpdateSharedCombatAlert()
    {
        if (sharedCombatAlertActive && Time.time > sharedCombatAlertExpiresAt)
        {
            sharedCombatAlertActive = false;
            return;
        }

        if (!IsCombatUnlocked || !sharedCombatAlertActive || PlayerTarget == null || Time.time < nextSharedCombatAlertTime)
        {
            return;
        }

        nextSharedCombatAlertTime = Time.time + Mathf.Max(0.05f, sharedCombatAlertInterval);
        Vector3 playerPosition = PlayerTarget.transform.position;
        float radiusSqr = sharedCombatAlertRadius * sharedCombatAlertRadius;
        foreach (VillagerController enemy in enemies)
        {
            if (!IsEnemyUsable(enemy) || enemy.IsQTEControlled)
            {
                continue;
            }

            Vector3 offset = enemy.transform.position - playerPosition;
            offset.y = 0f;
            if (offset.sqrMagnitude <= radiusSqr)
            {
                enemy.ReceiveSharedCombatAlert(playerPosition);
            }
        }
    }

    private void UpdateMovementNoiseAwareness()
    {
        if (PlayerTarget == null)
        {
            return;
        }

        Vector3 playerPosition = PlayerTarget.transform.position;
        if (!IsCombatUnlocked)
        {
            UpdateVillageFootsteps(playerPosition);
            previousPlayerPosition = playerPosition;
            hasPreviousPlayerPosition = true;
            return;
        }

        if (!hasPreviousPlayerPosition)
        {
            previousPlayerPosition = playerPosition;
            hasPreviousPlayerPosition = true;
            return;
        }

        float elapsed = Mathf.Max(0.01f, updateInterval);
        float movementSpeed = HorizontalDistance(previousPlayerPosition, playerPosition) / elapsed;
        previousPlayerPosition = playerPosition;
        if (movementSpeed < Mathf.Max(0.1f, movementHearingSpeedThreshold))
        {
            return;
        }

        float radius = Mathf.Max(1f, movementHearingRadius);
        float radiusSqr = radius * radius;
        bool alertedAnyEnemy = false;
        foreach (VillagerController enemy in enemies)
        {
            if (!IsEnemyUsable(enemy) || enemy.IsQTEControlled)
            {
                continue;
            }

            Vector3 offset = enemy.transform.position - playerPosition;
            offset.y = 0f;
            if (offset.sqrMagnitude > radiusSqr)
            {
                continue;
            }

            enemy.ReceiveSharedCombatAlert(playerPosition);
            alertedAnyEnemy = true;
        }

        if (!alertedAnyEnemy)
        {
            return;
        }

        sharedCombatAlertActive = true;
        sharedCombatAlertExpiresAt = Time.time + Mathf.Max(0.1f, sharedCombatAlertDuration);
        nextSharedCombatAlertTime = Time.time + Mathf.Max(0.05f, sharedCombatAlertInterval);
    }

    private void UpdateEnemyStates()
    {
        if (PlayerTarget == null)
        {
            return;
        }

        for (int i = enemies.Count - 1; i >= 0; i--)
        {
            VillagerController enemy = enemies[i];
            if (enemy == null)
            {
                if (!ReferenceEquals(enemy, null))
                {
                    tactics.Remove(enemy);
                    directPressureEnemies.Remove(enemy);
                    ForgetInterception(enemy);
                    combatSlots.Remove(enemy);
                    pursuitTargets.Remove(enemy);
                }

                enemies.RemoveAt(i);
                continue;
            }

            if (enemy.IsDead || !enemy.gameObject.activeInHierarchy || !enemy.enabled)
            {
                continue;
            }

            float distance = Vector3.Distance(enemy.transform.position, PlayerTarget.transform.position);
            // 入村战斗开始后，已经接到追击命令的敌人必须持续模拟。
            // 远距离停用会取消路径并清除战斗状态，玩家再次靠近时才恢复，
            // 视觉上就像敌人主动返回出生守位。
            bool shouldRemainActiveForPursuit = IsCombatUnlocked && enemy.IsCombatEngaged;
            bool shouldBeActive = shouldRemainActiveForPursuit || distance < maxActiveDistance;
            enemy.SetLODActive(shouldBeActive);
            // 区域切换广播可能发生在敌人被快速反应事件接管、暂时停用
            // 或刚完成注册的帧。追击中的敌人必须持续对齐当前版本，不能
            // 依赖那一次广播；控制器内部会忽略已经接收过的版本。
            SynchronizePursuitRegionVersion(enemy);
        }
    }

    private void SynchronizePursuitRegionVersion(VillagerController enemy)
    {
        if (!hasPlayerPursuitRegion || PlayerTarget == null || enemy == null || enemy.IsDead || enemy.IsQTEControlled || !enemy.IsCombatEngaged)
        {
            return;
        }

        enemy.ReceivePursuitRegionChange(pursuitRegionVersion, PlayerTarget.transform.position);
    }

    /// <summary>
    /// 战术包围是围绕里昂当前活动区域的局部站位，不是跨门导航目标。
    /// 两点之间若必须通过一扇有限门洞，则候选点属于另一房间，必须
    /// 排除；敌人跨房间的追击由敌人控制器的门洞阶段单独负责。
    /// </summary>
    private bool IsFormationSlotOnPlayerSide(Vector3 playerPosition, Vector3 candidate)
    {
        bool hasAuthoritativePlayerRegion = TryGetCurrentPlayerPursuitRegion(out int /* 玩家区域。 */ playerRegion) && PlayerTarget != null && HorizontalDistance(PlayerTarget.transform.position, playerPosition) <= 0.1f;
        if (!hasAuthoritativePlayerRegion && !PursuitNavigationTopology.TryGetRegion(playerPosition, out playerRegion))
        {
            return !DoorController.TryFindPassageTowardDestination(playerPosition, candidate, out _);
        }

        if (PursuitNavigationTopology.TryGetRegion(candidate, out int /* 候选区域。 */ candidateRegion))
        {
            return playerRegion == candidateRegion;
        }

        return !DoorController.TryFindPassageTowardDestination(playerPosition, candidate, out _);
    }

    private static float HorizontalDistance(Vector3 first, Vector3 second)
    {
        first.y = 0f;
        second.y = 0f;
        return Vector3.Distance(first, second);
    }

    /// <summary>清理已结束、失效或被打断的战斗占用。</summary>
    private void ValidateCombatReservations()
    {
        ValidateAttackHandles();
        // 交接留出短暂窗口，超过窗口仍未启动会话的孤立许可必须释放。
        if (!IsReservationCandidateValid(qteReservedEnemy))
        {
            qteReservedEnemy = null;
        }
        else if (Time.time > qteReservationAcquiredAt + 0.25f)
        {
            VillagerQTEParticipant participant = qteReservedEnemy.ArchitectureReadQteParticipant;
            IEnemyTacticalCombatView tacticalView = qteReservedEnemy.TacticalCombatView;
            bool hasGrabWindup = tacticalView != null && tacticalView.HasGrabWindup;
            bool hasSession = participant != null && participant.ActiveSessionId != 0;
            if (!hasGrabWindup && !hasSession)
            {
                qteReservedEnemy = null;
            }
        }

        HasPendingQTERequest();
    }

    /// <summary>记录本轮快速反应事件候选及等待截止时间。</summary>
    private void RegisterPendingQTERequest(VillagerController enemy, QTEKind kind)
    {
        if (!IsQTERequestEligible(enemy, kind))
        {
            return;
        }

        bool hasPendingRequest = HasPendingQTERequest();
        if (hasPendingRequest && pendingQTEEnemy == enemy && pendingQTEKind == kind)
        {
            return;
        }

        if (!hasPendingRequest && Time.time < nextQTEPriorityAllowedTime)
        {
            return;
        }

        if (hasPendingRequest && GetQTERequestPriority(kind) <= GetQTERequestPriority(pendingQTEKind))
        {
            return;
        }

        pendingQTEEnemy = enemy;
        pendingQTEKind = kind;
        if (!hasPendingRequest)
        {
            pendingQTEExpiresAt = Time.time + Mathf.Clamp(qtePriorityReservationWindow, 0.1f, 1.25f);
        }
    }

    /// <summary>读取有效的快速反应事件等待请求。</summary>
    private bool HasPendingQTERequest()
    {
        if (pendingQTEEnemy == null)
        {
            return false;
        }

        if (Time.time <= pendingQTEExpiresAt && IsQTERequestEligible(pendingQTEEnemy, pendingQTEKind))
        {
            return true;
        }

        FinishQTEWait();
        return false;
    }

    private bool IsQTERequestEligible(VillagerController enemy, QTEKind kind)
    {
        if (!IsReservationCandidateValid(enemy) || PlayerTarget == null)
        {
            return false;
        }

        bool canEvaluate;
        if (kind == QTEKind.LegBite)
        {
            canEvaluate = enemy.CanEvaluateCrawlCombatAction;
        }
        else
        {
            canEvaluate = enemy.CanEvaluateStandingQTEAction;
        }

        if (!canEvaluate)
        {
            return false;
        }

        VillagerQTEParticipant participant = enemy.ArchitectureReadQteParticipant;
                IPlayerQTEGateway coordinator = PlayerQteCoordinator;
        if (participant == null || coordinator == null || coordinator.IsActive)
        {
            return false;
        }
        IEnemyTacticalCombatView tacticalView = enemy.TacticalCombatView;
        bool nativeGrab = tacticalView != null && tacticalView.HasNativeCombatProfile
            && (kind == QTEKind.FrontGrab || kind == QTEKind.RearBiteNeck);
        if (!nativeGrab && !coordinator.CanStart(kind, participant, out _))
        {
            return false;
        }

        switch (kind)
        {
            case QTEKind.FrontGrab:
                return participant.CanAttemptFrontGrab(PlayerTarget);
            case QTEKind.RearBiteNeck:
                return participant.CanAttemptRearBiteNeck(PlayerTarget);
            case QTEKind.LegBite:
                return participant.CanAttemptLegBite(PlayerTarget);
            case QTEKind.ChainsawExecution:
                return participant.CanAttemptChainsawExecution(PlayerTarget);
            default:
                return false;
        }
    }

    private void ClearPendingQTERequest()
    {
        pendingQTEEnemy = null;
        pendingQTEKind = QTEKind.FrontGrab;
        pendingQTEExpiresAt = 0f;
    }

    private static int GetQTERequestPriority(QTEKind kind)
    {
        if (kind == QTEKind.ChainsawExecution)
        {
            return 3;
        }

        if (kind == QTEKind.RearBiteNeck)
        {
            return 2;
        }

        return 1;
    }

    private bool HasConcurrentAttackDirectionSpace(VillagerController requester)
    {
        return EnsureAttackReservation().HasConcurrentAttackDirectionSpace(requester);
    }

    private VillagerController GetFirstReservedAttacker()
    {
        if (qteReservedEnemy != null)
        {
            return qteReservedEnemy;
        }

        return EnsureAttackReservation().GetFirstAttacker();
    }

    private bool IsReservationCandidateValid(VillagerController enemy)
    {
        return IsEnemyUsable(enemy) && CanEngage(enemy) && enemy.IsCombatEngaged;
    }

    private static bool IsEnemyUsable(VillagerController enemy)
    {
        return enemy != null && enemy.isActiveAndEnabled && enemy.gameObject.activeInHierarchy && enemy.IsActive && !enemy.IsDead;
    }

    private struct CombatSlotAssignment
    {
        public Vector3 playerAnchor;
        public Vector3 destination;
        public int slotIndex;
        public bool isFlankStaging;
    }

    private struct PursuitTargetAssignment
    {
        public Vector3 playerAnchor;
        public Vector3 destination;
        public float expiresAt;
    }

    void OnDrawGizmosSelected()
    {
        if (showVillageEntranceTriggerGizmo && enterVillageTrigger != null &&
            enterVillageTrigger.TryGetComponent(out BoxCollider trigger))
        {
            Gizmos.color = new Color(1f, 0.75f, 0.15f, 0.75f);
            if (IsCombatUnlocked)
            {
                Gizmos.color = new Color(0.2f, 1f, 0.35f, 0.75f);
            }

            Matrix4x4 previousMatrix = Gizmos.matrix;
            Gizmos.matrix = trigger.transform.localToWorldMatrix;
            Gizmos.DrawWireCube(trigger.center, trigger.size);
            Gizmos.matrix = previousMatrix;
        }

        Transform playerTransform;
        if (PlayerTarget != null)
        {
            playerTransform = PlayerTarget.transform;
        }
        else
        {
            global::LeonController receiverValue35 = FindFirstObjectByType<LeonController>();
            if (!global::System.Object.ReferenceEquals(receiverValue35, null))
            {
                playerTransform = receiverValue35.transform;
            }
            else
            {
                playerTransform = default;
            }
        }

        if (playerTransform == null)
        {
            return;
        }

        DrawSurroundSlots(playerTransform.position, surroundDistance, Color.cyan);
        foreach (VillagerController attacker in EnsureAttackReservation().ActiveAttackers)
        {
            if (attacker == null)
            {
                continue;
            }

            Gizmos.color = Color.red;
            Gizmos.DrawLine(attacker.transform.position, playerTransform.position);
        }

        if (qteReservedEnemy != null)
        {
            Gizmos.color = Color.magenta;
            Gizmos.DrawLine(qteReservedEnemy.transform.position, playerTransform.position);
        }
    }

    private void DrawSurroundSlots(Vector3 center, float radius, Color color)
    {
        int slotCount = Mathf.Max(4, surroundSlotCount);
        Gizmos.color = color;
        for (int index = 0; index < slotCount; index++)
        {
            float angle = 360f * index / slotCount;
            Vector3 point = center + Quaternion.Euler(0f, angle, 0f) * Vector3.forward * radius;
            Gizmos.DrawWireSphere(point, 0.12f);
        }
    }
}
