using UnityEngine;

/// <summary>
/// 准心渲染类型 — 决定使用哪种 ICrosshairRenderer 策略
/// </summary>
public enum CrosshairType
{
    Cross, // 四线段十字 (Handgun / Rifle)
    Dot, // 单点 (未来精密武器)
    Circle, // 圆形扩散圈 (Shotgun)
    Laser, // 激光线 (未来特殊武器)
    None // 无准心 (Knife)
}

/// <summary>
/// 命中类型 — 驱动准心命中反馈颜色
/// </summary>
public enum HitType
{
    Normal, // 命中身体
    Headshot, // 命中头部
    Weakspot, // 命中弱点
    Kill // 击杀
}

/// <summary>
/// 准心显示阶段 — 控制可见性和行为模式
/// </summary>
public enum CrosshairPhase
{
    Hidden, // 完全隐藏
    Aim, // 瞄准模式
    HipFire, // 腰射模式
    Reload, // 换弹中
    Switching // 武器切换中
}

/// <summary>
/// 准心生命周期事件 — 由游戏系统层通过事件推送
/// </summary>
public enum CrosshairLifecycleEvent
{
    PauseEntered,
    PauseExited,
    Death,
    Respawn,
    InventoryOpened,
    InventoryClosed,
    CutsceneStarted,
    CutsceneEnded
}

/// <summary>
/// 命中信息 — 通过 ICrosshairDataProvider.OnHit 事件传递
/// </summary>
public struct HitInfo
{
    public HitType type;
    public Vector3 hitPoint;
    public float damage;
    public HitInfo(HitType type, Vector3 hitPoint, float damage)
    {
        this.type = type;
        this.hitPoint = hitPoint;
        this.damage = damage;
    }
}
