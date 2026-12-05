using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 准心表现层 — 纯 Lerp + 策略切换
/// 职责：
///   - 读取 CrosshairModel 做平滑过渡（Alpha / Size / Color）
///   - 根据 Config.crosshairType 切换 ICrosshairRenderer 策略
///   - 将计算结果委托给当前 Renderer 渲染
///
/// 禁止：
///   - 访问任何游戏系统（LeonController / WeaponBase / GameManager 等）
///   - 业务逻辑判断（IsAiming / WeaponType / Reload 等）
///   - Spread 计算
///   - 状态管理
/// </summary>
[RequireComponent(typeof(CanvasGroup))]
public class CrosshairView : MonoBehaviour
{
    [Header("渲染策略引用 (场景中预挂)")]
    [SerializeField]
    private CrossRenderer crossRenderer;
    [SerializeField]
    private DotRenderer dotRenderer;
    [SerializeField]
    private CircleRenderer circleRenderer;
    [SerializeField]
    private NullRenderer nullRenderer;
    [Header("平滑参数")]
    [SerializeField]
    private float sizeSmoothSpeed = 12f;
    private ICrosshairRenderer _currentRenderer;
    private CrosshairType _currentType = CrosshairType.None;
    // Lerp 当前值
    private float _currentAlpha;
    private float _currentSize;
    private Color _currentColor;
    // Lerp 目标值（由 Model 计算）
    private float _targetAlpha;
    private float _targetSize;
    private Color _targetColor;
    private Color _targetHitColor;
    private float _hitBlend;
    private CanvasGroup _canvasGroup;
    private void Awake()
    {
        _canvasGroup = GetComponent<CanvasGroup>();
    }

    private void Start()
    {
        _currentAlpha = 0f;
        _currentSize = 0f;
        _currentColor = Color.white;
        _canvasGroup.alpha = 0f;
        _canvasGroup.blocksRaycasts = false;
        _canvasGroup.interactable = false;
    }

    /// <summary>
    /// 由 CrosshairPresenter 每帧调用 — 推送最新 Model 数据
    /// </summary>
    public void ApplyModel(CrosshairModel model)
    {
        if (model == null || model.Config == null)
        {
            return;
        }

        // --- 计算目标值（纯数学，无业务逻辑）---
        // 1. 透明度目标
        if (model.IsVisible)
        {
            // --- 计算目标值（纯数学，无业务逻辑）---
            // 1. 透明度目标
            _targetAlpha = model.Config.baseColor.a;
        }
        else
        {
            // --- 计算目标值（纯数学，无业务逻辑）---
            // 1. 透明度目标
            _targetAlpha = 0f;
        }

        // 2. 尺寸目标
        _targetSize = model.ComputedSize;
        // 3. 颜色目标 — 基础色与命中色混合
        _hitBlend = model.HitBlend;
        _targetColor = model.Config.baseColor;
        _targetHitColor = GetHitColor(model);
        // --- 执行 Lerp 平滑 ---
        float fadeSpeed = GetFadeSpeed(model);
        float dt = Time.deltaTime;
        _currentAlpha = Mathf.Lerp(_currentAlpha, _targetAlpha, dt * fadeSpeed);
        _currentSize = Mathf.Lerp(_currentSize, _targetSize, dt * sizeSmoothSpeed);
        _currentColor = Color.Lerp(_currentColor, _targetColor, dt * sizeSmoothSpeed);
        // --- 委托 Renderer 渲染 ---
        if (_currentRenderer != null)
        {
            _currentRenderer.ApplySpread(model.DisplayedSpread, _currentSize);
            _currentRenderer.ApplyColor(_currentColor, _targetHitColor, _hitBlend);
            _currentRenderer.ApplyAlpha(_currentAlpha);
        }

        // CanvasGroup 透明度
        if (_canvasGroup != null)
        {
            _canvasGroup.alpha = _currentAlpha;
        }
    }

    /// <summary>
    /// 切换渲染策略 — 由 Presenter 在武器切换时调用
    /// </summary>
    public void SwitchRenderer(CrosshairConfig config)
    {
        if (config == null)
        {
            return;
        }

        // 同类型无需切换
        if (config.crosshairType == _currentType && _currentRenderer != null)
        {
            return;
        }

        // 停用旧策略
        if (_currentRenderer != null)
        {
            _currentRenderer.OnDeactivate();
        }

        _currentType = config.crosshairType;
        _currentRenderer = SelectRenderer(config.crosshairType);
        // 激活新策略
        if (_currentRenderer != null)
        {
            _currentRenderer.OnActivate();
            // 注入配置参数（仅 CrossRenderer 需要）
            if (_currentType == CrosshairType.Cross && crossRenderer != null)
            {
                crossRenderer.Configure(config.thickness, config.lineLength);
            }
        }
    }

    /// <summary>强制设置当前 Alpha（跳过 Lerp），用于初始化或瞬间切换</summary>
    public void SetAlphaImmediate(float alpha)
    {
        _currentAlpha = alpha;
        if (_canvasGroup != null)
        {
            _canvasGroup.alpha = alpha;
        }
    }

    private ICrosshairRenderer SelectRenderer(CrosshairType type)
    {
        switch (type)
        {
            case CrosshairType.Cross:
                return crossRenderer;
            case CrosshairType.Dot:
                return dotRenderer;
            case CrosshairType.Circle:
                return circleRenderer;
            case CrosshairType.Laser:
                return null; // 未来实现
            case CrosshairType.None:
                return nullRenderer;
            default:
                return null;
        }
    }

    private Color GetHitColor(CrosshairModel model)
    {
        if (model.Config == null)
        {
            return Color.white;
        }

        switch (model.CurrentHitType)
        {
            case HitType.Normal:
                return model.Config.hitColor;
            case HitType.Headshot:
                return model.Config.headshotColor;
            case HitType.Weakspot:
                return model.Config.weakspotColor;
            case HitType.Kill:
                return model.Config.killColor;
            default:
                return model.Config.hitColor;
        }
    }

    private float GetFadeSpeed(CrosshairModel model)
    {
        if (model.Config == null)
        {
            return 6f;
        }

        // 隐藏时用 FadeOut，显示时用 FadeIn
        if (model.IsVisible)
        {
            return model.Config.aimFadeInSpeed;
        }
        else
        {
            return model.Config.aimFadeOutSpeed;
        }
    }
}
