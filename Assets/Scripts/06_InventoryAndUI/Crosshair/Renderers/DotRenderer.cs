using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 单点准心渲染器 — Dot 策略
/// 负责：单个 Image 的尺寸、颜色、透明度
/// 不负责：任何业务判断
/// </summary>
public class DotRenderer : MonoBehaviour, ICrosshairRenderer
{
    [Header("点引用")]
    [SerializeField]
    private RectTransform dot;
    private Image _image;
    private void Awake()
    {
        if (dot != null)
        {
            _image = dot.GetComponent<Image>();
        }
    }

    public void ApplySpread(float normalizedSpread, float uiSize)
    {
        if (dot != null)
        {
            dot.sizeDelta = Vector2.one * uiSize;
        }
    }

    public void ApplyColor(Color baseColor, Color hitColor, float hitBlend)
    {
        if (_image == null)
        {
            return;
        }

        Color c = Color.Lerp(baseColor, hitColor, Mathf.Clamp01(hitBlend));
        _image.color = c;
    }

    public void ApplyAlpha(float alpha)
    {
        if (_image == null)
        {
            return;
        }

        Color c = _image.color;
        c.a = alpha;
        _image.color = c;
    }

    public void OnActivate()
    {
        gameObject.SetActive(true);
    }

    public void OnDeactivate()
    {
        gameObject.SetActive(false);
    }
}
