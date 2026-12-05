using UnityEngine;

/// <summary>
/// 空准心渲染器 — None 策略 (Knife)
/// 所有方法为空操作，不渲染任何 UI
/// </summary>
public class NullRenderer : MonoBehaviour, ICrosshairRenderer
{
    public void ApplySpread(float normalizedSpread, float uiSize)
    {
    // 无操作 — 小刀不显示准心
    }

    public void ApplyColor(Color baseColor, Color hitColor, float hitBlend)
    {
    // 无操作
    }

    public void ApplyAlpha(float alpha)
    {
    // 无操作
    }

    public void OnActivate()
    {
    // 无操作 — 不显示任何内容
    }

    public void OnDeactivate()
    {
    // 无操作
    }
}
