using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 不依赖额外贴图的环形进度图形，填充值沿圆弧线性变化。
/// </summary>
public class HealthRingGraphic : MaskableGraphic
{
    [Header("圆环形状")]
    [Range(1f, 40f)]
    public float thickness = 10f;
    [Range(-360f, 360f)]
    public float startAngle = -130f;
    [Range(1f, 360f)]
    public float sweepAngle = 260f;
    [Range(12, 180)]
    public int segmentCount = 96;
    public bool clockwise = true;
    [Header("填充")]
    [Range(0f, 1f)]
    public float fillAmount = 1f;
    public void SetFillAmount(float value)
    {
        float clamped = Mathf.Clamp01(value);
        if (Mathf.Approximately(fillAmount, clamped))
        {
            return;
        }

        fillAmount = clamped;
        SetVerticesDirty();
    }

    /// <summary>实现基类的 OnPopulateMesh 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    protected override void OnPopulateMesh(VertexHelper vertexHelper)
    {
        vertexHelper.Clear();
        if (fillAmount <= 0f)
        {
            return;
        }

        Rect rect = GetPixelAdjustedRect();
        Vector2 center = rect.center;
        float outerRadius = Mathf.Min(rect.width, rect.height) * 0.5f;
        float innerRadius = Mathf.Max(0f, outerRadius - thickness);
        float direction;
        if (clockwise)
        {
            direction = -1f;
        }
        else
        {
            direction = 1f;
        }

        float visibleSweep = sweepAngle * fillAmount;
        int usedSegments = Mathf.Max(1, Mathf.CeilToInt(segmentCount * visibleSweep / 360f));
        Color32 vertexColor = color;
        for (int i = 0; i <= usedSegments; i++)
        {
            float ratio = i / (float)usedSegments;
            float angle = (startAngle + direction * visibleSweep * ratio) * Mathf.Deg2Rad;
            Vector2 normal = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            UIVertex outer = UIVertex.simpleVert;
            outer.color = vertexColor;
            outer.position = center + normal * outerRadius;
            outer.uv0 = new Vector2(ratio, 1f);
            vertexHelper.AddVert(outer);
            UIVertex inner = UIVertex.simpleVert;
            inner.color = vertexColor;
            inner.position = center + normal * innerRadius;
            inner.uv0 = new Vector2(ratio, 0f);
            vertexHelper.AddVert(inner);
        }

        for (int i = 0; i < usedSegments; i++)
        {
            int index = i * 2;
            vertexHelper.AddTriangle(index, index + 2, index + 1);
            vertexHelper.AddTriangle(index + 2, index + 3, index + 1);
        }
    }
}
