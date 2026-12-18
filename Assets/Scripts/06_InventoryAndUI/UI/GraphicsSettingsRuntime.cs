using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.PostProcessing;
using UnityEngine.SceneManagement;

/// <summary>
/// 负责保存并应用可在运行时修改的画面设置。
/// 图形接口在程序启动前确定，因此这里只负责显示当前接口。
/// </summary>
public static class GraphicsSettingsRuntime
{
    public const string QualityPresetKey = "GraphicsQualityPreset";
    public const string QualitySchemaVersionKey = "GraphicsQualitySchemaVersion";
    public const int CurrentQualitySchemaVersion = 2;
    public const int DefaultQualityPresetIndex = 2;
    public const string FrameRateKey = "GraphicsFrameRate";
    public const string VSyncKey = "GraphicsVSync";
    public const string AntiAliasingKey = "GraphicsAntiAliasing";
    public const string GraphicsApiKey = "GraphicsApi";

    private static readonly int[] FrameRates =
    {
        -1,
        30,
        60,
        90,
        120,
        144
    };

    private static readonly PostProcessLayer.Antialiasing[] PostProcessAntiAliasingModes =
    {
        PostProcessLayer.Antialiasing.None,
        PostProcessLayer.Antialiasing.FastApproximateAntialiasing,
        PostProcessLayer.Antialiasing.SubpixelMorphologicalAntialiasing,
        PostProcessLayer.Antialiasing.TemporalAntialiasing
    };

    private static bool sceneLoadedHookRegistered;

    /// <summary>当画质预设或抗锯齿等画面设置发生应用时触发。</summary>
    public static event Action SettingsApplied;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void ApplyAtStartup()
    {
        if (!EnsurePreferredGraphicsApi())
        {
            return;
        }

        EnsureSceneLoadedHook();
        ApplySavedSettings();
    }

    private static void EnsureSceneLoadedHook()
    {
        if (sceneLoadedHookRegistered)
        {
            return;
        }

        sceneLoadedHookRegistered = true;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        ApplyAntiAliasing(GetAntiAliasingIndex());
        NotifySettingsApplied();
    }

    /// <summary>
    /// 执行旧版 3 档画质存档到新版 4 档画质存档的一次性无感迁移。
    /// </summary>
    public static void EnsureSchemaMigrated()
    {
        int schemaVersion = GameSettingsData.ReadInteger(QualitySchemaVersionKey, 0);
        if (schemaVersion >= CurrentQualitySchemaVersion)
        {
            return;
        }

        int migratedPreset = DefaultQualityPresetIndex;
        if (GameSettingsData.Exists(QualityPresetKey))
        {
            int legacyPreset = GameSettingsData.ReadInteger(QualityPresetKey, 1);
            if (legacyPreset <= 0)
            {
                migratedPreset = 0;
            }
            else if (legacyPreset == 1)
            {
                migratedPreset = 2;
            }
            else
            {
                migratedPreset = 3;
            }

            GameSettingsData.WriteInteger(QualityPresetKey, migratedPreset);
        }

        if (GameSettingsData.Exists(AntiAliasingKey))
        {
            int legacyAa = GameSettingsData.ReadInteger(AntiAliasingKey, 1);
            int migratedAa;
            if (legacyAa <= 0)
            {
                migratedAa = 0;
            }
            else if (legacyAa == 1)
            {
                migratedAa = GetRecommendedAntiAliasingIndex(migratedPreset);
            }
            else if (legacyAa == 2)
            {
                migratedAa = 2;
            }
            else
            {
                migratedAa = 3;
            }

            GameSettingsData.WriteInteger(AntiAliasingKey, migratedAa);
        }

        GameSettingsData.WriteInteger(QualitySchemaVersionKey, CurrentQualitySchemaVersion);
        GameSettingsData.SaveValue();
    }

    /// <summary>
    /// 返回指定 4 档画质预设对应的默认推荐后处理抗锯齿索引。
    /// </summary>
    public static int GetRecommendedAntiAliasingIndex(int presetIndex)
    {
        int clampedPreset = Mathf.Clamp(presetIndex, 0, 3);
        if (clampedPreset == 0)
        {
            return 0;
        }

        if (clampedPreset == 1)
        {
            return 1;
        }

        return 3;
    }

    /// <summary>
    /// 应用已保存的画质、帧率、垂直同步、抗锯齿与显示设置。
    /// </summary>
    public static void ApplySavedSettings()
    {
        EnsureSchemaMigrated();

        int presetIndex = Mathf.Clamp(GameSettingsData.ReadInteger(QualityPresetKey, DefaultQualityPresetIndex), 0, 3);
        QualitySettings.SetQualityLevel(ResolveQualityLevel(presetIndex), true);

        int effectiveAaIndex;
        if (GameSettingsData.Exists(AntiAliasingKey))
        {
            effectiveAaIndex = Mathf.Clamp(GameSettingsData.ReadInteger(AntiAliasingKey, GetRecommendedAntiAliasingIndex(presetIndex)), 0, PostProcessAntiAliasingModes.Length - 1);
        }
        else
        {
            effectiveAaIndex = GetRecommendedAntiAliasingIndex(presetIndex);
        }

        ApplyAntiAliasing(effectiveAaIndex);

        int defaultVSync;
        if (QualitySettings.vSyncCount > 0)
        {
            defaultVSync = 1;
        }
        else
        {
            defaultVSync = 0;
        }

        bool useVSync = GameSettingsData.ReadInteger(VSyncKey, defaultVSync) == 1;
        ApplyVSync(useVSync);
#if !UNITY_EDITOR
        if (GameSettingsData.Exists("Fullscreen"))
        {
            Screen.fullScreen = GameSettingsData.ReadInteger("Fullscreen", 1) == 1;
        }

        if (GameSettingsData.Exists("ResolutionWidth") && GameSettingsData.Exists("ResolutionHeight"))
        {
            int width = GameSettingsData.ReadInteger("ResolutionWidth", Screen.currentResolution.width);
            int height = GameSettingsData.ReadInteger("ResolutionHeight", Screen.currentResolution.height);
            Screen.SetResolution(width, height, Screen.fullScreen);
        }
#endif
        NotifySettingsApplied();
    }

    /// <summary>
    /// 设置 4 档画质预设（0=低, 1=中, 2=高, 3=极高），且不覆写用户已手动设置的抗锯齿偏好。
    /// </summary>
    public static void SetQualityPreset(int presetIndex)
    {
        EnsureSchemaMigrated();

        presetIndex = Mathf.Clamp(presetIndex, 0, 3);
        GameSettingsData.WriteInteger(QualityPresetKey, presetIndex);
        QualitySettings.SetQualityLevel(ResolveQualityLevel(presetIndex), true);

        int effectiveAaIndex;
        if (GameSettingsData.Exists(AntiAliasingKey))
        {
            effectiveAaIndex = Mathf.Clamp(GameSettingsData.ReadInteger(AntiAliasingKey, GetRecommendedAntiAliasingIndex(presetIndex)), 0, PostProcessAntiAliasingModes.Length - 1);
        }
        else
        {
            effectiveAaIndex = GetRecommendedAntiAliasingIndex(presetIndex);
        }

        ApplyAntiAliasing(effectiveAaIndex);

        int defaultVSync;
        if (QualitySettings.vSyncCount > 0)
        {
            defaultVSync = 1;
        }
        else
        {
            defaultVSync = 0;
        }

        ApplyVSync(GameSettingsData.ReadInteger(VSyncKey, defaultVSync) == 1);
        NotifySettingsApplied();
    }

    public static int GetQualityPreset()
    {
        EnsureSchemaMigrated();
        return Mathf.Clamp(GameSettingsData.ReadInteger(QualityPresetKey, DefaultQualityPresetIndex), 0, 3);
    }

    public static void SetFrameRateIndex(int index)
    {
        index = Mathf.Clamp(index, 0, FrameRates.Length - 1);
        GameSettingsData.WriteInteger(FrameRateKey, index);
        if (QualitySettings.vSyncCount == 0)
        {
            Application.targetFrameRate = FrameRates[index];
        }
    }

    public static int GetFrameRateIndex()
    {
        return Mathf.Clamp(GameSettingsData.ReadInteger(FrameRateKey, 2), 0, FrameRates.Length - 1);
    }

    public static void SetVSync(bool enabled)
    {
        int value;
        if (enabled)
        {
            value = 1;
        }
        else
        {
            value = 0;
        }

        GameSettingsData.WriteInteger(VSyncKey, value);
        ApplyVSync(enabled);
    }

    public static bool GetVSync()
    {
        int defaultVSync;
        if (QualitySettings.vSyncCount > 0)
        {
            defaultVSync = 1;
        }
        else
        {
            defaultVSync = 0;
        }

        return GameSettingsData.ReadInteger(VSyncKey, defaultVSync) == 1;
    }

    public static void SetAntiAliasingIndex(int index)
    {
        EnsureSchemaMigrated();
        index = Mathf.Clamp(index, 0, PostProcessAntiAliasingModes.Length - 1);
        GameSettingsData.WriteInteger(AntiAliasingKey, index);
        ApplyAntiAliasing(index);
        NotifySettingsApplied();
    }

    public static int GetAntiAliasingIndex()
    {
        EnsureSchemaMigrated();
        int recommended = GetRecommendedAntiAliasingIndex(GetQualityPreset());
        if (GameSettingsData.Exists(AntiAliasingKey))
        {
            return Mathf.Clamp(GameSettingsData.ReadInteger(AntiAliasingKey, recommended), 0, PostProcessAntiAliasingModes.Length - 1);
        }

        return recommended;
    }

    /// <summary>
    /// 将当前有效的后处理抗锯齿模式同步到指定相机（无 PostProcessLayer 时安全跳过）。
    /// </summary>
    public static void ApplyPostProcessAntiAliasingToCamera(Camera targetCamera)
    {
        if (targetCamera == null)
        {
            return;
        }

        PostProcessLayer layer = targetCamera.GetComponent<PostProcessLayer>();
        if (layer == null)
        {
            return;
        }

        int aaIndex = GetAntiAliasingIndex();
        layer.antialiasingMode = ResolvePostProcessAntialiasing(aaIndex);
    }

    public static PostProcessLayer.Antialiasing ResolvePostProcessAntialiasing(int index)
    {
        int clamped = Mathf.Clamp(index, 0, PostProcessAntiAliasingModes.Length - 1);
        return PostProcessAntiAliasingModes[clamped];
    }

    public static string GetGraphicsApiLabel()
    {
        switch (SystemInfo.graphicsDeviceType)
        {
            case GraphicsDeviceType.Direct3D11:
                return "微软图形接口 11";
            case GraphicsDeviceType.Direct3D12:
                return "微软图形接口 12";
            case GraphicsDeviceType.Vulkan:
                return "火山图形接口";
            case GraphicsDeviceType.OpenGLCore:
                return "开放图形核心接口";
            default:
                return SystemInfo.graphicsDeviceType.ToString();
        }
    }

    public static int GetGraphicsApiPreference()
    {
        int currentIndex;
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12)
        {
            currentIndex = 1;
        }
        else
        {
            currentIndex = 0;
        }

        return Mathf.Clamp(GameSettingsData.ReadInteger(GraphicsApiKey, currentIndex), 0, 1);
    }

    public static void SetGraphicsApiPreference(int index)
    {
        GameSettingsData.WriteInteger(GraphicsApiKey, Mathf.Clamp(index, 0, 1));
        GameSettingsData.SaveValue();
    }

    public static bool IsPreferredGraphicsApiActive()
    {
        int currentIndex;
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12)
        {
            currentIndex = 1;
        }
        else
        {
            currentIndex = 0;
        }

        return GetGraphicsApiPreference() == currentIndex;
    }

    /// <summary>
    /// 将 4 档预设索引映射到 QualitySettings 槽位（0->1 Low, 1->2 Medium, 2->4 Very High, 3->5 Ultra）。
    /// </summary>
    public static int ResolveQualityLevel(int presetIndex)
    {
        int count = QualitySettings.count;
        if (count <= 1)
        {
            return 0;
        }

        int clampedPreset = Mathf.Clamp(presetIndex, 0, 3);
        int targetSlot;
        switch (clampedPreset)
        {
            case 0:
                targetSlot = 1;
                break;
            case 1:
                targetSlot = 2;
                break;
            case 2:
                targetSlot = 4;
                break;
            default:
                targetSlot = 5;
                break;
        }

        return Mathf.Clamp(targetSlot, 0, count - 1);
    }

    private static void ApplyVSync(bool enabled)
    {
        if (enabled)
        {
            QualitySettings.vSyncCount = 1;
        }
        else
        {
            QualitySettings.vSyncCount = 0;
        }

        if (enabled)
        {
            Application.targetFrameRate = -1;
        }
        else
        {
            Application.targetFrameRate = FrameRates[GetFrameRateIndex()];
        }
    }

    private static void ApplyAntiAliasing(int index)
    {
        index = Mathf.Clamp(index, 0, PostProcessAntiAliasingModes.Length - 1);
        QualitySettings.antiAliasing = 0;

        PostProcessLayer.Antialiasing mode = ResolvePostProcessAntialiasing(index);
        Camera[] cameras = Camera.allCameras;
        if (cameras == null)
        {
            return;
        }

        for (int i = 0; i < cameras.Length; i++)
        {
            Camera cam = cameras[i];
            if (cam == null)
            {
                continue;
            }

            PostProcessLayer layer = cam.GetComponent<PostProcessLayer>();
            if (layer != null)
            {
                layer.antialiasingMode = mode;
            }
        }
    }

    private static void NotifySettingsApplied()
    {
        Action handler = SettingsApplied;
        if (handler != null)
        {
            handler.Invoke();
        }
    }

    private static bool EnsurePreferredGraphicsApi()
    {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        if (IsPreferredGraphicsApiActive())
        {
            return true;
        }

        string[] arguments = Environment.GetCommandLineArgs();
        for (int i = 0; i < arguments.Length; i++)
        {
            if (string.Equals(arguments[i], "-graphics-preference-applied", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        try
        {
            string executablePath = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
            if (string.IsNullOrEmpty(executablePath))
            {
                return true;
            }

            System.Text.StringBuilder commandLine = new System.Text.StringBuilder();
            for (int i = 1; i < arguments.Length; i++)
            {
                string argument = arguments[i];
                if (string.Equals(argument, "-force-d3d11", StringComparison.OrdinalIgnoreCase) || string.Equals(argument, "-force-d3d12", StringComparison.OrdinalIgnoreCase) || string.Equals(argument, "-graphics-preference-applied", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                commandLine.Append(QuoteArgument(argument)).Append(' ');
            }

            string apiFlag;
            if (GetGraphicsApiPreference() == 1)
            {
                apiFlag = "-force-d3d12 ";
            }
            else
            {
                apiFlag = "-force-d3d11 ";
            }

            commandLine.Append(apiFlag);
            commandLine.Append("-graphics-preference-applied");
            System.Diagnostics.ProcessStartInfo startInfo = new System.Diagnostics.ProcessStartInfo
            {
                FileName = executablePath,
                Arguments = commandLine.ToString(),
                WorkingDirectory = System.IO.Path.GetDirectoryName(executablePath),
                UseShellExecute = true
            };
            System.Diagnostics.Process.Start(startInfo);
            Application.Quit();
            return false;
        }
        catch (Exception /* 中文含义：捕获的异常信息。保存当前 catch 捕获的异常，供记录和错误处理使用。 */ exception)
        {
            Debug.LogError("无法使用所选图形接口重新启动游戏：" + exception.Message);
        }

#endif
        return true;
    }

    private static string QuoteArgument(string argument)
    {
        if (string.IsNullOrEmpty(argument))
        {
            return "\"\"";
        }

        if (!argument.Contains(" ") && !argument.Contains("\"") && !argument.Contains("\t"))
        {
            return argument;
        }

        return "\"" + argument.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }
}
