using UnityEngine;

/// <summary>
/// 准心配置 — 每种武器一个 ScriptableObject 资产
/// 数据驱动：新增武器只需创建新的 .asset 文件，不改代码
/// </summary>
[CreateAssetMenu(fileName = "CrosshairConfig", menuName = "RE4/Crosshair Config")]
public class CrosshairConfig : ScriptableObject
{
    [Header("准心类型")]
    public CrosshairType crosshairType = CrosshairType.Cross;
    /// <summary>最小准心尺寸 (px, spread=0 时)。</summary>
    [Header("尺寸")]
    [Tooltip("最小准心尺寸 (px, spread=0 时)")]
    public float minSize = 6f;
    /// <summary>最大准心尺寸 (px, spread=1 时)。</summary>
    [Tooltip("最大准心尺寸 (px, spread=1 时)")]
    public float maxSize = 40f;
    [Tooltip("线段粗细 / 点大小")]
    public float thickness = 1f;
    /// <summary>线段长度 (Cross 类型)。</summary>
    [Tooltip("线段长度 (Cross 类型)")]
    public float lineLength = 9f;
    [Tooltip("原版四向准星的九宫格图块。尺寸以 1080p 为参考。")]
    public Sprite lineSprite;
    /// <summary>散布曲线。0~1 归一化 spread → 0~1 UI 尺寸比例曲线。</summary>
    [Header("Spread 映射")]
    [Tooltip("0~1 归一化 spread → 0~1 UI 尺寸比例曲线")]
    public AnimationCurve spreadCurve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
    [Header("颜色")]
    public Color baseColor = new Color(1f, 1f, 1f, 0.8f);
    public Color hitColor = new Color(1f, 0.4f, 0.1f, 0.9f);
    public Color headshotColor = new Color(1f, 0.9f, 0.2f, 1f);
    public Color weakspotColor = new Color(0.9f, 0.1f, 0.5f, 1f);
    public Color killColor = new Color(1f, 1f, 1f, 1f);
    /// <summary>命中反馈持续时间 (秒)。</summary>
    [Header("命中反馈")]
    [Tooltip("命中反馈持续时间 (秒)")]
    public float hitFeedbackDuration = 0.15f;
    [Tooltip("命中时缩放倍率")]
    public float hitFeedbackScale = 1.3f;
    [Tooltip("命中反馈消退速度")]
    public float hitFeedbackFadeSpeed = 6f;
    [Header("显示模式")]
    public bool showInAim = true;
    public bool showInHipFire = true;
    public bool showInReload = false;
    [Header("过渡")]
    public float aimFadeInSpeed = 8f;
    public float aimFadeOutSpeed = 6f;
    public float weaponSwitchFadeSpeed = 5f;
    [Header("RE4R 风格")]
    public bool dynamicSpread = true;
    public float dynamicSpreadSpeed = 10f;
    /// <summary>每次成功开火叠加的准心扩张比例。</summary>
    [Header("开火扩张")]
    [Tooltip("每次成功开火叠加的准心扩张比例")]
    [Range(0f, 1f)]
    public float fireBloomAmount = 0.6f;
    /// <summary>开火扩张每秒恢复的比例。</summary>
    [Tooltip("开火扩张每秒恢复的比例")]
    [Min(0.01f)]
    public float fireBloomRecoverySpeed = 2.2f;
}
