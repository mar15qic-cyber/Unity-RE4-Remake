using System;
using System.Collections;
using System.Collections.Generic;
using GameArchitecture;
using UnityEngine;

/// <summary>
/// 第一章精简任务管理器。
/// 统一负责有限敌人储备、补位、计时、进度和通关判定。
/// </summary>
/// <remarks>章节任务宿主，持有 MissionRulesModel 并调用 MissionSpawnExecutor 执行生成；目标来自当前波次配置，终局通过 GameManager 提交唯一结果。</remarks>
public partial class ChapterOneMissionManager : Singleton<ChapterOneMissionManager>, IManualSingleton
{
    protected override bool Persistent => false;

    [Header("普通敌人预制件")]
    public GameObject[] ganadoPrefabs;
    /// <summary>电锯敌人模板。绑定主场景层级中停用的 SawMan 对象，任务运行时从该对象克隆实例。</summary>
    [Header("电锯敌人模板")]
    [Tooltip("绑定主场景层级中停用的 SawMan 对象，任务运行时从该对象克隆实例。")]
    public GameObject sawmanTemplate;
    [Header("刷新点")]
    public Transform[] spawnPoints;
    [Min(0.1f)]
    public float spawnSnapDistance = 3f;
    [Min(0.1f)]
    public float spawnSnapHeight = 0.45f;
    [Min(0f)]
    public float minimumPlayerSpawnDistance = 10f;
    [Min(0.1f)]
    public float occupiedSpawnRadius = 2f;
    [Header("出生实体净空")]
    [Tooltip("出生点检查使用的默认角色半径；预制件带胶囊碰撞体时会自动采用其真实尺寸。")]
    [Min(0.1f)]
    public float defaultSpawnCapsuleRadius = 0.35f;
    [Tooltip("出生点检查使用的默认角色高度；预制件带胶囊碰撞体时会自动采用其真实尺寸。")]
    [Min(0.2f)]
    public float defaultSpawnCapsuleHeight = 1.7f;
    [Tooltip("胶囊从地面抬起的距离，避免把正常地面接触误判成阻挡。")]
    [Min(0.005f)]
    public float spawnClearanceSkin = 0.05f;
    [Header("谷堆出生排除")]
    [Tooltip("谷堆中心附近不允许生成敌人，避免开局就把敌人放入高风险绕行区域。")]
    public Vector3 haystackSpawnExclusionCenter = new Vector3(2.4f, 0f, 14f);
    [Min(0.1f)]
    public float haystackSpawnExclusionRadius = 4.5f;
    [Header("章节规则")]
    [UnityEngine.Serialization.FormerlySerializedAs("波次配置")]
    [UnityEngine.InspectorName("波次配置")]
    public ChapterWaveConfiguration waveConfiguration;
    public int ganadoTarget => waveConfiguration.NormalKillTarget;
    public int sawmanTarget => waveConfiguration.ChainsawKillTarget;
    public float survivalDuration
    {
        get
        {
            if (bellSequence != null)
            {
                return waveConfiguration.BellSurvivalSeconds;
            }

            return waveConfiguration.SurvivalSeconds;
        }
    }
    public int firstWaveGanado => waveConfiguration.FirstWaveNormalCount;
    public int firstWaveSawman => waveConfiguration.FirstWaveChainsawCount;
    public int secondWaveGanado => waveConfiguration.OrdinalTwoWaveNormalCount;
    public int secondWaveSawman => waveConfiguration.OrdinalTwoWaveChainsawCount;
    public int thirdWaveGanado => waveConfiguration.OrdinalThreeWaveNormalCount;
    public int thirdWaveSawman => waveConfiguration.OrdinalThreeWaveChainsawCount;
    public float nextWaveRemainingRatio => waveConfiguration.AdvanceRemainingRatio;
    public float secondWaveDelay => waveConfiguration.SubsequentWaveDelay;
    public float waveSpawnInterval => waveConfiguration.GenerateInterval;
    public float spawnRetryDelay => waveConfiguration.RetryInterval;

    [Header("诊断")]
    public bool logMissionEvents;
    public int GanadoKills => Rules.NormalKill;
    public int SawmanKills => Rules.ChainsawKill;
    public float ElapsedGameplaySeconds => Rules.UsedTime;
    public bool IsRunning => Rules.RuntimeMiddle;
    public bool IsCompleted => Rules.Completed;
    public MissionProgressSnapshot LatestSnapshot => BuildSnapshot();

    /// <summary>任务击杀数、波次或计时变化时通知订阅者（如任务 HUD）。</summary>
    public event Action<MissionProgressSnapshot> ProgressChanged;
    private readonly Dictionary<VillagerController, MissionEnemyType> trackedEnemies = new();
    /// <summary>生成身份令牌映射，确保池化复用的敌人拥有唯一规则编号。</summary>
    private readonly Dictionary<VillagerController, int> trackedSpawnTokens = new Dictionary<VillagerController, int>();
    /// <summary>待按上限与存活时间规则归还对象池的尸体队列。</summary>
    private readonly List<PooledCorpseRecord> activeCorpses = new List<PooledCorpseRecord>();
    private readonly HashSet<VillagerController> trackedStoryAxeEnemies = new HashSet<VillagerController>();
    private readonly HashSet<GameObject> storyDlcPrefabs = new HashSet<GameObject>();
    private int nextSpawnToken = 1;
    private int storyReinforcementSelectionIndex;
    private GameObject storyPitchforkPrefab;
    private GameObject storyAxePrefab;
    private Transform runtimeEnemyContainer;
    private const int PrewarmPerGanadoPrefab = 3;
    private const int MaxActiveCorpseCount = 6;
    private const float MaxCorpseLifetimeSeconds = 18f;
    private const float MinRecycleDistanceToPlayer = 6f;

    private struct PooledCorpseRecord
    {
        internal VillagerController enemy;
        internal float diedTime;
    }
    private LeonController player;
    private int spawnedGanado => Rules.NormalHasGenerate;
    private int spawnedSawman => Rules.ChainsawHasGenerate;

    private int lastDisplayedRemainingSecond = -1;
    private Coroutine startupRoutine;
    private Coroutine waveRoutine;
    private int currentWave => Rules.Wave;
    public MissionRulesModel Rules { get; } = new MissionRulesModel();

    private MissionSpawnExecutor generate;
    private GameManager bindingMatch;
    private VillageBellSequence bellSequence;
    private bool villagePatrolReady;
    private float nextReinforcementTime = -1f;
    public bool IsBellEnding { get; private set; }
    internal bool UsesBellEnding => bellSequence != null;
    internal int BellKillTarget => waveConfiguration.BellKillTarget;
    bool HasWalkableNavigationNodes() => generate.HasWalkableNavigationNodes();
    GameObject GetNextGanadoPrefab() => generate.GetNextGanadoPrefab();
    internal bool Prepare(GameManager match, EnemyAIManager enemyGroup, HouseThreeTraversalGeometry traversal)
    {
        RegisterDropEligibilityPolicy();
        bindingMatch = match;
        player = match.player;
        currentSessionEnemyGroup = enemyGroup;
        EnsureRuntimeEnemyContainer();
        trackedSpawnTokens.Clear();
        activeCorpses.Clear();
        generate = new MissionSpawnExecutor(this, player, traversal, enemyGroup.preciseTraversal, trackedEnemies, runtimeEnemyContainer);
        if (!ValidateConfiguration())
        {
            return false;
        }

        RefreshStoryDlcEnemyPrefabs();
        PrewarmGanadoPools();

        if (gameObject.scene.path == VillageBellSequence.VillageScenePath)
        {
            if (!waveConfiguration.ValidateVillage() || siegeSequence == null || !siegeSequence.HasSceneBindings)
            {
                Debug.LogError("第一章波次资产或村庄围攻场景配置无效。", this);
                return false;
            }
            bellSequence = VillageBellSequence.Load(transform);
            if (bellSequence == null)
            {
                return false;
            }
        }

        bindingMatch.OnPlayerDied += StopExecute;
        if (UsesBellEnding)
        {
            generate.PrepareEntranceActors(sawmanTemplate);
            Rules.InitializeVillage(BellKillTarget, survivalDuration, waveConfiguration.VillagePatrolCount,
                waveConfiguration.ReinforcementSize);
            Rules.EnableContinuousVillage(waveConfiguration.VillagePatrolCount + Mathf.Max(0, waveConfiguration.villageReserve));
        }
        else
        {
            Rules.Initialize(ganadoTarget, sawmanTarget, survivalDuration, nextWaveRemainingRatio);
        }
        return true;
    }

    internal IEnumerator PrepareStaged(GameManager match, EnemyAIManager enemyGroup, HouseThreeTraversalGeometry traversal,
        VillageBellSequence preloadedBell, Action<float> onProgress, Action<bool> onComplete)
    {
        RegisterDropEligibilityPolicy();
        bindingMatch = match;
        player = match.player;
        currentSessionEnemyGroup = enemyGroup;
        EnsureRuntimeEnemyContainer();
        trackedSpawnTokens.Clear();
        activeCorpses.Clear();
        generate = new MissionSpawnExecutor(this, player, traversal, enemyGroup.preciseTraversal, trackedEnemies, runtimeEnemyContainer);
        if (!ValidateConfiguration())
        {
            if (onComplete != null)
            {
                onComplete(false);
            }

            yield break;
        }

        RefreshStoryDlcEnemyPrefabs();
        yield return PrewarmGanadoPoolsStaged(progress =>
        {
            if (onProgress != null)
            {
                onProgress(0.35f * progress);
            }
        });

        if (gameObject.scene.path == VillageBellSequence.VillageScenePath)
        {
            if (!waveConfiguration.ValidateVillage() || siegeSequence == null || !siegeSequence.HasSceneBindings)
            {
                Debug.LogError("第一章波次资产或村庄围攻场景配置无效。", this);
                if (onComplete != null)
                {
                    onComplete(false);
                }

                yield break;
            }

            VillageBellSequence loadedBell = null;
            yield return VillageBellSequence.LoadStaged(transform, preloadedBell, sequence =>
            {
                loadedBell = sequence;
            });
            bellSequence = loadedBell;
            if (bellSequence == null)
            {
                if (onComplete != null)
                {
                    onComplete(false);
                }

                yield break;
            }
        }

        if (onProgress != null)
        {
            onProgress(0.80f);
        }

        bindingMatch.OnPlayerDied += StopExecute;
        if (UsesBellEnding)
        {
            generate.PrepareEntranceActors(sawmanTemplate);
            if (onProgress != null)
            {
                onProgress(0.95f);
            }

            yield return null;
            Rules.InitializeVillage(BellKillTarget, survivalDuration, waveConfiguration.VillagePatrolCount,
                waveConfiguration.ReinforcementSize);
            Rules.EnableContinuousVillage(waveConfiguration.VillagePatrolCount + Mathf.Max(0, waveConfiguration.villageReserve));
        }
        else
        {
            Rules.Initialize(ganadoTarget, sawmanTarget, survivalDuration, nextWaveRemainingRatio);
        }

        if (onProgress != null)
        {
            onProgress(1f);
        }

        if (onComplete != null)
        {
            onComplete(true);
        }
    }

    private EnemyAIManager currentSessionEnemyGroup;
    internal bool TracksVillageEnemy(VillagerController enemy)
    {
        return trackedEnemies.ContainsKey(enemy);
    }

    private float nextQuietPatrolTime = -1f;
    internal bool OpenReleaseMission()
    {
        if (!UsesBellEnding)
        {
            startupRoutine = StartCoroutine(StartMissionWhenInitialEnemiesReady());
            return true;
        }

        RemoveUnmanagedRuntimeEnemies();
        Rules.BeginFirstWave();
        int total = waveConfiguration.VillagePatrolCount;
        for (int index = 0; index < total; index++)
        {
            ChapterWaveConfiguration.VillagePatrolPost post = waveConfiguration.GetVillagePatrolPost(index);
            GameObject selectedPrefab = ResolveStoryPatrolPrefab(index, total);
            bool selectedStoryAxe = storyAxePrefab != null && selectedPrefab == storyAxePrefab;
            VillagerController enemy = generate.GeneratePatrol(selectedPrefab, post);
            if (enemy == null && (selectedPrefab == storyPitchforkPrefab || selectedPrefab == storyAxePrefab))
            {
                selectedStoryAxe = false;
                enemy = generate.GeneratePatrol(GetNextGanadoPrefab(), post);
            }

            if (!RegisterSpawn(enemy, MissionEnemyType.Ganado, false, selectedStoryAxe))
            {
                Debug.LogError($"[第一章任务] 开场巡逻点 {post.spawnPosition} 找不到可用的导航和站立空间。", this);
                List<VillagerController> rollbackEnemies = new List<VillagerController>(trackedEnemies.Keys);
                for (int i = 0; i < rollbackEnemies.Count; i++)
                {
                    ReturnOrDestroyEnemy(rollbackEnemies[i]);
                }

                UnsubscribeAllEnemies();
                return false;
            }
        }

        villagePatrolReady = true;
        LogMission("开场村民已就位，等待村民发现玩家。");
        return true;
    }

    internal IEnumerator OpenReleaseMissionStaged(Action<float> onProgress, Action<bool> onComplete)
    {
        if (!UsesBellEnding)
        {
            bool opened = OpenReleaseMission();
            if (onProgress != null)
            {
                onProgress(1f);
            }

            if (onComplete != null)
            {
                onComplete(opened);
            }

            yield break;
        }

        RemoveUnmanagedRuntimeEnemies();
        Rules.BeginFirstWave();
        int total = waveConfiguration.VillagePatrolCount;
        for (int index = 0; index < total; index++)
        {
            ChapterWaveConfiguration.VillagePatrolPost post = waveConfiguration.GetVillagePatrolPost(index);
            GameObject selectedPrefab = ResolveStoryPatrolPrefab(index, total);
            bool selectedStoryAxe = storyAxePrefab != null && selectedPrefab == storyAxePrefab;
            VillagerController enemy = generate.GeneratePatrol(selectedPrefab, post);
            if (enemy == null && (selectedPrefab == storyPitchforkPrefab || selectedPrefab == storyAxePrefab))
            {
                selectedStoryAxe = false;
                enemy = generate.GeneratePatrol(GetNextGanadoPrefab(), post);
            }

            if (!RegisterSpawn(enemy, MissionEnemyType.Ganado, false, selectedStoryAxe))
            {
                Debug.LogError($"[第一章任务] 开场巡逻点 {post.spawnPosition} 找不到可用的导航和站立空间。", this);
                List<VillagerController> rollbackEnemies = new List<VillagerController>(trackedEnemies.Keys);
                for (int i = 0; i < rollbackEnemies.Count; i++)
                {
                    ReturnOrDestroyEnemy(rollbackEnemies[i]);
                }

                UnsubscribeAllEnemies();
                if (onComplete != null)
                {
                    onComplete(false);
                }

                yield break;
            }

            if (onProgress != null)
            {
                onProgress((float)(index + 1) / total);
            }

            if ((index + 1) % 2 == 0)
            {
                yield return null;
            }
        }

        villagePatrolReady = true;
        LogMission("开场村民已就位，等待村民发现玩家。");
        if (onComplete != null)
        {
            onComplete(true);
        }
    }
    void OnEnable()
    {
        RegisterDropEligibilityPolicy();
    }

    void Start()
    {
        RegisterDropEligibilityPolicy();
    }

    /// <summary>实现基类的 OnDestroy 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    protected override void OnDestroy()
    {
        UnregisterDropEligibilityPolicy();
        if (bindingMatch != null)
        {
            bindingMatch.OnPlayerDied -= StopExecute;
        }

        StopExecute();
        UnsubscribeAllEnemies();
        ClearGanadoPools();
        if (runtimeEnemyContainer != null)
        {
            Destroy(runtimeEnemyContainer.gameObject);
            runtimeEnemyContainer = null;
        }
        base.OnDestroy();
    }

    void OnDisable()
    {
        UnregisterDropEligibilityPolicy();
        StopExecute();
    }

    private System.Func<VillagerController, bool> cachedDropEligibilityPolicy;

    internal void RegisterDropEligibilityPolicy()
    {
        if (DropManager.HasInstance)
        {
            if (cachedDropEligibilityPolicy == null)
            {
                cachedDropEligibilityPolicy = EvaluateReserveKnifeDropEligibility;
            }

            DropManager.Instance.SetReserveKnifeEligibilityPolicy(cachedDropEligibilityPolicy);
        }
    }

    internal void UnregisterDropEligibilityPolicy()
    {
        if (DropManager.HasInstance && cachedDropEligibilityPolicy != null)
        {
            DropManager.Instance.ClearReserveKnifeEligibilityPolicy(cachedDropEligibilityPolicy);
        }
    }

    private bool EvaluateReserveKnifeDropEligibility(VillagerController enemy)
    {
        if (enemy == null || !UsesBellEnding || enemy.missionEnemyType != MissionEnemyType.Ganado)
        {
            return false;
        }

        return TracksVillageEnemy(enemy);
    }
    internal void StopExecute()
    {
        Rules.Stop();
        if (siegeSequence != null)
        {
            siegeSequence.Cancel();
        }
        villagePatrolReady = false;
        nextQuietPatrolTime = -1f;
        nextReinforcementTime = -1f;
        if (startupRoutine != null)
        {
            StopCoroutine(startupRoutine);
        }

        if (waveRoutine != null)
        {
            StopCoroutine(waveRoutine);
        }

        startupRoutine = waveRoutine = null;
    }

    void Update()
    {
#if DEVELOPMENT_BUILD
        if (bellSequence != null && !IsBellEnding && VillageBellSequence.TryClaimPreview(gameObject.scene.handle))
        {
            CompleteMission(MissionCompletionReason.Survival);
            return;
        }
#endif
        bool enteredHouse = ObserveVillageApproach(out bool approachedFarm);
        StartVillageCombatIfReady();
        UpdateCorpsePoolRecycling();
        if (!IsRunning || IsCompleted)
        {
            UpdateQuietPatrol();
            return;
        }

        if (!IsPlayerAlive())
        {
            StopExecute();
            PublishProgress(true);
            return;
        }

        if (!CanAdvanceGameplay())
        {
            return;
        }

        Rules.AdvanceTime(Time.deltaTime);
        PublishProgress(false);
        if (Rules.ReachSurvival)
        {
            CompleteMission(MissionCompletionReason.Survival);
            return;
        }

        if (UsesBellEnding)
        {
            Rules.ObserveVillageEntrances(enteredHouse, approachedFarm, waveConfiguration.FarmEntranceKills,
                waveConfiguration.FarmEntranceSeconds);
            if (TryBeginVillageEntrance())
            {
                return;
            }

            UpdateVillageReinforcements();
        }
    }

    private void StartVillageCombatIfReady()
    {
        if (!villagePatrolReady || !currentSessionEnemyGroup.IsCombatUnlocked || !IsPlayerAlive())
        {
            return;
        }

        villagePatrolReady = false;
        nextQuietPatrolTime = -1f;
        Rules.CompleteCurrentWaveGenerate(true);
        PublishProgress(true);
        LogMission("村民发现玩家，开始战斗和生存计时。");
        VillageLeonDialogue.Report(player, VillageSpeechCue.CombatStart);
    }

    private void UpdateQuietPatrol()
    {
        if (!villagePatrolReady || currentSessionEnemyGroup == null || !currentSessionEnemyGroup.AwaitsVillageDiscovery
            || !IsPlayerAlive() || bindingMatch == null || bindingMatch.IsTerminal
            || !bindingMatch.Permission.Current.AllowMissionTimer || Time.timeScale <= 0f || Rules.AliveCount > 0)
        {
            return;
        }
        if (nextQuietPatrolTime < 0f)
        {
            nextQuietPatrolTime = Time.time + 8f;
        }
        if (Time.time < nextQuietPatrolTime)
        {
            return;
        }
        GameObject prefab = ResolveStoryReinforcementPrefab();
        storyReinforcementSelectionIndex++;
        bool selectedStoryAxe = storyAxePrefab != null && prefab == storyAxePrefab;
        VillagerController enemy = generate.GenerateReinforcement(prefab);
        if (enemy == null && (prefab == storyPitchforkPrefab || prefab == storyAxePrefab))
        {
            selectedStoryAxe = false;
            enemy = generate.GenerateReinforcement(GetNextGanadoPrefab());
        }

        if (RegisterSpawn(enemy, MissionEnemyType.Ganado, false, selectedStoryAxe))
        {
            nextQuietPatrolTime = -1f;
        }
        else
        {
            nextQuietPatrolTime = Time.time + spawnRetryDelay;
        }
    }

    private void UpdateVillageReinforcements()
    {
        if (Rules.PendingReinforcements <= 0)
        {
            nextReinforcementTime = -1f;
            return;
        }

        if (nextReinforcementTime < 0f)
        {
            nextReinforcementTime = Time.time + secondWaveDelay;
        }

        if (Time.time < nextReinforcementTime)
        {
            return;
        }

        // 估算赶路时间，仅控制储备数量，不因连续击杀缩短生成间隔。
        int approaching = 0;
        int nearby = 0;
        foreach (var actor in trackedEnemies.Keys)
        {
            if (actor == null || actor.IsDead)
            {
                continue;
            }
            float distance = Vector3.Distance(player.transform.position, actor.transform.position);
            if (distance <= 6f)
            {
                nearby++;
            }
            else if (distance <= 6f + EnemyContext.StandingChaseAgentSpeed * waveConfiguration.villageArrivalHorizon)
            {
                approaching++;
            }
        }
        if (nearby + approaching >= waveConfiguration.VillagePatrolCount &&
            Rules.AliveCount - nearby >= waveConfiguration.villageReserve)
        {
            nextReinforcementTime = Time.time + .5f;
            return;
        }

        GameObject prefab = ResolveStoryReinforcementPrefab();
        storyReinforcementSelectionIndex++;
        bool selectedStoryAxe = storyAxePrefab != null && prefab == storyAxePrefab;
        VillagerController enemy = generate.GenerateReinforcement(prefab);
        if (enemy == null && (prefab == storyPitchforkPrefab || prefab == storyAxePrefab))
        {
            selectedStoryAxe = false;
            enemy = generate.GenerateReinforcement(GetNextGanadoPrefab());
        }

        if (RegisterSpawn(enemy, MissionEnemyType.Ganado, true, selectedStoryAxe))
        {
            nextReinforcementTime = Time.time + Mathf.Max(.2f, waveConfiguration.villageReplenishInterval);

        }
        else
        {
            nextReinforcementTime = Time.time + spawnRetryDelay;
        }
    }

    IEnumerator StartMissionWhenInitialEnemiesReady()
    {
        Rules.BeginFirstWave();
        yield return SpawnFixedWave(firstWaveGanado, firstWaveSawman);
        Rules.CompleteCurrentWaveGenerate(false);
        RemoveUnmanagedRuntimeEnemies();
        startupRoutine = null;
        Rules.CompleteCurrentWaveGenerate(true);
        lastDisplayedRemainingSecond = -1;
        PublishProgress(true);
        LogMission("首批敌人已就位，第一章任务开始。");
    }

    IEnumerator SpawnFixedWave(int ganadoCount, int sawmanCount)
    {
        for (int index = 0; index < sawmanCount; index++)
        {
            while (!TrySpawnEnemy(sawmanTemplate, MissionEnemyType.Sawman))
            {
                yield return new WaitForSeconds(spawnRetryDelay);
            }

            if (waveSpawnInterval > 0f)
            {
                yield return new WaitForSeconds(waveSpawnInterval);
            }
        }

        for (int index = 0; index < ganadoCount; index++)
        {
            GameObject prefab = ResolveStoryReinforcementPrefab();
            storyReinforcementSelectionIndex++;
            bool selectedStoryAxe = storyAxePrefab != null && prefab == storyAxePrefab;
            bool spawned = TrySpawnEnemy(prefab, MissionEnemyType.Ganado, selectedStoryAxe);
            while (!spawned)
            {
                yield return new WaitForSeconds(spawnRetryDelay);
                if (selectedStoryAxe || prefab == storyPitchforkPrefab)
                {
                    prefab = GetNextGanadoPrefab();
                    selectedStoryAxe = false;
                }

                spawned = TrySpawnEnemy(prefab, MissionEnemyType.Ganado, selectedStoryAxe);
            }

            if (waveSpawnInterval > 0f)
            {
                yield return new WaitForSeconds(waveSpawnInterval);
            }
        }
    }

    IEnumerator StartNextWave()
    {
        if (secondWaveDelay > 0f)
        {
            yield return new WaitForSeconds(secondWaveDelay);
        }

        Rules.BeginSubsequentWave();
        if (currentWave == 2)
        {
            yield return SpawnFixedWave(secondWaveGanado, secondWaveSawman);
        }
        else if (currentWave == 3)
        {
            yield return SpawnFixedWave(thirdWaveGanado, thirdWaveSawman);
        }

        Rules.CompleteCurrentWaveGenerate(false);
        waveRoutine = null;
        PublishProgress(true);
        LogMission($"第 {currentWave} 波敌人已全部进入战场。");
    }

    bool TrySpawnEnemy(GameObject prefab, MissionEnemyType enemyType, bool storyAxe = false)
    {
        bool usePool = enemyType == MissionEnemyType.Ganado;
        return RegisterSpawn(generate.Generate(prefab, usePool), enemyType, false, storyAxe);
    }

    private bool RegisterSpawn(VillagerController enemy, MissionEnemyType enemyType, bool reinforcement = false, bool storyAxe = false)
    {
        if (enemy == null)
        {
            return false;
        }

        int spawnToken = nextSpawnToken;
        nextSpawnToken++;
        if (!Rules.RegisterGenerate(spawnToken, enemyType, reinforcement))
        {
            ReturnOrDestroyEnemy(enemy);
            return false;
        }

        trackedSpawnTokens[enemy] = spawnToken;
        GameObject enemyObject = enemy.gameObject;
        enemy.missionEnemyType = enemyType;
        EnemyCombatTimeline.Register(enemy, currentWave);
        trackedEnemies.Add(enemy, enemyType);
        if (enemyType == MissionEnemyType.Ganado)
        {
            enemy.InitializePhaseFourParticipants();
            enemy.SetStoryPlagaMutationBlocked(true);
            if (storyAxe)
            {
                trackedStoryAxeEnemies.Add(enemy);
            }
        }

        enemy.Died += OnMissionEnemyDied;
        if (!enemyObject.activeSelf)
        {
            enemyObject.SetActive(true);
        }

        LogMission($"生成{GetEnemyDisplayName(enemyType)}，普通敌人储备进度 {spawnedGanado}/{ConfiguredGanadoReserve}，电锯敌人储备进度 {spawnedSawman}/{ConfiguredSawmanReserve}。");
        return true;
    }

    void OnMissionEnemyDied(VillagerController enemy)
    {
        if (enemy == null || !trackedEnemies.Remove(enemy, out MissionEnemyType /* 敌人类型。 */ enemyType))
        {
            return;
        }

        enemy.Died -= OnMissionEnemyDied;
        trackedStoryAxeEnemies.Remove(enemy);
        StartVillageCombatIfReady();

        int spawnToken;
        if (!trackedSpawnTokens.TryGetValue(enemy, out spawnToken))
        {
            spawnToken = enemy.GetInstanceID();
        }
        else
        {
            trackedSpawnTokens.Remove(enemy);
        }

        Rules.RegisterDeath(spawnToken, IsPlayerAlive());
        EnqueuePooledCorpse(enemy, enemyType);
        if (villagePatrolReady && IsPlayerAlive())
        {
            if (Rules.AliveCount == 0)
            {
                nextQuietPatrolTime = Time.time + 8f;
            }
            return;
        }
        if (!IsRunning || IsCompleted || !IsPlayerAlive())
        {
            Rules.Stop();
            PublishProgress(true);
            return;
        }

        if (enemyType == MissionEnemyType.Sawman)
        {
            VillageLeonDialogue.Report(player, VillageSpeechCue.SawKilled);
        }
        LogMission($"击杀{GetEnemyDisplayName(enemyType)}，当前进度：普通敌人 {GanadoKills}/{ganadoTarget}，电锯敌人 {SawmanKills}/{sawmanTarget}。");
        PublishProgress(true);
        if (Rules.ReachElimination)
        {
            CompleteMission(MissionCompletionReason.Extermination);
            return;
        }

        if (!UsesBellEnding && ShouldStartNextWave() && waveRoutine == null)
        {
            waveRoutine = StartCoroutine(StartNextWave());
        }
    }

    void CompleteMission(MissionCompletionReason reason)
    {
        if (IsCompleted || IsBellEnding || !IsPlayerAlive())
        {
            return;
        }

        MissionResult result = new MissionResult(reason, BuildSnapshot(true));
        if (bellSequence != null)
        {
            IsBellEnding = true;
            StopExecute();
            PublishProgress(true);
            bellSequence.Begin(bindingMatch, currentSessionEnemyGroup, () => CommitCompletion(result));
            return;
        }

        CommitCompletion(result);
    }

    private void CommitCompletion(MissionResult result)
    {
        if (!bindingMatch.TryCompleteMission(result))
        {
            Rules.Stop();
            PublishProgress(true);
            return;
        }

        Rules.ConfirmComplete();
        Rules.Stop();
        if (startupRoutine != null)
        {
            StopCoroutine(startupRoutine);
            startupRoutine = null;
        }

        if (waveRoutine != null)
        {
            StopCoroutine(waveRoutine);
            waveRoutine = null;
        }

        PublishProgress(true);
        // 分支选出的文字“已通过歼灭路线完成第一章。”。
        string selectedValue1;
        if (result.CompletionReason == MissionCompletionReason.Extermination)
        {
            selectedValue1 = "已通过歼灭路线完成第一章。";
        }
        else
        {
            selectedValue1 = "已通过生存路线完成第一章。";
        }

        LogMission(selectedValue1);
    }

    bool ValidateConfiguration()
    {
        bool valid = true;
        if (ganadoPrefabs == null || ganadoPrefabs.Length == 0)
        {
            Debug.LogError("[第一章任务] 未配置普通敌人预制件。", this);
            valid = false;
        }

        if (sawmanTemplate == null)
        {
            Debug.LogError("[第一章任务] 未配置场景层级中的电锯敌人模板。", this);
            valid = false;
        }

        if (spawnPoints == null || spawnPoints.Length == 0)
        {
            Debug.LogError("[第一章任务] 未配置刷新点。", this);
            valid = false;
        }

        if (!HasWalkableNavigationNodes())
        {
            Debug.LogError("[第一章任务] 当前场景没有可用寻路图。", this);
            valid = false;
        }

        return valid;
    }

    int ConfiguredGanadoReserve => firstWaveGanado + secondWaveGanado + thirdWaveGanado;

    int ConfiguredSawmanReserve => firstWaveSawman + secondWaveSawman + thirdWaveSawman;

    bool ShouldStartNextWave() => Rules.CanAdvanceWave;
    public static bool HasReachedWaveAdvanceThreshold(int activeEnemyCount, int baselineEnemyCount, float remainingRatio) => MissionRulesModel.ReachWaveThreshold(activeEnemyCount, baselineEnemyCount, remainingRatio);
    bool CanAdvanceGameplay()
    {
        if (Time.timeScale <= 0f)
        {
            return false;
        }

        if (currentSessionEnemyGroup == null || !currentSessionEnemyGroup.IsCombatUnlocked)
        {
            return false;
        }

        if (bindingMatch == null || !bindingMatch.Permission.Current.AllowMissionTimer)
        {
            return false;
        }

        return true;
    }

    bool IsPlayerAlive()
    {
        if (player == null)
        {
            return false;
        }

        return player.Health == null || !player.Health.IsDead;
    }

    void PublishProgress(bool force)
    {
        int remainingSecond = Mathf.CeilToInt(Mathf.Max(0f, survivalDuration - ElapsedGameplaySeconds));
        if (!force && remainingSecond == lastDisplayedRemainingSecond)
        {
            return;
        }

        lastDisplayedRemainingSecond = remainingSecond;
        global::System.Action<global::MissionProgressSnapshot> receiverValue2 = ProgressChanged;
        if (!global::System.Object.ReferenceEquals(receiverValue2, null))
        {
            receiverValue2.Invoke(BuildSnapshot());
        }
    }

    MissionProgressSnapshot BuildSnapshot(bool completed = false) => Rules.Snapshot(completed);
    void UnsubscribeAllEnemies()
    {
        foreach (VillagerController enemy in trackedEnemies.Keys)
        {
            if (enemy != null)
            {
                enemy.Died -= OnMissionEnemyDied;
            }
        }

        trackedEnemies.Clear();
        trackedStoryAxeEnemies.Clear();
        trackedSpawnTokens.Clear();
        activeCorpses.Clear();
    }

    private void EnsureRuntimeEnemyContainer()
    {
        if (runtimeEnemyContainer != null)
        {
            return;
        }

        GameObject container = new GameObject("RuntimeEnemyContainer");
        if (gameObject.scene.IsValid())
        {
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(container, gameObject.scene);
        }

        runtimeEnemyContainer = container.transform;
    }

    private void PrewarmGanadoPools()
    {
        if (GameObjectPoolManager.Instance == null)
        {
            return;
        }

        if (ganadoPrefabs != null)
        {
            for (int i = 0; i < ganadoPrefabs.Length; i++)
            {
                GameObject prefab = ganadoPrefabs[i];
                if (prefab != null)
                {
                    GameObjectPoolManager.Instance.Prewarm(prefab, PrewarmPerGanadoPrefab);
                }
            }
        }

        PrewarmStoryDlcPools();
    }

    private IEnumerator PrewarmGanadoPoolsStaged(Action<float> onProgress)
    {
        if (GameObjectPoolManager.Instance == null)
        {
            if (onProgress != null)
            {
                onProgress(1f);
            }

            yield break;
        }

        List<GameObject> uniquePrefabs = new List<GameObject>();
        if (ganadoPrefabs != null)
        {
            for (int i = 0; i < ganadoPrefabs.Length; i++)
            {
                GameObject prefab = ganadoPrefabs[i];
                if (prefab != null && !uniquePrefabs.Contains(prefab))
                {
                    uniquePrefabs.Add(prefab);
                }
            }
        }

        List<GameObject> storyPrefabs = new List<GameObject>(storyDlcPrefabs);
        for (int i = 0; i < storyPrefabs.Count; i++)
        {
            if (storyPrefabs[i] != null && !uniquePrefabs.Contains(storyPrefabs[i]))
            {
                uniquePrefabs.Add(storyPrefabs[i]);
            }
        }

        int total = uniquePrefabs.Count;
        if (total == 0)
        {
            if (onProgress != null)
            {
                onProgress(1f);
            }

            yield break;
        }

        for (int i = 0; i < total; i++)
        {
            int prewarmCount = PrewarmPerGanadoPrefab;
            if (storyDlcPrefabs.Contains(uniquePrefabs[i]))
            {
                prewarmCount = 1;
            }

            GameObjectPoolManager.Instance.Prewarm(uniquePrefabs[i], prewarmCount);
            if (onProgress != null)
            {
                onProgress((float)(i + 1) / total);
            }

            yield return null;
        }

    }

    private void ClearGanadoPools()
    {
        if (GameObjectPoolManager.HasInstance)
        {
            if (ganadoPrefabs != null)
            {
                for (int i = 0; i < ganadoPrefabs.Length; i++)
                {
                    GameObject prefab = ganadoPrefabs[i];
                    if (prefab != null)
                    {
                        GameObjectPoolManager.Instance.ClearPool(prefab);
                    }
                }
            }

            foreach (GameObject prefab in storyDlcPrefabs)
            {
                if (prefab != null)
                {
                    GameObjectPoolManager.Instance.ClearPool(prefab);
                }
            }
        }

        storyDlcPrefabs.Clear();
        storyPitchforkPrefab = null;
        storyAxePrefab = null;
    }

    private void RefreshStoryDlcEnemyPrefabs()
    {
        storyPitchforkPrefab = null;
        storyAxePrefab = null;
        storyDlcPrefabs.Clear();
        storyReinforcementSelectionIndex = 0;

        IReadOnlyList<DlcEnemyRegistration> registrations = DlcContentRegistry.Shared.Enemies;
        int eligibleCount = 0;
        int loadedCount = 0;
        for (int index = 0; index < registrations.Count; index++)
        {
            DlcEnemyRegistration entry = registrations[index];
            if (!entry.AllowInStory)
            {
                continue;
            }

            bool isPitchfork = string.Equals(entry.EnemyId, "p4_ganado_pitchfork", StringComparison.Ordinal);
            bool isAxe = string.Equals(entry.EnemyId, "p4_ganado_axe", StringComparison.Ordinal);
            if (!isPitchfork && !isAxe)
            {
                continue;
            }

            eligibleCount++;
            string packageName = ResolveDlcPackageName(entry.OwnerDlcId);

            GameObject loadedPrefab;
            bool loaded = HotUpdateBootstrap.TryLoadDlcAssetSync<GameObject>(packageName, entry.PrefabAddress, out loadedPrefab);
            if (!loaded || loadedPrefab == null)
            {
                Debug.LogWarning("[第一章任务] 主线加载 DLC 敌人失败：package=" + packageName + ", address=" + entry.PrefabAddress + ", enemyId=" + entry.EnemyId);
                continue;
            }

            loadedCount++;
            if (isPitchfork && storyPitchforkPrefab == null)
            {
                storyPitchforkPrefab = loadedPrefab;
                storyDlcPrefabs.Add(loadedPrefab);
            }
            else if (isAxe && storyAxePrefab == null)
            {
                storyAxePrefab = loadedPrefab;
                storyDlcPrefabs.Add(loadedPrefab);
            }
        }

        if (eligibleCount == 0)
        {
            Debug.LogWarning("[第一章任务] 未注册主线可用的草叉或投斧村民，当前敌人注册数=" + registrations.Count);
        }
        else if (loadedCount == 0)
        {
            Debug.LogWarning("[第一章任务] 主线 DLC 敌人预制件均未加载成功，草叉/战斧将使用普通敌人回退。");
        }
        else if (loadedCount > 0)
        {
            Debug.Log("[第一章任务] 主线 DLC 敌人预制件已加载：草叉=" + (storyPitchforkPrefab != null) + "，战斧=" + (storyAxePrefab != null) + "，数量=" + loadedCount);
        }
    }

    internal static string ResolveDlcPackageName(string ownerDlcId)
    {
        DlcContentRegistry registry = DlcContentRegistry.Shared;
        if (registry != null && registry.LoadedPackages != null)
        {
            IReadOnlyList<DlcPackageDescriptor> packages = registry.LoadedPackages;
            for (int index = 0; index < packages.Count; index++)
            {
                DlcPackageDescriptor package = packages[index];
                if (string.Equals(package.DlcId, ownerDlcId, StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(package.PackageName))
                {
                    return package.PackageName;
                }
            }
        }

        if (string.Equals(ownerDlcId, "dlc_enemies", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(ownerDlcId))
        {
            return "DLC_Enemies";
        }

        return ownerDlcId;
    }

    private void PrewarmStoryDlcPools()
    {
        foreach (GameObject prefab in storyDlcPrefabs)
        {
            if (prefab != null)
            {
                GameObjectPoolManager.Instance.Prewarm(prefab, 1);
            }
        }
    }

    private int CountLivingStoryAxeEnemies()
    {
        int count = 0;
        foreach (VillagerController enemy in trackedStoryAxeEnemies)
        {
            if (enemy != null && !enemy.IsDead)
            {
                count++;
            }
        }

        return count;
    }

    // 先决定位次，专用敌人不消耗普通村民的外观轮换。
    private GameObject ResolveStoryPatrolPrefab(int index, int total)
    {
        GameObject selected = SelectStoryPatrolPrefab(index, total, storyPitchforkPrefab, storyAxePrefab, null);
        if (selected != null)
        {
            return selected;
        }
        return GetNextGanadoPrefab();
    }

    private GameObject ResolveStoryReinforcementPrefab()
    {
        int livingAxeCount = CountLivingStoryAxeEnemies();
        GameObject selected = SelectStoryReinforcementPrefab(storyReinforcementSelectionIndex, livingAxeCount,
            storyPitchforkPrefab, storyAxePrefab, null);
        if (selected != null)
        {
            return selected;
        }
        return GetNextGanadoPrefab();
    }

    internal static GameObject SelectStoryPatrolPrefab(int index, int total, GameObject pitchforkPrefab, GameObject axePrefab, GameObject fallbackPrefab)
    {
        if (total < 2)
        {
            return fallbackPrefab;
        }

        int pitchforkIndex = 2;
        if (total <= pitchforkIndex)
        {
            pitchforkIndex = 0;
        }

        int axeIndex = 5;
        if (axeIndex >= total)
        {
            axeIndex = total - 1;
        }

        if (axeIndex == pitchforkIndex)
        {
            axeIndex = total - 1;
        }

        if (index == pitchforkIndex && pitchforkPrefab != null)
        {
            return pitchforkPrefab;
        }

        if (index == axeIndex && axePrefab != null)
        {
            return axePrefab;
        }

        return fallbackPrefab;
    }

    internal static GameObject SelectStoryReinforcementPrefab(int selectionIndex, int livingAxeCount, GameObject pitchforkPrefab, GameObject axePrefab, GameObject fallbackPrefab)
    {
        int cycleIndex = selectionIndex % 10;
        if (cycleIndex < 0)
        {
            cycleIndex += 10;
        }

        bool pitchforkSlot = cycleIndex == 0 || cycleIndex == 1;
        bool axeSlot = cycleIndex == 2 || cycleIndex == 3;
        if (pitchforkSlot && pitchforkPrefab != null)
        {
            return pitchforkPrefab;
        }

        if (axeSlot)
        {
            if (livingAxeCount < 2 && axePrefab != null)
            {
                return axePrefab;
            }

            if (pitchforkPrefab != null)
            {
                return pitchforkPrefab;
            }
        }

        return fallbackPrefab;
    }

    private void ReturnOrDestroyEnemy(VillagerController enemy)
    {
        if (enemy == null)
        {
            return;
        }

        enemy.Died -= OnMissionEnemyDied;
        trackedStoryAxeEnemies.Remove(enemy);
        bool returnedToPool = false;
        if (GameObjectPoolManager.HasInstance && enemy.GetComponent<PooledObject>() != null)
        {
            returnedToPool = GameObjectPoolManager.Instance.Return(enemy.gameObject);
        }

        if (!returnedToPool)
        {
            enemy.gameObject.SetActive(false);
            Destroy(enemy.gameObject);
        }
    }

    private void EnqueuePooledCorpse(VillagerController enemy, MissionEnemyType enemyType)
    {
        if (enemy == null || enemyType != MissionEnemyType.Ganado || enemy.GetComponent<PooledObject>() == null)
        {
            return;
        }

        for (int i = 0; i < activeCorpses.Count; i++)
        {
            if (activeCorpses[i].enemy == enemy)
            {
                return;
            }
        }

        activeCorpses.Add(new PooledCorpseRecord
        {
            enemy = enemy,
            diedTime = Time.time
        });
    }

    private void UpdateCorpsePoolRecycling()
    {
        if (activeCorpses.Count == 0 || Time.timeScale <= 0f)
        {
            return;
        }

        for (int i = activeCorpses.Count - 1; i >= 0; i--)
        {
            VillagerController corpse = activeCorpses[i].enemy;
            if (corpse == null || !corpse.gameObject.activeInHierarchy)
            {
                activeCorpses.RemoveAt(i);
            }
        }

        while (activeCorpses.Count > MaxActiveCorpseCount)
        {
            int recycleIndex = -1;
            for (int i = 0; i < activeCorpses.Count; i++)
            {
                if (!activeCorpses[i].enemy.IsQTEControlled)
                {
                    recycleIndex = i;
                    break;
                }
            }

            if (recycleIndex < 0)
            {
                break;
            }

            VillagerController oldest = activeCorpses[recycleIndex].enemy;
            activeCorpses.RemoveAt(recycleIndex);
            ReturnOrDestroyEnemy(oldest);
        }

        Camera mainCamera = null;
        if (player != null)
        {
            mainCamera = player.playerCamera;
        }

        if (mainCamera == null)
        {
            mainCamera = Camera.main;
        }

        float minDistSqr = MinRecycleDistanceToPlayer * MinRecycleDistanceToPlayer;
        for (int i = 0; i < activeCorpses.Count; i++)
        {
            PooledCorpseRecord record = activeCorpses[i];
            if (record.enemy.IsQTEControlled)
            {
                continue;
            }

            if (Time.time - record.diedTime < MaxCorpseLifetimeSeconds)
            {
                continue;
            }

            bool farFromPlayer = true;
            if (player != null)
            {
                float distSqr = (record.enemy.transform.position - player.transform.position).sqrMagnitude;
                farFromPlayer = distSqr > minDistSqr;
            }

            bool outsideView = true;
            if (mainCamera != null && mainCamera.isActiveAndEnabled)
            {
                Vector3 viewport = mainCamera.WorldToViewportPoint(record.enemy.transform.position + Vector3.up * 0.4f);
                bool inFrustum = viewport.z > 0f
                    && viewport.x >= -0.05f
                    && viewport.x <= 1.05f
                    && viewport.y >= -0.05f
                    && viewport.y <= 1.05f;
                outsideView = !inFrustum;
            }

            if (farFromPlayer || outsideView)
            {
                activeCorpses.RemoveAt(i);
                ReturnOrDestroyEnemy(record.enemy);
                i--;
            }
        }
    }

    void RemoveUnmanagedRuntimeEnemies()
    {
        VillagerController[] activeEnemies = FindObjectsByType<VillagerController>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (VillagerController enemy in activeEnemies)
        {
            if (enemy == null || enemy.assassinationShowcaseIdle || trackedEnemies.ContainsKey(enemy))
            {
                continue;
            }

            Debug.LogWarning($"[第一章任务] 已移除未登记的运行时敌人“{enemy.name}”。", enemy);
            Destroy(enemy.gameObject);
        }
    }

    void LogMission(string message)
    {
        if (logMissionEvents)
        {
            Debug.Log("[第一章任务] " + message, this);
        }
    }

    static string GetEnemyDisplayName(MissionEnemyType enemyType)
    {
        if (enemyType == MissionEnemyType.Sawman)
        {
            return "电锯敌人";
        }
        else
        {
            return "普通敌人";
        }
    }

    public static bool MeetsExterminationRequirement(int ganadoKills, int sawmanKills, int requiredGanadoKills, int requiredSawmanKills) => MissionRulesModel.ReachEliminationTarget(ganadoKills, sawmanKills, requiredGanadoKills, requiredSawmanKills);
    public static bool MeetsSurvivalRequirement(float elapsedSeconds, float requiredSeconds) => MissionRulesModel.ReachSurvivalTarget(elapsedSeconds, requiredSeconds);
}
