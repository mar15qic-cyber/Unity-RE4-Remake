using System.Collections.ObjectModel;
using UnityEngine;

/// <summary>
/// 独立的敌人门洞与三号屋 Door03 入口通行组件。
/// 独占选门、同层/Door03 双分支判断、门前排队让位、穿门令牌、贴门最终转向、主动开门及门叶碰撞让行状态。
/// 不声明独立 Update/FixedUpdate/LateUpdate，完全跟随宿主既有的帧内追击/移动调用时序推进，仅在 OnDisable 时兜底释放令牌。
/// </summary>
[DisallowMultipleComponent]
public sealed class EnemyDoorwayTraversal : MonoBehaviour, IDoorwayTraversalParticipant
{
    [Header("宿主与三号屋几何")]
    [Tooltip("实现 IEnemyDoorwayTraversalHost 的敌人主控组件；留空时自动在同一对象上查找。")]
    public MonoBehaviour hostBehaviour;
    [Tooltip("三号屋门洞与楼梯几何基准；留空时运行时自动绑定当前场景激活实例。")]
    public HouseThreeTraversalGeometry houseThreeRoute;

    [Header("敌人开门")]
    [SerializeField]
    private bool enableAIDoorOpening = true;
    [SerializeField]
    [Min(0.1f)]
    private float doorOpenProbeDistance = 1.15f;
    [SerializeField]
    [Min(0.1f)]
    private float doorOpenProbeRadius = 1.35f;
    [SerializeField]
    [Range(1f, 180f)]
    private float doorOpenProbeAngle = 115f;
    [SerializeField]
    [Min(0.05f)]
    private float doorOpenProbeInterval = 0.35f;

    [Header("门洞通行")]
    [Tooltip("队首越过门洞平面后，至少离开此深度才释放下一名敌人。")]
    [SerializeField]
    [Min(0.2f)]
    private float pursuitIngressReleaseDepth = 0.42f;

    private IEnemyDoorwayTraversalHost host;
    private DoorController registeredDoorway;
    private GameArchitecture.TraversalToken doorwayTraversalToken;
    private DoorController currentDoorway;
    private DoorController completedDoorway;
    private int sourceSide;
    private bool isCrossing;
    private EnemyDoorwayIngressPhase currentPhase;
    private DoorController progressDoor;
    private Vector3 progressPosition;
    private float lastProgressTime = float.NegativeInfinity;
    private bool door03InteriorTurnPassed;
    private float nextDoorOpenProbeTime;

    public bool EnableAIDoorOpening => enableAIDoorOpening;
    public float DoorOpenProbeDistance => doorOpenProbeDistance;
    public float DoorOpenProbeRadius => doorOpenProbeRadius;
    public float DoorOpenProbeAngle => doorOpenProbeAngle;
    public float DoorOpenProbeInterval => doorOpenProbeInterval;
    public float PursuitIngressReleaseDepth => pursuitIngressReleaseDepth;

    public DoorController CurrentDoorway => currentDoorway;
    public DoorController CompletedDoorway => completedDoorway;
    public int DoorwaySourceSide => sourceSide;
    public bool IsCrossingDoorway => isCrossing;
    public EnemyDoorwayIngressPhase CurrentPhase => currentPhase;
    public bool Door03InteriorTurnPassed => door03InteriorTurnPassed;
    public HouseThreeTraversalGeometry CurrentHouseThreeRoute => houseThreeRoute;

    Transform IDoorwayTraversalParticipant.ParticipantTransform => transform;

    bool IDoorwayTraversalParticipant.IsTraversalParticipantActive
    {
        get
        {
            IEnemyDoorwayTraversalHost resolvedHost = ResolveHost();
            if (resolvedHost != null)
            {
                return resolvedHost.IsDoorwayHostActive;
            }

            return false;
        }
    }

    bool IDoorwayTraversalParticipant.IsTraversalParticipantDead
    {
        get
        {
            IEnemyDoorwayTraversalHost resolvedHost = ResolveHost();
            if (resolvedHost != null)
            {
                return resolvedHost.IsDoorwayHostDead;
            }

            return true;
        }
    }

    GameArchitecture.ActionHandle IDoorwayTraversalParticipant.CurrentActionHandle
    {
        get
        {
            IEnemyDoorwayTraversalHost resolvedHost = ResolveHost();
            if (resolvedHost != null)
            {
                return resolvedHost.CurrentDoorwayActionHandle;
            }

            return default;
        }
    }

    GameArchitecture.ObjectIdentity IDoorwayTraversalParticipant.ActionIdentity
    {
        get
        {
            IEnemyDoorwayTraversalHost resolvedHost = ResolveHost();
            if (resolvedHost != null)
            {
                return resolvedHost.DoorwayActionIdentity;
            }

            return default;
        }
    }

    private void Awake()
    {
        ResolveHost();
        EnsureHouseThreeRouteBound();
    }

    private void Start()
    {
        ResolveHost();
        EnsureHouseThreeRouteBound();
    }

    private void OnDisable()
    {
        UnregisterWaiter();
    }

    private void OnDestroy()
    {
        UnregisterWaiter();
    }

    /// <summary>显式绑定门洞通行宿主接口，常用于运行时动态添加组件或独立测试宿主。</summary>
    public void BindHost(IEnemyDoorwayTraversalHost hostOverride)
    {
        if (hostOverride == null)
        {
            return;
        }

        host = hostOverride;
        if (hostOverride is MonoBehaviour behaviour)
        {
            hostBehaviour = behaviour;
        }
    }

    internal bool IsBoundToHost(IEnemyDoorwayTraversalHost candidate)
    {
        if (candidate == null)
        {
            return false;
        }

        return ReferenceEquals(ResolveHost(), candidate);
    }

    /// <summary>绑定三号屋通行几何引用，并同步缓存。</summary>
    public void BindHouseThreeRoute(HouseThreeTraversalGeometry route)
    {
        houseThreeRoute = route;
    }

    /// <summary>若当前未指定三号屋几何引用，则回退绑定场景中的激活实例。</summary>
    public HouseThreeTraversalGeometry EnsureHouseThreeRouteBound()
    {
        if (houseThreeRoute == null)
        {
            houseThreeRoute = HouseThreeTraversalGeometry.Active;
        }

        return houseThreeRoute;
    }

    /// <summary>
    /// 玩家与敌人处于同一楼层但分居门两侧时，也必须沿用完整的门洞阶段。
    /// 包围槽位只负责进屋后的站位，不能让敌人隔着墙直接朝槽位移动。
    /// </summary>
    public bool TryGetSameLevelPursuitIngressDestination(Vector3 targetPosition, out Vector3 ingressDestination)
    {
        ingressDestination = targetPosition;
        IEnemyDoorwayTraversalHost activeHost = ResolveHost();
        if (activeHost == null)
        {
            return false;
        }

        // 只要真实区域已经不同，旧的“完成过某扇门”记录就不再具有
        // 路由权威性。由区域拓扑重新选择第一道通道，避免多门建筑中
        // 反向复用旧门或继续追逐另一房间的包围点。
        bool hasPursuitRegions = TryResolveCurrentPursuitRegions(targetPosition, out int enemyRegion, out int targetRegion);
        if (completedDoorway != null && hasPursuitRegions && enemyRegion != targetRegion)
        {
            completedDoorway = null;
        }

        if (currentDoorway == null && completedDoorway != null)
        {
            if (!completedDoorway.isActiveAndEnabled)
            {
                completedDoorway = null;
            }
            else
            {
                Vector3 completedCenter = completedDoorway.PassageCenter;
                Vector3 completedNormal = completedDoorway.PassageNormal;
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
                    Vector3 combatTarget = activeHost.CurrentPursuitTargetPosition;
                    if (DoorController.TryFindPassageTowardDestination(targetPosition, combatTarget, out _))
                    {
                        // 敌人与里昂已经处于门的同一侧，但缓存的包围
                        // 点仍落在另一房间。该点绝不能覆盖当前追击：
                        // 先直追里昂并使管理器下帧重建同侧包围点，避免
                        // 敌人刚出门又被旧室内站位拉回去。
                        activeHost.InvalidateCachedPursuitDestination();
                        ingressDestination = targetPosition;
                        return true;
                    }

                    // 敌人与里昂仍位于刚穿过门的同一侧时，当前建筑入口
                    // 已经完成。此时继续遍历其他门的无限法线平面会把远处
                    // 建筑误判为下一道入口，导致敌人刚进门便转身离开。
                    // 返回当前战斗站位作为有效目标，同时保留入口完成记录，
                    // 避免外层的无入口清理分支在下一帧重新启用错误选门。
                    ingressDestination = activeHost.CurrentPursuitTargetPosition;
                    return true;
                }

                // 里昂重新移动到已完成门的另一侧时，必须先复用刚刚
                // 穿过的同一扇门进行反向通行。不能先清除记录再在全部
                // 门中重新猜测：屋内敌人的目标线可能恰好穿过别的门面，
                // 于是会先朝错误方向折返，表现为里昂已出门而敌人又退回
                // 屋内。三号屋由既有楼梯专用流程处理，不能在此接管。
                EnsureHouseThreeRouteBound();

                DoorController selectedDoor03Entrance;
                if (houseThreeRoute != null)
                {
                    selectedDoor03Entrance = houseThreeRoute.entranceDoor;
                }
                else
                {
                    selectedDoor03Entrance = null;
                }

                if ((Object)completedDoorway != selectedDoor03Entrance)
                {
                    currentDoorway = completedDoorway;
                    completedDoorway = null;
                    isCrossing = false;
                    currentPhase = EnemyDoorwayIngressPhase.Approach;
                    if (enemySide >= 0f)
                    {
                        sourceSide = 1;
                    }
                    else
                    {
                        sourceSide = -1;
                    }

                    door03InteriorTurnPassed = false;
                    ResetDoorwayHeadProgress();
                    return TryGetPursuitIngressDestination(targetPosition, out ingressDestination);
                }

                completedDoorway = null;
            }
        }

        if (currentDoorway != null)
        {
            if (!currentDoorway.isActiveAndEnabled)
            {
                ClearIngress();
                return false;
            }

            // 同层追击中里昂已经回到敌人所在一侧时，门洞阶段必须立即
            // 失效。不能因为敌人上一帧刚切为穿门就继续把目标锁在门内；
            // 那会造成里昂在屋外而敌人仍被门洞吸附。
            {
                Vector3 targetOffset = targetPosition - currentDoorway.PassageCenter;
                targetOffset.y = 0f;
                float targetSide = Vector3.Dot(targetOffset, currentDoorway.PassageNormal);
                bool targetReturnedToSource = (!hasPursuitRegions || enemyRegion == targetRegion) && Mathf.Abs(targetSide) > 0.12f && Mathf.Sign(targetSide) == sourceSide;
                if (hasPursuitRegions && PursuitNavigationTopology.TryGetDoorRegions(currentDoorway, out int positiveRegion, out int negativeRegion))
                {
                    // 屋后地面与室内可能处于门平面的同侧，必须比较门的真实来源区域。
                    // 敌人刚跨过门平面也不能取消出门，否则会丢掉出口清场阶段并倒退。
                    int originRegion;
                    if (sourceSide > 0)
                    {
                        originRegion = positiveRegion;
                    }
                    else
                    {
                        originRegion = negativeRegion;
                    }

                    targetReturnedToSource = targetRegion == originRegion;
                }

                if (targetReturnedToSource)
                {
                    ClearIngress();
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

        currentDoorway = passageDoor;
        completedDoorway = null;
        isCrossing = false;
        currentPhase = EnemyDoorwayIngressPhase.Approach;
        door03InteriorTurnPassed = false;
        Vector3 targetFromDoor = targetPosition - currentDoorway.PassageCenter;
        targetFromDoor.y = 0f;
        float destinationSide = Vector3.Dot(targetFromDoor, currentDoorway.PassageNormal);
        if (Mathf.Abs(destinationSide) <= 0.12f)
        {
            ClearIngress();
            return false;
        }

        if (topologySourceSide != 0)
        {
            sourceSide = topologySourceSide;
        }
        else
        {
            if (destinationSide >= 0f)
            {
                sourceSide = -1;
            }
            else
            {
                sourceSide = 1;
            }
        }

        return TryGetPursuitIngressDestination(targetPosition, out ingressDestination);
    }

    /// <summary>查询当前敌人位置与目标位置所属的拓扑分区号。</summary>
    public bool TryResolveCurrentPursuitRegions(Vector3 targetPosition, out int enemyRegion, out int targetRegion)
    {
        enemyRegion = -1;
        targetRegion = -1;
        if (!PursuitNavigationTopology.TryGetRegion(transform.position, out enemyRegion))
        {
            return false;
        }

        IEnemyDoorwayTraversalHost activeHost = ResolveHost();
        if (activeHost != null && activeHost.TryReadPlayerPosition(out Vector3 playerPosition))
        {
            bool targetsPlayer = HorizontalDistance(targetPosition, playerPosition) <= 0.1f && Mathf.Abs(targetPosition.y - playerPosition.y) <= 0.1f;
            if (targetsPlayer && activeHost.TryReadPlayerPursuitRegion(out targetRegion))
            {
                return true;
            }
        }

        return PursuitNavigationTopology.TryGetRegion(targetPosition, out targetRegion);
    }

    /// <summary>计算当前门洞（或三号屋 Door03 专用入口）的排队、穿门与退出目标点。</summary>
    public bool TryGetPursuitIngressDestination(Vector3 stairApproachDestination, out Vector3 ingressDestination)
    {
        ingressDestination = stairApproachDestination;
        IEnemyDoorwayTraversalHost activeHost = ResolveHost();
        if (activeHost == null)
        {
            return false;
        }

        EnsureHouseThreeRouteBound();

        bool targetsDoor03StairRoute = houseThreeRoute != null && houseThreeRoute.IsReady && HorizontalDistance(stairApproachDestination, houseThreeRoute.LowerEntry) <= 1.25f;
        bool holdsDoor03Entrance = houseThreeRoute != null && houseThreeRoute.IsReady && currentDoorway == houseThreeRoute.entranceDoor;
        bool usesDoor03Route = targetsDoor03StairRoute || holdsDoor03Entrance && sourceSide == ResolveDoor03ExteriorSourceSide(houseThreeRoute);
        if (usesDoor03Route && houseThreeRoute.IsOnInteriorSide(transform.position, 0.16f))
        {
            // 仅“已进入门洞穿越阶段后到达门内侧”才算真实进屋。不能只以
            // 当前位于门内侧判定，否则初始就在室内或被路径投影到门内的
            bool completedDoorCrossing = currentDoorway == houseThreeRoute.entranceDoor && isCrossing;
            if (completedDoorCrossing)
            {
                UnregisterWaiter();
            }

            completedDoorway = houseThreeRoute.entranceDoor;
            currentDoorway = null;
            sourceSide = 0;
            isCrossing = false;
            currentPhase = EnemyDoorwayIngressPhase.None;
            return false;
        }

        if (currentDoorway == null || !currentDoorway.isActiveAndEnabled)
        {
            // 楼梯入口属于固定建筑，先按入口反查唯一最近的门。首次跨层
            // 追击一律从该门的外侧进入，不能让出生在屋后或路口的敌人
            // 因与入口恰好落在同一法线侧而绕过进门阶段。
            if (usesDoor03Route)
            {
                currentDoorway = houseThreeRoute.entranceDoor;
                sourceSide = -1;
                currentPhase = EnemyDoorwayIngressPhase.Approach;
                door03InteriorTurnPassed = false;
            }
            else
            {
                if (!DoorController.TryFindNearestPassageToDestination(stairApproachDestination, out currentDoorway))
                {
                    return false;
                }

                currentPhase = EnemyDoorwayIngressPhase.Approach;
            }

            if (completedDoorway == currentDoorway)
            {
                UnregisterWaiter();
                currentDoorway = null;
                currentPhase = EnemyDoorwayIngressPhase.None;
                return false;
            }

            completedDoorway = null;
            Vector3 passageNormal;
            if (usesDoor03Route)
            {
                passageNormal = houseThreeRoute.InteriorGate - houseThreeRoute.DoorGate;
            }
            else
            {
                passageNormal = currentDoorway.PassageNormal;
            }

            passageNormal.y = 0f;
            if (passageNormal.sqrMagnitude <= 0.0001f)
            {
                ClearIngress();
                return false;
            }

            passageNormal.Normalize();
            if (!usesDoor03Route)
            {
                Vector3 destinationOffset = stairApproachDestination - currentDoorway.PassageCenter;
                destinationOffset.y = 0f;
                float destinationSide = Vector3.Dot(destinationOffset, passageNormal);
                if (Mathf.Abs(destinationSide) <= 0.12f)
                {
                    ClearIngress();
                    return false;
                }

                if (destinationSide >= 0f)
                {
                    sourceSide = -1;
                }
                else
                {
                    sourceSide = 1;
                }
            }

            isCrossing = false;
            currentPhase = EnemyDoorwayIngressPhase.Approach;
        }

        Vector3 center;
        if (usesDoor03Route)
        {
            center = houseThreeRoute.DoorGate;
        }
        else
        {
            center = currentDoorway.PassageCenter;
        }

        Vector3 normal;
        if (usesDoor03Route)
        {
            normal = houseThreeRoute.InteriorGate - center;
        }
        else
        {
            normal = currentDoorway.PassageNormal;
        }

        normal.y = 0f;
        if (normal.sqrMagnitude <= 0.0001f)
        {
            ClearIngress();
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
            passageTangent = currentDoorway.PassageTangent;
        }

        float lateralDistance = Mathf.Abs(Vector3.Dot(currentOffset, passageTangent));
        float approachDistance;
        if (usesDoor03Route)
        {
            approachDistance = HorizontalDistance(center, houseThreeRoute.ExteriorGate);
        }
        else
        {
            approachDistance = Mathf.Max(0.35f, doorOpenProbeDistance * 0.65f);
        }

        float crossingDistance = Mathf.Max(approachDistance + 0.2f, doorOpenProbeRadius);
        float bodyRadius = activeHost.BodyRadius;
        float collisionSkin = activeHost.MovementCollisionSkin;
        float passageHalfWidth;
        if (usesDoor03Route)
        {
            passageHalfWidth = houseThreeRoute.entranceHalfWidth;
        }
        else
        {
            passageHalfWidth = currentDoorway.PassageHalfWidth;
        }

        float safePassageHalfWidth = Mathf.Max(0.08f, passageHalfWidth - bodyRadius - Mathf.Max(0.01f, collisionSkin));
        ReadOnlyCollection<IDoorwayTraversalParticipant> ingressQueue = RegisterWaiter(currentDoorway);
        int queueIndex = Mathf.Max(0, IndexOfParticipant(ingressQueue, this));
        bool isQueueHead = queueIndex == 0;
        float queueSeparation;
        if (usesDoor03Route)
        {
            queueSeparation = Mathf.Max(houseThreeRoute.entranceQueueSpacing, bodyRadius * 2f + 0.18f);
        }
        else
        {
            queueSeparation = Mathf.Max(0.75f, bodyRadius * 2f + 0.18f);
        }

        if (!isCrossing)
        {
            if (isQueueHead)
            {
                currentPhase = EnemyDoorwayIngressPhase.Approach;
            }
            else
            {
                currentPhase = EnemyDoorwayIngressPhase.WaitingForPassage;
            }

            if (usesDoor03Route)
            {
                ingressDestination = houseThreeRoute.ExteriorGate - normal * (queueIndex * queueSeparation);
            }
            else
            {
                ingressDestination = center + normal * sourceSide * (approachDistance + queueIndex * queueSeparation);
            }

            if (isQueueHead && distanceToDoor <= crossingDistance && !currentDoorway.IsOpen)
            {
                if (!currentDoorway.IsSiegeLatched || !activeHost.TryHandleSiegeLatchedDoor(currentDoorway))
                {
                    currentDoorway.TryOpenForAI(transform);
                }
            }

            float sourceDepth = currentSide * sourceSide;
            bool isAlignedWithPassage = lateralDistance <= safePassageHalfWidth && sourceDepth >= -0.08f && sourceDepth <= approachDistance + 0.12f;
            bool headProgressTimedOut = UpdateHeadProgress(currentDoorway, isQueueHead);
            if (!usesDoor03Route && headProgressTimedOut && TryPromoteBlockingWaiter(activeHost))
            {
                queueIndex = Mathf.Max(0, IndexOfParticipant(ingressQueue, this));
                isQueueHead = queueIndex == 0;
                if (isQueueHead)
                {
                    currentPhase = EnemyDoorwayIngressPhase.Approach;
                }
                else
                {
                    currentPhase = EnemyDoorwayIngressPhase.WaitingForPassage;
                }

                ingressDestination = center + normal * sourceSide * (approachDistance + queueIndex * queueSeparation);
                headProgressTimedOut = false;
            }

            bool isInsideRecoveryCapture = lateralDistance <= Mathf.Max(passageHalfWidth, safePassageHalfWidth + 0.2f) && sourceDepth >= -0.16f && sourceDepth <= approachDistance + bodyRadius + 0.2f;
            if (isQueueHead && (isAlignedWithPassage || headProgressTimedOut && isInsideRecoveryCapture) && IsDirectionAvailable(currentDoorway, sourceSide) && currentDoorway.IsPassageReady)
            {
                var doorwayRequest = currentDoorway.TraversalOccupancy.RequestTraversal(
                    this,
                    sourceSide,
                    new GameArchitecture.RequestContext(
                        "追击门洞通行",
                        activeHost.DoorwayActionIdentity,
                        currentDoorway.TraversalOccupancy.TraversalIdentity,
                        activeHost.CurrentDoorwayActionHandle.Id));
                if (!doorwayRequest.HasAccept)
                {
                    return false;
                }

                doorwayTraversalToken = doorwayRequest.Token;
                isCrossing = true;
                currentPhase = EnemyDoorwayIngressPhase.Crossing;
                ResetDoorwayHeadProgress();
                if (usesDoor03Route)
                {
                    ingressDestination = houseThreeRoute.InteriorGate;
                }
                else
                {
                    ingressDestination = center - normal * sourceSide * Mathf.Max(0.45f, approachDistance + 0.2f);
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
                if (activeHost.TryResolveReachableWaitPoint(offsetPoint, out Vector3 staggeredPoint) &&
                    HorizontalDistance(offsetPoint, staggeredPoint) < 0.25f &&
                    Mathf.Abs(staggeredPoint.y - ingressDestination.y) < 0.18f &&
                    Vector3.Dot(staggeredPoint - center, normal) * sourceSide > approachDistance &&
                    activeHost.CanMoveDirectlyToWaitPoint(staggeredPoint))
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
            ingressDestination = houseThreeRoute.InteriorGate;
        }
        else
        {
            ingressDestination = center - normal * sourceSide * exitDistance;
        }

        bool passedEntrance;
        if (usesDoor03Route)
        {
            passedEntrance = houseThreeRoute.IsOnInteriorSide(transform.position, 0.16f);
        }
        else
        {
            passedEntrance = currentSide * sourceSide < -0.2f;
        }

        if (passedEntrance)
        {
            currentPhase = EnemyDoorwayIngressPhase.ClearingEntrance;
        }

        // 普通平层门洞的队首若已取得穿门权却长期没有实际位移，说明
        // 门叶、门框或门内的人体碰撞正在阻塞它。此时不能永久持有队首，
        // 应退回外侧重新接近；有后续敌人时同时把自己让到队尾，避免整队
        // 被一个卡住的敌人锁死。三号屋入口仍沿用既有专用流程，确保
        // 已验证的进屋上楼与下楼分支不改变。
        bool crossingTimedOut = !usesDoor03Route && !passedEntrance && UpdateHeadProgress(currentDoorway, isQueueHead);
        if (crossingTimedOut)
        {
            isCrossing = false;
            currentPhase = EnemyDoorwayIngressPhase.Approach;
            YieldQueueHead(currentDoorway);
            queueIndex = Mathf.Max(0, IndexOfParticipant(ingressQueue, this));
            ingressDestination = center + normal * sourceSide * (approachDistance + queueIndex * queueSeparation);
            ResetDoorwayHeadProgress();
            return true;
        }

        float interiorDepth = -currentSide * sourceSide;
        float releaseDepth = Mathf.Max(Mathf.Max(0.2f, pursuitIngressReleaseDepth), bodyRadius + collisionSkin);
        if (passedEntrance && interiorDepth >= releaseDepth && lateralDistance <= passageHalfWidth + bodyRadius)
        {
            UnregisterWaiter();
            completedDoorway = currentDoorway;
            currentDoorway = null;
            sourceSide = 0;
            isCrossing = false;
            currentPhase = EnemyDoorwayIngressPhase.None;
            return false;
        }

        return true;
    }

    /// <summary>清空当前门洞排队、完成记录与令牌占用。</summary>
    public void ClearIngress()
    {
        UnregisterWaiter();
        currentDoorway = null;
        completedDoorway = null;
        sourceSide = 0;
        isCrossing = false;
        currentPhase = EnemyDoorwayIngressPhase.None;
        door03InteriorTurnPassed = false;
        ResetDoorwayHeadProgress();
    }

    /// <summary>回池停用前清空门洞通行状态与探测冷却。</summary>
    public void ResetForPool()
    {
        ClearIngress();
        nextDoorOpenProbeTime = 0f;
    }

    /// <summary>解算三号屋 Door03 的外侧来源法线方向标识（1 或 -1）。</summary>
    public static int ResolveDoor03ExteriorSourceSide(HouseThreeTraversalGeometry route)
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

    internal ReadOnlyCollection<IDoorwayTraversalParticipant> RegisterWaiter(DoorController door)
    {
        if (registeredDoorway != door)
        {
            UnregisterWaiter();
        }

        registeredDoorway = door;
        return door.TraversalOccupancy.Register(this, sourceSide);
    }

    private bool TryPromoteBlockingWaiter(IEnemyDoorwayTraversalHost activeHost)
    {
        IDoorwayTraversalParticipant blocker = activeHost.ResolveLastMovementBlockerParticipant();
        if (currentDoorway == null || !currentDoorway.TraversalOccupancy.TryPromoteForwardBlocker(this, blocker, sourceSide))
        {
            return false;
        }

        ResetDoorwayHeadProgress();
        blocker.ResetDoorwayHeadProgress();
        activeHost.OnDoorwayQueueHeadPromoted(blocker);
        return true;
    }

    private void YieldQueueHead(DoorController door)
    {
        if (door != null)
        {
            door.TraversalOccupancy.QueueFirstYieldRow(this, sourceSide);
        }
    }

    /// <summary>释放当前向门洞登记的排队与穿越令牌（旧凭证不会误删新占用）。</summary>
    public void UnregisterWaiter()
    {
        if (registeredDoorway != null)
        {
            bool hasRelease = registeredDoorway.ReleaseTraversal(doorwayTraversalToken, GameArchitecture.ReleaseReason.Cancel);
            // 旧占用可能已由通路清理，但角色后来又进入了等候队列。
            // 仅撤销没有新占用的等候登记，旧凭证不能误删新占用。
            if (!hasRelease && !registeredDoorway.TraversalOccupancy.QueryToken(this).Valid)
            {
                registeredDoorway.TraversalOccupancy.Release(this);
            }
        }

        doorwayTraversalToken = default;
        registeredDoorway = null;
    }

    private void CleanupWaiters()
    {
        if (currentDoorway != null)
        {
            currentDoorway.TraversalOccupancy.CleanupInvalidate();
        }
    }

    private static bool IsDirectionAvailable(DoorController door, int direction)
    {
        return door != null && door.TraversalOccupancy.DirectionAvailable(direction);
    }

    /// <summary>
    /// 门洞方向锁只属于正在穿门的敌人，不能属于整条等候队列。
    /// 玩家反向离屋后，旧方向队列可能仍有尚未完成状态清理的成员；
    /// 若继续用“队列非空”维持方向锁，门内的新队首会永久停在门口。
    /// </summary>
    private bool UpdateHeadProgress(DoorController door, bool isQueueHead)
    {
        if (!isQueueHead || door == null)
        {
            ResetDoorwayHeadProgress();
            return false;
        }

        if (progressDoor != door || float.IsNegativeInfinity(lastProgressTime))
        {
            progressDoor = door;
            progressPosition = transform.position;
            lastProgressTime = Time.time;
            return false;
        }

        IEnemyDoorwayTraversalHost activeHost = ResolveHost();
        float distanceThreshold;
        float timeoutSeconds;
        if (activeHost != null)
        {
            distanceThreshold = activeHost.HeadProgressDistanceThreshold;
            timeoutSeconds = activeHost.HeadProgressTimeoutSeconds;
        }
        else
        {
            distanceThreshold = 0.02f;
            timeoutSeconds = 1f;
        }

        float requiredProgress = Mathf.Max(0.02f, distanceThreshold);
        if (HorizontalDistance(transform.position, progressPosition) >= requiredProgress)
        {
            progressPosition = transform.position;
            lastProgressTime = Time.time;
            return false;
        }

        return Time.time - lastProgressTime >= Mathf.Max(1f, timeoutSeconds);
    }

    public void ResetDoorwayHeadProgress()
    {
        progressDoor = null;
        progressPosition = transform.position;
        lastProgressTime = float.NegativeInfinity;
    }

    /// <summary>判断当前敌人是否排在本侧门洞等候队列的队首。</summary>
    public bool IsQueueHead()
    {
        if (currentDoorway == null)
        {
            return false;
        }

        CleanupWaiters();
        ReadOnlyCollection<IDoorwayTraversalParticipant> waiters = currentDoorway.TraversalOccupancy.ReadQueue(sourceSide);
        return waiters.Count > 0 && ReferenceEquals(waiters[0], this);
    }

    /// <summary>判断当前敌人是否拥有门洞中心车道直行权（跳过侧向人群避让）。</summary>
    public bool OwnsIngressLane()
    {
        return currentDoorway != null && (isCrossing || IsQueueHead());
    }

    /// <summary>
    /// 寻路代理会在门外排队点的抵达半径边缘提前结束路径。
    /// 此后沿当前门洞阶段的精确目标继续短距离推进，直到真正对齐并穿门。
    /// </summary>
    public bool TryResolveFinalSteering(out Vector3 direction)
    {
        direction = Vector3.zero;
        IEnemyDoorwayTraversalHost activeHost = ResolveHost();
        if (currentDoorway == null || activeHost == null || !activeHost.IsPathArrived)
        {
            return false;
        }

        if (TryResolveDoor03FinalSteering(activeHost, out direction))
        {
            return true;
        }

        Vector3 targetPosition;
        if (activeHost.TryReadPlayerPosition(out Vector3 playerPosition))
        {
            targetPosition = playerPosition;
        }
        else
        {
            targetPosition = activeHost.CurrentPursuitTargetPosition;
        }

        if (!TryGetPursuitIngressDestination(targetPosition, out Vector3 ingressDestination))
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

    private bool TryResolveDoor03FinalSteering(IEnemyDoorwayTraversalHost activeHost, out Vector3 direction)
    {
        direction = Vector3.zero;
        if (currentDoorway == null || !activeHost.IsPathArrived)
        {
            return false;
        }

        EnsureHouseThreeRouteBound();

        if (houseThreeRoute == null || !houseThreeRoute.IsReady || houseThreeRoute.entranceDoor != currentDoorway || sourceSide != ResolveDoor03ExteriorSourceSide(houseThreeRoute))
        {
            return false;
        }

        Vector3 target;
        if (isCrossing)
        {
            target = houseThreeRoute.InteriorGate;
        }
        else
        {
            CleanupWaiters();
            ReadOnlyCollection<IDoorwayTraversalParticipant> waiters = currentDoorway.TraversalOccupancy.ReadQueue(sourceSide);
            int queueIndex = IndexOfParticipant(waiters, this);
            if (queueIndex < 0)
            {
                return false;
            }

            Vector3 inward = houseThreeRoute.InteriorGate - houseThreeRoute.DoorGate;
            inward.y = 0f;
            if (inward.sqrMagnitude <= 0.0001f)
            {
                return false;
            }

            inward.Normalize();
            float queueSeparation = Mathf.Max(houseThreeRoute.entranceQueueSpacing, activeHost.BodyRadius * 2f + 0.18f);
            target = houseThreeRoute.ExteriorGate - inward * (queueIndex * queueSeparation);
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

    /// <summary>按宿主当前寻路期望方向探测并开启前方可通行的门。</summary>
    public void TryOpenDoorOnPath()
    {
        IEnemyDoorwayTraversalHost activeHost = ResolveHost();
        Vector3 direction;
        if (activeHost != null && activeHost.DesiredPathDirection.sqrMagnitude > 0.0001f)
        {
            direction = activeHost.DesiredPathDirection;
        }
        else
        {
            direction = transform.forward;
        }

        TryOpenDoorOnPath(direction);
    }

    /// <summary>按指定移动方向探测并开启前方可通行的门。</summary>
    public void TryOpenDoorOnPath(Vector3 direction)
    {
        IEnemyDoorwayTraversalHost activeHost = ResolveHost();
        bool hostDead = activeHost != null && activeHost.IsDoorwayHostDead;
        if (!enableAIDoorOpening || Time.time < nextDoorOpenProbeTime || hostDead)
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

    /// <summary>在敌人即将靠近当前未开启目标门洞时，暂缓门叶碰撞对接近移动的误截停。</summary>
    public bool ShouldDeferDoorBlocker(Collider collider)
    {
        if (currentDoorway == null || currentDoorway.IsOpen || collider == null)
        {
            return false;
        }

        DoorController colliderDoor = collider.GetComponentInParent<DoorController>();
        if (colliderDoor != currentDoorway)
        {
            return false;
        }

        float openingDistance = Mathf.Max(0.2f, doorOpenProbeDistance * 0.75f);
        return HorizontalDistance(transform.position, currentDoorway.PassageCenter) > openingDistance;
    }

    private IEnemyDoorwayTraversalHost ResolveHost()
    {
        if (host != null)
        {
            return host;
        }

        if (hostBehaviour != null && hostBehaviour is IEnemyDoorwayTraversalHost explicitHost)
        {
            host = explicitHost;
            return host;
        }

        IEnemyDoorwayTraversalHost siblingHost = GetComponent<IEnemyDoorwayTraversalHost>();
        if (siblingHost != null)
        {
            host = siblingHost;
            if (siblingHost is MonoBehaviour behaviour)
            {
                hostBehaviour = behaviour;
            }
        }

        return host;
    }

    private static int IndexOfParticipant(ReadOnlyCollection<IDoorwayTraversalParticipant> waiters, IDoorwayTraversalParticipant participant)
    {
        if (waiters == null || participant == null)
        {
            return -1;
        }

        for (int i = 0; i < waiters.Count; i++)
        {
            if (ReferenceEquals(waiters[i], participant))
            {
                return i;
            }
        }

        return -1;
    }

    private static float HorizontalDistance(Vector3 a, Vector3 b)
    {
        a.y = 0f;
        b.y = 0f;
        return Vector3.Distance(a, b);
    }
}
