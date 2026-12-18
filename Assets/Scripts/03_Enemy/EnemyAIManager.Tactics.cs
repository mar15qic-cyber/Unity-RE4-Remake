using System.Collections.Generic;
using GameArchitecture;
using UnityEngine;

public partial class EnemyAIManager
{
    internal enum TacticalMovement
    {
        Approach,
        Flank,
        Circle,
        Yield,
        Blocked,
        InterceptLeft,
        InterceptRight
    }

    private sealed class EnemyTactics
    {
        public bool released;
        public float routeUntil;
        public Vector3 routeAnchor;
        public Vector3 routeTarget;
        public bool openApproach;
        public int lane;
        public float noticedAt = -1f;
        public float nextCooperation;
        public float flankUntil;
        public float failedCooperationUntil;
        public float waitingSince;
        public float nextAttackCandidateTime;
        public float nextRouteCheck;
        public float yieldUntil;
        public float failedUntil;
        public float nextOrbitReversal;
        public Vector3 failedTarget;
        public Vector3 retreatPoint;
        public Vector3 progressPosition;
        public float progressAt;
        public int orbitDirection = 1;
        public bool flankCompleted;
        public bool hasRetreatPoint;
        public TacticalMovement movement;
    }

    private const float EngagementBatchInterval = 0.6f;
    private const float MinimumAttackStartInterval = 0.8f;
    private const float ObstructedRetryInterval = 0.4f;
    private const float FailedTargetCooldown = 1f;
    private const float YieldDuration = 0.45f;

    private readonly Dictionary<VillagerController, EnemyTactics> tactics = new();
    private readonly List<VillagerController> invalidDirectPressureEnemies = new();
    private float nextEngagementBatch;
    private bool releasedFirstEngagement;

    private void ResetTacticalCombat()
    {
        rangedOwners.Clear();
        nextRangedAt = 0f;
        pressureSelectionPool.Clear();
        nextEngagementBatch = Time.time;
        releasedFirstEngagement = false;
        activeVillageInvestigator = null;
        ResetEscapeInterception();
        EnsureAttackReservation().Reset();
        nextQTEPriorityAllowedTime = 0f;
        nextFrontGrabAllowedTime = 0f;
        nextLegBiteAllowedTime = 0f;
        nextChainsawExecutionAllowedTime = 0f;
        qteReservedEnemy = null;
        ClearPendingQTERequest();
        directPressureEnemies.Clear();
        combatSlots.Clear();
        pursuitTargets.Clear();

        foreach (var enemy in enemies)
        {
            if (enemy != null)
            {
                tactics[enemy] = new EnemyTactics();
            }
        }
    }

    internal bool CanEngage(VillagerController enemy)
    {
        return IsCombatUnlocked && enemy != null && tactics.TryGetValue(enemy, out var state) && state.released;
    }

    internal void ReleaseEngagementOnHit(VillagerController enemy)
    {
        if (!IsCombatUnlocked || !IsEnemyUsable(enemy) || !tactics.TryGetValue(enemy, out var state) || state.released)
        {
            return;
        }

        state.released = true;
        state.waitingSince = Time.time;
        SynchronizePursuitRegionVersion(enemy);
    }

    private void ReleaseQueuedEngagements(int limit)
    {
        if (!IsCombatUnlocked || PlayerTarget == null || Time.time + 0.001f < nextEngagementBatch)
        {
            return;
        }

        Vector3 playerPosition = PlayerTarget.transform.position;
        if (!releasedFirstEngagement)
        {
            limit = 1;
        }

        for (int released = 0; released < limit; released++)
        {
            VillagerController nearest = null;
            float nearestDistance = float.PositiveInfinity;
            foreach (var enemy in enemies)
            {
                if (!IsEnemyUsable(enemy) || !enemy.IsRuntimeInitialized || enemy.IsQTEControlled ||
                    !tactics.TryGetValue(enemy, out var state) || state.released)
                {
                    continue;
                }

                float distance = (enemy.transform.position - playerPosition).sqrMagnitude;
                if (distance < nearestDistance)
                {
                    nearest = enemy;
                    nearestDistance = distance;
                }
            }

            if (nearest == null)
            {
                return;
            }

            nextEngagementBatch = Time.time + EngagementBatchInterval;
            releasedFirstEngagement = true;
            ReleaseEngagementOnHit(nearest);
            nearest.ReceiveVillagePursuitOrder(playerPosition);
        }
    }

    internal bool ShouldFollowPlayerDirectly(VillagerController enemy)
    {
        return directPressureEnemies.Contains(enemy) || ShouldPressAtCloseRange(enemy);
    }

    private void SelectAttackApproach()
    {
        SelectRearPursuer();
        UpdateOpenApproaches();
        SelectAttackCandidate();
    }

    [Header("平地追击与模式倾向")]
    [Range(.5f, 2f)] public float mercenaryPressure = 1.15f;
    [Range(.5f, 2f)] public float mercenarySpread = .85f;
    [Range(.5f, 2f)] public float mercenaryCooperation = .7f;
    [Range(.5f, 2f)] public float mercenaryIntercept = .75f;
    [Range(.5f, 2f)] public float mercenaryDensity = 1.15f;

    private void UpdateOpenApproaches()
    {
        var player = PlayerTarget;
        if (player == null || !IsCombatUnlocked)
        {
            return;
        }
        Vector3 anchor = player.transform.position;
        bool flanking = false;
        foreach (var actor in pressureSelectionPool)
        {
            if (tactics[actor].flankUntil > Time.time)
            {
                flanking = true;
                break;
            }
        }
        foreach (var actor in pressureSelectionPool)
        {
            var state = tactics[actor];
            bool exposed = player.currentState == LeonState.Reloading || player.currentState == LeonState.Traversing;
            if (!exposed || actor.perceptionModule == null || !actor.perceptionModule.ReadPlayerVisible)
            {
                state.noticedAt = -1f;
            }
            else if (state.noticedAt < 0f)
            {
                state.noticedAt = Time.time + .18f + .06f * (actor.GetInstanceID() & 3);
            }
            if (Time.time < state.routeUntil && HorizontalDistance(anchor, state.routeAnchor) < .85f)
            {
                continue;
            }
            state.routeUntil = Time.time + .27f;
            state.routeAnchor = anchor;
            state.openApproach = false;
            if (directPressureEnemies.Contains(actor) || actor.CanRunRangedTask() ||
                actor.NeedsCombatTraversal() || actor.IsNavigationTraversalProtected)
            {
                continue;
            }
            Vector3 origin = actor.transform.position;
            var region = HouseThreeRegionNavigation.Current;
            if (Mathf.Abs(origin.y - anchor.y) > .55f || (region != null &&
                (region.IsOnSecondFloorOuterPlatform(origin) || region.IsOnSecondFloorOuterPlatform(anchor))))
            {
                continue;
            }
            Vector3 forward = Vector3.ProjectOnPlane(anchor - origin, Vector3.up);
            float distance = forward.magnitude;
            var graph = AstarPath.active;
            if (distance < .1f || distance > 16f || graph == null || graph.Linecast(origin, anchor))
            {
                continue;
            }
            state.openApproach = true;
            state.movement = TacticalMovement.Approach;
            state.routeTarget = anchor;
            combatSlots.Remove(actor);
            forward.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, forward);
            int left = 0;
            int right = 0;
            int ahead = 0;
            float spread = 1f;
            float density = 1f;
            float pressure = 1f;
            float cooperation = 1f;
            if (actor.IsMercenarySpawn)
            {
                spread = mercenarySpread;
                density = mercenaryDensity;
                pressure = mercenaryPressure;
                cooperation = mercenaryCooperation;
            }
            foreach (var other in pressureSelectionPool)
            {
                if (other == actor)
                {
                    continue;
                }
                Vector3 delta = other.transform.position - origin;
                float along = Vector3.Dot(delta, forward);
                float lateral = Vector3.Dot(delta, side);
                if (along < -.25f || along >= distance || Mathf.Abs(delta.y) > .7f || Mathf.Abs(lateral) > 3.8f)
                {
                    continue;
                }
                if (along > .2f && Mathf.Abs(lateral) < 1.4f / density)
                {
                    ahead++;
                }
                if (lateral < 0f)
                {
                    left++;
                }
                else
                {
                    right++;
                }
            }
            if (state.lane == 0 || Mathf.Abs(left - right) >= 3)
            {
                state.lane = 1;
                if (left < right || (left == right && (actor.GetInstanceID() & 2) == 0))
                {
                    state.lane = -1;
                }
            }
            bool opening = state.noticedAt >= 0f && Time.time >= state.noticedAt;
            if (!flanking && !actor.BlocksUnarmedGrab && distance > 2f && distance < 5f &&
                Time.time >= state.nextCooperation && Time.time >= nextFrontGrabAllowedTime &&
                FindRearPartner(actor, player) != null)
            {
                state.nextCooperation = Time.time + 5f;
                if (UnityEngine.Random.value < .35f * cooperation)
                {
                    state.flankUntil = Time.time + 2.8f;
                    flanking = true;
                }
            }
            Vector3 goal;
            if (Time.time < state.flankUntil && !actor.BlocksUnarmedGrab)
            {
                Vector3 rear = -player.transform.forward;
                float step = Mathf.Min(.85f, 1.7f / distance);
                Vector3 radial = Vector3.RotateTowards(-forward, rear, step, 0f);
                goal = anchor + radial * Mathf.Clamp(distance - .7f, 1.15f, 2.1f);
                if (Vector3.Dot(-forward, rear) > .72f)
                {
                    state.flankUntil = 0f;
                    continue;
                }
            }
            else
            {
                float cutIn = (2.25f + .1f * (actor.GetInstanceID() & 3)) * pressure;
                if (distance <= cutIn || ahead == 0 || (opening && ahead < 2))
                {
                    continue;
                }
                float width = Mathf.Clamp(distance * .38f, 1.15f, 2.7f) * spread;
                goal = origin + forward * Mathf.Min(3.8f, distance * .65f) + side * (state.lane * width);
            }
            var start = graph.GetNearest(origin, Pathfinding.NearestNodeConstraint.Walkable);
            if (start.node != null && TryProjectEscapePoint(graph, start.node.Area, goal, out var point) &&
                HorizontalDistance(point, goal) < .55f && !graph.Linecast(origin, point) && !graph.Linecast(point, anchor))
            {
                state.routeTarget = point;
            }
        }
    }

    internal VillagerController FindRearPartner(VillagerController grabber, LeonController player)
    {
        if (player == null || grabber == null || !tactics.TryGetValue(grabber, out var state) ||
            Time.time < state.failedCooperationUntil)
        {
            return null;
        }
        VillagerController best = null;
        float score = float.MaxValue;
        foreach (var actor in enemies)
        {
            if (actor == grabber || !IsReservationCandidateValid(actor) || actor.IsQTEControlled ||
                actor.HasPendingHit || actor.IsNavigationTraversalProtected || actor.CanRunRangedTask() ||
                actor.CurrentState != VillagerState.Chase || actor.IsPhaseFourPlagaActive ||
                actor.perceptionModule == null || actor.actionCoordinator == null)
            {
                continue;
            }
            var saw = actor.ArchitectureReadChainsawBridge;
            if (saw != null && (!saw.HasStartedChainsaw || saw.InPlaceIntimidationMiddle))
            {
                continue;
            }
            Vector3 delta = actor.transform.position - player.transform.position;
            float angle = Vector3.Angle(player.transform.forward, delta);
            if (angle > 65f || Mathf.Abs(delta.y) > .45f || delta.sqrMagnitude > 16f ||
                !actor.perceptionModule.HasClearLineToPlayer(false, 4.5f))
            {
                continue;
            }
            float arrival = Mathf.Max(0f, delta.magnitude - actor.attackStartRange) / EnemyContext.StandingChaseAgentSpeed;
            float rank = arrival + angle * .006f;
            if (rank < score && arrival + actor.EstimatedWindup <= player.RearStruggleDuration)
            {
                best = actor;
                score = rank;
            }
        }
        return best;
    }

    private readonly List<VillagerController> pressureSelectionPool = new();

    private bool HasReserveDirectPressureCandidate(VillagerController excludedEnemy)
    {
        foreach (var candidate in enemies)
        {
            if (candidate == null || candidate == excludedEnemy || directPressureEnemies.Contains(candidate))
            {
                continue;
            }

            if (!IsReservationCandidateValid(candidate) || !candidate.IsRuntimeInitialized ||
                candidate.IsQTEControlled || candidate.IsNavigationTraversalProtected || candidate.HasPendingHit)
            {
                continue;
            }

            if (tactics.TryGetValue(candidate, out EnemyTactics candidateState) && Time.time < candidateState.yieldUntil)
            {
                continue;
            }

            return true;
        }

        return false;
    }

    private void SelectRearPursuer()
    {
        if (!IsCombatUnlocked || PlayerTarget == null)
        {
            return;
        }

        int desiredCount = Mathf.Clamp(directPressureEnemyCount, 1, 3);
        Vector3 position = PlayerTarget.transform.position;
        Vector3 heading = escapeVelocity;
        bool moving = heading.sqrMagnitude > 0.64f;
        heading.Normalize();

        pressureSelectionPool.Clear();
        foreach (var enemy in enemies)
        {
            if (!IsReservationCandidateValid(enemy) || !enemy.IsRuntimeInitialized || enemy.IsQTEControlled ||
                enemy.IsNavigationTraversalProtected || enemy.HasPendingHit)
            {
                if (enemy != null)
                {
                    directPressureEnemies.Remove(enemy);
                }
                continue;
            }

            EnemyTactics state = tactics[enemy];
            bool pursuing = directPressureEnemies.Contains(enemy);
            if (pursuing && enemy.ShouldChasePlayer && !ShouldPressAtCloseRange(enemy) &&
                !ObserveApproachProgress(enemy, state) && HasReserveDirectPressureCandidate(enemy))
            {
                YieldAttackApproach(enemy);
                continue;
            }

            if (Time.time < state.yieldUntil)
            {
                directPressureEnemies.Remove(enemy);
                continue;
            }

            pressureSelectionPool.Add(enemy);
        }

        if (pressureSelectionPool.Count == 0)
        {
            directPressureEnemies.Clear();
            return;
        }

        // 按距离、追逃方向、通行代价和原压迫黏性评分，选出最多 desiredCount 名直接压迫者。
        for (int pickIndex = 0; pickIndex < desiredCount && pickIndex < pressureSelectionPool.Count; pickIndex++)
        {
            int bestIndex = pickIndex;
            float bestScore = float.PositiveInfinity;
            for (int candidateIndex = pickIndex; candidateIndex < pressureSelectionPool.Count; candidateIndex++)
            {
                VillagerController candidate = pressureSelectionPool[candidateIndex];
                Vector3 offset = candidate.transform.position - position;
                offset.y = 0f;
                float score = offset.magnitude;
                if (moving && Vector3.Dot(offset, heading) > 0.4f)
                {
                    score += 12f;
                }

                if (moving && (interceptionEnemies[0] == candidate || interceptionEnemies[1] == candidate))
                {
                    score += 4f;
                }

                if (candidate.NeedsCombatTraversal())
                {
                    score += 8f;
                }

                if (directPressureEnemies.Contains(candidate))
                {
                    score -= 2.5f;
                }

                if (candidate.ArchitectureReadChainsawBridge != null && !candidate.NeedsCombatTraversal())
                {
                    score -= 1.5f;
                }

                if (score < bestScore)
                {
                    bestScore = score;
                    bestIndex = candidateIndex;
                }
            }

            if (bestIndex != pickIndex)
            {
                VillagerController swap = pressureSelectionPool[pickIndex];
                pressureSelectionPool[pickIndex] = pressureSelectionPool[bestIndex];
                pressureSelectionPool[bestIndex] = swap;
            }
        }

        int keepCount = Mathf.Min(desiredCount, pressureSelectionPool.Count);
        invalidDirectPressureEnemies.Clear();
        foreach (var existing in directPressureEnemies)
        {
            bool stillSelected = false;
            for (int index = 0; index < keepCount; index++)
            {
                if (pressureSelectionPool[index] == existing)
                {
                    stillSelected = true;
                    break;
                }
            }

            if (!stillSelected)
            {
                invalidDirectPressureEnemies.Add(existing);
            }
        }

        for (int index = 0; index < invalidDirectPressureEnemies.Count; index++)
        {
            directPressureEnemies.Remove(invalidDirectPressureEnemies[index]);
        }

        for (int index = 0; index < keepCount; index++)
        {
            VillagerController chosen = pressureSelectionPool[index];
            if (directPressureEnemies.Contains(chosen))
            {
                continue;
            }

            directPressureEnemies.Add(chosen);
            EnemyTactics chosenState = tactics[chosen];
            chosenState.progressPosition = chosen.transform.position;
            chosenState.progressAt = Time.time;
            combatSlots.Remove(chosen);
            pursuitTargets.Remove(chosen);
            RecordMovement(chosen, chosenState, TacticalMovement.Approach);
        }
    }

    private void SelectAttackCandidate()
    {
        EnsureAttackReservation().SelectAttackCandidate();
    }

    private bool IsReadyAttackCandidate(VillagerController enemy)
    {
        return EnsureAttackReservation().IsReadyAttackCandidate(enemy);
    }

    internal bool ShouldPressAtCloseRange(VillagerController enemy)
    {
        LeonController player = PlayerTarget;
        if (!CanEngage(enemy) || player == null)
        {
            return false;
        }

        IEnemyTacticalCombatView tacticalView = enemy.TacticalCombatView;
        if (tacticalView == null ||
            Mathf.Abs(enemy.transform.position.y - player.transform.position.y) > enemy.standingCombatVerticalTolerance)
        {
            return false;
        }

        if (PlayerQteCoordinator != null && PlayerQteCoordinator.IsRearHelper(enemy))
        {
            return true;
        }
        if (EnsureAttackReservation().ContainsAttacker(enemy) || qteReservedEnemy == enemy || directPressureEnemies.Contains(enemy))
        {
            float baseRange = Mathf.Max(enemy.attackStartRange, tacticalView.StandingAttackStartRange);

            float pressLimit = baseRange + 1.05f;
            if (HorizontalDistance(enemy.transform.position, player.transform.position) <= pressLimit)
            {
                return tacticalView.CanEngagePlayerAtCloseRange() ||
                    (enemy.perceptionModule != null && enemy.perceptionModule.HasClearLineToPlayer(false, pressLimit + 0.5f));
            }

            return false;
        }

        // 未持有直接压迫或攻击名额的敌人，仅在极近距离且有攻击方向空位时补位紧逼，避免二楼候场全体直扑堵死通道。
        float tightCloseRange = Mathf.Min(enemy.attackStartRange + 0.35f, 2.0f);
        if (HorizontalDistance(enemy.transform.position, player.transform.position) > tightCloseRange)
        {
            return false;
        }

        if (!HasConcurrentAttackDirectionSpace(enemy))
        {
            return false;
        }

        return tacticalView.CanEngagePlayerAtCloseRange() ||
            (enemy.perceptionModule != null && enemy.perceptionModule.HasClearLineToPlayer(false, tightCloseRange + 0.4f));
    }

    private static bool ObserveApproachProgress(VillagerController enemy, EnemyTactics state)
    {
        if (HorizontalDistance(enemy.transform.position, state.progressPosition) >= enemy.chaseProgressDistance)
        {
            state.progressPosition = enemy.transform.position;
            state.progressAt = Time.time;
        }

        return Time.time - state.progressAt < 1f;
    }

    internal void YieldAttackApproach(VillagerController enemy)
    {
        if (enemy == null || !tactics.TryGetValue(enemy, out var state))
        {
            return;
        }

        directPressureEnemies.Remove(enemy);
        pursuitTargets.Remove(enemy);
        combatSlots.Remove(enemy);
        state.nextRouteCheck = Time.time;
        state.yieldUntil = Time.time + YieldDuration;
        state.flankCompleted = true;
        RecordMovement(enemy, state, TacticalMovement.Yield);
    }

    private bool CanOpenAttackSlot(VillagerController enemy)
    {
        return EnsureAttackReservation().CanOpenAttackSlot(enemy);
    }

    private string GetAttackRestriction(VillagerController enemy, bool validateQTE)
    {
        return EnsureAttackReservation().GetAttackRestriction(enemy, validateQTE);
    }

    private string DescribeAttackPermission(VillagerController enemy)
    {
        return EnsureAttackReservation().DescribePermission(enemy);
    }

    internal void ConfirmAttack(VillagerController enemy, ActionHandle handle)
    {
        EnsureAttackReservation().ConfirmAttack(enemy, handle);
    }

    internal void CancelAttackStart(VillagerController enemy)
    {
        EnsureAttackReservation().CancelAttackStart(enemy);
    }

    internal void ReleaseAttack(VillagerController enemy, ActionHandle handle)
    {
        EnsureAttackReservation().ReleaseAttack(enemy, handle);
    }

    private void ValidateAttackHandles()
    {
        EnsureAttackReservation().ValidateAttackHandles();
    }

    private void FinishQTEWait()
    {
        ClearPendingQTERequest();
        nextQTEPriorityAllowedTime = Time.time + MinimumAttackStartInterval;
    }

    internal bool TryReadTacticalMovement(VillagerController enemy, out TacticalMovement movement)
    {
        movement = TacticalMovement.Approach;
        if (!CanEngage(enemy) || ShouldPressAtCloseRange(enemy) || directPressureEnemies.Contains(enemy) ||
            TryGetInterceptionDestination(enemy, out _) || enemy.NeedsCombatTraversal())
        {
            return false;
        }

        if (tactics[enemy].openApproach)
        {
            return false;
        }
        movement = tactics[enemy].movement;
        return true;
    }

    private void InvalidateTacticalDestination(VillagerController enemy)
    {
        if (combatSlots.TryGetValue(enemy, out var assignment) && tactics.TryGetValue(enemy, out var state))
        {
            RejectTacticalPoint(state, assignment.destination);
        }

        combatSlots.Remove(enemy);
        if (directPressureEnemies.Contains(enemy))
        {
            YieldAttackApproach(enemy);
        }
    }

    internal void RejectCurrentTacticalRoute(VillagerController enemy)
    {
        InvalidateTacticalDestination(enemy);
    }

    internal static float GetMovementExclusionRadius(VillagerController enemy)
    {
        float baseRange = 1.2f;
        if (enemy != null)
        {
            baseRange = enemy.attackStartRange;
            IEnemyTacticalCombatView tacticalView = enemy.TacticalCombatView;
            if (tacticalView != null)
            {
                // 长柄武器起手距离不应直接作为内圈禁区半径，否则持斧敌人结束攻击后会被迫笔直倒退撞堵后方人群。
                baseRange = Mathf.Max(baseRange, Mathf.Min(tacticalView.StandingAttackStartRange, 1.65f));
            }
        }

        return Mathf.Clamp(baseRange, 1.1f, 1.65f);
    }

    private static void RejectTacticalPoint(EnemyTactics state, Vector3 point)
    {
        state.failedTarget = point;
        state.failedUntil = Time.time + FailedTargetCooldown;
        state.nextRouteCheck = Time.time;
    }

    private Vector3 GetTacticalDestination(VillagerController enemy, Vector3 playerPosition)
    {
        EnemyTactics state = tactics[enemy];
        PathAgent path = enemy.Agent;
        Vector3 origin = enemy.transform.position;
        bool hasAssignment = combatSlots.TryGetValue(enemy, out var assignment);
        float exclusionRadius = GetMovementExclusionRadius(enemy);
        float arrival = Mathf.Max(path.waypointReachedRadius, path.arrivedDestinationChangeThreshold);
        if (hasAssignment && path.HasDestination && enemy.HasChasePathFailure &&
            HorizontalDistance(path.Destination, assignment.destination) <= arrival)
        {
            RejectTacticalPoint(state, assignment.destination);
            combatSlots.Remove(enemy);
            hasAssignment = false;
        }

        bool anchorValid = hasAssignment &&
            HorizontalDistance(assignment.playerAnchor, playerPosition) < surroundSlotPlayerMoveThreshold &&
            Mathf.Abs(assignment.playerAnchor.y - playerPosition.y) < pursuitTargetPlayerHeightThreshold;
        if (!anchorValid && hasAssignment)
        {
            state.nextRouteCheck = Time.time;
            combatSlots.Remove(enemy);
        }

        if (anchorValid && HorizontalDistance(origin, assignment.destination) > arrival + 0.15f &&
            IsSafeTacticalSegment(origin, assignment.destination, playerPosition, exclusionRadius))
        {
            return assignment.destination;
        }

        if (anchorValid && assignment.isFlankStaging && assignment.slotIndex >= 0)
        {
            state.flankCompleted = true;
        }

        if (Time.time < state.nextRouteCheck)
        {
            if (anchorValid)
            {
                return assignment.destination;
            }

            return origin;
        }

        state.nextRouteCheck = Time.time + Mathf.Min(0.2f, updateInterval);
        float radius = Mathf.Max(surroundDistance, exclusionRadius + arrival + 0.35f);
        float distance = HorizontalDistance(origin, playerPosition);
        if (distance > tacticalFlankRadius + formationDistanceHysteresis + 1f)
        {
            state.flankCompleted = false;
        }

        int currentSlot = GetAngleSlot(origin - playerPosition);
        HouseThreeRegionNavigation region = HouseThreeRegionNavigation.Current;
        if (region != null && (region.IsOnSecondFloorOuterPlatform(origin) || region.IsOnSecondFloorOuterPlatform(playerPosition)))
        {
            CombatSlotAssignment validAssignment = default;
            if (hasAssignment && anchorValid)
            {
                validAssignment = assignment;
            }

            return SelectSecondFloorOuterPlatformTacticalSlot(
                enemy,
                state,
                origin,
                playerPosition,
                region,
                exclusionRadius,
                currentSlot,
                validAssignment,
                anchorValid);
        }

        TacticalMovement movement = TacticalMovement.Circle;
        if (Time.time < state.yieldUntil || distance < exclusionRadius + arrival)
        {
            movement = TacticalMovement.Yield;
        }
        else if (!state.flankCompleted && distance > tacticalFlankActivationDistance)
        {
            movement = TacticalMovement.Flank;
        }

        if (TrySelectOrbitPoint(enemy, state, playerPosition, radius, currentSlot, movement, out var point, out int slot) ||
            TrySelectLocalStep(enemy, state, playerPosition, out point))
        {
            combatSlots[enemy] = new CombatSlotAssignment
            {
                playerAnchor = playerPosition,
                destination = point,
                slotIndex = slot,
                isFlankStaging = movement == TacticalMovement.Flank
            };
            state.retreatPoint = origin;
            state.hasRetreatPoint = true;
            RecordMovement(enemy, state, movement);
            return point;
        }

        if (anchorValid && HorizontalDistance(origin, assignment.destination) > arrival &&
            IsSafeTacticalSegment(origin, assignment.destination, playerPosition, exclusionRadius))
        {
            return assignment.destination;
        }

        combatSlots.Remove(enemy);
        state.nextRouteCheck = Time.time + ObstructedRetryInterval;
        RecordMovement(enemy, state, TacticalMovement.Blocked);
        return origin;
    }

    private bool TrySelectOrbitPoint(VillagerController enemy, EnemyTactics state, Vector3 playerPosition,
        float radius, int currentSlot, TacticalMovement movement, out Vector3 point, out int slot)
    {
        point = default;
        slot = -1;
        if (movement == TacticalMovement.Flank)
        {
            float flankRadius = Mathf.Clamp(tacticalFlankRadius, radius, maximumTacticalFlankActivationDistance);
            int bestCoverage = int.MaxValue;
            for (int step = 1; step <= 4; step++)
            {
                for (int side = 0; side < 2; side++)
                {
                    int direction = state.orbitDirection;
                    if (side == 1)
                    {
                        direction = -direction;
                    }

                    int index = WrapSlot(currentSlot + direction * step);
                    int coverage = CountSectorAssignments(enemy, index, playerPosition);
                    if (coverage >= bestCoverage ||
                        !TryResolveSlot(enemy, state, playerPosition, flankRadius, index, out var candidate, true))
                    {
                        continue;
                    }

                    slot = index;
                    point = candidate;
                    bestCoverage = coverage;
                }
            }

            return slot >= 0;
        }

        int next = WrapSlot(currentSlot + state.orbitDirection);
        if (TryResolveSlot(enemy, state, playerPosition, radius, next, out point) ||
            TryResolveSlot(enemy, state, playerPosition, radius + 1.2f, next, out point))
        {
            slot = next;
            return true;
        }

        int reverse = WrapSlot(currentSlot - state.orbitDirection);
        if (Time.time >= state.nextOrbitReversal && TryResolveSlot(enemy, state, playerPosition, radius, reverse, out point))
        {
            state.orbitDirection = -state.orbitDirection;
            state.nextOrbitReversal = Time.time + FailedTargetCooldown;
            slot = reverse;
            return true;
        }

        return false;
    }

    private bool TrySelectLocalStep(VillagerController enemy, EnemyTactics state, Vector3 playerPosition, out Vector3 point)
    {
        Vector3 origin = enemy.transform.position;
        Vector3 outward = origin - playerPosition;
        outward.y = 0f;
        if (outward.sqrMagnitude < 0.001f)
        {
            outward = -enemy.transform.forward;
            outward.y = 0f;
        }

        outward.Normalize();
        Vector3 tangent = Vector3.Cross(Vector3.up, outward) * state.orbitDirection;
        if (TryResolveTacticalPoint(enemy, state, playerPosition, origin + tangent * 0.95f, out point) ||
            TryResolveTacticalPoint(enemy, state, playerPosition, origin + outward * 0.9f + tangent * 0.55f, out point) ||
            TryResolveTacticalPoint(enemy, state, playerPosition, origin + outward * 0.9f - tangent * 0.55f, out point))
        {
            return true;
        }

        if (outward.sqrMagnitude > 0.001f &&
            HorizontalDistance(origin, playerPosition) > tacticalFlankActivationDistance &&
            TryResolveTacticalPoint(enemy, state, playerPosition, origin - outward * 1.2f + tangent * 0.55f, out point))
        {
            return true;
        }

        return false;
    }

    private Vector3 SelectSecondFloorOuterPlatformTacticalSlot(
        VillagerController enemy,
        EnemyTactics state,
        Vector3 origin,
        Vector3 playerPosition,
        HouseThreeRegionNavigation region,
        float exclusionRadius,
        int currentSlot,
        CombatSlotAssignment existingAssignment,
        bool hasValidAssignment)
    {
        const float WindowLandingExclusionRadius = 1.35f;
        const float WaiterSeparation = 0.95f;

        if (hasValidAssignment &&
            region.IsOnSecondFloorOuterPlatform(existingAssignment.destination) &&
            !region.IsInsideOuterPlatformWindowExclusionZone(existingAssignment.destination, WindowLandingExclusionRadius) &&
            !IsSecondFloorWaitSlotOccupied(enemy, existingAssignment.destination, WaiterSeparation) &&
            IsSafeTacticalSegment(origin, existingAssignment.destination, playerPosition, exclusionRadius))
        {
            RecordMovement(enemy, state, TacticalMovement.Circle);
            return existingAssignment.destination;
        }

        Vector3 radialOut = origin - playerPosition;
        radialOut.y = 0f;
        if (radialOut.sqrMagnitude <= 0.0001f)
        {
            radialOut = -enemy.transform.forward;
            radialOut.y = 0f;
        }

        if (radialOut.sqrMagnitude <= 0.0001f)
        {
            radialOut = Vector3.back;
        }

        radialOut.Normalize();
        Vector3 lateral = Vector3.Cross(Vector3.up, radialOut);

        float baseStandbyRadius = Mathf.Max(2.15f, exclusionRadius + 0.55f);
        float[] ringOffsets = { 0f, 0.95f, 1.90f, 2.85f };
        float[] lateralOffsets = { 0f, 1.05f, -1.05f, 2.10f, -2.10f, 3.10f, -3.10f };

        int sideBias;
        if ((enemy.GetInstanceID() & 1) == 0)
        {
            sideBias = 1;
        }
        else
        {
            sideBias = -1;
        }

        var originSurface = region.ReadSameSideNavigationPoint(origin, true, 1.5f, 1.2f);
        bool hasOriginArea = originSurface.node != null;
        uint originArea = 0u;
        if (hasOriginArea)
        {
            originArea = originSurface.node.Area;
        }

        Vector3 bestSlot = Vector3.zero;
        float bestSlotScore = float.PositiveInfinity;

        for (int ringIndex = 0; ringIndex < ringOffsets.Length; ringIndex++)
        {
            float candidateRadius = baseStandbyRadius + ringOffsets[ringIndex];
            for (int lateralIndex = 0; lateralIndex < lateralOffsets.Length; lateralIndex++)
            {
                float signedLateral = lateralOffsets[lateralIndex] * sideBias;
                Vector3 rawCandidate = playerPosition + radialOut * candidateRadius + lateral * signedLateral;
                var surface = region.ReadSameSideNavigationPoint(rawCandidate, true, 1.25f, 1.2f);
                if (surface.node == null)
                {
                    continue;
                }

                Vector3 resolved = surface.position;
                if (hasOriginArea && surface.node.Area != originArea)
                {
                    continue;
                }

                if (Mathf.Abs(resolved.y - origin.y) > pursuitTargetPlayerHeightThreshold)
                {
                    continue;
                }

                if (!region.IsOnSecondFloorOuterPlatform(resolved) ||
                    region.IsInsideOuterPlatformWindowExclusionZone(resolved, WindowLandingExclusionRadius))
                {
                    continue;
                }

                if (!IsSafeTacticalSegment(origin, resolved, playerPosition, exclusionRadius))
                {
                    continue;
                }

                if (IsSecondFloorWaitSlotOccupied(enemy, resolved, WaiterSeparation))
                {
                    continue;
                }

                // 尽量保持在窗外与玩家连线的前侧分布，避免向后缩回窗口；同时兼顾与当前位置的平顺衔接与同侧拥挤分流。
                float sameSidePenalty = CountOuterPlatformSameSidePeers(enemy, resolved, playerPosition, radialOut, lateral) * 1.85f;
                float score = HorizontalDistance(playerPosition, resolved) * 0.65f + HorizontalDistance(origin, resolved) * 0.35f + sameSidePenalty;
                if (score < bestSlotScore)
                {
                    bestSlotScore = score;
                    bestSlot = resolved;
                }
            }

            if (!float.IsPositiveInfinity(bestSlotScore))
            {
                break;
            }
        }

        if (!float.IsPositiveInfinity(bestSlotScore))
        {
            combatSlots[enemy] = new CombatSlotAssignment
            {
                playerAnchor = playerPosition,
                destination = bestSlot,
                slotIndex = currentSlot,
                isFlankStaging = false
            };
            state.retreatPoint = bestSlot;
            state.hasRetreatPoint = true;
            RecordMovement(enemy, state, TacticalMovement.Circle);
            return bestSlot;
        }

        // 兜底绝不返回裸玩家坐标，也绝不返回 Blocked；若自身在窗外禁区内，优先沿平台朝玩家侧脱离禁区。
        Vector3 safeStandby = origin;
        if (region.IsInsideOuterPlatformWindowExclusionZone(origin, WindowLandingExclusionRadius))
        {
            Vector3 forwardStep = -radialOut;
            for (int step = 1; step <= 3; step++)
            {
                Vector3 probe = origin + forwardStep * (1.25f * step);
                var probeSurface = region.ReadSameSideNavigationPoint(probe, true, 1.25f, 1.2f);
                if (probeSurface.node != null &&
                    (!hasOriginArea || probeSurface.node.Area == originArea) &&
                    region.IsOnSecondFloorOuterPlatform(probeSurface.position) &&
                    !region.IsInsideOuterPlatformWindowExclusionZone(probeSurface.position, WindowLandingExclusionRadius))
                {
                    safeStandby = probeSurface.position;
                    break;
                }
            }
        }

        combatSlots[enemy] = new CombatSlotAssignment
        {
            playerAnchor = playerPosition,
            destination = safeStandby,
            slotIndex = currentSlot,
            isFlankStaging = false
        };
        RecordMovement(enemy, state, TacticalMovement.Circle);
        return safeStandby;
    }

    private bool IsSecondFloorWaitSlotOccupied(VillagerController self, Vector3 candidate, float minSeparation)
    {
        foreach (var entry in combatSlots)
        {
            if (entry.Key == self || !IsEnemyUsable(entry.Key))
            {
                continue;
            }

            if (Mathf.Abs(entry.Value.destination.y - candidate.y) < pursuitTargetPlayerHeightThreshold &&
                HorizontalDistance(entry.Value.destination, candidate) < minSeparation)
            {
                return true;
            }
        }

        foreach (var attacker in EnsureAttackReservation().ActiveAttackers)
        {
            if (attacker != null && attacker != self && IsEnemyUsable(attacker) &&
                Mathf.Abs(attacker.transform.position.y - candidate.y) < pursuitTargetPlayerHeightThreshold &&
                HorizontalDistance(attacker.transform.position, candidate) < minSeparation)
            {
                return true;
            }
        }

        foreach (var pursuer in directPressureEnemies)
        {
            if (pursuer != null && pursuer != self && IsEnemyUsable(pursuer) &&
                Mathf.Abs(pursuer.transform.position.y - candidate.y) < pursuitTargetPlayerHeightThreshold &&
                HorizontalDistance(pursuer.transform.position, candidate) < minSeparation)
            {
                return true;
            }
        }

        return false;
    }

    private int CountOuterPlatformSameSidePeers(VillagerController self, Vector3 candidate, Vector3 playerPosition, Vector3 radialOut, Vector3 lateral)
    {
        float candidateLateral = Vector3.Dot(candidate - playerPosition, lateral);
        if (Mathf.Abs(candidateLateral) < 0.25f)
        {
            return 0;
        }

        int sameSideCount = 0;
        for (int index = 0; index < enemies.Count; index++)
        {
            VillagerController peer = enemies[index];
            if (peer == null || peer == self || !IsEnemyUsable(peer))
            {
                continue;
            }

            if (Mathf.Abs(peer.transform.position.y - candidate.y) > pursuitTargetPlayerHeightThreshold)
            {
                continue;
            }

            Vector3 peerPos = peer.transform.position;
            if (combatSlots.TryGetValue(peer, out CombatSlotAssignment peerSlot))
            {
                peerPos = peerSlot.destination;
            }

            float peerLateral = Vector3.Dot(peerPos - playerPosition, lateral);
            if (peerLateral * candidateLateral > 0f && Mathf.Abs(peerLateral) >= 0.25f)
            {
                sameSideCount++;
            }
        }

        return sameSideCount;
    }

    /// <summary>
    /// 在二楼外平台上为非首排直接压迫追兵分配受限横向车道偏移，避免多名追兵在宽木板上严格重合单线追击。
    /// </summary>
    internal Vector3 ResolveOuterPlatformDirectPursuitTarget(VillagerController enemy, Vector3 playerPosition, Vector3 defaultPlatformDestination)
    {
        if (enemy == null || PlayerTarget == null)
        {
            return defaultPlatformDestination;
        }

        HouseThreeRegionNavigation region = HouseThreeRegionNavigation.Current;
        if (region == null || !region.IsOnSecondFloorOuterPlatform(enemy.transform.position) || !region.IsOnSecondFloorOuterPlatform(playerPosition))
        {
            return defaultPlatformDestination;
        }

        Vector3 enemyPos = enemy.transform.position;
        if (TryResolveEastOuterPlatformDualBridgeTarget(enemy, enemyPos, playerPosition, region, out Vector3 eastBridgeTarget))
        {
            return eastBridgeTarget;
        }

        float selfPlanarDist = HorizontalDistance(enemyPos, playerPosition);
        if (selfPlanarDist <= 2.2f)
        {
            return defaultPlatformDestination;
        }

        // 若自己是当前距离玩家最近的直接压迫者，则保持最短直达路线。
        bool hasCloserDirectPursuer = false;
        int leftPeers = 0;
        int rightPeers = 0;
        Vector3 toPlayer = playerPosition - enemyPos;
        toPlayer.y = 0f;
        if (toPlayer.sqrMagnitude <= 0.0001f)
        {
            return defaultPlatformDestination;
        }

        toPlayer.Normalize();
        Vector3 lateralAxis = Vector3.Cross(Vector3.up, toPlayer);

        foreach (VillagerController peer in directPressureEnemies)
        {
            if (peer == null || peer == enemy || !IsEnemyUsable(peer))
            {
                continue;
            }

            if (!region.IsOnSecondFloorOuterPlatform(peer.transform.position))
            {
                continue;
            }

            float peerDist = HorizontalDistance(peer.transform.position, playerPosition);
            if (peerDist + 0.15f < selfPlanarDist || (Mathf.Abs(peerDist - selfPlanarDist) <= 0.15f && peer.GetInstanceID() < enemy.GetInstanceID()))
            {
                hasCloserDirectPursuer = true;
            }

            float peerSide = Vector3.Dot(peer.transform.position - enemyPos, lateralAxis);
            if (peerSide >= 0.15f)
            {
                rightPeers++;
            }
            else if (peerSide <= -0.15f)
            {
                leftPeers++;
            }
        }

        if (!hasCloserDirectPursuer)
        {
            return defaultPlatformDestination;
        }

        int preferredSign;
        if (rightPeers < leftPeers)
        {
            preferredSign = 1;
        }
        else if (leftPeers < rightPeers)
        {
            preferredSign = -1;
        }
        else if ((enemy.GetInstanceID() & 1) == 0)
        {
            preferredSign = 1;
        }
        else
        {
            preferredSign = -1;
        }

        // 在玩家前侧保留 1.1m 收束距离并横向错开 ±1.10m / ±0.75m 车道，落点必须在同侧二楼外平台合法可走面上。
        Vector3 laneAnchor = Vector3.Lerp(enemyPos, playerPosition, 0.72f);
        float[] lateralDistances = { 1.10f, 0.75f };
        for (int distIndex = 0; distIndex < lateralDistances.Length; distIndex++)
        {
            float lateralOffset = lateralDistances[distIndex];
            for (int attempt = 0; attempt < 2; attempt++)
            {
                int sign;
                if (attempt == 0)
                {
                    sign = preferredSign;
                }
                else
                {
                    sign = -preferredSign;
                }

                Vector3 probe = laneAnchor + lateralAxis * (sign * lateralOffset);
                Pathfinding.NNInfo surface = region.ReadSameSideNavigationPoint(probe, true, 0.85f, 0.6f);
                if (surface.node != null && region.IsOnSecondFloorOuterPlatform(surface.position) && !region.IsInsideOuterPlatformWindowExclusionZone(surface.position, 1.35f))
                {
                    return surface.position;
                }
            }
        }

        return defaultPlatformDestination;
    }

    private bool TryResolveEastOuterPlatformDualBridgeTarget(
        VillagerController enemy,
        Vector3 enemyPos,
        Vector3 playerPosition,
        HouseThreeRegionNavigation region,
        out Vector3 bridgeTarget)
    {
        bridgeTarget = Vector3.zero;
        const float EastBridgeWalkwayEdgeX = 1.35f;
        const float EastBridgeRoofEdgeX = 2.00f;
        const float EastPlatformMinX = -1.60f;
        const float EastPlatformMaxX = 6.50f;
        const float EastPlatformMinZ = -18.50f;
        const float EastPlatformMaxZ = -11.50f;
        const float EastBridgeSplitZ = -15.15f;
        const float SouthLaneZ = -16.05f;
        const float NorthLaneZ = -14.15f;

        if (enemyPos.x < EastPlatformMinX || enemyPos.x > EastPlatformMaxX ||
            enemyPos.z < EastPlatformMinZ || enemyPos.z > EastPlatformMaxZ ||
            playerPosition.x < EastPlatformMinX || playerPosition.x > EastPlatformMaxX ||
            playerPosition.z < EastPlatformMinZ || playerPosition.z > EastPlatformMaxZ)
        {
            return false;
        }

        bool movingEast = enemyPos.x < EastBridgeRoofEdgeX && playerPosition.x > EastBridgeWalkwayEdgeX && playerPosition.x - enemyPos.x > 0.75f;
        bool movingWest = enemyPos.x > EastBridgeWalkwayEdgeX && playerPosition.x < EastBridgeRoofEdgeX && enemyPos.x - playerPosition.x > 0.75f;
        if (!movingEast && !movingWest)
        {
            return false;
        }

        if (movingEast && enemyPos.x >= 2.25f)
        {
            return false;
        }

        if (movingWest && enemyPos.x <= 0.15f)
        {
            return false;
        }

        int southPeers = 0;
        int northPeers = 0;
        for (int index = 0; index < enemies.Count; index++)
        {
            VillagerController peer = enemies[index];
            if (peer == null || peer == enemy || !IsEnemyUsable(peer))
            {
                continue;
            }

            Vector3 peerPos = peer.transform.position;
            if (peerPos.x < EastPlatformMinX || peerPos.x > EastPlatformMaxX ||
                peerPos.z < EastPlatformMinZ || peerPos.z > EastPlatformMaxZ ||
                !region.IsOnSecondFloorOuterPlatform(peerPos))
            {
                continue;
            }

            float laneSampleZ = peerPos.z;
            bool hasAssignedLane = false;
            if (combatSlots.TryGetValue(peer, out CombatSlotAssignment peerSlot))
            {
                laneSampleZ = peerSlot.destination.z;
                hasAssignedLane = true;
            }
            else if (pursuitTargets.TryGetValue(peer, out PursuitTargetAssignment peerTarget) && peerTarget.expiresAt > Time.time)
            {
                laneSampleZ = peerTarget.destination.z;
                hasAssignedLane = true;
            }

            if (!hasAssignedLane)
            {
                bool peerAhead;
                if (movingEast)
                {
                    peerAhead = peerPos.x > enemyPos.x + 0.08f
                        || (Mathf.Abs(peerPos.x - enemyPos.x) <= 0.08f
                            && HorizontalDistance(peerPos, playerPosition) + 0.08f < HorizontalDistance(enemyPos, playerPosition));
                }
                else
                {
                    peerAhead = peerPos.x < enemyPos.x - 0.08f
                        || (Mathf.Abs(peerPos.x - enemyPos.x) <= 0.08f
                            && HorizontalDistance(peerPos, playerPosition) + 0.08f < HorizontalDistance(enemyPos, playerPosition));
                }

                if (!peerAhead)
                {
                    continue;
                }
            }

            if (laneSampleZ >= EastBridgeSplitZ)
            {
                northPeers++;
            }
            else
            {
                southPeers++;
            }
        }

        bool playerOnNorth = playerPosition.z >= EastBridgeSplitZ;
        bool useNorthLane;
        if (southPeers == 0 && northPeers == 0)
        {
            useNorthLane = playerOnNorth;
        }
        else if (northPeers < southPeers)
        {
            useNorthLane = true;
        }
        else if (southPeers < northPeers)
        {
            useNorthLane = false;
        }
        else if ((enemy.GetInstanceID() & 1) == 0)
        {
            useNorthLane = !playerOnNorth;
        }
        else
        {
            useNorthLane = playerOnNorth;
        }

        float laneZ;
        if (useNorthLane)
        {
            laneZ = NorthLaneZ;
        }
        else
        {
            laneZ = SouthLaneZ;
        }

        float targetX;
        float targetY;
        if (movingEast)
        {
            if (enemyPos.x < 0.55f)
            {
                targetX = 0.85f;
                targetY = 3.21f;
            }
            else
            {
                targetX = 2.65f;
                targetY = 3.15f;
            }
        }
        else
        {
            if (enemyPos.x > 2.35f)
            {
                targetX = 1.75f;
                targetY = 3.26f;
            }
            else
            {
                targetX = 0.05f;
                targetY = 3.20f;
            }
        }

        Vector3 rawProbe = new Vector3(targetX, targetY, laneZ);
        Pathfinding.NNInfo surface = region.ReadSameSideNavigationPoint(rawProbe, true, 0.85f, 0.65f);
        if (surface.node != null && region.IsOnSecondFloorOuterPlatform(surface.position))
        {
            bridgeTarget = surface.position;
            pursuitTargets[enemy] = new PursuitTargetAssignment
            {
                playerAnchor = playerPosition,
                destination = bridgeTarget,
                expiresAt = Time.time + 0.6f
            };
            return true;
        }

        return false;
    }

    private bool TryResolveSlot(VillagerController enemy, EnemyTactics state, Vector3 playerPosition,
        float radius, int index, out Vector3 point, bool allowLongRoute = false)
    {
        Vector3 direction = Quaternion.Euler(0f, 360f * index / surroundSlotCount, 0f) * Vector3.forward;
        Vector3 rawPoint = playerPosition + direction * radius;
        return TryResolveTacticalPoint(enemy, state, playerPosition, rawPoint, out point, allowLongRoute);
    }

    private bool TryResolveTacticalPoint(VillagerController enemy, EnemyTactics state, Vector3 playerPosition,
        Vector3 rawPoint, out Vector3 point, bool allowLongRoute = false)
    {
        point = default;
        Vector3 origin = enemy.transform.position;
        if (!enemy.TryResolveReachableNavigationPoint(rawPoint, out var resolved) ||
            HorizontalDistance(rawPoint, resolved) > 0.45f ||
            Mathf.Abs(resolved.y - origin.y) > pursuitTargetPlayerHeightThreshold ||
            !IsFormationSlotOnPlayerSide(playerPosition, resolved) ||
            HorizontalDistance(origin, resolved) < Mathf.Max(0.35f, enemy.Agent.waypointReachedRadius + 0.15f) ||
            (Time.time < state.failedUntil && HorizontalDistance(state.failedTarget, resolved) < 0.5f) ||
            !IsSafeTacticalSegment(origin, resolved, playerPosition, GetMovementExclusionRadius(enemy)))
        {
            return false;
        }

        foreach (var entry in combatSlots)
        {
            if (entry.Key != enemy && IsEnemyUsable(entry.Key) &&
                Mathf.Abs(entry.Value.destination.y - resolved.y) < pursuitTargetPlayerHeightThreshold &&
                HorizontalDistance(entry.Value.destination, resolved) < minimumSlotSeparation)
            {
                return false;
            }
        }

        bool needsLocalClearance = !allowLongRoute || HorizontalDistance(origin, playerPosition) <= maximumTacticalFlankActivationDistance;
        if (needsLocalClearance && !enemy.CanMoveDirectlyToNavigationPoint(resolved))
        {
            return false;
        }

        point = resolved;
        return true;
    }

    internal static bool IsSafeTacticalSegment(Vector3 origin, Vector3 end, Vector3 playerPosition, float attackRange)
    {
        Vector3 startOffset = origin - playerPosition;
        Vector3 segment = end - origin;
        startOffset.y = 0f;
        segment.y = 0f;
        float startRadius = startOffset.magnitude;
        if (startRadius < attackRange)
        {
            float endRadius = (startOffset + segment).magnitude;
            if (endRadius > startRadius + 0.1f && Vector3.Dot(startOffset, segment) >= 0f)
            {
                return true;
            }

            // 处于人群前方时允许侧向错步绕行，避免被严格限制为必须朝玩家反方向直退。
            return endRadius >= startRadius - 0.05f && Vector3.Dot(startOffset, segment) >= -0.2f * segment.magnitude;
        }

        float along = Mathf.Clamp01(-Vector3.Dot(startOffset, segment) / Mathf.Max(0.0001f, segment.sqrMagnitude));
        return (startOffset + segment * along).sqrMagnitude >= attackRange * attackRange;
    }

    private int CountSectorAssignments(VillagerController enemy, int slot, Vector3 playerPosition)
    {
        int sector = slot * 4 / surroundSlotCount;
        int count = 0;
        foreach (var entry in combatSlots)
        {
            if (entry.Key == enemy || !IsEnemyUsable(entry.Key) || entry.Value.slotIndex < 0 ||
                HorizontalDistance(entry.Value.playerAnchor, playerPosition) > tacticalFlankPlayerMoveThreshold)
            {
                continue;
            }

            if (entry.Value.slotIndex * 4 / surroundSlotCount == sector)
            {
                count++;
            }
        }

        return count;
    }

    private int GetAngleSlot(Vector3 offset)
    {
        float angle = Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg;
        return WrapSlot(Mathf.RoundToInt(angle * surroundSlotCount / 360f));
    }

    private int WrapSlot(int slot)
    {
        return (slot % surroundSlotCount + surroundSlotCount) % surroundSlotCount;
    }

    private static void RecordMovement(VillagerController enemy, EnemyTactics state, TacticalMovement movement)
    {
        if (state.movement == movement)
        {
            return;
        }

        state.movement = movement;
        if (EnemyCombatTimeline.IsRecord(enemy))
        {
            string description;
            switch (movement)
            {
                case TacticalMovement.Approach:
                    description = "近身进攻";
                    break;
                case TacticalMovement.Flank:
                    description = "侧翼接近";
                    break;
                case TacticalMovement.Circle:
                    description = "外围绕行";
                    break;
                case TacticalMovement.Yield:
                    description = "侧移让位";
                    break;
                case TacticalMovement.InterceptLeft:
                    description = "左路截击";
                    break;
                case TacticalMovement.InterceptRight:
                    description = "右路截击";
                    break;
                default:
                    description = "无安全落脚点";
                    break;
            }

            EnemyCombatTimeline.Record(enemy, "战术走位切换", CombatDiagnosticFields.Text("走位", description));
        }
    }
}
