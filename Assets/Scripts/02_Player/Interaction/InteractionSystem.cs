using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// 交互系统 — 统一管理所有 IInteractable 对象的注册与交互调度
/// 使用 Collider.ClosestPoint 计算距离（而非 transform.position），
/// 避免大体积碰撞体的中心点距离误判
/// </summary>
public static class InteractionSystem
{
    private static readonly List<IInteractable> registry = new List<IInteractable>();

    internal static void CopyRegistered(List<IInteractable> result)
    {
        result.Clear();
        foreach (IInteractable item in registry)
        {
            if (item is Component component && component != null && component.gameObject.activeInHierarchy)
            {
                result.Add(item);
            }
        }
    }
    public static void Register(IInteractable obj)
    {
        if (!registry.Contains(obj))
        {
            registry.Add(obj);
        }
    }

    public static void Unregister(IInteractable obj)
    {
        registry.Remove(obj);
    }

    static float GetDistance(IInteractable obj, Transform interactor)
    {
        Vector3 pos = interactor.position;
        if (obj is WindowBarricade cabinet)
        {
            return cabinet.InteractionDistance(pos);
        }
        if (obj is DestructibleWoodenBox box)
        {
            return box.GetMeleeDistance(interactor);
        }

        if (obj is VillageEntranceGate gate)
        {
            return Vector3.Distance(Vector3.ProjectOnPlane(gate.PromptPosition - pos, Vector3.up), Vector3.zero);
        }

        if (obj is VillageLadderSite ladder)
        {
            return Vector3.ProjectOnPlane(ladder.PromptPosition - pos, Vector3.up).magnitude;
        }

        if (obj is WindowTraversalPoint window)
        {
            Vector3 delta = window.OpeningCenterWorld - pos;
            delta.y = 0f;
            return delta.magnitude;
        }

        if (obj is StorageBoxController storage)
        {
            Vector3 delta = storage.GetInteractionPoint(pos) - pos;
            delta.y = 0f;
            return delta.magnitude;
        }

        if (obj is ItemPickup pickup && interactor.TryGetComponent<LeonItemPickup>(out _))
        {
            Vector3 delta = pickup.ContactPoint - pos;
            delta.y = 0f;
            return delta.magnitude;
        }

        var comp = obj as Component;
        if (comp == null)
        {
            return float.MaxValue;
        }

        var col = comp.GetComponent<Collider>();
        Vector3 closest;
        if (col != null)
        {
            closest = col.ClosestPoint(pos);
        }
        else
        {
            closest = comp.transform.position;
        }

        return Vector3.Distance(closest, pos);
    }

    public static void InteractNearby(Transform interactor)
    {
        var ladder = VillageLadderSite.FindAvailablePush(interactor);
        if (ladder != null)
        {
            ladder.Interact();
            return;
        }

        IInteractable best = null;
        float bestDist = float.MaxValue;
        for (int i = registry.Count - 1; i >= 0; i--)
        {
            var obj = registry[i];
            if (obj is null || !((Object)obj))
            {
                registry.RemoveAt(i);
                continue;
            }

            if (!obj.CanInteract(interactor))
            {
                continue;
            }

            float dist = GetDistance(obj, interactor);
            if (dist <= obj.InteractRange && dist < bestDist)
            {
                bestDist = dist;
                best = obj;
            }
        }

        global::IInteractable receiverValue2 = best;
        if (!global::System.Object.ReferenceEquals(receiverValue2, null))
        {
            receiverValue2.Interact();
        }
    }

    public static IInteractable FindNearby(Transform interactor, System.Predicate<IInteractable> accept = null)
    {
        var ladder = VillageLadderSite.FindAvailablePush(interactor);
        if (ladder != null && (accept == null || accept(ladder)))
        {
            return ladder;
        }

        IInteractable best = null;
        float bestDist = float.MaxValue;
        for (int i = registry.Count - 1; i >= 0; i--)
        {
            var obj = registry[i];
            if (obj is null || !((Object)obj))
            {
                registry.RemoveAt(i);
                continue;
            }

            if (!obj.CanInteract(interactor))
            {
                continue;
            }

            float dist = GetDistance(obj, interactor);
            if (dist <= obj.InteractRange && dist < bestDist && (accept == null || accept(obj)))
            {
                bestDist = dist;
                best = obj;
            }
        }

        return best;
    }
}
