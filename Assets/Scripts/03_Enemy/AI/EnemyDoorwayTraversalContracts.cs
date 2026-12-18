using UnityEngine;

/// <summary>敌人门洞与三号屋入口通行的生命周期阶段。</summary>
public enum EnemyDoorwayIngressPhase
{
    None,
    Approach,
    WaitingForPassage,
    Crossing,
    ClearingEntrance
}

/// <summary>
/// 门洞排队与方向锁参与者契约。
/// DoorwayTraversalOccupancy 通过此接口统一调度村民与未来新敌人，而不绑定具体敌人控制器类型。
/// </summary>
public interface IDoorwayTraversalParticipant
{
    Transform ParticipantTransform { get; }

    bool IsTraversalParticipantActive { get; }

    bool IsTraversalParticipantDead { get; }

    DoorController CurrentDoorway { get; }

    int DoorwaySourceSide { get; }

    bool IsCrossingDoorway { get; }

    HouseThreeTraversalGeometry CurrentHouseThreeRoute { get; }

    GameArchitecture.ActionHandle CurrentActionHandle { get; }

    GameArchitecture.ObjectIdentity ActionIdentity { get; }

    void ResetDoorwayHeadProgress();
}

/// <summary>
/// 敌人宿主向门洞通行组件提供的窄访问与回调接口。
/// 未来新敌人只需挂载 EnemyDoorwayTraversal 并实现本接口，即可完整复用三号屋 Door03 及普通门洞通行行为。
/// </summary>
public interface IEnemyDoorwayTraversalHost
{
    bool IsDoorwayHostActive { get; }

    bool IsDoorwayHostDead { get; }

    GameArchitecture.ActionHandle CurrentDoorwayActionHandle { get; }

    GameArchitecture.ObjectIdentity DoorwayActionIdentity { get; }

    Vector3 CurrentPursuitTargetPosition { get; }

    bool TryReadPlayerPosition(out Vector3 playerPosition);

    bool TryReadPlayerPursuitRegion(out int playerRegion);

    float BodyRadius { get; }

    float MovementCollisionSkin { get; }

    float HeadProgressDistanceThreshold { get; }

    float HeadProgressTimeoutSeconds { get; }

    bool IsPathArrived { get; }

    Vector3 DesiredPathDirection { get; }

    /// <summary>尝试由宿主执行封门破门（例如电锯男）；未接管或普通敌人返回 false。</summary>
    bool TryHandleSiegeLatchedDoor(DoorController door);

    /// <summary>返回当前挡在前方并导致位移受阻的同伴参与者；无阻挡者返回 null。</summary>
    IDoorwayTraversalParticipant ResolveLastMovementBlockerParticipant();

    /// <summary>当队列前移并将阻挡同伴提拔为队首时通知宿主（用于诊断或表现记录）。</summary>
    void OnDoorwayQueueHeadPromoted(IDoorwayTraversalParticipant promoted);

    /// <summary>通知群体战术服务使当前缓存的包围站位失效，以便同侧直追重建目标。</summary>
    void InvalidateCachedPursuitDestination();

    /// <summary>尝试在导航图上投影一个侧向错位等候点，并确认直线可达。</summary>
    bool TryResolveReachableWaitPoint(Vector3 candidate, out Vector3 resolvedPoint);

    /// <summary>判断从当前位置是否可直线步行至侧向错位等候点。</summary>
    bool CanMoveDirectlyToWaitPoint(Vector3 targetPoint);
}
