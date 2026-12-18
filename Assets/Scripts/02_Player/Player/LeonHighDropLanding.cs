using UnityEngine;
using RE4.ChapterOne;
using GameArchitecture;

internal static class LeonDropContact
{
    private static ChapterOnePairMotion.Track landingRollTrack;

    internal static bool TryReadSupport(CapsuleCollider capsule, Transform player, WindowTraversalPoint window,
        LayerMask mask, float maxDistance, out float distance)
    {
        distance = float.PositiveInfinity;
        if (capsule == null || !capsule.enabled)
        {
            return false;
        }

        Bounds bounds = capsule.bounds;
        float radius = Mathf.Min(bounds.extents.x, bounds.extents.z) * 0.7f;
        const float probeLift = 0.12f;
        Vector3 origin = new Vector3(bounds.center.x, bounds.min.y + radius + probeLift, bounds.center.z);
        RaycastHit[] hits = Physics.SphereCastAll(origin, radius, Vector3.down, maxDistance + probeLift, mask,
            QueryTriggerInteraction.Ignore);
        var motion = player.GetComponent<LeonActionMotionDriver>();
        foreach (RaycastHit hit in hits)
        {
            if (hit.collider == null || hit.collider.transform.IsChildOf(player) || hit.normal.y < 0.65f ||
                (motion != null && motion.IsWalkThroughDetail(hit.collider)) ||
                NavigationCollisionCache.Enemy(hit.collider) != null)
            {
                continue;
            }

            if (window != null && window.ShouldIgnoreCollider(hit.collider))
            {
                continue;
            }

            distance = Mathf.Min(distance, Mathf.Max(0f, hit.distance - probeLift));
        }

        return distance <= maxDistance;
    }

    internal static bool IsLandingImminent(Rigidbody body, float distance, float configuredLeadTime)
    {
        float lead = Mathf.Clamp(configuredLeadTime, Time.fixedDeltaTime, 2f * Time.fixedDeltaTime);
        float downwardSpeed = Mathf.Max(0f, -body.linearVelocity.y);
        float displacement = downwardSpeed * lead + 0.5f * Mathf.Abs(Physics.gravity.y) * lead * lead;
        return distance <= Mathf.Max(0.04f, displacement);
    }

    internal static bool IsContact(Rigidbody body, float distance, float contactDistance)
    {
        return distance <= Mathf.Min(contactDistance, 0.035f) && Mathf.Abs(body.linearVelocity.y) <= 0.5f;
    }

    // 落地姿势保留 0374 的源帧时钟。根轨仅消费接地后的翻滚区间。
    internal const string RollLandingClipName = "LeonTraverse_0374_DropLanding";
    internal const float RollContactTime = 27f / 60f;
    private const float RollPlantEnd = 65f / 60f;

    internal static void AdvanceRoll(Rigidbody body, LeonActionMotionDriver motion, MotionControlToken token,
        LeonAnimationActionCoordinator coordinator, ref float previousTime)
    {
        if (body == null || motion == null || !motion.TokenValid(token))
        {
            return;
        }

        if (coordinator == null || !coordinator.TryReadLandingRollTime(out float clipTime))
        {
            motion.CommitSpeed(token, Vector3.up * body.linearVelocity.y);
            return;
        }

        if (landingRollTrack == null)
        {
            var motionTracks = Resources.Load<ChapterOnePairMotion>(ChapterOnePairMotion.ResourceName);
            if (motionTracks == null || !motionTracks.TryGetNamedTrack("LeonTraverse_0374", out landingRollTrack))
            {
                return;
            }
        }

        float step = Time.fixedDeltaTime;
        float source = previousTime;
        float next = Mathf.Clamp(clipTime, source, RollPlantEnd);
        Vector3 localDelta = landingRollTrack.Sample(next).position - landingRollTrack.Sample(source).position;
        float shoulderContact = (RollContactTime + RollPlantEnd) * 0.5f;
        if (source < shoulderContact && next >= shoulderContact && AudioManager.HasInstance)
        {
            AudioManager.Instance.PlayBodyGround(body.transform, true, Physics.DefaultRaycastLayers);
        }
        previousTime = next;
        Vector3 shift = Vector3.ProjectOnPlane(body.rotation * localDelta, Vector3.up);
        float allowedDistance = shift.magnitude;
        if (allowedDistance > 0.001f)
        {
            Vector3 direction = shift / allowedDistance;
            if (body.TryGetComponent<CapsuleCollider>(out var capsule))
            {
                Bounds bounds = capsule.bounds;
                float radius = Mathf.Min(bounds.extents.x, bounds.extents.z);
                Vector3 half = Vector3.up * Mathf.Max(0f, bounds.extents.y - radius);
                foreach (Collider obstacle in Physics.OverlapCapsule(bounds.center - half, bounds.center + half,
                    radius, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    if (obstacle.attachedRigidbody == body || obstacle.transform.IsChildOf(body.transform))
                    {
                        continue;
                    }
                    if (Physics.ComputePenetration(capsule, capsule.transform.position, capsule.transform.rotation,
                        obstacle, obstacle.transform.position, obstacle.transform.rotation, out var away, out _) &&
                        away.y < .65f && Vector3.Dot(away, direction) < -.05f)
                    {
                        allowedDistance = 0f;
                        break;
                    }
                }
            }
            var hits = body.SweepTestAll(direction, allowedDistance + 0.04f, QueryTriggerInteraction.Ignore);
            foreach (RaycastHit hit in hits)
            {
                if (hit.normal.y < 0.65f && Vector3.Dot(hit.normal, direction) < -0.05f)
                {
                    allowedDistance = Mathf.Min(allowedDistance, Mathf.Max(0f, hit.distance - 0.04f));
                }
            }

            shift = direction * allowedDistance;
        }

        float verticalSpeed = body.linearVelocity.y;
        motion.CommitSpeed(token, shift / step + Vector3.up * verticalSpeed);
    }
}

/// <summary>
/// 里昂通用高落差下落控制器。
/// 玩家从已解锁的平台边缘自然走出后自动接管下落、着地和镜头表现，
/// 不创建交互提示，也不要求再次按下交互键。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(LeonController))]
public class LeonHighDropLanding : MonoBehaviour
{
    [Header("组件引用")]
    public LeonController controller;
    /// <summary>当前玩家动画动作协调器。</summary>
    public LeonAnimationActionCoordinator coordinator;
    public LeonWeaponVisualController weaponVisualController;
    public LeonWindowTraversal windowTraversal;
    public RE4RThirdPersonCamera dropCamera;
    public Rigidbody body;
    [UnityEngine.Serialization.FormerlySerializedAs("运动执行")]
    [UnityEngine.InspectorName("运动执行")]
    public LeonActionMotionDriver motionExecutor;
    private GameArchitecture.MotionControlToken traversalMotion;
    public CapsuleCollider bodyCollider;
    [Header("高落差识别")]
    [Min(1f)]
    public float minimumDropHeight = 2f;
    [Min(2f)]
    public float maximumGroundProbeDistance = 7.5f;
    [Range(0.02f, 0.2f)]
    public float airborneConfirmationTime = 0.06f;
    public LayerMask groundMask = ~0;
    [Header("动作衔接")]
    [Range(0.05f, 0.25f)]
    public float transitionDuration = 0.09f;
    [Range(0.1f, 0.5f)]
    public float landingPredictionLeadTime = 0.28f;
    [Min(0.02f)]
    public float landingContactDistance = 0.12f;
    [Min(0.1f)]
    public float landingVelocityDamping = 12f;
    [Min(0.5f)]
    public float actionTimeout = 4f;
    private bool activeDrop;
    /// <summary>是否已经申请本次落地动作。</summary>
    private bool landingActionRequested;
    private bool landingCommitted;
    private bool eventsBound;
    private int transactionId;
    private float airborneElapsed;
    private float actionStartedTime;
    private float fastestDownwardVelocity;
    private float landingRollElapsed;
    public bool IsActive => activeDrop;

    void Start()
    {
        CacheComponents();
        BindEvents();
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
        if (activeDrop)
        {
            FinishDrop();
        }
    }

    void Update()
    {
        if (!activeDrop)
        {
            return;
        }

        if (Time.time - actionStartedTime <= actionTimeout)
        {
            return;
        }

        global::LeonAnimationActionCoordinator receiverValue1 = coordinator;
        bool? optionalValue2;
        if (!global::System.Object.ReferenceEquals(receiverValue1, null))
        {
            optionalValue2 = receiverValue1.CancelTraversal();
        }
        else
        {
            optionalValue2 = default;
        }

        FinishDrop();
    }

    public bool HandleFixedUpdate()
    {
        CacheComponents();
        if (activeDrop)
        {
            UpdateActiveDrop();
            return true;
        }

        if (windowTraversal != null && windowTraversal.IsTraversing)
        {
            airborneElapsed = 0f;
            return false;
        }

        if (!CanBeginDrop())
        {
            airborneElapsed = 0f;
            return false;
        }

        if (HasImmediateGroundSupport())
        {
            airborneElapsed = 0f;
            return false;
        }

        float effectiveMinimumDropHeight = Mathf.Min(minimumDropHeight, 1.35f);
        if (!TryGetGroundDistance(out float /* 距离。 */ distance) || (airborneElapsed <= 0f && distance < effectiveMinimumDropHeight))
        {
            airborneElapsed = 0f;
            return false;
        }

        airborneElapsed += Time.fixedDeltaTime;
        float effectiveConfirmTime = Mathf.Min(airborneConfirmationTime, 0.03f);
        if (airborneElapsed < effectiveConfirmTime)
        {
            return false;
        }

        return BeginDrop();
    }

    private bool CanBeginDrop()
    {
        if (controller == null || coordinator == null || body == null || !controller.NewPipelineValid || controller.currentState == LeonState.Dead || controller.currentState == LeonState.Staggered || controller.currentState == LeonState.QTE || controller.currentState == LeonState.MeleeAttacking || controller.currentState == LeonState.Parrying || controller.currentState == LeonState.Traversing)
        {
            return false;
        }

        if (coordinator.HasActiveFullBodyAction)
        {
            return false;
        }

        return body.linearVelocity.y <= -0.05f;
    }

    private bool BeginDrop()
    {
        airborneElapsed = 0f;
        if (!coordinator.RequestAutomaticDrop())
        {
            return false;
        }

        activeDrop = true;
        landingActionRequested = false;
        landingCommitted = false;
        transactionId = coordinator.CurrentFullBodyTransactionId;
        if (motionExecutor != null)
        {
            traversalMotion = motionExecutor.AuthorizeMotion(GameArchitecture.MotionSource.Traversal, transactionId);
        }
        else
        {
            traversalMotion = default;
        }

        actionStartedTime = Time.time;
        fastestDownwardVelocity = body.linearVelocity.y;
        controller.SetSprinting(false);
        controller.ChangeState(LeonState.Traversing);
        global::LeonWeaponVisualController receiverValue4 = weaponVisualController;
        if (!global::System.Object.ReferenceEquals(receiverValue4, null))
        {
            receiverValue4.SetTraversalWeaponVisible(false);
        }

        global::RE4RThirdPersonCamera receiverValue5 = dropCamera;
        if (!global::System.Object.ReferenceEquals(receiverValue5, null))
        {
            receiverValue5.BeginDropCamera();
        }

        return true;
    }

    private void UpdateActiveDrop()
    {
        if (body == null)
        {
            return;
        }

        if (landingCommitted)
        {
            LeonDropContact.AdvanceRoll(body, motionExecutor, traversalMotion, coordinator, ref landingRollElapsed);
            return;
        }

        fastestDownwardVelocity = Mathf.Min(fastestDownwardVelocity, body.linearVelocity.y);
        if (!TryGetGroundDistance(out float distance))
        {
            return;
        }

        if (!landingActionRequested && LeonDropContact.IsLandingImminent(body, distance, landingPredictionLeadTime))
        {
            float blendDuration = Mathf.Min(transitionDuration, 2f * Time.fixedDeltaTime);
            landingActionRequested = coordinator.AdvanceTraversalAction(FullBodyActionType.WindowDropLand, blendDuration);
        }

        if (landingActionRequested && LeonDropContact.IsContact(body, distance, landingContactDistance))
        {
            landingCommitted = true;
            landingRollElapsed = LeonDropContact.RollContactTime;
            if (TryGetComponent<NativeActionAudio>(out var actionAudio))
            {
                actionAudio.PlayLandingContact(body.position, groundMask);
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
    }

    private bool TryGetGroundDistance(out float distance)
    {
        return LeonDropContact.TryReadSupport(bodyCollider, transform, null, groundMask, maximumGroundProbeDistance, out distance);
    }

    private bool HasImmediateGroundSupport()
    {
        return LeonDropContact.TryReadSupport(bodyCollider, transform, null, groundMask, 0.20f, out _);
    }

    private void HandleTraversalCompleted(AnimationActionTransaction transaction)
    {
        if (!activeDrop || transaction.transactionId != transactionId || transaction.fullBodyActionType != FullBodyActionType.WindowDropLand)
        {
            return;
        }

        global::RE4RThirdPersonCamera receiverValue11 = dropCamera;
        if (!global::System.Object.ReferenceEquals(receiverValue11, null))
        {
            receiverValue11.EndDropCamera();
        }
    }

    private void HandleTraversalExited(AnimationActionTransaction transaction)
    {
        if (!activeDrop || transaction.transactionId != transactionId)
        {
            return;
        }

        FinishDrop();
    }

    private void HandleTraversalInterrupted(AnimationActionTransaction transaction)
    {
        if (!activeDrop || transaction.transactionId != transactionId)
        {
            return;
        }

        FinishDrop();
    }

    private void FinishDrop()
    {
        global::LeonActionMotionDriver receiverValue12 = motionExecutor;
        if (!global::System.Object.ReferenceEquals(receiverValue12, null))
        {
            receiverValue12.ClearNativeGaitObstruction();
            receiverValue12.ReleaseMotion(traversalMotion);
        }

        traversalMotion = default;
        bool wasActive = activeDrop;
        activeDrop = false;
        landingActionRequested = false;
        landingCommitted = false;
        transactionId = 0;
        airborneElapsed = 0f;
        fastestDownwardVelocity = 0f;
        global::RE4RThirdPersonCamera receiverValue13 = dropCamera;
        if (!global::System.Object.ReferenceEquals(receiverValue13, null))
        {
            receiverValue13.EndDropCamera();
        }

        global::LeonWeaponVisualController receiverValue14 = weaponVisualController;
        if (!global::System.Object.ReferenceEquals(receiverValue14, null))
        {
            receiverValue14.SetTraversalWeaponVisible(true);
        }

        if (wasActive && controller != null && controller.currentState != LeonState.Dead)
        {
            controller.ChangeState(LeonState.Idle);
            controller.SyncNormalMovementAuthorityImmediate();
        }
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

        if (coordinator == null)
        {
            coordinator = GetComponent<LeonAnimationActionCoordinator>();
        }

        if (weaponVisualController == null)
        {
            weaponVisualController = GetComponent<LeonWeaponVisualController>();
        }

        if (windowTraversal == null)
        {
            windowTraversal = GetComponent<LeonWindowTraversal>();
        }

        if (body == null)
        {
            body = GetComponent<Rigidbody>();
        }

        if (bodyCollider == null)
        {
            bodyCollider = GetComponent<CapsuleCollider>();
        }

        if (dropCamera == null)
        {
            dropCamera = Object.FindFirstObjectByType<RE4RThirdPersonCamera>();
        }
    }

    private void BindEvents()
    {
        if (eventsBound || coordinator == null)
        {
            return;
        }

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

        coordinator.OnTraversalActionCompleted -= HandleTraversalCompleted;
        coordinator.OnTraversalActionExited -= HandleTraversalExited;
        coordinator.OnTraversalActionInterrupted -= HandleTraversalInterrupted;
        eventsBound = false;
    }
}
