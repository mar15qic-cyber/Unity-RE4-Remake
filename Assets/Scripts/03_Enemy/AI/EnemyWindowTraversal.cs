using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

/// <summary>
/// 敌人窗口翻越与平台坠落执行器。
/// 普通寻路只负责到达窗口两侧，本组件独占翻窗曲线与空中重力。
/// </summary>
[DefaultExecutionOrder(-80)]
[DisallowMultipleComponent]
[RequireComponent(typeof(VillagerController))]
public partial class EnemyWindowTraversal : MonoBehaviour
{
    private readonly HitQueryBuffer windowHits = new();

    private bool RequestWindowOccupancy(EnemyWindowTraversalRoute route)
    {
        var action = controller.actionCoordinator.CurrentHandle;
        var result = route.RequestTraversal(controller, new GameArchitecture.RequestContext("窗口通行执行", action.Object, route.TraversalIdentity, action.Id));
        windowToken = result.Token;
        return result.HasAccept;
    }

    private bool RequestJumpLandOccupancy(EnemyPlatformDropRoute route)
    {
        var action = controller.actionCoordinator.CurrentHandle;
        var result = route.RequestTraversal(controller, new GameArchitecture.RequestContext("平台跳落执行", action.Object, route.TraversalIdentity, action.Id));
        jumpLandToken = result.Token;
        return result.HasAccept;
    }

    private GameArchitecture.MotionControlToken traversalMotionToken;
    private GameArchitecture.TraversalToken windowToken;
    private GameArchitecture.TraversalToken jumpLandToken;
    private bool CommitTraversalPose(Vector3 position, Quaternion orientation)
    {
        return controller != null && controller.motionExecutor != null && controller.motionExecutor.CommitPose(traversalMotionToken, position, orientation);
    }

    private const float maximumRouteProjectionDistance = 0.6f;
    [Header("组件引用")]
    public VillagerController controller;
    public PathAgent agent;
    public Animator animator;
    public CapsuleCollider movementCollider;
    [Header("翻窗轨迹")]
    [Min(0f)]
    public float windowArcClearance = 0.18f;
    [Min(0.02f)]
    public float animationBlendDuration = 0.14f;
    /// <summary>窗口运动起始归一化时间。</summary>
    [Range(0f, 0.4f)]
    public float windowMotionStartNormalizedTime = 0.12f;
    /// <summary>窗口运动结束归一化时间。</summary>
    [Range(0.6f, 1f)]
    public float windowMotionEndNormalizedTime = 0.9f;
    [Header("平台坠落")]
    [Min(0.1f)]
    public float edgeProbeDistance = 0.7f;
    [Min(0.1f)]
    public float supportProbeDistance = 0.55f;
    [Min(1f)]
    public float maximumDropProbeDistance = 8f;
    [Min(0.5f)]
    public float minimumDropHeight = 1.2f;
    [Min(0f)]
    public float dropInitialUpwardSpeed = 1.1f;
    [Min(0f)]
    public float dropHorizontalSpeed = 1.15f;
    [Min(0.1f)]
    public float dropGravity = 18f;
    [Min(0.05f)]
    public float dropStartDuration = 0.33f;
    [Min(0.05f)]
    public float dropLandingDuration = 0.5f;
    [SerializeField] private AnimationClip nativeDropStart;
    [SerializeField] private AnimationClip nativeDropFall;
    [SerializeField] private AnimationClip nativeDropLanding;
    [Header("翻窗诊断")]
    public bool enableTraversalDiagnostic;
    [Min(0.1f)]
    public float traversalDiagnosticInterval = 0.5f;
    [Min(0.02f)]
    public float windowHandoffDuration = 0.08f;
    private float traversalHandoffUntil = float.NegativeInfinity;
    private Vector3 traversalHandoffPosition;
    private Quaternion traversalHandoffRotation;
    /// <summary>通行交接恢复执行是否仍待处理。</summary>
    private bool traversalHandoffResumePending;
    private float platformExitClearanceUntil;
    private Vector3 platformExitClearanceTarget;
    private EnemyWindowTraversalRoute delayedReleaseWindowRoute;
    private GameArchitecture.TraversalToken delayedReleaseWindowToken;
    private float delayedReleaseWindowUntil;
    private Vector3 delayedReleaseWindowOrigin;
    private TraversalPhase phase;
    private EnemyWindowTraversalPlan pendingPlan;
    private bool hasPendingPlan;
    private EnemyWindowTraversalRoute currentRoute;
    private WindowTraversalPoint fallOpening;
    private Vector3 fallExit;
    private GameArchitecture.ObjectIdentity fallIdentity;

    internal EnemyWindowTraversalRoute ReadActiveOrPendingWindowRoute()
    {
        if (currentRoute != null)
        {
            return currentRoute;
        }

        if (hasPendingPlan)
        {
            return pendingPlan.route;
        }

        return null;
    }

    internal bool IsClearingOpening(WindowTraversalPoint opening)
    {
        if (fallOpening == null || !isActiveAndEnabled || controller == null
            || controller.actionCoordinator.Identity != fallIdentity)
        {
            fallOpening = null;
            return false;
        }
        Vector3 offset = transform.position - fallOpening.OpeningCenterWorld;
        float depth = Mathf.Abs(Vector3.Dot(offset, fallOpening.NormalWorld));
        if (depth > fallOpening.wallThickness * .5f + .63f || offset.y < -2.1f)
        {
            fallOpening = null;
            return false;
        }
        return opening == fallOpening;
    }

    internal bool IgnoreInterruptedSill(Collider other)
    {
        return fallOpening != null && IsClearingOpening(fallOpening) && fallOpening.ShouldIgnoreCollider(other);
    }

    internal bool ClearingImpactOpening => fallOpening != null && IsClearingOpening(fallOpening);

    internal Vector3 ReadWindowImpactStep(Vector3 displacement)
    {
        if (fallOpening == null || !IsClearingOpening(fallOpening))
        {
            return displacement;
        }
        Vector3 remaining = Vector3.ProjectOnPlane(fallExit - transform.position, Vector3.up);
        float distance = Mathf.Max(displacement.magnitude, 2.5f * Time.deltaTime);
        Vector3 step = Vector3.ClampMagnitude(remaining, distance);
        if (step.sqrMagnitude < .000001f)
        {
            return Vector3.zero;
        }
        Vector3 root = transform.position;
        Vector3 direction = step.normalized;
        float allowed = step.magnitude;
        RaycastHit[] hits = windowHits.CapsuleCast(root + Vector3.up * .29f, root + Vector3.up * .98f,
            .24f, direction, allowed + .025f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore, out int hitCount);
        for (int hitIndex = 0; hitIndex < hitCount; hitIndex++)
        {
            RaycastHit hit = hits[hitIndex];
            if (hit.collider.transform.IsChildOf(transform) || fallOpening.ShouldIgnorePathCollider(hit.collider)
                || hit.normal.y > .65f || Vector3.Dot(hit.normal, direction) >= -.04f)
            {
                continue;
            }
            allowed = Mathf.Min(allowed, Mathf.Max(0f, hit.distance - .025f));
        }
        return direction * allowed;
    }

    internal bool TryInterruptInOpening(Vector3 attacker, out Vector3 impactSource)
    {
        impactSource = attacker;
        if (!IsWindowTraversalActive || currentRoute == null || currentRoute.windowPoint == null)
        {
            return false;
        }
        var opening = currentRoute.windowPoint;
        Vector3 normal = opening.NormalWorld;
        float depth = Vector3.Dot(transform.position - opening.OpeningCenterWorld, normal);
        float impact = Vector3.Dot(transform.position - attacker, normal);
        float side = Mathf.Sign(depth);
        if (Mathf.Abs(depth) < .22f)
        {
            side = Mathf.Sign(impact);
        }
        Vector3 destination = motionDestination;
        if (side * Vector3.Dot(destination - opening.OpeningCenterWorld, normal) < 0f)
        {
            destination = motionStart;
        }
        if (Mathf.Abs(Vector3.Dot(destination - opening.OpeningCenterWorld, normal)) < .7f)
        {
            destination += normal * side * .7f;
        }
        Vector3 direction = Vector3.ProjectOnPlane(destination - transform.position, Vector3.up).normalized;
        fallExit = destination + direction * .28f;
        impactSource = transform.position - direction;
        fallOpening = opening;
        fallIdentity = controller.actionCoordinator.Identity;
        opening.HoldForFallingActor(this);
        CancelTraversal(false);
        return true;
    }

    private Vector3 motionStart;
    private Vector3 motionControl;
    private Vector3 motionDestination;
    private Quaternion motionRotation;
    private Quaternion motionStartRotation;
    private Vector3 dropHorizontalVelocity;
    private float dropVerticalSpeed;
    private Vector3 dropLandingPosition;
    private float phaseStartedTime;
    /// <summary>前一次移动碰撞体是否启用。</summary>
    private bool previousMovementColliderEnabled;
    private string trackedPlatformRegionId;
    private bool hasPlatformRegionState;
    /// <summary>是否事件跟踪的平台区域。</summary>
    private bool isOnTrackedPlatformRegion;
    /// <summary>是否存在待处理的窗口目的地事件平台。</summary>
    private bool pendingWindowDestinationOnPlatform;
    private PlayableGraph animationGraph;
    private AnimationClipPlayable clipPlayable;
    private EnemyPlatformDropPlan pendingDropPlan;
    private Vector3 pendingDropApproach;
    private EnemyPlatformDropRoute currentDropRoute;
    /// <summary>是否存在待处理的掉落方案。</summary>
    private bool hasPendingDropPlan;
    private bool previousPendingHit;
    private string lastTraversalDiagnostic;
    private float nextTraversalDiagnosticTime;
    public bool IsActive => phase != TraversalPhase.None;
    public bool IsMovementProtected => IsActive || traversalHandoffResumePending || HasActiveLadderTraversal;
    public bool IsWindowTraversalActive => phase == TraversalPhase.Window;
    public bool IsDropActive => phase == TraversalPhase.DropStart || phase == TraversalPhase.DropFall || phase == TraversalPhase.DropLanding;
    public bool HasPendingRoute => hasPendingPlan;
    /// <summary>是否存在待处理的掉落路线。</summary>
    public bool HasPendingDropRoute => hasPendingDropPlan;
    /// <summary>是否存在待处理的窗台或跳落计划。</summary>
    internal bool HasPendingTraversalPlan => hasPendingPlan || hasPendingDropPlan;
    /// <summary>是否存在需要阻断直连交战或到达判定的特殊通行状态。</summary>
    internal bool RequiresNavigationTraversal => IsMovementProtected || hasPendingPlan || hasPendingDropPlan;
    /// <summary>是否由窗口或跳落队列与离窗清场接管推进，暂缓未完整到达恢复。</summary>
    internal bool ShouldDeferIncompletePursuitRecovery => hasPendingPlan || hasPendingDropPlan || HasActivePlatformExitClearance;

    public bool HasActivePlatformExitClearance
    {
        get
        {
            if (Time.time < platformExitClearanceUntil && IsCurrentActorOnPlatform())
            {
                return true;
            }

            return false;
        }
    }

    internal bool TryResolvePreDoorPursuitDestination(out Vector3 destination)
    {
        if (TryReadPlatformExitClearance(out destination))
        {
            return true;
        }

        return TryReadLadderApproach(out destination);
    }

    internal bool IsWaitingForPlatformExitClearance()
    {
        return TryReadPlatformExitClearance(out _);
    }

    internal void NotifyStalledPursuitRecovery()
    {
        if (hasPendingPlan || hasPendingDropPlan)
        {
            return;
        }

        ResetStalledPursuitPlans();
    }

    /// <summary>敌人翻窗或高台坠落的当前阶段。</summary>
    private enum TraversalPhase
    {
        None,
        Window,
        DropStart,
        DropFall,
        DropLanding
    }

    void Start()
    {
        CacheComponents();
        InitializePlatformRegionState();
    }

    public bool IsOnTrackedPlatform => IsCurrentActorOnPlatform();

    public bool TryGetPlatformRegionState(string regionId, out bool isOnPlatform)
    {
        InitializePlatformRegionState();
        isOnPlatform = false;
        if (!hasPlatformRegionState || string.IsNullOrWhiteSpace(regionId) || trackedPlatformRegionId != regionId)
        {
            return false;
        }

        isOnPlatform = IsCurrentActorOnPlatform();
        return true;
    }

    internal bool TryReadPlatformExitClearance(out Vector3 destination)
    {
        destination = platformExitClearanceTarget;
        if (platformExitClearanceUntil <= 0f)
        {
            return false;
        }

        bool expired = Time.time >= platformExitClearanceUntil || !IsCurrentActorOnPlatform() || controller == null;
        if (!expired)
        {
            Vector3 remaining = destination - transform.position;
            remaining.y = 0f;
            Vector3 walkedFromLanding = transform.position - traversalHandoffPosition;
            walkedFromLanding.y = 0f;
            if (remaining.sqrMagnitude < 0.30f * 0.30f
                || walkedFromLanding.sqrMagnitude >= 1.25f * 1.25f
                || !controller.CanMoveDirectlyToNavigationPoint(destination, true))
            {
                expired = true;
            }
        }

        if (expired)
        {
            platformExitClearanceUntil = 0f;
            if (agent != null && agent.enabled)
            {
                agent.RequestImmediateRepath();
            }
            if (controller != null)
            {
                controller.InvalidateChaseRefreshFrame();
            }
            return false;
        }

        return true;
    }

    private void BeginPlatformExitClearance()
    {
        platformExitClearanceUntil = 0f;
        HouseThreeRegionNavigation region = HouseThreeRegionNavigation.Current;
        if (region == null || controller == null)
        {
            return;
        }

        Vector3 heading = Vector3.ProjectOnPlane(traversalHandoffRotation * Vector3.forward, Vector3.up).normalized;
        Vector3 landing = traversalHandoffPosition;
        var start = region.ReadSameSideNavigationPoint(landing, true, .9f, .5f);
        if (start.node == null)
        {
            return;
        }

        // 优先沿着木板走廊切向与玩家方向脱离窗台落点，不再因近距离同伴阻挡或垂直阈值错失出口。
        float sideSign = 1f;
        if (controller.Player != null)
        {
            Vector3 toPlayer = Vector3.ProjectOnPlane(controller.Player.transform.position - landing, Vector3.up);
            if (toPlayer.sqrMagnitude > 0.001f && Vector3.SignedAngle(heading, toPlayer, Vector3.up) < 0f)
            {
                sideSign = -1f;
            }
        }

        float[] probeDistances = new float[] { 1.65f, 1.35f, 1.05f };
        float[] candidateAngles = new float[]
        {
            0f,
            45f * sideSign,
            75f * sideSign,
            90f * sideSign,
            -45f * sideSign,
            -75f * sideSign,
            -90f * sideSign
        };
        for (int distanceIndex = 0; distanceIndex < probeDistances.Length; distanceIndex++)
        {
            float probeDistance = probeDistances[distanceIndex];
            for (int angleIndex = 0; angleIndex < candidateAngles.Length; angleIndex++)
            {
                float angle = candidateAngles[angleIndex];
                Vector3 direction = Quaternion.AngleAxis(angle, Vector3.up) * heading;
                var clear = region.ReadSameSideNavigationPoint(landing + direction * probeDistance, true, .65f, .55f);
                if (clear.node == null || start.node.Area != clear.node.Area
                    || Vector3.Dot(clear.position - landing, heading) < -0.05f
                    || !controller.CanMoveDirectlyToNavigationPoint(clear.position, true))
                {
                    continue;
                }

                platformExitClearanceTarget = clear.position;
                platformExitClearanceUntil = Time.time + 0.75f;
                return;
            }
        }
    }

    public bool TryResolveSamePlatformPursuitDestination(Vector3 playerPosition, out Vector3 pursuitDestination)
    {
        pursuitDestination = playerPosition;
        InitializePlatformRegionState();
        if (!IsCurrentActorOnPlatform() || string.IsNullOrWhiteSpace(trackedPlatformRegionId))
        {
            return false;
        }

        if (!ResolveTargetPlatformState(trackedPlatformRegionId, playerPosition))
        {
            return false;
        }

        var region = HouseThreeRegionNavigation.Current;
        if (region != null)
        {
            var approachPoint = region.ReadChaseApproachPoint(playerPosition, true);
            if (approachPoint.node == null)
            {
                return false;
            }

            var origin = region.ReadSameSideNavigationPoint(transform.position, true, 1.25f, .6f);
            if (origin.node == null || origin.node.Area != approachPoint.node.Area)
            {
                return false;
            }

            pursuitDestination = approachPoint.position;
        }

        return true;
    }

    private void InitializePlatformRegionState()
    {
        if (hasPlatformRegionState)
        {
            return;
        }

        IReadOnlyList<EnemyWindowTraversalRoute> routes = EnemyWindowTraversalRoute.ActiveRoutes;
        for (int i = 0; i < routes.Count; i++)
        {
            EnemyWindowTraversalRoute route = routes[i];
            if (route == null || !route.isActiveAndEnabled || string.IsNullOrWhiteSpace(route.platformRegionId))
            {
                continue;
            }

            trackedPlatformRegionId = route.platformRegionId;
            hasPlatformRegionState = true;
            isOnTrackedPlatformRegion = false;
            return;
        }
    }

    private bool IsCurrentActorOnPlatform()
    {
        InitializePlatformRegionState();
        if (HouseThreeRegionNavigation.Current != null && !IsMovementProtected)
        {
            isOnTrackedPlatformRegion = HouseThreeRegionNavigation.Current.ReadPlatformOwnership(transform.position, isOnTrackedPlatformRegion);
        }

        if (hasPlatformRegionState)
        {
            return isOnTrackedPlatformRegion;
        }

        return EnemyWindowTraversalRoute.IsPointOnAnyPlatformSide(transform.position);
    }

    private bool ResolveTargetPlatformState(string regionId, Vector3 targetPosition)
    {
        global::EnemyAIManager receiverValue1 = EnemyAIManager.Instance;
        LeonController player;
        if (!global::System.Object.ReferenceEquals(receiverValue1, null))
        {
            player = receiverValue1.PlayerTarget;
        }
        else
        {
            player = default;
        }

        if (player != null)
        {
            LeonWindowTraversal traversal = player.GetComponent<LeonWindowTraversal>();
            if (traversal != null && traversal.TryGetEnemyPlatformRegionState(regionId, out bool /* 是否跟踪的状态。 */ trackedState))
            {
                return trackedState;
            }
        }

        return EnemyNavigationElevatedWalkableVolume.ContainsBoundaryRegionPoint(regionId, targetPosition);
    }

    void Update()
    {
        CacheComponents();
        if (controller == null)
        {
            return;
        }

        if (HasActiveLadderTraversal)
        {
            TickLadderTraversal();
            return;
        }

        if (controller.IsDead)
        {
            ReleaseDelayedWindowToken(GameArchitecture.ReleaseReason.Cancel);
            CancelTraversal(false);
            return;
        }

        TickDelayedWindowTokenRelease();

        if ((IsActive || traversalHandoffResumePending) && !controller.motionExecutor.Valid(traversalMotionToken))
        {
            CancelTraversal(false);
            return;
        }

        if (currentRoute != null && !currentRoute.TraversalValid(windowToken) || currentDropRoute != null && !currentDropRoute.TraversalValid(jumpLandToken))
        {
            CancelTraversal(false);
            return;
        }

        if (IsActive)
        {
            UpdateSpecialTraversal();
            if (IsActive)
            {
                controller.SetMovementMode(EnemyMovementMode.TraversalCodeDriven);
                global::EnemyAIManager receiverValue3 = EnemyAIManager.Instance;
                if (!global::System.Object.ReferenceEquals(receiverValue3, null))
                {
                    receiverValue3.ReleaseCombatReservation(controller);
                }
            }

            return;
        }

    }

    void LateUpdate()
    {
        if (HasActiveLadderTraversal)
        {
            ApplyLadderContacts();
            return;
        }

        if (TryReadLadderApproach(out _))
        {
            if (CanBeginLadderTraversal())
            {
                controller.actionCoordinator.RequestAction(GameArchitecture.ActionKind.Traversal, nameof(EnemyWindowTraversal));
            }
            return;
        }

        if (controller == null || controller.IsDead)
        {
            traversalHandoffResumePending = false;
            ReleaseDelayedWindowToken(GameArchitecture.ReleaseReason.Cancel);
            return;
        }

        TickDelayedWindowTokenRelease();

        if (traversalHandoffResumePending)
        {
            if (controller == null || !controller.motionExecutor.Valid(traversalMotionToken))
            {
                CancelTraversal(false);
                return;
            }

            if (controller.IsDead || controller.HasPendingHit || controller.CurrentState == VillagerState.Staggered)
            {
                traversalHandoffResumePending = false;
                traversalHandoffUntil = float.NegativeInfinity;
                if (!controller.IsDead)
                {
                    controller.CompleteTraversalAndResumeChase();
                }

                return;
            }

            CommitTraversalPose(traversalHandoffPosition, traversalHandoffRotation);
            controller.SetMovementMode(EnemyMovementMode.TraversalCodeDriven);
            global::EnemyAIManager receiverValue4 = EnemyAIManager.Instance;
            if (!global::System.Object.ReferenceEquals(receiverValue4, null))
            {
                receiverValue4.ReleaseCombatReservation(controller);
            }

            if (Time.time < traversalHandoffUntil)
            {
                return;
            }

            traversalHandoffResumePending = false;
            controller.CompleteTraversalAndResumeChase();
        }

        if (IsActive)
        {
            controller.SetMovementMode(EnemyMovementMode.TraversalCodeDriven);
            global::EnemyAIManager receiverValue5 = EnemyAIManager.Instance;
            if (!global::System.Object.ReferenceEquals(receiverValue5, null))
            {
                receiverValue5.ReleaseCombatReservation(controller);
            }

            return;
        }

        bool receivedReactiveHit = controller.HasPendingHit && !previousPendingHit;
        previousPendingHit = controller.HasPendingHit;
        LeonController player = controller.Player;
        if (receivedReactiveHit && player != null && !HasPendingWindowPriority())
        {
            Vector3 hitNormal = player.transform.position - transform.position;
            if (TryBeginDropFromHit(hitNormal))
            {
                return;
            }
        }

        if (controller.CurrentState == VillagerState.Chase && player != null)
        {
            if (TryReadPlatformExitClearance(out _))
            {
                ClearPendingRoute();
                ClearPendingDropPlan();
                return;
            }

            if (TryResolveSamePlatformPursuitDestination(player.transform.position, out _))
            {
                ClearPendingRoute();
                ClearPendingDropPlan();
                return;
            }

            if (TryResolveSpecialPursuitDestination(player.transform.position, out _))
            {
                if (hasPendingDropPlan)
                {
                    TryBeginPendingDropTraversal();
                }
                else
                {
                    TryBeginPendingWindowTraversal();
                }

                // 未抵达入口或正在排队时，同样保持当前路线所有权；实际导航写入统一由 RefreshChaseDestination 负责。
                return;
            }

            ClearPendingRoute();
            ClearPendingDropPlan();
        }
        else
        {
            ClearPendingRoute();
            ClearPendingDropPlan();
        }

        Vector3 movementDirection;
        if (agent != null)
        {
            movementDirection = agent.desiredDirection;
        }
        else
        {
            movementDirection = transform.forward;
        }

        if (!HasPendingWindowPriority())
        {
            TryBeginDropAfterMovement(movementDirection);
        }
    }

    private bool HasPendingWindowPriority()
    {
        return hasPendingPlan && pendingPlan.route != null;
    }

    void OnDisable()
    {
        FinishLadderTraversal(false, "角色停用");
        if (controller != null)
        {
            var site = VillageLadderSite.GetAssignment(controller);
            if (site != null)
            {
                site.ClearAssignment(controller, "角色停用");
            }
        }

        blockedWindows.Clear();
        windowRetreatUntil = 0f;
        ReleaseDelayedWindowToken(GameArchitecture.ReleaseReason.Deactivate);
        CancelTraversal(false);
    }

    public bool TryResolveSpecialPursuitDestination(Vector3 targetPosition, out Vector3 destination)
    {
        if (controller != null && controller.HasSiegeBreachOrder)
        {
            destination = default;
            return false;
        }
        if (TryReadLadderApproach(out destination))
        {
            return true;
        }
        // 普通更新和帧尾执行必须共用同一优先级，不能互相清除路线。
        // 仅当外平台角色已逼近窗台准备翻回屋内时才保留原回屋计划，否则优先跳落追击地面目标。
        bool closeToPendingWindow = hasPendingPlan && pendingPlan.route != null
            && HorizontalDistance(transform.position, pendingPlan.sourceGround) <= 1.2f;
        if (closeToPendingWindow && IsCurrentActorOnPlatform() && TryResolvePursuitDestination(targetPosition, out destination))
        {
            ClearPendingDropPlan();
            return true;
        }

        if (TryResolveDropPursuitDestination(targetPosition, out destination))
        {
            ClearPendingRoute();
            ClearRegionWindowRoute();
            return true;
        }

        if (TryResolvePursuitDestination(targetPosition, out destination))
        {
            windowRetreatUntil = 0f;
            return true;
        }
        if (Time.time < windowRetreatUntil && controller != null && controller.CurrentState == VillagerState.Chase)
        {
            destination = windowRetreatPoint;
            return true;
        }
        return false;
    }

    private void ClearRegionWindowRoute()
    {
        regionSelectWindow.ClearValue();
        generalSelectWindow.ClearValue();
    }

    internal void ResetStalledPursuitPlans()
    {
        if (IsActive)
        {
            return;
        }

        ClearPendingRoute();
        ClearPendingDropPlan();
        ClearRegionWindowRoute();
        windowRetreatUntil = 0f;
    }

    internal void CancelPendingSiegeDetour()
    {
        ClearPendingRoute();
        ClearPendingDropPlan();
        ClearRegionWindowRoute();
        windowRetreatUntil = 0f;
    }

    /// <summary>供对象池归还与复用时重置窗口通行、梯子占位及平台区域缓存。</summary>
    internal void ResetForPool()
    {
        blockedWindows.Clear();
        windowRetreatUntil = 0f;
        hasPlatformRegionState = false;
        trackedPlatformRegionId = null;
        isOnTrackedPlatformRegion = false;
        pendingWindowDestinationOnPlatform = false;
        hasPendingPlan = false;
        hasPendingDropPlan = false;
        ClearPendingRoute();
        ClearPendingDropPlan();
        ClearRegionWindowRoute();
        ReleaseDelayedWindowToken(GameArchitecture.ReleaseReason.Cancel);
        CancelTraversal(false);
    }
    public bool TryResolvePursuitDestination(Vector3 targetPosition, out Vector3 pursuitDestination)
    {
        pursuitDestination = targetPosition;
        CacheComponents();
        if (controller == null || controller.IsDead || controller.IsQTEControlled || controller.HasPendingCrawl || controller.HasPendingStandUp || IsMovementProtected)
        {
            ClearPendingRoute();
            return false;
        }

        if (HouseThreeRegionNavigation.Current == null)
        {
            ClearPendingRoute();
            return false;
        }

        bool outside = IsCurrentActorOnPlatform();
        bool targetOutside = ResolveTargetPlatformState(trackedPlatformRegionId, targetPosition);
        if (outside || targetOutside)
        {
            var approachPoint = HouseThreeRegionNavigation.Current.ReadChaseApproachPoint(targetPosition, targetOutside);
            if (approachPoint.node != null)
            {
                targetPosition = approachPoint.position;
            }
        }

        if ((!outside && !targetOutside) || !regionSelectWindow.Select(controller, targetPosition, outside, targetOutside, blockedWindows, out var /* 方案。 */ plan))
        {
            if (generalSelectWindow.SelectGeneral(controller, targetPosition, blockedWindows, out var otherPlan))
            {
                return RegisterWindowEntryPoint(otherPlan, out pursuitDestination);
            }
            ClearPendingRoute();
            return false;
        }

        return RegisterWindowEntryPoint(plan, out pursuitDestination);
    }

    private readonly RegionWindowRouting regionSelectWindow = new RegionWindowRouting();
    private readonly RegionWindowRouting generalSelectWindow = new RegionWindowRouting();
    private readonly Dictionary<EnemyWindowTraversalRoute, float> blockedWindows = new();
    private float windowApproachBest;
    private float windowProgressAt;
    private VillagerController windowQueueLeader;
    private Vector3 windowQueueLeaderPosition;
    private int windowQueueIndex = -1;
    private Vector3 windowRetreatPoint;
    private float windowRetreatUntil;
    private bool RegisterWindowEntryPoint(EnemyWindowTraversalPlan bestPlan, out Vector3 pursuitDestination)
    {
        if (hasPendingPlan && pendingPlan.route != bestPlan.route)
        {
            global::EnemyWindowTraversalRoute receiverValue7 = pendingPlan.route;
            if (!global::System.Object.ReferenceEquals(receiverValue7, null))
            {
                receiverValue7.CancelWait(controller);
            }
        }

        if (!hasPendingPlan || pendingPlan.route != bestPlan.route || pendingPlan.sourceSideSign != bestPlan.sourceSideSign)
        {
            windowApproachBest = HorizontalDistance(transform.position, bestPlan.sourceGround);
            windowProgressAt = Time.time;
            windowQueueLeader = null;
            windowQueueIndex = -1;
        }
        pendingPlan = bestPlan;
        hasPendingPlan = true;
        Vector3 waitingPoint = bestPlan.route.RegisterAndGetWaitingPoint(controller, bestPlan);
        if (HorizontalDistance(waitingPoint, bestPlan.sourceGround) < 0.35f
            && HorizontalDistance(transform.position, bestPlan.sourceGround) < 1.15f
            && bestPlan.route.CanEnterWindowQueue(controller)
            && controller.CanMoveDirectlyToNavigationPoint(bestPlan.sourceGround, true))
        {
            // 队首已与窗台处于同一踏面，保留真实入口，避免投影回较远的寻路节点。
            pursuitDestination = bestPlan.sourceGround;
            return true;
        }
        if (controller.TryResolveReachableNavigationPoint(waitingPoint, out Vector3 /* 解算后的等待中点。 */ resolvedWaitingPoint) && HorizontalDistance(resolvedWaitingPoint, waitingPoint) <= maximumRouteProjectionDistance)
        {
            pursuitDestination = resolvedWaitingPoint;
        }
        else
        {
            if (bestPlan.route.CanEnterWindowQueue(controller))
            {
                pursuitDestination = bestPlan.sourceGround;
            }
            else
            {
                // 队尾超出踏面时留在当前支撑点，避免多个角色同时挤向窗沿。
                pursuitDestination = transform.position;
            }
        }

        return true;
    }

    public bool TryResolveDropPursuitDestination(Vector3 targetPosition, out Vector3 pursuitDestination)
    {
        pursuitDestination = targetPosition;
        CacheComponents();
        if (controller == null || controller.IsDead || controller.IsQTEControlled || controller.HasPendingCrawl
            || controller.HasPendingStandUp || IsActive || !ShouldPursueByDrop(targetPosition))
        {
            ClearPendingDropPlan();
            return false;
        }

        EnemyPlatformDropPlan bestPlan = default;
        Vector3 bestApproach = default;
        float bestScore = float.MaxValue;
        foreach (EnemyPlatformDropRoute route in EnemyPlatformDropRoute.ActiveRoutes)
        {
            if (route == null || !route.isActiveAndEnabled || !route.TryBuildPlan(controller, targetPosition, out EnemyPlatformDropPlan plan))
            {
                continue;
            }

            float allowedSourceLevelDiff = Mathf.Max(route.maximumSourceLevelDifference, 1.45f);
            if (!controller.TryResolveReachableNavigationPoint(plan.sourceGround, out Vector3 approach)
                || HorizontalDistance(approach, plan.sourceGround) > maximumRouteProjectionDistance
                || Mathf.Abs(approach.y - plan.sourceGround.y) > allowedSourceLevelDiff)
            {
                continue;
            }

            bool keepsConfirmedRoute = hasPendingDropPlan && pendingDropPlan.route == route;
            // 入口与实际起跳踏面分开。只有同一片外平台才允许沿网格绕过屋脊和木桥拐角。
            var regions = HouseThreeRegionNavigation.Current;
            bool sharesPlatformSurface = regions != null
                && regions.TreadRegion(transform.position) == VillageTraversalRegion.SecondFloorOuterPlatform
                && regions.TreadRegion(approach) == VillageTraversalRegion.SecondFloorOuterPlatform;
            if (!keepsConfirmedRoute && !sharesPlatformSurface && !controller.CanMoveDirectlyToNavigationPoint(approach, true))
            {
                continue;
            }

            int activeQueueLoad = route.ReadActiveQueueLoad(controller);
            float queueDiversionPenalty = activeQueueLoad * 1.8f;
            float score = HorizontalDistance(transform.position, approach) + HorizontalDistance(targetPosition, plan.landingGround) + queueDiversionPenalty;
            if (keepsConfirmedRoute)
            {
                score -= route.queueSpacing;
            }
            if (score < bestScore)
            {
                bestPlan = plan;
                bestApproach = approach;
                bestScore = score;
            }
        }

        if (bestPlan.route == null)
        {
            ClearPendingDropPlan();
            return false;
        }

        if (hasPendingDropPlan && pendingDropPlan.route != bestPlan.route && pendingDropPlan.route != null)
        {
            pendingDropPlan.route.CancelWait(controller);
        }

        pendingDropPlan = bestPlan;
        pendingDropApproach = bestApproach;
        hasPendingDropPlan = true;
        pursuitDestination = bestApproach;
        Vector3 waitingPoint = bestPlan.route.RegisterAndGetWaitingPoint(controller, bestPlan, bestApproach);
        float allowedWaitingLevelDiff = Mathf.Max(bestPlan.route.maximumSourceLevelDifference, 1.45f);
        if (waitingPoint != bestApproach
            && controller.TryResolveReachableNavigationPoint(waitingPoint, out Vector3 resolvedWaitingPoint)
            && HorizontalDistance(resolvedWaitingPoint, waitingPoint) <= maximumRouteProjectionDistance
            && Mathf.Abs(resolvedWaitingPoint.y - bestPlan.sourceGround.y) <= allowedWaitingLevelDiff)
        {
            pursuitDestination = resolvedWaitingPoint;
        }
        return true;
    }

    public bool TryBeginPendingDropTraversal()
    {
        if (IsActive || !hasPendingDropPlan || pendingDropPlan.route == null)
        {
            return IsActive;
        }

        EnemyPlatformDropRoute route = pendingDropPlan.route;
        float captureDistance = route.captureDistance;
        bool agentStoppedAtApproach = agent != null
            && (agent.CurrentPathState == PathAgentState.Arrived || agent.CurrentPathState == PathAgentState.Failed)
            && HorizontalDistance(agent.Destination, pendingDropApproach) <= 0.45f;
        if (agentStoppedAtApproach)
        {
            // 寻路代理提前停止或被同伴挤偏时，将捕获半径放宽至超过双敌最小间距，避免死锁在房檐。
            float widenedCapture = 0.95f;
            if (agent != null && agent.waypointReachedRadius > widenedCapture)
            {
                widenedCapture = agent.waypointReachedRadius;
            }
            captureDistance = Mathf.Max(captureDistance, widenedCapture);
        }

        float allowedLevelDiff = Mathf.Max(route.maximumSourceLevelDifference, 1.45f);
        float horizontalToApproach = HorizontalDistance(transform.position, pendingDropApproach);
        bool canReachApproach = controller.CanMoveDirectlyToNavigationPoint(pendingDropApproach, true)
            || (agentStoppedAtApproach && horizontalToApproach <= 0.95f);
        if (horizontalToApproach > captureDistance
            || Mathf.Abs(transform.position.y - pendingDropPlan.sourceGround.y) > allowedLevelDiff
            || !canReachApproach
            || !RequestJumpLandOccupancy(route))
        {
            return false;
        }

        EnemyPlatformDropPlan plan = pendingDropPlan;
        currentDropRoute = route;
        hasPendingDropPlan = false;
        pendingDropPlan = default;
        pendingDropApproach = default;
        if (TryBeginDrop(plan.travelDirection, plan.landingProbe))
        {
            return true;
        }

        route.ReleaseTraversal(jumpLandToken, GameArchitecture.ReleaseReason.Cancel);
        currentDropRoute = null;
        return false;
    }

    private bool ShouldPursueByDrop(Vector3 targetPosition)
    {
        InitializePlatformRegionState();
        bool targetOnPlatform;
        if (hasPlatformRegionState)
        {
            targetOnPlatform = ResolveTargetPlatformState(trackedPlatformRegionId, targetPosition);
        }
        else
        {
            targetOnPlatform = EnemyWindowTraversalRoute.IsPointOnAnyPlatformSide(targetPosition);
        }

        float levelDifference = transform.position.y - targetPosition.y;
        return IsCurrentActorOnPlatform() && (!targetOnPlatform || levelDifference >= minimumDropHeight)
            && levelDifference >= minimumDropHeight * .75f;
    }

    public bool UpdateSpecialTraversal()
    {
        if (!IsActive)
        {
            return false;
        }

        if (controller == null || controller.IsDead)
        {
            CancelTraversal(false);
            return false;
        }

        float deltaTime = Mathf.Max(0f, Time.deltaTime);
        switch (phase)
        {
            case TraversalPhase.Window:
                UpdateWindowTraversal();
                break;
            case TraversalPhase.DropStart:
                UpdateDropMotion(deltaTime);
                if (Time.time - phaseStartedTime >= dropStartDuration)
                {
                    BeginDropFallAnimation();
                }

                break;
            case TraversalPhase.DropFall:
                UpdateDropMotion(deltaTime);
                if (nativeDropFall == null)
                {
                    LoopCurrentClipIfNeeded();
                }
                break;
            case TraversalPhase.DropLanding:
                if (Time.time - phaseStartedTime >= dropLandingDuration)
                {
                    CompleteTraversal();
                }

                break;
        }

        return IsActive;
    }

    public bool TryBeginPendingWindowTraversal()
    {
        if (IsActive || !hasPendingPlan || pendingPlan.route == null)
        {
            return IsActive;
        }
        if (controller == null)
        {
            ClearPendingRoute();
            return false;
        }

        EnemyWindowTraversalRoute route = pendingPlan.route;
        float distance = HorizontalDistance(transform.position, pendingPlan.sourceGround);
        if (distance < windowApproachBest - .12f)
        {
            windowApproachBest = distance;
            windowProgressAt = Time.time;
        }

        bool queued = !route.CanEnterWindowQueue(controller);
        float captureDistance = Mathf.Max(0.45f, route.captureDistance);
        if (agent != null && agent.CurrentPathState == PathAgentState.Arrived
            && controller.CanMoveDirectlyToNavigationPoint(pendingPlan.sourceGround, true))
        {
            captureDistance = Mathf.Max(captureDistance, maximumRouteProjectionDistance);
        }
        else if (agent != null && agent.CurrentPathState == PathAgentState.Failed && !queued
            && distance <= .75f && controller.CanMoveDirectlyToNavigationPoint(pendingPlan.sourceGround, true))
        {
            captureDistance = .75f;
        }

        if (queued)
        {
            bool hasAlternativeWindow = HasUnblockedAlternativeWindow(route);
            if (route.TryReadQueueLeader(controller, out VillagerController leader, out int queueIndex))
            {
                bool changedLeader = leader != windowQueueLeader;
                bool advancedInQueue = windowQueueIndex >= 0 && queueIndex >= 0 && queueIndex < windowQueueIndex;
                bool leaderMoved = (leader.transform.position - windowQueueLeaderPosition).sqrMagnitude >= .08f * .08f;
                // 晋升队首或更换领队时必定重置等待计时；仅前人微移受是否有替代空闲窗约束。
                if (changedLeader || advancedInQueue || (!hasAlternativeWindow && leaderMoved))
                {
                    // 前人正在接近或通过窗口时，队伍本身也在取得进展。
                    windowProgressAt = Time.time;
                    windowQueueLeaderPosition = leader.transform.position;
                }
                else if (leaderMoved)
                {
                    windowQueueLeaderPosition = leader.transform.position;
                }
                windowQueueLeader = leader;
                windowQueueIndex = queueIndex;
            }
            return DelayPendingWindow("窗口队首或占用尚未释放", distance);
        }
        if (distance > captureDistance)
        {
            return DelayPendingWindow("无法接到翻窗起点", distance);
        }
        if (Mathf.Abs(transform.position.y - pendingPlan.sourceGround.y) > route.maximumSourceLevelDifference)
        {
            return DelayPendingWindow("翻窗起点不在当前踏面", distance);
        }
        if (!TryResolveNativeWindowLanding(ref pendingPlan))
        {
            return DelayPendingWindow("翻窗落点受阻", distance);
        }
        if (!RequestWindowOccupancy(route))
        {
            return DelayPendingWindow("翻窗占用未获准", distance);
        }

        if (enableTraversalDiagnostic)
        {
            ReportTraversalDiagnostic("开始翻窗", $"路线={route.name}", true);
        }
        windowRetreatUntil = 0f;
        BeginWindowTraversal(pendingPlan);
        return true;
    }

    private bool DelayPendingWindow(string reason, float distance)
    {
        bool pathFailed = agent != null && agent.CurrentPathState == PathAgentState.Failed;
        bool landingBlocked = string.Equals(reason, "翻窗落点受阻", System.StringComparison.Ordinal);
        bool queueWaiting = string.Equals(reason, "窗口队首或占用尚未释放", System.StringComparison.Ordinal);
        float waitLimit = 1.25f;
        if (landingBlocked)
        {
            waitLimit = 1.10f;
        }
        else if (queueWaiting)
        {
            if (HasUnblockedAlternativeWindow(pendingPlan.route))
            {
                waitLimit = 0.90f;
            }
            else
            {
                waitLimit = 1.50f;
            }
        }

        if (Time.time - windowProgressAt < waitLimit || distance > 3f && !pathFailed)
        {
            return false;
        }

        var plan = pendingPlan;
        bool isGeneralWindow = string.IsNullOrEmpty(plan.route.platformRegionId);
        bool hasAlternativeWindow = HasUnblockedAlternativeWindow(plan.route);
        if (!isGeneralWindow && !hasAlternativeWindow)
        {
            // 同区域没有其他可用且空闲的替代窗时，禁止拉黑最后一个可达窗口，也禁止向后倒退堵塞通道。
            windowProgressAt = Time.time;
            windowRetreatUntil = 0f;
            return false;
        }

        float blockDuration = 2.5f;
        if (isGeneralWindow)
        {
            blockDuration = 6.0f;
        }
        else if (landingBlocked)
        {
            blockDuration = 3.5f;
        }
        blockedWindows[plan.route] = Time.time + blockDuration;
        if (enableTraversalDiagnostic)
        {
            ReportTraversalDiagnostic("重新选择通路", $"路线={plan.route.name}，原因={reason}，距离={distance:F2}", true);
        }

        windowRetreatUntil = 0f;
        ClearPendingRoute();
        ClearRegionWindowRoute();
        return false;
    }

    private bool HasUnblockedAlternativeWindow(EnemyWindowTraversalRoute excludedRoute)
    {
        if (excludedRoute == null || string.IsNullOrEmpty(excludedRoute.platformRegionId))
        {
            return false;
        }

        bool sourceOnPlatform = IsCurrentActorOnPlatform();
        IReadOnlyList<EnemyWindowTraversalRoute> routes = EnemyWindowTraversalRoute.ActiveRoutes;
        for (int i = 0; i < routes.Count; i++)
        {
            EnemyWindowTraversalRoute candidate = routes[i];
            if (candidate == null || candidate == excludedRoute || !candidate.isActiveAndEnabled)
            {
                continue;
            }

            if (candidate.platformRegionId != excludedRoute.platformRegionId)
            {
                continue;
            }

            if (candidate.windowPoint == null || candidate.windowPoint.IsBarricaded)
            {
                continue;
            }

            if (blockedWindows.TryGetValue(candidate, out float blockedUntil) && Time.time < blockedUntil)
            {
                continue;
            }

            if (!candidate.TryBuildPlanFromSide(controller, sourceOnPlatform, out EnemyWindowTraversalPlan candidatePlan, true))
            {
                continue;
            }

            if (candidate.ReadOccupiedAndWaitingCount(controller) == 0 && IsWindowLandingClear(candidatePlan))
            {
                return true;
            }
        }

        return false;
    }

    private bool TryFindWindowRetreat(EnemyWindowTraversalPlan plan, float distance)
    {
        var region = HouseThreeRegionNavigation.Current;
        if (region == null || distance > 3f)
        {
            return false;
        }

        Vector3 origin = transform.position;
        Vector3 away = -plan.travelDirection;
        Vector3 lateral = Vector3.Cross(Vector3.up, away);
        VillageTraversalRegion localRegion = region.TreadRegion(origin);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            Vector3 offset = away;
            if (attempt == 1)
            {
                offset = (away + lateral).normalized;
            }
            else if (attempt == 2)
            {
                offset = (away - lateral).normalized;
            }

            Vector3 target = origin + offset * 1.25f;
            if (!controller.TryResolveReachableNavigationPoint(target, out Vector3 resolved)
                || HorizontalDistance(target, resolved) > .35f || Mathf.Abs(origin.y - resolved.y) > .28f
                || region.TreadRegion(resolved) != localRegion || !controller.CanMoveDirectlyToNavigationPoint(resolved, true))
            {
                continue;
            }
            windowRetreatPoint = resolved;
            return true;
        }
        return false;
    }

    public bool TryBeginDropAfterMovement(Vector3 movementDirection)
    {
        return CanBeginDrop() && TryBeginUnsupportedDrop();
    }

    internal bool TryBeginUnsupportedDrop()
    {
        if (IsActive || controller == null || controller.IsDead || controller.IsQTEControlled
            || controller.OwnsImpactGroundMotion || controller.IsNavigationTraversalProtected
            || controller.HasPendingCrawl || controller.HasPendingStandUp || controller.HasPhysicalEnemySupport())
        {
            return false;
        }

        return TryBeginDrop(transform.forward, transform.position, true);
    }

    public bool TryBeginDropFromHit(Vector3 hitNormal)
    {
        if (IsActive || !CanBeginDrop() || !IsCurrentActorOnPlatform())
        {
            return false;
        }

        Vector3 pushDirection = -hitNormal;
        pushDirection.y = 0f;
        if (pushDirection.sqrMagnitude <= 0.001f)
        {
            return false;
        }

        pushDirection.Normalize();
        Vector3 edgeProbe = transform.position + pushDirection * edgeProbeDistance;
        if (hasPlatformRegionState && !string.IsNullOrWhiteSpace(trackedPlatformRegionId) && EnemyNavigationElevatedWalkableVolume.ContainsBoundaryRegionPoint(trackedPlatformRegionId, edgeProbe))
        {
            return false;
        }

        if (HasGroundSupport(edgeProbe, supportProbeDistance))
        {
            return false;
        }

        return TryBeginDrop(pushDirection, edgeProbe);
    }

    public void CancelForDeath()
    {
        FinishLadderTraversal(false, "角色死亡");
        CancelTraversal(false);
    }

    private void BeginWindowTraversal(EnemyWindowTraversalPlan plan)
    {
        currentRoute = plan.route;
        hasPendingPlan = false;
        if (plan.route != null)
        {
            // 计算前缓存的左侧方案的来源侧边符号。
            int leftOperand11 = plan.sourceSideSign;
            // 分支选出的1。
            int selectedValue10;
            if (plan.route.platformSideSign >= 0)
            {
                selectedValue10 = 1;
            }
            else
            {
                selectedValue10 = -1;
            }

            pendingWindowDestinationOnPlatform = leftOperand11 != (selectedValue10);
        }
        else
        {
            pendingWindowDestinationOnPlatform = false;
        }

        if (plan.route != null && !string.IsNullOrEmpty(plan.route.platformRegionId))
        {
            trackedPlatformRegionId = plan.route.platformRegionId;
        }

        motionStart = transform.position;
        motionDestination = plan.destinationGround;
        motionStartRotation = transform.rotation;
        motionRotation = plan.facingRotation;
        Vector3 center = plan.route.windowPoint.OpeningCenterWorld;
        float sillTop = center.y - plan.route.windowPoint.openingHeight * 0.5f;
        motionControl = (motionStart + motionDestination) * 0.5f;
        float desiredApex = Mathf.Max(Mathf.Max(motionStart.y, motionDestination.y), sillTop + windowArcClearance);
        motionControl.y = desiredApex * 2f - (motionStart.y + motionDestination.y) * 0.5f;
        BeginTraversalState();
        phase = TraversalPhase.Window;
        phaseStartedTime = Time.time;
        if (BeginNativeWindow(plan))
        {
            return;
        }

        // 分支选出的敌人通行动画资源库的生效的窗口攀爬穿过。
        global::UnityEngine.AnimationClip selectedValue13;
        if (EnemyTraversalAnimationLibrary.Active != null)
        {
            selectedValue13 = EnemyTraversalAnimationLibrary.Active.windowClimbThrough;
        }
        else
        {
            selectedValue13 = null;
        }

        PlayTraversalClip(selectedValue13);
    }

    private void UpdateWindowTraversal()
    {
        if (nativeWindowMixer.IsValid())
        {
            UpdateNativeWindow();
            return;
        }

        float duration;
        if (currentRoute != null)
        {
            duration = Mathf.Max(0.1f, currentRoute.traversalDuration);
        }
        else
        {
            duration = 1.07f;
        }

        float rawProgress = Mathf.Clamp01((Time.time - phaseStartedTime) / duration);
        float motionProgress = Mathf.InverseLerp(windowMotionStartNormalizedTime, Mathf.Max(windowMotionStartNormalizedTime + 0.01f, windowMotionEndNormalizedTime), rawProgress);
        float smoothedProgress = motionProgress * motionProgress * (3f - 2f * motionProgress);
        float remaining = 1f - smoothedProgress;
        Vector3 position = remaining * remaining * motionStart + 2f * remaining * smoothedProgress * motionControl + smoothedProgress * smoothedProgress * motionDestination;
        float rotationDuration = Mathf.Max(0.01f, animationBlendDuration);
        float rotationProgress = Mathf.Clamp01((Time.time - phaseStartedTime) / rotationDuration);
        Quaternion rotation = Quaternion.Slerp(motionStartRotation, motionRotation, rotationProgress);
        if (CommitTraversalPose(position, rotation))
        {
            FractureWindowOnCrossing(position);
        }
        if (rawProgress >= 1f)
        {
            CommitTraversalPose(motionDestination, motionRotation);
            traversalHandoffPosition = motionDestination;
            traversalHandoffRotation = motionRotation;
            traversalHandoffUntil = Time.time + 0.02f;
            traversalHandoffResumePending = true;
            CompleteTraversal();
        }
    }

    private void FractureWindowOnCrossing(Vector3 position)
    {
        if (currentRoute == null || currentRoute.windowPoint == null)
        {
            return;
        }

        WindowTraversalPoint window = currentRoute.windowPoint;
        if (window.fracture == null || window.fracture.IsBroken)
        {
            return;
        }

        Vector3 direction = motionRotation * Vector3.forward;
        if (Vector3.Dot(position - window.OpeningCenterWorld, direction) >= -0.18f)
        {
            window.fracture.Fracture(window.OpeningCenterWorld, direction);
        }
    }

    private bool TryBeginDrop(Vector3 horizontalDirection, Vector3 landingProbePosition, bool alreadyAirborne = false)
    {
        float dropHeight = minimumDropHeight;
        if (alreadyAirborne)
        {
            dropHeight = .12f;
        }

        if (!TryFindDropLanding(landingProbePosition, dropHeight, out Vector3 /* 落地位置。 */ landingPosition))
        {
            return false;
        }

        horizontalDirection.y = 0f;
        if (horizontalDirection.sqrMagnitude <= 0.001f)
        {
            horizontalDirection = transform.forward;
        }

        horizontalDirection.Normalize();
        float gravity = Mathf.Max(0.01f, dropGravity);
        float verticalDrop = Mathf.Max(0f, transform.position.y - landingPosition.y);
        float fallDuration = (dropInitialUpwardSpeed + Mathf.Sqrt(dropInitialUpwardSpeed * dropInitialUpwardSpeed + 2f * gravity * verticalDrop)) / gravity;
        Vector3 horizontalOffset = landingPosition - transform.position;
        horizontalOffset.y = 0f;
        ClearPendingRoute();
        motionRotation = Quaternion.LookRotation(horizontalDirection, Vector3.up);
        dropHorizontalVelocity = horizontalOffset / Mathf.Max(0.1f, fallDuration);
        dropVerticalSpeed = dropInitialUpwardSpeed;
        dropLandingPosition = landingPosition;
        BeginTraversalState();
        if (alreadyAirborne)
        {
            dropVerticalSpeed = 0f;
            dropHorizontalVelocity = Vector3.zero;
            BeginDropFallAnimation();
            return true;
        }

        phase = TraversalPhase.DropStart;
        phaseStartedTime = Time.time;
        // 分支选出的敌人通行动画资源库的生效的掉落跳跃起始。
        global::UnityEngine.AnimationClip selectedValue15;
        if (EnemyTraversalAnimationLibrary.Active != null)
        {
            selectedValue15 = EnemyTraversalAnimationLibrary.Active.dropJumpStart;
        }
        else
        {
            selectedValue15 = null;
        }

        if (nativeDropStart != null)
        {
            PlayTraversalClip(nativeDropStart, dropStartDuration);
        }
        else
        {
            PlayTraversalClip(selectedValue15);
        }
        return true;
    }

    private void BeginDropFallAnimation()
    {
        phase = TraversalPhase.DropFall;
        phaseStartedTime = Time.time;
        // 分支选出的敌人通行动画资源库的生效的掉落下落循环。
        global::UnityEngine.AnimationClip selectedValue16;
        if (EnemyTraversalAnimationLibrary.Active != null)
        {
            selectedValue16 = EnemyTraversalAnimationLibrary.Active.dropFallLoop;
        }
        else
        {
            selectedValue16 = null;
        }

        if (nativeDropFall != null)
        {
            PlayTraversalClip(nativeDropFall, 0f);
        }
        else
        {
            PlayTraversalClip(selectedValue16);
        }
    }

    private void UpdateDropMotion(float deltaTime)
    {
        dropVerticalSpeed -= dropGravity * deltaTime;
        Vector3 position = transform.position;
        position += dropHorizontalVelocity * deltaTime;
        position.y += dropVerticalSpeed * deltaTime;
        if (dropVerticalSpeed <= 0f && position.y <= dropLandingPosition.y
            || Time.time - phaseStartedTime >= 1.65f)
        {
            CommitTraversalPose(dropLandingPosition, motionRotation);
            BeginDropLanding();
            return;
        }

        CommitTraversalPose(position, motionRotation);
    }

    private void BeginDropLanding()
    {
        phase = TraversalPhase.DropLanding;
        if (AudioManager.HasInstance)
        {
            AudioManager.Instance.PlayBodyGround(transform, false, Physics.DefaultRaycastLayers);
        }
        phaseStartedTime = Time.time;
        // 分支选出的敌人通行动画资源库的生效的掉落落地。
        global::UnityEngine.AnimationClip selectedValue17;
        if (EnemyTraversalAnimationLibrary.Active != null)
        {
            selectedValue17 = EnemyTraversalAnimationLibrary.Active.dropLanding;
        }
        else
        {
            selectedValue17 = null;
        }

        if (nativeDropLanding != null)
        {
            PlayTraversalClip(nativeDropLanding, dropLandingDuration);
        }
        else
        {
            PlayTraversalClip(selectedValue17);
        }
    }

    private void BeginTraversalState(bool keepMovementCollider = false)
    {
        ReleaseDelayedWindowToken(GameArchitecture.ReleaseReason.Complete);
        CacheComponents();
        controller.PrepareForSpecialTraversal();
        global::EnemyAIManager receiverValue18 = EnemyAIManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue18, null))
        {
            receiverValue18.ReleaseCombatReservation(controller);
        }

        controller.SetMovementMode(EnemyMovementMode.TraversalCodeDriven);
        traversalMotionToken = controller.motionExecutor.CurrentToken;
        previousMovementColliderEnabled = movementCollider != null && movementCollider.enabled;
        if (movementCollider != null && !keepMovementCollider)
        {
            movementCollider.enabled = false;
        }
    }

    private void CompleteTraversal()
    {
        EnemyWindowTraversalRoute completedRoute = currentRoute;
        EnemyPlatformDropRoute completedDropRoute = currentDropRoute;
        bool completedWindow = phase == TraversalPhase.Window;
        bool completedDrop = phase == TraversalPhase.DropStart || phase == TraversalPhase.DropFall || phase == TraversalPhase.DropLanding;
        bool destinationOnPlatform = pendingWindowDestinationOnPlatform;
        if (completedWindow)
        {
            CommitTraversalPose(motionDestination, motionRotation);
            traversalHandoffPosition = motionDestination;
            traversalHandoffRotation = motionRotation;
            traversalHandoffUntil = Time.time + Mathf.Max(0.02f, windowHandoffDuration);
            traversalHandoffResumePending = true;
        }

        currentRoute = null;
        currentDropRoute = null;
        phase = TraversalPhase.None;
        pendingWindowDestinationOnPlatform = false;
        StopTraversalClip();
        if (movementCollider != null)
        {
            movementCollider.enabled = previousMovementColliderEnabled;
        }

        Physics.SyncTransforms();

        if (agent != null && agent.enabled)
        {
            agent.InvalidatePursuitResolutionCache();
            agent.ResetPath();
        }

        ReleaseDelayedWindowToken(GameArchitecture.ReleaseReason.Complete);
        if (completedWindow && completedRoute != null)
        {
            // 延后释放窗口占用至交接完成且开始脱离落点，避免后续敌人同一帧误判落点受阻并拉黑窗口。
            delayedReleaseWindowRoute = completedRoute;
            delayedReleaseWindowToken = windowToken;
            delayedReleaseWindowOrigin = motionDestination;
            delayedReleaseWindowUntil = Time.time + Mathf.Max(0.02f, windowHandoffDuration) + 0.45f;
        }
        else if (completedRoute != null)
        {
            completedRoute.ReleaseTraversal(windowToken, GameArchitecture.ReleaseReason.Complete);
        }

        global::EnemyPlatformDropRoute receiverValue21 = completedDropRoute;
        bool? optionalValue22;
        if (!global::System.Object.ReferenceEquals(receiverValue21, null))
        {
            optionalValue22 = receiverValue21.ReleaseTraversal(jumpLandToken, GameArchitecture.ReleaseReason.Complete);
        }
        else
        {
            optionalValue22 = default;
        }

        if (completedRoute != null)
        {
            if (!string.IsNullOrEmpty(completedRoute.platformRegionId))
            {
                trackedPlatformRegionId = completedRoute.platformRegionId;
                hasPlatformRegionState = true;
                isOnTrackedPlatformRegion = destinationOnPlatform;
            }
            else if (HouseThreeRegionNavigation.Current != null)
            {
                isOnTrackedPlatformRegion = HouseThreeRegionNavigation.Current.ReadPlatformOwnership(transform.position, false);
            }
            if (isOnTrackedPlatformRegion)
            {
                BeginPlatformExitClearance();
                if (agent != null && agent.enabled)
                {
                    agent.RequestImmediateRepath();
                }
            }

            ClearRegionWindowRoute();
        }
        else if (completedDrop && hasPlatformRegionState)
        {
            isOnTrackedPlatformRegion = false;
        }

        if (controller == null || controller.IsDead)
        {
            return;
        }

        controller.ClearStaleSawmanIntroTauntAfterTraversal();

        if (completedDrop)
        {
            global::EnemyAIManager receiverValue23 = EnemyAIManager.Instance;
            if (!global::System.Object.ReferenceEquals(receiverValue23, null))
            {
                receiverValue23.InvalidatePursuitDestination(controller);
            }
        }

        if (!completedWindow)
        {
            controller.CompleteTraversalAndResumeChase();
        }

        if (completedRoute != null && enableTraversalDiagnostic)
        {
            ReportTraversalDiagnostic("完成翻窗", $"路线={completedRoute.name}，" + $"当前位置平台={isOnTrackedPlatformRegion}", true);
        }
    }

    private void TickDelayedWindowTokenRelease()
    {
        if (delayedReleaseWindowRoute == null)
        {
            return;
        }

        bool interrupted = controller == null || controller.IsDead || controller.HasPendingHit || controller.IsQTEControlled;
        if (interrupted)
        {
            ReleaseDelayedWindowToken(GameArchitecture.ReleaseReason.Cancel);
            return;
        }

        if (traversalHandoffResumePending)
        {
            return;
        }

        bool movedAway = HorizontalDistance(transform.position, delayedReleaseWindowOrigin) >= 0.65f;
        if (movedAway || Time.time >= delayedReleaseWindowUntil)
        {
            ReleaseDelayedWindowToken(GameArchitecture.ReleaseReason.Complete);
        }
    }

    private void ReleaseDelayedWindowToken(GameArchitecture.ReleaseReason reason)
    {
        if (delayedReleaseWindowRoute != null)
        {
            delayedReleaseWindowRoute.ReleaseTraversal(delayedReleaseWindowToken, reason);
            delayedReleaseWindowRoute = null;
            delayedReleaseWindowToken = default;
            delayedReleaseWindowUntil = 0f;
        }
    }

    private void CancelTraversal(bool resumeMovement)
    {
        bool wasActive = IsActive;
        traversalHandoffResumePending = false;
        traversalHandoffUntil = float.NegativeInfinity;
        platformExitClearanceUntil = 0f;
        ReleaseDelayedWindowToken(GameArchitecture.ReleaseReason.Cancel);
        if (movementCollider != null && wasActive)
        {
            movementCollider.enabled = previousMovementColliderEnabled;
        }

        if (agent != null && agent.enabled && wasActive)
        {
            agent.InvalidatePursuitResolutionCache();
            agent.ResetPath();
        }

        if (currentRoute != null)
        {
            currentRoute.ReleaseTraversal(windowToken, GameArchitecture.ReleaseReason.Cancel);
        }

        currentRoute = null;
        if (currentDropRoute != null)
        {
            currentDropRoute.ReleaseTraversal(jumpLandToken, GameArchitecture.ReleaseReason.Cancel);
        }

        currentDropRoute = null;
        ClearPendingRoute();
        ClearPendingDropPlan();
        ClearRegionWindowRoute();
        phase = TraversalPhase.None;
        StopTraversalClip();
        if (!wasActive || controller == null || controller.IsDead)
        {
            return;
        }

        if (!resumeMovement)
        {
            if (!HasActiveLadderTraversal && !controller.IsQTEControlled
                && controller.CurrentMovementMode == EnemyMovementMode.TraversalCodeDriven)
            {
                controller.SetMovementMode(EnemyMovementMode.StandingPathRootMotion);
            }

            return;
        }

        controller.SetMovementMode(EnemyMovementMode.StandingPathRootMotion);
    }

    private void ClearPendingRoute()
    {
        if (hasPendingPlan)
        {
            global::EnemyWindowTraversalRoute receiverValue24 = pendingPlan.route;
            if (!global::System.Object.ReferenceEquals(receiverValue24, null))
            {
                receiverValue24.CancelWait(controller);
            }
        }

        pendingPlan = default;
        hasPendingPlan = false;
    }

    private void ClearPendingDropPlan()
    {
        if (hasPendingDropPlan)
        {
            global::EnemyPlatformDropRoute receiverValue25 = pendingDropPlan.route;
            if (!global::System.Object.ReferenceEquals(receiverValue25, null))
            {
                receiverValue25.CancelWait(controller);
            }
        }

        pendingDropPlan = default;
        pendingDropApproach = default;
        hasPendingDropPlan = false;
    }

    private bool CanBeginDrop()
    {
        if (controller == null || controller.IsDead || controller.IsQTEControlled || controller.OwnsImpactGroundMotion
            || controller.HasPendingCrawl || controller.HasPendingStandUp)
        {
            return false;
        }

        return controller.CurrentState == VillagerState.Chase || controller.CurrentState == VillagerState.Staggered;
    }

    private bool HasGroundSupport(Vector3 position, float distance)
    {
        // 与普通追击的足底支撑尺度一致，避免木板窄缝被误认成平台边缘。
        float supportRadius;
        if (movementCollider != null)
        {
            supportRadius = Mathf.Clamp(movementCollider.radius * Mathf.Max(Mathf.Abs(transform.lossyScale.x), Mathf.Abs(transform.lossyScale.z)) * 0.5f, 0.05f, 0.175f);
        }
        else
        {
            supportRadius = 0.1f;
        }

        RaycastHit[] hits = windowHits.SphereCast(position + Vector3.up * 0.25f, supportRadius, Vector3.down, Mathf.Max(0.1f, distance) + 0.25f, ~0, QueryTriggerInteraction.Ignore, out int hitCount);
        for (int i = 0; i < hitCount; i++)
        {
            Collider candidate = hits[i].collider;
            if (candidate == null || candidate.transform.IsChildOf(transform) || candidate.GetComponentInParent<VillagerController>() != null || candidate.GetComponentInParent<LeonController>() != null || hits[i].normal.y < 0.45f)
            {
                continue;
            }

            return true;
        }

        // 球体起点局部嵌入坡面时，球检测可能没有有效法线；足底仍有地面就不能跳落。
        hits = windowHits.Raycast(position + Vector3.up * 0.25f, Vector3.down, Mathf.Max(0.1f, distance) + 0.25f, ~0, QueryTriggerInteraction.Ignore, out hitCount);
        for (int i = 0; i < hitCount; i++)
        {
            Collider candidate = hits[i].collider;
            if (candidate == null || candidate.transform.IsChildOf(transform) || candidate.GetComponentInParent<VillagerController>() != null || candidate.GetComponentInParent<LeonController>() != null || hits[i].normal.y < 0.45f || hits[i].point.y > position.y + 0.05f)
            {
                continue;
            }

            return true;
        }

        return false;
    }

    private bool TryFindDropLanding(Vector3 probePosition, float minimumHeight, out Vector3 landingPosition)
    {
        landingPosition = default;
        Vector3 origin = probePosition + Vector3.up * 0.5f;
        RaycastHit[] hits = windowHits.Raycast(origin, Vector3.down, maximumDropProbeDistance, ~0, QueryTriggerInteraction.Ignore, out int hitCount);
        float nearestDistance = float.MaxValue;
        bool found = false;
        for (int i = 0; i < hitCount; i++)
        {
            Collider candidate = hits[i].collider;
            if (candidate == null || candidate.transform.IsChildOf(transform) || hits[i].normal.y < 0.45f || hits[i].distance >= nearestDistance)
            {
                continue;
            }

            // 落点只能采用场景地面，不能落在先跳下去的敌人或玩家头顶。
            if (candidate.GetComponentInParent<VillagerController>() != null || candidate.GetComponentInParent<LeonController>() != null)
            {
                continue;
            }

            nearestDistance = hits[i].distance;
            landingPosition = hits[i].point;
            found = true;
        }

        // 上层有踏面时不能越过它，把楼下命中当作跳落目标。
        return found && transform.position.y - landingPosition.y >= minimumHeight;
    }

    private void PlayTraversalClip(AnimationClip clip, float duration = 0f)
    {
        StopTraversalClip();
        if (controller != null && controller.animationPresenter != null)
        {
            clip = controller.animationPresenter.ResolveClipForSkeleton(animator, clip);
        }
        if (animator == null || clip == null)
        {
            return;
        }

        animationGraph = PlayableGraph.Create("敌人特殊通行动画");
        animationGraph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
        clipPlayable = AnimationClipPlayable.Create(animationGraph, clip);
        if (duration > 0.01f)
        {
            clipPlayable.SetSpeed(clip.length / duration);
        }
        clipPlayable.SetApplyFootIK(false);
        clipPlayable.SetApplyPlayableIK(false);
        AnimationPlayableOutput output = AnimationPlayableOutput.Create(animationGraph, "敌人特殊通行动画输出", animator);
        output.SetSourcePlayable(clipPlayable);
        animationGraph.Play();
    }

    private void LoopCurrentClipIfNeeded()
    {
        if (!animationGraph.IsValid() || !clipPlayable.IsValid())
        {
            return;
        }

        double duration;
        if (clipPlayable.GetAnimationClip() != null)
        {
            duration = clipPlayable.GetAnimationClip().length;
        }
        else
        {
            duration = 0d;
        }

        if (duration <= 0.01d || clipPlayable.GetTime() < duration)
        {
            return;
        }

        clipPlayable.SetTime(clipPlayable.GetTime() % duration);
    }

    private void StopTraversalClip()
    {
        if (animationGraph.IsValid())
        {
            animationGraph.Destroy();
        }

        clipPlayable = default;
        nativeWindowMixer = default;
    }

    private void CacheComponents()
    {
        if (controller == null)
        {
            controller = GetComponent<VillagerController>();
        }

        if (agent == null)
        {
            agent = GetComponent<PathAgent>();
        }

        if (animator == null)
        {
            animator = GetComponent<Animator>();
        }

        if (movementCollider == null)
        {
            movementCollider = GetComponent<CapsuleCollider>();
        }
    }

    private static float HorizontalDistance(Vector3 first, Vector3 second)
    {
        first.y = 0f;
        second.y = 0f;
        return Vector3.Distance(first, second);
    }

    private void ReportTraversalDiagnostic(string stage, string details, bool force = false)
    {
        if (!enableTraversalDiagnostic)
        {
            return;
        }

        string message = $"{stage}|{details}";
        if (!force && message == lastTraversalDiagnostic && Time.time < nextTraversalDiagnosticTime)
        {
            return;
        }

        lastTraversalDiagnostic = message;
        nextTraversalDiagnosticTime = Time.time + Mathf.Max(0.1f, traversalDiagnosticInterval);
        Debug.Log($"[敌人翻窗诊断][{gameObject.name}][帧{Time.frameCount}] " + $"{stage}：{details}", this);
    }
}
