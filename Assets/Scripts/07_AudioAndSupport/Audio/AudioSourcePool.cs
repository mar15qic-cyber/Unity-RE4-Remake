using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 播放句柄：绑定一次播放的完整生命周期
/// 通过句柄编号防止旧计时任务误回收新播放
/// </summary>
public struct AudioPlayHandle
{
    /// <summary>全局递增的句柄编号</summary>
    public readonly int handleId;
    /// <summary>关联的 AudioSource</summary>
    public readonly AudioSource source;
    /// <summary>关联的事件数据</summary>
    public readonly AudioEventData eventData;
    /// <summary>是否已失效</summary>
    public bool IsValid => source != null && handleId > 0 && AudioManager.IsValidHandle(handleId);

    public AudioPlayHandle(int id, AudioSource src, AudioEventData data)
    {
        handleId = id;
        source = src;
        eventData = data;
    }
}

/// <summary>
/// 三维音源对象池：复用 AudioSource，避免每次播放都新建和销毁 GameObject
/// 使用播放句柄系统保证每次 Acquire 最多对应一次 Release
/// </summary>
public class AudioSourcePool
{
    private readonly List<AudioSource> pool = new List<AudioSource>();
    private readonly List<PooledSource> active = new List<PooledSource>();
    private readonly Transform poolRoot;
    private readonly int initialSize;
    private readonly int maxSize;
    private readonly System.Action<int> handleReleased;
    private bool poolPaused;
    /// <summary>
    /// 池化的音源及其播放句柄信息
    /// </summary>
    public class PooledSource
    {
        public AudioSource source;
        public int handleId;
        public AudioEventData eventData;
        public bool isReleased;
        public bool isLoop;
        public float eventVolume = 1f;
        public AudioCategory category = AudioCategory.SFX;
        public bool pausedBySystem;
    }

    /// <summary>
    /// 构造对象池
    /// </summary>
    public AudioSourcePool(Transform root, int initialSize, int maxSize, System.Action<int> handleReleased = null)
    {
        this.poolRoot = root;
        this.initialSize = Mathf.Max(1, initialSize);
        this.maxSize = Mathf.Max(this.initialSize, maxSize);
        this.handleReleased = handleReleased;
        for (int i = 0; i < this.initialSize; i++)
        {
            pool.Add(CreateSource());
        }
    }

    /// <summary>
    /// 从池中获取一个 AudioSource，返回包含句柄的 PooledSource
    /// </summary>
    public PooledSource Acquire(Vector3 position, AudioEventData eventData, int handleId)
    {
        AudioSource source = null;
        PooledSource oldPs = null;
        // 优先从空闲池中取
        if (pool.Count > 0)
        {
            source = pool[pool.Count - 1];
            pool.RemoveAt(pool.Count - 1);
        }
        // 空闲池为空但未达上限，新建一个
        else if (active.Count + pool.Count < maxSize)
        {
            source = CreateSource();
        }
        // 已达上限，抢占优先级最低的活跃源
        else
        {
            oldPs = FindLowestPriorityActive();
            if (oldPs != null)
            {
                source = oldPs.source;
                // 结算旧事件：使旧句柄失效
                oldPs.isReleased = true;
                global::AudioEventData receiverValue1 = oldPs.eventData;
                if (!global::System.Object.ReferenceEquals(receiverValue1, null))
                {
                    receiverValue1.OnPlayFinished();
                }

                global::System.Action<int> receiverValue2 = handleReleased;
                if (!global::System.Object.ReferenceEquals(receiverValue2, null))
                {
                    receiverValue2.Invoke(oldPs.handleId);
                }

                active.Remove(oldPs);
                source.Stop();
            }
        }

        if (source == null)
        {
            return null;
        }

        source.transform.position = position;
        source.gameObject.SetActive(true);
        var ps = new PooledSource
        {
            source = source,
            handleId = handleId,
            eventData = eventData,
            isReleased = false
        };
        active.Add(ps);
        return ps;
    }

    /// <summary>
    /// 通过句柄回收 AudioSource（幂等，同一句柄只能回收一次）
    /// </summary>
    public bool Release(int handleId)
    {
        for (int i = 0; i < active.Count; i++)
        {
            var ps = active[i];
            if (ps.handleId == handleId && !ps.isReleased)
            {
                ps.isReleased = true;
                global::AudioEventData receiverValue3 = ps.eventData;
                if (!global::System.Object.ReferenceEquals(receiverValue3, null))
                {
                    receiverValue3.OnPlayFinished();
                }

                global::System.Action<int> receiverValue4 = handleReleased;
                if (!global::System.Object.ReferenceEquals(receiverValue4, null))
                {
                    receiverValue4.Invoke(ps.handleId);
                }

                DoRelease(ps.source);
                active.RemoveAt(i);
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 回收指定 AudioSource（仅用于 RecycleFinished，内部检查有效性）
    /// </summary>
    public void RecycleFinished()
    {
        if (poolPaused)
        {
            return;
        }

        for (int i = active.Count - 1; i >= 0; i--)
        {
            var ps = active[i];
            if (ps.source == null)
            {
                global::AudioEventData receiverValue5 = ps.eventData;
                if (!global::System.Object.ReferenceEquals(receiverValue5, null))
                {
                    receiverValue5.OnPlayFinished();
                }

                global::System.Action<int> receiverValue6 = handleReleased;
                if (!global::System.Object.ReferenceEquals(receiverValue6, null))
                {
                    receiverValue6.Invoke(ps.handleId);
                }

                active.RemoveAt(i);
                continue;
            }

            if (!ps.source.isPlaying && !ps.source.loop && !ps.isReleased)
            {
                ps.isReleased = true;
                global::AudioEventData receiverValue7 = ps.eventData;
                if (!global::System.Object.ReferenceEquals(receiverValue7, null))
                {
                    receiverValue7.OnPlayFinished();
                }

                global::System.Action<int> receiverValue8 = handleReleased;
                if (!global::System.Object.ReferenceEquals(receiverValue8, null))
                {
                    receiverValue8.Invoke(ps.handleId);
                }

                DoRelease(ps.source);
                active.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// 停止并回收所有活跃音源，使所有句柄失效
    /// </summary>
    public void ReleaseAll()
    {
        poolPaused = false;
        for (int i = 0; i < active.Count; i++)
        {
            var ps = active[i];
            if (ps.source != null)
            {
                ps.source.Stop();
                ps.source.clip = null;
                ps.source.gameObject.SetActive(false);
                ps.source.transform.SetParent(poolRoot, false);
                pool.Add(ps.source);
            }

            ps.isReleased = true;
            global::AudioEventData receiverValue9 = ps.eventData;
            if (!global::System.Object.ReferenceEquals(receiverValue9, null))
            {
                receiverValue9.OnPlayFinished();
            }

            global::System.Action<int> receiverValue10 = handleReleased;
            if (!global::System.Object.ReferenceEquals(receiverValue10, null))
            {
                receiverValue10.Invoke(ps.handleId);
            }
        }

        active.Clear();
    }

    /// <summary>
    /// 暂停所有匹配条件的活跃音源。暂停后 RecycleFinished 不会回收任何音源，
    /// 防止被暂停的非循环音效因 isPlaying==false 被提前回收。
    /// </summary>
    public void PauseActive(System.Func<AudioCategory, bool> shouldPause)
    {
        if (poolPaused)
        {
            return;
        }

        poolPaused = true;
        for (int i = 0; i < active.Count; i++)
        {
            var ps = active[i];
            if (ps.isReleased || ps.source == null)
            {
                continue;
            }

            if (!shouldPause(ps.category))
            {
                continue;
            }

            if (ps.source.isPlaying)
            {
                ps.pausedBySystem = true;
                ps.source.Pause();
            }
        }
    }

    /// <summary>
    /// 恢复所有被 PauseActive 暂停的音源，从原播放进度继续。
    /// </summary>
    public void ResumePaused()
    {
        if (!poolPaused)
        {
            return;
        }

        poolPaused = false;
        for (int i = 0; i < active.Count; i++)
        {
            var ps = active[i];
            if (!ps.pausedBySystem)
            {
                continue;
            }

            ps.pausedBySystem = false;
            if (ps.source != null)
            {
                ps.source.UnPause();
            }
        }
    }

    /// <summary>
    /// 清理所有资源
    /// </summary>
    public void Dispose()
    {
        ReleaseAll();
        for (int i = 0; i < pool.Count; i++)
        {
            if (pool[i] != null && pool[i].gameObject != null)
            {
                if (Application.isPlaying)
                {
                    Object.Destroy(pool[i].gameObject);
                }
                else
                {
                    Object.DestroyImmediate(pool[i].gameObject);
                }
            }
        }

        pool.Clear();
    }

    /// <summary>获取当前活跃音源数量</summary>
    public int ActiveCount => active.Count;
    /// <summary>获取空闲池大小</summary>
    public int PoolCount => pool.Count;

    /// <summary>
    /// 获取活跃音源的句柄列表（用于外部验证）
    /// </summary>
    public List<int> GetActiveHandles()
    {
        var handles = new List<int>();
        CopyActiveHandles(handles, null, false);
        return handles;
    }

    public List<int> GetActiveHandles(AudioEventData eventData)
    {
        var handles = new List<int>();
        CopyActiveHandles(handles, eventData);
        return handles;
    }

    internal void CopyActiveHandles(List<int> handles, AudioEventData eventData, bool filterEvent = true)
    {
        handles.Clear();
        for (int index = 0; index < active.Count; index++)
        {
            PooledSource source = active[index];
            if (!source.isReleased && (!filterEvent || source.eventData == eventData))
            {
                handles.Add(source.handleId);
            }
        }
    }

    public void ForEachActive(System.Action<PooledSource> action)
    {
        if (action == null)
        {
            return;
        }

        for (int i = 0; i < active.Count; i++)
        {
            if (!active[i].isReleased)
            {
                action(active[i]);
            }
        }
    }

    private void DoRelease(AudioSource source)
    {
        if (source == null)
        {
            return;
        }

        source.Stop();
        source.clip = null;
        source.outputAudioMixerGroup = null;
        source.gameObject.SetActive(false);
        source.transform.SetParent(poolRoot, false);
        source.transform.localPosition = Vector3.zero;
        if (pool.Count >= maxSize)
        {
            Object.Destroy(source.gameObject);
        }
        else
        {
            pool.Add(source);
        }
    }

    private AudioSource CreateSource()
    {
        var go = new GameObject("AudioPool_Source");
        go.transform.SetParent(poolRoot, false);
        go.transform.localPosition = Vector3.zero;
        go.SetActive(false);
        var source = go.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 1f;
        return source;
    }

    private PooledSource FindLowestPriorityActive()
    {
        if (active.Count == 0)
        {
            return null;
        }

        PooledSource lowest = null;
        int lowestPriority = int.MinValue;
        foreach (var ps in active)
        {
            if (ps.isReleased || ps.source == null)
            {
                continue;
            }

            // 非循环的优先抢占
            if (ps.source.loop)
            {
                continue;
            }

            if (ps.source.priority > lowestPriority)
            {
                lowestPriority = ps.source.priority;
                lowest = ps;
            }
        }

        // 如果没有非循环的，就抢占最低优先级的
        if (lowest == null)
        {
            foreach (var ps in active)
            {
                if (ps.isReleased || ps.source == null)
                {
                    continue;
                }

                if (ps.source.priority > lowestPriority)
                {
                    lowestPriority = ps.source.priority;
                    lowest = ps;
                }
            }
        }

        return lowest;
    }
}
