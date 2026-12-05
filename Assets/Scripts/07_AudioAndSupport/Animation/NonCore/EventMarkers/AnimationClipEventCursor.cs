using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 从 AnimationClip 预排序提取的单条只读事件快照，避免每次轮询调用 clip.events 产生堆内存分配。
/// </summary>
public readonly struct NativeAnimationEventEntry
{
    public readonly float Time;
    public readonly string FunctionName;
    public readonly int IntParameter;
    public readonly float FloatParameter;
    public readonly string StringParameter;
    public readonly UnityEngine.Object ObjectReferenceParameter;

    public NativeAnimationEventEntry(
        float time,
        string functionName,
        int intParameter,
        float floatParameter,
        string stringParameter,
        UnityEngine.Object objectReferenceParameter)
    {
        Time = time;
        if (functionName != null)
        {
            FunctionName = functionName;
        }
        else
        {
            FunctionName = string.Empty;
        }

        IntParameter = intParameter;
        FloatParameter = floatParameter;
        if (stringParameter != null)
        {
            StringParameter = stringParameter;
        }
        else
        {
            StringParameter = string.Empty;
        }

        ObjectReferenceParameter = objectReferenceParameter;
    }
}

/// <summary>
/// 用于手动 PlayableGraph（speed=0）或 AnimationClip.SampleAnimation 驱动场景的零 GC 事件触发游标。
/// 保证同一段正放过程中不漏发、不重复触发，倒播或 Seek 后静默重置等待再次正放经过时触发。
/// </summary>
public struct AnimationClipEventCursor
{
    private const float TimeEpsilon = 1e-6f;

    private static readonly Dictionary<int, NativeAnimationEventEntry[]> cachedClipEvents =
        new Dictionary<int, NativeAnimationEventEntry[]>();

    private static readonly Action<Action<NativeAnimationEventEntry>, NativeAnimationEventEntry> DirectActionInvoker =
        InvokeDirectCallback;

    private AnimationClip boundClip;
    private int nextEventIndex;
    private float lastTime;
    private bool hasLastTime;

    /// <summary>
    /// 在 Domain Reload 或关闭快速进播放时清空静态剪辑事件缓存。
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    public static void ClearCache()
    {
        cachedClipEvents.Clear();
        AnimationClipEventWindowUtility.ClearCache();
    }

    /// <summary>
    /// 失效指定剪辑的事件缓存与区间窗口缓存（供编辑器同步工具写入事件后调用）。
    /// </summary>
    public static void InvalidateCache(AnimationClip clip)
    {
        if (clip != null)
        {
            cachedClipEvents.Remove(clip.GetInstanceID());
        }

        AnimationClipEventWindowUtility.InvalidateCache(clip);
    }

    /// <summary>
    /// 重置游标内部状态。
    /// </summary>
    public void Reset()
    {
        boundClip = null;
        nextEventIndex = 0;
        lastTime = 0f;
        hasLastTime = false;
    }

    /// <summary>
    /// 静默跳转游标到指定时间点：跳过早于及等于该时间点的事件，不触发任何回调。
    /// </summary>
    public void Seek(AnimationClip clip, float timeSeconds)
    {
        boundClip = clip;
        lastTime = timeSeconds;
        hasLastTime = true;

        if (clip == null)
        {
            nextEventIndex = 0;
            return;
        }

        NativeAnimationEventEntry[] entries = GetSortedEvents(clip);
        nextEventIndex = FindFirstIndexAfter(entries, timeSeconds);
    }

    /// <summary>
    /// 沿正放时间区间推进游标并按顺序触发命中的事件。
    /// </summary>
    public int Advance(
        AnimationClip clip,
        float previousTimeSeconds,
        float currentTimeSeconds,
        Action<NativeAnimationEventEntry> onEvent)
    {
        return Advance(clip, previousTimeSeconds, currentTimeSeconds, onEvent, DirectActionInvoker);
    }

    /// <summary>
    /// 带泛型上下文参数的零闭包推进重载。
    /// </summary>
    public int Advance<TState>(
        AnimationClip clip,
        float previousTimeSeconds,
        float currentTimeSeconds,
        TState state,
        Action<TState, NativeAnimationEventEntry> onEvent)
    {
        if (clip == null)
        {
            Reset();
            return 0;
        }

        if (currentTimeSeconds < previousTimeSeconds)
        {
            Seek(clip, currentTimeSeconds);
            return 0;
        }

        NativeAnimationEventEntry[] entries = GetSortedEvents(clip);
        bool clipChanged = !ReferenceEquals(boundClip, clip);
        if (clipChanged)
        {
            boundClip = clip;
            if (!hasLastTime && previousTimeSeconds <= 0f)
            {
                nextEventIndex = 0;
            }
            else
            {
                nextEventIndex = FindFirstIndexAfter(entries, previousTimeSeconds);
            }
        }
        else if (hasLastTime && currentTimeSeconds < lastTime)
        {
            if (previousTimeSeconds <= 0f)
            {
                nextEventIndex = 0;
            }
            else
            {
                nextEventIndex = FindFirstIndexAfter(entries, previousTimeSeconds);
            }
        }

        int firedCount = 0;
        while (nextEventIndex < entries.Length)
        {
            NativeAnimationEventEntry entry = entries[nextEventIndex];
            if (entry.Time > currentTimeSeconds + TimeEpsilon)
            {
                break;
            }

            nextEventIndex++;
            firedCount++;
            if (onEvent != null)
            {
                onEvent(state, entry);
            }
        }

        lastTime = currentTimeSeconds;
        hasLastTime = true;
        return firedCount;
    }

    internal static NativeAnimationEventEntry[] GetSortedEvents(AnimationClip clip)
    {
        if (clip == null)
        {
            return Array.Empty<NativeAnimationEventEntry>();
        }

        int instanceId = clip.GetInstanceID();
        NativeAnimationEventEntry[] cached;
        if (cachedClipEvents.TryGetValue(instanceId, out cached))
        {
            return cached;
        }

        AnimationEvent[] rawEvents = clip.events;
        if (rawEvents == null || rawEvents.Length == 0)
        {
            cached = Array.Empty<NativeAnimationEventEntry>();
            cachedClipEvents[instanceId] = cached;
            return cached;
        }

        NativeAnimationEventEntry[] sorted = new NativeAnimationEventEntry[rawEvents.Length];
        for (int i = 0; i < rawEvents.Length; i++)
        {
            AnimationEvent raw = rawEvents[i];
            sorted[i] = new NativeAnimationEventEntry(
                raw.time,
                raw.functionName,
                raw.intParameter,
                raw.floatParameter,
                raw.stringParameter,
                raw.objectReferenceParameter);
        }

        // 使用稳定插入排序按时间升序排列，保留同时间点事件的原始定义顺序。
        for (int i = 1; i < sorted.Length; i++)
        {
            NativeAnimationEventEntry key = sorted[i];
            int j = i - 1;
            while (j >= 0 && sorted[j].Time > key.Time)
            {
                sorted[j + 1] = sorted[j];
                j--;
            }

            sorted[j + 1] = key;
        }

        cachedClipEvents[instanceId] = sorted;
        return sorted;
    }

    private static int FindFirstIndexAfter(NativeAnimationEventEntry[] entries, float timeSeconds)
    {
        float threshold = timeSeconds + TimeEpsilon;
        for (int i = 0; i < entries.Length; i++)
        {
            if (entries[i].Time > threshold)
            {
                return i;
            }
        }

        return entries.Length;
    }

    private static void InvokeDirectCallback(
        Action<NativeAnimationEventEntry> callback,
        NativeAnimationEventEntry entry)
    {
        if (callback != null)
        {
            callback(entry);
        }
    }
}
