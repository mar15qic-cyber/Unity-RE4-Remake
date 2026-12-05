using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 敌人窗口翻越的场景数据。
/// 只有显式挂载本组件的窗口才允许敌人通过。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(WindowTraversalPoint))]
public class EnemyWindowTraversalRoute : MonoBehaviour
{
    private static readonly List<EnemyWindowTraversalRoute> activeRoutes = new List<EnemyWindowTraversalRoute>();
    [Header("窗口引用")]
    public WindowTraversalPoint windowPoint;
    [Header("平台侧")]
    public string platformRegionId = "二楼外平台";
    /// <summary>窗口本地前方向一侧填一，反方向一侧填负一。</summary>
    [Tooltip("窗口本地前方向一侧填一，反方向一侧填负一。")]
    [Range(-1, 1)]
    public int platformSideSign = 1;
    public bool allowBothDirections = true;
    [Min(0f)]
    public float minimumPlatformSideDepth = 0.15f;
    [Min(0.1f)]
    public float platformLevelTolerance = 0.9f;
    [Header("敌人队列")]
    [Min(0.1f)]
    public float captureDistance = 0.48f;
    [Min(0.2f)]
    public float queueSpacing = 0.9f;
    [Min(0.1f)]
    public float traversalDuration = 1.07f;
    [Min(0.1f)]
    public float maximumSourceLevelDifference = 0.85f;
    private readonly List<VillagerController> waiters = new List<VillagerController>();
    /// <summary>记录每个等待者当前所属窗侧（1 与 -1 隔离队列排位），防止屋内与屋外相互推挤排位。</summary>
    private readonly Dictionary<VillagerController, int> waiterSideSigns = new Dictionary<VillagerController, int>();
    private VillagerController owner;
    private readonly GameArchitecture.TraversalTokenRegistry traversalRegister = new GameArchitecture.TraversalTokenRegistry();
    private GameArchitecture.TraversalToken occupancyToken;
    private static readonly System.Collections.ObjectModel.ReadOnlyCollection<EnemyWindowTraversalRoute> routeView = activeRoutes.AsReadOnly();
    public static IReadOnlyList<EnemyWindowTraversalRoute> ActiveRoutes => routeView;

    void Start()
    {
        if (windowPoint == null)
        {
            windowPoint = GetComponent<WindowTraversalPoint>();
        }

        if (platformSideSign >= 0)
        {
            platformSideSign = 1;
        }
        else
        {
            platformSideSign = -1;
        }
    }

    void OnEnable()
    {
        EnsureWindowReference();
        traversalRegister.OpenRelease(GetInstanceID());
        if (!activeRoutes.Contains(this))
        {
            activeRoutes.Add(this);
        }
    }

    void OnDisable()
    {
        traversalRegister.Close();
        occupancyToken = default;
        activeRoutes.Remove(this);
        waiters.Clear();
        waiterSideSigns.Clear();
        owner = null;
    }

    public bool TryBuildPlan(VillagerController enemy, Vector3 targetPosition, bool targetOnPlatform, out EnemyWindowTraversalPlan plan)
    {
        plan = default;
        EnsureWindowReference();
        if (enemy == null || windowPoint == null || windowPoint.IsBarricaded)
        {
            return false;
        }

        bool enemyOnPlatform;
        EnemyWindowTraversal traversal = enemy.GetComponent<EnemyWindowTraversal>();
        if (traversal == null || !traversal.TryGetPlatformRegionState(platformRegionId, out enemyOnPlatform))
        {
            enemyOnPlatform = IsPointOnPlatformSide(enemy.transform.position);
        }

        if (enemyOnPlatform == targetOnPlatform)
        {
            return false;
        }

        return TryBuildPlanFromSide(enemy, enemyOnPlatform, out plan);
    }

    public bool TryBuildPlanFromSide(VillagerController enemy, bool sourceOnPlatform, out EnemyWindowTraversalPlan plan, bool planFarEnd = false)
    {
        plan = default;
        EnsureWindowReference();
        if (enemy == null || windowPoint == null || windowPoint.IsBarricaded || (planFarEnd && !windowPoint.isActiveAndEnabled))
        {
            return false;
        }

        int sourceSideSign;
        if (sourceOnPlatform)
        {
            sourceSideSign = platformSideSign;
        }
        else
        {
            sourceSideSign = -platformSideSign;
        }

        if (!allowBothDirections && sourceSideSign == platformSideSign)
        {
            return false;
        }

        if (!TryFindGround(windowPoint.GetApproachProbePosition(sourceSideSign), out Vector3 /* 来源地面。 */ sourceGround) || !TryFindGround(windowPoint.GetLandingProbePosition(sourceSideSign), out Vector3 /* 目的地地面。 */ destinationGround))
        {
            return false;
        }

        if (!planFarEnd && Mathf.Abs(enemy.transform.position.y - sourceGround.y) > maximumSourceLevelDifference)
        {
            return false;
        }
        if (string.IsNullOrEmpty(platformRegionId))
        {
            float sill = windowPoint.OpeningCenterWorld.y - windowPoint.openingHeight * .5f;
            float rise = sill - sourceGround.y;
            float fall = sourceGround.y - destinationGround.y;
            if (windowPoint.isFence || rise < -.12f || rise > 1.35f || fall < -.32f
                || fall > windowPoint.ResolveMaximumLandingHeightDifference(.6f))
            {
                return false;
            }
        }

        Vector3 travelDirection = destinationGround - sourceGround;
        travelDirection.y = 0f;
        if (travelDirection.sqrMagnitude <= 0.001f)
        {
            return false;
        }

        travelDirection.Normalize();
        plan = new EnemyWindowTraversalPlan
        {
            route = this,
            sourceGround = sourceGround,
            destinationGround = destinationGround,
            travelDirection = travelDirection,
            facingRotation = Quaternion.LookRotation(travelDirection, Vector3.up),
            sourceSideSign = sourceSideSign
        };
        return true;
    }

    public bool IsPointOnPlatformSide(Vector3 point)
    {
        EnsureWindowReference();
        return windowPoint != null && EnemyNavigationElevatedWalkableVolume.ContainsBoundaryRegionPoint(platformRegionId, point);
    }

    internal bool TryResolveAlternateLanding(Vector3 candidate, Vector3 original, out Vector3 ground)
    {
        var region = HouseThreeRegionNavigation.Current;
        return TryFindGround(candidate, out ground) && Mathf.Abs(ground.y - original.y) <= 0.18f
            && region != null && region.TreadRegion(ground) == region.TreadRegion(original);
    }

    internal float EstimateWindowQueueDelay(VillagerController enemy)
    {
        CleanupWaiters();
        int ahead = waiters.IndexOf(enemy);
        if (ahead < 0)
        {
            ahead = waiters.Count;
        }
        if (owner != null && owner != enemy && !waiters.Contains(owner))
        {
            ahead++;
        }
        return ahead * traversalDuration;
    }

    internal int ReadOccupiedAndWaitingCount(VillagerController exclude)
    {
        CleanupWaiters();
        int count = 0;
        for (int i = 0; i < waiters.Count; i++)
        {
            VillagerController waiter = waiters[i];
            if (waiter != null && waiter != exclude)
            {
                count++;
            }
        }

        if (owner != null && owner != exclude && !waiters.Contains(owner))
        {
            count++;
        }

        return count;
    }

    internal bool IsQueuedOrOwner(VillagerController enemy)
    {
        CleanupWaiters();
        if (enemy == null)
        {
            return false;
        }

        if (owner == enemy)
        {
            return true;
        }

        return waiters.Contains(enemy);
    }

    internal bool CanEnterWindowQueue(VillagerController enemy)
    {
        CleanupWaiters();
        return windowPoint != null && !windowPoint.IsPassageReservedByOther(this) && (owner == null || owner == enemy)
            && (waiters.Count == 0 || waiters[0] == enemy);
    }

    internal bool TryReadQueueLeader(VillagerController enemy, out VillagerController leader, out int queueIndex)
    {
        CleanupWaiters();
        queueIndex = waiters.IndexOf(enemy);
        leader = owner;
        if (leader == null && waiters.Count > 0)
        {
            leader = waiters[0];
        }
        return leader != null && leader != enemy;
    }

    public static bool IsPointOnAnyPlatformSide(Vector3 point)
    {
        for (int i = 0; i < activeRoutes.Count; i++)
        {
            EnemyWindowTraversalRoute route = activeRoutes[i];
            if (route != null && route.isActiveAndEnabled && route.IsPointOnPlatformSide(point))
            {
                return true;
            }
        }

        return false;
    }

    public Vector3 RegisterAndGetWaitingPoint(VillagerController enemy, EnemyWindowTraversalPlan plan)
    {
        CleanupWaiters();
        // 远处和楼下角色先正常赶往入口，抵达同层窗前才参与实体排队。
        // 否则水平距离很近的楼下角色会占据队首，却无法开始翻越。
        if (enemy != owner && (Mathf.Abs(enemy.transform.position.y - plan.sourceGround.y) > maximumSourceLevelDifference || Vector3.ProjectOnPlane(enemy.transform.position - plan.sourceGround, Vector3.up).sqrMagnitude > 9f))
        {
            waiters.Remove(enemy);
            waiterSideSigns.Remove(enemy);
            return plan.sourceGround;
        }

        waiterSideSigns[enemy] = plan.sourceSideSign;

        if (!waiters.Contains(enemy))
        {
            // 同帧发现窗口的顺序来自脚本更新顺序，不代表抵达窗口的顺序。
            // 新加入者按窗前距离插队，避免远处队首被近处等候者堵在后方。
            // 已开始翻越的占用者始终保留优先权。
            Vector3 newcomerOffset = enemy.transform.position - plan.sourceGround;
            newcomerOffset.y = 0f;
            int insertIndex = waiters.Count;
            for (int i = 0; i < waiters.Count; i++)
            {
                if (waiters[i] == owner)
                {
                    continue;
                }

                Vector3 waiterOffset = waiters[i].transform.position - plan.sourceGround;
                waiterOffset.y = 0f;
                if (newcomerOffset.sqrMagnitude + 0.01f < waiterOffset.sqrMagnitude)
                {
                    insertIndex = i;
                    break;
                }
            }

            waiters.Insert(insertIndex, enemy);
        }

        // 前排通过后，原队首可能被已经走到窗前的后排挡住。
        // 空闲窗口优先接纳实际抵达入口的人；只在距离明显领先时换首，
        // 不逐帧重排整队，也不抢占正在翻越的角色。
        Vector3 currentDistanceWindow = Vector3.ProjectOnPlane(enemy.transform.position - plan.sourceGround, Vector3.up);
        if (owner == null && waiters.Count > 1 && waiters[0] != enemy && currentDistanceWindow.magnitude <= Mathf.Max(captureDistance, queueSpacing * 1.5f))
        {
            float queueFirstDistanceWindow = Vector3.ProjectOnPlane(waiters[0].transform.position - plan.sourceGround, Vector3.up).magnitude;
            if (queueFirstDistanceWindow > currentDistanceWindow.magnitude + Mathf.Max(.25f, queueSpacing * .5f))
            {
                waiters.Remove(enemy);
                waiters.Insert(0, enemy);
            }
        }

        // 同一窗侧分别计算排位索引，避免对面楼层排队占满本侧候场位。
        int index = 0;
        for (int i = 0; i < waiters.Count; i++)
        {
            VillagerController candidate = waiters[i];
            if (candidate == enemy)
            {
                break;
            }

            if (waiterSideSigns.TryGetValue(candidate, out int candidateSide) && candidateSide == plan.sourceSideSign)
            {
                index++;
            }
        }

        Vector3 outward = windowPoint.NormalWorld * plan.sourceSideSign;
        outward.y = 0f;
        if (outward.sqrMagnitude > 0.001f)
        {
            outward.Normalize();
        }

        Vector3 waitingPoint = plan.sourceGround + outward * index * queueSpacing;
        if (index == 0)
        {
            return plan.sourceGround;
        }

        // 窄平台的队尾可能越过木板边缘，先尝试沿墙侧向分摊排队位，无有效支撑再原地等待前方释放。
        Vector3 waitingGround = plan.sourceGround;
        int sampleCount = Mathf.Clamp(Mathf.CeilToInt(index * queueSpacing / 0.2f), 1, 32);
        bool straightLineValid = true;
        for (int sampleIndex = 1; sampleIndex <= sampleCount; sampleIndex++)
        {
            Vector3 sample = Vector3.Lerp(plan.sourceGround, waitingPoint, sampleIndex / (float)sampleCount);
            if (!TryFindGround(sample, out waitingGround) || Mathf.Abs(waitingGround.y - plan.sourceGround.y) > Mathf.Max(0.15f, enemy.maximumGroundStepUp))
            {
                straightLineValid = false;
                break;
            }
        }

        if (straightLineValid)
        {
            return waitingGround;
        }

        Vector3 tangent = Vector3.Cross(Vector3.up, outward);
        float stepSide;
        if ((index & 1) == 1)
        {
            stepSide = 1f;
        }
        else
        {
            stepSide = -1f;
        }

        int tier = (index + 1) / 2;
        float[] tangentMultipliers = { stepSide * tier, -stepSide * tier, stepSide * (tier + 1) };
        for (int candidateIndex = 0; candidateIndex < tangentMultipliers.Length; candidateIndex++)
        {
            Vector3 lateralCandidate = plan.sourceGround + outward * 0.45f + tangent * (tangentMultipliers[candidateIndex] * Mathf.Max(0.65f, queueSpacing * 0.8f));
            if (TryFindGround(lateralCandidate, out Vector3 lateralGround) &&
                Mathf.Abs(lateralGround.y - plan.sourceGround.y) <= Mathf.Max(0.15f, enemy.maximumGroundStepUp))
            {
                return lateralGround;
            }
        }

        return enemy.transform.position;
    }

    public bool TryAcquire(VillagerController enemy) => TryRequest(enemy, out _);
    public GameArchitecture.ObjectIdentity TraversalIdentity => traversalRegister.Identity;

    public GameArchitecture.TraversalRequestResult RequestTraversal(VillagerController enemy, GameArchitecture.RequestContext request)
    {
        if (!isActiveAndEnabled || enemy == null || enemy.actionCoordinator == null)
        {
            return GameArchitecture.TraversalRequestResult.Reject(GameArchitecture.RejectionReason.ObjectHasInvalidate);
        }

        if (enemy.IsDead)
        {
            return GameArchitecture.TraversalRequestResult.Reject(GameArchitecture.RejectionReason.HasDeath);
        }

        var reason = traversalRegister.ValidateRequest(request, enemy.actionCoordinator.CurrentHandle);
        if (reason != GameArchitecture.RejectionReason.None)
        {
            return GameArchitecture.TraversalRequestResult.Reject(reason);
        }

        if (TryRequestCore(enemy, out var /* 凭证。 */ token))
        {
            return GameArchitecture.TraversalRequestResult.Accept(token);
        }
        else
        {
            return GameArchitecture.TraversalRequestResult.Reject(GameArchitecture.RejectionReason.PermissionBeingOccupancy);
        }
    }

    public bool TryRequest(VillagerController enemy, out GameArchitecture.TraversalToken token)
    {
        global::GameArchitecture.ActionHandle action;
        if (enemy != null && enemy.actionCoordinator != null)
        {
            action = enemy.actionCoordinator.CurrentHandle;
        }
        else
        {
            action = default;
        }

        var result = RequestTraversal(enemy, new GameArchitecture.RequestContext("通路兼容入口", action.Object, TraversalIdentity, action.Id));
        token = result.Token;
        return result.HasAccept;
    }

    private bool TryRequestCore(VillagerController enemy, out GameArchitecture.TraversalToken token)
    {
        token = default;
        if (!isActiveAndEnabled || enemy == null || enemy.actionCoordinator == null || !enemy.actionCoordinator.CurrentHandle.Valid)
        {
            return false;
        }

        CleanupWaiters();
        if (windowPoint == null || windowPoint.IsPassageReservedByOther(this) || owner != null && owner != enemy)
        {
            return false;
        }

        if (waiters.Count > 0 && waiters[0] != enemy)
        {
            return false;
        }

        owner = enemy;
        occupancyToken = traversalRegister.Register(enemy.actionCoordinator.CurrentHandle);
        token = occupancyToken;
        return token.Valid;
    }

    public void Release(VillagerController enemy)
    {
        if (owner == enemy)
        {
            ReleaseTraversal(occupancyToken, GameArchitecture.ReleaseReason.Cancel);
        }

        waiters.Remove(enemy);
        waiterSideSigns.Remove(enemy);
    }

    internal bool HasCrossingActor => owner != null && TraversalValid(occupancyToken);

    private void EnsureWindowReference()
    {
        if (windowPoint == null)
        {
            windowPoint = GetComponent<WindowTraversalPoint>();
        }
    }

    public bool TryAcquireWindowSideTread(bool platformSide, out Vector3 result)
    {
        EnsureWindowReference();
        result = default;
        if (windowPoint)
        {
            global::WindowTraversalPoint callReceiver6 = windowPoint;
            int selectedValue5;
            if (platformSide)
            {
                selectedValue5 = platformSideSign;
            }
            else
            {
                selectedValue5 = -platformSideSign;
            }

            return TryFindGround(callReceiver6.GetApproachProbePosition(selectedValue5), out result);
        }
        else
        {
            return false;
        }
    }

    private bool TryFindGround(Vector3 probePosition, out Vector3 groundPoint)
    {
        groundPoint = default;
        Vector3 origin = probePosition;
        origin.y = windowPoint.OpeningCenterWorld.y + windowPoint.openingHeight * 0.5f + windowPoint.groundProbeHeight;
        RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, windowPoint.groundProbeDistance, windowPoint.groundMask, QueryTriggerInteraction.Ignore);
        float nearestDistance = float.MaxValue;
        bool found = false;
        for (int i = 0; i < hits.Length; i++)
        {
            Collider candidate = hits[i].collider;
            if (candidate == null || windowPoint.ShouldIgnoreCollider(candidate) || candidate.GetComponentInParent<VillagerController>() != null || candidate.GetComponentInParent<LeonController>() != null || hits[i].normal.y < 0.45f || hits[i].distance >= nearestDistance)
            {
                continue;
            }

            nearestDistance = hits[i].distance;
            groundPoint = hits[i].point;
            found = true;
        }

        return found;
    }

    public bool TraversalValid(GameArchitecture.TraversalToken token) => isActiveAndEnabled && traversalRegister.Valid(token);
    public bool ReleaseTraversal(GameArchitecture.TraversalToken token, GameArchitecture.ReleaseReason reason)
    {
        if (!traversalRegister.Release(token, reason))
        {
            return false;
        }

        if (owner != null)
        {
            waiterSideSigns.Remove(owner);
        }
        waiters.Remove(owner);
        owner = null;
        occupancyToken = default;
        return true;
    }

    public void CancelWait(VillagerController character)
    {
        if (owner != character)
        {
            waiters.Remove(character);
            if (character != null)
            {
                waiterSideSigns.Remove(character);
            }
        }
    }

    private void CleanupWaiters()
    {
        for (int i = waiters.Count - 1; i >= 0; i--)
        {
            VillagerController waiter = waiters[i];
            if (waiter == null || waiter.IsDead || !waiter.isActiveAndEnabled
                || waiter != owner && waiter.CurrentState != VillagerState.Chase)
            {
                waiters.RemoveAt(i);
                if (waiter != null)
                {
                    waiterSideSigns.Remove(waiter);
                }
            }
        }

        if (owner == null || owner.IsDead || !owner.isActiveAndEnabled || owner.actionCoordinator == null || occupancyToken.Action.Object != owner.actionCoordinator.Identity)
        {
            traversalRegister.Release(occupancyToken, GameArchitecture.ReleaseReason.Deactivate);
            owner = null;
            occupancyToken = default;
        }
    }
}

public struct EnemyWindowTraversalPlan
{
    public EnemyWindowTraversalRoute route;
    public Vector3 sourceGround;
    public Vector3 destinationGround;
    public Vector3 travelDirection;
    public Quaternion facingRotation;
    public int sourceSideSign;
}
