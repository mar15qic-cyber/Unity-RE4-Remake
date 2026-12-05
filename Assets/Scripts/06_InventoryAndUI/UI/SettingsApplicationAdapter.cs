using UnityEngine;

/// <summary>只应用已经获准的设置修改，不访问视图或自行查找场景。</summary>
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "设置应用适配器")]
public static class SettingsApplicationAdapter
{
    public static void ApplyHasSaveSensitivity(float horizontalDirection, float verticalDirection, float aim, RE4CameraController camera)
    {
        global::RE4CameraController receiverValue1 = camera;
        if (!global::System.Object.ReferenceEquals(receiverValue1, null))
        {
            receiverValue1.SetLookSensitivity(horizontalDirection, verticalDirection, aim, false);
        }
    }

    public static void ApplyFullScreen(bool fullScreenValue) => Screen.fullScreen = fullScreenValue;
    public static void ModifyFullScreen(bool fullScreen)
    {
        // 按原顺序缓存的实参文字“Fullscreen”。
        string argumentValue3 = "Fullscreen";
        // 分支选出的1。
        int selectedValue2;
        if (fullScreen)
        {
            selectedValue2 = 1;
        }
        else
        {
            selectedValue2 = 0;
        }

        GameSettingsData.WriteInteger(argumentValue3, selectedValue2);
        ApplyFullScreen(fullScreen);
    }

    public static void ModifyResolution(int width, int height, bool fullScreen, bool previousMenu)
    {
        // 分支选出的文字“Resolution_Width”。
        string selectedValue4;
        if (previousMenu)
        {
            selectedValue4 = "Resolution_Width";
        }
        else
        {
            selectedValue4 = "ResolutionWidth";
        }

        GameSettingsData.WriteInteger(selectedValue4, width);
        // 分支选出的文字“Resolution_Height”。
        string selectedValue5;
        if (previousMenu)
        {
            selectedValue5 = "Resolution_Height";
        }
        else
        {
            selectedValue5 = "ResolutionHeight";
        }

        GameSettingsData.WriteInteger(selectedValue5, height);
        Screen.SetResolution(width, height, fullScreen);
    }

    public static void ModifyVerticalAxis(bool reverse, RE4CameraController camera)
    {
        // 按原顺序缓存的实参文字“InvertY”。
        string argumentValue7 = "InvertY";
        // 分支选出的1。
        int selectedValue6;
        if (reverse)
        {
            selectedValue6 = 1;
        }
        else
        {
            selectedValue6 = 0;
        }

        GameSettingsData.WriteInteger(argumentValue7, selectedValue6);
        GameSettingsData.SaveValue();
        global::RE4CameraController receiverValue8 = camera;
        if (!global::System.Object.ReferenceEquals(receiverValue8, null))
        {
            receiverValue8.SetInvertY(reverse, false);
        }
    }

    public static void ModifySensitivity(float horizontalDirection, float verticalDirection, float aim, RE4CameraController camera)
    {
        global::RE4CameraController receiverValue9 = camera;
        if (!global::System.Object.ReferenceEquals(receiverValue9, null))
        {
            receiverValue9.SetLookSensitivity(horizontalDirection, verticalDirection, aim);
        }

        GameSettingsData.WriteSmallCount(RE4RThirdPersonCamera.HorizontalSensitivityPreferenceKey, horizontalDirection);
        GameSettingsData.WriteSmallCount(RE4RThirdPersonCamera.VerticalSensitivityPreferenceKey, verticalDirection);
        GameSettingsData.WriteSmallCount(RE4RThirdPersonCamera.AimSensitivityPreferenceKey, aim);
    }

    public static void ModifyAimMode(int mode)
    {
        GameSettingsData.WriteInteger("AimMode", mode);
        GameSettingsData.SaveValue();
    }

    public static void ResetPreviousPanelSet(IAudioVolumeService volumeService)
    {
        // 重置图像设置
        GameSettingsData.WriteInteger("QualityLevel", 2);
        GameSettingsData.WriteInteger("Resolution", 0);
        GameSettingsData.WriteInteger("Fullscreen", 1);
        // 重置音频设置
        global::IAudioVolumeService receiverValue10 = // 重置音频设置
 volumeService;
        if (!global::System.Object.ReferenceEquals(receiverValue10, null))
        {
            receiverValue10.SetMasterVolume(1f);
        }

        global::IAudioVolumeService receiverValue11 = volumeService;
        if (!global::System.Object.ReferenceEquals(receiverValue11, null))
        {
            receiverValue11.SetCategoryVolume(AudioCategory.BGM, 0.8f);
        }

        global::IAudioVolumeService receiverValue12 = volumeService;
        if (!global::System.Object.ReferenceEquals(receiverValue12, null))
        {
            receiverValue12.SetCategoryVolume(AudioCategory.SFX, 1f);
        }

        // 重置控制设置
        GameSettingsData.WriteSmallCount("Sensitivity_X", 1f);
        GameSettingsData.WriteSmallCount("Sensitivity_Y", 1f);
        GameSettingsData.WriteSmallCount("AimSensitivity", 0.5f);
        GameSettingsData.WriteInteger("InvertY", 0);
        // 重置游戏设置
        GameSettingsData.WriteInteger("Difficulty", 1);
        GameSettingsData.WriteInteger("AutoAim", 1);
        // 重置语言设置
        GameSettingsData.WriteInteger("Language", 0);
        // 重置HUD设置
        GameSettingsData.WriteInteger("ShowHUD", 1);
        GameSettingsData.WriteInteger("ShowMinimap", 1);
        GameSettingsData.WriteInteger("ShowHealthBar", 1);
        global::IAudioVolumeService receiverValue13 = volumeService;
        if (!global::System.Object.ReferenceEquals(receiverValue13, null))
        {
            receiverValue13.SaveVolumeSettings();
        }

        GameSettingsData.SaveValue();
    }
}
