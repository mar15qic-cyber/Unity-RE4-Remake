using UnityEngine;
using UnityEngine.Rendering.PostProcessing;

/// <summary>在新村庄游戏相机渲染时按画质档位协调实时阴影预算、SSAO 与后处理抗锯齿。</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Camera))]
public sealed class VillageCameraShadowBudget : MonoBehaviour
{
    private const int UltraQualityLevelIndex = 5;
    private const int HighQualityLevelThreshold = 3;

    [Header("后处理档位联动")]
    [Tooltip("场景全局后处理体积，用于按画质档位启闭与分级调节 SSAO。")]
    [SerializeField] private PostProcessVolume globalPostProcessVolume;

    [Tooltip("高画质档位的 MSVO SSAO 强度。")]
    [SerializeField] private float highAoIntensity = 0.36f;

    [Tooltip("高画质档位的 MSVO SSAO 厚度修饰。")]
    [SerializeField] private float highAoThickness = 1.00f;

    [Tooltip("极高画质档位的 MSVO SSAO 强度。")]
    [SerializeField] private float ultraAoIntensity = 0.46f;

    [Tooltip("极高画质档位的 MSVO SSAO 厚度修饰。")]
    [SerializeField] private float ultraAoThickness = 1.08f;

    private RenderScope shadowScope;
    private Camera cachedCamera;
    private PostProcessProfile runtimeProfileInstance;

    private void Awake()
    {
        cachedCamera = GetComponent<Camera>();
    }

    private void OnEnable()
    {
        GraphicsSettingsRuntime.SettingsApplied += ApplyQualityDrivenPostProcess;
        ApplyQualityDrivenPostProcess();
    }

    private void OnPreCull()
    {
        shadowScope.TryApply();
    }

    private void OnPostRender()
    {
        shadowScope.Restore();
    }

    private void OnDisable()
    {
        GraphicsSettingsRuntime.SettingsApplied -= ApplyQualityDrivenPostProcess;
        shadowScope.Restore();
    }

    private void OnDestroy()
    {
        if (runtimeProfileInstance != null)
        {
            Destroy(runtimeProfileInstance);
            runtimeProfileInstance = null;
        }
    }

    /// <summary>
    /// 按当前质量等级刷新相机的后处理抗锯齿与全局 SSAO 状态。
    /// </summary>
    public void ApplyQualityDrivenPostProcess()
    {
        if (cachedCamera == null)
        {
            cachedCamera = GetComponent<Camera>();
        }

        GraphicsSettingsRuntime.ApplyPostProcessAntiAliasingToCamera(cachedCamera);

        if (globalPostProcessVolume == null || !Application.isPlaying)
        {
            return;
        }

        if (runtimeProfileInstance == null)
        {
            runtimeProfileInstance = globalPostProcessVolume.profile;
        }

        if (runtimeProfileInstance == null)
        {
            return;
        }

        AmbientOcclusion aoSetting;
        if (!runtimeProfileInstance.TryGetSettings(out aoSetting) || aoSetting == null)
        {
            return;
        }

        int qualityLevel = QualitySettings.GetQualityLevel();
        if (qualityLevel >= UltraQualityLevelIndex)
        {
            aoSetting.active = true;
            aoSetting.enabled.Override(true);
            aoSetting.mode.Override(AmbientOcclusionMode.MultiScaleVolumetricObscurance);
            aoSetting.ambientOnly.Override(true);
            aoSetting.intensity.Override(ultraAoIntensity);
            aoSetting.thicknessModifier.Override(ultraAoThickness);
        }
        else if (qualityLevel >= HighQualityLevelThreshold)
        {
            aoSetting.active = true;
            aoSetting.enabled.Override(true);
            aoSetting.mode.Override(AmbientOcclusionMode.MultiScaleVolumetricObscurance);
            aoSetting.ambientOnly.Override(true);
            aoSetting.intensity.Override(highAoIntensity);
            aoSetting.thicknessModifier.Override(highAoThickness);
        }
        else
        {
            aoSetting.active = false;
            aoSetting.enabled.Override(false);
        }
    }

    /// <summary>为一次相机绘制临时覆盖内置管线的全局阴影值（极高档位主动旁路）。</summary>
    public struct RenderScope
    {
        private const float ShadowDistance = 72f;
        private const int ShadowCascades = 2;
        private const float NearCascadeSplit = 0.20f;

        private bool applied;
        private float previousDistance;
        private int previousCascades;
        private float previousSplit;

        public bool TryApply()
        {
            if (applied)
            {
                return false;
            }

            if (QualitySettings.GetQualityLevel() >= UltraQualityLevelIndex)
            {
                return false;
            }

            if (QualitySettings.shadowDistance <= ShadowDistance && QualitySettings.shadowCascades <= ShadowCascades)
            {
                return false;
            }

            previousDistance = QualitySettings.shadowDistance;
            previousCascades = QualitySettings.shadowCascades;
            previousSplit = QualitySettings.shadowCascade2Split;
            applied = true;
            QualitySettings.shadowDistance = ShadowDistance;
            QualitySettings.shadowCascades = ShadowCascades;
            QualitySettings.shadowCascade2Split = NearCascadeSplit;
            return true;
        }

        public void Restore()
        {
            if (!applied)
            {
                return;
            }

            applied = false;
            QualitySettings.shadowDistance = previousDistance;
            QualitySettings.shadowCascades = previousCascades;
            QualitySettings.shadowCascade2Split = previousSplit;
        }
    }
}
