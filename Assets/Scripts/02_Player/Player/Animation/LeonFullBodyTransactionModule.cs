using System;
using GameArchitecture;
using UnityEngine;

/// <summary>
/// LeonAnimationActionCoordinator 为全身动作事务模块提供的宿主回调契约。
/// 将冲突仲裁、驱动器执行、运动控制与事件转发保留在协调器宿主侧，模块自身专注维护全身事务与状态机规则。
/// </summary>
internal interface ILeonFullBodyTransactionHost
{
    bool IsPlayerDead { get; }
    PlayerFullBodyPhase CurrentPlayerFullBodyPhase { get; }
    Animator OwnedAnimator { get; }

    bool ValidateDriverContract();
    bool CheckFullBodyRequestAllowed(ActionKind kind);
    int AllocateNextTransactionId();
    bool IsFromOwnedAnimator(Animator source);
    void InterruptWeaponTransactionForFullBody();
    void CommitCompatibleState(LeonState state);

    bool BeginFullBodyActionOnDriver(FullBodyActionType actionType, float normalizedStart = 0f);
    bool AdvanceFullBodyActionOnDriver(FullBodyActionType nextAction, float transitionDuration, float normalizedTime);
    void EndFullBodyActionOnDriver();
    void FinalizeFullBodyActionLayerOnDriver();
    void PrepareTraversalLandingBasePoseOnDriver();
    void ReleaseTraversalLandingBasePoseOnDriver();
    void EndTraversalLandingOnDriver(bool earlyCancel);
    void ClearPreparedDoorBraceOnDriver();
    float GetFullBodyLayerWeightOnAnimator();

    void BeginHitOnDriver(LeonHitDirection direction, LeonHitIntensity hitIntensity);
    void CancelHitRecoveryForActionOnDriver();
    void BeginPendingInjuredTransitionOnDriver();
    bool IsHitMovementReleasedOnDriver();

    void BeginHitMotionOnDriver();
    void EndHitMotionOnDriver();
    void EndDeathMotionOnDriver();
    bool CommitKnifeAssistOrientationOnMotionDriver(Quaternion orientation);

    void EnterHitIKOnRig();
    void ExitHitIKOnRig();
    void BeginKnifeActionIKOnRig();
    void EndKnifeActionIKOnRig();
    void EnterQTEIKOnRig();

    bool PlayIndependentKnifeClipOnDriver(KnifeActionConfiguration clip, float blend, float offset);
    void EndIndependentKnifeClipOnDriver(bool releasedThrust);

    void EmitHitAnimationCompleted(AnimationActionTransaction tx);
    void EmitFullBodyActionInterrupted(AnimationActionTransaction tx);
    void EmitQTEActionEntered(AnimationActionTransaction tx);
    void EmitQTEActionCompleted(AnimationActionTransaction tx);
    void EmitQTEActionExited(AnimationActionTransaction tx);
    void EmitQTEActionInterrupted(AnimationActionTransaction tx);
    void EmitMeleeActionEntered(AnimationActionTransaction tx);
    void EmitMeleeActionCompleted(AnimationActionTransaction tx);
    void EmitMeleeActionExited(AnimationActionTransaction tx);
    void EmitMeleeActionInterrupted(AnimationActionTransaction tx);
    void EmitMeleeHitWindow(AnimationActionTransaction tx);
    void EmitTraversalActionEntered(AnimationActionTransaction tx);
    void EmitTraversalActionCompleted(AnimationActionTransaction tx);
    void EmitTraversalActionExited(AnimationActionTransaction tx);
    void EmitTraversalActionInterrupted(AnimationActionTransaction tx);
    void EmitQTEWeaponVisibilityRequested(int qteSessionId, bool visible);
    void EmitDeathAnimationCompleted();
}

/// <summary>
/// 玩家全身动作事务拥有者模块。
/// 独占管理 fullBodyTx、受击恢复打断过滤、DoorBrace 反馈标记、死亡序列完成状态、QTE 动画覆盖及武器显隐会话；
/// 宿主仅保留冲突仲裁、驱动器与表现适配器调用及事件派发。
/// </summary>
internal sealed class LeonFullBodyTransactionModule
{
    private static readonly int HashQTESuccessState = Animator.StringToHash("QTESuccess");

    private readonly ILeonFullBodyTransactionHost host;
    private readonly QTEAnimatorOverrideScope qteAnimationOverride = new QTEAnimatorOverrideScope();

    private AnimationActionTransaction fullBodyTx;
    private bool hasActiveFullBodyTx;
    private bool deathAnimationCompletionSent;
    private int deathStateEntrySequence;
    private int cancelledHitStateEntrySequence;
    private int qteWeaponHiddenSessionId = -1;
    private bool qteAnimationOverrideClearPending;
    private bool doorBraceFeedbackActive;
    private int lastCompletedTraversalTxId;

    internal LeonFullBodyTransactionModule(ILeonFullBodyTransactionHost host)
    {
        this.host = host;
    }

    internal bool HasActiveFullBodyAction
    {
        get { return hasActiveFullBodyTx; }
    }

    internal bool IsVillageGateOpening
    {
        get { return hasActiveFullBodyTx && fullBodyTx.fullBodyActionType == FullBodyActionType.VillageGateOpen; }
    }

    internal bool IsItemPickupActive
    {
        get { return hasActiveFullBodyTx && fullBodyTx.fullBodyActionType == FullBodyActionType.ItemPickup; }
    }

    internal bool IsHitTransactionActive
    {
        get { return hasActiveFullBodyTx && fullBodyTx.fullBodyActionType == FullBodyActionType.Hit && !fullBodyTx.cancelled; }
    }

    internal bool IsCurrentMeleeAction
    {
        get { return IsMeleeAction(fullBodyTx.fullBodyActionType); }
    }

    internal bool IsLadderActionActive
    {
        get
        {
            return OwnsLadderAction(fullBodyTx.transactionId, FullBodyActionType.LadderTraversal)
                || OwnsLadderAction(fullBodyTx.transactionId, FullBodyActionType.LadderPush);
        }
    }

    internal int CurrentTransactionId
    {
        get { return fullBodyTx.transactionId; }
    }

    internal int CurrentActiveTransactionIdOrInvalid
    {
        get
        {
            if (hasActiveFullBodyTx)
            {
                return fullBodyTx.transactionId;
            }

            return -1;
        }
    }

    internal FullBodyTransactionPhase CurrentPhase
    {
        get { return fullBodyTx.fullBodyPhase; }
    }

    internal int CurrentQTESessionId
    {
        get { return fullBodyTx.qteSessionId; }
    }

    internal bool IsDoorBraceFeedbackActive
    {
        get { return doorBraceFeedbackActive; }
    }

    internal void MarkDoorBraceFeedbackActive()
    {
        doorBraceFeedbackActive = true;
    }

    internal void ClearDoorBraceFeedbackOnDisable()
    {
        doorBraceFeedbackActive = false;
    }

    internal static bool IsQTEAction(FullBodyActionType action)
    {
        return action == FullBodyActionType.QTEEnter
            || action == FullBodyActionType.QTEHold
            || action == FullBodyActionType.QTESuccess
            || action == FullBodyActionType.QTEFail;
    }

    internal static bool IsMeleeAction(FullBodyActionType action)
    {
        return action == FullBodyActionType.KnifeQuickAttack
            || action == FullBodyActionType.KnifeParry
            || action == FullBodyActionType.QTERightCutKick
            || action == FullBodyActionType.QTESpinningHookKick
            || MeleeActionKinds.IsWoodenBox(action);
    }

    internal static bool IsTraversalAction(FullBodyActionType action)
    {
        return action == FullBodyActionType.WindowClimbThrough
            || action == FullBodyActionType.WindowDropFall
            || action == FullBodyActionType.WindowDropLand
            || action == FullBodyActionType.VillageGateOpen
            || action == FullBodyActionType.ItemPickup
            || action == FullBodyActionType.LadderPush
            || action == FullBodyActionType.LadderTraversal;
    }

    internal static bool IsKnifeAction(FullBodyActionType action)
    {
        return action == FullBodyActionType.KnifeQuickAttack || action == FullBodyActionType.KnifeParry;
    }

    internal static bool IsMeleeAttackAction(FullBodyActionType action)
    {
        return action == FullBodyActionType.KnifeQuickAttack
            || action == FullBodyActionType.QTERightCutKick
            || action == FullBodyActionType.QTESpinningHookKick
            || MeleeActionKinds.IsWoodenBox(action);
    }

    internal static bool IsEnvironmentalAction(FullBodyActionType action)
    {
        return action == FullBodyActionType.CabinetPush
            || action == FullBodyActionType.TrapCatch
            || action == FullBodyActionType.TrapEscape
            || action == FullBodyActionType.EnvironmentalFall
            || action == FullBodyActionType.DoorBrace;
    }

    private static bool IsLegalQTETransition(FullBodyActionType current, FullBodyActionType next)
    {
        return (current == FullBodyActionType.QTEEnter && next == FullBodyActionType.QTEHold)
            || (current == FullBodyActionType.QTEEnter && next == FullBodyActionType.QTESuccess)
            || (current == FullBodyActionType.QTEHold && (next == FullBodyActionType.QTESuccess || next == FullBodyActionType.QTEFail));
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

    internal void HandleEntered(Animator src, FullBodyActionType type, int seq)
    {
        if (!host.IsFromOwnedAnimator(src))
        {
            return;
        }

        if (type == FullBodyActionType.Death)
        {
            if (!host.IsPlayerDead || deathStateEntrySequence != 0)
            {
                return;
            }

            deathStateEntrySequence = seq;
            return;
        }

        if (host.IsPlayerDead || !hasActiveFullBodyTx)
        {
            return;
        }

        if (fullBodyTx.entryBound || fullBodyTx.fullBodyActionType != type)
        {
            return;
        }

        fullBodyTx.stateEntrySequence = seq;
        fullBodyTx.entryBound = true;
        if (IsQTEAction(type))
        {
            host.EmitQTEActionEntered(fullBodyTx);
        }
        else if (IsMeleeAction(type))
        {
            host.EmitMeleeActionEntered(fullBodyTx);
        }
        else if (IsTraversalAction(type))
        {
            host.EmitTraversalActionEntered(fullBodyTx);
        }
    }

    internal void HandleCompleted(Animator src, FullBodyActionType type, int seq)
    {
        if (!host.IsFromOwnedAnimator(src))
        {
            return;
        }

        if (type == FullBodyActionType.Death)
        {
            if (!host.IsPlayerDead || deathAnimationCompletionSent || deathStateEntrySequence == 0 || deathStateEntrySequence != seq)
            {
                return;
            }

            deathAnimationCompletionSent = true;
            host.EndDeathMotionOnDriver();
            host.EmitDeathAnimationCompleted();
            return;
        }

        if (type == FullBodyActionType.Hit && seq != 0 && seq == cancelledHitStateEntrySequence)
        {
            return;
        }

        if (host.IsPlayerDead || !hasActiveFullBodyTx)
        {
            return;
        }

        if (!fullBodyTx.entryBound || fullBodyTx.stateEntrySequence != seq)
        {
            return;
        }

        if (fullBodyTx.fullBodyActionType != type || fullBodyTx.completed || fullBodyTx.cancelled)
        {
            return;
        }

        if (fullBodyTx.plannedExit && fullBodyTx.fullBodyPhase == FullBodyTransactionPhase.WaitingForQTEExit)
        {
            return;
        }

        if (type == FullBodyActionType.ItemPickup)
        {
            CompleteItemPickup(fullBodyTx.transactionId);
            return;
        }

        fullBodyTx.completed = true;
        if (type == FullBodyActionType.Hit)
        {
            fullBodyTx.fullBodyPhase = FullBodyTransactionPhase.WaitingForHitExit;
            // 固定顺序：先开始待处理受伤层过渡（与受击开始退出同一帧），
            // 再请求全身受击状态退出，实现图层权重交接。
            host.BeginPendingInjuredTransitionOnDriver();
            host.EndFullBodyActionOnDriver();
        }
        else if (IsQTEAction(type))
        {
            host.EmitQTEActionCompleted(fullBodyTx);
        }
        else if (IsMeleeAction(type))
        {
            host.EmitMeleeActionCompleted(fullBodyTx);
        }
        else if (IsTraversalAction(type))
        {
            fullBodyTx.fullBodyPhase = FullBodyTransactionPhase.WaitingForTraversalExit;
            if (type == FullBodyActionType.WindowDropLand
                || type == FullBodyActionType.WindowClimbThrough
                || type == FullBodyActionType.VillageGateOpen)
            {
                host.EndTraversalLandingOnDriver(false);
            }
            else
            {
                host.EndFullBodyActionOnDriver();
            }

            host.EmitTraversalActionCompleted(fullBodyTx);
        }
        else if (type == FullBodyActionType.DoorBrace && doorBraceFeedbackActive)
        {
            fullBodyTx.fullBodyPhase = FullBodyTransactionPhase.WaitingForTraversalExit;
            host.EndFullBodyActionOnDriver();
            host.EmitTraversalActionCompleted(fullBodyTx);
        }
    }

    internal void HandleInterrupted(Animator src, FullBodyActionType type, int seq)
    {
        if (!host.IsFromOwnedAnimator(src) || host.IsPlayerDead || !hasActiveFullBodyTx)
        {
            return;
        }

        if (type == FullBodyActionType.Hit && seq != 0 && seq == cancelledHitStateEntrySequence)
        {
            return;
        }

        if (type == fullBodyTx.outgoingFullBodyActionType && seq == fullBodyTx.outgoingStateEntrySequence)
        {
            return;
        }

        if (!fullBodyTx.entryBound || fullBodyTx.stateEntrySequence != seq)
        {
            return;
        }

        if (fullBodyTx.fullBodyActionType != type || fullBodyTx.cancelled)
        {
            return;
        }

        // 计划内恢复退出：SMB 因未到完成阈值而发送中断通知，不应视为真实中断
        if (fullBodyTx.plannedExit && fullBodyTx.fullBodyPhase == FullBodyTransactionPhase.WaitingForQTEExit)
        {
            return;
        }

        fullBodyTx.cancelled = true;
        fullBodyTx.fullBodyPhase = FullBodyTransactionPhase.Cancelled;
        if (type == FullBodyActionType.Hit)
        {
            host.BeginPendingInjuredTransitionOnDriver();
        }

        host.EmitFullBodyActionInterrupted(fullBodyTx);
        if (IsQTEAction(type))
        {
            host.EmitQTEActionInterrupted(fullBodyTx);
        }
        else if (IsMeleeAction(type))
        {
            host.EmitMeleeActionInterrupted(fullBodyTx);
        }
        else if (IsTraversalAction(type))
        {
            host.EmitTraversalActionInterrupted(fullBodyTx);
        }
        else if (type == FullBodyActionType.DoorBrace && doorBraceFeedbackActive)
        {
            doorBraceFeedbackActive = false;
            host.ClearPreparedDoorBraceOnDriver();
        }
    }

    internal void HandleExited(Animator src, FullBodyActionType type, int seq, bool wasCompleted)
    {
        if (!host.IsFromOwnedAnimator(src) || host.IsPlayerDead)
        {
            return;
        }

        if (type == FullBodyActionType.Hit && seq != 0 && seq == cancelledHitStateEntrySequence)
        {
            return;
        }

        if (type == fullBodyTx.outgoingFullBodyActionType && seq == fullBodyTx.outgoingStateEntrySequence)
        {
            return;
        }

        if (!fullBodyTx.entryBound || fullBodyTx.stateEntrySequence != seq)
        {
            return;
        }

        if (fullBodyTx.fullBodyActionType != type)
        {
            return;
        }

        if (type == FullBodyActionType.Hit && fullBodyTx.fullBodyPhase == FullBodyTransactionPhase.WaitingForHitExit)
        {
            hasActiveFullBodyTx = false;
            fullBodyTx.fullBodyPhase = FullBodyTransactionPhase.Completed;
            host.FinalizeFullBodyActionLayerOnDriver();
            host.EndHitMotionOnDriver();
            host.EmitHitAnimationCompleted(fullBodyTx);
            host.ExitHitIKOnRig();
            return;
        }

        if (IsQTEAction(type)
            && (fullBodyTx.fullBodyPhase == FullBodyTransactionPhase.WaitingForQTEExit || fullBodyTx.fullBodyPhase == FullBodyTransactionPhase.Cancelled))
        {
            hasActiveFullBodyTx = false;
            if (fullBodyTx.cancelled)
            {
                fullBodyTx.fullBodyPhase = FullBodyTransactionPhase.Cancelled;
            }
            else
            {
                fullBodyTx.fullBodyPhase = FullBodyTransactionPhase.Completed;
            }

            host.FinalizeFullBodyActionLayerOnDriver();
            RestoreQTEWeaponVisual(fullBodyTx.qteSessionId);
            host.EmitQTEActionExited(fullBodyTx);
            return;
        }

        if (IsMeleeAction(type)
            && (fullBodyTx.fullBodyPhase == FullBodyTransactionPhase.WaitingForMeleeExit || fullBodyTx.fullBodyPhase == FullBodyTransactionPhase.Cancelled))
        {
            hasActiveFullBodyTx = false;
            if (fullBodyTx.cancelled)
            {
                fullBodyTx.fullBodyPhase = FullBodyTransactionPhase.Cancelled;
            }
            else
            {
                fullBodyTx.fullBodyPhase = FullBodyTransactionPhase.Completed;
            }

            host.FinalizeFullBodyActionLayerOnDriver();
            if (IsKnifeAction(type))
            {
                host.EndKnifeActionIKOnRig();
            }

            host.EmitMeleeActionExited(fullBodyTx);
            return;
        }

        if (IsTraversalAction(type)
            && (fullBodyTx.fullBodyPhase == FullBodyTransactionPhase.WaitingForTraversalExit || fullBodyTx.fullBodyPhase == FullBodyTransactionPhase.Cancelled))
        {
            hasActiveFullBodyTx = false;
            if (fullBodyTx.cancelled)
            {
                fullBodyTx.fullBodyPhase = FullBodyTransactionPhase.Cancelled;
            }
            else
            {
                fullBodyTx.fullBodyPhase = FullBodyTransactionPhase.Completed;
                lastCompletedTraversalTxId = fullBodyTx.transactionId;
            }

            host.ReleaseTraversalLandingBasePoseOnDriver();
            host.FinalizeFullBodyActionLayerOnDriver();
            host.EmitTraversalActionExited(fullBodyTx);
            return;
        }

        if (type == FullBodyActionType.DoorBrace
            && doorBraceFeedbackActive
            && (fullBodyTx.fullBodyPhase == FullBodyTransactionPhase.WaitingForTraversalExit || fullBodyTx.fullBodyPhase == FullBodyTransactionPhase.Cancelled))
        {
            hasActiveFullBodyTx = false;
            doorBraceFeedbackActive = false;
            if (fullBodyTx.cancelled)
            {
                fullBodyTx.fullBodyPhase = FullBodyTransactionPhase.Cancelled;
            }
            else
            {
                fullBodyTx.fullBodyPhase = FullBodyTransactionPhase.Completed;
            }

            host.FinalizeFullBodyActionLayerOnDriver();
            host.EmitTraversalActionExited(fullBodyTx);
        }
    }

    internal void HandleMeleeHitWindow(Animator source, FullBodyActionType actionType)
    {
        if (!host.IsFromOwnedAnimator(source)
            || host.IsPlayerDead
            || !hasActiveFullBodyTx
            || fullBodyTx.cancelled
            || !fullBodyTx.entryBound
            || fullBodyTx.fullBodyActionType != actionType
            || !IsMeleeAttackAction(actionType))
        {
            return;
        }

        host.EmitMeleeHitWindow(fullBodyTx);
    }

    internal bool IsPlayingHitRecovery
    {
        get
        {
            return !host.IsPlayerDead
                && hasActiveFullBodyTx
                && fullBodyTx.fullBodyActionType == FullBodyActionType.Hit
                && !fullBodyTx.cancelled
                && host.IsHitMovementReleasedOnDriver();
        }
    }

    internal bool TryInterruptHitRecoveryForAction()
    {
        if (!IsPlayingHitRecovery)
        {
            return false;
        }

        if (fullBodyTx.entryBound && fullBodyTx.stateEntrySequence != 0)
        {
            cancelledHitStateEntrySequence = fullBodyTx.stateEntrySequence;
        }

        fullBodyTx.cancelled = true;
        fullBodyTx.fullBodyPhase = FullBodyTransactionPhase.Cancelled;
        AnimationActionTransaction cancelledTx = fullBodyTx;
        hasActiveFullBodyTx = false;

        host.CancelHitRecoveryForActionOnDriver();
        host.EndHitMotionOnDriver();
        host.ExitHitIKOnRig();
        host.EmitHitAnimationCompleted(cancelledTx);
        return true;
    }

    internal bool RequestHit(LeonHitDirection direction, LeonHitIntensity hitIntensity)
    {
        if (hasActiveFullBodyTx && IsEnvironmentalAction(fullBodyTx.fullBodyActionType))
        {
            EndLadderAction(fullBodyTx.transactionId, fullBodyTx.fullBodyActionType, true);
        }

        if (hasActiveFullBodyTx && fullBodyTx.fullBodyActionType == FullBodyActionType.LadderPush)
        {
            EndLadderPush(fullBodyTx.transactionId, true);
        }

        if (hasActiveFullBodyTx && fullBodyTx.fullBodyActionType == FullBodyActionType.LadderTraversal)
        {
            EndLadderAction(fullBodyTx.transactionId, FullBodyActionType.LadderTraversal, true);
        }

        if (!host.ValidateDriverContract() || !host.CheckFullBodyRequestAllowed(ActionKind.HitReaction))
        {
            return false;
        }

        if (!TryInterruptMeleeForPriority(out FullBodyActionType outgoingAction, out int outgoingSequence))
        {
            return false;
        }

        host.InterruptWeaponTransactionForFullBody();
        FlushPendingQTEAnimationVariantClear();
        fullBodyTx = new AnimationActionTransaction
        {
            transactionId = host.AllocateNextTransactionId(),
            fullBodyActionType = FullBodyActionType.Hit,
            fullBodyPhase = FullBodyTransactionPhase.PlayingHit,
            outgoingFullBodyActionType = outgoingAction,
            outgoingStateEntrySequence = outgoingSequence
        };
        hasActiveFullBodyTx = true;
        host.BeginHitOnDriver(direction, hitIntensity);
        host.BeginHitMotionOnDriver();
        host.EnterHitIKOnRig();
        return true;
    }

    internal bool CanRequestLadderPush()
    {
        return host.ValidateDriverContract() && host.CheckFullBodyRequestAllowed(ActionKind.Traversal);
    }

    internal bool RequestLadderPush()
    {
        return RequestLadderAction(FullBodyActionType.LadderPush);
    }

    internal bool RequestEnvironmentalAction(FullBodyActionType action)
    {
        return IsEnvironmentalAction(action) && RequestLadderAction(action);
    }

    internal bool RequestEnvironmentalFall()
    {
        if (!host.ValidateDriverContract() || host.IsPlayerDead || hasActiveFullBodyTx)
        {
            return false;
        }

        host.InterruptWeaponTransactionForFullBody();
        return RequestEnvironmentalAction(FullBodyActionType.EnvironmentalFall);
    }

    internal bool RequestLadderTraversal(bool interruptWeapon)
    {
        if (interruptWeapon && host.ValidateDriverContract() && !host.IsPlayerDead && !hasActiveFullBodyTx)
        {
            host.InterruptWeaponTransactionForFullBody();
        }

        return RequestLadderAction(FullBodyActionType.LadderTraversal);
    }

    private bool RequestLadderAction(FullBodyActionType action)
    {
        if (!CanRequestLadderPush())
        {
            return false;
        }

        fullBodyTx = new AnimationActionTransaction
        {
            transactionId = host.AllocateNextTransactionId(),
            fullBodyActionType = action,
            fullBodyPhase = FullBodyTransactionPhase.PlayingTraversal
        };
        hasActiveFullBodyTx = true;
        return true;
    }

    internal bool OwnsLadderPush(int transaction)
    {
        return OwnsLadderAction(transaction, FullBodyActionType.LadderPush);
    }

    internal bool OwnsLadderAction(int transaction, FullBodyActionType action)
    {
        return !host.IsPlayerDead
            && hasActiveFullBodyTx
            && !fullBodyTx.cancelled
            && fullBodyTx.transactionId == transaction
            && fullBodyTx.fullBodyActionType == action;
    }

    internal void EndLadderPush(int transaction, bool interrupted)
    {
        EndLadderAction(transaction, FullBodyActionType.LadderPush, interrupted);
    }

    internal void EndLadderAction(int transaction, FullBodyActionType action, bool interrupted)
    {
        if (!OwnsLadderAction(transaction, action))
        {
            return;
        }

        AnimationActionTransaction completed = fullBodyTx;
        hasActiveFullBodyTx = false;
        fullBodyTx = default;
        if (interrupted)
        {
            completed.cancelled = true;
            completed.fullBodyPhase = FullBodyTransactionPhase.Cancelled;
            host.EmitTraversalActionInterrupted(completed);
        }
        else
        {
            completed.completed = true;
            lastCompletedTraversalTxId = completed.transactionId;
            host.EmitTraversalActionCompleted(completed);
        }
    }

    /// <summary>
    /// 结束由调用方持有的环境交互全身动作；仅当本次事务确为当前有效拥有者、
    /// 且结束后玩家未死亡、未切换至其他全身动作并仍处于 Traversal 时，由协调器统一恢复 Idle 状态。
    /// </summary>
    internal bool EndEnvironmentalActionAndRestoreState(int transaction, FullBodyActionType action, bool interrupted)
    {
        if (!IsEnvironmentalAction(action) || !OwnsLadderAction(transaction, action))
        {
            return false;
        }

        EndLadderAction(transaction, action, interrupted);
        RestoreIdleWhenTraversalReleased();
        return true;
    }

    /// <summary>
    /// 窗口翻越到达可释放操作点但离场动画尚未完全淡出时，校验事务归属并归还玩家基础状态。
    /// 若中途已被死亡、受击或 QTE 抢占，则拒绝覆盖当前状态。
    /// </summary>
    internal bool RestoreTraversalGameplayState(int transaction)
    {
        if (transaction <= 0
            || host.IsPlayerDead
            || !hasActiveFullBodyTx
            || fullBodyTx.cancelled
            || fullBodyTx.transactionId != transaction
            || !IsTraversalAction(fullBodyTx.fullBodyActionType))
        {
            return false;
        }

        if (host.CurrentPlayerFullBodyPhase == PlayerFullBodyPhase.Traversal)
        {
            host.CommitCompatibleState(LeonState.Idle);
        }

        return true;
    }

    /// <summary>
    /// 结束正式通行事务（如窗口翻越）并归还玩家基础状态。
    /// 与环境交互共用同一套“仅当属于该事务且未被更高优先级动作接管时才恢复 Idle”规则。
    /// </summary>
    internal bool EndTraversalActionAndRestoreState(int transaction, bool interrupted)
    {
        if (transaction <= 0 || host.IsPlayerDead)
        {
            return false;
        }

        if (hasActiveFullBodyTx)
        {
            if (fullBodyTx.transactionId != transaction || !IsTraversalAction(fullBodyTx.fullBodyActionType))
            {
                return false;
            }

            if (fullBodyTx.cancelled && !interrupted)
            {
                return false;
            }

            if (interrupted)
            {
                CancelTraversal();
            }
            else
            {
                AnimationActionTransaction completed = fullBodyTx;
                completed.completed = true;
                completed.fullBodyPhase = FullBodyTransactionPhase.Completed;
                hasActiveFullBodyTx = false;
                fullBodyTx = default;
                lastCompletedTraversalTxId = transaction;
                host.ReleaseTraversalLandingBasePoseOnDriver();
                host.FinalizeFullBodyActionLayerOnDriver();
                host.EmitTraversalActionCompleted(completed);
                host.EmitTraversalActionExited(completed);
            }

            RestoreIdleWhenTraversalReleased();
            return true;
        }

        bool matchesExitedTraversal = fullBodyTx.transactionId == transaction && IsTraversalAction(fullBodyTx.fullBodyActionType);
        bool matchesCompletedRecord = lastCompletedTraversalTxId == transaction;
        if (!matchesExitedTraversal && !matchesCompletedRecord)
        {
            return false;
        }

        if (matchesExitedTraversal && fullBodyTx.cancelled && !interrupted)
        {
            return false;
        }

        RestoreIdleWhenTraversalReleased();
        return true;
    }

    private void RestoreIdleWhenTraversalReleased()
    {
        if (!host.IsPlayerDead
            && !hasActiveFullBodyTx
            && host.CurrentPlayerFullBodyPhase == PlayerFullBodyPhase.Traversal)
        {
            host.CommitCompatibleState(LeonState.Idle);
        }
    }

    internal void CompleteItemPickup(int transactionId, bool earlyCancel = false)
    {
        if (host.IsPlayerDead
            || !IsItemPickupActive
            || fullBodyTx.transactionId != transactionId
            || !fullBodyTx.entryBound
            || fullBodyTx.completed
            || fullBodyTx.cancelled)
        {
            return;
        }

        fullBodyTx.completed = true;
        fullBodyTx.fullBodyPhase = FullBodyTransactionPhase.Completed;
        AnimationActionTransaction completed = fullBodyTx;
        lastCompletedTraversalTxId = completed.transactionId;
        hasActiveFullBodyTx = false;
        fullBodyTx = default;
        host.EndTraversalLandingOnDriver(earlyCancel);
        host.EmitTraversalActionCompleted(completed);
    }

    internal bool RequestTraversal(FullBodyActionType action)
    {
        if (!host.ValidateDriverContract() || !host.CheckFullBodyRequestAllowed(ActionKind.Traversal))
        {
            return false;
        }

        fullBodyTx = new AnimationActionTransaction
        {
            transactionId = host.AllocateNextTransactionId(),
            fullBodyActionType = action,
            fullBodyPhase = FullBodyTransactionPhase.PlayingTraversal
        };
        hasActiveFullBodyTx = true;
        if (host.BeginFullBodyActionOnDriver(action))
        {
            return true;
        }

        hasActiveFullBodyTx = false;
        fullBodyTx = default;
        return false;
    }

    internal bool RequestAutomaticDrop()
    {
        if (!host.ValidateDriverContract() || host.IsPlayerDead || hasActiveFullBodyTx)
        {
            return false;
        }

        host.InterruptWeaponTransactionForFullBody();
        if (!host.CheckFullBodyRequestAllowed(ActionKind.Traversal))
        {
            return false;
        }

        fullBodyTx = new AnimationActionTransaction
        {
            transactionId = host.AllocateNextTransactionId(),
            fullBodyActionType = FullBodyActionType.WindowDropFall,
            fullBodyPhase = FullBodyTransactionPhase.PlayingTraversal
        };
        hasActiveFullBodyTx = true;
        if (host.BeginFullBodyActionOnDriver(FullBodyActionType.WindowDropFall))
        {
            return true;
        }

        hasActiveFullBodyTx = false;
        fullBodyTx = default;
        return false;
    }

    internal bool AdvanceTraversalAction(FullBodyActionType nextAction, float transitionDuration, float normalizedTime)
    {
        if (host.IsPlayerDead
            || !hasActiveFullBodyTx
            || !IsTraversalAction(nextAction)
            || !IsTraversalAction(fullBodyTx.fullBodyActionType)
            || !fullBodyTx.entryBound
            || fullBodyTx.cancelled)
        {
            return false;
        }

        bool preparesLanding = nextAction == FullBodyActionType.WindowDropLand;
        if (preparesLanding)
        {
            host.PrepareTraversalLandingBasePoseOnDriver();
        }

        FullBodyActionType previousAction = fullBodyTx.fullBodyActionType;
        int previousSequence = fullBodyTx.stateEntrySequence;
        fullBodyTx.outgoingFullBodyActionType = previousAction;
        fullBodyTx.outgoingStateEntrySequence = previousSequence;
        fullBodyTx.fullBodyActionType = nextAction;
        fullBodyTx.stateEntrySequence = 0;
        fullBodyTx.entryBound = false;
        fullBodyTx.completed = false;
        fullBodyTx.fullBodyPhase = FullBodyTransactionPhase.PlayingTraversal;
        if (host.AdvanceFullBodyActionOnDriver(nextAction, transitionDuration, normalizedTime))
        {
            return true;
        }

        fullBodyTx.fullBodyActionType = previousAction;
        fullBodyTx.stateEntrySequence = previousSequence;
        fullBodyTx.entryBound = previousSequence != 0;
        if (preparesLanding)
        {
            host.ReleaseTraversalLandingBasePoseOnDriver();
        }

        return false;
    }

    internal bool CancelTraversal()
    {
        if (!hasActiveFullBodyTx || !IsTraversalAction(fullBodyTx.fullBodyActionType))
        {
            return false;
        }

        // 先将事务标记为已取消并清空活跃占位与驱动层状态，避免事件订阅方同步重入造成无限递归。
        fullBodyTx.cancelled = true;
        fullBodyTx.fullBodyPhase = FullBodyTransactionPhase.Cancelled;
        hasActiveFullBodyTx = false;
        AnimationActionTransaction cancelled = fullBodyTx;
        host.EndFullBodyActionOnDriver();
        host.ReleaseTraversalLandingBasePoseOnDriver();
        host.FinalizeFullBodyActionLayerOnDriver();
        host.EmitFullBodyActionInterrupted(cancelled);
        host.EmitTraversalActionInterrupted(cancelled);
        return true;
    }

    internal int RequestIndependentKnifeTransaction()
    {
        if (!host.ValidateDriverContract() || !host.CheckFullBodyRequestAllowed(ActionKind.Melee))
        {
            return -1;
        }

        fullBodyTx = new AnimationActionTransaction
        {
            transactionId = host.AllocateNextTransactionId(),
            fullBodyActionType = FullBodyActionType.KnifeQuickAttack,
            fullBodyPhase = FullBodyTransactionPhase.PlayingMelee
        };
        hasActiveFullBodyTx = true;
        host.BeginKnifeActionIKOnRig();
        return fullBodyTx.transactionId;
    }

    internal bool AdvanceIndependentKnifeTransaction(int id, KnifeActionConfiguration clip, float blend, float offset)
    {
        return !host.IsPlayerDead
            && hasActiveFullBodyTx
            && !fullBodyTx.cancelled
            && fullBodyTx.transactionId == id
            && IsKnifeAction(fullBodyTx.fullBodyActionType)
            && host.PlayIndependentKnifeClipOnDriver(clip, blend, offset);
    }

    internal void EndIndependentKnifeTransaction(int id, bool releasedThrust)
    {
        if (!hasActiveFullBodyTx || fullBodyTx.transactionId != id || !IsKnifeAction(fullBodyTx.fullBodyActionType))
        {
            return;
        }

        hasActiveFullBodyTx = false;
        fullBodyTx = default;
        host.EndIndependentKnifeClipOnDriver(releasedThrust);
        host.EndKnifeActionIKOnRig();
    }

    internal bool RequestMeleeAction(FullBodyActionType actionType, int qteSessionId, float normalizedStart)
    {
        if (!IsMeleeAction(actionType) || !host.ValidateDriverContract() || !host.CheckFullBodyRequestAllowed(ActionKind.Melee))
        {
            return false;
        }

        fullBodyTx = new AnimationActionTransaction
        {
            transactionId = host.AllocateNextTransactionId(),
            qteSessionId = qteSessionId,
            fullBodyActionType = actionType,
            fullBodyPhase = FullBodyTransactionPhase.PlayingMelee
        };
        hasActiveFullBodyTx = true;
        if (IsKnifeAction(actionType))
        {
            host.BeginKnifeActionIKOnRig();
        }

        if (host.BeginFullBodyActionOnDriver(actionType, normalizedStart))
        {
            return true;
        }

        if (IsKnifeAction(actionType))
        {
            host.EndKnifeActionIKOnRig();
        }

        hasActiveFullBodyTx = false;
        fullBodyTx = default;
        return false;
    }

    internal bool AdvanceMeleeAction(FullBodyActionType nextAction)
    {
        if (host.IsPlayerDead
            || !hasActiveFullBodyTx
            || !IsMeleeAction(nextAction)
            || !IsMeleeAction(fullBodyTx.fullBodyActionType)
            || !fullBodyTx.entryBound
            || !fullBodyTx.completed
            || fullBodyTx.cancelled)
        {
            return false;
        }

        fullBodyTx.outgoingFullBodyActionType = fullBodyTx.fullBodyActionType;
        fullBodyTx.outgoingStateEntrySequence = fullBodyTx.stateEntrySequence;
        fullBodyTx.fullBodyActionType = nextAction;
        fullBodyTx.stateEntrySequence = 0;
        fullBodyTx.entryBound = false;
        fullBodyTx.completed = false;
        fullBodyTx.fullBodyPhase = FullBodyTransactionPhase.PlayingMelee;
        return host.BeginFullBodyActionOnDriver(nextAction);
    }

    internal bool CompleteMeleeAction()
    {
        if (host.IsPlayerDead
            || !hasActiveFullBodyTx
            || !IsMeleeAction(fullBodyTx.fullBodyActionType)
            || !fullBodyTx.entryBound
            || !fullBodyTx.completed
            || fullBodyTx.cancelled)
        {
            return false;
        }

        fullBodyTx.fullBodyPhase = FullBodyTransactionPhase.WaitingForMeleeExit;
        host.EndFullBodyActionOnDriver();
        return true;
    }

    internal bool RequestQTE(int qteSessionId, bool useControllerPose)
    {
        if (qteSessionId <= 0 || !host.ValidateDriverContract() || !host.CheckFullBodyRequestAllowed(ActionKind.PairedActionAction))
        {
            return false;
        }

        if (!TryInterruptMeleeForPriority(out FullBodyActionType outgoingAction, out int outgoingSequence))
        {
            return false;
        }

        host.InterruptWeaponTransactionForFullBody();
        FlushPendingQTEAnimationVariantClear();
        fullBodyTx = new AnimationActionTransaction
        {
            transactionId = host.AllocateNextTransactionId(),
            qteSessionId = qteSessionId,
            fullBodyActionType = FullBodyActionType.QTEEnter,
            fullBodyPhase = FullBodyTransactionPhase.PlayingQTEEnter,
            outgoingFullBodyActionType = outgoingAction,
            outgoingStateEntrySequence = outgoingSequence
        };
        hasActiveFullBodyTx = true;
        if (useControllerPose && !host.BeginFullBodyActionOnDriver(FullBodyActionType.QTEEnter))
        {
            hasActiveFullBodyTx = false;
            fullBodyTx = default;
            return false;
        }

        qteWeaponHiddenSessionId = qteSessionId;
        host.EmitQTEWeaponVisibilityRequested(qteSessionId, false);
        host.EnterQTEIKOnRig();
        return true;
    }

    internal bool ApplyQTEAnimationVariant(QTEAnimationVariant variant)
    {
        Animator ownedAnimator = host.OwnedAnimator;
        if (variant == null || ownedAnimator == null)
        {
            return false;
        }

        qteAnimationOverrideClearPending = false;
        return qteAnimationOverride.Apply(ownedAnimator, variant.playerEnter, variant.playerHold, variant.playerSuccess, variant.playerFailure);
    }

    internal void ClearQTEAnimationVariant()
    {
        // 全身层仍在淡出时恢复原控制器，会把该层当前的刺杀片段
        // 立即替换成默认片段，造成收尾阶段的姿态闪烁。
        // 保持覆盖到图层权重归零，再安全恢复正式控制器。
        qteAnimationOverrideClearPending = true;
        TryClearQTEAnimationVariantAfterFullBodyExit();
    }

    internal void FlushPendingQTEAnimationVariantClear()
    {
        if (!qteAnimationOverrideClearPending)
        {
            return;
        }

        qteAnimationOverrideClearPending = false;
        qteAnimationOverride.Clear();
    }

    internal void TryClearQTEAnimationVariantAfterFullBodyExit()
    {
        if (!qteAnimationOverrideClearPending)
        {
            return;
        }

        if (hasActiveFullBodyTx)
        {
            return;
        }

        if (host.GetFullBodyLayerWeightOnAnimator() > 0.001f)
        {
            return;
        }

        qteAnimationOverrideClearPending = false;
        qteAnimationOverride.Clear();
    }

    internal bool AdvanceQTEPhase(int qteSessionId, FullBodyActionType nextAction)
    {
        if (host.IsPlayerDead || !hasActiveFullBodyTx)
        {
            return false;
        }

        if (fullBodyTx.qteSessionId != qteSessionId || fullBodyTx.cancelled)
        {
            return false;
        }

        if (!fullBodyTx.entryBound || !fullBodyTx.completed)
        {
            return false;
        }

        if (!IsLegalQTETransition(fullBodyTx.fullBodyActionType, nextAction))
        {
            return false;
        }

        fullBodyTx.outgoingFullBodyActionType = fullBodyTx.fullBodyActionType;
        fullBodyTx.outgoingStateEntrySequence = fullBodyTx.stateEntrySequence;
        fullBodyTx.fullBodyActionType = nextAction;
        fullBodyTx.stateEntrySequence = 0;
        fullBodyTx.entryBound = false;
        fullBodyTx.completed = false;
        fullBodyTx.fullBodyPhase = ToQTEPhase(nextAction);
        return host.BeginFullBodyActionOnDriver(nextAction);
    }

    internal bool CompleteQTE(int qteSessionId)
    {
        if (host.IsPlayerDead || !hasActiveFullBodyTx)
        {
            return false;
        }

        if (fullBodyTx.qteSessionId != qteSessionId || fullBodyTx.cancelled)
        {
            return false;
        }

        if (!fullBodyTx.entryBound || !fullBodyTx.completed)
        {
            return false;
        }

        if (fullBodyTx.fullBodyActionType != FullBodyActionType.QTESuccess && fullBodyTx.fullBodyActionType != FullBodyActionType.QTEFail)
        {
            return false;
        }

        fullBodyTx.fullBodyPhase = FullBodyTransactionPhase.WaitingForQTEExit;
        host.EndFullBodyActionOnDriver();
        return true;
    }

    internal bool CancelQTE(int qteSessionId)
    {
        if (!hasActiveFullBodyTx || fullBodyTx.qteSessionId != qteSessionId)
        {
            return false;
        }

        bool wasAlreadyCancelled = fullBodyTx.cancelled;
        fullBodyTx.cancelled = true;
        fullBodyTx.fullBodyPhase = FullBodyTransactionPhase.Cancelled;
        host.EndFullBodyActionOnDriver();
        RestoreQTEWeaponVisual(qteSessionId);
        if (!wasAlreadyCancelled)
        {
            host.EmitQTEActionInterrupted(fullBodyTx);
        }

        if (!fullBodyTx.entryBound)
        {
            hasActiveFullBodyTx = false;
            host.FinalizeFullBodyActionLayerOnDriver();
        }

        return true;
    }

    internal bool TryExitQTESuccessAtRecoveryPoint(int qteSessionId, float minimumNormalizedTime)
    {
        if (host.IsPlayerDead || !hasActiveFullBodyTx)
        {
            return false;
        }

        if (fullBodyTx.qteSessionId != qteSessionId)
        {
            return false;
        }

        if (fullBodyTx.fullBodyActionType != FullBodyActionType.QTESuccess)
        {
            return false;
        }

        if (fullBodyTx.cancelled || fullBodyTx.plannedExit)
        {
            return false;
        }

        if (!fullBodyTx.entryBound)
        {
            return false;
        }

        Animator ownedAnimator = host.OwnedAnimator;
        if (ownedAnimator == null)
        {
            return false;
        }

        AnimatorStateInfo stateInfo = ownedAnimator.GetCurrentAnimatorStateInfo(AnimatorLayerID.FullBodyAction);
        if (stateInfo.shortNameHash != HashQTESuccessState && ownedAnimator.IsInTransition(AnimatorLayerID.FullBodyAction))
        {
            stateInfo = ownedAnimator.GetNextAnimatorStateInfo(AnimatorLayerID.FullBodyAction);
        }

        if (stateInfo.shortNameHash != HashQTESuccessState)
        {
            return false;
        }

        if (stateInfo.normalizedTime < minimumNormalizedTime)
        {
            return false;
        }

        fullBodyTx.plannedExit = true;
        fullBodyTx.fullBodyPhase = FullBodyTransactionPhase.WaitingForQTEExit;
        host.EndFullBodyActionOnDriver();
        return true;
    }

    internal bool ForceFinishQTESuccess(int qteSessionId)
    {
        if (!hasActiveFullBodyTx || fullBodyTx.qteSessionId != qteSessionId)
        {
            return false;
        }

        if (fullBodyTx.fullBodyActionType != FullBodyActionType.QTESuccess)
        {
            return false;
        }

        return ForceFinishQTE(qteSessionId);
    }

    internal bool ForceFinishQTE(int qteSessionId)
    {
        if (qteSessionId <= 0)
        {
            return false;
        }

        if (!hasActiveFullBodyTx)
        {
            RestoreQTEWeaponVisual(qteSessionId);
            return true;
        }

        if (fullBodyTx.qteSessionId != qteSessionId)
        {
            return false;
        }

        if (!IsQTEAction(fullBodyTx.fullBodyActionType))
        {
            return false;
        }

        fullBodyTx.plannedExit = true;
        fullBodyTx.completed = true;
        fullBodyTx.fullBodyPhase = FullBodyTransactionPhase.WaitingForQTEExit;
        host.EndFullBodyActionOnDriver();

        AnimationActionTransaction exitedTx = fullBodyTx;
        exitedTx.fullBodyPhase = FullBodyTransactionPhase.Completed;
        hasActiveFullBodyTx = false;
        fullBodyTx.fullBodyPhase = FullBodyTransactionPhase.Completed;
        host.FinalizeFullBodyActionLayerOnDriver();
        RestoreQTEWeaponVisual(qteSessionId);
        host.EmitQTEActionExited(exitedTx);
        return true;
    }

    internal bool CommitKnifeAssistOrientation(Quaternion orientation)
    {
        if (!hasActiveFullBodyTx || !IsKnifeAction(fullBodyTx.fullBodyActionType))
        {
            return false;
        }

        return host.CommitKnifeAssistOrientationOnMotionDriver(orientation);
    }

    internal void RestoreQTEWeaponVisual(int qteSessionId)
    {
        if (qteSessionId <= 0 || qteWeaponHiddenSessionId != qteSessionId)
        {
            return;
        }

        qteWeaponHiddenSessionId = -1;
        host.EmitQTEWeaponVisibilityRequested(qteSessionId, true);
    }

    internal void ResetOnDisable()
    {
        doorBraceFeedbackActive = false;
        if (hasActiveFullBodyTx)
        {
            fullBodyTx.cancelled = true;
            if (fullBodyTx.qteSessionId > 0)
            {
                RestoreQTEWeaponVisual(fullBodyTx.qteSessionId);
            }
        }

        hasActiveFullBodyTx = false;
        qteAnimationOverrideClearPending = false;
        qteAnimationOverride.Clear();
        deathStateEntrySequence = 0;
        deathAnimationCompletionSent = false;
        lastCompletedTraversalTxId = 0;
        fullBodyTx = default;
    }

    internal void ResetOnDeath()
    {
        deathStateEntrySequence = 0;
        deathAnimationCompletionSent = false;
        lastCompletedTraversalTxId = 0;
        doorBraceFeedbackActive = false;
        if (hasActiveFullBodyTx)
        {
            fullBodyTx.cancelled = true;
            if (fullBodyTx.qteSessionId > 0)
            {
                RestoreQTEWeaponVisual(fullBodyTx.qteSessionId);
                host.EmitQTEActionInterrupted(fullBodyTx);
            }

            if (IsTraversalAction(fullBodyTx.fullBodyActionType))
            {
                host.EmitFullBodyActionInterrupted(fullBodyTx);
                host.EmitTraversalActionInterrupted(fullBodyTx);
            }

            hasActiveFullBodyTx = false;
        }
    }

    private bool TryInterruptMeleeForPriority(out FullBodyActionType outgoingAction, out int outgoingSequence)
    {
        outgoingAction = FullBodyActionType.None;
        outgoingSequence = 0;
        if (!hasActiveFullBodyTx)
        {
            return true;
        }

        if (!IsMeleeAction(fullBodyTx.fullBodyActionType))
        {
            return false;
        }

        outgoingAction = fullBodyTx.fullBodyActionType;
        outgoingSequence = fullBodyTx.stateEntrySequence;
        if (IsKnifeAction(outgoingAction))
        {
            host.EndKnifeActionIKOnRig();
        }

        fullBodyTx.cancelled = true;
        fullBodyTx.fullBodyPhase = FullBodyTransactionPhase.Cancelled;
        host.EmitFullBodyActionInterrupted(fullBodyTx);
        host.EmitMeleeActionInterrupted(fullBodyTx);
        hasActiveFullBodyTx = false;
        return true;
    }
}
