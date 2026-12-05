using UnityEngine;

/// <summary>
/// 池化对象身份组件。
/// 由对象池在创建实例时自动添加，业务模块无需手动添加。
/// 通过此组件识别对象所属的池、原始预制体、租用状态和版本号。
/// </summary>
public class PooledObject : MonoBehaviour
{
    /// <summary>原始预制体引用</summary>
    [System.NonSerialized]
    public GameObject SourcePrefab;
    /// <summary>所属对象池管理器</summary>
    [System.NonSerialized]
    public GameObjectPoolManager Manager;
    /// <summary>所属预制体池</summary>
    [System.NonSerialized]
    public PrefabPool Pool;
    private int rentalVersion;
    private bool isActive;
    private readonly System.Collections.Generic.List<IPoolable> poolables = new System.Collections.Generic.List<IPoolable>(4);
    private bool poolableCacheReady, started;
    private void Start()
    {
        started = true;
        RebuildPoolableCache();
    }

    /// <summary>运行中新增或删除池化组件后显式调用，下次租用或回收前重建。</summary>
    internal void InvalidatePoolableCache() => poolableCacheReady = false;
    private void RebuildPoolableCache()
    {
        poolables.Clear();
        GetComponents(poolables);
        poolableCacheReady = started;
    }

    internal System.Collections.Generic.List<IPoolable> GetPoolables()
    {
        // 首次激活可能早于启动回调，使用列表查询仍不生成组件数组。
        if (!poolableCacheReady)
        {
            RebuildPoolableCache();
        }

        return poolables;
    }

    /// <summary>当前租用版本号，每次 Get 递增</summary>
    public int RentalVersion => rentalVersion;
    /// <summary>当前是否处于租用（活跃）状态</summary>
    public bool IsActive => isActive;

    /// <summary>标记为已租用，递增版本号</summary>
    public void MarkRented()
    {
        rentalVersion++;
        isActive = true;
    }

    /// <summary>标记为已回收</summary>
    public void MarkReturned()
    {
        isActive = false;
    }
}
