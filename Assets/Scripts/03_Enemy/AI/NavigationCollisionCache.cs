using System;
using System.Collections.Generic;
using Pathfinding;
using UnityEngine;

/// <summary>导航射线与重叠检测的身份缓存（门/敌人/建筑分类），开关门状态与通行资格仍由调用方判定。</summary>
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "导航碰撞缓存")]
internal static class NavigationCollisionCache
{
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "导航碰撞缓存+条目")]
    private struct CacheEntry
    {
        [UnityEngine.Serialization.FormerlySerializedAs("父节点")]
        [UnityEngine.InspectorName("父节点")]
        public Transform parentNode;
        [UnityEngine.Serialization.FormerlySerializedAs("根节点")]
        [UnityEngine.InspectorName("根节点")]
        public Transform rootNode;
        [UnityEngine.Serialization.FormerlySerializedAs("敌人")]
        [UnityEngine.InspectorName("敌人")]
        public VillagerController enemy;
        [UnityEngine.Serialization.FormerlySerializedAs("玩家")]
        [UnityEngine.InspectorName("玩家")]
        public LeonController player;
        [UnityEngine.Serialization.FormerlySerializedAs("修饰")]
        [UnityEngine.InspectorName("修饰")]
        public RecastNavmeshModifier modifier;
        [UnityEngine.Serialization.FormerlySerializedAs("名称障碍")]
        [UnityEngine.InspectorName("名称障碍")]
        public bool nameObstacle;
    }

    private static readonly Dictionary<Collider, CacheEntry> cache = new(256);
    private static readonly List<Collider> pendingRemove = new(128);
    private static readonly bool[] layerObstacle = new bool[32];
    private static bool initialized;
    internal static int Version { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    internal static void ClearValue()
    {
        cache.Clear();
        pendingRemove.Clear();
        initialized = false;
        Version++;
    }

    internal static void InvalidateHierarchy(Transform root)
    {
        pendingRemove.Clear();
        foreach (var pair in cache)
        {
            if (pair.Key == null || !pair.Key.gameObject.activeInHierarchy || (root != null && pair.Key.transform.IsChildOf(root)))
            {
                pendingRemove.Add(pair.Key);
            }
        }

        foreach (var key in pendingRemove)
        {
            cache.Remove(key);
        }

        pendingRemove.Clear();
        Version++;
    }

    // 动态改名、改变祖先关系或增删导航修饰组件的入口应调用此方法。
    internal static void Invalidate(Collider collision)
    {
        if (!ReferenceEquals(collision, null))
        {
            cache.Remove(collision);
        }

        Version++;
    }

    private static CacheEntry Read(Collider collision)
    {
        if (!initialized)
        {
            for (int sequence = 0; sequence < 32; sequence++)
            {
                layerObstacle[sequence] = NameMatch(LayerMask.LayerToName(sequence));
            }

            initialized = true;
        }

        Transform position = collision.transform;
        if (cache.TryGetValue(collision, out var /* 当前缓存入口。 */ value) && value.parentNode == position.parent && value.rootNode == position.root)
        {
            CombatPerformanceCounters.categoryHit++;
            return value;
        }

        CombatPerformanceCounters.categoryMissed++;
        string nameValue = collision.name;
        value = new CacheEntry
        {
            parentNode = position.parent,
            rootNode = position.root,
            enemy = collision.GetComponentInParent<VillagerController>(),
            player = collision.GetComponentInParent<LeonController>(),
            modifier = collision.GetComponent<RecastNavmeshModifier>(),
            nameObstacle = NameMatch(nameValue)
        };
        cache[collision] = value;
        return value;
    }

    internal static void MarkerPoseChange() => Version++;
    internal static bool IsObstacle(Collider collision)
    {
        if (collision == null)
        {
            return false;
        }

        using (CombatPerformanceCounters.obstacleMarker.Auto())
        {
            var value = Read(collision);
            return (value.modifier != null && value.modifier.enabled && value.modifier.mode == RecastNavmeshModifier.Mode.UnwalkableSurface) || value.nameObstacle || layerObstacle[collision.gameObject.layer];
        }
    }

    internal static VillagerController Enemy(Collider collision)
    {
        if (collision != null)
        {
            return Read(collision).enemy;
        }
        else
        {
            return null;
        }
    }

    internal static LeonController Player(Collider collision)
    {
        if (collision != null)
        {
            return Read(collision).player;
        }
        else
        {
            return null;
        }
    }

    private static bool NameMatch(string name) => !string.IsNullOrEmpty(name) && (name.IndexOf("Foliage", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Bush", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Shrub", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Hedge", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Vegetation", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("植被", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("灌木", StringComparison.OrdinalIgnoreCase) >= 0);
}
