using UnityEngine;

/// <summary>
/// 可交互对象接口 — 统一世界空间交互（拾取、开箱、开门等）
/// 实现此接口并通过 InteractionSystem.Register 注册即可被玩家交互
/// </summary>
public interface IInteractable
{
    /// <summary>交互距离</summary>
    float InteractRange { get; }

    /// <summary>是否可被交互（冷却、已拾取等条件下返回 false）</summary>
    bool CanInteract(Transform interactor);
    /// <summary>执行交互</summary>
    void Interact();
    /// <summary>提示文本（行为描述，如"拾取 手枪"，按键由主游戏提示组件统一显示）</summary>
    string GetPromptText();
}
