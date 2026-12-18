using UnityEngine;
using System.Collections;

/// <summary>小刀弹反判定等级。</summary>
public enum KnifeParryResult
{
    /// <summary>没有发生招架。</summary>
    None = 0,
    /// <summary>普通招架。</summary>
    Normal = 1,
    /// <summary>完美招架。</summary>
    Perfect = 2
}

/// <summary>
/// 玩家战斗协调入口。
/// 接收瞄准、射击、换弹、小刀与体术意图，分别经当前武器、KnifeCombatModule 与动作协调器执行，不独立持有枪械或小刀结算状态。
/// </summary>
public class LeonCombat : MonoBehaviour, ICrosshairStateProvider
{
    [Header("独立小刀战斗")]
    [UnityEngine.Serialization.FormerlySerializedAs("小刀模块")]
    [UnityEngine.InspectorName("小刀模块")]
    public KnifeCombatModule knifeModule;
    /// <summary>是否希望进入或保持瞄准状态。</summary>
    private bool desiredAim;
    private bool aimWaitingForStand;
    private bool cqbrShotWaitingForAim;
    private bool pistolTriggerQueued;
    private double pistolTriggerQueuedAt;
    private GameObject knifeParrySparkPrefab;
    private LeonController controller;
    /// <summary>管理当前装备与武器切换的组件。</summary>
    private LeonWeaponHandler weaponHandler;
    private LeonAnimatorDriver driver;
    /// <summary>当前玩家动画动作协调器。</summary>
    private LeonAnimationActionCoordinator coordinator;
    private LeonAnimRig animRig;
    private LeonWeaponVisualController weaponVisualController;
    [Header("武器模型")]
    public GameObject pistolModel;
    public GameObject rifleModel;
    public GameObject knifeModel;
    [Header("武器视觉模型（骨骼下）")]
    public GameObject pistolVisualModel;
    public GameObject rifleVisualModel;
    [Header("射击设置")]
    public float fireInterval = 0.5f;
    /// <summary>射击动画锁定时间。半自动武器射击后至少保持射击状态的时间，用来等待手部射击动作收尾。</summary>
    [Tooltip("半自动武器射击后至少保持射击状态的时间，用来等待手部射击动作收尾。")]
    [Min(0f)]
    public float shootAnimationLockTime = 0.9f;
    /// <summary>区分轻按与持续按住射击键的时间阈值。</summary>
    public float tapHoldThreshold = 0.2f;
    /// <summary>霰弹枪是否采用逐发装填。霰弹枪换弹时逐发补入弹仓，而不是动画完成时一次性填满。</summary>
    [Header("霰弹枪逐发装填")]
    [Tooltip("霰弹枪换弹时逐发补入弹仓，而不是动画完成时一次性填满。")]
    public bool shotgunShellByShellReload = true;
    /// <summary>霰弹枪开始逐发装填前的等待时间。进入换弹后第一发装入前的等待时间。</summary>
    [Tooltip("进入换弹后第一发装入前的等待时间。")]
    [Min(0f)]
    public float shotgunShellLoadInitialDelay = 0.45f;
    /// <summary>霰弹枪每装入一发弹药的间隔。每发霰弹之间的装填间隔。</summary>
    [Tooltip("每发霰弹之间的装填间隔。")]
    [Min(0.05f)]
    public float shotgunShellLoadInterval = 0.42f;
    [Header("小刀弹反")]
    [Range(0.03f, 0.25f)]
    public float perfectParryWindow = 0.11f;
    /// <summary>招架有效判定的持续时间。</summary>
    [Min(0.1f)]
    public float parryActiveDuration = 0.55f;
    /// <summary>每次小刀攻击消耗的耐久量。</summary>
    [Min(1)]
    public int knifeAttackDurabilityCost = 1;
    /// <summary>每次小刀招架消耗的耐久量。</summary>
    [Min(1)]
    public int knifeParryDurabilityCost = 4;
    /// <summary>普通招架命中后的顿帧持续时间。</summary>
    [Min(0f)]
    public float normalParryHitStop = 0.035f;
    /// <summary>完美招架命中后的顿帧持续时间。</summary>
    [Min(0f)]
    public float perfectParryHitStop = 0.065f;
    /// <summary>是否允许在没有招架提示时切换小刀模式。</summary>
    public bool allowKnifeToggleWithoutParryPrompt = true;
    /// <summary>是否允许在当前突刺中缓存下一次小刀攻击。为 true 时允许在快速突刺过程中预存下一次攻击；为 false 时本次突刺内的重复攻击输入不会排队。动作尚未退出时再次按下攻击，会缓存下一次突刺并在恢复帧立即衔接。</summary>
    [Header("小刀快速突刺")]
    [Tooltip("动作尚未退出时再次按下攻击，会缓存下一次突刺并在恢复帧立即衔接")]
    public bool allowBufferedKnifeAttack = true;
    /// <summary>最近一次按下射击键的时间。</summary>
    float shootPressTime;
    bool isShootHeld;
    Coroutine fireRoutine;
    /// <summary>射击动作锁定解除的截止时间。</summary>
    private float shootLockedUntil;
    /// <summary>是否缓存了等待处理的射击松开输入。</summary>
    private bool shootReleaseQueued;
    bool isAiming;
    private float aimLayerWeight;
    private float targetAimLayerWeight;
    public float aimLayerBlendSpeed = 4f;
    // 管线状态
    private int currentReloadTxId = -1;
    private bool cqbrReloadStartedEmpty;
    private bool reloadFireRequested;
    private bool reloadFireHeld;
    private bool w870TriggerQueued;
    private double w870TriggerQueuedAt;
    private bool w870ReloadQueued;
    private double w870ReloadQueuedAt;
    private bool magazineReloadQueued;
    private double magazineReloadQueuedAt;
    private const double FirearmQueueLifetime = 0.26;
    private const double W870ReloadQueueLifetime = 0.85;
    private LeonInputBridge inputBridge;
    private bool eventsBound;
    /// <summary>当前近战动作的事务编号。记录协调器批准的当前近战事务，用于拒绝其他事务的完成、命中和退出回调；没有有效事务时保留既有负值哨兵。</summary>
    private int currentMeleeTxId = -1;
    /// <summary>近战动作是否仍在执行。为 true 表示已进入的近战动作仍未结束；阻断冲突操作，并决定新的小刀攻击输入是否进入连击缓存。</summary>
    private bool meleeActionActive;
    /// <summary>是否有等待当前突刺退出后衔接的小刀攻击。当前快速突刺未退出时，再次攻击且允许连击缓存会置为 true；动作正常退出时用它决定是否衔接下一刀并清除；动作中断、组件停用或小刀损坏也会清除。</summary>
    private bool queuedKnifeAttack;
    /// <summary>切入小刀模式前装备的武器类型。</summary>
    private WeaponType weaponBeforeKnife = WeaponType.Pistol;
    /// <summary>是否缓存了尚未执行的小刀模式切换请求。近战或切枪尚未结束时按切换键会翻转此标记；Update 在动作允许后消费请求并切换模式，停用或强制退出小刀时清除。</summary>
    private bool queuedKnifeToggle;
    /// <summary>当前正在执行的近战动作类型。</summary>
    private FullBodyActionType currentMeleeAction = FullBodyActionType.None;
    /// <summary>待提交近战命中的木箱目标。</summary>
    private DestructibleWoodenBox pendingWoodenBoxMeleeTarget;
    private VillagerQTEParticipant pendingEnemyMeleeTarget;
    private Transform boxStrikeStart;
    private Transform boxStrikeEnd;

    private const float EnemyKickReach = 0.94f;

    internal bool IsPositionedMelee => meleeActionActive
        && (MeleeActionKinds.IsWoodenBox(currentMeleeAction) || MeleeActionKinds.IsEnemyKick(currentMeleeAction));

    internal bool TryGetPositionedMeleeMotion(out Quaternion rotation, out Vector3 velocity)
    {
        rotation = transform.rotation;
        velocity = Vector3.zero;
        bool hasProgress = driver.TryReadMeleeProgress(currentMeleeAction, out float progress);
        if (pendingWoodenBoxMeleeTarget != null)
        {
            Vector3 toBox = Vector3.ProjectOnPlane(pendingWoodenBoxMeleeTarget.GetMeleeKickPoint(transform) - transform.position, Vector3.up);
            if (toBox.sqrMagnitude <= 0.0001f)
            {
                return false;
            }

            rotation = Quaternion.LookRotation(toBox);
            if (hasProgress)
            {
                BoxStrikeWindow(currentMeleeAction, out float first, out _, out _);
                if (progress < first)
                {
                    float reach = 0.42f;
                    if (currentMeleeAction == FullBodyActionType.WoodenBoxStomp)
                    {
                        reach = 0.49f;
                    }
                    else if (currentMeleeAction == FullBodyActionType.WoodenBoxKick)
                    {
                        reach = 0.59f;
                    }
                    // 只在出手前靠近，接触与收招阶段保持站位。
                    float speed = Mathf.Clamp((toBox.magnitude - reach) / Time.fixedDeltaTime, 0f, 1.35f);
                    velocity = toBox.normalized * speed;
                }
            }
            return true;
        }

        if (pendingEnemyMeleeTarget == null || !hasProgress || progress >= MeleeActionKinds.EnemyKickContactTime(currentMeleeAction))
        {
            return false;
        }

        Vector3 toEnemy = Vector3.ProjectOnPlane(pendingEnemyMeleeTarget.transform.position - transform.position, Vector3.up);
        if (toEnemy.sqrMagnitude <= 0.0001f)
        {
            return false;
        }

        // 出腿相对角色朝向有侧向偏移，助跑末尾才逐步对齐脚的轨迹。
        float sourceFrame = progress * MeleeActionKinds.EnemyKickFrames(currentMeleeAction);
        float facingWeight = Mathf.InverseLerp(42f, 54f, sourceFrame);
        float yawOffset = 10f;
        if (currentMeleeAction == FullBodyActionType.QTESpinningHookKick)
        {
            yawOffset = -27f;
        }
        rotation = Quaternion.LookRotation(toEnemy) * Quaternion.Euler(0f, yawOffset * facingWeight, 0f);
        float approachSpeed = Mathf.Clamp((toEnemy.magnitude - EnemyKickReach) / Time.fixedDeltaTime, 0f, 3.4f);
        velocity = toEnemy.normalized * approachSpeed;
        return true;
    }

    private void LateUpdate()
    {
        if (!meleeActionActive || pendingWoodenBoxMeleeTarget == null
            || !driver.TryReadMeleeProgress(currentMeleeAction, out float progress))
        {
            return;
        }

        BoxStrikeWindow(currentMeleeAction, out float first, out float last, out float radius);
        if (progress < first)
        {
            return;
        }

        if (progress <= last && boxStrikeStart != null && boxStrikeEnd != null &&
            pendingWoodenBoxMeleeTarget.TryBreakAtContact(transform, boxStrikeStart.position, boxStrikeEnd.position, radius))
        {
            pendingWoodenBoxMeleeTarget = null;
            return;
        }

        // 即使动画更新跨过了接触帧，也只对已对齐且仍在触及范围内的箱体结算一次。
        if (progress >= last)
        {
            bool broken = pendingWoodenBoxMeleeTarget.TryBreakAtAlignedContact(transform, currentMeleeAction);
            pendingWoodenBoxMeleeTarget = null;
            if (!broken)
            {
                // 接触失败不能产生成功音效或掉落，也不能在后续帧重试旧目标。
                AudioManager.PlayInterface(AudioEventNames.UIError);
            }
        }
    }

    private static void BoxStrikeWindow(FullBodyActionType action, out float first, out float last, out float radius)
    {
        radius = 0.075f;
        switch (action)
        {
            case FullBodyActionType.WoodenBoxStomp:
                first = 25f / 135f;
                last = 33f / 135f;
                break;
            case FullBodyActionType.WoodenBoxElbow:
                first = 27f / 120f;
                last = 35f / 120f;
                radius = 0.11f;
                break;
            case FullBodyActionType.WoodenBoxPistolElbow:
                first = 29f / 137f;
                last = 37f / 137f;
                radius = 0.11f;
                break;
            default:
                first = 25f / 140f;
                last = 31f / 140f;
                break;
        }
    }

    private void BindBoxStrikeBones(FullBodyActionType action)
    {
        HumanBodyBones start = HumanBodyBones.RightFoot;
        HumanBodyBones end = HumanBodyBones.RightToes;
        switch (action)
        {
            case FullBodyActionType.WoodenBoxElbow:
                start = HumanBodyBones.LeftLowerArm;
                end = HumanBodyBones.LeftHand;
                break;
            case FullBodyActionType.WoodenBoxPistolElbow:
                start = HumanBodyBones.RightLowerArm;
                end = HumanBodyBones.RightHand;
                break;
        }
        boxStrikeStart = AnimatorBoneBindings.Resolve(driver.Animator, start);
        boxStrikeEnd = AnimatorBoneBindings.Resolve(driver.Animator, end);
    }
    private Coroutine shotgunShellReloadRoutine;
    /// <summary>霰弹枪逐发装填使用的换弹事务编号。</summary>
    private int shotgunShellReloadTxId = -1;
    /// <summary>霰弹枪换弹动画是否已完成。</summary>
    private bool shotgunShellReloadAnimationCompleted;
    /// <summary>霰弹枪逐发补弹是否已完成。</summary>
    private bool shotgunShellReloadLoadsCompleted;
    private VillagerController parryOpportunitySource;
    /// <summary>是否处于可招架的机会时窗。</summary>
    private bool parryOpportunityOpen;
    /// <summary>是否已准备接收本次招架输入。</summary>
    private bool parryInputArmed;
    /// <summary>最近一次按下招架键的时间。</summary>
    private float parryPressedTime;
    private Coroutine parryHitStopRoutine;
    /// <summary>是否保持防守输入。由防守输入更新；与当前招架和小刀动作共同决定保持防守、恢复枪械姿态等后续处理。</summary>
    private bool guardHeld;
    private float guardBeginTime;
    /// <summary>瞄准状态变化时发出的通知。</summary>
    public event System.Action<bool> OnAimStateChanged;
    /// <summary>换弹状态变化时发出的通知。</summary>
    public event System.Action<bool> OnReloadingChanged;
    /// <summary>换弹动作完全退出时发出的通知。</summary>
    public event System.Action OnReloadFullyExited;
    /// <summary>配对体术命中时发出的通知。</summary>
    public event System.Action<int, FullBodyActionType> OnQTEBodyTechniqueHit;
    /// <summary>由 Unity 在组件启动时调用；缓存战斗组件、加载招架特效并绑定动作协调器事件。</summary>
    void Start()
    {
        if (knifeModule == null)
        {
            knifeModule = GetComponent<KnifeCombatModule>();
        }

        controller = GetComponent<LeonController>();
        inputBridge = GetComponent<LeonInputBridge>();
        knifeParrySparkPrefab = Resources.Load<GameObject>("Combat/KnifeParrySparks");
        weaponHandler = GetComponent<LeonWeaponHandler>();
        driver = GetComponent<LeonAnimatorDriver>();
        coordinator = GetComponent<LeonAnimationActionCoordinator>();
        animRig = GetComponent<LeonAnimRig>();
        weaponVisualController = GetComponent<LeonWeaponVisualController>();
        aimLayerWeight = 0f;
        targetAimLayerWeight = 0f;
        BindCoordinatorEvents();
    }

    /// <summary>由 Unity 在组件启用时调用，交由 BindCoordinatorEvents 绑定动作协调器事件。</summary>
    void OnEnable()
    {
        BindCoordinatorEvents();
    }

    /// <summary>由 Unity 在组件停用时调用；清理战斗状态、恢复枪械姿态并解除协调器事件绑定。</summary>
    void OnDisable()
    {
        guardHeld = false;
        StopParryHitStop();
        RestoreFirearmPose();
        queuedKnifeToggle = false;
        queuedKnifeAttack = false;
        magazineReloadQueued = false;
        ClearParryState(true);
        StopShotgunShellReload(false);
        UnbindCoordinatorEvents();
    }

    /// <summary>由 Start 或 OnEnable 调用，将动作协调器事件绑定到本组件的战斗回调。</summary>
    private void BindCoordinatorEvents()
    {
        if (eventsBound || coordinator == null)
        {
            return;
        }

        coordinator.OnReloadAnimationCompleted += OnReloadAnimCompleted;
        coordinator.OnReloadExited += OnReloadAnimExited;
        coordinator.OnHitAnimationCompleted += OnHitAnimCompleted;
        coordinator.OnWeaponActionInterrupted += OnWeaponActionInterrupted;
        coordinator.OnMeleeActionCompleted += OnMeleeActionCompleted;
        coordinator.OnMeleeActionExited += OnMeleeActionExited;
        coordinator.OnMeleeActionInterrupted += OnMeleeActionInterrupted;
        coordinator.OnMeleeHitWindow += OnMeleeHitWindow;
        eventsBound = true;
    }

    /// <summary>由 OnDisable 调用，解除本组件对动作协调器事件的订阅。</summary>
    private void UnbindCoordinatorEvents()
    {
        if (!eventsBound)
        {
            return;
        }

        if (coordinator != null)
        {
            coordinator.OnReloadAnimationCompleted -= OnReloadAnimCompleted;
            coordinator.OnReloadExited -= OnReloadAnimExited;
            coordinator.OnHitAnimationCompleted -= OnHitAnimCompleted;
            coordinator.OnWeaponActionInterrupted -= OnWeaponActionInterrupted;
            coordinator.OnMeleeActionCompleted -= OnMeleeActionCompleted;
            coordinator.OnMeleeActionExited -= OnMeleeActionExited;
            coordinator.OnMeleeActionInterrupted -= OnMeleeActionInterrupted;
            coordinator.OnMeleeHitWindow -= OnMeleeHitWindow;
        }

        eventsBound = false;
    }

    // ==================== 瞄准 ====================
    public void HandleAim(bool aim)
    {
        desiredAim = aim;
        if (!aim)
        {
            aimWaitingForStand = false;
            cqbrShotWaitingForAim = false;
            pistolTriggerQueued = false;
            w870TriggerQueued = false;
            ClearReloadFireRequest();
        }
        if (knifeModule != null && knifeModule.Active)
        {
            return;
        }

        if (aim && temporaryKnifeEquipped && IsKnifeMode)
        {
            // 主动瞄准通过收刀和拔枪事务接回枪械。
            knifeReturnAt = Time.timeAsDouble;
            return;
        }

        if (aim && (IsKnifeMode || meleeActionActive || guardHeld))
        {
            return;
        }

        if (aim)
        {
            TryInterruptHitRecoveryForAction();
        }

        if (aim && !CanAct())
        {
            return;
        }

        if (aim)
        {
            if (controller.IsCrouching)
            {
                if (IsReloading && driver != null && driver.UsesNativeReloadLayerFade)
                {
                    aimWaitingForStand = true;
                    return;
                }
                controller.TrySetCrouching(false);
            }
            aimWaitingForStand = controller.IsFirearmStanceBlocked;
            if (aimWaitingForStand)
            {
                return;
            }
        }

        if (aim)
        {
            global::LeonController receiverValue1 = controller;
            if (!global::System.Object.ReferenceEquals(receiverValue1, null))
            {
                receiverValue1.TakeOverFreeViewAim();
            }
        }

        if (aim && !isAiming)
        {
            global::LeonController receiverValue2 = controller;
            if (!global::System.Object.ReferenceEquals(receiverValue2, null))
            {
                receiverValue2.SynchronizeEnterAimAngle();
            }

            if (driver == null || !driver.UsesNativePistolAim)
            {
                aimLayerWeight = 1f;
            }
            global::LeonAnimatorDriver receiverValue3 = driver;
            if (!global::System.Object.ReferenceEquals(receiverValue3, null))
            {
                receiverValue3.SetAimLayerWeight(aimLayerWeight);
            }
        }

        isAiming = aim;
        if (aim)
        {
            targetAimLayerWeight = 1f;
        }
        else
        {
            targetAimLayerWeight = 0f;
        }

        if (controller != null && controller.NewPipelineValid)
        {
            if (driver != null)
            {
                driver.SetAimState(aim);
            }

            if (animRig != null)
            {
                // 调用前缓存的当前里昂动画绑定组件。
                global::LeonAnimRig callReceiver6 = animRig;
                // 分支选出的反向动力学模式的瞄准。
                global::IKMode selectedValue5;
                if (aim)
                {
                    selectedValue5 = IKMode.Aim;
                }
                else
                {
                    selectedValue5 = IKMode.None;
                }

                callReceiver6.SetIKMode(selectedValue5);
            }
        }

        if (aim && (!IsReloading || driver == null
            || !driver.UsesNativeReloadLayerFade && !driver.TryReadNativeCqbrReload(out _)
                && !driver.IsNativeW870ReloadPlaying()))
        {
            controller.ChangeState(LeonState.Aiming);
        }
        else if (controller.currentState == LeonState.Aiming)
        {
            global::LeonController callReceiver8 = controller;
            global::LeonState selectedValue7;
            if (controller.MoveInput.magnitude > 0.1f)
            {
                selectedValue7 = LeonState.Walking;
            }
            else
            {
                selectedValue7 = LeonState.Idle;
            }

            callReceiver8.ChangeState(selectedValue7);
        }

        global::System.Action<bool> receiverValue9 = OnAimStateChanged;
        if (!global::System.Object.ReferenceEquals(receiverValue9, null))
        {
            receiverValue9.Invoke(aim);
        }
    }

    public bool IsAiming => isAiming;
    internal bool HasAimIntent => isAiming || aimWaitingForStand;
    public bool IsReloading => controller != null && controller.currentState == LeonState.Reloading;
    public bool IsKnifeMode => controller != null && controller.currentWeapon == WeaponType.Knife;
    internal bool IsHoldingTemporaryKnife => temporaryKnifeEquipped && IsKnifeMode;
    internal WeaponType TemporaryKnifeReturnWeapon => knifeReturnWeapon;

    public bool IsKnifeAttackActive
    {
        get
        {
            if (knifeModule != null)
            {
                return knifeModule.IsAttack;
            }
            else
            {
                return meleeActionActive && currentMeleeAction == FullBodyActionType.KnifeQuickAttack;
            }
        }
    }

    public bool IsParryPromptVisible
    {
        get
        {
            if (knifeModule != null)
            {
                return knifeModule.ShowParryPrompt;
            }
            else
            {
                return parryOpportunityOpen && parryOpportunitySource != null && !parryInputArmed && CanBeginParryAction;
            }
        }
    }

    public bool IsParrying
    {
        get
        {
            if (knifeModule != null)
            {
                return knifeModule.CanParryNow;
            }

            return parryInputArmed || currentMeleeAction == FullBodyActionType.KnifeParry;
        }
    }

    void Update()
    {
        if (controller == null)
        {
            return;
        }

        if (!controller.NewPipelineValid)
        {
            return;
        }

        UpdateTemporaryKnifeCarry();

        if (aimWaitingForStand && desiredAim && Time.timeScale > 0f)
        {
            HandleAim(true);
        }

        if (guardHeld && weaponHandler != null && !weaponHandler.HasUsableKnife())
        {
            HandleKnifeHold(false);
        }

        // 瞄准层权重通过Driver设置
        if (!Mathf.Approximately(aimLayerWeight, targetAimLayerWeight))
        {
            aimLayerWeight = Mathf.Lerp(aimLayerWeight, targetAimLayerWeight, Time.deltaTime * aimLayerBlendSpeed);
            if (Mathf.Abs(aimLayerWeight - targetAimLayerWeight) < 0.01f)
            {
                aimLayerWeight = targetAimLayerWeight;
            }

            if (driver != null)
            {
                driver.SetAimLayerWeight(aimLayerWeight);
            }
        }

        UpdateShootStateLock();
        UpdateReloadFireRequest();
        if (controller.IsFirearmStanceBlocked || IsFireBlockedByWeaponAction())
        {
            if (controller.currentState == LeonState.Shooting)
            {
                EndShoot();
            }

            ProcessQueuedKnifeToggle();
            return;
        }

        // Auto连发
        if (cqbrShotWaitingForAim && isAiming && driver != null && !driver.NativeCqbrBlocksFire)
        {
            cqbrShotWaitingForAim = false;
            ExecuteFirearmAttack();
        }

        UpdatePistolQueuedInput();
        UpdateW870QueuedInput();
        UpdateMagazineReloadQueuedInput();

        if (isShootHeld && controller.currentState == LeonState.Shooting
            && (driver == null || !driver.NativeCqbrBlocksFire))
        {
            global::LeonWeaponHandler receiverValue12 = weaponHandler;
            global::WeaponBase weapon;
            if (!global::System.Object.ReferenceEquals(receiverValue12, null))
            {
                weapon = receiverValue12.GetCurrentWeapon();
            }
            else
            {
                weapon = default;
            }

            if (weapon != null && weapon.data != null && weapon.data.fireMode == FireMode.Auto && weapon.CanFire())
            {
                bool fired = controller.FireWeapon();
                if (fired && driver != null)
                {
                    shootLockedUntil = Time.time + GetShootLockDuration(weapon);
                    shootReleaseQueued = false;
                    driver.TriggerFire(controller.GetCurrentAmmo() == 0);
                }
            }
        }

        ProcessQueuedKnifeToggle();
    }

    // ==================== 射击 ====================
    public void HandleShoot()
    {
        CommitAttackInput(Time.timeAsDouble);
    }

    public void CommitAttackInput(double time)
    {
        TryCommitAttackInput(time);
    }

    internal bool TryCommitAttackInput(double time)
    {
        if (knifeModule != null && knifeModule.Ready)
        {
            TryInterruptHitRecoveryForAction();
            knifeModule.CommitAttack(time);
            return true;
        }

        return TryExecuteFirearmAttack();
    }

    public void ExecuteFirearmAttack()
    {
        TryExecuteFirearmAttack();
    }

    private bool TryExecuteFirearmAttack()
    {
        if (controller == null || controller.IsFirearmStanceBlocked || IsFireBlockedByWeaponAction())
        {
            return false;
        }

        if (!isAiming || controller.currentWeapon == WeaponType.Knife)
        {
            // 未举枪时点击开火不留在预输入通道中等待，除非存在待恢复的举枪意图。
            if (inputBridge != null && inputBridge.HasAimIntentForReplay)
            {
                return false;
            }
            return true;
        }

        TryInterruptHitRecoveryForAction();
        if (!CanAct())
        {
            return false;
        }

        if (!isAiming && controller.currentState != LeonState.Aiming)
        {
            return true;
        }

        if (ProjectileBase.IsThrowable(controller.currentWeapon))
        {
            return weaponHandler != null && weaponHandler.TryThrowEquipped();
        }

        if (controller.currentState == LeonState.Reloading)
        {
            if (driver != null && (driver.UsesNativeReloadLayerFade || driver.TryReadNativeCqbrReload(out _)
                || driver.IsNativeW870ReloadPlaying()))
            {
                reloadFireRequested = true;
                reloadFireHeld = true;
                if (controller.currentWeapon is WeaponType.Shotgun or WeaponType.RiotGun or WeaponType.SpringfieldM1903)
                {
                    coordinator.RequestNativeW870ReloadStop();
                }
            }
            return true;
        }

        if (driver != null && driver.SupportsNativeW870Aim
            && (driver.NativeW870BlocksFire || controller.currentState == LeonState.Shooting))
        {
            w870TriggerQueued = true;
            w870TriggerQueuedAt = Time.timeAsDouble;
            w870ReloadQueued = false;
            return true;
        }

        if (driver != null && driver.UsesNativePistolAim
            && (driver.NativePistolBlocksFire || controller.currentState == LeonState.Shooting))
        {
            pistolTriggerQueued = true;
            pistolTriggerQueuedAt = Time.timeAsDouble;
            return true;
        }
        if (controller.currentState == LeonState.Shooting)
        {
            return true;
        }

        if (driver != null && driver.NativeCqbrBlocksFire)
        {
            cqbrShotWaitingForAim = true;
            return true;
        }
        if (controller.GetCurrentAmmo() <= 0)
        {
            VillageLeonDialogue.Report(controller, VillageSpeechCue.DryFire);
            if (driver != null && !driver.TryPlayNativePistolDryFire() && !driver.TryPlayNativeW870DryFire())
            {
                driver.TryPlayNativeCqbrDryFire();
            }
            global::LeonWeaponHandler receiverValue14 = weaponHandler;
            if (!global::System.Object.ReferenceEquals(receiverValue14, null))
            {
                global::WeaponBase receiverValue15 = receiverValue14.GetCurrentWeapon();
                if (!global::System.Object.ReferenceEquals(receiverValue15, null))
                {
                    global::WeaponAudio receiverValue16 = receiverValue15.WeaponAudioRef;
                    if (!global::System.Object.ReferenceEquals(receiverValue16, null))
                    {
                        receiverValue16.PlayDryFire();
                    }
                }
            }

            return true;
        }

        if (!controller.NewPipelineValid)
        {
            return true;
        }

        isShootHeld = true;
        controller.ChangeState(LeonState.Shooting);
        bool fired = controller.FireWeapon();
        if (!fired)
        {
            isShootHeld = false;
            global::LeonController callReceiver18 = controller;
            global::LeonState selectedValue17;
            if (isAiming)
            {
                selectedValue17 = LeonState.Aiming;
            }
            else
            {
                selectedValue17 = LeonState.Idle;
            }

            callReceiver18.ChangeState(selectedValue17);
            return true;
        }

        if (driver != null)
        {
            driver.TriggerFire(controller.GetCurrentAmmo() == 0);
        }

        global::LeonWeaponHandler receiverValue19 = weaponHandler;
        global::WeaponBase weapon;
        if (!global::System.Object.ReferenceEquals(receiverValue19, null))
        {
            weapon = receiverValue19.GetCurrentWeapon();
        }
        else
        {
            weapon = default;
        }

        shootLockedUntil = Time.time + GetShootLockDuration(weapon);
        shootReleaseQueued = false;
        return true;
    }

    public void HandleShootRelease()
    {
        CommitAttackReleased(Time.timeAsDouble);
    }

    public void CommitAttackReleased(double time)
    {
        if (knifeModule != null && knifeModule.Ready)
        {
            knifeModule.CommitAttackReleased(time);
        }
        else
        {
            ExecuteFirearmAttackReleased();
        }
    }

    public void ExecuteFirearmAttackReleased()
    {
        cqbrShotWaitingForAim = false;
        reloadFireHeld = false;
        isShootHeld = false;
        if (controller == null || controller.currentState != LeonState.Shooting)
        {
            return;
        }

        if (Time.time >= shootLockedUntil)
        {
            EndShoot();
            return;
        }

        shootReleaseQueued = true;
    }

    private void UpdateShootStateLock()
    {
        if (controller == null || controller.currentState != LeonState.Shooting)
        {
            return;
        }

        if (Time.time < shootLockedUntil)
        {
            return;
        }

        global::LeonWeaponHandler receiverValue21 = weaponHandler;
        global::WeaponBase weapon;
        if (!global::System.Object.ReferenceEquals(receiverValue21, null))
        {
            weapon = receiverValue21.GetCurrentWeapon();
        }
        else
        {
            weapon = default;
        }

        bool isAuto = weapon != null && weapon.data != null && weapon.data.fireMode == FireMode.Auto;
        if (!isAuto || !isShootHeld || shootReleaseQueued)
        {
            EndShoot();
        }
    }

    private float GetShootLockDuration(WeaponBase weapon)
    {
        float lockDuration = Mathf.Max(0f, fireInterval);
        if (weapon != null && weapon.data != null)
        {
            if (weapon.data.weaponType is WeaponType.RiotGun or WeaponType.Stingray)
            {
                // 半自动枪由自身射击间隔控制，允许下一次扣扳机打断上一发的回稳尾段。
                return weapon.GetFireInterval();
            }
            lockDuration = Mathf.Max(lockDuration, weapon.GetFireInterval());
            bool nativePistol = weapon.data.weaponType == WeaponType.Pistol && driver != null && driver.UsesNativePistolAim;
            if (weapon.data.fireMode != FireMode.Auto && !nativePistol)
            {
                lockDuration = Mathf.Max(lockDuration, shootAnimationLockTime);
            }
        }
        else
        {
            lockDuration = Mathf.Max(lockDuration, shootAnimationLockTime);
        }

        return lockDuration;
    }

    void EndShoot()
    {
        shootLockedUntil = 0f;
        shootReleaseQueued = false;
        if (controller.currentState == LeonState.Shooting)
        {
            global::LeonController callReceiver25 = controller;
            global::LeonState selectedValue24;
            if (isAiming)
            {
                selectedValue24 = LeonState.Aiming;
            }
            else
            {
                global::LeonState selectedValue23;
                if (controller.MoveInput.magnitude > 0.1f)
                {
                    selectedValue23 = LeonState.Walking;
                }
                else
                {
                    selectedValue23 = LeonState.Idle;
                }

                selectedValue24 = (selectedValue23);
            }

            callReceiver25.ChangeState(selectedValue24);
        }

        NotifyInputWindowOpened();
    }

    public void ForceStopShoot()
    {
        cqbrShotWaitingForAim = false;
        pistolTriggerQueued = false;
        w870TriggerQueued = false;
        w870ReloadQueued = false;
        magazineReloadQueued = false;
        ClearReloadFireRequest();
        isShootHeld = false;
        shootLockedUntil = 0f;
        shootReleaseQueued = false;
        if (fireRoutine != null)
        {
            StopCoroutine(fireRoutine);
            fireRoutine = null;
        }

    }

    public void InterruptForQTE()
    {
        global::KnifeCombatModule receiverValue26 = knifeModule;
        if (!global::System.Object.ReferenceEquals(receiverValue26, null))
        {
            receiverValue26.Interrupt(false);
        }

        ClearParryState(true);
        ForceStopShoot();
        ForceAimOff();
        ForceExitKnifeMode();
    }

    // ==================== 换弹 ====================
    internal bool TryCancelReloadForSwitch()
    {
        if (!IsReloading || currentReloadTxId < 0 || coordinator == null
            || coordinator.CurrentWeaponTransactionId != currentReloadTxId
            || !coordinator.TryInterruptReloadForSwitch())
        {
            return false;
        }
        if (controller.currentState == LeonState.Reloading && currentReloadTxId < 0)
        {
            RestoreStateAfterWeaponAction();
        }
        return !IsReloading;
    }

    public void HandleReload()
    {
        TryHandleReload();
    }

    internal bool TryHandleReload()
    {
        if (knifeModule != null && knifeModule.Active)
        {
            return false;
        }

        if (controller.currentWeapon == WeaponType.Knife)
        {
            return true;
        }

        TryInterruptHitRecoveryForAction();
        if (meleeActionActive || guardHeld || !CanAct() || IsFireBlockedByWeaponAction())
        {
            return false;
        }

        if (controller.currentState == LeonState.Reloading)
        {
            return true;
        }

        if (controller.currentState == LeonState.Shooting || (driver != null && driver.NativeW870FireCycleActive))
        {
            if (driver != null && driver.SupportsNativeW870Aim && controller.CanReload())
            {
                w870ReloadQueued = true;
                w870ReloadQueuedAt = Time.timeAsDouble;
                w870TriggerQueued = false;
                return true;
            }

            if (controller.CanReload())
            {
                magazineReloadQueued = true;
                magazineReloadQueuedAt = Time.timeAsDouble;
                return true;
            }

            return true;
        }

        if (!controller.CanReload() || !controller.NewPipelineValid)
        {
            return true;
        }

        bool ok = coordinator.RequestWeaponAction(coordinator.CreateActionRequest("玩家战斗入口", GameArchitecture.ActionKind.Reload), controller.currentWeapon).HasAccept;
        if (!ok)
        {
            return false;
        }

        magazineReloadQueued = false;
        currentReloadTxId = coordinator.CurrentWeaponTransactionId;
        pistolTriggerQueued = false;
        cqbrReloadStartedEmpty = controller.GetCurrentAmmo() == 0;
        controller.ChangeState(LeonState.Reloading);
        controller.StartReload();
        BeginShotgunShellReloadIfNeeded(currentReloadTxId);
        global::System.Action<bool> receiverValue27 = OnReloadingChanged;
        if (!global::System.Object.ReferenceEquals(receiverValue27, null))
        {
            receiverValue27.Invoke(true);
        }

        return true;
    }

    private void UpdateReloadFireRequest()
    {
        if (!reloadFireRequested || !isAiming || driver == null
            || controller.currentWeapon is not (WeaponType.Pistol or WeaponType.Rifle or WeaponType.Shotgun or WeaponType.SpringfieldM1903 or WeaponType.RiotGun or WeaponType.Stingray))
        {
            return;
        }

        if (IsReloading)
        {
            if (controller.currentWeapon is WeaponType.Shotgun or WeaponType.RiotGun or WeaponType.SpringfieldM1903)
            {
                return;
            }
            if (controller.GetCurrentAmmo() == 0 || !CanInterruptMagazineReloadForFire())
            {
                return;
            }

            bool held = reloadFireHeld;
            if (coordinator.InterruptNativeMagazineReloadForFire())
            {
                reloadFireRequested = true;
                reloadFireHeld = held;
                RestoreStateAfterWeaponAction();
            }
            return;
        }

        if (controller.currentState != LeonState.Aiming || controller.IsFirearmStanceBlocked
            || IsFireBlockedByWeaponAction() || driver.NativeCqbrBlocksFire || driver.NativeW870BlocksFire || driver.NativeW870ReloadActive
            || driver.NativePistolReloadActive || driver.NativePistolBlocksFire
            || driver.IsNativeW870ReloadPlaying() || driver.WeaponActionLayerWeight > 0.05f)
        {
            return;
        }

        bool keepFiring = reloadFireHeld;
        ClearReloadFireRequest();
        ExecuteFirearmAttack();
        if (!keepFiring)
        {
            ExecuteFirearmAttackReleased();
        }
    }

    private bool CanInterruptMagazineReloadForFire()
    {
        if (coordinator == null || driver == null)
        {
            return false;
        }

        bool startedEmpty = cqbrReloadStartedEmpty;
        if (controller.currentWeapon == WeaponType.Pistol)
        {
            startedEmpty = driver.NativePistolEmptyReload;
        }

        return coordinator.CanInterruptReloadForFire(startedEmpty);
    }

    private void ClearReloadFireRequest()
    {
        reloadFireRequested = false;
        reloadFireHeld = false;
    }

    private void UpdatePistolQueuedInput()
    {
        if (!pistolTriggerQueued)
        {
            return;
        }
        if (Time.timeAsDouble - pistolTriggerQueuedAt > FirearmQueueLifetime)
        {
            pistolTriggerQueued = false;
            return;
        }
        if (driver == null || !driver.UsesNativePistolAim || !isAiming || !CanAct())
        {
            pistolTriggerQueued = false;
            return;
        }
        if (driver.NativePistolBlocksFire || controller.currentState == LeonState.Shooting || controller.currentState == LeonState.Reloading)
        {
            return;
        }

        pistolTriggerQueued = false;
        ExecuteFirearmAttack();
        ExecuteFirearmAttackReleased();
    }

    private void UpdateW870QueuedInput()
    {
        if (!w870TriggerQueued && !w870ReloadQueued)
        {
            return;
        }
        double now = Time.timeAsDouble;
        if (w870TriggerQueued && now - w870TriggerQueuedAt > FirearmQueueLifetime)
        {
            w870TriggerQueued = false;
        }
        if (w870ReloadQueued && now - w870ReloadQueuedAt > W870ReloadQueueLifetime)
        {
            w870ReloadQueued = false;
        }
        if (!w870TriggerQueued && !w870ReloadQueued)
        {
            return;
        }
        if (driver == null || !driver.SupportsNativeW870Aim || !CanAct())
        {
            w870TriggerQueued = false;
            w870ReloadQueued = false;
            return;
        }
        bool waitForCycle = driver.NativeW870FireCycleActive
            && (w870ReloadQueued || controller.currentWeapon is not (WeaponType.RiotGun or WeaponType.Stingray));
        if (IsReloading || controller.currentState == LeonState.Shooting || waitForCycle)
        {
            return;
        }
        if (w870ReloadQueued)
        {
            w870ReloadQueued = false;
            TryHandleReload();
            return;
        }
        if (!isAiming || driver.NativeW870BlocksFire || driver.WeaponActionLayerWeight > 0.05f)
        {
            return;
        }
        var weapon = weaponHandler.GetCurrentWeapon();
        if (weapon == null || (weapon.currentAmmo > 0 && !weapon.CanFire()))
        {
            return;
        }
        w870TriggerQueued = false;
        ExecuteFirearmAttack();
        ExecuteFirearmAttackReleased();
    }

    private void UpdateMagazineReloadQueuedInput()
    {
        if (!magazineReloadQueued)
        {
            return;
        }

        if (Time.timeAsDouble - magazineReloadQueuedAt > FirearmQueueLifetime)
        {
            magazineReloadQueued = false;
            return;
        }

        if (controller == null || !CanAct() || IsFireBlockedByWeaponAction())
        {
            return;
        }

        if (controller.currentState == LeonState.Shooting || controller.currentState == LeonState.Reloading)
        {
            return;
        }

        magazineReloadQueued = false;
        TryHandleReload();
    }

    private void OnReloadAnimCompleted(AnimationActionTransaction tx)
    {
        if (!controller.NewPipelineValid)
        {
            return;
        }

        if (tx.transactionId != currentReloadTxId)
        {
            return;
        }

        if (tx.weaponActionType != WeaponActionType.Reload)
        {
            return;
        }

        // 在 Weapon Action 图层权重撤掉之前，先恢复瞄准表现
        if (isAiming && driver != null)
        {
            driver.SetAimState(true);
            aimLayerWeight = targetAimLayerWeight;
            driver.SetAimLayerWeight(aimLayerWeight);
        }

        if (IsShotgunReloadTransaction(tx))
        {
            shotgunShellReloadAnimationCompleted = true;
            TryCompleteShotgunShellReload(tx.transactionId);
            return;
        }

        if ((tx.sourceWeaponType is WeaponType.Shotgun or WeaponType.RiotGun or WeaponType.SpringfieldM1903)
            && driver != null && driver.NativeW870ReloadActive)
        {
            weaponHandler.CancelReload(tx.sourceWeaponType);
        }
        else
        {
            weaponHandler.CompleteReload(tx.transactionId);
        }
        if (coordinator != null)
        {
            bool ok = coordinator.CompleteReloadAfterBusinessCommit(tx.transactionId);
            if (!ok)
            {
                Debug.LogError("[LeonCombat] CompleteReloadAfterBusinessCommit 失败: txId=" + tx.transactionId + " currentReloadTxId=" + currentReloadTxId + " txAction=" + tx.weaponActionType + " phase=" + coordinator.CurrentPhase + " hasActiveWeaponTx=" + coordinator.HasActiveWeaponAction + " entrySeq=" + tx.stateEntrySequence + " WeaponAction=unknown");
            }
        }
    }

    private void OnReloadAnimExited(AnimationActionTransaction tx)
    {
        if (!controller.NewPipelineValid)
        {
            return;
        }

        if (tx.transactionId != currentReloadTxId)
        {
            return;
        }

        if (tx.weaponActionType != WeaponActionType.Reload)
        {
            return;
        }

        currentReloadTxId = -1;
        StopShotgunShellReload(false);
        global::System.Action<bool> receiverValue28 = OnReloadingChanged;
        if (!global::System.Object.ReferenceEquals(receiverValue28, null))
        {
            receiverValue28.Invoke(false);
        }

        if (controller.currentState == LeonState.Reloading)
        {
            RestoreStateAfterWeaponAction();
        }

        global::System.Action receiverValue29 = OnReloadFullyExited;
        if (!global::System.Object.ReferenceEquals(receiverValue29, null))
        {
            receiverValue29.Invoke();
        }

        NotifyInputWindowOpened();
    }

    /// <summary>
    /// 武器动作完全退出后，根据持续输入恢复真实的战斗状态。
    /// 不能只按移动输入恢复，否则按住瞄准完成换弹后会错误进入普通移动。
    /// </summary>
    private void RestoreStateAfterWeaponAction()
    {
        if (controller == null)
        {
            return;
        }

        if (isAiming)
        {
            controller.ChangeState(LeonState.Aiming);
            global::LeonAnimatorDriver receiverValue30 = driver;
            if (!global::System.Object.ReferenceEquals(receiverValue30, null))
            {
                receiverValue30.SetAimState(true);
            }

            targetAimLayerWeight = 1f;
            global::LeonAnimRig receiverValue31 = animRig;
            if (!global::System.Object.ReferenceEquals(receiverValue31, null))
            {
                receiverValue31.SetIKMode(IKMode.Aim);
            }

            return;
        }

        global::LeonController callReceiver33 = controller;
        global::LeonState selectedValue32;
        if (controller.MoveInput.magnitude > 0.1f)
        {
            selectedValue32 = LeonState.Walking;
        }
        else
        {
            selectedValue32 = LeonState.Idle;
        }

        callReceiver33.ChangeState(selectedValue32);
    }

    private void BeginShotgunShellReloadIfNeeded(int transactionId)
    {
        if (!shotgunShellByShellReload || controller == null || controller.currentWeapon != WeaponType.Shotgun
            || driver != null && driver.NativeW870ReloadActive)
        {
            return;
        }

        StopShotgunShellReload(false);
        shotgunShellReloadTxId = transactionId;
        shotgunShellReloadAnimationCompleted = false;
        shotgunShellReloadLoadsCompleted = false;
        shotgunShellReloadRoutine = StartCoroutine(ShotgunShellReloadRoutine(transactionId));
    }

    private IEnumerator ShotgunShellReloadRoutine(int transactionId)
    {
        float initialDelay = Mathf.Max(0f, shotgunShellLoadInitialDelay);
        if (initialDelay > 0f)
        {
            float readyAt = Time.time + initialDelay;
            do
            {
                yield return null;
            }
            while (Time.time < readyAt);
        }

        while (IsShotgunShellReloadActive(transactionId) && weaponHandler != null && weaponHandler.CanLoadOneRoundFromReserve(WeaponType.Shotgun))
        {
            weaponHandler.LoadOneRoundFromReserve(WeaponType.Shotgun, transactionId);
            if (!weaponHandler.CanLoadOneRoundFromReserve(WeaponType.Shotgun))
            {
                break;
            }

            float nextShellAt = Time.time + Mathf.Max(0.05f, shotgunShellLoadInterval);
            do
            {
                yield return null;
            }
            while (Time.time < nextShellAt);
        }

        shotgunShellReloadLoadsCompleted = true;
        shotgunShellReloadRoutine = null;
        TryCompleteShotgunShellReload(transactionId);
    }

    private bool IsShotgunShellReloadActive(int transactionId)
    {
        return transactionId == currentReloadTxId && transactionId == shotgunShellReloadTxId && controller != null && controller.currentWeapon == WeaponType.Shotgun && controller.currentState == LeonState.Reloading;
    }

    internal bool IsShotgunReloadTransaction(AnimationActionTransaction tx)
    {
        return shotgunShellByShellReload && tx.weaponActionType == WeaponActionType.Reload && tx.transactionId == shotgunShellReloadTxId && tx.sourceWeaponType == WeaponType.Shotgun;
    }

    private void TryCompleteShotgunShellReload(int transactionId)
    {
        if (transactionId != currentReloadTxId || transactionId != shotgunShellReloadTxId || !shotgunShellReloadAnimationCompleted)
        {
            return;
        }

        if (!shotgunShellReloadLoadsCompleted && weaponHandler != null && weaponHandler.CanLoadOneRoundFromReserve(WeaponType.Shotgun))
        {
            return;
        }

        global::LeonWeaponHandler receiverValue34 = weaponHandler;
        if (!global::System.Object.ReferenceEquals(receiverValue34, null))
        {
            receiverValue34.CancelReload(WeaponType.Shotgun);
        }

        shotgunShellReloadTxId = -1;
        shotgunShellReloadAnimationCompleted = false;
        shotgunShellReloadLoadsCompleted = false;
        if (coordinator == null)
        {
            return;
        }

        bool ok = coordinator.CompleteReloadAfterBusinessCommit(transactionId);
        if (!ok)
        {
            Debug.LogError("[LeonCombat] 霰弹枪逐发装填提交失败: txId=" + transactionId + " currentReloadTxId=" + currentReloadTxId + " phase=" + coordinator.CurrentPhase + " hasActiveWeaponTx=" + coordinator.HasActiveWeaponAction);
        }
    }

    private void StopShotgunShellReload(bool cancelWeaponReload)
    {
        if (shotgunShellReloadRoutine != null)
        {
            StopCoroutine(shotgunShellReloadRoutine);
            shotgunShellReloadRoutine = null;
        }

        shotgunShellReloadTxId = -1;
        shotgunShellReloadAnimationCompleted = false;
        shotgunShellReloadLoadsCompleted = false;
        if (cancelWeaponReload)
        {
            global::LeonWeaponHandler receiverValue35 = weaponHandler;
            if (!global::System.Object.ReferenceEquals(receiverValue35, null))
            {
                receiverValue35.CancelReload(WeaponType.Shotgun);
            }
        }
    }

    // ==================== 近战 ====================
    /// <summary>校验木箱交互并启动对应的近战动画，在接触帧执行破坏。</summary>
    public bool TryStartWoodenBoxMelee(DestructibleWoodenBox target)
    {
        if (target == null || !CanAct() || controller.currentState == LeonState.Reloading || controller.currentState == LeonState.Shooting || !target.CanInteract(transform))
        {
            return false;
        }

        FullBodyActionType action = target.SelectMeleeAction(transform, controller.currentWeapon);
        if (driver == null || !driver.HasPreparedMeleeState(action))
        {
            return false;
        }

        ForceStopShoot();
        ForceAimOff();
        pendingWoodenBoxMeleeTarget = target;
        BindBoxStrikeBones(action);
        if (StartMeleeAction(action))
        {
            return true;
        }

        pendingWoodenBoxMeleeTarget = null;
        return false;
    }

    public void HandleParry()
    {
        if (!IsParryPromptVisible)
        {
            return;
        }

        ForceStopShoot();
        ForceAimOff();
        parryInputArmed = true;
        if (guardHeld)
        {
            parryPressedTime = guardBeginTime;
        }
        else
        {
            parryPressedTime = Time.time;
        }

        parryOpportunityOpen = false;
        global::LeonWeaponVisualController receiverValue37 = weaponVisualController;
        if (!global::System.Object.ReferenceEquals(receiverValue37, null))
        {
            receiverValue37.SetKnifeModeVisible(true);
        }

        if (StartMeleeAction(FullBodyActionType.KnifeParry))
        {
            controller.ChangeState(LeonState.Parrying);
            return;
        }

        ClearParryState(true);
    }

    public void OpenParryOpportunity(VillagerController source)
    {
        if (source == null || parryInputArmed || !CanBeginParryAction)
        {
            return;
        }

        parryOpportunitySource = source;
        parryOpportunityOpen = true;
        if (guardHeld)
        {
            HandleParry();
        }
    }

    public void CloseParryOpportunity(VillagerController source)
    {
        if (source == null || source != parryOpportunitySource)
        {
            return;
        }

        parryOpportunityOpen = false;
        if (!parryInputArmed)
        {
            parryOpportunitySource = null;
        }
    }

    public KnifeParryResult TryResolveParry(VillagerController source, Vector3 contactPoint, Vector3 attackDirection)
    {
        if (!parryInputArmed || source == null || source != parryOpportunitySource || (!guardHeld && Time.time - parryPressedTime > parryActiveDuration) || controller == null || controller.currentState == LeonState.Dead || controller.currentState == LeonState.Staggered || controller.currentState == LeonState.QTE)
        {
            return KnifeParryResult.None;
        }

        float inputAge = Mathf.Max(0f, Time.time - parryPressedTime);
        KnifeParryResult result;
        if (inputAge <= perfectParryWindow)
        {
            result = KnifeParryResult.Perfect;
        }
        else
        {
            result = KnifeParryResult.Normal;
        }

        ConsumeKnifeDurability(knifeParryDurabilityCost);
        parryInputArmed = false;
        parryOpportunityOpen = false;
        parryOpportunitySource = null;
        PlayParryFeedback(source, contactPoint, attackDirection, result);
        return result;
    }

    private bool CanBeginParryAction => controller != null && controller.NewPipelineValid && controller.currentState != LeonState.Dead && controller.currentState != LeonState.Staggered && controller.currentState != LeonState.QTE && controller.currentState != LeonState.Reloading && !meleeActionActive && weaponHandler != null && weaponHandler.HasUsableKnife() && (weaponHandler == null || !weaponHandler.IsSwitching);

    /// <summary>
    /// 切换小刀常驻装备模式。小刀会保持装备，直到下一次切换回手枪。
    /// </summary>
    public void ToggleKnifeMode()
    {
        if (knifeModule != null)
        {
            return;
        }

        if (ShouldQueueKnifeToggle())
        {
            queuedKnifeToggle = !queuedKnifeToggle;
            return;
        }

        TryToggleKnifeMode();
    }

    private void ProcessQueuedKnifeToggle()
    {
        if (!queuedKnifeToggle || ShouldQueueKnifeToggle())
        {
            return;
        }

        queuedKnifeToggle = false;
        TryToggleKnifeMode();
    }

    private bool ShouldQueueKnifeToggle()
    {
        return meleeActionActive || (weaponHandler != null && weaponHandler.IsSwitching);
    }

    private bool TryToggleKnifeMode()
    {
        if (controller == null || weaponHandler == null || !controller.NewPipelineValid)
        {
            return false;
        }

        if (controller.currentState == LeonState.Dead || controller.currentState == LeonState.Staggered || controller.currentState == LeonState.QTE || controller.currentState == LeonState.Reloading)
        {
            return false;
        }

        ForceStopShoot();
        ForceAimOff();
        bool enteringKnifeMode = controller.currentWeapon != WeaponType.Knife;
        if (enteringKnifeMode)
        {
            if (IsGunWeapon(controller.currentWeapon))
            {
                weaponBeforeKnife = controller.currentWeapon;
            }
            else
            {
                weaponBeforeKnife = WeaponType.Pistol;
            }
        }

        WeaponType targetWeapon;
        if (enteringKnifeMode)
        {
            targetWeapon = WeaponType.Knife;
        }
        else
        {
            targetWeapon = weaponBeforeKnife;
        }

        if (weaponHandler.SwitchTo(targetWeapon))
        {
            return true;
        }

        if (!enteringKnifeMode && targetWeapon != WeaponType.Pistol && weaponHandler.SwitchTo(WeaponType.Pistol))
        {
            weaponBeforeKnife = WeaponType.Pistol;
            return true;
        }

        Debug.LogWarning("[里昂战斗] 小刀切换被拒绝：" + controller.currentWeapon + " -> " + targetWeapon);
        return false;
    }

    /// <summary>
    /// 按住进入防守姿态，松开恢复原枪，不改变已装备枪械和弹药。
    /// </summary>
    public void HandleKnifeHold(bool held)
    {
        CommitGuardInput(held, Time.timeAsDouble);
    }

    public void CommitGuardInput(bool held, double timeValue)
    {
        if (held)
        {
            TryInterruptHitRecoveryForAction();
        }

        if (knifeModule != null)
        {
            knifeModule.CommitGuard(held, timeValue);
            return;
        }

        if (held)
        {
            if (guardHeld || !CanBeginParryAction || !CanAct() || IsFireBlockedByWeaponAction())
            {
                return;
            }

            guardHeld = true;
            guardBeginTime = Time.time;
            ForceStopShoot();
            ForceAimOff();
            ApplyGuardPose();
            if (IsParryPromptVisible)
            {
                HandleParry();
            }

            return;
        }

        guardHeld = false;
        if (!meleeActionActive)
        {
            ClearParryState(false);
            RestoreFirearmPose();
        }
    }

    private void ApplyGuardPose()
    {
        global::LeonAnimatorDriver receiverValue41 = driver;
        if (!global::System.Object.ReferenceEquals(receiverValue41, null))
        {
            receiverValue41.SetKnifeMode(true);
        }

        global::LeonAnimRig receiverValue42 = animRig;
        if (!global::System.Object.ReferenceEquals(receiverValue42, null))
        {
            receiverValue42.SetWeapon(WeaponType.Knife);
        }

        global::LeonAnimRig receiverValue43 = animRig;
        if (!global::System.Object.ReferenceEquals(receiverValue43, null))
        {
            receiverValue43.EndKnifeActionIK();
        }

        global::LeonWeaponVisualController receiverValue44 = weaponVisualController;
        if (!global::System.Object.ReferenceEquals(receiverValue44, null))
        {
            receiverValue44.SetKnifeModeVisible(true);
        }

        controller.ChangeState(LeonState.Parrying);
    }

    private void RestoreFirearmPose()
    {
        if (controller == null)
        {
            return;
        }

        global::LeonAnimatorDriver receiverValue45 = driver;
        if (!global::System.Object.ReferenceEquals(receiverValue45, null))
        {
            receiverValue45.SetKnifeMode(IsKnifeMode);
        }

        if (!IsKnifeMode)
        {
            global::LeonAnimatorDriver receiverValue46 = driver;
            bool? optionalValue47;
            if (!global::System.Object.ReferenceEquals(receiverValue46, null))
            {
                optionalValue47 = receiverValue46.SetWeaponType(controller.currentWeapon);
            }
            else
            {
                optionalValue47 = default;
            }
        }

        global::LeonAnimRig receiverValue48 = animRig;
        if (!global::System.Object.ReferenceEquals(receiverValue48, null))
        {
            receiverValue48.SetWeapon(controller.currentWeapon);
        }

        global::LeonAnimRig receiverValue49 = animRig;
        if (!global::System.Object.ReferenceEquals(receiverValue49, null))
        {
            receiverValue49.EndKnifeActionIK();
        }

        global::LeonWeaponVisualController receiverValue50 = weaponVisualController;
        if (!global::System.Object.ReferenceEquals(receiverValue50, null))
        {
            receiverValue50.SetKnifeModeVisible(IsKnifeMode);
        }

        if (controller.currentState == LeonState.Parrying)
        {
            global::LeonController callReceiver52 = controller;
            global::LeonState selectedValue51;
            if (controller.MoveInput.magnitude > 0.1f)
            {
                selectedValue51 = LeonState.Walking;
            }
            else
            {
                selectedValue51 = LeonState.Idle;
            }

            callReceiver52.ChangeState(selectedValue51);
        }
    }

    private void HandleKnifeAttack()
    {
        if (controller == null || !controller.NewPipelineValid || controller.currentState == LeonState.Dead || controller.currentState == LeonState.Staggered || controller.currentState == LeonState.QTE)
        {
            return;
        }

        if (controller.currentState == LeonState.Reloading || controller.currentState == LeonState.Traversing || IsFireBlockedByWeaponAction())
        {
            return;
        }

        if (weaponHandler == null || !weaponHandler.HasUsableKnife())
        {
            return;
        }

        if (meleeActionActive)
        {
            if (allowBufferedKnifeAttack && currentMeleeAction == FullBodyActionType.KnifeQuickAttack)
            {
                queuedKnifeAttack = true;
            }

            return;
        }

        queuedKnifeAttack = false;
        ForceStopShoot();
        ForceAimOff();
        StartMeleeAction(FullBodyActionType.KnifeQuickAttack);
    }

    private bool StartMeleeAction(FullBodyActionType action, int qteSessionId = 0, float normalizedStart = 0f)
    {
        if (coordinator == null || !coordinator.RequestMeleeAction(action, qteSessionId, normalizedStart))
        {
            return false;
        }

        currentMeleeTxId = coordinator.CurrentFullBodyTransactionId;
        currentMeleeAction = action;
        meleeActionActive = true;
        if (action == FullBodyActionType.KnifeQuickAttack || action == FullBodyActionType.KnifeParry)
        {
            global::LeonWeaponVisualController receiverValue53 = weaponVisualController;
            if (!global::System.Object.ReferenceEquals(receiverValue53, null))
            {
                receiverValue53.SetKnifeModeVisible(true);
            }
        }

        if (action == FullBodyActionType.KnifeQuickAttack)
        {
            controller.TriggerMeleeCameraPush();
        }

        controller.ChangeState(LeonState.MeleeAttacking);
        return true;
    }

    /// <summary>
    /// 后续硬直快速反应事件调用的体术入口。
    /// 普通输入不得传入伪造会话编号。
    /// </summary>
    public bool TryStartQTEBodyTechnique(int techniqueIndex, int qteSessionId, VillagerQTEParticipant target = null)
    {
        if (knifeModule != null && !knifeModule.YieldToMeleeFinisher())
        {
            return false;
        }

        if (qteSessionId <= 0 || IsKnifeMode && !IsHoldingTemporaryKnife || meleeActionActive)
        {
            return false;
        }

        FullBodyActionType action;
        if (techniqueIndex == 1)
        {
            action = FullBodyActionType.QTESpinningHookKick;
        }
        else
        {
            action = FullBodyActionType.QTERightCutKick;
        }

        ForceStopShoot();
        ForceAimOff();
        pendingEnemyMeleeTarget = target;
        float normalizedStart = 0f;
        if (target != null)
        {
            float distance = Vector3.ProjectOnPlane(target.transform.position - transform.position, Vector3.up).magnitude;
            float approachFrames = Mathf.Max(0f, distance - EnemyKickReach) * 60f / 3.4f;
            float startFrame = Mathf.Clamp(51f - approachFrames, 18f, 42f);
            normalizedStart = startFrame / MeleeActionKinds.EnemyKickFrames(action);
        }
        if (StartMeleeAction(action, qteSessionId, normalizedStart))
        {
            return true;
        }
        pendingEnemyMeleeTarget = null;
        return false;
    }

    private void OnMeleeActionCompleted(AnimationActionTransaction tx)
    {
        if (tx.transactionId != currentMeleeTxId)
        {
            return;
        }

        switch (tx.fullBodyActionType)
        {
            case FullBodyActionType.KnifeQuickAttack:
            case FullBodyActionType.KnifeParry:
                coordinator.CompleteMeleeAction();
                break;
            case FullBodyActionType.QTERightCutKick:
            case FullBodyActionType.QTESpinningHookKick:
            case FullBodyActionType.WoodenBoxKick:
            case FullBodyActionType.WoodenBoxStomp:
            case FullBodyActionType.WoodenBoxElbow:
            case FullBodyActionType.WoodenBoxPistolElbow:
                coordinator.CompleteMeleeAction();
                break;
        }
    }

    private void OnMeleeActionExited(AnimationActionTransaction tx)
    {
        if (tx.transactionId != currentMeleeTxId)
        {
            return;
        }

        // 刚退出或中断的动作是否为小刀招架。
        bool wasParry = tx.fullBodyActionType == FullBodyActionType.KnifeParry;
        // 当前动作退出后是否立即衔接下一次小刀攻击。
        bool restartKnifeAttack = tx.fullBodyActionType == FullBodyActionType.KnifeQuickAttack && queuedKnifeAttack && weaponHandler != null && weaponHandler.HasUsableKnife();
        currentMeleeTxId = -1;
        currentMeleeAction = FullBodyActionType.None;
        meleeActionActive = false;
        queuedKnifeAttack = false;
        pendingWoodenBoxMeleeTarget = null;
        pendingEnemyMeleeTarget = null;
        if (wasParry)
        {
            ClearParryState(true);
        }

        if (controller.currentState != LeonState.Dead && controller.currentState != LeonState.QTE && controller.currentState != LeonState.Staggered)
        {
            global::LeonController callReceiver56 = controller;
            global::LeonState selectedValue55;
            if (controller.MoveInput.magnitude > 0.1f)
            {
                selectedValue55 = LeonState.Walking;
            }
            else
            {
                selectedValue55 = LeonState.Idle;
            }

            callReceiver56.ChangeState(selectedValue55);
        }

        if (guardHeld && weaponHandler != null && weaponHandler.HasUsableKnife())
        {
            ApplyGuardPose();
        }
        else
        {
            RestoreFirearmPose();
        }

        if (restartKnifeAttack)
        {
            StartMeleeAction(FullBodyActionType.KnifeQuickAttack);
        }
        else
        {
            NotifyInputWindowOpened();
        }
    }

    private void OnMeleeActionInterrupted(AnimationActionTransaction tx)
    {
        if (tx.transactionId != currentMeleeTxId)
        {
            return;
        }

        // 刚退出或中断的动作是否为小刀招架。
        bool wasParry = tx.fullBodyActionType == FullBodyActionType.KnifeParry;
        currentMeleeTxId = -1;
        currentMeleeAction = FullBodyActionType.None;
        meleeActionActive = false;
        queuedKnifeAttack = false;
        pendingWoodenBoxMeleeTarget = null;
        pendingEnemyMeleeTarget = null;
        guardHeld = false;
        RestoreFirearmPose();
        if (wasParry)
        {
            ClearParryState(true);
        }
    }

    private void OnMeleeHitWindow(AnimationActionTransaction tx)
    {
        if (tx.transactionId != currentMeleeTxId)
        {
            return;
        }

        if (tx.fullBodyActionType == FullBodyActionType.KnifeQuickAttack)
        {
            global::LeonWeaponHandler receiverValue57 = weaponHandler;
            WeaponBase knife;
            if (!global::System.Object.ReferenceEquals(receiverValue57, null))
            {
                knife = receiverValue57.GetWeapon(WeaponType.Knife);
            }
            else
            {
                knife = default;
            }

            if (knife == null || knife.data == null)
            {
                Debug.LogError("[LeonCombat] 小刀命中窗口触发，但小刀武器数据未绑定");
                return;
            }

            if (knife.FireAt(transform.position + transform.forward * 1.2f + Vector3.up))
            {
                ConsumeKnifeDurability(knifeAttackDurabilityCost);
            }

            return;
        }

        if (MeleeActionKinds.IsEnemyKick(tx.fullBodyActionType) && tx.qteSessionId > 0)
        {
            if (OnQTEBodyTechniqueHit != null)
            {
                OnQTEBodyTechniqueHit.Invoke(tx.qteSessionId, tx.fullBodyActionType);
            }
            pendingEnemyMeleeTarget = null;
        }
    }

    private void ForceAimOff()
    {
        w870TriggerQueued = false;
        isAiming = false;
        aimLayerWeight = 0f;
        targetAimLayerWeight = 0f;
        global::LeonAnimatorDriver receiverValue62 = driver;
        if (!global::System.Object.ReferenceEquals(receiverValue62, null))
        {
            receiverValue62.SetAimState(false);
        }

        global::LeonAnimatorDriver receiverValue63 = driver;
        if (!global::System.Object.ReferenceEquals(receiverValue63, null))
        {
            receiverValue63.SetAimLayerWeight(0f);
        }

        global::LeonAnimRig receiverValue64 = animRig;
        if (!global::System.Object.ReferenceEquals(receiverValue64, null))
        {
            receiverValue64.SetIKMode(IKMode.None);
        }

        global::System.Action<bool> receiverValue65 = OnAimStateChanged;
        if (!global::System.Object.ReferenceEquals(receiverValue65, null))
        {
            receiverValue65.Invoke(false);
        }
    }

    private void ConsumeKnifeDurability(int amount)
    {
        InventoryManager inventoryManager = InventoryManager.Instance;
        if (inventoryManager == null)
        {
            return;
        }

        if (inventoryManager.TryConsumeKnife(inventoryManager.GetPreferredKnife(), amount, out bool /* 是否损坏。 */ broken) && broken)
        {
            queuedKnifeAttack = false;
            global::LeonWeaponHandler receiverValue66 = weaponHandler;
            if (!global::System.Object.ReferenceEquals(receiverValue66, null))
            {
                receiverValue66.HandleKnifeBroken();
            }
        }
    }

    private void ClearParryState(bool restoreWeaponVisual)
    {
        parryOpportunityOpen = false;
        parryInputArmed = false;
        parryOpportunitySource = null;
        parryPressedTime = 0f;
        if (restoreWeaponVisual && weaponVisualController != null)
        {
            weaponVisualController.SetKnifeModeVisible(IsKnifeMode);
        }
    }

    internal void PresentChainsawDefense(VillagerController source, Vector3 contactPoint, Vector3 attackDirection)
    {
        PlayParryFeedback(source, contactPoint, attackDirection, KnifeParryResult.Normal);
    }

    private void PlayParryFeedback(VillagerController source, Vector3 contactPoint, Vector3 attackDirection, KnifeParryResult result)
    {
        bool perfect = result == KnifeParryResult.Perfect;
        Vector3 playerContact = transform.position + Vector3.up * 1.15f + transform.forward * 0.55f;
        Vector3 resolvedContact;
        if (contactPoint == Vector3.zero)
        {
            resolvedContact = playerContact;
        }
        else
        {
            resolvedContact = Vector3.Lerp(playerContact, contactPoint, 0.35f);
        }

        SpawnParrySparks(resolvedContact, attackDirection, perfect);
        global::AudioManager receiverValue68 = AudioManager.Instance;
        global::AudioPlayHandle? optionalValue69;
        if (!global::System.Object.ReferenceEquals(receiverValue68, null))
        {
            optionalValue69 = receiverValue68.Play3D(AudioEventNames.ChainsawHit, resolvedContact);
        }
        else
        {
            optionalValue69 = default;
        }

        global::LeonController receiverValue70 = controller;
        if (!global::System.Object.ReferenceEquals(receiverValue70, null))
        {
            global::RE4CameraController receiverValue71 = receiverValue70.CameraController;
            if (!global::System.Object.ReferenceEquals(receiverValue71, null))
            {
                // 按原顺序缓存的实参0.16f。
                float argumentValue74;
                if (perfect)
                {
                    argumentValue74 = 0.16f;
                }
                else
                {
                    argumentValue74 = 0.1f;
                }

                // 分支选出的2.2f。
                float selectedValue73;
                if (perfect)
                {
                    selectedValue73 = 2.2f;
                }
                else
                {
                    selectedValue73 = 1.45f;
                }

                receiverValue71.Shake(argumentValue74, selectedValue73);
            }
        }

        StopParryHitStop();
        parryHitStopRoutine = StartCoroutine(ParryHitStopRoutine(source, perfect));
    }

    private void StopParryHitStop()
    {
        if (parryHitStopRoutine != null)
        {
            StopCoroutine(parryHitStopRoutine);
            parryHitStopRoutine = null;
        }
        RestoreParryPlayerSpeed();
    }

    private void RestoreParryPlayerSpeed()
    {
        if (driver != null)
        {
            driver.SetLegacyParryHitStop(false);
        }
    }

    private IEnumerator ParryHitStopRoutine(VillagerController source, bool perfect)
    {
        float duration = normalParryHitStop;
        if (perfect)
        {
            duration = perfectParryHitStop;
        }
        // 敌人停帧由同一个组件延长，避免两套恢复值互相把速度恢复成零。
        if (source != null)
        {
            KnifeHitStop enemyStop = source.GetComponent<KnifeHitStop>();
            if (enemyStop == null)
            {
                enemyStop = source.gameObject.AddComponent<KnifeHitStop>();
                enemyStop.animator = source.GetComponent<Animator>();
            }
            enemyStop.Pause(duration);
        }
        if (driver != null)
        {
            driver.SetLegacyParryHitStop(true);
        }
        if (duration > 0f)
        {
            float resumeAt = Time.realtimeSinceStartup + duration;
            do
            {
                yield return null;
            }
            while (Time.realtimeSinceStartup < resumeAt);
        }
        RestoreParryPlayerSpeed();
        parryHitStopRoutine = null;
    }

    private void SpawnParrySparks(Vector3 position, Vector3 attackDirection, bool perfect)
    {
        var kind = ChapterOneEffect.Parry;
        if (perfect)
        {
            kind = ChapterOneEffect.PerfectParry;
        }
        if (ChapterOneEffects.TryPlay(kind, position, -attackDirection))
        {
            return;
        }
        if (knifeParrySparkPrefab == null)
        {
            return;
        }

        Vector3 direction = Vector3.up;
        if (attackDirection.sqrMagnitude > .001f)
        {
            direction = -attackDirection.normalized;
        }

        Quaternion rotation = Quaternion.LookRotation(direction);
        GameObjectPoolManager pool = GameObjectPoolManager.Instance;
        GameObject effectObject;
        if (pool != null)
        {
            effectObject = pool.GetVisualPool(knifeParrySparkPrefab).Get(position, rotation, null);
        }
        else
        {
            effectObject = Instantiate(knifeParrySparkPrefab, position, rotation);
        }

        if (effectObject == null)
        {
            return;
        }

        ParticleSystem particles = effectObject.GetComponent<ParticleSystem>();
        if (particles == null)
        {
            if (pool != null)
            {
                pool.Return(effectObject);
            }
            else
            {
                Destroy(effectObject);
            }
            return;
        }
        particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = particles.main;
        ParticleSystem.ShapeModule shape = particles.shape;
        short count;
        if (perfect)
        {
            main.startLifetime = .22f;
            main.startSpeed = 5.5f;
            main.startSize = .045f;
            shape.angle = 48f;
            count = 20;
        }
        else
        {
            main.startLifetime = .15f;
            main.startSpeed = 3.8f;
            main.startSize = .032f;
            shape.angle = 34f;
            count = 11;
        }

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.burstCount = 1;
        emission.SetBurst(0, new ParticleSystem.Burst(0f, count));
        particles.Play();
        if (pool != null)
        {
            pool.ReturnDelayed(effectObject, .5f);
        }
        else
        {
            Destroy(effectObject, .5f);
        }
    }

    private void ForceExitKnifeMode()
    {
        queuedKnifeToggle = false;
        guardHeld = false;
        RestoreFirearmPose();
    }

    // ==================== 受击 ====================
    public bool HandleHit(LeonHitDirection hitDirection)
    {
        return HandleHit(hitDirection, LeonHitIntensity.Light);
    }

    public bool HandleHit(LeonHitDirection hitDirection, LeonHitIntensity hitIntensity)
    {
        if (controller.currentState == LeonState.Dead)
        {
            return false;
        }

        if (!controller.NewPipelineValid)
        {
            return false;
        }

        ClearParryState(true);
        ForceExitKnifeMode();
        bool ok = coordinator.RequestHit(hitDirection, hitIntensity);
        if (!ok)
        {
            return false;
        }

        global::KnifeCombatModule receiverValue80 = knifeModule;
        if (!global::System.Object.ReferenceEquals(receiverValue80, null))
        {
            receiverValue80.Interrupt(false);
        }

        controller.ChangeState(LeonState.Staggered);
        ForceStopShoot();
        return true;
    }

    private void OnHitAnimCompleted(AnimationActionTransaction tx)
    {
        // 受击唯一完成入口：由 FullBodyActionSMB → Coordinator 触发
        if (controller.currentState == LeonState.Dead)
        {
            return;
        }

        global::LeonController callReceiver82 = controller;
        global::LeonState selectedValue81;
        if (controller.MoveInput.magnitude > 0.1f)
        {
            selectedValue81 = LeonState.Walking;
        }
        else
        {
            selectedValue81 = LeonState.Idle;
        }

        callReceiver82.ChangeState(selectedValue81);
        NotifyInputWindowOpened();
    }

    private bool TryInterruptHitRecoveryForAction()
    {
        if (controller == null || controller.currentState != LeonState.Staggered || coordinator == null)
        {
            return false;
        }

        return coordinator.TryInterruptHitRecoveryForAction();
    }

    // ==================== 死亡 ====================
    public void HandleDeath()
    {
        global::KnifeCombatModule receiverValue83 = knifeModule;
        if (!global::System.Object.ReferenceEquals(receiverValue83, null))
        {
            receiverValue83.Interrupt(false);
        }

        if (!controller.NewPipelineValid)
        {
            return;
        }

        ClearParryState(true);
        coordinator.RequestDeath();
        controller.ChangeState(LeonState.Dead);
        ForceStopShoot();
        ForceAimOff();
        ForceExitKnifeMode();
    }

    // ==================== 动画事件回调 ====================
    private void OnWeaponActionInterrupted(AnimationActionTransaction tx)
    {
        if (!controller.NewPipelineValid)
        {
            return;
        }

        if (tx.weaponActionType != WeaponActionType.Reload)
        {
            return;
        }

        if (tx.transactionId != currentReloadTxId)
        {
            return;
        }

        ClearReloadFireRequest();
        StopShotgunShellReload(false);
        global::LeonWeaponHandler receiverValue84 = weaponHandler;
        if (!global::System.Object.ReferenceEquals(receiverValue84, null))
        {
            receiverValue84.CancelReload(tx.sourceWeaponType);
        }

        currentReloadTxId = -1;
        global::System.Action<bool> receiverValue85 = OnReloadingChanged;
        if (!global::System.Object.ReferenceEquals(receiverValue85, null))
        {
            receiverValue85.Invoke(false);
        }

        global::System.Action receiverValue86 = OnReloadFullyExited;
        if (!global::System.Object.ReferenceEquals(receiverValue86, null))
        {
            receiverValue86.Invoke();
        }
    }

    // ==================== 武器模型 ====================
    public bool CanAct()
    {
        if (controller == null || coordinator == null || !coordinator.isActiveAndEnabled || controller.IsHeldByTrap)
        {
            return false;
        }

        return controller.currentState != LeonState.Staggered && controller.currentState != LeonState.Dead && controller.currentState != LeonState.QTE && controller.currentState != LeonState.MeleeAttacking && controller.currentState != LeonState.Traversing;
    }

    internal bool BeginTemporaryKnifeCarryAfterQTE(WeaponType returnWeapon, bool startReturnImmediately)
    {
        bool isGunReturnWeapon = returnWeapon == WeaponType.Pistol
            || returnWeapon == WeaponType.Shotgun
            || returnWeapon == WeaponType.Rifle;
        if (controller == null || controller.currentState == LeonState.Dead
            || driver == null || !driver.SupportsNativeKnifeCarry
            || weaponHandler == null || !isGunReturnWeapon)
        {
            return false;
        }

        if (!weaponHandler.HasWeaponInInventory(WeaponType.Knife) || !weaponHandler.HasWeaponInInventory(returnWeapon))
        {
            return false;
        }

        ForceAimOff();
        knifeReturnWeapon = returnWeapon;
        temporaryKnifeEquipped = true;
        if (startReturnImmediately)
        {
            knifeReturnAt = Time.timeAsDouble;
        }
        else
        {
            knifeReturnAt = Time.timeAsDouble + TemporaryKnifeCarrySeconds;
        }

        weaponHandler.ForceSyncCurrentWeapon(WeaponType.Knife, true);
        if (weaponVisualController != null)
        {
            weaponVisualController.SetKnifeModeVisible(true);
        }

        return true;
    }

    private const float TemporaryKnifeCarrySeconds = 5f;
    private bool temporaryKnifeEquipped;
    private WeaponType knifeReturnWeapon;
    private double knifeReturnAt = double.PositiveInfinity;

    private void UpdateTemporaryKnifeCarry()
    {
        if (!temporaryKnifeEquipped || weaponHandler == null || weaponHandler.IsSwitching)
        {
            return;
        }

        if (!IsKnifeMode)
        {
            temporaryKnifeEquipped = false;
            knifeReturnAt = double.PositiveInfinity;
            if (desiredAim)
            {
                HandleAim(true);
            }
            return;
        }

        if (Time.timeScale <= 0f || Time.timeAsDouble < knifeReturnAt || !CanAct()
            || knifeModule != null && knifeModule.Active
            || coordinator.HasActiveFullBodyAction)
        {
            return;
        }

        if (!weaponHandler.HasWeaponInInventory(knifeReturnWeapon))
        {
            knifeReturnWeapon = WeaponType.Pistol;
            if (!weaponHandler.HasWeaponInInventory(knifeReturnWeapon))
            {
                temporaryKnifeEquipped = false;
                return;
            }
        }
        weaponHandler.SwitchTo(knifeReturnWeapon);
    }

    public void BeginTemporaryKnife()
    {
        ForceStopShoot();
        ForceAimOff();
        if (driver != null && driver.SupportsNativeKnifeCarry && weaponHandler != null && controller != null)
        {
            if (IsGunWeapon(controller.currentWeapon))
            {
                knifeReturnWeapon = controller.currentWeapon;
                temporaryKnifeEquipped = true;
                weaponHandler.ForceSyncCurrentWeapon(WeaponType.Knife, true);
            }
            knifeReturnAt = double.PositiveInfinity;
            return;
        }
        global::LeonAnimatorDriver receiverValue87 = driver;
        if (!global::System.Object.ReferenceEquals(receiverValue87, null))
        {
            receiverValue87.SetKnifeMode(false);
        }
    }

    public void EndTemporaryKnife(bool restoreAim)
    {
        global::LeonAnimatorDriver receiverValue88 = driver;
        if (temporaryKnifeEquipped && IsKnifeMode)
        {
            knifeReturnAt = Time.timeAsDouble;
            if (!desiredAim && weaponHandler != null && weaponHandler.HasUsableKnife())
            {
                knifeReturnAt += TemporaryKnifeCarrySeconds;
            }
        }
        else if (!global::System.Object.ReferenceEquals(receiverValue88, null))
        {
            receiverValue88.SetKnifeMode(false);
        }

        if (controller == null)
        {
            return;
        }

        global::LeonAnimRig receiverValue89 = animRig;
        if (!global::System.Object.ReferenceEquals(receiverValue89, null))
        {
            receiverValue89.SetWeapon(controller.currentWeapon);
        }

        global::LeonAnimRig receiverValue90 = animRig;
        if (!global::System.Object.ReferenceEquals(receiverValue90, null))
        {
            receiverValue90.EndKnifeActionIK();
        }

        if (controller.currentState == LeonState.MeleeAttacking || controller.currentState == LeonState.Parrying)
        {
            global::LeonController callReceiver92 = controller;
            global::LeonState selectedValue91;
            if (controller.MoveInput.magnitude > .1f)
            {
                selectedValue91 = LeonState.Walking;
            }
            else
            {
                selectedValue91 = LeonState.Idle;
            }

            callReceiver92.ChangeState(selectedValue91);
        }

        if (restoreAim && desiredAim && !temporaryKnifeEquipped)
        {
            HandleAim(true);
        }

        NotifyInputWindowOpened();
    }

    private void NotifyInputWindowOpened()
    {
        if (inputBridge != null)
        {
            inputBridge.NotifyActionWindowOpened();
        }
    }

    public void PresentKnifeSparks(Vector3 position, Vector3 direction, bool perfect)
    {
        SpawnParrySparks(position, direction, perfect);
    }

    internal bool IsFireBlockedByWeaponAction()
    {
        if (weaponHandler != null && weaponHandler.IsFireBlockedByWeaponAction)
        {
            return true;
        }

        return coordinator != null && (coordinator.HasPendingWeaponSwitch || coordinator.WaitingForWeaponExit || coordinator.IsWeaponSwitchInProgress);
    }

    private static bool IsGunWeapon(WeaponType weapon)
    {
        return weapon == WeaponType.Pistol || weapon == WeaponType.Rifle || weapon == WeaponType.Shotgun
            || weapon == WeaponType.SpringfieldM1903 || weapon == WeaponType.RiotGun || weapon == WeaponType.Stingray;
    }
}
