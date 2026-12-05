using System.Collections.Generic;
using Pathfinding;
using UnityEngine;

/// <summary>A* 异步寻路请求当前状态。</summary>
public enum PathAgentState
{
    Idle,
    Calculating,
    Valid,
    Arrived,
    Failed,
    Cancelled
}

/// <summary>
/// 敌人 A* 寻路代理：联合分区导航与正式通路计算路径并输出水平移动方向，
/// 不直接改写角色坐标（根位姿统一由 CharacterMotionExecutor 凭授权落盘）。
/// </summary>
[RequireComponent(typeof(Seeker))]
[RequireComponent(typeof(FunnelModifier))]
[DefaultExecutionOrder(-100)]
public class PathAgent : MonoBehaviour
{
    [Header("寻路设置")]
    public float repathRate = 0.5f;
    public float waypointReachedRadius = 0.5f;
    public float destinationChangeThreshold = 0.5f;
    public float arrivedDestinationChangeThreshold = 0.2f;
    public float failedRetryDelay = 1f;
    public float graphSnapDistance = 3f;
    public float graphSnapHeight = 1f;
    public float destinationSnapDistance = 1.25f;
    public float destinationSnapHeight = 1.5f;
    public float pursuitDestinationSnapDistance = 4f;
    public float pursuitDestinationSnapHeight = 2f;
    /// <summary>追击目标级别容差。追击目标投影必须接近目标真实楼层，避免二层目标被投影回楼梯或一层。</summary>
    [Tooltip("追击目标投影必须接近目标真实楼层，避免二层目标被投影回楼梯或一层")]
    [Min(0.1f)]
    public float pursuitTargetLevelTolerance = 0.35f;
    /// <summary>追击地面后备最大掉落。玩家站在谷堆等非法抬高表面时，允许回退到同一区域的较低地面。楼梯采用连续踏面路径。</summary>
    [Tooltip("玩家站在谷堆等非法抬高表面时，允许回退到同一区域的较低地面。楼梯采用连续踏面路径。")]
    [Min(0.1f)]
    public float pursuitGroundFallbackMaximumDrop = 1.8f;
    /// <summary>追击目标解析间隔，避免每名敌人每帧遍历整张导航图。</summary>
    [Tooltip("追击目标解析间隔，避免每名敌人每帧遍历整张导航图。")]
    [Min(0.05f)]
    public float pursuitResolveInterval = 0.2f;
    /// <summary>玩家移动超过该距离时立即重新解析追击目标。</summary>
    [Tooltip("玩家移动超过该距离时立即重新解析追击目标。")]
    [Min(0.05f)]
    public float pursuitResolveMoveThreshold = 0.35f;
    public float maxOrdinaryPathY = 2.75f;
    /// <summary>最大路径高度上方端点集合。</summary>
    public float maxPathHeightAboveEndpoints = 2f;
    public float maxPathVerticalStep = 0.6f;
    public float waypointVerticalReachedTolerance = 0.35f;
    [Range(1f, 89f)]
    public float maxPathSlope = 50f;
    /// <summary>是否启用路径点观察前方。</summary>
    [Header("路径拐点裁剪")]
    public bool enableWaypointLookAhead = true;
    [Range(1, 12)]
    public int maxWaypointLookAhead = 8;
    /// <summary>是否显示路径辅助线集合。</summary>
    public bool showPathGizmos;
    /// <summary>最大静态障碍危险区集合。</summary>
    [Header("静态障碍路线规避")]
    [Min(1)]
    public int maximumStaticObstacleHazards = 3;
    /// <summary>静态障碍危险区存活时长。</summary>
    [Min(0.1f)]
    public float staticObstacleHazardLifetime = 4f;
    [Min(0.1f)]
    public float staticObstacleHazardPadding = 0.8f;
    [Min(1f)]
    public float staticObstacleCostMultiplier = 12f;
    [Min(0.05f)]
    public float staticObstacleRepathDelay = 0.1f;
    /// <summary>是否当前有效路径始终保持追击主线。首次确认真实静态障碍后只辅助重算一次；当前有效路径始终保持追击主线。</summary>
    [Header("追击辅助重算")]
    [Tooltip("首次确认真实静态障碍后只辅助重算一次；当前有效路径始终保持追击主线。")]
    public bool repathOnNewValidatedHazard = true;
    private Seeker seeker;
    private VillagerController movementController;
    private EnemyNavigationPreciseLink[] navigationLinks;
    private Vector3 destination;
    private bool hasDestination;
    private bool stopped;
    private List<Vector3> path = new(64);
    private readonly List<GraphNode> localCandidate = new(128);
    private List<Vector3> pendingPath = new(64);
    private bool[] preciseWaypoint = new bool[64];
    private bool[] subsequentPreciseWaypoint = new bool[65];
    private float[] remainingSegmentLong = new float[64];
    private int projectionImageVersion = -1;
    private int pathImageVersion = -1;
    private NavigationQueryService pathQueryService;
    private bool crossLayerRequest;
    private RequestContext[] requestPool;
    internal float pathfindingEnqueueTime, latestTrimRequest;
    internal bool UrgentPathfinding => !HasUsablePathData() || crossLayerRequest;

    private NavigationQueryService Query
    {
        get
        {
            if (EnemyAIManager.HasInstance)
            {
                return EnemyAIManager.Instance.NavigationQuery;
            }
            else
            {
                return null;
            }
        }
    }

    private int pendingPathVersion;
    private int currentWaypoint;
    private int requestVersion;
    private float lastRepathTime;
    private float nextRetryTime;
    private Vector3 pathRequestOrigin;
    private readonly List<StaticObstacleHazard> staticObstacleHazards = new List<StaticObstacleHazard>();
    /// <summary>下一次静态障碍重新寻路时间。</summary>
    private float nextStaticObstacleRepathTime;
    /// <summary>是否存在待处理的静态障碍重新寻路。</summary>
    private bool pendingStaticObstacleRepath;
    /// <summary>是否缓存了待执行的静态障碍重新寻路。</summary>
    private bool queuedStaticObstacleRepath;
    /// <summary>追击分辨率缓存是否已初始化。</summary>
    private bool pursuitResolutionCacheInitialized;
    /// <summary>是否缓存追击分辨率已成功。</summary>
    private bool cachedPursuitResolutionSucceeded;
    private Vector3 cachedRawPursuitTarget;
    private Vector3 cachedResolvedPursuitTarget;
    private uint cachedPursuitOriginArea;
    private float nextPursuitResolveTime;
    /// <summary>下一次路径点观察前方时间。</summary>
    private float nextWaypointLookAheadTime;
    /// <summary>追击分辨率失败开始时间。</summary>
    private float pursuitResolutionFailureStartedTime = float.NegativeInfinity;
    public PathAgentState CurrentPathState { get; private set; } = PathAgentState.Idle;

    public int CurrentWaypointIndex
    {
        get
        {
            if (path.Count > 0)
            {
                return currentWaypoint;
            }
            else
            {
                return -1;
            }
        }
    }

    public int PathRequestVersion => requestVersion;
    public bool hasPath => CurrentPathState == PathAgentState.Valid && path != null && currentWaypoint < path.Count;
    public bool HasDestination => hasDestination;
    public Vector3 Destination => destination;
    public bool IsAvoidingStaticObstacle => staticObstacleHazards.Count > 0;
    /// <summary>是否具有追击分辨率失败。</summary>
    public bool HasPursuitResolutionFailure { get; private set; }

    public float PursuitResolutionFailureDuration
    {
        get
        {
            if (HasPursuitResolutionFailure && !float.IsNegativeInfinity(pursuitResolutionFailureStartedTime))
            {
                return Time.time - pursuitResolutionFailureStartedTime;
            }
            else
            {
                return 0f;
            }
        }
    }

    public bool TryGetCurrentWaypoint(out Vector3 waypoint)
    {
        waypoint = default;
        if (!hasPath)
        {
            return false;
        }

        waypoint = path[currentWaypoint];
        return true;
    }

    public bool isStopped
    {
        get => stopped;
        set
        {
            if (stopped == value)
            {
                return;
            }

            stopped = value;
            if (stopped)
            {
                global::NavigationQueryService receiverValue4 = Query;
                if (!global::System.Object.ReferenceEquals(receiverValue4, null))
                {
                    receiverValue4.Revoke(this);
                }

                pendingPath.Clear();
                requestVersion++;
                pendingStaticObstacleRepath = false;
                queuedStaticObstacleRepath = false;
                if (seeker != null && !seeker.IsDone())
                {
                    CancelCalculate();
                }

                path.Clear();
                currentWaypoint = 0;
                CurrentPathState = PathAgentState.Cancelled;
            }
        }
    }

    public float remainingDistance
    {
        get
        {
            if (!hasPath)
            {
                return 0f;
            }

            return Vector3.Distance(transform.position, path[currentWaypoint]) + remainingSegmentLong[currentWaypoint];
        }
    }

    public Vector3 desiredVelocity
    {
        get
        {
            return desiredDirection * speed;
        }
    }

    public Vector3 desiredDirection
    {
        get
        {
            if (stopped || !hasPath)
            {
                return Vector3.zero;
            }

            Vector3 direction = path[currentWaypoint] - transform.position;
            direction.y = 0f;
            float verticalContinuationRadius = Mathf.Min(waypointReachedRadius * 0.25f, 0.08f);
            if (direction.sqrMagnitude <= verticalContinuationRadius * verticalContinuationRadius && Mathf.Abs(path[currentWaypoint].y - transform.position.y) > Mathf.Max(0.05f, waypointVerticalReachedTolerance) && currentWaypoint + 1 < path.Count)
            {
                direction = path[currentWaypoint + 1] - transform.position;
                direction.y = 0f;
            }

            if (direction.sqrMagnitude <= 0.0001f)
            {
                return Vector3.zero;
            }
            else
            {
                return direction.normalized;
            }
        }
    }

    public float speed { get; set; } = 3.5f;

    public bool isOnNavMesh
    {
        get
        {
            if (AstarPath.active == null || AstarPath.active.graphs == null || AstarPath.active.graphs.Length == 0)
            {
                return false;
            }

            NNInfo nearest = AstarPath.active.GetNearest(transform.position, NearestNodeConstraint.Walkable);
            if (nearest.node == null)
            {
                return false;
            }

            return Vector3.Distance(transform.position, nearest.position) <= graphSnapDistance;
        }
    }

    internal void BindingPreciseTraversal(EnemyNavigationPreciseLink[] traversal)
    {
        navigationLinks = traversal;
        if (path.Count > 0)
        {
            CachePathProperty();
        }
    }

    void Start()
    {
        seeker = GetComponent<Seeker>();
        movementController = GetComponent<VillagerController>();
        if (navigationLinks == null && EnemyAIManager.HasInstance)
        {
            BindingPreciseTraversal(EnemyAIManager.Instance.preciseTraversal);
        }

        if (seeker != null)
        {
            seeker.drawGizmos = false;
            seeker.detailedGizmos = false;
        }

        FunnelModifier funnel = GetComponent<FunnelModifier>();
        if (funnel != null)
        {
            funnel.splitAtEveryPortal = true;
        }

        lastRepathTime = float.NegativeInfinity;
        requestPool = new RequestContext[4];
        for (int sequence = 0; sequence < requestPool.Length; sequence++)
        {
            requestPool[sequence] = new RequestContext(this);
        }

        nextWaypointLookAheadTime = Time.time + (GetInstanceID() & 15) * .00625f;
    }

    void Update()
    {
        PruneExpiredStaticObstacleHazards();
        var currentQuery = Query;
        if (currentQuery != null && currentQuery.CanQuery && (pathQueryService != currentQuery || pathImageVersion != currentQuery.Version))
        {
            pathQueryService = currentQuery;
            pathImageVersion = currentQuery.Version;
            requestVersion++;
            pendingPath.Clear();
            if (path.Count > 0)
            {
                CachePathProperty();
            }

            if (hasDestination && !stopped)
            {
                RequestPath();
            }
        }

        ApplyPendingPath();
        if (stopped || !hasDestination || seeker == null)
        {
            return;
        }

        AdvanceWaypoint();
        TryStartQueuedStaticObstacleRepath();
        if (CurrentPathState == PathAgentState.Valid || CurrentPathState == PathAgentState.Calculating || CurrentPathState == PathAgentState.Arrived)
        {
            return;
        }

        if (CurrentPathState == PathAgentState.Failed && Time.time < nextRetryTime)
        {
            return;
        }

        if (Time.time - lastRepathTime >= repathRate && seeker.IsDone())
        {
            RequestPath();
        }
    }

    public bool SetDestination(Vector3 target)
    {
        if (Query == null || !Query.CanQuery)
        {
            return false;
        }

        if (!TryResolveReachableDestination(target, out Vector3 /* 解算后的目标。 */ resolvedTarget))
        {
            RejectUnreachableDestination();
            return false;
        }

        ClearPursuitResolutionFailure();
        return SetResolvedDestination(resolvedTarget);
    }

    /// <summary>
    /// 追击专用目标设置。目标必须投影到与玩家同一高度层的可达节点，
    /// 因此二楼玩家不会被错误投影到一楼或楼梯中段。
    /// </summary>
    public bool SetPursuitDestination(Vector3 target)
    {
        if (Query == null || !Query.CanQuery)
        {
            return false;
        }

        if (!TryResolvePursuitDestination(target, out Vector3 /* 解算后的目标。 */ resolvedTarget))
        {
            MarkPursuitResolutionFailed();
            return false;
        }

        ClearPursuitResolutionFailure();
        return SetResolvedDestination(resolvedTarget);
    }

    private bool SetResolvedDestination(Vector3 resolvedTarget)
    {
        float threshold;
        if (CurrentPathState == PathAgentState.Arrived)
        {
            threshold = arrivedDestinationChangeThreshold;
        }
        else
        {
            threshold = destinationChangeThreshold;
        }

        if (hasDestination && (resolvedTarget - destination).sqrMagnitude < threshold * threshold)
        {
            return false;
        }

        crossLayerRequest = hasDestination && Mathf.Abs(resolvedTarget.y - destination.y) > pursuitTargetLevelTolerance;
        destination = resolvedTarget;
        hasDestination = true;
        requestVersion++;
        pendingPath.Clear();
        pendingStaticObstacleRepath = false;
        queuedStaticObstacleRepath = false;
        if (!HasUsablePathData())
        {
            CurrentPathState = PathAgentState.Idle;
        }

        if (isActiveAndEnabled && !stopped && seeker != null)
        {
            RequestPath();
        }

        return true;
    }

    private void RejectUnreachableDestination()
    {
        global::NavigationQueryService receiverValue7 = Query;
        if (!global::System.Object.ReferenceEquals(receiverValue7, null))
        {
            receiverValue7.Revoke(this);
        }

        requestVersion++;
        pendingStaticObstacleRepath = false;
        queuedStaticObstacleRepath = false;
        if (seeker != null && !seeker.IsDone())
        {
            CancelCalculate();
        }

        hasDestination = false;
        MarkPathFailed();
    }

    private void MarkPursuitResolutionFailed()
    {
        if (HasPursuitResolutionFailure)
        {
            return;
        }

        HasPursuitResolutionFailure = true;
        pursuitResolutionFailureStartedTime = Time.time;
        // 追击投影的单次失败不能抹掉上一条有效主线路径。
        // 如果已经没有路径，则保留旧目的地，让寻路代理仍可按间隔重试。
        if (HasUsablePathData())
        {
            CurrentPathState = PathAgentState.Valid;
            return;
        }

        MarkPathFailed();
    }

    private void ClearPursuitResolutionFailure()
    {
        HasPursuitResolutionFailure = false;
        pursuitResolutionFailureStartedTime = float.NegativeInfinity;
    }

    public void InvalidatePursuitResolutionCache()
    {
        pursuitResolutionCacheInitialized = false;
        nextPursuitResolveTime = 0f;
    }

    public bool TryResolveReachableDestination(Vector3 rawTarget, out Vector3 resolvedTarget)
    {
        return TryResolveDestination(rawTarget, destinationSnapDistance, destinationSnapHeight, out resolvedTarget);
    }

    public bool TryResolvePursuitDestination(Vector3 rawTarget, out Vector3 resolvedTarget)
    {
        resolvedTarget = rawTarget;
        if (AstarPath.active == null || AstarPath.active.graphs == null || AstarPath.active.graphs.Length == 0)
        {
            return false;
        }

        // originInfo（原点信息）：保存同侧高度约束查询的返回结果，避免穿透薄墙或吸到上方屋檐。
        NNInfo originInfo = ReadNormalNavigationPoint(transform.position, 2.5f, 1.5f);
        if (originInfo.node == null || HorizontalDistance(transform.position, originInfo.position) > graphSnapDistance || Mathf.Abs(transform.position.y - ((Vector3)originInfo.position).y) > Mathf.Max(0.1f, graphSnapHeight))
        {
            return false;
        }

        int imageVersion;
        if (Query != null)
        {
            imageVersion = Query.Version;
        }
        else
        {
            imageVersion = -1;
        }

        if (projectionImageVersion != imageVersion)
        {
            pursuitResolutionCacheInitialized = false;
            projectionImageVersion = imageVersion;
        }

        float moveThreshold = Mathf.Max(0.05f, pursuitResolveMoveThreshold);
        bool sameCachedRequest = pursuitResolutionCacheInitialized && cachedPursuitOriginArea == originInfo.node.Area && (rawTarget - cachedRawPursuitTarget).sqrMagnitude < moveThreshold * moveThreshold;
        if (sameCachedRequest && Time.time < nextPursuitResolveTime)
        {
            resolvedTarget = cachedResolvedPursuitTarget;
            return cachedPursuitResolutionSucceeded;
        }

        bool succeeded = TryResolveDestinationOnTargetLevel(rawTarget, originInfo, pursuitDestinationSnapDistance, pursuitDestinationSnapHeight, out resolvedTarget);
        pursuitResolutionCacheInitialized = true;
        cachedPursuitResolutionSucceeded = succeeded;
        cachedRawPursuitTarget = rawTarget;
        cachedResolvedPursuitTarget = resolvedTarget;
        cachedPursuitOriginArea = originInfo.node.Area;
        nextPursuitResolveTime = Time.time + Mathf.Max(0.05f, pursuitResolveInterval);
        return succeeded;
    }

    private bool TryResolveDestinationOnTargetLevel(Vector3 rawTarget, NNInfo originInfo, float maximumSnapDistance, float maximumSnapHeight, out Vector3 resolvedTarget)
    {
        resolvedTarget = rawTarget;
        if (Query == null || !Query.CanQuery)
        {
            return false;
        }

        float tolerance = Mathf.Min(Mathf.Max(.1f, pursuitTargetLevelTolerance), Mathf.Max(.1f, maximumSnapHeight));
        return Query.Projection(rawTarget, originInfo.node.Area, Mathf.Max(.1f, maximumSnapDistance), tolerance, Mathf.Max(tolerance, pursuitGroundFallbackMaximumDrop), maxOrdinaryPathY, out resolvedTarget);
    }

    private bool TryResolveDestination(Vector3 rawTarget, float maximumSnapDistance, float maximumSnapHeight, out Vector3 resolvedTarget)
    {
        resolvedTarget = rawTarget;
        if (AstarPath.active == null || AstarPath.active.graphs == null || AstarPath.active.graphs.Length == 0)
        {
            return false;
        }

        NNInfo originInfo = ReadNormalNavigationPoint(transform.position, graphSnapDistance, graphSnapHeight);
        NNInfo targetInfo = ReadNormalNavigationPoint(rawTarget, maximumSnapDistance, maximumSnapHeight);
        if (originInfo.node == null || targetInfo.node == null)
        {
            return false;
        }

        if (HorizontalDistance(transform.position, originInfo.position) > graphSnapDistance)
        {
            return false;
        }

        if (Mathf.Abs(transform.position.y - ((Vector3)originInfo.position).y) > Mathf.Max(0.1f, graphSnapHeight))
        {
            return false;
        }

        float snapDistance = Mathf.Max(0.1f, maximumSnapDistance);
        if (HorizontalDistance(rawTarget, targetInfo.position) > snapDistance)
        {
            return false;
        }

        if (Mathf.Abs(rawTarget.y - ((Vector3)targetInfo.position).y) > Mathf.Max(0.1f, maximumSnapHeight))
        {
            return false;
        }

        if (originInfo.node.Area != targetInfo.node.Area && !TryFindConnectedPathOrigin(targetInfo, out _))
        {
            return false;
        }

        resolvedTarget = targetInfo.position;
        return true;
    }

    private NNInfo ReadNormalNavigationPoint(Vector3 position, float distance, float heightDifference)
    {
        var region = HouseThreeRegionNavigation.Current;
        if (region != null)
        {
            var regionValue = region.TreadRegion(position);
            if (regionValue == VillageTraversalRegion.SecondFloorIndoors || regionValue == VillageTraversalRegion.SecondFloorOuterPlatform)
            {
                return region.ReadSameSideNavigationPoint(position, regionValue == VillageTraversalRegion.SecondFloorOuterPlatform, distance, heightDifference);
            }
        }

        return AstarPath.active.GetNearest(position, NearestNodeConstraint.Walkable);
    }

    public void ResetPath()
    {
        CancelPath();
    }

    /// <summary>供对象池归还与复用时重置寻路状态、危险区与追击解析缓存。</summary>
    internal void ResetForPool()
    {
        ResetPath();
        stopped = false;
        staticObstacleHazards.Clear();
        nextStaticObstacleRepathTime = 0f;
        pendingStaticObstacleRepath = false;
        queuedStaticObstacleRepath = false;
        pursuitResolutionCacheInitialized = false;
        cachedPursuitResolutionSucceeded = false;
        cachedRawPursuitTarget = Vector3.zero;
        cachedResolvedPursuitTarget = Vector3.zero;
        cachedPursuitOriginArea = 0;
        nextPursuitResolveTime = 0f;
        nextWaypointLookAheadTime = 0f;
        pursuitResolutionFailureStartedTime = float.NegativeInfinity;
        lastRepathTime = float.NegativeInfinity;
        nextRetryTime = 0f;
    }

    public bool ForceRepath()
    {
        if (!hasDestination || stopped || seeker == null || !isActiveAndEnabled || !seeker.IsDone())
        {
            return false;
        }

        requestVersion++;
        if (!HasUsablePathData())
        {
            CurrentPathState = PathAgentState.Idle;
        }

        lastRepathTime = float.NegativeInfinity;
        nextRetryTime = 0f;
        RequestPath();
        return true;
    }

    public bool RegisterStaticObstacleHazard(RaycastHit hit, float bodyRadius)
    {
        if (!IsValidatedStaticObstacleHit(hit, bodyRadius))
        {
            return false;
        }

        PruneExpiredStaticObstacleHazards();
        float radius = Mathf.Max(0.5f, bodyRadius + Mathf.Max(0.1f, staticObstacleHazardPadding));
        float expiryTime = Time.time + Mathf.Max(0.1f, staticObstacleHazardLifetime);
        HouseThreeRegionNavigation outerRegion = HouseThreeRegionNavigation.Current;
        if (outerRegion != null && outerRegion.IsOnSecondFloorOuterPlatform(transform.position))
        {
            // 狭窄木板桥与二楼外平台避免单个刮蹭产生大半径长效障碍，防止封死唯一通行通道。
            radius = Mathf.Min(radius, 0.45f);
            expiryTime = Time.time + Mathf.Clamp(staticObstacleHazardLifetime, 0.1f, 1.8f);
        }
        int existingIndex = -1;
        for (int index = 0; index < staticObstacleHazards.Count; index++)
        {
            StaticObstacleHazard existing = staticObstacleHazards[index];
            Vector3 offset = existing.center - hit.point;
            offset.y = 0f;
            if (offset.sqrMagnitude <= Mathf.Min(existing.radius, radius) * Mathf.Min(existing.radius, radius))
            {
                existingIndex = index;
                break;
            }
        }

        StaticObstacleHazard hazard = new StaticObstacleHazard(hit.point, radius, expiryTime);
        bool isNewHazard = existingIndex < 0;
        if (!isNewHazard)
        {
            staticObstacleHazards[existingIndex] = hazard;
        }
        else
        {
            int maximumCount = Mathf.Max(1, maximumStaticObstacleHazards);
            if (staticObstacleHazards.Count >= maximumCount)
            {
                staticObstacleHazards.RemoveAt(0);
            }

            staticObstacleHazards.Add(hazard);
        }

        // 追击本身永远不让位给重算。这里只在首次确认真实障碍时，
        // 在保留当前有效路线的前提下申请一次辅助路径。
        if (!hasDestination || stopped || seeker == null || !isActiveAndEnabled || !repathOnNewValidatedHazard || !isNewHazard)
        {
            return true;
        }

        if (Time.time < nextStaticObstacleRepathTime)
        {
            queuedStaticObstacleRepath = true;
            return true;
        }

        nextStaticObstacleRepathTime = Time.time + Mathf.Max(0.05f, staticObstacleRepathDelay);
        if (!seeker.IsDone())
        {
            // 避免取消正在计算的请求而产生无意义的取消日志。
            // 当前请求结束后会丢弃其结果并立即使用危险区快照重算。
            pendingStaticObstacleRepath = true;
            return true;
        }

        StartStaticObstacleRepath();
        return true;
    }

    public void CancelPath()
    {
        global::NavigationQueryService receiverValue9 = Query;
        if (!global::System.Object.ReferenceEquals(receiverValue9, null))
        {
            receiverValue9.Revoke(this);
        }

        requestVersion++;
        pendingStaticObstacleRepath = false;
        queuedStaticObstacleRepath = false;
        if (seeker != null && !seeker.IsDone())
        {
            CancelCalculate();
        }

        ClearPathData();
        hasDestination = false;
        staticObstacleHazards.Clear();
        ClearPursuitResolutionFailure();
        InvalidatePursuitResolutionCache();
        CurrentPathState = PathAgentState.Cancelled;
    }

    private bool IsValidatedStaticObstacleHit(RaycastHit hit, float bodyRadius)
    {
        if (hit.collider == null)
        {
            return false;
        }

        float minimumDistance = 0.005f;
        if (hit.distance <= minimumDistance)
        {
            return false;
        }

        Vector3 point = hit.point;
        if (float.IsNaN(point.x) || float.IsNaN(point.y) || float.IsNaN(point.z) || float.IsInfinity(point.x) || float.IsInfinity(point.y) || float.IsInfinity(point.z))
        {
            return false;
        }

        Vector3 offset = point - transform.position;
        offset.y = 0f;
        float maximumDistance = Mathf.Max(0.5f, bodyRadius) + hit.distance + 0.35f;
        if (offset.sqrMagnitude > maximumDistance * maximumDistance)
        {
            return false;
        }

        if (point.sqrMagnitude <= 0.000001f && transform.position.sqrMagnitude > maximumDistance * maximumDistance)
        {
            return false;
        }

        Vector3 normal = hit.normal;
        return normal.sqrMagnitude > 0.0001f;
    }

    private void TryStartQueuedStaticObstacleRepath()
    {
        if (!queuedStaticObstacleRepath || stopped || !hasDestination || seeker == null || !seeker.IsDone() || Time.time < nextStaticObstacleRepathTime)
        {
            return;
        }

        queuedStaticObstacleRepath = false;
        nextStaticObstacleRepathTime = Time.time + Mathf.Max(0.05f, staticObstacleRepathDelay);
        StartStaticObstacleRepath();
    }

    private void StartStaticObstacleRepath()
    {
        requestVersion++;
        if (!HasUsablePathData())
        {
            CurrentPathState = PathAgentState.Idle;
        }

        lastRepathTime = float.NegativeInfinity;
        nextRetryTime = 0f;
        RequestPath();
    }

    /// <summary>在完成翻窗退出或通行切换后立即请求重新寻路，不受常规重寻路间隔节流。</summary>
    public void RequestImmediateRepath()
    {
        lastRepathTime = float.NegativeInfinity;
        nextRetryTime = 0f;
        if (hasDestination)
        {
            RequestPath();
        }
    }

    private void RequestPath()
    {
        if (Query == null)
        {
            MarkPathFailed(HasUsablePathData());
            return;
        }

        Query.QueueUp(this);
    }

    private void CancelCalculate()
    {
        CombatPerformanceCounters.pathfindingCancel++;
        seeker.CancelCurrentPathRequest();
    }

    internal bool TryCommitPathfinding()
    {
        if (!isActiveAndEnabled || stopped || !hasDestination || seeker == null || !seeker.IsDone() || Query == null || !Query.CanQuery || requestPool == null)
        {
            return false;
        }

        if (!crossLayerRequest && HasUsablePathData() && Time.time - lastRepathTime < Mathf.Max(.05f, repathRate))
        {
            return false;
        }

        if (!crossLayerRequest && Time.time < nextRetryTime)
        {
            return false;
        }

        RequestContext context = null;
        foreach (var item in requestPool)
        {
            if (item.request == null || item.request.pathID != item.pathIdentifier || item.request.PipelineState == PathState.Returned)
            {
                context = item;
                break;
            }
        }

        if (context == null)
        {
            return false;
        }

        context.version = ++requestVersion;
        context.imageService = Query;
        context.imageVersion = Query.Version;
        context.startPoint = ResolvePhysicallyReachablePathOrigin();
        context.endPoint = destination;
        pathRequestOrigin = context.startPoint;
        lastRepathTime = Time.time;
        crossLayerRequest = false;
        PruneExpiredStaticObstacleHazards();
        context.avoid.Set(staticObstacleHazards, Mathf.Max(1, staticObstacleCostMultiplier));
        ABPath request = ABPath.Construct(context.startPoint, context.endPoint, context.callback);
        context.request = request;
        context.pathIdentifier = request.pathID;
        if (staticObstacleHazards.Count > 0)
        {
            request.traversalConstraint.traversalProvider = context.avoid;
            request.traversalCosts.traversalProvider = context.avoid;
        }

        if (!hasPath)
        {
            CurrentPathState = PathAgentState.Calculating;
        }

        CombatPerformanceCounters.pathfindingCommit++;
        seeker.StartPath(request);
        return true;
    }

    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "PathAgent+请求上下文")]
    private sealed class RequestContext
    {
        internal Path request;
        internal ushort pathIdentifier;
        internal int version, imageVersion;
        internal NavigationQueryService imageService;
        internal Vector3 startPoint, endPoint;
        internal readonly OnPathDelegate callback;
        internal readonly StaticObstacleTraversalProvider avoid = new();
        private readonly PathAgent host;
        internal RequestContext(PathAgent host)
        {
            this.host = host;
            callback = Complete;
        }

        private void Complete(Path result)
        {
            if (host != null && ReferenceEquals(request, result) && result.pathID == pathIdentifier)
            {
                host.OnPathComplete(result, this);
            }
        }
    }

    private Vector3 ResolvePhysicallyReachablePathOrigin()
    {
        if (AstarPath.active == null)
        {
            return transform.position;
        }

        var target = ReadNormalNavigationPoint(destination, 2.5f, 1.5f);
        if (TryFindConnectedPathOrigin(target, out Vector3 entry))
        {
            return entry;
        }

        // 保留原有重试入口。角色仍须通过实际运动检查才能沿路走过去。
        var nearest = ReadNormalNavigationPoint(transform.position, 2.5f, 1.5f);
        if (target.node != null && nearest.node != null && nearest.node.Area == target.node.Area)
        {
            return nearest.position;
        }
        return transform.position;
    }

    internal bool TryFindConnectedPathOrigin(Vector3 target, out Vector3 origin)
    {
        origin = transform.position;
        if (AstarPath.active == null)
        {
            return false;
        }

        return TryFindConnectedPathOrigin(ReadNormalNavigationPoint(target, destinationSnapDistance, destinationSnapHeight), out origin);
    }

    private bool TryFindConnectedPathOrigin(NNInfo targetInfo, out Vector3 origin)
    {
        Vector3 currentPosition = transform.position;
        origin = currentPosition;
        if (movementController == null || AstarPath.active == null || targetInfo.node == null)
        {
            return false;
        }

        NNInfo nearestInfo = ReadNormalNavigationPoint(currentPosition, 2.5f, 1.5f);
        if (nearestInfo.node != null && nearestInfo.node.Area == targetInfo.node.Area)
        {
            if (HorizontalDistance(currentPosition, nearestInfo.position) <= graphSnapDistance
                && Mathf.Abs(currentPosition.y - ((Vector3)nearestInfo.position).y) <= graphSnapHeight
                && !LocatedInStaticHazardZone(nearestInfo.position) && movementController.CanMoveDirectlyToNavigationPoint(nearestInfo.position, true))
            {
                origin = nearestInfo.position;
                return true;
            }
        // 图上连通不等于胶囊能走到该点。先查找物理可达的相邻起点，
        // 否则贴住台沿时每次重算都会再次把角色交给同一个障碍后方。
        }

        float maximumDistance = Mathf.Max(0.5f, graphSnapDistance);
        float bestDistanceSqr = maximumDistance * maximumDistance;
        Vector3 bestPoint = currentPosition;
        bool found = false;
        if (Query == null || !Query.RecoverCollection(currentPosition, maximumDistance, localCandidate))
        {
            return false;
        }

        foreach (var node in localCandidate)
        {
            if (node == null || node.Destroyed || !node.Walkable || node.Area != targetInfo.node.Area)
            {
                continue;
            }

            // 接入节点的实际表面，而非可能位于角色身后很远的三角形中心。
            Vector3 point = node.ClosestPointOnNode(currentPosition);
            if (LocatedInStaticHazardZone(point))
            {
                continue;
            }

            if (Mathf.Abs(point.y - currentPosition.y) > Mathf.Max(.1f, graphSnapHeight))
            {
                continue;
            }

            float distanceSqr = (point - currentPosition).sqrMagnitude;
            if (distanceSqr >= bestDistanceSqr || !movementController.CanMoveDirectlyToNavigationPoint(point, true))
            {
                continue;
            }

            bestDistanceSqr = distanceSqr;
            bestPoint = point;
            found = true;
        }

        origin = bestPoint;
        return found;
    }

    private bool LocatedInStaticHazardZone(Vector3 position)
    {
        foreach (var obstacle in staticObstacleHazards)
        {
            var offset = position - obstacle.center;
            if (Mathf.Abs(offset.y) > graphSnapHeight)
            {
                continue;
            }

            offset.y = 0f;
            if (offset.sqrMagnitude < obstacle.radius * obstacle.radius)
            {
                return true;
            }
        }

        return false;
    }

    private void OnPathComplete(Path result, RequestContext context)
    {
        if (!isActiveAndEnabled || stopped || !hasDestination || context.version != requestVersion)
        {
            return;
        }

        if (context.imageService != null && (context.imageService != Query || !context.imageService.CanQuery || context.imageVersion != context.imageService.Version))
        {
            RequestPath();
            return;
        }

        using (CombatPerformanceCounters.pathMarker.Auto())
        {
            if (pendingStaticObstacleRepath)
            {
                pendingStaticObstacleRepath = false;
                queuedStaticObstacleRepath = true;
            }

            if (result.error || result.vectorPath == null || result.vectorPath.Count == 0)
            {
                MarkPathFailed(HasUsablePathData());
                return;
            }

            pendingPath.Clear();
            int capacity = result.vectorPath.Count + 1;
            if (pendingPath.Capacity < capacity)
            {
                pendingPath.Capacity = Mathf.NextPowerOfTwo(capacity);
                CombatPerformanceCounters.pathExpandCapacity++;
            }

            pendingPath.AddRange(result.vectorPath);
            Vector3 endPoint = context.endPoint;
            if (HorizontalDistance(pendingPath[pendingPath.Count - 1], endPoint) > .05f || Mathf.Abs(pendingPath[pendingPath.Count - 1].y - endPoint.y) > .05f)
            {
                pendingPath.Add(endPoint);
            }

            var region = HouseThreeRegionNavigation.Current;
            if (region != null)
            {
                for (int sequence = 0; sequence < pendingPath.Count; sequence++)
                {
                    Vector3 waypoint = pendingPath[sequence];
                    if (region.traversal.TryResolveStairHeight(waypoint, out float /* 踏面。 */ tread) && Mathf.Abs(waypoint.y - tread) < .38f)
                    {
                        pendingPath[sequence] = new Vector3(waypoint.x, tread, waypoint.z);
                    }
                }
            }

            if (!IsPathHeightValid(pendingPath, context.startPoint, endPoint))
            {
                pendingPath.Clear();
                MarkPathFailed(HasUsablePathData());
                return;
            }

            pendingPathVersion = context.version;
            pathRequestOrigin = context.startPoint;
        }
    }

    private void ApplyPendingPath()
    {
        if (pendingPath.Count == 0)
        {
            return;
        }

        if (pendingPathVersion != requestVersion || stopped || !hasDestination)
        {
            pendingPath.Clear();
            return;
        }

        var previousBuffer = path;
        path = pendingPath;
        pendingPath = previousBuffer;
        pendingPath.Clear();
        pendingPathVersion = 0;
        CachePathProperty();
        currentWaypoint = ResolvePendingPathHandoffWaypoint(path);
        CurrentPathState = PathAgentState.Valid;
        AdvanceWaypoint();
    }

    private void CachePathProperty()
    {
        if (preciseWaypoint.Length < path.Count)
        {
            int capacity = Mathf.NextPowerOfTwo(path.Count);
            preciseWaypoint = new bool[capacity];
            subsequentPreciseWaypoint = new bool[capacity + 1];
            remainingSegmentLong = new float[capacity];
            CombatPerformanceCounters.pathExpandCapacity++;
        }

        subsequentPreciseWaypoint[path.Count] = false;
        for (int sequence = path.Count - 1; sequence >= 0; sequence--)
        {
            preciseWaypoint[sequence] = IsNavigationLinkEndpoint(path[sequence]);
            subsequentPreciseWaypoint[sequence] = preciseWaypoint[sequence] || subsequentPreciseWaypoint[sequence + 1];
            float[] assignmentReceiver12 = remainingSegmentLong;
            int assignmentIndex13 = sequence;
            if (sequence + 1 < path.Count)
            {
                assignmentReceiver12[assignmentIndex13] = remainingSegmentLong[sequence + 1] + Vector3.Distance(path[sequence], path[sequence + 1]);
            }
            else
            {
                assignmentReceiver12[assignmentIndex13] = 0;
            }
        }
    }

    private int ResolvePendingPathHandoffWaypoint(List<Vector3> completedPath)
    {
        if (completedPath == null || completedPath.Count <= 1)
        {
            return 0;
        }

        // 交接点必须与角色当前可抵达的高度层一致。此前这里允许的
        // 高度差高于拐点抵达判定，重算路径会把角色交给一个悬在头顶的
        // 拐点；角色只能围着该点横向绕行，随后又因停滞再次重算。
        float allowedVerticalDifference = Mathf.Max(0.05f, waypointVerticalReachedTolerance);
        float handoffDistance = Mathf.Max(1.1f, HorizontalDistance(transform.position, pathRequestOrigin) + waypointReachedRadius * 1.5f);
        float maximumDistanceSqr = handoffDistance * handoffDistance;
        int bestFollowingWaypoint = 0;
        float bestDistanceSqr = float.PositiveInfinity;
        Vector3 currentPosition = transform.position;
        bool containsPreciseLink = subsequentPreciseWaypoint[0];
        for (int index = 0; index < completedPath.Count - 1; index++)
        {
            Vector3 start = completedPath[index];
            Vector3 end = completedPath[index + 1];
            if (Mathf.Abs(currentPosition.y - start.y) > allowedVerticalDifference || Mathf.Abs(currentPosition.y - end.y) > allowedVerticalDifference)
            {
                continue;
            }

            Vector3 horizontalStart = start;
            Vector3 horizontalEnd = end;
            Vector3 horizontalCurrent = currentPosition;
            horizontalStart.y = 0f;
            horizontalEnd.y = 0f;
            horizontalCurrent.y = 0f;
            Vector3 segment = horizontalEnd - horizontalStart;
            float segmentLengthSqr = segment.sqrMagnitude;
            if (segmentLengthSqr <= 0.0001f)
            {
                continue;
            }

            float segmentProgress = Mathf.Clamp01(Vector3.Dot(horizontalCurrent - horizontalStart, segment) / segmentLengthSqr);
            Vector3 closestPoint = horizontalStart + segment * segmentProgress;
            float distanceSqr = (horizontalCurrent - closestPoint).sqrMagnitude;
            if (distanceSqr >= bestDistanceSqr || distanceSqr > maximumDistanceSqr)
            {
                continue;
            }

            if (movementController != null && (!movementController.CanMoveDirectlyToNavigationPoint(end, true) || (containsPreciseLink && !movementController.HasContinuousSteppedNavigationGround(end))))
            {
                continue;
            }

            bestDistanceSqr = distanceSqr;
            bestFollowingWaypoint = index + 1;
        }

        if (bestDistanceSqr <= maximumDistanceSqr)
        {
            return bestFollowingWaypoint;
        }

        if (completedPath.Count >= 2 && HouseThreeRegionNavigation.Current != null
            && HouseThreeRegionNavigation.Current.IsOnSecondFloorOuterPlatform(currentPosition))
        {
            Vector3 wp0 = completedPath[0];
            Vector3 wp1 = completedPath[1];
            Vector3 cur = currentPosition;
            wp0.y = 0f;
            wp1.y = 0f;
            cur.y = 0f;
            Vector3 seg = wp1 - wp0;
            Vector3 toWp0 = wp0 - cur;
            if (seg.sqrMagnitude > 0.0001f && Vector3.Dot(toWp0, seg) < -0.02f
                && (wp1 - cur).sqrMagnitude <= 1.15f * 1.15f)
            {
                return 1;
            }
        }

        return 0;
    }

    private void AdvanceWaypoint()
    {
        if (path.Count == 0)
        {
            return;
        }

        while (currentWaypoint < path.Count && (IsWaypointReached(path[currentWaypoint]) || CanAdvancePastCompressedSteppedWaypoint()))
        {
            currentWaypoint++;
        }

        // 若路径起点落在角色后方（例如重算起点回落到最近节点），而后续非精确拐点已在抵达半径内，
        // 直接推进到其下一路点，避免角色为触碰身后的 wp[0] 原地调头并迎面撞死后方同伴。
        if (currentWaypoint < path.Count && !RequiresPrecisePathFollowing)
        {
            int maxProbe = Mathf.Min(path.Count - 1, currentWaypoint + 2);
            for (int probe = maxProbe; probe > currentWaypoint; probe--)
            {
                bool crossesPrecise = false;
                for (int check = currentWaypoint; check <= probe; check++)
                {
                    if (preciseWaypoint[check])
                    {
                        crossesPrecise = true;
                        break;
                    }
                }

                if (crossesPrecise)
                {
                    continue;
                }

                if (IsWaypointReached(path[probe]))
                {
                    currentWaypoint = probe + 1;
                    break;
                }
            }
        }

        if (currentWaypoint >= path.Count)
        {
            ClearPathData();
            CurrentPathState = PathAgentState.Arrived;
            return;
        }

        AdvanceToVisibleWaypoint();
    }

    private void AdvanceToVisibleWaypoint()
    {
        if (!enableWaypointLookAhead || movementController == null || RequiresPrecisePathFollowing || movementController.IsNavigationTraversalProtected || Time.time < nextWaypointLookAheadTime || currentWaypoint >= path.Count || subsequentPreciseWaypoint[currentWaypoint] || Query == null)
        {
            return;
        }

        int tailPoint = path.Count - 1;
        int candidatePoint = Mathf.Min(tailPoint, currentWaypoint + Mathf.Clamp(maxWaypointLookAhead, 1, 12));
        int tryValue = 0;
        // 一次最多两个候选且全局两段；预算不足只保留原路径，绝不放宽地面检测。
        for (int point = candidatePoint; point > currentWaypoint && tryValue < 2; point--)
        {
            if (HorizontalDistance(transform.position, path[point]) > 6f)
            {
                continue;
            }

            if (!Query.RequestTrim(this))
            {
                return;
            }

            tryValue++;
            nextWaypointLookAheadTime = Time.time + .1f;
            using (CombatPerformanceCounters.trimMarker.Auto())
                if (movementController.CanMoveDirectlyToNavigationPoint(path[point], true))
                {
                    currentWaypoint = point;
                    return;
                }
        }

        if (tryValue == 0)
        {
            nextWaypointLookAheadTime = Time.time + .1f;
        }
    }

    private bool IsWaypointReached(Vector3 waypoint)
    {
        float radius;
        if (currentWaypoint < path.Count && preciseWaypoint[currentWaypoint])
        {
            radius = Mathf.Min(0.025f, waypointReachedRadius);
        }
        else
        {
            radius = waypointReachedRadius;
        }

        return HorizontalDistance(transform.position, waypoint) <= radius && Mathf.Abs(transform.position.y - waypoint.y) <= Mathf.Max(0.05f, waypointVerticalReachedTolerance);
    }

    // 人工连接的端点位于实际通路中心，不能用普通路点半米的容差切角。
    /// <summary>是否需要精确路径跟随中。</summary>
    public bool RequiresPrecisePathFollowing => path != null && currentWaypoint < path.Count && (preciseWaypoint[currentWaypoint] || (currentWaypoint > 0 && preciseWaypoint[currentWaypoint - 1]));

    private bool IsNavigationLinkEndpoint(Vector3 waypoint)
    {
        if (navigationLinks == null)
        {
            return false;
        }

        foreach (EnemyNavigationPreciseLink preciseLink in navigationLinks)
        {
            if (preciseLink == null || !preciseLink.isActiveAndEnabled)
            {
                continue;
            }

            NodeLink2 link = preciseLink.link;
            if (link == null || !link.isActiveAndEnabled || link.end == null)
            {
                continue;
            }

            if ((waypoint - link.transform.position).sqrMagnitude <= 0.08f * 0.08f || (waypoint - link.end.position).sqrMagnitude <= 0.08f * 0.08f)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 低精度寻路图会把数级连续台阶压缩成一个悬在踏面上方的高路点。
    /// 角色水平抵达并越过该点后，若仍强制满足同一帧的垂直误差，期望方向
    /// 会在旧路点与下一路点之间反复翻转。只有移动控制器确认后续整段存在
    /// 连续可踩踏地面时才跳过该中间点，最终目的地仍必须按完整到达条件完成。
    /// </summary>
    private bool CanAdvancePastCompressedSteppedWaypoint()
    {
        if (movementController == null || path == null || currentWaypoint < 0 || currentWaypoint + 1 >= path.Count)
        {
            return false;
        }

        Vector3 waypoint = path[currentWaypoint];
        if (HorizontalDistance(transform.position, waypoint) > Mathf.Max(0.05f, waypointReachedRadius) || Mathf.Abs(transform.position.y - waypoint.y) <= Mathf.Max(0.05f, waypointVerticalReachedTolerance))
        {
            return false;
        }

        return movementController.CanAdvancePastCompressedSteppedWaypoint(waypoint, path[currentWaypoint + 1]);
    }

    private void MarkPathFailed(bool preserveCurrentPath = false)
    {
        if (preserveCurrentPath && HasUsablePathData())
        {
            CurrentPathState = PathAgentState.Valid;
            nextRetryTime = Time.time + failedRetryDelay;
            return;
        }

        ClearPathData();
        CurrentPathState = PathAgentState.Failed;
        nextRetryTime = Time.time + failedRetryDelay;
    }

    private bool HasUsablePathData()
    {
        return path != null && currentWaypoint < path.Count;
    }

    private void ClearPathData()
    {
        path.Clear();
        pendingPath.Clear();
        pendingPathVersion = 0;
        currentWaypoint = 0;
    }

    private bool IsPathHeightValid(List<Vector3> points, Vector3 startPoint, Vector3 endPoint)
    {
        if (points == null || points.Count == 0)
        {
            return false;
        }

        float endpointCeiling = Mathf.Max(startPoint.y, endPoint.y) + Mathf.Max(0.1f, maxPathHeightAboveEndpoints);
        for (int i = 0; i < points.Count; i++)
        {
            Vector3 point = points[i];
            if (point.y > endpointCeiling)
            {
                return false;
            }

            // 漏掉起点到第一拐点的校验，会让漏斗裁剪后的首个高点绕过
            // 高差和坡度限制。它正是角色在平地追击时反复对准高处节点
            Vector3 previous;
            if (i == 0)
            {
                previous = startPoint;
            }
            else
            {
                previous = points[i - 1];
            }

            float verticalDistance = Mathf.Abs(point.y - previous.y);
            float horizontalDistance = HorizontalDistance(previous, point);
            float slope = Mathf.Atan2(verticalDistance, Mathf.Max(0.001f, horizontalDistance)) * Mathf.Rad2Deg;
            float maximumVerticalStep = Mathf.Max(0.1f, maxPathVerticalStep);
            if (verticalDistance > maximumVerticalStep && (horizontalDistance <= waypointReachedRadius * 0.5f || slope > Mathf.Clamp(maxPathSlope, 1f, 89f)))
            {
                return false;
            }
        }

        return true;
    }

    private void PruneExpiredStaticObstacleHazards()
    {
        float now = Time.time;
        for (int index = staticObstacleHazards.Count - 1; index >= 0; index--)
        {
            if (staticObstacleHazards[index].expiryTime <= now)
            {
                staticObstacleHazards.RemoveAt(index);
            }
        }
    }

    private struct StaticObstacleHazard
    {
        public Vector3 center;
        public float radius;
        public float expiryTime;
        public StaticObstacleHazard(Vector3 center, float radius, float expiryTime)
        {
            this.center = center;
            this.radius = radius;
            this.expiryTime = expiryTime;
        }
    }

    private struct StaticObstacleHazardSnapshot
    {
        public readonly Vector3 center;
        public readonly float radius;
        public StaticObstacleHazardSnapshot(Vector3 center, float radius)
        {
            this.center = center;
            this.radius = radius;
        }
    }

    private sealed class StaticObstacleTraversalProvider : ITraversalProvider
    {
        private StaticObstacleHazardSnapshot[] hazards = new StaticObstacleHazardSnapshot[3];
        private int obstacleCount;
        private float costMultiplier;
        internal void Set(List<StaticObstacleHazard> obstacle, float multiplier)
        {
            if (hazards.Length < obstacle.Count)
            {
                hazards = new StaticObstacleHazardSnapshot[Mathf.NextPowerOfTwo(obstacle.Count)];
                CombatPerformanceCounters.pathExpandCapacity++;
            }

            obstacleCount = obstacle.Count;
            costMultiplier = multiplier;
            for (int sequence = 0; sequence < obstacleCount; sequence++)
            {
                hazards[sequence] = new StaticObstacleHazardSnapshot(obstacle[sequence].center, obstacle[sequence].radius);
            }
        }

        public bool CanTraverse(ref TraversalConstraint traversalConstraint, GraphNode node)
        {
            return DefaultITraversalProvider.CanTraverse(ref traversalConstraint, node);
        }

        public bool CanTraverse(ref TraversalConstraint traversalConstraint, GraphNode from, GraphNode to)
        {
            return CanTraverse(ref traversalConstraint, to);
        }

        public uint GetConnectionCost(ref TraversalCosts traversalCosts, GraphNode from, GraphNode to)
        {
            return DefaultITraversalProvider.GetConnectionCost(ref traversalCosts, from, to);
        }

        public float GetTraversalCostMultiplier(ref TraversalCosts traversalCosts, GraphNode node)
        {
            float baseMultiplier = DefaultITraversalProvider.GetTraversalCostMultiplier(ref traversalCosts, node);
            Vector3 point = (Vector3)node.position;
            for (int index = 0; index < obstacleCount; index++)
            {
                Vector3 offset = point - hazards[index].center;
                offset.y = 0f;
                if (offset.sqrMagnitude <= hazards[index].radius * hazards[index].radius)
                {
                    return baseMultiplier * costMultiplier;
                }
            }

            return baseMultiplier;
        }
    }

    private static float HorizontalDistance(Vector3 first, Vector3 second)
    {
        first.y = 0f;
        second.y = 0f;
        return Vector3.Distance(first, second);
    }

    void OnDisable()
    {
        CancelPath();
    }

    void OnDestroy()
    {
        CancelPath();
    }

    void OnDrawGizmosSelected()
    {
        if (!showPathGizmos || path == null || currentWaypoint >= path.Count)
        {
            return;
        }

        Gizmos.color = Color.cyan;
        Vector3 previous = transform.position;
        for (int i = currentWaypoint; i < path.Count; i++)
        {
            Gizmos.DrawLine(previous, path[i]);
            previous = path[i];
        }
    }
}
