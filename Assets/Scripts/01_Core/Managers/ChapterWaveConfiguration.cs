using UnityEngine;

/// <summary>本局服务与流程使用的共享配置资产 ChapterWaveConfiguration；通过序列化引用交给宿主读取，不在此说明中推断实例状态归属。</summary>
[CreateAssetMenu(menuName = "游戏配置/章节波次配置")]
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "章节波次配置")]
public sealed class ChapterWaveConfiguration : ScriptableObject
{
    [Header("任务目标")]
    [Min(1)]
    [SerializeField]
    private int ganadoTarget = 15;
    [Min(1)]
    [SerializeField]
    private int sawmanTarget = 2;
    [Min(1f)]
    [SerializeField]
    private float survivalDuration = 360f;
    [Min(1)]
    [SerializeField, Tooltip("入村战斗达到此总击杀数时鸣钟，普通敌人与电锯敌人合计。")]
    private int bellKillTarget = 15;
    [Min(1f)]
    [SerializeField, Tooltip("入村战斗达到此生存秒数时鸣钟。")]
    private float bellSurvivalDuration = 600f;

    public enum VillagePatrolRole
    {
        [InspectorName("独立驻守岗")]
        Guard = 0,
        [InspectorName("单兵定线巡逻")]
        Route = 1
    }

    [System.Serializable]
    public struct VillagePatrolPost
    {
        [Tooltip("岗位标识，仅用于面板识别。")]
        public string label;
        [Tooltip("驻守岗原地张望；定线巡逻按路点往返移动。")]
        public VillagePatrolRole role;
        [Tooltip("出生与岗位基准世界坐标。")]
        public Vector3 spawnPosition;
        [Tooltip("是否使用下方自定义初始朝向。")]
        public bool overrideInitialYaw;
        [Tooltip("自定义初始偏航角（度）。")]
        public float initialYaw;
        [Tooltip("仅定线巡逻使用，按顺序往返行走的世界坐标路点。")]
        public Vector3[] routeWaypoints;
        [Min(0f), Tooltip("到达路点或驻守轮次的最短停留观察秒数。")]
        public float dwellMinSeconds;
        [Min(0f), Tooltip("到达路点或驻守轮次的最长停留观察秒数。")]
        public float dwellMaxSeconds;
        [Range(0f, 120f), Tooltip("停留观察期间相对基准朝向的最大左右张望半角（度）。")]
        public float lookSweepAngle;
    }

    [Header("村庄巡逻和增援")]
    [SerializeField, Min(1), Tooltip("每累计击杀这么多名敌人，就获得等量增援。")]
    private int reinforcementSize = 4;

    [Header("村庄持续增援")]
    [Min(0)] public int villageReserve = 3;
    [Min(.2f)] public float villageReplenishInterval = 1.8f;
    [Min(1f)] public float villageArrivalHorizon = 4f;
    [SerializeField, Tooltip("开场村民的世界坐标，每个位置对应一名村民。")]
    private Vector3[] villagePatrolPositions;
    [SerializeField, Tooltip("开场村民个体岗位配置（驻守岗或单兵定线巡逻）；为空时自动回退到 villagePatrolPositions。")]
    private VillagePatrolPost[] villagePatrolPosts;
    [SerializeField, Tooltip("房屋内或墙后可出来追击的位置。检查净空、导航、玩家所在区域和镜头可见性后才会使用。")]
    private ReinforcementSite[] villageReinforcementSites;

    [System.Serializable]
    internal struct ReinforcementSite
    {
        public Vector3 position;
        public Bounds excludedPlayerArea;
    }
    [Header("固定三波")]
    [Min(1)]
    [SerializeField]
    private int firstWaveGanado = 7;
    [Min(0)]
    [SerializeField]
    private int firstWaveSawman = 0;
    [Min(0)]
    [SerializeField]
    private int secondWaveGanado = 5;
    [Min(0)]
    [SerializeField]
    private int secondWaveSawman = 1;
    [Min(0)]
    [SerializeField]
    private int thirdWaveGanado = 5;
    [Min(0)]
    [SerializeField]
    private int thirdWaveSawman = 1;
    [Range(0.05f, 0.95f)]
    [SerializeField]
    private float nextWaveRemainingRatio = 0.3f;
    [Min(0f)]
    [SerializeField]
    private float secondWaveDelay = 2f;
    [Min(0f)]
    [SerializeField]
    private float waveSpawnInterval = 0.12f;
    [Min(0.1f)]
    [SerializeField]
    private float spawnRetryDelay = 1f;
    internal int NormalKillTarget => ganadoTarget;
    internal int ChainsawKillTarget => sawmanTarget;
    internal float SurvivalSeconds => survivalDuration;
    internal int BellKillTarget => bellKillTarget;
    internal float BellSurvivalSeconds => bellSurvivalDuration;
    internal int ReinforcementSize => reinforcementSize;

    [SerializeField, Min(1f), Tooltip("农场门村庄侧的电锯人触发距离。")]
    private float farmEntranceRadius = 6f;
    [SerializeField, Min(1), Tooltip("普通村民击杀达到该数值时触发农场登场。")]
    private int farmEntranceKills = 6;
    [SerializeField, Min(1f), Tooltip("战斗计时达到该秒数时触发农场登场。")]
    private float farmEntranceSeconds = 120f;
    [SerializeField, Min(1f), Tooltip("本章登场的电锯人最大生命值。")]
    private float entranceSawmanHealth = 360f;

    internal float FarmEntranceRadius => farmEntranceRadius;
    internal int FarmEntranceKills => farmEntranceKills;
    internal float FarmEntranceSeconds => farmEntranceSeconds;
    internal float EntranceSawmanHealth => entranceSawmanHealth;
    internal Vector3[] VillagePatrolPositions => villagePatrolPositions;
    internal VillagePatrolPost[] VillagePatrolPosts => villagePatrolPosts;
    internal ReinforcementSite[] VillageReinforcementSites => villageReinforcementSites;

    internal int VillagePatrolCount
    {
        get
        {
            if (villagePatrolPosts != null && villagePatrolPosts.Length > 0)
            {
                return villagePatrolPosts.Length;
            }

            if (villagePatrolPositions != null)
            {
                return villagePatrolPositions.Length;
            }

            return 0;
        }
    }

    internal VillagePatrolPost GetVillagePatrolPost(int index)
    {
        if (villagePatrolPosts != null && villagePatrolPosts.Length > 0)
        {
            return villagePatrolPosts[index];
        }

        Vector3 spawnPosition = Vector3.zero;
        if (villagePatrolPositions != null && index >= 0 && index < villagePatrolPositions.Length)
        {
            spawnPosition = villagePatrolPositions[index];
        }

        return new VillagePatrolPost
        {
            label = "岗位" + index,
            role = VillagePatrolRole.Guard,
            spawnPosition = spawnPosition,
            overrideInitialYaw = false,
            initialYaw = 0f,
            routeWaypoints = null,
            dwellMinSeconds = 2.5f,
            dwellMaxSeconds = 4.5f,
            lookSweepAngle = 35f
        };
    }

    internal bool ValidateVillage()
    {
        int patrolCount = VillagePatrolCount;
        if (bellKillTarget < 1 || bellSurvivalDuration < 1f || float.IsInfinity(bellSurvivalDuration) ||
            reinforcementSize <= 0 || patrolCount < reinforcementSize ||
            villageReinforcementSites == null || villageReinforcementSites.Length == 0 ||
            farmEntranceKills <= 0 || farmEntranceRadius < 1f || !float.IsFinite(farmEntranceRadius) ||
            farmEntranceSeconds < 1f || !float.IsFinite(farmEntranceSeconds) ||
            entranceSawmanHealth < 1f || !float.IsFinite(entranceSawmanHealth))
        {
            return false;
        }

        if (villagePatrolPosts != null && villagePatrolPosts.Length > 0)
        {
            for (int index = 0; index < villagePatrolPosts.Length; index++)
            {
                VillagePatrolPost post = villagePatrolPosts[index];
                if (post.dwellMinSeconds < 0f || post.dwellMaxSeconds < post.dwellMinSeconds)
                {
                    return false;
                }

                if (post.role == VillagePatrolRole.Route && (post.routeWaypoints == null || post.routeWaypoints.Length < 2))
                {
                    return false;
                }
            }
        }

        return true;
    }
    internal int FirstWaveNormalCount => firstWaveGanado;
    internal int FirstWaveChainsawCount => firstWaveSawman;
    internal int OrdinalTwoWaveNormalCount => secondWaveGanado;
    internal int OrdinalTwoWaveChainsawCount => secondWaveSawman;
    internal int OrdinalThreeWaveNormalCount => thirdWaveGanado;
    internal int OrdinalThreeWaveChainsawCount => thirdWaveSawman;
    internal float AdvanceRemainingRatio => nextWaveRemainingRatio;
    internal float SubsequentWaveDelay => secondWaveDelay;
    internal float GenerateInterval => waveSpawnInterval;
    internal float RetryInterval => spawnRetryDelay;

    public bool Validate(out string field)
    {
        field = null;
        if (ganadoTarget < 1 || ganadoTarget > firstWaveGanado + secondWaveGanado + thirdWaveGanado)
        {
            field = nameof(ganadoTarget);
        }
        else if (sawmanTarget < 1 || sawmanTarget > firstWaveSawman + secondWaveSawman + thirdWaveSawman)
        {
            field = nameof(sawmanTarget);
        }
        else if (firstWaveGanado < 1 || firstWaveSawman < 0 || secondWaveGanado < 0 || secondWaveSawman < 0 || thirdWaveGanado < 0 || thirdWaveSawman < 0)
        {
            field = "三波生成数量";
        }
        else if (!(survivalDuration >= 1f) || float.IsInfinity(survivalDuration))
        {
            field = nameof(survivalDuration);
        }
        else if (!(nextWaveRemainingRatio >= .05f && nextWaveRemainingRatio <= .95f))
        {
            field = nameof(nextWaveRemainingRatio);
        }
        else if (!(secondWaveDelay >= 0f && waveSpawnInterval >= 0f && spawnRetryDelay >= .1f) || float.IsInfinity(secondWaveDelay) || float.IsInfinity(waveSpawnInterval) || float.IsInfinity(spawnRetryDelay))
        {
            field = "生成间隔";
        }

        return field == null;
    }
}
