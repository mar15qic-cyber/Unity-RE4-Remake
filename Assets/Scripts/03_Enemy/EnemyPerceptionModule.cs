using System;
using System.Collections;
using System.Collections.Generic;
using BehaviorDesigner.Runtime;
using Pathfinding;
using UnityEngine;

/// <summary>敌人感知模块：负责视觉扇区、听觉警觉度累积与目标持续追踪状态更新。</summary>
[DisallowMultipleComponent]
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "敌人感知模块")]
public sealed class EnemyPerceptionModule : MonoBehaviour
{
    [Header("角色组装引用")]
    [UnityEngine.Serialization.FormerlySerializedAs("宿主")]
    [UnityEngine.InspectorName("宿主")]
    public VillagerController host;
    private EnemyPerceptionModule PerceptionModule => host.perceptionModule;
    private EnemyActionCoordinator ActionCoordinator => host.actionCoordinator;
    private EnemyAnimationAdapter AnimationPresenter => host.animationPresenter;

    private float awareness;
    internal float ReadAwareness => awareness;

    private bool fullyAwareOfPlayer;
    internal bool ReadFullyAwareOfPlayer => fullyAwareOfPlayer;

    private bool combatEngaged;
    internal bool ReadCombatEngaged => combatEngaged;

    /// <summary>当前敌人本人是否已经真正发现过玩家（目击、近距正面惊动、受击或发起进攻），用于与全村集结信号解耦以对齐 RE4R 潜行暗杀资格。</summary>
    private bool hasPersonallyDetectedPlayer;
    /// <summary>只读访问当前敌人本人是否已经真正发现过玩家。</summary>
    internal bool ReadHasPersonallyDetectedPlayer
    {
        get
        {
            return hasPersonallyDetectedPlayer;
        }
    }

    /// <summary>标记当前敌人本人已经真实发现玩家。</summary>
    internal void MarkPersonallyDetectedPlayer()
    {
        hasPersonallyDetectedPlayer = true;
    }

    private float outsideDisengageSince = float.NegativeInfinity;
    internal float ReadOutsideDisengageSince => outsideDisengageSince;

    private bool playerVisible;
    internal bool ReadPlayerVisible => playerVisible;

    private float lastSeenTime = float.NegativeInfinity;
    internal float ReadLastSeenTime => lastSeenTime;

    private Vector3 lastKnownPlayerPosition;
    /// <summary>读取上一次已知玩家位置。</summary>
    internal Vector3 ReadLastKnownPlayerPosition => lastKnownPlayerPosition;

    private bool hasInvestigationTarget;
    internal bool ReadHasInvestigationTarget => hasInvestigationTarget;

    private bool investigationSearching;
    internal bool ReadInvestigationSearching => investigationSearching;

    private float investigationSearchEndTime;
    internal float ReadInvestigationSearchEndTime => investigationSearchEndTime;

    private float nextInvestigationTurnTime;
    /// <summary>读取下一次调查转向时间。</summary>
    internal float ReadNextInvestigationTurnTime => nextInvestigationTurnTime;

    private Vector3 investigationLookTarget;
    internal Vector3 ReadInvestigationLookTarget => investigationLookTarget;

    private bool villageVisualSuspicious;
    internal bool ReadVillageVisualSuspicious
    {
        get
        {
            return villageVisualSuspicious;
        }
    }

    private bool villageHadHighSuspicion;
    private Vector3 villageSuspicionTarget;
    internal Vector3 ReadVillageSuspicionTarget
    {
        get
        {
            return villageSuspicionTarget;
        }
    }

    private float villageInvestigationDeadline;
    private float activeInvestigationSearchDuration;

    private int visibilityEvaluationFrame = -1;
    internal int ReadVisibilityEvaluationFrame => visibilityEvaluationFrame;
    private EnemyMovementMode CurrentMovementMode => host.ArchitectureReadCurrentMovementMode;
    private VillagerState CurrentState => host.ArchitectureReadCurrentState;
    private bool IsActive => host.IsActive;
    private bool IsDead => host.IsDead;
    private bool IsQTEControlled => host.IsQTEControlled;
    private bool IsVillageEntranceCombatLocked => host.ArchitectureReadIsVillageEntranceCombatLocked;
    private LeonController Player => host.Player;
    private float PlayerDistance => host.PlayerDistance;
    private PathAgent agent => host.ArchitectureReadAgent;
    private float alertTurnSpeed => host.alertTurnSpeed;
    private float awarenessDecayDuration => host.awarenessDecayDuration;
    private float closeAwarenessRange => host.closeAwarenessRange;
    private float gunshotAwareness => host.gunshotAwareness;
    private float investigationArrivalDistance => host.investigationArrivalDistance;
    private float investigationSearchDuration => host.investigationSearchDuration;
    private float sightAngle => host.sightAngle;
    private float sightRange => host.sightRange;

    private void BeginChase(bool notifyCombatEngaged = true)
    {
        ActionCoordinator.BeginChase(notifyCombatEngaged);
    }

    private void FacePosition(Vector3 targetPosition, float turnSpeed)
    {
        host.ArchitectureInvokeFacePosition(targetPosition, turnSpeed);
    }

    private void PlayVoice(ZombieVoiceType voiceType)
    {
        AnimationPresenter.PlayVoice(voiceType);
    }

    private bool RefreshChaseDestination()
    {
        return host.ArchitectureInvokeRefreshChaseDestination();
    }

    private void SetMovementMode(EnemyMovementMode movementMode, [System.Runtime.CompilerServices.CallerMemberName] string source = "", [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        host.ArchitectureInvokeSetMovementMode(movementMode, source, line);
    }

    private void StopAndClearMovement()
    {
        host.ArchitectureInvokeStopAndClearMovement();
    }

    internal bool CanSeePlayer() => playerVisible;
    internal void SampleLineOfSight()
    {
        if (visibilityEvaluationFrame == Time.frameCount)
        {
            return;
        }

        visibilityEvaluationFrame = Time.frameCount;
        if (IsVillageEntranceCombatLocked)
        {
            playerVisible = false;
            EnemyAIManager manager = EnemyAIManager.Instance;
            if (manager != null && manager.AwaitsVillageDiscovery && IsActive && !IsDead && !IsQTEControlled)
            {
                SampleVillageDiscovery(manager);
            }

            return;
        }

        playerVisible = EvaluatePlayerVisibility();
        return;
    }

    private void SampleVillageDiscovery(EnemyAIManager manager)
    {
        SampleVillageDiscoveryStep(manager, Time.deltaTime);
    }

    internal void SampleVillageDiscoveryStep(EnemyAIManager manager, float deltaTime)
    {
        LeonController player = Player;
        if (player == null || !manager.CanObserveVillagePlayer)
        {
            awareness = 0f;
            villageVisualSuspicious = false;
            villageHadHighSuspicion = false;
            return;
        }

        float range = 12.5f;
        if (player.IsCrouching)
        {
            range = 7.0f;
        }

        if (!HasClearLineToPlayer(true, range, 48f))
        {
            villageVisualSuspicious = false;
            if (villageHadHighSuspicion)
            {
                villageHadHighSuspicion = false;
                if (!hasInvestigationTarget && manager.TryClaimVillageInvestigation(host))
                {
                    NoticeVillageSound(villageSuspicionTarget, 2.5f);
                }
            }

            awareness = Mathf.MoveTowards(awareness, 0f, deltaTime / 1.2f);
            return;
        }

        float confirmation;
        if (PlayerDistance <= 2.5f)
        {
            confirmation = 0.35f;
        }
        else if (PlayerDistance <= 7.0f)
        {
            if (player.IsCrouching)
            {
                confirmation = 1.55f;
            }
            else
            {
                confirmation = 1.05f;
            }
        }
        else
        {
            confirmation = 1.65f;
        }

        awareness = Mathf.MoveTowards(awareness, 1f, deltaTime / confirmation);
        villageSuspicionTarget = player.transform.position;
        if (awareness >= 0.40f)
        {
            villageVisualSuspicious = true;
        }

        if (awareness >= 0.55f)
        {
            villageHadHighSuspicion = true;
        }

        if (awareness >= 1f)
        {
            villageVisualSuspicious = false;
            villageHadHighSuspicion = false;
            manager.ReleaseVillageInvestigation(host);
            hasPersonallyDetectedPlayer = true;
            manager.DiscoverVillageCombat(host);
            playerVisible = manager.IsCombatUnlocked;
            if (playerVisible)
            {
                PlayVoice(ZombieVoiceType.Detection);
            }
        }
    }

    internal bool HasVillageFootstepTarget => hasInvestigationTarget && !fullyAwareOfPlayer;

    internal void NoticeVillageFootstep(Vector3 position)
    {
        NoticeVillageSound(position);
    }

    internal void NoticeVillageSound(Vector3 position, float searchDurationOverride = -1f)
    {
        if (hasInvestigationTarget && !investigationSearching && (lastKnownPlayerPosition - position).sqrMagnitude < 0.36f)
        {
            return;
        }

        lastKnownPlayerPosition = position;
        hasInvestigationTarget = true;
        investigationSearching = false;
        investigationSearchEndTime = 0f;
        villageInvestigationDeadline = Time.time + 8f;
        if (searchDurationOverride > 0f)
        {
            activeInvestigationSearchDuration = searchDurationOverride;
        }
        else
        {
            activeInvestigationSearchDuration = investigationSearchDuration;
        }
    }

    internal void UpdateVillageSuspicionFacing()
    {
        FacePosition(villageSuspicionTarget, alertTurnSpeed);
    }

    internal bool EvaluatePlayerVisibility()
    {
        LeonController player = Player;
        if (player == null)
        {
            return false;
        }

        if (PlayerDistance <= closeAwarenessRange && HasClearLineToPlayer(false, closeAwarenessRange))
        {
            return true;
        }

        return HasClearLineToPlayer(true, sightRange);
    }

    internal bool HasClearLineToPlayer(bool requireSightAngle, float maximumDistance, float halfAngle = -1f)
    {
        LeonController player = Player;
        if (player == null)
        {
            return false;
        }

        Vector3 origin = transform.position + Vector3.up * 1.4f;
        // target（目标）：使用位置：EnemyPerceptionModule.HasClearLineToPlayer(bool, float)。
        float targetHeight = 1f;
        if (halfAngle >= 0f && player.IsCrouching)
        {
            targetHeight = .68f;
        }
        Vector3 target = player.transform.position + Vector3.up * targetHeight;
        if (halfAngle < 0f)
        {
            halfAngle = sightAngle * .5f;
        }
        Vector3 direction = target - origin;
        float distance = direction.magnitude;
        if (distance > maximumDistance || distance <= 0.001f)
        {
            return false;
        }

        Vector3 horizontalDirection = direction;
        horizontalDirection.y = 0f;
        if (requireSightAngle && horizontalDirection.sqrMagnitude > 0.001f && Vector3.Angle(transform.forward, horizontalDirection) > halfAngle)
        {
            return false;
        }

        RaycastHit[] hits = sightQueries.Raycast(origin, direction.normalized, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore, out int /* 命中数量。 */ hitCount);
        if (hitCount == 0)
        {
            return false;
        }

        float nearestPlayerHit = float.MaxValue;
        float nearestBlockerHit = float.MaxValue;
        for (int hitIndex = 0; hitIndex < hitCount; hitIndex++)
        {
            RaycastHit hit = hits[hitIndex];
            Collider hitCollider = hit.collider;
            if (hitCollider == null)
            {
                continue;
            }

            if (hitCollider.transform == transform || hitCollider.transform.IsChildOf(transform))
            {
                continue;
            }

            // 同伴不应遮挡敌人对里昂的近距离感知。若把它们当作实体
            // 墙面，攻击名额被其他敌人占用时，等待者会在“看不见目标”
            // 与“继续追击”之间来回切换，并和局部避让叠加成绕圈。
            if (hitCollider.GetComponentInParent<VillagerController>() != null)
            {
                continue;
            }

            if (hitCollider.GetComponentInParent<LeonController>() != null)
            {
                nearestPlayerHit = Mathf.Min(nearestPlayerHit, hit.distance);
                continue;
            }

            nearestBlockerHit = Mathf.Min(nearestBlockerHit, hit.distance);
        }

        return nearestPlayerHit < float.MaxValue && nearestPlayerHit <= nearestBlockerHit + 0.02f;
    }

    internal void ClearCombatEngagement(bool preserveInvestigation)
    {
        combatEngaged = false;
        fullyAwareOfPlayer = false;
        hasPersonallyDetectedPlayer = false;
        outsideDisengageSince = float.NegativeInfinity;
        ActionCoordinator.ExitCombatOccupancy();
        global::EnemyAIManager receiverValue1 = EnemyAIManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue1, null))
        {
            receiverValue1.ReleaseCombatReservation(host);
        }

        if (preserveInvestigation && Player != null)
        {
            awareness = Mathf.Max(awareness, gunshotAwareness);
            hasInvestigationTarget = true;
            investigationSearching = false;
            investigationSearchEndTime = 0f;
            return;
        }

        awareness = 0f;
        hasInvestigationTarget = false;
        investigationSearching = false;
        investigationSearchEndTime = 0f;
        villageVisualSuspicious = false;
        villageHadHighSuspicion = false;
        villageSuspicionTarget = Vector3.zero;
        villageInvestigationDeadline = 0f;
        activeInvestigationSearchDuration = 0f;
        if (EnemyAIManager.HasInstance)
        {
            EnemyAIManager.Instance.ReleaseVillageInvestigation(host);
        }
    }

    internal void UpdateAwareness()
    {
        if (IsVillageEntranceCombatLocked)
        {
            fullyAwareOfPlayer = false;
            combatEngaged = false;
            outsideDisengageSince = float.NegativeInfinity;
            playerVisible = false;
            return;
        }

        LeonController player = Player;
        if (player == null)
        {
            awareness = 0f;
            fullyAwareOfPlayer = false;
            combatEngaged = false;
            outsideDisengageSince = float.NegativeInfinity;
            playerVisible = false;
            hasInvestigationTarget = false;
            return;
        }

        bool visible = CanSeePlayer();
        if (visible)
        {
            hasPersonallyDetectedPlayer = true;
        }

        if (combatEngaged)
        {
            awareness = 1f;
            fullyAwareOfPlayer = true;
            outsideDisengageSince = float.NegativeInfinity;
            if (visible)
            {
                lastKnownPlayerPosition = player.transform.position;
                lastSeenTime = Time.time;
            }

            return;
        }

        EnemyAIManager manager = EnemyAIManager.Instance;
        if (manager != null && manager.CanEngage(host))
        {
            ReceiveVillagePursuitOrder(player.transform.position);
            return;
        }

        // 视觉只服务于近战视线和最后可见位置，不再决定是否进入追击。
        // 未收到入村追击命令时始终保持非战斗状态。
        fullyAwareOfPlayer = false;
        awareness = Mathf.MoveTowards(awareness, 0f, Time.deltaTime / awarenessDecayDuration);
    }

    /// <summary>提交受击或枪声引发的接战，并更新玩家位置记忆。</summary>
    internal void BecomeFullyAwareOfPlayer(bool directDamage = false)
    {
        if (directDamage || CanSeePlayer())
        {
            hasPersonallyDetectedPlayer = true;
        }

        EnemyAIManager manager = EnemyAIManager.Instance;
        if (IsVillageEntranceCombatLocked)
        {
            if (directDamage && manager != null && manager.AwaitsVillageDiscovery && !IsDead && !IsQTEControlled)
            {
                awareness = 1f;
                hasPersonallyDetectedPlayer = true;
                villageVisualSuspicious = false;
                villageHadHighSuspicion = false;
                manager.ReleaseVillageInvestigation(host);
                manager.DiscoverVillageCombat(host);
                if (manager.IsCombatUnlocked)
                {
                    PlayVoice(ZombieVoiceType.Detection);
                }
            }
            else
            {
                return;
            }
        }

        if (manager != null)
        {
            if (directDamage)
            {
                manager.ReleaseEngagementOnHit(host);
            }

            if (!manager.CanEngage(host))
            {
                return;
            }
        }

        LeonController player = Player;
        if (player == null)
        {
            return;
        }

        awareness = 1f;
        fullyAwareOfPlayer = true;
        combatEngaged = true;
        outsideDisengageSince = float.NegativeInfinity;
        lastSeenTime = Time.time;
        lastKnownPlayerPosition = player.transform.position;
        hasInvestigationTarget = true;
        global::EnemyAIManager receiverValue2 = EnemyAIManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue2, null))
        {
            receiverValue2.NotifyCombatEngaged(host);
        }

    }

    internal void ReceiveSharedCombatAlert(Vector3 playerPosition)
    {
        // 已经进入持续追击的敌人不应被门声或移动声重新启动追击状态。
        // 路线刷新只由玩家区域版本负责；环境警报仅用于唤醒尚未参战者。
        if (combatEngaged && fullyAwareOfPlayer)
        {
            lastKnownPlayerPosition = playerPosition;
            lastSeenTime = Time.time;
            return;
        }

        ReceiveVillagePursuitOrder(playerPosition);
    }

    internal void ReceiveVillagePursuitOrder(Vector3 playerPosition)
    {
        // 停用后的警报只能丢弃，不能绕过动作审批重新登记路径与门队列。
        if (!isActiveAndEnabled || host == null || !host.isActiveAndEnabled || ActionCoordinator == null || !ActionCoordinator.CanReceiveRequest || IsVillageEntranceCombatLocked || IsDead || IsQTEControlled)
        {
            return;
        }

        EnemyAIManager manager = EnemyAIManager.Instance;
        if (manager != null && !manager.CanEngage(host))
        {
            return;
        }

        awareness = 1f;
        fullyAwareOfPlayer = true;
        combatEngaged = true;
        outsideDisengageSince = float.NegativeInfinity;
        lastSeenTime = Time.time;
        lastKnownPlayerPosition = playerPosition;
        hasInvestigationTarget = true;
        investigationSearching = false;
        investigationSearchEndTime = 0f;
        // 入村警报是强制追击指令，而不是单纯的意识标记。此前已停在
        // 占位、巡逻收尾或取消路径状态的敌人会保留旧移动模式，直到玩家
        // 再次移动才被行为树重新激活，造成局部敌人原地等待。
        if (CurrentState == VillagerState.Attack || CurrentState == VillagerState.CrawlAttack || CurrentState == VillagerState.Staggered || CurrentState == VillagerState.StandUp)
        {
            return;
        }

        ActionCoordinator.ExitCombatOccupancy();
        bool requiresChaseActivation = CurrentState != VillagerState.Chase || CurrentMovementMode != EnemyMovementMode.StandingPathRootMotion;
        if (requiresChaseActivation)
        {
            BeginChase(false);
        }

        if (agent == null || !agent.enabled)
        {
            return;
        }

        agent.isStopped = false;
        bool requiresPathActivation = requiresChaseActivation || !agent.HasDestination || agent.CurrentPathState == PathAgentState.Cancelled || agent.CurrentPathState == PathAgentState.Failed;
        if (!requiresPathActivation)
        {
            return;
        }

        agent.InvalidatePursuitResolutionCache();
        if (!RefreshChaseDestination())
        {
            agent.ForceRepath();
        }
    }

    internal void ReceiveGunshot(Vector3 position)
    {
        if (IsVillageEntranceCombatLocked || IsDead || !IsActive || Player == null)
        {
            return;
        }

        lastKnownPlayerPosition = position;
        if (PlayerDistance <= closeAwarenessRange && HasClearLineToPlayer(false, closeAwarenessRange))
        {
            hasPersonallyDetectedPlayer = true;
        }
        BecomeFullyAwareOfPlayer();
    }

    internal bool UpdateInvestigation()
    {
        if (IsDead || fullyAwareOfPlayer || !hasInvestigationTarget)
        {
            if (EnemyAIManager.HasInstance)
            {
                EnemyAIManager.Instance.ReleaseVillageInvestigation(host);
            }

            return true;
        }

        Vector3 horizontalOffset = lastKnownPlayerPosition - transform.position;
        horizontalOffset.y = 0f;
        bool pathFailed = !investigationSearching && agent != null && agent.CurrentPathState == PathAgentState.Failed;
        bool walkTimedOut = !investigationSearching && villageInvestigationDeadline > 0f && Time.time >= villageInvestigationDeadline;
        if (pathFailed || walkTimedOut)
        {
            horizontalOffset = Vector3.zero;
        }

        if (!investigationSearching && horizontalOffset.magnitude > investigationArrivalDistance)
        {
            SetMovementMode(EnemyMovementMode.StandingPathRootMotion);
            if (agent != null)
            {
                agent.isStopped = false;
                agent.SetDestination(lastKnownPlayerPosition);
            }

            return false;
        }

        if (!investigationSearching)
        {
            investigationSearching = true;
            float duration;
            if (activeInvestigationSearchDuration > 0f)
            {
                duration = activeInvestigationSearchDuration;
            }
            else
            {
                duration = investigationSearchDuration;
            }

            investigationSearchEndTime = Time.time + duration;
            nextInvestigationTurnTime = Time.time;
            StopAndClearMovement();
            SetMovementMode(EnemyMovementMode.FullyStopped);
        }

        if (Time.time >= nextInvestigationTurnTime)
        {
            nextInvestigationTurnTime = Time.time + 0.75f;
            float angle = UnityEngine.Random.Range(-120f, 120f);
            investigationLookTarget = transform.position + Quaternion.Euler(0f, angle, 0f) * transform.forward * 3f;
        }

        UpdateAlertFacing();
        if (Time.time < investigationSearchEndTime)
        {
            return false;
        }

        investigationSearching = false;
        hasInvestigationTarget = false;
        awareness = 0f;
        activeInvestigationSearchDuration = 0f;
        villageInvestigationDeadline = 0f;
        if (EnemyAIManager.HasInstance)
        {
            EnemyAIManager.Instance.ReleaseVillageInvestigation(host);
        }

        return true;
    }

    internal void UpdateAlertFacing()
    {
        if (investigationSearching)
        {
            FacePosition(investigationLookTarget, alertTurnSpeed);
        }
        else
        {
            FacePosition(lastKnownPlayerPosition, alertTurnSpeed);
        }
    }

    private readonly HitQueryBuffer sightQueries = new HitQueryBuffer();
    internal void ConfirmChaseAlert()
    {
        combatEngaged = true;
        fullyAwareOfPlayer = true;
        awareness = 1f;
        outsideDisengageSince = float.NegativeInfinity;
    }

    internal void EndInvestigateWaiting()
    {
        investigationSearching = false;
        investigationSearchEndTime = 0f;
    }

    internal void UpdateRegionMemory(Vector3 position)
    {
        if (IsVillageEntranceCombatLocked || !combatEngaged)
        {
            return;
        }

        lastKnownPlayerPosition = position;
        hasInvestigationTarget = true;
    }

    /// <summary>供对象池归还与复用时重置感知与调查状态。</summary>
    internal void ResetForPool()
    {
        awareness = 0f;
        fullyAwareOfPlayer = false;
        combatEngaged = false;
        hasPersonallyDetectedPlayer = false;
        outsideDisengageSince = float.NegativeInfinity;
        playerVisible = false;
        lastSeenTime = float.NegativeInfinity;
        lastKnownPlayerPosition = Vector3.zero;
        hasInvestigationTarget = false;
        investigationSearching = false;
        investigationSearchEndTime = 0f;
        nextInvestigationTurnTime = 0f;
        investigationLookTarget = Vector3.zero;
        villageVisualSuspicious = false;
        villageHadHighSuspicion = false;
        villageSuspicionTarget = Vector3.zero;
        villageInvestigationDeadline = 0f;
        activeInvestigationSearchDuration = 0f;
        visibilityEvaluationFrame = -1;
        if (EnemyAIManager.HasInstance)
        {
            EnemyAIManager.Instance.ReleaseVillageInvestigation(host);
        }
    }
}
