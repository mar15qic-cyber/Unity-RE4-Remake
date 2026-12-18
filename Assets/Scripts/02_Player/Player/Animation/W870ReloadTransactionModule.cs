using System;
using UnityEngine;

/// <summary>
/// W870 与春田的逐发装填事务模块：响应状态机派发的插弹与阶段推进标记，
/// 并处理开火即时停装请求，不直接硬编码动画帧号。
/// </summary>
internal sealed class W870ReloadTransactionModule
{
    private LeonWeaponHandler reloadHandler;
    private WeaponType activeWeaponType = WeaponType.Shotgun;
    private bool reloadFromEmpty;
    private bool stopRequested;

    /// <summary>
    /// 判断当前武器动作事务是否归属于原生逐发装填（W870、镇暴枪或春田 M1903 步枪）。
    /// </summary>
    internal bool OwnsReload(WeaponType sourceWeaponType, LeonAnimatorDriver driver)
    {
        bool isShellByShellWeapon = sourceWeaponType is WeaponType.Shotgun or WeaponType.RiotGun or WeaponType.SpringfieldM1903;
        return isShellByShellWeapon
            && driver != null
            && driver.NativeW870ReloadActive;
    }

    /// <summary>
    /// 在发起换弹事务时记录当前武器是否为空仓起手。
    /// </summary>
    internal void Begin(Component owner, LeonAnimatorDriver driver, WeaponType sourceWeaponType)
    {
        if (!OwnsReload(sourceWeaponType, driver))
        {
            return;
        }

        activeWeaponType = sourceWeaponType;
        reloadFromEmpty = false;
        stopRequested = false;
        if (owner != null && owner.TryGetComponent(out reloadHandler))
        {
            WeaponBase weapon = reloadHandler.GetCurrentWeapon();
            reloadFromEmpty = weapon != null && weapon.currentAmmo == 0;
        }
        else
        {
            reloadHandler = null;
        }
    }

    /// <summary>
    /// 记录玩家开火或打断装填请求（弹仓已有至少一发子弹时生效）。
    /// </summary>
    internal void RequestStop(
        bool hasActiveWeaponTx,
        bool cancelled,
        WeaponType sourceWeaponType,
        LeonAnimatorDriver driver)
    {
        if (hasActiveWeaponTx && OwnsReload(sourceWeaponType, driver) && !cancelled)
        {
            stopRequested = true;
        }
    }

    /// <summary>
    /// 每帧检查是否需要因开火打断或武器失效而立即结束装填进入收尾阶段。
    /// </summary>
    internal bool TickStopRequest(LeonAnimatorDriver driver, Action<W870ReloadStage> advanceStage)
    {
        if (driver == null)
        {
            return false;
        }

        W870ReloadStage stage = driver.W870Stage;
        if (stage != W870ReloadStage.Start && stage != W870ReloadStage.Loop)
        {
            return false;
        }

        if (reloadHandler == null)
        {
            Finish(advanceStage);
            return true;
        }

        WeaponBase weapon = reloadHandler.GetCurrentWeapon();
        if (weapon == null || (stopRequested && weapon.currentAmmo > 0))
        {
            Finish(advanceStage);
            return true;
        }

        return false;
    }

    /// <summary>
    /// 响应状态机派发的单发插弹语义标记。
    /// </summary>
    internal void HandleShellInsertMarker(
        LeonAnimatorDriver driver,
        int transactionId,
        Action<W870ReloadStage> advanceStage)
    {
        if (driver == null)
        {
            return;
        }

        W870ReloadStage stage = driver.W870Stage;
        if (stage != W870ReloadStage.Start && stage != W870ReloadStage.Loop)
        {
            return;
        }

        if (TickStopRequest(driver, advanceStage))
        {
            return;
        }

        bool loaded = reloadHandler.LoadOneRoundFromReserve(activeWeaponType, transactionId);
        if (stage == W870ReloadStage.Loop && (!loaded || !reloadHandler.CanLoadOneRoundFromReserve(activeWeaponType)))
        {
            Finish(advanceStage);
        }
    }

    /// <summary>
    /// 响应状态机派发的阶段推进语义标记（Start 结束时决定切入 Loop 或 Finish）。
    /// </summary>
    internal void HandleStageAdvanceMarker(
        LeonAnimatorDriver driver,
        Action<W870ReloadStage> advanceStage)
    {
        if (driver == null || driver.W870Stage != W870ReloadStage.Start)
        {
            return;
        }

        if (TickStopRequest(driver, advanceStage))
        {
            return;
        }

        if (reloadHandler != null && reloadHandler.CanLoadOneRoundFromReserve(activeWeaponType))
        {
            if (advanceStage != null)
            {
                advanceStage.Invoke(W870ReloadStage.Loop);
            }
        }
        else
        {
            Finish(advanceStage);
        }
    }

    private void Finish(Action<W870ReloadStage> advanceStage)
    {
        W870ReloadStage finishStage = W870ReloadStage.Finish;
        if (reloadFromEmpty && activeWeaponType == WeaponType.Shotgun)
        {
            finishStage = W870ReloadStage.EmptyFinish;
        }

        if (advanceStage != null)
        {
            advanceStage.Invoke(finishStage);
        }
    }
}
