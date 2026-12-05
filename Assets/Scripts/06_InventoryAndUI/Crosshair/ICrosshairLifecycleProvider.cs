using System;

/// <summary>
/// 准心生命周期接口 — 由 GameManager/InventorySceneLoader 或适配器实现
/// 提供暂停/死亡/物品栏状态及变化事件
/// </summary>
public interface ICrosshairLifecycleProvider
{
    /// <summary>游戏是否暂停</summary>
    bool IsPaused { get; }

    /// <summary>玩家是否死亡 (GameOver)</summary>
    bool IsGameOver { get; }

    /// <summary>物品栏是否打开</summary>
    bool IsInventoryOpen { get; }

    /// <summary>生命周期变化事件</summary>
    event Action<CrosshairLifecycleEvent> OnLifecycleChanged;
}
