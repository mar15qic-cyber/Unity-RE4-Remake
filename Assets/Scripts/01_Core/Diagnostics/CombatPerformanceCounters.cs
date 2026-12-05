using Unity.Profiling;
using UnityEngine;

/// <summary>战斗与敌人导航的 Profiler 性能计数与采样埋点。</summary>
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "战斗性能计数")]
internal static class CombatPerformanceCounters
{
    internal static long snapshotCount, categoryHit, categoryMissed, candidateNodeCount, indexRebuildCount;
    internal static long pathfindingCommit, pathfindingCancel, pathExpandCapacity, physicsQueryCount, trimCount, traversalCacheHit;
    internal static double maximumQueueUpSeconds;
    internal static readonly ProfilerMarker snapshotMarker = new("战斗诊断.采集快照");
    internal static readonly ProfilerMarker obstacleMarker = new("敌人导航.障碍分类");
    internal static readonly ProfilerMarker projectionMarker = new("敌人导航.局部投影");
    internal static readonly ProfilerMarker pathMarker = new("敌人导航.接收路径");
    internal static readonly ProfilerMarker trimMarker = new("敌人导航.裁剪检测");
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    internal static void Reset()
    {
        snapshotCount = categoryHit = categoryMissed = candidateNodeCount = indexRebuildCount = 0;
        pathfindingCommit = pathfindingCancel = pathExpandCapacity = physicsQueryCount = trimCount = traversalCacheHit = 0;
        maximumQueueUpSeconds = 0;
    }
}
