using System.Collections.Generic;
using System.Collections.ObjectModel;
using UnityEngine;

/// <summary>每扇门独立持有双向队列和穿门方向锁，统一调度村民与挂载 EnemyDoorwayTraversal 的敌人。</summary>
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "门洞通行占用")]
internal sealed class DoorwayTraversalOccupancy
{
    private readonly DoorController door;
    private readonly List<IDoorwayTraversalParticipant> positiveDirection = new();
    private readonly List<IDoorwayTraversalParticipant> reverse = new();
    private readonly ReadOnlyCollection<IDoorwayTraversalParticipant> positiveDirectionView;
    private readonly ReadOnlyCollection<IDoorwayTraversalParticipant> reverseView;
    private int occupancyDirection;
    private readonly GameArchitecture.TraversalTokenRegistry lease = new GameArchitecture.TraversalTokenRegistry();
    private readonly Dictionary<IDoorwayTraversalParticipant, GameArchitecture.TraversalToken> memberToken = new();

    internal void OpenRelease()
    {
        ClearValue();
        lease.OpenRelease(door.GetInstanceID());
    }

    internal GameArchitecture.TraversalToken QueryToken(IDoorwayTraversalParticipant participant)
    {
        if (participant != null && memberToken.TryGetValue(participant, out var token))
        {
            return token;
        }
        else
        {
            return default;
        }
    }

    internal bool TraversalValid(GameArchitecture.TraversalToken token) => lease.Valid(token);

    internal bool ReleaseTraversal(GameArchitecture.TraversalToken token, GameArchitecture.ReleaseReason reason)
    {
        if (!lease.Valid(token))
        {
            return false;
        }

        IDoorwayTraversalParticipant target = null;
        foreach (var item in memberToken)
        {
            if (item.Value.Action == token.Action && item.Value.OccupancyId == token.OccupancyId)
            {
                target = item.Key;
                break;
            }
        }

        if (ReferenceEquals(target, null))
        {
            return false;
        }

        Release(target);
        return true;
    }

    private void ReleaseLease(IDoorwayTraversalParticipant participant)
    {
        if (participant != null && memberToken.TryGetValue(participant, out var token))
        {
            lease.Release(token, GameArchitecture.ReleaseReason.Cancel);
        }

        if (participant != null)
        {
            memberToken.Remove(participant);
        }
    }

    internal DoorwayTraversalOccupancy(DoorController door)
    {
        this.door = door;
        positiveDirectionView = positiveDirection.AsReadOnly();
        reverseView = reverse.AsReadOnly();
    }

    internal ReadOnlyCollection<IDoorwayTraversalParticipant> ReadQueue(int direction)
    {
        if (direction >= 0)
        {
            return positiveDirectionView;
        }
        else
        {
            return reverseView;
        }
    }

    private List<IDoorwayTraversalParticipant> Queue(int direction)
    {
        if (direction >= 0)
        {
            return positiveDirection;
        }
        else
        {
            return reverse;
        }
    }

    internal ReadOnlyCollection<IDoorwayTraversalParticipant> Register(IDoorwayTraversalParticipant participant, int direction)
    {
        CleanupInvalidate();
        var wait = Queue(direction);
        if (participant != null && participant.ParticipantTransform != null && !wait.Contains(participant))
        {
            float distance = HorizontalDistance(participant.ParticipantTransform.position, door.PassageCenter);
            int positionValue = wait.Count;
            for (int i = 0; i < wait.Count; i++)
            {
                if (wait[i] != null && wait[i].ParticipantTransform != null && distance < HorizontalDistance(wait[i].ParticipantTransform.position, door.PassageCenter))
                {
                    positionValue = i;
                    break;
                }
            }

            wait.Insert(positionValue, participant);
        }

        return ReadQueue(direction);
    }

    internal bool TryPromoteForwardBlocker(IDoorwayTraversalParticipant participant, IDoorwayTraversalParticipant blocker, int direction)
    {
        var wait = Queue(direction);
        if (wait.Count < 2 || !ReferenceEquals(wait[0], participant) || blocker == null || ReferenceEquals(blocker, participant) ||
            participant.ParticipantTransform == null || blocker.ParticipantTransform == null ||
            !wait.Contains(blocker) || blocker.IsCrossingDoorway || blocker.CurrentDoorway != door || blocker.DoorwaySourceSide != direction)
        {
            return false;
        }

        float selfDepth = Vector3.Dot(participant.ParticipantTransform.position - door.PassageCenter, door.PassageNormal) * direction;
        float blockerDepth = Vector3.Dot(blocker.ParticipantTransform.position - door.PassageCenter, door.PassageNormal) * direction;
        if (blockerDepth < -0.08f || blockerDepth + 0.1f >= selfDepth)
        {
            return false;
        }

        wait.Remove(blocker);
        wait.Insert(0, blocker);
        return true;
    }

    internal void QueueFirstYieldRow(IDoorwayTraversalParticipant participant, int direction)
    {
        CleanupInvalidate();
        var wait = Queue(direction);
        if (wait.Count <= 1 || !ReferenceEquals(wait[0], participant))
        {
            return;
        }

        wait.RemoveAt(0);
        wait.Add(participant);
    }

    internal bool DirectionAvailable(int direction)
    {
        CleanupDirection();
        return door != null && (occupancyDirection == 0 || occupancyDirection == direction);
    }

    internal GameArchitecture.ObjectIdentity TraversalIdentity => lease.Identity;

    internal GameArchitecture.TraversalRequestResult RequestTraversal(IDoorwayTraversalParticipant participant, int direction, GameArchitecture.RequestContext request)
    {
        if (participant == null || participant.ParticipantTransform == null || !participant.CurrentActionHandle.Valid || door == null || !door.isActiveAndEnabled)
        {
            return GameArchitecture.TraversalRequestResult.Reject(GameArchitecture.RejectionReason.ObjectHasInvalidate);
        }

        if (participant.IsTraversalParticipantDead)
        {
            return GameArchitecture.TraversalRequestResult.Reject(GameArchitecture.RejectionReason.HasDeath);
        }

        var reason = lease.ValidateRequest(request, participant.CurrentActionHandle);
        if (reason != GameArchitecture.RejectionReason.None)
        {
            return GameArchitecture.TraversalRequestResult.Reject(reason);
        }

        if (TryOccupancyCore(participant, direction))
        {
            return GameArchitecture.TraversalRequestResult.Accept(QueryToken(participant));
        }
        else
        {
            return GameArchitecture.TraversalRequestResult.Reject(GameArchitecture.RejectionReason.PermissionBeingOccupancy);
        }
    }

    internal bool TryOccupancy(IDoorwayTraversalParticipant participant, int direction)
    {
        global::GameArchitecture.ActionHandle action;
        if (participant != null)
        {
            action = participant.CurrentActionHandle;
        }
        else
        {
            action = default;
        }

        return RequestTraversal(participant, direction, new GameArchitecture.RequestContext("门洞兼容入口", action.Object, TraversalIdentity, action.Id)).HasAccept;
    }

    private bool TryOccupancyCore(IDoorwayTraversalParticipant participant, int direction)
    {
        if (!DirectionAvailable(direction))
        {
            return false;
        }

        var wait = Queue(direction);
        if (wait.Count == 0 || !ReferenceEquals(wait[0], participant))
        {
            return false;
        }

        if (!participant.CurrentActionHandle.Valid)
        {
            return false;
        }

        var token = lease.Register(participant.CurrentActionHandle);
        if (!token.Valid)
        {
            return false;
        }

        memberToken[participant] = token;
        occupancyDirection = direction;
        return true;
    }

    internal void Release(IDoorwayTraversalParticipant participant)
    {
        if (participant == null)
        {
            return;
        }

        positiveDirection.Remove(participant);
        reverse.Remove(participant);
        ReleaseLease(participant);
        CleanupDirection();
    }

    internal void CleanupInvalidate()
    {
        for (int i = positiveDirection.Count - 1; i >= 0; i--)
        {
            if (!Valid(positiveDirection[i], 1))
            {
                ReleaseLease(positiveDirection[i]);
                positiveDirection.RemoveAt(i);
            }
        }

        for (int i = reverse.Count - 1; i >= 0; i--)
        {
            if (!Valid(reverse[i], -1))
            {
                ReleaseLease(reverse[i]);
                reverse.RemoveAt(i);
            }
        }

        CleanupDirection();
    }

    private void CleanupDirection()
    {
        if (occupancyDirection == 0)
        {
            return;
        }

        foreach (var participant in Queue(occupancyDirection))
        {
            if (participant != null && participant.IsCrossingDoorway && Valid(participant, occupancyDirection))
            {
                return;
            }
        }

        occupancyDirection = 0;
    }

    private bool Valid(IDoorwayTraversalParticipant participant, int direction)
    {
        if (door == null || participant == null || participant.ParticipantTransform == null || !participant.IsTraversalParticipantActive || participant.IsTraversalParticipantDead || participant.CurrentDoorway != door || participant.DoorwaySourceSide != direction)
        {
            return false;
        }

        var route = participant.CurrentHouseThreeRoute;
        if (route != null && route.IsReady && route.entranceDoor == door && direction == EnemyDoorwayTraversal.ResolveDoor03ExteriorSourceSide(route) && route.IsOnInteriorSide(participant.ParticipantTransform.position, 0.16f))
        {
            return false;
        }

        if (participant.IsCrossingDoorway)
        {
            return true;
        }

        Vector3 offset = participant.ParticipantTransform.position - door.PassageCenter;
        offset.y = 0f;
        return Vector3.Dot(offset, door.PassageNormal) * direction >= -0.2f;
    }

    internal void ClearValue()
    {
        positiveDirection.Clear();
        reverse.Clear();
        occupancyDirection = 0;
        lease.Close();
        memberToken.Clear();
    }

    private static float HorizontalDistance(Vector3 first, Vector3 second)
    {
        first.y = second.y;
        return Vector3.Distance(first, second);
    }
}
