using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>在新村庄主相机绘制时按画质分级管理聚光灯阴影（兼容 IES 遮片）、视锥剔除与克制火光微摇曳。</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Camera))]
public sealed class VillageLocalShadowFrustum : MonoBehaviour
{
    [Serializable]
    public struct FireFlickerLight
    {
        public Light light;
        public float baseIntensity;
        public float amplitude;
        public float speed;
        public float phaseOffset;
    }

    private const float FrustumMargin = 0.20f;
    private const int HighQualityThreshold = 3;
    private const int UltraQualityThreshold = 5;

    [Header("分档局部阴影清单（仅 Spot，严禁点光投影）")]
    [Tooltip("新「高」画质档位启用的核心聚光灯阴影清单（兼容 IES 遮片）。")]
    [SerializeField] private Light[] spotlights = Array.Empty<Light>();

    [Tooltip("新「极高」画质档位额外追加的聚光灯阴影清单。")]
    [SerializeField] private Light[] ultraExtraSpotlights = Array.Empty<Light>();

    [Tooltip("高画质时将核心聚光灯的阴影分辨率限制为中等。")]
    [SerializeField] private bool capSpotlightShadowResolution = true;

    [Header("克制火光微摇曳（仅运行期非暂停生效）")]
    [SerializeField] private FireFlickerLight[] fireFlickerLights = Array.Empty<FireFlickerLight>();

    private readonly Plane[] frustum = new Plane[6];
    private readonly List<(Light light, LightShadows shadows)> suppressed = new List<(Light light, LightShadows shadows)>(16);
    private readonly List<(Light light, LightShadowResolution resolution)> cappedResolutions = new List<(Light light, LightShadowResolution resolution)>(16);
    private Camera renderCamera;
    private int lastAppliedQualityLevel = -1;

    private void Awake()
    {
        renderCamera = GetComponent<Camera>();
    }

    private void OnEnable()
    {
        GraphicsSettingsRuntime.SettingsApplied += HandleSettingsApplied;
        ApplyQualityTier();
    }

    private void HandleSettingsApplied()
    {
        ApplyQualityTier();
    }

    /// <summary>
    /// 按当前质量等级刷新受管聚光灯的阴影开关与分辨率。
    /// </summary>
    public void ApplyQualityTier()
    {
        RestoreShadows();
        RestoreSpotlightShadowResolution();

        int qualityLevel = QualitySettings.GetQualityLevel();
        lastAppliedQualityLevel = qualityLevel;

        bool enableHighSpots = qualityLevel >= HighQualityThreshold;
        bool enableUltraSpots = qualityLevel >= UltraQualityThreshold;

        LightShadowResolution targetRes;
        if (qualityLevel >= UltraQualityThreshold)
        {
            targetRes = LightShadowResolution.High;
        }
        else if (capSpotlightShadowResolution)
        {
            targetRes = LightShadowResolution.Medium;
        }
        else
        {
            targetRes = LightShadowResolution.FromQualitySettings;
        }

        ConfigureSpotList(spotlights, enableHighSpots, targetRes);
        ConfigureSpotList(ultraExtraSpotlights, enableUltraSpots, targetRes);
    }

    private void ConfigureSpotList(Light[] list, bool enableShadow, LightShadowResolution targetRes)
    {
        if (list == null)
        {
            return;
        }

        for (int i = 0; i < list.Length; i++)
        {
            Light light = list[i];
            if (light == null || light.type != LightType.Spot)
            {
                continue;
            }

            if (enableShadow)
            {
                light.shadows = LightShadows.Soft;
                if (targetRes != LightShadowResolution.FromQualitySettings)
                {
                    if (light.shadowResolution != targetRes)
                    {
                        cappedResolutions.Add((light, light.shadowResolution));
                        light.shadowResolution = targetRes;
                    }
                }
            }
            else
            {
                light.shadows = LightShadows.None;
            }
        }
    }

    private void OnPreCull()
    {
        RestoreShadows();
        UpdateFireFlickerLights();

        if (renderCamera == null)
        {
            renderCamera = GetComponent<Camera>();
        }

        if (renderCamera == null || renderCamera.stereoEnabled || renderCamera.actualRenderingPath != RenderingPath.DeferredShading)
        {
            return;
        }

        int qualityLevel = QualitySettings.GetQualityLevel();
        if (qualityLevel != lastAppliedQualityLevel)
        {
            ApplyQualityTier();
        }

        if (qualityLevel < HighQualityThreshold)
        {
            return;
        }

        GeometryUtility.CalculateFrustumPlanes(renderCamera.projectionMatrix * renderCamera.worldToCameraMatrix, frustum);
        CullSpotListOutsideFrustum(spotlights);

        if (qualityLevel >= UltraQualityThreshold)
        {
            CullSpotListOutsideFrustum(ultraExtraSpotlights);
        }
    }

    private void CullSpotListOutsideFrustum(Light[] list)
    {
        if (list == null || list.Length == 0)
        {
            return;
        }

        for (int i = 0; i < list.Length; i++)
        {
            Light light = list[i];
            if (light == null || !light.isActiveAndEnabled || light.type != LightType.Spot || light.shadows == LightShadows.None)
            {
                continue;
            }

            if (IsOutsideFrustum(light))
            {
                suppressed.Add((light, light.shadows));
                light.shadows = LightShadows.None;
            }
        }
    }

    private void UpdateFireFlickerLights()
    {
        if (fireFlickerLights == null || fireFlickerLights.Length == 0)
        {
            return;
        }

        bool animateFlicker = Application.isPlaying && Time.timeScale > 0f;
        for (int i = 0; i < fireFlickerLights.Length; i++)
        {
            FireFlickerLight entry = fireFlickerLights[i];
            if (entry.light == null)
            {
                continue;
            }

            if (!animateFlicker || entry.amplitude <= 0f || entry.speed <= 0f)
            {
                entry.light.intensity = entry.baseIntensity;
                continue;
            }

            float noise = Mathf.PerlinNoise(Time.time * entry.speed, entry.phaseOffset) * 2f - 1f;
            float factor = Mathf.Max(0.75f, 1f + noise * entry.amplitude);
            entry.light.intensity = entry.baseIntensity * factor;
        }
    }

    private void RestoreFireFlickerLights()
    {
        if (fireFlickerLights == null)
        {
            return;
        }

        for (int i = 0; i < fireFlickerLights.Length; i++)
        {
            FireFlickerLight entry = fireFlickerLights[i];
            if (entry.light != null)
            {
                entry.light.intensity = entry.baseIntensity;
            }
        }
    }

    private bool IsOutsideFrustum(Light light)
    {
        Transform lightTransform = light.transform;
        Vector3 apex = lightTransform.position;
        Vector3 axis = lightTransform.forward;
        float halfAngle = light.spotAngle * 0.5f * Mathf.Deg2Rad;
        float cosine = Mathf.Cos(halfAngle);
        float sine = Mathf.Sin(halfAngle);
        float range = light.range;

        // 聚光灯（含带 IES 遮片者）照射范围均包含在半顶角圆锥球形扇区内。
        for (int i = 0; i < frustum.Length; i++)
        {
            Plane plane = frustum[i];
            float alignment = Mathf.Clamp(Vector3.Dot(plane.normal, axis), -1f, 1f);
            float projection = 1f;
            if (alignment < cosine)
            {
                projection = alignment * cosine + Mathf.Sqrt(Mathf.Max(0f, 1f - alignment * alignment)) * sine;
            }

            if (plane.GetDistanceToPoint(apex) + range * Mathf.Max(0f, projection) < -FrustumMargin)
            {
                return true;
            }
        }

        return false;
    }

    private void OnPostRender()
    {
        RestoreShadows();
    }

    private void OnDisable()
    {
        GraphicsSettingsRuntime.SettingsApplied -= HandleSettingsApplied;
        RestoreShadows();
        RestoreSpotlightShadowResolution();
        RestoreFireFlickerLights();
        lastAppliedQualityLevel = -1;
    }

    private void RestoreSpotlightShadowResolution()
    {
        for (int i = 0; i < cappedResolutions.Count; i++)
        {
            var entry = cappedResolutions[i];
            if (entry.light != null)
            {
                entry.light.shadowResolution = entry.resolution;
            }
        }

        cappedResolutions.Clear();
    }

    private void RestoreShadows()
    {
        for (int i = 0; i < suppressed.Count; i++)
        {
            var entry = suppressed[i];
            if (entry.light != null && entry.light.shadows == LightShadows.None)
            {
                entry.light.shadows = entry.shadows;
            }
        }

        suppressed.Clear();
    }
}
