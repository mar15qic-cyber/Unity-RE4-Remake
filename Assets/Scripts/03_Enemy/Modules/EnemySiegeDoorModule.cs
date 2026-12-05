using UnityEngine;

/// <summary>
/// 电锯敌人三号屋门扉围攻判定外围子模块。
/// 独占管理当前围攻门引用与命中提交状态，不直接写入 EnemyCombatModule 私有状态字段。
/// </summary>
internal sealed class EnemySiegeDoorModule
{
    private readonly EnemyCombatModule owner;
    private DoorController siegeAttackDoor;
    private bool siegeAttackLanded;

    public EnemySiegeDoorModule(EnemyCombatModule owner)
    {
        this.owner = owner;
    }

    internal DoorController ActiveDoor => siegeAttackDoor;

    internal void BeginAttackSession()
    {
        siegeAttackDoor = ResolveSiegeDoor();
        siegeAttackLanded = false;
    }

    internal DoorController ResolveSiegeDoor()
    {
        VillagerController host = owner.HostForModule;
        HouseThreeTraversalGeometry geometry = host.door03TraversalRoute;
        if (owner.ChainsawBridgeForModule == null
            || geometry == null
            || !geometry.IsReady
            || owner.PlayerForModule == null
            || !geometry.entranceDoor.IsSiegeLatched
            || !geometry.IsOnExteriorSide(owner.transform.position))
        {
            return null;
        }

        Vector3 toDoor = geometry.DoorGate - owner.transform.position;
        if (Mathf.Abs(toDoor.y) > 0.5f)
        {
            return null;
        }

        toDoor.y = 0f;
        if (toDoor.sqrMagnitude > 2.56f || Vector3.Angle(owner.transform.forward, toDoor) > 65f)
        {
            return null;
        }

        return geometry.entranceDoor;
    }

    internal bool TryCommitAnimationEventDoorHit(bool nativeSawContact)
    {
        if (siegeAttackDoor == null)
        {
            return false;
        }

        if (!nativeSawContact && !siegeAttackLanded)
        {
            ChainsawManAnimationBridge bridge = owner.ChainsawBridgeForModule;
            siegeAttackLanded = siegeAttackDoor.TrySawSiegeDoor(bridge.GetChainsawDamageOrigin(), 0.65f);
        }

        return true;
    }

    internal bool TryCommitNativeSawContact(Vector3 bladeCenter, float bladeOuterRadius)
    {
        if (siegeAttackLanded || siegeAttackDoor.TrySawSiegeDoor(bladeCenter, bladeOuterRadius))
        {
            siegeAttackLanded = true;
            return true;
        }

        return false;
    }
}
