using BehaviorDesigner.Runtime;
using UnityEngine;

/// <summary>
/// 村民敲钟撤退外围子模块。
/// 负责第一章敲钟剧情触发后的行为树停用、室内寻门撤离、教堂朝向凝视以及池化/受击打断后的路线恢复。
/// </summary>
internal sealed class VillagerBellWithdrawalModule
{
    private readonly VillagerController host;
    private bool bellWithdrawing;
    private bool bellRouteStarted;
    private Vector3 bellDestination;
    private float bellHitRecoveryDeadline;
    private VillageSoundscape bellSoundscape;
    private DoorController[] bellDoors;
    private DoorController bellExitDoor;
    private float bellExitDeadline;
    private float bellLookStarted = float.PositiveInfinity;
    private bool bellLooking;
    private Vector3 bellExitPoint;

    public VillagerBellWithdrawalModule(VillagerController host)
    {
        this.host = host;
    }

    internal bool IsWithdrawing => bellWithdrawing;

    internal bool IsLooking => bellLooking;

    internal Vector3 Destination => bellDestination;

    internal bool IsBellLookReady => bellLooking
        && !host.IsDead
        && !host.IsQTEControlled
        && !host.IsNavigationTraversalProtected
        && !host.combatModule.NativeCombatActive
        && !host.HasPendingHit
        && Time.time - bellLookStarted >= 0.6f;

    internal void BeginBellWithdrawal(Vector3 destination, VillageSoundscape cover, DoorController[] doors)
    {
        if (bellWithdrawing || host.IsDead)
        {
            return;
        }

        bellWithdrawing = true;
        bellDestination = destination;
        bellSoundscape = cover;
        bellDoors = doors;
        bellHitRecoveryDeadline = Time.time + 1.6f;
        BehaviorTree tree = host.ArchitectureReadBehaviorTree;
        if (tree != null)
        {
            tree.DisableBehavior();
        }

        if (!host.IsQTEControlled && !host.IsNavigationTraversalProtected && host.combatModule.HasGrabWindup)
        {
            host.combatModule.CancelNativeCombat(false);
        }

        host.combatModule.StopContinuousDamage();
        host.animationPresenter.ReleaseVoice();
        host.perceptionModule.ClearCombatEngagement(false);
        TryStartBellRoute();
    }

    internal void TryStartBellRoute()
    {
        if (bellRouteStarted
            || host.IsNavigationTraversalProtected
            || host.IsQTEControlled
            || host.combatModule.NativeCombatActive)
        {
            return;
        }

        if (host.combatModule.HasUnfinishedStandingHit && Time.time < bellHitRecoveryDeadline)
        {
            return;
        }

        bellRouteStarted = true;
        host.actionCoordinator.CloseAction();
        host.StopAndClearMovement();
        host.actionCoordinator.RestoreRequest();
        host.combatModule.ClearActionParameters();

        if (TryFindBellExit(out Vector3 destination, out bellExitDoor))
        {
            bellExitPoint = destination;
            bellExitDeadline = Time.time + 6f;
            host.BeginPatrol();
            host.SetPatrolTarget(destination);
            if (host.Agent.SetDestination(destination) || host.Agent.hasPath)
            {
                return;
            }
        }

        BeginBellLook();
    }

    internal void RestartRouteAfterInterrupt()
    {
        bellRouteStarted = false;
        bellLooking = false;
        TryStartBellRoute();
    }

    internal void TickBellReaction()
    {
        if (!bellRouteStarted || host.IsQTEControlled || host.IsNavigationTraversalProtected)
        {
            return;
        }

        if (!bellLooking)
        {
            if (bellExitDoor == null
                || Time.time >= bellExitDeadline
                || host.Agent.CurrentPathState == PathAgentState.Failed
                || VillagerController.HorizontalDistanceForModule(host.transform.position, bellExitPoint) <= 0.45f)
            {
                BeginBellLook();
            }
            else if (!bellExitDoor.IsPassageReady
                && Vector3.Distance(host.transform.position, bellExitDoor.PassageCenter) < 1.8f)
            {
                bellExitDoor.TryOpenForAI(host.transform);
            }
        }

        if (!bellLooking)
        {
            return;
        }

        if (host.HasPendingHit || host.combatModule.HasUnfinishedStandingHit)
        {
            bellLookStarted = float.PositiveInfinity;
            return;
        }

        if (host.CurrentState != VillagerState.Idle)
        {
            host.BeginIdle();
        }

        if (!host.HasPhysicalEnemySupport())
        {
            bellLookStarted = float.PositiveInfinity;
            EnemyWindowTraversal traversal = host.ArchitectureReadSpecialTraversal;
            if (traversal != null)
            {
                traversal.TryBeginUnsupportedDrop();
            }

            return;
        }

        Vector3 heading = Vector3.ProjectOnPlane(bellDestination - host.transform.position, Vector3.up);
        if (heading.sqrMagnitude > 0.0001f)
        {
            Quaternion target = Quaternion.LookRotation(heading);
            Quaternion turn = Quaternion.RotateTowards(host.transform.rotation, target, 180f * Time.deltaTime);
            host.motionExecutor.CommitNormalOrientation(turn);
            if (Quaternion.Angle(turn, target) > 10f || host.ArchitectureReadActualHorizontalMovementSpeed > 0.12f)
            {
                bellLookStarted = float.PositiveInfinity;
                return;
            }
        }

        if (float.IsPositiveInfinity(bellLookStarted))
        {
            bellLookStarted = Time.time;
        }
    }

    internal void ResetForPool()
    {
        bellWithdrawing = false;
        bellRouteStarted = false;
        bellLooking = false;
        bellLookStarted = float.PositiveInfinity;
        bellExitDoor = null;
        bellDoors = null;
        bellSoundscape = null;
    }

    private bool TryFindBellExit(out Vector3 destination, out DoorController selectedDoor)
    {
        destination = default;
        selectedDoor = null;
        if (host.Agent == null
            || bellSoundscape == null
            || !bellSoundscape.HasInteriorCover(host.transform.position + Vector3.up * 1.65f, 4f))
        {
            return false;
        }

        float bestDistance = 14f * 14f;
        if (bellDoors == null)
        {
            return false;
        }

        for (int index = 0; index < bellDoors.Length; index++)
        {
            DoorController door = bellDoors[index];
            if (door == null || !door.isActiveAndEnabled || door.IsCombatLocked)
            {
                continue;
            }

            Vector3 center = door.PassageCenter;
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 probe = center + door.PassageNormal * (side * 1.15f);
                probe.y = door.transform.position.y;
                float distance = (probe - host.transform.position).sqrMagnitude;
                if (distance >= bestDistance
                    || !host.Agent.TryResolveReachableDestination(probe, out Vector3 point)
                    || Vector3.Distance(point, probe) > 1.3f
                    || bellSoundscape.HasInteriorCover(point + Vector3.up * 1.65f, 4f)
                    || !PursuitNavigationTopology.TryFindFirstPortal(host.transform.position, point, out DoorController firstDoor, out _)
                    || firstDoor != door)
                {
                    continue;
                }

                selectedDoor = door;
                destination = point;
                bestDistance = distance;
            }
        }

        return selectedDoor != null;
    }

    private void BeginBellLook()
    {
        bellExitDoor = null;
        host.ClearPatrolTarget();
        host.BeginIdle();
        bellLooking = true;
        bellLookStarted = float.PositiveInfinity;
    }
}
