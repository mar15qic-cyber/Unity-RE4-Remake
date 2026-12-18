using System;
using System.Collections.Generic;
using System.Reflection;
using GameArchitecture;
using UnityEngine;

/// <summary>
/// 主场景启动的统一入口。Unity 先执行各服务启动，再由此组件验证引用、准备任务并开放输入。
/// 通过序列化引用直接调用本局宿主；启动许可句柄在准备期间阻断输入、计时和模拟，失败时保留阻断。
/// </summary>
[DefaultExecutionOrder(1000)]
[DisallowMultipleComponent]
[RequireComponent(typeof(GameManager))]
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "场景启动入口")]
public sealed class SceneStartupEntry : MonoBehaviour, IMercenaryBattlefieldBridge
{
    /// <summary>启动状态；由入口写入，诊断和验证代码只读，枚举顺序保留序列化兼容。</summary>
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "场景启动入口+启动阶段")]
    public enum StartupPhase
    {
        /// <summary>初始准备阶段，许可占用尚未释放。</summary>
        [UnityEngine.InspectorName("准备")]
        Prepare,
        /// <summary>引用和任务准备完成，已开始开放本局玩法。</summary>
        [UnityEngine.InspectorName("运行")]
        Runtime,
        /// <summary>验证或任务准备失败，维持启动阻断并记录错误。</summary>
        [UnityEngine.InspectorName("配置错误")]
        ConfigurationError,
        /// <summary>组件已停用，停止任务推进并关闭输入放行。</summary>
        [UnityEngine.InspectorName("已关闭")]
        HasClose
    }

    /// <summary>当前启动阶段；Start、ReportFailure 和 OnDisable 更新此状态。</summary>
    public StartupPhase Phase { get; private set; }
    internal bool IsReadyForLoadingHandoff { get; private set; }

    /// <summary>同一对象上的对局宿主，提供终局模型和启动占用服务。</summary>
    [Header("本局服务")]
    [UnityEngine.Serialization.FormerlySerializedAs("对局")]
    [UnityEngine.InspectorName("对局")]
    public GameManager match;
    /// <summary>任务宿主；验证后按 Prepare、OpenReleaseMission 顺序启动。</summary>
    [UnityEngine.Serialization.FormerlySerializedAs("任务")]
    [UnityEngine.InspectorName("任务")]
    public ChapterOneMissionManager mission;
    /// <summary>本局敌群；验证玩家绑定，再登记本局运行服务。</summary>
    [UnityEngine.Serialization.FormerlySerializedAs("敌群")]
    [UnityEngine.InspectorName("敌群")]
    public EnemyAIManager enemyGroup;
    /// <summary>界面宿主；任务进度先绑定，启动占用释放后再连接整体界面。</summary>
    [UnityEngine.Serialization.FormerlySerializedAs("界面")]
    [UnityEngine.InspectorName("界面")]
    public GameUIManager interfaceValue;
    /// <summary>本局背包宿主，必须绑定当前玩家。</summary>
    [UnityEngine.Serialization.FormerlySerializedAs("背包")]
    [UnityEngine.InspectorName("背包")]
    public InventoryManager inventory;
    /// <summary>本局仓库宿主，必须绑定当前玩家及同一背包。</summary>
    [UnityEngine.Serialization.FormerlySerializedAs("仓库")]
    [UnityEngine.InspectorName("仓库")]
    public StorageBoxManager storage;
    /// <summary>教学宿主，验证输入桥、武器与提示引用后连接教学。</summary>
    [UnityEngine.Serialization.FormerlySerializedAs("教学")]
    [UnityEngine.InspectorName("教学")]
    public TutorialManager tutorial;
    /// <summary>背包场景加载入口，启动时验证主相机与游戏画布引用。</summary>
    [UnityEngine.Serialization.FormerlySerializedAs("背包界面")]
    [UnityEngine.InspectorName("背包界面")]
    public InventorySceneLoader inventoryInterface;
    /// <summary>三号屋通路几何，任务生成与分区导航必须使用同一实例。</summary>
    [Header("本局路线")]
    [UnityEngine.Serialization.FormerlySerializedAs("通路")]
    [UnityEngine.InspectorName("通路")]
    public HouseThreeTraversalGeometry traversal;
    /// <summary>正式分区导航实例；播放时同时核对其运行期登记。</summary>
    [Header("正式分区导航")]
    [UnityEngine.Serialization.FormerlySerializedAs("分区导航")]
    [UnityEngine.InspectorName("分区导航")]
    public HouseThreeRegionNavigation regionNavigation;
    /// <summary>玩家楼梯辅助，任务准备成功后调用 PrepareTraversal。</summary>
    [UnityEngine.Serialization.FormerlySerializedAs("玩家楼梯")]
    [UnityEngine.InspectorName("玩家楼梯")]
    public LeonPlayerStairRampRuntime playerStair;
    /// <summary>入口持有的启动阻断句柄；成功后只释放自己的占用，停用运行入口时重新申请。</summary>
    private GameArchitecture.GameplayPermissionHandle startupOccupancy;
    private GameArchitecture.ISceneModeBootstrapper activeModeBootstrapper;
    private UnityEngine.UI.Image startupCover;
    private bool managedByLoadingOverlay;

    private sealed class MercenaryEnemyTrackRecord
    {
        public int SpawnIdentity;
        public VillagerController Enemy;
        public bool IsRanged;
        public bool IsChainsaw;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public int HitCount;
        public float FirstHitTime;
#endif
    }

    private sealed class LocalEnemiesDlcContext : IDlcServiceContext
    {
        public IDlcContentRegistry Registry
        {
            get
            {
                return DlcContentRegistry.Shared;
            }
        }

        public string PackageName
        {
            get
            {
                return "DLC_Enemies";
            }
        }

        public string PackageVersion
        {
            get
            {
                return "1.0.0";
            }
        }

        public void LogInfo(string message)
        {
            Debug.Log("[DLC_Enemies] " + message);
        }

        public void LogWarning(string message)
        {
            Debug.LogWarning("[DLC_Enemies] " + message);
        }
    }

    private readonly Dictionary<VillagerController, MercenaryEnemyTrackRecord> mercenaryAliveEnemies = new Dictionary<VillagerController, MercenaryEnemyTrackRecord>();
    private readonly Dictionary<VillagerController, MissionEnemyType> mercenaryTrackedForExecutor = new Dictionary<VillagerController, MissionEnemyType>();
    private readonly List<VillagerController> mercenaryDeadBuffer = new List<VillagerController>(16);
    private MissionSpawnExecutor mercenarySpawnExecutor;
    private Transform mercenarySpawnRoot;
    private int mercenarySpawnIdentitySeed = 10000;
    private bool mercenaryPlayerDeathSubscribed;
    private AudioSource mercenaryBgmSource;
    private AudioSource mercenarySfxSource;
    private string activeMercenaryBgmState = string.Empty;
    private readonly Dictionary<string, AudioClip> mercenaryAudioCache = new Dictionary<string, AudioClip>(StringComparer.Ordinal);
    private GameObject mercenaryMayhemAuraRoot;
    private ParticleSystem mercenaryMayhemSmokePs;
    private ParticleSystem mercenaryMayhemWispPs;
    private ParticleSystem mercenaryMayhemSparkPs;
    private ParticleSystem mercenaryMayhemNeckPs;
    private ParticleSystem mercenaryMayhemBurstRingPs;
    private ParticleSystem mercenaryMayhemBurstWavePs;
    private Texture2D mercenaryVfxSmokeTex;
    private Texture2D mercenaryVfxSparkTex;
    private Material mercenaryVfxSmokeMat;
    private Material mercenaryVfxWispMat;
    private Material mercenaryVfxBurstWaveMat;
    private Material mercenaryVfxSparkMat;
    private bool mercenaryMayhemActive;
    private float mercenaryMayhemAimFade = 1f;
    private GameArchitecture.GameplayPermissionHandle mercenaryFinishSlowMoHandle;
    private bool mercenaryFinishSlowMoActive;
    private GameArchitecture.GameplayPermissionHandle mercenaryResultFreezeHandle;
    private bool mercenaryResultFreezeActive;
#if UNITY_EDITOR
    [SerializeField, Tooltip("仅用于佣兵对照试玩。开局时保留原生命和伤害，仍按修正后的击杀归属计时。")]
    private bool useOriginalMercenaryBalance;
#endif
    private bool applyMercenaryBalance;
    private LeonController mercenaryHealthOwner;
    private (float initial, float max, float current) originalPlayerHealth;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
    private float mercenaryDamageTaken;
    private float mercenaryHealing;
    private int mercenarySplashKills;
    private int mercenaryTechniqueKills;
    private int mercenaryOrdinarySamples;
    private int mercenaryOrdinaryHits;
    private float mercenaryOrdinaryDuration;
#endif
    private bool mercenaryCombatEventsSubscribed;
    private bool mercenaryPlayerHealthSubscribed;
    private float lastMercenaryPlayerHealth = -1f;
    private float lastMercenaryBonusVoiceTime = -10f;
    private readonly List<ParticleSystem> mercenaryMayhemSystems = new List<ParticleSystem>(8);
    private readonly List<Material> mercenaryVfxMaterials = new List<Material>(8);
    private readonly List<AudioSource> mercenaryMutedSceneSources = new List<AudioSource>();

    public event Action<int, int, bool> EnemyKilled;
    public event Action<int, int, int, bool> EnemyKilledDetailed;
    public event Action<float> MayhemChargeEarned;
    public event Action PlayerHealthDepleted;
    public event Action PlayerDied;
    public event Action<bool> EliteEnemySpawned;

    public IReadOnlyList<DlcEnemyRegistration> RegisteredDlcEnemies
    {
        get
        {
            return DlcContentRegistry.Shared.Enemies;
        }
    }

    public int AliveEnemyCount
    {
        get
        {
            return mercenaryAliveEnemies.Count;
        }
    }

    public int AliveRangedCount
    {
        get
        {
            int count = 0;
            foreach (KeyValuePair<VillagerController, MercenaryEnemyTrackRecord> pair in mercenaryAliveEnemies)
            {
                if (pair.Key != null && !pair.Key.IsDead && pair.Value.IsRanged)
                {
                    count++;
                }
            }

            return count;
        }
    }

    public int AliveChainsawCount
    {
        get
        {
            int count = 0;
            foreach (KeyValuePair<VillagerController, MercenaryEnemyTrackRecord> pair in mercenaryAliveEnemies)
            {
                if (pair.Key != null && !pair.Key.IsDead && pair.Value.IsChainsaw)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>Unity 初始回调；仅在对局宿主绑定正确时申请启动阻断。</summary>
#if UNITY_EDITOR
    [Header("编辑器战斗白盒")]
    [Tooltip("只在独立白盒场景中使用任务模板列表，每个模板保持一名敌人。")]
    public bool combatWhitebox;

    public enum CombatScenario
    {
        [InspectorName("原有混战")] Mixed,
        [InspectorName("背抱协攻")] RearAssist,
        [InspectorName("电锯协攻")] RearSaw,
        [InspectorName("协攻者中断")] RearInterrupted,
        [InspectorName("近角双弹")] ClosePair,
        [InspectorName("大角度夹击")] SplitPair,
        [InspectorName("六人近战")] Six,
        [InspectorName("十人广场")] Square,
        [InspectorName("远近混战")] Ranged,
        [InspectorName("抱摔波及")] ThrowContact
    }

    [Header("敌群专项验证（仅白盒，进入播放前选择）")]
    public CombatScenario whiteboxScenario;
    [Tooltip("专项普通村民")] public GameObject whiteboxVillager;
    [Tooltip("投掷敌人")] public GameObject whiteboxAxe;
    [Tooltip("远程敌人")] public GameObject whiteboxCrossbow;
    [Tooltip("电锯协攻专用模板")] public GameObject whiteboxSaw;
    public enum RearAssistant
    {
        [InspectorName("徒手")] Unarmed,
        [InspectorName("近战手斧")] MeleeAxe,
        [InspectorName("草叉")] Pitchfork,
        [InspectorName("电锯")] Saw
    }

    [Header("白盒快捷预览（F7 换协攻者，F8 背抱，F9 正面踢开）")]
    public RearAssistant whiteboxAssistant;
    [Tooltip("近战手斧，独立于投掷手斧")] public GameObject whiteboxMeleeAxe;
    [Tooltip("草叉协攻模板")] public GameObject whiteboxPitchfork;
    [Range(-60f, 60f)] public float whiteboxHelperAngle = 36f;
    [Tooltip("徒手起始距离。近战斧与草叉分别额外退开 0.55 米和 0.7 米，电锯靠近 0.25 米")]
    [Range(1.15f, 3.8f)] public float whiteboxHelperDistance = 1.6f;
    [Tooltip("仅专项抓取验证，开启后每隔 0.15 秒提交一次连按输入")]
    public bool whiteboxAutoEscape;
    private bool whiteboxFrontPreview;
    [Range(.3f, .6f)] public float whiteboxRecoverySeconds = .45f;

    private bool whiteboxPairPending;
    private LeonQTECoordinator whiteboxCoordinator;

    private System.Collections.IEnumerator WatchWhiteboxShortcut()
    {
        while (!match.IsTerminal)
        {
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            if (keyboard != null && keyboard.f7Key.wasPressedThisFrame && !whiteboxPairPending && !match.IsPaused)
            {
                whiteboxAssistant = (RearAssistant)(((int)whiteboxAssistant + 1) % 4);
                if (whiteboxScenario == CombatScenario.RearSaw)
                {
                    whiteboxScenario = CombatScenario.RearAssist;
                }
                string[] labels = { "徒手", "近战手斧", "草叉", "电锯" };
                Debug.Log("[战斗白盒] 下一次背抱协攻者 " + labels[(int)whiteboxAssistant], this);
            }
            if (keyboard != null && keyboard.f9Key.wasPressedThisFrame)
            {
                PreviewWhiteboxGrab(true);
            }
            else if (keyboard != null && keyboard.f8Key.wasPressedThisFrame)
            {
                PreviewWhiteboxRearGrab();
            }
            yield return null;
        }
    }

    [ContextMenu("战斗白盒/一键背抱（播放中 F8）")]
    public void PreviewWhiteboxRearGrab()
    {
        PreviewWhiteboxGrab(false);
    }

    private void PreviewWhiteboxGrab(bool front)
    {
        if (!Application.isPlaying || !IsCombatWhitebox || !isActiveAndEnabled ||
            Phase != StartupPhase.Runtime || match == null || match.IsTerminal || match.IsPaused ||
            whiteboxPairPending || whiteboxVillager == null || mercenarySpawnRoot == null)
        {
            return;
        }
        var coordinator = match.player.GetComponent<LeonQTECoordinator>();
        if (coordinator == null || coordinator.IsActive)
        {
            return;
        }
        whiteboxFrontPreview = front;
        StartCoroutine(RestartWhiteboxPair(coordinator));
    }

    private System.Collections.IEnumerator RestartWhiteboxPair(LeonQTECoordinator coordinator)
    {
        whiteboxPairPending = true;
        try
        {
            if (whiteboxScenario != CombatScenario.RearSaw && whiteboxScenario != CombatScenario.ThrowContact &&
                whiteboxScenario != CombatScenario.RearInterrupted)
            {
                whiteboxScenario = CombatScenario.RearAssist;
            }
            // 等退组、旧动作及碰撞体释放后再请求配对。
            ClearWhiteboxActors();
            yield return null;
            while (!match.IsTerminal && (match.IsPaused || match.player.ReserveRecovery ||
                match.player.currentState == LeonState.Staggered || match.player.currentState == LeonState.Traversing))
            {
                yield return null;
            }
            if (!match.IsTerminal && !coordinator.IsActive)
            {
                StartWhiteboxScenario();
                float deadline = Time.time + 2.1f;
                while (!match.IsTerminal && !coordinator.IsActive && Time.time < deadline)
                {
                    yield return null;
                }
                while (!match.IsTerminal && coordinator.IsActive)
                {
                    yield return null;
                }
                if (!match.IsTerminal)
                {
                    // 留出落地与踉跄动作尾端。
                    yield return new WaitForSeconds(.75f);
                    ClearWhiteboxActors();
                }
            }
        }
        finally
        {
            whiteboxFrontPreview = false;
            whiteboxPairPending = false;
        }
    }

    private void ClearWhiteboxActors()
    {
        foreach (Transform child in mercenarySpawnRoot)
        {
            var actor = child.GetComponent<VillagerController>();
            if (actor != null)
            {
                actor.Died -= HandleMercenaryEnemyDied;
                Destroy(actor.gameObject);
            }
        }
        mercenaryAliveEnemies.Clear();
        mercenaryTrackedForExecutor.Clear();
    }

    private void LogWhiteboxPhase(int session, QTEPhase phase)
    {
        Debug.Log($"[战斗白盒] {whiteboxScenario} 会话 {session} 阶段 {phase} 时间 {Time.time:F3} 生命 {match.player.Health.CurrentHealth:F1}", this);
    }

    private void StartWhiteboxScenario()
    {
        var player = match.player;
        player.hitReactionGrace = whiteboxRecoverySeconds;
        var coordinator = player.GetComponent<LeonQTECoordinator>();
        if (whiteboxCoordinator == null)
        {
            whiteboxCoordinator = coordinator;
            coordinator.OnQTEPhaseChanged += LogWhiteboxPhase;
        }
        bool rear = whiteboxScenario == CombatScenario.RearAssist || whiteboxScenario == CombatScenario.RearSaw ||
            whiteboxScenario == CombatScenario.RearInterrupted || whiteboxScenario == CombatScenario.ThrowContact;
        int count = 2;
        if (whiteboxScenario == CombatScenario.Six || whiteboxScenario == CombatScenario.Ranged)
        {
            count = 6;
        }
        else if (whiteboxScenario == CombatScenario.Square)
        {
            count = 10;
        }
        else if (whiteboxFrontPreview || whiteboxScenario == CombatScenario.ThrowContact)
        {
            count = 4;
        }
        for (int index = 0; index < count; index++)
        {
            GameObject prefab = whiteboxVillager;
            Vector3 local;
            if (whiteboxFrontPreview)
            {
                local = Vector3.forward * 1.05f;
                if (index > 0)
                {
                    local = new Vector3((index - 2) * .8f, 0f, 2.4f + .25f * (index % 2));
                }
            }
            else if (rear)
            {
                local = Vector3.back * 1.15f;
                Quaternion approach = Quaternion.Euler(0f, whiteboxHelperAngle, 0f);
                if (index == 1)
                {
                    local = approach * Vector3.forward * whiteboxHelperDistance;
                    if (whiteboxScenario == CombatScenario.RearSaw || whiteboxAssistant == RearAssistant.Saw)
                    {
                        prefab = whiteboxSaw;
                        local = approach * Vector3.forward * Mathf.Max(1.15f, whiteboxHelperDistance - .25f);
                    }
                    else if (whiteboxAssistant == RearAssistant.MeleeAxe)
                    {
                        prefab = whiteboxMeleeAxe;
                        local = approach * Vector3.forward * Mathf.Min(3.8f, whiteboxHelperDistance + .55f);
                    }
                    else if (whiteboxAssistant == RearAssistant.Pitchfork)
                    {
                        prefab = whiteboxPitchfork;
                        local = approach * Vector3.forward * Mathf.Min(3.8f, whiteboxHelperDistance + .7f);
                    }
                }
                else if (index > 1)
                {
                    float side = -.85f;
                    if (index == 3)
                    {
                        side = .85f;
                    }
                    local = approach * new Vector3(side, 0f, 2.75f);
                }
            }
            else if (count == 2)
            {
                float angle = 15f;
                if (whiteboxScenario == CombatScenario.SplitPair)
                {
                    angle = 45f;
                }
                local = Quaternion.Euler(0f, angle * (index * 2 - 1), 0f) * Vector3.forward * 2.2f;
            }
            else
            {
                local = new Vector3((index % 3 - 1) * 1.35f + .2f * (index % 2), 0f, 3f + index / 3 * 1.5f);
                if (whiteboxScenario == CombatScenario.Ranged && index >= 4)
                {
                    prefab = whiteboxAxe;
                    if (index == 5)
                    {
                        prefab = whiteboxCrossbow;
                    }
                    local.z = 9f;
                }
            }
            Vector3 offset = player.transform.rotation * local;
            var actor = mercenarySpawnExecutor.GenerateWhitebox(prefab, player.transform.position + offset,
                Quaternion.LookRotation(-offset));
            if (actor == null)
            {
                ReportFailure("专项白盒模板或站位无效，序号 " + index);
                return;
            }
            actor.InitializePhaseFourParticipants();
            actor.SetStoryPlagaMutationBlocked(true);
            actor.gameObject.SetActive(true);
            if (actor.TryGetComponent<ChainsawManAnimationBridge>(out var saw))
            {
                saw.PrepareWhiteboxAssist();
            }
            if (rear && index == 0 && actor.TryGetComponent<VillagerQTEParticipant>(out var participant))
            {
                participant.rearGrabProbability = 1f;
                StartCoroutine(RequestWhiteboxPair(coordinator, participant));
            }
            StartCoroutine(EngageScenarioEnemy(actor, coordinator));
        }
    }

    // 专项场景只固定首次请求，保留正式配对的站位、协攻筛选和接触检查。
    private System.Collections.IEnumerator RequestWhiteboxPair(LeonQTECoordinator coordinator, VillagerQTEParticipant grabber)
    {
        float deadline = Time.time + 2f;
        while (Time.time < deadline && !match.IsTerminal && grabber != null)
        {
            yield return null;
            if (coordinator.IsActive || grabber == null || match.IsTerminal)
            {
                yield break;
            }
            if (grabber.controller == null || !grabber.controller.IsRuntimeInitialized)
            {
                continue;
            }
            QTEKind kind = QTEKind.RearGrab;
            if (whiteboxFrontPreview)
            {
                kind = QTEKind.FrontGrab;
            }
            else if (enemyGroup.FindRearPartner(grabber.controller, match.player) == null)
            {
                continue;
            }
            if (coordinator.TryStart(kind, grabber, out int session))
            {
                while (whiteboxAutoEscape && coordinator.CurrentSessionId == session)
                {
                    if (coordinator.CurrentPhase == QTEPhase.WaitingForInput)
                    {
                        coordinator.SubmitEscapePress(session);
                        yield return new WaitForSeconds(.15f);
                    }
                    else
                    {
                        yield return null;
                    }
                }
                yield break;
            }
        }
        Debug.LogWarning($"[战斗白盒] 抓取预览未启动，最后拒绝原因 {coordinator.LastRejectionReason}", this);
    }

    private System.Collections.IEnumerator EngageScenarioEnemy(VillagerController actor, LeonQTECoordinator coordinator)
    {
        while (actor != null && !actor.IsRuntimeInitialized && !match.IsTerminal)
        {
            yield return null;
        }
        if (actor == null || match.IsTerminal)
        {
            yield break;
        }
        if (!enemyGroup.IsCombatUnlocked)
        {
            enemyGroup.UnlockCombatAtVillageEntrance(match.player);
        }
        enemyGroup.ReleaseEngagementOnHit(actor);
        actor.ReceiveVillagePursuitOrder(match.player.transform.position);
        if (whiteboxScenario == CombatScenario.RearAssist || whiteboxScenario == CombatScenario.RearSaw ||
            whiteboxScenario == CombatScenario.RearInterrupted || whiteboxScenario == CombatScenario.ThrowContact)
        {
            float nextSample = 0f;
            float stopAt = Time.time + 6f;
            while (actor != null && !actor.IsDead && !match.IsTerminal && Time.time < stopAt)
            {
                if (coordinator.CurrentPhase == QTEPhase.WaitingForInput && coordinator.IsRearHelper(actor))
                {
                    if (whiteboxScenario == CombatScenario.RearInterrupted)
                    {
                        actor.TakeHeavyFrontDamage(1f, actor.transform.position + Vector3.up);
                        Debug.Log($"[战斗白盒] 协攻受击 {Time.time:F3} 状态 {actor.CurrentState} 仍可协攻 {coordinator.IsRearHelper(actor)}", this);
                        yield break;
                    }
                    if (Time.time >= nextSample)
                    {
                        nextSample = Time.time + .24f;
                        float distance = Vector3.Distance(actor.transform.position, match.player.transform.position);
                        Debug.Log($"[战斗白盒] 协攻 {Time.time:F3} {actor.name} {actor.CurrentState} 夹角 {Vector3.SignedAngle(match.player.transform.forward, actor.transform.position - match.player.transform.position, Vector3.up):F0} 距离 {distance:F2} 范围 {actor.IsInAttackStartRange} 前摇 {actor.EstimatedWindup:F2} 时机 {match.player.RearStrikeReady(actor)}", this);
                    }
                }
                yield return null;
            }
        }
    }

    private bool IsCombatWhitebox => combatWhitebox && gameObject.scene.path == "Assets/Scenes/EnemyCombatWhitebox.unity";

    private void StartCombatWhitebox()
    {
        enemyGroup.BindingCurrentSession(false);
        mercenarySpawnRoot = new GameObject("白盒战斗敌人").transform;
        mercenarySpawnExecutor = new MissionSpawnExecutor(mission, match.player, null,
            Array.Empty<EnemyNavigationPreciseLink>(), mercenaryTrackedForExecutor, mercenarySpawnRoot);
        if (!mercenarySpawnExecutor.HasWalkableNavigationNodes())
        {
            ReportFailure("白盒寻路图没有可行走节点");
            return;
        }

        Phase = StartupPhase.Runtime;
        match.Permission.Release(startupOccupancy);
        interfaceValue.BindingCurrentSession(match);
        match.playerInput.SetSceneOpenRelease(true);
        StartCoroutine(WatchWhiteboxShortcut());
        if (whiteboxScenario != CombatScenario.Mixed)
        {
            StartWhiteboxScenario();
            return;
        }
        foreach (GameObject template in mission.ganadoPrefabs)
        {
            StartCoroutine(MaintainWhiteboxEnemy(template));
        }
        StartCoroutine(ReplenishWhiteboxInventory());
    }

    private System.Collections.IEnumerator MaintainWhiteboxEnemy(GameObject template)
    {
        var retry = new WaitForSeconds(0.5f);
        var delay = new WaitForSeconds(2f);
        while (!match.IsTerminal && whiteboxScenario == CombatScenario.Mixed)
        {
            if (match.IsPaused)
            {
                yield return retry;
                continue;
            }
            VillagerController spawned = mercenarySpawnExecutor.Generate(template);
            if (spawned == null)
            {
                yield return retry;
                continue;
            }
            spawned.InitializePhaseFourParticipants();
            spawned.SetStoryPlagaMutationBlocked(false);
            ApplyMercenaryPlagaProbability(spawned, 1f);
            spawned.gameObject.SetActive(true);
            int identity = ++mercenarySpawnIdentitySeed;
            mercenaryAliveEnemies.Add(spawned, new MercenaryEnemyTrackRecord
            {
                Enemy = spawned,
                SpawnIdentity = identity,
                IsRanged = spawned.PhaseFourRangedHost != null
            });
            mercenaryTrackedForExecutor.Add(spawned, MissionEnemyType.Ganado);
            spawned.Died += HandleMercenaryEnemyDied;
            StartCoroutine(NotifySpawnedMercenaryEnemy(spawned, identity));
            // 只等终局死亡事实，濒死、复起或爆虫展开仍占用同一位置。
            while (!match.IsTerminal && mercenaryAliveEnemies.ContainsKey(spawned))
            {
                yield return retry;
            }
            yield return delay;
        }
    }

    private System.Collections.IEnumerator ReplenishWhiteboxInventory()
    {
        var interval = new WaitForSeconds(1f);
        while (!match.IsTerminal)
        {
            yield return interval;
            if (match.IsPaused || match.IsTerminal)
            {
                continue;
            }
            foreach (var entry in inventory.initialItems)
            {
                if (entry.item == null)
                {
                    continue;
                }
                string id = entry.item.itemId;
                if (!id.EndsWith("_ammo", StringComparison.Ordinal) && !id.EndsWith("_grenade", StringComparison.Ordinal)
                    && id != "first_aid_spray" && id != "knife")
                {
                    continue;
                }
                int missing = entry.count - inventory.GetItemCount(id);
                if (missing > 0)
                {
                    inventory.AddItem(entry.item, missing);
                }
            }
        }
    }
#endif

    void Awake()
    {
        if (match != null && match.gameObject == gameObject)
        {
            managedByLoadingOverlay = Application.isPlaying && ChapterLoadingView.IsPresenting;
            startupOccupancy = RequestClosePermission(managedByLoadingOverlay);
            if (!managedByLoadingOverlay && Application.isPlaying && gameObject.scene.path == VillageBellSequence.VillageScenePath)
            {
                var cover = new GameObject("村庄首帧遮罩", typeof(Canvas));
                cover.transform.SetParent(transform, false);
                var canvas = cover.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 30000;
                var surface = new GameObject("全屏遮罩", typeof(UnityEngine.UI.Image));
                surface.transform.SetParent(cover.transform, false);
                startupCover = surface.GetComponent<UnityEngine.UI.Image>();
                startupCover.rectTransform.anchorMin = Vector2.zero;
                startupCover.rectTransform.anchorMax = Vector2.one;
                startupCover.rectTransform.offsetMin = Vector2.zero;
                startupCover.rectTransform.offsetMax = Vector2.zero;
                startupCover.color = Color.black;
                startupCover.raycastTarget = false;
            }
        }
    }

    /// <summary>Awake 或 OnDisable 调用，向本局许可服务申请输入、计时和模拟阻断并返回句柄。</summary>
    GameArchitecture.GameplayPermissionHandle RequestClosePermission(bool pauseAudio = false) => match.Permission.Request(new GameArchitecture.ObjectIdentity(GetInstanceID(), 1), true, true, pauseAudio, 0f);
    /// <summary>Start 和编辑器验证调用；按依赖顺序读取绑定，返回第一个错误字段，不修改服务状态。</summary>
    /// <returns>错误字段路径；全部有效时返回 null。</returns>
    public string ConfigurationError()
    {
        string commonError = ValidateCommonInfrastructure();
        if (commonError != null)
        {
            return commonError;
        }

        if (GameArchitecture.GameModeLaunchContext.CurrentMode != GameArchitecture.GameModeKind.StoryChapterOne)
        {
            GameArchitecture.ISceneModeBootstrapper bootstrapper;
            if (!DlcContentRegistry.Shared.TryGetSceneModeBootstrapper(GameArchitecture.GameModeLaunchContext.CurrentMode, out bootstrapper) || bootstrapper == null)
            {
                return "模式启动器未注册." + GameArchitecture.GameModeLaunchContext.CurrentMode;
            }

            return bootstrapper.ValidateModeConfiguration(this);
        }

#if UNITY_EDITOR
        if (IsCombatWhitebox)
        {
            return null;
        }
#endif
        return ValidateStoryChapterOneConfiguration();
    }

    private string ValidateCommonInfrastructure()
    {
        if (!CurrentSceneAvailable(match) || match.gameObject != gameObject)
        {
            return nameof(match);
        }

        if (!CurrentSceneAvailable(match.player))
        {
            return "对局.player";
        }

        if (!CurrentSceneAvailable(match.playerInput) || match.playerInput.gameObject != match.player.gameObject || !match.playerInput.waitingSceneOpenRelease)
        {
            return "对局.玩家输入";
        }

        if (!CurrentSceneAvailable(enemyGroup) || enemyGroup.scenePlayer != match.player)
        {
            return "敌群.场景玩家";
        }

        string tuning = enemyGroup.ValidateSceneConfiguration();
        if (tuning != null)
        {
            return "敌群." + tuning;
        }

#if UNITY_EDITOR
        if (IsCombatWhitebox)
        {
            if (!CurrentSceneAvailable(mission) || mission.spawnPoints == null || mission.spawnPoints.Length == 0
                || mission.ganadoPrefabs == null || mission.ganadoPrefabs.Length == 0)
            {
                return "白盒敌人模板或生成点";
            }
            foreach (GameObject template in mission.ganadoPrefabs)
            {
                if (template == null || template.GetComponent<VillagerController>() == null)
                {
                    return "白盒敌人模板";
                }
            }
            return ValidateSessionInterface();
        }
#endif
        if (!CurrentSceneAvailable(traversal) || !traversal.IsReady || !traversal.HasEntranceSupport)
        {
            return nameof(traversal);
        }

        if (!CurrentSceneAvailable(regionNavigation) || regionNavigation.ConfigurationError() != null || regionNavigation.traversal != traversal)
        {
            return nameof(regionNavigation);
        }

        if (Application.isPlaying && HouseThreeRegionNavigation.Current != regionNavigation)
        {
            return "分区导航未启动";
        }

        if (!CurrentSceneAvailable(playerStair))
        {
            return nameof(playerStair);
        }

        string slopeError = playerStair.ConfigurationError();
        if (slopeError != null)
        {
            return "玩家楼梯." + slopeError;
        }

        var window = match.player.GetComponent<LeonWindowTraversal>();
        if (window == null || window.platformNavigation != regionNavigation)
        {
            return "玩家窗口.楼层和路线";
        }

        return ValidateSessionInterface();
    }

    private string ValidateSessionInterface()
    {
        if (!CurrentSceneAvailable(inventory) || inventory.currentSessionPlayer != match.player)
        {
            return nameof(inventory);
        }

        if (!BelongsToCurrentScene(inventoryInterface) || inventoryInterface.mainCamera == null || inventoryInterface.gameCanvas == null)
        {
            return nameof(inventoryInterface);
        }

        if (!BelongsToCurrentScene(interfaceValue))
        {
            return nameof(interfaceValue);
        }

        if (interfaceValue.playerInputBridge != match.playerInput)
        {
            return "界面.playerInputBridge";
        }

        if (interfaceValue.pauseMenu == null)
        {
            return "界面.pauseMenu";
        }

        if (!interfaceValue.HasOptionsMenu)
        {
            return "界面.optionsTabManager";
        }

        if (interfaceValue.gameOverScreen == null)
        {
            return "界面.gameOverScreen";
        }

        return null;
    }

    private string ValidateStoryChapterOneConfiguration()
    {
        if (!CurrentSceneAvailable(mission))
        {
            return nameof(mission);
        }

        if (mission.waveConfiguration == null)
        {
            return "任务.波次配置";
        }

        if (!mission.waveConfiguration.Validate(out string field))
        {
            return "任务.波次配置." + field;
        }

        if (mission.ganadoPrefabs == null || mission.ganadoPrefabs.Length == 0)
        {
            return "任务.ganadoPrefabs";
        }

        foreach (var template in mission.ganadoPrefabs)
        {
            string error = ValidateEnemyTemplate(template, false);
            if (error != null)
            {
                return "任务.ganadoPrefabs." + error;
            }
        }

        string chainsawError = ValidateEnemyTemplate(mission.sawmanTemplate, true);
        if (chainsawError != null)
        {
            return "任务.sawmanTemplate." + chainsawError;
        }

        if (mission.spawnPoints == null || mission.spawnPoints.Length == 0)
        {
            return "任务.spawnPoints";
        }

        foreach (var point in mission.spawnPoints)
        {
            if (point == null || point.gameObject.scene != gameObject.scene)
            {
                return "任务.spawnPoints";
            }
        }

        if (!CurrentSceneAvailable(storage) || storage.currentSessionPlayer != match.player || storage.currentSessionInventory != inventory)
        {
            return nameof(storage);
        }

        if (!CurrentSceneAvailable(tutorial) || tutorial.promptUI == null || tutorial.inputBridge != match.playerInput || tutorial.weaponHandler == null || tutorial.weaponHandler.gameObject != match.player.gameObject)
        {
            return nameof(tutorial);
        }

        if (interfaceValue.missionClearedScreen == null)
        {
            return "界面.missionClearedScreen";
        }

        if (interfaceValue.missionProgressHUD == null)
        {
            return "界面.missionProgressHUD";
        }

        if (interfaceValue.waveClearedUI == null)
        {
            return "界面.waveClearedUI";
        }

        return null;
    }

    /// <summary>ConfigurationError 对每个敌人模板调用；读取角色与寻路组件，校验正式运行所需参数。</summary>
    /// <param name="template">待验证的敌人预制件，不实例化或修改。</param>
    /// <param name="chainsaw">是否额外要求电锯角色启用站立动画速度适配。</param>
    /// <returns>首个不合格字段；验证通过时返回 null。</returns>
    static string ValidateEnemyTemplate(GameObject template, bool chainsaw)
    {
        if (template == null)
        {
            return "空模板";
        }

        // character 接收模板上的角色外壳，后续只读取移动表现参数。
        if (!template.TryGetComponent<VillagerController>(out var /* 角色。 */ character))
        {
            return template.name + ".村民控制器";
        }

        if (chainsaw && !character.useStandingAnimationSpeedForPath)
        {
            return template.name + ".useStandingAnimationSpeedForPath";
        }

        if (!(character.movementDirectionBlendTime >= .1f))
        {
            return template.name + ".movementDirectionBlendTime";
        }

        // pathfinding 接收模板上的 A 星路径组件，用于检查到达与重寻路阈值。
        if (!template.TryGetComponent<PathAgent>(out var /* 寻路。 */ pathfinding))
        {
            return template.name + ".寻路";
        }

        if (!(pathfinding.destinationChangeThreshold >= .25f && pathfinding.destinationChangeThreshold <= .5f))
        {
            return template.name + ".destinationChangeThreshold";
        }

        if (!(pathfinding.arrivedDestinationChangeThreshold >= .1f && pathfinding.arrivedDestinationChangeThreshold <= pathfinding.destinationChangeThreshold))
        {
            return template.name + ".arrivedDestinationChangeThreshold";
        }

        if (!(pathfinding.waypointVerticalReachedTolerance >= .35f))
        {
            return template.name + ".waypointVerticalReachedTolerance";
        }

        return null;
    }

    /// <summary>配置验证共用的场景归属判断；允许组件停用，但不接受跨场景引用。</summary>
    /// <param name="component">待检查组件，允许为空。</param>
    /// <returns>对象存在且与入口处于同一场景时为 true。</returns>
    bool BelongsToCurrentScene(MonoBehaviour component) => component != null && component.gameObject.scene == gameObject.scene;
    /// <summary>在场景归属判断后检查启用状态，保证启动依赖可执行。</summary>
    /// <param name="component">待检查服务组件，允许为空。</param>
    /// <returns>同场景且启用中的组件返回 true。</returns>
    bool CurrentSceneAvailable(MonoBehaviour component) => BelongsToCurrentScene(component) && component.isActiveAndEnabled;
    /// <summary>旧手动补引用链调用；只扫描来源所在的已加载场景，正式启动使用序列化引用。</summary>
    /// <typeparam name = "T">要查找的组件类型。</typeparam>
    /// <param name="source">限定查找场景的来源组件。</param>
    /// <returns>首个匹配组件，包含停用对象；场景不可用或未找到时返回 null。</returns>
     // 仅供旧的手动补引用接口使用，正式启动直接使用序列化引用。
    internal static T QueryHasHasReference</* 中文含义：由调用方指定的通用类型参数。 */ T>(Component source)
        where T : Component
    {
        // 来源场景的值副本，后续枚举严格限定在该场景。
        var sceneValue = source.gameObject.scene;
        if (!sceneValue.IsValid() || !sceneValue.isLoaded)
        {
            return null;
        }

        // root 是本轮扫描的场景根对象，不遍历其他场景。
        foreach (var root in sceneValue.GetRootGameObjects())
        {
            // 当前根节点下首个匹配组件，包含停用子对象。
            var component = root.GetComponentInChildren<T>(true);
            if (component != null)
            {
                return component;
            }
        }

        return null;
    }

    /// <summary>Unity 延后启动回调：绑定对局、验证配置、准备任务与通路，最后按序开放任务、界面和输入。</summary>
    void Start()
    {
        // 实际挂在入口同一对象上的宿主，用于拒绝错误的跨对象绑定。
        var localMatch = GetComponent<GameManager>();
        if (match != localMatch)
        {
            localMatch.Permission.Request(new GameArchitecture.ObjectIdentity(GetInstanceID(), 1), true, true, false, 0f);
            // 此失败分支只在原调用位置读取一次音频单例，不提前改变调用时序。
            AudioManager audio = null;
            if (AudioManager.HasInstance)
            {
                audio = AudioManager.Instance;
            }

            localMatch.BindingCurrentSession(audio, null);
            ReportFailure(nameof(match));
            return;
        }

        // 正常启动分支绑定当前可用音频，未注册音频服务时保持空引用。
        AudioManager currentAudio = null;
        if (AudioManager.HasInstance)
        {
            currentAudio = AudioManager.Instance;
        }

        match.BindingCurrentSession(currentAudio, enemyGroup);
        // 启动前首个错误；静态配置通过后补充输入与生命的运行期就绪检查。
        string error = ConfigurationError();
        if (error == null && (!match.playerInput.InputReady || match.player.Health == null))
        {
            error = "玩家输入或生命未就绪";
        }

        if (error != null)
        {
            ReportFailure(error);
            return;
        }

#if UNITY_EDITOR
        if (IsCombatWhitebox)
        {
            StartCombatWhitebox();
            return;
        }
        EnsureEditorEnemiesDlcRegistered();
#endif

        if (managedByLoadingOverlay && ChapterLoadingView.ActiveOverlay != null)
        {
            StartCoroutine(RunStagedStartup(ChapterLoadingView.ActiveOverlay));
            return;
        }

        if (!regionNavigation.RefreshSceneryNavigation())
        {
            ReportFailure("布景局部导航");
            return;
        }

        if (GameArchitecture.GameModeLaunchContext.CurrentMode != GameArchitecture.GameModeKind.StoryChapterOne)
        {
            if (!StartCustomModeSynchronously())
            {
                return;
            }
        }
        else
        {
            if (!mission.Prepare(match, enemyGroup, traversal))
            {
                ReportFailure("任务生成配置或寻路图");
                return;
            }

            playerStair.PrepareTraversal();
            enemyGroup.BindingCurrentSession(mission.UsesBellEnding);
            VillageLadderSite.Install(this, regionNavigation, enemyGroup);
            interfaceValue.missionProgressHUD.BindingCurrentSession(mission, match);
            tutorial.ConnectTutorial();
            if (!mission.OpenReleaseMission())
            {
                ReportFailure("开场巡逻点");
                return;
            }

            AttachVillageDialogue();
        }
        Phase = StartupPhase.Runtime;
        match.Permission.Release(startupOccupancy);
        interfaceValue.BindingCurrentSession(match);
        if (startupCover == null)
        {
            match.playerInput.SetSceneOpenRelease(true);
            if (inventoryInterface != null && !inventoryInterface.IsPrewarmed)
            {
                StartCoroutine(inventoryInterface.PrewarmInventoryScene());
            }
        }
        else
        {
            if (inventoryInterface != null && !inventoryInterface.IsPrewarmed)
            {
                StartCoroutine(inventoryInterface.PrewarmInventoryScene());
            }

            StartCoroutine(RevealInitialPose());
        }
    }

    private System.Collections.IEnumerator RunStagedStartup(ChapterLoadingView loadingOverlay)
    {
        bool navigationReady = false;
        yield return regionNavigation.RefreshSceneryNavigationRoutine(
            ratio => loadingOverlay.SetProgress(Mathf.Lerp(0.55f, 0.64f, ratio)),
            success => navigationReady = success);
        if (!navigationReady)
        {
            ReportFailure("布景局部导航");
            yield break;
        }

        if (GameArchitecture.GameModeLaunchContext.CurrentMode != GameArchitecture.GameModeKind.StoryChapterOne)
        {
            loadingOverlay.SetProgress(0.75f);
            yield return null;
            if (!StartCustomModeSynchronously())
            {
                yield break;
            }

            loadingOverlay.SetProgress(0.95f);
            yield return null;
            if (inventoryInterface != null)
            {
                yield return inventoryInterface.PrewarmInventoryScene();
            }

            loadingOverlay.SetProgress(0.99f);
            yield return null;
            IsReadyForLoadingHandoff = true;
            loadingOverlay.SetProgress(1f);
            yield break;
        }

        VillageSiegeSequence siege = null;
        if (mission != null)
        {
            siege = mission.SiegeSequence;
        }

        if (siege == null)
        {
            siege = FindFirstObjectByType<VillageSiegeSequence>();
        }

        if (siege != null)
        {
            siege.PrepareHouseStage();
            loadingOverlay.SetProgress(0.68f);
            yield return null;

            siege.PrepareFarmStage();
            loadingOverlay.SetProgress(0.72f);
            yield return null;
        }
        else
        {
            loadingOverlay.SetProgress(0.72f);
        }

        bool missionPrepared = false;
        yield return mission.PrepareStaged(match, enemyGroup, traversal, loadingOverlay.PreloadedBellSequence,
            ratio => loadingOverlay.SetProgress(Mathf.Lerp(0.72f, 0.88f, ratio)),
            success => missionPrepared = success);
        if (!missionPrepared)
        {
            ReportFailure("任务生成配置或寻路图");
            yield break;
        }

        playerStair.PrepareTraversal();
        enemyGroup.BindingCurrentSession(mission.UsesBellEnding);
        VillageLadderSite.Install(this, regionNavigation, enemyGroup);
        interfaceValue.missionProgressHUD.BindingCurrentSession(mission, match);
        tutorial.ConnectTutorial();
        loadingOverlay.SetProgress(0.92f);
        yield return null;

        bool missionOpened = false;
        yield return mission.OpenReleaseMissionStaged(
            ratio => loadingOverlay.SetProgress(Mathf.Lerp(0.92f, 0.97f, ratio)),
            success => missionOpened = success);
        if (!missionOpened)
        {
            ReportFailure("开场巡逻点");
            yield break;
        }

        AttachVillageDialogue();
        if (inventoryInterface != null)
        {
            yield return inventoryInterface.PrewarmInventoryScene();
        }
        loadingOverlay.SetProgress(0.99f);
        // 让新激活的巡逻村民与场景对象在时间缩放为 0 时先跑完 Start()，避免按空格后首帧初始化。
        yield return null;
        IsReadyForLoadingHandoff = true;
        loadingOverlay.SetProgress(1f);
    }

    internal void CompleteLoadingHandoff()
    {
        if (!IsReadyForLoadingHandoff || Phase == StartupPhase.Runtime || Phase == StartupPhase.ConfigurationError)
        {
            return;
        }

        IsReadyForLoadingHandoff = false;
        Phase = StartupPhase.Runtime;
        match.Permission.Release(startupOccupancy);
        interfaceValue.BindingCurrentSession(match);
    }

    internal void OpenPlayerInputAfterHandoff()
    {
        if (Phase == StartupPhase.Runtime && match != null && match.playerInput != null)
        {
            match.playerInput.SetSceneOpenRelease(true);
        }
    }

    private bool StartCustomModeSynchronously()
    {
        EnsureEditorEnemiesDlcRegistered();
        PrepareMercenaryBattlefieldBridge();

        GameArchitecture.ISceneModeBootstrapper bootstrapper;
        if (!DlcContentRegistry.Shared.TryGetSceneModeBootstrapper(GameArchitecture.GameModeLaunchContext.CurrentMode, out bootstrapper) || bootstrapper == null)
        {
            ReportFailure("模式启动器未注册." + GameArchitecture.GameModeLaunchContext.CurrentMode);
            return false;
        }

        activeModeBootstrapper = bootstrapper;
        DisableStoryOnlyServicesForCustomMode();
        SpawnMercenaryVillageSupplies();

        playerStair.PrepareTraversal();
        enemyGroup.BindingCurrentSession(false);
        LeonController enteringPlayer = ResolveMercenaryLeon();
        if (enteringPlayer == null)
        {
            enteringPlayer = enemyGroup.scenePlayer;
        }

        if (enteringPlayer == null)
        {
            enteringPlayer = FindFirstObjectByType<LeonController>();
        }

        enemyGroup.UnlockCombatAtVillageEntrance(enteringPlayer);
        VillageLadderSite.Install(this, regionNavigation, enemyGroup);

        if (!activeModeBootstrapper.PrepareMode(this))
        {
            ReportFailure("模式准备失败." + activeModeBootstrapper.ModeKind);
            return false;
        }

        if (!activeModeBootstrapper.OpenMode(this))
        {
            ReportFailure("模式启动失败." + activeModeBootstrapper.ModeKind);
            return false;
        }

        return true;
    }

    private void EnsureEditorEnemiesDlcRegistered()
    {
#if UNITY_EDITOR
        if (DlcContentRegistry.Shared.IsDlcLoaded("dlc_enemies"))
        {
            return;
        }

        Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
        for (int index = 0; index < assemblies.Length; index++)
        {
            Type moduleType = assemblies[index].GetType("DlcEnemies.EnemiesDlcModule", false);
            if (moduleType == null)
            {
                continue;
            }

            IDlcModule module = Activator.CreateInstance(moduleType) as IDlcModule;
            if (module == null)
            {
                continue;
            }

            DlcPackageDescriptor descriptor = new DlcPackageDescriptor(
                module.DlcId,
                module.DisplayName,
                module.Version,
                "DLC_Enemies",
                "DLC.Enemies",
                "DlcEnemies.EnemiesDlcModule");
            if (DlcContentRegistry.Shared.RegisterLoadedModule(descriptor, module))
            {
                module.OnLoad(new LocalEnemiesDlcContext());
            }

            break;
        }
#endif
    }

    private void PrepareMercenaryBattlefieldBridge()
    {
        DespawnAllMercenaryEnemies();
        applyMercenaryBalance = GameModeLaunchContext.IsMercenariesMode;
#if UNITY_EDITOR
        if (useOriginalMercenaryBalance)
        {
            applyMercenaryBalance = false;
        }
#endif
        if (mercenarySpawnRoot == null)
        {
            GameObject rootObj = new GameObject("佣兵模式生成容器");
            mercenarySpawnRoot = rootObj.transform;
        }

        LeonController leon = LeonController.Instance;
        if (leon == null)
        {
            leon = FindFirstObjectByType<LeonController>();
        }

        EnemyNavigationPreciseLink[] links = null;
        if (enemyGroup != null)
        {
            links = enemyGroup.preciseTraversal;
        }

        if (mission != null)
        {
            mercenarySpawnExecutor = new MissionSpawnExecutor(
                mission,
                leon,
                traversal,
                links,
                mercenaryTrackedForExecutor,
                mercenarySpawnRoot);
        }

        if (match != null && !mercenaryPlayerDeathSubscribed)
        {
            match.OnPlayerDied += HandleMercenaryPlayerDied;
            mercenaryPlayerDeathSubscribed = true;
        }

        if (leon != null)
        {
            Vector3 insideGateProbe = new Vector3(30.6f, 2.5f, 8.7f);
            Vector3 groundedSpawn;
            if (!TrySnapToWalkableGround(insideGateProbe, out groundedSpawn))
            {
                groundedSpawn = new Vector3(30.6f, 0.25f, 8.7f);
            }

            Vector3 lookDir = new Vector3(-1f, 0f, -0.24f).normalized;
            Quaternion facing = Quaternion.LookRotation(lookDir, Vector3.up);
            Rigidbody rb = leon.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.position = groundedSpawn;
                rb.rotation = facing;
                if (!rb.isKinematic)
                {
                    rb.linearVelocity = Vector3.zero;
                }
            }

            leon.transform.SetPositionAndRotation(groundedSpawn, facing);

            RE4CameraController camCtrl = FindFirstObjectByType<RE4CameraController>();
            if (camCtrl != null && camCtrl.mainCamera != null)
            {
                camCtrl.mainCamera.transform.rotation = Quaternion.Euler(8f, facing.eulerAngles.y, 0f);
                if (camCtrl.gameplayDriver != null)
                {
                    camCtrl.gameplayDriver.SynchronizeObserveDirection(false);
                }
            }

            if (GameModeLaunchContext.IsMercenariesMode && leon.Health != null)
            {
                mercenaryHealthOwner = leon;
                originalPlayerHealth = (leon.Health.InitialMaximum, leon.Health.MaxHealth, leon.Health.CurrentHealth);
                if (applyMercenaryBalance)
                {
                    leon.maxHealth = DamageResolutionModule.MercenaryPlayerHealth;
                    leon.Health.Initialize(leon.maxHealth);
                }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                mercenaryOrdinarySamples = 0;
                mercenaryOrdinaryHits = 0;
                mercenaryOrdinaryDuration = 0f;
                mercenaryDamageTaken = 0f;
                mercenaryHealing = 0f;
                mercenarySplashKills = 0;
                mercenaryTechniqueKills = 0;
#endif
            }

            if (leon.Health != null && !mercenaryPlayerHealthSubscribed)
            {
                lastMercenaryPlayerHealth = leon.Health.CurrentHealth;
                leon.Health.OnHealthChanged += HandleMercenaryPlayerHealthChanged;
                mercenaryPlayerHealthSubscribed = true;
            }
        }

        if (!mercenaryCombatEventsSubscribed)
        {
            CombatEventDispatcher.OnEnemyDamageContext += HandleMercenaryEnemyDamageContext;
            CombatEventDispatcher.OnKnifeParrySucceeded += HandleMercenaryKnifeParrySucceeded;
            mercenaryCombatEventsSubscribed = true;
        }
    }

    public bool TrySpawnMercenaryEnemy(
        string preferredPrefabAddress,
        bool isRanged,
        bool isChainsaw,
        float plagaMutationChance,
        out int spawnedIdentity)
    {
        spawnedIdentity = 0;
        if (mercenarySpawnExecutor == null || mission == null)
        {
            return false;
        }

        GameObject prefab = ResolveMercenaryEnemyPrefab(preferredPrefabAddress, isChainsaw);
        if (prefab == null)
        {
            return false;
        }

        VillagerController spawned = mercenarySpawnExecutor.GenerateMercenary(prefab);
        if (spawned == null)
        {
            return false;
        }

        if (applyMercenaryBalance)
        {
            spawned.ConfigureMercenarySpawn(isChainsaw);
        }
        spawned.InitializePhaseFourParticipants();
        spawned.SetStoryPlagaMutationBlocked(false);
        ApplyMercenaryPlagaProbability(spawned, plagaMutationChance);
        if (!spawned.gameObject.activeSelf)
        {
            spawned.gameObject.SetActive(true);
        }

        mercenarySpawnIdentitySeed++;
        spawnedIdentity = mercenarySpawnIdentitySeed;
        MercenaryEnemyTrackRecord record = new MercenaryEnemyTrackRecord();
        record.SpawnIdentity = spawnedIdentity;
        record.Enemy = spawned;
        record.IsRanged = isRanged;
        record.IsChainsaw = isChainsaw;
        mercenaryAliveEnemies[spawned] = record;
        if (isChainsaw)
        {
            mercenaryTrackedForExecutor[spawned] = MissionEnemyType.Sawman;
            Action<bool> eliteListeners = EliteEnemySpawned;
            if (eliteListeners != null)
            {
                eliteListeners.Invoke(true);
            }
        }
        else
        {
            mercenaryTrackedForExecutor[spawned] = MissionEnemyType.Ganado;
        }
        spawned.Died += HandleMercenaryEnemyDied;

        StartCoroutine(NotifySpawnedMercenaryEnemy(spawned, spawnedIdentity));
        return true;
    }

    private System.Collections.IEnumerator NotifySpawnedMercenaryEnemy(VillagerController spawned, int spawnIdentity)
    {
        // 等待村民完成初始化和敌群登记，校验生成编号，避免旧回调影响下一轮。
        yield return null;
        float deadline = Time.unscaledTime + 5f;
        while (spawned != null && spawned.gameObject.activeInHierarchy && !spawned.IsDead)
        {
            MercenaryEnemyTrackRecord record;
            if (!mercenaryAliveEnemies.TryGetValue(spawned, out record) || record.SpawnIdentity != spawnIdentity)
            {
                yield break;
            }

            if (spawned.IsCombatEngaged)
            {
                yield break;
            }

            if (enemyGroup != null && spawned.IsRuntimeInitialized && enemyGroup.PlayerTarget != null)
            {
                if (!enemyGroup.IsCombatUnlocked)
                {
                    enemyGroup.UnlockCombatAtVillageEntrance(enemyGroup.PlayerTarget);
                }

                // 佣兵增援直接加入追击，攻击名额仍由敌群统一分配。
                enemyGroup.ReleaseEngagementOnHit(spawned);
                if (enemyGroup.CanEngage(spawned))
                {
                    spawned.ReceiveVillagePursuitOrder(enemyGroup.PlayerTarget.transform.position);
                    if (spawned.IsCombatEngaged)
                    {
                        enemyGroup.NotifyCombatEngaged(spawned);
                        yield break;
                    }
                }
            }

            if (Time.unscaledTime >= deadline)
            {
                Debug.LogWarning("[佣兵模式] 刷新后未进入追击，敌人=" + spawned.name
                    + "，初始化=" + spawned.IsRuntimeInitialized + "，激活=" + spawned.IsActive
                    + "，允许接战=" + (enemyGroup != null && enemyGroup.CanEngage(spawned)), spawned);
                yield break;
            }

            yield return null;
        }
    }

    public void DespawnAllMercenaryEnemies()
    {
        if (match != null && mercenaryPlayerDeathSubscribed)
        {
            match.OnPlayerDied -= HandleMercenaryPlayerDied;
            mercenaryPlayerDeathSubscribed = false;
        }

        mercenaryDeadBuffer.Clear();
        foreach (KeyValuePair<VillagerController, MercenaryEnemyTrackRecord> pair in mercenaryAliveEnemies)
        {
            if (pair.Key != null)
            {
                mercenaryDeadBuffer.Add(pair.Key);
            }
        }

        for (int index = 0; index < mercenaryDeadBuffer.Count; index++)
        {
            VillagerController enemy = mercenaryDeadBuffer[index];
            enemy.Died -= HandleMercenaryEnemyDied;
            Destroy(enemy.gameObject);
        }

        mercenaryDeadBuffer.Clear();
        mercenaryAliveEnemies.Clear();
        mercenaryTrackedForExecutor.Clear();
        if (mercenaryHealthOwner != null && mercenaryHealthOwner.Health != null)
        {
            HealthComponent health = mercenaryHealthOwner.Health;
            health.OnHealthChanged -= HandleMercenaryPlayerHealthChanged;
            mercenaryPlayerHealthSubscribed = false;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (mercenaryOrdinarySamples > 0)
            {
                float averageHits = (float)mercenaryOrdinaryHits / mercenaryOrdinarySamples;
                float averageDuration = mercenaryOrdinaryDuration / mercenaryOrdinarySamples;
                Debug.Log($"[佣兵战斗] 普通样本={mercenaryOrdinarySamples} 平均命中={averageHits:F2} 平均首击至死亡={averageDuration:F2}");
            }
            Debug.Log($"[佣兵战斗] 启用新数值={applyMercenaryBalance} 受伤={mercenaryDamageTaken:F1} 治疗={mercenaryHealing:F1} 主踢击杀={mercenaryTechniqueKills} 波及击杀={mercenarySplashKills}");
#endif
            if (mercenaryHealthOwner.TryGetComponent(out LeonWeaponHandler weapons))
            {
                weapons.RestoreStoryMagazines();
            }
            mercenaryHealthOwner.maxHealth = originalPlayerHealth.max;
            health.RestoreSessionHealth(originalPlayerHealth.initial, originalPlayerHealth.max, originalPlayerHealth.current);
        }
        mercenaryHealthOwner = null;
        applyMercenaryBalance = false;
        DamageResolutionModule.SetMercenaryMayhemCombatActive(false);
        SetMatchFinishSlowMotion(false);
        SetPlayerMayhemVisualState(false, false);
    }

    public bool TrySnapToWalkableGround(Vector3 probePosition, out Vector3 groundedPosition)
    {
        Vector3 rayOrigin = probePosition + Vector3.up * 0.5f;
        RaycastHit[] hits = Physics.RaycastAll(rayOrigin, Vector3.down, 8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        if (hits != null && hits.Length > 0)
        {
            float bestDist = float.PositiveInfinity;
            Vector3 bestPoint = Vector3.zero;
            bool found = false;
            for (int index = 0; index < hits.Length; index++)
            {
                RaycastHit hit = hits[index];
                if (hit.collider == null || hit.normal.y < 0.45f)
                {
                    continue;
                }

                if (hit.point.y > probePosition.y + 0.35f)
                {
                    continue;
                }

                if (hit.collider.attachedRigidbody != null)
                {
                    continue;
                }

                if (hit.collider.GetComponentInParent<DoorController>() != null)
                {
                    continue;
                }

                if (hit.collider.GetComponentInParent<LeonController>() != null || hit.collider.GetComponentInParent<VillagerController>() != null)
                {
                    continue;
                }

                if (hit.distance < bestDist)
                {
                    bestDist = hit.distance;
                    bestPoint = hit.point;
                    found = true;
                }
            }

            if (found)
            {
                groundedPosition = bestPoint;
                return true;
            }
        }

        groundedPosition = probePosition;
        return false;
    }

    public void SetMercenaryResultFreeze(bool active)
    {
        if (active)
        {
            DespawnAllMercenaryEnemies();
            SetPlayerMayhemVisualState(false, false);
            SetMercenaryBgmState("none");
            SilenceBattlefieldAudioForResult();

            if (match != null && match.Permission != null && !mercenaryResultFreezeActive)
            {
                mercenaryResultFreezeHandle = match.Permission.Request(
                    new GameArchitecture.ObjectIdentity(GetInstanceID(), 3),
                    true,
                    true,
                    false,
                    0f);
                mercenaryResultFreezeActive = true;
            }

            SetMatchFinishSlowMotion(false);
        }
        else
        {
            if (match != null && match.Permission != null && mercenaryResultFreezeActive)
            {
                match.Permission.Release(mercenaryResultFreezeHandle);
            }

            mercenaryResultFreezeHandle = default(GameArchitecture.GameplayPermissionHandle);
            mercenaryResultFreezeActive = false;
            for (int index = 0; index < mercenaryMutedSceneSources.Count; index++)
            {
                AudioSource mutedSrc = mercenaryMutedSceneSources[index];
                if (mutedSrc != null)
                {
                    mutedSrc.mute = false;
                }
            }

            mercenaryMutedSceneSources.Clear();
        }
    }

    private void SilenceBattlefieldAudioForResult()
    {
        AudioSource[] allSources = FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
        for (int index = 0; index < allSources.Length; index++)
        {
            AudioSource src = allSources[index];
            if (src == null || src == mercenarySfxSource || src == mercenaryBgmSource)
            {
                continue;
            }

            if (src.isPlaying)
            {
                src.Stop();
            }

            src.mute = true;
            mercenaryMutedSceneSources.Add(src);
        }

        if (AudioManager.HasInstance)
        {
            AudioManager.Instance.StopBGM();
        }
    }

    public bool TryGetPlayerWorldPosition(out Vector3 position)
    {
        LeonController leon = ResolveMercenaryLeon();
        if (leon != null)
        {
            position = leon.transform.position;
            return true;
        }

        position = Vector3.zero;
        return false;
    }

    private void Update()
    {
        if (!mercenaryMayhemActive)
        {
            return;
        }

        LeonController leon = ResolveMercenaryLeon();
        bool isAiming = leon != null && leon.IsAiming;
        float targetFade = 1f;
        if (isAiming)
        {
            targetFade = 0.52f;
        }

        mercenaryMayhemAimFade = Mathf.MoveTowards(mercenaryMayhemAimFade, targetFade, Time.unscaledDeltaTime * 6f);
        ApplyMayhemVisibilityScale(mercenaryMayhemAimFade);
        if (mercenaryMayhemNeckPs != null)
        {
            ParticleSystem.EmissionModule neckEmission = mercenaryMayhemNeckPs.emission;
            if (isAiming)
            {
                neckEmission.rateOverTime = 3f;
            }
            else
            {
                neckEmission.rateOverTime = 10f;
            }
        }
    }

    private void ApplyMayhemVisibilityScale(float visibilityScale)
    {
        if (mercenaryVfxSmokeMat != null && mercenaryVfxSmokeMat.HasProperty("_VisibilityScale"))
        {
            mercenaryVfxSmokeMat.SetFloat("_VisibilityScale", visibilityScale);
        }

        if (mercenaryVfxWispMat != null && mercenaryVfxWispMat.HasProperty("_VisibilityScale"))
        {
            mercenaryVfxWispMat.SetFloat("_VisibilityScale", visibilityScale * 0.92f);
        }
    }

    public void SetPlayerMayhemVisualState(bool active, bool triggerBurst)
    {
        DamageResolutionModule.SetMercenaryMayhemCombatActive(active);
        if (!active)
        {
            mercenaryMayhemActive = false;
            mercenaryMayhemAimFade = 1f;
            ApplyMayhemVisibilityScale(1f);
            for (int index = 0; index < mercenaryMayhemSystems.Count; index++)
            {
                ParticleSystem ps = mercenaryMayhemSystems[index];
                if (ps != null)
                {
                    ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                }
            }

            if (mercenaryMayhemBurstRingPs != null)
            {
                mercenaryMayhemBurstRingPs.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            }

            if (mercenaryMayhemBurstWavePs != null)
            {
                mercenaryMayhemBurstWavePs.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            }

            return;
        }

        mercenaryMayhemActive = true;
        EnsureMercenaryMayhemParticles();
        if (mercenaryMayhemAuraRoot == null)
        {
            return;
        }

        for (int index = 0; index < mercenaryMayhemSystems.Count; index++)
        {
            ParticleSystem ps = mercenaryMayhemSystems[index];
            if (ps == null)
            {
                continue;
            }

            if (!ps.main.loop)
            {
                if (triggerBurst)
                {
                    ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    ps.Play();
                }
            }
            else if (!ps.isPlaying)
            {
                ps.Play();
            }
        }

        if (triggerBurst)
        {
            if (mercenaryMayhemBurstWavePs != null)
            {
                mercenaryMayhemBurstWavePs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                mercenaryMayhemBurstWavePs.Play();
            }

            if (mercenaryMayhemBurstRingPs != null)
            {
                mercenaryMayhemBurstRingPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                mercenaryMayhemBurstRingPs.Play();
            }

            if (mercenaryMayhemSparkPs != null)
            {
                mercenaryMayhemSparkPs.Emit(12);
            }
        }
    }

    public void SetMatchFinishSlowMotion(bool active)
    {
        if (match == null || match.Permission == null)
        {
            mercenaryFinishSlowMoActive = false;
            mercenaryFinishSlowMoHandle = default(GameArchitecture.GameplayPermissionHandle);
            return;
        }

        if (active)
        {
            if (!mercenaryFinishSlowMoActive)
            {
                mercenaryFinishSlowMoHandle = match.Permission.Request(
                    new GameArchitecture.ObjectIdentity(GetInstanceID(), 2),
                    true,
                    true,
                    false,
                    0.25f);
                mercenaryFinishSlowMoActive = true;
            }
        }
        else if (mercenaryFinishSlowMoActive)
        {
            match.Permission.Release(mercenaryFinishSlowMoHandle);
            mercenaryFinishSlowMoHandle = default(GameArchitecture.GameplayPermissionHandle);
            mercenaryFinishSlowMoActive = false;
        }
    }

    public void PlayMercenaryAudioCue(string cueKey)
    {
        if (string.IsNullOrWhiteSpace(cueKey))
        {
            return;
        }

        string clipName = ResolveMercenaryCueClipName(cueKey);
        if (string.IsNullOrEmpty(clipName))
        {
            return;
        }

        AudioClip clip = LoadMercenaryAudioClip(clipName);
        if (clip == null)
        {
            return;
        }

        EnsureMercenaryAudioSources();
        if (mercenarySfxSource == null)
        {
            return;
        }

        float scale = 0.85f;
        if (AudioManager.HasInstance)
        {
            scale = AudioManager.Instance.MasterVolume * AudioManager.Instance.GetCategoryVolume(AudioCategory.SFX);
            if (scale <= 0.001f)
            {
                scale = 0.75f;
            }
        }

        mercenarySfxSource.PlayOneShot(clip, Mathf.Clamp01(scale));
    }

    public void SetMercenaryBgmState(string stateKey)
    {
        string normalized;
        if (string.IsNullOrWhiteSpace(stateKey))
        {
            normalized = string.Empty;
        }
        else
        {
            normalized = stateKey.Trim().ToLowerInvariant();
        }

        if (string.IsNullOrEmpty(normalized) || normalized == "none" || normalized == "stop")
        {
            activeMercenaryBgmState = string.Empty;
            if (mercenaryBgmSource != null)
            {
                mercenaryBgmSource.Stop();
            }

            return;
        }

        string clipName;
        if (normalized == "title")
        {
            clipName = "bgm_mercenaries_title";
        }
        else if (normalized == "mayhem")
        {
            clipName = "bgm_mercenaries_mayhem";
        }
        else
        {
            clipName = "bgm_mercenaries_battle";
        }

        AudioClip clip = LoadMercenaryAudioClip(clipName);
        if (clip == null && clipName != "bgm_mercenaries_battle")
        {
            clip = LoadMercenaryAudioClip("bgm_mercenaries_battle");
        }

        if (clip == null)
        {
            return;
        }

        EnsureMercenaryAudioSources();
        if (mercenaryBgmSource == null)
        {
            return;
        }

        float bgmVol = 0.65f;
        if (AudioManager.HasInstance)
        {
            bgmVol = AudioManager.Instance.MasterVolume * AudioManager.Instance.GetCategoryVolume(AudioCategory.BGM);
            if (bgmVol <= 0.001f)
            {
                bgmVol = 0.5f;
            }
        }

        mercenaryBgmSource.volume = Mathf.Clamp01(bgmVol * 0.85f);
        if (activeMercenaryBgmState == normalized && mercenaryBgmSource.clip == clip && mercenaryBgmSource.isPlaying)
        {
            return;
        }

        activeMercenaryBgmState = normalized;
        mercenaryBgmSource.clip = clip;
        mercenaryBgmSource.loop = true;
        mercenaryBgmSource.Play();
    }

    private LeonController ResolveMercenaryLeon()
    {
        if (match != null && match.player != null)
        {
            return match.player;
        }

        if (LeonController.Instance != null)
        {
            return LeonController.Instance;
        }

        return null;
    }

    private void EnsureMercenaryAudioSources()
    {
        if (mercenaryBgmSource != null && mercenarySfxSource != null)
        {
            return;
        }

        GameObject audioHost = new GameObject("佣兵模式音频源");
        audioHost.transform.SetParent(transform, false);

        mercenaryBgmSource = audioHost.AddComponent<AudioSource>();
        mercenaryBgmSource.playOnAwake = false;
        mercenaryBgmSource.loop = true;
        mercenaryBgmSource.spatialBlend = 0f;

        mercenarySfxSource = audioHost.AddComponent<AudioSource>();
        mercenarySfxSource.playOnAwake = false;
        mercenarySfxSource.loop = false;
        mercenarySfxSource.spatialBlend = 0f;

        if (AudioManager.HasInstance)
        {
            AudioManager.Instance.RegisterExternalSource(mercenaryBgmSource);
            AudioManager.Instance.RegisterExternalSource(mercenarySfxSource);
        }
    }

    private AudioClip LoadMercenaryAudioClip(string clipName)
    {
        if (string.IsNullOrEmpty(clipName))
        {
            return null;
        }

        AudioClip cached;
        if (mercenaryAudioCache.TryGetValue(clipName, out cached))
        {
            return cached;
        }

        AudioClip loaded = Resources.Load<AudioClip>("MercenariesAudio/" + clipName);
        mercenaryAudioCache[clipName] = loaded;
        return loaded;
    }

    private string ResolveMercenaryCueClipName(string cueKey)
    {
        if (string.IsNullOrWhiteSpace(cueKey))
        {
            return string.Empty;
        }

        string normalizedKey = cueKey.Trim().ToLowerInvariant();
        switch (normalizedKey)
        {
            case "orb_time":
                return "sfx_mercenaries_orb_time";
            case "orb_mayhem":
                return "sfx_mercenaries_orb_mayhem";
            case "mayhem_on":
                return "sfx_mercenaries_mayhem_on";
            case "start":
                return "sfx_mercenaries_start";
            case "finish":
                return "sfx_mercenaries_finish";
            case "rank_stamp":
                return "sfx_mercenaries_rank_stamp";
            case "score_tick":
                return "sfx_mercenaries_score_tick";
            case "elite_warn":
                return "sfx_mercenaries_elite_warn";
            case "vo_start":
                return "Zhcn/vo_announcer_start";
            case "vo_finish":
                return "Zhcn/vo_announcer_finish";
            case "vo_warning":
                return "Zhcn/vo_announcer_warning";
            case "vo_mayhem":
                return "Zhcn/vo_leon_mayhem_" + UnityEngine.Random.Range(0, 5);
            case "vo_bonus":
                if (Time.unscaledTime - lastMercenaryBonusVoiceTime < 5.0f)
                {
                    return string.Empty;
                }

                lastMercenaryBonusVoiceTime = Time.unscaledTime;
                return "Zhcn/vo_leon_bonus_" + UnityEngine.Random.Range(0, 8);
            default:
                return string.Empty;
        }
    }

    private void EnsureMercenaryMayhemParticles()
    {
        if (mercenaryMayhemAuraRoot != null)
        {
            return;
        }

        LeonController leon = ResolveMercenaryLeon();
        if (leon == null)
        {
            return;
        }

        mercenaryMayhemAuraRoot = new GameObject("里昂狂攻特效宿主");
        mercenaryMayhemAuraRoot.transform.SetParent(leon.transform, false);
        mercenaryMayhemAuraRoot.transform.localPosition = Vector3.zero;
        mercenaryMayhemAuraRoot.transform.localRotation = Quaternion.identity;

        Animator animator = leon.GetComponentInChildren<Animator>();
        Transform rootBone = leon.transform;
        Transform spineBone = FindHumanOrChildBone(animator, HumanBodyBones.Spine, "Spine_1", rootBone);
        Transform neckBone = FindHumanOrChildBone(animator, HumanBodyBones.Neck, "Neck_0", spineBone);
        Transform leftUpperArm = FindHumanOrChildBone(animator, HumanBodyBones.LeftUpperArm, "L_UpperArm", spineBone);
        Transform rightUpperArm = FindHumanOrChildBone(animator, HumanBodyBones.RightUpperArm, "R_UpperArm", spineBone);
        SkinnedMeshRenderer bodyMesh = FindPrimaryCharacterBodyMesh(leon.transform);

        Texture2D burstSmokeTex = Resources.Load<Texture2D>("MercenariesUI/Vfx/tex_capcom_smoke_00_0049_alpg");
        Texture2D activeSmokeTex = Resources.Load<Texture2D>("MercenariesUI/Vfx/tex_capcom_smoke_00_0050_alpg");
        Texture2D causticsTex = Resources.Load<Texture2D>("MercenariesUI/Vfx/tex_capcom_water_caustics_0000_alpg");
        Texture2D lightRingTex = Resources.Load<Texture2D>("MercenariesUI/Vfx/tex_capcom_light_ring_0000_alpg");
        Texture2D dustTex = Resources.Load<Texture2D>("MercenariesUI/Vfx/tex_capcom_dust_single_0003_alpg");

        bool hasSmokeSheet = activeSmokeTex != null;
        if (activeSmokeTex == null)
        {
            mercenaryVfxSmokeTex = BuildSoftGlowTexture(64, false);
            activeSmokeTex = mercenaryVfxSmokeTex;
        }

        bool hasBurstSheet = burstSmokeTex != null;
        if (burstSmokeTex == null)
        {
            burstSmokeTex = activeSmokeTex;
        }

        bool hasDustSheet = dustTex != null;
        if (dustTex == null)
        {
            mercenaryVfxSparkTex = BuildSoftGlowTexture(64, true);
            dustTex = mercenaryVfxSparkTex;
        }

        Shader flowShader = Shader.Find("Particles/MercenaryMayhemFlow");
        Shader additiveShader = Shader.Find("Legacy Shaders/Particles/Additive");
        if (additiveShader == null)
        {
            additiveShader = Shader.Find("Sprites/Default");
        }

        Vector4 smokeTiles;
        if (hasSmokeSheet)
        {
            smokeTiles = new Vector4(8f, 8f, 1f, 1f);
        }
        else
        {
            smokeTiles = new Vector4(1f, 1f, 1f, 1f);
        }

        Vector4 burstTiles;
        if (hasBurstSheet)
        {
            burstTiles = new Vector4(8f, 8f, 1f, 1f);
        }
        else
        {
            burstTiles = smokeTiles;
        }

        if (flowShader != null)
        {
            // 丝绒底焰材质：柔和半透明紫罗兰底晕，不掩盖夹克本体材质
            mercenaryVfxSmokeMat = CreateMayhemFlowMaterial(
                flowShader,
                activeSmokeTex,
                causticsTex,
                new Color(0.64f, 0.38f, 1.0f, 1.0f),
                new Color(0.28f, 0.14f, 0.68f, 1.0f),
                1.35f,
                new Vector4(0.18f, 0.45f, -0.26f, 0.34f),
                0.09f,
                smokeTiles,
                UnityEngine.Rendering.BlendMode.SrcAlpha,
                UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);

            // 电紫流纹材质：克制 Additive，还原夹克肩背流动电紫丝光
            mercenaryVfxWispMat = CreateMayhemFlowMaterial(
                flowShader,
                activeSmokeTex,
                causticsTex,
                new Color(0.82f, 0.56f, 1.0f, 1.0f),
                new Color(0.44f, 0.22f, 0.96f, 1.0f),
                1.55f,
                new Vector4(0.24f, 0.52f, 0.34f, -0.28f),
                0.11f,
                smokeTiles,
                UnityEngine.Rendering.BlendMode.SrcAlpha,
                UnityEngine.Rendering.BlendMode.One);
            mercenaryVfxMaterials.Add(mercenaryVfxWispMat);

            // 激活瞬间气浪材质：深紫罗兰丝绒翻涌烟浪
            mercenaryVfxBurstWaveMat = CreateMayhemFlowMaterial(
                flowShader,
                burstSmokeTex,
                causticsTex,
                new Color(0.72f, 0.46f, 1.0f, 1.0f),
                new Color(0.28f, 0.14f, 0.72f, 1.0f),
                1.65f,
                new Vector4(0.28f, 0.62f, -0.32f, 0.38f),
                0.10f,
                burstTiles,
                UnityEngine.Rendering.BlendMode.SrcAlpha,
                UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mercenaryVfxMaterials.Add(mercenaryVfxBurstWaveMat);
        }
        else
        {
            mercenaryVfxSmokeMat = new Material(additiveShader);
            mercenaryVfxSmokeMat.mainTexture = activeSmokeTex;
            mercenaryVfxWispMat = mercenaryVfxSmokeMat;
            mercenaryVfxBurstWaveMat = mercenaryVfxSmokeMat;
        }

        mercenaryVfxSparkMat = new Material(additiveShader);
        mercenaryVfxSparkMat.mainTexture = dustTex;

        Material burstRingMat = new Material(additiveShader);
        if (lightRingTex != null)
        {
            burstRingMat.mainTexture = lightRingTex;
        }
        else
        {
            burstRingMat.mainTexture = activeSmokeTex;
        }
        mercenaryVfxMaterials.Add(burstRingMat);

        int smokeTilesX = 1;
        int smokeTilesY = 1;
        if (hasSmokeSheet)
        {
            smokeTilesX = 8;
            smokeTilesY = 8;
        }

        int burstTilesX = 1;
        int burstTilesY = 1;
        if (hasBurstSheet)
        {
            burstTilesX = 8;
            burstTilesY = 8;
        }

        int dustTilesX = 1;
        if (hasDustSheet)
        {
            dustTilesX = 4;
        }

        // 第一阶段：按 Ctrl 瞬间爆发（深蓝紫气浪向外柔和扩散 + 低饱和电紫内环）
        mercenaryMayhemBurstWavePs = CreateMayhemParticleSystem(
            "狂攻开启深紫气浪_root",
            mercenaryMayhemAuraRoot.transform,
            mercenaryVfxBurstWaveMat,
            0f,
            0.55f,
            0.46f,
            0.82f,
            new Color(0.68f, 0.52f, 1.0f, 0.88f),
            new Color(0.28f, 0.18f, 0.78f, 0.50f),
            1.75f,
            true,
            burstTilesX,
            burstTilesY,
            false);
        mercenaryMayhemBurstWavePs.transform.position = rootBone.position + Vector3.up * 1.05f;
        ConfigureMayhemBurstWaveShape(mercenaryMayhemBurstWavePs, 20, 1.75f);

        mercenaryMayhemBurstRingPs = CreateMayhemParticleSystem(
            "狂攻开启电弧环_root",
            mercenaryMayhemAuraRoot.transform,
            burstRingMat,
            0f,
            0.40f,
            0.25f,
            0.34f,
            new Color(0.64f, 0.56f, 1.0f, 0.62f),
            new Color(0.36f, 0.24f, 0.92f, 0.24f),
            1.55f,
            true);
        mercenaryMayhemBurstRingPs.transform.position = rootBone.position + Vector3.up * 0.95f;
        ConfigureMayhemBurstWaveShape(mercenaryMayhemBurstRingPs, 12, 2.3f);

        // 第二阶段 Layer A：持续体表半透明紫罗兰丝绒底焰（优先绑定躯干蒙皮网格，无网格时回退贴体胶囊）
        mercenaryMayhemSmokePs = CreateMayhemParticleSystem(
            "狂攻蓝紫丝绒底焰",
            spineBone,
            mercenaryVfxSmokeMat,
            30f,
            0.90f,
            0.28f,
            0.50f,
            new Color(0.64f, 0.40f, 1.0f, 0.46f),
            new Color(0.28f, 0.14f, 0.72f, 0.22f),
            0.15f,
            false,
            smokeTilesX,
            smokeTilesY,
            false);
        ConfigureBodySilhouetteEmission(mercenaryMayhemSmokePs, bodyMesh, spineBone == rootBone, 0.04f, 0.18f, 1.4f, 0.6f);
        mercenaryMayhemSystems.Add(mercenaryMayhemSmokePs);

        // 第二阶段 Layer B：内层电紫流纹高光（勾勒肩背与双臂电紫丝光）
        mercenaryMayhemWispPs = CreateMayhemParticleSystem(
            "狂攻电紫流纹",
            spineBone,
            mercenaryVfxWispMat,
            28f,
            0.80f,
            0.18f,
            0.35f,
            new Color(0.84f, 0.60f, 1.0f, 0.58f),
            new Color(0.48f, 0.28f, 0.98f, 0.24f),
            0.14f,
            false,
            smokeTilesX,
            smokeTilesY,
            false);
        ConfigureBodySilhouetteEmission(mercenaryMayhemWispPs, bodyMesh, spineBone == rootBone, 0.03f, 0.16f, 1.7f, 0.75f);
        mercenaryMayhemSystems.Add(mercenaryMayhemWispPs);

        // 肩颈与双上臂轻柔衔接，瞄准时自动压低颈部速率避免挡镜头
        mercenaryMayhemNeckPs = CreateMayhemParticleSystem(
            "狂攻肩颈流焰_Neck0",
            neckBone,
            mercenaryVfxSmokeMat,
            10f,
            0.68f,
            0.18f,
            0.32f,
            new Color(0.60f, 0.38f, 1.0f, 0.38f),
            new Color(0.28f, 0.14f, 0.70f, 0.18f),
            0.14f,
            false,
            smokeTilesX,
            smokeTilesY,
            false);
        if (neckBone == rootBone)
        {
            mercenaryMayhemNeckPs.transform.localPosition = new Vector3(0f, 1.44f, 0f);
        }
        ConfigureCompactBoneShape(mercenaryMayhemNeckPs, 0.16f, 0.14f);
        mercenaryMayhemSystems.Add(mercenaryMayhemNeckPs);

        ParticleSystem leftArmWisp = CreateMayhemParticleSystem(
            "狂攻左臂流焰_LArm",
            leftUpperArm,
            mercenaryVfxWispMat,
            9f,
            0.58f,
            0.16f,
            0.28f,
            new Color(0.78f, 0.58f, 1.0f, 0.48f),
            new Color(0.42f, 0.24f, 0.94f, 0.20f),
            0.12f,
            false,
            smokeTilesX,
            smokeTilesY,
            false);
        if (leftUpperArm == rootBone)
        {
            leftArmWisp.transform.localPosition = new Vector3(-0.22f, 1.24f, 0f);
        }
        ConfigureCompactBoneShape(leftArmWisp, 0.13f, 0.12f);
        mercenaryMayhemSystems.Add(leftArmWisp);

        ParticleSystem rightArmWisp = CreateMayhemParticleSystem(
            "狂攻右臂流焰_RArm",
            rightUpperArm,
            mercenaryVfxWispMat,
            9f,
            0.58f,
            0.16f,
            0.28f,
            new Color(0.78f, 0.58f, 1.0f, 0.48f),
            new Color(0.42f, 0.24f, 0.94f, 0.20f),
            0.12f,
            false,
            smokeTilesX,
            smokeTilesY,
            false);
        if (rightUpperArm == rootBone)
        {
            rightArmWisp.transform.localPosition = new Vector3(0.22f, 1.24f, 0f);
        }
        ConfigureCompactBoneShape(rightArmWisp, 0.13f, 0.12f);
        mercenaryMayhemSystems.Add(rightArmWisp);

        // 第二阶段 Layer C：稀疏精细蓝白微光星屑（尺寸精简至 0.026~0.058m，干净透亮不乱飞）
        mercenaryMayhemSparkPs = CreateMayhemParticleSystem(
            "狂攻精细微光星屑",
            spineBone,
            mercenaryVfxSparkMat,
            30f,
            0.90f,
            0.026f,
            0.058f,
            new Color(0.90f, 0.94f, 1.0f, 1.0f),
            new Color(0.68f, 0.46f, 1.0f, 0.95f),
            0.20f,
            false,
            dustTilesX,
            1,
            true);
        ConfigureBodySilhouetteEmission(mercenaryMayhemSparkPs, bodyMesh, spineBone == rootBone, 0.05f, 0.14f, 1.2f, 0.55f);
        mercenaryMayhemSystems.Add(mercenaryMayhemSparkPs);
    }

    private static Material CreateMayhemFlowMaterial(
        Shader shader,
        Texture2D mainTex,
        Texture2D flowTex,
        Color coreColor,
        Color edgeColor,
        float intensity,
        Vector4 scrollSpeed,
        float distortStrength,
        Vector4 tiles,
        UnityEngine.Rendering.BlendMode srcBlend,
        UnityEngine.Rendering.BlendMode dstBlend)
    {
        Material mat = new Material(shader);
        mat.SetTexture("_MainTex", mainTex);
        if (flowTex != null)
        {
            mat.SetTexture("_FlowTex", flowTex);
        }

        mat.SetColor("_CoreColor", coreColor);
        mat.SetColor("_EdgeColor", edgeColor);
        mat.SetFloat("_Intensity", intensity);
        mat.SetVector("_ScrollSpeed", scrollSpeed);
        mat.SetFloat("_DistortStrength", distortStrength);
        mat.SetVector("_Tiles", tiles);
        mat.SetFloat("_VisibilityScale", 1.0f);
        mat.SetFloat("_SrcBlend", (float)srcBlend);
        mat.SetFloat("_DstBlend", (float)dstBlend);
        return mat;
    }

    private static SkinnedMeshRenderer FindPrimaryCharacterBodyMesh(Transform leonRoot)
    {
        if (leonRoot == null)
        {
            return null;
        }

        SkinnedMeshRenderer[] renderers = leonRoot.GetComponentsInChildren<SkinnedMeshRenderer>(false);
        SkinnedMeshRenderer best = null;
        float bestVolume = 0f;
        for (int index = 0; index < renderers.Length; index++)
        {
            SkinnedMeshRenderer candidate = renderers[index];
            if (candidate == null || candidate.sharedMesh == null)
            {
                continue;
            }

            if (candidate.GetComponentInParent<WeaponBase>() != null)
            {
                continue;
            }

            Vector3 size = candidate.bounds.size;
            float volume = size.x * size.y * size.z;
            if (candidate.sharedMesh.vertexCount > 300 && volume > bestVolume)
            {
                bestVolume = volume;
                best = candidate;
            }
        }

        return best;
    }

    private static void ConfigureBodySilhouetteEmission(
        ParticleSystem ps,
        SkinnedMeshRenderer bodyMesh,
        bool needsLocalFallbackOffset,
        float normalOffset,
        float noiseStrength,
        float noiseFrequency,
        float noiseScrollSpeed)
    {
        if (ps == null)
        {
            return;
        }

        ParticleSystem.ShapeModule shape = ps.shape;
        if (bodyMesh != null)
        {
            shape.shapeType = ParticleSystemShapeType.SkinnedMeshRenderer;
            shape.skinnedMeshRenderer = bodyMesh;
            shape.meshShapeType = ParticleSystemMeshShapeType.Triangle;
            shape.normalOffset = normalOffset;
        }
        else
        {
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(0.42f, 0.72f, 0.28f);
            if (needsLocalFallbackOffset)
            {
                ps.transform.localPosition = new Vector3(0f, 1.12f, 0f);
            }
        }

        ParticleSystem.NoiseModule noise = ps.noise;
        noise.enabled = true;
        noise.strength = noiseStrength;
        noise.frequency = noiseFrequency;
        noise.scrollSpeed = noiseScrollSpeed;
        noise.damping = true;
    }

    private static void ConfigureCompactBoneShape(ParticleSystem ps, float radius, float noiseStrength)
    {
        if (ps == null)
        {
            return;
        }

        ParticleSystem.ShapeModule shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = radius;

        ParticleSystem.NoiseModule noise = ps.noise;
        noise.enabled = true;
        noise.strength = noiseStrength;
        noise.frequency = 1.4f;
        noise.scrollSpeed = 0.6f;
    }

    private static void ConfigureMayhemBurstWaveShape(ParticleSystem ps, short burstCount, float endSizeScale)
    {
        if (ps == null)
        {
            return;
        }

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.SetBursts(new ParticleSystem.Burst[]
        {
            new ParticleSystem.Burst(0f, burstCount)
        });

        ParticleSystem.SizeOverLifetimeModule sizeMod = ps.sizeOverLifetime;
        sizeMod.enabled = true;
        AnimationCurve curve = new AnimationCurve(
            new Keyframe(0f, 0.55f),
            new Keyframe(0.32f, 1.0f),
            new Keyframe(1f, endSizeScale));
        sizeMod.size = new ParticleSystem.MinMaxCurve(1f, curve);
    }

    private static Transform FindHumanOrChildBone(Animator animator, HumanBodyBones bone, string fallbackChildName, Transform fallbackParent)
    {
        if (animator != null && animator.isHuman)
        {
            Transform mapped = animator.GetBoneTransform(bone);
            if (mapped != null)
            {
                return mapped;
            }
        }

        if (fallbackParent != null)
        {
            string[] aliases = ResolveBoneAliases(bone, fallbackChildName);
            Transform[] descendants = fallbackParent.GetComponentsInChildren<Transform>(true);

            for (int aliasIdx = 0; aliasIdx < aliases.Length; aliasIdx++)
            {
                string targetAlias = aliases[aliasIdx];
                if (string.IsNullOrEmpty(targetAlias))
                {
                    continue;
                }

                for (int index = 0; index < descendants.Length; index++)
                {
                    Transform candidate = descendants[index];
                    if (candidate != null && string.Equals(candidate.name, targetAlias, StringComparison.OrdinalIgnoreCase))
                    {
                        return candidate;
                    }
                }
            }

            for (int aliasIdx = 0; aliasIdx < aliases.Length; aliasIdx++)
            {
                string targetAlias = aliases[aliasIdx];
                if (string.IsNullOrEmpty(targetAlias))
                {
                    continue;
                }

                for (int index = 0; index < descendants.Length; index++)
                {
                    Transform candidate = descendants[index];
                    if (candidate != null && candidate.name.IndexOf(targetAlias, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return candidate;
                    }
                }
            }
        }

        return fallbackParent;
    }

    private static string[] ResolveBoneAliases(HumanBodyBones bone, string fallbackChildName)
    {
        if (bone == HumanBodyBones.Spine)
        {
            return new[] { fallbackChildName, "Spine_1", "Spine1", "Spine", "Chest" };
        }

        if (bone == HumanBodyBones.Neck)
        {
            return new[] { fallbackChildName, "Neck_0", "Neck", "Head" };
        }

        if (bone == HumanBodyBones.LeftUpperArm)
        {
            return new[] { fallbackChildName, "L_UpperArm", "LeftUpperArm", "UpperArm_L" };
        }

        if (bone == HumanBodyBones.RightUpperArm)
        {
            return new[] { fallbackChildName, "R_UpperArm", "RightUpperArm", "UpperArm_R" };
        }

        if (bone == HumanBodyBones.LeftHand)
        {
            return new[] { fallbackChildName, "L_Hand", "LeftHand", "Hand_L" };
        }

        if (bone == HumanBodyBones.RightHand)
        {
            return new[] { fallbackChildName, "R_Hand", "RightHand", "Hand_R" };
        }

        return new[] { fallbackChildName };
    }

    private static ParticleSystem CreateMayhemParticleSystem(
        string objectName,
        Transform parent,
        Material material,
        float rateOverTime,
        float lifetime,
        float minSize,
        float maxSize,
        Color colorA,
        Color colorB,
        float speed,
        bool burstRing,
        int sheetTilesX = 1,
        int sheetTilesY = 1,
        bool randomSingleFrame = false)
    {
        GameObject obj = new GameObject(objectName);
        obj.transform.SetParent(parent, false);
        ParticleSystem ps = obj.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = ps.main;
        main.playOnAwake = false;
        main.loop = !burstRing;
        if (burstRing)
        {
            main.duration = 0.55f;
            main.gravityModifier = 0f;
            main.maxParticles = 32;
        }
        else
        {
            main.duration = 1.0f;
            main.gravityModifier = -0.18f;
            main.maxParticles = 96;
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        }

        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(lifetime * 0.75f, lifetime);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.6f, speed * 1.15f);
        main.startSize = new ParticleSystem.MinMaxCurve(minSize, maxSize);
        main.startColor = new ParticleSystem.MinMaxGradient(colorA, colorB);

        if (sheetTilesX > 1 || sheetTilesY > 1)
        {
            ParticleSystem.TextureSheetAnimationModule sheet = ps.textureSheetAnimation;
            sheet.enabled = true;
            sheet.mode = ParticleSystemAnimationMode.Grid;
            sheet.numTilesX = sheetTilesX;
            sheet.numTilesY = sheetTilesY;
            sheet.animation = ParticleSystemAnimationType.WholeSheet;
            if (randomSingleFrame)
            {
                sheet.frameOverTime = new ParticleSystem.MinMaxCurve(0f);
                sheet.startFrame = new ParticleSystem.MinMaxCurve(0f, 0.99f);
            }
            else
            {
                sheet.frameOverTime = new ParticleSystem.MinMaxCurve(0f, 1f);
                sheet.startFrame = new ParticleSystem.MinMaxCurve(0f, 0.35f);
            }
        }

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = rateOverTime;
        if (burstRing)
        {
            emission.SetBursts(new ParticleSystem.Burst[]
            {
                new ParticleSystem.Burst(0f, 22)
            });
        }

        ParticleSystem.ShapeModule shape = ps.shape;
        if (burstRing)
        {
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 0.28f;
            shape.rotation = new Vector3(90f, 0f, 0f);
        }
        else
        {
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.36f;
        }

        ParticleSystem.SizeOverLifetimeModule sizeMod = ps.sizeOverLifetime;
        sizeMod.enabled = true;
        float startCurve;
        float endCurve;
        if (burstRing)
        {
            startCurve = 0.8f;
            endCurve = 3.2f;
        }
        else
        {
            startCurve = 0.4f;
            endCurve = 0.1f;
        }

        AnimationCurve curve = new AnimationCurve(
            new Keyframe(0f, startCurve),
            new Keyframe(0.3f, 1.0f),
            new Keyframe(1f, endCurve));
        sizeMod.size = new ParticleSystem.MinMaxCurve(1f, curve);

        ParticleSystem.ColorOverLifetimeModule colMod = ps.colorOverLifetime;
        colMod.enabled = true;
        Gradient gradient = new Gradient();
        gradient.SetKeys(
            new GradientColorKey[]
            {
                new GradientColorKey(colorA, 0f),
                new GradientColorKey(colorB, 0.65f),
                new GradientColorKey(colorB, 1f)
            },
            new GradientAlphaKey[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(1f, 0.2f),
                new GradientAlphaKey(0f, 1f)
            });
        colMod.color = gradient;

        ParticleSystemRenderer renderer = obj.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.sortingFudge = -0.2f;
        return ps;
    }

    private static Texture2D BuildSoftGlowTexture(int size, bool sharpCore)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        Color32[] pixels = new Color32[size * size];
        float center = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - center) / center;
                float dy = (y - center) / center;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float falloff = Mathf.Clamp01(1f - dist);
                float alpha;
                if (sharpCore)
                {
                    alpha = Mathf.Pow(falloff, 3.2f);
                }
                else
                {
                    alpha = Mathf.Pow(falloff, 1.85f);
                }

                byte val = (byte)Mathf.RoundToInt(alpha * 255f);
                pixels[y * size + x] = new Color32(255, 255, 255, val);
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(false, false);
        return tex;
    }

    private void ReleaseMercenaryRuntimeResources()
    {
        if (mercenaryCombatEventsSubscribed)
        {
            CombatEventDispatcher.OnEnemyDamageContext -= HandleMercenaryEnemyDamageContext;
            CombatEventDispatcher.OnKnifeParrySucceeded -= HandleMercenaryKnifeParrySucceeded;
            mercenaryCombatEventsSubscribed = false;
        }

        LeonController leon = ResolveMercenaryLeon();
        if (mercenaryPlayerHealthSubscribed && leon != null && leon.Health != null)
        {
            leon.Health.OnHealthChanged -= HandleMercenaryPlayerHealthChanged;
        }

        mercenaryPlayerHealthSubscribed = false;

        SetMercenaryResultFreeze(false);
        SetMatchFinishSlowMotion(false);
        SetPlayerMayhemVisualState(false, false);
        SetMercenaryBgmState("none");

        for (int index = 0; index < mercenaryMayhemSystems.Count; index++)
        {
            if (mercenaryMayhemSystems[index] != null)
            {
                Destroy(mercenaryMayhemSystems[index].gameObject);
            }
        }

        mercenaryMayhemSystems.Clear();

        for (int index = 0; index < mercenaryVfxMaterials.Count; index++)
        {
            if (mercenaryVfxMaterials[index] != null)
            {
                Destroy(mercenaryVfxMaterials[index]);
            }
        }

        mercenaryVfxMaterials.Clear();

        if (mercenarySfxSource != null)
        {
            mercenarySfxSource.Stop();
        }

        if (AudioManager.HasInstance)
        {
            if (mercenaryBgmSource != null)
            {
                AudioManager.Instance.UnregisterExternalSource(mercenaryBgmSource);
            }

            if (mercenarySfxSource != null)
            {
                AudioManager.Instance.UnregisterExternalSource(mercenarySfxSource);
            }
        }

        if (mercenaryMayhemAuraRoot != null)
        {
            Destroy(mercenaryMayhemAuraRoot);
            mercenaryMayhemAuraRoot = null;
            mercenaryMayhemSmokePs = null;
            mercenaryMayhemWispPs = null;
            mercenaryMayhemSparkPs = null;
            mercenaryMayhemNeckPs = null;
            mercenaryMayhemBurstRingPs = null;
            mercenaryMayhemBurstWavePs = null;
        }

        mercenaryVfxWispMat = null;
        mercenaryVfxBurstWaveMat = null;

        if (mercenaryVfxSmokeMat != null)
        {
            Destroy(mercenaryVfxSmokeMat);
            mercenaryVfxSmokeMat = null;
        }

        if (mercenaryVfxSparkMat != null)
        {
            Destroy(mercenaryVfxSparkMat);
            mercenaryVfxSparkMat = null;
        }

        if (mercenaryVfxSmokeTex != null)
        {
            Destroy(mercenaryVfxSmokeTex);
            mercenaryVfxSmokeTex = null;
        }

        if (mercenaryVfxSparkTex != null)
        {
            Destroy(mercenaryVfxSparkTex);
            mercenaryVfxSparkTex = null;
        }
    }

    private GameObject ResolveMercenaryEnemyPrefab(string preferredPrefabAddress, bool isChainsaw)
    {
        if (isChainsaw && mission != null && mission.sawmanTemplate != null)
        {
            return mission.sawmanTemplate;
        }

        GameObject loaded = null;
        string packageName = ChapterOneMissionManager.ResolveDlcPackageName("dlc_enemies");
        if (!string.IsNullOrWhiteSpace(preferredPrefabAddress))
        {
            bool loadedSuccessfully = HotUpdateBootstrap.TryLoadDlcAssetSync<GameObject>(packageName, preferredPrefabAddress, out loaded);
            if (!loadedSuccessfully || loaded == null)
            {
                Debug.LogWarning("[SceneStartupEntry] 佣兵 DLC 敌人预制件加载失败：package=" + packageName + ", address=" + preferredPrefabAddress);
            }
        }

        if (loaded != null)
        {
            return loaded;
        }

        if (mercenarySpawnExecutor != null)
        {
            return mercenarySpawnExecutor.GetNextGanadoPrefab();
        }

        return null;
    }

    private static void ApplyMercenaryPlagaProbability(VillagerController enemy, float plagaMutationChance)
    {
        if (enemy == null)
        {
            return;
        }

        MonoBehaviour[] behaviours = enemy.GetComponents<MonoBehaviour>();
        for (int index = 0; index < behaviours.Length; index++)
        {
            MonoBehaviour mb = behaviours[index];
            if (mb == null || !string.Equals(mb.GetType().Name, "EnemyPlagaMutationComponent", StringComparison.Ordinal))
            {
                continue;
            }

            MethodInfo method = mb.GetType().GetMethod("ConfigureRuntimeMutationProbability", BindingFlags.Instance | BindingFlags.Public);
            if (method != null)
            {
                method.Invoke(mb, new object[] { plagaMutationChance });
            }

            break;
        }
    }

    private void HandleMercenaryEnemyDamageContext(VillagerController target, int killMethodCode, int weaponCategoryCode)
    {
        if (target == null)
        {
            return;
        }

        if (!mercenaryAliveEnemies.TryGetValue(target, out MercenaryEnemyTrackRecord record) || target.IsDead)
        {
            return;
        }
        int rewardMethod = killMethodCode;
        if (rewardMethod == CombatEventDispatcher.MixedHeadshotCode)
        {
            rewardMethod = 1;
        }
        target.healthModule.StageDamageSource(rewardMethod, weaponCategoryCode);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (record.HitCount == 0)
        {
            record.FirstHitTime = Time.time;
        }
        record.HitCount++;
#endif
        if (killMethodCode == 1 && !target.IsDead)
        {
            Action<float> listeners = MayhemChargeEarned;
            if (listeners != null)
            {
                listeners.Invoke(0.03f);
            }
        }
    }

    private void HandleMercenaryKnifeParrySucceeded(bool isPerfect)
    {
        float charge;
        if (isPerfect)
        {
            charge = 0.24f;
        }
        else
        {
            charge = 0.14f;
        }

        Action<float> listeners = MayhemChargeEarned;
        if (listeners != null)
        {
            listeners.Invoke(charge);
        }
    }

    private void HandleMercenaryPlayerHealthChanged(float currentHealth, float maxHealth)
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        float change = currentHealth - lastMercenaryPlayerHealth;
        mercenaryDamageTaken += Mathf.Max(0f, -change);
        mercenaryHealing += Mathf.Max(0f, change);
#endif
        if (lastMercenaryPlayerHealth > 0f && currentHealth <= 0f)
        {
            Action depleted = PlayerHealthDepleted;
            if (depleted != null)
            {
                depleted.Invoke();
            }
        }

        if (lastMercenaryPlayerHealth > 0f && currentHealth < lastMercenaryPlayerHealth && currentHealth > 0f)
        {
            Action<float> listeners = MayhemChargeEarned;
            if (listeners != null)
            {
                listeners.Invoke(0.04f);
            }
        }

        lastMercenaryPlayerHealth = currentHealth;
    }

    private int ResolveActivePlayerWeaponCategory()
    {
        LeonController leon = ResolveMercenaryLeon();
        if (leon == null)
        {
            return 0;
        }

        if (leon.currentWeapon == WeaponType.Shotgun || leon.currentWeapon == WeaponType.RiotGun)
        {
            return 1;
        }

        if (leon.currentWeapon == WeaponType.Rifle || leon.currentWeapon == WeaponType.SpringfieldM1903
            || leon.currentWeapon == WeaponType.Stingray)
        {
            return 2;
        }

        if (leon.currentWeapon == WeaponType.Knife)
        {
            return 3;
        }

        return 0;
    }

    private void HandleMercenaryEnemyDied(VillagerController enemy)
    {
        if (enemy == null)
        {
            return;
        }

        MercenaryEnemyTrackRecord record;
        if (!mercenaryAliveEnemies.TryGetValue(enemy, out record))
        {
            return;
        }

        int killMethodCode = 0;
        int weaponCategoryCode = ResolveActivePlayerWeaponCategory();
        if (enemy.healthModule != null)
        {
            var source = enemy.healthModule.FatalDamageSource;
            killMethodCode = source.method;
            if (source.category != 0 || source.method != 0)
            {
                weaponCategoryCode = source.category;
            }
        }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (killMethodCode == CombatEventDispatcher.TechniqueSplashCode)
        {
            mercenarySplashKills++;
        }
        else if (killMethodCode == 2)
        {
            mercenaryTechniqueKills++;
        }
        if (record.HitCount > 0)
        {
            if (!record.IsChainsaw && !enemy.HasPhaseFourPlagaMutatedInRental)
            {
                mercenaryOrdinarySamples++;
                mercenaryOrdinaryHits += record.HitCount;
                mercenaryOrdinaryDuration += Time.time - record.FirstHitTime;
            }
            Debug.Log($"[佣兵命中] 编号={record.SpawnIdentity} 电锯={record.IsChainsaw} 变异={enemy.HasPhaseFourPlagaMutatedInRental} 命中={record.HitCount} 首击至死亡={Time.time - record.FirstHitTime:F2} 来源={killMethodCode}");
        }
#endif
        if (killMethodCode == CombatEventDispatcher.TechniqueSplashCode)
        {
            killMethodCode = 2;
        }

        mercenaryAliveEnemies.Remove(enemy);
        mercenaryTrackedForExecutor.Remove(enemy);
        enemy.Died -= HandleMercenaryEnemyDied;

        Action<int, int, int, bool> detailedListeners = EnemyKilledDetailed;
        if (detailedListeners != null)
        {
            detailedListeners.Invoke(record.SpawnIdentity, killMethodCode, weaponCategoryCode, record.IsChainsaw);
        }
        else
        {
            Action<int, int, bool> listeners = EnemyKilled;
            if (listeners != null)
            {
                listeners.Invoke(record.SpawnIdentity, killMethodCode, record.IsChainsaw);
            }
        }

#if UNITY_EDITOR
        if (IsCombatWhitebox)
        {
            Destroy(enemy.gameObject, 8f);
            return;
        }
#endif
        Destroy(enemy.gameObject, 4f);
    }

    private void HandleMercenaryPlayerDied()
    {
        Action listeners = PlayerDied;
        if (listeners != null)
        {
            listeners.Invoke();
        }
    }

    private void DisableStoryOnlyServicesForCustomMode()
    {
        if (mission != null)
        {
            mission.enabled = false;
        }

        if (tutorial != null)
        {
            tutorial.enabled = false;
        }

        // 彻底禁用主线背景音乐播放器与围攻演出
        string[] storyAudioAndDirectorNames =
        {
            "BKMusic",
            "BGMPlayer",
            "第一章围攻演出",
            "入村追击触发器"
        };
        for (int index = 0; index < storyAudioAndDirectorNames.Length; index++)
        {
            GameObject storyObj = GameObject.Find(storyAudioAndDirectorNames[index]);
            if (storyObj != null)
            {
                AudioSource src = storyObj.GetComponent<AudioSource>();
                if (src != null)
                {
                    src.Stop();
                }

                storyObj.SetActive(false);
            }
        }

        VillageSoundscape soundscape = FindFirstObjectByType<VillageSoundscape>();
        if (soundscape != null)
        {
            soundscape.SetCombatMusicSuppressed(true);
        }

        if (AudioManager.HasInstance)
        {
            AudioManager.Instance.StopBGM();
        }

        // 隐藏全部主线寄存箱
        StorageBoxController[] boxes = FindObjectsByType<StorageBoxController>(FindObjectsSortMode.None);
        for (int index = 0; index < boxes.Length; index++)
        {
            if (boxes[index] != null)
            {
                boxes[index].gameObject.SetActive(false);
            }
        }

        // 隐藏全部主线预置拾取物（宝藏、重复枪械、剧情补给）
        ItemPickup[] storyPickups = FindObjectsByType<ItemPickup>(FindObjectsSortMode.None);
        for (int index = 0; index < storyPickups.Length; index++)
        {
            if (storyPickups[index] != null)
            {
                storyPickups[index].gameObject.SetActive(false);
            }
        }

        if (interfaceValue != null)
        {
            if (interfaceValue.missionProgressHUD != null)
            {
                // 不能关闭任务进度组件所在 GameObject，因为 GameCanvas 上共享准星、CombatHUD 与暂停界面。
                interfaceValue.missionProgressHUD.SetStoryHudSuppressed(true);
                interfaceValue.missionProgressHUD.enabled = false;
            }

            if (interfaceValue.waveClearedUI != null)
            {
                bool sharesGameCanvas = interfaceValue.missionProgressHUD != null
                    && interfaceValue.waveClearedUI.gameObject == interfaceValue.missionProgressHUD.gameObject;
                if (!sharesGameCanvas
                    && (inventoryInterface == null || interfaceValue.waveClearedUI.gameObject != inventoryInterface.gameCanvas))
                {
                    interfaceValue.waveClearedUI.gameObject.SetActive(false);
                }
                else
                {
                    interfaceValue.waveClearedUI.enabled = false;
                }
            }
        }
    }

    private void SpawnMercenaryVillageSupplies()
    {
        if (DropManager.Instance == null)
        {
            return;
        }

        (string resourcePath, int count, Vector3 probePos)[] supplies =
        {
            ("Items/frag_grenade", 1, new Vector3(24.5f, 1.6f, 3.8f)),
            ("Items/flash_grenade", 1, new Vector3(13.0f, 1.6f, -4.5f)),
            ("Items/GreenHerb", 1, new Vector3(19.5f, 1.6f, -7.0f)),
            ("Items/FirstAidSpray", 1, new Vector3(-5.0f, 4.6f, -19.2f)),
            ("Items/BootKnife", 1, new Vector3(7.5f, 1.6f, 4.5f)),
            ("Items/KitchenKnife", 1, new Vector3(-8.2f, 1.6f, 6.0f)),
            ("Items/RifleAmmo", 5, new Vector3(-4.0f, 4.6f, -21.0f)),
            ("Items/ShotgunAmmo", 6, new Vector3(-13.8f, 1.6f, -16.8f))
        };

        for (int index = 0; index < supplies.Length; index++)
        {
            ItemData itemData = Resources.Load<ItemData>(supplies[index].resourcePath);
            if (itemData == null)
            {
                continue;
            }

            Vector3 grounded;
            if (!TrySnapToWalkableGround(supplies[index].probePos, out grounded))
            {
                grounded = supplies[index].probePos;
            }

            DropManager.Instance.SpawnItemPickup(itemData, supplies[index].count, grounded);
        }
    }

    private void AttachVillageDialogue()
    {
        if (mission != null && mission.UsesBellEnding)
        {
            Font subtitleFont = interfaceValue.missionProgressHUD.interfaceFont;
            if (interfaceValue.pauseMenu != null && interfaceValue.pauseMenu.visualTheme != null
                && interfaceValue.pauseMenu.visualTheme.interfaceFont != null)
            {
                subtitleFont = interfaceValue.pauseMenu.visualTheme.interfaceFont;
            }
            var dialogue = gameObject.AddComponent<VillageLeonDialogue>();
            dialogue.Initialize(match, enemyGroup, subtitleFont);
        }
    }

    private System.Collections.IEnumerator RevealInitialPose()
    {
        // 先在黑幕下完成 Animator、持枪绑定和镜头的首轮更新。
        yield return null;
        yield return null;
        match.playerInput.SetSceneOpenRelease(true);
        float start = Time.unscaledTime;
        const float duration = .22f;
        while (Time.unscaledTime - start < duration)
        {
            float progress = (Time.unscaledTime - start) / duration;
            startupCover.color = new Color(0f, 0f, 0f, 1f - Mathf.SmoothStep(0f, 1f, progress));
            yield return null;
        }
        RemoveStartupCover();
    }

    /// <summary>Start 的失败分支调用；记录阶段与具体字段，保留尚未释放的启动阻断。</summary>
    /// <param name="field">失败对象或配置字段路径，用于控制台定位。</param>
    void ReportFailure(string field)
    {
        Phase = StartupPhase.ConfigurationError;
        RemoveStartupCover();
        Debug.LogError("场景启动失败，未就绪的对象或字段为 " + gameObject.scene.name + "/" + name + "." + field, this);
    }

    /// <summary>Unity 停用回调；运行中的入口重新阻断玩法、关闭输入放行并停止任务推进。</summary>
    void OnDisable()
    {
        StopAllCoroutines();
#if UNITY_EDITOR
        whiteboxPairPending = false;
        if (whiteboxCoordinator != null)
        {
            whiteboxCoordinator.OnQTEPhaseChanged -= LogWhiteboxPhase;
        }
#endif
        RemoveStartupCover();
        if (activeModeBootstrapper != null)
        {
            activeModeBootstrapper.ShutdownMode();
            activeModeBootstrapper = null;
        }

        DespawnAllMercenaryEnemies();
        ReleaseMercenaryRuntimeResources();
        IsReadyForLoadingHandoff = false;
        if (Phase == StartupPhase.Runtime)
        {
            if (match != null)
            {
                startupOccupancy = RequestClosePermission();
                if (match.playerInput != null)
                {
                    match.playerInput.SetSceneOpenRelease(false);
                }
            }

            if (mission != null)
            {
                mission.StopExecute();
            }
        }

        Phase = StartupPhase.HasClose;
    }

    private void RemoveStartupCover()
    {
        if (startupCover != null)
        {
            Destroy(startupCover.transform.parent.gameObject);
            startupCover = null;
        }
    }
}
