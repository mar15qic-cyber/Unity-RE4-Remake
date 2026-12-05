using System;

/// <summary>
/// 音量服务接口：界面模块通过此接口控制音频音量
/// 界面模块不得直接访问 PlayerPrefs、AudioListener.volume 或 AudioMixer
/// </summary>
public interface IAudioVolumeService
{
    /// <summary>当前总音量（0~1）</summary>
    float MasterVolume { get; }

    /// <summary>总音量变化事件</summary>
    event Action<float> MasterVolumeChanged;
    /// <summary>设置总音量（0~1），立即生效</summary>
    void SetMasterVolume(float value);
    /// <summary>保存音量设置</summary>
    void SaveVolumeSettings();
    /// <summary>获取分类音量（0~1）</summary>
    float GetCategoryVolume(AudioCategory category);
    /// <summary>设置分类音量（0~1），立即生效</summary>
    void SetCategoryVolume(AudioCategory category, float value);
    /// <summary>分类音量变化事件</summary>
    event Action<AudioCategory, float> CategoryVolumeChanged;
}
