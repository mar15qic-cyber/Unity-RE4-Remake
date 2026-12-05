using UnityEngine;

/// <summary>
/// 准心生命周期适配器 — 桥接统一界面中枢的事件
/// 实现 ICrosshairLifecycleProvider 接口，挂载在场景中即可
/// </summary>
public class CrosshairLifecycleAdapter : MonoBehaviour, ICrosshairLifecycleProvider
{
    public bool IsPaused => gameUIManager != null && gameUIManager.IsPaused;
    public bool IsGameOver => gameUIManager != null && gameUIManager.IsGameOver;
    public bool IsInventoryOpen => gameUIManager != null && gameUIManager.IsInventoryOpen;

    /// <summary>生命周期变化时的通知回调。</summary>
    public event System.Action<CrosshairLifecycleEvent> OnLifecycleChanged;
    /// <summary>未赋值时会在场景中查找。可在检视面板拖入；未赋值时会在场景中查找。</summary>
    [Header("统一界面中枢")]
    [Tooltip("可在检视面板拖入；未赋值时会在场景中查找")]
    public GameUIManager gameUIManager;
    void Start()
    {
        if (gameUIManager == null)
        {
            gameUIManager = GameUIManager.Instance;
        }

        if (gameUIManager != null)
        {
            gameUIManager.OnLifecycleChanged += ForwardEvent;
        }
    }

    void OnDestroy()
    {
        if (gameUIManager != null)
        {
            gameUIManager.OnLifecycleChanged -= ForwardEvent;
        }
    }

    private void ForwardEvent(CrosshairLifecycleEvent evt)
    {
        global::System.Action<global::CrosshairLifecycleEvent> receiverValue1 = OnLifecycleChanged;
        if (!global::System.Object.ReferenceEquals(receiverValue1, null))
        {
            receiverValue1.Invoke(evt);
        }
    }
}
