using System;
using UnityEngine;

/// <summary>
/// 战斗事件分发器 — 静态事件出口，零业务依赖。
///
/// 职责：仅负责广播战斗事件，不保存状态、不缓存数据、不管理对象。
/// 这是事件出口，不是 Manager。
///
/// 当前事件：
///   OnHitConfirmed — 命中确认后广播（TakeDamage 已完成，携带完整 HitResult）
///   OnWeaponFired — 武器成功开火后广播可感知枪声
///
/// 运行子系统初始化时会清空监听，避免关闭脚本域重载后残留旧对象委托。
/// </summary>
public static class CombatEventDispatcher
{
    /// <summary>可供敌人等订阅者感知的枪声位置和半径。</summary>
    public readonly struct WeaponNoiseEvent
    {
        public readonly Vector3 Position;
        public readonly float Radius;
        /// <summary>由 PublishWeaponFired 创建枪声事件，交给事件订阅者。</summary>
        public WeaponNoiseEvent(Vector3 position, float radius)
        {
            Position = position;
            Radius = radius;
        }
    }

    /// <summary>伤害提交后的命中通知，携带命中结果。</summary>
    public static event Action<HitResult> OnHitConfirmed;
    /// <summary>敌人受击上下文通知，供佣兵计分与加时判定致死方式（target, killMethodCode, weaponCategoryCode）。</summary>
    public static event Action<VillagerController, int, int> OnEnemyDamageContext;
    // 场景桥接在计分前将波及命中归为体术，保留独立的诊断来源。
    internal const int TechniqueSplashCode = 5;
    internal const int MixedHeadshotCode = 6;
    /// <summary>小刀弹反成功通知，参数为是否完美弹反。</summary>
    public static event Action<bool> OnKnifeParrySucceeded;
    /// <summary>武器成功开火后的枪声通知。</summary>
    public static event Action<WeaponNoiseEvent> OnWeaponFired;
    /// <summary>闪光弹爆点及由近场表现使用的配置。</summary>
    internal static event Action<Vector3, float, LayerMask, AudioEventData> OnThrowableFlash;
    /// <summary>由 Unity 在子系统注册时调用，清除残留的命中和枪声事件订阅。</summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetEvents()
    {
        OnHitConfirmed = null;
        OnEnemyDamageContext = null;
        OnKnifeParrySucceeded = null;
        OnWeaponFired = null;
        OnThrowableFlash = null;
    }

    /// <summary>由各伤害或处决出口广播敌人本次受击方式与武器类别。</summary>
    public static void PublishEnemyDamageContext(VillagerController target, int killMethodCode, int weaponCategoryCode)
    {
        if (target == null)
        {
            return;
        }

        Action<VillagerController, int, int> listeners = OnEnemyDamageContext;
        if (listeners != null)
        {
            listeners.Invoke(target, killMethodCode, weaponCategoryCode);
        }
    }

    /// <summary>由小刀弹反成功流程广播。</summary>
    public static void PublishKnifeParrySucceeded(bool isPerfect)
    {
        Action<bool> listeners = OnKnifeParrySucceeded;
        if (listeners != null)
        {
            listeners.Invoke(isPerfect);
        }
    }

    /// <summary>由伤害结算调用，将已提交的命中事实广播给命中事件订阅者。</summary>
    public static void PublishHit(HitResult result)
    {
        global::System.Action<global::HitResult> receiverValue1 = OnHitConfirmed;
        if (!global::System.Object.ReferenceEquals(receiverValue1, null))
        {
            receiverValue1.Invoke(result);
        }
    }

    internal static void PublishThrowableFlash(Vector3 position, float range, LayerMask terrain, AudioEventData listenerAudio)
    {
        Action<Vector3, float, LayerMask, AudioEventData> callback = OnThrowableFlash;
        if (callback != null)
        {
            callback(position, range, terrain, listenerAudio);
        }
    }

    /// <summary>由武器开火调用，将正半径枪声广播给事件订阅者；半径非正时不广播。</summary>
    public static void PublishWeaponFired(Vector3 position, float radius)
    {
        if (radius <= 0f)
        {
            return;
        }

        global::System.Action<global::CombatEventDispatcher.WeaponNoiseEvent> receiverValue2 = OnWeaponFired;
        if (!global::System.Object.ReferenceEquals(receiverValue2, null))
        {
            receiverValue2.Invoke(new WeaponNoiseEvent(position, radius));
        }
    }
}
