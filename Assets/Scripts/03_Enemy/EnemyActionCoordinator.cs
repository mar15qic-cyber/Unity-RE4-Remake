using GameArchitecture;
using System;
using System.Collections;
using System.Collections.Generic;
using BehaviorDesigner.Runtime;
using Pathfinding;
using UnityEngine;

/// <summary>
/// 单个敌人的动作协调与状态生命周期仲裁器。
/// 接收行为树意图后校验冲突、冷却与攻击名额，签发动作句柄并在结束或受击打断时统一释放关联授权。
/// </summary>
[DisallowMultipleComponent]
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "敌人动作协调器")]
public sealed partial class EnemyActionCoordinator : MonoBehaviour
{
    [Header("角色组装引用")]
    [UnityEngine.Serialization.FormerlySerializedAs("宿主")]
    [UnityEngine.InspectorName("宿主")]
    public VillagerController host;
    private EnemyCombatModule CombatModule => host.combatModule;
    private EnemyPerceptionModule PerceptionModule => host.perceptionModule;
    private EnemyActionCoordinator ActionCoordinator => host.actionCoordinator;
    private EnemyAnimationAdapter AnimationPresenter => host.animationPresenter;

    private VillagerState currentAction = VillagerState.Idle;
    internal VillagerState ReadObservableState => currentAction;

    private bool combatHoldActive;
    internal bool ReadCombatHoldActive => combatHoldActive;

    private float chaseStartedTime;
    internal float ReadChaseStartedTime => chaseStartedTime;

    private Vector3 patrolCenter;
    internal Vector3 ReadPatrolCenter => patrolCenter;

    private Vector3 patrolTarget;
    internal Vector3 ReadPatrolTarget => patrolTarget;

    private bool hasPatrolTarget;
    internal bool ReadHasPatrolTarget => hasPatrolTarget;

    private bool hasVillagePatrolPost;
    private ChapterWaveConfiguration.VillagePatrolRole villagePatrolRole;
    private Vector3 villageGuardPosition;
    private float villageGuardYaw;
    private Vector3[] villageRouteWaypoints;
    private int villageRouteIndex;
    private int villageRouteDirection = 1;
    private float villageDwellMin = 2f;
    private float villageDwellMax = 4f;
    private float villageLookSweepAngle = 35f;
    private bool villageStationHoldPending;

    internal bool HasVillagePatrolPost => hasVillagePatrolPost;
    internal bool ReadVillageStationHoldPending => villageStationHoldPending;

    private bool hasDroppedLoot;
    /// <summary>读取是否具有已掉落战利品。</summary>
    internal bool ReadHasDroppedLoot => hasDroppedLoot;

    private bool deathExecuteHasBegin;
    /// <summary>读取死亡执行是否具有开始。</summary>
    internal bool ReadDeathExecuteHasBegin => deathExecuteHasBegin;
    private bool CanLogMovementDiagnostic => host.ArchitectureReadCanLogMovementDiagnostic;
    private EnemyMovementMode CurrentMovementMode => host.ArchitectureReadCurrentMovementMode;
    private VillagerState CurrentState => host.ArchitectureReadCurrentState;
    private static int HashATK => VillagerController.ArchitectureReadHashATK;
    private static int HashHIT => VillagerController.ArchitectureReadHashHIT;
    private static int HashIdleBlend => VillagerController.ArchitectureReadHashIdleBlend;
    private static int HashSearchMode => VillagerController.ArchitectureReadHashSearchMode;
    private static int HashTurnDir => VillagerController.ArchitectureReadHashTurnDir;
    private bool IsDead => host.IsDead;
    private bool IsVillageEntranceCombatLocked => host.ArchitectureReadIsVillageEntranceCombatLocked;
    private LeonController Player => host.Player;
    private PathAgent agent => host.ArchitectureReadAgent;
    private float alertTurnSpeed => host.alertTurnSpeed;
    private Animator anim => host.ArchitectureReadAnim;
    private ChainsawManAnimationBridge chainsawBridge => host.ArchitectureReadChainsawBridge;
    private float chaseStartMoveSpeed => host.chaseStartMoveSpeed;
    private EnemyColliderController colliderCtrl => host.ArchitectureReadColliderCtrl;
    private EnemyContext ctx => host.ArchitectureReadCtx;
    private float deadChainsawDangerDuration => host.deadChainsawDangerDuration;
    private MissionEnemyType missionEnemyType => host.missionEnemyType;
    private float patrolSpeed => host.patrolSpeed;
    private VillagerQTEParticipant qteParticipant => host.ArchitectureReadQteParticipant;
    private EnemyWindowTraversal specialTraversal => host.ArchitectureReadSpecialTraversal;
    private float stationaryPatrolTurnSpeed => host.stationaryPatrolTurnSpeed;
    private CharacterHealthModule HealthModule => host.healthModule;

    private void ApplyDeathAnimatorParameters()
    {
        AnimationPresenter.ApplyDeathAnimatorParameters();
    }

    private string BuildCombatTimelineSnapshot()
    {
        return host.ArchitectureInvokeBuildCombatTimelineSnapshot();
    }

    private void ClearCombatEngagement(bool preserveInvestigation)
    {
        PerceptionModule.ClearCombatEngagement(preserveInvestigation);
    }

    private void DiagLog(string tag, string msg)
    {
        host.ArchitectureInvokeDiagLog(tag, msg);
    }

    private void FacePosition(Vector3 targetPosition, float turnSpeed)
    {
        host.ArchitectureInvokeFacePosition(targetPosition, turnSpeed);
    }

    private static int GetPatrolTurnDirection(float signedTurnAngle)
    {
        return VillagerController.ArchitectureInvokeGetPatrolTurnDirection(signedTurnAngle);
    }

    private void PlayVoice(ZombieVoiceType voiceType)
    {
        AnimationPresenter.PlayVoice(voiceType);
    }

    private void SetMovementMode(EnemyMovementMode movementMode, [System.Runtime.CompilerServices.CallerMemberName] string source = "", [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        host.ArchitectureInvokeSetMovementMode(movementMode, source, line);
    }

    private void SnapToGround()
    {
        host.ArchitectureInvokeSnapToGround();
    }

    private void SnapToGround(float probeHeight, float probeDistance, bool allowLargeDrop)
    {
        host.ArchitectureInvokeSnapToGround(probeHeight, probeDistance, allowLargeDrop);
    }

    private void StopAndClearMovement()
    {
        host.ArchitectureInvokeStopAndClearMovement();
    }

    private void StopPathMovementWithAnimationBlend()
    {
        host.ArchitectureInvokeStopPathMovementWithAnimationBlend();
    }

    internal void SetObservableState(VillagerState state, [System.Runtime.CompilerServices.CallerMemberName] string source = "", [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        if (currentAction == state)
        {
            return;
        }

        if (currentAction == VillagerState.Dead && state != VillagerState.Dead)
        {
            Debug.LogWarning($"[{name}] 拒绝从终态 Dead 恢复到 {state}。当前状态={currentAction}，目标状态={state}。", host);
            return;
        }

        VillagerState previous = currentAction;
        currentAction = state;
        RegisterAction();
        if (EnemyCombatTimeline.IsRecord(host))
        {
            EnemyCombatTimeline.Record(host, "状态切换", CombatDiagnosticFields.Text("原状态", EnemyCombatTimeline.Describe(previous)), CombatDiagnosticFields.Text("新状态", EnemyCombatTimeline.Describe(state)), CombatDiagnosticFields.Text("入口", EnemyCombatTimeline.Describe(source)), CombatDiagnosticFields.Count("调用行号", line));
        }
    }

    internal void BeginChase(bool notifyCombatEngaged = true)
    {
        if (IsDead || IsVillageEntranceCombatLocked)
        {
            return;
        }

        // 追击请求可以在受击过程中到达，须等当前动作交还控制权。
        if (CombatModule.NativeCombatActive || CombatModule.HasUnfinishedStandingHit)
        {
            return;
        }

        if (specialTraversal != null && specialTraversal.IsMovementProtected)
        {
            return;
        }

        if (CurrentState == VillagerState.Chase && CurrentMovementMode == EnemyMovementMode.StandingPathRootMotion && !combatHoldActive)
        {
            return;
        }

        if (CanLogMovementDiagnostic)
        {
            DiagLog("BeginChase", "进入");
        }

        EnemyAIManager manager = EnemyAIManager.Instance;
        PerceptionModule.ConfirmChaseAlert();
        combatHoldActive = false;
        if (notifyCombatEngaged)
        {
            global::EnemyAIManager receiverValue1 = manager;
            if (!global::System.Object.ReferenceEquals(receiverValue1, null))
            {
                receiverValue1.NotifyCombatEngaged(host);
            }
        }

        SetObservableState(VillagerState.Chase);
        SetMovementMode(EnemyMovementMode.StandingPathRootMotion);
        chaseStartedTime = Time.time;
        ctx.TargetMoveSpeed = ctx.ClampStandingMoveParameter(chaseStartMoveSpeed);
        if (agent != null)
        {
            agent.isStopped = false;
        }

        AnimationPresenter.SetBoolean(HashATK, false);
        AnimationPresenter.SetBoolean(HashHIT, false);
        AnimationPresenter.SetBoolean(HashSearchMode, false);
        if (CanLogMovementDiagnostic)
        {
            DiagLog("BeginChase", $"退出: 状态={currentAction}, 移动模式={CurrentMovementMode}, " + $"agent.isStopped={agent != null && agent.isStopped}");
        }
    }

    internal void BeginAlert()
    {
        if (IsDead)
        {
            return;
        }

        if (CanLogMovementDiagnostic)
        {
            DiagLog("BeginAlert", "进入");
        }

        global::EnemyAIManager receiverValue2 = EnemyAIManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue2, null))
        {
            receiverValue2.ReleaseCombatReservation(host);
        }

        combatHoldActive = false;
        SetObservableState(VillagerState.Alert);
        SetMovementMode(EnemyMovementMode.StandingPathRootMotion);
        if (agent != null)
        {
            agent.isStopped = false;
        }

        PerceptionModule.EndInvestigateWaiting();
        if (CanLogMovementDiagnostic)
        {
            DiagLog("BeginAlert", $"退出: 状态={currentAction}, 移动模式={CurrentMovementMode}");
        }
    }

    internal void BeginCombatHold()
    {
        if (IsDead || CombatModule.NativeCombatActive || CombatModule.HasUnfinishedStandingHit)
        {
            return;
        }

        if (combatHoldActive && CurrentMovementMode == EnemyMovementMode.FullyStopped)
        {
            return;
        }

        if (CanLogMovementDiagnostic)
        {
            DiagLog("BeginCombatHold", "进入");
        }

        global::EnemyAIManager receiverValue3 = EnemyAIManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue3, null))
        {
            receiverValue3.ReleaseCombatReservation(host);
        }

        combatHoldActive = true;
        SetObservableState(VillagerState.Alert);
        SetMovementMode(EnemyMovementMode.FullyStopped);
        StopPathMovementWithAnimationBlend();
        AnimationPresenter.SetBoolean(HashSearchMode, false);
    }

    internal void UpdateCombatFacing()
    {
        if (host.HasSiegeBreachOrder)
        {
            FacePosition(host.door03TraversalRoute.DoorGate, alertTurnSpeed * 1.5f);
            return;
        }
        if (Player != null)
        {
            FacePosition(Player.transform.position, alertTurnSpeed * 1.5f);
        }
    }

    internal void BeginPatrol()
    {
        if (IsDead)
        {
            return;
        }

        global::HouseThreeRegionNavigation receiverValue4 = HouseThreeRegionNavigation.Current;
        if (!global::System.Object.ReferenceEquals(receiverValue4, null))
        {
            receiverValue4.ReleaseCharacter(host);
        }

        global::EnemyAIManager receiverValue5 = EnemyAIManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue5, null))
        {
            receiverValue5.ReleaseCombatReservation(host);
        }

        combatHoldActive = false;
        SetObservableState(VillagerState.Patrol);
        SetMovementMode(EnemyMovementMode.StandingPathRootMotion);
        ctx.TargetMoveSpeed = ctx.ClampStandingMoveParameter(patrolSpeed);
        if (agent != null)
        {
            agent.isStopped = false;
        }
    }

    internal void BeginStationaryPatrol(float signedTurnAngle)
    {
        if (IsDead)
        {
            return;
        }

        global::HouseThreeRegionNavigation receiverValue6 = HouseThreeRegionNavigation.Current;
        if (!global::System.Object.ReferenceEquals(receiverValue6, null))
        {
            receiverValue6.ReleaseCharacter(host);
        }

        combatHoldActive = false;
        SetObservableState(VillagerState.Patrol);
        SetMovementMode(EnemyMovementMode.FullyStopped);
        StopAndClearMovement();
        AnimationPresenter.SetBoolean(HashSearchMode, true);
        AnimationPresenter.SetFloatValue(HashIdleBlend, UnityEngine.Random.Range(0f, 1f));
        if (host.UsesNativeStandingStride)
        {
            AnimationPresenter.SetIntegerValue(HashTurnDir, 0);
        }
        else
        {
            AnimationPresenter.SetIntegerValue(HashTurnDir, GetPatrolTurnDirection(signedTurnAngle));
        }
    }

    internal void ReleaseStationaryPatrolTurn()
    {
        AnimationPresenter.SetIntegerValue(HashTurnDir, 0);
    }

    internal void UpdateStationaryPatrolFacing(Quaternion targetRotation)
    {
        if (host.ArchitectureInvokeTryHandleNativePatrolTurn(targetRotation))
        {
            return;
        }

        host.motionExecutor.CommitNormalOrientation(Quaternion.RotateTowards(transform.rotation, targetRotation, stationaryPatrolTurnSpeed * Time.deltaTime));
    }

    internal void EndStationaryPatrol()
    {
        AnimationPresenter.SetIntegerValue(HashTurnDir, 0);
        AnimationPresenter.SetBoolean(HashSearchMode, false);
        AnimationPresenter.SetFloatValue(HashIdleBlend, 0f);
        StopAndClearMovement();
    }

    internal void BeginIdle()
    {
        if (CombatModule.HasUnfinishedStandingHit)
        {
            return;
        }

        global::HouseThreeRegionNavigation receiverValue7 = HouseThreeRegionNavigation.Current;
        if (!global::System.Object.ReferenceEquals(receiverValue7, null))
        {
            receiverValue7.ReleaseCharacter(host);
        }

        global::EnemyAIManager receiverValue8 = EnemyAIManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue8, null))
        {
            receiverValue8.ReleaseCombatReservation(host);
        }

        combatHoldActive = false;
        SetObservableState(VillagerState.Idle);
        SetMovementMode(EnemyMovementMode.FullyStopped);
        ctx.TargetMoveSpeed = 0f;
        StopAndClearMovement();
    }

    internal void SetPatrolTarget(Vector3 target)
    {
        patrolTarget = target;
        hasPatrolTarget = true;
    }

    internal void ClearPatrolTarget()
    {
        hasPatrolTarget = false;
    }

    internal void ConfigureVillagePatrolPost(ChapterWaveConfiguration.VillagePatrolPost post, Vector3 resolvedSpawnPosition, Quaternion resolvedSpawnRotation)
    {
        hasVillagePatrolPost = true;
        villageGuardPosition = resolvedSpawnPosition;
        villageGuardYaw = resolvedSpawnRotation.eulerAngles.y;
        patrolCenter = resolvedSpawnPosition;
        villageStationHoldPending = false;
        villageRouteIndex = 0;
        villageRouteDirection = 1;

        float minDwell = Mathf.Max(0f, post.dwellMinSeconds);
        float maxDwell = Mathf.Max(minDwell, post.dwellMaxSeconds);
        if (maxDwell <= 0f)
        {
            minDwell = 2f;
            maxDwell = 4f;
        }

        villageDwellMin = minDwell;
        villageDwellMax = maxDwell;
        villageLookSweepAngle = Mathf.Clamp(post.lookSweepAngle, 0f, 120f);

        if (post.role == ChapterWaveConfiguration.VillagePatrolRole.Route && post.routeWaypoints != null && post.routeWaypoints.Length >= 2)
        {
            villagePatrolRole = ChapterWaveConfiguration.VillagePatrolRole.Route;
            villageRouteWaypoints = new Vector3[post.routeWaypoints.Length];
            for (int index = 0; index < post.routeWaypoints.Length; index++)
            {
                villageRouteWaypoints[index] = post.routeWaypoints[index];
            }

            // 出生点一般靠近第 0 个路点，首轮先走向下一个路点，避免刚开局就原地踏步。
            float distFirst = (villageRouteWaypoints[0] - resolvedSpawnPosition).sqrMagnitude;
            if (distFirst <= 2.25f)
            {
                villageRouteIndex = 1;
            }
        }
        else
        {
            villagePatrolRole = ChapterWaveConfiguration.VillagePatrolRole.Guard;
            villageRouteWaypoints = null;
        }
    }

    internal bool TrySelectNextVillagePatrolDestination(out Vector3 destination, out bool holdInPlace)
    {
        destination = patrolCenter;
        holdInPlace = false;
        if (!hasVillagePatrolPost)
        {
            return false;
        }

        if (villagePatrolRole == ChapterWaveConfiguration.VillagePatrolRole.Guard || villageRouteWaypoints == null || villageRouteWaypoints.Length < 2)
        {
            Vector3 offset = villageGuardPosition - transform.position;
            offset.y = 0f;
            if (offset.magnitude > 1.0f)
            {
                villageStationHoldPending = false;
                destination = villageGuardPosition;
                return true;
            }

            villageStationHoldPending = true;
            holdInPlace = true;
            return true;
        }

        if (villageRouteIndex < 0 || villageRouteIndex >= villageRouteWaypoints.Length)
        {
            villageRouteIndex = 0;
        }

        villageStationHoldPending = false;
        destination = villageRouteWaypoints[villageRouteIndex];
        return true;
    }

    internal void AdvanceVillageRouteIndex()
    {
        if (!hasVillagePatrolPost || villagePatrolRole != ChapterWaveConfiguration.VillagePatrolRole.Route || villageRouteWaypoints == null || villageRouteWaypoints.Length < 2)
        {
            return;
        }

        if (villageRouteIndex <= 0)
        {
            villageRouteDirection = 1;
        }
        else if (villageRouteIndex >= villageRouteWaypoints.Length - 1)
        {
            villageRouteDirection = -1;
        }

        villageRouteIndex = Mathf.Clamp(villageRouteIndex + villageRouteDirection, 0, villageRouteWaypoints.Length - 1);
    }

    internal void ReadVillageDwellSettings(out float minSeconds, out float maxSeconds, out float lookSweepAngle, out bool isGuard, out float guardYaw)
    {
        minSeconds = villageDwellMin;
        maxSeconds = villageDwellMax;
        lookSweepAngle = villageLookSweepAngle;
        isGuard = !hasVillagePatrolPost || villagePatrolRole == ChapterWaveConfiguration.VillagePatrolRole.Guard;
        guardYaw = villageGuardYaw;
    }

    internal void ClearVillageStationHoldPending()
    {
        villageStationHoldPending = false;
    }

    internal void BeginDeath()
    {
        if (deathExecuteHasBegin)
        {
            return;
        }

        // 生命已归零，梯上角色先持死亡凭证完成坠落，再执行地面死亡和掉落。
        if (specialTraversal != null && specialTraversal.TryBeginTerminalLadderFall())
        {
            return;
        }

        host.InterruptDedicatedWeaponPose(true);
        CombatModule.PrepareNativeDeathPresentation();
        CombatModule.CancelNativeCombat(false);
        // 复起待机和走跑也有独立输出，即使没有正在执行的倒地事务也要移交给死亡动画。
        AnimationPresenter.StopNativeCombat();
        AnimationPresenter.SetEnable(true);
        if (host.knifeLocalHitStop != null)
        {
            host.knifeLocalHitStop.Restore();
        }
        if (anim != null && anim.speed <= 0f)
        {
            AnimationPresenter.SetPlaySpeed(1f);
        }

        VillagerQTEParticipant qteParticipant = GetComponent<VillagerQTEParticipant>();
        bool keepAssassinationPose = qteParticipant != null && qteParticipant.IsPreservingAssassinationDeathPose;
        global::HouseThreeRegionNavigation receiverValue9 = HouseThreeRegionNavigation.Current;
        if (!global::System.Object.ReferenceEquals(receiverValue9, null))
        {
            receiverValue9.ReleaseCharacter(host);
        }

        deathExecuteHasBegin = true;
        HealthModule.ConfirmDeath();
        CombatModule.ClearDeathCombatRequest();
        if (!keepAssassinationPose)
        {
            ApplyDeathAnimatorParameters();
        }

        if (!keepAssassinationPose)
        {
            global::VillagerQTEParticipant receiverValue10 = qteParticipant;
            if (!global::System.Object.ReferenceEquals(receiverValue10, null))
            {
                receiverValue10.ForceExitQTEForDeath(0);
            }
        }

        ClearCombatEngagement(false);
        global::EnemyAIManager receiverValue11 = EnemyAIManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue11, null))
        {
            receiverValue11.ReleaseCombatReservation(host);
        }

        SetObservableState(VillagerState.Dead);
        // 分支选出的敌人移动模式的完全已停止。
        global::EnemyMovementMode selectedValue12;
        if (keepAssassinationPose)
        {
            selectedValue12 = EnemyMovementMode.FullyStopped;
        }
        else
        {
            selectedValue12 = EnemyMovementMode.FullRootMotion;
        }

        SetMovementMode(selectedValue12);
        StopAndClearMovement();
        if (!hasDroppedLoot)
        {
            hasDroppedLoot = true;
            global::DropManager receiverValue13 = DropManager.Instance;
            if (!global::System.Object.ReferenceEquals(receiverValue13, null))
            {
                receiverValue13.OnEnemyDeath(host, transform.position);
            }
        }

        if (!keepAssassinationPose)
        {
            ApplyDeathAnimatorParameters();
        }

        global::EnemyColliderController receiverValue14 = colliderCtrl;
        if (!global::System.Object.ReferenceEquals(receiverValue14, null))
        {
            receiverValue14.SetDisabled();
        }

        if (specialTraversal == null || !specialTraversal.ClearingImpactOpening)
        {
            SnapToGround();
        }
        if (missionEnemyType == MissionEnemyType.Sawman && chainsawBridge != null && deadChainsawDangerDuration > 0f)
        {
            chainsawBridge.BeginDeathShutdown(deadChainsawDangerDuration);
            CombatModule.BeginDeathContinuousDamage();
        }
        else
        {
            global::ChainsawManAnimationBridge receiverValue15 = chainsawBridge;
            if (!global::System.Object.ReferenceEquals(receiverValue15, null))
            {
                receiverValue15.StopChainsawLoop(true);
            }
        }

        PlayVoice(ZombieVoiceType.Death);
        CombatModule.BindNativeDeathAction();
        host.PublishDeathFact();
    }

    internal void InitializeAction()
    {
        currentAction = VillagerState.Idle;
        if (!hasVillagePatrolPost)
        {
            patrolCenter = transform.position;
        }

        RegisterAction();
    }

    internal void ExitCombatOccupancy()
    {
        combatHoldActive = false;
    }

    private long leaseVersion;
    private long actionId;
    private bool allowRequest;
    private readonly ArchitectureDiagnosticLog diagnostics = new ArchitectureDiagnosticLog(64);
    internal bool CanReceiveRequest => allowRequest;
    public ActionHandle CurrentHandle { get; private set; }
    public ObjectIdentity Identity => new ObjectIdentity(GetInstanceID(), leaseVersion);

    private void OnEnable()
    {
        RestoreRequest();
    }

    internal void RestoreRequest()
    {
        if (allowRequest)
        {
            return;
        }

        leaseVersion++;
        allowRequest = true;
        CurrentHandle = default;
        if (host != null && host.IsRuntimeInitialized)
        {
            RegisterAction();
        }
    }

    private void OnDisable()
    {
        CloseAction();
    }

    internal void CloseAction()
    {
        if (!allowRequest)
        {
            return;
        }

        allowRequest = false;
        CurrentHandle = default;
        if (host != null)
        {
            global::CharacterMotionExecutor receiverValue16 = host.motionExecutor;
            if (!global::System.Object.ReferenceEquals(receiverValue16, null))
            {
                receiverValue16.Revoke();
            }
        }

        if (host != null && CombatModule != null)
        {
            CombatModule.StopContinuousDamage();
        }

        if (host != null && host.IsRuntimeInitialized && CombatModule != null)
        {
            CombatModule.EndAttack();
        }
    }

    private void RegisterAction()
    {
        CurrentHandle = new ActionHandle(Identity, ++actionId);
        if (host != null && host.motionExecutor != null)
        {
            host.motionExecutor.Authorize(host.CurrentMovementMode, CurrentHandle);
        }
    }

    internal ActionHandle IssuePhaseFourHandle()
    {
        RegisterAction();
        return CurrentHandle;
    }

    internal void InvalidateCurrentHandleForPhaseFour()
    {
        CurrentHandle = new ActionHandle(Identity, ++actionId);
    }

    public bool CallbackValid(ActionHandle handle)
    {
        return allowRequest && isActiveAndEnabled && host != null && host.isActiveAndEnabled && !IsDead && !host.IsQTEControlled && handle.Valid && handle == CurrentHandle;
    }

    public ActionResult RequestAction(ActionKind action, string source, bool crawlAttack = false)
    {
        return Commit(new ActionRequest(new RequestContext(source, Identity, Identity, actionId + 1), action), crawlAttack);
    }

    public ActionResult Commit(ActionRequest request, bool crawlAttack = false)
    {
        var result = ApprovalAndExecute(request, crawlAttack);
        diagnostics.Enable = host != null && host.enableMovementDiagnostic;
        global::GameArchitecture.ArchitectureDiagnosticLog callReceiver20 = diagnostics;
        // 按原顺序缓存的实参请求的上下文。
        global::GameArchitecture.RequestContext argumentValue18 = request.Context;
        global::GameArchitecture.ActionHandle argumentValue19 = result.Handle;
        global::GameArchitecture.DiagnosticEvent selectedValue17;
        if (result.HasAccept)
        {
            selectedValue17 = DiagnosticEvent.RequestAccept;
        }
        else
        {
            selectedValue17 = DiagnosticEvent.RequestReject;
        }

        callReceiver20.Record(new ArchitectureDiagnosticEntry(argumentValue18, argumentValue19, selectedValue17, result.Reason, ActionKind.None, request.Action, Time.timeAsDouble));
        return result;
    }

    public System.Collections.Generic.IReadOnlyList<ArchitectureDiagnosticEntry> ReadDiagnostics() => diagnostics.ReadSnapshot();
    private ActionResult ApprovalAndExecute(ActionRequest request, bool crawlAttack)
    {
        if (!request.Context.Valid || request.Context.Target != Identity)
        {
            return ActionResult.Reject(RejectionReason.ParameterInvalid);
        }

        if (!allowRequest || !isActiveAndEnabled || host == null || !host.isActiveAndEnabled || !host.IsRuntimeInitialized)
        {
            return ActionResult.Reject(RejectionReason.NotYetReady);
        }

        if (request.ExpectedCurrentAction.Valid && request.ExpectedCurrentAction != CurrentHandle)
        {
            return ActionResult.Reject(RejectionReason.CallbackHasExpired);
        }

        if (IsDead && request.Action != ActionKind.Death)
        {
            return ActionResult.Reject(RejectionReason.HasDeath);
        }

        if (CombatModule.NativeCombatActive && request.Action != ActionKind.Death)
        {
            return ActionResult.Reject(RejectionReason.PermissionBeingOccupancy);
        }

        switch (request.Action)
        {
            case ActionKind.Attack:
                // 分支选出的是否可以爬行攻击的返回结果。
                bool selectedValue21;
                if (crawlAttack)
                {
                    selectedValue21 = CombatModule.CanCrawlAttack();
                }
                else
                {
                    selectedValue21 = CombatModule.CanAttack();
                }

                if (!(selectedValue21))
                {
                    global::GameArchitecture.RejectionReason selectedValue22;
                    if (host.IsAttackReady)
                    {
                        selectedValue22 = RejectionReason.ActionConflict;
                    }
                    else
                    {
                        selectedValue22 = RejectionReason.CooldownUnfinished;
                    }

                    return ActionResult.Reject(selectedValue22);
                }

                EnemyAIManager manager = EnemyAIManager.Instance;
                if (manager == null || !manager.TryAcquireAttackReservation(host))
                {
                    return ActionResult.Reject(RejectionReason.PermissionBeingOccupancy);
                }

                bool started;
                if (crawlAttack)
                {
                    started = CombatModule.BeginCrawlAttack();
                }
                else
                {
                    started = CombatModule.BeginAttack();
                }

                if (!started)
                {
                    manager.CancelAttackStart(host);
                    return ActionResult.Reject(RejectionReason.ActionConflict);
                }

                manager.ConfirmAttack(host, CurrentHandle);

                break;
            case ActionKind.HitReaction:
                if (!CombatModule.ReadPendingHit)
                {
                    return ActionResult.Reject(RejectionReason.ActionConflict);
                }

                if (CombatModule.TryReadNativeBodyReaction(out _, out ActionHandle activeReaction))
                {
                    return ActionResult.Accept(activeReaction);
                }

                // 连续受击即使姿态相同，也属于新的动作事务。
                RegisterAction();
                CombatModule.BeginHit();
                break;
            case ActionKind.Crawl:
                CombatModule.BeginCrawl();
                break;
            case ActionKind.GetUp:
                CombatModule.BeginStandUp();
                break;
            case ActionKind.Chase:
                if (IsVillageEntranceCombatLocked || (specialTraversal != null && specialTraversal.IsMovementProtected))
                {
                    return ActionResult.Reject(RejectionReason.PermissionBeingOccupancy);
                }

                BeginChase();
                break;
            case ActionKind.Traversal:
                if (IsVillageEntranceCombatLocked || specialTraversal == null || !specialTraversal.CanBeginLadderTraversal())
                {
                    return ActionResult.Reject(RejectionReason.ActionConflict);
                }

                RegisterAction();
                if (!specialTraversal.BeginLadderTraversal(CurrentHandle))
                {
                    return ActionResult.Reject(RejectionReason.ActionConflict);
                }

                break;
            case ActionKind.Patrol:
                BeginPatrol();
                break;
            case ActionKind.Idle:
                BeginIdle();
                break;
            case ActionKind.Death:
                if (specialTraversal != null && specialTraversal.DeferLadderGroundReaction)
                {
                    return ActionResult.Reject(RejectionReason.PermissionBeingOccupancy);
                }

                BeginDeath();
                break;
            default:
                return ActionResult.Reject(RejectionReason.ParameterInvalid);
        }

        if (!CurrentHandle.Valid)
        {
            RegisterAction();
        }

        return ActionResult.Accept(CurrentHandle);
    }

    internal MotionControlToken AuthorizeLadderDeath(ActionHandle traversal)
    {
        if (!allowRequest || !IsDead || deathExecuteHasBegin || !traversal.Valid ||
            traversal != CurrentHandle || specialTraversal == null || !specialTraversal.DeferLadderGroundReaction ||
            host.CurrentMovementMode != EnemyMovementMode.TraversalCodeDriven)
        {
            return default;
        }

        SetObservableState(VillagerState.Dead);
        return host.motionExecutor.CurrentToken;
    }

    internal void RequestPathTarget(Vector3 target)
    {
        if (!IsDead && !host.IsQTEControlled && agent != null)
        {
            agent.SetDestination(target);
        }
    }

    internal void RequestStopMovement()
    {
        host.StopAndClearMovement();
    }

    internal void ApproveMotionMode(EnemyMovementMode mode)
    {
        if (!allowRequest || host == null || host.motionExecutor == null)
        {
            return;
        }

        if (!CurrentHandle.Valid)
        {
            RegisterAction();
        }

        host.motionExecutor.Authorize(mode, CurrentHandle);
    }

    internal void RequestMovementMode(EnemyMovementMode mode)
    {
        host.SetMovementMode(mode);
    }

    internal void RevokePreviousAnimationCallback()
    {
        // 攀梯事务自行读取待处理受击，保留同一个通行凭证直到完成或中断。
        if (allowRequest && (specialTraversal == null || !specialTraversal.DeferLadderGroundReaction))
        {
            RegisterAction();
        }
    }

    public bool ReceiveAnimationNotification(ActionHandle handle, string notification)
    {
        bool valid = CallbackValid(handle);
        diagnostics.Enable = host != null && host.enableMovementDiagnostic;
        global::GameArchitecture.ArchitectureDiagnosticLog callReceiver28 = diagnostics;
        global::GameArchitecture.RequestContext argumentValue25 = new RequestContext(notification, handle.Object, Identity, handle.Id);
        global::GameArchitecture.ActionHandle argumentValue26 = CurrentHandle;
        // 按原顺序缓存的实参诊断事件的请求接受。
        global::GameArchitecture.DiagnosticEvent argumentValue27;
        if (valid)
        {
            argumentValue27 = DiagnosticEvent.RequestAccept;
        }
        else
        {
            argumentValue27 = DiagnosticEvent.RequestReject;
        }

        global::GameArchitecture.RejectionReason selectedValue24;
        if (valid)
        {
            selectedValue24 = RejectionReason.None;
        }
        else
        {
            selectedValue24 = RejectionReason.CallbackHasExpired;
        }

        callReceiver28.Record(new ArchitectureDiagnosticEntry(argumentValue25, argumentValue26, argumentValue27, selectedValue24, ActionKind.None, ActionKind.None, Time.timeAsDouble));
        if (!valid)
        {
            return false;
        }

        switch (notification)
        {
            case "OnAttackHit":
                CombatModule.HandleOnAttackHit();
                break;
            case "OnAttackFirstHit":
                CombatModule.HandleOnAttackFirstHit();
                break;
            case "OnAttackSecondHit":
                CombatModule.HandleOnAttackSecondHit();
                break;
            case "OnAttackComplete":
                CombatModule.HandleOnAttackComplete();
                break;
            case "OnParryWindowOpen":
                CombatModule.HandleOnParryWindowOpen();
                break;
            case "OnParryWindowClose":
                CombatModule.HandleOnParryWindowClose();
                break;
            case "OnAttackStateMachineExit":
                CombatModule.NotifyAttackStateMachineExited();
                break;
            case "OnCrawlAttackExit":
                CombatModule.NotifyCrawlAttackStateExited();
                break;
            case "OnHitComplete":
                CombatModule.HandleOnHitComplete();
                break;
            case "OnHitStateMachineExit":
                CombatModule.NotifyHitStateMachineExited();
                break;
            case "OnStandUpComplete":
                CombatModule.HandleOnStandUpComplete();
                break;
            case "OnStandUpStateExit":
                CombatModule.NotifyStandUpStateExited();
                break;
            default:
                return false;
        }

        return true;
    }

    public bool NotifyAttackStateMachineExited(ActionHandle token) => ReceiveAnimationNotification(token, "OnAttackStateMachineExit");
    public bool NotifyHitStateMachineExited(ActionHandle token) => ReceiveAnimationNotification(token, "OnHitStateMachineExit");
    public bool NotifyCrawlAttackStateExited(ActionHandle token) => ReceiveAnimationNotification(token, "OnCrawlAttackExit");
    public bool NotifyStandUpStateExited(ActionHandle token) => ReceiveAnimationNotification(token, "OnStandUpStateExit");

    /// <summary>供对象池归还与复用时重置动作状态机、死亡标志及租赁版本。</summary>
    internal void ResetForPool()
    {
        currentAction = VillagerState.Idle;
        combatHoldActive = false;
        chaseStartedTime = 0f;
        patrolCenter = transform.position;
        patrolTarget = transform.position;
        hasPatrolTarget = false;
        hasVillagePatrolPost = false;
        villagePatrolRole = ChapterWaveConfiguration.VillagePatrolRole.Guard;
        villageGuardPosition = Vector3.zero;
        villageGuardYaw = 0f;
        villageRouteWaypoints = null;
        villageRouteIndex = 0;
        villageRouteDirection = 1;
        villageDwellMin = 2f;
        villageDwellMax = 4f;
        villageLookSweepAngle = 35f;
        villageStationHoldPending = false;
        hasDroppedLoot = false;
        deathExecuteHasBegin = false;
        CurrentHandle = default;
        actionId = 0;
        leaseVersion++;
    }
}
