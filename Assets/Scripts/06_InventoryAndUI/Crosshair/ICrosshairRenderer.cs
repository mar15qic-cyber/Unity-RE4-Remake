using UnityEngine;

/// <summary>
/// 准心渲染策略接口 — 每种准心类型一个实现
/// 职责：纯 UI 渲染，不包含任何业务逻辑
/// </summary>
public interface ICrosshairRenderer
{
    /// <summary>应用扩散 — 更新 UI 元素位置/尺寸</summary>
    /// <param name="normalizedSpread">归一化 Spread (0~1)</param>
    /// <param name="uiSize">计算后的 UI 尺寸 (px)</param>
    void ApplySpread(float normalizedSpread, float uiSize);
    /// <summary>应用颜色 — 基础色与命中色混合</summary>
    /// <param name="baseColor">基础颜色</param>
    /// <param name="hitColor">命中反馈颜色</param>
    /// <param name="hitBlend">命中混合值 (0=基础色, 1=命中色)</param>
    void ApplyColor(Color baseColor, Color hitColor, float hitBlend);
    /// <summary>应用透明度</summary>
    /// <param name="alpha">目标透明度 (0~1)</param>
    void ApplyAlpha(float alpha);
    /// <summary>激活此渲染器 — 显示并初始化 UI 元素</summary>
    void OnActivate();
    /// <summary>停用此渲染器 — 隐藏 UI 元素</summary>
    void OnDeactivate();
}
