using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 单个预制体的对象池。
/// 维护空闲列表和活跃列表，负责实例的创建、获取、回收和统计。
/// 不负责业务逻辑（掉落概率、特效选择等）。
/// </summary>
/// <remarks>预制件对象池宿主，负责既有实例租用、返还和重置协议；消费方必须遵守当前租用生命周期，不能让旧回调修改新一轮对象。</remarks>
public class PrefabPool
{
    // ═══════════════════ 配置 ═══════════════════
    private readonly GameObject prefab;
    private readonly Transform poolRoot;
    private readonly int maxSize;
    private readonly bool expandable;
    private readonly GameObjectPoolManager manager;
    // ═══════════════════ 实例集合 ═══════════════════
    private readonly List<GameObject> free = new List<GameObject>();
    private readonly List<GameObject> active = new List<GameObject>();
    private readonly Dictionary<int, int> activeIndices = new();
    // ═══════════════════ 统计 ═══════════════════
    private readonly bool affectsNavigation;
    private int totalCreated;
    private int peakActive;
    private int expandCount;
    private int rejectedGetCount;
    private int illegalReturnCount;
    // ═══════════════════ 属性 ═══════════════════
    public GameObject Prefab => prefab;
    public int TotalCreated => totalCreated;
    public int ActiveCount => active.Count;
    public int FreeCount => free.Count;
    public int PeakActive => peakActive;
    public int ExpandCount => expandCount;
    public int RejectedGetCount => rejectedGetCount;
    public int IllegalReturnCount => illegalReturnCount;

    // ═══════════════════ 构造 ═══════════════════
    public PrefabPool(GameObject prefab, Transform poolRoot, GameObjectPoolManager manager, int initialSize, int maxSize, bool expandable, bool affectsNavigation = true)
    {
        this.prefab = prefab;
        this.poolRoot = poolRoot;
        this.manager = manager;
        this.maxSize = Mathf.Max(1, maxSize);
        this.expandable = expandable;
        this.affectsNavigation = affectsNavigation;
        int initialCount;
        if (expandable)
        {
            initialCount = Mathf.Max(0, initialSize);
        }
        else
        {
            initialCount = Mathf.Clamp(initialSize, 0, this.maxSize);
        }

        for (int i = 0; i < initialCount; i++)
        {
            free.Add(CreateInstance());
        }
    }

    // ═══════════════════ 获取 ═══════════════════
    public GameObject Get(Vector3 position, Quaternion rotation, Transform parent)
    {
        GameObject instance = null;
        // 优先复用空闲对象
        while (free.Count > 0)
        {
            instance = free[free.Count - 1];
            free.RemoveAt(free.Count - 1);
            // 安全清理已被外部 Destroy 的空引用
            if (instance == null)
            {
                manager.ForgetInstance(instance.GetInstanceID());
                instance = null;
                continue;
            }

            break;
        }

        // 空闲池为空，尝试扩容
        if (instance == null)
        {
            int currentTotal = active.Count + free.Count;
            bool canExpand = expandable || currentTotal < maxSize;
            if (canExpand)
            {
                instance = CreateInstance();
                expandCount++;
            }
            else
            {
                rejectedGetCount++;
                Debug.LogWarning($"[Pool] 池已满且不可扩容: '{prefab.name}' " + $"(active={active.Count}, free={free.Count}, max={maxSize})");
                return null;
            }
        }

        // 标记为租用
        PooledObject pooled = manager.ReadInstance(instance);
        pooled.MarkRented();
        // 设置父节点
        if (parent != null)
        {
            instance.transform.SetParent(parent, false);
        }
        else
        {
            instance.transform.SetParent(poolRoot, false);
        }

        // 设置位置和旋转
        instance.transform.position = position;
        instance.transform.rotation = rotation;
        // 激活 GameObject
        if (affectsNavigation)
        {
            NavigationCollisionCache.InvalidateHierarchy(instance.transform);
        }
        instance.SetActive(true);
        // 调用所有 IPoolable.OnPoolGet()
        var poolables = pooled.GetPoolables();
        for (int i = 0; i < poolables.Count; i++)
        {
            poolables[i].OnPoolGet();
        }

        activeIndices.Add(instance.GetInstanceID(), active.Count);
        active.Add(instance);
        if (active.Count > peakActive)
        {
            peakActive = active.Count;
        }

        return instance;
    }

    // ═══════════════════ 回收 ═══════════════════
    public bool ReturnInstance(GameObject instance)
    {
        if (instance == null)
        {
            return false;
        }

        PooledObject pooled = manager.ReadInstance(instance);
        if (pooled == null || pooled.Pool != this || pooled.Manager != manager || !pooled.IsActive
            || !activeIndices.ContainsKey(instance.GetInstanceID()))
        {
            illegalReturnCount++;
            return false;
        }

        // 标记为已回收
        pooled.MarkReturned();
        // 调用所有 IPoolable.OnPoolReturn()
        var poolables = pooled.GetPoolables();
        for (int i = 0; i < poolables.Count; i++)
        {
            poolables[i].OnPoolReturn();
        }

        // 停用对象
        if (affectsNavigation)
        {
            NavigationCollisionCache.InvalidateHierarchy(instance.transform);
        }
        instance.SetActive(false);
        // 移回池根节点并重置局部变换
        instance.transform.SetParent(poolRoot, false);
        instance.transform.localPosition = Vector3.zero;
        instance.transform.localRotation = Quaternion.identity;
        // 从活跃列表移除，加入空闲列表
        RemoveActiveAt(activeIndices[instance.GetInstanceID()]);
        free.Add(instance);
        return true;
    }

    // ═══════════════════ 预热 ═══════════════════
    public void Prewarm(int count)
    {
        int target;
        if (expandable)
        {
            target = Mathf.Max(count, 0);
        }
        else
        {
            target = Mathf.Clamp(count, 0, maxSize);
        }

        int toCreate = target - (free.Count + active.Count);
        for (int i = 0; i < toCreate; i++)
        {
            free.Add(CreateInstance());
        }
    }

    // ═══════════════════ 强制回收所有 ═══════════════════
    public void ReturnAll()
    {
        for (int i = active.Count - 1; i >= 0; i--)
        {
            var instance = active[i];
            if (instance == null)
            {
                manager.ForgetInstance(active[i].GetInstanceID());
                RemoveActiveAt(i);
                continue;
            }

            ReturnInstance(instance);
        }
    }

    /// <summary>销毁池内全部活跃与空闲实例，供测试清理或场景卸载前调用。</summary>
    public void DestroyAll()
    {
        for (int i = active.Count - 1; i >= 0; i--)
        {
            GameObject instance = active[i];
            if (instance != null)
            {
                manager.ForgetInstance(instance.GetInstanceID());
                if (Application.isPlaying)
                {
                    Object.Destroy(instance);
                }
                else
                {
                    Object.DestroyImmediate(instance);
                }
            }
        }

        for (int i = free.Count - 1; i >= 0; i--)
        {
            GameObject instance = free[i];
            if (instance != null)
            {
                manager.ForgetInstance(instance.GetInstanceID());
                if (Application.isPlaying)
                {
                    Object.Destroy(instance);
                }
                else
                {
                    Object.DestroyImmediate(instance);
                }
            }
        }

        active.Clear();
        activeIndices.Clear();
        free.Clear();
    }

    // ═══════════════════ 统计 ═══════════════════
    public PoolStats GetStats()
    {
        // 清理空引用以获得准确计数
        CleanupNullReferences();
        return new PoolStats
        {
            totalCreated = totalCreated,
            activeCount = active.Count,
            freeCount = free.Count,
            peakActive = peakActive,
            expandCount = expandCount,
            rejectedGetCount = rejectedGetCount,
            illegalReturnCount = illegalReturnCount
        };
    }

    // ═══════════════════ 内部方法 ═══════════════════
    private GameObject CreateInstance()
    {
        var instance = Object.Instantiate(prefab, poolRoot, false);
        instance.transform.localPosition = Vector3.zero;
        instance.transform.localRotation = Quaternion.identity;
        instance.name = prefab.name + "_Pooled";
        if (affectsNavigation)
        {
            NavigationCollisionCache.InvalidateHierarchy(instance.transform);
        }
        instance.SetActive(false);
        // 添加身份组件
        var pooled = instance.AddComponent<PooledObject>();
        pooled.SourcePrefab = prefab;
        pooled.Manager = manager;
        pooled.Pool = this;
        manager.RegisterInstance(instance, pooled);
        // 自动检测并添加重置组件
        if (instance.GetComponent<Rigidbody>() != null)
        {
            instance.AddComponent<RigidbodyReset>();
        }

        if (instance.GetComponent<ParticleSystem>() != null || instance.GetComponentInChildren<ParticleSystem>(true) != null)
        {
            instance.AddComponent<ParticleSystemReset>();
        }

        totalCreated++;
        return instance;
    }

    private void RemoveActiveAt(int index)
    {
        activeIndices.Remove(active[index].GetInstanceID());
        int lastIndex = active.Count - 1;
        if (index < lastIndex)
        {
            GameObject moved = active[lastIndex];
            active[index] = moved;
            activeIndices[moved.GetInstanceID()] = index;
        }
        active.RemoveAt(lastIndex);
    }

    private void CleanupNullReferences()
    {
        for (int i = free.Count - 1; i >= 0; i--)
        {
            if (free[i] == null)
            {
                manager.ForgetInstance(free[i].GetInstanceID());
                free.RemoveAt(i);
            }
        }

        for (int i = active.Count - 1; i >= 0; i--)
        {
            if (active[i] == null)
            {
                manager.ForgetInstance(active[i].GetInstanceID());
                RemoveActiveAt(i);
            }
        }
    }
}

/// <summary>
/// 对象池统计信息
/// </summary>
public struct PoolStats
{
    public int totalCreated;
    public int activeCount;
    public int freeCount;
    public int peakActive;
    public int expandCount;
    public int rejectedGetCount;
    public int illegalReturnCount;
}
