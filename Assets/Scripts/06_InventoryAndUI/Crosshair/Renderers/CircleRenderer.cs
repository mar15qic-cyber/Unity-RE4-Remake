using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 圆形扩散准心渲染器 — Circle 策略
/// 负责：圆形 Image 的尺寸、颜色、透明度
/// 不负责：任何业务判断
/// </summary>
public class CircleRenderer : MonoBehaviour, ICrosshairRenderer
{
    [Header("圆环引用")]
    [SerializeField]
    private RectTransform ring;
    private Image _image;
    private void Awake()
    {
        if (ring != null)
        {
            _image = ring.GetComponent<Image>();
        }
    }

    public void ApplySpread(float normalizedSpread, float uiSize)
    {
        if (ring != null)
        {
            ring.sizeDelta = Vector2.one * uiSize;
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
