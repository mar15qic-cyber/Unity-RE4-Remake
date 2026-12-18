using GameArchitecture;
using UnityEngine;

public partial class VillagerController
{
    private bool orderedToBreach;
    internal bool HasSiegeBreachOrder => orderedToBreach && door03TraversalRoute != null
        && door03TraversalRoute.IsReady && door03TraversalRoute.entranceDoor.IsSiegeLatched;

    internal void OrderSiegeBreach(HouseThreeTraversalGeometry route)
    {
        if (route == null || !route.IsReady || chainsawBridge == null || IsDead)
        {
            return;
        }
        if (DoorwayTraversal != null)
        {
            DoorwayTraversal.ClearIngress();
        }
        if (specialTraversal != null)
        {
            specialTraversal.CancelPendingSiegeDetour();
        }
        door03TraversalRoute = route;
        orderedToBreach = true;
    }

    private bool ApproachSiegeDoor()
    {
        if (CurrentState == VillagerState.Attack)
        {
            return false;
        }
        // 破门演员始终从门外就位。玩家在屋内移动时，包围站位不能把他带到其他入口。
        Vector3 gate = door03TraversalRoute.DoorGate;
        Vector3 stance = Vector3.Lerp(gate, door03TraversalRoute.ExteriorGate, .7f);
        if (HorizontalDistance(transform.position, stance) <= .45f && Mathf.Abs(transform.position.y - stance.y) <= .4f)
        {
            agent.isStopped = true;
            FacePosition(gate, alertTurnSpeed * 1.5f);
            if (combatModule.CanAttack())
            {
                actionCoordinator.RequestAction(GameArchitecture.ActionKind.Attack, "电锯破门");
            }
            return false;
        }
        agent.isStopped = false;
        return agent.SetDestination(stance);
    }

    internal void CommitVillageEntrancePose(VillageSiegeSequence owner, Vector3 position, Quaternion rotation)
    {
        if (owner == null || !owner.ControlsActor(this) || IsDead || IsQTEControlled ||
            IsNavigationTraversalProtected || motionExecutor == null)
        {
            return;
        }
        var token = motionExecutor.CurrentToken;
        if (motionExecutor.Valid(token) && TryResolveSupportedNavigationPosition(position, position.y, out var support))
        {
            motionExecutor.CommitPose(token, support, rotation, true);
        }
    }

    internal bool IsCombatFalling
    {
        get { return GroundMovementSolver.IsCombatFalling; }
    }

    internal bool OwnsImpactGroundMotion
    {
        get
        {
            if (externalKnockbackRoutine != null || GroundMovementSolver.HasCombatSupportLoss)
            {
                return true;
            }

            if (combatModule != null && (combatModule.NativeCombatActive || combatModule.NativeDeathActive))
            {
                return true;
            }

            return false;
        }
    }

    internal bool TryAdvanceFarmEntrance(MotionControlToken token, Vector3 step, Quaternion facing)
    {
        if (IsDead || IsQTEControlled || IsNavigationTraversalProtected || OwnsImpactGroundMotion ||
            Time.timeScale > 0f || motionExecutor == null || !motionExecutor.Valid(token) ||
            !TryResolveSupportedNavigationPosition(transform.position + step, transform.position.y, out var supported) ||
            !CanMoveDirectlyToNavigationPoint(supported))
        {
            return false;
        }
        if (Player != null && (supported - Player.transform.position).sqrMagnitude < 1.1f * 1.1f)
        {
            return false;
        }
        return motionExecutor.CommitPose(token, supported, facing, true);
    }

    internal struct NativeWallContactInfo
    {
        public bool hitWall;
        public Vector3 wallNormal;
        public Vector3 contactPoint;
        public Collider collider;
    }

    internal bool TryProbeAdjacentWallContact(Vector3 travelDirection, float probeDistance, out NativeWallContactInfo wallContact)
    {
        return GroundMovementSolver.TryProbeAdjacentWallContact(travelDirection, probeDistance, out wallContact);
    }

    internal bool TryDetectKnockbackAllyContact(
        Vector3 travelDirection,
        float probeDistance,
        System.Collections.Generic.HashSet<VillagerController> excludedAllies,
        out VillagerController ally)
    {
        ally = null;
        Vector3 horizontalDir = Vector3.ProjectOnPlane(travelDirection, Vector3.up);
        if (horizontalDir.sqrMagnitude <= 0.0001f)
        {
            return false;
        }

        horizontalDir.Normalize();
        float bodyRadius = ResolveMovementHazardRadius();
        float queryRadius = bodyRadius + Mathf.Max(0.10f, probeDistance) + 0.85f;
        int count = ReadCrowdNeighbors(transform.position, queryRadius, out System.Collections.Generic.IReadOnlyList<VillagerController> neighbors);
        float nearestSqr = float.MaxValue;
        for (int index = 0; index < count; index++)
        {
            VillagerController candidate;
            if (neighbors != null)
            {
                candidate = neighbors[index];
            }
            else
            {
                Collider overlap = GroundMovementSolver.GetMovementOverlap(index);
                if (overlap == null)
                {
                    continue;
                }
                candidate = NavigationCollisionCache.Enemy(overlap);
                if (candidate == null || overlap != candidate.movementCollider)
                {
                    continue;
                }
            }

            if (candidate == null || candidate == this || candidate.IsDead || !candidate.gameObject.activeInHierarchy)
            {
                continue;
            }

            if (excludedAllies != null && excludedAllies.Contains(candidate))
            {
                continue;
            }

            if (candidate.IsQTEControlled || candidate.IsNavigationTraversalProtected)
            {
                continue;
            }

            if (Mathf.Abs(candidate.transform.position.y - transform.position.y) > 1.15f)
            {
                continue;
            }

            Collider candidateBody = candidate.movementCollider;
            if (candidateBody == null || !candidateBody.enabled || candidateBody.isTrigger || !candidateBody.gameObject.activeInHierarchy)
            {
                continue;
            }

            Vector3 offset = candidate.transform.position - transform.position;
            offset.y = 0f;
            float sqrDistance = offset.sqrMagnitude;
            if (sqrDistance <= 0.0001f)
            {
                continue;
            }

            float reach = bodyRadius + candidate.ResolveMovementHazardRadius() + Mathf.Max(0.05f, probeDistance);
            if (sqrDistance > reach * reach)
            {
                continue;
            }

            Vector3 toAllyDir = offset.normalized;
            if (Vector3.Dot(toAllyDir, horizontalDir) < 0.35f)
            {
                continue;
            }

            if (sqrDistance < nearestSqr)
            {
                nearestSqr = sqrDistance;
                ally = candidate;
            }
        }

        return ally != null;
    }

    internal bool CommitNativeCombatMotion(ActionHandle handle, Vector3 displacement, Quaternion rotation,
        float lift, bool findLanding, out bool onSupport)
    {
        return CommitNativeCombatMotion(handle, displacement, rotation, lift, findLanding, out onSupport, out _);
    }

    internal bool CommitNativeCombatMotion(ActionHandle handle, Vector3 displacement, Quaternion rotation,
        float lift, bool findLanding, out bool onSupport, out NativeWallContactInfo wallContact)
    {
        onSupport = false;
        wallContact = default;
        if (actionCoordinator == null || actionCoordinator.CurrentHandle != handle || motionExecutor == null
            || !motionExecutor.Valid(motionExecutor.CurrentToken) || IsNavigationTraversalProtected || IsQTEControlled)
        {
            return false;
        }
        var traversal = ArchitectureReadSpecialTraversal;
        displacement.y = 0f;
        Vector3 before = transform.position;
        ResetLastWallContact();
        if (traversal != null && traversal.ClearingImpactOpening)
        {
            displacement = traversal.ReadWindowImpactStep(displacement);
            motionExecutor.CommitPose(motionExecutor.CurrentToken, before + displacement, rotation, true);
        }
        else
        {
            if (findLanding || IsCombatFalling)
            {
                MoveWithCollision(displacement, false, false, true);
            }
            else
            {
                MoveWithCollision(displacement, true, false);
            }
            wallContact = GroundMovementSolver.LastWallContact;
        }
        if (findLanding || GroundMovementSolver.HasCombatSupportLoss || IsCombatFalling)
        {
            return CommitCombatGroundMotion(rotation, lift, out onSupport) &&
                (displacement.sqrMagnitude < .000001f || GetHorizontalMovementSince(before).sqrMagnitude >= displacement.sqrMagnitude * .05f);
        }

        MaintainGroundContact();
        motionExecutor.CommitPose(motionExecutor.CurrentToken, transform.position, rotation, true);
        return displacement.sqrMagnitude < .000001f || GetHorizontalMovementSince(before).sqrMagnitude >= displacement.sqrMagnitude * .05f;
    }

    private bool CommitCombatGroundMotion(Quaternion rotation, float authoredLift, out bool onSupport)
    {
        onSupport = false;
        if (motionExecutor == null || !motionExecutor.Valid(motionExecutor.CurrentToken) || Time.deltaTime <= 0f
            || IsNavigationTraversalProtected || IsQTEControlled || (knifeLocalHitStop != null && knifeLocalHitStop.IsHitStop))
        {
            return false;
        }

        if (!GroundMovementSolver.TrySolveCombatGroundPosition(authoredLift, out Vector3 position, out onSupport, out bool alreadyComputed))
        {
            return false;
        }

        if (alreadyComputed)
        {
            return true;
        }

        bool committed = motionExecutor.CommitPose(motionExecutor.CurrentToken, position, rotation, true);
        GroundMovementSolver.RecordCombatGroundCommitResult(committed, onSupport);
        onSupport = committed && onSupport;
        return committed;
    }

    internal Vector3 ConstrainSupportedEnemyMotion(Vector3 destination)
    {
        return GroundMovementSolver.ConstrainSupportedEnemyMotion(destination);
    }

    internal bool HasPhysicalEnemySupport()
    {
        return GroundMovementSolver.HasPhysicalEnemySupport();
    }

    private void ClearCombatGroundMotion()
    {
        GroundMovementSolver.ClearCombatGroundMotion();
    }
}
