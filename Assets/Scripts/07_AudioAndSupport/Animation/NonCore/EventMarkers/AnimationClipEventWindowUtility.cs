using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 由一对 Begin / End 原生动画事件解析出的时间区间窗口描述。
/// </summary>
public readonly struct NativeAnimationEventWindow
{
    private const float TimeEpsilon = 1e-6f;

    public readonly int SegmentIndex;
    public readonly float StartTime;
    public readonly float EndTime;
    public readonly float StartFrame;
    public readonly float EndFrame;
    public readonly string StringParameter;

    public NativeAnimationEventWindow(
        int segmentIndex,
        float startTime,
        float endTime,
        float startFrame,
        float endFrame,
        string stringParameter)
    {
        SegmentIndex = segmentIndex;
        StartTime = startTime;
        EndTime = endTime;
        StartFrame = startFrame;
        EndFrame = endFrame;
        if (stringParameter != null)
        {
            StringParameter = stringParameter;
        }
        else
        {
            StringParameter = string.Empty;
        }
    }

    /// <summary>
    /// 判断指定时间点（秒）是否落在该区间窗口内。
    /// </summary>
    public bool ContainsTime(float timeSeconds)
    {
        return timeSeconds >= StartTime - TimeEpsilon && timeSeconds <= EndTime + TimeEpsilon;
    }

    /// <summary>
    /// 判断给定时间区间（秒）是否与该窗口存在交集（用于时间步进扫掠与回放补全）。
    /// </summary>
    public bool OverlapsTimeRange(float rangeStartSeconds, float rangeEndSeconds)
    {
        float minTime = rangeStartSeconds;
        float maxTime = rangeEndSeconds;
        if (maxTime < minTime)
        {
            float swap = minTime;
            minTime = maxTime;
            maxTime = swap;
        }

        return maxTime >= StartTime - TimeEpsilon && minTime <= EndTime + TimeEpsilon;
    }
}

/// <summary>
/// 基于原生 AnimationEvent 缓存与查询成对 Begin / End 时间窗及单点事件时间的工具类。
/// </summary>
public static class AnimationClipEventWindowUtility
{
    private readonly struct WindowCacheKey : IEquatable<WindowCacheKey>
    {
        public readonly int ClipInstanceId;
        public readonly string BeginEventName;
        public readonly string EndEventName;

        public WindowCacheKey(int clipInstanceId, string beginEventName, string endEventName)
        {
            ClipInstanceId = clipInstanceId;
            if (beginEventName != null)
            {
                BeginEventName = beginEventName;
            }
            else
            {
                BeginEventName = string.Empty;
            }

            if (endEventName != null)
            {
                EndEventName = endEventName;
            }
            else
            {
                EndEventName = string.Empty;
            }
        }

        public bool Equals(WindowCacheKey other)
        {
            return ClipInstanceId == other.ClipInstanceId &&
                string.Equals(BeginEventName, other.BeginEventName, StringComparison.Ordinal) &&
                string.Equals(EndEventName, other.EndEventName, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            if (obj is WindowCacheKey)
            {
                WindowCacheKey other = (WindowCacheKey)obj;
                return Equals(other);
            }

            return false;
        }

        public override int GetHashCode()
        {
            int hash = ClipInstanceId;
            hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(BeginEventName);
            hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(EndEventName);
            return hash;
        }
    }

    private const float FallbackFrameRate = 60f;
    private static readonly Dictionary<WindowCacheKey, NativeAnimationEventWindow[]> cachedWindows =
        new Dictionary<WindowCacheKey, NativeAnimationEventWindow[]>();

    /// <summary>
    /// 从剪辑事件中获取按段号 intParameter 配对后的窗口列表（结果带静态缓存，零每帧分配）。
    /// </summary>
    public static NativeAnimationEventWindow[] GetWindows(
        AnimationClip clip,
        string beginEventName,
        string endEventName)
    {
        if (clip == null || string.IsNullOrEmpty(beginEventName) || string.IsNullOrEmpty(endEventName))
        {
            return Array.Empty<NativeAnimationEventWindow>();
        }

        int instanceId = clip.GetInstanceID();
        WindowCacheKey key = new WindowCacheKey(instanceId, beginEventName, endEventName);
        NativeAnimationEventWindow[] cached;
        if (cachedWindows.TryGetValue(key, out cached))
        {
            return cached;
        }

        NativeAnimationEventEntry[] entries = AnimationClipEventCursor.GetSortedEvents(clip);
        if (entries.Length == 0)
        {
            cached = Array.Empty<NativeAnimationEventWindow>();
            cachedWindows[key] = cached;
            return cached;
        }

        float frameRate = clip.frameRate;
        if (frameRate <= 0f)
        {
            frameRate = FallbackFrameRate;
        }

        Dictionary<int, NativeAnimationEventEntry> openBegins = new Dictionary<int, NativeAnimationEventEntry>();
        List<NativeAnimationEventWindow> windows = new List<NativeAnimationEventWindow>();

        for (int i = 0; i < entries.Length; i++)
        {
            NativeAnimationEventEntry entry = entries[i];
            if (string.Equals(entry.FunctionName, beginEventName, StringComparison.Ordinal))
            {
                openBegins[entry.IntParameter] = entry;
            }
            else if (string.Equals(entry.FunctionName, endEventName, StringComparison.Ordinal))
            {
                NativeAnimationEventEntry beginEntry;
                if (openBegins.TryGetValue(entry.IntParameter, out beginEntry))
                {
                    if (entry.Time >= beginEntry.Time)
                    {
                        string stringParam = beginEntry.StringParameter;
                        if (string.IsNullOrEmpty(stringParam))
                        {
                            stringParam = entry.StringParameter;
                        }

                        windows.Add(new NativeAnimationEventWindow(
                            entry.IntParameter,
                            beginEntry.Time,
                            entry.Time,
                            beginEntry.Time * frameRate,
                            entry.Time * frameRate,
                            stringParam));
                    }

                    openBegins.Remove(entry.IntParameter);
                }
            }
        }

        if (windows.Count == 0)
        {
            cached = Array.Empty<NativeAnimationEventWindow>();
            cachedWindows[key] = cached;
            return cached;
        }

        windows.Sort(CompareWindows);
        cached = windows.ToArray();
        cachedWindows[key] = cached;
        return cached;
    }

    /// <summary>
    /// 查找剪辑中指定事件第一次出现的时间（秒）。
    /// </summary>
    public static bool TryGetFirstEventTime(AnimationClip clip, string eventName, out float timeSeconds)
    {
        timeSeconds = 0f;
        if (clip == null || string.IsNullOrEmpty(eventName))
        {
            return false;
        }

        NativeAnimationEventEntry[] entries = AnimationClipEventCursor.GetSortedEvents(clip);
        for (int i = 0; i < entries.Length; i++)
        {
            if (string.Equals(entries[i].FunctionName, eventName, StringComparison.Ordinal))
            {
                timeSeconds = entries[i].Time;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 按事件名称与整数段号查找剪辑中第一次出现的事件时间（秒）。
    /// </summary>
    public static bool TryGetFirstEventTime(
        AnimationClip clip,
        string eventName,
        int intParameter,
        out float timeSeconds)
    {
        timeSeconds = 0f;
        if (clip == null || string.IsNullOrEmpty(eventName))
        {
            return false;
        }

        NativeAnimationEventEntry[] entries = AnimationClipEventCursor.GetSortedEvents(clip);
        for (int i = 0; i < entries.Length; i++)
        {
            NativeAnimationEventEntry entry = entries[i];
            if (entry.IntParameter == intParameter &&
                string.Equals(entry.FunctionName, eventName, StringComparison.Ordinal))
            {
                timeSeconds = entry.Time;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 判断指定时间点（秒）是否位于任意一段配对窗口内，并返回命中的段号。
    /// </summary>
    public static bool IsTimeInAnyWindow(
        AnimationClip clip,
        string beginEventName,
        string endEventName,
        float timeSeconds,
        out int segmentIndex)
    {
        segmentIndex = -1;
        NativeAnimationEventWindow[] windows = GetWindows(clip, beginEventName, endEventName);
        for (int i = 0; i < windows.Length; i++)
        {
            if (windows[i].ContainsTime(timeSeconds))
            {
                segmentIndex = windows[i].SegmentIndex;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 判断时间区间 [previousTimeSeconds, currentTimeSeconds] 是否与任意一段配对窗口相交，并返回命中的段号。
    /// </summary>
    public static bool DoesRangeOverlapAnyWindow(
        AnimationClip clip,
        string beginEventName,
        string endEventName,
        float previousTimeSeconds,
        float currentTimeSeconds,
        out int segmentIndex)
    {
        segmentIndex = -1;
        NativeAnimationEventWindow[] windows = GetWindows(clip, beginEventName, endEventName);
        for (int i = 0; i < windows.Length; i++)
        {
            if (windows[i].OverlapsTimeRange(previousTimeSeconds, currentTimeSeconds))
            {
                segmentIndex = windows[i].SegmentIndex;
                return true;
            }
        }

        return false;
    }

    internal static void InvalidateCache(AnimationClip clip)
    {
        if (clip == null)
        {
            return;
        }

        int instanceId = clip.GetInstanceID();
        List<WindowCacheKey> keysToRemove = null;
        foreach (KeyValuePair<WindowCacheKey, NativeAnimationEventWindow[]> entry in cachedWindows)
        {
            if (entry.Key.ClipInstanceId == instanceId)
            {
                if (keysToRemove == null)
                {
                    keysToRemove = new List<WindowCacheKey>();
                }

                keysToRemove.Add(entry.Key);
            }
        }

        if (keysToRemove != null)
        {
            for (int i = 0; i < keysToRemove.Count; i++)
            {
                cachedWindows.Remove(keysToRemove[i]);
            }
        }
    }

    internal static void ClearCache()
    {
        cachedWindows.Clear();
    }

    private static int CompareWindows(NativeAnimationEventWindow left, NativeAnimationEventWindow right)
    {
        int segmentOrder = left.SegmentIndex.CompareTo(right.SegmentIndex);
        if (segmentOrder != 0)
        {
            return segmentOrder;
        }

        return left.StartTime.CompareTo(right.StartTime);
    }
}
