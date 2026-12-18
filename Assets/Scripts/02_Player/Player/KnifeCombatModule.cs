using System;
using System.Collections.Generic;
using UnityEngine;
using GameArchitecture;

internal enum KnifeParryPromptKind
{
    None,
    Perfect,
    PressAgain
}

[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "小刀来袭上下文")]
public sealed class KnifeIncomingAttackContext
{
    [UnityEngine.Serialization.FormerlySerializedAs("攻击者")]
    [UnityEngine.InspectorName("攻击者")]
    public VillagerController attacker;
    [UnityEngine.Serialization.FormerlySerializedAs("攻击编号")]
    [UnityEngine.InspectorName("攻击编号")]
    public long attackId;
    [UnityEngine.Serialization.FormerlySerializedAs("攻击段")]
    [UnityEngine.InspectorName("攻击段")]
    public int attackSegment;
    [UnityEngine.Serialization.FormerlySerializedAs("接触时间")]
    [UnityEngine.InspectorName("接触时间")]
    public double contactTime;
    [UnityEngine.Serialization.FormerlySerializedAs("预计接触时间")]
    [UnityEngine.InspectorName("预计接触时间")]
    public double expectedContactTime;
    [UnityEngine.Serialization.FormerlySerializedAs("接触位置")]
    [UnityEngine.InspectorName("接触位置")]
    public Vector3 contactPosition;
    [UnityEngine.Serialization.FormerlySerializedAs("方向")]
    [UnityEngine.InspectorName("方向")]
    public Vector3 direction;
    [UnityEngine.Serialization.FormerlySerializedAs("伤害")]
    [UnityEngine.InspectorName("伤害")]
    public float damage;
    [UnityEngine.Serialization.FormerlySerializedAs("可招架")]
    [UnityEngine.InspectorName("可招架")]
    public bool canParry;
    [UnityEngine.Serialization.FormerlySerializedAs("类别")]
    [UnityEngine.InspectorName("类别")]
    public KnifeIncomingAttackCategory category;
    public Vector3 attackOrigin;
    public bool hasAttackOrigin;
    public Vector3 playerPositionAtContact;
    public bool hasPlayerPositionAtContact;
    public Vector3 playerForwardAtContact;
    public bool hasPlayerFacingAtContact;
    public float segmentBegin, segmentEnd, animationTime;
    public string contactEvidence;
    internal bool movingWhip;
    internal EnemyStandingImpact standingImpact;
    internal ObjectIdentity sourceIdentity;
    public bool Valid => attacker != null && attacker.gameObject.activeInHierarchy && !attacker.IsDead
        && attacker.actionCoordinator != null && sourceIdentity.Valid && attacker.actionCoordinator.Identity == sourceIdentity
        && attacker.combatModule != null && attacker.combatModule.isActiveAndEnabled
        && attacker.combatModule.KnifeIncomingAttackId == attackId
        && IsContactStateValid();

    private bool IsContactStateValid()
    {
        if (movingWhip)
        {
            return attacker.CurrentState == VillagerState.Chase && attacker.IsPhaseFourPlagaActive
                && !attacker.HasActiveJaws && !attacker.IsQTEControlled;
        }
        return !attacker.combatModule.ReadAttackFinished
            && (attacker.CurrentState == VillagerState.Attack || attacker.CurrentState == VillagerState.CrawlAttack);
    }
}

[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "小刀近战命中通知")]
public readonly struct KnifeMeleeHitNotification
{
    public readonly long actionInstance;
    public readonly int attackSegment;
    public readonly VillagerController target;
    public readonly HitboxType bodyPart;
    public readonly Vector3 position;
    public KnifeMeleeHitNotification(long instance, VillagerController target, HitboxType bodyPart, Vector3 position)
    {
        actionInstance = instance;
        attackSegment = 0;
        this.target = target;
        this.bodyPart = bodyPart;
        this.position = position;
    }
}

/// <summary>输入、动作时间、刀刃扫掠和来袭裁定的唯一小刀业务入口。</summary>
/// <remarks>小刀引擎宿主，把输入和时间事实交给 KnifeCombatRules，再将经过的命中区间转为空间检测及伤害请求；配合当前动作、输入和反馈协议完成或取消。</remarks>
[DisallowMultipleComponent, DefaultExecutionOrder(-50)]
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "小刀战斗模块")]
public sealed partial class KnifeCombatModule : MonoBehaviour
{
    private Collider[] bladeOverlaps = new Collider[32];
    private Collider[] assistOverlaps = new Collider[32];
    private readonly HitQueryBuffer knifeOcclusionHits = new();

    [Header("组件引用")]
    [UnityEngine.Serialization.FormerlySerializedAs("玩家")]
    [UnityEngine.InspectorName("玩家")]
    public LeonController player;
    [UnityEngine.Serialization.FormerlySerializedAs("战斗")]
    [UnityEngine.InspectorName("战斗")]
    public LeonCombat combat;
    /// <summary>当前玩家动画动作协调器。</summary>
    [UnityEngine.Serialization.FormerlySerializedAs("协调器")]
    [UnityEngine.InspectorName("协调器")]
    public LeonAnimationActionCoordinator coordinator;
    [UnityEngine.Serialization.FormerlySerializedAs("动画驱动")]
    [UnityEngine.InspectorName("动画驱动")]
    public LeonAnimatorDriver animationDrive;
    [UnityEngine.Serialization.FormerlySerializedAs("武器")]
    [UnityEngine.InspectorName("武器")]
    public LeonWeaponHandler weapon;
    [UnityEngine.Serialization.FormerlySerializedAs("武器视觉")]
    [UnityEngine.InspectorName("武器视觉")]
    public LeonWeaponVisualController weaponVisual;
    [UnityEngine.Serialization.FormerlySerializedAs("手部约束")]
    [UnityEngine.InspectorName("手部约束")]
    public LeonAnimRig handConstraint;
    [UnityEngine.Serialization.FormerlySerializedAs("背包")]
    [UnityEngine.InspectorName("背包")]
    public InventoryManager inventory;
    [UnityEngine.Serialization.FormerlySerializedAs("刀具")]
    [UnityEngine.InspectorName("刀具")]
    public Transform knifeVisual;
    [Header("战斗配置")]
    [UnityEngine.Serialization.FormerlySerializedAs("配置")]
    [UnityEngine.InspectorName("配置")]
    public KnifeCombatConfiguration configuration;
    [UnityEngine.Serialization.FormerlySerializedAs("记录诊断")]
    [UnityEngine.InspectorName("记录诊断")]
    public bool recordDiagnostics;
    private KnifeCombatRules rules;
    private int transactionIdValue = -1;
    private GridItem transactionKnife;
    private bool isEnd, bound, attackKeyHold;
    private bool waitingCommitAnimation;
    private bool lastKnifeAttackWasThrust;
    private double advancedTime, hitStopBegin, hitStopEnd;
    private long latestChargeInstance = -1, latestWhiffInstance = -1;
    private bool pendingSwingSound;
    private readonly HashSet<long> finishedThrust = new HashSet<long>();
    private long previousFrameKnifeInstance;
    private double previousFrameKnifeTime;
    private Vector3 previousFrameBladeBase, previousFrameBladeTip;
    private Quaternion startupOrientation, assistTargetOrientation;
    private float hasCorrectionAngle;
    private List<InputRecord> inputQueue = new List<InputRecord>();
    private List<InputRecord> inputBatch = new List<InputRecord>();
    private struct RootSlice
    {
        public Vector3 velocity;
        public float duration;
    }

    private readonly Queue<RootSlice> rootSlices = new();
    private RootSlice currentRootSlice;

    private List<KnifeTraversedInterval> hitInterval = new List<KnifeTraversedInterval>();
    private List<KnifeTraversedInterval> hitIntervalBatch = new List<KnifeTraversedInterval>();
    private List<KnifeIncomingAttackContext> incomingAttackQueue = new List<KnifeIncomingAttackContext>();
    private List<KnifeIncomingAttackContext> incomingAttackBatch = new List<KnifeIncomingAttackContext>();
    private readonly Dictionary<int, KnifeIncomingAttackContext> promptCandidate = new Dictionary<int, KnifeIncomingAttackContext>();
    private (KnifeParryPromptKind kind, int enemyId, long attackId, int segment) lastParryPrompt;
    private readonly HashSet<(long, int)> hitTargets = new HashSet<(long, int)>();
    private readonly HashSet<(ObjectIdentity, long, int)> resolvedIncomingAttack = new();
    private readonly Queue<(ObjectIdentity, long, int)> contactOrder = new();
    private readonly Dictionary<(ObjectIdentity, long, int), double> contactForecasts = new();
    private readonly List<AnimatorClipInfo> diagnosticClips = new();
    private readonly Queue<string> log = new Queue<string>();
    private readonly List<ContactCandidate> contactList = new List<ContactCandidate>();
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "小刀战斗模块+输入记录")]
    private struct InputRecord
    {
        [UnityEngine.Serialization.FormerlySerializedAs("种类")]
        [UnityEngine.InspectorName("种类")]
        public int kind;
        [UnityEngine.Serialization.FormerlySerializedAs("按住")]
        [UnityEngine.InspectorName("按住")]
        public bool held;
        [UnityEngine.Serialization.FormerlySerializedAs("时间")]
        [UnityEngine.InspectorName("时间")]
        public double time;
        [UnityEngine.Serialization.FormerlySerializedAs("序号")]
        [UnityEngine.InspectorName("序号")]
        public long sequence;
    }

    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "小刀战斗模块+接触候选")]
    private struct ContactCandidate
    {
        [UnityEngine.Serialization.FormerlySerializedAs("碰撞体")]
        [UnityEngine.InspectorName("碰撞体")]
        public Collider collider;
        [UnityEngine.Serialization.FormerlySerializedAs("位置")]
        [UnityEngine.InspectorName("位置")]
        public Vector3 position;
        [UnityEngine.Serialization.FormerlySerializedAs("距离")]
        [UnityEngine.InspectorName("距离")]
        public float distance;
        [UnityEngine.Serialization.FormerlySerializedAs("时间")]
        [UnityEngine.InspectorName("时间")]
        public double time;
    }

    private long inputSequence;
    private long diagnosticSequence;
    public bool Ready => rules != null && configuration != null && coordinator != null && player != null;
    public bool Active => Ready && rules.Active;
    public bool IsAttack => Active && rules.IsAttack;
    public bool IsHitStop => Time.timeAsDouble < hitStopEnd;
    public bool GuardHold => Ready && rules.GuardHeld;
    // 仅在当前近战完美反应内保留敌人动作，投射物弹反不授予远处体术。
    internal ActionHandle PerfectParryTargetAction { get; private set; }
    private ActionHandle secondParryTarget;
    private VillagerController firstParryEnemy;
    private Vector3 firstParryDirection;
    private double firstParryAt;
    private KnifeParryOutcome sharedOutcome;
    private bool perfectRecovery;
    internal bool ProtectPerfectRecovery => perfectRecovery && Active && !rules.CanHandoff &&
        KnifeCombatRules.IsReaction(rules.CurrentAction);

    internal bool MatchesPerfectTarget(ActionHandle action)
    {
        return action.Valid && (action == PerfectParryTargetAction || action == secondParryTarget);
    }

    internal bool IsHoldingGuardPose => IsGuardAiming && CurrentAction is (KnifeAction.EnterGuard or KnifeAction.HoldGuard);
    internal float GuardViewPitch { get; private set; }
    internal float GuardTurnDelta { get; private set; }
    internal float GuardEntryHeadingError { get; private set; }
    internal int GuardViewFrame { get; private set; } = -1;
    private float cameraHeading;
    private bool hasCameraHeading;
    private bool guardEntryTurning;
    private const float GuardEntryTurnSpeed = 480f;
    private readonly RaycastHit[] viewFallbackHits = new RaycastHit[8];
    private bool IsReleasedThrust => lastKnifeAttackWasThrust && !GuardHold && CurrentAction == KnifeAction.LowerGuard;
    internal bool IsFinishingThrust => Active && lastKnifeAttackWasThrust
        && (KnifeCombatRules.IsThrust(CurrentAction) || CurrentAction == KnifeAction.ThrustRecovery || IsReleasedThrust);
    public bool IsGuardAiming => Active && GuardHold && CanExecute
        && (CurrentAction == KnifeAction.EnterGuard || CurrentAction == KnifeAction.HoldGuard
            || CurrentAction == KnifeAction.ThrustOne || CurrentAction == KnifeAction.ThrustTwo
            || CurrentAction == KnifeAction.ThrustRecovery);
    internal bool IsThrustAttack
    {
        get
        {
            return Active && CanExecute && KnifeCombatRules.IsThrust(CurrentAction);
        }
    }

    internal bool ShouldTrackKnifeAimPitch
    {
        get
        {
            if (!Active || !CanExecute)
            {
                return false;
            }

            if (IsGuardAiming)
            {
                return true;
            }

            return KnifeCombatRules.IsThrust(CurrentAction)
                || CurrentAction == KnifeAction.ThrustRecovery
                || IsReleasedThrust;
        }
    }

    public bool CanParryNow
    {
        get
        {
            return Ready && CanExecute && ValidKnife && rules.HasGuardEligibility(Time.timeAsDouble);
        }
    }

    /// <summary>是否可以连接近战终结技。</summary>
    public bool CanConnectMeleeFinisher => Active && rules.CanHandoff;

    public KnifeAction CurrentAction
    {
        get
        {
            if (rules == null)
            {
                return KnifeAction.None;
            }
            else
            {
                return rules.CurrentAction;
            }
        }
    }

    public long CurrentInstance
    {
        get
        {
            if (rules == null)
            {
                return 0;
            }
            else
            {
                return rules.ActionInstance;
            }
        }
    }

    public double CurrentActionTime
    {
        get
        {
            if (rules == null)
            {
                return 0;
            }
            else
            {
                return rules.ActionTime;
            }
        }
    }

    public float MovementRatio
    {
        get
        {
            if (!Active)
            {
                return 1;
            }
            else
            {
                if (IsHitStop)
                {
                    return 0;
                }
                else
                {
                    if (!IsAttack)
                    {
                        return configuration.guardWalkSpeedRatio;
                    }
                    else
                    {
                        if (CurrentActionTime >= rules.Query(CurrentAction).hitBegin && CurrentActionTime <= rules.Query(CurrentAction).hitEnd)
                        {
                            return configuration.activePhaseWalkSpeedRatio;
                        }
                        else
                        {
                            return configuration.attackWalkSpeedRatio;
                        }
                    }
                }
            }
        }
    }

    public string[] ReadDiagnostics() => log.ToArray();
    public long DiagnosticSequence => diagnosticSequence;

    public string[] ReadDiagnosticsAfter(long sequence)
    {
        string[] snapshot = log.ToArray();
        int skip = (int)Math.Min(snapshot.Length, Math.Max(0L, sequence - diagnosticSequence + snapshot.Length));
        string[] result = new string[snapshot.Length - skip];
        Array.Copy(snapshot, skip, result, 0, result.Length);
        return result;
    }

    /// <summary>已提交命中。</summary>
    public event Action<KnifeMeleeHitNotification> CommittedHit;
    /// <summary>招架解算后的。</summary>
    public event Action<KnifeIncomingAttackContext, KnifeParryOutcome, KnifeParryFailure, KnifeParryAttemptSnapshot> ParryResolved;
    public KnifeParryAttemptSnapshot ParryAttempt
    {
        get
        {
            if (rules != null)
            {
                return rules.CurrentAttempt;
            }

            return default;
        }
    }

    public bool ValidKnife
    {
        get
        {
            GridItem knife = CurrentKnife();
            return weapon != null && weapon.knife != null && knife != null && knife.currentDurability != 0 &&
                knife.item != null && knife.item.usesDurability;
        }
    }

    private GridItem CurrentKnife()
    {
        if (transactionIdValue >= 0)
        {
            return transactionKnife;
        }
        if (inventory != null)
        {
            return inventory.GetPreferredKnife();
        }
        return null;
    }

    private void Start()
    {
        if (player == null)
        {
            player = GetComponent<LeonController>();
        }

        if (combat == null)
        {
            combat = GetComponent<LeonCombat>();
        }

        if (coordinator == null)
        {
            coordinator = GetComponent<LeonAnimationActionCoordinator>();
        }

        if (animationDrive == null)
        {
            animationDrive = GetComponent<LeonAnimatorDriver>();
        }

        if (weapon == null)
        {
            weapon = GetComponent<LeonWeaponHandler>();
        }

        if (weaponVisual == null)
        {
            weaponVisual = GetComponent<LeonWeaponVisualController>();
        }

        if (handConstraint == null)
        {
            handConstraint = GetComponent<LeonAnimRig>();
        }

        if (inventory == null)
        {
            inventory = InventoryManager.Instance;
        }

        if (knifeVisual == null && weaponVisual != null)
        {
            knifeVisual = weaponVisual.GetWeaponVisualRoot(WeaponType.Knife);
        }

        if (configuration == null)
        {
            return;
        }

        rules = configuration.CreateRules();
        rules.ActionHasSwitch += ActionSwitch;
        rules.ActionAdvanced += AccumulateRootMotion;
        rules.IntervalTraversed += /* 中文含义：间隔。 */ interval => hitInterval.Add(interval);
        advancedTime = Time.timeAsDouble;
        BindingEvent();
    }

    private void OnEnable()
    {
        advancedTime = Time.timeAsDouble;
        BindingEvent();
    }

    private void BindingEvent()
    {
        if (bound || coordinator == null)
        {
            return;
        }

        coordinator.OnMeleeActionInterrupted += ActionInterrupted;
        coordinator.OnDeathEntered += DeathInterrupt;
        bound = true;
    }

    private void OnDisable()
    {
        Interrupt(false);
        incomingAttackQueue.Clear();
        promptCandidate.Clear();
        movingWhipProtectedUntil = 0;
        resolvedIncomingAttack.Clear();
        contactOrder.Clear();
        contactForecasts.Clear();
        previousFrameKnifeInstance = 0;
        if (bound && coordinator != null)
        {
            coordinator.OnMeleeActionInterrupted -= ActionInterrupted;
            coordinator.OnDeathEntered -= DeathInterrupt;
        }

        bound = false;
    }

    private void ActionInterrupted(AnimationActionTransaction action)
    {
        if (action.transactionId == transactionIdValue)
        {
            Interrupt(false);
        }
    }

    private void DeathInterrupt() => Interrupt(false);
    public void CommitGuard(bool held, double time) => EnqueueValue(0, held, time);

    internal bool CanResumeHeldGuard => Ready && CanExecute && ValidKnife && !GuardHold
        && (transactionIdValue >= 0 || coordinator.CanPrepareKnifeGuard());

    internal void CommitHeldGuard(double time) => EnqueueValue(3, true, time);
    public void CommitAttack(double time) => EnqueueValue(1, true, time);
    public void CommitAttackReleased(double time) => EnqueueValue(2, false, time);
    private void EnqueueValue(int kind, bool held, double time)
    {
        if (!Ready || !isActiveAndEnabled || Time.timeScale <= 0 && (kind == 1 || held))
        {
            return;
        }

        inputQueue.Add(new InputRecord { kind = kind, held = held, time = time, sequence = ++inputSequence });
    }

    private bool CanExecute => player != null && player.NewPipelineValid && player.currentState != LeonState.Dead && player.currentState != LeonState.Staggered && player.currentState != LeonState.QTE && player.currentState != LeonState.Traversing;

    private void Update()
    {
        if (!Ready || Time.timeScale <= 0)
        {
            return;
        }

        if (!CanExecute)
        {
            if (Active || inputQueue.Count > 0)
            {
                Interrupt(false);
            }

            rootSlices.Clear();
            currentRootSlice = default;
            advancedTime = Time.timeAsDouble;
            return;
        }

        if (Active && !ValidKnife && !ShouldKeepBrokenKnifeReaction())
        {
            Interrupt(true);
        }

        animationDrive.SetKnifeLocalHitStop(IsHitStop);
        // 先按真实时间排序，仅完全同刻时防守优先，避免稍晚输入倒置历史接触。
        inputQueue.Sort(( /* 中文含义：第一个输入记录。 */first, /* 中文含义：第二个输入记录。 */ second) =>
        {
            int order = first.time.CompareTo(second.time);
            if (order != 0)
            {
                return order;
            }

            if (first.kind == 0 && second.kind != 0)
            {
                return -1;
            }

            if (second.kind == 0 && first.kind != 0)
            {
                return 1;
            }

            return first.sequence.CompareTo(second.sequence);
        });
        List<InputRecord> inputSnapshot = inputQueue;
        inputQueue = inputBatch;
        inputBatch = inputSnapshot;
        foreach (var input in inputSnapshot)
        {
            double timestamp = Math.Min(Time.timeAsDouble, Math.Max(advancedTime, input.time));
            AdvanceTo(timestamp);
            if (input.kind == 0)
            {
                if (input.held && (!ValidKnife || !PrepareTransaction(true)))
                {
                    if (recordDiagnostics)
                    {
                        Record("防守拒绝", "无可用刀或动作事务不允许；序号=" + input.sequence + "；输入时刻=" + input.time.ToString("F6"));
                    }
                    continue;
                }

                rules.GuardInput(input.held, input.time, input.sequence);
                string edge = "松开";
                if (input.held)
                {
                    edge = "按下";
                }

                if (recordDiagnostics)
                {
                    Record("防守输入", edge + "；序号=" + input.sequence + "；输入时刻=" + input.time.ToString("F6") + "；到期=" + rules.CurrentAttempt.expiresAt.ToString("F6") + "；阶段=" + rules.CurrentAction + "；此刻资格=" + rules.HasGuardEligibility(input.time));
                }
            }
            else if (input.kind == 3)
            {
                if (!rules.GuardHeld && ValidKnife && PrepareTransaction(true))
                {
                    rules.ResumeHeldGuard(timestamp);
                }
            }
            else if (input.kind == 2)
            {
                attackKeyHold = false;
                combat.ExecuteFirearmAttackReleased();
            }
            else
            {
                if (attackKeyHold)
                {
                    continue;
                }

                attackKeyHold = true;
                if (!Active && combat.IsAiming)
                {
                    combat.ExecuteFirearmAttack();
                    continue;
                }

                if (!ValidKnife || !PrepareTransaction(false))
                {
                    continue;
                }

                rules.AttackInput();
                // 按原顺序缓存的实参文字“攻击输入”。
                string argumentValue9 = "攻击输入";
                string selectedValue8;
                if (rules.HasCache)
                {
                    selectedValue8 = "缓存下一刀";
                }
                else
                {
                    selectedValue8 = "执行单刀";
                }

                if (recordDiagnostics)
                {
                    Record(argumentValue9, (selectedValue8) + "；序号=" + input.sequence + "；输入时刻=" + input.time.ToString("F6"));
                }
            }
        }

        inputSnapshot.Clear();
        AdvanceTo(Time.timeAsDouble);
        CommitCurrentAnimation();
        UpdateWeakSteering();
    }

    /// <summary>断刀瞬间若正处于招架反应动作，允许该反应动作播完后再平滑收招，避免提前跳回待机。</summary>
    private bool ShouldKeepBrokenKnifeReaction()
    {
        return Active && !ValidKnife && KnifeCombatRules.IsReaction(CurrentAction);
    }

    private void AdvanceTo(double time)
    {
        double delta = Math.Max(0, time - advancedTime);
        double freeze = Math.Max(0, Math.Min(time, hitStopEnd) - Math.Max(advancedTime, hitStopBegin));
        advancedTime = time;
        rules.Advance(Math.Max(0, delta - freeze), time);
    }

    internal void ApplyCameraHeading(float heading, float pitch)
    {
        cameraHeading = heading;
        hasCameraHeading = true;
        if (ShouldTrackKnifeAimPitch && !IsHitStop && !player.IsolateObserveCameraSteering && Time.deltaTime > 0f)
        {
            GuardViewPitch = pitch;
            GuardViewFrame = Time.frameCount;

            if (IsHoldingGuardPose)
            {
                float previousHeading = transform.eulerAngles.y;
                float bodyHeading = heading;
                GuardEntryHeadingError = 0f;
                if (CurrentAction == KnifeAction.EnterGuard || guardEntryTurning)
                {
                    // 侧面或背面入防时，让真实转角逐帧驱动换脚，保持阶段继续跟随镜头。
                    bodyHeading = Mathf.MoveTowardsAngle(previousHeading, heading, GuardEntryTurnSpeed * Mathf.Min(Time.deltaTime, .05f));
                    GuardEntryHeadingError = Mathf.DeltaAngle(bodyHeading, heading);
                    guardEntryTurning = Mathf.Abs(GuardEntryHeadingError) > .1f;
                }
                bool committed = coordinator.CommitKnifeAssistOrientation(Quaternion.Euler(0f, bodyHeading, 0f));
                GuardTurnDelta = 0f;
                if (committed)
                {
                    GuardTurnDelta = Mathf.DeltaAngle(previousHeading, bodyHeading);
                }
            }
            else if (KnifeCombatRules.IsThrust(CurrentAction) || CurrentAction == KnifeAction.ThrustRecovery || IsReleasedThrust)
            {
                // 前刺途中保持实时响应准心水平朝向，避免身体继续沿着起手方向挥刺。
                float currentHeading = transform.eulerAngles.y;
                float bodyHeading = Mathf.MoveTowardsAngle(currentHeading, heading, 720f * Mathf.Min(Time.deltaTime, .05f));
                coordinator.CommitKnifeAssistOrientation(Quaternion.Euler(0f, bodyHeading, 0f));
            }
        }
    }

    private void AccumulateRootMotion(KnifeTraversedInterval interval)
    {
        var clip = configuration.Find(interval.action);
        if (clip == null || !clip.HasPlanarRoot)
        {
            return;
        }

        float duration = (float)(interval.end - interval.begin);
        if (duration <= 0.00001f)
        {
            return;
        }

        Vector3 displacement = clip.PlanarRootAt(interval.end) - clip.PlanarRootAt(interval.begin);
        rootSlices.Enqueue(new RootSlice
        {
            velocity = displacement / duration,
            duration = duration
        });
    }

    internal bool ConsumeRootMotion(float stepTime, out Vector3 displacement)
    {
        displacement = Vector3.zero;
        if (configuration == null)
        {
            return false;
        }

        var activeClip = configuration.Find(CurrentAction);
        bool ownsMotion = currentRootSlice.duration > 0f || rootSlices.Count > 0
            || Active && activeClip != null && activeClip.HasPlanarRoot;
        if (IsHitStop)
        {
            return ownsMotion;
        }

        while (stepTime > 0f)
        {
            if (currentRootSlice.duration <= 0f)
            {
                if (rootSlices.Count == 0)
                {
                    break;
                }
                currentRootSlice = rootSlices.Dequeue();
            }

            float step = Mathf.Min(stepTime, currentRootSlice.duration);
            displacement += transform.TransformDirection(currentRootSlice.velocity) * step;
            currentRootSlice.duration -= step;
            stepTime -= step;
        }

        return ownsMotion;
    }

    private bool PrepareTransaction(bool guard)
    {
        if (!CanExecute)
        {
            return false;
        }

        if (transactionIdValue >= 0)
        {
            return true;
        }

        if (guard && !coordinator.AsKnifeInterruptReload())
        {
            return false;
        }

        int newTransaction = coordinator.RequestIndependentKnifeTransaction();
        if (newTransaction < 0)
        {
            return false;
        }

        transactionKnife = inventory.GetPreferredKnife();
        transactionIdValue = newTransaction;
        lastKnifeAttackWasThrust = false;
        combat.BeginTemporaryKnife();
        weaponVisual.SetKnifeAppearance(transactionKnife);
        weaponVisual.SetKnifeModeVisible(true);
        global::LeonAnimRig receiverValue10 = handConstraint;
        if (!global::System.Object.ReferenceEquals(receiverValue10, null))
        {
            receiverValue10.SetIKMode(IKMode.None);
        }

        return true;
    }

    private void ActionSwitch(KnifeAction action, long instance, double offset)
    {
        PerfectParryTargetAction = default;
        secondParryTarget = default;
        firstParryEnemy = null;
        perfectRecovery = false;
        if (action != KnifeAction.HoldGuard)
        {
            guardEntryTurning = false;
        }
        if (recordDiagnostics)
        {
            Record("动作切换", action.ToString());
        }
        pendingSwingSound = false;
        waitingCommitAnimation = action != KnifeAction.None;
        if (action == KnifeAction.None)
        {
            return;
        }

        global::LeonController callReceiver12 = player;
        // 分支选出的里昂状态的近战攻击中。
        global::LeonState selectedValue11;
        if (KnifeCombatRules.IsAttackValue(action))
        {
            selectedValue11 = LeonState.MeleeAttacking;
        }
        else
        {
            selectedValue11 = LeonState.Parrying;
        }

        callReceiver12.ChangeState(selectedValue11);
        if (KnifeCombatRules.IsAttackValue(action))
        {
            lastKnifeAttackWasThrust = KnifeCombatRules.IsThrust(action);
            if (hitTargets.Count > 512)
            {
                hitTargets.Clear();
            }

            if (finishedThrust.Count > 256)
            {
                finishedThrust.Clear();
            }

            SelectAssistTarget();
            if (latestWhiffInstance != instance)
            {
                latestWhiffInstance = instance;
                pendingSwingSound = true;
            }
        }
    }

    private void CommitCurrentAnimation()
    {
        if (!waitingCommitAnimation || !Active)
        {
            return;
        }

        waitingCommitAnimation = false;
        var action = CurrentAction;
        var clip = configuration.Find(action);
        float blend;
        if (KnifeCombatRules.IsReaction(action))
        {
            blend = configuration.contactBlend;
        }
        else
        {
            blend = configuration.normalBlend;
            if (action == KnifeAction.Backslash && configuration.Find(KnifeAction.ThirdSlash) != null)
            {
                // 回切的起姿与两种挥出末姿有差距，在命中窗口前完成过渡。
                blend = Mathf.Max(blend, 0.12f);
            }
        }

        // 输入或接招发生在这一帧中途时，动画从业务已经推进到的同一时刻进入。
        if (!coordinator.AdvanceIndependentKnifeTransaction(transactionIdValue, clip, blend, (float)CurrentActionTime))
        {
            Debug.LogError("小刀动作配置或正式控制器状态缺失：" + action, this);
            Interrupt(true);
            return;
        }

        if (pendingSwingSound && KnifeCombatRules.IsAttackValue(action))
        {
            pendingSwingSound = false;
            AudioEventData swing = configuration.slashSwingEvent;
            if (KnifeCombatRules.IsThrust(action))
            {
                swing = configuration.thrustSwingEvent;
            }

            if (!TryGetComponent<NativeActionAudio>(out var nativeAudio) || !nativeAudio.HasWeaponCue(clip.sourceClip))
            {
                PlayConfiguredSound(swing, configuration.whiffSound, transform.position);
            }
        }

        weaponVisual.SetCombatKnifeGripPose(configuration, action == KnifeAction.OutwardDeflectionNormal || action == KnifeAction.OutwardDeflectionPerfect, blend);
    }

    private void EndTransaction(bool restoreAim, bool releasedThrust = false)
    {
        if (transactionIdValue < 0)
        {
            return;
        }

        int id = transactionIdValue;
        transactionIdValue = -1;
        transactionKnife = null;
        global::LeonAnimationActionCoordinator receiverValue14 = coordinator;
        if (!global::System.Object.ReferenceEquals(receiverValue14, null))
        {
            receiverValue14.EndIndependentKnifeTransaction(id, releasedThrust);
        }

        global::LeonWeaponVisualController receiverValue15 = weaponVisual;
        if (!global::System.Object.ReferenceEquals(receiverValue15, null))
        {
            receiverValue15.EndCombatKnifeGripPose();
        }

        global::LeonWeaponVisualController receiverValue16 = weaponVisual;
        if (!global::System.Object.ReferenceEquals(receiverValue16, null))
        {
            receiverValue16.SetKnifeAppearance(CurrentKnife());
            receiverValue16.SetKnifeModeVisible(combat != null && combat.IsKnifeMode);
        }

        global::LeonCombat receiverValue17 = combat;
        if (!global::System.Object.ReferenceEquals(receiverValue17, null))
        {
            receiverValue17.EndTemporaryKnife(restoreAim && CanExecute);
        }
    }

    public void Interrupt(bool restoreAim)
    {
        if (isEnd)
        {
            return;
        }

        isEnd = true;
        inputQueue.Clear();
        hitInterval.Clear();
        rootSlices.Clear();
        currentRootSlice = default;
        attackKeyHold = false;
        hitStopEnd = 0;
        global::LeonAnimatorDriver receiverValue18 = animationDrive;
        if (!global::System.Object.ReferenceEquals(receiverValue18, null))
        {
            receiverValue18.SetKnifeLocalHitStop(false);
        }

        global::GameArchitecture.KnifeCombatRules receiverValue19 = rules;
        if (!global::System.Object.ReferenceEquals(receiverValue19, null))
        {
            receiverValue19.Interrupt();
        }

        EndTransaction(restoreAim);
        isEnd = false;
    }

    public bool YieldToMeleeFinisher()
    {
        if (!Active)
        {
            return true;
        }

        if (!rules.CanHandoff)
        {
            return false;
        }

        Interrupt(false);
        return true;
    }

    private void SelectAssistTarget()
    {
        startupOrientation = transform.rotation;
        assistTargetOrientation = startupOrientation;
        hasCorrectionAngle = 0;
        float minimumAngle = configuration.assistTotalAngle * .5f;
        // collision（碰撞）：每轮从重叠球体的返回结果取得一个元素，仅代表当前这一项。使用位置：KnifeCombatModule.SelectAssistTarget()。
        Vector3 assistOrigin = transform.position + Vector3.up;
        int assistCount = Physics.OverlapSphereNonAlloc(assistOrigin, configuration.assistDistance,
            assistOverlaps, configuration.hitMask, QueryTriggerInteraction.Collide);
        while (assistCount == assistOverlaps.Length)
        {
            System.Array.Resize(ref assistOverlaps, assistOverlaps.Length * 2);
            assistCount = Physics.OverlapSphereNonAlloc(assistOrigin, configuration.assistDistance,
                assistOverlaps, configuration.hitMask, QueryTriggerInteraction.Collide);
        }
        for (int index = 0; index < assistCount; index++)
        {
            Collider collision = assistOverlaps[index];
            var enemy = collision.GetComponentInParent<VillagerController>();
            if (enemy == null || enemy.IsDead)
            {
                continue;
            }

            var direction = enemy.transform.position - transform.position;
            direction.y = 0;
            float angle = Vector3.Angle(transform.forward, direction);
            if (direction.sqrMagnitude < .0001f || angle >= minimumAngle || !NoneOcclusion(enemy.transform.position + Vector3.up, enemy.transform))
            {
                continue;
            }

            minimumAngle = angle;
            assistTargetOrientation = Quaternion.RotateTowards(startupOrientation, Quaternion.LookRotation(direction), configuration.maximumCorrectionAngle);
        }
    }

    private void UpdateWeakSteering()
    {
        if (IsHoldingGuardPose && hasCameraHeading)
        {
            return;
        }
        if ((IsGuardAiming || KnifeCombatRules.IsThrust(CurrentAction) || IsReleasedThrust)
            && !IsHitStop && !player.IsolateObserveCameraSteering && Time.deltaTime > 0f)
        {
            float heading = transform.eulerAngles.y;
            if (hasCameraHeading)
            {
                heading = cameraHeading;
            }
            else if (player.playerCamera != null)
            {
                heading = player.playerCamera.transform.eulerAngles.y;
            }

            Quaternion target = Quaternion.Euler(0f, heading, 0f);
            Quaternion facing = Quaternion.RotateTowards(transform.rotation, target, 540f * Time.deltaTime);
            coordinator.CommitKnifeAssistOrientation(facing);
            return;
        }

        if (KnifeCombatRules.IsThrust(CurrentAction) || !IsAttack || IsHitStop || CurrentActionTime > rules.Query(CurrentAction).earlyPhaseCancelEnd || hasCorrectionAngle >= configuration.maximumCorrectionAngle)
        {
            return;
        }

        float stepSize = Mathf.Min(120f * Time.deltaTime, configuration.maximumCorrectionAngle - hasCorrectionAngle);
        var newOrientation = Quaternion.RotateTowards(transform.rotation, assistTargetOrientation, stepSize);
        hasCorrectionAngle += Quaternion.Angle(transform.rotation, newOrientation);
        coordinator.CommitKnifeAssistOrientation(newOrientation);
    }

    public void RegisterIncomingAttackPrompt(KnifeIncomingAttackContext incomingAttack)
    {
        global::KnifeIncomingAttackContext receiverValue20 = incomingAttack;
        global::VillagerController optionalValue21;
        if (!global::System.Object.ReferenceEquals(receiverValue20, null))
        {
            optionalValue21 = receiverValue20.attacker;
        }
        else
        {
            optionalValue21 = default;
        }

        if (optionalValue21 != null)
        {
            promptCandidate[incomingAttack.attacker.GetInstanceID()] = incomingAttack;
            if (recordDiagnostics)
            {
                if (contactForecasts.Count >= 512)
                {
                    contactForecasts.Clear();
                }
                var key = (incomingAttack.sourceIdentity, incomingAttack.attackId, incomingAttack.attackSegment);
                contactForecasts[key] = incomingAttack.expectedContactTime;
            }
        }
    }

    public void CloseIncomingAttackPrompt(VillagerController source)
    {
        if (source != null)
        {
            promptCandidate.Remove(source.GetInstanceID());
        }
    }

    public bool ShowParryPrompt { get => CurrentPromptIncomingAttack != null; }

    internal KnifeParryPromptKind ReadParryPrompt(bool canReadInput, bool held)
    {
        KnifeIncomingAttackContext candidate = null;
        if (canReadInput)
        {
            candidate = CurrentPromptIncomingAttack;
        }

        KnifeParryPromptKind kind = KnifeParryPromptKind.None;
        if (candidate != null)
        {
            double contactTime = candidate.expectedContactTime;
            if (held)
            {
                if (!rules.HasGuardEligibility(contactTime))
                {
                    kind = KnifeParryPromptKind.PressAgain;
                }
            }
            else if (contactTime - Time.timeAsDouble <= rules.PerfectWindow + 1e-7)
            {
                kind = KnifeParryPromptKind.Perfect;
            }
        }

        if (kind == KnifeParryPromptKind.None)
        {
            lastParryPrompt = default;
            return kind;
        }

        var prompt = (kind, candidate.attacker.GetInstanceID(), candidate.attackId, candidate.attackSegment);
        if (lastParryPrompt != prompt)
        {
            lastParryPrompt = prompt;
            if (recordDiagnostics)
            {
                Record("弹反提示", kind + "；敌人=" + candidate.attacker.name + "；攻击=" + candidate.attackId
                    + "；段=" + candidate.attackSegment + "；预计接触=" + candidate.expectedContactTime.ToString("F6"));
            }
        }

        return kind;
    }

    public KnifeIncomingAttackContext CurrentPromptIncomingAttack
    {
        get
        {
            if (promptCandidate.Count == 0 || !Ready || !isActiveAndEnabled || !ValidKnife || !CanExecute || Time.timeScale <= 0f
                || !rules.CanAcceptGuardPress || (transactionIdValue < 0 && !coordinator.CanPrepareKnifeGuard())
                || (player.IsCrouching && !player.CanStandUp()))
            {
                return null;
            }

            double now = Time.timeAsDouble;
            KnifeIncomingAttackContext mostUrgent = null;
            int mostUrgentEnemyId = 0;
            foreach (var entry in promptCandidate)
            {
                KnifeIncomingAttackContext candidate = entry.Value;
                double lead = candidate.expectedContactTime - now;
                bool isUpcoming = lead > 0 && lead <= rules.TapWindow + .000001;
                if (!isUpcoming || !candidate.Valid || !candidate.canParry || !IsFront(candidate)
                    || resolvedIncomingAttack.Contains((candidate.sourceIdentity, candidate.attackId, candidate.attackSegment)))
                {
                    continue;
                }

                if (mostUrgent == null || candidate.expectedContactTime < mostUrgent.expectedContactTime
                    || candidate.expectedContactTime == mostUrgent.expectedContactTime && entry.Key < mostUrgentEnemyId)
                {
                    mostUrgent = candidate;
                    mostUrgentEnemyId = entry.Key;
                }
            }

            return mostUrgent;
        }
    }

    public void CommitIncomingAttack(KnifeIncomingAttackContext incomingAttack)
    {
        if (incomingAttack != null)
        {
            incomingAttackQueue.Add(incomingAttack);
        }
    }

    private static Vector3 IncomingBearing(KnifeIncomingAttackContext attack, Vector3 playerPosition)
    {
        if (attack.hasPlayerPositionAtContact)
        {
            playerPosition = attack.playerPositionAtContact;
        }
        Vector3 origin = attack.attacker.transform.position;
        if (attack.hasAttackOrigin)
        {
            origin = attack.attackOrigin;
        }
        Vector3 delta = Vector3.ProjectOnPlane(origin - playerPosition, Vector3.up);
        if (delta.sqrMagnitude < .0001f)
        {
            delta = Vector3.ProjectOnPlane(-attack.direction, Vector3.up);
        }
        return delta.normalized;
    }

    private bool IsFront(KnifeIncomingAttackContext incomingAttack)
    {
        Vector3 origin = incomingAttack.attacker.transform.position;
        Vector3 playerPosition = transform.position;
        if (incomingAttack.hasAttackOrigin)
        {
            origin = incomingAttack.attackOrigin;
        }

        if (incomingAttack.hasPlayerPositionAtContact)
        {
            playerPosition = incomingAttack.playerPositionAtContact;
        }

        Vector3 direction = origin - playerPosition;
        direction.y = 0;
        if (direction.sqrMagnitude < .0001f)
        {
            direction = -incomingAttack.direction;
        }

        Vector3 forward = transform.forward;
        if (incomingAttack.hasPlayerFacingAtContact)
        {
            forward = incomingAttack.playerForwardAtContact;
        }

        return Vector3.Angle(forward, direction) <= configuration.guardTotalAngle * .5f;
    }

        public bool TryParryIncomingProjectile(
            GameArchitecture.IParryableProjectile projectile,
            Vector3 incomingOrigin,
            Vector3 hitPoint,
            Vector3 velocity)
        {
            if (!Ready || Time.timeScale <= 0f || !CanExecute || !ValidKnife || projectile == null || !projectile.CanBeParriedByKnife)
            {
                return false;
            }

            Vector3 dir = incomingOrigin - transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.0001f)
            {
                dir = -velocity;
                dir.y = 0f;
            }

            bool isFront = true;
            if (dir.sqrMagnitude >= 0.0001f)
            {
                isFront = Vector3.Angle(transform.forward, dir) <= configuration.guardTotalAngle * 0.5f;
            }

            KnifeParryOutcome outcome = rules.ResolutionParry(Time.timeAsDouble, isFront, true);
            if (outcome == KnifeParryOutcome.Failure)
            {
                return false;
            }

            if (!projectile.TryParryByKnife())
            {
                return false;
            }

            bool perfect = outcome == KnifeParryOutcome.Perfect;
            rules.ParryReaction(outcome, KnifeIncomingAttackCategory.OutwardDeflection);
            perfectRecovery = outcome == KnifeParryOutcome.Perfect;
            CombatEventDispatcher.PublishKnifeParrySucceeded(perfect);
            CommitCurrentAnimation();

            int cost;
            if (perfect)
            {
                cost = configuration.perfectParryConsumption;
            }
            else
            {
                cost = configuration.normalParryConsumption;
            }

            DeductDurability(cost);
            if (!ValidKnife && rules.GuardHeld)
            {
                rules.GuardInput(false, Time.timeAsDouble);
            }

            PlayProjectileParrySound(projectile, perfect, hitPoint);

            Vector3 sparkDir;
            if (velocity.sqrMagnitude > 0.0001f)
            {
                sparkDir = -velocity.normalized;
            }
            else
            {
                sparkDir = -transform.forward;
            }
            combat.PresentKnifeSparks(hitPoint, sparkDir, perfect);
            return true;
        }

        public void ResolveIncomingContacts()
    {
        if (!Ready || Time.timeScale <= 0)
        {
            return;
        }

        incomingAttackQueue.Sort(( /* 中文含义：第一个小刀传入攻击上下文。 */first, /* 中文含义：第二个小刀传入攻击上下文。 */ second) =>
        {
            int order = first.contactTime.CompareTo(second.contactTime);
            if (order != 0)
            {
                return order;
            }

            if (first.attacker != null && second.attacker != null)
            {
                order = first.attacker.GetInstanceID().CompareTo(second.attacker.GetInstanceID());
            }

            if (order != 0)
            {
                return order;
            }

            return first.attackSegment.CompareTo(second.attackSegment);
        });
        List<KnifeIncomingAttackContext> contacts = incomingAttackQueue;
        incomingAttackQueue = incomingAttackBatch;
        incomingAttackBatch = contacts;
        foreach (KnifeIncomingAttackContext incomingAttack in contacts)
        {
            ResolveIncomingAttack(incomingAttack);
        }
        contacts.Clear();
    }

    public void ResolveContactsAfterPose()
    {
        if (!Ready || Time.timeScale <= 0)
        {
            return;
        }

        // 回调可在扣血或断刀时清空原列表，因此在局部快照上完成当前帧。
        List<KnifeTraversedInterval> intervalSnapshot = hitInterval;
        hitInterval = hitIntervalBatch;
        hitIntervalBatch = intervalSnapshot;
        if (intervalSnapshot.Count > 0)
        {
            Physics.SyncTransforms();
        }
        long knifeBreakTimeInstance = -1;
        foreach (var interval in intervalSnapshot)
        {
            if (!CanExecute || transactionIdValue < 0 || knifeBreakTimeInstance >= 0 && knifeBreakTimeInstance != interval.instance)
            {
                break;
            }

            DetectBlade(interval);
            if (!ValidKnife)
            {
                knifeBreakTimeInstance = interval.instance;
            }
        }

        intervalSnapshot.Clear();

        if (Active && !ValidKnife && !ShouldKeepBrokenKnifeReaction())
        {
            Interrupt(true);
        }

        if (transactionIdValue >= 0 && (!Active || IsReleasedThrust))
        {
            bool releasedThrust = IsReleasedThrust;
            if (releasedThrust)
            {
                // 先处理已完成的命中区间，再把余下的收肘交给姿态渐出。
                rules.Interrupt();
                rootSlices.Clear();
                currentRootSlice = default;
            }
            EndTransaction(true, releasedThrust);
        }

        if (IsAttack && HasVisibleBlade())
        {
            previousFrameKnifeInstance = CurrentInstance;
            previousFrameKnifeTime = CurrentActionTime;
            previousFrameBladeBase = knifeVisual.TransformPoint(configuration.bladeBaseLocal);
            previousFrameBladeTip = knifeVisual.TransformPoint(configuration.bladeTipLocal);
        }
        else
        {
            previousFrameKnifeInstance = 0;
        }
    }

    [SerializeField, Min(0f), Tooltip("白盒暂定，限制不同来源自然甩动的连续伤害，不影响主动攻击")]
    private float movingWhipProtectionSeconds = 0.8f;
    private double movingWhipProtectedUntil;

    internal void ResolveIncomingAttack(KnifeIncomingAttackContext incomingAttack)
    {
        if (!incomingAttack.Valid)
        {
            return;
        }

        var key = (incomingAttack.sourceIdentity, incomingAttack.attackId, incomingAttack.attackSegment);
        if (!resolvedIncomingAttack.Add(key))
        {
            return;
        }

        contactOrder.Enqueue(key);
        if (contactOrder.Count > 512)
        {
            resolvedIncomingAttack.Remove(contactOrder.Dequeue());
        }

        double forecast = incomingAttack.expectedContactTime;
        if (contactForecasts.TryGetValue(key, out double lastForecast))
        {
            forecast = lastForecast;
            contactForecasts.Remove(key);
        }

        int attackerId = incomingAttack.attacker.GetInstanceID();
        if (promptCandidate.TryGetValue(attackerId, out KnifeIncomingAttackContext prompt)
            && prompt.sourceIdentity == incomingAttack.sourceIdentity
            && prompt.attackId == incomingAttack.attackId && prompt.attackSegment == incomingAttack.attackSegment)
        {
            forecast = prompt.expectedContactTime;
            promptCandidate.Remove(attackerId);
        }

        KnifeParryOutcome result = KnifeParryOutcome.Failure;
        KnifeParryFailure failure = KnifeParryFailure.Unavailable;
        KnifeParryAttemptSnapshot attempt = rules.CurrentAttempt;
        Vector3 bearing = IncomingBearing(incomingAttack, transform.position);
        bool share = firstParryEnemy != null && firstParryEnemy != incomingAttack.attacker &&
            bearing.sqrMagnitude > .5f && CanExecute && !incomingAttack.movingWhip &&
            KnifeCombatRules.CanShareParry(incomingAttack.contactTime - firstParryAt,
                Vector3.Angle(firstParryDirection, bearing), IsFront(incomingAttack), incomingAttack.canParry);
        if (share)
        {
            result = sharedOutcome;
            failure = KnifeParryFailure.None;
            firstParryEnemy = null;
        }
        else if (CanExecute && ValidKnife)
        {
            result = rules.ResolutionParry(incomingAttack.contactTime, IsFront(incomingAttack), incomingAttack.canParry);
            failure = rules.LastParryFailure;
            attempt = rules.LastResolvedAttempt;
        }

        if (recordDiagnostics)
        {
            string source = "未通过";
            if (result != KnifeParryOutcome.Failure)
            {
                source = "按下";
                if (rules.LastParryUsedHeldGuard)
                {
                    source = "持续持防";
                }
            }

            string expected = "未记录";
            if (forecast > 0)
            {
                expected = forecast.ToString("F6");
            }

            string age = "无按下";
            if (attempt.sequence > 0)
            {
                age = (incomingAttack.contactTime - attempt.pressedAt).ToString("F6");
            }

            Record("来袭裁定", result + "；原因=" + failure + "；来源=" + source
                + "；敌人=" + incomingAttack.attacker.name + "；实例=" + attackerId
                + "；租用=" + incomingAttack.sourceIdentity.LeaseVersion
                + "；基础层=" + ReadContactClips(incomingAttack.attacker)
                + "；攻击=" + incomingAttack.attackId + "；段=" + incomingAttack.attackSegment
                + "；输入序号=" + attempt.sequence + "；按下=" + attempt.pressedAt.ToString("F6")
                + "；预计接触=" + expected + "；接触=" + incomingAttack.contactTime.ToString("F6")
                + "；年龄=" + age + "；结算阶段=" + rules.CurrentAction + "；敌人状态=" + incomingAttack.attacker.CurrentState
                + "；动画秒=" + incomingAttack.animationTime.ToString("F4") + "；依据=" + incomingAttack.contactEvidence);
        }
        if (ParryResolved != null)
        {
            ParryResolved(incomingAttack, result, failure, attempt);
        }

        if (result == KnifeParryOutcome.Failure)
        {
            if (incomingAttack.movingWhip)
            {
                if (incomingAttack.contactTime < movingWhipProtectedUntil)
                {
                    return;
                }
                movingWhipProtectedUntil = incomingAttack.contactTime + movingWhipProtectionSeconds;
            }
            if (incomingAttack.standingImpact.attacker != null && incomingAttack.standingImpact.attacker.IsResolverValid)
            {
                var impact = incomingAttack.standingImpact;
                impact.attacker.BeginStandingRebound(impact);
                player.TakeMeleeContactDamage(incomingAttack.damage, impact.origin, impact.point, impact.normal);
            }
            else
            {
                Vector3 sourcePosition = incomingAttack.contactPosition;
                if (incomingAttack.attacker != null)
                {
                    sourcePosition = incomingAttack.attacker.transform.position;
                }
                player.TakeDamageFrom(incomingAttack.damage, sourcePosition, player.transform.position + Vector3.up, LeonHitIntensity.Light);
            }

            return;
        }

        bool perfect = result == KnifeParryOutcome.Perfect;
        if (share)
        {
            incomingAttack.attacker.combatModule.ApplyKnifeParryStagger(perfect);
            if (perfect && !incomingAttack.attacker.IsPhaseFourPlagaActive &&
                incomingAttack.attacker.actionCoordinator != null && incomingAttack.attacker.CurrentState == VillagerState.Staggered)
            {
                secondParryTarget = incomingAttack.attacker.actionCoordinator.CurrentHandle;
            }
            combat.PresentKnifeSparks(incomingAttack.contactPosition, incomingAttack.direction, perfect);
            return;
        }
        rules.ParryReaction(result, incomingAttack.category);
        perfectRecovery = perfect;
        if (!incomingAttack.movingWhip && bearing.sqrMagnitude > .5f)
        {
            firstParryAt = incomingAttack.contactTime;
            firstParryDirection = bearing;
            firstParryEnemy = incomingAttack.attacker;
            sharedOutcome = result;
        }
        CombatEventDispatcher.PublishKnifeParrySucceeded(perfect);
        CommitCurrentAnimation();
        incomingAttack.attacker.combatModule.ApplyKnifeParryStagger(perfect);
        if (perfect && !incomingAttack.attacker.IsPhaseFourPlagaActive && incomingAttack.attacker.actionCoordinator != null
            && incomingAttack.attacker.CurrentState == VillagerState.Staggered)
        {
            PerfectParryTargetAction = incomingAttack.attacker.actionCoordinator.CurrentHandle;
        }
        int selectedValue22;
        if (perfect)
        {
            selectedValue22 = configuration.perfectParryConsumption;
        }
        else
        {
            selectedValue22 = configuration.normalParryConsumption;
        }

        DeductDurability(selectedValue22);
        if (!ValidKnife && rules.GuardHeld)
        {
            // 断刀后松开规则层持防状态，使招架反应播完自然切向 None 并平滑收招，而非卡进 HoldGuard。
            rules.GuardInput(false, Time.timeAsDouble);
        }
        Vector3 contact = incomingAttack.contactPosition;
        if (recordDiagnostics)
        {
            Record("弹反反馈", "输入序号=" + attempt.sequence + "；攻击=" + incomingAttack.attackId + "；段=" + incomingAttack.attackSegment + "；等级=" + result + "；开始=" + Time.timeAsDouble.ToString("F6"));
        }
        global::UnityEngine.AudioClip selectedValue23;
        if (perfect)
        {
            selectedValue23 = configuration.perfectParrySound;
        }
        else
        {
            selectedValue23 = configuration.normalParrySound;
        }

        AudioEventData parry = configuration.normalParryEvent;
        if (perfect)
        {
            parry = configuration.perfectParryEvent;
        }

        PlayConfiguredSound(parry, selectedValue23, contact);
        combat.PresentKnifeSparks(contact, incomingAttack.direction, perfect);
        float hitStop;
        if (perfect)
        {
            hitStop = configuration.perfectHitStop;
        }
        else
        {
            hitStop = configuration.normalHitStop;
        }

        hitStopBegin = Time.timeAsDouble;
        hitStopEnd = Math.Max(hitStopEnd, hitStopBegin + hitStop);
        animationDrive.SetKnifeLocalHitStop(true);
        coordinator.StopCurrentHorizontalMotion();
        global::KnifeHitStop receiverValue25 = incomingAttack.attacker.knifeLocalHitStop;
        if (!global::System.Object.ReferenceEquals(receiverValue25, null))
        {
            receiverValue25.Pause(hitStop);
        }

        global::RE4CameraController receiverValue26 = player.CameraController;
        if (!global::System.Object.ReferenceEquals(receiverValue26, null))
        {
            float argumentValue29;
            if (perfect)
            {
                argumentValue29 = .065f;
            }
            else
            {
                argumentValue29 = .035f;
            }

            float selectedValue28;
            if (perfect)
            {
                selectedValue28 = .7f;
            }
            else
            {
                selectedValue28 = .4f;
            }

            receiverValue26.Shake(argumentValue29, selectedValue28);
        }
    }

    internal bool TryReadBladeContact(out Vector3 point)
    {
        point = default;
        if (configuration == null || !HasVisibleBlade())
        {
            return false;
        }
        point = knifeVisual.TransformPoint(Vector3.Lerp(configuration.bladeBaseLocal, configuration.bladeTipLocal, 0.7f));
        return true;
    }

    private bool HasVisibleBlade()
    {
        return knifeVisual != null && knifeVisual.gameObject.activeInHierarchy
            && (weaponVisual == null || weaponVisual.IsCombatKnifeVisible);
    }

    private long thrustDamageInstance;
    internal bool HasConfirmedThrustHit => Active && KnifeCombatRules.IsThrust(CurrentAction)
        && CurrentInstance > 0 && CurrentInstance == thrustDamageInstance;

    private void DetectBlade(KnifeTraversedInterval interval)
    {
        if (interval.instance != CurrentInstance || finishedThrust.Contains(interval.instance) || !HasVisibleBlade())
        {
            return;
        }

        // 只在实际显示的刀刃上采样，混合切换时沿用同一动作的上一帧姿势。
        Vector3 currentBase = knifeVisual.TransformPoint(configuration.bladeBaseLocal);
        Vector3 currentTip = knifeVisual.TransformPoint(configuration.bladeTipLocal);
        Vector3 startBase = currentBase;
        Vector3 startTip = currentTip;
        Vector3 endBase = currentBase;
        Vector3 endTip = currentTip;
        if (previousFrameKnifeInstance == interval.instance && CurrentActionTime > previousFrameKnifeTime)
        {
            double elapsed = CurrentActionTime - previousFrameKnifeTime;
            float from = Mathf.Clamp01((float)((interval.begin - previousFrameKnifeTime) / elapsed));
            float to = Mathf.Clamp01((float)((interval.end - previousFrameKnifeTime) / elapsed));
            startBase = Vector3.Lerp(previousFrameBladeBase, currentBase, from);
            startTip = Vector3.Lerp(previousFrameBladeTip, currentTip, from);
            endBase = Vector3.Lerp(previousFrameBladeBase, currentBase, to);
            endTip = Vector3.Lerp(previousFrameBladeTip, currentTip, to);
        }

        contactList.Clear();
        float travel = Mathf.Max(Vector3.Distance(startBase, endBase), Vector3.Distance(startTip, endTip));
        int segments = Mathf.CeilToInt(travel / 0.025f);
        for (int segment = 0; segment <= segments; segment++)
        {
            float ratio = segment / (float)Mathf.Max(1, segments);
            Vector3 bladeBase = Vector3.Lerp(startBase, endBase, ratio);
            Vector3 bladeTip = Vector3.Lerp(startTip, endTip, ratio);
            int hitCount = Physics.OverlapCapsuleNonAlloc(bladeBase, bladeTip, configuration.bladeDetectRadius,
                bladeOverlaps, configuration.hitMask, QueryTriggerInteraction.Collide);
            while (hitCount == bladeOverlaps.Length)
            {
                System.Array.Resize(ref bladeOverlaps, bladeOverlaps.Length * 2);
                hitCount = Physics.OverlapCapsuleNonAlloc(bladeBase, bladeTip, configuration.bladeDetectRadius,
                    bladeOverlaps, configuration.hitMask, QueryTriggerInteraction.Collide);
            }
            for (int index = 0; index < hitCount; index++)
            {
                Collider collision = bladeOverlaps[index];
                if (collision == null || collision.transform.IsChildOf(transform))
                {
                    continue;
                }

                var middle = (bladeBase + bladeTip) * .5f;
                Vector3 point;
                if (collision is MeshCollider mesh && !mesh.convex && mesh.GetComponentInParent<VillageLegTrap>() != null)
                {
                    var blade = bladeTip - bladeBase;
                    if (mesh.Raycast(new Ray(bladeBase, blade.normalized), out var bladeHit, blade.magnitude))
                    {
                        point = bladeHit.point;
                    }
                    else
                    {
                        point = mesh.bounds.ClosestPoint(middle);
                    }
                }
                else
                {
                    point = collision.ClosestPoint(middle);
                }
                contactList.Add(new ContactCandidate
                {
                    collider = collision,
                    position = point,
                    distance = Vector3.Distance(bladeBase, point),
                    time = interval.begin + (interval.end - interval.begin) * ratio
                });
            }
        }

        // 水平挥刀的烘焙轨迹够不到地面，且快速前刺途中压低准心时也需要由准心射线补充脚边夹子与近距木箱判定。
        if (player.playerCamera != null)
        {
            Transform view = player.playerCamera.transform;
            bool isThrust = KnifeCombatRules.IsThrust(interval.action);
            if (view.forward.y < 0f || isThrust)
            {
                int hitCount = Physics.RaycastNonAlloc(view.position, view.forward, viewFallbackHits, 8f,
                    configuration.hitMask, QueryTriggerInteraction.Ignore);
                RaycastHit closestFallbackHit = default;
                float closestFallbackDistance = float.PositiveInfinity;
                for (int hitIndex = 0; hitIndex < hitCount; hitIndex++)
                {
                    RaycastHit candidate = viewFallbackHits[hitIndex];
                    if (candidate.collider == null || candidate.transform.IsChildOf(transform))
                    {
                        continue;
                    }

                    if (candidate.distance < closestFallbackDistance)
                    {
                        closestFallbackDistance = candidate.distance;
                        closestFallbackHit = candidate;
                    }
                }

                if (closestFallbackHit.collider != null)
                {
                    bool isTrap = view.forward.y < 0f && closestFallbackHit.collider.GetComponentInParent<VillageLegTrap>() != null;
                    bool isWoodenBox = isThrust && closestFallbackHit.collider.GetComponentInParent<DestructibleWoodenBox>() != null;
                    if (isTrap || isWoodenBox)
                    {
                        Vector3 reach = closestFallbackHit.point - transform.position;
                        Vector3 planarReach = Vector3.ProjectOnPlane(reach, Vector3.up);
                        float maxPlanarRadius = 0.95f;
                        float minVerticalOffset = -0.60f;
                        float maxVerticalOffset = 0.60f;
                        if (isWoodenBox)
                        {
                            maxPlanarRadius = 1.55f;
                            minVerticalOffset = -0.65f;
                            maxVerticalOffset = 1.30f;
                        }

                        if (reach.y >= minVerticalOffset && reach.y <= maxVerticalOffset
                            && planarReach.sqrMagnitude <= maxPlanarRadius * maxPlanarRadius
                            && Vector3.Dot(transform.forward, planarReach) >= 0f)
                        {
                            contactList.Add(new ContactCandidate
                            {
                                collider = closestFallbackHit.collider,
                                position = closestFallbackHit.point,
                                distance = reach.magnitude,
                                time = interval.end
                            });
                        }
                    }
                }
            }
        }
        contactList.Sort(( /* 中文含义：第一个接触候选。 */first, /* 中文含义：第二个接触候选。 */ second) =>
        {
            if (first.time != second.time)
            {
                return first.time.CompareTo(second.time);
            }
            else
            {
                return first.distance.CompareTo(second.distance);
            }
        });
            foreach (var contact in contactList)
            {
                var collision = contact.collider;
                if (collision == null)
                {
                    continue;
                }

                GameArchitecture.IParryableProjectile parryable = collision.GetComponentInParent<GameArchitecture.IParryableProjectile>();
                if (parryable != null && parryable.CanBeParriedByKnife)
                {
                    Component projComp = parryable as Component;
                    int projId;
                    if (projComp != null)
                    {
                        projId = projComp.GetInstanceID();
                    }
                    else
                    {
                        projId = collision.GetInstanceID();
                    }

                    if (!hitTargets.Contains((interval.instance, projId)) && parryable.TryParryByKnife())
                    {
                        hitTargets.Add((interval.instance, projId));
                        combat.PresentKnifeSparks(contact.position, -transform.forward, false);
                        PlayProjectileParrySound(parryable, false, contact.position);
                        if (latestChargeInstance != interval.instance)
                        {
                            latestChargeInstance = interval.instance;
                            DeductDurability(configuration.attackConsumption);
                        }
                    }

                    continue;
                }

                var bodyPart = collision.GetComponent<EnemyHitbox>();
            global::VillagerController enemy;
            if (bodyPart != null)
            {
                enemy = bodyPart.Owner;
            }
            else
            {
                enemy = collision.GetComponentInParent<VillagerController>();
            }

            if (bodyPart != null && enemy == null
                || bodyPart == null && enemy != null && enemy.GetComponentInChildren<EnemyHitbox>() != null)
            {
                continue;
            }

            var caseValue = collision.GetComponentInParent<DestructibleWoodenBox>();
            var trap = collision.GetComponentInParent<VillageLegTrap>();
            if (trap != null && collision.isTrigger)
                continue;
            global::UnityEngine.Transform target;
            if (enemy != null)
            {
                target = enemy.transform;
            }
            else
            {
                if (caseValue != null)
                {
                    target = caseValue.transform;
                }
                else
                {
                    target = trap != null ? trap.transform : collision.transform;
                }
            }

            int targetId = target.GetInstanceID();
            if (hitTargets.Contains((interval.instance, targetId)) || !NoneOcclusion(contact.position, target))
            {
                continue;
            }

            if (enemy != null)
            {
                if (enemy.IsDead)
                {
                    continue;
                }

                hitTargets.Add((interval.instance, targetId));
                global::HitboxType hitBodyPart;
                if (bodyPart != null)
                {
                    hitBodyPart = bodyPart.hitboxType;
                }
                else
                {
                    hitBodyPart = enemy.ResolveFallbackHitboxType(contact.position);
                }

                AudioEventData impact = ResolveBladeImpact(interval.action, hitBodyPart);
                float previousHealth = enemy.currentHealth;
                var bloodEffect = ChapterOneEffect.SlashBlood;
                if (KnifeCombatRules.IsThrust(interval.action))
                {
                    bloodEffect = ChapterOneEffect.StabBlood;
                }
                float damage = weapon.knife.data.baseDamage * InventoryManager.GetKnifeDamageScale(CurrentKnife()) * DamageResolutionModule.ActiveDamageMultiplier;
                CombatEventDispatcher.PublishEnemyDamageContext(enemy, 3, 3);
                DamageResolutionModule.CommitEnemyHit(enemy, hitBodyPart, damage,
                    contact.position, -transform.forward, impact != null, bloodEffect);
                global::System.Action<global::KnifeMeleeHitNotification> receiverValue37 = CommittedHit;
                if (!global::System.Object.ReferenceEquals(receiverValue37, null))
                {
                    receiverValue37.Invoke(new KnifeMeleeHitNotification(interval.instance, enemy, hitBodyPart, contact.position));
                }

                if (enemy.currentHealth < previousHealth)
                {
                    string kind = "Slash";
                    if (KnifeCombatRules.IsThrust(interval.action))
                    {
                        kind = "Stab";
                    }
                    bool played = false;
                    if (enemy.combatModule != null && AudioManager.HasInstance && !enemy.IsPhaseFourPlagaActive)
                    {
                        played = AudioManager.Instance.PlayMeleeContact(kind, hitBodyPart == HitboxType.Head,
                            enemy.combatModule.CurrentImpactGrade(), contact.position);
                    }
                    if (!played)
                    {
                        PlayConfiguredSound(impact, configuration.sliceIntoSound, contact.position);
                    }
                }
                if (latestChargeInstance != interval.instance)
                {
                    latestChargeInstance = interval.instance;
                    DeductDurability(configuration.attackConsumption);
                }

                if (recordDiagnostics)
                {
                    Record("刀刃命中", enemy.name + "；部位=" + hitBodyPart + "；刀=" + interval.instance);
                }
                if (KnifeCombatRules.IsThrust(interval.action))
                {
                    if (enemy.currentHealth < previousHealth)
                    {
                        thrustDamageInstance = interval.instance;
                    }
                    finishedThrust.Add(interval.instance);
                    break;
                }
            }
            else if (trap != null)
            {
                hitTargets.Add((interval.instance, targetId));
                if (trap.TryDisarm() && KnifeCombatRules.IsThrust(interval.action))
                {
                    finishedThrust.Add(interval.instance);
                    break;
                }
            }
            else if (caseValue != null)
            {
                hitTargets.Add((interval.instance, targetId));
                float damage = weapon.knife.data.baseDamage * InventoryManager.GetKnifeDamageScale(CurrentKnife()) * DamageResolutionModule.ActiveDamageMultiplier;
                caseValue.TakeDamage(damage, contact.position);
                if (!caseValue.IsBroken)
                {
                    ChapterOneEffects.TryPlay(ChapterOneEffect.KnifeWood, contact.position, -transform.forward);
                }
                if (!caseValue.HasDamageAudio)
                {
                    PlaySound(configuration.hardSurfaceSound, contact.position);
                }
                if (KnifeCombatRules.IsThrust(interval.action))
                {
                    finishedThrust.Add(interval.instance);
                    break;
                }
            }
            else if (!collision.isTrigger)
            {
                hitTargets.Add((interval.instance, targetId));
                PlaySound(configuration.hardSurfaceSound, contact.position);
                var surface = FootstepSurface.ResolveCollider(collision);
                if (surface == SurfaceType.Wood)
                {
                    ChapterOneEffects.TryPlay(ChapterOneEffect.KnifeWood, contact.position, -transform.forward);
                }
                else if (surface == SurfaceType.Concrete || surface == SurfaceType.Default)
                {
                    ChapterOneEffects.TryPlay(ChapterOneEffect.KnifeHardSurface, contact.position, -transform.forward);
                }
                if (KnifeCombatRules.IsThrust(interval.action))
                {
                    finishedThrust.Add(interval.instance);
                    break;
                }
            }
        }
    }

    private bool NoneOcclusion(Vector3 point, Transform target)
    {
        Vector3 startPoint = transform.position + Vector3.up * 1.15f;
        Vector3 direction = point - startPoint;
        // hit（命中）：每轮从射线检测全部的返回结果取得一个元素，仅代表当前这一项。使用位置：KnifeCombatModule.NoneOcclusion(Vector3, Transform)。
        RaycastHit[] hits = knifeOcclusionHits.Raycast(startPoint, direction.normalized, direction.magnitude,
            configuration.hitMask, QueryTriggerInteraction.Ignore, out int hitCount);
        for (int index = 0; index < hitCount; index++)
        {
            RaycastHit hit = hits[index];
            if (hit.transform.IsChildOf(transform) || hit.transform.IsChildOf(target))
            {
                continue;
            }

            if (hit.collider.GetComponentInParent<VillagerController>() != null)
            {
                continue;
            }

            if (hit.distance < direction.magnitude - .025f)
            {
                return false;
            }
        }

        return true;
    }

    private void DeductDurability(int count)
    {
        if (inventory != null && inventory.TryConsumeKnife(CurrentKnife(), count, out bool breakage) && breakage)
        {
            PlayKnifeBreakFeedback();
        }
    }

    private void PlayKnifeBreakFeedback()
    {
        AudioManager audio = AudioManager.Instance;
        if (audio != null && configuration != null)
        {
            AudioClip fracture = Resources.Load<AudioClip>("UI/KnifeFracture");
            if (fracture == null)
            {
                fracture = configuration.knifeBreakSound;
            }
            audio.PlaySFX(fracture);
        }
        if (recordDiagnostics)
        {
            Record("断刀", "耐久已归零");
        }
    }

    private AudioEventData ResolveBladeImpact(KnifeAction action, HitboxType bodyPart)
    {
        bool head = bodyPart == HitboxType.Head;
        if (KnifeCombatRules.IsThrust(action))
        {
            if (head)
            {
                return configuration.thrustHeadImpactEvent;
            }

            return configuration.thrustBodyImpactEvent;
        }

        if (head)
        {
            return configuration.slashHeadImpactEvent;
        }

        return configuration.slashBodyImpactEvent;
    }

    private void PlayProjectileParrySound(GameArchitecture.IParryableProjectile projectile, bool perfect, Vector3 point)
    {
        AudioClip repel = projectile.SelectParrySound();
        if (repel != null)
        {
            PlaySound(repel, point);
            return;
        }

        // 没有专属事件的其他投射物保留原有配置。
        if (perfect)
        {
            PlayConfiguredSound(configuration.perfectParryEvent, configuration.perfectParrySound, point);
        }
        else
        {
            PlayConfiguredSound(configuration.normalParryEvent, configuration.normalParrySound, point);
        }
    }

    private static void PlayConfiguredSound(AudioEventData sound, AudioClip fallback, Vector3 position)
    {
        if (sound != null && AudioManager.Instance != null)
        {
            AudioManager.Instance.Play3D(sound, position);
        }
        else
        {
            PlaySound(fallback, position);
        }
    }

    private static void PlaySound(AudioClip sound, Vector3 position)
    {
        if (sound != null)
        {
            global::AudioManager receiverValue38 = AudioManager.Instance;
            if (!global::System.Object.ReferenceEquals(receiverValue38, null))
            {
                receiverValue38.PlaySFX3D(sound, position);
            }
        }
    }

    private string ReadContactClips(VillagerController enemy)
    {
        if (!enemy.TryGetComponent<Animator>(out var animator) || !animator.isInitialized
            || animator.runtimeAnimatorController == null)
        {
            return "不可读";
        }

        string result = animator.runtimeAnimatorController.name;
        animator.GetCurrentAnimatorClipInfo(0, diagnosticClips);
        foreach (var clip in diagnosticClips)
        {
            result += $" 当前={clip.clip.name}@{clip.weight:F3}";
        }
        if (animator.IsInTransition(0))
        {
            animator.GetNextAnimatorClipInfo(0, diagnosticClips);
            foreach (var clip in diagnosticClips)
            {
                result += $" 转入={clip.clip.name}@{clip.weight:F3}";
            }
        }
        return result;
    }

    internal void RecordMiss(VillagerController enemy, long attack, int segment, string clip, float time)
    {
        if (!recordDiagnostics || enemy == null || enemy.actionCoordinator == null)
        {
            return;
        }

        ObjectIdentity identity = enemy.actionCoordinator.Identity;
        var key = (identity, attack, segment);
        string expected = "未预测";
        if (contactForecasts.TryGetValue(key, out double forecast))
        {
            expected = forecast.ToString("F6");
            contactForecasts.Remove(key);
        }
        Record("未接触玩家", $"敌人={enemy.name}；实例={enemy.GetInstanceID()}；租用={identity.LeaseVersion}；攻击={attack}；段={segment}；片段={clip}；动画秒={time:F4}；预计接触={expected}；阶段={CurrentAction}");
    }

    private void Record(string category, string content)
    {
        if (!recordDiagnostics)
        {
            return;
        }

        diagnosticSequence++;
        log.Enqueue(Time.timeAsDouble.ToString("F6", System.Globalization.CultureInfo.InvariantCulture) + "｜" + category + "｜" + content);
        while (log.Count > 512)
        {
            log.Dequeue();
        }
    }
}
