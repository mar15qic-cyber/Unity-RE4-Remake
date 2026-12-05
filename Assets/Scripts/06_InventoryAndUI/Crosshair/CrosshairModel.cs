using UnityEngine;

/// <summary>
/// 准心运行时数据状态 — 纯数据，无逻辑，无 MonoBehaviour
/// 由 CrosshairPresenter 写入，由 CrosshairView 只读访问
/// </summary>
public class CrosshairModel
{
    /// <summary>当前真实 Spread (0~1)，来自 WeaponBase</summary>
    public float CurrentSpread;
    /// <summary>平滑后的 Spread (Lerp 结果)</summary>
    public float DisplayedSpread;
    /// <summary>当前武器配置</summary>
    public CrosshairConfig Config;
    /// <summary>综合可见性 (考虑了 Aim/Reload/Pause/Death/Inventory)</summary>
    public bool IsVisible;
    /// <summary>当前命中类型</summary>
    public HitType CurrentHitType;
    /// <summary>命中反馈计时器 (>0 表示反馈进行中)</summary>
    public float HitTimer;
    /// <summary>当前显示阶段</summary>
    public CrosshairPhase Phase;
    /// <summary>计算后的 UI 尺寸 (px)</summary>
    public float ComputedSize;
    /// <summary>命中反馈混合值 (0=无反馈, 1=满反馈)</summary>
    public float HitBlend;
    public CrosshairModel()
    {
        CurrentSpread = 0f;
        DisplayedSpread = 0f;
        Config = null;
        IsVisible = false;
        CurrentHitType = HitType.Normal;
        HitTimer = 0f;
        Phase = CrosshairPhase.Hidden;
        ComputedSize = 0f;
        HitBlend = 0f;
    }

    /// <summary>重置为初始状态</summary>
    public void Reset()
    {
        CurrentSpread = 0f;
        DisplayedSpread = 0f;
        IsVisible = false;
        HitTimer = 0f;
        Phase = CrosshairPhase.Hidden;
        ComputedSize = 0f;
        HitBlend = 0f;
        CurrentHitType = HitType.Normal;
    }
}
