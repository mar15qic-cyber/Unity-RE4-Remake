using System;
using System.Collections.Generic;
using Pathfinding;
using UnityEngine;

/// <summary>本局敌群共享的 A* 节点空间查询与局部投影服务（按楼层评分，不把楼上目标吸附到楼下）。</summary>
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "导航查询服务")]
internal sealed class NavigationQueryService : IDisposable
{
    private readonly Dictionary<Vector2Int, List<GraphNode>> cellChild = new(1024);
    private readonly List<GraphNode> candidate = new(256);
    private readonly List<PathAgent> wait = new(32);
    private readonly ProjectionEntry[] projectionCache = new ProjectionEntry[64];
    private readonly Action<GraphNode> registerCallback;
    private AstarPath image;
    private NavGraph[] indexAtlas;
    private bool pendingRebuild = true, hasClose;
    private int cacheCursor, trimFrame = -1, trimCount;
    private readonly List<PathAgent> trimWait = new(32);
    private float nextCleanup;
    internal int Version { get; private set; }
    internal bool CanQuery => !hasClose && !pendingRebuild && image != null && image == AstarPath.active && ReferenceEquals(indexAtlas, image.graphs) && !image.isScanning;

    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "导航查询服务+投影项")]
    private struct ProjectionEntry
    {
        internal bool hasSet, success;
        internal uint region;
        internal Vector3 target, result;
        internal float radius, heightDifference, fallback, maximum, expired;
    }

    internal NavigationQueryService()
    {
        registerCallback = RegisterNode;
        AstarPath.OnGraphsUpdated += ImageHasChange;
        AstarPath.OnLatePostScan += ImageHasChange;
        Update();
    }

    private void ImageHasChange(AstarPath currentImage)
    {
        pendingRebuild = true;
        Version++;
    }

    internal void Invalidate()
    {
        pendingRebuild = true;
        Version++;
    }

    internal void Update()
    {
        if (hasClose)
        {
            return;
        }

        if (image != AstarPath.active || (image != null && !ReferenceEquals(indexAtlas, image.graphs)))
        {
            pendingRebuild = true;
        }

        if (pendingRebuild && AstarPath.active != null && !AstarPath.active.isScanning)
        {
            image = AstarPath.active;
            indexAtlas = image.graphs;
            cellChild.Clear();
            Array.Clear(projectionCache, 0, projectionCache.Length);
            if (image.graphs != null)
            {
                foreach (var singleImage in image.graphs)
                {
                    global::Pathfinding.NavGraph receiverValue1 = singleImage;
                    if (!global::System.Object.ReferenceEquals(receiverValue1, null))
                    {
                        receiverValue1.GetNodes(registerCallback);
                    }
                }
            }

            pendingRebuild = false;
            Version++;
            CombatPerformanceCounters.indexRebuildCount++;
        }

        if (Time.unscaledTime >= nextCleanup)
        {
            nextCleanup = Time.unscaledTime + 1f;
            NavigationCollisionCache.InvalidateHierarchy(null);
        }
    }

    private static Vector2Int Key(Vector3 position) => new(Mathf.FloorToInt(position.x / 2f), Mathf.FloorToInt(position.z / 2f));
    private void RegisterNode(GraphNode node)
    {
        if (node == null || !node.Walkable)
        {
            return;
        }

        var coordinate = Key((Vector3)node.position);
        if (!cellChild.TryGetValue(coordinate, out var /* 列表。 */ list))
        {
            cellChild.Add(coordinate, list = new List<GraphNode>(16));
        }

        list.Add(node);
    }

    internal bool RecoverCollection(Vector3 center, float radius, List<GraphNode> output)
    {
        output.Clear();
        if (!CanQuery)
        {
            return false;
        }

        Vector2Int minimum = Key(center - new Vector3(radius, 0, radius));
        Vector2Int maximum = Key(center + new Vector3(radius, 0, radius));
        for (int horizontal = minimum.x; horizontal <= maximum.x; horizontal++)
        {
            for (int vertical = minimum.y; vertical <= maximum.y; vertical++)
            {
                if (cellChild.TryGetValue(new Vector2Int(horizontal, vertical), out var /* 列表。 */ list))
                {
                    output.AddRange(list);
                }
            }
        }

        CombatPerformanceCounters.candidateNodeCount += output.Count;
        return true;
    }

    internal bool Projection(Vector3 target, uint region, float radius, float heightDifference, float fallback, float maximum, out Vector3 result)
    {
        result = target;
        if (!CanQuery)
        {
            return false;
        }

        using (CombatPerformanceCounters.projectionMarker.Auto())
        {
            for (int sequence = 0; sequence < projectionCache.Length; sequence++)
            {
                ref var item = ref projectionCache[sequence];
                if (item.hasSet && item.expired > Time.time && item.region == region && item.target.Equals(target) && item.radius == radius && item.heightDifference == heightDifference && item.fallback == fallback && item.maximum == maximum)
                {
                    result = item.result;
                    return item.success;
                }
            }

            RecoverCollection(target, radius, candidate);

            bool findTo = false, hasFallback = false;

            float best = float.PositiveInfinity, fallbackBest = float.PositiveInfinity;

            Vector3 bestPoint = target, fallbackPoint = target;
            foreach (var node in candidate)
            {
                if (node == null || node.Destroyed || !node.Walkable || node.Area != region)
                {
                    continue;
                }

                Vector3 point = (Vector3)node.position;

                float horizontalDifference = point.x - target.x, verticalDifference = point.z - target.z, heightDifferenceValue = Mathf.Abs(point.y - target.y);
                float planarDistanceSquared = horizontalDifference * horizontalDifference + verticalDifference * verticalDifference;
                if (planarDistanceSquared > radius * radius)
                {
                    continue;
                }

                if (heightDifferenceValue <= heightDifference)
                {
                    float partCount = planarDistanceSquared + heightDifferenceValue * heightDifferenceValue * 4f;
                    if (partCount < best)
                    {
                        best = partCount;
                        bestPoint = point;
                        findTo = true;
                    }
                }
                else
                {
                    float landDifference = target.y - point.y;
                    if (landDifference <= heightDifference || landDifference > fallback || point.y > maximum)
                    {
                        continue;
                    }

                    float partCount = planarDistanceSquared + landDifference * landDifference * .2f;
                    if (partCount < fallbackBest)
                    {
                        fallbackBest = partCount;
                        fallbackPoint = point;
                        hasFallback = true;
                    }
                }
            }

            bool success = findTo || hasFallback;
            if (findTo)
            {
                result = bestPoint;
            }
            else
            {
                if (hasFallback)
                {
                    result = fallbackPoint;
                }
                else
                {
                    result = target;
                }
            }

            projectionCache[cacheCursor++ % projectionCache.Length] = new ProjectionEntry
            {
                hasSet = true,
                success = success,
                region = region,
                target = target,
                result = result,
                radius = radius,
                heightDifference = heightDifference,
                fallback = fallback,
                maximum = maximum,
                expired = Time.time + .2f
            };
            if (cacheCursor == int.MaxValue)
            {
                cacheCursor = 0;
            }

            return success;
        }
    }

    internal void QueueUp(PathAgent agent)
    {
        if (hasClose || wait.Contains(agent))
        {
            return;
        }

        agent.pathfindingEnqueueTime = Time.time;
        wait.Add(agent);
    }

    internal void Revoke(PathAgent agent)
    {
        wait.Remove(agent);
        trimWait.Remove(agent);
    }

    // 普通请求在队尾轮转，超过等待阈值的请求优先于新的紧急请求。
    internal void CommitRequest()
    {
        if (!CanQuery)
        {
            return;
        }

        int count = 0;
        for (int countValue = wait.Count; countValue > 0 && wait.Count > 0 && count < 4; countValue--)
        {
            int selected = 0;
            for (int sequence = 0; sequence < wait.Count; sequence++)
            {
                var item = wait[sequence];
                if (item == null)
                {
                    selected = sequence;
                    break;
                }

                if (Time.time - item.pathfindingEnqueueTime >= .2f)
                {
                    selected = sequence;
                    break;
                }

                if (item.UrgentPathfinding)
                {
                    selected = sequence;
                }
            }

            var agent = wait[selected];
            wait.RemoveAt(selected);
            if (agent == null || !agent.isActiveAndEnabled || !agent.HasDestination || agent.isStopped)
            {
                continue;
            }

            if (!agent.TryCommitPathfinding())
            {
                wait.Add(agent);
                continue;
            }

            CombatPerformanceCounters.maximumQueueUpSeconds = Math.Max(CombatPerformanceCounters.maximumQueueUpSeconds, Time.time - agent.pathfindingEnqueueTime);
            count++;
        }
    }

    internal bool RequestTrim(PathAgent agent)
    {
        if (trimFrame != Time.frameCount)
        {
            trimFrame = Time.frameCount;
            trimCount = 0;
        }

        agent.latestTrimRequest = Time.time;
        if (!trimWait.Contains(agent))
        {
            trimWait.Add(agent);
        }

        while (trimWait.Count > 0 && (trimWait[0] == null || !trimWait[0].isActiveAndEnabled || trimWait[0].isStopped || Time.time - trimWait[0].latestTrimRequest > .2f))
        {
            trimWait.RemoveAt(0);
        }

        if (trimCount >= 2 || trimWait.Count == 0 || trimWait[0] != agent)
        {
            return false;
        }

        trimWait.RemoveAt(0);
        trimCount++;
        CombatPerformanceCounters.trimCount++;
        return true;
    }

    public void Dispose()
    {
        if (hasClose)
        {
            return;
        }

        hasClose = true;
        AstarPath.OnGraphsUpdated -= ImageHasChange;
        AstarPath.OnLatePostScan -= ImageHasChange;
        cellChild.Clear();
        wait.Clear();
        candidate.Clear();
        trimWait.Clear();
        NavigationCollisionCache.ClearValue();
    }
}
