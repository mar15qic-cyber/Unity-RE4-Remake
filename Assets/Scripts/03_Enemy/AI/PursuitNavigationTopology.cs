using System.Collections.Generic;
using Pathfinding;
using UnityEngine;

/// <summary>
/// 从现有寻路图和全部门洞自动构建追击区域拓扑。
/// 构建时临时把门洞附近节点视为区域切口，再对剩余节点做连通分区。
/// 因此房间归属来自真实寻路连通关系，而不是门法线的无限平面或
/// 敌人与目标之间恰好穿过门洞的直线。
/// </summary>
public static class PursuitNavigationTopology
{
    private sealed class PortalLink
    {
        public DoorController door;
        public int positiveRegion;
        public int negativeRegion;
        public int GetOtherRegion(int region)
        {
            if (region == positiveRegion)
            {
                return negativeRegion;
            }

            if (region == negativeRegion)
            {
                return positiveRegion;
            }

            return -1;
        }

        public int GetSideForRegion(int region)
        {
            if (region == positiveRegion)
            {
                return 1;
            }

            if (region == negativeRegion)
            {
                return -1;
            }

            return 0;
        }
    }

    private static readonly List<GraphNode> nodes = new();
    private static readonly List<DoorController> doors = new();
    private static readonly HashSet<GraphNode> gateNodes = new();
    private static readonly Dictionary<GraphNode, DoorController> gateNodeOwners = new();
    private static readonly Dictionary<GraphNode, int> nodeRegions = new();
    private static readonly Dictionary<int, List<PortalLink>> regionLinks = new();
    private static readonly Dictionary<DoorController, PortalLink> doorLinks = new();
    private static readonly Queue<GraphNode> nodeQueue = new();
    private static readonly Queue<int> regionQueue = new();
    private static readonly HashSet<int> visitedRegions = new();
    private static readonly Dictionary<int, int> previousRegions = new();
    private static readonly Dictionary<int, PortalLink> previousLinks = new();
    private static readonly HitQueryBuffer regionSupportQueries = new();
    private static AstarPath builtAstar;
    private static bool topologyReady;
    private static bool buildingTopology;
    private static int regionCount;
    public static bool IsReady
    {
        get
        {
            EnsureBuilt();
            return topologyReady;
        }
    }

    public static int RegionCount
    {
        get
        {
            EnsureBuilt();
            return regionCount;
        }
    }

    public static void Invalidate()
    {
        topologyReady = false;
        builtAstar = null;
        regionCount = 0;
        nodes.Clear();
        doors.Clear();
        gateNodes.Clear();
        gateNodeOwners.Clear();
        nodeRegions.Clear();
        regionLinks.Clear();
        doorLinks.Clear();
    }

    public static bool TryGetRegion(Vector3 point, out int region)
    {
        region = -1;
        if (!EnsureBuilt() || AstarPath.active == null)
        {
            return false;
        }

        NNInfo nearest = AstarPath.active.GetNearest(point, NearestNodeConstraint.Walkable);
        if (nearest.node == null)
        {
            return false;
        }

        if (!nodeRegions.TryGetValue(nearest.node, out region) && gateNodeOwners.TryGetValue(nearest.node, out DoorController /* 通行口门。 */ gateDoor) && doorLinks.TryGetValue(gateDoor, out PortalLink /* 通行口连接。 */ gateLink))
        {
            float side = Vector3.Dot(point - gateDoor.PassageCenter, gateDoor.PassageNormal);
            if (Mathf.Abs(side) > 0.03f)
            {
                if (side >= 0f)
                {
                    region = gateLink.positiveRegion;
                }
                else
                {
                    region = gateLink.negativeRegion;
                }
            }
        }

        if (region < 0 && !TryFindNearestRegion(point, out region))
        {
            return false;
        }

        // 最近节点只是位置投影，不是门两侧归属的最终事实。薄墙、门槛
        // 或门外狭窄地面会让室外点的最近节点落到门内，二号门正是因此
        // 长期不触发出屋刷新。仅在当前区域直接连接的有限门洞附近，按
        // 门平面真实侧别纠正；不会把远处无关建筑的无限平面用于分区。
        if (TryCorrectRegionByNearbyPortal(point, region, out int /* 校正后的区域。 */ correctedRegion))
        {
            region = correctedRegion;
        }

        return region >= 0;
    }

    public static bool TryResolveRegions(Vector3 source, Vector3 destination, out int sourceRegion, out int destinationRegion)
    {
        sourceRegion = -1;
        destinationRegion = -1;
        return TryGetRegion(source, out sourceRegion) && TryGetRegion(destination, out destinationRegion);
    }

    public static bool TryFindFirstPortal(Vector3 source, Vector3 destination, out DoorController passageDoor, out int sourceSide)
    {
        passageDoor = null;
        sourceSide = 0;
        if (!TryResolveRegions(source, destination, out int /* 来源区域。 */ sourceRegion, out int /* 目的地区域。 */ destinationRegion))
        {
            return false;
        }

        return TryFindFirstPortal(sourceRegion, destinationRegion, out passageDoor, out sourceSide);
    }

    public static bool TryFindFirstPortal(int sourceRegion, int destinationRegion, out DoorController passageDoor, out int sourceSide)
    {
        passageDoor = null;
        sourceSide = 0;
        if (!EnsureBuilt() || sourceRegion < 0 || destinationRegion < 0 || sourceRegion == destinationRegion)
        {
            return false;
        }

        regionQueue.Clear();
        visitedRegions.Clear();
        previousRegions.Clear();
        previousLinks.Clear();
        regionQueue.Enqueue(sourceRegion);
        visitedRegions.Add(sourceRegion);
        while (regionQueue.Count > 0)
        {
            int currentRegion = regionQueue.Dequeue();
            if (!regionLinks.TryGetValue(currentRegion, out List<PortalLink> /* 连接集合。 */ links))
            {
                continue;
            }

            for (int index = 0; index < links.Count; index++)
            {
                PortalLink link = links[index];
                if (link == null || link.door == null || !link.door.isActiveAndEnabled)
                {
                    continue;
                }

                int nextRegion = link.GetOtherRegion(currentRegion);
                if (nextRegion < 0 || !visitedRegions.Add(nextRegion))
                {
                    continue;
                }

                previousRegions[nextRegion] = currentRegion;
                previousLinks[nextRegion] = link;
                if (nextRegion == destinationRegion)
                {
                    int routeRegion = destinationRegion;
                    PortalLink firstLink = link;
                    while (previousRegions.TryGetValue(routeRegion, out int /* 前一次区域。 */ previousRegion) && previousRegion != sourceRegion)
                    {
                        firstLink = previousLinks[previousRegion];
                        routeRegion = previousRegion;
                    }

                    passageDoor = firstLink.door;
                    sourceSide = firstLink.GetSideForRegion(sourceRegion);
                    return passageDoor != null && sourceSide != 0;
                }

                regionQueue.Enqueue(nextRegion);
            }
        }

        return false;
    }

    public static bool AreRegionsDirectlyConnected(int firstRegion, int secondRegion)
    {
        if (!EnsureBuilt() || firstRegion < 0 || secondRegion < 0 || !regionLinks.TryGetValue(firstRegion, out List<PortalLink> /* 连接集合。 */ links))
        {
            return false;
        }

        for (int index = 0; index < links.Count; index++)
        {
            PortalLink link = links[index];
            if (link != null && link.door != null && link.GetOtherRegion(firstRegion) == secondRegion)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 确认玩家已在门洞以外落到新区域，允许跳落或翻窗更新区域。
    /// 门附近、悬空、跨墙投影和跨层投影不能作为绕过穿门判定的证据。
    /// </summary>
    public static bool IsSupportedRegionAwayFromPortals(Vector3 point, int region)
    {
        if (!EnsureBuilt() || AstarPath.active == null || region < 0)
        {
            return false;
        }

        if (regionLinks.TryGetValue(region, out List<PortalLink> /* 连接集合。 */ links))
        {
            foreach (PortalLink link in links)
            {
                global::PursuitNavigationTopology.PortalLink receiverValue2 = link;
                DoorController door;
                if (!global::System.Object.ReferenceEquals(receiverValue2, null))
                {
                    door = receiverValue2.door;
                }
                else
                {
                    door = default;
                }

                if (door == null || !door.isActiveAndEnabled)
                {
                    continue;
                }

                Vector3 offset = point - door.PassageCenter;
                if (Mathf.Abs(offset.y) > Mathf.Max(1.5f, door.TopologyVerticalTolerance))
                {
                    continue;
                }

                offset.y = 0f;
                if (Mathf.Abs(Vector3.Dot(offset, door.PassageNormal)) <= Mathf.Max(0.55f, door.TopologyCutDepth) + 0.35f && Mathf.Abs(Vector3.Dot(offset, door.PassageTangent)) <= door.PassageHalfWidth + Mathf.Max(0.25f, door.TopologyCutPadding) + 0.35f)
                {
                    return false;
                }
            }
        }

        NNInfo nearest = AstarPath.active.GetNearest(point, NearestNodeConstraint.Walkable);
        if (nearest.node == null || !nodeRegions.TryGetValue(nearest.node, out int /* 节点区域。 */ nodeRegion) || nodeRegion != region)
        {
            return false;
        }

        Vector3 projected = nearest.position;
        Vector3 horizontal = projected - point;
        horizontal.y = 0f;
        if (horizontal.sqrMagnitude > 0.75f * 0.75f || Mathf.Abs(projected.y - point.y) > 0.35f)
        {
            return false;
        }

        RaycastHit[] hits = regionSupportQueries.Raycast(point + Vector3.up * 0.4f, Vector3.down, 0.75f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore, out int /* 命中数量。 */ hitCount);
        bool supported = false;
        for (int index = 0; index < hitCount; index++)
        {
            RaycastHit hit = hits[index];
            if (IsActorCollider(hit.collider))
            {
                continue;
            }

            if (hit.normal.y >= 0.45f && Mathf.Abs(hit.point.y - point.y) <= 0.3f)
            {
                supported = true;
            }
        }

        if (!supported)
        {
            return false;
        }

        float horizontalDistance = horizontal.magnitude;
        if (horizontalDistance <= 0.01f)
        {
            return true;
        }

        hits = regionSupportQueries.Raycast(point + Vector3.up * 0.65f, horizontal / horizontalDistance, horizontalDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore, out hitCount);
        for (int index = 0; index < hitCount; index++)
        {
            if (!IsActorCollider(hits[index].collider))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsActorCollider(Collider collider)
    {
        return collider == null || collider.GetComponentInParent<LeonController>() != null || collider.GetComponentInParent<VillagerController>() != null;
    }

    /// <summary>
    /// 按玩家相邻两帧的真实位移检测有限门洞穿越。区域切换不能只依赖
    /// 最近节点，因为薄墙另一侧的节点可能更近；穿过门洞本身才是两侧
    /// 区域转换的权威证据。
    /// </summary>
    /// <param name="destinationRegion">目的地区域。输出参数，由本入口写入并交给调用方。</param>
    public static bool TryFindCrossedPortal(Vector3 source, Vector3 destination, int sourceRegion, out int destinationRegion)
    {
        destinationRegion = sourceRegion;
        if (!EnsureBuilt() || sourceRegion < 0 || !regionLinks.TryGetValue(sourceRegion, out List<PortalLink> /* 连接集合。 */ links))
        {
            return false;
        }

        float earliestCrossing = float.PositiveInfinity;
        int selectedRegion = sourceRegion;
        for (int index = 0; index < links.Count; index++)
        {
            PortalLink link = links[index];
            global::PursuitNavigationTopology.PortalLink receiverValue4 = link;
            DoorController door;
            if (!global::System.Object.ReferenceEquals(receiverValue4, null))
            {
                door = receiverValue4.door;
            }
            else
            {
                door = default;
            }

            if (door == null || !door.isActiveAndEnabled)
            {
                continue;
            }

            int sourceSide = link.GetSideForRegion(sourceRegion);
            int otherRegion = link.GetOtherRegion(sourceRegion);
            if (sourceSide == 0 || otherRegion < 0)
            {
                continue;
            }

            float sourceDepth = Vector3.Dot(source - door.PassageCenter, door.PassageNormal);
            float destinationDepth = Vector3.Dot(destination - door.PassageCenter, door.PassageNormal);
            if (sourceDepth * sourceSide < -0.05f || destinationDepth * sourceSide >= -0.05f)
            {
                continue;
            }

            float depthDelta = sourceDepth - destinationDepth;
            if (Mathf.Abs(depthDelta) <= 0.0001f)
            {
                continue;
            }

            float crossingRatio = Mathf.Clamp01(sourceDepth / depthDelta);
            Vector3 crossingPoint = Vector3.Lerp(source, destination, crossingRatio);
            Vector3 crossingOffset = crossingPoint - door.PassageCenter;
            float height = Mathf.Abs(crossingOffset.y);
            crossingOffset.y = 0f;
            float lateral = Mathf.Abs(Vector3.Dot(crossingOffset, door.PassageTangent));
            if (height > Mathf.Max(1.5f, door.TopologyVerticalTolerance) || lateral > door.PassageHalfWidth + Mathf.Max(0.45f, door.TopologyCutPadding))
            {
                continue;
            }

            if (crossingRatio >= earliestCrossing)
            {
                continue;
            }

            earliestCrossing = crossingRatio;
            selectedRegion = otherRegion;
        }

        if (selectedRegion == sourceRegion)
        {
            return false;
        }

        destinationRegion = selectedRegion;
        return true;
    }

    public static bool TryGetDoorRegions(DoorController door, out int positiveRegion, out int negativeRegion)
    {
        positiveRegion = -1;
        negativeRegion = -1;
        if (!EnsureBuilt() || door == null || !doorLinks.TryGetValue(door, out PortalLink /* 连接。 */ link))
        {
            return false;
        }

        positiveRegion = link.positiveRegion;
        negativeRegion = link.negativeRegion;
        return positiveRegion >= 0 && negativeRegion >= 0;
    }

    private static bool EnsureBuilt()
    {
        AstarPath activeAstar = AstarPath.active;
        if (topologyReady && builtAstar == activeAstar)
        {
            return true;
        }

        if (buildingTopology || activeAstar == null || activeAstar.graphs == null || activeAstar.graphs.Length == 0)
        {
            return false;
        }

        buildingTopology = true;
        try
        {
            Build(activeAstar);
        }
        finally
        {
            buildingTopology = false;
        }

        return topologyReady;
    }

    private static void Build(AstarPath activeAstar)
    {
        Invalidate();
        builtAstar = activeAstar;
        DoorController.CopyActiveSceneDoors(doors);
        for (int graphIndex = 0; graphIndex < activeAstar.graphs.Length; graphIndex++)
        {
            NavGraph graph = activeAstar.graphs[graphIndex];
            if (graph == null)
            {
                continue;
            }

            graph.GetNodes( /* 中文含义：节点。 */node =>
            {
                if (node != null && node.Walkable)
                {
                    nodes.Add(node);
                }
            });
        }

        MarkGateNodes();
        BuildRegions();
        BuildPortalLinks();
        topologyReady = regionCount > 0;
    }

    private static void MarkGateNodes()
    {
        for (int nodeIndex = 0; nodeIndex < nodes.Count; nodeIndex++)
        {
            GraphNode node = nodes[nodeIndex];
            Vector3 point = (Vector3)node.position;
            DoorController bestDoor = null;
            float bestScore = float.PositiveInfinity;
            for (int doorIndex = 0; doorIndex < doors.Count; doorIndex++)
            {
                DoorController door = doors[doorIndex];
                if (!IsNodeInsideDoorCut(point, door, out float /* 分值。 */ score) || score >= bestScore)
                {
                    continue;
                }

                bestScore = score;
                bestDoor = door;
            }

            if (bestDoor == null)
            {
                continue;
            }

            gateNodes.Add(node);
            gateNodeOwners[node] = bestDoor;
        }
    }

    private static bool IsNodeInsideDoorCut(Vector3 point, DoorController door, out float score)
    {
        score = float.PositiveInfinity;
        if (door == null || !door.isActiveAndEnabled || door.IsCombatLocked)
        {
            return false;
        }

        Vector3 offset = point - door.PassageCenter;
        float height = Mathf.Abs(offset.y);
        offset.y = 0f;
        float depth = Mathf.Abs(Vector3.Dot(offset, door.PassageNormal));
        float lateral = Mathf.Abs(Vector3.Dot(offset, door.PassageTangent));
        float cutDepth = Mathf.Max(0.55f, door.TopologyCutDepth);
        float cutHalfWidth = door.PassageHalfWidth + Mathf.Max(0.25f, door.TopologyCutPadding);
        if (height > Mathf.Max(1.5f, door.TopologyVerticalTolerance) || depth > cutDepth || lateral > cutHalfWidth)
        {
            return false;
        }

        score = depth + lateral * 0.25f + height * 0.1f;
        return true;
    }

    private static void BuildRegions()
    {
        regionCount = 0;
        nodeQueue.Clear();
        for (int nodeIndex = 0; nodeIndex < nodes.Count; nodeIndex++)
        {
            GraphNode seed = nodes[nodeIndex];
            if (gateNodes.Contains(seed) || nodeRegions.ContainsKey(seed))
            {
                continue;
            }

            int region = regionCount++;
            nodeRegions[seed] = region;
            nodeQueue.Enqueue(seed);
            while (nodeQueue.Count > 0)
            {
                GraphNode current = nodeQueue.Dequeue();
                current.GetConnections( /* 中文含义：已连接。 */connected =>
                {
                    if (connected == null || !connected.Walkable || gateNodes.Contains(connected) || nodeRegions.ContainsKey(connected))
                    {
                        return;
                    }

                    nodeRegions[connected] = region;
                    nodeQueue.Enqueue(connected);
                });
            }
        }
    }

    private static void BuildPortalLinks()
    {
        for (int doorIndex = 0; doorIndex < doors.Count; doorIndex++)
        {
            DoorController door = doors[doorIndex];
            if (door == null || !door.isActiveAndEnabled || door.IsCombatLocked)
            {
                continue;
            }

            int positiveRegion = FindDoorSideRegion(door, 1);
            int negativeRegion = FindDoorSideRegion(door, -1);
            if (positiveRegion < 0 || negativeRegion < 0 || positiveRegion == negativeRegion)
            {
                continue;
            }

            PortalLink link = new PortalLink
            {
                door = door,
                positiveRegion = positiveRegion,
                negativeRegion = negativeRegion
            };
            doorLinks[door] = link;
            AddRegionLink(positiveRegion, link);
            AddRegionLink(negativeRegion, link);
        }
    }

    private static int FindDoorSideRegion(DoorController door, int side)
    {
        float bestScore = float.PositiveInfinity;
        int bestRegion = -1;
        float cutDepth = Mathf.Max(0.55f, door.TopologyCutDepth);
        Vector3 probe = door.PassageCenter + door.PassageNormal * side * (cutDepth + 0.45f);
        for (int nodeIndex = 0; nodeIndex < nodes.Count; nodeIndex++)
        {
            GraphNode node = nodes[nodeIndex];
            if (!nodeRegions.TryGetValue(node, out int /* 区域。 */ region))
            {
                continue;
            }

            Vector3 point = (Vector3)node.position;
            Vector3 offset = point - door.PassageCenter;
            if (Mathf.Abs(offset.y) > Mathf.Max(1.5f, door.TopologyVerticalTolerance))
            {
                continue;
            }

            offset.y = 0f;
            float signedDepth = Vector3.Dot(offset, door.PassageNormal);
            if (signedDepth * side <= cutDepth * 0.4f)
            {
                continue;
            }

            float lateral = Mathf.Abs(Vector3.Dot(offset, door.PassageTangent));
            if (lateral > door.PassageHalfWidth + 2f)
            {
                continue;
            }

            float score = (point - probe).sqrMagnitude;
            if (score >= bestScore)
            {
                continue;
            }

            bestScore = score;
            bestRegion = region;
        }

        return bestRegion;
    }

    private static void AddRegionLink(int region, PortalLink link)
    {
        if (!regionLinks.TryGetValue(region, out List<PortalLink> /* 连接集合。 */ links))
        {
            links = new List<PortalLink>();
            regionLinks.Add(region, links);
        }

        links.Add(link);
    }

    private static bool TryCorrectRegionByNearbyPortal(Vector3 point, int sampledRegion, out int correctedRegion)
    {
        correctedRegion = sampledRegion;
        if (!regionLinks.TryGetValue(sampledRegion, out List<PortalLink> /* 连接集合。 */ links))
        {
            return false;
        }

        float bestScore = float.PositiveInfinity;
        int bestRegion = sampledRegion;
        for (int index = 0; index < links.Count; index++)
        {
            PortalLink link = links[index];
            global::PursuitNavigationTopology.PortalLink receiverValue6 = link;
            DoorController door;
            if (!global::System.Object.ReferenceEquals(receiverValue6, null))
            {
                door = receiverValue6.door;
            }
            else
            {
                door = default;
            }

            if (door == null || !door.isActiveAndEnabled)
            {
                continue;
            }

            Vector3 offset = point - door.PassageCenter;
            float height = Mathf.Abs(offset.y);
            offset.y = 0f;
            float signedDepth = Vector3.Dot(offset, door.PassageNormal);
            float depth = Mathf.Abs(signedDepth);
            float lateral = Mathf.Abs(Vector3.Dot(offset, door.PassageTangent));
            float depthLimit = Mathf.Max(3.5f, door.TopologyCutDepth + 2.4f);
            float lateralLimit = Mathf.Max(2.5f, door.PassageHalfWidth + 1.5f);
            if (height > Mathf.Max(1.5f, door.TopologyVerticalTolerance) || depth > depthLimit || lateral > lateralLimit || Mathf.Abs(signedDepth) <= 0.06f)
            {
                continue;
            }

            int sideRegion;
            if (signedDepth >= 0f)
            {
                sideRegion = link.positiveRegion;
            }
            else
            {
                sideRegion = link.negativeRegion;
            }

            if (sideRegion < 0 || sideRegion == sampledRegion)
            {
                continue;
            }

            float score = depth * depth / Mathf.Max(0.01f, depthLimit * depthLimit) + lateral * lateral / Mathf.Max(0.01f, lateralLimit * lateralLimit);
            if (score >= bestScore)
            {
                continue;
            }

            bestScore = score;
            bestRegion = sideRegion;
        }

        if (bestRegion == sampledRegion)
        {
            return false;
        }

        correctedRegion = bestRegion;
        return true;
    }

    private static bool TryFindNearestRegion(Vector3 point, out int region)
    {
        region = -1;
        float bestDistanceSqr = float.PositiveInfinity;
        for (int nodeIndex = 0; nodeIndex < nodes.Count; nodeIndex++)
        {
            GraphNode node = nodes[nodeIndex];
            if (!nodeRegions.TryGetValue(node, out int /* 候选区域。 */ candidateRegion))
            {
                continue;
            }

            Vector3 nodePoint = (Vector3)node.position;
            float height = Mathf.Abs(nodePoint.y - point.y);
            if (height > 2.5f)
            {
                continue;
            }

            float distanceSqr = (nodePoint - point).sqrMagnitude;
            if (distanceSqr >= bestDistanceSqr)
            {
                continue;
            }

            bestDistanceSqr = distanceSqr;
            region = candidateRegion;
        }

        return region >= 0;
    }
}
