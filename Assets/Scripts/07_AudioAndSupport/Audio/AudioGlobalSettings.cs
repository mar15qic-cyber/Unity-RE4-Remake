using UnityEngine;
using UnityEngine.Audio;

/// <summary>
/// 全局音频设置：对象池容量、混音器引用等全局配置
/// </summary>
[CreateAssetMenu(fileName = "AudioGlobalSettings", menuName = "音频/全局设置")]
public class AudioGlobalSettings : ScriptableObject
{
    /// <summary>三维音源对象池初始容量。</summary>
    [Header("对象池")]
    [Range(4, 64)]
    [Tooltip("三维音源对象池初始容量")]
    public int poolInitialSize = 16;
    /// <summary>三维音源对象池最大扩展数量。</summary>
    [Range(8, 128)]
    [Tooltip("三维音源对象池最大扩展数量")]
    public int poolMaxSize = 64;
    [Header("混音器")]
    [Tooltip("主混音器资产")]
    public AudioMixer masterMixer;
    [Header("混音分组路径")]
    [Tooltip("总音量分组路径")]
    public string masterGroupPath = "Master";
    [Tooltip("背景音乐分组路径")]
    public string bgmGroupPath = "Master/背景音乐";
    [Tooltip("环境声音分组路径")]
    public string ambientGroupPath = "Master/环境声音";
    [Tooltip("武器声音分组路径")]
    public string weaponGroupPath = "Master/武器声音";
    [Tooltip("玩家声音分组路径")]
    public string playerGroupPath = "Master/玩家声音";
    [Tooltip("敌人声音分组路径")]
    public string enemyGroupPath = "Master/敌人声音";
    [Tooltip("脚步声音分组路径")]
    public string footstepGroupPath = "Master/脚步声音";
    [Tooltip("界面声音分组路径")]
    public string uiGroupPath = "Master/界面声音";
    [Header("混音器参数名")]
    [Tooltip("总音量参数名")]
    public string masterVolumeParam = "MasterVolume";
    [Tooltip("背景音乐音量参数名")]
    public string bgmVolumeParam = "BGMVolume";
    [Tooltip("环境声音音量参数名")]
    public string ambientVolumeParam = "AmbientVolume";
    [Tooltip("通用音效音量参数名")]
    public string sfxVolumeParam = "SFXVolume";
    [Tooltip("武器声音音量参数名")]
    public string weaponVolumeParam = "WeaponVolume";
    [Tooltip("玩家声音音量参数名")]
    public string playerVolumeParam = "PlayerVolume";
    [Tooltip("敌人声音音量参数名")]
    public string enemyVolumeParam = "EnemyVolume";
    [Tooltip("脚步声音音量参数名")]
    public string footstepVolumeParam = "FootstepVolume";
    [Tooltip("界面声音音量参数名")]
    public string uiVolumeParam = "UIVolume";
    /// <summary>是否在启动时自动播放背景音乐。</summary>
    [Header("背景音乐")]
    [Tooltip("是否在启动时自动播放背景音乐")]
    public bool autoPlayBGM = false;
    /// <summary>自动播放的背景音乐事件。</summary>
    [Tooltip("自动播放的背景音乐事件")]
    public AudioEventData bgmEvent;
    /// <summary>背景音乐淡入时间（秒）。</summary>
    [Tooltip("背景音乐淡入时间（秒）")]
    public float bgmFadeInDuration = 1f;
    /// <summary>背景音乐淡出时间（秒）。</summary>
    [Tooltip("背景音乐淡出时间（秒）")]
    public float bgmFadeOutDuration = 1f;
}
