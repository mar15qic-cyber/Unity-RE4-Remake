using System.Collections.Generic;
using System.Collections.ObjectModel;
using UnityEngine;

/// <summary>每扇门独立持有双向队列和穿门方向锁，保留首次按距离插入的原规则。</summary>
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "门洞通行占用")]
internal sealed class DoorwayTraversalOccupancy
{
    private readonly DoorController door;
    private readonly List<VillagerController> positiveDirection = new();
    private readonly List<VillagerController> reverse = new();
    private readonly ReadOnlyCollection<VillagerController> positiveDirectionView;
    private readonly ReadOnlyCollection<VillagerController> reverseView;
    private int occupancyDirection;
    private readonly GameArchitecture.TraversalTokenRegistry lease = new GameArchitecture.TraversalTokenRegistry();
    private readonly Dictionary<VillagerController, GameArchitecture.TraversalToken> memberToken = new();
    internal void OpenRelease()
    {
        ClearValue();
        lease.OpenRelease(door.GetInstanceID());
    }

    internal GameArchitecture.TraversalToken QueryToken(VillagerController character)
    {
        if (memberToken.TryGetValue(character, out var /* 凭证。 */ token))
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

        VillagerController target = null;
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

    private void ReleaseLease(VillagerController character)
    {
        if (memberToken.TryGetValue(character, out var /* 凭证。 */ token))
        {
            lease.Release(token, GameArchitecture.ReleaseReason.Cancel);
        }

        memberToken.Remove(character);
    }

    internal DoorwayTraversalOccupancy(DoorController door)
    {
        this.door = door;
        positiveDirectionView = positiveDirection.AsReadOnly();
        reverseView = reverse.AsReadOnly();
    }

    internal ReadOnlyCollection<VillagerController> ReadQueue(int direction)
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

    private List<VillagerController> Queue(int direction)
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

    internal ReadOnlyCollection<VillagerController> Register(VillagerController character, int direction)
    {
        CleanupInvalidate();
        var wait = Queue(direction);
        if (!wait.Contains(character))
        {
            float distance = HorizontalDistance(character.transform.position, door.PassageCenter);
            int positionValue = wait.Count;
            for (int i = 0; i < wait.Count; i++)
            {
                if (wait[i] != null && distance < HorizontalDistance(wait[i].transform.position, door.PassageCenter))
                {
                    positionValue = i;
                    break;
                }
            }

            wait.Insert(positionValue, character);
        }

        return ReadQueue(direction);
    }

    internal bool TryPromoteForwardBlocker(VillagerController character, VillagerController blocker, int direction)
    {
        var wait = Queue(direction);
        if (wait.Count < 2 || wait[0] != character || blocker == null || blocker == character || !wait.Contains(blocker) || blocker.DoorwayTraverseMiddle || blocker.CurrentDoorway != door || blocker.DoorwaySourceSide != direction)
        {
            return false;
        }

        float selfDepth = Vector3.Dot(character.transform.position - door.PassageCenter, door.PassageNormal) * direction;
        float blockerDepth = Vector3.Dot(blocker.transform.position - door.PassageCenter, door.PassageNormal) * direction;
        if (blockerDepth < -0.08f || blockerDepth + 0.1f >= selfDepth)
        {
            return false;
        }

        wait.Remove(blocker);
        wait.Insert(0, blocker);
        return true;
    }

    internal void QueueFirstYieldRow(VillagerController character, int direction)
    {
        CleanupInvalidate();
        var wait = Queue(direction);
        if (wait.Count <= 1 || wait[0] != character)
        {
            return;
        }

        wait.RemoveAt(0);
        wait.Add(character);
    }

    internal bool DirectionAvailable(int direction)
    {
        CleanupDirection();
        return door != null && (occupancyDirection == 0 || occupancyDirection == direction);
    }

    internal GameArchitecture.ObjectIdentity TraversalIdentity => lease.Identity;

    internal GameArchitecture.TraversalRequestResult RequestTraversal(VillagerController character, int direction, GameArchitecture.RequestContext request)
    {
        if (character == null || character.actionCoordinator == null || door == null || !door.isActiveAndEnabled)
        {
            return GameArchitecture.TraversalRequestResult.Reject(GameArchitecture.RejectionReason.ObjectHasInvalidate);
        }

        if (character.IsDead)
        {
            return GameArchitecture.TraversalRequestResult.Reject(GameArchitecture.RejectionReason.HasDeath);
        }

        var reason = lease.ValidateRequest(request, character.actionCoordinator.CurrentHandle);
        if (reason != GameArchitecture.RejectionReason.None)
        {
            return GameArchitecture.TraversalRequestResult.Reject(reason);
        }

        if (TryOccupancyCore(character, direction))
        {
            return GameArchitecture.TraversalRequestResult.Accept(QueryToken(character));
        }
        else
        {
            return GameArchitecture.TraversalRequestResult.Reject(GameArchitecture.RejectionReason.PermissionBeingOccupancy);
        }
    }

    internal bool TryOccupancy(VillagerController character, int direction)
    {
        global::GameArchitecture.ActionHandle action;
        if (character != null && character.actionCoordinator != null)
        {
            action = character.actionCoordinator.CurrentHandle;
        }
        else
        {
            action = default;
        }

        return RequestTraversal(character, direction, new GameArchitecture.RequestContext("门洞兼容入口", action.Object, TraversalIdentity, action.Id)).HasAccept;
    }

    private bool TryOccupancyCore(VillagerController character, int direction)
    {
        if (!DirectionAvailable(direction))
        {
            return false;
        }

        var wait = Queue(direction);
        if (wait.Count == 0 || wait[0] != character)
        {
            return false;
        }

        if (character.actionCoordinator == null || !character.actionCoordinator.CurrentHandle.Valid)
        {
            return false;
        }

        var token = lease.Register(character.actionCoordinator.CurrentHandle);
        if (!token.Valid)
        {
            return false;
        }

        memberToken[character] = token;
        occupancyDirection = direction;
        return true;
    }

    internal void Release(VillagerController character)
    {
        positiveDirection.Remove(character);
        reverse.Remove(character);
        ReleaseLease(character);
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

        foreach (var character in Queue(occupancyDirection))
        {
            if (character != null && character.DoorwayTraverseMiddle && Valid(character, occupancyDirection))
            {
                return;
            }
        }

        occupancyDirection = 0;
    }

    private bool Valid(VillagerController character, int direction)
    {
        if (door == null || character == null || !character.isActiveAndEnabled || !character.IsActive || character.IsDead || character.CurrentDoorway != door || character.DoorwaySourceSide != direction)
        {
            return false;
        }

        var route = character.CurrentStairTraversal;
        if (route != null && route.IsReady && route.entranceDoor == door && direction == VillagerController.ResolveDoor03ExteriorSourceSide(route) && route.IsOnInteriorSide(character.transform.position, 0.16f))
        {
            return false;
        }

        if (character.DoorwayTraverseMiddle)
        {
            return true;
        }

        Vector3 offset = character.transform.position - door.PassageCenter;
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
