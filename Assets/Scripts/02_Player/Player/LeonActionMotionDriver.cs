using UnityEngine;
using GameArchitecture;
using System.Collections.Generic;

/// <summary>
/// 全身受击与死亡动作的根位移驱动器。
/// 水平位移来自动画，垂直位移始终交给刚体重力与碰撞处理。
/// </summary>
[DisallowMultipleComponent]
public class LeonActionMotionDriver : MonoBehaviour
{
    [Header("组件引用")]
    public Animator animator;
    public Rigidbody body;
    [Tooltip("可穿过的散石和碎木碰撞体，仅作用于里昂的胶囊和地面探测。")]
    [SerializeField] private Collider[] walkThroughDetails = System.Array.Empty<Collider>();
    private readonly HashSet<Collider> walkDetailSet = new HashSet<Collider>();
    private readonly List<Collider> ownedIgnorePairs = new List<Collider>();
    private bool hitMotionActive;
    private bool footHeldByTrap;
    private bool deathMotionActive;
    private readonly CorpseBodyPhysics corpsePhysics = new CorpseBodyPhysics();
    private bool corpseBodyWasKinematic;
    internal bool CorpseFalling => corpsePhysics.Falling;
    private long motionLeaseVersion;
    private long motionHandoffId;
    private int motionAssociationId;
    private MotionControlToken currentMotion;
    public MotionControlToken CurrentMotionToken => currentMotion;

    private void OnEnable()
    {
        motionLeaseVersion++;
        currentMotion = default;
        if (nativeGaitCapsule != null)
        {
            ApplyWalkThroughDetails();
        }
    }

    public MotionControlToken AuthorizeMotion(MotionSource source, int associationId)
    {
        if (!isActiveAndEnabled || motionLeaseVersion <= 0 || source == MotionSource.None)
        {
            return default;
        }

        if (deathMotionActive && source != MotionSource.Death)
        {
            return default;
        }

        if (pairedActionSession != 0 && source != MotionSource.PairedActionAction && source != MotionSource.Death)
        {
            return default;
        }

        if (currentMotion.Valid && currentMotion.Source == source && motionAssociationId == associationId)
        {
            return currentMotion;
        }

        // 先撤销，再授权。旧固定更新、动画或通行回调持有的凭证立即失效。
        currentMotion = default;
        motionAssociationId = associationId;
        long id = ++motionHandoffId;
        var identity = new ObjectIdentity(GetInstanceID(), motionLeaseVersion);
        currentMotion = new MotionControlToken(new ActionHandle(identity, id), source, id);
        return currentMotion;
    }

    public bool TokenValid(MotionControlToken token) => isActiveAndEnabled && token.Valid && token.Action == currentMotion.Action && token.Source == currentMotion.Source && token.HandoffId == currentMotion.HandoffId;
    public void StopHorizontalSpeed(MotionControlToken token)
    {
        if (TokenValid(token))
        {
            ClearHorizontalVelocity();
        }
    }

    public bool CommitSpeed(MotionControlToken token, Vector3 speed)
    {
        if (!TokenValid(token) || body == null)
        {
            return false;
        }

        body.linearVelocity = speed;
        return true;
    }

    public bool CommitAngleSpeed(MotionControlToken token, Vector3 speed)
    {
        if (!TokenValid(token) || body == null)
        {
            return false;
        }

        body.angularVelocity = speed;
        return true;
    }

    public bool CommitPosition(MotionControlToken token, Vector3 positionValue)
    {
        if (!TokenValid(token))
        {
            return false;
        }

        if (body != null)
        {
            body.position = positionValue;
        }
        else
        {
            transform.position = positionValue;
        }

        return true;
    }

    public bool CommitNormalOrientation(MotionControlToken token, Quaternion orientation)
    {
        if (!TokenValid(token) || token.Source != MotionSource.NormalMovement)
        {
            return false;
        }

        if (body != null && Time.inFixedTimeStep)
        {
            // 使用同一个刚体维护物理位姿和渲染插值。
            if (Quaternion.Angle(body.rotation, orientation) > 0.01f)
            {
                body.MoveRotation(orientation);
            }
        }
        else
        {
            // 渲染帧内提交的转向也写回刚体，下一物理步和松开格挡时都承接同一朝向。
            if (body != null && Quaternion.Angle(body.rotation, orientation) > .01f)
            {
                body.rotation = orientation;
            }
            transform.rotation = orientation;
        }
        return true;
    }

    public bool CommitTraversalPose(MotionControlToken token, Vector3 positionValue, Quaternion orientation, bool interpolate = false)
    {
        if (!TokenValid(token) || token.Source != MotionSource.Traversal)
        {
            return false;
        }

        if (body != null)
        {
            if (interpolate)
            {
                body.MovePosition(positionValue);
                body.MoveRotation(orientation);
            }
            else
            {
                body.position = positionValue;
                body.rotation = orientation;
            }
        }
        else
        {
            transform.SetPositionAndRotation(positionValue, orientation);
        }

        return true;
    }

    internal void CommitCinematicExitPose(MotionControlToken token, Vector3 positionValue, Quaternion orientation)
    {
        if (!CommitTraversalPose(token, positionValue, orientation) || body == null)
        {
            return;
        }
        // 在首个恢复物理的帧之前就更新摄像机锚点，并清除传送前的刚体插值。
        RigidbodyInterpolation interpolation = body.interpolation;
        body.interpolation = RigidbodyInterpolation.None;
        transform.SetPositionAndRotation(positionValue, orientation);
        Physics.SyncTransforms();
        body.interpolation = interpolation;
    }

    public void ReleaseMotion(MotionControlToken token)
    {
        if (TokenValid(token))
        {
            currentMotion = default;
        }
    }

    public void SynchronizeNormalMotionPermission(LeonState state)
    {
        if (footHeldByTrap || pairedActionSession != 0 || hitMotionActive || deathMotionActive || state == LeonState.Traversing || state == LeonState.Staggered || state == LeonState.QTE || state == LeonState.Dead)
        {
            return;
        }

        AuthorizeMotion(MotionSource.NormalMovement, 0);
    }

    private int pairedActionSession;
    private RigidbodyConstraints pairedActionFrontConstraint;
    /// <summary>是否已配对动作前方根运动。</summary>
    private bool pairedActionFrontRootMotion;
    public int CurrentPairedActionSession => pairedActionSession;

    public bool RequestPairedActionMotion(int session)
    {
        if (session <= 0 || deathMotionActive || pairedActionSession != 0)
        {
            return false;
        }

        pairedActionSession = session;
        if (!AuthorizeMotion(MotionSource.PairedActionAction, session).Valid)
        {
            pairedActionSession = 0;
            return false;
        }

        if (body != null)
        {
            pairedActionFrontConstraint = body.constraints;
            body.constraints |= RigidbodyConstraints.FreezePositionX | RigidbodyConstraints.FreezePositionZ | RigidbodyConstraints.FreezeRotation;
            ClearHorizontalVelocity();
        }

        if (animator != null)
        {
            pairedActionFrontRootMotion = animator.applyRootMotion;
            if (nativeGaitDriver == null)
            {
                animator.applyRootMotion = false;
            }
        }

        return true;
    }

    public bool CommitPairedActionPose(int session, Vector3 positionValue, Quaternion orientation, bool updateOrientation)
    {
        if (session <= 0 || session != pairedActionSession || deathMotionActive || currentMotion.Source != MotionSource.PairedActionAction || motionAssociationId != session || !TokenValid(currentMotion))
        {
            return false;
        }

        if (body != null)
        {
            body.position = positionValue;
            if (updateOrientation)
            {
                body.rotation = orientation;
            }
        }

        if (updateOrientation)
        {
            transform.SetPositionAndRotation(positionValue, orientation);
        }
        else
        {
            transform.position = positionValue;
        }

        return true;
    }

    public void ReleasePairedActionMotion(int session)
    {
        if (session <= 0 || session != pairedActionSession)
        {
            return;
        }

        pairedActionSession = 0;
        if (currentMotion.Source == MotionSource.PairedActionAction)
        {
            currentMotion = default;
        }

        if (body != null)
        {
            body.constraints = pairedActionFrontConstraint;
        }

        if (animator != null && !deathMotionActive)
        {
            animator.applyRootMotion = pairedActionFrontRootMotion;
        }
    }

    public bool HitMotionActive => hitMotionActive;
    public bool DeathMotionActive => deathMotionActive;

    private LeonAnimatorDriver nativeGaitDriver;
    private LeonLocomotion nativeLocomotion;
    private Vector3 nativeStepOrigin;
    [Header("原生步态轨迹诊断")]
    [Tooltip("场景视图显示动画根增量（绿）、物理步实际位移（蓝）、受阻差值（黄）和提交失败（红）。")]
    [SerializeField] private bool showNativeMotionTrace;
    private Vector3 nativeStepDirection;
    private CapsuleCollider nativeGaitCapsule;
    private readonly RaycastHit[] nativeGaitHits = new RaycastHit[12];
    private float nativeStepDistance;
    private float nativeBlockedTime;
    private bool nativeBlocked;

    void Start()
    {
        nativeGaitCapsule = GetComponent<CapsuleCollider>();
        nativeLocomotion = GetComponent<LeonLocomotion>();
        ApplyWalkThroughDetails();
        if (animator == null)
        {
            animator = GetComponent<Animator>();
        }

        if (body == null)
        {
            body = GetComponent<Rigidbody>();
        }

        if (animator != null)
        {
            if (animator.HasState(0, LeonAnimatorDriver.NativeIdleState))
            {
                nativeGaitDriver = GetComponent<LeonAnimatorDriver>();
                animator.updateMode = AnimatorUpdateMode.Fixed;
            }
            SetRootSampling(false);
        }
    }

    public void BeginHitMotion()
    {
        if (!AuthorizeMotion(MotionSource.AttackRootMotion, 0).Valid)
        {
            return;
        }

        deathMotionActive = false;
        SetRootSampling(true);

        if (body != null)
        {
            Vector3 velocity = body.linearVelocity;
            body.linearVelocity = new Vector3(0f, velocity.y, 0f);
        }

        hitMotionActive = true;
    }

    public void BeginDeathMotion()
    {
        ReleasePairedActionMotion(pairedActionSession);
        AuthorizeMotion(MotionSource.Death, 0);
        hitMotionActive = false;
        deathMotionActive = true;
        SetRootSampling(true);

        ClearHorizontalVelocity();
    }

    public void EndHitMotion()
    {
        hitMotionActive = false;
        if (currentMotion.Source == MotionSource.AttackRootMotion)
        {
            currentMotion = default;
        }

        if (!deathMotionActive)
        {
            SetRootSampling(false);
        }
    }

    public void EndDeathMotion()
    {
        if (deathMotionActive && TokenValid(currentMotion))
        {
            TryStartCorpseFall();
        }
        if (corpsePhysics.Active)
        {
            SetRootSampling(false);
            return;
        }
        deathMotionActive = false;
        if (currentMotion.Source == MotionSource.Death)
        {
            currentMotion = default;
        }

        ClearHorizontalVelocity();
        if (!hitMotionActive)
        {
            SetRootSampling(false);
        }
    }

    public void CancelAllMotion()
    {
        if (corpsePhysics.Active)
        {
            corpsePhysics.Release();
            if (body != null)
            {
                body.isKinematic = corpseBodyWasKinematic;
            }
        }
        ReleasePairedActionMotion(pairedActionSession);
        currentMotion = default;
        hitMotionActive = false;
        deathMotionActive = false;
        ClearHorizontalVelocity();
        SetRootSampling(false);
    }

    void FixedUpdate()
    {
        if ((deathMotionActive || footHeldByTrap) && !corpsePhysics.Active)
        {
            ClearHorizontalVelocity();
        }
    }

    private void LateUpdate()
    {
        if (!deathMotionActive || !TokenValid(currentMotion) || Time.deltaTime <= 0f)
        {
            return;
        }
        TryStartCorpseFall();
        if (corpsePhysics.Active)
        {
            Pose pose = corpsePhysics.ReadPose();
            CommitPosition(currentMotion, pose.position);
            if (body != null)
            {
                body.rotation = pose.rotation;
            }
            else
            {
                transform.rotation = pose.rotation;
            }
        }
    }

    private void TryStartCorpseFall()
    {
        if (!corpsePhysics.Active && corpsePhysics.TryBegin(animator, transform, true) && body != null)
        {
            corpseBodyWasKinematic = body.isKinematic;
            body.isKinematic = true;
        }
    }

    internal void SetTrapFootLock(bool locked)
    {
        footHeldByTrap = locked;
        ClearHorizontalVelocity();
    }

    private void ClearHorizontalVelocity()
    {
        if (body == null || body.isKinematic)
        {
            return;
        }

        Vector3 velocity = body.linearVelocity;
        body.linearVelocity = new Vector3(0f, velocity.y, 0f);
    }

    void OnDisable()
    {
        CancelAllMotion();
        foreach (Collider detail in ownedIgnorePairs)
        {
            if (nativeGaitCapsule != null && detail != null)
            {
                Physics.IgnoreCollision(nativeGaitCapsule, detail, false);
            }
        }
        ownedIgnorePairs.Clear();
        walkDetailSet.Clear();
    }

    private void ApplyWalkThroughDetails()
    {
        if (nativeGaitCapsule == null)
        {
            return;
        }
        if (walkThroughDetails != null)
        {
            foreach (Collider detail in walkThroughDetails)
            {
                if (detail != null)
                {
                    RegisterWalkThroughDetail(detail);
                }
            }
        }

        // 放行场景中原版草丛与散石碎木变体的网格碰撞体，避免平地跑步被低矮装饰物虚空阻挡。
        MeshCollider[] sceneMeshColliders = FindObjectsByType<MeshCollider>(FindObjectsSortMode.None);
        for (int i = 0; i < sceneMeshColliders.Length; i++)
        {
            MeshCollider candidate = sceneMeshColliders[i];
            if (IsWalkThroughDecorationMesh(candidate))
            {
                RegisterWalkThroughDetail(candidate);
            }
        }
    }

    private static bool IsWalkThroughDecorationMesh(MeshCollider obstacle)
    {
        if (obstacle == null || !obstacle.enabled || obstacle.isTrigger)
        {
            return false;
        }

        string objectName = obstacle.name;
        if (objectName == "sm13_521_01" && obstacle.sharedMesh != null
            && obstacle.sharedMesh.name == "6defebdab5550d57f8b7")
        {
            return true;
        }

        if (objectName == "sm13_502_01" || objectName == "sm13_502_04"
            || objectName == "sm11_512_01" || objectName == "sm11_513_00"
            || objectName.StartsWith("sm13_518_", System.StringComparison.Ordinal))
        {
            return true;
        }

        if ((objectName == "sm25_518_00" || objectName == "sm25_534_00" || objectName == "sm25_534_01"
            || objectName == "sm55_550_00" || objectName == "sm55_550_01" || objectName == "sm53_510_00"
            || objectName == "sm53_512_00" || objectName == "sm33_520_01")
            && obstacle.bounds.size.y <= 0.25f)
        {
            return true;
        }

        Transform parent = obstacle.transform.parent;
        if (parent != null && parent.name == "Grass")
        {
            return true;
        }

        return false;
    }

    private void RegisterWalkThroughDetail(Collider detail)
    {
        if (walkDetailSet.Add(detail) && !Physics.GetIgnoreCollision(nativeGaitCapsule, detail))
        {
            Physics.IgnoreCollision(nativeGaitCapsule, detail);
            ownedIgnorePairs.Add(detail);
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        // 原版摆放表中的枯藤、草丛与散落杂物沿村路重复使用；放行这些装饰网格与里昂胶囊的碰撞。
        if (nativeGaitCapsule != null && collision.collider is MeshCollider obstacle
            && IsWalkThroughDecorationMesh(obstacle))
        {
            RegisterWalkThroughDetail(obstacle);
        }
    }

    internal bool IsWalkThroughDetail(Collider collider)
    {
        return walkDetailSet.Contains(collider);
    }

    void OnAnimatorMove()
    {
        if (corpsePhysics.Active || footHeldByTrap || pairedActionSession != 0 || animator == null || !TokenValid(currentMotion))
        {
            return;
        }

        if (Time.inFixedTimeStep && currentMotion.Source == MotionSource.NormalMovement && nativeGaitDriver != null
            && nativeGaitDriver.TryReadNativeGaitDirection(out var heading) && body != null)
        {
            CommitNativeGaitStep(heading);
            return;
        }
        if ((!hitMotionActive && !deathMotionActive)
            || (currentMotion.Source != MotionSource.AttackRootMotion && currentMotion.Source != MotionSource.Death))
        {
            return;
        }

        Vector3 rootMotion = animator.deltaPosition;
        rootMotion.y = 0f;
        if (body != null)
        {
            body.position += rootMotion;
        }
        else
        {
            transform.position += rootMotion;
        }
    }

    private void SetRootSampling(bool actionActive)
    {
        if (animator != null)
        {
            // 正式原版步态始终采样根轨，由动作凭证决定本步由谁提交。
            animator.applyRootMotion = actionActive || nativeGaitDriver != null;
        }
    }

    private void CommitNativeGaitStep(Vector3 heading)
    {
        float stepTime = Time.fixedDeltaTime;
        Vector3 velocity = Vector3.zero;
        if (!nativeBlocked && nativeGaitDriver.IsBasicRunTurning)
        {
            // 转身根轨已经包含刹步、转向和重新起步。
            velocity = Vector3.ProjectOnPlane(animator.deltaPosition, Vector3.up) / stepTime;
            Quaternion rotation = body.rotation * animator.deltaRotation;
            Vector3 forward = Vector3.ProjectOnPlane(rotation * Vector3.forward, Vector3.up);
            if (forward.sqrMagnitude > 0.01f)
            {
                CommitNormalOrientation(currentMotion, Quaternion.LookRotation(forward));
            }
        }
        else if (!nativeBlocked && nativeGaitDriver.IsBasicWalkBraking)
        {
            // 收步片段的根轨可能为零，由上一个物理步的实际速度完成减速。
            velocity = nativeGaitIncomingVelocity * Mathf.Exp(-stepTime / 0.055f);
        }
        else if (!nativeBlocked && heading.sqrMagnitude > 0.01f)
        {
            Vector3 planar = Vector3.ProjectOnPlane(animator.deltaPosition, Vector3.up);
            Vector3 facing = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
            if (nativeGaitDriver.UsesNativeDirectionalRootMotion())
            {
                float distance = Mathf.Max(0f, Vector3.Dot(planar, heading));
                velocity = heading * (distance / stepTime);
            }
            else
            {
                velocity = Quaternion.FromToRotation(facing, heading) * planar / stepTime;
            }
            if (nativeGaitDriver.IsBasicGaitActive)
            {
                float blend = 1f - Mathf.Exp(-stepTime / 0.055f);
                velocity = Vector3.Lerp(nativeGaitIncomingVelocity, velocity, blend);
            }
            if (nativePickupEntrySpeed > 0f && Vector3.Dot(velocity, heading) < nativePickupEntrySpeed)
            {
                // 上身拾取覆盖层及其淡出期会压低 Animator 根增量，期间沿当前输入维持基础步速。
                velocity = heading * nativePickupEntrySpeed;
            }
            if (velocity.sqrMagnitude > 0.0001f && body.SweepTest(heading, out RaycastHit wallHit, 0.14f, QueryTriggerInteraction.Ignore))
            {
                if (!IsWalkThroughDetail(wallHit.collider) && wallHit.normal.y < 0.65f)
                {
                    float wallDot = Vector3.Dot(wallHit.normal, heading);
                    if (wallDot > -0.85f && wallDot < -0.05f)
                    {
                        Vector3 planarNormal = wallHit.normal;
                        planarNormal.y = 0f;
                        if (planarNormal.sqrMagnitude > 0.0001f)
                        {
                            velocity = Vector3.ProjectOnPlane(velocity, planarNormal.normalized);
                        }
                    }
                }
            }
        }
        velocity *= DamageResolutionModule.ActiveMoveSpeedMultiplier;
        velocity = Vector3.ClampMagnitude(velocity, 7f);
        Vector3 step = velocity * stepTime;
        velocity.y = body.linearVelocity.y;
        if (!CommitSpeed(currentMotion, velocity))
        {
            if (showNativeMotionTrace && Debug.isDebugBuild)
            {
                Debug.DrawRay(body.position, step, Color.red, 2f);
            }
            return;
        }
        if (nativeLocomotion != null)
        {
            if (nativeGaitDriver.IsBasicGaitActive && step.sqrMagnitude > 0.000001f)
            {
                heading = step.normalized;
            }
            nativeLocomotion.ApplyNativeGaitStairAssist(heading, currentMotion);
        }
        nativeStepOrigin = body.position;
        if (showNativeMotionTrace && Debug.isDebugBuild)
        {
            Debug.DrawRay(nativeStepOrigin + Vector3.up * .05f, animator.deltaPosition, Color.green, 2f);
        }
        nativeStepDistance = step.magnitude;
        nativeStepDirection = step.normalized;
    }

    private Vector3 nativeGaitIncomingVelocity;
    private float nativePickupEntrySpeed;
    private bool nativePickupProtected;
    private float pickupObstructionGraceUntil = float.NegativeInfinity;

    internal void PrepareNativeGaitStep(MotionControlToken token, Vector3 incomingVelocity, float pickupEntrySpeed, bool pickupProtected = false)
    {
        nativeGaitIncomingVelocity = incomingVelocity;
        nativePickupEntrySpeed = pickupEntrySpeed;
        nativePickupProtected = pickupProtected;
        if (pickupProtected)
        {
            pickupObstructionGraceUntil = Time.fixedTime + 0.18f;
            nativeBlocked = false;
            nativeBlockedHeading = Vector3.zero;
            nativeBlockedTime = 0f;
        }
        if (nativeBlocked || nativeGaitDriver == null || !nativeGaitDriver.IsBasicGaitActive
            || !nativeGaitDriver.TryReadNativeGaitDirection(out _))
        {
            StopHorizontalSpeed(token);
        }
    }

    internal bool CheckNativeGaitObstruction(Vector3 heading)
    {
        if (nativePickupProtected || Time.fixedTime <= pickupObstructionGraceUntil)
        {
            nativeStepDistance = 0f;
            nativeBlockedTime = 0f;
            nativeBlocked = false;
            nativeBlockedHeading = Vector3.zero;
            return false;
        }
        bool isInjured;
        if (nativeLocomotion != null && nativeLocomotion.IsInjuredActive)
        {
            isInjured = true;
        }
        else
        {
            isInjured = false;
        }

        float actualRatioThreshold;
        float blockedTriggerDuration;
        if (isInjured)
        {
            actualRatioThreshold = 0.45f;
            blockedTriggerDuration = 0.03f;
        }
        else
        {
            actualRatioThreshold = 0.30f;
            blockedTriggerDuration = 0.06f;
        }

        bool sameBlockedHeading = Vector3.Dot(nativeBlockedHeading, heading) > 0.8f;
        if (nativeBlocked && !sameBlockedHeading)
        {
            nativeBlockedTime = 0f;
        }
        if (nativeStepDistance > 0.004f)
        {
            float actual = Vector3.Dot(body.position - nativeStepOrigin, nativeStepDirection);
            if (showNativeMotionTrace && Debug.isDebugBuild)
            {
                Vector3 offset = Vector3.up * .05f;
                Debug.DrawLine(nativeStepOrigin + offset, body.position + offset, Color.blue, 2f);
                if (actual < nativeStepDistance * actualRatioThreshold)
                {
                    Vector3 expected = nativeStepOrigin + nativeStepDirection * nativeStepDistance;
                    Debug.DrawLine(body.position + offset, expected + offset, Color.yellow, 2f);
                }
            }
            if (actual < nativeStepDistance * actualRatioThreshold)
            {
                nativeBlockedTime += Time.fixedDeltaTime;
            }
            else
            {
                nativeBlockedTime = 0f;
            }
        }
        else if (isInjured && heading.sqrMagnitude > 0.01f)
        {
            if (HasNativeGaitObstacle(heading))
            {
                nativeBlockedTime += Time.fixedDeltaTime;
            }
            else
            {
                nativeBlockedTime = 0f;
            }
        }
        nativeStepDistance = 0f;

        if ((nativeBlockedTime >= blockedTriggerDuration || nativeBlocked && sameBlockedHeading) && heading.sqrMagnitude > 0.01f)
        {
            if (TryStepOntoOuterPlatformSeam(heading) || TryStepOntoLowTerrainEdge(heading))
            {
                nativeBlockedTime = 0f;
                nativeBlocked = false;
                nativeBlockedHeading = Vector3.zero;
                return false;
            }

            if (HasNativeGaitObstacle(heading))
            {
                nativeBlocked = true;
                nativeBlockedHeading = heading;
                return true;
            }
        }
        if (nativeBlocked || heading.sqrMagnitude <= 0.01f)
        {
            nativeBlockedTime = 0f;
        }
        nativeBlocked = false;
        nativeBlockedHeading = Vector3.zero;
        return false;
    }

    private Vector3 nativeBlockedHeading;
    /// <summary>下次允许自动抬脚跨坎的物理时间，避免连续帧反复叠加水平前推造成加速感。</summary>
    private float nextTerrainStepTime;

    private Vector3 lastWalkPosition;
    private Vector3 lastWalkHeading;
    private float lastWalkTime = -1f;
    private float expectedWalkDistance;

    internal void AssistWalkingStep(Vector3 heading, float speed)
    {
        if (body == null || currentMotion.Source != MotionSource.NormalMovement)
        {
            return;
        }
        Vector3 position = body.position;
        bool consecutive = Mathf.Abs(Time.fixedTime - lastWalkTime - Time.fixedDeltaTime) < 0.001f;
        bool stalled = consecutive && Vector3.Dot(lastWalkHeading, heading) > 0.85f &&
            Vector3.Dot(position - lastWalkPosition, lastWalkHeading) < expectedWalkDistance * 0.35f;
        lastWalkPosition = position;
        lastWalkHeading = heading;
        expectedWalkDistance = speed * Time.fixedDeltaTime;
        lastWalkTime = Time.fixedTime;
        if (!TryStepOntoOuterPlatformSeam(heading) && stalled)
        {
            TryStepOntoLowTerrainEdge(heading);
        }
    }

    private bool TryFindTerrainTread(Vector3 origin, float length, out RaycastHit tread)
    {
        int count = Physics.RaycastNonAlloc(origin, Vector3.down, nativeGaitHits, length,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        tread = default;
        float closest = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            var candidate = nativeGaitHits[i];
            if (candidate.distance < closest && candidate.normal.y >= 0.65f && candidate.rigidbody == null &&
                !IsWalkThroughDetail(candidate.collider) &&
                !Physics.GetIgnoreLayerCollision(nativeGaitCapsule.gameObject.layer, candidate.collider.gameObject.layer) &&
                !Physics.GetIgnoreCollision(nativeGaitCapsule, candidate.collider))
            {
                tread = candidate;
                closest = candidate.distance;
            }
        }
        return closest < float.PositiveInfinity;
    }

    private bool TryStepOntoLowTerrainEdge(Vector3 heading)
    {
        const float maxRise = 0.26f;
        if (body == null || nativeGaitCapsule == null || !nativeGaitCapsule.enabled
            || currentMotion.Source != MotionSource.NormalMovement || nativeLocomotion == null
            || !nativeLocomotion.HasGroundForTerrainStep)
        {
            return false;
        }

        bool isInjured;
        if (nativeLocomotion.IsInjuredActive)
        {
            isInjured = true;
        }
        else
        {
            isInjured = false;
        }

        Bounds bounds = nativeGaitCapsule.bounds;
        Vector3 foot = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
        var region = HouseThreeRegionNavigation.Current;
        if (region != null && region.TreadRegion(foot) == VillageTraversalRegion.Stair)
        {
            return false;
        }

        float radius = Mathf.Min(bounds.extents.x, bounds.extents.z);
        for (int sample = 0; sample < 3; sample++)
        {
            Vector3 ahead = foot + heading * (radius + .06f + sample * .075f);
            Vector3 high = ahead + Vector3.up * (maxRise + .04f);
            if (!TryFindTerrainTread(high, maxRise + .05f, out RaycastHit tread))
            {
                continue;
            }

            float rise = tread.point.y - foot.y;
            if (rise < .015f || rise > maxRise || (region != null && region.TreadRegion(tread.point) != region.TreadRegion(foot)))
            {
                continue;
            }

            Vector3 side = Vector3.Cross(Vector3.up, heading).normalized * radius * 0.4f;
            Vector3 forward = heading * 0.08f;
            bool leftMatched = TryFindTerrainTread(high + forward + side, maxRise + .05f, out RaycastHit left)
                && Mathf.Abs(left.point.y - tread.point.y) < 0.065f;
            bool rightMatched = TryFindTerrainTread(high + forward - side, maxRise + .05f, out RaycastHit right)
                && Mathf.Abs(right.point.y - tread.point.y) < 0.065f;
            bool sideSupported = leftMatched && rightMatched;
            if (!sideSupported && (isInjured || rise <= 0.20f))
            {
                sideSupported = leftMatched || rightMatched;
            }

            if (sideSupported && TryCommitTerrainRise(heading, bounds, radius, rise, true))
            {
                return true;
            }
        }

        return TryCrossLowRidge(heading, foot, bounds, radius, maxRise);
    }

    private bool TryCrossLowRidge(Vector3 heading, Vector3 foot, Bounds bounds, float radius, float maxRise)
    {
        // 窄棱、单块砖或碎石的顶面可能落在两个踏面采样点之间。采用高低双探针与多步落地探测跨越。
        var region = HouseThreeRegionNavigation.Current;
        Vector3 side = Vector3.Cross(Vector3.up, heading).normalized * radius * .45f;
        float[] probeHeights = { 0.035f, 0.105f };
        float[] landingSpans = { 0.16f, 0.28f, 0.42f };

        for (int h = 0; h < probeHeights.Length; h++)
        {
            for (int lane = -1; lane <= 1; lane++)
            {
                Vector3 origin = foot + side * lane + Vector3.up * probeHeights[h];
                int count = Physics.RaycastNonAlloc(origin, heading, nativeGaitHits, radius + .18f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                float distance = float.PositiveInfinity;
                for (int i = 0; i < count; i++)
                {
                    RaycastHit hit = nativeGaitHits[i];
                    if (hit.rigidbody == null && hit.distance < distance && hit.normal.y < .65f &&
                        Vector3.Dot(hit.normal, heading) < -.2f && !IsWalkThroughDetail(hit.collider) &&
                        !Physics.GetIgnoreLayerCollision(nativeGaitCapsule.gameObject.layer, hit.collider.gameObject.layer) &&
                        !Physics.GetIgnoreCollision(nativeGaitCapsule, hit.collider))
                    {
                        distance = hit.distance;
                    }
                }
                if (float.IsInfinity(distance))
                {
                    continue;
                }

                Vector3 high = origin + heading * (distance + .03f);
                high.y = foot.y + maxRise + .05f;
                if (!TryFindTerrainTread(high, maxRise + .07f, out var crest))
                {
                    continue;
                }
                float rise = crest.point.y - foot.y;
                if (rise < .018f || rise > maxRise)
                {
                    continue;
                }

                for (int s = 0; s < landingSpans.Length; s++)
                {
                    Vector3 landing = foot + heading * (distance + landingSpans[s]) + Vector3.up * (maxRise + .05f);
                    bool hasLeft = TryFindTerrainTread(landing + side, maxRise + .12f, out var left)
                        && left.point.y <= crest.point.y + .05f
                        && (region == null || region.TreadRegion(left.point) == region.TreadRegion(foot));
                    bool hasRight = TryFindTerrainTread(landing - side, maxRise + .12f, out var right)
                        && right.point.y <= crest.point.y + .05f
                        && (region == null || region.TreadRegion(right.point) == region.TreadRegion(foot));
                    if ((hasLeft || hasRight) && TryCommitTerrainRise(heading, bounds, radius, rise, true))
                    {
                        return true;
                    }
                }
            }
        }
        return false;
    }

    internal bool TryStepOntoOuterPlatformSeam(Vector3 heading)
    {
        var navigation = HouseThreeRegionNavigation.Current;
        if (navigation == null || body == null || nativeGaitCapsule == null || !nativeGaitCapsule.enabled ||
            currentMotion.Source != MotionSource.NormalMovement || heading.sqrMagnitude <= 0.01f)
        {
            return false;
        }

        Bounds bounds = nativeGaitCapsule.bounds;
        Vector3 foot = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
        if (navigation.TreadRegion(foot) != VillageTraversalRegion.SecondFloorOuterPlatform ||
            !body.SweepTest(heading, out var blocker, 0.16f, QueryTriggerInteraction.Ignore) ||
            Vector3.Dot(blocker.normal, heading) >= -0.2f)
        {
            return false;
        }

        float radius = Mathf.Min(bounds.extents.x, bounds.extents.z);
        if (!navigation.TryReadOuterPlatformSeam(foot, heading, radius, blocker, out float rise))
        {
            return false;
        }

        return TryCommitTerrainRise(heading, bounds, radius, rise);
    }

    private bool TryCommitTerrainRise(Vector3 heading, Bounds bounds, float radius, float rise, bool requireSupport = false)
    {
        if (Time.fixedTime < nextTerrainStepTime)
        {
            return false;
        }

        Vector3 raise = Vector3.up * (rise + 0.02f);
        float sweepRadius = Mathf.Max(0.01f, radius - 0.01f);
        Vector3 halfSegment = Vector3.up * Mathf.Max(0f, bounds.extents.y - radius);
        Vector3 top = bounds.center + halfSegment;
        int overhead = Physics.SphereCastNonAlloc(top, sweepRadius, Vector3.up, nativeGaitHits, raise.y,
            ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < overhead; i++)
        {
            var obstacle = nativeGaitHits[i].collider;
            if (obstacle.attachedRigidbody != body && !IsWalkThroughDetail(obstacle) &&
                !Physics.GetIgnoreCollision(nativeGaitCapsule, obstacle) &&
                !Physics.GetIgnoreLayerCollision(nativeGaitCapsule.gameObject.layer, obstacle.gameObject.layer))
            {
                return false;
            }
        }

        Vector3 raisedCenter = bounds.center + raise;
        int count = Physics.CapsuleCastNonAlloc(raisedCenter + halfSegment, raisedCenter - halfSegment,
            sweepRadius, heading, nativeGaitHits, 0.10f, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = nativeGaitHits[i];
            if (hit.collider.attachedRigidbody != body && hit.normal.y < 0.65f &&
                Vector3.Dot(hit.normal, heading) < -0.2f &&
                !IsWalkThroughDetail(hit.collider) &&
                !Physics.GetIgnoreLayerCollision(nativeGaitCapsule.gameObject.layer, hit.collider.gameObject.layer) &&
                !Physics.GetIgnoreCollision(nativeGaitCapsule, hit.collider))
            {
                return false;
            }
        }

        Vector3 raisedPosition = body.position + raise;
        if (requireSupport)
        {
            float stepForward;
            if (expectedWalkDistance > 0f)
            {
                stepForward = Mathf.Min(0.03f, expectedWalkDistance * 0.5f);
            }
            else
            {
                stepForward = 0.025f;
            }
            // 越过胶囊接触公差，让物理步接住踏面，同时限制最大半步前推，避免出现地面加速感。
            raisedPosition += heading * stepForward;
        }
        nativeBlockedTime = 0f;
        bool committed = CommitPosition(currentMotion, raisedPosition);
        if (committed)
        {
            nextTerrainStepTime = Time.fixedTime + 0.12f;
        }
        return committed;
    }

    private bool HasNativeGaitObstacle(Vector3 heading)
    {
        const float clearance = .12f;
        if (body.SweepTest(heading, out var sweepHit, clearance, QueryTriggerInteraction.Ignore)
            && !IsWalkThroughDetail(sweepHit.collider) && Vector3.Dot(sweepHit.normal, heading) < -.2f && sweepHit.normal.y < .65f)
        {
            return true;
        }
        if (nativeGaitCapsule == null || !nativeGaitCapsule.enabled)
        {
            return false;
        }

        // 贴面时从后方回探，使胶囊起点避开接触公差。
        const float retreat = .08f;
        var bounds = nativeGaitCapsule.bounds;
        float radius = Mathf.Max(.01f, Mathf.Min(bounds.extents.x, bounds.extents.z) - .01f);
        var center = bounds.center - heading * retreat + Vector3.up * .025f;
        var halfSegment = Vector3.up * Mathf.Max(0f, bounds.extents.y - radius);
        int count = Physics.CapsuleCastNonAlloc(center - halfSegment, center + halfSegment, radius, heading,
            nativeGaitHits, clearance + retreat, ~0, QueryTriggerInteraction.Ignore);
        for (int index = 0; index < count; index++)
        {
            var hit = nativeGaitHits[index];
            if (hit.collider.attachedRigidbody != body && hit.normal.y < .65f
                && Vector3.Dot(hit.normal, heading) < -.2f
                && !IsWalkThroughDetail(hit.collider)
                && !Physics.GetIgnoreLayerCollision(nativeGaitCapsule.gameObject.layer, hit.collider.gameObject.layer)
                && !Physics.GetIgnoreCollision(nativeGaitCapsule, hit.collider))
            {
                return true;
            }
        }
        return false;
    }

    internal void ClearNativeGaitObstruction()
    {
        nativeGaitIncomingVelocity = Vector3.zero;
        nativeStepDistance = 0f;
        nativeBlockedTime = 0f;
        nativeBlocked = false;
        nativeBlockedHeading = Vector3.zero;
        nextTerrainStepTime = 0f;
    }
}
