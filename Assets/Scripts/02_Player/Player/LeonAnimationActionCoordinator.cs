using UnityEngine;
using GameArchitecture;
using System;
using System.Collections.Generic;

/// <summary>
/// 视觉标记类型
/// </summary>
public enum VisualMarker
{
    HolsterVisualCommit,
    EquipVisualReveal,
    RifleBackHideBeforeReveal,
    LongGunSupportHandGrip,
    MagazineDetached,
    MagazineAttached,
    LeftHandReleased,
    LeftHandGripped,
    ReloadMechanism,
    EquipSettled
}

/// <summary>
/// 武器事务阶段
/// </summary>
public enum WeaponTransactionPhase
{
    None,
    WaitingForEnter,
    PlayingReload,
    AwaitingReloadCommit,
    WaitingForReloadExit,
    PlayingHolster,
    AwaitingWeaponCommit,
    WaitingForHolsterExit,
    PlayingEquip,
    WaitingForEquipExit,
    PlayingKnifeTransition,
    WaitingForKnifeTransitionExit,
    AwaitingKnifeHideCommit,
    Completed,
    Cancelled,
    TransitioningHolsterToEquip,
    TransitioningHolsterToKnifeTake,
    TransitioningKnifeHideToEquip,
    PlayingThrow,
    WaitingForThrowExit
}

/// <summary>
/// 全身事务阶段。快速反应事件的四个动画状态共享同一事务编号。
/// </summary>
public enum FullBodyTransactionPhase
{
    None,
    WaitingForEnter,
    PlayingHit,
    WaitingForHitExit,
    PlayingQTEEnter,
    PlayingQTEHold,
    PlayingQTESuccess,
    PlayingQTEFail,
    WaitingForQTEExit,
    PlayingMelee,
    WaitingForMeleeExit,
    PlayingTraversal,
    WaitingForTraversalExit,
    Completed,
    Cancelled
}

/// <summary>
/// 动画动作事务信息
/// </summary>
public struct AnimationActionTransaction
{
    public int transactionId;
    public WeaponActionType weaponActionType;
    public FullBodyActionType fullBodyActionType;
    public WeaponType sourceWeaponType;
    public WeaponType pendingWeaponType;
    public bool isWeaponSwitch;
    public bool cancelled;
    public bool completed;
    public int stateEntrySequence;
    public bool entryBound;
    public WeaponTransactionPhase phase;
    public bool visualCommitDone;
    public int holsterEntrySequence;
    public int qteSessionId;
    public FullBodyTransactionPhase fullBodyPhase;
    public FullBodyActionType outgoingFullBodyActionType;
    public int outgoingStateEntrySequence;
    public bool plannedExit;
}

/// <summary>
/// 里昂动画动作事务协调者。
/// 订阅状态行为通知，管理动作事务生命周期。
/// 不直接操作 Animator，必须通过 LeonAnimatorDriver。
/// </summary>
/// <remarks>玩家武器通道与全身通道的事务拥有者，审批动作冲突并分配事务编号；动画标记必须匹配当前事务，取消与完成沿同一资源交接链执行。</remarks>
public class LeonAnimationActionCoordinator : MonoBehaviour, ILeonWeaponTransactionHost, ILeonFullBodyTransactionHost
{
    [SerializeField]
    private LeonAnimatorDriver driver;
    [SerializeField]
    private Animator animator;
    [SerializeField]
    private LeonAnimRig animRig;
    [SerializeField]
    private LeonActionMotionDriver actionMotionDriver;
    // 分离的事务存储
    /// <summary>武器动作事务拥有者模块。</summary>
    private LeonWeaponTransactionModule weaponTxModule;
    /// <summary>全身动作事务拥有者模块。</summary>
    private LeonFullBodyTransactionModule fullBodyTxModule;
    private int nextTxId = 1;
    private bool isDead;
    private bool deathEventSent;
    private readonly W870ReloadTransactionModule w870ReloadModule = new W870ReloadTransactionModule();

    /// <summary>只读访问武器动作事务模块（按需懒初始化）。</summary>
    internal LeonWeaponTransactionModule WeaponTransaction
    {
        get { return EnsureWeaponTxModule(); }
    }

    /// <summary>只读访问全身动作事务模块（按需懒初始化）。</summary>
    internal LeonFullBodyTransactionModule FullBodyTransaction
    {
        get { return EnsureFullBodyTxModule(); }
    }

    private LeonWeaponTransactionModule EnsureWeaponTxModule()
    {
        if (weaponTxModule == null)
        {
            weaponTxModule = new LeonWeaponTransactionModule(this);
        }

        return weaponTxModule;
    }

    private LeonFullBodyTransactionModule EnsureFullBodyTxModule()
    {
        if (fullBodyTxModule == null)
        {
            fullBodyTxModule = new LeonFullBodyTransactionModule(this);
        }

        return fullBodyTxModule;
    }

    private bool OwnsNativeW870Reload
    {
        get { return w870ReloadModule.OwnsReload(EnsureWeaponTxModule().CurrentSourceWeaponType, driver); }
    }
    // 驱动器验证缓存
    [NonSerialized]
    private bool driverCheckDone;
    [NonSerialized]
    private bool driverCheckResult;
    // ================================================================
    // 事件
    // ================================================================
    /// <summary>换弹动画已完成时的通知回调。</summary>
    public event Action<AnimationActionTransaction> OnReloadAnimationCompleted;
    /// <summary>收起动画已完成时的通知回调。</summary>
    public event Action<AnimationActionTransaction> OnHolsterAnimationCompleted;
    /// <summary>装备动画已完成时的通知回调。</summary>
    public event Action<AnimationActionTransaction> OnEquipAnimationCompleted;
    /// <summary>武器动作已中断时的通知回调。</summary>
    public event Action<AnimationActionTransaction> OnWeaponActionInterrupted;
    /// <summary>武器动作进度时的通知回调。</summary>
    public event Action<AnimationActionTransaction, float> OnWeaponActionProgress;
    /// <summary>小刀过渡已退出时的通知回调。</summary>
    public event Action<AnimationActionTransaction> OnKnifeTransitionExited;

    internal bool IsKnifeEquipWaitingForReveal => EnsureWeaponTxModule().IsKnifeEquipWaitingForReveal;
    /// <summary>小刀过渡已中断时的通知回调。</summary>
    public event Action<AnimationActionTransaction> OnKnifeTransitionInterrupted;
    /// <summary>命中动画已完成时的通知回调。</summary>
    public event Action<AnimationActionTransaction> OnHitAnimationCompleted;
    /// <summary>全身动作中断时的通知回调。</summary>
    public event Action<AnimationActionTransaction> OnFullBodyActionInterrupted;
    /// <summary>配对动作动作进入时的通知回调。</summary>
    public event Action<AnimationActionTransaction> OnQTEActionEntered;
    /// <summary>配对动作动作完成时的通知回调。</summary>
    public event Action<AnimationActionTransaction> OnQTEActionCompleted;
    /// <summary>配对动作动作退出时的通知回调。</summary>
    public event Action<AnimationActionTransaction> OnQTEActionExited;
    /// <summary>配对动作动作中断时的通知回调。</summary>
    public event Action<AnimationActionTransaction> OnQTEActionInterrupted;
    /// <summary>近战动作已进入时的通知回调。</summary>
    public event Action<AnimationActionTransaction> OnMeleeActionEntered;
    /// <summary>近战动作已完成时的通知回调。</summary>
    public event Action<AnimationActionTransaction> OnMeleeActionCompleted;
    /// <summary>近战动作已退出时的通知回调。</summary>
    public event Action<AnimationActionTransaction> OnMeleeActionExited;
    /// <summary>近战动作已中断时的通知回调。</summary>
    public event Action<AnimationActionTransaction> OnMeleeActionInterrupted;
    /// <summary>近战命中窗口时的通知回调。</summary>
    public event Action<AnimationActionTransaction> OnMeleeHitWindow;
    /// <summary>通行动作进入时的通知回调。</summary>
    public event Action<AnimationActionTransaction> OnTraversalActionEntered;
    /// <summary>通行动作完成时的通知回调。</summary>
    public event Action<AnimationActionTransaction> OnTraversalActionCompleted;
    /// <summary>通行动作退出时的通知回调。</summary>
    public event Action<AnimationActionTransaction> OnTraversalActionExited;
    /// <summary>通行动作中断时的通知回调。</summary>
    public event Action<AnimationActionTransaction> OnTraversalActionInterrupted;
    /// <summary>配对动作武器可见性请求的时的通知回调。</summary>
    public event Action<int, bool> OnQTEWeaponVisibilityRequested;
    /// <summary>死亡已进入时的通知回调。</summary>
    public event Action OnDeathEntered;
    /// <summary>死亡动画已完成时的通知回调。</summary>
    public event Action OnDeathAnimationCompleted;
    /// <summary>视觉表现标记时的通知回调。</summary>
    public event Action<AnimationActionTransaction, VisualMarker> OnVisualMarker;
    /// <summary>换弹状态完全退出到Empty后触发</summary>
    public event Action<AnimationActionTransaction> OnReloadExited;
    // ================================================================
    // 生命周期
    // ================================================================
    void Start()
    {
        if (driver == null)
        {
            driver = GetComponent<LeonAnimatorDriver>();
        }

        if (animator == null)
        {
            animator = GetComponent<Animator>();
        }

        if (actionMotionDriver == null)
        {
            actionMotionDriver = GetComponent<LeonActionMotionDriver>();
        }

        BindAnimRigLadderQuery();
        driverCheckDone = false;
    }

    private void BindAnimRigLadderQuery()
    {
        if (animRig == null)
        {
            animRig = GetComponent<LeonAnimRig>();
        }

        if (animRig != null)
        {
            animRig.queryLadderActionActive = QueryIsLadderActionActive;
        }
    }

    private void UnbindAnimRigLadderQuery()
    {
        if (animRig != null && animRig.queryLadderActionActive == QueryIsLadderActionActive)
        {
            animRig.queryLadderActionActive = null;
        }
    }

    private bool QueryIsLadderActionActive()
    {
        return IsLadderActionActive;
    }

    void OnEnable()
    {
        BindAnimRigLadderQuery();
        playerLeaseVersion++;
        WeaponActionSMB.OnActionEntered += HandleWeaponEntered;
        WeaponActionSMB.OnActionProgress += HandleWeaponProgress;
        WeaponActionSMB.OnActionMarker += HandleWeaponMarker;
        WeaponActionSMB.OnActionCompleted += HandleWeaponCompleted;
        WeaponActionSMB.OnActionInterrupted += HandleWeaponInterrupted;
        WeaponActionSMB.OnActionExited += HandleWeaponExited;
        FullBodyActionSMB.OnActionEntered += HandleFullBodyEntered;
        FullBodyActionSMB.OnActionCompleted += HandleFullBodyCompleted;
        FullBodyActionSMB.OnActionInterrupted += HandleFullBodyInterrupted;
        FullBodyActionSMB.OnActionExited += HandleFullBodyExited;
        MeleeDamageSMB.OnHitWindow += HandleMeleeHitWindow;
        DoorController.OnCombatLockedAttemptedWithSource += HandleCombatLockedDoorAttempted;
        DoorController.OnNormalDoorPassTriggered += HandleNormalDoorPassTriggered;
    }

    void OnDisable()
    {
        UnbindAnimRigLadderQuery();
        WeaponActionSMB.OnActionEntered -= HandleWeaponEntered;
        WeaponActionSMB.OnActionProgress -= HandleWeaponProgress;
        WeaponActionSMB.OnActionMarker -= HandleWeaponMarker;
        WeaponActionSMB.OnActionCompleted -= HandleWeaponCompleted;
        WeaponActionSMB.OnActionInterrupted -= HandleWeaponInterrupted;
        WeaponActionSMB.OnActionExited -= HandleWeaponExited;
        FullBodyActionSMB.OnActionEntered -= HandleFullBodyEntered;
        FullBodyActionSMB.OnActionCompleted -= HandleFullBodyCompleted;
        FullBodyActionSMB.OnActionInterrupted -= HandleFullBodyInterrupted;
        FullBodyActionSMB.OnActionExited -= HandleFullBodyExited;
        MeleeDamageSMB.OnHitWindow -= HandleMeleeHitWindow;
        DoorController.OnCombatLockedAttemptedWithSource -= HandleCombatLockedDoorAttempted;
        DoorController.OnNormalDoorPassTriggered -= HandleNormalDoorPassTriggered;
        if (driver != null)
        {
            driver.CancelNormalDoorPass(true);
        }
        // 完全清理，不继承旧锁
        EnsureWeaponTxModule().ResetOnDisable();
        EnsureFullBodyTxModule().ResetOnDisable();
        global::LeonAnimatorDriver receiverValue2 = driver;
        if (!global::System.Object.ReferenceEquals(receiverValue2, null))
        {
            receiverValue2.EndFullBodyAction();
        }

        global::LeonAnimatorDriver receiverValue3 = driver;
        if (!global::System.Object.ReferenceEquals(receiverValue3, null))
        {
            receiverValue3.FinalizeFullBodyActionLayer();
        }

        // 管线失效时清除待处理受伤目标，避免永久挂起
        global::LeonAnimatorDriver receiverValue4 = // 管线失效时清除待处理受伤目标，避免永久挂起
 driver;
        if (!global::System.Object.ReferenceEquals(receiverValue4, null))
        {
            receiverValue4.ClearPendingInjuredTransition();
        }

        global::LeonActionMotionDriver receiverValue5 = actionMotionDriver;
        if (!global::System.Object.ReferenceEquals(receiverValue5, null))
        {
            receiverValue5.CancelAllMotion();
        }

        // 协调器禁用时立即中断所有反向动力学事务，避免重新启用后继承旧权重。
        global::LeonAnimRig receiverValue6 = // 协调器禁用时立即中断所有反向动力学事务，避免重新启用后继承旧权重。
 animRig;
        if (!global::System.Object.ReferenceEquals(receiverValue6, null))
        {
            receiverValue6.ForceIKOff();
        }

        if (!isDead && playerFullBodyAction != PlayerFullBodyPhase.EndEnd)
        {
            playerWeaponAction = PlayerWeaponPhase.None;
            playerFullBodyAction = PlayerFullBodyPhase.None;
            global::LeonLocomotion receiverValue7 = playerMovement;
            if (!global::System.Object.ReferenceEquals(receiverValue7, null))
            {
                receiverValue7.CommitMovementPhase(LeonState.Idle);
            }
        }
    }

    // ================================================================
    // 验证
    // ================================================================
    private bool IsFromThisAnimator(Animator source) => source != null && source == animator;
    private bool ValidateDriver()
    {
        if (!isActiveAndEnabled)
        {
            return false;
        }

        if (driverCheckDone)
        {
            return driverCheckResult;
        }

        driverCheckDone = true;
        if (driver == null)
        {
            Debug.LogError("[Coordinator] Driver 未赋值");
            return driverCheckResult = false;
        }

        if (animator == null)
        {
            Debug.LogError("[Coordinator] Animator 未赋值");
            return driverCheckResult = false;
        }

        if (driver.Animator != animator)
        {
            Debug.LogError("[Coordinator] Driver.Animator 与协调者 Animator 不一致");
            return driverCheckResult = false;
        }

        if (!driver.ValidateAnimatorContract())
        {
            Debug.LogError("[Coordinator] 驱动器契约无效");
            return driverCheckResult = false;
        }

        return driverCheckResult = true;
    }

    // ================================================================
    // 武器动作通知处理（委托至 LeonWeaponTransactionModule）
    // ================================================================
    bool ILeonWeaponTransactionHost.IsPlayerDead => isDead;
    bool ILeonWeaponTransactionHost.CanPrepareKnifeGuardWithFullBodyFree => !EnsureFullBodyTxModule().HasActiveFullBodyAction;
    bool ILeonWeaponTransactionHost.ValidateDriverContract() => ValidateDriver();
    bool ILeonWeaponTransactionHost.CheckWeaponRequestAllowed(ActionKind kind) => CheckActionConflict(kind) == RejectionReason.None;
    int ILeonWeaponTransactionHost.AllocateNextTransactionId() => nextTxId++;
    bool ILeonWeaponTransactionHost.IsFromOwnedAnimator(Animator source) => IsFromThisAnimator(source);
    bool ILeonWeaponTransactionHost.IsGunWeaponType(WeaponType weapon) => IsGunWeapon(weapon) || ProjectileBase.IsThrowable(weapon);
    internal bool HasActiveThrowable
    {
        get
        {
            LeonWeaponTransactionModule module = EnsureWeaponTxModule();
            return module.HasActiveWeaponAction && (module.CurrentPhase == WeaponTransactionPhase.PlayingThrow
                || module.CurrentPhase == WeaponTransactionPhase.WaitingForThrowExit);
        }
    }

    internal bool RequestThrow(WeaponType weapon)
    {
        return ProjectileBase.IsThrowable(weapon) && EnsureWeaponTxModule().RequestThrow(weapon);
    }

    internal void CancelUnreleasedThrow()
    {
        EnsureWeaponTxModule().CancelThrow();
    }

    void ILeonWeaponTransactionHost.CommitThrowableRelease()
    {
        LeonWeaponHandler handler = GetComponent<LeonWeaponHandler>();
        if (handler != null)
        {
            handler.CommitThrowableRelease();
        }
    }

    void ILeonWeaponTransactionHost.FinishThrowable()
    {
        LeonWeaponHandler handler = GetComponent<LeonWeaponHandler>();
        if (handler != null)
        {
            handler.FinishThrowable();
        }
    }
    bool ILeonWeaponTransactionHost.IsLongGunWeaponType(WeaponType weapon) => IsLongGunWeapon(weapon);
    bool ILeonWeaponTransactionHost.HasNativeW870ReloadOwner(WeaponType sourceWeaponType) => w870ReloadModule.OwnsReload(sourceWeaponType, driver);
    bool ILeonWeaponTransactionHost.IsW870StageStartOrLoop() => driver != null && driver.W870Stage is W870ReloadStage.Start or W870ReloadStage.Loop;
    bool ILeonWeaponTransactionHost.IsNativeMagazineReloadActive() => driver != null && (driver.NativeCqbrReloadActive || driver.NativePistolReloadActive);

    void ILeonWeaponTransactionHost.BeginWeaponActionOnDriver(WeaponActionType type)
    {
        if (driver != null)
        {
            driver.BeginWeaponAction(type);
        }
    }

    void ILeonWeaponTransactionHost.ExitInterruptedThrowableSwitchOnDriver()
    {
        if (driver != null)
        {
            driver.ExitInterruptedThrowableSwitch();
        }
    }

    void ILeonWeaponTransactionHost.EndWeaponActionOnDriver()
    {
        if (driver != null)
        {
            driver.EndWeaponAction();
        }
    }

    void ILeonWeaponTransactionHost.FinalizeWeaponActionLayerOnDriver()
    {
        if (driver != null)
        {
            driver.FinalizeWeaponActionLayer();
        }
    }

    void ILeonWeaponTransactionHost.EnsureWeaponActionLayerFullWeightOnDriver()
    {
        if (driver != null)
        {
            driver.EnsureWeaponActionLayerFullWeight();
        }
    }

    void ILeonWeaponTransactionHost.TransitionToEquipOnDriver()
    {
        if (driver != null)
        {
            driver.TransitionToEquip();
        }
    }

    void ILeonWeaponTransactionHost.SetWeaponTypeOnDriver(WeaponType weapon)
    {
        if (driver != null)
        {
            driver.SetWeaponType(weapon);
        }
    }

    void ILeonWeaponTransactionHost.SetKnifeModeOnDriver(bool enabled)
    {
        if (driver != null)
        {
            driver.SetKnifeMode(enabled);
        }
    }

    void ILeonWeaponTransactionHost.PrepareInjuredWeaponSwitchOnDriver(WeaponType targetWeapon)
    {
        if (driver != null)
        {
            driver.PrepareInjuredWeaponSwitch(targetWeapon);
        }
    }

    void ILeonWeaponTransactionHost.CommitInjuredWeaponSwitchOnDriver(WeaponType weapon)
    {
        if (driver != null)
        {
            driver.CommitInjuredWeaponSwitchPresentation(weapon);
        }
    }

    void ILeonWeaponTransactionHost.BeginNativeW870Reload(WeaponType sourceWeaponType)
    {
        w870ReloadModule.Begin(this, driver, sourceWeaponType);
    }

    void ILeonWeaponTransactionHost.HandleW870ShellInsertMarker(int transactionId)
    {
        w870ReloadModule.HandleShellInsertMarker(driver, transactionId, AdvanceNativeW870Reload);
    }

    void ILeonWeaponTransactionHost.HandleW870StageAdvanceMarker()
    {
        w870ReloadModule.HandleStageAdvanceMarker(driver, AdvanceNativeW870Reload);
    }

    void ILeonWeaponTransactionHost.TickW870StopRequest()
    {
        w870ReloadModule.TickStopRequest(driver, AdvanceNativeW870Reload);
    }

    WeaponType ILeonWeaponTransactionHost.ReadCurrentWeaponForInterruptOrDefault()
    {
        if (animRig != null)
        {
            return animRig.CurrentWeapon;
        }

        return WeaponType.Pistol;
    }

    void ILeonWeaponTransactionHost.BeginReloadIK(WeaponType weapon)
    {
        if (animRig != null)
        {
            animRig.BeginReloadIK(weapon);
        }
    }

    void ILeonWeaponTransactionHost.BeginWeaponSwitchIK(WeaponType currentWeapon, WeaponType targetWeapon)
    {
        if (animRig != null)
        {
            animRig.BeginWeaponSwitchIK(currentWeapon, targetWeapon);
        }
    }

    void ILeonWeaponTransactionHost.BeginKnifeHideIK()
    {
        if (animRig != null)
        {
            animRig.BeginKnifeHideIK();
        }
    }

    void ILeonWeaponTransactionHost.BeginKnifeEquipIK()
    {
        if (animRig != null)
        {
            animRig.BeginKnifeEquipIK();
        }
    }

    void ILeonWeaponTransactionHost.BeginEquipIK(WeaponType weapon)
    {
        if (animRig != null)
        {
            animRig.BeginEquipIK(weapon);
        }
    }

    void ILeonWeaponTransactionHost.CommitWeaponSwitchIK(WeaponType weapon)
    {
        if (animRig != null)
        {
            animRig.CommitWeaponSwitchIK(weapon);
        }
    }

    void ILeonWeaponTransactionHost.CompleteWeaponActionIK(WeaponType weapon)
    {
        if (animRig != null)
        {
            animRig.CompleteWeaponActionIK(weapon);
        }
    }

    void ILeonWeaponTransactionHost.InterruptWeaponActionIK(WeaponType weapon)
    {
        if (animRig != null)
        {
            animRig.InterruptWeaponActionIK(weapon);
        }
    }

    void ILeonWeaponTransactionHost.InterruptAndCompleteWeaponIK(WeaponType weapon)
    {
        if (animRig != null)
        {
            animRig.InterruptWeaponActionIK(weapon);
            animRig.CompleteWeaponActionIK(weapon);
        }
    }

    void ILeonWeaponTransactionHost.UpdateKnifeTransitionIK(WeaponActionType type, float normalizedTime)
    {
        if (animRig != null)
        {
            animRig.UpdateKnifeTransitionIK(type, normalizedTime);
        }
    }

    void ILeonWeaponTransactionHost.NotifyEquipVisualRevealIK()
    {
        if (animRig != null)
        {
            animRig.NotifyEquipVisualRevealIK();
        }
    }

    void ILeonWeaponTransactionHost.NotifyLongGunSupportHandGripIK()
    {
        if (animRig != null)
        {
            animRig.NotifyLongGunSupportHandGripIK();
        }
    }

    void ILeonWeaponTransactionHost.EmitReloadCompleted(AnimationActionTransaction tx)
    {
        Action<AnimationActionTransaction> handler = OnReloadAnimationCompleted;
        if (handler != null)
        {
            handler.Invoke(tx);
        }
    }

    void ILeonWeaponTransactionHost.EmitHolsterCompleted(AnimationActionTransaction tx)
    {
        Action<AnimationActionTransaction> handler = OnHolsterAnimationCompleted;
        if (handler != null)
        {
            handler.Invoke(tx);
        }
    }

    void ILeonWeaponTransactionHost.EmitEquipCompleted(AnimationActionTransaction tx)
    {
        Action<AnimationActionTransaction> handler = OnEquipAnimationCompleted;
        if (handler != null)
        {
            handler.Invoke(tx);
        }
    }

    void ILeonWeaponTransactionHost.EmitWeaponInterrupted(AnimationActionTransaction tx)
    {
        Action<AnimationActionTransaction> handler = OnWeaponActionInterrupted;
        if (handler != null)
        {
            handler.Invoke(tx);
        }
    }

    void ILeonWeaponTransactionHost.EmitWeaponProgress(AnimationActionTransaction tx, float normalizedTime)
    {
        Action<AnimationActionTransaction, float> handler = OnWeaponActionProgress;
        if (handler != null)
        {
            handler.Invoke(tx, normalizedTime);
        }
    }

    void ILeonWeaponTransactionHost.EmitKnifeTransitionExited(AnimationActionTransaction tx)
    {
        Action<AnimationActionTransaction> handler = OnKnifeTransitionExited;
        if (handler != null)
        {
            handler.Invoke(tx);
        }
    }

    void ILeonWeaponTransactionHost.EmitKnifeTransitionInterrupted(AnimationActionTransaction tx)
    {
        Action<AnimationActionTransaction> handler = OnKnifeTransitionInterrupted;
        if (handler != null)
        {
            handler.Invoke(tx);
        }
    }

    void ILeonWeaponTransactionHost.EmitReloadExited(AnimationActionTransaction tx)
    {
        Action<AnimationActionTransaction> handler = OnReloadExited;
        if (handler != null)
        {
            handler.Invoke(tx);
        }
    }

    void ILeonWeaponTransactionHost.EmitVisualMarker(AnimationActionTransaction tx, VisualMarker marker)
    {
        Action<AnimationActionTransaction, VisualMarker> handler = OnVisualMarker;
        if (handler != null)
        {
            handler.Invoke(tx, marker);
        }
    }

    private void HandleWeaponEntered(Animator src, WeaponActionType type, int seq)
    {
        EnsureWeaponTxModule().HandleEntered(src, type, seq);
    }

    internal void RequestNativeW870ReloadStop()
    {
        LeonWeaponTransactionModule module = EnsureWeaponTxModule();
        w870ReloadModule.RequestStop(module.HasActiveWeaponAction, module.IsCurrentTransactionCancelled, module.CurrentSourceWeaponType, driver);
    }

    private void AdvanceNativeW870Reload(W870ReloadStage stage)
    {
        // 新阶段沿用同一事务，但只接受新状态的标记和退出回调。
        EnsureWeaponTxModule().ClearEntryBindingForStageAdvance();
        if (driver != null)
        {
            driver.AdvanceNativeW870Reload(stage);
        }
    }

    private void HandleWeaponProgress(Animator src, WeaponActionType type, int seq, float normalizedTime)
    {
        EnsureWeaponTxModule().HandleProgress(src, type, seq, normalizedTime, WeaponActionSMB.UsesConfiguredMarkersForEntry(seq));
    }

    private void HandleWeaponMarker(
        Animator src,
        WeaponActionType type,
        int seq,
        WeaponActionTimelineMarkerKind markerKind,
        WeaponActionMarkerFilter filter)
    {
        EnsureWeaponTxModule().HandleMarker(src, type, seq, markerKind, filter);
    }

    private void HandleWeaponCompleted(Animator src, WeaponActionType type, int seq)
    {
        EnsureWeaponTxModule().HandleCompleted(src, type, seq);
    }

    private void HandleWeaponInterrupted(Animator src, WeaponActionType type, int seq)
    {
        EnsureWeaponTxModule().HandleInterrupted(src, type, seq);
    }

    private void HandleWeaponExited(Animator src, WeaponActionType type, int seq, bool wasCompleted)
    {
        EnsureWeaponTxModule().HandleExited(src, type, seq, wasCompleted);
    }

    // ================================================================
    // 全身动作通知处理（委托至 LeonFullBodyTransactionModule）
    // ================================================================
    bool ILeonFullBodyTransactionHost.IsPlayerDead => isDead;
    PlayerFullBodyPhase ILeonFullBodyTransactionHost.CurrentPlayerFullBodyPhase => playerFullBodyAction;
    Animator ILeonFullBodyTransactionHost.OwnedAnimator => animator;

    bool ILeonFullBodyTransactionHost.ValidateDriverContract() => ValidateDriver();
    bool ILeonFullBodyTransactionHost.CheckFullBodyRequestAllowed(ActionKind kind) => CheckActionConflict(kind) == RejectionReason.None;
    int ILeonFullBodyTransactionHost.AllocateNextTransactionId() => nextTxId++;
    bool ILeonFullBodyTransactionHost.IsFromOwnedAnimator(Animator source) => IsFromThisAnimator(source);

    void ILeonFullBodyTransactionHost.InterruptWeaponTransactionForFullBody()
    {
        InterruptWeaponTransactionForFullBody();
    }

    bool ILeonFullBodyTransactionHost.BeginFullBodyActionOnDriver(FullBodyActionType actionType, float normalizedStart)
    {
        return driver != null && driver.BeginFullBodyAction(actionType, normalizedStart);
    }

    bool ILeonFullBodyTransactionHost.AdvanceFullBodyActionOnDriver(FullBodyActionType nextAction, float transitionDuration, float normalizedTime)
    {
        return driver != null && driver.AdvanceFullBodyAction(nextAction, transitionDuration, normalizedTime);
    }

    void ILeonFullBodyTransactionHost.EndFullBodyActionOnDriver()
    {
        if (driver != null)
        {
            driver.EndFullBodyAction();
        }
    }

    void ILeonFullBodyTransactionHost.FinalizeFullBodyActionLayerOnDriver()
    {
        if (driver != null)
        {
            driver.FinalizeFullBodyActionLayer();
        }
    }

    void ILeonFullBodyTransactionHost.PrepareTraversalLandingBasePoseOnDriver()
    {
        if (driver != null)
        {
            driver.PrepareTraversalLandingBasePose();
        }
    }

    void ILeonFullBodyTransactionHost.ReleaseTraversalLandingBasePoseOnDriver()
    {
        if (driver != null)
        {
            driver.ReleaseTraversalLandingBasePose();
        }
    }

    void ILeonFullBodyTransactionHost.EndTraversalLandingOnDriver(bool earlyCancel)
    {
        if (driver != null)
        {
            driver.EndTraversalLanding(earlyCancel);
        }
    }

    void ILeonFullBodyTransactionHost.ClearPreparedDoorBraceOnDriver()
    {
        if (driver != null)
        {
            driver.ClearPreparedDoorBrace();
        }
    }

    float ILeonFullBodyTransactionHost.GetFullBodyLayerWeightOnAnimator()
    {
        if (animator != null)
        {
            return animator.GetLayerWeight(LeonAnimatorDriver.LayerFullBodyAction);
        }

        return 0f;
    }

    void ILeonFullBodyTransactionHost.BeginHitOnDriver(LeonHitDirection direction, LeonHitIntensity hitIntensity)
    {
        if (driver != null)
        {
            driver.BeginHit(direction, hitIntensity);
        }
    }

    void ILeonFullBodyTransactionHost.CancelHitRecoveryForActionOnDriver()
    {
        if (driver != null)
        {
            driver.CancelHitRecoveryForAction();
        }
    }

    void ILeonFullBodyTransactionHost.BeginPendingInjuredTransitionOnDriver()
    {
        if (driver != null)
        {
            driver.BeginPendingInjuredTransition();
        }
    }

    bool ILeonFullBodyTransactionHost.IsHitMovementReleasedOnDriver()
    {
        return driver != null && driver.HitMovementReleased;
    }

    void ILeonFullBodyTransactionHost.BeginHitMotionOnDriver()
    {
        if (actionMotionDriver != null)
        {
            actionMotionDriver.BeginHitMotion();
        }
    }

    void ILeonFullBodyTransactionHost.EndHitMotionOnDriver()
    {
        if (actionMotionDriver != null)
        {
            actionMotionDriver.EndHitMotion();
        }
    }

    void ILeonFullBodyTransactionHost.EndDeathMotionOnDriver()
    {
        if (actionMotionDriver != null)
        {
            actionMotionDriver.EndDeathMotion();
        }
    }

    bool ILeonFullBodyTransactionHost.CommitKnifeAssistOrientationOnMotionDriver(Quaternion orientation)
    {
        if (actionMotionDriver == null)
        {
            return false;
        }

        SynchronizeMotionControlAuthority();
        return actionMotionDriver.CommitNormalOrientation(actionMotionDriver.CurrentMotionToken, orientation);
    }

    void ILeonFullBodyTransactionHost.EnterHitIKOnRig()
    {
        if (animRig != null)
        {
            animRig.EnterHitIK();
        }
    }

    void ILeonFullBodyTransactionHost.ExitHitIKOnRig()
    {
        if (animRig != null)
        {
            animRig.ExitHitIK(animRig.CurrentWeapon);
        }
    }

    void ILeonFullBodyTransactionHost.BeginKnifeActionIKOnRig()
    {
        if (animRig != null)
        {
            animRig.BeginKnifeActionIK();
        }
    }

    void ILeonFullBodyTransactionHost.EndKnifeActionIKOnRig()
    {
        if (animRig != null)
        {
            animRig.EndKnifeActionIK();
        }
    }

    void ILeonFullBodyTransactionHost.EnterQTEIKOnRig()
    {
        if (animRig != null)
        {
            animRig.EnterQTEIK();
        }
    }

    bool ILeonFullBodyTransactionHost.PlayIndependentKnifeClipOnDriver(KnifeActionConfiguration clip, float blend, float offset)
    {
        return driver != null && driver.PlayIndependentKnifeClip(clip, blend, offset);
    }

    void ILeonFullBodyTransactionHost.EndIndependentKnifeClipOnDriver(bool releasedThrust)
    {
        if (driver != null)
        {
            driver.EndIndependentKnifeClip(releasedThrust);
        }
    }

    void ILeonFullBodyTransactionHost.EmitHitAnimationCompleted(AnimationActionTransaction tx)
    {
        Action<AnimationActionTransaction> handler = OnHitAnimationCompleted;
        if (handler != null)
        {
            handler.Invoke(tx);
        }
    }

    void ILeonFullBodyTransactionHost.EmitFullBodyActionInterrupted(AnimationActionTransaction tx)
    {
        Action<AnimationActionTransaction> handler = OnFullBodyActionInterrupted;
        if (handler != null)
        {
            handler.Invoke(tx);
        }
    }

    void ILeonFullBodyTransactionHost.EmitQTEActionEntered(AnimationActionTransaction tx)
    {
        Action<AnimationActionTransaction> handler = OnQTEActionEntered;
        if (handler != null)
        {
            handler.Invoke(tx);
        }
    }

    void ILeonFullBodyTransactionHost.EmitQTEActionCompleted(AnimationActionTransaction tx)
    {
        Action<AnimationActionTransaction> handler = OnQTEActionCompleted;
        if (handler != null)
        {
            handler.Invoke(tx);
        }
    }

    void ILeonFullBodyTransactionHost.EmitQTEActionExited(AnimationActionTransaction tx)
    {
        Action<AnimationActionTransaction> handler = OnQTEActionExited;
        if (handler != null)
        {
            handler.Invoke(tx);
        }
    }

    void ILeonFullBodyTransactionHost.EmitQTEActionInterrupted(AnimationActionTransaction tx)
    {
        Action<AnimationActionTransaction> handler = OnQTEActionInterrupted;
        if (handler != null)
        {
            handler.Invoke(tx);
        }
    }

    void ILeonFullBodyTransactionHost.EmitMeleeActionEntered(AnimationActionTransaction tx)
    {
        Action<AnimationActionTransaction> handler = OnMeleeActionEntered;
        if (handler != null)
        {
            handler.Invoke(tx);
        }
    }

    void ILeonFullBodyTransactionHost.EmitMeleeActionCompleted(AnimationActionTransaction tx)
    {
        Action<AnimationActionTransaction> handler = OnMeleeActionCompleted;
        if (handler != null)
        {
            handler.Invoke(tx);
        }
    }

    void ILeonFullBodyTransactionHost.EmitMeleeActionExited(AnimationActionTransaction tx)
    {
        Action<AnimationActionTransaction> handler = OnMeleeActionExited;
        if (handler != null)
        {
            handler.Invoke(tx);
        }
    }

    void ILeonFullBodyTransactionHost.EmitMeleeActionInterrupted(AnimationActionTransaction tx)
    {
        Action<AnimationActionTransaction> handler = OnMeleeActionInterrupted;
        if (handler != null)
        {
            handler.Invoke(tx);
        }
    }

    void ILeonFullBodyTransactionHost.EmitMeleeHitWindow(AnimationActionTransaction tx)
    {
        Action<AnimationActionTransaction> handler = OnMeleeHitWindow;
        if (handler != null)
        {
            handler.Invoke(tx);
        }
    }

    void ILeonFullBodyTransactionHost.EmitTraversalActionEntered(AnimationActionTransaction tx)
    {
        Action<AnimationActionTransaction> handler = OnTraversalActionEntered;
        if (handler != null)
        {
            handler.Invoke(tx);
        }
    }

    void ILeonFullBodyTransactionHost.EmitTraversalActionCompleted(AnimationActionTransaction tx)
    {
        Action<AnimationActionTransaction> handler = OnTraversalActionCompleted;
        if (handler != null)
        {
            handler.Invoke(tx);
        }
    }

    void ILeonFullBodyTransactionHost.EmitTraversalActionExited(AnimationActionTransaction tx)
    {
        Action<AnimationActionTransaction> handler = OnTraversalActionExited;
        if (handler != null)
        {
            handler.Invoke(tx);
        }
    }

    void ILeonFullBodyTransactionHost.EmitTraversalActionInterrupted(AnimationActionTransaction tx)
    {
        Action<AnimationActionTransaction> handler = OnTraversalActionInterrupted;
        if (handler != null)
        {
            handler.Invoke(tx);
        }
    }

    void ILeonFullBodyTransactionHost.EmitQTEWeaponVisibilityRequested(int qteSessionId, bool visible)
    {
        Action<int, bool> handler = OnQTEWeaponVisibilityRequested;
        if (handler != null)
        {
            handler.Invoke(qteSessionId, visible);
        }
    }

    void ILeonFullBodyTransactionHost.EmitDeathAnimationCompleted()
    {
        Action handler = OnDeathAnimationCompleted;
        if (handler != null)
        {
            handler.Invoke();
        }
    }

    private void HandleFullBodyEntered(Animator src, FullBodyActionType type, int seq)
    {
        EnsureFullBodyTxModule().HandleEntered(src, type, seq);
    }

    private void HandleFullBodyCompleted(Animator src, FullBodyActionType type, int seq)
    {
        EnsureFullBodyTxModule().HandleCompleted(src, type, seq);
    }

    private void HandleFullBodyInterrupted(Animator src, FullBodyActionType type, int seq)
    {
        EnsureFullBodyTxModule().HandleInterrupted(src, type, seq);
    }

    private void HandleFullBodyExited(Animator src, FullBodyActionType type, int seq, bool wasCompleted)
    {
        EnsureFullBodyTxModule().HandleExited(src, type, seq, wasCompleted);
    }

    private void HandleCombatLockedDoorAttempted(DoorController door, LeonController leon, bool fromInteractKey)
    {
        LeonFullBodyTransactionModule fullBodyModule = EnsureFullBodyTxModule();
        if (isDead || leon == null || leon.gameObject != gameObject || fullBodyModule.HasActiveFullBodyAction)
        {
            return;
        }
        if (leon.currentState == LeonState.Aiming || leon.currentState == LeonState.Shooting || leon.currentState == LeonState.Reloading)
        {
            return;
        }
        if (!ValidateDriver())
        {
            return;
        }

        bool isMoving = leon.MoveInput.sqrMagnitude > 0.0025f;
        if (!driver.PrepareDoorBrace(fromInteractKey, isMoving, leon.IsSprinting, leon.IsCrouching))
        {
            return;
        }

        if (RequestTraversal(FullBodyActionType.DoorBrace))
        {
            fullBodyModule.MarkDoorBraceFeedbackActive();
        }
        else
        {
            driver.ClearPreparedDoorBrace();
        }
    }

    private void HandleNormalDoorPassTriggered(DoorController door, LeonController leon, DoorController.NormalDoorPassStyle style)
    {
        if (isDead || leon == null || leon.gameObject != gameObject || EnsureFullBodyTxModule().HasActiveFullBodyAction || EnsureWeaponTxModule().HasActiveWeaponAction || leon.IsCrouching)
        {
            return;
        }

        if (leon.currentState == LeonState.Aiming || leon.currentState == LeonState.Shooting || leon.currentState == LeonState.Reloading
            || leon.currentState == LeonState.MeleeAttacking || leon.currentState == LeonState.Parrying)
        {
            return;
        }

        if (!ValidateDriver())
        {
            return;
        }

        driver.TriggerNormalDoorPass(style);
    }

    private void HandleMeleeHitWindow(Animator source, FullBodyActionType actionType)
    {
        EnsureFullBodyTxModule().HandleMeleeHitWindow(source, actionType);
    }

    // ================================================================
    // 请求接口
    // ================================================================
    private long playerLeaseVersion;
    public ObjectIdentity PlayerIdentity => new ObjectIdentity(GetInstanceID(), playerLeaseVersion);

    public ActionRequest CreateActionRequest(string source, ActionKind action) => new ActionRequest(new RequestContext(source, PlayerIdentity, PlayerIdentity, nextTxId), action);
    public ActionResult RequestWeaponAction(ActionRequest request, WeaponType currentWeapon, WeaponType targetWeapon = WeaponType.Pistol)
    {
        if (!request.Context.Valid || request.Context.Target != PlayerIdentity)
        {
            return ActionResult.Reject(RejectionReason.ObjectHasInvalidate);
        }

        if (request.Action != ActionKind.Reload && request.Action != ActionKind.SwitchWeapon)
        {
            return ActionResult.Reject(RejectionReason.ParameterInvalid);
        }

        var reason = CheckActionConflict(request.Action);
        if (reason != RejectionReason.None)
        {
            return ActionResult.Reject(reason);
        }

        if (!ValidateDriver())
        {
            return ActionResult.Reject(RejectionReason.NotYetReady);
        }

        bool accept;
        if (request.Action == ActionKind.Reload)
        {
            accept = RequestReload(currentWeapon);
        }
        else
        {
            accept = RequestWeaponSwitch(currentWeapon, targetWeapon);
        }

        if (accept)
        {
            return ActionResult.Accept(new ActionHandle(PlayerIdentity, EnsureWeaponTxModule().CurrentTransactionId));
        }
        else
        {
            return ActionResult.Reject(RejectionReason.ParameterInvalid);
        }
    }

    private RejectionReason CheckActionConflict(ActionKind request)
    {
        LeonWeaponTransactionModule module = EnsureWeaponTxModule();
        LeonFullBodyTransactionModule fullBodyModule = EnsureFullBodyTxModule();
        return PlayerActionConflictRules.Check(
            request,
            isDead,
            module.HasActiveWeaponAction,
            fullBodyModule.HasActiveFullBodyAction,
            fullBodyModule.IsCurrentMeleeAction,
            module.WaitingForWeaponExit,
            module.HasPendingWeaponSwitch);
    }

    public bool RequestReload(WeaponType currentWeaponType)
    {
        return EnsureWeaponTxModule().RequestReload(currentWeaponType);
    }

    public bool CompleteReloadAfterBusinessCommit(int transactionId)
    {
        return EnsureWeaponTxModule().CompleteReloadAfterBusinessCommit(transactionId);
    }

    internal bool InterruptNativeMagazineReloadForFire()
    {
        LeonWeaponTransactionModule module = EnsureWeaponTxModule();
        if (isDead || !module.HasActiveWeaponAction || module.CurrentPhase != WeaponTransactionPhase.PlayingReload
            || driver == null || !driver.NativeCqbrReloadActive && !driver.NativePistolReloadActive)
        {
            return false;
        }

        InterruptWeaponTransactionForFullBody();
        return true;
    }

    /// <summary>
    /// 查询当前原生弹匣换弹事务是否处于允许开火打断的时间窗口内。
    /// </summary>
    internal bool CanInterruptReloadForFire(bool startedEmpty)
    {
        return EnsureWeaponTxModule().CanInterruptReloadForFire(startedEmpty);
    }

    public bool RequestWeaponSwitch(WeaponType currentWeapon, WeaponType targetWeapon)
    {
        return EnsureWeaponTxModule().RequestWeaponSwitch(currentWeapon, targetWeapon);
    }

    public bool ContinueKnifeTakeAfterWeaponCommit(int transactionId)
    {
        return EnsureWeaponTxModule().ContinueKnifeTakeAfterWeaponCommit(transactionId);
    }

    public bool ContinueEquipAfterKnifeHide(int transactionId)
    {
        return EnsureWeaponTxModule().ContinueEquipAfterKnifeHide(transactionId);
    }

    public bool ContinueEquipAfterWeaponCommit(int transactionId)
    {
        return EnsureWeaponTxModule().ContinueEquipAfterWeaponCommit(transactionId);
    }

    public bool IsPlayingHitRecovery => EnsureFullBodyTxModule().IsPlayingHitRecovery;

    public bool TryInterruptHitRecoveryForAction()
    {
        return EnsureFullBodyTxModule().TryInterruptHitRecoveryForAction();
    }

    public bool RequestHit(LeonHitDirection direction)
    {
        return RequestHit(direction, LeonHitIntensity.Light);
    }

    public bool RequestHit(LeonHitDirection direction, LeonHitIntensity hitIntensity)
    {
        return EnsureFullBodyTxModule().RequestHit(direction, hitIntensity);
    }

    /// <summary>
    /// 请求窗口翻越全身动作。翻越不抢占换弹、切枪或其他全身动作。
    /// </summary>
    public bool RequestTraversal()
    {
        return RequestTraversal(FullBodyActionType.WindowClimbThrough);
    }

    internal bool RequestVillageGateOpening()
    {
        return RequestTraversal(FullBodyActionType.VillageGateOpen);
    }

    internal bool CanRequestLadderPush()
    {
        return EnsureFullBodyTxModule().CanRequestLadderPush();
    }

    internal bool RequestLadderPush()
    {
        return EnsureFullBodyTxModule().RequestLadderPush();
    }

    internal bool RequestEnvironmentalAction(FullBodyActionType action)
    {
        return EnsureFullBodyTxModule().RequestEnvironmentalAction(action);
    }

    internal bool RequestEnvironmentalFall()
    {
        return EnsureFullBodyTxModule().RequestEnvironmentalFall();
    }

    private static bool IsEnvironmentalAction(FullBodyActionType action)
    {
        return LeonFullBodyTransactionModule.IsEnvironmentalAction(action);
    }

    internal bool RequestLadderTraversal(bool interruptWeapon = false)
    {
        return EnsureFullBodyTxModule().RequestLadderTraversal(interruptWeapon);
    }

    internal bool IsLadderActionActive => EnsureFullBodyTxModule().IsLadderActionActive;

    internal bool OwnsLadderPush(int transaction)
    {
        return EnsureFullBodyTxModule().OwnsLadderPush(transaction);
    }

    internal bool OwnsLadderAction(int transaction, FullBodyActionType action)
    {
        return EnsureFullBodyTxModule().OwnsLadderAction(transaction, action);
    }

    internal void EndLadderPush(int transaction, bool interrupted)
    {
        EnsureFullBodyTxModule().EndLadderPush(transaction, interrupted);
    }

    internal void EndLadderAction(int transaction, FullBodyActionType action, bool interrupted)
    {
        EnsureFullBodyTxModule().EndLadderAction(transaction, action, interrupted);
    }

    /// <summary>
    /// 结束由调用方持有的环境交互全身动作；仅当本次事务确为当前有效拥有者、
    /// 且结束后玩家未死亡、未切换至其他全身动作并仍处于 Traversal 时，由协调器统一恢复 Idle 状态。
    /// </summary>
    internal bool EndEnvironmentalActionAndRestoreState(int transaction, FullBodyActionType action, bool interrupted)
    {
        return EnsureFullBodyTxModule().EndEnvironmentalActionAndRestoreState(transaction, action, interrupted);
    }

    /// <summary>
    /// 窗口翻越到达可释放操作点但离场动画尚未完全淡出时，校验事务归属并归还玩家基础状态。
    /// </summary>
    internal bool RestoreTraversalGameplayState(int transaction)
    {
        return EnsureFullBodyTxModule().RestoreTraversalGameplayState(transaction);
    }

    /// <summary>
    /// 结束正式通行事务（如窗口翻越）并归还玩家基础状态。
    /// </summary>
    internal bool EndTraversalActionAndRestoreState(int transaction, bool interrupted)
    {
        return EnsureFullBodyTxModule().EndTraversalActionAndRestoreState(transaction, interrupted);
    }

    internal bool RequestItemPickup(int height, bool moving)
    {
        if (!ValidateDriver() || !driver.PrepareItemPickup(height, moving))
        {
            return false;
        }

        return RequestTraversal(FullBodyActionType.ItemPickup);
    }

    internal void CompleteItemPickup(int transactionId, bool earlyCancel = false)
    {
        EnsureFullBodyTxModule().CompleteItemPickup(transactionId, earlyCancel);
    }

    private bool RequestTraversal(FullBodyActionType action)
    {
        return EnsureFullBodyTxModule().RequestTraversal(action);
    }

    /// <summary>
    /// 玩家从可行平台边缘自然走出时建立高落差下落事务。
    /// 此入口不依赖窗口交互，也不会创建新的交互提示。
    /// </summary>
    public bool RequestAutomaticDrop()
    {
        return EnsureFullBodyTxModule().RequestAutomaticDrop();
    }

    /// <summary>
    /// 在同一窗口事务中推进翻窗、下落与着地动作。
    /// 旧状态退出通知通过离场序号过滤，不会被误判为中断。
    /// </summary>
    public bool AdvanceTraversalAction(FullBodyActionType nextAction, float transitionDuration, float normalizedTime = 0f)
    {
        return EnsureFullBodyTxModule().AdvanceTraversalAction(nextAction, transitionDuration, normalizedTime);
    }

    /// <summary>
    /// 翻越状态未进入或超时后的保险取消入口。
    /// </summary>
    public bool CancelTraversal()
    {
        return EnsureFullBodyTxModule().CancelTraversal();
    }

    /// <summary>
    /// 请求一个小刀或体术全身动作。
    /// 体术可携带后续硬直快速反应事件的会话编号。
    /// </summary>
    public int RequestIndependentKnifeTransaction()
    {
        return EnsureFullBodyTxModule().RequestIndependentKnifeTransaction();
    }

    public bool AdvanceIndependentKnifeTransaction(int id, KnifeActionConfiguration clip, float blend, float offset)
    {
        return EnsureFullBodyTxModule().AdvanceIndependentKnifeTransaction(id, clip, blend, offset);
    }

    public void EndIndependentKnifeTransaction(int id, bool releasedThrust = false)
    {
        EnsureFullBodyTxModule().EndIndependentKnifeTransaction(id, releasedThrust);
    }

    internal bool CanPrepareKnifeGuard()
    {
        return EnsureWeaponTxModule().CanPrepareKnifeGuard(isActiveAndEnabled && driver != null && driver.IsValid);
    }

    internal bool TryInterruptReloadForSwitch()
    {
        if (HasActiveFullBodyAction || !HasActiveWeaponAction || HasPendingWeaponSwitch || WaitingForWeaponExit)
        {
            return false;
        }
        return InterruptReloadForFullBodyAction();
    }

    public bool AsKnifeInterruptReload()
    {
        return InterruptReloadForFullBodyAction();
    }

    private bool InterruptReloadForFullBodyAction()
    {
        return EnsureWeaponTxModule().InterruptReloadForFullBodyAction();
    }

    public bool RequestMeleeAction(FullBodyActionType actionType, int qteSessionId = 0, float normalizedStart = 0f)
    {
        return EnsureFullBodyTxModule().RequestMeleeAction(actionType, qteSessionId, normalizedStart);
    }

    public bool AdvanceMeleeAction(FullBodyActionType nextAction)
    {
        return EnsureFullBodyTxModule().AdvanceMeleeAction(nextAction);
    }

    public bool CompleteMeleeAction()
    {
        return EnsureFullBodyTxModule().CompleteMeleeAction();
    }

    public bool RequestQTE(int qteSessionId) => RequestQTE(qteSessionId, true);

    internal bool RequestQTE(int qteSessionId, bool useControllerPose)
    {
        return EnsureFullBodyTxModule().RequestQTE(qteSessionId, useControllerPose);
    }

    /// <summary>
    /// 会话开始前覆盖里昂快速反应四个动作片段，不修改正式控制器资源。
    /// </summary>
    public bool ApplyQTEAnimationVariant(QTEAnimationVariant variant)
    {
        return EnsureFullBodyTxModule().ApplyQTEAnimationVariant(variant);
    }

    public void ClearQTEAnimationVariant()
    {
        EnsureFullBodyTxModule().ClearQTEAnimationVariant();
    }

    void LateUpdate()
    {
        EnsureFullBodyTxModule().TryClearQTEAnimationVariantAfterFullBodyExit();
        if (driver != null && driver.Animator != null && driver.Animator.isActiveAndEnabled && driver.Animator.speed > 0f)
        {
            float delta = Time.deltaTime;
            if (driver.Animator.updateMode == AnimatorUpdateMode.UnscaledTime)
            {
                delta = Time.unscaledDeltaTime;
            }
            EnsureWeaponTxModule().TickThrowableSwitch(delta);
        }
    }

    public bool AdvanceQTEPhase(int qteSessionId, FullBodyActionType nextAction)
    {
        return EnsureFullBodyTxModule().AdvanceQTEPhase(qteSessionId, nextAction);
    }

    public bool CompleteQTE(int qteSessionId)
    {
        return EnsureFullBodyTxModule().CompleteQTE(qteSessionId);
    }

    public bool CancelQTE(int qteSessionId)
    {
        return EnsureFullBodyTxModule().CancelQTE(qteSessionId);
    }

    /// <summary>
    /// 受事务身份保护的计划内恢复退出接口。
    /// 只允许当前会话的 QTESuccess 动作在达到恢复阈值后提前退出。
    /// </summary>
    public bool TryExitQTESuccessAtRecoveryPoint(int qteSessionId, float minimumNormalizedTime)
    {
        return EnsureFullBodyTxModule().TryExitQTESuccessAtRecoveryPoint(qteSessionId, minimumNormalizedTime);
    }

    /// <summary>
    /// 强制收尾 QTE 成功动作，用于退出通知缺失时的安全兜底。
    /// </summary>
    public bool ForceFinishQTESuccess(int qteSessionId)
    {
        return EnsureFullBodyTxModule().ForceFinishQTESuccess(qteSessionId);
    }

    /// <summary>
    /// 强制收尾当前快速反应事务。
    /// </summary>
    public bool ForceFinishQTE(int qteSessionId)
    {
        return EnsureFullBodyTxModule().ForceFinishQTE(qteSessionId);
    }

    public void ForceClearWeaponActionBlockAfterQTE(WeaponType restoredWeapon)
    {
        EnsureWeaponTxModule().AbortTransaction(restoredWeapon, isActiveAndEnabled);
    }

    private void InterruptWeaponTransactionForFullBody()
    {
        EnsureWeaponTxModule().InterruptForFullBody();
    }

    private bool completedPairDeathPose;

    internal void UseCompletedPairDeathPose()
    {
        completedPairDeathPose = true;
    }

    public void RequestDeath()
    {
        if (isDead)
        {
            return;
        }

        isDead = true;
        EnsureWeaponTxModule().ResetOnDeath();
        EnsureFullBodyTxModule().ResetOnDeath();

        if (driver != null && !completedPairDeathPose)
        {
            driver.EnterDeath();
        }
        completedPairDeathPose = false;

        global::LeonActionMotionDriver receiverValue114 = actionMotionDriver;
        if (!global::System.Object.ReferenceEquals(receiverValue114, null))
        {
            receiverValue114.BeginDeathMotion();
        }

        global::LeonAnimRig receiverValue115 = animRig;
        if (!global::System.Object.ReferenceEquals(receiverValue115, null))
        {
            receiverValue115.EnterDeathIK();
        }

        if (!deathEventSent)
        {
            deathEventSent = true;
            global::System.Action receiverValue116 = OnDeathEntered;
            if (!global::System.Object.ReferenceEquals(receiverValue116, null))
            {
                receiverValue116.Invoke();
            }
        }
    }

    private static bool IsQTEAction(FullBodyActionType action) => LeonFullBodyTransactionModule.IsQTEAction(action);

    private static bool IsMeleeAction(FullBodyActionType action) => LeonFullBodyTransactionModule.IsMeleeAction(action);

    private static bool IsTraversalAction(FullBodyActionType action) => LeonFullBodyTransactionModule.IsTraversalAction(action);

    private static bool IsKnifeAction(FullBodyActionType action) => LeonFullBodyTransactionModule.IsKnifeAction(action);

    private static bool IsMeleeAttackAction(FullBodyActionType action) => LeonFullBodyTransactionModule.IsMeleeAttackAction(action);

    private static bool IsGunWeapon(WeaponType weapon)
    {
        return weapon == WeaponType.Pistol
            || weapon == WeaponType.Rifle
            || weapon == WeaponType.Shotgun
            || weapon == WeaponType.SpringfieldM1903
            || weapon == WeaponType.RiotGun
            || weapon == WeaponType.Stingray;
    }

    private static bool IsLongGunWeapon(WeaponType weapon)
    {
        return weapon == WeaponType.Rifle
            || weapon == WeaponType.Shotgun
            || weapon == WeaponType.SpringfieldM1903
            || weapon == WeaponType.RiotGun
            || weapon == WeaponType.Stingray;
    }

    private static bool IsLegalQTETransition(FullBodyActionType current, FullBodyActionType next)
    {
        return (current == FullBodyActionType.QTEEnter && next == FullBodyActionType.QTEHold) || (current == FullBodyActionType.QTEEnter && next == FullBodyActionType.QTESuccess) || (current == FullBodyActionType.QTEHold && (next == FullBodyActionType.QTESuccess || next == FullBodyActionType.QTEFail));
    }

    private static FullBodyTransactionPhase ToQTEPhase(FullBodyActionType action)
    {
        switch (action)
        {
            case FullBodyActionType.QTEEnter:
                return FullBodyTransactionPhase.PlayingQTEEnter;
            case FullBodyActionType.QTEHold:
                return FullBodyTransactionPhase.PlayingQTEHold;
            case FullBodyActionType.QTESuccess:
                return FullBodyTransactionPhase.PlayingQTESuccess;
            case FullBodyActionType.QTEFail:
                return FullBodyTransactionPhase.PlayingQTEFail;
            default:
                return FullBodyTransactionPhase.None;
        }
    }

    private void RestoreQTEWeaponVisual(int qteSessionId)
    {
        EnsureFullBodyTxModule().RestoreQTEWeaponVisual(qteSessionId);
    }

    public void NotifyVisualMarker(Animator source, VisualMarker marker)
    {
        EnsureWeaponTxModule().NotifyVisualMarker(source, marker);
    }

    // ================================================================
    // 只读状态
    // ================================================================
    private WeaponType GetCurrentWeaponForIK()
    {
        return EnsureWeaponTxModule().GetCurrentWeaponForIK();
    }

    [Header("动作状态归属")]
    [UnityEngine.Serialization.FormerlySerializedAs("玩家移动")]
    [UnityEngine.InspectorName("玩家移动")]
    public LeonLocomotion playerMovement;
    private PlayerWeaponPhase playerWeaponAction;
    private PlayerFullBodyPhase playerFullBodyAction;
    private bool playerStateInitialized;
    public PlayerActionSnapshot PlayerSnapshot
    {
        get
        {
            // 按原顺序缓存的实参玩家移动的当前移动阶段。
            global::LeonState argumentValue124;
            if (playerMovement != null)
            {
                argumentValue124 = playerMovement.MovementPhase;
            }
            else
            {
                argumentValue124 = LeonState.Idle;
            }

            // 按原顺序缓存的实参玩家武器动作。
            global::PlayerWeaponPhase argumentValue125 = playerWeaponAction;
            // 按原顺序缓存的实参玩家全身动作。
            global::PlayerFullBodyPhase argumentValue126 = playerFullBodyAction;
            int argumentValue127;
            if (EnsureWeaponTxModule().HasActiveWeaponAction)
            {
                argumentValue127 = EnsureWeaponTxModule().CurrentTransactionId;
            }
            else
            {
                argumentValue127 = -1;
            }

            int selectedValue123 = EnsureFullBodyTxModule().CurrentActiveTransactionIdOrInvalid;

            return new PlayerActionSnapshot(argumentValue124, argumentValue125, argumentValue126, argumentValue127, selectedValue123);
        }
    }

    public void InitializePlayerState(LeonLocomotion movement, LeonState initialState)
    {
        if (playerStateInitialized)
        {
            return;
        }

        playerMovement = movement;
        playerStateInitialized = true;
        CommitCompatibleState(initialState);
    }

    /// <summary>旧入口只转发到各状态拥有者；后续新增动作通过审批事务进入。</summary>
    public void CommitCompatibleState(LeonState state)
    {
        if (playerFullBodyAction == PlayerFullBodyPhase.EndEnd)
        {
            return;
        }

        playerWeaponAction = PlayerWeaponPhase.None;
        playerFullBodyAction = PlayerFullBodyPhase.None;
        switch (state)
        {
            case LeonState.Aiming:
                playerWeaponAction = PlayerWeaponPhase.Aim;
                break;
            case LeonState.Shooting:
                playerWeaponAction = PlayerWeaponPhase.Shoot;
                break;
            case LeonState.Reloading:
                playerWeaponAction = PlayerWeaponPhase.Reload;
                break;
            case LeonState.MeleeAttacking:
                playerFullBodyAction = PlayerFullBodyPhase.Melee;
                break;
            case LeonState.Parrying:
                playerFullBodyAction = PlayerFullBodyPhase.CellBlock;
                break;
            case LeonState.Traversing:
                playerFullBodyAction = PlayerFullBodyPhase.Traversal;
                break;
            case LeonState.Staggered:
                playerFullBodyAction = PlayerFullBodyPhase.HitReaction;
                break;
            case LeonState.QTE:
                playerFullBodyAction = PlayerFullBodyPhase.PairedAction;
                break;
            case LeonState.Dead:
                playerFullBodyAction = PlayerFullBodyPhase.EndEnd;
                break;
            default:
                global::LeonLocomotion receiverValue128 = playerMovement;
                if (!global::System.Object.ReferenceEquals(receiverValue128, null))
                {
                    receiverValue128.CommitMovementPhase(state);
                }

                break;
        }

        SynchronizeMotionControlAuthority();
    }

    public void SynchronizeMotionControlAuthority()
    {
        if (isActiveAndEnabled)
        {
            global::LeonActionMotionDriver receiverValue129 = actionMotionDriver;
            if (!global::System.Object.ReferenceEquals(receiverValue129, null))
            {
                receiverValue129.SynchronizeNormalMotionPermission(PlayerSnapshot.CompatibleState);
            }
        }
    }

    public void StopCurrentHorizontalMotion()
    {
        if (actionMotionDriver != null)
        {
            actionMotionDriver.StopHorizontalSpeed(actionMotionDriver.CurrentMotionToken);
        }
    }

    public bool CommitKnifeAssistOrientation(Quaternion orientation)
    {
        return EnsureFullBodyTxModule().CommitKnifeAssistOrientation(orientation);
    }

    public bool IsDead => isDead;
    public bool HasActiveWeaponAction => EnsureWeaponTxModule().HasActiveWeaponAction;
    public bool HasActiveFullBodyAction => EnsureFullBodyTxModule().HasActiveFullBodyAction;
    internal bool IsVillageGateOpening => EnsureFullBodyTxModule().IsVillageGateOpening;
    internal bool TryReadLandingRollTime(out float time)
    {
        time = 0f;
        return driver != null && driver.TryReadLandingRollTime(out time);
    }

    internal bool IsItemPickupActive => EnsureFullBodyTxModule().IsItemPickupActive;
    /// <summary>受击全身事务是否正在播放（供受击期间的再次伤害判断使用）</summary>
    public bool IsHitTransactionActive => EnsureFullBodyTxModule().IsHitTransactionActive;
    /// <summary>是否存在待处理的武器切换。</summary>
    public bool HasPendingWeaponSwitch => EnsureWeaponTxModule().HasPendingWeaponSwitch;
    public bool IsWeaponSwitchInProgress => EnsureWeaponTxModule().IsWeaponSwitchInProgress;
    public WeaponType PendingWeaponType => EnsureWeaponTxModule().PendingWeaponType;
    public int CurrentWeaponTransactionId => EnsureWeaponTxModule().CurrentTransactionId;
    public int CurrentFullBodyTransactionId => EnsureFullBodyTxModule().CurrentTransactionId;
    public WeaponTransactionPhase CurrentPhase => EnsureWeaponTxModule().CurrentPhase;
    public FullBodyTransactionPhase CurrentFullBodyPhase => EnsureFullBodyTxModule().CurrentPhase;
    public int CurrentQTESessionId => EnsureFullBodyTxModule().CurrentQTESessionId;
    public bool WaitingForWeaponExit => EnsureWeaponTxModule().WaitingForWeaponExit;
}
