using System;
using UnityEngine;

/// <summary>
/// 人群绕行更新结束原因。
/// </summary>
internal enum CrowdBypassEndReason
{
    None = 0,
    StillActive = 1,
    Arrived = 2,
    Interrupted = 3,
    PlayerMoved = 4,
    Expired = 5
}

/// <summary>
/// 阻塞运动采样后需要宿主执行的恢复动作。
/// </summary>
internal enum BlockedMovementRecoveryAction
{
    None = 0,
    Cleared = 1,
    TryCrowdBypass = 2,
    RegisterHazardOrRepath = 3
}

/// <summary>
/// 局部避让转向参数快照。
/// </summary>
internal readonly struct LocalAvoidanceSettings
{
    internal readonly float AvoidanceRadius;
    internal readonly float SideHoldDuration;
    internal readonly float SideBias;
    internal readonly float AvoidanceStrength;
    internal readonly float MaximumWeight;
    internal readonly float TurnRate;
    internal readonly float MaximumAngle;
    internal readonly float MinimumForwardAlignment;

    internal LocalAvoidanceSettings(
        float avoidanceRadius,
        float sideHoldDuration,
        float sideBias,
        float avoidanceStrength,
        float maximumWeight,
        float turnRate,
        float maximumAngle,
        float minimumForwardAlignment)
    {
        AvoidanceRadius = avoidanceRadius;
        SideHoldDuration = sideHoldDuration;
        SideBias = sideBias;
        AvoidanceStrength = avoidanceStrength;
        MaximumWeight = maximumWeight;
        TurnRate = turnRate;
        MaximumAngle = maximumAngle;
        MinimumForwardAlignment = minimumForwardAlignment;
    }
}

/// <summary>
/// 村民局部避让、人群绕行目标与移动阻塞状态模块。
/// 独占人群绕行目标/有效期/冷却、局部避让方向与侧向保持、移动阻塞时长与阻挡者引用；
/// 仅输出方向/位移约束与恢复决策，不直接提交根位姿或修改寻路状态。
/// </summary>
internal sealed class VillagerLocalAvoidanceModule
{
    private bool crowdBypassActive;
    private Vector3 crowdBypassDestination;
    private Vector3 crowdBypassPlayerAnchor;
    private float crowdBypassExpiresAt;
    private float nextCrowdBypassTime;

    private Vector3 lastStableAvoidanceDirection;
    private int localAvoidanceSideSign;
    private int localAvoidancePartnerId;
    private float localAvoidanceSideHoldUntil;

    private VillagerController lastMovementBlockerEnemy;
    private float movementBlockedDuration;
    private float nextBlockedRepathTime;

    internal Vector3 CrowdBypassDestination
    {
        get { return crowdBypassDestination; }
    }

    internal Vector3 LastStableAvoidanceDirection
    {
        get { return lastStableAvoidanceDirection; }
    }

    internal VillagerController LastMovementBlockerEnemy
    {
        get { return lastMovementBlockerEnemy; }
    }

    internal float MovementBlockedDuration
    {
        get { return movementBlockedDuration; }
    }

    internal bool IsCrowdBypassing(float currentTime)
    {
        return crowdBypassActive && currentTime < crowdBypassExpiresAt;
    }

    internal bool CanAttemptCrowdBypass(float currentTime)
    {
        return !IsCrowdBypassing(currentTime) && currentTime >= nextCrowdBypassTime;
    }

    internal void MarkCrowdBypassAttemptCooldown(float currentTime, float cooldownSeconds)
    {
        nextCrowdBypassTime = currentTime + cooldownSeconds;
    }

    internal void BeginTemporaryAvoidance(Vector3 target, Vector3 playerAnchor, float expiresAt)
    {
        crowdBypassActive = true;
        crowdBypassDestination = target;
        crowdBypassPlayerAnchor = playerAnchor;
        crowdBypassExpiresAt = expiresAt;
        lastStableAvoidanceDirection = Vector3.zero;
    }

    internal CrowdBypassEndReason EvaluateBypassUpdate(
        Vector3 currentPosition,
        bool interrupted,
        bool hasPlayer,
        Vector3 currentPlayerPosition,
        float currentTime)
    {
        if (!crowdBypassActive)
        {
            return CrowdBypassEndReason.None;
        }

        Vector3 horizontalDelta = currentPosition - crowdBypassDestination;
        horizontalDelta.y = 0f;
        bool arrived = horizontalDelta.magnitude < 0.3f;

        bool playerMoved = true;
        if (hasPlayer)
        {
            Vector3 playerDelta = currentPlayerPosition - crowdBypassPlayerAnchor;
            float verticalDelta = Mathf.Abs(playerDelta.y);
            playerDelta.y = 0f;
            playerMoved = playerDelta.magnitude > 1.2f || verticalDelta > 0.4f;
        }

        if (!arrived && !interrupted && !playerMoved && currentTime < crowdBypassExpiresAt)
        {
            return CrowdBypassEndReason.StillActive;
        }

        crowdBypassActive = false;
        if (arrived)
        {
            return CrowdBypassEndReason.Arrived;
        }

        if (interrupted)
        {
            return CrowdBypassEndReason.Interrupted;
        }

        if (playerMoved)
        {
            return CrowdBypassEndReason.PlayerMoved;
        }

        return CrowdBypassEndReason.Expired;
    }

    internal void SetDirectBottleneckDirection(Vector3 displacement)
    {
        lastStableAvoidanceDirection = displacement.normalized;
    }

    internal void ClearDirectionAndSideState()
    {
        lastStableAvoidanceDirection = Vector3.zero;
        localAvoidanceSideSign = 0;
        localAvoidancePartnerId = 0;
        localAvoidanceSideHoldUntil = 0f;
    }

    internal Vector3 ComputeAvoidanceDisplacement(
        Vector3 displacement,
        Vector3 selfPosition,
        int selfInstanceId,
        VillagerController dominantNeighbor,
        float dominantWeight,
        bool shouldAttemptBypassOnStalledNeighbor,
        float deltaTime,
        float currentTime,
        in LocalAvoidanceSettings settings,
        out VillagerController bypassCandidate)
    {
        bypassCandidate = null;
        Vector3 direction = displacement.normalized;
        if (dominantNeighbor == null)
        {
            if (currentTime >= localAvoidanceSideHoldUntil)
            {
                localAvoidanceSideSign = 0;
                localAvoidancePartnerId = 0;
            }

            return StabilizeDirection(direction, displacement.magnitude, deltaTime, settings, default);
        }

        if (shouldAttemptBypassOnStalledNeighbor)
        {
            bypassCandidate = dominantNeighbor;
        }

        Vector3 side = Vector3.Cross(Vector3.up, direction).normalized;
        int dominantId = dominantNeighbor.GetInstanceID();
        if (localAvoidanceSideSign == 0)
        {
            float neighborSide = Vector3.Dot(selfPosition - dominantNeighbor.transform.position, side);
            if (Mathf.Abs(neighborSide) > 0.05f)
            {
                if (neighborSide > 0f)
                {
                    localAvoidanceSideSign = 1;
                }
                else
                {
                    localAvoidanceSideSign = -1;
                }
            }
            else
            {
                if ((((selfInstanceId >> 2) ^ (selfInstanceId >> 5)) & 1) == 0)
                {
                    localAvoidanceSideSign = 1;
                }
                else
                {
                    localAvoidanceSideSign = -1;
                }
            }

            localAvoidanceSideHoldUntil = currentTime + Mathf.Max(1.25f, settings.SideHoldDuration);
        }

        localAvoidancePartnerId = dominantId;
        Vector3 steering = side * localAvoidanceSideSign * Mathf.Max(0.05f, settings.SideBias + dominantWeight * settings.AvoidanceStrength);
        steering.y = 0f;
        if (steering.sqrMagnitude <= 0.0001f)
        {
            return displacement;
        }

        float clampedMaximumWeight = Mathf.Clamp(settings.MaximumWeight, 0f, 0.22f);
        float avoidanceWeight = Mathf.Min(clampedMaximumWeight, steering.magnitude * clampedMaximumWeight);
        Vector3 avoidedDirection = Vector3.Lerp(direction, steering.normalized, avoidanceWeight).normalized;
        avoidedDirection = Vector3.RotateTowards(direction, avoidedDirection, Mathf.Deg2Rad * settings.MaximumAngle, 0f);
        return StabilizeDirection(avoidedDirection, displacement.magnitude, deltaTime, settings, direction);
    }

    internal Vector3 StabilizeDirection(
        Vector3 desired,
        float distance,
        float deltaTime,
        in LocalAvoidanceSettings settings,
        Vector3 forwardConstraint)
    {
        desired.y = 0f;
        if (desired.sqrMagnitude <= 0.0001f)
        {
            return Vector3.zero;
        }

        desired.Normalize();
        if (lastStableAvoidanceDirection.sqrMagnitude <= 0.0001f)
        {
            lastStableAvoidanceDirection = desired;
        }

        float maximumRadians = Mathf.Deg2Rad * Mathf.Min(180f, Mathf.Max(1f, settings.TurnRate)) * deltaTime;
        lastStableAvoidanceDirection = Vector3.RotateTowards(lastStableAvoidanceDirection, desired, maximumRadians, 0f);
        forwardConstraint.y = 0f;
        if (forwardConstraint.sqrMagnitude > 0.0001f)
        {
            forwardConstraint.Normalize();
            if (Vector3.Dot(lastStableAvoidanceDirection, forwardConstraint) < settings.MinimumForwardAlignment)
            {
                lastStableAvoidanceDirection = forwardConstraint;
            }
        }

        lastStableAvoidanceDirection.Normalize();
        return lastStableAvoidanceDirection * distance;
    }

    internal BlockedMovementRecoveryAction EvaluateBlockedMovement(
        bool progressedEnough,
        VillagerController resolvedBlockerEnemy,
        float deltaTime,
        float currentTime,
        float blockedRepathDelay,
        float blockedRepathInterval)
    {
        if (progressedEnough)
        {
            ResetBlockedMovement();
            return BlockedMovementRecoveryAction.Cleared;
        }

        lastMovementBlockerEnemy = resolvedBlockerEnemy;
        movementBlockedDuration = movementBlockedDuration + deltaTime;
        if (movementBlockedDuration < blockedRepathDelay || currentTime < nextBlockedRepathTime)
        {
            return BlockedMovementRecoveryAction.None;
        }

        nextBlockedRepathTime = currentTime + blockedRepathInterval;
        if (lastMovementBlockerEnemy != null)
        {
            return BlockedMovementRecoveryAction.TryCrowdBypass;
        }

        return BlockedMovementRecoveryAction.RegisterHazardOrRepath;
    }

    internal void ResetBlockedMovement()
    {
        lastMovementBlockerEnemy = null;
        movementBlockedDuration = 0f;
    }

    internal void ResetForPool()
    {
        crowdBypassActive = false;
        crowdBypassDestination = Vector3.zero;
        crowdBypassPlayerAnchor = Vector3.zero;
        crowdBypassExpiresAt = 0f;
        nextCrowdBypassTime = 0f;
        ClearDirectionAndSideState();
        ResetBlockedMovement();
        nextBlockedRepathTime = 0f;
    }
}
