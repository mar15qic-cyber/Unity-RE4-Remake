using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 预热配置条目（Inspector 可配置）
/// </summary>
[System.Serializable]
public struct PrewarmConfig
{
    [Tooltip("要预热的预制体")]
    public GameObject prefab;
    [Tooltip("预热数量")]
    [Min(0)]
    public int prewarmCount;
    [Tooltip("该预制体池的最大容量")]
    [Min(1)]
    public int maxSize;
    /// <summary>达到上限后是否允许扩容。</summary>
    [Tooltip("达到上限后是否允许扩容")]
    public bool expandable;
}

/// <summary>
/// 通用 GameObject 对象池管理器。
/// 场景级单例（不跨场景存活），按预制体区分独立子池。
/// 只负责实例的获取、回收、延迟回收和预热，不负责任何业务逻辑。
/// </summary>
public class GameObjectPoolManager : Singleton<GameObjectPoolManager>
{
    protected override bool Persistent => false;

    /// <summary>未在预热列表中配置的预制体的默认最大容量。</summary>
    [Header("默认池配置")]
    [Tooltip("未在预热列表中配置的预制体的默认最大容量")]
    [Min(1)]
    [SerializeField]
    private int defaultMaxSize = 50;
    /// <summary>未在预热列表中配置的预制体是否默认允许扩容。</summary>
    [Tooltip("未在预热列表中配置的预制体是否默认允许扩容")]
    [SerializeField]
    private bool defaultExpandable = true;
    /// <summary>场景启动时预热的预制体列表。</summary>
    [Header("预热配置")]
    [Tooltip("场景启动时预热的预制体列表")]
    [SerializeField]
    private PrewarmConfig[] prewarmConfigs = new PrewarmConfig[0];
    // ═══════════════════ 内部状态 ═══════════════════
    private readonly Dictionary<int, PrefabPool> pools = new Dictionary<int, PrefabPool>();
    private Transform poolRoot;
    private readonly Dictionary<int, PooledObject> pooledInstances = new();

    internal void RegisterInstance(GameObject instance, PooledObject pooled)
    {
        pooledInstances[instance.GetInstanceID()] = pooled;
    }

    internal void ForgetInstance(int instanceId)
    {
        pooledInstances.Remove(instanceId);
    }

    internal PooledObject ReadInstance(GameObject instance)
    {
        if (pooledInstances.TryGetValue(instance.GetInstanceID(), out var pooled) && pooled != null)
        {
            return pooled;
        }
        return null;
    }

    private readonly List<DelayedReturn> delayedReturns = new List<DelayedReturn>(64);
    private struct DelayedReturn
    {
        internal PooledObject pooled;
        internal int version, earliestFrame;
        internal double due;
    }

    private void Update()
    {
        // 缩放时间在暂停时不会推进；即使零延时，也最早在登记后的下一帧回收。
        if (Time.timeScale <= 0f)
        {
            return;
        }

        double now = Time.timeAsDouble;
        for (int i = delayedReturns.Count - 1; i >= 0; i--)
        {
            DelayedReturn record = delayedReturns[i];
            bool expired = record.pooled == null || record.pooled.Manager != this || !record.pooled.IsActive || record.pooled.RentalVersion != record.version;
            if (!expired && (Time.frameCount < record.earliestFrame || now < record.due))
            {
                continue;
            }

            delayedReturns.RemoveAt(i);
            if (!expired)
            {
                Return(record.pooled.gameObject);
            }
        }
    }

    // ═══════════════════ 生命周期 ═══════════════════
    /// <summary>实现基类的 Awake 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    protected override void Awake()
    {
        base.Awake();
        poolRoot = new GameObject("GameObjectPool_Root").transform;
        poolRoot.SetParent(transform, false);
        poolRoot.localPosition = Vector3.zero;
    }

    void Start()
    {
        // 执行预热配置
        foreach (var config in prewarmConfigs)
        {
            if (config.prefab == null)
            {
                continue;
            }

            int key = config.prefab.GetInstanceID();
            if (pools.TryGetValue(key, out var /* 已有。 */ existing))
            {
                existing.Prewarm(config.prewarmCount);
            }
            else
            {
                int initial = Mathf.Min(config.prewarmCount, config.maxSize);
                var pool = new PrefabPool(config.prefab, poolRoot, this, initial, config.maxSize, config.expandable);
                pools.Add(key, pool);
            }
        }
    }

    /// <summary>实现基类的 OnDestroy 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    protected override void OnDestroy()
    {
        delayedReturns.Clear();
        // 强制回收所有活跃对象，避免协程访问已销毁对象
        foreach (var kvp in pools)
        {
            kvp.Value.ReturnAll();
        }

        pools.Clear();
        pooledInstances.Clear();
        base.OnDestroy();
    }

    // ═══════════════════ 公开接口 ═══════════════════
    /// <summary>
    /// 从池中获取一个实例。
    /// </summary>
    /// <param name="prefab">源预制体</param>
    /// <param name="position">世界坐标位置</param>
    /// <param name="rotation">旋转</param>
    /// <param name="parent">父节点（null 则放在池根节点下）</param>
    public GameObject Get(GameObject prefab, Vector3 position, Quaternion rotation, Transform parent = null)
    {
        if (prefab == null)
        {
            Debug.LogWarning("[Pool] Get 失败: prefab 为 null。");
            return null;
        }

        var pool = GetOrCreatePool(prefab);
        return pool.Get(position, rotation, parent);
    }

    /// <summary>
    /// 从池中获取一个实例并返回指定组件类型。
    /// </summary>
    public T Get</* 中文含义：由调用方指定的通用类型参数。 */ T>(GameObject prefab, Vector3 position, Quaternion rotation, Transform parent = null)
        where T : Component
    {
        var instance = Get(prefab, position, rotation, parent);
        if (instance == null)
        {
            return null;
        }

        return instance.GetComponent<T>();
    }

    /// <summary>
    /// 回收一个实例到其所属的池。
    /// 调用者无需传入 prefab，实例通过 PooledObject 组件自行识别所属池。
    /// </summary>
    public bool Return(GameObject instance)
    {
        if (instance == null)
        {
            Debug.LogWarning("[Pool] Return 失败: instance 为 null。");
            return false;
        }

        PooledObject pooled = ReadInstance(instance);
        if (pooled == null)
        {
            Debug.LogWarning($"[Pool] Return 被拒绝: '{instance.name}' 不是池化对象。");
            return false;
        }

        if (!pooled.IsActive || pooled.Manager != this || pooled.Pool == null)
        {
            // 已回收，安全拒绝（不输出警告避免噪音，这是合法的幂等调用场景）
            return false;
        }

        return pooled.Pool.ReturnInstance(instance);
    }

    /// <summary>
    /// 延迟回收一个实例。
    /// 使用租用版本号机制确保旧延迟任务不会回收已重新租用的对象。
    /// </summary>
    public bool ReturnDelayed(GameObject instance, float delay)
    {
        if (instance == null)
        {
            Debug.LogWarning("[Pool] ReturnDelayed 失败: instance 为 null。");
            return false;
        }

        PooledObject pooled = ReadInstance(instance);
        if (pooled == null)
        {
            Debug.LogWarning($"[Pool] ReturnDelayed 被拒绝: '{instance.name}' 不是池化对象。");
            return false;
        }

        if (!pooled.IsActive || pooled.Manager != this || pooled.Pool == null)
        {
            return false;
        }

        delayedReturns.Add(new DelayedReturn { pooled = pooled, version = pooled.RentalVersion, earliestFrame = Time.frameCount + 1, due = Time.timeAsDouble + Mathf.Max(0f, delay) });
        return true;
    }

    /// <summary>
    /// 预热指定预制体的池（幂等，多次调用只增不减）。
    /// </summary>
    public void Prewarm(GameObject prefab, int count)
    {
        if (prefab == null)
        {
            return;
        }

        var pool = GetOrCreatePool(prefab);
        pool.Prewarm(count);
    }

    /// <summary>销毁并移除指定预制件对应的对象池。</summary>
    public void ClearPool(GameObject prefab)
    {
        if (prefab == null)
        {
            return;
        }

        int key = prefab.GetInstanceID();
        if (pools.TryGetValue(key, out PrefabPool pool))
        {
            if (pool != null)
            {
                pool.DestroyAll();
            }

            pools.Remove(key);
        }
    }

    /// <summary>
    /// 获取指定预制体的池统计信息。
    /// </summary>
    public PoolStats GetStats(GameObject prefab)
    {
        if (prefab == null)
        {
            return default;
        }

        int key = prefab.GetInstanceID();
        if (pools.TryGetValue(key, out var /* 对象池。 */ pool))
        {
            return pool.GetStats();
        }

        return default;
    }

    // ═══════════════════ 内部方法 ═══════════════════
    internal PrefabPool GetVisualPool(GameObject prefab) => GetOrCreatePool(prefab, false);

    // 运行时挂点会随宿主销毁。按共享网格保留一份禁用模板，避免每次生成敌人都新建子池。
    internal PrefabPool GetDetachedVisualPool(GameObject source, Mesh sharedMesh, int limit)
    {
        if (source == null || sharedMesh == null || poolRoot == null || limit < 1)
        {
            return null;
        }
        int key = sharedMesh.GetInstanceID();
        if (!pools.TryGetValue(key, out var pool))
        {
            var template = Instantiate(source, poolRoot, false);
            template.SetActive(false);
            template.name = source.name + "_Detached";
            pool = new PrefabPool(template, poolRoot, this, 0, limit, false, false);
            pools.Add(key, pool);
        }
        return pool;
    }

    private PrefabPool GetOrCreatePool(GameObject prefab, bool affectsNavigation = true)
    {
        int key = prefab.GetInstanceID();
        if (!pools.TryGetValue(key, out var /* 对象池。 */ pool))
        {
            pool = new PrefabPool(prefab, poolRoot, this, 0, defaultMaxSize, defaultExpandable, affectsNavigation);
            pools.Add(key, pool);
        }

        return pool;
    }
}
