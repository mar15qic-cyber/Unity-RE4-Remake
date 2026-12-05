using System;

/// <summary>
/// 准心数据源接口 — 由 WeaponBase 实现
/// 提供 Spread、配置、命中事件
/// </summary>
public interface ICrosshairDataProvider
{
    /// <summary>获取归一化 Spread (0~1)，来自 WeaponBase.currentSpread</summary>
    float GetSpreadNormalized();
    /// <summary>获取当前武器的准心配置</summary>
    CrosshairConfig GetCrosshairConfig();
    /// <summary>命中事件 — 武器命中时触发，携带命中类型信息</summary>
    /// <remarks>TODO(Stage 7 Cleanup): 移除 — Crosshair 已迁移至 CombatEventDispatcher.OnHitConfirmed</remarks>
    event Action<HitInfo> OnHit;
}

/// <summary>
/// 武器切换通知接口 — 由 LeonWeaponHandler 实现
/// 当武器切换时，推送新的 DataProvider 给准心系统
/// </summary>
public interface ICrosshairWeaponProvider
{
    /// <summary>武器切换事件 — 推送新的 DataProvider</summary>
    event Action<ICrosshairDataProvider> OnDataProviderSwitched;
}
