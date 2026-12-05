using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 十字准心渲染器 — 四线段策略
/// 负责：4 条 RectTransform 的位置、颜色、透明度
/// 不负责：任何业务判断、Spread 计算、状态管理
/// </summary>
public class CrossRenderer : MonoBehaviour, ICrosshairRenderer
{
    [Header("线段引用")]
    [SerializeField]
    private RectTransform lineTop;
    [SerializeField]
    private RectTransform lineBottom;
    [SerializeField]
    private RectTransform lineLeft;
    [SerializeField]
    private RectTransform lineRight;
    private Image[] _images;
    /// <summary>当前配置（由 View 在 Activate 时注入）</summary>
    private float _thickness;
    private float _lineLength;
    private void Awake()
    {
        CollectImages();
    }

    private void CollectImages()
    {
        int count = 0;
        if (lineTop)
        {
            count++;
        }

        if (lineBottom)
        {
            count++;
        }

        if (lineLeft)
        {
            count++;
        }

        if (lineRight)
        {
            count++;
        }

        _images = new Image[count];
        int i = 0;
        if (lineTop)
        {
            _images[i++] = lineTop.GetComponent<Image>();
        }

        if (lineBottom)
        {
            _images[i++] = lineBottom.GetComponent<Image>();
        }

        if (lineLeft)
        {
            _images[i++] = lineLeft.GetComponent<Image>();
        }

        if (lineRight)
        {
            _images[i++] = lineRight.GetComponent<Image>();
        }
    }

    /// <summary>由 CrosshairView 调用，注入配置参数</summary>
    public void Configure(float thickness, float lineLength)
    {
        _thickness = thickness;
        _lineLength = lineLength;
        ApplySizes();
    }

    private void ApplySizes()
    {
        if (lineTop)
        {
            lineTop.sizeDelta = new Vector2(_thickness, _lineLength);
        }

        if (lineBottom)
        {
            lineBottom.sizeDelta = new Vector2(_thickness, _lineLength);
        }

        if (lineLeft)
        {
            lineLeft.sizeDelta = new Vector2(_lineLength, _thickness);
        }

        if (lineRight)
        {
            lineRight.sizeDelta = new Vector2(_lineLength, _thickness);
        }
    }

    public void ApplySpread(float normalizedSpread, float uiSize)
    {
        float gap = uiSize + _lineLength * 0.5f;
        if (lineTop)
        {
            lineTop.anchoredPosition = new Vector2(0f, gap);
        }

        if (lineBottom)
        {
            lineBottom.anchoredPosition = new Vector2(0f, -gap);
        }

        if (lineLeft)
        {
            lineLeft.anchoredPosition = new Vector2(-gap, 0f);
        }

        if (lineRight)
        {
            lineRight.anchoredPosition = new Vector2(gap, 0f);
        }
    }

    public void ApplyColor(Color baseColor, Color hitColor, float hitBlend)
    {
        Color c = Color.Lerp(baseColor, hitColor, Mathf.Clamp01(hitBlend));
        if (_images == null)
        {
            return;
        }

        for (int i = 0; i < _images.Length; i++)
        {
            if (_images[i] != null)
            {
                Color imgColor = c;
                imgColor.a *= baseColor.a; // 尊重 base alpha 作为整体透明度基准
                _images[i].color = imgColor;
            }
        }
    }

    public void ApplyAlpha(float alpha)
    {
        if (_images == null)
        {
            return;
        }

        for (int i = 0; i < _images.Length; i++)
        {
            if (_images[i] != null)
            {
                Color c = _images[i].color;
                c.a = alpha;
                _images[i].color = c;
            }
        }
    }

    public void OnActivate()
    {
        gameObject.SetActive(true);
        ApplySizes();
    }

    public void OnDeactivate()
    {
        gameObject.SetActive(false);
    }
}
