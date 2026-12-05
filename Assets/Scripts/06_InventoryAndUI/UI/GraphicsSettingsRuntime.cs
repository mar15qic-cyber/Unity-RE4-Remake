using System;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 负责保存并应用可在运行时修改的画面设置。
/// 图形接口在程序启动前确定，因此这里只负责显示当前接口。
/// </summary>
public static class GraphicsSettingsRuntime
{
    public const string QualityPresetKey = "GraphicsQualityPreset";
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
    private static readonly int[] AntiAliasingLevels =
    {
        0,
        2,
        4,
        8
    };
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void ApplyAtStartup()
    {
        if (!EnsurePreferredGraphicsApi())
        {
            return;
        }

        ApplySavedSettings();
    }

    /// <summary>
    /// 应用已保存的画质、帧率、垂直同步、抗锯齿与显示设置。
    /// </summary>
    public static void ApplySavedSettings()
    {
        int presetIndex = Mathf.Clamp(GameSettingsData.ReadInteger(QualityPresetKey, 1), 0, 2);
        QualitySettings.SetQualityLevel(ResolveQualityLevel(presetIndex), true);
        if (GameSettingsData.Exists(AntiAliasingKey))
        {
            ApplyAntiAliasing(GameSettingsData.ReadInteger(AntiAliasingKey, 1));
        }

        string argumentValue2 = VSyncKey;
        // 分支选出的1。
        int selectedValue1;
        if (QualitySettings.vSyncCount > 0)
        {
            selectedValue1 = 1;
        }
        else
        {
            selectedValue1 = 0;
        }

        bool useVSync = GameSettingsData.ReadInteger(argumentValue2, selectedValue1) == 1;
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
    }

    public static void SetQualityPreset(int presetIndex)
    {
        presetIndex = Mathf.Clamp(presetIndex, 0, 2);
        GameSettingsData.WriteInteger(QualityPresetKey, presetIndex);
        QualitySettings.SetQualityLevel(ResolveQualityLevel(presetIndex), true);
        if (GameSettingsData.Exists(AntiAliasingKey))
        {
            ApplyAntiAliasing(GameSettingsData.ReadInteger(AntiAliasingKey, 1));
        }

        string argumentValue4 = VSyncKey;
        // 分支选出的1。
        int selectedValue3;
        if (QualitySettings.vSyncCount > 0)
        {
            selectedValue3 = 1;
        }
        else
        {
            selectedValue3 = 0;
        }

        ApplyVSync(GameSettingsData.ReadInteger(argumentValue4, selectedValue3) == 1);
    }

    public static int GetQualityPreset()
    {
        return Mathf.Clamp(GameSettingsData.ReadInteger(QualityPresetKey, 1), 0, 2);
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
        string argumentValue6 = VSyncKey;
        // 分支选出的1。
        int selectedValue5;
        if (enabled)
        {
            selectedValue5 = 1;
        }
        else
        {
            selectedValue5 = 0;
        }

        GameSettingsData.WriteInteger(argumentValue6, selectedValue5);
        ApplyVSync(enabled);
    }

    public static bool GetVSync()
    {
        string argumentValue8 = VSyncKey;
        // 分支选出的1。
        int selectedValue7;
        if (QualitySettings.vSyncCount > 0)
        {
            selectedValue7 = 1;
        }
        else
        {
            selectedValue7 = 0;
        }

        return GameSettingsData.ReadInteger(argumentValue8, selectedValue7) == 1;
    }

    public static void SetAntiAliasingIndex(int index)
    {
        index = Mathf.Clamp(index, 0, AntiAliasingLevels.Length - 1);
        GameSettingsData.WriteInteger(AntiAliasingKey, index);
        ApplyAntiAliasing(index);
    }

    public static int GetAntiAliasingIndex()
    {
        if (GameSettingsData.Exists(AntiAliasingKey))
        {
            return Mathf.Clamp(GameSettingsData.ReadInteger(AntiAliasingKey, 1), 0, AntiAliasingLevels.Length - 1);
        }

        int currentLevel = QualitySettings.antiAliasing;
        for (int i = 0; i < AntiAliasingLevels.Length; i++)
        {
            if (AntiAliasingLevels[i] == currentLevel)
            {
                return i;
            }
        }

        return 0;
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

    private static int ResolveQualityLevel(int presetIndex)
    {
        int count = QualitySettings.count;
        if (count <= 1)
        {
            return 0;
        }

        switch (presetIndex)
        {
            case 0:
                return Mathf.Min(1, count - 1);
            case 1:
                return Mathf.Clamp((count - 1) / 2 + 1, 0, count - 1);
            default:
                return count - 1;
        }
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
        index = Mathf.Clamp(index, 0, AntiAliasingLevels.Length - 1);
        QualitySettings.antiAliasing = AntiAliasingLevels[index];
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

            global::System.Text.StringBuilder callReceiver3 = commandLine;
            // 分支选出的文字“-force-d3d12 ”。
            string selectedValue2;
            if (GetGraphicsApiPreference() == 1)
            {
                selectedValue2 = "-force-d3d12 ";
            }
            else
            {
                selectedValue2 = "-force-d3d11 ";
            }

            callReceiver3.Append(selectedValue2);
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
