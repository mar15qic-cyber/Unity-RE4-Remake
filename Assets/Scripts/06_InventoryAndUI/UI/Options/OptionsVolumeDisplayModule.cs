using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 选项面板音量与画面设置子模块：负责音频服务绑定、分辨率枚举构建、画质参数读写及恢复默认。
/// </summary>
public sealed class OptionsVolumeDisplayModule
{
    private readonly OptionsTabManager owner;
    private readonly OptionsViewReferences view;
    private readonly Action playSettingAdjustment;
    private readonly List<Resolution> availableResolutions = new List<Resolution>();
    private IAudioVolumeService volumeService;

    /// <summary>
    /// 构造音量与画面子模块。
    /// </summary>
    public OptionsVolumeDisplayModule(
        OptionsTabManager owner,
        OptionsViewReferences view,
        Action playSettingAdjustment)
    {
        this.owner = owner;
        this.view = view;
        this.playSettingAdjustment = playSettingAdjustment;
    }

    /// <summary>
    /// 绑定动态控件的值变更监听。
    /// </summary>
    public void BindEvents()
    {
        view.masterVolumeSlider.onValueChanged.AddListener(OnMasterVolumeChanged);
        view.resolutionDropdown.onValueChanged.AddListener(OnResolutionChanged);
        view.fullscreenToggle.onValueChanged.AddListener(OnFullscreenChanged);
        view.qualityDropdown.onValueChanged.AddListener(OnQualityChanged);
        view.frameRateDropdown.onValueChanged.AddListener(OnFrameRateChanged);
        view.vSyncToggle.onValueChanged.AddListener(OnVSyncChanged);
        view.antiAliasingDropdown.onValueChanged.AddListener(OnAntiAliasingChanged);
        view.graphicsApiDropdown.onValueChanged.AddListener(OnGraphicsApiChanged);
    }

    /// <summary>
    /// 尝试连接全局音频服务并订阅外部音量变化。
    /// </summary>
    public void TryBindAudioService()
    {
        IAudioVolumeService nextService = null;
        if (AudioManager.HasInstance)
        {
            nextService = AudioManager.Instance as IAudioVolumeService;
        }

        if (ReferenceEquals(nextService, volumeService))
        {
            return;
        }

        if (volumeService != null)
        {
            volumeService.MasterVolumeChanged -= OnExternalVolumeChanged;
        }

        volumeService = nextService;
        if (volumeService != null)
        {
            volumeService.MasterVolumeChanged += OnExternalVolumeChanged;
        }
    }

    /// <summary>
    /// 解除音频服务订阅。
    /// </summary>
    public void UnbindAudioService()
    {
        if (volumeService != null)
        {
            volumeService.MasterVolumeChanged -= OnExternalVolumeChanged;
        }

        volumeService = null;
    }

    /// <summary>
    /// 保存音量配置（在面板关闭时由门面统一调用）。
    /// </summary>
    public void SaveVolumeSettings()
    {
        if (volumeService != null)
        {
            volumeService.SaveVolumeSettings();
        }
    }

    /// <summary>
    /// 加载音量与画面设置并刷新控件显示。
    /// </summary>
    public void LoadSettings()
    {
        TryBindAudioService();

        float volume = 1f;
        if (volumeService != null)
        {
            volume = volumeService.MasterVolume;
            volumeService.SetMasterVolume(volume);
        }

        view.masterVolumeSlider.SetValueWithoutNotify(volume);
        UpdateVolumeValue(volume);

        int defaultFullscreen = 0;
        if (Screen.fullScreen)
        {
            defaultFullscreen = 1;
        }

        view.fullscreenToggle.SetIsOnWithoutNotify(GameSettingsData.ReadInteger("Fullscreen", defaultFullscreen) == 1);
        BuildGraphicsOptions();
        BuildResolutionOptions();
    }

    /// <summary>
    /// 恢复音量页签默认设置。
    /// </summary>
    public void ApplyVolumeDefaults()
    {
        view.masterVolumeSlider.value = 1f;
        view.statusText.text = "总音量已恢复为默认值。";
    }

    /// <summary>
    /// 恢复画面页签默认设置。
    /// </summary>
    public void ApplyDisplayDefaults()
    {
        int defaultPreset = GraphicsSettingsRuntime.DefaultQualityPresetIndex;
        int defaultAa = GraphicsSettingsRuntime.GetRecommendedAntiAliasingIndex(defaultPreset);
        view.fullscreenToggle.isOn = true;
        view.qualityDropdown.value = defaultPreset;
        view.frameRateDropdown.value = 2;
        view.vSyncToggle.isOn = true;
        view.antiAliasingDropdown.value = defaultAa;
        view.graphicsApiDropdown.value = 0;
        BuildResolutionOptions();

        for (int i = 0; i < availableResolutions.Count; i++)
        {
            if (availableResolutions[i].width == 1920 && availableResolutions[i].height == 1080)
            {
                view.resolutionDropdown.value = i;
                break;
            }
        }

        view.statusText.text = "画面设置已恢复为默认值。";
    }

    private void OnExternalVolumeChanged(float value)
    {
        if (view.masterVolumeSlider != null)
        {
            view.masterVolumeSlider.SetValueWithoutNotify(value);
        }

        UpdateVolumeValue(value);
    }

    private void OnMasterVolumeChanged(float value)
    {
        TryBindAudioService();
        if (volumeService != null)
        {
            volumeService.SetMasterVolume(value);
        }

        UpdateVolumeValue(value);
        NotifyAdjustment();
    }

    private void UpdateVolumeValue(float value)
    {
        view.masterVolumeValue.text = Mathf.RoundToInt(value * 100f) + "%";
        if (view.volumeIcon != null)
        {
            if (value <= 0f)
            {
                view.volumeIcon.sprite = owner.soundOffIcon;
                view.volumeIcon.color = new Color(1f, 1f, 1f, 0.7f);
            }
            else
            {
                view.volumeIcon.sprite = owner.soundOnIcon;
                view.volumeIcon.color = Color.white;
            }
        }
    }

    private void BuildGraphicsOptions()
    {
        view.qualityDropdown.ClearOptions();
        view.qualityDropdown.AddOptions(new List<string> { "低", "中", "高", "极高" });
        view.qualityDropdown.SetValueWithoutNotify(GraphicsSettingsRuntime.GetQualityPreset());
        view.qualityDropdown.RefreshShownValue();

        view.frameRateDropdown.ClearOptions();
        view.frameRateDropdown.AddOptions(new List<string> { "不限制", "30 帧", "60 帧", "90 帧", "120 帧", "144 帧" });
        view.frameRateDropdown.SetValueWithoutNotify(GraphicsSettingsRuntime.GetFrameRateIndex());
        view.frameRateDropdown.RefreshShownValue();

        view.vSyncToggle.SetIsOnWithoutNotify(GraphicsSettingsRuntime.GetVSync());

        view.antiAliasingDropdown.ClearOptions();
        view.antiAliasingDropdown.AddOptions(new List<string> { "关闭", "FXAA", "SMAA", "TAA" });
        view.antiAliasingDropdown.SetValueWithoutNotify(GraphicsSettingsRuntime.GetAntiAliasingIndex());
        view.antiAliasingDropdown.RefreshShownValue();

        view.graphicsApiDropdown.ClearOptions();
        view.graphicsApiDropdown.AddOptions(new List<string> { "微软图形接口 11", "微软图形接口 12" });
        view.graphicsApiDropdown.SetValueWithoutNotify(GraphicsSettingsRuntime.GetGraphicsApiPreference());
        view.graphicsApiDropdown.RefreshShownValue();
    }

    private void BuildResolutionOptions()
    {
        availableResolutions.Clear();
        HashSet<string> seen = new HashSet<string>();

        int[][] baseRes =
        {
            new[] { 1024, 768 },
            new[] { 1280, 720 },
            new[] { 1366, 768 },
            new[] { 1600, 900 },
            new[] { 1920, 1080 },
            new[] { 2560, 1440 }
        };

        foreach (int[] r in baseRes)
        {
            string key = r[0] + "×" + r[1];
            if (seen.Add(key))
            {
                availableResolutions.Add(new Resolution { width = r[0], height = r[1] });
            }
        }

        // 合并系统分辨率，过滤过小尺寸。
        foreach (Resolution resolution in Screen.resolutions)
        {
            if (resolution.width < 800 || resolution.height < 600)
            {
                continue;
            }

            string key = resolution.width + "×" + resolution.height;
            if (seen.Add(key))
            {
                availableResolutions.Add(resolution);
            }
        }

        availableResolutions.Sort((a, b) => (a.width * a.height).CompareTo(b.width * b.height));

        List<string> labels = new List<string>();
        int selected = 0;
        int savedWidth = GameSettingsData.ReadInteger("ResolutionWidth", 1920);
        int savedHeight = GameSettingsData.ReadInteger("ResolutionHeight", 1080);
        bool foundSaved = false;

        for (int i = 0; i < availableResolutions.Count; i++)
        {
            Resolution resolution = availableResolutions[i];
            labels.Add(resolution.width + " × " + resolution.height);
            if (resolution.width == savedWidth && resolution.height == savedHeight)
            {
                selected = i;
                foundSaved = true;
            }
        }

        // 如果保存的分辨率无效（如编辑器自由窗口尺寸），默认选 1920×1080。
        if (!foundSaved)
        {
            for (int i = 0; i < availableResolutions.Count; i++)
            {
                if (availableResolutions[i].width == 1920 && availableResolutions[i].height == 1080)
                {
                    selected = i;
                    break;
                }
            }
        }

        view.resolutionDropdown.ClearOptions();
        view.resolutionDropdown.AddOptions(labels);
        view.resolutionDropdown.SetValueWithoutNotify(selected);
        view.resolutionDropdown.RefreshShownValue();
    }

    private void OnResolutionChanged(int index)
    {
        if (index < 0 || index >= availableResolutions.Count)
        {
            return;
        }

        NotifyAdjustment();
        Resolution resolution = availableResolutions[index];
        SettingsApplicationAdapter.ModifyResolution(resolution.width, resolution.height, view.fullscreenToggle.isOn, false);
        view.statusText.text = "分辨率已切换为 " + resolution.width + " × " + resolution.height;
    }

    private void OnFullscreenChanged(bool fullscreen)
    {
        NotifyAdjustment();
        SettingsApplicationAdapter.ModifyFullScreen(fullscreen);
        if (fullscreen)
        {
            view.statusText.text = "已切换为全屏显示。";
        }
        else
        {
            view.statusText.text = "已切换为窗口显示。";
        }
    }

    private void OnQualityChanged(int index)
    {
        NotifyAdjustment();
        GraphicsSettingsRuntime.SetQualityPreset(index);
        view.antiAliasingDropdown.SetValueWithoutNotify(GraphicsSettingsRuntime.GetAntiAliasingIndex());
        view.antiAliasingDropdown.RefreshShownValue();
        view.statusText.text = "画质预设已切换为" + view.qualityDropdown.options[index].text + "。";
    }

    private void OnFrameRateChanged(int index)
    {
        NotifyAdjustment();
        GraphicsSettingsRuntime.SetFrameRateIndex(index);
        if (view.vSyncToggle.isOn)
        {
            view.statusText.text = "帧率上限已保存；关闭垂直同步后生效。";
        }
        else
        {
            view.statusText.text = "帧率上限已切换为" + view.frameRateDropdown.options[index].text + "。";
        }
    }

    private void OnVSyncChanged(bool enabled)
    {
        NotifyAdjustment();
        GraphicsSettingsRuntime.SetVSync(enabled);
        if (enabled)
        {
            view.statusText.text = "垂直同步已开启，帧率将跟随显示器刷新率。";
        }
        else
        {
            view.statusText.text = "垂直同步已关闭，已使用所选帧率上限。";
        }
    }

    private void OnAntiAliasingChanged(int index)
    {
        NotifyAdjustment();
        GraphicsSettingsRuntime.SetAntiAliasingIndex(index);
        view.statusText.text = "抗锯齿已切换为" + view.antiAliasingDropdown.options[index].text + "。";
    }

    private void OnGraphicsApiChanged(int index)
    {
        NotifyAdjustment();
        GraphicsSettingsRuntime.SetGraphicsApiPreference(index);
        if (GraphicsSettingsRuntime.IsPreferredGraphicsApiActive())
        {
            view.statusText.text = "当前已经使用所选图形接口。";
        }
        else
        {
            view.statusText.text = "图形接口选择已保存，将在下次启动时自动重启一次后生效。";
        }
    }

    private void NotifyAdjustment()
    {
        if (playSettingAdjustment != null)
        {
            playSettingAdjustment.Invoke();
        }
    }
}
