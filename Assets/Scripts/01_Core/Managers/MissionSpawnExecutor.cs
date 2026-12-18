using System.Collections.Generic;
using UnityEngine;
using Pathfinding;

/// <summary>任务生成适配器，只执行已批准波次的生成，保存选点缓存与预制件轮询位置。</summary>
/// <remarks>章节生成执行边界，按已绑定模板、生成点和通路执行任务宿主的生成计划，并将实际生成事实交回既有登记链。</remarks>
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "任务生成执行器")]
public sealed class MissionSpawnExecutor
{
    private readonly ChapterOneMissionManager configuration;
    private readonly Dictionary<VillagerController, MissionEnemyType> trackedEnemies;
    private readonly LeonController player;
    private readonly HouseThreeTraversalGeometry traversal;
    private readonly EnemyNavigationPreciseLink[] preciseTraversal;
    private readonly HashSet<Transform> reportedInvalidSpawnPoints = new HashSet<Transform>();
    /// <summary>是否已尝试启动导航扫描。</summary>
    private bool attemptedStartupNavigationScan;
    /// <summary>下一次村民敌人预制件索引。</summary>
    private int nextGanadoPrefabIndex;
    private int nextReinforcementSite;
    private Vector3 lastVillageApproach;
    private int nextMercenaryPatrolIndex;
    private Transform entranceReserve;
    private readonly Transform spawnParent;
    private readonly HitQueryBuffer visibilityQueries = new HitQueryBuffer();
    /// <param name="spawnParent">出池敌人挂载的当前场景父节点。</param>
    public MissionSpawnExecutor(ChapterOneMissionManager configuration, LeonController playerValue, HouseThreeTraversalGeometry traversal, EnemyNavigationPreciseLink[] preciseTraversal, Dictionary<VillagerController, MissionEnemyType> register, Transform spawnParent = null)
    {
        trackedEnemies = register;
        this.configuration = configuration;
        player = playerValue;
        this.traversal = traversal;
        this.preciseTraversal = preciseTraversal;
        this.spawnParent = spawnParent;
    }

    private static readonly Vector3[] SpawnOffsets =
    {
        Vector3.zero,
        new Vector3(2.4f, 0f, 0f),
        new Vector3(-2.4f, 0f, 0f),
        new Vector3(0f, 0f, 2.4f),
        new Vector3(0f, 0f, -2.4f)
    };
    public GameObject GetNextGanadoPrefab()
    {
        if (configuration.ganadoPrefabs == null || configuration.ganadoPrefabs.Length == 0)
        {
            return null;
        }

        for (int offset = 0; offset < configuration.ganadoPrefabs.Length; offset++)
        {
            int index = (nextGanadoPrefabIndex + offset) % configuration.ganadoPrefabs.Length;
            GameObject prefab = configuration.ganadoPrefabs[index];
            if (prefab == null)
            {
                continue;
            }

            nextGanadoPrefabIndex = (index + 1) % configuration.ganadoPrefabs.Length;
            return prefab;
        }

        return null;
    }

    public bool TryGetValidSpawn(GameObject prefab, out Vector3 position, out Quaternion rotation)
    {
        position = default;
        rotation = Quaternion.identity;
        if (configuration.spawnPoints == null || configuration.spawnPoints.Length == 0)
        {
            return false;
        }

        if (AstarPath.active == null || AstarPath.active.graphs == null || AstarPath.active.graphs.Length == 0)
        {
            return false;
        }

        GraphNode playerNode = null;
        if (player != null)
        {
            playerNode = AstarPath.active.GetNearest(player.transform.position, NearestNodeConstraint.Walkable).node;
        }

        if (playerNode == null && !HasWalkableNavigationNodes())
        {
            EnsureNavigationGraphReady();
            return false;
        }

        var targetRegion = VillageTraversalRegion.HouseOuterGround;
        var regions = HouseThreeRegionNavigation.Current;
        if (regions != null && player != null)
        {
            targetRegion = VillageLadderSite.ReadTargetRegion(regions, player.transform.position);
        }
        bool canUseLadder = prefab != null && prefab.GetComponent<ChainsawManAnimationBridge>() == null;

        int firstIndex = UnityEngine.Random.Range(0, configuration.spawnPoints.Length);
        for (int offset = 0; offset < configuration.spawnPoints.Length; offset++)
        {
            Transform point = configuration.spawnPoints[(firstIndex + offset) % configuration.spawnPoints.Length];
            if (point == null)
            {
                continue;
            }

            for (int candidateIndex = 0; candidateIndex < SpawnOffsets.Length; candidateIndex++)
            {
                Vector3 candidate = point.position + point.rotation * SpawnOffsets[candidateIndex];
                NNInfo nearest = AstarPath.active.GetNearest(candidate, NearestNodeConstraint.Walkable);
                bool closeEnough = nearest.node != null
                    && Vector3.Distance(candidate, nearest.position) <= configuration.spawnSnapDistance
                    && Mathf.Abs(candidate.y - ((Vector3)nearest.position).y) <= configuration.spawnSnapHeight;
                bool farEnoughFromPlayer = player == null || Vector3.Distance(nearest.position, player.transform.position) >= configuration.minimumPlayerSpawnDistance;
                if (!closeEnough || !farEnoughFromPlayer
                    || (playerNode != null && !PathUtilities.IsPathPossible(nearest.node, playerNode)
                        && (!canUseLadder || !VillageLadderSite.IsSpawnConnectedToLadder(nearest.node, targetRegion)))
                    || IsInsideHaystackSpawnExclusion(nearest.position)
                    || IsSpawnOccupied(nearest.position)
                    || !IsSpawnPhysicallyClear(nearest.position, point.rotation, prefab))
                {
                    continue;
                }

                position = nearest.position;
                rotation = point.rotation;
                return true;
            }

            if (reportedInvalidSpawnPoints.Add(point))
            {
                Debug.LogWarning($"[第一章任务] 刷新点“{point.name}”及其偏移位当前不可用。", point);
            }
        }

        return false;
    }

    bool IsInsideHaystackSpawnExclusion(Vector3 position)
    {
        Vector3 offset = position - configuration.haystackSpawnExclusionCenter;
        offset.y = 0f;
        float radius = Mathf.Max(0.1f, configuration.haystackSpawnExclusionRadius);
        return offset.sqrMagnitude < radius * radius;
    }

    public void EnsureNavigationGraphReady()
    {
        if (attemptedStartupNavigationScan)
        {
            return;
        }

        if (AstarPath.active == null || AstarPath.active.graphs == null || AstarPath.active.graphs.Length == 0)
        {
            return;
        }

        if (HasWalkableNavigationNodes())
        {
            return;
        }

        attemptedStartupNavigationScan = true;
        Debug.LogError("[第一章任务] 严格敌人寻路图没有可用节点，已阻止默认扫描覆盖。请先执行严格烘焙并确认候选图。", configuration);
    }

    public bool HasWalkableNavigationNodes()
    {
        if (AstarPath.active == null || AstarPath.active.data == null || AstarPath.active.data.graphs == null)
        {
            return false;
        }

        bool hasNode = false;
        foreach (NavGraph graph in AstarPath.active.data.graphs)
        {
            if (graph == null)
            {
                continue;
            }

            graph.GetNodes( /* 中文含义：节点。 */node =>
            {
                if (node != null && node.Walkable)
                {
                    hasNode = true;
                }
            });
            if (hasNode)
            {
                return true;
            }
        }

        return false;
    }

    bool IsSpawnOccupied(Vector3 position)
    {
        float radiusSqr = configuration.occupiedSpawnRadius * configuration.occupiedSpawnRadius;
        foreach (VillagerController enemy in trackedEnemies.Keys)
        {
            if (enemy == null || enemy.IsDead)
            {
                continue;
            }

            Vector3 offset = enemy.transform.position - position;
            offset.y = 0f;
            if (offset.sqrMagnitude < radiusSqr)
            {
                return true;
            }
        }

        return false;
    }

    bool IsSpawnPhysicallyClear(Vector3 position, Quaternion rotation, GameObject prefab)
    {
        GetSpawnCapsule(position, rotation, prefab, out Vector3 /* 顶部。 */ top, out Vector3 /* 底部。 */ bottom, out float /* 半径。 */ radius);
        return !Physics.CheckCapsule(top, bottom, radius, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
    }

    void GetSpawnCapsule(Vector3 position, Quaternion rotation, GameObject prefab, out Vector3 top, out Vector3 bottom, out float radius)
    {
        radius = Mathf.Max(0.1f, configuration.defaultSpawnCapsuleRadius);
        float height = Mathf.Max(radius * 2f, configuration.defaultSpawnCapsuleHeight);
        Vector3 center = position;
        CapsuleCollider capsule;
        if (prefab == null)
        {
            capsule = null;
        }
        else
        {
            capsule = prefab.GetComponentInChildren<CapsuleCollider>(true);
        }

        if (capsule != null)
        {
            Vector3 scale = capsule.transform.lossyScale;
            float horizontalScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
            radius = Mathf.Max(0.1f, capsule.radius * horizontalScale);
            height = Mathf.Max(radius * 2f, capsule.height * Mathf.Abs(scale.y));
            Transform prefabRoot = prefab.transform;
            Vector3 localCenter = prefabRoot.InverseTransformPoint(capsule.transform.TransformPoint(capsule.center));
            Vector3 rootScale = prefabRoot.lossyScale;
            Vector3 scaledCenter = Vector3.Scale(localCenter, rootScale);
            center += rotation * scaledCenter;
        }

        float skin = Mathf.Max(0.005f, configuration.spawnClearanceSkin);
        float halfSegment = Mathf.Max(0f, height * 0.5f - radius);
        float minimumCenterY = position.y + radius + skin + halfSegment;
        center.y = Mathf.Max(center.y, minimumCenterY);
        top = center + Vector3.up * halfSegment;
        bottom = center - Vector3.up * halfSegment;
    }

    internal VillagerController GeneratePatrol(GameObject prefab, Vector3 anchor)
    {
        ChapterWaveConfiguration.VillagePatrolPost fallbackPost = new ChapterWaveConfiguration.VillagePatrolPost
        {
            label = "默认岗位",
            role = ChapterWaveConfiguration.VillagePatrolRole.Guard,
            spawnPosition = anchor,
            overrideInitialYaw = false,
            initialYaw = 0f,
            routeWaypoints = null,
            dwellMinSeconds = 2.5f,
            dwellMaxSeconds = 4.5f,
            lookSweepAngle = 35f
        };
        return GeneratePatrol(prefab, fallbackPost);
    }

    internal VillagerController GeneratePatrol(GameObject prefab, ChapterWaveConfiguration.VillagePatrolPost post)
    {
        Quaternion? overrideRotation = null;
        if (post.overrideInitialYaw)
        {
            overrideRotation = Quaternion.Euler(0f, post.initialYaw, 0f);
        }

        foreach (Vector3 offset in SpawnOffsets)
        {
            if (TryResolveVillagePosition(prefab, post.spawnPosition + offset, out Vector3 position, out Quaternion rotation, overrideRotation))
            {
                VillagerController enemy = CreateEnemy(prefab, position, rotation, null, true);
                if (enemy != null)
                {
                    enemy.ConfigureVillagePatrolPost(post, position, rotation);
                }

                return enemy;
            }
        }

        return null;
    }

    internal VillagerController GenerateReinforcement(GameObject prefab)
    {
        Camera camera = player.playerCamera;
        if (camera == null || !camera.isActiveAndEnabled)
        {
            return null;
        }

        var sites = configuration.waveConfiguration.VillageReinforcementSites;
        int chosen = -1;
        Vector3 spawn = default;
        Quaternion facing = Quaternion.identity;
        float best = float.NegativeInfinity;
        for (int index = 0; index < sites.Length; index++)
        {
            int siteIndex = (nextReinforcementSite + index) % sites.Length;
            var site = sites[siteIndex];
            if (site.excludedPlayerArea.Contains(player.transform.position) ||
                !TryResolveVillagePosition(prefab, site.position, out Vector3 position, out Quaternion rotation) ||
                IsVisibleFromCamera(camera, position, prefab))
            {
                continue;
            }

            Vector3 approach = Vector3.ProjectOnPlane(position - player.transform.position, Vector3.up);
            float score = -Vector3.Dot(approach.normalized, lastVillageApproach) - .025f * approach.magnitude - .07f * index;
            if (score > best)
            {
                best = score;
                chosen = siteIndex;
                spawn = position;
                facing = rotation;
            }
        }
        if (chosen >= 0)
        {
            lastVillageApproach = Vector3.ProjectOnPlane(spawn - player.transform.position, Vector3.up).normalized;
            nextReinforcementSite = (chosen + 1) % sites.Length;
            return CreateEnemy(prefab, spawn, facing, null, true);
        }
        return null;
    }

    private bool TryResolveVillagePosition(GameObject prefab, Vector3 anchor, out Vector3 position, out Quaternion rotation, Quaternion? overrideRotation = null)
    {
        position = anchor;
        rotation = Quaternion.identity;
        if (prefab == null || AstarPath.active == null)
        {
            return false;
        }

        NNInfo nearest = AstarPath.active.GetNearest(anchor, NearestNodeConstraint.Walkable);
        if (nearest.node == null || Vector3.Distance(anchor, nearest.position) > configuration.spawnSnapDistance ||
            Mathf.Abs(anchor.y - ((Vector3)nearest.position).y) > configuration.spawnSnapHeight)
        {
            return false;
        }

        Vector3 villageReference = configuration.waveConfiguration.GetVillagePatrolPost(0).spawnPosition;
        NNInfo village = AstarPath.active.GetNearest(villageReference, NearestNodeConstraint.Walkable);
        if (village.node == null || !PathUtilities.IsPathPossible(nearest.node, village.node))
        {
            return false;
        }

        position = nearest.position;
        if (overrideRotation.HasValue)
        {
            rotation = overrideRotation.Value;
        }
        else
        {
            Vector3 towardSquare = new Vector3(-5f, 0f, -3f) - position;
            towardSquare.y = 0f;
            if (towardSquare.sqrMagnitude > .01f)
            {
                rotation = Quaternion.LookRotation(towardSquare);
            }
        }

        float minimumDistance = configuration.minimumPlayerSpawnDistance;
        return (player.transform.position - position).sqrMagnitude >= minimumDistance * minimumDistance &&
            !IsInsideHaystackSpawnExclusion(position) && !IsSpawnOccupied(position) &&
            IsSpawnPhysicallyClear(position, rotation, prefab);
    }

    internal void PrepareEntranceActors(GameObject prefab)
    {
        if (prefab == null || entranceReserve != null)
        {
            return;
        }
        // 同局最多有两次电锯登场。禁用父对象可在装载时复制骨架，正式登场才启动角色。
        var holder = new GameObject("村庄登场角色预备");
        holder.SetActive(false);
        holder.transform.SetParent(configuration.transform, false);
        entranceReserve = holder.transform;
        for (int index = 0; index < 2; index++)
        {
            UnityEngine.Object.Instantiate(prefab, entranceReserve, false);
        }
    }

    internal VillagerController GenerateEntrance(GameObject prefab, Transform anchor, float health)
    {
        if (prefab == null || anchor == null || AstarPath.active == null || player == null)
        {
            return null;
        }

        Vector3 villageReference = configuration.waveConfiguration.GetVillagePatrolPost(0).spawnPosition;
        NNInfo village = AstarPath.active.GetNearest(villageReference,
            NearestNodeConstraint.Walkable);
        if (village.node == null)
        {
            return null;
        }

        foreach (Vector3 offset in SpawnOffsets)
        {
            Vector3 desired = anchor.position + anchor.rotation * offset;
            NNInfo nearest = AstarPath.active.GetNearest(desired, NearestNodeConstraint.Walkable);
            if (nearest.node == null || !PathUtilities.IsPathPossible(nearest.node, village.node))
            {
                continue;
            }

            Vector3 position = nearest.position;
            Vector3 separation = position - player.transform.position;
            if (Vector3.Distance(position, desired) > configuration.spawnSnapDistance ||
                Mathf.Abs(position.y - desired.y) > configuration.spawnSnapHeight || separation.sqrMagnitude < 2.25f ||
                IsSpawnOccupied(position) || !IsSpawnPhysicallyClear(position, anchor.rotation, prefab))
            {
                continue;
            }

            GameObject prepared = null;
            if (prefab == configuration.sawmanTemplate && entranceReserve != null && entranceReserve.childCount > 0)
            {
                Transform actor = entranceReserve.GetChild(0);
                actor.SetPositionAndRotation(position, anchor.rotation);
                actor.SetParent(null, true);
                prepared = actor.gameObject;
            }
            VillagerController enemy = CreateEnemy(prefab, position, anchor.rotation, prepared);
            if (enemy != null)
            {
                // 生命模块在角色首次 Start 时读取此值。
                enemy.maxHealth = health;
            }

            return enemy;
        }

        return null;
    }

    private bool IsVisibleFromCamera(Camera camera, Vector3 position, GameObject prefab)
    {
        GetSpawnCapsule(position, Quaternion.identity, prefab, out Vector3 top, out Vector3 bottom, out float radius);
        Vector3 center = (top + bottom) * .5f;
        Vector3 side = camera.transform.right * radius;
        return IsVisibleSample(camera, top + Vector3.up * radius) ||
            IsVisibleSample(camera, bottom - Vector3.up * radius * .5f) ||
            IsVisibleSample(camera, center) || IsVisibleSample(camera, center + side) ||
            IsVisibleSample(camera, center - side) || IsVisibleSample(camera, top + side) ||
            IsVisibleSample(camera, top - side);
    }

    private bool IsVisibleSample(Camera camera, Vector3 sample)
    {
        Vector3 viewport = camera.WorldToViewportPoint(sample);
        const float viewportMargin = .08f;
        if (viewport.z <= 0f || viewport.x < -viewportMargin || viewport.x > 1f + viewportMargin ||
            viewport.y < -viewportMargin || viewport.y > 1f + viewportMargin)
        {
            return false;
        }

        Vector3 origin = camera.transform.position;
        Vector3 offset = sample - origin;
        float length = offset.magnitude;
        RaycastHit[] hits = visibilityQueries.Raycast(origin, offset.normalized, length, Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore, out int count);
        for (int index = 0; index < count; index++)
        {
            Collider blocker = hits[index].collider;
            if (blocker != null && blocker.GetComponentInParent<LeonController>() == null &&
                blocker.GetComponentInParent<VillagerController>() == null && hits[index].distance < length - .05f)
            {
                return false;
            }
        }

        return true;
    }

    internal VillagerController GenerateWhitebox(GameObject prefab, Vector3 position, Quaternion facing)
    {
        if (prefab == null || configuration.gameObject.scene.path != "Assets/Scenes/EnemyCombatWhitebox.unity" ||
            AstarPath.active == null)
        {
            return null;
        }
        var node = AstarPath.active.GetNearest(position, NearestNodeConstraint.Walkable);
        if (node.node == null || Vector3.Distance(position, node.position) > .7f)
        {
            return null;
        }
        return CreateEnemy(prefab, node.position, facing);
    }

    public VillagerController Generate(GameObject prefab, bool usePool = false)
    {
        if (prefab == null)
        {
            Debug.LogError("[第一章任务] 敌人预制件为空，本次刷新已延后。", configuration);
            return null;
        }

        if (!TryGetValidSpawn(prefab, out Vector3 /* 位置。 */ position, out Quaternion /* 旋转。 */ rotation))
        {
            return null;
        }

        return CreateEnemy(prefab, position, rotation, null, usePool);
    }

    /// <summary>佣兵模式专用生成：优先复用村庄增援点与巡逻岗位，避免退回失效的旧任务点。</summary>
    internal VillagerController GenerateMercenary(GameObject prefab)
    {
        if (prefab == null)
        {
            Debug.LogError("[佣兵模式] 敌人预制件为空，本次刷新已延后。", configuration);
            return null;
        }

        if (configuration == null || configuration.waveConfiguration == null)
        {
            return Generate(prefab, false);
        }

        Camera camera = null;
        if (player != null)
        {
            camera = player.playerCamera;
        }

        bool hasCamera = camera != null && camera.isActiveAndEnabled;
        var sites = configuration.waveConfiguration.VillageReinforcementSites;
        if (sites != null && sites.Length > 0)
        {
            // 第一轮：优先在玩家视线之外的村庄增援点生成。
            for (int index = 0; index < sites.Length; index++)
            {
                int siteIndex = (nextReinforcementSite + index) % sites.Length;
                var site = sites[siteIndex];
                if (player != null && site.excludedPlayerArea.Contains(player.transform.position))
                {
                    continue;
                }

                Vector3 position;
                Quaternion rotation;
                if (!TryResolveVillagePosition(prefab, site.position, out position, out rotation))
                {
                    continue;
                }

                if (hasCamera && IsVisibleFromCamera(camera, position, prefab))
                {
                    continue;
                }

                nextReinforcementSite = (siteIndex + 1) % sites.Length;
                return CreateEnemy(prefab, position, rotation, null, false);
            }

            // 第二轮：放宽视角遮挡并在增援点周围尝试偏移位。
            for (int index = 0; index < sites.Length; index++)
            {
                int siteIndex = (nextReinforcementSite + index) % sites.Length;
                var site = sites[siteIndex];
                if (player != null && site.excludedPlayerArea.Contains(player.transform.position))
                {
                    continue;
                }

                for (int offsetIndex = 0; offsetIndex < SpawnOffsets.Length; offsetIndex++)
                {
                    Vector3 position;
                    Quaternion rotation;
                    if (!TryResolveVillagePosition(prefab, site.position + SpawnOffsets[offsetIndex], out position, out rotation))
                    {
                        continue;
                    }

                    nextReinforcementSite = (siteIndex + 1) % sites.Length;
                    return CreateEnemy(prefab, position, rotation, null, false);
                }
            }
        }

        // 第三轮：回退到村庄开场巡逻岗位及周围偏移位。
        int patrolCount = configuration.waveConfiguration.VillagePatrolCount;
        if (patrolCount > 0)
        {
            for (int index = 0; index < patrolCount; index++)
            {
                int postIndex = (nextMercenaryPatrolIndex + index) % patrolCount;
                ChapterWaveConfiguration.VillagePatrolPost post = configuration.waveConfiguration.GetVillagePatrolPost(postIndex);
                for (int offsetIndex = 0; offsetIndex < SpawnOffsets.Length; offsetIndex++)
                {
                    Vector3 position;
                    Quaternion rotation;
                    if (!TryResolveVillagePosition(prefab, post.spawnPosition + SpawnOffsets[offsetIndex], out position, out rotation))
                    {
                        continue;
                    }

                    nextMercenaryPatrolIndex = (postIndex + 1) % patrolCount;
                    return CreateEnemy(prefab, position, rotation, null, false);
                }
            }
        }

        return null;
    }

    private VillagerController CreateEnemy(GameObject prefab, Vector3 position, Quaternion rotation, GameObject instance = null, bool usePool = false)
    {
        if (instance == null)
        {
            bool shouldPool = usePool && prefab != null && prefab != configuration.sawmanTemplate;
            if (shouldPool && GameObjectPoolManager.Instance != null)
            {
                instance = GameObjectPoolManager.Instance.Get(prefab, position, rotation, spawnParent);
            }

            if (instance == null)
            {
                instance = UnityEngine.Object.Instantiate(prefab, position, rotation);
                if (spawnParent != null)
                {
                    instance.transform.SetParent(spawnParent, true);
                }
            }
        }
        var enemy = instance.GetComponent<VillagerController>();
        if (enemy == null)
        {
            Debug.LogError("[第一章任务] 敌人预制件缺少村民控制器，本次刷新不计入储备。", instance);
            UnityEngine.Object.Destroy(instance);
        }
        else
        {
            enemy.door03TraversalRoute = traversal;
            if (enemy.TryGetComponent<PathAgent>(out var /* 寻路。 */ pathfinding))
            {
                pathfinding.BindingPreciseTraversal(preciseTraversal);
            }
        }

        return enemy;
    }
}
