using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 里昂快速反应事件业务协调器。
/// 负责会话、输入窗口、配对对齐、结果提交和统一恢复，不直接写动画器。
/// </summary>
[DisallowMultipleComponent]
public partial class LeonQTECoordinator : MonoBehaviour, IPlayerQTEGateway, ILeonChainsawContactSessionHost
{
    private struct CollisionPair
    {
        public Collider first;
        public Collider second;
        public bool wasIgnored;
    }

    private static LeonQTECoordinator globalOwner;
    private static int globalSessionSequence;
    [Header("配置")]
    public LeonQTEConfig config;
    [Header("提示检测")]
    [Min(0.02f)]
    public float promptScanInterval = 0.05f;
    [Header("组件引用")]
    public LeonController controller;
    public LeonCombat combat;
    public LeonAnimationActionCoordinator animationCoordinator;
    public LeonInputBridge inputBridge;
    public LeonAnimRig animRig;
    public LeonAnimatorDriver animatorDriver;
    public LeonWeaponVisualController weaponVisualController;
    /// <summary>管理当前装备与武器切换的组件。</summary>
    public LeonWeaponHandler weaponHandler;
    public Rigidbody playerBody;
    public Animator playerAnimator;
    [Header("玩家碰撞体")]
    public Collider[] playerColliders;
    [Header("失败伤口定位")]
    [Min(0f)]
    public float legBiteBloodFallbackHeight = 0.42f;
    /// <summary>腿部撕咬血迹后备侧边偏移量。</summary>
    [Min(0f)]
    public float legBiteBloodFallbackSideOffset = 0.18f;
    /// <summary>颈部撕咬血迹前向偏移量。</summary>
    [Min(0f)]
    public float neckBiteBloodForwardOffset = 0.05f;
    private IEnemyQTEParticipant participant;
    private Coroutine activeRoutine;
    private QTEKind activeKind;
    private bool sessionStartedCrouching;
    private QTEAnimationVariant activeVariant;
    private QTEPhase phase;
    private QTEResult pendingResult;
    private QTECancelReason lastRejectionReason;
    private int activeSessionId;
    private int pressCount;
    private float rearContactDeadline;
    private readonly System.Collections.Generic.HashSet<VillagerController> rearImpacts = new();
    private Vector3 lastThrownPosition;
    private bool trackingThrow;
    internal bool RearStrikeReady(VillagerController enemy)
    {
        return phase == QTEPhase.WaitingForInput && IsRearHelper(enemy) && nativePair != null && !nativePair.EscapeQueued &&
            remainingTime <= Mathf.Max(.05f, enemy.EstimatedWindup - .08f);
    }

    private VillagerController rearHelper;
    private GameArchitecture.ObjectIdentity rearHelperIdentity;
    private float rearHelperStartHealth;
    private bool rearHelperHit;
    private bool sawAssistFatal;
    internal Transform RearAssistantRoot
    {
        get
        {
            if (activeKind == QTEKind.RearGrab && rearHelper != null && rearHelper.actionCoordinator != null &&
                rearHelper.actionCoordinator.Identity == rearHelperIdentity && !rearHelper.IsDead &&
                (phase == QTEPhase.Entering || phase == QTEPhase.WaitingForInput))
            {
                return rearHelper.transform;
            }
            return null;
        }
    }

    public bool IsRearHelper(VillagerController enemy)
    {
        return activeSessionId > 0 && activeKind == QTEKind.RearGrab &&
            (phase == QTEPhase.Entering || phase == QTEPhase.WaitingForInput) &&
            !rearHelperHit && rearHelper != null && rearHelper == enemy && !enemy.IsDead && enemy.actionCoordinator != null &&
            enemy.actionCoordinator.Identity == rearHelperIdentity && enemy.currentHealth >= rearHelperStartHealth &&
            enemy.CurrentState != VillagerState.Staggered && !enemy.HasPendingHit &&
            !enemy.IsQTEControlled && !enemy.IsNavigationTraversalProtected && enemy.isActiveAndEnabled;
    }
    private int lastInputFrame = -1;
    private const double EarlyEscapeWindow = .12;
    private double earlyEscapePressedAt = double.NegativeInfinity;
    private float remainingTime;
    private float phaseElapsed;
    private bool playerActionCompleted;
    private bool enemyActionCompleted;
    private bool playerExited;
    private bool enemyExited;
    private bool damageCommitted;
    private bool assassinationCommitted;
    private float assassinationCommittedTime = float.NegativeInfinity;
    private bool cleanupRunning;
    private bool eventsBound;
    private bool started;
    private bool promptAvailable;
    private float nextPromptScanTime;
    private const int SawAssassinationSurvivorReleaseFrame = 100;
    private const int SawAssassinationSurvivorPlayerExitFrame = 112;
    private bool temporaryKnifeCarryReturnActive;
    private bool bodyTechniquePromptAvailable;
    private IEnemyQTEParticipant assassinationLatchTarget;
    private float assassinationLatchExpiresAt;
    private bool assassinationLatchIsStagger;
    private bool assassinationTriggeredFromStagger;
    private bool playerLockCached;
    [Header("玩家运动执行引用")]
    [UnityEngine.Serialization.FormerlySerializedAs("玩家运动")]
    [UnityEngine.InspectorName("玩家运动")]
    public LeonActionMotionDriver playerMotion;
    private QTESessionEndInfo lastEndInfo;
    private FullBodyActionType expectedPlayerAction;
    private EnemyQTEAction expectedEnemyAction;
    private bool resultMotionActive;
    private Vector3 resultPlayerStart;
    private Vector3 resultEnemyStart;
    private Vector3 resultPlayerTarget;
    private Vector3 resultEnemyTarget;
    private bool playerReleased;
    private bool plannedRecoveryExit;
    private float playerExitRequestedTime;
    private bool enemyEndRequested;
    private float enemyEndRequestedTime;
    private int cleanupSessionId;
    private VillagerQTEParticipant activeBodyTechniqueTarget;
    private int activeBodyTechniqueSessionId;
    private WeaponType activeSessionWeapon = WeaponType.Pistol;
    private WeaponType pendingWeaponRestore = WeaponType.Pistol;
    private bool weaponRestorePending;
    private int weaponRestoreFrames;
    /// <summary>暗杀小刀视觉表现是否生效。</summary>
    private bool assassinationKnifeVisualActive;
    private AudioPlayHandle qteStruggleLoopHandle;
    private static readonly int HashQTESuccessState = Animator.StringToHash("QTESuccess");
    private static readonly int HashQTEFailState = Animator.StringToHash("QTEFail");
    private static readonly int HashWeaponType = Animator.StringToHash("WeaponType");
    private static readonly int HashKnifeMode = Animator.StringToHash("KnifeMode");
    private readonly List<CollisionPair> collisionPairs = new List<CollisionPair>();
    /// <summary>配对动作会话已开始时的通知回调。</summary>
    public event Action<int, QTEKind> OnQTESessionStarted;
    /// <summary>配对动作阶段变化时的通知回调。</summary>
    public event Action<int, QTEPhase> OnQTEPhaseChanged;
    /// <summary>配对动作撕咬接触时的通知回调。</summary>
    public event Action<int> OnQTEBiteContact;
    /// <summary>配对动作暗杀接触时的通知回调。</summary>
    public event Action<int> OnQTEAssassinationContact;
    /// <summary>配对动作进度变化时的通知回调。</summary>
    public event Action<QTEProgressInfo> OnQTEProgressChanged;
    /// <summary>配对动作会话已结束时的通知回调。</summary>
    public event Action<QTESessionEndInfo> OnQTESessionEnded;
    /// <summary>配对动作提示可用性变化时的通知回调。</summary>
    public event Action<bool> OnQTEPromptAvailabilityChanged;
    public int CurrentSessionId => activeSessionId;
    public QTEPhase CurrentPhase => phase;
    public QTECancelReason LastRejectionReason => lastRejectionReason;
    public bool IsActive => activeSessionId != 0;
    public QTESessionEndInfo LastEndInfo => lastEndInfo;
    public bool IsPlayerControlLocked => IsActive && !playerReleased;
    public bool BlocksOrdinaryDamage => IsActive && !playerReleased;
    public bool IsPromptAvailable => promptAvailable;

    private readonly HitQueryBuffer groundFinisherHits = new();
    private QTEChainsawWarningModule chainsawWarningModule;
    private QTEChainsawContactSessionModule chainsawContactSessionModule;
    private QTESawExecutionAppearanceModule sawAppearanceModule;
    private QTEInteractionPromptModule interactionPromptModule;

    private QTEChainsawWarningModule ChainsawWarningModule
    {
        get
        {
            if (chainsawWarningModule == null)
            {
                chainsawWarningModule = new QTEChainsawWarningModule(this);
            }

            return chainsawWarningModule;
        }
    }

    private QTEChainsawContactSessionModule ChainsawContactSessionModule
    {
        get
        {
            if (chainsawContactSessionModule == null)
            {
                chainsawContactSessionModule = new QTEChainsawContactSessionModule(this);
            }

            return chainsawContactSessionModule;
        }
    }

    private QTESawExecutionAppearanceModule SawAppearanceModule
    {
        get
        {
            if (sawAppearanceModule == null)
            {
                sawAppearanceModule = new QTESawExecutionAppearanceModule(this);
            }

            return sawAppearanceModule;
        }
    }

    private QTEInteractionPromptModule InteractionPromptModule
    {
        get
        {
            if (interactionPromptModule == null)
            {
                interactionPromptModule = new QTEInteractionPromptModule(this);
            }

            return interactionPromptModule;
        }
    }

    private bool chainsawContactFailure => ChainsawContactSessionModule.ContactFailure;
    private IEnemyQTEParticipant chainsawContactTarget => ChainsawContactSessionModule.ContactTarget;

    int ILeonChainsawContactSessionHost.ActiveSessionId => activeSessionId;
    QTEKind ILeonChainsawContactSessionHost.ActiveKind => activeKind;
    QTEPhase ILeonChainsawContactSessionHost.CurrentPhase => phase;

    bool ILeonChainsawContactSessionHost.TryStartChainsawSession(IEnemyQTEParticipant target)
    {
        return TryStart(QTEKind.ChainsawExecution, target, out _);
    }

    void ILeonChainsawContactSessionHost.SetKnifeModeVisibleOnWeaponVisual(bool visible)
    {
        if (weaponVisualController != null)
        {
            weaponVisualController.SetKnifeModeVisible(visible);
        }
    }

    void ILeonChainsawContactSessionHost.CommitChainsawDiscreteContactOnHost(int sessionId)
    {
        if (nativePair != null && !nativePair.ContactVfxPlayed)
        {
            Transform head = GetPlayerBone(HumanBodyBones.Head);
            Vector3 hitPoint = ResolveNeckBiteHitPoint();
            if (head != null)
            {
                hitPoint = head.position + transform.forward * 0.04f;
            }

            nativePair.ContactVfxPlayed = ChapterOneEffects.TryPlay(
                ChapterOneEffect.ChainsawBlood,
                hitPoint,
                transform.forward);
        }

        Action<int> biteContactHandler = OnQTEBiteContact;
        if (!ReferenceEquals(biteContactHandler, null))
        {
            biteContactHandler.Invoke(sessionId);
        }

        if (sessionId == activeSessionId)
        {
            CommitBiteDamage(sessionId);
        }
    }

    void ILeonChainsawContactSessionHost.BeginResultFromChainsawModule(bool escaped)
    {
        if (nativePair != null)
        {
            BeginNativePairResult(nativePair, escaped);
        }
    }

    void ILeonChainsawContactSessionHost.CancelChainsawSessionFromModule(int sessionId, QTECancelReason reason)
    {
        Cancel(sessionId, reason);
    }

    void ILeonChainsawContactSessionHost.ChangePhaseFromChainsawModule(QTEPhase nextPhase)
    {
        ChangePhase(nextPhase);
    }

    internal bool BeginChainsawContactSessionForModule(IEnemyQTEParticipant target, bool defended)
    {
        return ChainsawContactSessionModule.TryStartChainsawContact(target, defended);
    }

    internal bool ReportChainsawDiscreteContact(int sessionId, int contactPointIndex = 0)
    {
        return ChainsawContactSessionModule.TryReportDiscreteContact(sessionId, contactPointIndex);
    }

    internal bool IsStartedForModule => started;
    internal Transform GetPlayerBoneForModule(HumanBodyBones bone) => GetPlayerBone(bone);
    internal bool IsSharedGameplayInputBlockedForModule()
    {
        return !started
            || IsActive
            || controller == null
            || controller.currentState == LeonState.Dead
            || (GameManager.HasInstance && (GameManager.Instance.IsTerminal || !GameManager.Instance.Permission.Current.AllowInput))
            || Time.timeScale <= 0f
            || (GameUIManager.HasInstance && !GameUIManager.Instance.CanPlayerAct())
            || (InventorySceneLoader.HasInstance && (InventorySceneLoader.Instance.IsVisible || InventorySceneLoader.Instance.IsLoading))
            || (StorageBoxUI.Instance != null && StorageBoxUI.Instance.IsVisible);
    }

    internal bool IsEmergencyDefensePermissionBlockedForModule()
    {
        return IsSharedGameplayInputBlockedForModule();
    }

    internal System.Collections.Generic.IReadOnlyList<IEnemyQTEParticipant> GetChainsawWarningCandidatesForModule()
    {
        IReadOnlyList<IEnemyQTEParticipant> registryCandidates = EnemyQTEParticipantRegistry.GetCandidates();
        if (registryCandidates.Count > 0)
        {
            return registryCandidates;
        }

        return GetPromptCandidates();
    }

    internal IReadOnlyList<VillagerQTEParticipant> GetPromptCandidatesForModule() => GetPromptCandidates();
    internal bool CanQueryBodyTechniquePromptForModule() => CanQueryBodyTechniquePrompt();
    internal bool CanQueryAssassinationPromptForModule() => CanQueryAssassinationPrompt();
    internal bool ValidatePairingForModule(IEnemyQTEParticipant targetParticipant, QTEKind kind, out QTECancelReason reason)
        => ValidatePairing(targetParticipant, kind, out reason);
    internal bool TryStartBodyTechniqueForModule(VillagerQTEParticipant target, int techniqueIndex, out int sessionId)
        => TryStartBodyTechnique(target, techniqueIndex, out sessionId);

    internal bool TryGetChainsawWarning(out IEnemyQTEParticipant target, out GameArchitecture.EnemyAttackWarningSnapshot warning)
        => ChainsawWarningModule.TryGetChainsawWarning(out target, out warning);
    internal bool TrySubmitEmergencyDefense() => ChainsawWarningModule.TrySubmitEmergencyDefense();
    public bool TryStartChainsawContact(IEnemyQTEParticipant target, bool defended)
        => ChainsawWarningModule.TryStartChainsawContact(target, defended);

    private void UpdateSawAppearance(NativePairPlayback pair)
    {
        Transform participantRoot = null;
        if (participant != null)
        {
            participantRoot = participant.Root;
        }

        if (sawAssistFatal && phase == QTEPhase.FailureResult && pair.IsPlayingFatalFailure)
        {
            SawAppearanceModule.PresentRearResult(activeSessionId, pair.SourceFrame / pair.FrameRate);
            return;
        }
        bool contactVfxPlayed = pair.ContactVfxPlayed;
        SawAppearanceModule.TickAppearance(
            activeKind,
            phase,
            activeSessionId,
            pair.SourceFrame,
            SawDamageContactFrame,
            participantRoot,
            ref contactVfxPlayed);
        pair.ContactVfxPlayed = contactVfxPlayed;
    }

    private void ClearSawAppearance() => SawAppearanceModule.Clear();

    internal bool UsesNativeInteractionPrompts => InteractionPromptModule.UsesNativeInteractionPrompts;
    internal Camera ReadPromptCamera() => InteractionPromptModule.ReadPromptCamera();
    private bool PromptInputBlocked() => InteractionPromptModule.PromptInputBlocked();
    internal bool TryReadInteractionPrompts(out InteractionPromptSnapshot interact, out InteractionPromptSnapshot finisher,
        out InteractionPromptSnapshot distant)
        => InteractionPromptModule.TryReadInteractionPrompts(out interact, out finisher, out distant);
    internal InteractionPromptSnapshot ReadInteractionInput() => InteractionPromptModule.ReadInteractionInput();
    internal InteractionPromptSnapshot ReadThrustFollowUpPickup() => InteractionPromptModule.ReadThrustFollowUpPickup();
    internal InteractionPromptSnapshot ReadFinisherInput(bool includeRecovering = false)
        => InteractionPromptModule.ReadFinisherInput(includeRecovering);
    internal bool TryExecuteSnapshotInteraction() => InteractionPromptModule.TryExecuteSnapshotInteraction();
    internal bool TryExecuteInputInteraction(InteractionPromptSnapshot request)
        => InteractionPromptModule.TryExecuteInputInteraction(request);
    internal static bool IsPassageInteraction(Component target) => QTEInteractionPromptModule.IsPassageInteraction(target);
    internal static bool IsPromptVisible(Camera camera, Component target, Vector3 position, Transform playerRoot)
        => QTEInteractionPromptModule.IsPromptVisible(camera, target, position, playerRoot);
    private bool IsPromptVisible(Camera camera, Component target, Vector3 position)
        => QTEInteractionPromptModule.IsPromptVisible(camera, target, position, transform);

    public bool TryGetPromptPresentation(out Transform targetRoot, out string actionText)
    {
        targetRoot = null;
        actionText = string.Empty;
        if (IsJawCapture)
        {
            return false;
        }
        if (IsActive && participant != null && participant.Root != null)
        {
            targetRoot = participant.Root;
            if (activeKind == QTEKind.KnifeAssassination)
            {
                if (assassinationTriggeredFromStagger)
                {
                    actionText = "背刺";
                }
                else
                {
                    actionText = "暗杀";
                }
            }
            else
            {
                actionText = "挣脱";
            }

            return true;
        }

        if (TryGetBodyTechniquePromptCandidate(out VillagerQTEParticipant /* 体术目标。 */ bodyTechniqueTarget, out _))
        {
            targetRoot = bodyTechniqueTarget.transform;
            actionText = "体术";
            return true;
        }

        if (TryGetPromptCandidate(out IEnemyQTEParticipant /* 暗杀目标。 */ assassinationTarget, out _))
        {
            targetRoot = assassinationTarget.Root;
            actionText = "暗杀";
            if (assassinationTarget is VillagerQTEParticipant assassinationVillager
                && assassinationVillager.controller != null
                && assassinationVillager.controller.CanBeStaggerBackstabbedBy(controller))
            {
                actionText = "背刺";
            }
            return true;
        }

        return false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        globalOwner = null;
        globalSessionSequence = 0;
    }

    /// <summary>
    /// 向只读表现模块提供当前会话的参与者上下文。
    /// 会话结束或编号不匹配时不会返回已经释放的敌人引用。
    /// </summary>
    /// <param name="context">上下文。输出参数，由本入口写入并交给调用方。</param>
    public bool TryGetSessionContext(int sessionId, out QTESessionContext context)
    {
        if (sessionId == 0 || sessionId != activeSessionId || participant == null || participant.Root == null)
        {
            context = default;
            return false;
        }

        context = new QTESessionContext(activeSessionId, activeKind, transform, playerAnimator, participant.Root, participant.Animator, sessionStartedCrouching);
        return context.IsValid;
    }

    void Start()
    {
        if (playerMotion == null)
        {
            playerMotion = GetComponent<LeonActionMotionDriver>();
        }

        if (controller == null)
        {
            controller = GetComponent<LeonController>();
        }

        if (combat == null)
        {
            combat = GetComponent<LeonCombat>();
        }

        if (animationCoordinator == null)
        {
            animationCoordinator = GetComponent<LeonAnimationActionCoordinator>();
        }

        if (inputBridge == null)
        {
            inputBridge = GetComponent<LeonInputBridge>();
        }

        if (animRig == null)
        {
            animRig = GetComponent<LeonAnimRig>();
        }

        if (animatorDriver == null)
        {
            animatorDriver = GetComponent<LeonAnimatorDriver>();
        }

        if (weaponVisualController == null)
        {
            weaponVisualController = GetComponent<LeonWeaponVisualController>();
        }

        if (weaponHandler == null)
        {
            weaponHandler = GetComponent<LeonWeaponHandler>();
        }

        if (playerBody == null)
        {
            playerBody = GetComponent<Rigidbody>();
        }

        if (playerAnimator == null)
        {
            playerAnimator = GetComponent<Animator>();
        }

        if (playerColliders == null || playerColliders.Length == 0)
        {
            playerColliders = GetComponentsInChildren<Collider>(true);
        }

        EnsureWeaponParameterCache();
        started = true;
        nextPromptScanTime = 0f;
        BindEvents();
    }

    void OnEnable()
    {
        if (started)
        {
            BindEvents();
            nextPromptScanTime = 0f;
        }
    }

    void OnDisable()
    {
        SetPromptAvailability(false);
        CancelBodyTechniqueIfActive();
        if (IsActive)
        {
            Cancel(activeSessionId, QTECancelReason.CoordinatorDisabled);
        }

        DisposeNativePairFade();
        DisposeNativeDeathPose();
        EndAssassinationKnifeVisualIfNeeded();
        UnbindEvents();
    }

    void Update()
    {
        UpdateNativePairFade();
        if (!IsActive)
        {
            return;
        }

        if (controller == null || controller.currentState == LeonState.Dead)
        {
            Cancel(activeSessionId, QTECancelReason.PlayerDied);
            return;
        }

        bool allowDeadParticipant = pendingResult == QTEResult.Success
            && (activeKind == QTEKind.KnifeAssassination
                || activeKind == QTEKind.GroundFinisher
                || (activeKind == QTEKind.FrontGrab && playingFrontGrabStab));
        if (participant == null || (!participant.IsAlive && !allowDeadParticipant))
        {
            Cancel(activeSessionId, QTECancelReason.EnemyDied);
            return;
        }

        if (cleanupRunning)
        {
            return;
        }

        if (activeKind == QTEKind.PlagaSwallow && phase == QTEPhase.WaitingForInput)
        {
            UpdateJawChoice();
            return;
        }

        if (activeKind == QTEKind.FrontGrab && UpdateFrontGrabChoice())
        {
            return;
        }

        if (nativePair != null)
        {
            UpdateNativePair();
            return;
        }

        phaseElapsed += Time.deltaTime;
        ApplyResultMotion();
        UpdateQTEStruggleLoopPosition();
        if (phase == QTEPhase.WaitingForInput)
        {
            remainingTime = Mathf.Max(0f, remainingTime - Time.deltaTime);
            PublishProgress();
            if (remainingTime <= 0f)
            {
                DecideResult(false);
            }

            return;
        }

        if (phase == QTEPhase.SuccessResult && !plannedRecoveryExit)
        {
            CheckPlayerRecoveryThreshold();
            if (plannedRecoveryExit)
            {
                return;
            }
        }

        CheckAssassinationCommitFallback();
        CheckResultPlayerReleaseFailsafe();
        if (IsCommittedAssassinationSuccess())
        {
            TryFinalizeCommittedAssassination();
            return;
        }

        if (plannedRecoveryExit && !playerReleased && Time.time - playerExitRequestedTime >= config.playerExitSafetyTimeout)
        {
            HandlePlayerExitTimeout();
            return;
        }

        if (enemyEndRequested && pendingResult == QTEResult.Success && Time.time - enemyEndRequestedTime >= config.enemyExitSafetyTimeout)
        {
            HandleEnemyExitTimeout();
            return;
        }

        CheckFailureExitFailsafe();
        if (!IsActive || cleanupRunning)
        {
            return;
        }

        if (config != null && phase != QTEPhase.Requested && phase != QTEPhase.Aligning && phase != QTEPhase.Completed && phase != QTEPhase.Cancelled && phaseElapsed >= config.animationSafetyTimeout)
        {
            Cancel(activeSessionId, QTECancelReason.SafetyTimeout);
        }
    }

    void LateUpdate()
    {
        PresentFrontGrabEscape();
        DispatchNativePairContact();
        RestoreWeaponTypeAfterQTE();
        UpdatePromptAvailability();
        // 配对动画可能重写渲染器开关，因此在每帧动画求值后重申小刀可见。
        bool frontGrabKnifeHidden = activeKind == QTEKind.FrontGrab
            && playingFrontGrabStab
            && nativePair != null
            && frontGrabMotion != null
            && nativePair.SourceFrame >= frontGrabMotion.knifeHideFrame;
        if (assassinationKnifeVisualActive && IsActive && !frontGrabKnifeHidden)
        {
            if (weaponVisualController == null)
            {
                weaponVisualController = GetComponent<LeonWeaponVisualController>();
            }

            global::LeonWeaponVisualController receiverValue2 = weaponVisualController;
            if (!global::System.Object.ReferenceEquals(receiverValue2, null))
            {
                receiverValue2.SetKnifeModeVisible(true);
            }
        }
    }

    private void BindEvents()
    {
        if (eventsBound || animationCoordinator == null)
        {
            return;
        }

        animationCoordinator.OnQTEActionCompleted += HandlePlayerActionCompleted;
        animationCoordinator.OnQTEActionExited += HandlePlayerActionExited;
        animationCoordinator.OnQTEActionInterrupted += HandlePlayerActionInterrupted;
        animationCoordinator.OnMeleeActionExited += HandleMeleeActionExited;
        animationCoordinator.OnMeleeActionInterrupted += HandleMeleeActionInterrupted;
        animationCoordinator.OnDeathEntered += HandlePlayerDeath;
        if (combat != null)
        {
            combat.OnQTEBodyTechniqueHit += HandleBodyTechniqueHit;
        }

        SceneManager.sceneUnloaded += HandleSceneUnloaded;
        eventsBound = true;
    }

    private void UnbindEvents()
    {
        if (!eventsBound)
        {
            return;
        }

        if (animationCoordinator != null)
        {
            animationCoordinator.OnQTEActionCompleted -= HandlePlayerActionCompleted;
            animationCoordinator.OnQTEActionExited -= HandlePlayerActionExited;
            animationCoordinator.OnQTEActionInterrupted -= HandlePlayerActionInterrupted;
            animationCoordinator.OnMeleeActionExited -= HandleMeleeActionExited;
            animationCoordinator.OnMeleeActionInterrupted -= HandleMeleeActionInterrupted;
            animationCoordinator.OnDeathEntered -= HandlePlayerDeath;
        }

        if (combat != null)
        {
            combat.OnQTEBodyTechniqueHit -= HandleBodyTechniqueHit;
        }

        SceneManager.sceneUnloaded -= HandleSceneUnloaded;
        eventsBound = false;
    }

    /// <summary>
    /// 检查交接资格，不登记会话，也不改变角色或动画状态。
    /// </summary>
    /// <param name="reason">原因。输出参数，由本入口写入并交给调用方。</param>
    public bool CanStart(QTEKind kind, IEnemyQTEParticipant targetParticipant, out QTECancelReason reason)
    {
        if (kind == QTEKind.LegBite)
        {
            reason = QTECancelReason.UnsupportedKind;
            return false;
        }

        reason = QTECancelReason.None;
        if (!started || config == null || animationCoordinator == null || !animationCoordinator.isActiveAndEnabled || inputBridge == null || controller == null || playerAnimator == null || playerMotion == null)
        {
            reason = QTECancelReason.ResourceMissing;
            return false;
        }

        if (IsActive || globalOwner != null)
        {
            reason = QTECancelReason.GlobalSessionBusy;
            return false;
        }

        if (targetParticipant == null || !targetParticipant.IsAvailable)
        {
            reason = QTECancelReason.InvalidParticipant;
            return false;
        }

        if (controller.currentState == LeonState.Dead || controller.currentState == LeonState.Staggered || animationCoordinator.HasActiveFullBodyAction && !(kind == QTEKind.FrontGrab && combat != null && combat.knifeModule != null && combat.knifeModule.Active))
        {
            reason = QTECancelReason.PlayerUnavailable;
            return false;
        }

        QTEAnimationVariant variant = config.GetVariant(kind);
        if (variant == null || (kind != QTEKind.PlagaSwallow && kind != QTEKind.FrontGrab && kind != QTEKind.GroundFinisher && !variant.IsComplete))
        {
            reason = QTECancelReason.ResourceMissing;
            return false;
        }

        return targetParticipant.CanStart(controller, kind, out reason) && ValidatePairing(targetParticipant, kind, out reason);
    }

    /// <summary>
    /// 发起快速反应事件。
    /// </summary>
    /// <param name="sessionId">会话编号。输出参数，由本入口写入并交给调用方。</param>
    public bool TryStart(QTEKind kind, IEnemyQTEParticipant targetParticipant, out int sessionId)
    {
        sessionId = 0;
        lastRejectionReason = QTECancelReason.None;
        if (!CanStart(kind, targetParticipant, out QTECancelReason /* 原因。 */ reason))
        {
            return Reject(reason);
        }

        VillagerController helper = null;
        if (kind == QTEKind.RearGrab)
        {
            if (!EnemyAIManager.HasInstance || controller.ReserveRecovery ||
                !(targetParticipant is VillagerQTEParticipant grabber))
            {
                return Reject(QTECancelReason.PlayerUnavailable);
            }
            helper = EnemyAIManager.Instance.FindRearPartner(grabber.controller, controller);
            if (helper == null)
            {
                return Reject(QTECancelReason.PlayerUnavailable);
            }
        }
        QTEAnimationVariant variant = config.GetVariant(kind);
        int newSessionId = ++globalSessionSequence;
        if (newSessionId <= 0)
        {
            globalSessionSequence = 1;
            newSessionId = 1;
        }

        globalOwner = this;
        activeSessionId = newSessionId;
        DisposeNativePairFade();
        activeKind = kind;
        sessionStartedCrouching = controller.IsCrouching;
        assassinationTriggeredFromStagger = false;
        if (kind == QTEKind.KnifeAssassination)
        {
            if (targetParticipant is VillagerQTEParticipant staggerVillager && staggerVillager.controller != null)
            {
                assassinationTriggeredFromStagger = staggerVillager.controller.CanBeStaggerBackstabbedBy(controller);
            }

            assassinationLatchTarget = null;
            assassinationLatchExpiresAt = 0f;
            assassinationLatchIsStagger = false;
        }
        activeVariant = variant;
        participant = targetParticipant;
        if (UsesNativeSawPair(kind, targetParticipant) && !TryLoadNativeSawPair(out nativePair))
        {
            participant = null;
            activeVariant = null;
            activeSessionId = 0;
            globalOwner = null;
            assassinationTriggeredFromStagger = false;
            return Reject(QTECancelReason.ResourceMissing);
        }
        bool requireNativeFrontGrab = kind == QTEKind.FrontGrab && (useNativeVillagerPairs || config.useNativeFrontGrab)
            && targetParticipant is VillagerQTEParticipant frontTarget && frontTarget.controller != null
            && frontTarget.controller.missionEnemyType == MissionEnemyType.Ganado;
        if (kind != QTEKind.PlagaSwallow && nativePair == null && (requireNativeFrontGrab || useNativeVillagerPairs || config.nativeCameras != null
            && (kind == QTEKind.FrontGrab && config.useNativeFrontGrab
                || kind == QTEKind.RearBiteNeck && config.useNativeRearGrab
                || kind == QTEKind.KnifeAssassination && config.useNativeAssassination)))
        {
            TryLoadNativeVillagerPair(kind, targetParticipant, out nativePair);
        }
        bool missingGroundFinisher = kind == QTEKind.GroundFinisher
            && !TryLoadGroundFinisher(targetParticipant, out nativePair, out groundFinisherMotion);
        bool missingRearGrab = kind == QTEKind.RearBiteNeck && config.useNativeRearGrab && nativePair == null;
        bool missingSawAssassination = kind == QTEKind.KnifeAssassination && nativePair == null
            && targetParticipant is VillagerQTEParticipant sawAssassinationTarget
            && sawAssassinationTarget.controller != null
            && sawAssassinationTarget.controller.missionEnemyType == MissionEnemyType.Sawman;
        bool missingFrontGrab = requireNativeFrontGrab && nativePair == null;
        if (missingFrontGrab || missingGroundFinisher || missingRearGrab || missingSawAssassination)
        {
            participant = null;
            activeVariant = null;
            activeSessionId = 0;
            globalOwner = null;
            assassinationTriggeredFromStagger = false;
            return Reject(QTECancelReason.ResourceMissing);
        }
        activeSessionWeapon = ResolveCurrentSessionWeapon();
        pendingWeaponRestore = activeSessionWeapon;
        weaponRestorePending = false;
        weaponRestoreFrames = 0;
        pressCount = 0;
        rearHelper = helper;
        rearContactDeadline = 0f;
        rearImpacts.Clear();
        trackingThrow = false;
        if (helper != null)
        {
            rearHelperIdentity = helper.actionCoordinator.Identity;
            rearHelperStartHealth = helper.currentHealth;
        }
        rearHelperHit = false;
        sawAssistFatal = false;
        lastInputFrame = -1;
        earlyEscapePressedAt = double.NegativeInfinity;
        remainingTime = config.inputDuration;
        phaseElapsed = 0f;
        pendingResult = QTEResult.None;
        temporaryKnifeCarryReturnActive = false;
        damageCommitted = false;
        assassinationCommitted = false;
        assassinationCommittedTime = float.NegativeInfinity;
        cleanupRunning = false;
        playerReleased = false;
        plannedRecoveryExit = false;
        enemyEndRequested = false;
        cleanupSessionId = 0;
        ResetPairFlags();
        SubscribeParticipant(targetParticipant);
        bool variantApplied;
        if (variant.IsComplete && nativePair == null)
        {
            variantApplied = animationCoordinator.ApplyQTEAnimationVariant(variant) && targetParticipant.ApplyAnimationVariant(variant);
        }
        else
        {
            variantApplied = true;
        }

        if (!variantApplied)
        {
            UnsubscribeParticipant(targetParticipant);
            animationCoordinator.ClearQTEAnimationVariant();
            participant = null;
            activeSessionId = 0;
            if (globalOwner == this)
            {
                globalOwner = null;
            }

            return Reject(QTECancelReason.ResourceMissing);
        }

        if (!targetParticipant.TryAcquire(newSessionId, kind))
        {
            StopNativePair();
            UnsubscribeParticipant(targetParticipant);
            participant = null;
            animationCoordinator.ClearQTEAnimationVariant();
            activeSessionId = 0;
            if (globalOwner == this)
            {
                globalOwner = null;
            }

            return Reject(QTECancelReason.EnemyUnavailable);
        }

        pairedKnife = null;
        if (kind == QTEKind.GroundFinisher)
        {
            pairedKnife = combat.knifeModule.SelectGroundFinisherKnife();
        }
        else if (kind == QTEKind.KnifeAssassination && InventoryManager.Instance != null)
        {
            pairedKnife = InventoryManager.Instance.GetPreferredKnife();
        }

        CacheAndLockPlayer();
        if (!playerLockCached)
        {
            Cancel(newSessionId, QTECancelReason.ResourceMissing);
            return Reject(QTECancelReason.ResourceMissing);
        }

        IgnorePairCollisions(targetParticipant);
        if (!controller.PrepareForQTE())
        {
            Cancel(newSessionId, QTECancelReason.SpaceBlocked);
            sessionId = 0;
            return Reject(QTECancelReason.SpaceBlocked);
        }

        if (kind != QTEKind.PlagaSwallow)
        {
            SetAssassinationKnifeVisualIfNeeded(kind);
        }
        if (!inputBridge.EnterQTEInput(newSessionId))
        {
            Cancel(newSessionId, QTECancelReason.ResourceMissing);
            sessionId = 0;
            return Reject(QTECancelReason.ResourceMissing);
        }

        SetPromptAvailability(false);
        ChangePhase(QTEPhase.Requested);
        global::System.Action<int, global::QTEKind> receiverValue4 = OnQTESessionStarted;
        if (!global::System.Object.ReferenceEquals(receiverValue4, null))
        {
            receiverValue4.Invoke(newSessionId, kind);
        }

        sessionId = newSessionId;
        if (kind == QTEKind.PlagaSwallow)
        {
            if (activeSessionId != newSessionId || !animationCoordinator.RequestQTE(newSessionId, false))
            {
                Cancel(newSessionId, QTECancelReason.AnimationInterrupted);
                sessionId = 0;
                return false;
            }
            ChangePhase(QTEPhase.WaitingForInput);
            return activeSessionId == newSessionId;
        }
        if (nativePair != null)
        {
            if (!BeginNativePair(newSessionId))
            {
                sessionId = 0;
                return false;
            }
        }
        else
        {
            activeRoutine = StartCoroutine(AlignAndEnter(newSessionId));
        }
        return true;
    }

    public bool SubmitEscapePress(int sessionId)
    {
        return SubmitEscapePress(sessionId, Time.timeAsDouble);
    }

    internal bool SubmitEscapePress(int sessionId, double pressedAt)
    {
        if (activeKind == QTEKind.PlagaSwallow)
        {
            return false;
        }
        if (sessionId <= 0 || sessionId != activeSessionId || cleanupRunning
            || activeVariant != null && (activeVariant.automaticSuccess || activeVariant.automaticFailure))
        {
            return false;
        }
        if (phase == QTEPhase.Entering)
        {
            if (nativePair != null && (nativePair.InputFrame - nativePair.SourceFrame) / nativePair.FrameRate > EarlyEscapeWindow)
            {
                return false;
            }
            earlyEscapePressedAt = pressedAt;
            return true;
        }

        if (phase != QTEPhase.WaitingForInput || (activeKind == QTEKind.FrontGrab && !FrontGrabInputOpen))
        {
            return false;
        }

        if (Time.frameCount == lastInputFrame)
        {
            return false;
        }

        lastInputFrame = Time.frameCount;
        if (activeKind == QTEKind.RearGrab && remainingTime <= 0f)
        {
            return false;
        }
        pressCount = Mathf.Min(config.requiredPresses, pressCount + 1);
        PublishProgress();
        if (pressCount >= config.requiredPresses)
        {
            if (activeKind == QTEKind.FrontGrab)
            {
                QueueFrontGrabManualEscape();
            }
            else if (nativePair != null)
            {
                nativePair.QueueEscape();
            }
            else
            {
                DecideResult(true);
            }
        }

        return true;
    }

    public void Cancel(int sessionId, QTECancelReason reason)
    {
        if (sessionId == 0 || sessionId != activeSessionId)
        {
            return;
        }

        if (activeRoutine != null)
        {
            StopCoroutine(activeRoutine);
            activeRoutine = null;
        }

        if (phase != QTEPhase.Cancelled)
        {
            ChangePhase(QTEPhase.Cancelled);
        }

        global::LeonAnimationActionCoordinator receiverValue5 = animationCoordinator;
        bool? optionalValue6;
        if (!global::System.Object.ReferenceEquals(receiverValue5, null))
        {
            optionalValue6 = receiverValue5.CancelQTE(sessionId);
        }
        else
        {
            optionalValue6 = default;
        }

        FinishCleanup(QTEResult.Cancelled, reason);
    }

    /// <summary>
    /// 由里昂生命值入口调用并一次性消费失败伤害许可。
    /// </summary>
    public bool TryConsumeFailureDamageAuthorization(int sessionId)
    {
        if (sessionId != activeSessionId || damageCommitted)
        {
            return false;
        }

        if (phase != QTEPhase.FailureResult)
        {
            return false;
        }

        damageCommitted = true;
        return true;
    }

    private IEnumerator AlignAndEnter(int sessionId)
    {
        ChangePhase(QTEPhase.Aligning);
        Transform enemyRoot = participant.Root;
        Vector3 enemyStartPosition = enemyRoot.position;
        Quaternion enemyStartRotation = enemyRoot.rotation;
        Vector3 playerStartPosition = transform.position;
        Quaternion playerStartRotation = transform.rotation;
        Vector3 enemyToPlayer = transform.position - enemyRoot.position;
        enemyToPlayer.y = 0f;
        if (enemyToPlayer.sqrMagnitude <= 0.0001f)
        {
            Cancel(sessionId, QTECancelReason.AlignmentFailed);
            yield break;
        }

        enemyToPlayer.Normalize();
        bool sameFacing = activeKind == QTEKind.RearBiteNeck || activeKind == QTEKind.KnifeAssassination;
        Vector3 facing;
        if (sameFacing)
        {
            // 分支选出的从敌人指向玩家的方向向量。
            global::UnityEngine.Vector3 selectedValue7;
            if (activeKind == QTEKind.KnifeAssassination)
            {
                selectedValue7 = -enemyToPlayer;
            }
            else
            {
                selectedValue7 = enemyToPlayer;
            }

            facing = (selectedValue7);
        }
        else
        {
            facing = enemyToPlayer;
        }

        global::UnityEngine.Vector3 selectedValue9;
        if (activeKind == QTEKind.KnifeAssassination)
        {
            selectedValue9 = facing;
        }
        else
        {
            selectedValue9 = enemyToPlayer;
        }

        Quaternion enemyTargetRotation = Quaternion.LookRotation(selectedValue9, Vector3.up);
        global::UnityEngine.Vector3 selectedValue10;
        if (sameFacing)
        {
            selectedValue10 = facing;
        }
        else
        {
            selectedValue10 = -enemyToPlayer;
        }

        Quaternion playerTargetRotation = Quaternion.LookRotation(selectedValue10, Vector3.up);
        float pairingDistance;
        if (activeVariant != null && activeVariant.pairingDistance > 0f)
        {
            pairingDistance = activeVariant.pairingDistance;
        }
        else
        {
            pairingDistance = config.pairingDistance;
        }

        Vector3 playerTargetPosition;
        if (activeKind == QTEKind.KnifeAssassination)
        {
            playerTargetPosition = enemyStartPosition - facing * pairingDistance;
        }
        else
        {
            playerTargetPosition = enemyStartPosition + enemyToPlayer * pairingDistance;
        }

        playerTargetPosition.y = enemyStartPosition.y;
        if (IsPairingSpaceBlocked(playerTargetPosition, participant))
        {
            Cancel(sessionId, QTECancelReason.SpaceBlocked);
            yield break;
        }

        float elapsed = 0f;
        while (elapsed < config.alignmentDuration)
        {
            if (sessionId != activeSessionId)
            {
                yield break;
            }

            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / config.alignmentDuration);
            float smooth = t * t * (3f - 2f * t);
            SetPlayerWorldPose(Vector3.Lerp(playerStartPosition, playerTargetPosition, smooth), Quaternion.Slerp(playerStartRotation, playerTargetRotation, smooth));
            SetParticipantWorldPose(enemyRoot, enemyStartPosition, Quaternion.Slerp(enemyStartRotation, enemyTargetRotation, smooth));
            yield return null;
        }

        SetPlayerWorldPose(playerTargetPosition, playerTargetRotation);
        SetParticipantWorldPose(enemyRoot, enemyStartPosition, enemyTargetRotation);
        if (sessionId != activeSessionId)
        {
            yield break;
        }

        if (!animationCoordinator.RequestQTE(sessionId) || !participant.BeginAction(sessionId, EnemyQTEAction.Enter))
        {
            Cancel(sessionId, QTECancelReason.AnimationInterrupted);
            yield break;
        }

        activeRoutine = null;
        ResetPairFlags();
        expectedPlayerAction = FullBodyActionType.QTEEnter;
        expectedEnemyAction = EnemyQTEAction.Enter;
        ChangePhase(QTEPhase.Entering);
    }

    private void HandlePlayerActionCompleted(AnimationActionTransaction transaction)
    {
        if (!IsActive || transaction.qteSessionId != activeSessionId)
        {
            return;
        }

        if (!MatchesCurrentPlayerAction(transaction.fullBodyActionType))
        {
            return;
        }

        playerActionCompleted = true;
        TryAdvanceAfterPairCompletion();
    }

    private void HandleParticipantActionCompleted(int sessionId, EnemyQTEAction action, int sequence)
    {
        if (sessionId != activeSessionId || !MatchesCurrentEnemyAction(action))
        {
            return;
        }

        enemyActionCompleted = true;
        if (activeKind == QTEKind.KnifeAssassination && action == EnemyQTEAction.Success)
        {
            CommitAssassination(sessionId);
        }

        if (pendingResult == QTEResult.Success)
        {
            if (playerReleased && !enemyEndRequested)
            {
                RequestEnemyEnd();
            }

            return;
        }

        TryAdvanceAfterPairCompletion();
    }

    private void TryAdvanceAfterPairCompletion()
    {
        if (!playerActionCompleted || !enemyActionCompleted || cleanupRunning)
        {
            return;
        }

        if (pendingResult == QTEResult.Success)
        {
            if (IsSingleShotAssassination())
            {
                TryFinishSingleShotAssassination();
            }

            return;
        }

        int sessionId = activeSessionId;
        if (phase == QTEPhase.Entering && expectedPlayerAction == FullBodyActionType.QTEEnter)
        {
            if (IsSingleShotAssassination())
            {
                BeginSingleShotAssassinationResult();
                return;
            }

            ResetPairFlags();
            if (activeVariant != null && activeVariant.singleShot)
            {
                BeginResult(!activeVariant.automaticFailure);
                return;
            }

            bool playerAdvanced = animationCoordinator.AdvanceQTEPhase(sessionId, FullBodyActionType.QTEHold);
            bool enemyAdvanced = participant.BeginAction(sessionId, EnemyQTEAction.Hold);
            if (!playerAdvanced || !enemyAdvanced)
            {
                Cancel(sessionId, QTECancelReason.AnimationInterrupted);
                return;
            }

            expectedPlayerAction = FullBodyActionType.QTEHold;
            expectedEnemyAction = EnemyQTEAction.Hold;
            return;
        }

        if (phase == QTEPhase.Entering && expectedPlayerAction == FullBodyActionType.QTEHold)
        {
            ResetPairFlags();
            ChangePhase(QTEPhase.WaitingForInput);
            if (activeVariant != null && (activeVariant.automaticSuccess || activeVariant.automaticFailure))
            {
                BeginResult(!activeVariant.automaticFailure);
            }

            return;
        }

        if (phase == QTEPhase.SuccessResult || phase == QTEPhase.FailureResult)
        {
            FinishResultMotion();
            if (phase == QTEPhase.FailureResult && !damageCommitted)
            {
                Debug.LogWarning("[里昂快速反应事件] 咬颈动画未发送接触标记，使用结果完成兜底提交一次伤害。");
                CommitBiteDamage(sessionId);
                if (sessionId != activeSessionId)
                {
                    return;
                }
            }

            ResetPairFlags();
            ChangePhase(QTEPhase.Exiting);
            bool playerEnding = animationCoordinator.CompleteQTE(sessionId);
            bool enemyEnding = participant.EndAction(sessionId);
            if (!playerEnding)
            {
                Debug.LogWarning($"[里昂快速反应事件] 会话 {sessionId} 玩家失败退出请求未被动画事务接受，立即执行玩家释放兜底。");
                playerExited = true;
                ReleasePlayer(sessionId);
            }

            if (!enemyEnding)
            {
                Debug.LogWarning($"[里昂快速反应事件] 会话 {sessionId} 敌人失败退出请求未被动画事务接受，交由统一释放兜底收尾。");
                enemyExited = true;
            }

            TryFinishAfterPairExit();
        }
    }

    private void HandlePlayerActionExited(AnimationActionTransaction transaction)
    {
        if (transaction.qteSessionId != activeSessionId)
        {
            return;
        }

        if (pendingResult == QTEResult.Success && plannedRecoveryExit)
        {
            if (!playerReleased)
            {
                ReleasePlayer(activeSessionId);
            }

            if (IsCommittedAssassinationSuccess())
            {
                HandleEnemySuccessExit(activeSessionId);
                return;
            }

            if (enemyActionCompleted && !enemyEndRequested)
            {
                RequestEnemyEnd();
            }

            return;
        }

        if (phase != QTEPhase.Exiting)
        {
            return;
        }

        playerExited = true;
        TryFinishAfterPairExit();
    }

    private bool IsCommittedAssassinationSuccess()
    {
        return (activeKind == QTEKind.KnifeAssassination || activeKind == QTEKind.GroundFinisher) && pendingResult == QTEResult.Success && assassinationCommitted;
    }

    private void HandleParticipantActionExited(int sessionId, EnemyQTEAction action, int sequence, bool wasCompleted)
    {
        if (sessionId != activeSessionId)
        {
            return;
        }

        if (action != EnemyQTEAction.Success && action != EnemyQTEAction.Failure)
        {
            return;
        }

        if (pendingResult == QTEResult.Success)
        {
            if (activeKind == QTEKind.KnifeAssassination && !playerReleased)
            {
                return;
            }

            HandleEnemySuccessExit(sessionId);
            return;
        }

        if (phase != QTEPhase.Exiting)
        {
            return;
        }

        enemyExited = true;
        TryFinishAfterPairExit();
    }

    private void TryFinishAfterPairExit()
    {
        if (!playerExited || !enemyExited || cleanupRunning)
        {
            return;
        }

        cleanupRunning = true;
        groundFinisherPlans.Clear();
        activeRoutine = StartCoroutine(SeparateAndFinish(activeSessionId));
    }

    private IEnumerator SeparateAndFinish(int sessionId)
    {
        Transform enemyRoot = participant.Root;
        Vector3 direction = transform.position - enemyRoot.position;
        direction.y = 0f;
        if (direction.sqrMagnitude <= 0.0001f)
        {
            direction = -enemyRoot.forward;
        }

        direction.Normalize();
        Vector3 playerStart = transform.position;
        Vector3 enemyStart = enemyRoot.position;
        float playerDistance = GetSafeSeparationDistance(playerStart, direction, config.playerSeparationDistance, participant);
        float enemyDistance = GetSafeSeparationDistance(enemyStart, -direction, config.enemySeparationDistance, participant);
        Vector3 playerTarget = playerStart + direction * playerDistance;
        Vector3 enemyTarget = enemyStart - direction * enemyDistance;
        float elapsed = 0f;
        while (elapsed < config.separationDuration)
        {
            if (sessionId != activeSessionId)
            {
                yield break;
            }

            elapsed += Time.deltaTime;
            // 配对结束后双方分离阶段的归一化进度。
            float t = Mathf.Clamp01(elapsed / config.separationDuration);
            float smooth = t * t * (3f - 2f * t);
            SetPlayerWorldPosition(Vector3.Lerp(playerStart, playerTarget, smooth));
            SetParticipantWorldPosition(enemyRoot, Vector3.Lerp(enemyStart, enemyTarget, smooth));
            yield return null;
        }

        SetPlayerWorldPosition(playerTarget);
        SetParticipantWorldPosition(enemyRoot, enemyTarget);
        activeRoutine = null;
        QTEResult result = pendingResult;
        ChangePhase(QTEPhase.Completed);
        FinishCleanup(result, QTECancelReason.None);
    }

    private void DecideResult(bool success)
    {
        if (phase != QTEPhase.WaitingForInput || cleanupRunning)
        {
            return;
        }

        BeginResult(success);
    }

    private void BeginResult(bool success)
    {
        if (cleanupRunning || participant == null || (phase != QTEPhase.WaitingForInput && phase != QTEPhase.Entering))
        {
            return;
        }

        if (success)
        {
            pendingResult = QTEResult.Success;
        }
        else
        {
            pendingResult = QTEResult.Failure;
        }

        StopQTEStruggleLoop();
        ResetPairFlags();
        if (success)
        {
            ChangePhase(QTEPhase.SuccessResult);
            BeginResultMotion(true);
            expectedPlayerAction = FullBodyActionType.QTESuccess;
            expectedEnemyAction = EnemyQTEAction.Success;
            bool playerAdvanced = animationCoordinator.AdvanceQTEPhase(activeSessionId, FullBodyActionType.QTESuccess);
            bool enemyAdvanced = participant.BeginAction(activeSessionId, EnemyQTEAction.Success);
            if (!playerAdvanced || !enemyAdvanced)
            {
                Cancel(activeSessionId, QTECancelReason.AnimationInterrupted);
            }

            if (activeKind == QTEKind.KnifeAssassination && enemyActionCompleted && !assassinationCommitted)
            {
                CommitAssassination(activeSessionId);
            }
        }
        else
        {
            ChangePhase(QTEPhase.FailureResult);
            BeginResultMotion(false);
            expectedPlayerAction = FullBodyActionType.QTEFail;
            expectedEnemyAction = EnemyQTEAction.Failure;
            bool playerAdvanced = animationCoordinator.AdvanceQTEPhase(activeSessionId, FullBodyActionType.QTEFail);
            bool enemyAdvanced = participant.BeginAction(activeSessionId, EnemyQTEAction.Failure);
            if (!playerAdvanced || !enemyAdvanced)
            {
                Cancel(activeSessionId, QTECancelReason.AnimationInterrupted);
            }
        }
    }

    private void BeginResultMotion(bool success)
    {
        if (participant == null || participant.Root == null || config == null)
        {
            resultMotionActive = false;
            return;
        }

        Transform enemyRoot = participant.Root;
        Vector3 awayFromEnemy = transform.position - enemyRoot.position;
        awayFromEnemy.y = 0f;
        if (awayFromEnemy.sqrMagnitude <= 0.0001f)
        {
            awayFromEnemy = -enemyRoot.forward;
        }

        awayFromEnemy.Normalize();
        resultPlayerStart = transform.position;
        resultEnemyStart = enemyRoot.position;
        if (success)
        {
            float playerDistance = GetSafeSeparationDistance(resultPlayerStart, awayFromEnemy, config.successPlayerMotionDistance, participant);
            float enemyDistance = GetSafeSeparationDistance(resultEnemyStart, -awayFromEnemy, config.successEnemyMotionDistance, participant);
            resultPlayerTarget = resultPlayerStart + awayFromEnemy * playerDistance;
            resultEnemyTarget = resultEnemyStart - awayFromEnemy * enemyDistance;
        }
        else
        {
            float playerDistance = GetSafeSeparationDistance(resultPlayerStart, awayFromEnemy, config.failurePairMotionDistance, participant);
            float enemyDistance = GetSafeSeparationDistance(resultEnemyStart, awayFromEnemy, config.failurePairMotionDistance, participant);
            float pairDistance = Mathf.Min(playerDistance, enemyDistance);
            resultPlayerTarget = resultPlayerStart + awayFromEnemy * pairDistance;
            resultEnemyTarget = resultEnemyStart + awayFromEnemy * pairDistance;
        }

        resultMotionActive = true;
    }

    private void ApplyResultMotion()
    {
        if (!resultMotionActive || participant == null || participant.Root == null || playerAnimator == null || config == null)
        {
            return;
        }

        bool isSuccess = pendingResult == QTEResult.Success;
        int expectedHash;
        if (isSuccess)
        {
            expectedHash = HashQTESuccessState;
        }
        else
        {
            expectedHash = HashQTEFailState;
        }

        AnimatorStateInfo playerStateInfo = playerAnimator.GetCurrentAnimatorStateInfo(AnimatorLayerID.FullBodyAction);
        if (playerStateInfo.shortNameHash != expectedHash && playerAnimator.IsInTransition(AnimatorLayerID.FullBodyAction))
        {
            playerStateInfo = playerAnimator.GetNextAnimatorStateInfo(AnimatorLayerID.FullBodyAction);
        }

        if (playerStateInfo.shortNameHash != expectedHash)
        {
            return;
        }

        if (!playerReleased)
        {
            float playerProgress;
            if (isSuccess)
            {
                playerProgress = Mathf.Clamp01(playerStateInfo.normalizedTime / ResolveSuccessPlayerReleaseNormalizedTime());
            }
            else
            {
                playerProgress = Mathf.Clamp01(playerStateInfo.normalizedTime);
            }

            float playerCurved;
            if (config.resultMotionCurve != null)
            {
                playerCurved = Mathf.Clamp01(config.resultMotionCurve.Evaluate(playerProgress));
            }
            else
            {
                playerCurved = playerProgress * playerProgress * (3f - 2f * playerProgress);
            }

            SetPlayerWorldPosition(Vector3.Lerp(resultPlayerStart, resultPlayerTarget, playerCurved));
        }

        Animator enemyAnimator = participant.Animator;
        if (enemyAnimator != null)
        {
            int enemyQteLayer = enemyAnimator.GetLayerIndex("QTE Override");
            if (enemyQteLayer >= 0)
            {
                AnimatorStateInfo enemyStateInfo = enemyAnimator.GetCurrentAnimatorStateInfo(enemyQteLayer);
                float enemyProgress = Mathf.Clamp01(enemyStateInfo.normalizedTime);
                float enemyCurved;
                if (config.resultMotionCurve != null)
                {
                    enemyCurved = Mathf.Clamp01(config.resultMotionCurve.Evaluate(enemyProgress));
                }
                else
                {
                    enemyCurved = enemyProgress * enemyProgress * (3f - 2f * enemyProgress);
                }

                SetParticipantWorldPosition(participant.Root, Vector3.Lerp(resultEnemyStart, resultEnemyTarget, enemyCurved));
            }
        }
    }

    private void FinishResultMotion()
    {
        if (!resultMotionActive)
        {
            return;
        }

        if (!playerReleased)
        {
            SetPlayerWorldPosition(resultPlayerTarget);
        }

        if (participant != null && participant.Root != null)
        {
            SetParticipantWorldPosition(participant.Root, resultEnemyTarget);
        }

        resultMotionActive = false;
    }

    private void SetPlayerWorldPosition(Vector3 position)
    {
        global::LeonActionMotionDriver receiverValue17 = playerMotion;
        bool? optionalValue18;
        if (!global::System.Object.ReferenceEquals(receiverValue17, null))
        {
            optionalValue18 = receiverValue17.CommitPairedActionPose(activeSessionId, position, transform.rotation, false);
        }
        else
        {
            optionalValue18 = default;
        }
    }

    private void SetParticipantWorldPosition(Transform participantRoot, Vector3 position)
    {
        if (participant == null || participant.Root != participantRoot)
        {
            return;
        }

        participant.CommitPairedActionPose(activeSessionId, position, participantRoot.rotation);
    }

    private void SetPlayerWorldPose(Vector3 position, Quaternion rotation)
    {
        global::LeonActionMotionDriver receiverValue19 = playerMotion;
        bool? optionalValue20;
        if (!global::System.Object.ReferenceEquals(receiverValue19, null))
        {
            optionalValue20 = receiverValue19.CommitPairedActionPose(activeSessionId, position, rotation, true);
        }
        else
        {
            optionalValue20 = default;
        }
    }

    private void SetParticipantWorldPose(Transform participantRoot, Vector3 position, Quaternion rotation)
    {
        if (participant == null || participant.Root != participantRoot)
        {
            return;
        }

        participant.CommitPairedActionPose(activeSessionId, position, rotation);
    }

    private void HandleBiteContact(int sessionId)
    {
        if (sessionId != activeSessionId || phase != QTEPhase.FailureResult)
        {
            return;
        }

        if (activeKind == QTEKind.ChainsawExecution)
        {
            ReportChainsawDiscreteContact(sessionId, 0);
            return;
        }

        global::System.Action<int> receiverValue21 = OnQTEBiteContact;
        if (!global::System.Object.ReferenceEquals(receiverValue21, null))
        {
            receiverValue21.Invoke(sessionId);
        }

        CommitBiteDamage(sessionId);
    }

    private void HandleAssassinationContact(int sessionId)
    {
        if (sessionId != activeSessionId || activeKind != QTEKind.KnifeAssassination)
        {
            return;
        }

        global::System.Action<int> receiverValue22 = OnQTEAssassinationContact;
        if (!global::System.Object.ReferenceEquals(receiverValue22, null))
        {
            receiverValue22.Invoke(sessionId);
        }

        if (IsSingleShotAssassination() && pendingResult == QTEResult.None && phase == QTEPhase.Entering)
        {
            pendingResult = QTEResult.Success;
            StopQTEStruggleLoop();
            ChangePhase(QTEPhase.SuccessResult);
        }

        if (pendingResult != QTEResult.Success)
        {
            return;
        }

        CommitAssassination(sessionId);
    }

    private float ResolveFailureDamage()
    {
        float damage;
        if (activeVariant != null && activeVariant.failureDamage > 0f)
        {
            damage = activeVariant.failureDamage;
        }
        else
        {
            damage = config.biteDamage;
        }

        if ((activeKind == QTEKind.ChainsawExecution || activeKind == QTEKind.PlagaSwallow) && nativePair != null)
        {
            // 电锯接触标记提交终局伤害，生命上限变化也不能跳过死亡。
            damage = Mathf.Max(damage, controller.currentHealth);
        }
        return damage;
    }

    private void CommitBiteDamage(int sessionId)
    {
        if (activeKind == QTEKind.RearGrab)
        {
            return;
        }
        if (controller == null || config == null)
        {
            return;
        }

        Vector3 hitPoint = ResolveFailureBiteHitPoint();
        Vector3 hitNormal = ResolveFailureBiteHitNormal(hitPoint);
        float damage = ResolveFailureDamage();
        bool playBlood = nativePair == null || !nativePair.ContactVfxPlayed;
        controller.TryApplyQTEFailureDamage(sessionId, damage, hitPoint, hitNormal, playBlood);
    }

    private Vector3 ResolveFailureBiteHitPoint()
    {
        if (activeKind == QTEKind.LegBite)
        {
            return ResolveLegBiteHitPoint();
        }

        if (activeKind == QTEKind.FrontGrab || activeKind == QTEKind.RearBiteNeck || activeKind == QTEKind.ChainsawExecution)
        {
            return ResolveNeckBiteHitPoint();
        }

        return transform.position + Vector3.up * 1.2f;
    }

    private Vector3 ResolveLegBiteHitPoint()
    {
        Transform leftLowerLeg = GetPlayerBone(HumanBodyBones.LeftLowerLeg);
        Transform rightLowerLeg = GetPlayerBone(HumanBodyBones.RightLowerLeg);
        Transform leftFoot = GetPlayerBone(HumanBodyBones.LeftFoot);
        Transform rightFoot = GetPlayerBone(HumanBodyBones.RightFoot);
        Vector3 enemyPosition;
        if (participant != null && participant.Root != null)
        {
            enemyPosition = participant.Root.position;
        }
        else
        {
            enemyPosition = transform.position + transform.forward;
        }

        bool useLeft = IsLeftLegCloserToEnemy(enemyPosition, leftLowerLeg, rightLowerLeg, leftFoot, rightFoot);
        Transform lowerLeg;
        if (useLeft)
        {
            lowerLeg = leftLowerLeg;
        }
        else
        {
            lowerLeg = rightLowerLeg;
        }

        Transform foot;
        if (useLeft)
        {
            foot = leftFoot;
        }
        else
        {
            foot = rightFoot;
        }

        if (lowerLeg != null && foot != null)
        {
            return Vector3.Lerp(lowerLeg.position, foot.position, 0.55f);
        }

        if (lowerLeg != null)
        {
            return lowerLeg.position;
        }

        if (foot != null)
        {
            return foot.position + Vector3.up * 0.12f;
        }

        float side;
        if (useLeft)
        {
            side = -1f;
        }
        else
        {
            side = 1f;
        }

        return transform.position + transform.right * legBiteBloodFallbackSideOffset * side + Vector3.up * legBiteBloodFallbackHeight;
    }

    private Vector3 ResolveNeckBiteHitPoint()
    {
        Transform neck = GetPlayerBone(HumanBodyBones.Neck);
        Transform head = GetPlayerBone(HumanBodyBones.Head);
        Transform upperChest = GetPlayerBone(HumanBodyBones.UpperChest);
        if (upperChest == null)
        {
            upperChest = GetPlayerBone(HumanBodyBones.Chest);
        }

        Vector3 point;
        if (neck != null)
        {
            point = neck.position;
        }
        else if (head != null && upperChest != null)
        {
            point = Vector3.Lerp(upperChest.position, head.position, 0.62f);
        }
        else if (head != null)
        {
            point = head.position + Vector3.down * 0.18f;
        }
        else if (upperChest != null)
        {
            point = upperChest.position + Vector3.up * 0.18f;
        }
        else
        {
            point = transform.position + Vector3.up * 1.45f;
        }

        if (participant != null && participant.Root != null)
        {
            Vector3 toEnemy = participant.Root.position - point;
            if (toEnemy.sqrMagnitude > 0.0001f)
            {
                point += toEnemy.normalized * neckBiteBloodForwardOffset;
            }
        }

        return point;
    }

    private Vector3 ResolveFailureBiteHitNormal(Vector3 hitPoint)
    {
        if (participant == null || participant.Root == null)
        {
            return transform.forward;
        }

        Vector3 normal = hitPoint - participant.Root.position;
        if (normal.sqrMagnitude <= 0.0001f)
        {
            return transform.forward;
        }

        return normal.normalized;
    }

    private Transform GetPlayerBone(HumanBodyBones bone)
    {
        return AnimatorBoneBindings.Resolve(playerAnimator, bone);
    }

    private bool IsLeftLegCloserToEnemy(Vector3 enemyPosition, Transform leftLowerLeg, Transform rightLowerLeg, Transform leftFoot, Transform rightFoot)
    {
        Vector3 leftPoint;
        if (leftLowerLeg != null)
        {
            leftPoint = leftLowerLeg.position;
        }
        else
        {
            if (leftFoot != null)
            {
                leftPoint = leftFoot.position;
            }
            else
            {
                leftPoint = transform.position - transform.right * legBiteBloodFallbackSideOffset;
            }
        }

        Vector3 rightPoint;
        if (rightLowerLeg != null)
        {
            rightPoint = rightLowerLeg.position;
        }
        else
        {
            if (rightFoot != null)
            {
                rightPoint = rightFoot.position;
            }
            else
            {
                rightPoint = transform.position + transform.right * legBiteBloodFallbackSideOffset;
            }
        }

        return (enemyPosition - leftPoint).sqrMagnitude <= (enemyPosition - rightPoint).sqrMagnitude;
    }

    private GridItem pairedKnife;

    private void CommitAssassination(int sessionId)
    {
        if (assassinationCommitted || sessionId != activeSessionId || participant == null || participant.Root == null)
        {
            return;
        }

        VillagerController villager = participant.Root.GetComponent<VillagerController>();
        if (villager == null || villager.IsDead)
        {
            return;
        }

        assassinationCommitted = true;
        assassinationCommittedTime = Time.time;
        enemyActionCompleted = true;
        CombatEventDispatcher.PublishEnemyDamageContext(villager, 3, 3);
        if (!participant.CommitAssassinationResult(sessionId, ResolveAssassinationDamage(villager)))
        {
            return;
        }

        if (villager.missionEnemyType == MissionEnemyType.Sawman)
        {
            if (villager.perceptionModule != null)
            {
                villager.perceptionModule.MarkPersonallyDetectedPlayer();
                villager.perceptionModule.BecomeFullyAwareOfPlayer(true);
            }

            if (participant.IsAlive && nativePair != null)
            {
                nativePair.SurvivorReleaseFrame = SawAssassinationSurvivorReleaseFrame;
                nativePair.SurvivorPlayerExitFrame = SawAssassinationSurvivorPlayerExitFrame;
                nativePair.HoldEnemyResultPose = false;
            }
        }

        if (TryGetComponent<KnifeCombatModule>(out var knife))
        {
            knife.TryCommitFinisherCost(pairedKnife);
            if (nativePair != null && knife.TryReadBladeContact(out var bladeContact))
            {
                ChapterOneEffects.TryPlay(ChapterOneEffect.Assassination, bladeContact, -transform.forward);
                PlayKnifePairContactAudio(bladeContact);
            }
        }
    }

    private void HandlePlayerActionInterrupted(AnimationActionTransaction transaction)
    {
        if (transaction.qteSessionId == activeSessionId && IsActive && phase != QTEPhase.Cancelled)
        {
            Cancel(activeSessionId, QTECancelReason.AnimationInterrupted);
        }
    }

    private void HandleParticipantInvalidated(int sessionId, QTECancelReason reason)
    {
        bool ignoreEnemyDied = activeKind == QTEKind.KnifeAssassination
            || activeKind == QTEKind.GroundFinisher
            || committingFrontGrabKnife
            || (activeKind == QTEKind.FrontGrab && playingFrontGrabStab);
        if (sessionId == activeSessionId && ignoreEnemyDied && pendingResult == QTEResult.Success && reason == QTECancelReason.EnemyDied)
        {
            enemyActionCompleted = true;
            return;
        }

        if (sessionId == activeSessionId)
        {
            Cancel(sessionId, reason);
        }
    }

    private void HandlePlayerDeath()
    {
        if (IsActive)
        {
            Cancel(activeSessionId, QTECancelReason.PlayerDied);
        }
    }

    private void HandleSceneUnloaded(Scene scene)
    {
        if (IsActive)
        {
            Cancel(activeSessionId, QTECancelReason.SceneUnloaded);
        }
    }

    private void CacheAndLockPlayer()
    {
        playerLockCached = playerMotion != null && playerMotion.RequestPairedActionMotion(activeSessionId);
    }

    private void RestorePlayerLock()
    {
        if (!playerLockCached)
        {
            return;
        }

        global::LeonActionMotionDriver receiverValue33 = playerMotion;
        if (!global::System.Object.ReferenceEquals(receiverValue33, null))
        {
            receiverValue33.ReleasePairedActionMotion(activeSessionId);
        }

        playerLockCached = false;
    }

    private void IgnorePairCollisions(IEnemyQTEParticipant targetParticipant)
    {
        collisionPairs.Clear();
        if (playerColliders == null || targetParticipant.Colliders == null)
        {
            return;
        }

        foreach (var playerCollider in playerColliders)
        {
            if (playerCollider == null)
            {
                continue;
            }

            foreach (var enemyCollider in targetParticipant.Colliders)
            {
                if (enemyCollider == null || playerCollider == enemyCollider)
                {
                    continue;
                }

                bool wasIgnored = Physics.GetIgnoreCollision(playerCollider, enemyCollider);
                collisionPairs.Add(new CollisionPair { first = playerCollider, second = enemyCollider, wasIgnored = wasIgnored });
                if (!wasIgnored)
                {
                    Physics.IgnoreCollision(playerCollider, enemyCollider, true);
                }
            }
        }
    }

    private void RestorePairCollisions()
    {
        foreach (var pair in collisionPairs)
        {
            if (pair.first != null && pair.second != null && !pair.wasIgnored)
            {
                Physics.IgnoreCollision(pair.first, pair.second, false);
            }
        }

        collisionPairs.Clear();
    }

    /// <summary>校验背刺（潜行暗杀或站立硬直背刺）的空间距离、背后/后斜侧扇区及防微转滞回扩展区。</summary>
    internal static bool EvaluateAssassinationGeometry(Vector3 enemyPosition, Vector3 enemyForward,
        Vector3 playerPosition, Vector3 playerForward, float baseMaxDistance, float maxHeightDifference,
        float baseRearAngle, float maxPlayerFacingAngle, bool hasTurnLatch, float graceAngleBonus,
        float graceDistanceBonus, out bool matchedBaseZone)
    {
        matchedBaseZone = false;
        Vector3 enemyToPlayer = playerPosition - enemyPosition;
        float height = Mathf.Abs(enemyToPlayer.y);
        enemyToPlayer.y = 0f;
        float distance = enemyToPlayer.magnitude;
        if (distance <= 0.001f || height > maxHeightDifference)
        {
            return false;
        }

        Vector3 direction = enemyToPlayer / distance;
        Vector3 flatEnemyForward = Vector3.ProjectOnPlane(enemyForward, Vector3.up);
        if (flatEnemyForward.sqrMagnitude <= 0.0001f)
        {
            flatEnemyForward = -direction;
        }
        else
        {
            flatEnemyForward.Normalize();
        }

        Vector3 flatPlayerForward = Vector3.ProjectOnPlane(playerForward, Vector3.up);
        if (flatPlayerForward.sqrMagnitude <= 0.0001f)
        {
            flatPlayerForward = -direction;
        }
        else
        {
            flatPlayerForward.Normalize();
        }

        float enemyBackAngle = Vector3.Angle(flatEnemyForward, -direction);
        float playerAngle = Vector3.Angle(flatPlayerForward, -direction);
        if (distance <= baseMaxDistance && enemyBackAngle <= baseRearAngle && playerAngle <= maxPlayerFacingAngle)
        {
            matchedBaseZone = true;
            return true;
        }

        float enemyFrontFacingAngle = 180f - enemyBackAngle;
        if (hasTurnLatch && enemyFrontFacingAngle >= 65f)
        {
            float extendedDistance = baseMaxDistance + Mathf.Max(0f, graceDistanceBonus);
            float extendedRearAngle = Mathf.Min(130f, baseRearAngle + Mathf.Max(0f, graceAngleBonus));
            float extendedPlayerFacingAngle = Mathf.Min(145f, maxPlayerFacingAngle + 15f);
            if (distance <= extendedDistance && enemyBackAngle <= extendedRearAngle && playerAngle <= extendedPlayerFacingAngle)
            {
                return true;
            }
        }

        return false;
    }

    private void ClearAssassinationLatch(IEnemyQTEParticipant targetParticipant = null)
    {
        if (targetParticipant == null || ReferenceEquals(assassinationLatchTarget, targetParticipant))
        {
            assassinationLatchTarget = null;
            assassinationLatchExpiresAt = 0f;
            assassinationLatchIsStagger = false;
        }
    }

    private bool ValidatePairing(IEnemyQTEParticipant targetParticipant, QTEKind kind, out QTECancelReason reason)
    {
        Vector3 enemyToPlayer = transform.position - targetParticipant.Root.position;
        float height = Mathf.Abs(enemyToPlayer.y);
        enemyToPlayer.y = 0f;
        float distance = enemyToPlayer.magnitude;
        if (kind == QTEKind.PlagaSwallow)
        {
            reason = QTECancelReason.SpaceBlocked;
            if (height > config.maximumHeightDifference || distance <= 0.01f || distance > 2.7f
                || Vector3.Angle(targetParticipant.Root.forward, enemyToPlayer) > config.maximumEnemyFacingAngle
                || targetParticipant is not VillagerQTEParticipant jawTarget
                || !TryPrepareJawStage(jawTarget, false, out _) || !TryPrepareJawStage(jawTarget, true, out _))
            {
                return false;
            }
            reason = QTECancelReason.None;
            return true;
        }
        bool isStaggerBackstab = false;
        bool hasAssassinationTurnLatch = false;
        if (kind == QTEKind.KnifeAssassination)
        {
            VillagerQTEParticipant assassinationVillager = targetParticipant as VillagerQTEParticipant;
            if (assassinationVillager != null && assassinationVillager.controller != null)
            {
                isStaggerBackstab = assassinationVillager.controller.CanBeStaggerBackstabbedBy(controller);
            }

            if (ReferenceEquals(assassinationLatchTarget, targetParticipant) && Time.time <= assassinationLatchExpiresAt)
            {
                hasAssassinationTurnLatch = true;
            }
        }

        float maximumDistance;
        if (kind == QTEKind.GroundFinisher)
        {
            maximumDistance = config.groundFinisherDistance;
            if (targetParticipant is VillagerQTEParticipant sawTarget && sawTarget.controller != null
                && sawTarget.controller.missionEnemyType == MissionEnemyType.Sawman)
            {
                maximumDistance = Mathf.Max(maximumDistance, 2.25f);
            }
        }
        else if (kind == QTEKind.KnifeAssassination)
        {
            maximumDistance = config.assassinationStartDistance;
            if (hasAssassinationTurnLatch)
            {
                maximumDistance += Mathf.Max(0f, config.assassinationTurnGraceDistanceBonus);
            }
        }
        else
        {
            maximumDistance = config.maximumStartDistance;
        }

        if (distance <= 0.001f || distance > maximumDistance)
        {
            if (kind == QTEKind.KnifeAssassination)
            {
                ClearAssassinationLatch(targetParticipant);
            }
            reason = QTECancelReason.DistanceInvalid;
            return false;
        }

        if (height > config.maximumHeightDifference)
        {
            if (kind == QTEKind.KnifeAssassination)
            {
                ClearAssassinationLatch(targetParticipant);
            }
            reason = QTECancelReason.HeightInvalid;
            return false;
        }

        Vector3 direction = enemyToPlayer / distance;
        float enemyAngle = Vector3.Angle(targetParticipant.Root.forward, direction);
        float playerAngle = Vector3.Angle(transform.forward, -direction);
        if (kind == QTEKind.RearBiteNeck && controller != null && controller.IsCrouching)
        {
            reason = QTECancelReason.PlayerUnavailable;
            return false;
        }
        bool confirmedContact = targetParticipant is VillagerQTEParticipant contactTarget && contactTarget.HasConfirmedGrabContact(controller, kind);
        if (confirmedContact)
        {
            reason = QTECancelReason.None;
            return true;
        }
        if (kind == QTEKind.ChainsawExecution && ReferenceEquals(chainsawContactTarget, targetParticipant))
        {
            // 仅真实刀链接触入口可绕过面向限制，距离与楼层检查仍已通过。
            reason = QTECancelReason.None;
            return true;
        }
        if (kind == QTEKind.RearBiteNeck)
        {
            playerAngle = Vector3.Angle(transform.forward, direction);
            float rearMaxPlayerAngle = Mathf.Min(config.maximumPlayerFacingAngle, 65f);
            if (enemyAngle > config.maximumEnemyFacingAngle || playerAngle > rearMaxPlayerAngle)
            {
                reason = QTECancelReason.FacingInvalid;
                return false;
            }
        }
        else if (kind == QTEKind.KnifeAssassination)
        {
            float baseRearAngle;
            if (isStaggerBackstab)
            {
                baseRearAngle = config.staggerBackstabRearAngle;
            }
            else
            {
                baseRearAngle = config.assassinationRearAngle;
            }

            bool matchedBaseZone;
            bool geometryValid = EvaluateAssassinationGeometry(targetParticipant.Root.position,
                targetParticipant.Root.forward, transform.position, transform.forward,
                config.assassinationStartDistance, config.maximumHeightDifference,
                baseRearAngle, config.assassinationPlayerFacingAngle,
                hasAssassinationTurnLatch, config.assassinationTurnGraceAngleBonus,
                config.assassinationTurnGraceDistanceBonus, out matchedBaseZone);
            if (!geometryValid)
            {
                ClearAssassinationLatch(targetParticipant);
                reason = QTECancelReason.FacingInvalid;
                return false;
            }

            if (matchedBaseZone && config.assassinationTurnGraceDuration > 0f)
            {
                assassinationLatchTarget = targetParticipant;
                assassinationLatchExpiresAt = Time.time + config.assassinationTurnGraceDuration;
                assassinationLatchIsStagger = isStaggerBackstab;
            }
        }
        else if (kind == QTEKind.GroundFinisher)
        {
            if (!config.useNativeGroundFinisher || combat == null || combat.knifeModule == null || !combat.knifeModule.HasGroundFinisherKnife)
            {
                reason = QTECancelReason.PlayerUnavailable;
                return false;
            }
            if (playerAngle > Mathf.Max(config.maximumPlayerFacingAngle, 100f))
            {
                reason = QTECancelReason.FacingInvalid;
                return false;
            }
            // 1020 是正面/侧前方跪姿配对，允许电锯人正面及侧前方 100 度范围内跑过去补刀。
            if (targetParticipant is VillagerQTEParticipant saw && saw.controller.missionEnemyType == MissionEnemyType.Sawman
                && enemyAngle > 100f)
            {
                reason = QTECancelReason.FacingInvalid;
                return false;
            }
            if (targetParticipant is not VillagerQTEParticipant target || !CanAlignGroundFinisher(target))
            {
                reason = QTECancelReason.SpaceBlocked;
                return false;
            }
        }
        else if (enemyAngle > config.maximumEnemyFacingAngle || playerAngle > config.maximumPlayerFacingAngle)
        {
            reason = QTECancelReason.FacingInvalid;
            return false;
        }

        reason = QTECancelReason.None;
        return true;
    }

    private Vector3 ResolvePairingClearanceBase(Vector3 position, IEnemyQTEParticipant targetParticipant)
    {
        // 配对根轨允许数厘米的上下起伏。净空胶囊按附近支撑面抬高，仍检查同一地形网格上的墙体。
        float maximumSupportHeight = position.y + .22f;
        Vector3 origin = position + Vector3.up * .45f;
        foreach (RaycastHit hit in Physics.RaycastAll(origin, Vector3.down, .7f, config.clearanceMask, QueryTriggerInteraction.Ignore))
        {
            if (ContainsCollider(playerColliders, hit.collider) || ContainsCollider(targetParticipant.Colliders, hit.collider)
                || hit.normal.y < .65f || hit.point.y > maximumSupportHeight)
            {
                continue;
            }
            position.y = Mathf.Max(position.y, hit.point.y);
        }
        return position;
    }

    private bool IsPairingSpaceBlocked(Vector3 playerTargetPosition, IEnemyQTEParticipant targetParticipant, bool ignoreOtherEnemies = false)
    {
        Vector3 clearanceBase = ResolvePairingClearanceBase(playerTargetPosition, targetParticipant);
        Vector3 bottom = clearanceBase + Vector3.up * (config.clearanceRadius + .08f);
        Vector3 top = clearanceBase + Vector3.up * 1.6f;
        Collider[] overlaps = Physics.OverlapCapsule(bottom, top, config.clearanceRadius, config.clearanceMask, QueryTriggerInteraction.Ignore);
        foreach (Collider hit in overlaps)
        {
            if (ContainsCollider(playerColliders, hit) || ContainsCollider(targetParticipant.Colliders, hit))
            {
                continue;
            }
            if (ignoreOtherEnemies && NavigationCollisionCache.Enemy(hit) != null)
            {
                continue;
            }
            return true;
        }
        return false;
    }

    private float GetSafeSeparationDistance(Vector3 origin, Vector3 direction, float desiredDistance, IEnemyQTEParticipant targetParticipant)
    {
        if (desiredDistance <= 0f)
        {
            return 0f;
        }

        RaycastHit[] hits = Physics.SphereCastAll(origin + Vector3.up * 0.9f, config.clearanceRadius, direction, desiredDistance, config.clearanceMask, QueryTriggerInteraction.Ignore);
        float safeDistance = desiredDistance;
        foreach (var hit in hits)
        {
            if (ContainsCollider(playerColliders, hit.collider) || ContainsCollider(targetParticipant.Colliders, hit.collider))
            {
                continue;
            }

            safeDistance = Mathf.Min(safeDistance, Mathf.Max(0f, hit.distance - 0.05f));
        }

        return safeDistance;
    }

    private float ResolveSuccessPlayerReleaseNormalizedTime()
    {
        if (config == null)
        {
            return 0.55f;
        }

        if (activeKind == QTEKind.KnifeAssassination)
        {
            return Mathf.Clamp(config.assassinationPlayerReleaseNormalizedTime, 0.5f, 1f);
        }

        return config.successPlayerRecoveryNormalizedTime;
    }

    private float ResolveAssassinationDamage(VillagerController villager)
    {
        if (config == null)
        {
            if (villager != null && villager.missionEnemyType == MissionEnemyType.Sawman)
            {
                return 85f;
            }
            else
            {
                return 9999f;
            }
        }

        if (villager != null && villager.missionEnemyType == MissionEnemyType.Sawman)
        {
            return config.sawmanAssassinationDamage;
        }

        return config.ganadoAssassinationDamage;
    }

    private void CheckPlayerRecoveryThreshold()
    {
        if (playerAnimator == null || config == null)
        {
            return;
        }

        AnimatorStateInfo stateInfo = playerAnimator.GetCurrentAnimatorStateInfo(AnimatorLayerID.FullBodyAction);
        if (stateInfo.shortNameHash != HashQTESuccessState && playerAnimator.IsInTransition(AnimatorLayerID.FullBodyAction))
        {
            stateInfo = playerAnimator.GetNextAnimatorStateInfo(AnimatorLayerID.FullBodyAction);
        }

        if (stateInfo.shortNameHash != HashQTESuccessState)
        {
            return;
        }

        if (stateInfo.normalizedTime >= ResolveSuccessPlayerReleaseNormalizedTime())
        {
            RequestPlayerRecoveryExit();
        }
    }

    private void CheckAssassinationCommitFallback()
    {
        if (activeKind != QTEKind.KnifeAssassination || pendingResult != QTEResult.Success || assassinationCommitted || phase != QTEPhase.SuccessResult)
        {
            return;
        }

        float fallbackDelay;
        if (config != null)
        {
            fallbackDelay = Mathf.Clamp(config.assassinationSuccessForceExitDelay * 0.5f, 0.08f, 0.2f);
        }
        else
        {
            fallbackDelay = 0.16f;
        }

        if (phaseElapsed < fallbackDelay)
        {
            return;
        }

        CommitAssassination(activeSessionId);
    }

    private void CheckResultPlayerReleaseFailsafe()
    {
        if (playerReleased || cleanupRunning || (phase != QTEPhase.SuccessResult && phase != QTEPhase.FailureResult))
        {
            return;
        }

        bool success = pendingResult == QTEResult.Success;
        float normalizedTime;
        bool hasResultState = TryGetPlayerResultNormalizedTime(success, out normalizedTime);
        float releaseThreshold;
        if (success)
        {
            releaseThreshold = ResolveSuccessPlayerReleaseNormalizedTime();
        }
        else
        {
            releaseThreshold = 0.82f;
        }

        float timeout;
        if (success)
        {
            float selectedValue38;
            if (config != null)
            {
                selectedValue38 = Mathf.Max(1.6f, config.assassinationSuccessForceExitDelay + 1.2f);
            }
            else
            {
                selectedValue38 = 1.2f;
            }

            timeout = (selectedValue38);
        }
        else
        {
            timeout = 1.15f;
        }

        if (hasResultState && normalizedTime >= releaseThreshold)
        {
            ForceReleasePlayerFromResult(activeSessionId);
            return;
        }

        if (!hasResultState && phaseElapsed < timeout)
        {
            return;
        }

        if (hasResultState && normalizedTime < releaseThreshold && phaseElapsed < timeout)
        {
            return;
        }

        Debug.LogWarning($"[里昂快速反应事件] 会话 {activeSessionId} 玩家结果动作释放兜底触发。" + $"结果={pendingResult}，阶段={phase}，动画进度={normalizedTime}。");
        ForceReleasePlayerFromResult(activeSessionId);
    }

    private void CheckFailureExitFailsafe()
    {
        if (phase != QTEPhase.Exiting || pendingResult != QTEResult.Failure || cleanupRunning || activeSessionId == 0)
        {
            return;
        }

        float playerTimeout;
        if (config != null)
        {
            playerTimeout = Mathf.Max(0.1f, config.playerExitSafetyTimeout);
        }
        else
        {
            playerTimeout = 0.35f;
        }

        float enemyTimeout;
        if (config != null)
        {
            enemyTimeout = Mathf.Max(0.1f, config.enemyExitSafetyTimeout);
        }
        else
        {
            enemyTimeout = 0.5f;
        }

        if (!playerExited && phaseElapsed >= playerTimeout)
        {
            Debug.LogWarning($"[里昂快速反应事件] 会话 {activeSessionId} 玩家失败退出回调超时，强制释放玩家控制权。");
            playerExited = true;
            if (!playerReleased)
            {
                ReleasePlayer(activeSessionId);
            }
        }

        if (!enemyExited && phaseElapsed >= enemyTimeout)
        {
            Debug.LogWarning($"[里昂快速反应事件] 会话 {activeSessionId} 敌人失败退出回调超时，强制进入统一清理。");
            enemyExited = true;
        }

        TryFinishAfterPairExit();
        float cleanupTimeout = Mathf.Max(playerTimeout, enemyTimeout) + 0.25f;
        if (!cleanupRunning && phaseElapsed >= cleanupTimeout)
        {
            Debug.LogWarning($"[里昂快速反应事件] 会话 {activeSessionId} 失败退出整体清理超时，直接恢复双方状态。");
            FinishResultMotion();
            FinishCleanup(QTEResult.Failure, QTECancelReason.None);
        }
    }

    private bool TryGetPlayerResultNormalizedTime(bool success, out float normalizedTime)
    {
        normalizedTime = 0f;
        if (playerAnimator == null)
        {
            return false;
        }

        int expectedHash;
        if (success)
        {
            expectedHash = HashQTESuccessState;
        }
        else
        {
            expectedHash = HashQTEFailState;
        }

        AnimatorStateInfo stateInfo = playerAnimator.GetCurrentAnimatorStateInfo(AnimatorLayerID.FullBodyAction);
        if (stateInfo.shortNameHash != expectedHash && playerAnimator.IsInTransition(AnimatorLayerID.FullBodyAction))
        {
            stateInfo = playerAnimator.GetNextAnimatorStateInfo(AnimatorLayerID.FullBodyAction);
        }

        if (stateInfo.shortNameHash != expectedHash)
        {
            return false;
        }

        normalizedTime = stateInfo.normalizedTime;
        return true;
    }

    private void ForceReleasePlayerFromResult(int sessionId)
    {
        if (sessionId == 0 || sessionId != activeSessionId || playerReleased)
        {
            return;
        }

        bool success = pendingResult == QTEResult.Success;
        FinishResultMotion();
        if (!success && !damageCommitted)
        {
            CommitBiteDamage(sessionId);
            if (sessionId != activeSessionId)
            {
                return;
            }
        }

        if (success)
        {
            if (activeKind == QTEKind.KnifeAssassination && !assassinationCommitted)
            {
                CommitAssassination(sessionId);
            }

            if (IsCommittedAssassinationSuccess())
            {
                ReleasePlayer(sessionId);
                HandleEnemySuccessExit(sessionId);
                return;
            }

            RequestPlayerRecoveryExit();
            if (!playerReleased)
            {
                ReleasePlayer(sessionId);
            }

            if (enemyActionCompleted && !enemyEndRequested)
            {
                RequestEnemyEnd();
            }

            return;
        }

        ChangePhase(QTEPhase.Exiting);
        playerExited = true;
        ReleasePlayer(sessionId);
        if (!enemyEndRequested)
        {
            RequestEnemyEnd();
        }
    }

    private void TryFinalizeCommittedAssassination()
    {
        if (IsSingleShotAssassination() && (!playerActionCompleted || !enemyActionCompleted))
        {
            return;
        }

        if (playerReleased)
        {
            HandleEnemySuccessExit(activeSessionId);
            return;
        }

        float delay;
        if (config != null)
        {
            delay = Mathf.Max(0.05f, config.assassinationSuccessForceExitDelay);
        }
        else
        {
            delay = 0.35f;
        }

        if (Time.time - assassinationCommittedTime < delay)
        {
            return;
        }

        if (TryGetPlayerResultNormalizedTime(true, out float /* 动画归一化播放时间。 */ normalizedTime) && normalizedTime < ResolveSuccessPlayerReleaseNormalizedTime())
        {
            return;
        }

        global::LeonAnimationActionCoordinator receiverValue44 = animationCoordinator;
        bool? optionalValue45;
        if (!global::System.Object.ReferenceEquals(receiverValue44, null))
        {
            optionalValue45 = receiverValue44.ForceFinishQTE(activeSessionId);
        }
        else
        {
            optionalValue45 = default;
        }

        ReleasePlayer(activeSessionId);
        HandleEnemySuccessExit(activeSessionId);
    }

    private bool IsSingleShotAssassination()
    {
        return activeKind == QTEKind.KnifeAssassination && activeVariant != null && activeVariant.singleShot;
    }

    private void BeginSingleShotAssassinationResult()
    {
        if (!IsSingleShotAssassination() || cleanupRunning)
        {
            return;
        }

        if (pendingResult == QTEResult.None)
        {
            pendingResult = QTEResult.Success;
            StopQTEStruggleLoop();
            ChangePhase(QTEPhase.SuccessResult);
        }

        if (!assassinationCommitted)
        {
            CommitAssassination(activeSessionId);
        }

        TryFinishSingleShotAssassination();
    }

    private void TryFinishSingleShotAssassination()
    {
        if (!IsSingleShotAssassination() || cleanupRunning || pendingResult != QTEResult.Success || !playerActionCompleted || !enemyActionCompleted)
        {
            return;
        }

        int sessionId = activeSessionId;
        if (!assassinationCommitted)
        {
            CommitAssassination(sessionId);
        }

        if (sessionId == 0 || sessionId != activeSessionId || !assassinationCommitted)
        {
            return;
        }

        FinishResultMotion();
        ReleasePlayer(sessionId);
        HandleEnemySuccessExit(sessionId);
    }

    private void RequestPlayerRecoveryExit()
    {
        plannedRecoveryExit = true;
        playerExitRequestedTime = Time.time;
        if (!playerReleased)
        {
            SetPlayerWorldPosition(resultPlayerTarget);
        }

        ChangePhase(QTEPhase.Exiting);
        if (!animationCoordinator.TryExitQTESuccessAtRecoveryPoint(activeSessionId, ResolveSuccessPlayerReleaseNormalizedTime()))
        {
            Debug.LogWarning($"[里昂快速反应事件] 会话 {activeSessionId} 请求恢复点退出失败。");
        }
    }

    private void ReleasePlayer(int sessionId)
    {
        if (playerReleased)
        {
            return;
        }

        playerReleased = true;
        WeaponType restoreWeapon = ResolveQTEExitWeapon();
        bool resumeMovement = pendingResult == QTEResult.Success;
        // 先把基础移动参数恢复为稳定的静止值，再让全身层开始淡出。
        global::LeonAnimatorDriver receiverValue46 = // 先把基础移动参数恢复为稳定的静止值，再让全身层开始淡出。
 animatorDriver;
        if (!global::System.Object.ReferenceEquals(receiverValue46, null))
        {
            receiverValue46.SetMovement(0f, 0f, 0f, false);
        }

        global::LeonAnimationActionCoordinator receiverValue47 = animationCoordinator;
        bool? optionalValue48;
        if (!global::System.Object.ReferenceEquals(receiverValue47, null))
        {
            optionalValue48 = receiverValue47.ForceFinishQTE(sessionId);
        }
        else
        {
            optionalValue48 = default;
        }

        global::LeonAnimationActionCoordinator receiverValue49 = animationCoordinator;
        if (!global::System.Object.ReferenceEquals(receiverValue49, null))
        {
            receiverValue49.ForceClearWeaponActionBlockAfterQTE(restoreWeapon);
        }

        EndAssassinationKnifeVisualIfNeeded();
        bool startedTemporaryKnifeReturn = false;
        if (!temporaryKnifeCarryReturnActive && pendingResult == QTEResult.Success
            && controller != null && controller.currentState != LeonState.Dead
            && (activeKind == QTEKind.GroundFinisher || activeKind == QTEKind.KnifeAssassination)
            && IsGunWeapon(restoreWeapon) && combat != null
            && combat.BeginTemporaryKnifeCarryAfterQTE(restoreWeapon, true))
        {
            temporaryKnifeCarryReturnActive = true;
            startedTemporaryKnifeReturn = true;
        }
        else if (temporaryKnifeCarryReturnActive)
        {
            startedTemporaryKnifeReturn = true;
        }

        WeaponType exitPresentationWeapon = restoreWeapon;
        if (startedTemporaryKnifeReturn)
        {
            exitPresentationWeapon = WeaponType.Knife;
        }
        else
        {
            RestoreWeaponVisualAfterQTE(restoreWeapon);
        }

        RestorePlayerLock();
        if (animRig != null && !animRig.IsDead)
        {
            animRig.ExitQTEIK(exitPresentationWeapon);
        }

        ScheduleWeaponTypeRestore(exitPresentationWeapon);
        global::LeonInputBridge receiverValue50 = inputBridge;
        if (!global::System.Object.ReferenceEquals(receiverValue50, null))
        {
            receiverValue50.ExitQTEInput(sessionId);
        }

        if (controller != null && controller.currentState == LeonState.QTE)
        {
            controller.FinishQTEState(resumeMovement);
        }
    }

    private void RestoreWeaponVisualAfterQTE(WeaponType weapon, bool notify = true)
    {
        if (!IsSupportedQTEWeapon(weapon) || !CanRestoreWeapon(weapon))
        {
            return;
        }

        if (weaponHandler == null)
        {
            weaponHandler = GetComponent<LeonWeaponHandler>();
        }

        if (weaponHandler != null)
        {
            weaponHandler.ForceSyncCurrentWeapon(weapon, notify);
            return;
        }

        if (weaponVisualController == null)
        {
            weaponVisualController = GetComponent<LeonWeaponVisualController>();
        }

        global::LeonWeaponVisualController receiverValue51 = weaponVisualController;
        if (!global::System.Object.ReferenceEquals(receiverValue51, null))
        {
            receiverValue51.SetEquippedWeapon(weapon);
        }

        global::LeonAnimRig receiverValue52 = animRig;
        if (!global::System.Object.ReferenceEquals(receiverValue52, null))
        {
            receiverValue52.SetWeapon(weapon);
        }

        // 正式角色必须绑定武器持有者；缺失时只恢复兼容表现，不另存装备状态。
        if (animatorDriver == null)
        {
            animatorDriver = GetComponent<LeonAnimatorDriver>();
        }

        if (animatorDriver != null)
        {
            if (weapon == WeaponType.Pistol || weapon == WeaponType.Rifle || weapon == WeaponType.Shotgun || weapon == WeaponType.SpringfieldM1903)
            {
                animatorDriver.SetKnifeMode(false);
                animatorDriver.SetWeaponType(weapon);
            }
            else if (weapon == WeaponType.Knife)
            {
                animatorDriver.SetKnifeMode(true);
            }
        }
    }

    private WeaponType ResolveCurrentSessionWeapon()
    {
        WeaponType controllerWeapon;
        if (controller != null)
        {
            controllerWeapon = controller.currentWeapon;
        }
        else
        {
            controllerWeapon = WeaponType.Pistol;
        }

        if (CanRestoreWeapon(controllerWeapon))
        {
            return controllerWeapon;
        }

        WeaponType handlerWeapon = ResolveWeaponFromHandler();
        if (CanRestoreWeapon(handlerWeapon))
        {
            return handlerWeapon;
        }

        if (weaponVisualController == null)
        {
            weaponVisualController = GetComponent<LeonWeaponVisualController>();
        }

        WeaponType visualWeapon;
        if (weaponVisualController != null)
        {
            visualWeapon = weaponVisualController.CurrentEquippedWeapon;
        }
        else
        {
            visualWeapon = WeaponType.Pistol;
        }

        WeaponType rigWeapon;
        if (animRig != null)
        {
            rigWeapon = animRig.CurrentWeapon;
        }
        else
        {
            rigWeapon = WeaponType.Pistol;
        }

        WeaponType animatorWeapon = ResolveWeaponFromAnimator();
        if (CanRestoreWeapon(visualWeapon))
        {
            return visualWeapon;
        }

        if (CanRestoreWeapon(rigWeapon))
        {
            return rigWeapon;
        }

        if (CanRestoreWeapon(animatorWeapon))
        {
            return animatorWeapon;
        }

        return ResolveOwnedFallbackWeapon();
    }

    private WeaponType ResolveWeaponFromAnimator()
    {
        if (playerAnimator == null)
        {
            return WeaponType.Pistol;
        }

        EnsureWeaponParameterCache();
        if (cachedKnifeMode && playerAnimator.GetFloat(HashKnifeMode) > 0.5f)
        {
            return WeaponType.Knife;
        }

        if (cachedWeaponType)
        {
            float weaponTypeValue = playerAnimator.GetFloat(HashWeaponType);
            if (weaponTypeValue > 2f)
            {
                return WeaponType.Shotgun;
            }

            if (weaponTypeValue > 0.5f)
            {
                return WeaponType.Rifle;
            }
        }

        return WeaponType.Pistol;
    }

    private RuntimeAnimatorController cachedWeaponController;
    private bool weaponParameterCacheInitialized, cachedKnifeMode, cachedWeaponType;
    private System.Collections.Generic.IReadOnlyList<VillagerQTEParticipant> GetPromptCandidates()
    {
        if (EnemyAIManager.HasInstance)
        {
            return EnemyAIManager.Instance.PromptCandidates;
        }
        else
        {
            return VillagerQTEParticipant.ActiveParticipants;
        }
    }

    private void EnsureWeaponParameterCache()
    {
        RuntimeAnimatorController current;
        if (playerAnimator != null)
        {
            current = playerAnimator.runtimeAnimatorController;
        }
        else
        {
            current = null;
        }

        if (weaponParameterCacheInitialized && object.ReferenceEquals(current, cachedWeaponController))
        {
            return;
        }

        weaponParameterCacheInitialized = true;
        cachedWeaponController = current;
        cachedKnifeMode = false;
        cachedWeaponType = false;
        if (playerAnimator == null || current == null)
        {
            return;
        }

        foreach (var parameter in playerAnimator.parameters)
        {
            if (parameter.type != AnimatorControllerParameterType.Float)
            {
                continue;
            }

            if (parameter.nameHash == HashWeaponType)
            {
                cachedWeaponType = true;
            }

            if (parameter.nameHash == HashKnifeMode)
            {
                cachedKnifeMode = true;
            }
        }
    }

    private WeaponType ResolveWeaponFromHandler()
    {
        if (weaponHandler == null)
        {
            weaponHandler = GetComponent<LeonWeaponHandler>();
        }

        if (weaponHandler == null)
        {
            return WeaponType.Pistol;
        }

        WeaponBase currentWeaponBase = weaponHandler.GetCurrentWeapon();
        if (currentWeaponBase != null && currentWeaponBase.data != null)
        {
            return currentWeaponBase.data.weaponType;
        }

        if (controller != null)
        {
            return controller.currentWeapon;
        }
        else
        {
            return WeaponType.Pistol;
        }
    }

    private WeaponType ResolveQTEExitWeapon()
    {
        if (CanRestoreWeapon(activeSessionWeapon))
        {
            return activeSessionWeapon;
        }

        WeaponType currentResolvedWeapon = ResolveCurrentSessionWeapon();
        if (CanRestoreWeapon(currentResolvedWeapon))
        {
            return currentResolvedWeapon;
        }

        return ResolveOwnedFallbackWeapon();
    }

    private void ScheduleWeaponTypeRestore(WeaponType weapon)
    {
        if (!IsGunWeapon(weapon) || !CanRestoreWeapon(weapon))
        {
            weaponRestorePending = false;
            weaponRestoreFrames = 0;
            return;
        }

        pendingWeaponRestore = weapon;
        weaponRestorePending = true;
        weaponRestoreFrames = 12;
        if (animatorDriver == null)
        {
            animatorDriver = GetComponent<LeonAnimatorDriver>();
        }

        global::LeonAnimatorDriver receiverValue59 = animatorDriver;
        bool? optionalValue60;
        if (!global::System.Object.ReferenceEquals(receiverValue59, null))
        {
            optionalValue60 = receiverValue59.SetWeaponType(weapon);
        }
        else
        {
            optionalValue60 = default;
        }
    }

    private void RestoreWeaponTypeAfterQTE()
    {
        if (!weaponRestorePending)
        {
            return;
        }

        if (animatorDriver == null)
        {
            animatorDriver = GetComponent<LeonAnimatorDriver>();
        }

        if (animatorDriver == null)
        {
            return;
        }

        animatorDriver.SetWeaponType(pendingWeaponRestore);
        weaponRestoreFrames--;
        if (weaponRestoreFrames <= 0)
        {
            weaponRestorePending = false;
        }
    }

    private bool CanRestoreWeapon(WeaponType weapon)
    {
        if (!IsSupportedQTEWeapon(weapon))
        {
            return false;
        }

        if (weaponHandler == null)
        {
            weaponHandler = GetComponent<LeonWeaponHandler>();
        }

        return weaponHandler == null || weaponHandler.HasWeaponInInventory(weapon);
    }

    private WeaponType ResolveOwnedFallbackWeapon()
    {
        WeaponType[] fallbackOrder =
        {
            WeaponType.Pistol,
            WeaponType.Shotgun,
            WeaponType.Rifle,
            WeaponType.SpringfieldM1903,
            WeaponType.Knife
        };
        for (int i = 0; i < fallbackOrder.Length; i++)
        {
            if (CanRestoreWeapon(fallbackOrder[i]))
            {
                return fallbackOrder[i];
            }
        }

        return WeaponType.Pistol;
    }

    private static bool IsGunWeapon(WeaponType weapon)
    {
        return weapon == WeaponType.Pistol || weapon == WeaponType.Rifle || weapon == WeaponType.Shotgun || weapon == WeaponType.SpringfieldM1903;
    }

    private static bool IsSupportedQTEWeapon(WeaponType weapon)
    {
        return IsGunWeapon(weapon) || weapon == WeaponType.Knife;
    }

    private void RequestEnemyEnd()
    {
        if (enemyEndRequested || participant == null)
        {
            return;
        }

        enemyEndRequested = true;
        enemyEndRequestedTime = Time.time;
        participant.EndAction(activeSessionId);
    }

    private void HandleEnemySuccessExit(int sessionId)
    {
        if (sessionId != activeSessionId || pendingResult != QTEResult.Success)
        {
            return;
        }

        resultMotionActive = false;
        if (participant != null && participant.Root != null && config != null)
        {
            Vector3 toPlayer = transform.position - participant.Root.position;
            toPlayer.y = 0f;
            float currentDistance = toPlayer.magnitude;
            if (currentDistance < config.minimumSuccessFinalDistance)
            {
                Vector3 direction;
                if (toPlayer.sqrMagnitude > 0.0001f)
                {
                    direction = toPlayer.normalized;
                }
                else
                {
                    direction = -participant.Root.forward;
                }

                float needed = config.minimumSuccessFinalDistance - currentDistance;
                float safeNeeded = GetSafeSeparationDistance(participant.Root.position, -direction, needed, participant);
                if (safeNeeded > 0f)
                {
                    SetParticipantWorldPosition(participant.Root, participant.Root.position - direction * safeNeeded);
                }
            }
        }

        FinishCleanup(QTEResult.Success, QTECancelReason.None);
    }

    private void HandlePlayerExitTimeout()
    {
        AnimatorStateInfo stateInfo;
        if (playerAnimator != null)
        {
            stateInfo = playerAnimator.GetCurrentAnimatorStateInfo(AnimatorLayerID.FullBodyAction);
        }
        else
        {
            stateInfo = default;
        }

        Debug.LogWarning($"[里昂快速反应事件] 会话 {activeSessionId} 玩家恢复点退出超时。" + $"动作类型={expectedPlayerAction}，当前阶段={phase}，" + $"标准化进度={stateInfo.normalizedTime}。执行强制收尾。");
        global::LeonAnimationActionCoordinator receiverValue63 = animationCoordinator;
        bool? optionalValue64;
        if (!global::System.Object.ReferenceEquals(receiverValue63, null))
        {
            optionalValue64 = receiverValue63.ForceFinishQTE(activeSessionId);
        }
        else
        {
            optionalValue64 = default;
        }

        if (!playerReleased)
        {
            ReleasePlayer(activeSessionId);
        }

        if (IsCommittedAssassinationSuccess())
        {
            HandleEnemySuccessExit(activeSessionId);
            return;
        }

        if (enemyActionCompleted && !enemyEndRequested)
        {
            RequestEnemyEnd();
        }
    }

    private void HandleEnemyExitTimeout()
    {
        Debug.LogWarning($"[里昂快速反应事件] 会话 {activeSessionId} 敌人退出超时。强制释放参与者并完成会话。");
        HandleEnemySuccessExit(activeSessionId);
    }

    private void FinishCleanup(QTEResult result, QTECancelReason reason)
    {
        int finishedSessionId = activeSessionId;
        if (finishedSessionId == 0 || cleanupSessionId == finishedSessionId)
        {
            return;
        }

        if (activeKind == QTEKind.RearGrab || activeKind == QTEKind.FrontGrab)
        {
            float sourceFrame = -1f;
            if (nativePair != null)
            {
                sourceFrame = nativePair.SourceFrame;
            }
            Debug.Log($"[村庄抓取] 会话={finishedSessionId} 动作={activeKind} 阶段={phase} 源帧={sourceFrame:F1} 输入计数={pressCount} 剩余={remainingTime:F2} 协攻命中={rearHelperHit} 抱摔接触={rearImpacts.Count} 结果={result} 原因={reason}");
        }
        rearHelper = null;
        trackingThrow = false;
        rearImpacts.Clear();
        StopQTEStruggleLoop();
        cleanupSessionId = finishedSessionId;
        cleanupRunning = true;
        bool lethalNativeFailure = nativePair != null && damageCommitted && controller != null &&
            controller.Health != null && controller.Health.IsDead;
        bool blendGrabExit = controller != null && controller.currentState != LeonState.Dead &&
            (activeKind == QTEKind.FrontGrab || activeKind == QTEKind.RearGrab);
        NativePairPlayback assassinationPose = null;
        // 致死补刀也要在释放配对后交还死亡运动凭证，沿用同一敌人轨道和采样时间。
        bool committedFinisher = assassinationCommitted
            && (activeKind == QTEKind.KnifeAssassination || activeKind == QTEKind.GroundFinisher);
        bool killedByKnifePair = committedFinisher
            || (activeKind == QTEKind.FrontGrab && playingFrontGrabStab);
        if (killedByKnifePair && participant != null && !participant.IsAlive)
        {
            assassinationPose = nativePair;
        }

        RE4.ChapterOne.ChapterOnePairMotion.Track survivorContinuationTrack = null;
        float survivorContinuationTime = 0f;
        AnimationClip survivorFollowUpClip = null;
        bool shouldContinueSurvivingEnemy = false;
        if (nativePair != null && participant != null && participant.IsAlive && participant.Root != null)
        {
            bool isFrontGrabKnifeSurvival = activeKind == QTEKind.FrontGrab && playingFrontGrabStab;
            bool isSawKneelSurvival = activeKind == QTEKind.GroundFinisher && assassinationCommitted
                && participant is VillagerQTEParticipant sawParticipant
                && sawParticipant.controller != null
                && sawParticipant.controller.missionEnemyType == MissionEnemyType.Sawman;
            if (isFrontGrabKnifeSurvival || isSawKneelSurvival)
            {
                RE4.ChapterOne.ChapterOnePairMotion.Track track = nativePair.EnemyTrack;
                if (track != null && track.clip != null)
                {
                    float currentEnemyTime = nativePair.EnemyAudioTime;
                    if (isSawKneelSurvival)
                    {
                        participant.TryReadPairedSurvivorFollowUpClip(out survivorFollowUpClip);
                    }

                    if (currentEnemyTime < track.clip.length - 0.02f || survivorFollowUpClip != null)
                    {
                        shouldContinueSurvivingEnemy = true;
                        survivorContinuationTrack = track;
                        survivorContinuationTime = currentEnemyTime;
                        nativePair.DetachEnemyForContinuation();
                    }
                }
            }
        }

        bool alignFrontGrabFacing = false;
        Quaternion alignedFrontGrabRotation = transform.rotation;
        if (activeKind == QTEKind.FrontGrab && controller != null && controller.currentState != LeonState.Dead && nativePair != null)
        {
            if (TryReadPlayerVisualForward(out Vector3 visualForward))
            {
                alignFrontGrabFacing = true;
                alignedFrontGrabRotation = Quaternion.LookRotation(visualForward, Vector3.up);
            }
        }
        if (activeKind == QTEKind.PlagaSwallow && participant is VillagerQTEParticipant jawParticipant)
        {
            jawParticipant.EndJawPair(finishedSessionId);
        }
        IEnemyQTEParticipant finishedParticipant = participant;
        bool continuationStartedEarly = false;
        if (shouldContinueSurvivingEnemy && finishedParticipant is VillagerQTEParticipant earlySurvivorVillager)
        {
            finishedParticipant.Release(finishedSessionId);
            continuationStartedEarly = earlySurvivorVillager.BeginPairedSurvivorContinuation(
                survivorContinuationTrack,
                survivorContinuationTime,
                survivorFollowUpClip);
        }
        bool fadeInterruptedPair = result == QTEResult.Cancelled &&
            reason is QTECancelReason.SpaceBlocked or QTECancelReason.AnimationInterrupted or QTECancelReason.SafetyTimeout;
        bool blendFinisherOrPairExit = controller != null && controller.currentState != LeonState.Dead
            && (activeKind == QTEKind.GroundFinisher || activeKind == QTEKind.KnifeAssassination);
        bool shouldFadeOut = !alignFrontGrabFacing && assassinationPose == null && (blendGrabExit || fadeInterruptedPair || blendFinisherOrPairExit);
        StopNativePair(shouldFadeOut, lethalNativeFailure);
        if (alignFrontGrabFacing)
        {
            // 先在动画图关闭且恢复正常旋转前，将根朝向与视觉正面同步，防止倒置根角度引起 180° 瞬转。
            SetPlayerWorldPose(transform.position, alignedFrontGrabRotation);
            transform.rotation = alignedFrontGrabRotation;
            if (playerBody != null)
            {
                playerBody.rotation = alignedFrontGrabRotation;
            }
        }
        if (!playerReleased)
        {
            ReleasePlayer(finishedSessionId);
        }
        if (activeKind == QTEKind.RearGrab && controller != null && controller.currentState != LeonState.Dead)
        {
            controller.GrantQTEReleaseInvulnerability(0.45f);
        }
        if (pendingResult == QTEResult.Success && inputBridge != null)
        {
            inputBridge.SyncHeldMovementImmediately();
        }

        resultMotionActive = false;
        RestorePairCollisions();
        if (finishedParticipant != null)
        {
            UnsubscribeParticipant(finishedParticipant);
            if (!continuationStartedEarly)
            {
                finishedParticipant.Release(finishedSessionId);
            }
            if (assassinationPose != null)
            {
                finishedParticipant.ContinueAssassinationDeath(assassinationPose.EnemyTrack,
                    assassinationPose.EnemyAudioTime, assassinationPose.EnemyFinalTime);
            }
            else if (shouldContinueSurvivingEnemy && !continuationStartedEarly && finishedParticipant is VillagerQTEParticipant survivorVillager)
            {
                survivorVillager.BeginPairedSurvivorContinuation(survivorContinuationTrack,
                    survivorContinuationTime, survivorFollowUpClip);
            }
        }

        global::LeonAnimationActionCoordinator receiverValue65 = animationCoordinator;
        if (!global::System.Object.ReferenceEquals(receiverValue65, null))
        {
            receiverValue65.ClearQTEAnimationVariant();
        }

        if (!lethalNativeFailure && (controller == null || controller.currentState != LeonState.Dead))
        {
            WeaponType restoreWeapon = ResolveQTEExitWeapon();
            if (temporaryKnifeCarryReturnActive)
            {
                restoreWeapon = WeaponType.Knife;
            }
            else
            {
                RestoreWeaponVisualAfterQTE(restoreWeapon, false);
            }
            global::LeonAnimationActionCoordinator receiverValue66 = animationCoordinator;
            if (!global::System.Object.ReferenceEquals(receiverValue66, null))
            {
                receiverValue66.ForceClearWeaponActionBlockAfterQTE(restoreWeapon);
            }

            if (!temporaryKnifeCarryReturnActive)
            {
                ScheduleWeaponTypeRestore(restoreWeapon);
            }
        }

        temporaryKnifeCarryReturnActive = false;

        if (globalOwner == this)
        {
            globalOwner = null;
        }

        ChainsawContactSessionModule.ResetSessionState();
        ResetFrontGrabEscape();
        participant = null;
        activeSessionId = 0;
        pairedKnife = null;
        activeVariant = null;
        if (result == QTEResult.Cancelled)
        {
            phase = QTEPhase.Cancelled;
        }
        else
        {
            phase = QTEPhase.Completed;
        }

        pendingResult = QTEResult.None;
        temporaryKnifeCarryReturnActive = false;
        expectedPlayerAction = FullBodyActionType.None;
        expectedEnemyAction = EnemyQTEAction.None;
        plannedRecoveryExit = false;
        playerReleased = false;
        enemyEndRequested = false;
        assassinationCommitted = false;
        assassinationCommittedTime = float.NegativeInfinity;
        assassinationTriggeredFromStagger = false;
        cleanupRunning = false;
        activeRoutine = null;
        lastEndInfo = new QTESessionEndInfo(finishedSessionId, result, reason, damageCommitted);
        global::System.Action<global::QTESessionEndInfo> receiverValue68 = OnQTESessionEnded;
        if (!global::System.Object.ReferenceEquals(receiverValue68, null))
        {
            receiverValue68.Invoke(lastEndInfo);
        }

        nextPromptScanTime = 0f;
        damageCommitted = false;
        if (lethalNativeFailure)
        {
            controller.CompleteNativeQTEDeath();
        }
    }

    private void SubscribeParticipant(IEnemyQTEParticipant targetParticipant)
    {
        targetParticipant.ActionCompleted += HandleParticipantActionCompleted;
        targetParticipant.ActionExited += HandleParticipantActionExited;
        targetParticipant.BiteContact += HandleBiteContact;
        targetParticipant.AssassinationContact += HandleAssassinationContact;
        targetParticipant.Invalidated += HandleParticipantInvalidated;
    }

    private void UnsubscribeParticipant(IEnemyQTEParticipant targetParticipant)
    {
        targetParticipant.ActionCompleted -= HandleParticipantActionCompleted;
        targetParticipant.ActionExited -= HandleParticipantActionExited;
        targetParticipant.BiteContact -= HandleBiteContact;
        targetParticipant.AssassinationContact -= HandleAssassinationContact;
        targetParticipant.Invalidated -= HandleParticipantInvalidated;
    }

    private void ChangePhase(QTEPhase nextPhase)
    {
        phase = nextPhase;
        phaseElapsed = 0f;
        global::System.Action<int, global::QTEPhase> receiverValue69 = OnQTEPhaseChanged;
        if (!global::System.Object.ReferenceEquals(receiverValue69, null))
        {
            receiverValue69.Invoke(activeSessionId, nextPhase);
        }

        PlayQTEAudioForPhase(nextPhase);
        if (nextPhase == QTEPhase.WaitingForInput)
        {
            remainingTime = ReadQteInputDuration();
            pressCount = 0;
            PublishProgress();
            double earlyPress = earlyEscapePressedAt;
            earlyEscapePressedAt = double.NegativeInfinity;
            double age = Time.timeAsDouble - earlyPress;
            if (age >= 0 && age <= EarlyEscapeWindow)
            {
                SubmitEscapePress(activeSessionId, earlyPress);
            }
        }
        else if (nextPhase != QTEPhase.Entering)
        {
            earlyEscapePressedAt = double.NegativeInfinity;
        }
    }

    private void PlayQTEAudioForPhase(QTEPhase nextPhase)
    {
        if (playingFrontGrabStab && nextPhase == QTEPhase.SuccessResult)
        {
            return;
        }

        if ((nextPhase == QTEPhase.Entering || nextPhase == QTEPhase.WaitingForInput || nextPhase == QTEPhase.SuccessResult)
            && activeKind == QTEKind.FrontGrab && nativePair != null && TryGetComponent<NativeActionAudio>(out var actionAudio)
            && actionAudio.HasPlayerPairTrack(nativePair.PlayerClipName))
        {
            return;
        }

        switch (nextPhase)
        {
            case QTEPhase.Entering:
                global::QTEAnimationVariant receiverValue70 = activeVariant;
                global::AudioEventData optionalValue71;
                if (!global::System.Object.ReferenceEquals(receiverValue70, null))
                {
                    optionalValue71 = receiverValue70.startAudioEvent;
                }
                else
                {
                    optionalValue71 = default;
                }

                PlayQTEOneShot(optionalValue71);
                break;
            case QTEPhase.WaitingForInput:
                global::QTEAnimationVariant receiverValue72 = activeVariant;
                global::AudioEventData optionalValue73;
                if (!global::System.Object.ReferenceEquals(receiverValue72, null))
                {
                    optionalValue73 = receiverValue72.struggleAudioEvent;
                }
                else
                {
                    optionalValue73 = default;
                }

                if (optionalValue73 != null && !optionalValue73.loop)
                {
                    PlayQTEOneShot(optionalValue73);
                }
                else
                {
                    StartQTEStruggleLoop(optionalValue73);
                }
                break;
            case QTEPhase.SuccessResult:
                if (config != null && (activeKind == QTEKind.FrontGrab || activeKind == QTEKind.RearGrab))
                {
                    PlayQTEOneShot(config.grabEscapeAudio);
                }
                break;
            case QTEPhase.FailureResult:
                global::QTEAnimationVariant receiverValue74 = activeVariant;
                global::AudioEventData optionalValue75;
                if (!global::System.Object.ReferenceEquals(receiverValue74, null))
                {
                    optionalValue75 = receiverValue74.failureAudioEvent;
                }
                else
                {
                    optionalValue75 = default;
                }

                PlayQTEOneShot(optionalValue75);
                break;
            case QTEPhase.Exiting:
            case QTEPhase.Completed:
            case QTEPhase.Cancelled:
                StopQTEStruggleLoop();
                break;
        }
    }

    private void PlayQTEOneShot(AudioEventData eventData)
    {
        if (eventData == null || AudioManager.Instance == null)
        {
            return;
        }

        AudioManager.Instance.Play3D(eventData, ResolveQTEAudioPosition());
    }

    private void StartQTEStruggleLoop(AudioEventData eventData)
    {
        if (eventData == null || AudioManager.Instance == null || qteStruggleLoopHandle.IsValid)
        {
            return;
        }

        qteStruggleLoopHandle = AudioManager.Instance.Play3D(eventData, ResolveQTEAudioPosition());
    }

    private void StopQTEStruggleLoop()
    {
        if (qteStruggleLoopHandle.IsValid && AudioManager.Instance != null)
        {
            AudioManager.Instance.Stop(qteStruggleLoopHandle);
        }

        qteStruggleLoopHandle = default;
    }

    private void UpdateQTEStruggleLoopPosition()
    {
        if (qteStruggleLoopHandle.IsValid && qteStruggleLoopHandle.source != null)
        {
            qteStruggleLoopHandle.source.transform.position = ResolveQTEAudioPosition();
        }
    }

    private Vector3 ResolveQTEAudioPosition()
    {
        if (participant == null || participant.Root == null)
        {
            return transform.position;
        }

        return Vector3.Lerp(transform.position, participant.Root.position, 0.5f);
    }

    private float ReadQteInputDuration()
    {
        if (activeKind == QTEKind.PlagaSwallow)
        {
            return Mathf.Max(0.1f, config.plagaKnifeSeconds);
        }
        if (activeKind == QTEKind.RearGrab || activeKind == QTEKind.FrontGrab)
        {
            return config.inputDuration;
        }
        if (nativePair != null)
        {
            return (nativePair.Guard.finalFrame - nativePair.InputFrame) / nativePair.FrameRate;
        }
        return config.inputDuration;
    }

    private void PublishProgress()
    {
        global::System.Action<global::QTEProgressInfo> receiverValue76 = OnQTEProgressChanged;
        if (!global::System.Object.ReferenceEquals(receiverValue76, null))
        {
            receiverValue76.Invoke(new QTEProgressInfo(activeSessionId, pressCount, config.requiredPresses, remainingTime, ReadQteInputDuration()));
        }
    }

    private void ResetPairFlags()
    {
        playerActionCompleted = false;
        enemyActionCompleted = false;
        playerExited = false;
        enemyExited = false;
    }

    private bool MatchesCurrentPlayerAction(FullBodyActionType action)
    {
        return action == expectedPlayerAction;
    }

    private bool MatchesCurrentEnemyAction(EnemyQTEAction action)
    {
        return action == expectedEnemyAction;
    }

    private static bool ContainsCollider(Collider[] colliders, Collider target)
    {
        if (colliders == null || target == null)
        {
            return false;
        }

        foreach (var collider in colliders)
        {
            if (collider == target)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 查询里昂身后或侧后方可执行的持刀暗杀目标。
    /// 该查询只读取敌人状态，不修改行为树状态。
    /// </summary>
    /// <param name="target">目标索引敌人配对动作参与者。输出参数，由本入口写入并交给调用方。</param>
    /// <param name="kind">种类。输出参数，由本入口写入并交给调用方。</param>
    public bool TryGetPromptCandidate(out IEnemyQTEParticipant target, out QTEKind kind)
    {
        if (UsesNativeInteractionPrompts)
        {
            InteractionPromptModule.RefreshInteractionSnapshots();
            InteractionPromptSnapshot interact = InteractionPromptModule.CurrentInteractSnapshot;
            kind = QTEKind.KnifeAssassination;
            target = null;
            if (interact.Kind == InteractionPromptKind.Assassination && interact.IsValid && interact.CanExecute)
            {
                target = interact.Target as IEnemyQTEParticipant;
            }
            return target != null;
        }
        target = null;
        kind = QTEKind.KnifeAssassination;
        if (!CanQueryAssassinationPrompt())
        {
            return false;
        }

        var candidates = GetPromptCandidates();
        float nearestDistance = float.MaxValue;
        for (int candidateIndex = 0; candidateIndex < candidates.Count; candidateIndex++)
        {
            var candidate = candidates[candidateIndex];
            if (candidate == null || !candidate.IsAvailable)
            {
                continue;
            }

            if (!candidate.CanStart(controller, QTEKind.KnifeAssassination, out _))
            {
                continue;
            }

            if (!ValidatePairing(candidate, QTEKind.KnifeAssassination, out _))
            {
                continue;
            }

            float distance = Vector3.Distance(transform.position, candidate.transform.position);
            if (distance >= nearestDistance)
            {
                continue;
            }

            nearestDistance = distance;
            target = candidate;
        }

        return target != null;
    }

    private void SetAssassinationKnifeVisualIfNeeded(QTEKind kind)
    {
        if (kind != QTEKind.KnifeAssassination && kind != QTEKind.GroundFinisher && kind != QTEKind.PlagaSwallow)
        {
            return;
        }

        if (weaponVisualController == null)
        {
            weaponVisualController = GetComponent<LeonWeaponVisualController>();
        }

        if (weaponVisualController != null)
        {
            weaponVisualController.SetKnifeAppearance(pairedKnife);
        }

        // 原版暗杀和倒地终结的右手动画使用同一个武器挂点。
        if (nativePair != null && weaponVisualController != null
            && weaponVisualController.BeginNativePairKnife())
        {
            assassinationKnifeVisualActive = true;
            return;
        }

        global::LeonWeaponVisualController receiverValue77 = weaponVisualController;
        if (!global::System.Object.ReferenceEquals(receiverValue77, null))
        {
            receiverValue77.SetKnifeModeVisible(true);
        }

        global::LeonWeaponVisualController receiverValue78 = weaponVisualController;
        if (!global::System.Object.ReferenceEquals(receiverValue78, null))
        {
            receiverValue78.BeginAssassinationKnifePose();
        }

        assassinationKnifeVisualActive = true;
    }

    private void EndAssassinationKnifeVisualIfNeeded()
    {
        if (weaponVisualController != null)
        {
            weaponVisualController.EndNativePairKnife();
        }
        if (weaponVisualController == null)
        {
            weaponVisualController = GetComponent<LeonWeaponVisualController>();
        }

        // 无论是否仍标记为活动，都执行一次幂等恢复，覆盖中断、死亡和禁用路径。
        global::LeonWeaponVisualController receiverValue79 = // 无论是否仍标记为活动，都执行一次幂等恢复，覆盖中断、死亡和禁用路径。
 weaponVisualController;
        if (!global::System.Object.ReferenceEquals(receiverValue79, null))
        {
            receiverValue79.EndAssassinationKnifePose();
        }

        if (!assassinationKnifeVisualActive)
        {
            return;
        }

        assassinationKnifeVisualActive = false;
        global::LeonWeaponVisualController receiverValue80 = weaponVisualController;
        if (!global::System.Object.ReferenceEquals(receiverValue80, null))
        {
            receiverValue80.SetKnifeModeVisible(false);
        }
    }

    public bool TryGetBodyTechniquePromptCandidate(out VillagerQTEParticipant target, out int techniqueIndex)
    {
        if (UsesNativeInteractionPrompts)
        {
            InteractionPromptModule.RefreshInteractionSnapshots();
            InteractionPromptSnapshot interact = InteractionPromptModule.CurrentInteractSnapshot;
            target = null;
            techniqueIndex = 0;
            if (interact.Kind == InteractionPromptKind.BodyTechnique && interact.IsValid && interact.CanExecute)
            {
                target = interact.Target as VillagerQTEParticipant;
                techniqueIndex = interact.Technique;
            }
            return target != null;
        }
        target = null;
        techniqueIndex = 0;
        if (!CanQueryBodyTechniquePrompt())
        {
            return false;
        }

        var candidates = GetPromptCandidates();
        float nearestDistance = float.MaxValue;
        for (int candidateIndex = 0; candidateIndex < candidates.Count; candidateIndex++)
        {
            var candidate = candidates[candidateIndex];
            if (candidate == null)
            {
                continue;
            }

            if (!candidate.CanStartBodyTechnique(controller, out int /* 候选体术。 */ candidateTechnique, out _))
            {
                continue;
            }

            float distance = Vector3.Distance(transform.position, candidate.transform.position);
            if (distance >= nearestDistance)
            {
                continue;
            }

            nearestDistance = distance;
            target = candidate;
            techniqueIndex = candidateTechnique;
        }

        return target != null;
    }

    public bool TryStartNearestBodyTechnique(out int sessionId)
    {
        sessionId = 0;
        if (!TryGetBodyTechniquePromptCandidate(out VillagerQTEParticipant /* 目标村民配对动作参与者。 */ target, out int /* 体术索引。 */ techniqueIndex))
        {
            return false;
        }

        // newSessionId（新会话编号）：使用位置：作为 LeonCombat.TryStartQTEBodyTechnique(int, int) 的参数、作为 VillagerQTEParticipant.CancelBodyTechnique(int) 的参数、作为 VillagerQTEParticipant.TryReserveBodyTechnique(int) 的参数 等共 4 处。
        return TryStartBodyTechnique(target, techniqueIndex, out sessionId);
    }

    private bool TryStartBodyTechnique(VillagerQTEParticipant target, int techniqueIndex, out int sessionId)
    {
        sessionId = 0;
        if (!CanQueryBodyTechniquePrompt()
            || !target.CanStartBodyTechnique(controller, out int availableTechnique, out _)
            || techniqueIndex != availableTechnique)
        {
            return false;
        }

        int newSessionId = ++globalSessionSequence;
        if (newSessionId <= 0)
        {
            globalSessionSequence = 1;
            newSessionId = 1;
        }

        if (!target.TryReserveBodyTechnique(newSessionId))
        {
            return false;
        }

        globalOwner = this;
        activeBodyTechniqueTarget = target;
        activeBodyTechniqueSessionId = newSessionId;
        if (!combat.TryStartQTEBodyTechnique(techniqueIndex, newSessionId, target))
        {
            target.CancelBodyTechnique(newSessionId);
            ClearBodyTechniqueSession();
            return false;
        }

        SetPromptAvailability(false);
        sessionId = newSessionId;
        return true;
    }

    public bool TryStartNearestPrompt(out int sessionId)
    {
        sessionId = 0;
        if (!TryGetPromptCandidate(out IEnemyQTEParticipant /* 目标索引敌人配对动作参与者。 */ target, out QTEKind /* 种类。 */ kind))
        {
            return false;
        }

        return TryStart(kind, target, out sessionId);
    }

    private void HandleBodyTechniqueHit(int sessionId, FullBodyActionType actionType)
    {
        if (sessionId == 0 || sessionId != activeBodyTechniqueSessionId || activeBodyTechniqueTarget == null)
        {
            return;
        }

        if (activeBodyTechniqueTarget.ApplyBodyTechniqueHit(sessionId, actionType, transform, out Vector3 contact))
        {
            VillageLeonDialogue.Report(controller, VillageSpeechCue.Kick);
            AudioManager audio = AudioManager.Instance;
            if (audio != null)
            {
                audio.Play3D(AudioEventNames.MeleeHit, contact);
                // 以主目标的致死结算触发原版重击音层，每个会话只播一次。
                if (!activeBodyTechniqueTarget.IsAlive && audio.library != null
                    && audio.library.HasEvent(AudioEventNames.MeleeHitCritical))
                {
                    audio.Play3D(AudioEventNames.MeleeHitCritical, contact);
                    audio.Play3D(AudioEventNames.MeleeHitCriticalCrack, contact);
                    audio.Play3D(AudioEventNames.MeleeHitCriticalTail, contact);
                }
                else if (audio.library != null && audio.library.HasEvent(AudioEventNames.MeleeHitNormal))
                {
                    audio.Play3D(AudioEventNames.MeleeHitNormal, contact);
                }
            }
        }
        else
        {
            activeBodyTechniqueTarget.CancelBodyTechnique(sessionId);
        }
        ClearBodyTechniqueSession();
    }

    private void HandleMeleeActionExited(AnimationActionTransaction transaction)
    {
        if (transaction.qteSessionId == activeBodyTechniqueSessionId)
        {
            CancelBodyTechniqueIfActive();
        }
    }

    private void HandleMeleeActionInterrupted(AnimationActionTransaction transaction)
    {
        if (transaction.qteSessionId == activeBodyTechniqueSessionId)
        {
            CancelBodyTechniqueIfActive();
        }
    }

    private void CancelBodyTechniqueIfActive()
    {
        if (activeBodyTechniqueSessionId == 0)
        {
            return;
        }

        global::VillagerQTEParticipant receiverValue81 = activeBodyTechniqueTarget;
        if (!global::System.Object.ReferenceEquals(receiverValue81, null))
        {
            receiverValue81.CancelBodyTechnique(activeBodyTechniqueSessionId);
        }

        ClearBodyTechniqueSession();
    }

    private void ClearBodyTechniqueSession()
    {
        activeBodyTechniqueTarget = null;
        activeBodyTechniqueSessionId = 0;
        if (globalOwner == this && !IsActive)
        {
            globalOwner = null;
        }

        nextPromptScanTime = 0f;
    }

    private void UpdatePromptAvailability()
    {
        if (IsActive || activeBodyTechniqueSessionId != 0 || globalOwner != null || Time.timeScale <= 0f)
        {
            bodyTechniquePromptAvailable = false;
            nextPromptScanTime = 0f;
            SetPromptAvailability(false);
            return;
        }

        if (TryGetBodyTechniquePromptCandidate(out _, out _))
        {
            bodyTechniquePromptAvailable = true;
            SetPromptAvailability(true);
            return;
        }

        if (bodyTechniquePromptAvailable)
        {
            bodyTechniquePromptAvailable = false;
            nextPromptScanTime = 0f;
        }

        if (Time.time < nextPromptScanTime)
        {
            return;
        }

        nextPromptScanTime = Time.time + Mathf.Max(0.02f, promptScanInterval);
        SetPromptAvailability(HasAnyPromptCandidate());
    }

    private bool HasAnyPromptCandidate()
    {
        bool canQueryBodyTechnique = CanQueryBodyTechniquePrompt();
        bool canQueryAssassination = CanQueryAssassinationPrompt();
        if (!canQueryBodyTechnique && !canQueryAssassination)
        {
            return false;
        }

        var candidates = GetPromptCandidates();
        for (int candidateIndex = 0; candidateIndex < candidates.Count; candidateIndex++)
        {
            var candidate = candidates[candidateIndex];
            if (candidate == null)
            {
                continue;
            }

            if (canQueryBodyTechnique && candidate.CanStartBodyTechnique(controller, out _, out _))
            {
                return true;
            }

            if (canQueryAssassination && candidate.IsAvailable && candidate.CanStart(controller, QTEKind.KnifeAssassination, out _) && ValidatePairing(candidate, QTEKind.KnifeAssassination, out _))
            {
                return true;
            }
        }

        return false;
    }

    private bool CanQueryAssassinationPrompt()
    {
        LeonWeaponHandler weaponHandler;
        if (controller != null)
        {
            weaponHandler = controller.GetComponent<LeonWeaponHandler>();
        }
        else
        {
            weaponHandler = null;
        }

        return started && !IsActive && globalOwner == null && config != null && controller != null && animationCoordinator != null && !animationCoordinator.HasActiveFullBodyAction && controller.currentState != LeonState.Dead && controller.currentState != LeonState.Staggered && controller.currentState != LeonState.QTE && controller.currentState != LeonState.MeleeAttacking && weaponHandler != null && weaponHandler.HasUsableKnife();
    }

    private bool CanQueryBodyTechniquePrompt()
    {
        return started && !IsActive && globalOwner == null && combat != null && (!combat.IsKnifeMode || combat.IsHoldingTemporaryKnife) && animationCoordinator != null && (!animationCoordinator.HasActiveFullBodyAction || combat.knifeModule != null && combat.knifeModule.CanConnectMeleeFinisher) && controller != null && controller.currentState != LeonState.Dead && controller.currentState != LeonState.Staggered && controller.currentState != LeonState.QTE && controller.currentState != LeonState.MeleeAttacking;
    }

    private void SetPromptAvailability(bool available)
    {
        if (promptAvailable == available)
        {
            return;
        }

        promptAvailable = available;
        global::System.Action<bool> receiverValue85 = OnQTEPromptAvailabilityChanged;
        if (!global::System.Object.ReferenceEquals(receiverValue85, null))
        {
            receiverValue85.Invoke(available);
        }
    }

    private bool Reject(QTECancelReason reason)
    {
        lastRejectionReason = reason;
        return false;
    }
}
