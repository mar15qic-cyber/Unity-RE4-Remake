using UnityEngine;

/// <summary>
/// 里昂窗口翻越控制器。
/// 负责窗口尺寸、窗台高度、路径与落点校验，并在全身动作期间接管刚体运动。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(LeonController))]
public class LeonWindowTraversal : MonoBehaviour
{
    [Header("组件引用")]
    public LeonController controller;
    public LeonCombat combat;
    /// <summary>当前玩家动画动作协调器。</summary>
    public LeonAnimationActionCoordinator coordinator;
    public LeonWeaponVisualController weaponVisualController;
    public Animator animator;
    public Rigidbody body;
    [UnityEngine.Serialization.FormerlySerializedAs("运动执行")]
    [UnityEngine.InspectorName("运动执行")]
    public LeonActionMotionDriver motionExecutor;
    [Tooltip("当前地图的窗口、楼层与外平台归属。")]
    public HouseThreeRegionNavigation platformNavigation;
    private GameArchitecture.MotionControlToken traversalMotion;
    public RE4RThirdPersonCamera dropCamera;
    [Header("高落差着地")]
    [Range(0.05f, 0.25f)]
    public float dropTransitionDuration = 0.09f;
    [Range(0.1f, 0.5f)]
    public float landingPredictionLeadTime = 0.28f;
    [Min(0.02f)]
    public float landingContactDistance = 0.12f;
    [Min(0.1f)]
    public float landingVelocityDamping = 12f;
    public CapsuleCollider bodyCollider;
    [Header("窗口资格")]
    [Min(0.1f)]
    public float minimumOpeningWidth = 0.8f;
    [Min(0.1f)]
    public float minimumOpeningHeight = 1f;
    [Min(0f)]
    public float minimumSillHeight = 0.55f;
    [Min(0.1f)]
    public float maximumSillHeight = 1.25f;
    [Min(0.05f)]
    public float maximumWallThickness = 0.65f;
    [Range(0f, 90f)]
    public float maximumFacingAngle = 45f;
    [Min(0f)]
    public float maximumLandingHeightDifference = 1f;
    [Header("运动轨迹")]
    [Min(0.1f)]
    public float traversalDuration = 1.07f;
    [Min(0f)]
    public float arcClearance = 0.18f;
    [Range(3, 12)]
    public int pathValidationSamples = 7;
    [Min(0.5f)]
    public float traversalCapsuleHeight = 1.05f;
    [Min(0.1f)]
    public float requestTimeout = 1.5f;
    [Min(0.5f)]
    public float traversalTimeout = 3f;
    private bool isOnEnemyPlatformRegion;
    private WindowTraversalPoint activeWindow;
    private TraversalPlan activePlan;
    private bool requestPending;
    private bool traversalStarted;
    private bool movementCompleted;
    private float requestStartedTime;
    private RE4.ChapterOne.ChapterOnePairMotion traversalTracks;
    private float traversalStartedTime;
    private int activeTransactionId;
    private bool eventsBound;
    private bool previousKinematic;
    private bool previousUseGravity;
    /// <summary>前一次身体碰撞体是否启用。</summary>
    private bool previousBodyColliderEnabled;
    private bool hasDeferredHit;
    private TraversalMotionPhase motionPhase;
    private bool gameplayReleased;
    private bool traversalPhysicsCaptured;
    /// <summary>是否已经申请本次落地动作。</summary>
    private bool landingActionRequested;
    private float fastestDownwardVelocity;
    private float landingRollElapsed;
    private float dropStartedTime;
    private LeonHitDirection deferredHitDirection;
    private LeonHitIntensity deferredHitIntensity;
    public bool IsTraversing => requestPending || traversalStarted;

    /// <summary>玩家翻窗动作当前阶段。</summary>
    private enum TraversalMotionPhase
    {
        None,
        Climbing,
        Falling,
        Landing
    }

    private struct TraversalPlan
    {
        public Vector3 startPosition;
        public Vector3 controlPosition;
        public Vector3 endPosition;
        public Vector3 landingPosition;
        public Vector3 travelDirection;
        public Quaternion facingRotation;
        public bool automaticDrop;
        public float dropHeight;
        public RE4.ChapterOne.ChapterOnePairMotion.Track track;
        public float trackEndTime;
    }

    void Start()
    {
        CacheComponents();
        BindEvents();
    }

    public bool TryGetEnemyPlatformRegionState(string regionId, out bool isOnPlatform)
    {
        isOnPlatform = false;
        if (platformNavigation == null || string.IsNullOrWhiteSpace(regionId) ||
            platformNavigation.outerPlatformIdentifier != regionId)
        {
            return false;
        }

        if (!IsTraversing)
        {
            RefreshPlatformOwnership();
        }

        isOnPlatform = isOnEnemyPlatformRegion;
        return true;
    }

    private void RefreshPlatformOwnership()
    {
        if (platformNavigation != null)
        {
            isOnEnemyPlatformRegion = platformNavigation.ReadPlatformOwnership(transform.position, isOnEnemyPlatformRegion);
        }
    }

    void OnEnable()
    {
        if (coordinator != null)
        {
            BindEvents();
        }
    }

    void OnDisable()
    {
        UnbindEvents();
        if (IsTraversing)
        {
            FinishTraversal(false);
        }
    }

    void Update()
    {
        if (requestPending && Time.time - requestStartedTime > requestTimeout)
        {
            global::LeonAnimationActionCoordinator receiverValue2 = coordinator;
            bool? optionalValue3;
            if (!global::System.Object.ReferenceEquals(receiverValue2, null))
            {
                optionalValue3 = receiverValue2.CancelTraversal();
            }
            else
            {
                optionalValue3 = default;
            }

            FinishTraversal(false);
            return;
        }

        float activeTraversalTimeout = traversalTimeout;
        if (activePlan.automaticDrop)
        {
            activeTraversalTimeout = Mathf.Max(traversalTimeout, 6f);
        }

        if (traversalStarted && Time.time - traversalStartedTime > activeTraversalTimeout)
        {
            global::LeonAnimationActionCoordinator receiverValue4 = coordinator;
            bool? optionalValue5;
            if (!global::System.Object.ReferenceEquals(receiverValue4, null))
            {
                optionalValue5 = receiverValue4.CancelTraversal();
            }
            else
            {
                optionalValue5 = default;
            }

            FinishTraversal(false);
        }
    }

    void FixedUpdate()
    {
    // 固定帧由 LeonController 统一调度，避免移动系统在同一帧改写下落速度。
    }

    public bool HandleFixedUpdate()
    {
        if (requestPending)
        {
            return true;
        }

        if (gameplayReleased)
        {
            return false;
        }

        if (!traversalStarted)
        {
            return false;
        }

        if (motionPhase == TraversalMotionPhase.Climbing)
        {
            // duration（持续时间）：使用位置：作为 Mathf.Max(float, float) 的参数、LeonWindowTraversal.HandleFixedUpdate()。
            float elapsed = Time.time - traversalStartedTime;
            float progress;
            if (activePlan.track != null)
            {
                progress = Mathf.Clamp01(elapsed / activePlan.trackEndTime);
                Vector3 position = SampleTraversalPosition(activePlan, progress);
                CommitWindowFracture(elapsed, position);
                SetBodyPose(position, activePlan.facingRotation);
            }
            else
            {
                float duration = traversalDuration;
                if (activePlan.automaticDrop && activeWindow != null)
                {
                    duration *= Mathf.Clamp(activeWindow.automaticDropReleaseNormalizedTime, 0.5f, 0.95f);
                }

                progress = Mathf.Clamp01(elapsed / Mathf.Max(0.1f, duration));
                MoveAlongPlan(progress, elapsed);
            }
            if (progress >= 1f)
            {
                if (activePlan.automaticDrop)
                {
                    BeginAutomaticDrop();
                }
                else
                {
                    ReleaseNormalTraversalGameplay();
                }
            }
        }
        else if (motionPhase == TraversalMotionPhase.Falling)
        {
            UpdateAutomaticFall();
        }
        else if (motionPhase == TraversalMotionPhase.Landing)
        {
            UpdateLandingRecovery();
        }

        return true;
    }

    private void CommitWindowFracture(float elapsed, Vector3 nextPosition)
    {
        if (coordinator == null || motionExecutor == null || activeWindow == null ||
            activeWindow.fracture == null || activeWindow.fracture.IsBroken ||
            coordinator.CurrentFullBodyTransactionId != activeTransactionId || !motionExecutor.TokenValid(traversalMotion))
        {
            return;
        }

        // 0372 以前肩穿窗。根轨提前到窗面时也要在提交位移前结算玻璃。
        float contactTime = 10f / 60f;
        float contactHeight = -0.20f;
        if (activePlan.automaticDrop)
        {
            contactTime = 14f / 60f;
            contactHeight = 0.08f;
        }

        Vector3 opening = activeWindow.OpeningCenterWorld;
        float approachDistance = Vector3.Dot(opening - nextPosition, activePlan.travelDirection);
        // 在角色和镜头进入窗洞前结算玻璃，保留较早的动画接触帧。
        if (elapsed < contactTime && approachDistance > 0.48f)
        {
            return;
        }

        Vector3 across = activePlan.facingRotation * Vector3.right;
        Vector3 point = activeWindow.OpeningCenterWorld + across * 0.32f + Vector3.up * contactHeight;
        activeWindow.fracture.Fracture(point, activePlan.travelDirection);
    }

    private int previewFrame = -1;
    private WindowTraversalPoint previewWindow;
    private TraversalPlan previewPlan;

    public bool CanTraverse(WindowTraversalPoint window)
    {
        if (window == null || window.IsPassageReservedByOther(this))
        {
            return false;
        }

        if (!TryBuildPlan(window, out var plan))
        {
            return false;
        }
        previewFrame = Time.frameCount;
        previewWindow = window;
        previewPlan = plan;
        return true;
    }

    public bool TryStartTraversal(WindowTraversalPoint window)
    {
        CacheComponents();
        BindEvents();
        TraversalPlan plan;
        if (window != null && previewFrame == Time.frameCount && previewWindow == window)
        {
            plan = previewPlan;
        }
        else if (!TryBuildPlan(window, out plan))
        {
            return false;
        }

        if (coordinator == null || combat == null || !window.TryReservePassage(this))
        {
            return false;
        }

        combat.InterruptForQTE();
        controller.ResetMovementInputForWindow();
        controller.SetLookInput(Vector2.zero);
        controller.SetFreeLooking(false);
        activeWindow = window;
        activePlan = plan;
        requestPending = true;
        traversalStarted = false;
        movementCompleted = false;
        requestStartedTime = Time.time;
        hasDeferredHit = false;
        LeonAnimatorDriver animationDriver = GetComponent<LeonAnimatorDriver>();
        if (animationDriver != null && plan.track != null)
        {
            animationDriver.PrepareWindowClimb(plan.automaticDrop && !window.isFence, window.isFence);
        }

        if (!coordinator.RequestTraversal())
        {
            if (animationDriver != null)
            {
                animationDriver.PrepareWindowClimb(false);
            }
            ClearActiveTraversal();
            return false;
        }

        activeTransactionId = coordinator.CurrentFullBodyTransactionId;
        if (motionExecutor != null)
        {
            traversalMotion = motionExecutor.AuthorizeMotion(GameArchitecture.MotionSource.Traversal, activeTransactionId);
        }
        else
        {
            traversalMotion = default;
        }

        controller.ChangeState(LeonState.Traversing);
        global::LeonWeaponVisualController receiverValue7 = weaponVisualController;
        if (!global::System.Object.ReferenceEquals(receiverValue7, null))
        {
            receiverValue7.SetTraversalWeaponVisible(false);
        }

        return true;
    }

    public void QueueDeferredHit(LeonHitDirection direction)
    {
        QueueDeferredHit(direction, LeonHitIntensity.Light);
    }

    public void QueueDeferredHit(LeonHitDirection direction, LeonHitIntensity hitIntensity)
    {
        if (!IsTraversing)
        {
            return;
        }

        hasDeferredHit = true;
        deferredHitDirection = direction;
        deferredHitIntensity = hitIntensity;
    }

    private bool TryBuildPlan(WindowTraversalPoint window, out TraversalPlan plan)
    {
        plan = default;
        CacheComponents();
        if (window == null || controller == null || body == null)
        {
            return false;
        }

        if (!controller.NewPipelineValid || IsTraversing)
        {
            return false;
        }

        if (!controller.CanAct() || controller.IsBusy)
        {
            return false;
        }

        if (coordinator != null && (coordinator.HasActiveFullBodyAction || coordinator.HasActiveWeaponAction || coordinator.WaitingForWeaponExit))
        {
            return false;
        }

        if (window.openingWidth < minimumOpeningWidth || window.openingHeight < minimumOpeningHeight || window.wallThickness > maximumWallThickness)
        {
            return false;
        }

        Vector3 center = window.OpeningCenterWorld;
        Vector3 normal = window.NormalWorld;
        int sideSign = ResolveTraversalSourceSide(window);
        if (!window.isFence)
        {
            Vector3 fromOpening = body.position - center;
            float depth = Mathf.Abs(Vector3.Dot(fromOpening, normal));
            float lateral = Mathf.Abs(Vector3.Dot(fromOpening, Vector3.Cross(Vector3.up, normal).normalized));
            if (depth > Mathf.Min(window.interactRange, window.wallThickness * .5f + window.approachOffset + .42f)
                || lateral > window.openingWidth * .5f + .12f)
            {
                return false;
            }
        }

        if (!window.allowBothDirections && sideSign < 0)
        {
            return false;
        }

        Vector3 travelDirection = -normal * sideSign;
        travelDirection.y = 0f;
        if (travelDirection.sqrMagnitude < 0.001f)
        {
            return false;
        }

        travelDirection.Normalize();
        Vector3 facing = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
        if (facing.sqrMagnitude < 0.001f)
        {
            facing = travelDirection;
        }

        facing.Normalize();
        if (Vector3.Angle(facing, travelDirection) > window.ResolveMaximumFacingAngle(maximumFacingAngle))
        {
            return false;
        }

        if (!TryFindGround(window, window.GetApproachProbePosition(sideSign), out Vector3 /* 来源地面。 */ sourceGround))
        {
            return false;
        }

        if (!TryFindGround(window, window.GetLandingProbePosition(sideSign), out Vector3 /* 目的地地面。 */ destinationGround))
        {
            return false;
        }

        Vector3 startPosition = GetRootPositionOnGround(sourceGround);
        Vector3 landingPosition = GetRootPositionOnGround(destinationGround);
        if (Vector3.Distance(transform.position, startPosition) > window.interactRange)
        {
            return false;
        }

        float sillTop = center.y - window.openingHeight * 0.5f;
        float sillHeight = sillTop - sourceGround.y;
        if (sillHeight < minimumSillHeight || sillHeight > maximumSillHeight)
        {
            return false;
        }

        float descendingHeight = sourceGround.y - destinationGround.y;
        bool automaticDrop = window.enableAutomaticDropLanding && descendingHeight >= window.minimumAutomaticDropHeight;
        float allowedHeightDifference = window.ResolveMaximumLandingHeightDifference(maximumLandingHeightDifference);
        if (!automaticDrop && Mathf.Abs(destinationGround.y - sourceGround.y) > allowedHeightDifference)
        {
            return false;
        }

        if (!HasStandingClearance(landingPosition, window))
        {
            return false;
        }

        Vector3 endPosition = landingPosition;
        if (automaticDrop)
        {
            Vector3 release = window.GetAutomaticDropReleasePosition(sideSign);
            endPosition = new Vector3(release.x, startPosition.y - 0.08f, release.z);
        }

        Vector3 controlPosition = (startPosition + endPosition) * 0.5f;
        float desiredApex = Mathf.Max(Mathf.Max(startPosition.y, endPosition.y), sillTop + arcClearance);
        controlPosition.y = desiredApex * 2f - (startPosition.y + endPosition.y) * 0.5f;
        plan = new TraversalPlan
        {
            startPosition = startPosition,
            controlPosition = controlPosition,
            endPosition = endPosition,
            landingPosition = landingPosition,
            travelDirection = travelDirection,
            facingRotation = Quaternion.LookRotation(travelDirection, Vector3.up),
            automaticDrop = automaticDrop,
            dropHeight = Mathf.Max(0f, descendingHeight)
        };
        ResolveTraversalTrack(ref plan, window);
        if (window.isFence && plan.track == null)
        {
            return false;
        }

        if (!window.isFence && !automaticDrop && plan.track != null)
        {
            Vector3 rollProbe = window.GetLandingProbePosition(sideSign) + travelDirection * 0.9f;
            if (TryFindGround(window, rollProbe, out Vector3 rollGround) &&
                Mathf.Abs(rollGround.y - destinationGround.y) <= 0.22f)
            {
                TraversalPlan rollPlan = plan;
                rollPlan.landingPosition = GetRootPositionOnGround(rollGround);
                rollPlan.endPosition = rollPlan.landingPosition;
                if (HasStandingClearance(rollPlan.landingPosition, window) && IsPathClear(rollPlan, window))
                {
                    plan = rollPlan;
                    return true;
                }
            }
        }

        return IsPathClear(plan, window);
    }

    private void ResolveTraversalTrack(ref TraversalPlan plan, WindowTraversalPoint point)
    {
        LeonAnimatorDriver driver = GetComponent<LeonAnimatorDriver>();
        if (driver == null || !driver.HasNativeWindowVariants || (point.isFence && !driver.HasFenceVault))
        {
            return;
        }

        if (traversalTracks == null)
        {
            traversalTracks = Resources.Load<RE4.ChapterOne.ChapterOnePairMotion>(
                RE4.ChapterOne.ChapterOnePairMotion.ResourceName);
        }

        string clipName = "LeonTraverse_0372";
        int endFrame = 126;
        if (plan.automaticDrop && point.isFence)
        {
            clipName = "LeonTraverse_0370";
            endFrame = 48;
        }
        else if (plan.automaticDrop)
        {
            clipName = "LeonTraverse_0375";
            endFrame = 40;
        }
        else if (point.isFence)
        {
            clipName = "LeonTraverse_0370";
            endFrame = 100;
        }

        if (traversalTracks != null && traversalTracks.TryGetNamedTrack(clipName, out plan.track))
        {
            plan.trackEndTime = endFrame / plan.track.clip.frameRate;
        }
    }

    private static Vector3 SampleTraversalPosition(TraversalPlan plan, float progress)
    {
        Vector3 root = plan.track.Sample(progress * plan.trackEndTime).position;
        Vector3 end = plan.track.Sample(plan.trackEndTime).position;
        float along = Mathf.Clamp01(root.z / Mathf.Max(0.1f, end.z));
        Vector3 position = Vector3.Lerp(plan.startPosition, plan.endPosition, along);
        float lateral = Mathf.Clamp(root.x - end.x * along, -0.18f, 0.18f);
        return position + plan.facingRotation * new Vector3(lateral, root.y - end.y * along, 0f);
    }

    private int ResolveTraversalSourceSide(WindowTraversalPoint window)
    {
        // 斜窗的无限延伸平面会穿过室内。靠窗侧移时，即使没有越过墙体，
        // 点积也可能换号；有明确平台归属的窗口必须沿用已完成翻越的区域状态。
        EnemyWindowTraversalRoute route = window.GetComponent<EnemyWindowTraversalRoute>();
        if (route != null && route.isActiveAndEnabled && TryGetEnemyPlatformRegionState(route.platformRegionId, out bool /* 是否平台时的通知回调。 */ onPlatform))
        {
            int platformSign;
            if (route.platformSideSign >= 0)
            {
                platformSign = 1;
            }
            else
            {
                platformSign = -1;
            }

            if (onPlatform)
            {
                return platformSign;
            }
            else
            {
                return -platformSign;
            }
        }

        Vector3 normal = Vector3.ProjectOnPlane(window.NormalWorld, Vector3.up);
        Vector3 position;
        if (body != null)
        {
            position = body.position;
        }
        else
        {
            position = transform.position;
        }

        if (Vector3.Dot(position - window.OpeningCenterWorld, normal) >= 0f)
        {
            return 1;
        }
        else
        {
            return -1;
        }
    }

    private bool TryFindGround(WindowTraversalPoint window, Vector3 probePosition, out Vector3 groundPoint)
    {
        Vector3 origin = probePosition;
        origin.y = window.OpeningCenterWorld.y + window.openingHeight * 0.5f + window.groundProbeHeight;
        RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, window.groundProbeDistance, window.groundMask, QueryTriggerInteraction.Ignore);
        float nearestDistance = float.MaxValue;
        bool foundGround = false;
        groundPoint = default;
        for (int i = 0; i < hits.Length; i++)
        {
            Collider candidate = hits[i].collider;
            if (candidate == null)
            {
                continue;
            }

            if (candidate.transform.IsChildOf(transform))
            {
                continue;
            }

            // 墙体侧面和其他角色不能成为翻窗的落地承载面。
            if (hits[i].normal.y < 0.45f || candidate.GetComponentInParent<VillagerController>() != null || candidate.GetComponentInParent<LeonController>() != null)
            {
                continue;
            }

            if (window.ShouldIgnoreCollider(candidate))
            {
                continue;
            }

            if (hits[i].distance >= nearestDistance)
            {
                continue;
            }

            nearestDistance = hits[i].distance;
            groundPoint = hits[i].point;
            foundGround = true;
        }

        return foundGround;
    }

    private Vector3 GetRootPositionOnGround(Vector3 groundPoint)
    {
        float bottomOffset = 0f;
        if (bodyCollider != null && bodyCollider.direction == 1)
        {
            float scaledHeight = bodyCollider.height * Mathf.Abs(bodyCollider.transform.lossyScale.y);
            float bottomWorld = bodyCollider.transform.TransformPoint(bodyCollider.center).y - scaledHeight * 0.5f;
            bottomOffset = bottomWorld - transform.position.y;
        }

        return new Vector3(groundPoint.x, groundPoint.y - bottomOffset + 0.02f, groundPoint.z);
    }

    private bool HasStandingClearance(Vector3 rootPosition, WindowTraversalPoint window)
    {
        float radius = GetCapsuleRadius();
        float height = GetCapsuleHeight();
        GetCapsulePoints(rootPosition, height, radius, out Vector3 /* 底部。 */ bottom, out Vector3 /* 顶部。 */ top);
        Collider[] overlaps = Physics.OverlapCapsule(bottom, top, radius, window.obstacleMask, QueryTriggerInteraction.Ignore);
        return !ContainsBlockingCollider(overlaps, window);
    }

    private bool IsPathClear(TraversalPlan plan, WindowTraversalPoint window)
    {
        float radius = Mathf.Min(GetCapsuleRadius() * 0.9f, window.openingWidth * 0.5f - 0.06f);
        if (radius <= 0.05f)
        {
            return false;
        }

        float height = Mathf.Min(traversalCapsuleHeight, window.openingHeight - 0.06f);
        height = Mathf.Max(height, radius * 2f + 0.02f);
        int sampleCount = Mathf.Max(3, pathValidationSamples);
        for (int i = 1; i < sampleCount - 1; i++)
        {
            float progress = i / (float)(sampleCount - 1);
            Vector3 rootPosition = EvaluateQuadratic(plan, progress);
            // 窗口根轨沿地面移动，窗台净空按角色翻身经过的弧线验证。
            if (window.isFence && plan.track != null)
            {
                rootPosition = SampleTraversalPosition(plan, progress);
            }
            GetCapsulePoints(rootPosition, height, radius, out Vector3 /* 底部。 */ bottom, out Vector3 /* 顶部。 */ top);
            Collider[] overlaps = Physics.OverlapCapsule(bottom, top, radius, window.obstacleMask, QueryTriggerInteraction.Ignore);
            if (ContainsBlockingCollider(overlaps, window))
            {
                return false;
            }
        }

        return true;
    }

    private bool ContainsBlockingCollider(Collider[] overlaps, WindowTraversalPoint window)
    {
        for (int i = 0; i < overlaps.Length; i++)
        {
            Collider candidate = overlaps[i];
            if (candidate == null)
            {
                continue;
            }

            if (candidate.transform.IsChildOf(transform))
            {
                continue;
            }

            if (window.ShouldIgnorePathCollider(candidate))
            {
                continue;
            }

            return true;
        }

        return false;
    }

    private void GetCapsulePoints(Vector3 rootPosition, float height, float radius, out Vector3 bottom, out Vector3 top)
    {
        float rootToBottom = 0.04f;
        if (bodyCollider != null && bodyCollider.direction == 1)
        {
            float scaledHeight = bodyCollider.height * Mathf.Abs(bodyCollider.transform.lossyScale.y);
            float bottomWorld = bodyCollider.transform.TransformPoint(bodyCollider.center).y - scaledHeight * 0.5f;
            rootToBottom = Mathf.Max(0.02f, bottomWorld - transform.position.y + 0.04f);
        }

        float segment = Mathf.Max(0f, height - radius * 2f);
        bottom = rootPosition + Vector3.up * (rootToBottom + radius);
        top = bottom + Vector3.up * segment;
    }

    private float GetCapsuleRadius()
    {
        if (bodyCollider == null)
        {
            return 0.35f;
        }

        Vector3 scale = bodyCollider.transform.lossyScale;
        float radialScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
        return bodyCollider.radius * radialScale;
    }

    private float GetCapsuleHeight()
    {
        if (bodyCollider == null)
        {
            return 1.94f;
        }

        return bodyCollider.height * Mathf.Abs(bodyCollider.transform.lossyScale.y);
    }

    private void HandleTraversalEntered(AnimationActionTransaction transaction)
    {
        if (transaction.transactionId != activeTransactionId)
        {
            return;
        }

        if (transaction.fullBodyActionType != FullBodyActionType.WindowClimbThrough)
        {
            return;
        }

        if (!requestPending)
        {
            return;
        }

        requestPending = false;
        traversalStarted = true;
        movementCompleted = false;
        motionPhase = TraversalMotionPhase.Climbing;
        traversalStartedTime = Time.time;
        BeginTraversalPhysics();
        SetBodyPose(activePlan.startPosition, activePlan.facingRotation);
        if (dropCamera != null)
        {
            dropCamera.BeginWindowTraversalCamera(activeWindow);
        }
    }

    private void HandleTraversalCompleted(AnimationActionTransaction transaction)
    {
        if (!traversalStarted || transaction.transactionId != activeTransactionId)
        {
            return;
        }

        if (!activePlan.automaticDrop && transaction.fullBodyActionType == FullBodyActionType.WindowClimbThrough)
        {
            ReleaseNormalTraversalGameplay();
            return;
        }

        if (activePlan.automaticDrop && transaction.fullBodyActionType == FullBodyActionType.WindowDropLand
            && motionPhase == TraversalMotionPhase.Landing)
        {
            movementCompleted = true;
            global::RE4RThirdPersonCamera receiverValue12 = dropCamera;
            if (!global::System.Object.ReferenceEquals(receiverValue12, null))
            {
                receiverValue12.EndDropCamera();
            }
        }
    }

    private void HandleTraversalExited(AnimationActionTransaction transaction)
    {
        if (transaction.transactionId != activeTransactionId)
        {
            return;
        }

        FinishTraversal(true);
    }

    private void HandleTraversalInterrupted(AnimationActionTransaction transaction)
    {
        if (transaction.transactionId != activeTransactionId)
        {
            return;
        }

        FinishTraversal(false);
    }

    private void MoveAlongPlan(float progress, float elapsed)
    {
        Vector3 position = EvaluateQuadratic(activePlan, progress);
        CommitWindowFracture(elapsed, position);
        SetBodyPose(position, activePlan.facingRotation);
    }

    private void ReleaseNormalTraversalGameplay()
    {
        if (gameplayReleased || activePlan.automaticDrop)
        {
            return;
        }

        movementCompleted = true;
        SetBodyPose(activePlan.endPosition, activePlan.facingRotation);
        RefreshPlatformOwnership();

        EndTraversalPhysics();
        gameplayReleased = true;
        global::LeonWeaponVisualController receiverValue13 = weaponVisualController;
        if (!global::System.Object.ReferenceEquals(receiverValue13, null))
        {
            receiverValue13.SetTraversalWeaponVisible(true);
        }

        if (coordinator != null)
        {
            coordinator.RestoreTraversalGameplayState(activeTransactionId);
        }
        else if (controller != null && controller.currentState != LeonState.Dead)
        {
            controller.ChangeState(LeonState.Idle);
        }

        if (dropCamera != null)
        {
            dropCamera.EndWindowTraversalCamera(activeWindow, true);
        }
    }

    private void BeginAutomaticDrop()
    {
        if (activeWindow == null || body == null)
        {
            global::LeonAnimationActionCoordinator receiverValue14 = coordinator;
            bool? optionalValue15;
            if (!global::System.Object.ReferenceEquals(receiverValue14, null))
            {
                optionalValue15 = receiverValue14.CancelTraversal();
            }
            else
            {
                optionalValue15 = default;
            }

            FinishTraversal(false);
            return;
        }

        SetBodyPose(activePlan.endPosition, activePlan.facingRotation);
        if (!coordinator.AdvanceTraversalAction(FullBodyActionType.WindowDropFall, dropTransitionDuration))
        {
            global::LeonAnimationActionCoordinator receiverValue16 = coordinator;
            bool? optionalValue17;
            if (!global::System.Object.ReferenceEquals(receiverValue16, null))
            {
                optionalValue17 = receiverValue16.CancelTraversal();
            }
            else
            {
                optionalValue17 = default;
            }

            FinishTraversal(false);
            return;
        }

        if (bodyCollider != null)
        {
            bodyCollider.enabled = previousBodyColliderEnabled;
        }

        body.isKinematic = previousKinematic;
        body.useGravity = previousUseGravity;
        global::LeonActionMotionDriver receiverValue18 = motionExecutor;
        bool? optionalValue19;
        if (!global::System.Object.ReferenceEquals(receiverValue18, null))
        {
            optionalValue19 = receiverValue18.CommitAngleSpeed(traversalMotion, Vector3.zero);
        }
        else
        {
            optionalValue19 = default;
        }

        global::LeonActionMotionDriver receiverValue20 = motionExecutor;
        bool? optionalValue21;
        if (!global::System.Object.ReferenceEquals(receiverValue20, null))
        {
            optionalValue21 = receiverValue20.CommitSpeed(traversalMotion, activePlan.travelDirection * activeWindow.automaticDropHorizontalSpeed + Vector3.down * 0.2f);
        }
        else
        {
            optionalValue21 = default;
        }

        motionPhase = TraversalMotionPhase.Falling;
        landingActionRequested = false;
        fastestDownwardVelocity = body.linearVelocity.y;
        dropStartedTime = Time.time;
        global::RE4RThirdPersonCamera receiverValue22 = dropCamera;
        if (!global::System.Object.ReferenceEquals(receiverValue22, null))
        {
            receiverValue22.EndWindowTraversalCamera(activeWindow, true);
            receiverValue22.BeginDropCamera();
        }
    }

    private void UpdateAutomaticFall()
    {
        if (body == null || activeWindow == null)
        {
            return;
        }

        Vector3 velocity = body.linearVelocity;
        fastestDownwardVelocity = Mathf.Min(fastestDownwardVelocity, velocity.y);
        Vector3 horizontal = activePlan.travelDirection * activeWindow.automaticDropHorizontalSpeed;
        if (motionExecutor != null)
        {
            motionExecutor.CommitSpeed(traversalMotion, new Vector3(horizontal.x, velocity.y, horizontal.z));
        }

        if (!LeonDropContact.TryReadSupport(bodyCollider, transform, activeWindow, activeWindow.groundMask, 1.5f, out float distance))
        {
            return;
        }

        if (!landingActionRequested && LeonDropContact.IsLandingImminent(body, distance, landingPredictionLeadTime))
        {
            RequestLandingAction();
        }

        if (landingActionRequested && LeonDropContact.IsContact(body, distance, landingContactDistance))
        {
            CommitDropImpact();
        }
    }

    private void RequestLandingAction()
    {
        float blendDuration = Mathf.Min(dropTransitionDuration, 2f * Time.fixedDeltaTime);
        landingActionRequested = coordinator.AdvanceTraversalAction(FullBodyActionType.WindowDropLand, blendDuration);
    }

    private void CommitDropImpact()
    {
        motionPhase = TraversalMotionPhase.Landing;
        landingRollElapsed = LeonDropContact.RollContactTime;
        if (TryGetComponent<NativeActionAudio>(out var actionAudio))
        {
            actionAudio.PlayLandingContact(body.position, activeWindow.groundMask);
        }
        if (motionExecutor != null)
        {
            motionExecutor.CommitSpeed(traversalMotion, Vector3.zero);
        }

        if (dropCamera != null)
        {
            dropCamera.NotifyDropImpact(Mathf.Abs(fastestDownwardVelocity));
        }
    }

    private void UpdateLandingRecovery()
    {
        LeonDropContact.AdvanceRoll(body, motionExecutor, traversalMotion, coordinator, ref landingRollElapsed);
    }

    private static Vector3 EvaluateQuadratic(TraversalPlan plan, float progress)
    {
        float remaining = 1f - progress;
        return remaining * remaining * plan.startPosition + 2f * remaining * progress * plan.controlPosition + progress * progress * plan.endPosition;
    }

    private void SetBodyPose(Vector3 position, Quaternion rotation)
    {
        global::LeonActionMotionDriver receiverValue32 = motionExecutor;
        bool? optionalValue33;
        if (!global::System.Object.ReferenceEquals(receiverValue32, null))
        {
            optionalValue33 = receiverValue32.CommitTraversalPose(traversalMotion, position, rotation);
        }
        else
        {
            optionalValue33 = default;
        }
    }

    private void BeginTraversalPhysics()
    {
        traversalPhysicsCaptured = true;
        if (body != null)
        {
            previousKinematic = body.isKinematic;
            previousUseGravity = body.useGravity;
            global::LeonActionMotionDriver receiverValue34 = motionExecutor;
            bool? optionalValue35;
            if (!global::System.Object.ReferenceEquals(receiverValue34, null))
            {
                optionalValue35 = receiverValue34.CommitSpeed(traversalMotion, Vector3.zero);
            }
            else
            {
                optionalValue35 = default;
            }

            global::LeonActionMotionDriver receiverValue36 = motionExecutor;
            bool? optionalValue37;
            if (!global::System.Object.ReferenceEquals(receiverValue36, null))
            {
                optionalValue37 = receiverValue36.CommitAngleSpeed(traversalMotion, Vector3.zero);
            }
            else
            {
                optionalValue37 = default;
            }

            body.isKinematic = true;
            body.useGravity = false;
        }

        if (bodyCollider != null)
        {
            previousBodyColliderEnabled = bodyCollider.enabled;
            bodyCollider.enabled = false;
        }
    }

    private void EndTraversalPhysics()
    {
        if (!traversalPhysicsCaptured)
        {
            return;
        }

        if (bodyCollider != null)
        {
            bodyCollider.enabled = previousBodyColliderEnabled;
        }

        if (body != null)
        {
            body.isKinematic = previousKinematic;
            body.useGravity = previousUseGravity;
            global::LeonActionMotionDriver receiverValue38 = motionExecutor;
            bool? optionalValue39;
            if (!global::System.Object.ReferenceEquals(receiverValue38, null))
            {
                optionalValue39 = receiverValue38.CommitSpeed(traversalMotion, Vector3.zero);
            }
            else
            {
                optionalValue39 = default;
            }

            global::LeonActionMotionDriver receiverValue40 = motionExecutor;
            bool? optionalValue41;
            if (!global::System.Object.ReferenceEquals(receiverValue40, null))
            {
                optionalValue41 = receiverValue40.CommitAngleSpeed(traversalMotion, Vector3.zero);
            }
            else
            {
                optionalValue41 = default;
            }
        }

        traversalPhysicsCaptured = false;
    }

    private void FinishTraversal(bool reachedDestination)
    {
        bool wasActive = IsTraversing;
        int finishingTransactionId = activeTransactionId;
        if (!wasActive && finishingTransactionId <= 0)
        {
            return;
        }

        WindowTraversalPoint finishingWindow = activeWindow;
        bool shouldPlayDeferredHit = hasDeferredHit && controller != null && controller.currentState != LeonState.Dead;
        LeonHitDirection hitDirection = deferredHitDirection;
        LeonHitIntensity hitIntensity = deferredHitIntensity;
        if (traversalStarted)
        {
            if (reachedDestination && !gameplayReleased && !activePlan.automaticDrop)
            {
                SetBodyPose(activePlan.endPosition, activePlan.facingRotation);
            }

            if (reachedDestination)
            {
                RefreshPlatformOwnership();
            }

            EndTraversalPhysics();
        }

        global::RE4RThirdPersonCamera receiverValue43 = dropCamera;
        if (!global::System.Object.ReferenceEquals(receiverValue43, null))
        {
            receiverValue43.EndWindowTraversalCamera(finishingWindow, true);
            receiverValue43.EndDropCamera();
        }

        global::LeonWeaponVisualController receiverValue44 = weaponVisualController;
        if (!global::System.Object.ReferenceEquals(receiverValue44, null))
        {
            receiverValue44.SetTraversalWeaponVisible(true);
        }

        // 必须在通知协调器收尾前先清空本地翻越状态，防止中断事件回调重入触发无限递归。
        ClearActiveTraversal();

        if (coordinator != null && finishingTransactionId > 0)
        {
            coordinator.EndTraversalActionAndRestoreState(finishingTransactionId, !reachedDestination);
        }
        else if (controller != null && controller.currentState != LeonState.Dead)
        {
            controller.ChangeState(LeonState.Idle);
        }

        if (wasActive && shouldPlayDeferredHit)
        {
            controller.HandleDeferredTraversalHit(hitDirection, hitIntensity);
        }
    }

    private void ClearActiveTraversal()
    {
        global::LeonActionMotionDriver receiverValue45 = motionExecutor;
        if (!global::System.Object.ReferenceEquals(receiverValue45, null))
        {
            receiverValue45.ReleaseMotion(traversalMotion);
        }

        traversalMotion = default;
        if (activeWindow != null)
        {
            activeWindow.ReleasePassage(this);
            activeWindow = null;
        }
        activePlan = default;
        requestPending = false;
        traversalStarted = false;
        movementCompleted = false;
        activeTransactionId = 0;
        hasDeferredHit = false;
        deferredHitDirection = LeonHitDirection.Center;
        deferredHitIntensity = LeonHitIntensity.Light;
        motionPhase = TraversalMotionPhase.None;
        gameplayReleased = false;
        traversalPhysicsCaptured = false;
        landingActionRequested = false;
        fastestDownwardVelocity = 0f;
        dropStartedTime = 0f;
    }

    private void CacheComponents()
    {
        if (motionExecutor == null)
        {
            motionExecutor = GetComponent<LeonActionMotionDriver>();
        }

        if (controller == null)
        {
            controller = GetComponent<LeonController>();
        }

        if (combat == null)
        {
            combat = GetComponent<LeonCombat>();
        }

        if (coordinator == null)
        {
            coordinator = GetComponent<LeonAnimationActionCoordinator>();
        }

        if (weaponVisualController == null)
        {
            weaponVisualController = GetComponent<LeonWeaponVisualController>();
        }

        if (animator == null)
        {
            animator = GetComponent<Animator>();
        }

        if (body == null)
        {
            body = GetComponent<Rigidbody>();
        }

        if (dropCamera == null)
        {
            dropCamera = Object.FindFirstObjectByType<RE4RThirdPersonCamera>();
        }

        if (bodyCollider == null)
        {
            bodyCollider = GetComponent<CapsuleCollider>();
        }
    }

    private void BindEvents()
    {
        if (eventsBound || coordinator == null)
        {
            return;
        }

        coordinator.OnTraversalActionEntered += HandleTraversalEntered;
        coordinator.OnTraversalActionCompleted += HandleTraversalCompleted;
        coordinator.OnTraversalActionExited += HandleTraversalExited;
        coordinator.OnTraversalActionInterrupted += HandleTraversalInterrupted;
        eventsBound = true;
    }

    private void UnbindEvents()
    {
        if (!eventsBound || coordinator == null)
        {
            return;
        }

        coordinator.OnTraversalActionEntered -= HandleTraversalEntered;
        coordinator.OnTraversalActionCompleted -= HandleTraversalCompleted;
        coordinator.OnTraversalActionExited -= HandleTraversalExited;
        coordinator.OnTraversalActionInterrupted -= HandleTraversalInterrupted;
        eventsBound = false;
    }
}
