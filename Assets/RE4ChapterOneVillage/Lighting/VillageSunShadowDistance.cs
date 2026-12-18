using UnityEngine;

/// <summary>按画质档位控制新村庄默认层网格的太阳投影裁距。</summary>
[ExecuteAlways]
[DisallowMultipleComponent]
[RequireComponent(typeof(Light))]
public sealed class VillageSunShadowDistance : MonoBehaviour
{
    private const int DefaultLayerIndex = 0;
    private const float LowShadowDistance = 20f;
    private const float MediumShadowDistance = 28f;
    private const float HighShadowDistance = 56f;
    private const float UltraShadowDistance = 85f;

    private Light sun;
    private float previousDistance;
    private float appliedDistance;
    private bool applied;

    private void OnEnable()
    {
        sun = GetComponent<Light>();
        if (sun == null || sun.type != LightType.Directional)
        {
            return;
        }

        GraphicsSettingsRuntime.SettingsApplied += ApplyForCurrentQuality;
        ApplyForCurrentQuality();
    }

    /// <summary>
    /// 根据当前质量等级解析默认层太阳阴影裁剪距离。
    /// </summary>
    public static float ResolveDefaultLayerCullDistance(int qualityLevel)
    {
        if (qualityLevel <= 1)
        {
            return LowShadowDistance;
        }

        if (qualityLevel == 2)
        {
            return MediumShadowDistance;
        }

        if (qualityLevel <= 4)
        {
            return HighShadowDistance;
        }

        return UltraShadowDistance;
    }

    /// <summary>
    /// 立即刷新默认层太阳阴影裁剪距离。
    /// </summary>
    public void ApplyForCurrentQuality()
    {
        if (sun == null || sun.type != LightType.Directional)
        {
            return;
        }

        float[] distances = sun.layerShadowCullDistances;
        if (!applied)
        {
            previousDistance = distances[DefaultLayerIndex];
            applied = true;
        }

        float targetDistance = ResolveDefaultLayerCullDistance(QualitySettings.GetQualityLevel());
        appliedDistance = targetDistance;
        distances[DefaultLayerIndex] = targetDistance;
        sun.layerShadowCullDistances = distances;
    }

    private void OnDisable()
    {
        GraphicsSettingsRuntime.SettingsApplied -= ApplyForCurrentQuality;

        if (!applied || sun == null)
        {
            return;
        }

        applied = false;
        float[] distances = sun.layerShadowCullDistances;
        if (Mathf.Approximately(distances[DefaultLayerIndex], appliedDistance))
        {
            distances[DefaultLayerIndex] = previousDistance;
            sun.layerShadowCullDistances = distances;
        }
    }
}
