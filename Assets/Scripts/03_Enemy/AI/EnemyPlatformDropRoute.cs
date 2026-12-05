using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 二楼外平台的敌人主动跳落路线。
/// 敌人先寻路到平台内接近点，再沿明确方向越过边缘并落到下层。
/// </summary>
[DisallowMultipleComponent]
public class EnemyPlatformDropRoute : MonoBehaviour
{
    private readonly HitQueryBuffer platformGroundHits = new();

    private static readonly List<EnemyPlatformDropRoute> activeRoutes = new List<EnemyPlatformDropRoute>();
    [Header("接近与释放")]
    [Min(0.1f)]
    public float releaseOffset = 0.75f;
    [Min(0.1f)]
    public float captureDistance = 0.3f;
    [Min(0.2f)]
    public float queueSpacing = 0.9f;
    [Min(0.1f)]
    public float maximumSourceLevelDifference = 0.9f;
    [Header("落点探测")]
    [Min(0.1f)]
    public float sourceProbeHeight = 1.2f;
    [Min(0.5f)]
    public float sourceProbeDistance = 3f;
    [Min(0.5f)]
    public float maximumDropProbeDistance = 8f;
    [Min(0.5f)]
    public float minimumDropHeight = 1.2f;
    public LayerMask groundMask = ~0;
    private readonly List<VillagerController> waiters = new List<VillagerController>();
    private VillagerController owner;
    private readonly GameArchitecture.TraversalTokenRegistry traversalRegister = new GameArchitecture.TraversalTokenRegistry();
    private GameArchitecture.TraversalToken occupancyToken;
    private static readonly System.Collections.ObjectModel.ReadOnlyCollection<EnemyPlatformDropRoute> routeView = activeRoutes.AsReadOnly();
    public static IReadOnlyList<EnemyPlatformDropRoute> ActiveRoutes => routeView;

    void OnEnable()
    {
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
        owner = null;
    }

    public bool TryBuildPlan(VillagerController enemy, Vector3 targetPosition, out EnemyPlatformDropPlan plan)
    {
        plan = default;
        if (enemy == null)
        {
            return false;
        }

        HouseThreeRegionNavigation region = HouseThreeRegionNavigation.Current;
        bool onPlatform;
        if (region != null)
        {
            onPlatform = region.IsOnSecondFloorOuterPlatform(enemy.transform.position);
        }
        else
        {
            onPlatform = EnemyWindowTraversalRoute.IsPointOnAnyPlatformSide(enemy.transform.position);
        }

        if (!onPlatform)
        {
            return false;
        }

        if (!TryFindSourceGround(out Vector3 /* 来源地面。 */ sourceGround))
        {
            return false;
        }

        float allowedSourceLevelDiff = Mathf.Max(maximumSourceLevelDifference, 1.45f);
        if (Mathf.Abs(enemy.transform.position.y - sourceGround.y) > allowedSourceLevelDiff)
        {
            return false;
        }

        Vector3 travelDirection = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
        if (travelDirection.sqrMagnitude <= 0.001f)
        {
            return false;
        }

        travelDirection.Normalize();
        Vector3 landingProbe = sourceGround + travelDirection * releaseOffset;
        if (!TryFindLandingGround(landingProbe, sourceGround.y, out Vector3 /* 落地地面。 */ landingGround))
        {
            return false;
        }

        if (sourceGround.y - landingGround.y < minimumDropHeight || sourceGround.y - targetPosition.y < minimumDropHeight * 0.75f)
        {
            return false;
        }

        plan = new EnemyPlatformDropPlan
        {
            route = this,
            sourceGround = sourceGround,
            landingProbe = landingProbe,
            landingGround = landingGround,
            travelDirection = travelDirection,
            facingRotation = Quaternion.LookRotation(travelDirection, Vector3.up)
        };
        return true;
    }

    public int ReadActiveQueueLoad(VillagerController excludeEnemy)
    {
        CleanupWaiters();
        int count = 0;
        if (owner != null && owner != excludeEnemy)
        {
            count++;
        }

        for (int i = 0; i < waiters.Count; i++)
        {
            VillagerController waiter = waiters[i];
            if (waiter != null && waiter != owner && waiter != excludeEnemy)
            {
                count++;
            }
        }

        return count;
    }

    public Vector3 RegisterAndGetWaitingPoint(VillagerController enemy, EnemyPlatformDropPlan plan, Vector3 approach)
    {
        CleanupWaiters();
        Vector3 offset = Vector3.ProjectOnPlane(enemy.transform.position - approach, Vector3.up);
        float allowedSourceLevelDiff = Mathf.Max(maximumSourceLevelDifference, 1.45f);
        if (enemy != owner && (offset.sqrMagnitude > 9f
            || Mathf.Abs(enemy.transform.position.y - plan.sourceGround.y) > allowedSourceLevelDiff))
        {
            waiters.Remove(enemy);
            return approach;
        }

        if (!waiters.Contains(enemy))
        {
            waiters.Add(enemy);
        }

        // 按当前到起跳点的水平距离升序维护等待队列，确保最靠近边沿的敌人始终处于队首。
        for (int i = 1; i < waiters.Count; i++)
        {
            VillagerController current = waiters[i];
            float currentSqr = Vector3.ProjectOnPlane(current.transform.position - approach, Vector3.up).sqrMagnitude;
            int currentId = current.GetInstanceID();
            int insertIndex = i - 1;
            while (insertIndex >= 0)
            {
                VillagerController compare = waiters[insertIndex];
                float compareSqr = Vector3.ProjectOnPlane(compare.transform.position - approach, Vector3.up).sqrMagnitude;
                if (compareSqr < currentSqr || (compareSqr == currentSqr && compare.GetInstanceID() <= currentId))
                {
                    break;
                }

                waiters[insertIndex + 1] = compare;
                insertIndex--;
            }

            waiters[insertIndex + 1] = current;
        }

        int index = Mathf.Max(0, waiters.IndexOf(enemy));
        if (index == 0)
        {
            return approach;
        }

        // 二楼外平台纵深较窄，后排等待点沿房檐切线左右错开并少量后撤，避免退入墙内失败后全员抢同一点。
        Vector3 tangent = Vector3.Cross(Vector3.up, plan.travelDirection);
        if (tangent.sqrMagnitude > 0.0001f)
        {
            tangent.Normalize();
        }

        int sideSign;
        if (index % 2 == 1)
        {
            sideSign = 1;
        }
        else
        {
            sideSign = -1;
        }

        int laneStep = (index + 1) / 2;
        float lateralOffset = laneStep * queueSpacing * 0.85f * sideSign;
        float setbackOffset = Mathf.Min(0.55f, laneStep * 0.25f);
        return approach + tangent * lateralOffset - plan.travelDirection * setbackOffset;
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
        if (owner != null && owner != enemy)
        {
            return false;
        }

        if (waiters.Count > 0 && waiters[0] != enemy)
        {
            // 已抵达边沿且明显更靠近跳落点的角色允许立即越过尚被挡在身后的队首起跳。
            Vector3 headOffset = Vector3.ProjectOnPlane(waiters[0].transform.position - transform.position, Vector3.up);
            Vector3 actorOffset = Vector3.ProjectOnPlane(enemy.transform.position - transform.position, Vector3.up);
            if (headOffset.magnitude <= actorOffset.magnitude + 0.15f)
            {
                return false;
            }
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
    }

    private bool TryFindSourceGround(out Vector3 sourceGround)
    {
        Vector3 origin = transform.position + Vector3.up * sourceProbeHeight;
        return TryFindGround(origin, sourceProbeDistance + sourceProbeHeight, out sourceGround);
    }

    private bool TryFindLandingGround(Vector3 landingProbe, float sourceHeight, out Vector3 landingGround)
    {
        Vector3 origin = landingProbe + Vector3.up * 0.5f;
        if (!TryFindGround(origin, maximumDropProbeDistance, out landingGround))
        {
            return false;
        }

        return sourceHeight - landingGround.y >= minimumDropHeight;
    }

    private bool TryFindGround(Vector3 origin, float distance, out Vector3 groundPoint)
    {
        groundPoint = default;
        RaycastHit[] hits = platformGroundHits.Raycast(origin, Vector3.down, distance, groundMask, QueryTriggerInteraction.Ignore, out int hitCount);
        float nearestDistance = float.MaxValue;
        bool found = false;
        for (int i = 0; i < hitCount; i++)
        {
            Collider candidate = hits[i].collider;
            if (candidate == null || candidate.GetComponentInParent<VillagerController>() != null || candidate.GetComponentInParent<LeonController>() != null || hits[i].normal.y < 0.45f || hits[i].distance >= nearestDistance)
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
        }
    }

    private void CleanupWaiters()
    {
        for (int i = waiters.Count - 1; i >= 0; i--)
        {
            VillagerController waiter = waiters[i];
            if (waiter == null || waiter.IsDead || !waiter.isActiveAndEnabled)
            {
                waiters.RemoveAt(i);
            }
        }

        if (owner == null || owner.IsDead || !owner.isActiveAndEnabled || owner.actionCoordinator == null || occupancyToken.Action.Object != owner.actionCoordinator.Identity)
        {
            traversalRegister.Release(occupancyToken, GameArchitecture.ReleaseReason.Deactivate);
            owner = null;
            occupancyToken = default;
        }
    }

    void OnDrawGizmosSelected()
    {
        Vector3 direction = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
        Gizmos.color = new Color(1f, 0.55f, 0.1f, 0.9f);
        Gizmos.DrawWireSphere(transform.position, captureDistance);
        Gizmos.DrawLine(transform.position, transform.position + direction * releaseOffset);
        Gizmos.DrawWireSphere(transform.position + direction * releaseOffset, 0.12f);
    }
}

public struct EnemyPlatformDropPlan
{
    public EnemyPlatformDropRoute route;
    public Vector3 sourceGround;
    public Vector3 landingProbe;
    public Vector3 landingGround;
    public Vector3 travelDirection;
    public Quaternion facingRotation;
}
