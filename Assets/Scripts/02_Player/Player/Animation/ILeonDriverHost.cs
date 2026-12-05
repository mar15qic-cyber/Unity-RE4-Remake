using UnityEngine;

/// <summary>
/// 玩家动画驱动器及其子模块读取宿主状态的最小只读/动作契约，用于切断 LeonAnimatorDriver 对 LeonController 的双向依赖。
/// </summary>
internal interface ILeonDriverHost
{
    /// <summary>当前玩家状态。</summary>
    LeonState CurrentState { get; }

    /// <summary>是否处于接地状态。</summary>
    bool IsGrounded { get; }

    /// <summary>是否处于重伤状态。</summary>
    bool IsInjured { get; }

    /// <summary>是否处于瞄准状态。</summary>
    bool IsAiming { get; }

    /// <summary>是否处于自由环顾状态。</summary>
    bool IsFreeLooking { get; }

    /// <summary>当前移动输入向量。</summary>
    Vector3 MoveInput { get; }

    /// <summary>当前水平移动速度向量。</summary>
    Vector3 HorizontalSpeed { get; }

    /// <summary>当前是否处于物品拾取动作中。</summary>
    bool IsItemPickupActive { get; }

    /// <summary>当前是否存在激活中的全身动作。</summary>
    bool HasActiveFullBodyAction { get; }

    /// <summary>当前是否存在待处理的武器切换请求。</summary>
    bool HasPendingWeaponSwitch { get; }

    /// <summary>获取当前装备武器弹匣余弹。</summary>
    int GetCurrentAmmo();

    /// <summary>获取当前手枪射击间隔。</summary>
    float GetPistolFireInterval();

    /// <summary>播放霰弹枪泵动抛壳表现。</summary>
    void PlayShotgunPumpCase();

    /// <summary>取消霰弹枪泵动抛壳表现。</summary>
    void CancelShotgunPumpCase();
}
