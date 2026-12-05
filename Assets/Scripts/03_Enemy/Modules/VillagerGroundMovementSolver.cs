using GameArchitecture;
using UnityEngine;

/// <summary>
/// 村民胶囊探测、台阶攀升、物理踏面支撑与贴地求解模块。
/// 独占物理射线/胶囊/重叠缓存、贴地稳定帧、受击离地与墙体接触状态；
/// 仅执行碰撞与地面几何求解，绝不直接修改 Transform 或绕过 CharacterMotionExecutor 提交根位姿。
/// </summary>
internal sealed class VillagerGroundMovementSolver
{
    private const float CombatSupportRise = 0.12f;
    private const float CombatSupportDrop = 0.22f;
    private const float CombatSupportGrace = 0.055f;
    private const float StairPhysicalSurfaceAboveRouteTolerance = 0.14f;
    private const float StairPhysicalSurfaceBelowRouteTolerance = 0.22f;
    private const float WallImpactMinHeightAboveRoot = 1.05f;
    private const float WallImpactChestHeightOffset = 0.72f;
    private const float WallImpactUpperChestHeightOffset = 1.15f;

    private static readonly Vector3 DiagonalSeamAxisA = new Vector3(0.70710677f, 0f, 0.70710677f);
    private static readonly Vector3 DiagonalSeamAxisB = new Vector3(0.70710677f, 0f, -0.70710677f);

    private readonly VillagerController host;
    private readonly RaycastHit[] groundHits = new RaycastHit[16];
    private readonly RaycastHit[] movementHits = new RaycastHit[16];
    private readonly RaycastHit[] raisedMovementHits = new RaycastHit[8];
    private readonly RaycastHit[] wallValidationHits = new RaycastHit[8];
    private readonly Collider[] movementOverlaps = new Collider[16];

    private VillagerController.NativeWallContactInfo lastWallContact;
    private float combatSupportLostTime;
    private float combatFallSpeed;
    private float combatAppliedLift;
    private bool combatOnSupport;
    private int combatFallFrame = -1;
    private int stableGroundFrame = -1;

    internal VillagerGroundMovementSolver(VillagerController host)
    {
        this.host = host;
    }

    internal VillagerController.NativeWallContactInfo LastWallContact
    {
        get { return lastWallContact; }
    }

    internal bool IsCombatFalling
    {
        get { return combatFallSpeed > 0f; }
    }

    internal bool HasCombatSupportLoss
    {
        get { return combatSupportLostTime > 0f; }
    }

    internal void ResetLastWallContact()
    {
        lastWallContact = default;
    }

    internal void ClearCombatGroundMotion()
    {
        combatSupportLostTime = 0f;
        combatFallSpeed = 0f;
        combatAppliedLift = 0f;
        combatOnSupport = false;
        combatFallFrame = -1;
        stableGroundFrame = -1;
    }

    internal void ResetForPool()
    {
        ResetLastWallContact();
        ClearCombatGroundMotion();
    }

    internal bool TryGetMovementCapsule(out Vector3 top, out Vector3 bottom, out float radius, bool includeDisabled = false)
    {
        top = default;
        bottom = default;
        radius = 0f;
        CapsuleCollider movementCollider = host.MovementColliderForSolver;
        if (movementCollider == null || (!movementCollider.enabled && !includeDisabled))
        {
            return false;
        }

        Vector3 scale = host.transform.lossyScale;
        float horizontalScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
        float verticalScale = Mathf.Abs(scale.y);
        radius = movementCollider.radius * horizontalScale;
        float height = Mathf.Max(movementCollider.height * verticalScale, radius * 2f);
        float halfSegment = Mathf.Max(0f, height * 0.5f - radius);
        Vector3 center = host.transform.TransformPoint(movementCollider.center);
        top = center + Vector3.up * halfSegment;
        bottom = center - Vector3.up * halfSegment;
        return true;
    }

    internal float ResolveMovementHazardRadius()
    {
        if (TryGetMovementCapsule(out _, out _, out float radius))
        {
            return radius;
        }

        return 0.35f;
    }

    internal float NavigationFootBottomRadius()
    {
        CapsuleCollider movementCollider = host.MovementColliderForSolver;
        if (movementCollider != null)
        {
            float scale = Mathf.Max(Mathf.Abs(host.transform.lossyScale.x), Mathf.Abs(host.transform.lossyScale.z));
            return Mathf.Clamp(movementCollider.radius * scale * 0.8f, 0.05f, 0.28f);
        }

        return 0.1f;
    }

    internal bool IgnoreWindowImpactCollider(Collider other)
    {
        EnemyWindowTraversal traversal = host.ArchitectureReadSpecialTraversal;
        if (traversal != null && traversal.IgnoreInterruptedSill(other))
        {
            return true;
        }

        return false;
    }

    internal bool ShouldIgnoreMovementCollider(Collider collider, Vector3 contactPoint, bool strictActionCollision = false)
    {
        if (IgnoreWindowImpactCollider(collider))
        {
            return true;
        }

        if (collider == null || collider.transform == host.transform || collider.transform.IsChildOf(host.transform))
        {
            return true;
        }

        VillagerController otherEnemy = NavigationCollisionCache.Enemy(collider);
        if (otherEnemy != null && otherEnemy != host)
        {
            return !strictActionCollision;
        }

        if (strictActionCollision)
        {
            return false;
        }

        if (DoorController.IsOpenDoorCollider(collider)
            && (DoorController.IsInsideOpenPassage(contactPoint, 1.6f) || DoorController.IsInsideOpenPassage(host.transform.position, 1.6f)))
        {
            return true;
        }

        bool isFollowingStairSurface = PlantNearHouseThreeTread(host.transform.position);
        HouseThreeTraversalGeometry route = host.door03TraversalRoute;
        if (isFollowingStairSurface && route != null && route.IsNativeStairTread(collider))
        {
            return true;
        }

        return false;
    }

    internal bool ShouldDeferCurrentIngressDoorBlocker(Collider collider)
    {
        DoorController ingressDoor = host.CurrentDoorway;
        if (ingressDoor == null || ingressDoor.IsOpen || collider == null)
        {
            return false;
        }

        DoorController colliderDoor = collider.GetComponentInParent<DoorController>();
        if (colliderDoor != ingressDoor)
        {
            return false;
        }

        float openingDistance = Mathf.Max(0.2f, host.doorOpenProbeDistance * 0.75f);
        return HorizontalDistance(host.transform.position, ingressDoor.PassageCenter) > openingDistance;
    }

    internal bool IsInvalidInitialMovementHit(RaycastHit hit, float radius, float castDistance, Vector3? castOrigin = null)
    {
        float contactThreshold = Mathf.Max(0.005f, host.movementCollisionSkin * 2f);
        if (hit.distance > contactThreshold)
        {
            return false;
        }

        Vector3 point = hit.point;
        if (float.IsNaN(point.x) || float.IsNaN(point.y) || float.IsNaN(point.z)
            || float.IsInfinity(point.x) || float.IsInfinity(point.y) || float.IsInfinity(point.z))
        {
            return true;
        }

        Vector3 queryOrigin;
        if (castOrigin.HasValue)
        {
            queryOrigin = castOrigin.Value;
        }
        else
        {
            queryOrigin = host.transform.position;
        }

        Vector3 offset = point - queryOrigin;
        offset.y = 0f;
        float maximumLocalDistance = radius + castDistance + 0.2f;
        if (offset.sqrMagnitude > maximumLocalDistance * maximumLocalDistance)
        {
            return true;
        }

        if (point.sqrMagnitude <= 0.000001f && queryOrigin.sqrMagnitude > maximumLocalDistance * maximumLocalDistance)
        {
            return true;
        }

        return false;
    }

    internal float ResolveAllowedPathStepUp()
    {
        float allowedStepUp = host.maximumGroundStepUp;
        PathAgent agent = host.Agent;
        if (agent == null || !agent.TryGetCurrentWaypoint(out Vector3 waypoint))
        {
            return allowedStepUp;
        }

        float verticalChange = waypoint.y - host.transform.position.y;
        if (verticalChange <= 0f)
        {
            return allowedStepUp;
        }

        Vector3 horizontalOffset = waypoint - host.transform.position;
        horizontalOffset.y = 0f;
        float horizontalDistance = horizontalOffset.magnitude;
        float routeStepLimit = Mathf.Max(host.maximumGroundStepUp, agent.maxPathVerticalStep) + 0.15f;
        float routeSlope = Mathf.Atan2(verticalChange, Mathf.Max(0.001f, horizontalDistance)) * Mathf.Rad2Deg;
        float maxSlope = Mathf.Min(Mathf.Clamp(host.maximumGroundSlope, 1f, 89f), Mathf.Clamp(agent.maxPathSlope, 1f, 89f)) + 2f;
        if (routeSlope > maxSlope)
        {
            return allowedStepUp;
        }

        return Mathf.Max(allowedStepUp, Mathf.Min(verticalChange + host.movementCollisionSkin, routeStepLimit));
    }

    internal bool IsSupportingGroundContact(Collider collider)
    {
        CapsuleCollider movementCollider = host.MovementColliderForSolver;
        if (movementCollider == null || collider == null)
        {
            return false;
        }

        if (!Physics.ComputePenetration(
            movementCollider,
            host.transform.position,
            host.transform.rotation,
            collider,
            collider.transform.position,
            collider.transform.rotation,
            out Vector3 separationDirection,
            out float separationDistance))
        {
            return false;
        }

        return separationDirection.y > 0.65f && separationDistance <= ResolveAllowedPathStepUp() + host.movementCollisionSkin;
    }

    internal bool CanTraverseCurrentPathGround(Collider expectedCollider, Vector3 direction, float forwardDistance)
    {
        PathAgent agent = host.Agent;
        if (expectedCollider == null || agent == null)
        {
            return false;
        }

        if (!agent.TryGetCurrentWaypoint(out Vector3 waypoint))
        {
            return false;
        }

        Vector3 routeOffset = waypoint - host.transform.position;
        float verticalRouteChange = routeOffset.y;
        routeOffset.y = 0f;
        if (verticalRouteChange <= 0.05f || routeOffset.sqrMagnitude <= 0.0001f)
        {
            return false;
        }

        float routeSlope = Mathf.Atan2(verticalRouteChange, routeOffset.magnitude) * Mathf.Rad2Deg;
        float maximumRouteSlope = Mathf.Min(Mathf.Clamp(host.maximumGroundSlope, 1f, 89f), Mathf.Clamp(agent.maxPathSlope, 1f, 89f)) + 2f;
        if (routeSlope > maximumRouteSlope && verticalRouteChange > host.maximumGroundStepUp)
        {
            return HasContinuousSteppedNavigationGround(waypoint);
        }

        float allowedStepUp = ResolveAllowedPathStepUp();
        direction.y = 0f;
        if (direction.sqrMagnitude <= 0.0001f)
        {
            return false;
        }

        direction.Normalize();
        float probeForward = Mathf.Max(0.2f, forwardDistance);
        Vector3 origin = host.transform.position + direction * probeForward + Vector3.up * (allowedStepUp + host.groundProbeHeight);
        CombatPerformanceCounters.physicsQueryCount++;
        int hitCount = Physics.RaycastNonAlloc(
            origin,
            Vector3.down,
            groundHits,
            allowedStepUp + host.groundProbeHeight + host.maximumGroundDrop,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);

        float maxSlope = Mathf.Clamp(host.maximumGroundSlope, 1f, 89f);
        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit hit = groundHits[i];
            if (hit.collider != expectedCollider || Vector3.Angle(hit.normal, Vector3.up) > maxSlope)
            {
                continue;
            }

            float verticalChange = hit.point.y + host.groundOffset - host.transform.position.y;
            if (verticalChange > allowedStepUp || verticalChange < -host.maximumGroundDrop)
            {
                continue;
            }

            return true;
        }

        return false;
    }

    internal bool TryFindMovementBlocker(
        Vector3 top,
        Vector3 bottom,
        float radius,
        Vector3 direction,
        float distance,
        out RaycastHit nearestHit,
        bool strictActionCollision = false,
        bool ignorePlayer = false,
        bool ignoreAlly = false)
    {
        nearestHit = default;
        CombatPerformanceCounters.physicsQueryCount++;
        int hitCount = Physics.CapsuleCastNonAlloc(
            top,
            bottom,
            Mathf.Max(0.01f, radius - host.movementCollisionSkin),
            direction,
            movementHits,
            distance,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);

        float nearestDistance = float.MaxValue;
        float allowedStepUp = ResolveAllowedPathStepUp();
        float maxSlope = Mathf.Clamp(host.maximumGroundSlope, 1f, 89f);
        bool found = false;

        for (int i = 0; i < hitCount; i++)
        {
            Collider hitCollider = movementHits[i].collider;
            if (ignoreAlly && NavigationCollisionCache.Enemy(hitCollider) != null)
            {
                continue;
            }

            if (ignorePlayer && hitCollider != null && NavigationCollisionCache.Player(hitCollider) != null)
            {
                continue;
            }

            if (ShouldIgnoreMovementCollider(hitCollider, movementHits[i].point, strictActionCollision))
            {
                continue;
            }

            if (!strictActionCollision && ShouldDeferCurrentIngressDoorBlocker(hitCollider))
            {
                continue;
            }

            if (IsInvalidInitialMovementHit(movementHits[i], radius, distance))
            {
                continue;
            }

            if (!strictActionCollision
                && movementHits[i].distance <= host.movementCollisionSkin * 2f
                && movementHits[i].normal.y > 0.5f
                && CanTraverseCurrentPathGround(hitCollider, direction, Mathf.Max(radius, distance)))
            {
                continue;
            }

            if (movementHits[i].distance <= host.movementCollisionSkin * 2f
                && movementHits[i].normal.y > 0.5f
                && IsSupportingGroundContact(hitCollider))
            {
                continue;
            }

            if (Vector3.Angle(movementHits[i].normal, Vector3.up) <= maxSlope
                && movementHits[i].point.y <= host.transform.position.y + allowedStepUp)
            {
                continue;
            }

            if (movementHits[i].distance >= nearestDistance)
            {
                continue;
            }

            nearestDistance = movementHits[i].distance;
            nearestHit = movementHits[i];
            found = true;
        }

        return found;
    }

    internal bool HasRaisedMovementBlocker(Collider expectedCollider, Vector3 top, Vector3 bottom, float radius, Vector3 direction, float distance)
    {
        float clearance = Mathf.Max(0.08f, host.movementCollisionSkin * 3f);
        CombatPerformanceCounters.physicsQueryCount++;
        int hitCount = Physics.CapsuleCastNonAlloc(
            top + Vector3.up * clearance,
            bottom + Vector3.up * clearance,
            Mathf.Max(0.01f, radius - host.movementCollisionSkin),
            direction,
            raisedMovementHits,
            distance,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);

        for (int i = 0; i < hitCount; i++)
        {
            if (raisedMovementHits[i].collider == expectedCollider)
            {
                return true;
            }
        }

        return false;
    }

    internal bool CanRaiseMovementCapsule(float heightDifference)
    {
        if (heightDifference > Mathf.Max(0.1f, host.maximumGroundStepUp))
        {
            return false;
        }

        if (!TryGetMovementCapsule(out Vector3 top, out _, out float radius))
        {
            return false;
        }

        return !TryFindMovementBlocker(top, top, radius, Vector3.up, heightDifference + host.movementCollisionSkin, out _);
    }

    internal bool TrySolveWalkableSeamPosition(Vector3 displacement, RaycastHit blocker, out Vector3 landPoint)
    {
        landPoint = default;
        if (blocker.collider == null
            || NavigationCollisionCache.IsObstacle(blocker.collider)
            || NavigationCollisionCache.Player(blocker.collider) != null
            || NavigationCollisionCache.Enemy(blocker.collider) != null)
        {
            return false;
        }

        Vector3 position = host.transform.position;
        Vector3 direction = displacement.normalized;
        HouseThreeRegionNavigation navigation = HouseThreeRegionNavigation.Current;
        if (navigation != null
            && TryGetMovementCapsule(out _, out Vector3 footSphere, out float footRadius)
            && navigation.TryReadOuterPlatformSeam(footSphere - Vector3.up * footRadius, direction, footRadius, blocker, out float platformRise))
        {
            landPoint = position + displacement + Vector3.up * (platformRise + 0.015f);
        }
        else if (!TryResolveSupportedNavigationPosition(position + displacement, position.y, out landPoint))
        {
            return false;
        }

        float raiseAmount = landPoint.y - host.transform.position.y;
        if (raiseAmount <= 0.02f
            || blocker.point.y > landPoint.y + host.movementCollisionSkin
            || !CanRaiseMovementCapsule(raiseAmount)
            || !TryGetMovementCapsule(out Vector3 top, out Vector3 bottom, out float radius))
        {
            return false;
        }

        Vector3 raiseHeight = Vector3.up * raiseAmount;
        if (TryFindMovementBlocker(
            top + raiseHeight,
            bottom + raiseHeight,
            radius,
            displacement.normalized,
            displacement.magnitude + host.movementCollisionSkin,
            out _))
        {
            return false;
        }

        return true;
    }

    internal Vector3 SolveMovementOverlapRecovery(bool strictActionCollision, Vector3 desiredDirection)
    {
        if (!TryGetMovementCapsule(out Vector3 top, out Vector3 bottom, out float radius))
        {
            return Vector3.zero;
        }

        CapsuleCollider movementCollider = host.MovementColliderForSolver;
        int overlapCount = Physics.OverlapCapsuleNonAlloc(
            top,
            bottom,
            Mathf.Max(0.01f, radius),
            movementOverlaps,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);

        Vector3 recovery = Vector3.zero;
        for (int i = 0; i < overlapCount; i++)
        {
            Collider other = movementOverlaps[i];
            if (ShouldIgnoreMovementCollider(other, host.transform.position, strictActionCollision))
            {
                continue;
            }

            if (!strictActionCollision && CanTraverseCurrentPathGround(other, desiredDirection, radius))
            {
                continue;
            }

            if (!Physics.ComputePenetration(
                movementCollider,
                host.transform.position,
                host.transform.rotation,
                other,
                other.transform.position,
                other.transform.rotation,
                out Vector3 direction,
                out float distance))
            {
                continue;
            }

            if (direction.y > 0.65f)
            {
                continue;
            }

            direction.y = 0f;
            if (direction.sqrMagnitude <= 0.0001f)
            {
                continue;
            }

            recovery += direction.normalized * Mathf.Min(distance + host.movementCollisionSkin, host.overlapRecoveryDistance);
        }

        recovery.y = 0f;
        if (recovery.sqrMagnitude > 0.0001f)
        {
            return Vector3.ClampMagnitude(recovery, host.overlapRecoveryDistance);
        }

        return Vector3.zero;
    }

    internal int OverlapBodySphere(Vector3 center, float radius)
    {
        CombatPerformanceCounters.physicsQueryCount++;
        return Physics.OverlapSphereNonAlloc(
            center,
            radius,
            movementOverlaps,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);
    }

    internal Collider GetMovementOverlap(int index)
    {
        return movementOverlaps[index];
    }

    internal bool HasClearSpawnSpace(Vector3 position)
    {
        CapsuleCollider movementCollider = host.MovementColliderForSolver;
        if (movementCollider == null)
        {
            return true;
        }

        Vector3 scale = host.transform.lossyScale;
        float radius = movementCollider.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
        float height = movementCollider.height * Mathf.Abs(scale.y);
        Vector3 center = position + Vector3.up * Mathf.Max(radius + 0.25f, height * 0.55f);
        int count = OverlapBodySphere(center, Mathf.Max(0.15f, radius * 0.82f));
        for (int i = 0; i < count; i++)
        {
            Collider other = movementOverlaps[i];
            if (other == null
                || other.transform == host.transform
                || other.transform.IsChildOf(host.transform)
                || NavigationCollisionCache.Enemy(other) != null
                || NavigationCollisionCache.Player(other) != null
                || DoorController.IsInsideOpenPassage(position, 1.35f))
            {
                continue;
            }

            return false;
        }

        return true;
    }

    internal bool PlantNearHouseThreeTread(Vector3 position)
    {
        HouseThreeTraversalGeometry traversal;
        if (host.door03TraversalRoute != null)
        {
            traversal = host.door03TraversalRoute;
        }
        else
        {
            traversal = HouseThreeTraversalGeometry.Active;
        }

        if (traversal != null && traversal.TryResolveStairHeight(position, out float height) && Mathf.Abs(position.y - height) < 0.42f)
        {
            return true;
        }

        return false;
    }

    internal bool TryReadStairSupportHeight(Vector3 position, out float resolvedY)
    {
        resolvedY = host.transform.position.y;
        if (host.door03TraversalRoute == null)
        {
            host.door03TraversalRoute = HouseThreeTraversalGeometry.Active;
        }

        if (host.door03TraversalRoute == null || !host.door03TraversalRoute.TryResolveStairHeight(position, out float authoredHeight))
        {
            return false;
        }

        float expectedRouteY = authoredHeight + host.groundOffset;
        Vector3 probeOrigin = new Vector3(position.x, expectedRouteY + 1.2f, position.z);
        CombatPerformanceCounters.physicsQueryCount++;
        int hitCount = Physics.RaycastNonAlloc(probeOrigin, Vector3.down, groundHits, 2.5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float groundDistance = float.MaxValue;
        bool foundPhysicalStep = false;
        Vector3 groundPoint = default;
        float maxSlope = Mathf.Min(28f, host.maximumGroundSlope);

        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit hit = groundHits[i];
            if (hit.collider == null
                || hit.collider.transform == host.transform
                || hit.collider.transform.IsChildOf(host.transform)
                || NavigationCollisionCache.Enemy(hit.collider) != null
                || NavigationCollisionCache.Player(hit.collider) != null)
            {
                continue;
            }

            if (NavigationCollisionCache.IsObstacle(hit.collider) || hit.distance >= groundDistance || Vector3.Angle(hit.normal, Vector3.up) > maxSlope)
            {
                continue;
            }

            float physicalSurfaceY = hit.point.y + host.groundOffset;
            float routeHeightDelta = physicalSurfaceY - expectedRouteY;
            float aboveRouteTolerance = Mathf.Max(StairPhysicalSurfaceAboveRouteTolerance, host.stairVisualStepHeight + host.movementCollisionSkin);
            if (routeHeightDelta > aboveRouteTolerance || routeHeightDelta < -StairPhysicalSurfaceBelowRouteTolerance)
            {
                continue;
            }

            float heightDelta = physicalSurfaceY - host.transform.position.y;
            if (heightDelta > Mathf.Max(0.1f, host.maximumGroundStepUp) || heightDelta < -Mathf.Max(0.1f, host.maximumGroundDrop))
            {
                continue;
            }

            groundDistance = hit.distance;
            groundPoint = hit.point;
            foundPhysicalStep = true;
        }

        if (foundPhysicalStep)
        {
            resolvedY = groundPoint.y + host.groundOffset;
            return true;
        }

        float stepHeight = Mathf.Max(0.05f, host.stairVisualStepHeight);
        float steppedHeight = Mathf.Round(expectedRouteY / stepHeight) * stepHeight;
        float maximumChange;
        if (steppedHeight >= host.transform.position.y)
        {
            maximumChange = Mathf.Max(stepHeight, host.maximumGroundStepUp);
        }
        else
        {
            maximumChange = Mathf.Max(stepHeight, host.maximumGroundDrop);
        }

        resolvedY = Mathf.MoveTowards(host.transform.position.y, steppedHeight, maximumChange);
        return true;
    }

    internal bool TrySolveGroundSnapPosition(
        float probeHeight,
        float probeDistance,
        bool allowLargeDrop,
        bool isTraversalProtected,
        bool isQteControlled,
        out Vector3 snappedPosition)
    {
        snappedPosition = host.transform.position;
        if (PlantNearHouseThreeTread(host.transform.position) && TryReadStairSupportHeight(host.transform.position, out float stairY))
        {
            snappedPosition = new Vector3(host.transform.position.x, stairY, host.transform.position.z);
            return true;
        }

        Vector3 position = host.transform.position;
        if (!allowLargeDrop && !isTraversalProtected && !isQteControlled
            && TryReadSupportedFootprint(position, position.y, host.maximumGroundStepUp, host.maximumGroundDrop, out float floorY))
        {
            if (floorY <= position.y + 0.01f || CanRaiseMovementCapsule(floorY - position.y))
            {
                if (stableGroundFrame != Time.frameCount)
                {
                    stableGroundFrame = Time.frameCount;
                    position.y = StabilizeGroundHeight(position.y, floorY);
                    snappedPosition = position;
                    return true;
                }

                return false;
            }
        }

        if (TryResolveSupportedNavigationPosition(host.transform.position, host.transform.position.y, out Vector3 continuousSupport)
            && (continuousSupport.y <= host.transform.position.y + 0.01f || CanRaiseMovementCapsule(continuousSupport.y - host.transform.position.y)))
        {
            if (allowLargeDrop || isTraversalProtected || isQteControlled)
            {
                snappedPosition = continuousSupport;
                return true;
            }

            return false;
        }

        Vector3 origin = host.transform.position + Vector3.up * probeHeight;
        CombatPerformanceCounters.physicsQueryCount++;
        int hitCount = Physics.RaycastNonAlloc(
            origin,
            Vector3.down,
            groundHits,
            probeHeight + probeDistance,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);

        float nearestDistance = float.MaxValue;
        bool foundGround = false;
        Vector3 groundPoint = default;
        float maxSlope = Mathf.Clamp(host.maximumGroundSlope, 1f, 89f);

        for (int i = 0; i < hitCount; i++)
        {
            Collider hitCollider = groundHits[i].collider;
            if (hitCollider == null
                || hitCollider.transform == host.transform
                || hitCollider.transform.IsChildOf(host.transform)
                || NavigationCollisionCache.Enemy(hitCollider) != null
                || NavigationCollisionCache.Player(hitCollider) != null
                || NavigationCollisionCache.IsObstacle(hitCollider))
            {
                continue;
            }

            if (Vector3.Angle(groundHits[i].normal, Vector3.up) > maxSlope)
            {
                continue;
            }

            float targetY = groundHits[i].point.y + host.groundOffset;
            float verticalChange = targetY - host.transform.position.y;
            float allowedStepUp;
            if (DoorController.IsInsideOpenPassage(host.transform.position, 1.6f))
            {
                allowedStepUp = Mathf.Max(host.maximumGroundStepUp, 1.6f);
            }
            else
            {
                allowedStepUp = ResolveAllowedPathStepUp();
            }

            if (verticalChange > Mathf.Max(0.05f, allowedStepUp))
            {
                continue;
            }

            if (!allowLargeDrop && verticalChange < -Mathf.Max(0.05f, host.maximumGroundDrop))
            {
                continue;
            }

            if (groundHits[i].distance >= nearestDistance)
            {
                continue;
            }

            nearestDistance = groundHits[i].distance;
            groundPoint = groundHits[i].point;
            foundGround = true;
        }

        if (!foundGround)
        {
            return false;
        }

        snappedPosition = new Vector3(host.transform.position.x, groundPoint.y + host.groundOffset, host.transform.position.z);
        return true;
    }

    internal bool TrySolveCombatGroundPosition(float authoredLift, out Vector3 targetPosition, out bool onSupport, out bool alreadyComputedThisFrame)
    {
        targetPosition = host.transform.position;
        onSupport = false;
        alreadyComputedThisFrame = false;

        if (combatFallFrame == Time.frameCount)
        {
            onSupport = combatOnSupport;
            alreadyComputedThisFrame = true;
            return true;
        }

        combatFallFrame = Time.frameCount;
        Vector3 position = host.transform.position;
        float baseY = position.y - combatAppliedLift;
        if (!IsCombatFalling && TryReadSupportedFootprint(position, baseY, CombatSupportRise, CombatSupportDrop, out float floorY))
        {
            combatSupportLostTime = 0f;
            float supportY = StabilizeGroundHeight(baseY, floorY);
            float targetY = supportY + authoredLift;
            if (targetY <= position.y + 0.01f || CanRaiseMovementCapsule(targetY - position.y))
            {
                position.y = targetY;
            }

            combatAppliedLift = Mathf.Max(0f, position.y - supportY);
            onSupport = authoredLift <= 0.01f && Mathf.Abs(position.y - floorY) <= 0.12f;
        }
        else
        {
            combatSupportLostTime += Time.deltaTime;
            if (combatSupportLostTime >= CombatSupportGrace)
            {
                combatAppliedLift = 0f;
                float previousSpeed = combatFallSpeed;
                combatFallSpeed += Mathf.Abs(Physics.gravity.y) * Time.deltaTime;
                float drop = (previousSpeed + combatFallSpeed) * 0.5f * Time.deltaTime;
                if (TryReadSupportedFootprint(position, position.y, 0.02f, drop, out float landingY))
                {
                    position.y = landingY;
                    combatFallSpeed = 0f;
                    combatSupportLostTime = 0f;
                    onSupport = true;
                }
                else
                {
                    position.y -= drop;
                }
            }
        }

        targetPosition = position;
        return true;
    }

    internal void RecordCombatGroundCommitResult(bool committed, bool onSupport)
    {
        combatOnSupport = committed && onSupport;
    }

    internal bool TrySolveCorpseGroundFitPose(Animator anim, out Vector3 fittedPosition, out Quaternion fittedRotation)
    {
        fittedPosition = host.transform.position;
        fittedRotation = host.transform.rotation;
        if (anim == null)
        {
            return false;
        }

        Vector3 normalSum = Vector3.zero;
        int count = 0;
        float lift = 0f;
        foreach (Transform bone in anim.GetComponentsInChildren<Transform>(true))
        {
            if (bone.name != "Hip" && bone.name != "Spine_2" && bone.name != "L_Foot" && bone.name != "R_Foot")
            {
                continue;
            }

            Vector3 origin = bone.position + Vector3.up * 0.35f;
            int hits = Physics.RaycastNonAlloc(origin, Vector3.down, groundHits, 0.7f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            RaycastHit support = default;
            float nearest = float.MaxValue;
            for (int i = 0; i < hits; i++)
            {
                RaycastHit hit = groundHits[i];
                if (hit.collider == null
                    || hit.distance >= nearest
                    || hit.normal.y < 0.72f
                    || NavigationCollisionCache.Enemy(hit.collider) != null
                    || NavigationCollisionCache.Player(hit.collider) != null
                    || NavigationCollisionCache.IsObstacle(hit.collider))
                {
                    continue;
                }

                support = hit;
                nearest = hit.distance;
            }

            if (support.collider != null)
            {
                count++;
                normalSum += support.normal;
                lift = Mathf.Max(lift, support.point.y - bone.position.y + 0.045f);
            }
        }

        if (count < 2)
        {
            return false;
        }

        Quaternion slope = Quaternion.RotateTowards(Quaternion.identity, Quaternion.FromToRotation(Vector3.up, normalSum.normalized), 18f);
        fittedPosition = host.transform.position + Vector3.up * Mathf.Clamp(lift, 0f, 0.16f);
        fittedRotation = slope * host.transform.rotation;
        return true;
    }

    internal bool TryResolveSupportedNavigationPosition(Vector3 samplePosition, float previousHeight, out Vector3 supportedPosition)
    {
        supportedPosition = default;
        float allowedStep = Mathf.Max(0.1f, host.maximumGroundStepUp);
        float maximumDrop = Mathf.Max(0.1f, host.maximumGroundDrop);
        bool actualStair = PlantNearHouseThreeTread(new Vector3(samplePosition.x, previousHeight, samplePosition.z));
        samplePosition.y = previousHeight + allowedStep + host.groundProbeHeight;
        CombatPerformanceCounters.physicsQueryCount++;

        int count;
        if (actualStair)
        {
            count = Physics.RaycastNonAlloc(
                samplePosition,
                Vector3.down,
                groundHits,
                allowedStep + maximumDrop + host.groundProbeHeight,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);
        }
        else
        {
            count = Physics.SphereCastNonAlloc(
                samplePosition,
                NavigationFootBottomRadius(),
                Vector3.down,
                groundHits,
                allowedStep + maximumDrop + host.groundProbeHeight,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);
        }

        float bestHeight = float.NegativeInfinity;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = groundHits[i];
            Collider other = hit.collider;
            if (other == null
                || other.transform.IsChildOf(host.transform)
                || NavigationCollisionCache.Enemy(other) != null
                || NavigationCollisionCache.Player(other) != null
                || NavigationCollisionCache.IsObstacle(other))
            {
                continue;
            }

            if (!actualStair && other.Raycast(new Ray(hit.point + Vector3.up * 0.1f, Vector3.down), out RaycastHit treadHit, 0.2f))
            {
                hit = treadHit;
            }

            if (Vector3.Angle(hit.normal, Vector3.up) > host.maximumGroundSlope)
            {
                continue;
            }

            float height = hit.point.y + host.groundOffset;
            if (height - previousHeight > allowedStep || previousHeight - height > maximumDrop || height <= bestHeight)
            {
                continue;
            }

            bestHeight = height;
            supportedPosition = new Vector3(samplePosition.x, height, samplePosition.z);
        }

        return !float.IsNegativeInfinity(bestHeight);
    }

    internal bool HasContinuousSteppedNavigationGround(Vector3 target)
    {
        Vector3 horizontalOffset = target - host.transform.position;
        horizontalOffset.y = 0f;
        float horizontalDistance = horizontalOffset.magnitude;
        if (horizontalDistance <= 0.1f)
        {
            return false;
        }

        float allowedStepUp = Mathf.Max(0.1f, ResolveAllowedPathStepUp());
        float maximumDrop = Mathf.Max(0.1f, host.maximumGroundDrop);
        float maximumSurfaceHeight = Mathf.Max(host.transform.position.y, target.y) + allowedStepUp + host.groundProbeHeight;
        int sampleCount = Mathf.Clamp(Mathf.CeilToInt(horizontalDistance / 0.12f), 2, 48);
        float previousHeight = host.transform.position.y;
        float maxSlope = Mathf.Clamp(host.maximumGroundSlope, 1f, 89f);

        for (int sampleIndex = 1; sampleIndex <= sampleCount; sampleIndex++)
        {
            Vector3 samplePosition = Vector3.Lerp(host.transform.position, target, sampleIndex / (float)sampleCount);
            samplePosition.y = maximumSurfaceHeight;
            CombatPerformanceCounters.physicsQueryCount++;
            int hitCount = Physics.RaycastNonAlloc(
                samplePosition,
                Vector3.down,
                groundHits,
                maximumSurfaceHeight - Mathf.Min(host.transform.position.y, target.y) + maximumDrop + host.groundProbeHeight,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);

            bool foundStep = false;
            float highestReachableHeight = float.NegativeInfinity;
            for (int hitIndex = 0; hitIndex < hitCount; hitIndex++)
            {
                RaycastHit hit = groundHits[hitIndex];
                Collider hitCollider = hit.collider;
                if (hitCollider == null
                    || hitCollider.transform == host.transform
                    || hitCollider.transform.IsChildOf(host.transform)
                    || NavigationCollisionCache.Enemy(hitCollider) != null
                    || NavigationCollisionCache.Player(hitCollider) != null
                    || NavigationCollisionCache.IsObstacle(hitCollider)
                    || Vector3.Angle(hit.normal, Vector3.up) > maxSlope)
                {
                    continue;
                }

                float surfaceHeight = hit.point.y + host.groundOffset;
                float heightChange = surfaceHeight - previousHeight;
                if (heightChange > allowedStepUp || heightChange < -maximumDrop || surfaceHeight <= highestReachableHeight)
                {
                    continue;
                }

                highestReachableHeight = surfaceHeight;
                foundStep = true;
            }

            if (!foundStep)
            {
                return false;
            }

            previousHeight = highestReachableHeight;
        }

        PathAgent agent = host.Agent;
        float waypointTolerance;
        if (agent != null)
        {
            waypointTolerance = agent.waypointVerticalReachedTolerance;
        }
        else
        {
            waypointTolerance = allowedStepUp;
        }

        return Mathf.Abs(previousHeight - target.y) <= Mathf.Max(allowedStepUp, waypointTolerance);
    }

    internal bool HasContinuousNavigationGround(Vector3 target)
    {
        HouseThreeRegionNavigation house = HouseThreeRegionNavigation.Current;
        if (house != null
            && house.TreadRegion(host.transform.position) == VillageTraversalRegion.SecondFloorOuterPlatform
            && house.TreadRegion(target) == VillageTraversalRegion.SecondFloorOuterPlatform)
        {
            return HasContinuousPlatformFootprint(target);
        }

        Vector3 horizontalOffset = target - host.transform.position;
        horizontalOffset.y = 0f;
        float horizontalDistance = horizontalOffset.magnitude;
        if (horizontalDistance <= 0.1f)
        {
            return true;
        }

        int sampleCount = Mathf.Max(2, Mathf.CeilToInt(horizontalDistance / 0.25f));
        PathAgent agent = host.Agent;
        float waypointTolerance;
        if (agent != null)
        {
            waypointTolerance = agent.waypointVerticalReachedTolerance;
        }
        else
        {
            waypointTolerance = host.maximumGroundStepUp;
        }

        float allowedHeightDifference = Mathf.Max(host.maximumGroundStepUp, waypointTolerance) + 0.05f;
        float supportRadius = NavigationFootBottomRadius();
        float allowedSlope = Mathf.Clamp(host.maximumGroundSlope, 1f, 89f);

        for (int i = 1; i <= sampleCount; i++)
        {
            Vector3 expected = Vector3.Lerp(host.transform.position, target, i / (float)sampleCount);
            Vector3 origin = expected + Vector3.up * 1f;
            CombatPerformanceCounters.physicsQueryCount++;
            int hitCount = Physics.SphereCastNonAlloc(
                origin,
                supportRadius,
                Vector3.down,
                groundHits,
                2.2f,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);

            bool supported = false;
            for (int hitIndex = 0; hitIndex < hitCount; hitIndex++)
            {
                RaycastHit hit = groundHits[hitIndex];
                Collider hitCollider = hit.collider;
                if (hitCollider == null
                    || hitCollider.transform == host.transform
                    || hitCollider.transform.IsChildOf(host.transform)
                    || NavigationCollisionCache.Enemy(hitCollider) != null
                    || NavigationCollisionCache.Player(hitCollider) != null
                    || NavigationCollisionCache.IsObstacle(hitCollider))
                {
                    continue;
                }

                if (Vector3.Angle(hit.normal, Vector3.up) > allowedSlope)
                {
                    continue;
                }

                if (Mathf.Abs(hit.point.y + host.groundOffset - expected.y) > allowedHeightDifference)
                {
                    continue;
                }

                supported = true;
                break;
            }

            if (!supported && DoorController.IsInsideOpenPassage(expected, 1.2f))
            {
                supported = true;
            }

            if (!supported)
            {
                return false;
            }
        }

        return true;
    }

    internal bool CanTraverseSupportedNavigationSegment(Vector3 target, bool ignoreAlly = false)
    {
        if (!TryGetMovementCapsule(out Vector3 top, out Vector3 bottom, out float radius))
        {
            return false;
        }

        Vector3 origin = host.transform.position;
        Vector3 previous = origin;
        int count = Mathf.Clamp(Mathf.CeilToInt(HorizontalDistance(origin, target) / 0.12f), 1, 64);

        for (int step = 1; step <= count; step++)
        {
            Vector3 sample = Vector3.Lerp(origin, target, step / (float)count);
            if (!TryResolveSupportedNavigationPosition(sample, previous.y, out Vector3 supported))
            {
                return false;
            }

            Vector3 offset = previous - origin;
            Vector3 segment = supported - previous;
            float distance = segment.magnitude;
            if (distance > 0.0001f)
            {
                CombatPerformanceCounters.physicsQueryCount++;
                int bodyCount = Physics.RaycastNonAlloc(
                    (top + bottom) * 0.5f + offset,
                    segment / distance,
                    movementHits,
                    distance,
                    Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore);
                for (int i = 0; i < bodyCount; i++)
                {
                    Collider other = movementHits[i].collider;
                    if (other != null
                        && !other.transform.IsChildOf(host.transform)
                        && NavigationCollisionCache.Enemy(other) == null
                        && NavigationCollisionCache.Player(other) == null)
                    {
                        return false;
                    }
                }

                CombatPerformanceCounters.physicsQueryCount++;
                int capsuleCount = Physics.CapsuleCastNonAlloc(
                    top + offset,
                    bottom + offset,
                    Mathf.Max(0.01f, radius - host.movementCollisionSkin),
                    segment / distance,
                    movementHits,
                    distance,
                    Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore);
                for (int i = 0; i < capsuleCount; i++)
                {
                    RaycastHit hit = movementHits[i];
                    if (NavigationCollisionCache.Player(hit.collider) != null
                        || (ignoreAlly && NavigationCollisionCache.Enemy(hit.collider) != null)
                        || ShouldIgnoreMovementCollider(hit.collider, hit.point)
                        || ShouldDeferCurrentIngressDoorBlocker(hit.collider)
                        || IsInvalidInitialMovementHit(hit, radius, distance, previous))
                    {
                        continue;
                    }

                    if (Vector3.Angle(hit.normal, Vector3.up) <= host.maximumGroundSlope
                        && hit.point.y <= Mathf.Max(previous.y, supported.y) + Mathf.Max(0.02f, host.movementCollisionSkin * 2f))
                    {
                        continue;
                    }

                    return false;
                }
            }

            previous = supported;
        }

        PathAgent agent = host.Agent;
        float waypointTolerance;
        if (agent != null)
        {
            waypointTolerance = agent.waypointVerticalReachedTolerance;
        }
        else
        {
            waypointTolerance = 0.35f;
        }

        return Mathf.Abs(previous.y - target.y) <= Mathf.Max(host.maximumGroundStepUp, waypointTolerance);
    }

    internal bool DetectNavigationTraversal(Vector3 target, bool ignoreAlly = false)
    {
        bool requiresSteppedGround = Mathf.Abs(target.y - host.transform.position.y) > Mathf.Max(0.1f, host.maximumGroundStepUp);
        if (requiresSteppedGround && !HasContinuousSteppedNavigationGround(target))
        {
            return false;
        }

        Vector3 offset = target - host.transform.position;
        offset.y = 0f;
        float distance = offset.magnitude;
        if (distance <= Mathf.Max(0.05f, host.movementCollisionSkin))
        {
            return true;
        }

        if (requiresSteppedGround)
        {
            return HasContinuousNavigationGround(target) && CanTraverseSupportedNavigationSegment(target, ignoreAlly);
        }

        if (!TryGetMovementCapsule(out Vector3 top, out Vector3 bottom, out float radius))
        {
            return false;
        }

        CombatPerformanceCounters.physicsQueryCount++;
        int bodyHitCount = Physics.RaycastNonAlloc(
            (top + bottom) * 0.5f,
            offset / distance,
            movementHits,
            distance,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);
        for (int i = 0; i < bodyHitCount; i++)
        {
            Collider candidate = movementHits[i].collider;
            if (candidate == null
                || candidate.transform.IsChildOf(host.transform)
                || NavigationCollisionCache.Enemy(candidate) != null
                || NavigationCollisionCache.Player(candidate) != null)
            {
                continue;
            }

            return false;
        }

        if (!HasContinuousNavigationGround(target))
        {
            return false;
        }

        if (!TryFindMovementBlocker(top, bottom, radius, offset / distance, distance, out RaycastHit blocker, ignorePlayer: true, ignoreAlly: ignoreAlly))
        {
            return true;
        }

        return blocker.point.y <= Mathf.Max(host.transform.position.y, target.y) + Mathf.Max(0.05f, host.maximumGroundStepUp)
            && CanTraverseSupportedNavigationSegment(target, ignoreAlly);
    }

    internal bool IsStandingAttackSurfaceStable()
    {
        LeonController player = host.Player;
        EnemyWindowTraversal specialTraversal = host.ArchitectureReadSpecialTraversal;
        bool traversalProtected = specialTraversal != null && specialTraversal.IsMovementProtected;
        if (player != null
            && PlantNearHouseThreeTread(host.transform.position)
            && PlantNearHouseThreeTread(player.transform.position)
            && Mathf.Abs(host.transform.position.y - player.transform.position.y) < 0.55f
            && !traversalProtected)
        {
            return true;
        }

        if (host.IsNavigationTraversalProtected)
        {
            return false;
        }

        bool onElevatedSurface = EnemyWindowTraversalRoute.IsPointOnAnyPlatformSide(host.transform.position);
        PathAgent agent = host.Agent;
        if (!onElevatedSurface
            && agent != null
            && agent.CurrentPathState == PathAgentState.Valid
            && agent.TryGetCurrentWaypoint(out Vector3 waypoint)
            && Mathf.Abs(waypoint.y - host.transform.position.y) > Mathf.Max(0.1f, agent.waypointVerticalReachedTolerance))
        {
            return false;
        }

        Vector3 origin = host.transform.position + Vector3.up * Mathf.Max(0.6f, host.groundProbeHeight);
        CombatPerformanceCounters.physicsQueryCount++;
        int hitCount = Physics.SphereCastNonAlloc(
            origin,
            NavigationFootBottomRadius(),
            Vector3.down,
            groundHits,
            Mathf.Max(1.2f, host.groundProbeHeight + host.maximumGroundDrop),
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);

        float nearestDistance = float.MaxValue;
        RaycastHit nearestHit = default;
        bool foundGround = false;

        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit hit = groundHits[i];
            if (hit.collider != null && hit.collider.Raycast(new Ray(hit.point + Vector3.up * 0.1f, Vector3.down), out RaycastHit treadHit, 0.2f))
            {
                hit = treadHit;
            }

            bool invalidCollider = hit.collider == null
                || hit.collider.transform == host.transform
                || hit.collider.transform.IsChildOf(host.transform)
                || NavigationCollisionCache.Enemy(hit.collider) != null
                || NavigationCollisionCache.Player(hit.collider) != null
                || NavigationCollisionCache.IsObstacle(hit.collider);

            bool invalidSlope = false;
            if (!invalidCollider)
            {
                float maxSlope;
                if (onElevatedSurface)
                {
                    maxSlope = Mathf.Max(host.stableAttackSurfaceSlope, host.maximumGroundSlope);
                }
                else
                {
                    maxSlope = host.stableAttackSurfaceSlope;
                }

                invalidSlope = Vector3.Angle(hit.normal, Vector3.up) > Mathf.Clamp(maxSlope, 1f, 89f);
            }

            if (invalidCollider || invalidSlope || origin.y - hit.point.y >= nearestDistance)
            {
                continue;
            }

            nearestDistance = origin.y - hit.point.y;
            nearestHit = hit;
            foundGround = true;
        }

        return foundGround && Mathf.Abs(nearestHit.point.y + host.groundOffset - host.transform.position.y) <= Mathf.Max(0.1f, host.maximumGroundDrop);
    }

    internal bool HasAttackRecoveryGroundSupport()
    {
        float supportRadius = NavigationFootBottomRadius();
        float probeHeight = Mathf.Max(0.6f, host.groundProbeHeight);
        CombatPerformanceCounters.physicsQueryCount++;
        int hitCount = Physics.SphereCastNonAlloc(
            host.transform.position + Vector3.up * probeHeight,
            supportRadius,
            Vector3.down,
            groundHits,
            probeHeight + Mathf.Max(0.1f, host.maximumGroundDrop),
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);

        float maxSlope = Mathf.Clamp(host.maximumGroundSlope, 1f, 89f);
        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit hit = groundHits[i];
            Collider candidate = hit.collider;
            if (candidate == null
                || NavigationCollisionCache.Enemy(candidate) != null
                || NavigationCollisionCache.Player(candidate) != null
                || NavigationCollisionCache.IsObstacle(candidate))
            {
                continue;
            }

            if (candidate.Raycast(new Ray(hit.point + Vector3.up * 0.1f, Vector3.down), out RaycastHit surfaceHit, 0.2f))
            {
                hit = surfaceHit;
            }

            if (Vector3.Angle(hit.normal, Vector3.up) > maxSlope)
            {
                continue;
            }

            float heightChange = hit.point.y + host.groundOffset - host.transform.position.y;
            if (heightChange <= Mathf.Max(0.05f, host.maximumGroundStepUp)
                && heightChange >= -Mathf.Max(0.05f, host.maximumGroundDrop))
            {
                return true;
            }
        }

        return false;
    }

    internal Vector3 ConstrainSupportedEnemyMotion(Vector3 destination)
    {
        Vector3 origin = host.transform.position;
        Vector3 planar = Vector3.ProjectOnPlane(destination - origin, Vector3.up);
        if (planar.sqrMagnitude < 0.000001f
            || host.IsDead
            || host.IsQTEControlled
            || host.IsNavigationTraversalProtected
            || host.OwnsImpactGroundMotion
            || host.MovementColliderForSolver == null)
        {
            return destination;
        }

        return ConstrainFootprintPath(origin, destination, planar);
    }

    internal bool HasPhysicalEnemySupport()
    {
        Vector3 position = host.transform.position;
        return TryReadSupportedFootprint(position, position.y, host.maximumGroundStepUp, host.maximumGroundDrop, out _);
    }

    internal bool TryProbeAdjacentWallContact(Vector3 travelDirection, float probeDistance, out VillagerController.NativeWallContactInfo wallContact)
    {
        wallContact = default;
        Vector3 horizontalDir = Vector3.ProjectOnPlane(travelDirection, Vector3.up);
        if (horizontalDir.sqrMagnitude <= 0.0001f)
        {
            return false;
        }

        horizontalDir.Normalize();
        if (!TryGetMovementCapsule(out Vector3 top, out Vector3 bottom, out float radius, host.IsDead))
        {
            return false;
        }

        const float backoff = 0.08f;
        float castRadius = Mathf.Max(0.05f, radius - 0.02f);
        float castDistance = Mathf.Max(0.02f, probeDistance) + backoff;
        Vector3 startOffset = -horizontalDir * backoff;
        CombatPerformanceCounters.physicsQueryCount++;
        int hitCount = Physics.CapsuleCastNonAlloc(
            top + startOffset,
            bottom + startOffset,
            castRadius,
            horizontalDir,
            movementHits,
            castDistance,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);

        float nearestDistance = float.MaxValue;
        bool found = false;
        for (int index = 0; index < hitCount; index++)
        {
            RaycastHit hit = movementHits[index];
            if (!IsQualifiedWallImpactCollider(hit, horizontalDir, out Vector3 horizontalNormal))
            {
                continue;
            }

            if (hit.distance < nearestDistance)
            {
                nearestDistance = hit.distance;
                wallContact = new VillagerController.NativeWallContactInfo
                {
                    hitWall = true,
                    wallNormal = horizontalNormal,
                    contactPoint = hit.point,
                    collider = hit.collider
                };
                found = true;
            }
        }

        return found;
    }

    internal bool IsQualifiedWallImpactCollider(RaycastHit hit, Vector3 moveDirection, out Vector3 horizontalNormal)
    {
        horizontalNormal = Vector3.zero;
        Collider collider = hit.collider;
        if (collider == null || collider.transform == host.transform || collider.transform.IsChildOf(host.transform))
        {
            return false;
        }

        if (NavigationCollisionCache.Enemy(collider) != null
            || NavigationCollisionCache.Player(collider) != null
            || collider.GetComponentInParent<BurningBarnCow>() != null)
        {
            return false;
        }

        if (ShouldIgnoreMovementCollider(collider, hit.point, true))
        {
            return false;
        }

        if (Mathf.Abs(hit.normal.y) > 0.35f)
        {
            return false;
        }

        Vector3 candidateNormal = hit.normal;
        candidateNormal.y = 0f;
        if (candidateNormal.sqrMagnitude <= 0.0001f)
        {
            return false;
        }

        candidateNormal.Normalize();
        Vector3 horizontalMove = moveDirection;
        horizontalMove.y = 0f;
        if (horizontalMove.sqrMagnitude <= 0.0001f)
        {
            return false;
        }

        horizontalMove.Normalize();
        if (Vector3.Dot(horizontalMove, -candidateNormal) < 0.45f)
        {
            return false;
        }

        float rootY = host.transform.position.y;
        float requiredTopY = rootY + WallImpactMinHeightAboveRoot;
        if (collider.bounds.max.y < requiredTopY)
        {
            return false;
        }

        Vector3 intoWall = -candidateNormal;
        float traceDistance = Mathf.Max(0.45f, ResolveMovementHazardRadius() + 0.40f);
        if (!HasVerticalWallSurfaceAtHeight(rootY + WallImpactChestHeightOffset, hit.point, intoWall, traceDistance, requiredTopY)
            && !HasVerticalWallSurfaceAtHeight(rootY + WallImpactUpperChestHeightOffset, hit.point, intoWall, traceDistance, requiredTopY))
        {
            return false;
        }

        horizontalNormal = candidateNormal;
        return true;
    }

    internal bool TryRecordWallContact(RaycastHit hit, Vector3 moveDirection)
    {
        if (!IsQualifiedWallImpactCollider(hit, moveDirection, out Vector3 horizontalNormal))
        {
            return false;
        }

        if (!lastWallContact.hitWall)
        {
            lastWallContact = new VillagerController.NativeWallContactInfo
            {
                hitWall = true,
                wallNormal = horizontalNormal,
                contactPoint = hit.point,
                collider = hit.collider
            };
        }

        return true;
    }

    private bool HasVerticalWallSurfaceAtHeight(float sampleY, Vector3 hitPoint, Vector3 intoWall, float fallbackDistance, float requiredTopY)
    {
        Vector3 origin = new Vector3(host.transform.position.x, sampleY, host.transform.position.z);
        Vector3 hitHorizontal = new Vector3(hitPoint.x, sampleY, hitPoint.z);
        Vector3 toHit = hitHorizontal - origin;
        float rayDistance = fallbackDistance;
        Vector3 rayDirection = intoWall;
        if (toHit.sqrMagnitude > 0.0025f)
        {
            float distanceToHit = toHit.magnitude;
            rayDirection = toHit / distanceToHit;
            rayDistance = Mathf.Max(fallbackDistance, distanceToHit + 0.30f);
        }

        CombatPerformanceCounters.physicsQueryCount++;
        int count = Physics.RaycastNonAlloc(
            origin,
            rayDirection,
            wallValidationHits,
            rayDistance,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);

        float nearestDistance = float.MaxValue;
        bool foundValidWall = false;
        for (int index = 0; index < count; index++)
        {
            RaycastHit torsoHit = wallValidationHits[index];
            Collider candidate = torsoHit.collider;
            if (candidate == null || candidate.transform == host.transform || candidate.transform.IsChildOf(host.transform))
            {
                continue;
            }

            if (NavigationCollisionCache.Enemy(candidate) != null
                || NavigationCollisionCache.Player(candidate) != null
                || candidate.GetComponentInParent<BurningBarnCow>() != null)
            {
                continue;
            }

            if (ShouldIgnoreMovementCollider(candidate, torsoHit.point, true))
            {
                continue;
            }

            if (torsoHit.distance < nearestDistance)
            {
                nearestDistance = torsoHit.distance;
                if (Mathf.Abs(torsoHit.normal.y) > 0.30f || candidate.bounds.max.y < requiredTopY)
                {
                    foundValidWall = false;
                }
                else
                {
                    Vector3 torsoNormal = torsoHit.normal;
                    torsoNormal.y = 0f;
                    if (torsoNormal.sqrMagnitude > 0.0001f)
                    {
                        torsoNormal.Normalize();
                        foundValidWall = Vector3.Dot(intoWall, -torsoNormal) >= 0.50f;
                    }
                    else
                    {
                        foundValidWall = false;
                    }
                }
            }
        }

        return foundValidWall;
    }

    private Vector3 ConstrainFootprintPath(Vector3 origin, Vector3 destination, Vector3 planar)
    {
        const float sampleSpacing = 0.075f;
        int samples = Mathf.Max(1, Mathf.CeilToInt(planar.magnitude / sampleSpacing));
        float supportHeight = origin.y;
        Vector3 supported = origin;
        Vector3 preferredDirection = planar.normalized;
        for (int sample = 1; sample <= samples; sample++)
        {
            Vector3 point = origin + planar * (sample / (float)samples);
            if (!TryReadSupportedFootprint(point, supportHeight, host.maximumGroundStepUp, host.maximumGroundDrop, out float height, preferredDirection))
            {
                if (DoorController.IsInsideOpenPassage(point, 0.20f)
                    || (PlantNearHouseThreeTread(point) && TryResolveSupportedNavigationPosition(point, supportHeight, out _)))
                {
                    supported = point;
                    continue;
                }

                return supported;
            }

            supportHeight = height;
            supported = point;
        }

        return destination;
    }

    private bool HasContinuousPlatformFootprint(Vector3 destination)
    {
        Vector3 origin = host.transform.position;
        Vector3 planar = Vector3.ProjectOnPlane(destination - origin, Vector3.up);
        return ConstrainFootprintPath(origin, destination, planar).Equals(destination);
    }

    private bool TryReadSupportedFootprint(Vector3 point, float height, float rise, float drop, out float support, Vector3 preferredAxis = default)
    {
        HouseThreeRegionNavigation navigation = HouseThreeRegionNavigation.Current;
        Vector3 regionProbe = new Vector3(point.x, height, point.z);
        bool onSecondFloorOuterPlatform = navigation != null
            && navigation.TreadRegion(regionProbe) == VillageTraversalRegion.SecondFloorOuterPlatform;
        float effectiveRise = rise;
        if (onSecondFloorOuterPlatform && effectiveRise < 0.22f)
        {
            effectiveRise = 0.22f;
        }

        bool centerHit = TryReadPhysicalGround(point, height, effectiveRise, drop, out float centerHeight);
        support = centerHeight;
        if (centerHit && centerHeight >= height - 0.12f)
        {
            return true;
        }

        if (!onSecondFloorOuterPlatform)
        {
            return centerHit;
        }

        point.y = height;
        float seamHeight = 0f;
        bool foundSeam = false;
        Vector3 planarPreferred = Vector3.ProjectOnPlane(preferredAxis, Vector3.up);
        if (planarPreferred.sqrMagnitude > 0.0001f)
        {
            foundSeam = TryReadSupportedSeam(navigation, point, planarPreferred.normalized, height, out seamHeight);
        }

        if (!foundSeam)
        {
            foundSeam = TryReadSupportedSeam(navigation, point, Vector3.right, height, out seamHeight)
                || TryReadSupportedSeam(navigation, point, Vector3.forward, height, out seamHeight)
                || TryReadSupportedSeam(navigation, point, DiagonalSeamAxisA, height, out seamHeight)
                || TryReadSupportedSeam(navigation, point, DiagonalSeamAxisB, height, out seamHeight);
        }

        if (foundSeam
            && seamHeight >= height - drop
            && seamHeight <= height + effectiveRise
            && (!centerHit || seamHeight > centerHeight))
        {
            support = seamHeight;
            return true;
        }

        return centerHit;
    }

    private bool TryReadSupportedSeam(HouseThreeRegionNavigation navigation, Vector3 point, Vector3 axis, float height, out float support)
    {
        support = height;
        float span = 0.24f;
        CapsuleCollider movementCollider = host.MovementColliderForSolver;
        if (movementCollider != null)
        {
            float scale = Mathf.Max(Mathf.Abs(host.transform.lossyScale.x), Mathf.Abs(host.transform.lossyScale.z));
            span = Mathf.Clamp(movementCollider.radius * scale * 2f, 0.24f, 0.55f);
        }

        const float maximumSeamRise = 0.22f;
        const int sampleCount = 12;
        Vector3 step = axis * (span / sampleCount);
        float beforeHeight = height;
        float afterHeight = height;
        int before = 0;
        int after = 0;
        for (int sample = 1; sample < sampleCount; sample++)
        {
            Vector3 beforePoint = point - step * sample;
            if (before == 0 && TryReadPhysicalGround(beforePoint, height, maximumSeamRise, maximumSeamRise, out beforeHeight))
            {
                beforePoint.y = beforeHeight;
                if (navigation.TreadRegion(beforePoint) == VillageTraversalRegion.SecondFloorOuterPlatform)
                {
                    before = sample;
                }
            }

            Vector3 afterPoint = point + step * sample;
            if (after == 0 && TryReadPhysicalGround(afterPoint, height, maximumSeamRise, maximumSeamRise, out afterHeight))
            {
                afterPoint.y = afterHeight;
                if (navigation.TreadRegion(afterPoint) == VillageTraversalRegion.SecondFloorOuterPlatform)
                {
                    after = sample;
                }
            }

            if (before != 0 && after != 0)
            {
                if (before + after > sampleCount || Mathf.Abs(beforeHeight - afterHeight) > maximumSeamRise)
                {
                    return false;
                }

                support = Mathf.Lerp(beforeHeight, afterHeight, before / (float)(before + after));
                return true;
            }
        }

        return false;
    }

    private bool TryReadPhysicalGround(Vector3 position, float referenceY, float rise, float drop, out float groundY)
    {
        groundY = referenceY;
        const float clearance = 0.025f;
        position.y = referenceY - host.groundOffset + rise + clearance;
        CombatPerformanceCounters.physicsQueryCount++;
        int count = Physics.RaycastNonAlloc(
            position,
            Vector3.down,
            groundHits,
            rise + drop + clearance,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);

        float minimumNormal = Mathf.Cos(Mathf.Clamp(host.maximumGroundSlope, 1f, 89f) * Mathf.Deg2Rad);
        float bestY = float.NegativeInfinity;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = groundHits[i];
            Collider other = hit.collider;
            if (other == null
                || other.transform == host.transform
                || other.transform.IsChildOf(host.transform)
                || hit.normal.y < minimumNormal
                || NavigationCollisionCache.Enemy(other) != null
                || NavigationCollisionCache.Player(other) != null
                || NavigationCollisionCache.IsObstacle(other)
                || IgnoreWindowImpactCollider(other))
            {
                continue;
            }

            float height = hit.point.y + host.groundOffset;
            if (height <= referenceY + rise && height > bestY)
            {
                bestY = height;
            }
        }

        if (float.IsNegativeInfinity(bestY))
        {
            return false;
        }

        groundY = bestY;
        return true;
    }

    private static float StabilizeGroundHeight(float currentY, float targetY)
    {
        if (Mathf.Abs(currentY - targetY) <= 0.012f)
        {
            return currentY;
        }

        return Mathf.MoveTowards(currentY, targetY, 3.5f * Time.deltaTime);
    }

    private static float HorizontalDistance(Vector3 a, Vector3 b)
    {
        a.y = 0f;
        b.y = 0f;
        return Vector3.Distance(a, b);
    }
}
