using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 音频设置与混音器参数映射模块，独占分类音量缓存、PlayerPrefs 读写键、
/// 混音器参数可用性缓存与缺失参数告警去重。不持有音源对象池或播放句柄状态。
/// </summary>
internal sealed class AudioVolumeSettingsModule
{
    private static readonly string[] categoryVolumeKeys =
    {
        "MasterVolume", "SFX_Volume", "BGM_Volume", "AmbientVolume",
        "WeaponVolume", "PlayerVolume", "EnemyVolume", "FootstepVolume", "UIVolume"
    };

    private readonly float[] cachedCategoryVolumes = new float[categoryVolumeKeys.Length];
    private readonly HashSet<string> warnedMissingMixerParameters = new HashSet<string>();
    private readonly HashSet<string> availableMixerParameters = new HashSet<string>();

    internal int CachedCategoryCount => cachedCategoryVolumes.Length;

    internal AudioVolumeSettingsModule()
    {
        for (int index = 0; index < cachedCategoryVolumes.Length; index++)
        {
            if (index == (int)AudioCategory.BGM)
            {
                cachedCategoryVolumes[index] = 0.8f;
            }
            else
            {
                cachedCategoryVolumes[index] = 1f;
            }
        }
    }

    internal float GetCategoryVolume(AudioCategory category)
    {
        int index = (int)category;
        if (index >= 0 && index < cachedCategoryVolumes.Length)
        {
            return cachedCategoryVolumes[index];
        }

        return 1f;
    }

    internal void LoadAndApplyVolumes(
        AudioGlobalSettings settings,
        AudioSource bgmSource,
        float currentBgmTargetVolume,
        Action<float> onMasterVolumeChanged,
        Action<AudioCategory, float> onCategoryVolumeChanged,
        Action<AudioCategory> onRefreshFallbackActiveVolumes,
        out float masterOut,
        out float bgmOut,
        out float sfxOut)
    {
        for (int index = 0; index < categoryVolumeKeys.Length; index++)
        {
            float defaultVolume = 1f;
            if (index == (int)AudioCategory.BGM)
            {
                defaultVolume = 0.8f;
            }

            cachedCategoryVolumes[index] = PlayerPrefs.GetFloat(categoryVolumeKeys[index], defaultVolume);
        }

        masterOut = GetCategoryVolume(AudioCategory.Master);
        bgmOut = GetCategoryVolume(AudioCategory.BGM);
        sfxOut = GetCategoryVolume(AudioCategory.SFX);

        if (settings != null && settings.masterMixer != null)
        {
            SetMasterVolume(masterOut, settings, bgmSource, currentBgmTargetVolume, onMasterVolumeChanged);
            for (int index = 1; index < cachedCategoryVolumes.Length; index++)
            {
                SetCategoryVolume(
                    (AudioCategory)index,
                    cachedCategoryVolumes[index],
                    settings,
                    bgmSource,
                    currentBgmTargetVolume,
                    onMasterVolumeChanged,
                    onCategoryVolumeChanged,
                    onRefreshFallbackActiveVolumes);
            }
        }
        else
        {
            // 无混音器回退
            AudioListener.volume = masterOut;
            if (bgmSource != null)
            {
                bgmSource.volume = bgmOut;
            }
        }
    }

    internal void SetMasterVolume(
        float value,
        AudioGlobalSettings settings,
        AudioSource bgmSource,
        float currentBgmTargetVolume,
        Action<float> onMasterVolumeChanged)
    {
        value = Mathf.Clamp01(value);
        cachedCategoryVolumes[(int)AudioCategory.Master] = value;
        PlayerPrefs.SetFloat(categoryVolumeKeys[(int)AudioCategory.Master], value);

        bool mixerApplied = false;
        if (settings != null && settings.masterMixer != null)
        {
            float db;
            if (value <= 0.0001f)
            {
                db = -80f;
            }
            else
            {
                db = Mathf.Log10(value) * 20f;
            }

            string param;
            if (string.IsNullOrEmpty(settings.masterVolumeParam))
            {
                param = "MasterVolume";
            }
            else
            {
                param = settings.masterVolumeParam;
            }

            mixerApplied = settings.masterMixer.SetFloat(param, db);
            WarnMissingMixerParameter(param, mixerApplied);
            if (mixerApplied)
            {
                availableMixerParameters.Add(param);
            }
        }

        if (!mixerApplied)
        {
            // 混音器缺少参数时使用 AudioListener.volume 作为可靠回退
            AudioListener.volume = value;
            if (bgmSource != null)
            {
                bgmSource.volume = currentBgmTargetVolume * GetCategoryVolume(AudioCategory.BGM);
            }
        }
        else
        {
            // 混音器已经承担总音量，避免与 AudioListener 重复衰减
            AudioListener.volume = 1f;
        }

        if (onMasterVolumeChanged != null)
        {
            onMasterVolumeChanged.Invoke(value);
        }
    }

    internal void SetCategoryVolume(
        AudioCategory category,
        float value,
        AudioGlobalSettings settings,
        AudioSource bgmSource,
        float currentBgmTargetVolume,
        Action<float> onMasterVolumeChanged,
        Action<AudioCategory, float> onCategoryVolumeChanged,
        Action<AudioCategory> onRefreshFallbackActiveVolumes)
    {
        value = Mathf.Clamp01(value);
        if (category == AudioCategory.Master)
        {
            SetMasterVolume(value, settings, bgmSource, currentBgmTargetVolume, onMasterVolumeChanged);
            if (onCategoryVolumeChanged != null)
            {
                onCategoryVolumeChanged.Invoke(category, value);
            }

            return;
        }

        int volumeIndex = (int)category;
        string prefsKey = "SFXVolume";
        if (volumeIndex >= 0 && volumeIndex < cachedCategoryVolumes.Length)
        {
            cachedCategoryVolumes[volumeIndex] = value;
            prefsKey = categoryVolumeKeys[volumeIndex];
        }

        PlayerPrefs.SetFloat(prefsKey, value);
        bool mixerApplied = false;
        if (settings != null && settings.masterMixer != null)
        {
            string param = GetVolumeParameter(settings, category);
            float db;
            if (value <= 0.0001f)
            {
                db = -80f;
            }
            else
            {
                db = Mathf.Log10(value) * 20f;
            }

            mixerApplied = settings.masterMixer.SetFloat(param, db);
            WarnMissingMixerParameter(param, mixerApplied);
            if (mixerApplied)
            {
                availableMixerParameters.Add(param);
            }
        }

        if (!mixerApplied)
        {
            // 无混音器或参数缺失时应用可见的回退音量
            if (category == AudioCategory.BGM && bgmSource != null)
            {
                bgmSource.volume = currentBgmTargetVolume * value;
            }
        }

        if (onCategoryVolumeChanged != null)
        {
            onCategoryVolumeChanged.Invoke(category, value);
        }

        if (onRefreshFallbackActiveVolumes != null)
        {
            onRefreshFallbackActiveVolumes.Invoke(category);
        }
    }

    internal void SaveVolumeSettings()
    {
        PlayerPrefs.Save();
    }

    internal string GetVolumeParameter(AudioGlobalSettings settings, AudioCategory category)
    {
        if (settings == null)
        {
            return string.Empty;
        }

        string resolvedParam;
        switch (category)
        {
            case AudioCategory.Master:
            {
                if (string.IsNullOrEmpty(settings.masterVolumeParam))
                {
                    resolvedParam = "MasterVolume";
                }
                else
                {
                    resolvedParam = settings.masterVolumeParam;
                }

                break;
            }

            case AudioCategory.BGM:
            {
                if (string.IsNullOrEmpty(settings.bgmVolumeParam))
                {
                    resolvedParam = "BGMVolume";
                }
                else
                {
                    resolvedParam = settings.bgmVolumeParam;
                }

                break;
            }

            case AudioCategory.SFX:
            {
                if (string.IsNullOrEmpty(settings.sfxVolumeParam))
                {
                    resolvedParam = "SFXVolume";
                }
                else
                {
                    resolvedParam = settings.sfxVolumeParam;
                }

                break;
            }

            case AudioCategory.Ambient:
            {
                if (string.IsNullOrEmpty(settings.ambientVolumeParam))
                {
                    resolvedParam = "AmbientVolume";
                }
                else
                {
                    resolvedParam = settings.ambientVolumeParam;
                }

                break;
            }

            case AudioCategory.Weapon:
            {
                if (string.IsNullOrEmpty(settings.weaponVolumeParam))
                {
                    resolvedParam = "WeaponVolume";
                }
                else
                {
                    resolvedParam = settings.weaponVolumeParam;
                }

                break;
            }

            case AudioCategory.Player:
            {
                if (string.IsNullOrEmpty(settings.playerVolumeParam))
                {
                    resolvedParam = "PlayerVolume";
                }
                else
                {
                    resolvedParam = settings.playerVolumeParam;
                }

                break;
            }

            case AudioCategory.Enemy:
            {
                if (string.IsNullOrEmpty(settings.enemyVolumeParam))
                {
                    resolvedParam = "EnemyVolume";
                }
                else
                {
                    resolvedParam = settings.enemyVolumeParam;
                }

                break;
            }

            case AudioCategory.Footstep:
            {
                if (string.IsNullOrEmpty(settings.footstepVolumeParam))
                {
                    resolvedParam = "FootstepVolume";
                }
                else
                {
                    resolvedParam = settings.footstepVolumeParam;
                }

                break;
            }

            case AudioCategory.UI:
            {
                if (string.IsNullOrEmpty(settings.uiVolumeParam))
                {
                    resolvedParam = "UIVolume";
                }
                else
                {
                    resolvedParam = settings.uiVolumeParam;
                }

                break;
            }

            default:
            {
                resolvedParam = "SFXVolume";
                break;
            }
        }

        return resolvedParam;
    }

    internal bool IsMixerParameterAvailable(AudioGlobalSettings settings, AudioCategory category)
    {
        if (settings == null || settings.masterMixer == null)
        {
            return false;
        }

        string parameter = GetVolumeParameter(settings, category);
        if (string.IsNullOrEmpty(parameter))
        {
            return false;
        }

        if (availableMixerParameters.Contains(parameter))
        {
            return true;
        }

        bool available = settings.masterMixer.GetFloat(parameter, out _);
        WarnMissingMixerParameter(parameter, available);
        if (available)
        {
            availableMixerParameters.Add(parameter);
        }

        return available;
    }

    internal float GetSourceVolume(AudioGlobalSettings settings, AudioCategory category, float eventVolume)
    {
        if (settings == null || settings.masterMixer == null || !IsMixerParameterAvailable(settings, category))
        {
            return eventVolume * GetCategoryVolume(category);
        }

        return eventVolume;
    }

    internal void ResetMixerParameterCache()
    {
        warnedMissingMixerParameters.Clear();
        availableMixerParameters.Clear();
    }

    private void WarnMissingMixerParameter(string parameter, bool applied)
    {
        if (applied || string.IsNullOrEmpty(parameter) || warnedMissingMixerParameters.Contains(parameter))
        {
            return;
        }

        warnedMissingMixerParameters.Add(parameter);
        Debug.LogWarning($"[音频] 混音器未暴露音量参数“{parameter}”，已使用回退路径。请检查混音器资产。");
    }
}
