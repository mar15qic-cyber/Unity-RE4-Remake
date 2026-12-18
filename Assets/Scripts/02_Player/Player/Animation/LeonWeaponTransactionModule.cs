using System.Collections.Generic;
using GameArchitecture;
using UnityEngine;

/// <summary>玩家武器动作事务模块向动作协调器读写动画驱动、IK 与事件派发的受控契约。</summary>
internal interface ILeonWeaponTransactionHost
{
    bool IsPlayerDead { get; }
    bool CanPrepareKnifeGuardWithFullBodyFree { get; }
    bool ValidateDriverContract();
    bool CheckWeaponRequestAllowed(ActionKind kind);
    int AllocateNextTransactionId();
    bool IsFromOwnedAnimator(Animator source);
    bool IsGunWeaponType(WeaponType weapon);
    bool IsLongGunWeaponType(WeaponType weapon);
    bool HasNativeW870ReloadOwner(WeaponType sourceWeaponType);
    bool IsW870StageStartOrLoop();
    bool IsNativeMagazineReloadActive();
    void BeginWeaponActionOnDriver(WeaponActionType type);
    void EndWeaponActionOnDriver();
    void ExitInterruptedThrowableSwitchOnDriver();
    void FinalizeWeaponActionLayerOnDriver();
    void EnsureWeaponActionLayerFullWeightOnDriver();
    void TransitionToEquipOnDriver();
    void SetWeaponTypeOnDriver(WeaponType weapon);
    void SetKnifeModeOnDriver(bool enabled);
    void PrepareInjuredWeaponSwitchOnDriver(WeaponType targetWeapon);
    void CommitInjuredWeaponSwitchOnDriver(WeaponType weapon);
    void BeginNativeW870Reload(WeaponType sourceWeaponType);
    void HandleW870ShellInsertMarker(int transactionId);
    void HandleW870StageAdvanceMarker();
    void TickW870StopRequest();
    void CommitThrowableRelease();
    void FinishThrowable();
    WeaponType ReadCurrentWeaponForInterruptOrDefault();
    void BeginReloadIK(WeaponType weapon);
    void BeginWeaponSwitchIK(WeaponType currentWeapon, WeaponType targetWeapon);
    void BeginKnifeHideIK();
    void BeginKnifeEquipIK();
    void BeginEquipIK(WeaponType weapon);
    void CommitWeaponSwitchIK(WeaponType weapon);
    void CompleteWeaponActionIK(WeaponType weapon);
    void InterruptWeaponActionIK(WeaponType weapon);
    void InterruptAndCompleteWeaponIK(WeaponType weapon);
    void UpdateKnifeTransitionIK(WeaponActionType type, float normalizedTime);
    void NotifyEquipVisualRevealIK();
    void NotifyLongGunSupportHandGripIK();
    void EmitReloadCompleted(AnimationActionTransaction tx);
    void EmitHolsterCompleted(AnimationActionTransaction tx);
    void EmitEquipCompleted(AnimationActionTransaction tx);
    void EmitWeaponInterrupted(AnimationActionTransaction tx);
    void EmitWeaponProgress(AnimationActionTransaction tx, float normalizedTime);
    void EmitKnifeTransitionExited(AnimationActionTransaction tx);
    void EmitKnifeTransitionInterrupted(AnimationActionTransaction tx);
    void EmitReloadExited(AnimationActionTransaction tx);
    void EmitVisualMarker(AnimationActionTransaction tx, VisualMarker marker);
}

/// <summary>独占玩家武器动画事务阶段、语义标记接收去重、切枪/换弹推进与中断退出清理。</summary>
internal sealed class LeonWeaponTransactionModule
{
    private readonly ILeonWeaponTransactionHost host;
    private AnimationActionTransaction weaponTx;
    private bool hasActiveWeaponTx;
    private bool waitingForWeaponExit;
    private bool hasPendingWeaponSwitch;
    private WeaponType pendingWeaponType;
    private int visualMarkerTxId = -1;
    private readonly HashSet<VisualMarker> processedMarkers = new HashSet<VisualMarker>();
    private int reloadInterruptTxId = -1;
    private bool reloadFireInterruptLocked;
    private bool reloadFireInterruptUnlocked;
    private bool reloadEmptyFireReady;
    private bool throwableReleaseProcessed;
    private const float ThrowableSwitchStageTimeoutSeconds = 3f;
    private int watchedThrowableSwitchId = -1;
    private WeaponTransactionPhase watchedThrowablePhase;
    private float elapsedThrowableSwitchStage;

    private bool IsThrowableSwitch => weaponTx.isWeaponSwitch
        && (ProjectileBase.IsThrowable(weaponTx.sourceWeaponType) || ProjectileBase.IsThrowable(weaponTx.pendingWeaponType));

    internal void TickThrowableSwitch(float animatorDelta)
    {
        if (!IsThrowableSwitch || (!hasActiveWeaponTx && !hasPendingWeaponSwitch && !waitingForWeaponExit))
        {
            watchedThrowableSwitchId = -1;
            return;
        }

        if (watchedThrowableSwitchId != weaponTx.transactionId || watchedThrowablePhase != weaponTx.phase)
        {
            watchedThrowableSwitchId = weaponTx.transactionId;
            watchedThrowablePhase = weaponTx.phase;
            elapsedThrowableSwitchStage = 0f;
        }

        elapsedThrowableSwitchStage += animatorDelta;
        if (elapsedThrowableSwitchStage >= ThrowableSwitchStageTimeoutSeconds)
        {
            Debug.LogWarning($"[里昂武器] 投掷物切换动画通知超时，结束事务 {weaponTx.transactionId}（{weaponTx.sourceWeaponType} → {weaponTx.pendingWeaponType}，{weaponTx.phase}）。");
            CancelThrowableSwitch();
        }
    }

    private void CancelThrowableSwitch()
    {
        bool notify = !weaponTx.cancelled && hasActiveWeaponTx;
        weaponTx.cancelled = true;
        weaponTx.phase = WeaponTransactionPhase.Cancelled;
        hasActiveWeaponTx = false;
        hasPendingWeaponSwitch = false;
        waitingForWeaponExit = false;
        pendingWeaponType = WeaponType.Pistol;
        watchedThrowableSwitchId = -1;
        host.ExitInterruptedThrowableSwitchOnDriver();
        host.InterruptAndCompleteWeaponIK(host.ReadCurrentWeaponForInterruptOrDefault());
        if (notify)
        {
            host.EmitWeaponInterrupted(weaponTx);
        }
    }

    /// <summary>创建武器动作事务模块实例。</summary>
    internal LeonWeaponTransactionModule(ILeonWeaponTransactionHost host)
    {
        this.host = host;
    }

    internal bool HasActiveWeaponAction
    {
        get { return hasActiveWeaponTx; }
    }

    internal bool HasPendingWeaponSwitch
    {
        get { return hasPendingWeaponSwitch; }
    }

    internal bool WaitingForWeaponExit
    {
        get { return waitingForWeaponExit; }
    }

    internal WeaponType PendingWeaponType
    {
        get { return pendingWeaponType; }
    }

    internal int CurrentTransactionId
    {
        get { return weaponTx.transactionId; }
    }

    internal bool IsCurrentTransactionCancelled
    {
        get { return weaponTx.cancelled; }
    }

    internal WeaponTransactionPhase CurrentPhase
    {
        get { return weaponTx.phase; }
    }

    internal WeaponType CurrentSourceWeaponType
    {
        get { return weaponTx.sourceWeaponType; }
    }

    internal bool IsWeaponSwitchInProgress
    {
        get { return hasActiveWeaponTx && weaponTx.isWeaponSwitch; }
    }

    internal bool IsKnifeEquipWaitingForReveal
    {
        get
        {
            return hasActiveWeaponTx
                && weaponTx.isWeaponSwitch
                && weaponTx.sourceWeaponType == WeaponType.Knife
                && weaponTx.weaponActionType == WeaponActionType.Equip
                && (visualMarkerTxId != weaponTx.transactionId || !processedMarkers.Contains(VisualMarker.EquipVisualReveal));
        }
    }

    internal void ClearEntryBindingForStageAdvance()
    {
        weaponTx.entryBound = false;
    }

    internal bool RequestThrow(WeaponType weapon)
    {
        if (!host.ValidateDriverContract() || !host.CheckWeaponRequestAllowed(ActionKind.Throw))
        {
            return false;
        }

        weaponTx = new AnimationActionTransaction
        {
            transactionId = host.AllocateNextTransactionId(),
            weaponActionType = WeaponActionType.Throw,
            sourceWeaponType = weapon,
            phase = WeaponTransactionPhase.WaitingForEnter
        };
        throwableReleaseProcessed = false;
        hasActiveWeaponTx = true;
        host.BeginWeaponActionOnDriver(WeaponActionType.Throw);
        return true;
    }

    internal void CancelThrow()
    {
        if (hasActiveWeaponTx && weaponTx.weaponActionType == WeaponActionType.Throw && !throwableReleaseProcessed)
        {
            InterruptForFullBody();
        }
    }

    internal bool RequestReload(WeaponType currentWeaponType)
    {
        if (!host.ValidateDriverContract() || !host.CheckWeaponRequestAllowed(ActionKind.Reload))
        {
            return false;
        }

        weaponTx = new AnimationActionTransaction
        {
            transactionId = host.AllocateNextTransactionId(),
            weaponActionType = WeaponActionType.Reload,
            sourceWeaponType = currentWeaponType,
            phase = WeaponTransactionPhase.WaitingForEnter
        };
        hasActiveWeaponTx = true;
        ResetVisualMarkers(weaponTx.transactionId);
        ResetReloadInterruptWindow(weaponTx.transactionId);
        host.BeginWeaponActionOnDriver(WeaponActionType.Reload);
        host.BeginNativeW870Reload(weaponTx.sourceWeaponType);
        host.BeginReloadIK(currentWeaponType);
        return true;
    }

    internal bool CompleteReloadAfterBusinessCommit(int transactionId)
    {
        if (host.IsPlayerDead || !hasActiveWeaponTx || weaponTx.transactionId != transactionId)
        {
            return false;
        }

        if (weaponTx.phase != WeaponTransactionPhase.AwaitingReloadCommit)
        {
            return false;
        }

        host.EndWeaponActionOnDriver();
        weaponTx.phase = WeaponTransactionPhase.WaitingForReloadExit;
        return true;
    }

    internal bool CanInterruptReloadForFire(bool startedEmpty)
    {
        if (host.IsPlayerDead
            || !hasActiveWeaponTx
            || weaponTx.cancelled
            || weaponTx.weaponActionType != WeaponActionType.Reload
            || weaponTx.phase != WeaponTransactionPhase.PlayingReload
            || reloadInterruptTxId != weaponTx.transactionId
            || !host.IsNativeMagazineReloadActive())
        {
            return false;
        }

        if (startedEmpty)
        {
            return reloadEmptyFireReady;
        }

        if (!reloadFireInterruptLocked)
        {
            return true;
        }

        return reloadFireInterruptUnlocked;
    }

    internal bool RequestWeaponSwitch(WeaponType currentWeapon, WeaponType targetWeapon)
    {
        if (!host.ValidateDriverContract() || !host.CheckWeaponRequestAllowed(ActionKind.SwitchWeapon))
        {
            return false;
        }

        bool currentIsGun = host.IsGunWeaponType(currentWeapon);
        bool targetIsGun = host.IsGunWeaponType(targetWeapon);
        if (!currentIsGun && currentWeapon != WeaponType.Knife)
        {
            return false;
        }

        if (!targetIsGun && targetWeapon != WeaponType.Knife)
        {
            return false;
        }

        if (currentWeapon == targetWeapon)
        {
            return false;
        }

        pendingWeaponType = targetWeapon;
        hasPendingWeaponSwitch = true;
        host.PrepareInjuredWeaponSwitchOnDriver(targetWeapon);

        var created = new AnimationActionTransaction();
        created.transactionId = host.AllocateNextTransactionId();
        if (currentWeapon == WeaponType.Knife)
        {
            created.weaponActionType = WeaponActionType.KnifeHide;
        }
        else
        {
            created.weaponActionType = WeaponActionType.Holster;
        }

        created.sourceWeaponType = currentWeapon;
        created.pendingWeaponType = targetWeapon;
        created.isWeaponSwitch = true;
        created.phase = WeaponTransactionPhase.WaitingForEnter;
        weaponTx = created;
        hasActiveWeaponTx = true;
        ResetVisualMarkers(weaponTx.transactionId);
        host.BeginWeaponActionOnDriver(weaponTx.weaponActionType);

        if (currentIsGun)
        {
            host.BeginWeaponSwitchIK(currentWeapon, targetWeapon);
        }
        else
        {
            host.SetKnifeModeOnDriver(false);
            host.BeginKnifeHideIK();
        }

        return true;
    }

    internal bool ContinueKnifeTakeAfterWeaponCommit(int transactionId)
    {
        if (!host.ValidateDriverContract() || host.IsPlayerDead)
        {
            return false;
        }

        if (!hasActiveWeaponTx || weaponTx.transactionId != transactionId)
        {
            return false;
        }

        if (weaponTx.phase != WeaponTransactionPhase.AwaitingWeaponCommit)
        {
            return false;
        }

        if (!hasPendingWeaponSwitch || pendingWeaponType != WeaponType.Knife)
        {
            return false;
        }

        weaponTx.holsterEntrySequence = weaponTx.stateEntrySequence;
        weaponTx.weaponActionType = WeaponActionType.KnifeTake;
        weaponTx.entryBound = false;
        weaponTx.stateEntrySequence = 0;
        weaponTx.completed = false;
        weaponTx.cancelled = false;
        weaponTx.visualCommitDone = true;
        weaponTx.phase = WeaponTransactionPhase.TransitioningHolsterToKnifeTake;
        host.EnsureWeaponActionLayerFullWeightOnDriver();
        host.SetKnifeModeOnDriver(true);
        host.CommitInjuredWeaponSwitchOnDriver(WeaponType.Knife);
        host.BeginKnifeEquipIK();
        host.BeginWeaponActionOnDriver(WeaponActionType.KnifeTake);
        return true;
    }

    internal bool ContinueEquipAfterKnifeHide(int transactionId)
    {
        if (!host.ValidateDriverContract() || host.IsPlayerDead)
        {
            return false;
        }

        if (!hasActiveWeaponTx || weaponTx.transactionId != transactionId)
        {
            return false;
        }

        if (weaponTx.phase != WeaponTransactionPhase.AwaitingKnifeHideCommit)
        {
            return false;
        }

        if (!hasPendingWeaponSwitch || !host.IsGunWeaponType(pendingWeaponType))
        {
            return false;
        }

        weaponTx.weaponActionType = WeaponActionType.Equip;
        weaponTx.entryBound = false;
        weaponTx.stateEntrySequence = 0;
        weaponTx.completed = false;
        weaponTx.cancelled = false;
        weaponTx.visualCommitDone = true;
        weaponTx.phase = WeaponTransactionPhase.TransitioningKnifeHideToEquip;
        host.EnsureWeaponActionLayerFullWeightOnDriver();
        host.SetWeaponTypeOnDriver(pendingWeaponType);
        host.CommitInjuredWeaponSwitchOnDriver(pendingWeaponType);
        host.CommitWeaponSwitchIK(pendingWeaponType);
        host.TransitionToEquipOnDriver();
        return true;
    }

    internal bool ContinueEquipAfterWeaponCommit(int transactionId)
    {
        if (!host.ValidateDriverContract() || host.IsPlayerDead)
        {
            return false;
        }

        if (!hasActiveWeaponTx || weaponTx.transactionId != transactionId)
        {
            return false;
        }

        if (weaponTx.phase != WeaponTransactionPhase.AwaitingWeaponCommit)
        {
            return false;
        }

        if (!hasPendingWeaponSwitch || !host.IsGunWeaponType(pendingWeaponType))
        {
            return false;
        }

        weaponTx.holsterEntrySequence = weaponTx.stateEntrySequence;
        weaponTx.weaponActionType = WeaponActionType.Equip;
        weaponTx.entryBound = false;
        weaponTx.stateEntrySequence = 0;
        weaponTx.completed = false;
        weaponTx.cancelled = false;
        weaponTx.phase = WeaponTransactionPhase.TransitioningHolsterToEquip;
        weaponTx.visualCommitDone = true;
        host.EnsureWeaponActionLayerFullWeightOnDriver();
        host.SetWeaponTypeOnDriver(pendingWeaponType);
        host.CommitInjuredWeaponSwitchOnDriver(pendingWeaponType);
        host.CommitWeaponSwitchIK(pendingWeaponType);
        host.TransitionToEquipOnDriver();
        return true;
    }

    internal bool CanPrepareKnifeGuard(bool isCoordinatorReady)
    {
        if (!isCoordinatorReady || host.IsPlayerDead || hasPendingWeaponSwitch || !host.CanPrepareKnifeGuardWithFullBodyFree)
        {
            return false;
        }

        if (hasActiveWeaponTx)
        {
            return weaponTx.weaponActionType == WeaponActionType.Reload;
        }

        return !waitingForWeaponExit;
    }

    internal bool InterruptReloadForFullBodyAction()
    {
        if (host.IsPlayerDead || hasPendingWeaponSwitch || (hasActiveWeaponTx && weaponTx.weaponActionType != WeaponActionType.Reload))
        {
            return false;
        }

        if (hasActiveWeaponTx)
        {
            AnimationActionTransaction cancelledTx = weaponTx;
            cancelledTx.cancelled = true;
            cancelledTx.phase = WeaponTransactionPhase.Cancelled;
            hasActiveWeaponTx = false;
            waitingForWeaponExit = false;
            weaponTx = default;
            ResetReloadInterruptWindow(-1);
            host.EmitWeaponInterrupted(cancelledTx);
            host.EndWeaponActionOnDriver();
            host.FinalizeWeaponActionLayerOnDriver();
            host.InterruptWeaponActionIK(cancelledTx.sourceWeaponType);
        }

        return !waitingForWeaponExit;
    }

    internal void AbortTransaction(WeaponType restoredWeapon, bool isCoordinatorReady)
    {
        if (!isCoordinatorReady || host.IsPlayerDead)
        {
            return;
        }

        if (!hasActiveWeaponTx && !hasPendingWeaponSwitch && !waitingForWeaponExit)
        {
            return;
        }

        if (hasActiveWeaponTx)
        {
            weaponTx.cancelled = true;
            weaponTx.phase = WeaponTransactionPhase.Cancelled;
            host.EmitWeaponInterrupted(weaponTx);
        }

        hasActiveWeaponTx = false;
        hasPendingWeaponSwitch = false;
        waitingForWeaponExit = false;
        pendingWeaponType = WeaponType.Pistol;
        ResetReloadInterruptWindow(-1);
        host.EndWeaponActionOnDriver();
        host.FinalizeWeaponActionLayerOnDriver();
        host.InterruptAndCompleteWeaponIK(restoredWeapon);
    }

    internal void InterruptForFullBody()
    {
        if (!hasActiveWeaponTx)
        {
            return;
        }

        WeaponType interruptWeapon = host.ReadCurrentWeaponForInterruptOrDefault();
        if (weaponTx.isWeaponSwitch && weaponTx.visualCommitDone)
        {
            interruptWeapon = weaponTx.pendingWeaponType;
        }

        weaponTx.cancelled = true;
        weaponTx.phase = WeaponTransactionPhase.Cancelled;
        hasActiveWeaponTx = false;
        hasPendingWeaponSwitch = false;
        ResetReloadInterruptWindow(-1);
        host.EmitWeaponInterrupted(weaponTx);
        host.EndWeaponActionOnDriver();

        if (weaponTx.entryBound)
        {
            waitingForWeaponExit = true;
        }
        else
        {
            waitingForWeaponExit = false;
            host.FinalizeWeaponActionLayerOnDriver();
        }

        host.InterruptWeaponActionIK(interruptWeapon);
    }

    internal void HandleEntered(Animator src, WeaponActionType type, int seq)
    {
        if (!host.IsFromOwnedAnimator(src) || host.IsPlayerDead || !hasActiveWeaponTx)
        {
            return;
        }

        if (weaponTx.phase == WeaponTransactionPhase.TransitioningHolsterToEquip && type == WeaponActionType.Equip)
        {
            weaponTx.stateEntrySequence = seq;
            weaponTx.entryBound = true;
            weaponTx.phase = WeaponTransactionPhase.PlayingEquip;
            host.BeginEquipIK(weaponTx.pendingWeaponType);
            return;
        }

        if (weaponTx.phase == WeaponTransactionPhase.TransitioningHolsterToKnifeTake && type == WeaponActionType.KnifeTake)
        {
            weaponTx.stateEntrySequence = seq;
            weaponTx.entryBound = true;
            weaponTx.phase = WeaponTransactionPhase.PlayingKnifeTransition;
            return;
        }

        if (weaponTx.phase == WeaponTransactionPhase.TransitioningKnifeHideToEquip && type == WeaponActionType.Equip)
        {
            weaponTx.stateEntrySequence = seq;
            weaponTx.entryBound = true;
            weaponTx.phase = WeaponTransactionPhase.PlayingEquip;
            host.BeginEquipIK(weaponTx.pendingWeaponType);
            return;
        }

        if (weaponTx.entryBound || weaponTx.weaponActionType != type)
        {
            return;
        }

        weaponTx.stateEntrySequence = seq;
        weaponTx.entryBound = true;
        switch (type)
        {
            case WeaponActionType.Throw:
                weaponTx.phase = WeaponTransactionPhase.PlayingThrow;
                break;
            case WeaponActionType.Reload:
                weaponTx.phase = WeaponTransactionPhase.PlayingReload;
                ResetReloadInterruptWindow(weaponTx.transactionId);
                break;
            case WeaponActionType.Holster:
                weaponTx.phase = WeaponTransactionPhase.PlayingHolster;
                break;
            case WeaponActionType.Equip:
                weaponTx.phase = WeaponTransactionPhase.PlayingEquip;
                break;
            case WeaponActionType.KnifeTake:
            case WeaponActionType.KnifeHide:
                weaponTx.phase = WeaponTransactionPhase.PlayingKnifeTransition;
                break;
        }
    }

    internal void HandleProgress(Animator src, WeaponActionType type, int seq, float normalizedTime, bool usesConfiguredMarkers)
    {
        if (!host.IsFromOwnedAnimator(src) || host.IsPlayerDead || !hasActiveWeaponTx)
        {
            return;
        }

        if (!weaponTx.entryBound || weaponTx.stateEntrySequence != seq)
        {
            return;
        }

        if (weaponTx.weaponActionType != type || weaponTx.cancelled)
        {
            return;
        }

        host.UpdateKnifeTransitionIK(type, normalizedTime);
        host.EmitWeaponProgress(weaponTx, normalizedTime);

        if (type == WeaponActionType.Reload
            && weaponTx.phase == WeaponTransactionPhase.PlayingReload
            && host.HasNativeW870ReloadOwner(weaponTx.sourceWeaponType))
        {
            host.TickW870StopRequest();
        }

        if (usesConfiguredMarkers)
        {
            return;
        }

        // 未配置 SMB 语义标记的旧测试控制器通用回退阈值
        if (type == WeaponActionType.Reload && weaponTx.phase == WeaponTransactionPhase.PlayingReload)
        {
            if (normalizedTime >= 0.28f)
            {
                NotifyVisualMarker(src, VisualMarker.MagazineDetached);
            }

            if (normalizedTime >= 0.60f)
            {
                NotifyVisualMarker(src, VisualMarker.MagazineAttached);
            }

            if (normalizedTime >= 0.82f)
            {
                NotifyVisualMarker(src, VisualMarker.ReloadMechanism);
            }

            return;
        }

        if (type != WeaponActionType.Equip || weaponTx.phase != WeaponTransactionPhase.PlayingEquip)
        {
            return;
        }

        if (host.IsLongGunWeaponType(weaponTx.pendingWeaponType) && normalizedTime >= 0.08f && !processedMarkers.Contains(VisualMarker.RifleBackHideBeforeReveal))
        {
            NotifyVisualMarker(src, VisualMarker.RifleBackHideBeforeReveal);
        }

        if (normalizedTime >= 0.20f && !processedMarkers.Contains(VisualMarker.EquipVisualReveal))
        {
            NotifyVisualMarker(src, VisualMarker.EquipVisualReveal);
        }

        if (host.IsLongGunWeaponType(weaponTx.pendingWeaponType) && normalizedTime >= 0.62f && !processedMarkers.Contains(VisualMarker.LongGunSupportHandGrip))
        {
            NotifyVisualMarker(src, VisualMarker.LongGunSupportHandGrip);
        }

        if (normalizedTime >= 0.82f)
        {
            NotifyVisualMarker(src, VisualMarker.EquipSettled);
        }
    }

    internal void HandleMarker(
        Animator src,
        WeaponActionType type,
        int seq,
        WeaponActionTimelineMarkerKind markerKind,
        WeaponActionMarkerFilter filter)
    {
        if (!host.IsFromOwnedAnimator(src) || host.IsPlayerDead || !hasActiveWeaponTx)
        {
            return;
        }

        if (!weaponTx.entryBound || weaponTx.stateEntrySequence != seq)
        {
            return;
        }

        if (weaponTx.weaponActionType != type || weaponTx.cancelled)
        {
            return;
        }

        WeaponType targetWeapon = ResolveMarkerTargetWeapon(type);
        if (!MatchesMarkerFilter(filter, targetWeapon))
        {
            return;
        }

        if (markerKind == WeaponActionTimelineMarkerKind.ThrowableRelease)
        {
            if (type == WeaponActionType.Throw && weaponTx.phase == WeaponTransactionPhase.PlayingThrow && !throwableReleaseProcessed)
            {
                throwableReleaseProcessed = true;
                host.CommitThrowableRelease();
            }

            return;
        }

        if (markerKind == WeaponActionTimelineMarkerKind.ShellInsert)
        {
            if (type == WeaponActionType.Reload
                && weaponTx.phase == WeaponTransactionPhase.PlayingReload
                && host.HasNativeW870ReloadOwner(weaponTx.sourceWeaponType))
            {
                host.HandleW870ShellInsertMarker(weaponTx.transactionId);
            }

            return;
        }

        if (markerKind == WeaponActionTimelineMarkerKind.StageAdvance)
        {
            if (type == WeaponActionType.Reload
                && weaponTx.phase == WeaponTransactionPhase.PlayingReload
                && host.HasNativeW870ReloadOwner(weaponTx.sourceWeaponType))
            {
                host.HandleW870StageAdvanceMarker();
            }

            return;
        }

        if (markerKind == WeaponActionTimelineMarkerKind.ReloadFireInterruptLock
            || markerKind == WeaponActionTimelineMarkerKind.ReloadFireInterruptUnlock
            || markerKind == WeaponActionTimelineMarkerKind.ReloadEmptyFireReady)
        {
            if (type == WeaponActionType.Reload && weaponTx.phase == WeaponTransactionPhase.PlayingReload)
            {
                ApplyReloadInterruptMarker(markerKind);
            }

            return;
        }

        if (!IsPhaseValidForVisualMarker(type))
        {
            return;
        }

        if (!TryMapVisualMarker(markerKind, out VisualMarker visualMarker))
        {
            return;
        }

        if ((visualMarker == VisualMarker.RifleBackHideBeforeReveal || visualMarker == VisualMarker.LongGunSupportHandGrip)
            && !host.IsLongGunWeaponType(targetWeapon))
        {
            return;
        }

        if (!processedMarkers.Contains(visualMarker))
        {
            NotifyVisualMarker(src, visualMarker);
        }
    }

    internal void HandleCompleted(Animator src, WeaponActionType type, int seq)
    {
        if (!host.IsFromOwnedAnimator(src) || host.IsPlayerDead || !hasActiveWeaponTx)
        {
            return;
        }

        if (!weaponTx.entryBound || weaponTx.stateEntrySequence != seq)
        {
            return;
        }

        if (weaponTx.weaponActionType != type || weaponTx.completed || weaponTx.cancelled)
        {
            return;
        }

        if (type == WeaponActionType.Reload
            && host.HasNativeW870ReloadOwner(weaponTx.sourceWeaponType)
            && host.IsW870StageStartOrLoop())
        {
            return;
        }

        weaponTx.completed = true;
        switch (type)
        {
            case WeaponActionType.Throw:
                weaponTx.phase = WeaponTransactionPhase.WaitingForThrowExit;
                host.EndWeaponActionOnDriver();
                break;
            case WeaponActionType.Reload:
                weaponTx.phase = WeaponTransactionPhase.AwaitingReloadCommit;
                host.EmitReloadCompleted(weaponTx);
                break;
            case WeaponActionType.Holster:
                NotifyVisualMarker(src, VisualMarker.HolsterVisualCommit);
                weaponTx.phase = WeaponTransactionPhase.AwaitingWeaponCommit;
                host.EmitHolsterCompleted(weaponTx);
                break;
            case WeaponActionType.Equip:
                host.EndWeaponActionOnDriver();
                weaponTx.phase = WeaponTransactionPhase.WaitingForEquipExit;
                break;
            case WeaponActionType.KnifeTake:
            case WeaponActionType.KnifeHide:
                host.EndWeaponActionOnDriver();
                weaponTx.phase = WeaponTransactionPhase.WaitingForKnifeTransitionExit;
                break;
        }
    }

    internal void HandleInterrupted(Animator src, WeaponActionType type, int seq)
    {
        if (!host.IsFromOwnedAnimator(src) || host.IsPlayerDead || !hasActiveWeaponTx)
        {
            return;
        }

        if (!weaponTx.entryBound || weaponTx.stateEntrySequence != seq)
        {
            return;
        }

        if (weaponTx.weaponActionType != type || weaponTx.cancelled)
        {
            return;
        }

        if (IsThrowableSwitch)
        {
            CancelThrowableSwitch();
            return;
        }

        weaponTx.cancelled = true;
        weaponTx.phase = WeaponTransactionPhase.Cancelled;
        hasActiveWeaponTx = false;
        host.EmitWeaponInterrupted(weaponTx);
        if (type == WeaponActionType.Throw)
        {
            host.EndWeaponActionOnDriver();
        }
        if (type == WeaponActionType.KnifeTake || type == WeaponActionType.KnifeHide)
        {
            host.EmitKnifeTransitionInterrupted(weaponTx);
        }
    }

    internal void HandleExited(Animator src, WeaponActionType type, int seq, bool wasCompleted)
    {
        if (!host.IsFromOwnedAnimator(src) || host.IsPlayerDead)
        {
            return;
        }

        if (type == WeaponActionType.Holster && weaponTx.phase == WeaponTransactionPhase.TransitioningHolsterToEquip)
        {
            if (weaponTx.holsterEntrySequence != seq)
            {
                return;
            }

            waitingForWeaponExit = false;
            return;
        }

        if (type == WeaponActionType.Holster && weaponTx.phase == WeaponTransactionPhase.TransitioningHolsterToKnifeTake)
        {
            if (weaponTx.holsterEntrySequence != seq)
            {
                return;
            }

            waitingForWeaponExit = false;
            return;
        }

        if (type == WeaponActionType.Holster && weaponTx.phase == WeaponTransactionPhase.WaitingForHolsterExit)
        {
            if (!weaponTx.entryBound || weaponTx.stateEntrySequence != seq)
            {
                return;
            }

            waitingForWeaponExit = false;
            if (hasPendingWeaponSwitch && host.IsGunWeaponType(weaponTx.pendingWeaponType))
            {
                bool visualCommitted = weaponTx.visualCommitDone;
                weaponTx.weaponActionType = WeaponActionType.Equip;
                weaponTx.entryBound = false;
                weaponTx.stateEntrySequence = 0;
                weaponTx.completed = false;
                weaponTx.cancelled = false;
                weaponTx.visualCommitDone = visualCommitted;
                weaponTx.phase = WeaponTransactionPhase.WaitingForEnter;
            }
            else
            {
                hasActiveWeaponTx = false;
            }

            return;
        }

        if (!weaponTx.entryBound || weaponTx.stateEntrySequence != seq)
        {
            return;
        }

        if (weaponTx.weaponActionType != type)
        {
            return;
        }

        switch (weaponTx.phase)
        {
            case WeaponTransactionPhase.WaitingForThrowExit:
                hasActiveWeaponTx = false;
                weaponTx.phase = WeaponTransactionPhase.Completed;
                host.FinalizeWeaponActionLayerOnDriver();
                host.FinishThrowable();
                break;
            case WeaponTransactionPhase.WaitingForReloadExit:
                hasActiveWeaponTx = false;
                weaponTx.phase = WeaponTransactionPhase.Completed;
                ResetReloadInterruptWindow(-1);
                host.FinalizeWeaponActionLayerOnDriver();
                host.CompleteWeaponActionIK(GetCurrentWeaponForIK());
                host.EmitReloadExited(weaponTx);
                break;
            case WeaponTransactionPhase.WaitingForEquipExit:
                hasActiveWeaponTx = false;
                hasPendingWeaponSwitch = false;
                weaponTx.phase = WeaponTransactionPhase.Completed;
                host.FinalizeWeaponActionLayerOnDriver();
                host.CompleteWeaponActionIK(GetCurrentWeaponForIK());
                host.EmitEquipCompleted(weaponTx);
                break;
            case WeaponTransactionPhase.WaitingForKnifeTransitionExit:
                if (weaponTx.isWeaponSwitch && weaponTx.weaponActionType == WeaponActionType.KnifeHide)
                {
                    weaponTx.phase = WeaponTransactionPhase.AwaitingKnifeHideCommit;
                    host.EmitKnifeTransitionExited(weaponTx);
                    break;
                }

                hasActiveWeaponTx = false;
                hasPendingWeaponSwitch = false;
                weaponTx.phase = WeaponTransactionPhase.Completed;
                host.FinalizeWeaponActionLayerOnDriver();
                host.EmitKnifeTransitionExited(weaponTx);
                break;
            case WeaponTransactionPhase.Cancelled:
                hasActiveWeaponTx = false;
                waitingForWeaponExit = false;
                hasPendingWeaponSwitch = false;
                host.FinalizeWeaponActionLayerOnDriver();
                if (type == WeaponActionType.KnifeTake || type == WeaponActionType.KnifeHide)
                {
                    host.EmitKnifeTransitionInterrupted(weaponTx);
                }

                break;
            default:
                hasActiveWeaponTx = false;
                waitingForWeaponExit = false;
                host.FinalizeWeaponActionLayerOnDriver();
                break;
        }
    }

    internal void NotifyVisualMarker(Animator source, VisualMarker marker)
    {
        if (!host.IsFromOwnedAnimator(source) || host.IsPlayerDead)
        {
            return;
        }

        if (!hasActiveWeaponTx || !weaponTx.entryBound || weaponTx.cancelled)
        {
            return;
        }

        if (visualMarkerTxId != weaponTx.transactionId)
        {
            visualMarkerTxId = weaponTx.transactionId;
            processedMarkers.Clear();
        }

        if (processedMarkers.Contains(marker))
        {
            return;
        }

        if (!ValidateVisualMarker(marker, weaponTx.weaponActionType, weaponTx.phase))
        {
            return;
        }

        processedMarkers.Add(marker);
        if (marker == VisualMarker.EquipVisualReveal)
        {
            host.NotifyEquipVisualRevealIK();
        }
        else if (marker == VisualMarker.LongGunSupportHandGrip)
        {
            host.NotifyLongGunSupportHandGripIK();
        }

        host.EmitVisualMarker(weaponTx, marker);
    }

    internal void ResetOnDisable()
    {
        if (hasActiveWeaponTx)
        {
            weaponTx.cancelled = true;
            weaponTx.phase = WeaponTransactionPhase.Cancelled;
            host.EmitWeaponInterrupted(weaponTx);
        }

        hasActiveWeaponTx = false;
        waitingForWeaponExit = false;
        hasPendingWeaponSwitch = false;
        weaponTx = default;
        processedMarkers.Clear();
        visualMarkerTxId = -1;
        ResetReloadInterruptWindow(-1);
    }

    internal void ResetOnDeath()
    {
        if (hasActiveWeaponTx)
        {
            weaponTx.cancelled = true;
            weaponTx.phase = WeaponTransactionPhase.Cancelled;
            hasActiveWeaponTx = false;
            host.EmitWeaponInterrupted(weaponTx);
        }

        hasPendingWeaponSwitch = false;
        waitingForWeaponExit = false;
        ResetReloadInterruptWindow(-1);
    }

    internal WeaponType GetCurrentWeaponForIK()
    {
        if (weaponTx.visualCommitDone && weaponTx.isWeaponSwitch)
        {
            return weaponTx.pendingWeaponType;
        }

        return weaponTx.sourceWeaponType;
    }

    private void ResetVisualMarkers(int txId)
    {
        if (visualMarkerTxId != txId)
        {
            visualMarkerTxId = txId;
            processedMarkers.Clear();
        }
    }

    private void ResetReloadInterruptWindow(int txId)
    {
        reloadInterruptTxId = txId;
        reloadFireInterruptLocked = false;
        reloadFireInterruptUnlocked = false;
        reloadEmptyFireReady = false;
    }

    private void ApplyReloadInterruptMarker(WeaponActionTimelineMarkerKind markerKind)
    {
        if (reloadInterruptTxId != weaponTx.transactionId)
        {
            ResetReloadInterruptWindow(weaponTx.transactionId);
        }

        if (markerKind == WeaponActionTimelineMarkerKind.ReloadFireInterruptLock)
        {
            reloadFireInterruptLocked = true;
        }
        else if (markerKind == WeaponActionTimelineMarkerKind.ReloadFireInterruptUnlock)
        {
            reloadFireInterruptUnlocked = true;
        }
        else if (markerKind == WeaponActionTimelineMarkerKind.ReloadEmptyFireReady)
        {
            reloadEmptyFireReady = true;
        }
    }

    private WeaponType ResolveMarkerTargetWeapon(WeaponActionType type)
    {
        if (type == WeaponActionType.Equip)
        {
            return weaponTx.pendingWeaponType;
        }

        return weaponTx.sourceWeaponType;
    }

    private bool IsPhaseValidForVisualMarker(WeaponActionType type)
    {
        if (type == WeaponActionType.Reload)
        {
            return weaponTx.phase == WeaponTransactionPhase.PlayingReload;
        }

        if (type == WeaponActionType.Holster)
        {
            return weaponTx.phase == WeaponTransactionPhase.PlayingHolster;
        }

        if (type == WeaponActionType.Equip)
        {
            return weaponTx.phase == WeaponTransactionPhase.PlayingEquip;
        }

        return true;
    }

    private bool MatchesMarkerFilter(WeaponActionMarkerFilter filter, WeaponType weapon)
    {
        switch (filter)
        {
            case WeaponActionMarkerFilter.Pistol:
                return weapon == WeaponType.Pistol;
            case WeaponActionMarkerFilter.Rifle:
                return weapon == WeaponType.Rifle;
            case WeaponActionMarkerFilter.Shotgun:
                return weapon == WeaponType.Shotgun;
            case WeaponActionMarkerFilter.Knife:
                return weapon == WeaponType.Knife;
            case WeaponActionMarkerFilter.LongGunOnly:
                return host.IsLongGunWeaponType(weapon);
            case WeaponActionMarkerFilter.NonRifle:
                return weapon != WeaponType.Rifle;
            default:
                return true;
        }
    }

    private static bool TryMapVisualMarker(WeaponActionTimelineMarkerKind kind, out VisualMarker marker)
    {
        switch (kind)
        {
            case WeaponActionTimelineMarkerKind.HolsterVisualCommit:
                marker = VisualMarker.HolsterVisualCommit;
                return true;
            case WeaponActionTimelineMarkerKind.EquipVisualReveal:
                marker = VisualMarker.EquipVisualReveal;
                return true;
            case WeaponActionTimelineMarkerKind.RifleBackHideBeforeReveal:
                marker = VisualMarker.RifleBackHideBeforeReveal;
                return true;
            case WeaponActionTimelineMarkerKind.LongGunSupportHandGrip:
                marker = VisualMarker.LongGunSupportHandGrip;
                return true;
            case WeaponActionTimelineMarkerKind.MagazineDetached:
                marker = VisualMarker.MagazineDetached;
                return true;
            case WeaponActionTimelineMarkerKind.MagazineAttached:
                marker = VisualMarker.MagazineAttached;
                return true;
            case WeaponActionTimelineMarkerKind.ReloadMechanism:
                marker = VisualMarker.ReloadMechanism;
                return true;
            case WeaponActionTimelineMarkerKind.EquipSettled:
                marker = VisualMarker.EquipSettled;
                return true;
            default:
                marker = default;
                return false;
        }
    }

    private bool ValidateVisualMarker(VisualMarker marker, WeaponActionType action, WeaponTransactionPhase phase)
    {
        switch (marker)
        {
            case VisualMarker.HolsterVisualCommit:
                return action == WeaponActionType.Holster && (phase == WeaponTransactionPhase.PlayingHolster || phase == WeaponTransactionPhase.AwaitingWeaponCommit);
            case VisualMarker.RifleBackHideBeforeReveal:
                return action == WeaponActionType.Equip && host.IsLongGunWeaponType(weaponTx.pendingWeaponType) && phase == WeaponTransactionPhase.PlayingEquip;
            case VisualMarker.EquipVisualReveal:
            case VisualMarker.EquipSettled:
                return action == WeaponActionType.Equip && phase == WeaponTransactionPhase.PlayingEquip;
            case VisualMarker.LongGunSupportHandGrip:
                return action == WeaponActionType.Equip && host.IsLongGunWeaponType(weaponTx.pendingWeaponType) && phase == WeaponTransactionPhase.PlayingEquip;
            case VisualMarker.MagazineDetached:
            case VisualMarker.MagazineAttached:
            case VisualMarker.ReloadMechanism:
                return action == WeaponActionType.Reload && (phase == WeaponTransactionPhase.PlayingReload || phase == WeaponTransactionPhase.AwaitingReloadCommit);
            case VisualMarker.LeftHandReleased:
            case VisualMarker.LeftHandGripped:
                return (action == WeaponActionType.Reload && phase == WeaponTransactionPhase.PlayingReload)
                    || (action == WeaponActionType.Holster && phase == WeaponTransactionPhase.PlayingHolster)
                    || (action == WeaponActionType.Equip && phase == WeaponTransactionPhase.PlayingEquip);
            default:
                return false;
        }
    }
}
