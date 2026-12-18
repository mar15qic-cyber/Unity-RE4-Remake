using System;
using System.Collections;
using BehaviorDesigner.Runtime;
using GameArchitecture;
using UnityEngine;

/// <summary>
/// 村民配对动作参与者。
/// 仅负责敌人侧会话锁、人工智能与寻路暂停、动画层写入和资源恢复。
/// </summary>
[DisallowMultipleComponent]
public partial class VillagerQTEParticipant : MonoBehaviour, IEnemyQTEParticipant
{
    private ActionHandle consumedNativeBodyReaction;
    private bool UsesNativeBodyTechnique => controller != null && controller.combatModule != null
        && controller.combatModule.UsesNativeBodyTechnique;

    private const string QTELayerName = "QTE Override";
    private const string BodyTechniqueEntryTag = "BodyTechniqueEntry";
    private static readonly int HashQTEAction = Animator.StringToHash("QTEAction");
    private static readonly int HashQTEEnterState = Animator.StringToHash("QTEEnter");
    private static readonly int HashATK = Animator.StringToHash("ATK");
    private static readonly int HashIsCrawl = Animator.StringToHash("IsCrawl");
    private static readonly int HashHIT = Animator.StringToHash("HIT");
    private static readonly int HashDIE = Animator.StringToHash("DIE");
    private static readonly int HashStaggerDirection = Animator.StringToHash("StaggerDirection");
    [Header("组件引用")]
    public VillagerController controller;
    public Animator animator;
    public PathAgent pathAgent;
    public BehaviorTree behaviorTree;
    public Rigidbody body;
    [Header("碰撞体")]
    public Collider[] participantColliders;
    [Header("快速反应动画变体")]
    public QTEAnimationVariant[] animationVariants;
    /// <summary>配对动作入口图层混合时长。</summary>
    [Header("快速反应动画接管")]
    [Min(0.01f)]
    public float qteEntryLayerBlendDuration = 0.1f;
    /// <summary>是否只允许独立测试场景启用，生产预制件必须保持关闭。只允许独立测试场景启用，生产预制件必须保持关闭。</summary>
    [Header("独立测试场景")]
    [Tooltip("只允许独立测试场景启用，生产预制件必须保持关闭")]
    public bool keepAIDisabledForIsolatedTest;
    [Header("行为树抓取策略")]
    [Min(0.1f)]
    public float frontGrabStrategyDistance = 1.25f;
    [Range(0f, 180f)]
    public float frontGrabStrategyFacingAngle = 27f;
    [Range(0f, 1f)]
    public float frontGrabProbability = 0.10f;
    [Min(0.1f)]
    public float rearGrabStrategyDistance = 1.3f;
    [Range(0f, 180f)]
    public float rearGrabStrategyFacingAngle = 23f;
    /// <summary>背后擒抱每次策略决策的触发概率。</summary>
    [Tooltip("背后擒抱每次策略决策的触发概率")]
    [Range(0f, 1f)]
    public float rearGrabProbability = 0.18f;
    [Min(0.1f)]
    public float strategyDecisionInterval = 0.75f;
    [Header("抓取冷却")]
    [Min(0f)]
    public float successCooldown = 8f;
    [Min(0f)]
    public float failureCooldown = 10f;
    [Min(0f)]
    public float cancelledCooldown = 3f;
    [Min(0f)]
    public float rejectionRetryDelay = 0.75f;
    [Min(0f)]
    public float globalBusyRetryDelay = 0.4f;
    [Header("倒地咬腿策略")]
    [Min(0.1f)]
    public float legBiteStrategyDistance = 2.1f;
    [Min(0f)]
    public float legBiteSuccessCooldown = 6f;
    [Min(0f)]
    public float legBiteFailureCooldown = 4f;
    [Min(0f)]
    public float legBiteCancelledCooldown = 2f;
    [Header("电锯处决策略")]
    public bool enableChainsawExecution;
    [Min(0.1f)]
    public float chainsawExecutionStrategyDistance = 2.05f;
    [Range(0f, 180f)]
    public float chainsawExecutionStrategyFacingAngle = 50f;
    [Range(0f, 1f)]
    public float chainsawExecutionNormalHealthProbability = 0.60f;
    [Range(0.05f, 0.95f)]
    public float chainsawExecutionLowHealthThreshold = 0.35f;
    [Range(0f, 1f)]
    public float chainsawExecutionLowHealthProbability = 0.85f;
    [Min(0.1f)]
    public float chainsawExecutionProbabilityRetryDelay = 0.8f;
    [Min(0f)]
    public float chainsawExecutionSuccessCooldown = 8f;
    [Min(0f)]
    public float chainsawExecutionFailureCooldown = 12f;
    [Min(0f)]
    public float chainsawExecutionCancelledCooldown = 4f;
    [Header("体术硬直")]
    public bool enableBodyTechniqueOpportunity = true;
    [Min(0.1f)]
    public float bodyTechniquePromptDistance = 2.6f;
    [Range(0f, 180f)]
    public float bodyTechniquePlayerFacingAngle = 110f;
    [Range(0f, 180f)]
    public float bodyTechniqueEnemyFacingAngle = 165f;
    [Min(0f)]
    public float bodyTechniqueDamage = 42f;
    [Min(0f)]
    public float spinningHookDamageMultiplier = 1.15f;
    [Min(0f)]
    public float bodyTechniqueCooldown = 0.6f;
    [Range(0.05f, 0.95f)]
    public float bodyTechniqueOpenNormalizedTime = 0.42f;
    [Range(0.05f, 1f)]
    public float bodyTechniqueCloseNormalizedTime = 0.78f;
    [Min(0.05f)]
    public float bodyTechniqueMinimumWindowDuration = 0.35f;
    /// <summary>身体硬直体术打开归一化时间。</summary>
    [Header("站立硬直体术入口")]
    [Range(0.05f, 0.95f)]
    public float staggerBodyTechniqueOpenNormalizedTime = 0.12f;
    /// <summary>身体硬直体术关闭归一化时间。</summary>
    [Range(0.05f, 1f)]
    public float staggerBodyTechniqueCloseNormalizedTime = 0.9f;
    [Header("体术范围波及")]
    public bool enableBodyTechniqueSplashDamage = true;
    [Min(0.1f)]
    public float bodyTechniqueSplashRadius = 2.35f;
    [Range(0f, 180f)]
    public float bodyTechniqueSplashAngle = 150f;
    [Min(0f)]
    public float bodyTechniqueSplashDamageMultiplier = 0.55f;
    [Min(0)]
    public int bodyTechniqueSplashMaxTargets = 4;
    [Header("体术击退")]
    public bool enableBodyTechniqueKnockback = true;
    [Min(0f)]
    public float bodyTechniqueKnockbackDistance = 0.9f;
    [Min(0.05f)]
    public float bodyTechniqueKnockbackDuration = 0.28f;
    [Min(0f)]
    public float bodyTechniqueSplashKnockbackDistance = 0.55f;
    [Min(0.05f)]
    public float bodyTechniqueSplashKnockbackDuration = 0.22f;
    private int qteLayerIndex = -1;
    private int activeSessionId;
    private EnemyQTEAction currentAction;
    private EnemyQTEAction outgoingAction;
    private int currentEntrySequence;
    private int outgoingEntrySequence;
    private bool entryBound;
    private bool actionCompleted;
    private bool endRequested;
    private bool released = true;
    private bool preserveAssassinationDeathPose;
    private bool started;
    private bool isDeactivate;
    private bool CanRestoreIntelligence => !isDeactivate && Application.isPlaying && isActiveAndEnabled && gameObject.scene.isLoaded && controller != null && controller.isActiveAndEnabled && !controller.IsDead && BehaviorManager.instance != null && BehaviorManager.instance.isActiveAndEnabled;

    private bool eventsBound;
    private bool behaviorWasEnabled;
    private bool pathAgentWasEnabled;
    /// <summary>寻路代理之前是否已停止。</summary>
    private bool pathAgentWasStopped;
    /// <summary>是否动画控制器应用根运动。</summary>
    private bool animatorApplyRootMotion;
    /// <summary>配对动作动画控制器速度。</summary>
    private float qteAnimatorSpeed = 1f;
    private float qteLayerWeight;
    private EnemyMovementMode movementMode;
    private bool bodyWasKinematic;
    private bool bodyUsedGravity;
    private RigidbodyConstraints bodyConstraints;
    /// <summary>下一次正面抓取允许的时间。</summary>
    private float nextFrontGrabAllowedTime;
    /// <summary>下一次腿部撕咬允许的时间。</summary>
    private float nextLegBiteAllowedTime;
    private float nextStrategyDecisionTime;
    private bool strategyDecisionPassed;
    /// <summary>下一次后侧策略决策时间。</summary>
    private float nextRearStrategyDecisionTime;
    /// <summary>是否后侧策略决策通过的。</summary>
    private bool rearStrategyDecisionPassed;
    private bool frontGrabDisabled;
    private bool legBiteDisabled;
    private bool chainsawExecutionDisabled;
    /// <summary>下一次电锯执行允许的时间。</summary>
    private float nextChainsawExecutionAllowedTime;
    /// <summary>下一次电锯执行决策时间。</summary>
    private float nextChainsawExecutionDecisionTime;
    /// <summary>是否电锯执行决策通过的。</summary>
    private bool chainsawExecutionDecisionPassed;
    private bool bodyTechniqueOpportunityOpen;
    private float bodyTechniqueOpportunityExpiresAt;
    private int bodyTechniqueIndex;
    private int activeBodyTechniqueSessionId;
    private bool bodyTechniqueReserved;
    /// <summary>是否体术动画窗口已消耗。</summary>
    private bool bodyTechniqueAnimationWindowConsumed;
    private bool bodyTechniqueBehaviorWasEnabled;
    private bool bodyTechniquePathWasEnabled;
    /// <summary>体术路径之前是否已停止。</summary>
    private bool bodyTechniquePathWasStopped;
    private EnemyMovementMode bodyTechniqueMovementMode;
    private float bodyTechniqueAnimatorSpeed = 1f;
    private float nextBodyTechniqueAllowedTime;
    private QTEKind activeKind;
    /// <summary>配对动作入口图层混合协程。</summary>
    private Coroutine qteEntryLayerBlendRoutine;
    private readonly QTEAnimatorOverrideScope animationOverride = new QTEAnimatorOverrideScope();
    private static readonly int HashHitLeftLegState = Animator.StringToHash("Hit_LeftLeg");
    private static readonly int HashHitRightLegState = Animator.StringToHash("Hit_RightLeg");
    public Transform Root => transform;
    public Animator Animator => animator;
    public Collider[] Colliders => participantColliders;
    public bool IsAvailable => isActiveAndEnabled && started;
    public bool IsAlive => controller != null && !controller.IsDead;
    public int ActiveSessionId => activeSessionId;

    [Header("地面吞头配对")]
    public RE4.ChapterOne.ChapterOnePairMotion jawMotion;
    public NativeQTECameraTracks jawCameras;
    public AnimationClip jawCounterClip;
    public AnimationClip jawFatalClip;
    private IEnemyLethalMutationInterceptor jawMutation;

    internal bool TryCaptureWithJaws(LeonController player)
    {
        var manager = EnemyAIManager.Instance;
        if (controller == null || !controller.OfferingJawCapture || !controller.HasActiveJaws
            || manager == null || player == null || !player.TryGetComponent(out LeonQTECoordinator coordinator)
            || !coordinator.CanStart(QTEKind.PlagaSwallow, this, out _)
            || !manager.TryAcquireQTEReservation(controller, QTEKind.PlagaSwallow))
        {
            return false;
        }
        bool started = false;
        try
        {
            started = coordinator.TryStart(QTEKind.PlagaSwallow, this, out _);
            return started;
        }
        finally
        {
            manager.CompleteQTEAttempt(controller, QTEKind.PlagaSwallow, started);
        }
    }

    internal bool SampleJawPair(int session, bool counter, float time)
    {
        if (session != activeSessionId || jawMutation == null || released)
        {
            return false;
        }
        AnimationClip clip = jawFatalClip;
        if (counter)
        {
            clip = jawCounterClip;
        }
        return jawMutation.SampleJawPair(session, clip, time);
    }

    internal void EndJawPair(int session)
    {
        if (jawMutation != null && session == activeSessionId)
        {
            jawMutation.EndJawPair(session);
            jawMutation = null;
        }
    }

    public bool CommitAssassinationResult(int session, float damage)
    {
        if (session <= 0 || session != activeSessionId || controller == null || controller.IsDead)
        {
            return false;
        }

        if (controller.missionEnemyType == MissionEnemyType.Ganado)
        {
            PrepareAssassinationDeathPose(session);
            controller.BeginDeath();
            return true;
        }

        controller.StopAndClearMovement();
        controller.SetMovementMode(EnemyMovementMode.FullyStopped);
        if ((activeKind == QTEKind.GroundFinisher || activeKind == QTEKind.KnifeAssassination)
            && controller.missionEnemyType == MissionEnemyType.Sawman)
        {
            if (damage >= controller.currentHealth)
            {
                PrepareAssassinationDeathPose(session);
            }
            sawKnifeHitSession = session;
            controller.combatModule.CommitPairedKnifeDamage(damage, transform.position + Vector3.up * 1.1f);
            return true;
        }
        DamageResolutionModule.CommitPairedActionHeavyStrike(controller, damage, transform.position + Vector3.up * 1.1f);
        if (controller.currentHealth <= 0f)
        {
            PrepareAssassinationDeathPose(session);
            controller.BeginDeath();
        }

        return true;
    }

    public bool CommitPairedActionPose(int session, Vector3 position, Quaternion orientation)
    {
        if (session <= 0 || session != activeSessionId && session != activeBodyTechniqueSessionId || controller == null || controller.motionExecutor == null)
        {
            return false;
        }

        var token = controller.motionExecutor.CurrentToken;
        return token.Source == GameArchitecture.MotionSource.PairedActionAction && controller.motionExecutor.CommitPose(token, position, orientation, true);
    }

    /// <summary>是否保留中暗杀死亡姿态。</summary>
    public bool IsPreservingAssassinationDeathPose => preserveAssassinationDeathPose;
    /// <summary>是否应当消耗暗杀根运动。</summary>
    public bool ShouldConsumeAssassinationRootMotion => activeSessionId != 0 && !released && activeKind == QTEKind.KnifeAssassination && animator != null && qteLayerIndex >= 0 && animator.GetLayerWeight(qteLayerIndex) > 0.001f;
    public bool IsControllingEnemyAI => activeSessionId != 0 || activeBodyTechniqueSessionId != 0 || keepAIDisabledForIsolatedTest;
    /// <summary>是否正处于体术预留期间（等待玩家起脚命中）。</summary>
    internal bool IsBodyTechniqueReserved => bodyTechniqueReserved && activeBodyTechniqueSessionId != 0 && activeSessionId == 0;

    /// <summary>动作进入。</summary>
    public event Action<int, EnemyQTEAction, int> ActionEntered;
    /// <summary>动作完成。</summary>
    public event Action<int, EnemyQTEAction, int> ActionCompleted;
    /// <summary>动作退出。</summary>
    public event Action<int, EnemyQTEAction, int, bool> ActionExited;
    /// <summary>撕咬接触。</summary>
    public event Action<int> BiteContact;
    /// <summary>暗杀接触。</summary>
    public event Action<int> AssassinationContact;
    /// <summary>已失效。</summary>
    public event Action<int, QTECancelReason> Invalidated;
    void Start()
    {
        if (controller == null)
        {
            controller = GetComponent<VillagerController>();
        }

        if (animator == null)
        {
            animator = GetComponent<Animator>();
        }

        if (pathAgent == null)
        {
            pathAgent = GetComponent<PathAgent>();
        }

        if (behaviorTree == null)
        {
            behaviorTree = GetComponent<BehaviorTree>();
        }

        if (body == null)
        {
            body = GetComponent<Rigidbody>();
        }

        if (participantColliders == null || participantColliders.Length == 0)
        {
            participantColliders = GetComponentsInChildren<Collider>(true);
        }

        EnsureParameterCache();
        if (qteLayerIndex >= 0)
        {
            controller.animationPresenter.SetIntegerValue(HashQTEAction, 0);
            controller.animationPresenter.SetLayerWeightValue(qteLayerIndex, 0f);
        }

        if (controller != null)
        {
            controller.Died += HandleControllerDied;
        }

        started = true;
        RegisterPromptCandidate();
        BindAnimationEvents();
        if (keepAIDisabledForIsolatedTest)
        {
            SuspendAIForIsolatedTest();
        }
    }

    void OnEnable()
    {
        isDeactivate = false;
        if (started)
        {
            BindAnimationEvents();
            RegisterPromptCandidate();
        }
    }

    void OnDisable()
    {
        consumedNativeBodyReaction = default;
        TeardownParticipantLifecycle(QTECancelReason.ParticipantDisabled, false);
    }

    void OnDestroy()
    {
        TeardownParticipantLifecycle(QTECancelReason.EnemyDestroyed, true);
    }

    private void TeardownParticipantLifecycle(QTECancelReason reason, bool removeDeadEvent)
    {
        isDeactivate = true;
        ActiveParticipants.Remove(this);
        EnemyQTEParticipantRegistry.Unregister(this);
        if (EnemyAIManager.HasInstance)
        {
            EnemyAIManager.Instance.UnregisterPromptCandidate(this);
        }

        StopQTEEntryLayerBlend();
        if (removeDeadEvent && controller != null)
        {
            controller.Died -= HandleControllerDied;
        }

        if (activeBodyTechniqueSessionId != 0)
        {
            CancelBodyTechnique(activeBodyTechniqueSessionId);
        }

        if (activeSessionId != 0)
        {
            Action<int, QTECancelReason> receiver = Invalidated;
            if (!ReferenceEquals(receiver, null))
            {
                receiver.Invoke(activeSessionId, reason);
            }
        }

        if (activeSessionId != 0)
        {
            Release(activeSessionId);
        }

        preserveAssassinationDeathPose = false;
        preserveSurvivorStaggerOnRelease = false;
        ClearAnimationVariant();
        UnbindAnimationEvents();
    }

    void OnApplicationQuit()
    {
        isDeactivate = true;
    }

    void Update()
    {
        if (activeSessionId != 0 && !IsAlive && !preserveAssassinationDeathPose)
        {
            global::System.Action<int, global::QTECancelReason> receiverValue3 = Invalidated;
            if (!global::System.Object.ReferenceEquals(receiverValue3, null))
            {
                receiverValue3.Invoke(activeSessionId, QTECancelReason.EnemyDied);
            }
        }

        if (!UsesNativeBodyTechnique)
        {
            UpdateBodyTechniqueAnimationWindow();
        }
        if (bodyTechniqueOpportunityOpen && Time.time > bodyTechniqueOpportunityExpiresAt)
        {
            CloseBodyTechniqueOpportunity();
        }
    }

    void LateUpdate()
    {
        if (!started || animator == null || qteLayerIndex < 0)
        {
            return;
        }

        if (preserveAssassinationDeathPose)
        {
            if (!Mathf.Approximately(animator.GetLayerWeight(qteLayerIndex), 1f))
            {
                controller.animationPresenter.SetLayerWeightValue(qteLayerIndex, 1f);
            }

            return;
        }

        if (activeSessionId != 0)
        {
            return;
        }

        if (!Mathf.Approximately(animator.GetLayerWeight(qteLayerIndex), 0f))
        {
            controller.animationPresenter.SetLayerWeightValue(qteLayerIndex, 0f);
        }

        if (keepAIDisabledForIsolatedTest)
        {
            SuspendAIForIsolatedTest();
        }
    }

    private void BindAnimationEvents()
    {
        if (eventsBound)
        {
            return;
        }

        EnemyQTEStateSMB.OnActionEntered += HandleActionEntered;
        EnemyQTEStateSMB.OnActionCompleted += HandleActionCompleted;
        EnemyQTEStateSMB.OnActionInterrupted += HandleActionInterrupted;
        EnemyQTEStateSMB.OnActionExited += HandleActionExited;
        eventsBound = true;
    }

    private void UnbindAnimationEvents()
    {
        if (!eventsBound)
        {
            return;
        }

        EnemyQTEStateSMB.OnActionEntered -= HandleActionEntered;
        EnemyQTEStateSMB.OnActionCompleted -= HandleActionCompleted;
        EnemyQTEStateSMB.OnActionInterrupted -= HandleActionInterrupted;
        EnemyQTEStateSMB.OnActionExited -= HandleActionExited;
        eventsBound = false;
    }

    private void StopQTEEntryLayerBlend()
    {
        if (qteEntryLayerBlendRoutine == null)
        {
            return;
        }

        StopCoroutine(qteEntryLayerBlendRoutine);
        qteEntryLayerBlendRoutine = null;
    }

    private IEnumerator BlendQTEEntryLayer(int sessionId)
    {
        // 先让目标状态在零权重下完成首次求值，避免空状态以满权重接管骨架。
        yield return null;
        float duration = Mathf.Max(0.01f, qteEntryLayerBlendDuration);
        float elapsed = 0f;
        while (elapsed < duration)
        {
            if (sessionId != activeSessionId || released || animator == null || qteLayerIndex < 0)
            {
                qteEntryLayerBlendRoutine = null;
                yield break;
            }

            elapsed += Time.deltaTime;
            float progress = Mathf.Clamp01(elapsed / duration);
            controller.animationPresenter.SetLayerWeightValue(qteLayerIndex, Mathf.SmoothStep(0f, 1f, progress));
            yield return null;
        }

        if (sessionId == activeSessionId && !released && animator != null && qteLayerIndex >= 0)
        {
            controller.animationPresenter.SetLayerWeightValue(qteLayerIndex, 1f);
        }

        qteEntryLayerBlendRoutine = null;
    }

    public bool CanStart(LeonController leon, QTEKind kind, out QTECancelReason reason)
    {
        if (kind != QTEKind.FrontGrab && kind != QTEKind.RearBiteNeck && kind != QTEKind.KnifeAssassination && kind != QTEKind.ChainsawExecution && kind != QTEKind.GroundFinisher && kind != QTEKind.PlagaSwallow)
        {
            reason = QTECancelReason.UnsupportedKind;
            return false;
        }

        bool jawCapture = kind == QTEKind.PlagaSwallow;
        if (jawCapture && (controller == null || !controller.HasActiveJaws || !controller.OfferingJawCapture
            || jawMotion == null || jawCameras == null || jawCounterClip == null || jawFatalClip == null))
        {
            reason = QTECancelReason.ResourceMissing;
            return false;
        }
        if (!IsAvailable || !IsAlive || activeSessionId != 0 || (controller != null && controller.IsPhaseFourPlagaActive && !jawCapture))
        {
            reason = QTECancelReason.EnemyUnavailable;
            return false;
        }

        if (leon == null || leon.currentState == LeonState.Dead)
        {
            reason = QTECancelReason.PlayerUnavailable;
            return false;
        }

        bool unarmedGrab = kind == QTEKind.FrontGrab || kind == QTEKind.RearBiteNeck;
        if (unarmedGrab && controller != null && controller.BlocksUnarmedGrab)
        {
            reason = QTECancelReason.EnemyUnavailable;
            return false;
        }

        if (unarmedGrab && !HasConfirmedGrabContact(leon, kind) && !SatisfySurroundingStandingPosition(leon, kind == QTEKind.FrontGrab))
        {
            reason = QTECancelReason.EnemyUnavailable;
            return false;
        }

        if (kind == QTEKind.RearBiteNeck && !CanUseRearBiteNeckQTE())
        {
            reason = QTECancelReason.EnemyUnavailable;
            return false;
        }

        if (kind == QTEKind.GroundFinisher && !TryReadGroundFinisher(out _))
        {
            reason = QTECancelReason.EnemyUnavailable;
            return false;
        }

        EnsureParameterCache();
        if (animator == null || animator.runtimeAnimatorController == null || qteLayerIndex < 0 || !HasIntegerParameter("QTEAction"))
        {
            reason = QTECancelReason.ResourceMissing;
            return false;
        }

        if (kind == QTEKind.KnifeAssassination && (controller == null || !controller.CanBeAssassinatedBy(leon)))
        {
            reason = QTECancelReason.EnemyUnavailable;
            return false;
        }

        if (kind == QTEKind.ChainsawExecution && (!enableChainsawExecution || chainsawExecutionDisabled))
        {
            reason = QTECancelReason.EnemyUnavailable;
            return false;
        }

        reason = QTECancelReason.None;
        return true;
    }

    public bool ApplyAnimationVariant(QTEAnimationVariant variant)
    {
        if (variant == null || !variant.IsComplete || animator == null)
        {
            return false;
        }

        if (animator.isHuman)
        {
            return animationOverride.Apply(animator, variant.enemyEnter, variant.enemyHold, variant.enemySuccess, variant.enemyFailure);
        }

        var presenter = controller.animationPresenter;
        return animationOverride.Apply(animator,
            presenter.ResolveClipForSkeleton(animator, variant.enemyEnter),
            presenter.ResolveClipForSkeleton(animator, variant.enemyHold),
            presenter.ResolveClipForSkeleton(animator, variant.enemySuccess),
            presenter.ResolveClipForSkeleton(animator, variant.enemyFailure));
    }

    public void ClearAnimationVariant()
    {
        animationOverride.Clear();
    }

    private bool SatisfySurroundingStandingPosition(LeonController player, bool front)
    {
        Vector3 offset = player.transform.position - transform.position;
        if (Mathf.Abs(offset.y) > .28f)
        {
            return false;
        }

        offset.y = 0f;
        float distance;
        if (front)
        {
            distance = frontGrabStrategyDistance;
        }
        else
        {
            distance = rearGrabStrategyDistance;
        }

        float angle;
        if (front)
        {
            angle = frontGrabStrategyFacingAngle;
        }
        else
        {
            angle = rearGrabStrategyFacingAngle;
        }

        bool conditionResult8;
        if (offset.sqrMagnitude < .000001f || offset.sqrMagnitude > distance * distance || Vector3.Angle(transform.forward, offset) > angle)
        {
            conditionResult8 = true;
        }
        else
        {
            // 按原顺序缓存的实参玩家的变换的前向。
            global::UnityEngine.Vector3 argumentValue7 = player.transform.forward;
            global::UnityEngine.Vector3 selectedValue6;
            if (front)
            {
                selectedValue6 = -offset;
            }
            else
            {
                selectedValue6 = offset;
            }

            conditionResult8 = Vector3.Angle(argumentValue7, selectedValue6) > angle;
        }

        if (conditionResult8)
        {
            return false;
        }

        return controller && !controller.IsNavigationTraversalProtected && !controller.PlantNearHouseThreeTread(transform.position) && !controller.PlantNearHouseThreeTread(player.transform.position);
    }

    public bool CanAttemptFrontGrab(LeonController leon)
    {
        if (controller != null && controller.IsPhaseFourPlagaActive)
        {
            return false;
        }

        if (frontGrabDisabled || Time.time < nextFrontGrabAllowedTime)
        {
            return false;
        }

        if (!CanWindupGrab(leon, QTEKind.FrontGrab))
        {
            strategyDecisionPassed = false;
            return false;
        }

        if (strategyDecisionPassed)
        {
            return true;
        }

        if (Time.time < nextStrategyDecisionTime)
        {
            return false;
        }

        nextStrategyDecisionTime = Time.time + Mathf.Max(2.5f, strategyDecisionInterval);
        strategyDecisionPassed = frontGrabProbability > 0f && UnityEngine.Random.value < frontGrabProbability;
        return strategyDecisionPassed;
    }

    public bool CanAttemptRearBiteNeck(LeonController leon)
    {
        if (!CanUseRearBiteNeckQTE())
        {
            return false;
        }

        if (frontGrabDisabled || Time.time < nextFrontGrabAllowedTime)
        {
            return false;
        }

        if (!CanWindupGrab(leon, QTEKind.RearBiteNeck))
        {
            rearStrategyDecisionPassed = false;
            return false;
        }

        if (leon.ReserveRecovery || !EnemyAIManager.HasInstance ||
            EnemyAIManager.Instance.FindRearPartner(controller, leon) == null)
        {
            rearStrategyDecisionPassed = false;
            return false;
        }
        return EvaluateRearGrabProbability();
    }

    private bool EvaluateRearGrabProbability()
    {
        if (rearGrabProbability <= 0f)
        {
            rearStrategyDecisionPassed = false;
            return false;
        }

        // 条件节点与动作节点共用一次判定，失败后等待决策间隔再重试。
        if (rearStrategyDecisionPassed)
        {
            return true;
        }

        if (Time.time < nextRearStrategyDecisionTime)
        {
            return false;
        }

        nextRearStrategyDecisionTime = Time.time + Mathf.Max(2.5f, strategyDecisionInterval);
        rearStrategyDecisionPassed = rearGrabProbability >= 1f || UnityEngine.Random.value < Mathf.Clamp01(rearGrabProbability);
        return rearStrategyDecisionPassed;
    }

    public bool CanAttemptLegBite(LeonController leon)
    {
        if (legBiteDisabled || Time.time < nextLegBiteAllowedTime)
        {
            return false;
        }

        if (!CanStart(leon, QTEKind.LegBite, out _))
        {
            return false;
        }

        Vector3 offset = leon.transform.position - transform.position;
        offset.y = 0f;
        return offset.sqrMagnitude > 0.001f && offset.magnitude <= legBiteStrategyDistance;
    }

    internal bool CanUseRearBiteNeckQTE()
    {
        if (controller == null || controller.missionEnemyType != MissionEnemyType.Ganado)
        {
            return false;
        }

        if (controller.BlocksUnarmedGrab)
        {
            return false;
        }

        return true;
    }

    public bool CanAttemptChainsawExecution(LeonController leon)
    {
        if (chainsawExecutionDisabled || Time.time < nextChainsawExecutionAllowedTime)
        {
            return false;
        }

        if (!CanStart(leon, QTEKind.ChainsawExecution, out _))
        {
            return false;
        }

        Vector3 enemyToPlayer = leon.transform.position - transform.position;
        enemyToPlayer.y = 0f;
        float distance = enemyToPlayer.magnitude;
        if (distance <= 0.001f || distance > chainsawExecutionStrategyDistance)
        {
            chainsawExecutionDecisionPassed = false;
            return false;
        }

        if (Vector3.Angle(transform.forward, enemyToPlayer / distance) > chainsawExecutionStrategyFacingAngle)
        {
            chainsawExecutionDecisionPassed = false;
            return false;
        }

        if (chainsawExecutionDecisionPassed)
        {
            return true;
        }

        if (Time.time < nextChainsawExecutionDecisionTime)
        {
            return false;
        }

        float maximumHealth = Mathf.Max(1f, leon.maxHealth);
        float healthRatio = Mathf.Clamp01(leon.currentHealth / maximumHealth);
        float probability;
        if (healthRatio <= chainsawExecutionLowHealthThreshold)
        {
            probability = chainsawExecutionLowHealthProbability;
        }
        else
        {
            probability = chainsawExecutionNormalHealthProbability;
        }

        nextChainsawExecutionDecisionTime = Time.time + Mathf.Max(0.1f, strategyDecisionInterval);
        chainsawExecutionDecisionPassed = UnityEngine.Random.value <= Mathf.Clamp01(probability);
        if (chainsawExecutionDecisionPassed)
        {
            return true;
        }

        nextChainsawExecutionAllowedTime = Time.time + Mathf.Max(0.1f, chainsawExecutionProbabilityRetryDelay);
        return false;
    }

    private int hitWindowState;
    private float hitWindowTimeScale = 1f;

    internal void SetHitWindowClock(int state, float scale)
    {
        hitWindowState = state;
        hitWindowTimeScale = scale > 0f ? scale : 1f;
    }

    private void UpdateBodyTechniqueAnimationWindow()
    {
        if (!enableBodyTechniqueOpportunity || animator == null || activeSessionId != 0 || activeBodyTechniqueSessionId != 0 || !IsAlive || controller == null || controller.CurrentState != VillagerState.Staggered)
        {
            bodyTechniqueAnimationWindowConsumed = false;
            CloseBodyTechniqueOpportunity();
            return;
        }

        AnimatorStateInfo stateInfo = animator.GetCurrentAnimatorStateInfo(0);
        if (animator.IsInTransition(0))
        {
            stateInfo = animator.GetNextAnimatorStateInfo(0);
        }

        bool isLeftLeg = stateInfo.shortNameHash == HashHitLeftLegState;
        bool isRightLeg = stateInfo.shortNameHash == HashHitRightLegState;
        // isStandingStagger（是否站立硬直（动画参数或状态路径的哈希编号））：使用位置：作为 VillagerQTEParticipant.ResolveBodyTechniqueIndex(bool, bool) 的参数、VillagerQTEParticipant.UpdateBodyTechniqueAnimationWindow()。
        bool isStandingStagger = stateInfo.IsTag(BodyTechniqueEntryTag) || stateInfo.shortNameHash == Animator.StringToHash("Stagger_Body_Front") || stateInfo.shortNameHash == Animator.StringToHash("Stagger_Body_Back") || stateInfo.shortNameHash == Animator.StringToHash("Stagger_Body_Left") || stateInfo.shortNameHash == Animator.StringToHash("Stagger_Body_Right") || stateInfo.shortNameHash == Animator.StringToHash("Stagger_Head_Front") || stateInfo.shortNameHash == Animator.StringToHash("Stagger_Head_Back") || stateInfo.shortNameHash == Animator.StringToHash("Stagger_Head_Left") || stateInfo.shortNameHash == Animator.StringToHash("Stagger_Head_Right") || stateInfo.shortNameHash == Animator.StringToHash("Stagger_Heavy_Front") || stateInfo.shortNameHash == Animator.StringToHash("Stagger_Heavy_Back") || stateInfo.shortNameHash == Animator.StringToHash("Stagger_Heavy_Left") || stateInfo.shortNameHash == Animator.StringToHash("Stagger_Heavy_Right");
        bool isSawKneelLeft = controller.missionEnemyType == MissionEnemyType.Sawman && stateInfo.fullPathHash == SawKneelLeft;
        bool isSawKneelRight = controller.missionEnemyType == MissionEnemyType.Sawman && stateInfo.fullPathHash == SawKneelRight;
        bool isSawKneel = isSawKneelLeft || isSawKneelRight;
        if (!isLeftLeg && !isRightLeg && !isStandingStagger && !isSawKneel)
        {
            bodyTechniqueAnimationWindowConsumed = false;
            CloseBodyTechniqueOpportunity();
            return;
        }

        if (isStandingStagger && !controller.CanOpenBodyTechniqueFromCurrentStagger)
        {
            bodyTechniqueAnimationWindowConsumed = false;
            CloseBodyTechniqueOpportunity();
            return;
        }

        float normalizedTime = stateInfo.normalizedTime;
        if (!isSawKneel && hitWindowState == stateInfo.fullPathHash)
        {
            normalizedTime *= hitWindowTimeScale;
        }
        float openTime;
        float closeTime;
        if (isSawKneel)
        {
            EnemyHitAnimationTimingConfig.GetSalvadorKneelWindow(isSawKneelRight, out int kneelTotalFrames, out int kneelOpenFrame, out int kneelCloseFrame);
            openTime = (float)kneelOpenFrame / kneelTotalFrames;
            closeTime = (float)kneelCloseFrame / kneelTotalFrames;
        }
        else if (isStandingStagger)
        {
            openTime = staggerBodyTechniqueOpenNormalizedTime;
            closeTime = staggerBodyTechniqueCloseNormalizedTime;
        }
        else
        {
            openTime = bodyTechniqueOpenNormalizedTime;
            closeTime = bodyTechniqueCloseNormalizedTime;
        }

        if (normalizedTime < openTime)
        {
            CloseBodyTechniqueOpportunity();
            return;
        }

        if (normalizedTime > closeTime)
        {
            bool keepSawmanWindowOpen = controller != null
                && controller.missionEnemyType == MissionEnemyType.Sawman
                && controller.combatModule != null
                && controller.combatModule.ReadCurrentStandingStaggerBodyTechnique
                && Time.time < controller.combatModule.ReadBodyTechniqueWindowEndTime;
            if (keepSawmanWindowOpen)
            {
                if (!bodyTechniqueAnimationWindowConsumed)
                {
                    bodyTechniqueAnimationWindowConsumed = true;
                    OpenBodyTechniqueOpportunity(ResolveBodyTechniqueIndex(isRightLeg, isStandingStagger), bodyTechniqueMinimumWindowDuration);
                }
                return;
            }
            bodyTechniqueAnimationWindowConsumed = false;
            CloseBodyTechniqueOpportunity();
            return;
        }

        if (bodyTechniqueAnimationWindowConsumed)
        {
            return;
        }

        bodyTechniqueAnimationWindowConsumed = true;
        OpenBodyTechniqueOpportunity(ResolveBodyTechniqueIndex(isRightLeg, isStandingStagger), bodyTechniqueMinimumWindowDuration);
    }

    public void OpenBodyTechniqueOpportunity(int techniqueIndex, float minimumDuration)
    {
        if (UsesNativeBodyTechnique || !enableBodyTechniqueOpportunity || activeSessionId != 0
            || activeBodyTechniqueSessionId != 0 || !IsAlive || Time.time < nextBodyTechniqueAllowedTime)
        {
            return;
        }

        bodyTechniqueIndex = Mathf.Clamp(techniqueIndex, 0, 1);
        bodyTechniqueOpportunityOpen = true;
        bodyTechniqueOpportunityExpiresAt = Mathf.Max(bodyTechniqueOpportunityExpiresAt, Time.time + Mathf.Max(0.05f, minimumDuration));
    }

    private int ResolveBodyTechniqueIndex(bool isRightLeg, bool isStandingStagger)
    {
        if (!isStandingStagger)
        {
            if (isRightLeg)
            {
                return 1;
            }
            else
            {
                return 0;
            }
        }

        if (animator == null)
        {
            return 0;
        }

        int direction = animator.GetInteger(HashStaggerDirection);
        if (direction == 3)
        {
            return 1;
        }
        else
        {
            return 0;
        }
    }

    public void CloseBodyTechniqueOpportunity()
    {
        if (activeBodyTechniqueSessionId != 0)
        {
            return;
        }

        bodyTechniqueOpportunityOpen = false;
        bodyTechniqueOpportunityExpiresAt = 0f;
    }

    public bool CanStartBodyTechnique(LeonController leon, out int techniqueIndex, out QTECancelReason reason)
    {
        techniqueIndex = bodyTechniqueIndex;
        bool native = UsesNativeBodyTechnique;
        if (!enableBodyTechniqueOpportunity || Time.time < nextBodyTechniqueAllowedTime)
        {
            reason = QTECancelReason.EnemyUnavailable;
            return false;
        }

        if (native)
        {
            if (Time.timeScale <= 0f || !TryReadNativeBodyTechnique(out _, out techniqueIndex))
            {
                reason = QTECancelReason.EnemyUnavailable;
                return false;
            }
        }
        else if (!bodyTechniqueOpportunityOpen || Time.time > bodyTechniqueOpportunityExpiresAt)
        {
            reason = QTECancelReason.EnemyUnavailable;
            return false;
        }

        if (!IsAvailable || !IsAlive || activeSessionId != 0 || activeBodyTechniqueSessionId != 0 || (controller != null && controller.IsPhaseFourPlagaActive))
        {
            reason = QTECancelReason.EnemyUnavailable;
            return false;
        }

        if (controller == null || controller.CurrentState != VillagerState.Staggered)
        {
            reason = QTECancelReason.EnemyUnavailable;
            return false;
        }

        if (leon == null || leon.currentState == LeonState.Dead || leon.currentState == LeonState.Staggered || leon.currentState == LeonState.QTE || leon.currentState == LeonState.MeleeAttacking)
        {
            reason = QTECancelReason.PlayerUnavailable;
            return false;
        }

        return HasBodyTechniqueApproach(leon, out reason);
    }

    /// <summary>根据是否具备站立硬直背刺条件与可用小刀，动态裁决正面体术允许的最大敌人朝向角，实现 360 度无死区分区及无刀回退。</summary>
    internal static float ResolveBodyTechniqueMaxEnemyFacingAngle(float defaultMaxAngle, bool canStaggerBackstab,
        bool playerHasUsableKnife, float staggerBackstabRearAngle)
    {
        if (canStaggerBackstab && playerHasUsableKnife)
        {
            return Mathf.Clamp(180f - staggerBackstabRearAngle, 0f, defaultMaxAngle);
        }

        return defaultMaxAngle;
    }

    internal bool HasBodyTechniqueApproach(LeonController leon, out QTECancelReason reason)
    {
        Vector3 direction = leon.transform.position - transform.position;
        float height = Mathf.Abs(direction.y);
        direction.y = 0f;
        float distance = direction.magnitude;
        if (distance <= .001f || distance > bodyTechniquePromptDistance || height > 1.25f)
        {
            reason = QTECancelReason.DistanceInvalid;
            return false;
        }

        direction /= distance;
        float enemyFacing = Vector3.Angle(transform.forward, direction);
        float playerFacing = Vector3.Angle(leon.transform.forward, -direction);
        bool canStaggerBackstab = controller != null && controller.CanBeStaggerBackstabbedBy(leon);
        LeonWeaponHandler weaponHandler = leon.GetComponent<LeonWeaponHandler>();
        bool playerHasUsableKnife = weaponHandler != null && weaponHandler.HasUsableKnife();
        float staggerBackstabRearAngle = 95f;
        LeonQTECoordinator coordinator = leon.GetComponent<LeonQTECoordinator>();
        if (coordinator != null && coordinator.config != null)
        {
            staggerBackstabRearAngle = coordinator.config.staggerBackstabRearAngle;
        }

        float maxEnemyFacing = ResolveBodyTechniqueMaxEnemyFacingAngle(bodyTechniqueEnemyFacingAngle,
            canStaggerBackstab, playerHasUsableKnife, staggerBackstabRearAngle);
        if (enemyFacing > maxEnemyFacing || playerFacing > bodyTechniquePlayerFacingAngle)
        {
            reason = QTECancelReason.FacingInvalid;
            return false;
        }

        if (UsesNativeBodyTechnique && !controller.combatModule.HasNativeBodyTechniqueApproach(leon, bodyTechniquePromptDistance))
        {
            reason = QTECancelReason.DistanceInvalid;
            return false;
        }

        reason = QTECancelReason.None;
        return true;
    }

    public bool TryReserveBodyTechnique(int sessionId)
    {
        if (sessionId <= 0 || activeBodyTechniqueSessionId != 0)
        {
            return false;
        }

        if (UsesNativeBodyTechnique)
        {
            if (!CanStartBodyTechnique(controller.Player, out _, out _) || !TryReadNativeBodyTechnique(out ActionHandle action, out _))
            {
                return false;
            }

            consumedNativeBodyReaction = action;
        }
        else if (!bodyTechniqueOpportunityOpen || Time.time > bodyTechniqueOpportunityExpiresAt || !IsAlive
            || activeSessionId != 0 || controller == null || controller.CurrentState != VillagerState.Staggered)
        {
            return false;
        }

        activeBodyTechniqueSessionId = sessionId;
        bodyTechniqueReserved = true;
        bodyTechniqueOpportunityOpen = false;
        bodyTechniqueOpportunityExpiresAt = 0f;
        bodyTechniqueBehaviorWasEnabled = behaviorTree != null && behaviorTree.enabled && behaviorTree.gameObject.activeInHierarchy;
        bodyTechniquePathWasEnabled = pathAgent != null && pathAgent.enabled;
        bodyTechniquePathWasStopped = pathAgent != null && pathAgent.isStopped;
        if (controller != null)
        {
            bodyTechniqueMovementMode = controller.CurrentMovementMode;
        }
        else
        {
            bodyTechniqueMovementMode = EnemyMovementMode.FullyStopped;
        }

        if (animator != null && animator.speed > 0.01f)
        {
            bodyTechniqueAnimatorSpeed = animator.speed;
        }
        else
        {
            bodyTechniqueAnimatorSpeed = 1f;
        }

        if (behaviorTree != null)
        {
            behaviorTree.DisableBehavior();
        }

        global::VillagerController receiverValue16 = controller;
        if (!global::System.Object.ReferenceEquals(receiverValue16, null))
        {
            receiverValue16.StopAndClearMovement();
        }

        global::VillagerController receiverValue17 = controller;
        if (!global::System.Object.ReferenceEquals(receiverValue17, null))
        {
            receiverValue17.SetMovementMode(EnemyMovementMode.FullyStopped);
        }

        global::VillagerController receiverValue18 = controller;
        if (!global::System.Object.ReferenceEquals(receiverValue18, null))
        {
            receiverValue18.BeginQTEGroundLock();
        }

        if (pathAgent != null)
        {
            pathAgent.isStopped = true;
        }

        if (controller != null && controller.combatModule != null)
        {
            int capturedKneel = controller.combatModule.CaptureBodyTechniqueKneelState();
            if (capturedKneel > 0 && animator != null && controller.animationPresenter != null)
            {
                // 跪姿体术预留期间放慢起身尾段推进，防止玩家跑向起脚途中敌人提前站起。
                controller.animationPresenter.SetPlaySpeed(0.12f);
            }
        }

        return true;
    }

    private bool TryReadNativeBodyTechnique(out ActionHandle action, out int techniqueIndex)
    {
        techniqueIndex = 0;
        if (controller.combatModule.TryReadTrappedOpportunity(out action))
        {
            return action != consumedNativeBodyReaction;
        }
        if (!controller.combatModule.TryReadNativeBodyReaction(out NativeBodyReaction reaction, out action)
            || action == consumedNativeBodyReaction || !controller.animationPresenter.IsNativeBodyTechniquePoseReady(reaction))
        {
            return false;
        }

        if (reaction is NativeBodyReaction.HeadStagger or NativeBodyReaction.PerfectParry)
        {
            techniqueIndex = 1;
        }

        return true;
    }

    public void CancelBodyTechnique(int sessionId)
    {
        if (sessionId <= 0 || sessionId != activeBodyTechniqueSessionId)
        {
            return;
        }

        ReleaseBodyTechniqueReservation();
    }

    public bool ApplyBodyTechniqueHit(int sessionId, FullBodyActionType actionType, Transform attacker, out Vector3 hitPoint)
    {
        hitPoint = transform.position + Vector3.up * 1.1f;
        if (sessionId <= 0 || sessionId != activeBodyTechniqueSessionId || !IsAlive)
        {
            return false;
        }

        float actionScale = 1f;
        if (actionType == FullBodyActionType.QTESpinningHookKick)
        {
            actionScale = Mathf.Max(0f, spinningHookDamageMultiplier);
        }
        float damage = DamageResolutionModule.ResolveTechniqueDamage(controller, bodyTechniqueDamage) * actionScale;

        // hitPoint（命中点位置）：使用位置：作为 VillagerController.TakeBodyTechniqueDamage(float, Vector3) 的参数、作为 VillagerQTEParticipant.ApplyBodyTechniqueSplashDamage(float, Vector3, Transform) 的参数、VillagerQTEParticipant.ApplyBodyTechniqueHit(int, FullBodyActionType, Transform)。
        if (attacker != null && UsesNativeBodyTechnique)
        {
            Vector3 separation = transform.position - attacker.position;
            if (Vector3.ProjectOnPlane(separation, Vector3.up).sqrMagnitude > 1.60f * 1.60f
                || !controller.combatModule.HasNativeBodyTechniqueApproach(controller.Player, 1.60f))
            {
                return false;
            }
        }
        if (actionType == FullBodyActionType.QTERightCutKick)
        {
            hitPoint = transform.position + Vector3.up * 0.75f;
        }

        if (animator != null && controller != null && controller.animationPresenter != null)
        {
            float restoredSpeed = 1f;
            if (!Mathf.Approximately(bodyTechniqueAnimatorSpeed, 0f))
            {
                restoredSpeed = bodyTechniqueAnimatorSpeed;
            }
            controller.animationPresenter.SetPlaySpeed(restoredSpeed);
        }

        global::VillagerController receiverValue19 = controller;
        if (!global::System.Object.ReferenceEquals(receiverValue19, null))
        {
            receiverValue19.StopAndClearMovement();
        }

        global::VillagerController receiverValue20 = controller;
        if (!global::System.Object.ReferenceEquals(receiverValue20, null))
        {
            receiverValue20.SetMovementMode(EnemyMovementMode.FullyStopped);
        }

        // 先锁定跪姿状态并释放体术控制锁（使 IsQTEControlled 归零），确保随后的伤害若直接致死，
        // BeginDeath() 内的运动授权能够正确签发 MotionSource.Death 凭证而非 MotionSource.PairedActionAction；
        // 行为树与寻路仍保持暂停，直至击飞/击退凭证建立后再恢复，避免行为树抢先覆写运动模式。
        if (!global::System.Object.ReferenceEquals(controller, null) && controller.combatModule != null)
        {
            controller.combatModule.CaptureBodyTechniqueKneelState();
        }
        bool releasedReservation = ReleaseBodyTechniqueControlLock(out int releasedSessionId);

        global::VillagerController receiverValue21 = controller;
        if (!global::System.Object.ReferenceEquals(receiverValue21, null))
        {
            CombatEventDispatcher.PublishEnemyDamageContext(receiverValue21, 2, 3);
            receiverValue21.TakeBodyTechniqueDamage(damage, hitPoint);
        }

        if (attacker != null)
        {
            ChapterOneEffects.TryPlay(ChapterOneEffect.KickImpact, hitPoint, attacker.forward);
        }
        float travelScale = 1f;
        if (actionType == FullBodyActionType.QTESpinningHookKick)
        {
            travelScale = 1.2f;
        }
        Vector3 kickDirection = ResolveBodyTechniqueKnockbackDirection(attacker, transform.position);
        if (attacker != null && actionType == FullBodyActionType.QTERightCutKick)
        {
            kickDirection = Vector3.ProjectOnPlane(kickDirection - attacker.right * .8f, Vector3.up).normalized;
        }
        Vector3 virtualContactSource = transform.position - kickDirection;
        bool nativeKnockdownStarted = false;
        if (attacker != null && controller != null && controller.combatModule != null)
        {
            nativeKnockdownStarted = controller.combatModule.TryBeginBodyTechniqueKnockdown(virtualContactSource, travelScale);
        }
        if (!nativeKnockdownStarted)
        {
            ApplyBodyTechniqueKnockback(attacker, kickDirection);
        }
        if (releasedReservation)
        {
            RestoreBodyTechniqueRuntimeSystems(releasedSessionId);
        }
        ApplyBodyTechniqueSplashDamage(actionScale, hitPoint, attacker);
        return true;
    }

    private void ApplyBodyTechniqueKnockback(Transform attacker, Vector3 direction = default)
    {
        if (!enableBodyTechniqueKnockback || controller == null || bodyTechniqueKnockbackDistance <= 0f)
        {
            return;
        }

        // direction（方向）：保存 VillagerQTEParticipant.ResolveBodyTechniqueKnockbackDirection(Transform, Vector3) 的返回结果，供当前步骤使用。使用位置：作为 VillagerController.BeginExternalKnockback(Vector3, float, float) 的参数。
        if (direction.sqrMagnitude <= .001f)
        {
            direction = ResolveBodyTechniqueKnockbackDirection(attacker, transform.position);
        }
        float effectiveDistance = Mathf.Max(bodyTechniqueKnockbackDistance, 1.55f);
        float effectiveDuration = Mathf.Max(bodyTechniqueKnockbackDuration, 0.45f);
        controller.BeginExternalKnockback(direction, effectiveDistance, effectiveDuration);
    }

    private Vector3 ResolveBodyTechniqueKnockbackDirection(Transform attacker, Vector3 targetPosition)
    {
        Vector3 direction = Vector3.zero;
        if (attacker != null)
        {
            direction = targetPosition - attacker.position;
            direction.y = 0f;
            Vector3 forward = attacker.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude > 0.0001f)
            {
                forward.Normalize();
                if (direction.sqrMagnitude <= 0.0001f || Vector3.Dot(direction.normalized, forward) < 0.2f)
                {
                    direction = forward;
                }
            }
        }

        if (direction.sqrMagnitude <= 0.0001f)
        {
            direction = -transform.forward;
        }

        direction.y = 0f;
        if (direction.sqrMagnitude > 0.0001f)
        {
            return direction.normalized;
        }
        else
        {
            return Vector3.forward;
        }
    }

    // 仅在被摔出的身体经过时触发，沿用现有倒地与位移审批。
    internal static void ReceiveThrowImpact(VillagerController actor, Vector3 direction, bool direct, float damage)
    {
        Vector3 source = actor.transform.position - direction;
        if (direct && actor.combatModule.TryBeginDominoKnockdown(source, direction, .85f, 1, damage))
        {
            return;
        }
        Vector3 point = actor.transform.position + Vector3.up;
        actor.TakeHeavyFrontDamage(damage, point);
        if (actor.IsDead)
        {
            return;
        }
        actor.combatModule.BeginStandingRecoil(false, "挣脱撞击");
        actor.BeginExternalKnockback(direction, .38f, .22f);
    }

    private void ApplyBodyTechniqueSplashDamage(float actionScale, Vector3 mainHitPoint, Transform attacker)
    {
        if (!enableBodyTechniqueSplashDamage || bodyTechniqueSplashRadius <= 0f || bodyTechniqueSplashDamageMultiplier <= 0f || bodyTechniqueSplashMaxTargets == 0)
        {
            return;
        }

        Vector3 center = transform.position;
        Vector3 attackForward;
        if (attacker != null)
        {
            attackForward = attacker.forward;
        }
        else
        {
            attackForward = transform.forward;
        }

        attackForward.y = 0f;
        if (attackForward.sqrMagnitude <= 0.0001f)
        {
            attackForward = transform.forward;
        }

        attackForward.Normalize();
        float radiusSqr = bodyTechniqueSplashRadius * bodyTechniqueSplashRadius;
        float halfAngle = bodyTechniqueSplashAngle * 0.5f;
        float splashScale = actionScale * bodyTechniqueSplashDamageMultiplier;
        int appliedCount = 0;
        VillagerQTEParticipant[] candidates = FindObjectsByType<VillagerQTEParticipant>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var candidate in candidates)
        {
            if (candidate == null || candidate == this || !candidate.IsAlive || candidate.controller == null)
            {
                continue;
            }

            Vector3 offset = candidate.transform.position - center;
            float height = Mathf.Abs(offset.y);
            offset.y = 0f;
            if (height > 1.4f || offset.sqrMagnitude <= 0.0001f || offset.sqrMagnitude > radiusSqr)
            {
                continue;
            }

            Vector3 direction = offset.normalized;
            if (halfAngle > 0f && Vector3.Angle(attackForward, direction) > halfAngle)
            {
                continue;
            }

            Vector3 hitPoint = Vector3.Lerp(candidate.transform.position + Vector3.up * 1.1f, mainHitPoint, 0.25f);
            candidate.controller.StopAndClearMovement();
            candidate.controller.SetMovementMode(EnemyMovementMode.FullyStopped);
            float splashDamage = DamageResolutionModule.ResolveTechniqueDamage(candidate.controller, bodyTechniqueDamage) * splashScale;
            CombatEventDispatcher.PublishEnemyDamageContext(candidate.controller, CombatEventDispatcher.TechniqueSplashCode, 3);
            candidate.controller.TakeHeavyFrontDamage(splashDamage, hitPoint);
            float proximity = 1f - Mathf.Clamp01(offset.magnitude / bodyTechniqueSplashRadius);
            float travelScale = Mathf.Lerp(.7f, .9f, proximity);
            Vector3 source = candidate.transform.position - direction;
            if (!candidate.controller.combatModule.TryBeginBodyTechniqueKnockdown(source, travelScale)
                && enableBodyTechniqueKnockback && bodyTechniqueSplashKnockbackDistance > 0f)
            {
                candidate.controller.BeginExternalKnockback(direction, bodyTechniqueSplashKnockbackDistance, bodyTechniqueSplashKnockbackDuration);
            }

            ChapterOneEffects.TryPlay(ChapterOneEffect.KickImpact, hitPoint, direction);

            appliedCount++;
            if (bodyTechniqueSplashMaxTargets > 0 && appliedCount >= bodyTechniqueSplashMaxTargets)
            {
                break;
            }
        }
    }

    public bool TryStartLegBiteFromAI(LeonController leon)
    {
        if (controller == null || !controller.IsCombatEngaged || !CanAttemptLegBite(leon) || EnemyAIManager.Instance == null || !EnemyAIManager.Instance.TryAcquireQTEReservation(controller, QTEKind.LegBite))
        {
            return false;
        }

        LeonQTECoordinator coordinator = leon.GetComponent<LeonQTECoordinator>();
        if (coordinator == null)
        {
            RecordQTERejection(QTECancelReason.ResourceMissing, QTEKind.LegBite);
            EnemyAIManager.Instance.CompleteQTEAttempt(controller, QTEKind.LegBite, false);
            return false;
        }

        bool started = coordinator.TryStart(QTEKind.LegBite, this, out _);
        if (!started)
        {
            RecordQTERejection(coordinator.LastRejectionReason, QTEKind.LegBite);
        }

        EnemyAIManager.Instance.CompleteQTEAttempt(controller, QTEKind.LegBite, started);
        return started;
    }

    public void RecordFrontGrabRejection(QTECancelReason reason)
    {
        RecordQTERejection(reason);
    }

    public void RecordQTERejection(QTECancelReason reason)
    {
        RecordQTERejection(reason, QTEKind.FrontGrab);
    }

    public void RecordQTERejection(QTECancelReason reason, QTEKind kind)
    {
        strategyDecisionPassed = false;
        rearStrategyDecisionPassed = false;
        if (kind == QTEKind.ChainsawExecution)
        {
            chainsawExecutionDecisionPassed = false;
        }

        if (reason == QTECancelReason.ResourceMissing || reason == QTECancelReason.UnsupportedKind)
        {
            if (kind == QTEKind.LegBite)
            {
                legBiteDisabled = true;
            }
            else if (kind == QTEKind.ChainsawExecution)
            {
                chainsawExecutionDisabled = true;
            }
            else
            {
                frontGrabDisabled = true;
            }

            Debug.LogWarning($"村民快速反应事件缺少必要资源或类型配置错误，" + $"已禁用本次生命周期内的对应资格：{kind}。", this);
            return;
        }

        float delay;
        if (reason == QTECancelReason.GlobalSessionBusy)
        {
            delay = globalBusyRetryDelay;
        }
        else
        {
            delay = rejectionRetryDelay;
        }

        if (kind == QTEKind.LegBite)
        {
            nextLegBiteAllowedTime = Mathf.Max(nextLegBiteAllowedTime, Time.time + delay);
            return;
        }

        if (kind == QTEKind.ChainsawExecution)
        {
            nextChainsawExecutionAllowedTime = Mathf.Max(nextChainsawExecutionAllowedTime, Time.time + delay);
            return;
        }

        nextFrontGrabAllowedTime = Mathf.Max(nextFrontGrabAllowedTime, Time.time + delay);
        nextStrategyDecisionTime = nextFrontGrabAllowedTime;
        nextRearStrategyDecisionTime = nextFrontGrabAllowedTime;
    }

    private bool preserveSurvivorStaggerOnRelease;

    public void BeginPairedSurvivorStagger(float blendSeconds = 0.14f)
    {
        if (!IsAlive)
        {
            return;
        }

        preserveSurvivorStaggerOnRelease = true;
        if (controller != null && controller.combatModule != null)
        {
            controller.combatModule.BeginPairedSurvivorStagger(blendSeconds);
        }
    }

    public bool CanCommitPairedKnifeDamage
    {
        get
        {
            return controller != null && controller.combatModule != null;
        }
    }

    public bool TryReadPairedSurvivorFollowUpClip(out AnimationClip followUpClip)
    {
        if (controller != null && controller.combatModule != null)
        {
            followUpClip = controller.combatModule.SalvadorFaceDownRiseClip;
            return followUpClip != null;
        }

        followUpClip = null;
        return false;
    }

    public void ContinueAssassinationDeath(RE4.ChapterOne.ChapterOnePairMotion.Track enemyTrack, float startTime, float endTime)
    {
        if (controller != null && controller.combatModule != null)
        {
            controller.combatModule.ContinueAssassinationDeath(enemyTrack, startTime, endTime);
        }
    }

    public void CommitPairedKnifeDamage(float damage, Vector3 point)
    {
        if (controller != null && controller.combatModule != null)
        {
            controller.combatModule.CommitPairedKnifeDamage(damage, point);
        }
    }

    public bool TryReadChainsawWarning(out GameArchitecture.EnemyAttackWarningSnapshot warning)
    {
        if (controller != null && controller.combatModule != null)
        {
            return controller.combatModule.TryReadChainsawWarning(out warning);
        }

        warning = default;
        return false;
    }

    public bool SubmitChainsawDefense(LeonController attacker, GameArchitecture.ActionHandle action)
    {
        if (controller != null && controller.combatModule != null)
        {
            return controller.combatModule.SubmitChainsawDefense(attacker, action);
        }

        return false;
    }

    internal bool BeginPairedSurvivorContinuation(RE4.ChapterOne.ChapterOnePairMotion.Track enemyTrack, float startTime, AnimationClip followUpRiseClip = null)
    {
        if (!IsAlive || controller == null || controller.combatModule == null)
        {
            return false;
        }

        return controller.combatModule.BeginPairedSurvivorContinuation(enemyTrack, startTime, followUpRiseClip);
    }

    public bool TryAcquire(int sessionId, QTEKind kind)
    {
        if (sessionId <= 0 || activeSessionId != 0 || !IsAlive || isDeactivate || !isActiveAndEnabled)
        {
            return false;
        }

        if (kind == QTEKind.PlagaSwallow)
        {
            jawMutation = GetComponent<IEnemyLethalMutationInterceptor>();
            if (!controller.OfferingJawCapture || jawMutation == null || !jawMutation.BeginJawPair(sessionId))
            {
                jawMutation = null;
                return false;
            }
        }
        activeSessionId = sessionId;
        activeKind = kind;
        released = false;
        preserveAssassinationDeathPose = false;
        preserveSurvivorStaggerOnRelease = false;
        currentAction = EnemyQTEAction.None;
        outgoingAction = EnemyQTEAction.None;
        currentEntrySequence = 0;
        outgoingEntrySequence = 0;
        entryBound = false;
        actionCompleted = false;
        endRequested = false;
        strategyDecisionPassed = false;
        rearStrategyDecisionPassed = false;
        chainsawExecutionDecisionPassed = false;
        nextChainsawExecutionDecisionTime = Time.time + strategyDecisionInterval;
        nextStrategyDecisionTime = Time.time + strategyDecisionInterval;
        nextRearStrategyDecisionTime = nextStrategyDecisionTime;
        if (kind == QTEKind.GroundFinisher && controller != null && controller.combatModule != null)
        {
            controller.combatModule.SuspendNativeCombatForGroundFinisher();
        }
        if ((kind == QTEKind.FrontGrab || kind == QTEKind.RearBiteNeck || kind == QTEKind.LegBite || kind == QTEKind.ChainsawExecution)
            && controller != null && controller.perceptionModule != null)
        {
            controller.perceptionModule.MarkPersonallyDetectedPlayer();
        }
        global::VillagerController receiverValue26 = controller;
        if (!global::System.Object.ReferenceEquals(receiverValue26, null))
        {
            global::EnemyActionCoordinator receiverValue27 = receiverValue26.actionCoordinator;
            if (!global::System.Object.ReferenceEquals(receiverValue27, null))
            {
                receiverValue27.RevokePreviousAnimationCallback();
            }
        }

        behaviorWasEnabled = behaviorTree != null && behaviorTree.enabled && behaviorTree.gameObject.activeInHierarchy;
        pathAgentWasEnabled = pathAgent != null && pathAgent.enabled;
        pathAgentWasStopped = pathAgent != null && pathAgent.isStopped;
        animatorApplyRootMotion = animator != null && animator.applyRootMotion;
        if (animator != null)
        {
            qteAnimatorSpeed = animator.speed;
            // 瞬时命中停顿不能变成整段配对结束后的永久播放速度。
            if (qteAnimatorSpeed <= 0f)
            {
                qteAnimatorSpeed = 1f;
            }
        }
        else
        {
            qteAnimatorSpeed = 1f;
        }

        if (qteLayerIndex >= 0)
        {
            qteLayerWeight = animator.GetLayerWeight(qteLayerIndex);
        }
        else
        {
            qteLayerWeight = 0f;
        }

        if (controller != null)
        {
            movementMode = controller.CurrentMovementMode;
        }
        else
        {
            movementMode = EnemyMovementMode.FullyStopped;
        }

        if (body != null)
        {
            bodyWasKinematic = body.isKinematic;
            bodyUsedGravity = body.useGravity;
            bodyConstraints = body.constraints;
        }

        if (behaviorTree != null)
        {
            behaviorTree.DisableBehavior();
        }

        global::VillagerController receiverValue31 = controller;
        if (!global::System.Object.ReferenceEquals(receiverValue31, null))
        {
            receiverValue31.StopAndClearMovement();
        }

        global::VillagerController receiverValue32 = controller;
        if (!global::System.Object.ReferenceEquals(receiverValue32, null))
        {
            receiverValue32.SetMovementMode(EnemyMovementMode.FullyStopped);
        }

        global::VillagerController receiverValue33 = controller;
        if (!global::System.Object.ReferenceEquals(receiverValue33, null))
        {
            receiverValue33.BeginQTEGroundLock();
        }

        if (pathAgent != null)
        {
            pathAgent.isStopped = true;
            pathAgent.enabled = false;
        }

        if (animator != null)
        {
            controller.animationPresenter.SetRootMotion(false);
            controller.animationPresenter.SetIntegerValue(HashQTEAction, 0);
            StopQTEEntryLayerBlend();
            if (qteLayerIndex >= 0)
            {
                controller.animationPresenter.SetLayerWeightValue(qteLayerIndex, 0f);
            }
        }

        if (body != null)
        {
            body.isKinematic = true;
            body.useGravity = false;
            body.constraints = RigidbodyConstraints.FreezeAll;
        }

        return true;
    }

    internal void RecordNativePairResult(int sessionId, bool escaped)
    {
        if (sessionId == activeSessionId && !released)
        {
            currentAction = EnemyQTEAction.Failure;
            if (escaped)
            {
                currentAction = EnemyQTEAction.Success;
            }
        }
    }

    public bool BeginAction(int sessionId, EnemyQTEAction action)
    {
        if (sessionId != activeSessionId || released || animator == null)
        {
            return false;
        }

        if (!IsLegalTransition(currentAction, action))
        {
            return false;
        }

        if (currentAction != EnemyQTEAction.None && (!entryBound || !actionCompleted))
        {
            return false;
        }

        bool isEntryAction = currentAction == EnemyQTEAction.None && action == EnemyQTEAction.Enter;
        outgoingAction = currentAction;
        outgoingEntrySequence = currentEntrySequence;
        currentAction = action;
        currentEntrySequence = 0;
        entryBound = false;
        actionCompleted = false;
        endRequested = false;
        controller.animationPresenter.SetIntegerValue(HashQTEAction, (int)action);
        if (isEntryAction && qteLayerIndex >= 0)
        {
            // 直接进入目标片段，彻底绕过空状态到入口状态的固定时长过渡。
            StopQTEEntryLayerBlend();
            controller.animationPresenter.SetLayerWeightValue(qteLayerIndex, 0f);
            controller.animationPresenter.PlayState(HashQTEEnterState, qteLayerIndex, 0f);
            qteEntryLayerBlendRoutine = StartCoroutine(BlendQTEEntryLayer(sessionId));
        }
        else if (qteLayerIndex >= 0)
        {
            StopQTEEntryLayerBlend();
            controller.animationPresenter.SetLayerWeightValue(qteLayerIndex, 1f);
        }

        return true;
    }

    public bool EndAction(int sessionId)
    {
        if (sessionId != activeSessionId || released || animator == null)
        {
            return false;
        }

        if (currentAction != EnemyQTEAction.Success && currentAction != EnemyQTEAction.Failure)
        {
            return false;
        }

        if (!entryBound || !actionCompleted || endRequested)
        {
            return false;
        }

        endRequested = true;
        StopQTEEntryLayerBlend();
        if (preserveAssassinationDeathPose)
        {
            // 刺杀目标已经由配对动画完成倒地，不能把覆盖层降为零。
            // 否则动画器会在下一次求值时短暂露出基础层站姿，随后
            // 又被死亡保姿逻辑恢复，形成一帧腿部抽跳。
            controller.animationPresenter.SetLayerWeightValue(qteLayerIndex, 1f);
            global::System.Action<int, global::EnemyQTEAction, int, bool> receiverValue34 = ActionExited;
            if (!global::System.Object.ReferenceEquals(receiverValue34, null))
            {
                receiverValue34.Invoke(activeSessionId, currentAction, currentEntrySequence, true);
            }

            return true;
        }

        if (activeKind == QTEKind.LegBite && controller != null && controller.HasPendingCrawl)
        {
            controller.ForceCrawlPoseAfterQTE();
            controller.animationPresenter.SetBoolean(HashIsCrawl, true);
            controller.animationPresenter.SetBoolean(HashATK, false);
        }

        controller.animationPresenter.SetIntegerValue(HashQTEAction, 0);
        // 同时将 Override 层权重置零，避免 QTE→Empty 的 0.05s 混合期间
        // QTE 站立姿势与基础层爬行动画混合产生"一帧站起来"的视觉。
        // OnStateExit 仍会正常触发（Unity 不论层权重都处理状态机转换）。
        if (qteLayerIndex >= 0)
        {
            controller.animationPresenter.SetLayerWeightValue(qteLayerIndex, 0f);
        }

        if (activeKind == QTEKind.LegBite && controller != null && controller.HasPendingCrawl)
        {
            controller.ForceCrawlPoseAfterQTE();
        }

        return true;
    }

    public void Release(int sessionId)
    {
        if (sessionId != activeSessionId || released)
        {
            return;
        }

        if (controller != null && controller.IsDead)
        {
            ForceExitQTEForDeath(sessionId);
            return;
        }

        EnemyQTEAction completedAction = currentAction;
        bool wasLegBite = activeKind == QTEKind.LegBite;
        bool needsGroundRecovery = activeKind == QTEKind.RearGrab && completedAction == EnemyQTEAction.Success;
        bool wasChainsawExecution = activeKind == QTEKind.ChainsawExecution;
        bool shouldRestoreCrawlPose = wasLegBite && controller != null && controller.HasPendingCrawl;
        released = true;
        StopQTEEntryLayerBlend();
        if (animator != null)
        {
            if (shouldRestoreCrawlPose)
            {
                global::VillagerController receiverValue35 = controller;
                if (!global::System.Object.ReferenceEquals(receiverValue35, null))
                {
                    receiverValue35.ForceCrawlPoseAfterQTE();
                }

                controller.animationPresenter.SetBoolean(HashIsCrawl, true);
                controller.animationPresenter.SetBoolean(HashATK, false);
            }

            controller.animationPresenter.SetIntegerValue(HashQTEAction, 0);
            if (qteLayerIndex >= 0)
            {
                controller.animationPresenter.SetLayerWeightValue(qteLayerIndex, qteLayerWeight);
            }

            controller.animationPresenter.SetRootMotion(animatorApplyRootMotion);
            controller.animationPresenter.SetPlaySpeed(qteAnimatorSpeed);
        }

        if (body != null)
        {
            body.isKinematic = bodyWasKinematic;
            body.useGravity = bodyUsedGravity;
            body.constraints = bodyConstraints;
        }

        global::VillagerController receiverValue36 = controller;
        if (!global::System.Object.ReferenceEquals(receiverValue36, null))
        {
            receiverValue36.EndQTEGroundLock();
        }

        if (shouldRestoreCrawlPose)
        {
            global::VillagerController receiverValue37 = controller;
            if (!global::System.Object.ReferenceEquals(receiverValue37, null))
            {
                receiverValue37.ForceCrawlPoseAfterQTE();
            }
        }

        // 必须在恢复移动模式和启用行为树之前清除动画覆盖，
        // 因为恢复原始 AnimatorController 会重置 Animator 状态机（Base Layer 回到 Locomotion，
        // IsCrawl 等参数重置为默认值）。清除后立即恢复爬行参数，确保行为树启用时
        // Animator 已处于正确的爬行状态，避免 BeginCrawlAttack 同时设置 ATK=true 和 IsCrawl=true
        // 时 Locomotion 的 Attack 转换（排在 Crawl 转换前面）先触发导致站立攻击。
        ClearAnimationVariant();
        if (preserveSurvivorStaggerOnRelease && controller != null && !controller.IsDead && controller.combatModule != null)
        {
            controller.combatModule.MaintainPairedSurvivorStaggerState(true);
        }
        if (shouldRestoreCrawlPose)
        {
            global::VillagerController receiverValue38 = controller;
            if (!global::System.Object.ReferenceEquals(receiverValue38, null))
            {
                receiverValue38.ForceCrawlPoseAfterQTE();
            }
        }

        if (CanRestoreIntelligence && !keepAIDisabledForIsolatedTest)
        {
            if (!preserveSurvivorStaggerOnRelease)
            {
                controller.SetMovementMode(movementMode);
            }
            if (shouldRestoreCrawlPose)
            {
                controller.animationPresenter.SetBoolean(HashIsCrawl, true);
                controller.animationPresenter.SetBoolean(HashATK, false);
                controller.SetMovementMode(EnemyMovementMode.CrawlCodeDriven);
                controller.ForceCrawlPoseAfterQTE();
            }
        }

        if (pathAgent != null)
        {
            if (keepAIDisabledForIsolatedTest)
            {
                pathAgent.isStopped = true;
                pathAgent.enabled = false;
            }
            else if (CanRestoreIntelligence)
            {
                pathAgent.enabled = pathAgentWasEnabled;
                if (pathAgentWasEnabled)
                {
                    pathAgent.isStopped = pathAgentWasStopped;
                }
            }
        }

        if (behaviorTree != null && behaviorWasEnabled && CanRestoreIntelligence && !keepAIDisabledForIsolatedTest)
        {
            behaviorTree.EnableBehavior();
        }

        if (!isDeactivate && keepAIDisabledForIsolatedTest)
        {
            SuspendAIForIsolatedTest();
        }

        float cooldown;
        if (completedAction == EnemyQTEAction.Success)
        {
            if (wasLegBite)
            {
                cooldown = legBiteSuccessCooldown;
            }
            else
            {
                if (wasChainsawExecution)
                {
                    cooldown = chainsawExecutionSuccessCooldown;
                }
                else
                {
                    cooldown = successCooldown;
                }
            }
        }
        else
        {
            if (completedAction == EnemyQTEAction.Failure)
            {
                if (wasLegBite)
                {
                    cooldown = legBiteFailureCooldown;
                }
                else
                {
                    if (wasChainsawExecution)
                    {
                        cooldown = chainsawExecutionFailureCooldown;
                    }
                    else
                    {
                        cooldown = failureCooldown;
                    }
                }
            }
            else
            {
                if (wasLegBite)
                {
                    cooldown = legBiteCancelledCooldown;
                }
                else
                {
                    if (wasChainsawExecution)
                    {
                        cooldown = chainsawExecutionCancelledCooldown;
                    }
                    else
                    {
                        cooldown = cancelledCooldown;
                    }
                }
            }
        }

        if (wasLegBite)
        {
            nextLegBiteAllowedTime = Time.time + cooldown;
        }
        else if (wasChainsawExecution)
        {
            nextChainsawExecutionAllowedTime = Time.time + cooldown;
        }
        else
        {
            nextFrontGrabAllowedTime = Time.time + cooldown;
            nextStrategyDecisionTime = nextFrontGrabAllowedTime;
            nextRearStrategyDecisionTime = nextFrontGrabAllowedTime;
        }

        strategyDecisionPassed = false;
        rearStrategyDecisionPassed = false;
        chainsawExecutionDecisionPassed = false;
        activeSessionId = 0;
        activeKind = QTEKind.FrontGrab;
        currentAction = EnemyQTEAction.None;
        outgoingAction = EnemyQTEAction.None;
        currentEntrySequence = 0;
        outgoingEntrySequence = 0;
        entryBound = false;
        actionCompleted = false;
        endRequested = false;
        if (CanRestoreIntelligence && !keepAIDisabledForIsolatedTest && !shouldRestoreCrawlPose)
        {
            if (sawKnifeHitSession == sessionId)
            {
                // 存活转重硬直时需要保留这次受击状态与 HIT=true，只有非保活分支才提前消费受击。
                sawKnifeHitSession = 0;
                if (!preserveSurvivorStaggerOnRelease)
                {
                    controller.combatModule.ConsumeHit();
                }
            }
            controller.ResumeAfterQTE(needsGroundRecovery);
        }
    }

    public bool PrepareAssassinationDeathPose(int sessionId)
    {
        bool allowedKind = activeKind == QTEKind.KnifeAssassination
            || activeKind == QTEKind.GroundFinisher
            || activeKind == QTEKind.FrontGrab;
        if (sessionId != activeSessionId || released || !allowedKind || animator == null)
        {
            return false;
        }

        if (activeKind != QTEKind.FrontGrab && qteLayerIndex < 0)
        {
            return false;
        }

        preserveAssassinationDeathPose = true;
        StopQTEEntryLayerBlend();
        controller.animationPresenter.SetBoolean(HashHIT, false);
        controller.animationPresenter.SetBoolean(HashATK, false);
        controller.animationPresenter.SetBoolean(HashDIE, false);
        if (qteLayerIndex >= 0)
        {
            controller.animationPresenter.SetLayerWeightValue(qteLayerIndex, 1f);
        }
        return true;
    }

    internal void CancelAssassinationDeathPose(int sessionId)
    {
        if (sessionId == activeSessionId)
        {
            preserveAssassinationDeathPose = false;
        preserveSurvivorStaggerOnRelease = false;
        }
    }

    public void ForceExitQTEForDeath(int sessionId)
    {
        if (sessionId > 0 && activeSessionId != 0 && sessionId != activeSessionId)
        {
            return;
        }

        bool hadActiveSession = activeSessionId != 0;
        bool keepAssassinationPose = preserveAssassinationDeathPose && animator != null && qteLayerIndex >= 0;
        released = true;
        StopQTEEntryLayerBlend();
        if (animator != null)
        {
            controller.animationPresenter.SetBoolean(HashHIT, false);
            controller.animationPresenter.SetBoolean(HashATK, false);
            controller.animationPresenter.SetBoolean(HashDIE, !keepAssassinationPose);
            if (keepAssassinationPose)
            {
                // 保留配对层，让刺杀片段自然播到最终倒地姿势。
                // 这里若立刻冻结会截断脚部根位移，导致刺入瞬间双脚异常。
                controller.animationPresenter.SetLayerWeightValue(qteLayerIndex, 1f);
                controller.animationPresenter.SetRootMotion(false);
                controller.animationPresenter.SetPlaySpeed(0f);
            }
            else
            {
                controller.animationPresenter.SetIntegerValue(HashQTEAction, 0);
                if (qteLayerIndex >= 0)
                {
                    controller.animationPresenter.SetLayerWeightValue(qteLayerIndex, 0f);
                }

                // 调用前缓存的控制器的动画显示器。
                global::EnemyAnimationAdapter callReceiver48 = controller.animationPresenter;
                bool selectedValue47;
                if (controller != null)
                {
                    selectedValue47 = controller.useRootMotion;
                }
                else
                {
                    selectedValue47 = animatorApplyRootMotion;
                }

                callReceiver48.SetRootMotion(selectedValue47);
            }
        }

        if (hadActiveSession && body != null)
        {
            body.isKinematic = bodyWasKinematic;
            body.useGravity = bodyUsedGravity;
            body.constraints = bodyConstraints;
        }

        global::VillagerController receiverValue49 = controller;
        if (!global::System.Object.ReferenceEquals(receiverValue49, null))
        {
            receiverValue49.EndQTEGroundLock();
        }

        if (!keepAssassinationPose)
        {
            ClearAnimationVariant();
        }

        if (animator != null)
        {
            controller.animationPresenter.SetBoolean(HashHIT, false);
            controller.animationPresenter.SetBoolean(HashATK, false);
            controller.animationPresenter.SetBoolean(HashDIE, !keepAssassinationPose);
            if (keepAssassinationPose)
            {
                controller.animationPresenter.SetLayerWeightValue(qteLayerIndex, 1f);
            }
            else
            {
                controller.animationPresenter.SetIntegerValue(HashQTEAction, 0);
                if (qteLayerIndex >= 0)
                {
                    controller.animationPresenter.SetLayerWeightValue(qteLayerIndex, 0f);
                }
            }
        }

        if (pathAgent != null)
        {
            pathAgent.isStopped = true;
            pathAgent.enabled = false;
        }

        if (behaviorTree != null)
        {
            behaviorTree.DisableBehavior();
        }

        activeSessionId = 0;
        activeKind = QTEKind.FrontGrab;
        currentAction = EnemyQTEAction.None;
        outgoingAction = EnemyQTEAction.None;
        currentEntrySequence = 0;
        outgoingEntrySequence = 0;
        entryBound = false;
        actionCompleted = false;
        endRequested = false;
        if (!keepAssassinationPose)
        {
            preserveAssassinationDeathPose = false;
        preserveSurvivorStaggerOnRelease = false;
        }
    }

    public void NotifyBiteContactFromAnimation()
    {
        if (activeSessionId == 0 || currentAction != EnemyQTEAction.Failure)
        {
            return;
        }

        global::System.Action<int> receiverValue50 = BiteContact;
        if (!global::System.Object.ReferenceEquals(receiverValue50, null))
        {
            receiverValue50.Invoke(activeSessionId);
        }
    }

    public void NotifyAssassinationContactFromAnimation()
    {
        if (activeSessionId == 0 || activeKind != QTEKind.KnifeAssassination || (currentAction != EnemyQTEAction.Enter && currentAction != EnemyQTEAction.Success))
        {
            return;
        }

        global::System.Action<int> receiverValue51 = AssassinationContact;
        if (!global::System.Object.ReferenceEquals(receiverValue51, null))
        {
            receiverValue51.Invoke(activeSessionId);
        }
    }

    private bool ReleaseBodyTechniqueControlLock(out int releasedSessionId)
    {
        if (!bodyTechniqueReserved)
        {
            activeBodyTechniqueSessionId = 0;
            releasedSessionId = 0;
            return false;
        }

        releasedSessionId = activeBodyTechniqueSessionId;
        bodyTechniqueReserved = false;
        activeBodyTechniqueSessionId = 0;
        bodyTechniqueOpportunityOpen = false;
        bodyTechniqueOpportunityExpiresAt = 0f;
        nextBodyTechniqueAllowedTime = Time.time + bodyTechniqueCooldown;

        global::VillagerController receiverValue54 = controller;
        if (!global::System.Object.ReferenceEquals(receiverValue54, null))
        {
            receiverValue54.EndQTEGroundLock();
        }

        return true;
    }

    private void RestoreBodyTechniqueRuntimeSystems(int releasedSessionId)
    {
        if (animator != null && controller != null && controller.animationPresenter != null)
        {
            global::EnemyAnimationAdapter callReceiver53 = controller.animationPresenter;
            float selectedValue52;
            if (Mathf.Approximately(bodyTechniqueAnimatorSpeed, 0f))
            {
                selectedValue52 = 1f;
            }
            else
            {
                selectedValue52 = bodyTechniqueAnimatorSpeed;
            }

            callReceiver53.SetPlaySpeed(selectedValue52);
        }

        if (CanRestoreIntelligence && controller != null)
        {
            bool hasNativeCombat = controller.combatModule != null && controller.combatModule.NativeCombatActive;
            bool preserveCombatReactionMode = controller.IsDead
                || controller.CurrentState == VillagerState.Staggered
                || controller.CurrentState == VillagerState.Crawl
                || controller.OwnsImpactGroundMotion
                || hasNativeCombat;
            if (!preserveCombatReactionMode)
            {
                controller.SetMovementMode(bodyTechniqueMovementMode);
            }
        }

        if (CanRestoreIntelligence && pathAgent != null && bodyTechniquePathWasEnabled)
        {
            pathAgent.isStopped = bodyTechniquePathWasStopped;
        }

        if (behaviorTree != null && bodyTechniqueBehaviorWasEnabled && CanRestoreIntelligence && !keepAIDisabledForIsolatedTest)
        {
            behaviorTree.EnableBehavior();
        }

        if (!isDeactivate && keepAIDisabledForIsolatedTest)
        {
            SuspendAIForIsolatedTest();
        }

        if (releasedSessionId != 0)
        {
            strategyDecisionPassed = false;
            rearStrategyDecisionPassed = false;
        }
    }

    private void ReleaseBodyTechniqueReservation()
    {
        if (!ReleaseBodyTechniqueControlLock(out int releasedSessionId))
        {
            return;
        }

        RestoreBodyTechniqueRuntimeSystems(releasedSessionId);
    }

    private void HandleActionEntered(Animator source, EnemyQTEAction action, int sequence)
    {
        if (source != animator || activeSessionId == 0 || released)
        {
            return;
        }

        if (entryBound || action != currentAction)
        {
            return;
        }

        entryBound = true;
        currentEntrySequence = sequence;
        global::System.Action<int, global::EnemyQTEAction, int> receiverValue55 = ActionEntered;
        if (!global::System.Object.ReferenceEquals(receiverValue55, null))
        {
            receiverValue55.Invoke(activeSessionId, action, sequence);
        }
    }

    private void HandleActionCompleted(Animator source, EnemyQTEAction action, int sequence)
    {
        if (source != animator || activeSessionId == 0 || released)
        {
            return;
        }

        if (!entryBound || actionCompleted || action != currentAction || sequence != currentEntrySequence)
        {
            return;
        }

        actionCompleted = true;
        global::System.Action<int, global::EnemyQTEAction, int> receiverValue56 = ActionCompleted;
        if (!global::System.Object.ReferenceEquals(receiverValue56, null))
        {
            receiverValue56.Invoke(activeSessionId, action, sequence);
        }

        if (preserveAssassinationDeathPose && action == EnemyQTEAction.Success && animator != null)
        {
            // 完成事件触发后立即冻结在配对动作的最终采样帧，
            // 阻止状态机在下一帧继续混出普通站姿而拉扯腿部骨骼。
            controller.animationPresenter.SetPlaySpeed(0f);
        }
    }

    private void HandleActionInterrupted(Animator source, EnemyQTEAction action, int sequence)
    {
        if (source != animator || activeSessionId == 0 || released)
        {
            return;
        }

        if (action == outgoingAction && sequence == outgoingEntrySequence)
        {
            return;
        }

        if (action != currentAction || sequence != currentEntrySequence)
        {
            return;
        }

        global::System.Action<int, global::QTECancelReason> receiverValue57 = Invalidated;
        if (!global::System.Object.ReferenceEquals(receiverValue57, null))
        {
            receiverValue57.Invoke(activeSessionId, QTECancelReason.AnimationInterrupted);
        }
    }

    private void HandleActionExited(Animator source, EnemyQTEAction action, int sequence, bool wasCompleted)
    {
        if (source != animator || activeSessionId == 0 || released)
        {
            return;
        }

        if (action == outgoingAction && sequence == outgoingEntrySequence)
        {
            return;
        }

        if (action != currentAction || sequence != currentEntrySequence)
        {
            return;
        }

        global::System.Action<int, global::EnemyQTEAction, int, bool> receiverValue58 = ActionExited;
        if (!global::System.Object.ReferenceEquals(receiverValue58, null))
        {
            receiverValue58.Invoke(activeSessionId, action, sequence, wasCompleted);
        }
    }

    private void HandleControllerDied(VillagerController source)
    {
        if (activeSessionId != 0 && !preserveAssassinationDeathPose)
        {
            global::System.Action<int, global::QTECancelReason> receiverValue59 = Invalidated;
            if (!global::System.Object.ReferenceEquals(receiverValue59, null))
            {
                receiverValue59.Invoke(activeSessionId, QTECancelReason.EnemyDied);
            }
        }
    }

    private bool HasIntegerParameter(string parameterName)
    {
        EnsureParameterCache();
        return parameterName == "QTEAction" && cachedQTEAction;
    }

    // 没有智能管理器的隔离测试场景也保留候选注册，避免兼容路径逐帧查找。
    internal static readonly System.Collections.Generic.List<VillagerQTEParticipant> ActiveParticipants = new();
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetPromptCandidates() => ActiveParticipants.Clear();
    private void RegisterPromptCandidate()
    {
        if (!isActiveAndEnabled)
        {
            return;
        }

        if (!ActiveParticipants.Contains(this))
        {
            ActiveParticipants.Add(this);
        }

        EnemyQTEParticipantRegistry.Register(this);

        if (EnemyAIManager.HasInstance)
        {
            EnemyAIManager.Instance.RegisterPromptCandidate(this);
        }
    }

    private RuntimeAnimatorController cachedParameterController;
    private bool parameterCacheInitialized, cachedQTEAction;
    private void EnsureParameterCache()
    {
        RuntimeAnimatorController current;
        if (animator != null)
        {
            current = animator.runtimeAnimatorController;
        }
        else
        {
            current = null;
        }

        if (parameterCacheInitialized && object.ReferenceEquals(current, cachedParameterController))
        {
            return;
        }

        parameterCacheInitialized = true;
        cachedParameterController = current;
        cachedQTEAction = false;
        if (animator != null && current != null)
        {
            qteLayerIndex = animator.GetLayerIndex(QTELayerName);
        }
        else
        {
            qteLayerIndex = -1;
        }

        if (animator == null || current == null)
        {
            return;
        }

        foreach (var parameter in animator.parameters)
        {
            if (parameter.nameHash == HashQTEAction && parameter.type == AnimatorControllerParameterType.Int)
            {
                cachedQTEAction = true;
            }
        }
    }

    private static bool IsLegalTransition(EnemyQTEAction current, EnemyQTEAction next)
    {
        return (current == EnemyQTEAction.None && next == EnemyQTEAction.Enter) || (current == EnemyQTEAction.Enter && next == EnemyQTEAction.Hold) || (current == EnemyQTEAction.Enter && next == EnemyQTEAction.Success) || (current == EnemyQTEAction.Hold && (next == EnemyQTEAction.Success || next == EnemyQTEAction.Failure));
    }

    private void SuspendAIForIsolatedTest()
    {
        if (behaviorTree != null)
        {
            behaviorTree.DisableBehavior();
        }

        if (pathAgent != null)
        {
            pathAgent.isStopped = true;
            pathAgent.enabled = false;
        }

        if (controller != null)
        {
            controller.IsActive = false;
            controller.StopAndClearMovement();
            controller.SetMovementMode(EnemyMovementMode.FullyStopped);
        }
    }

    /// <summary>供对象池归还或复用时清理配对动作会话、动画覆盖与策略冷却残留。</summary>
    internal void ResetForPool()
    {
        EnemyQTEParticipantRegistry.Unregister(this);
        ActiveParticipants.Remove(this);
        StopQTEEntryLayerBlend();
        ClearAnimationVariant();

        activeSessionId = 0;
        activeBodyTechniqueSessionId = 0;
        activeKind = QTEKind.FrontGrab;
        currentAction = EnemyQTEAction.None;
        outgoingAction = EnemyQTEAction.None;
        currentEntrySequence = 0;
        outgoingEntrySequence = 0;
        entryBound = false;
        actionCompleted = false;
        endRequested = false;
        released = true;
        preserveAssassinationDeathPose = false;
        preserveSurvivorStaggerOnRelease = false;
        isDeactivate = false;
        sawKnifeHitSession = 0;
        consumedNativeBodyReaction = default;
        bodyTechniqueOpportunityOpen = false;
        bodyTechniqueOpportunityExpiresAt = 0f;
        bodyTechniqueIndex = 0;
        bodyTechniqueReserved = false;
        bodyTechniqueAnimationWindowConsumed = false;
        nextFrontGrabAllowedTime = 0f;
        nextLegBiteAllowedTime = 0f;
        nextStrategyDecisionTime = 0f;
        strategyDecisionPassed = false;
        nextRearStrategyDecisionTime = 0f;
        rearStrategyDecisionPassed = false;
        nextChainsawExecutionAllowedTime = 0f;
        nextChainsawExecutionDecisionTime = 0f;
        chainsawExecutionDecisionPassed = false;
        nextBodyTechniqueAllowedTime = 0f;

        if (controller != null)
        {
            controller.EndQTEGroundLock();
            if (controller.animationPresenter != null)
            {
                controller.animationPresenter.SetIntegerValue(HashQTEAction, 0);
                if (qteLayerIndex >= 0)
                {
                    controller.animationPresenter.SetLayerWeightValue(qteLayerIndex, 0f);
                }
            }
        }
    }
}
