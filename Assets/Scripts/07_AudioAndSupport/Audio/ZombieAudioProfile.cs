using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// 敌人语音类型枚举
/// </summary>
public enum ZombieVoiceType
{
    Attack,
    Bite,
    ChargedAttack,
    Hurt,
    Headshot,
    LimbHit,
    Pain,
    Death,
    Choke,
    Gory,
    Idle,
    Grunt,
    Throat,
    Breathing,
    Detection,
    Scream,
    Locomotion,
    Ground,
    Vomit,
    Laugh,
    Reaction,
    Eating,
    Word
}

/// <summary>
/// 敌人语音配置：按语音类型映射到音效事件
/// 替代原 ZombieAudioConfig 的 AudioClip[] 数组方式
/// </summary>
[CreateAssetMenu(fileName = "ZombieAudioProfile", menuName = "音频/敌人语音配置")]
public class ZombieAudioProfile : ScriptableObject
{
    [System.Serializable]
    public class VoiceEntry
    {
        [Tooltip("语音类型")]
        public ZombieVoiceType voiceType;
        [Tooltip("对应的音效事件数据")]
        public AudioEventData eventData;
    }

    /// <summary>按语音类型配置的音效事件。</summary>
    [Header("语音列表")]
    [Tooltip("一次租用固定使用一组身份，留空时保持原有语音选择")]
    public string[] reactionBanks = new string[0];

    [Tooltip("按语音类型配置的音效事件")]
    public List<VoiceEntry> voices = new List<VoiceEntry>();
    // 运行时查找字典
    private Dictionary<ZombieVoiceType, AudioEventData> lookup;
    /// <summary>
    /// 初始化查找字典
    /// </summary>
    public void Initialize()
    {
        lookup = new Dictionary<ZombieVoiceType, AudioEventData>();
        if (voices == null)
        {
            return;
        }

        for (int i = 0; i < voices.Count; i++)
        {
            var entry = voices[i];
            if (entry == null || entry.eventData == null)
            {
                continue;
            }

            if (!lookup.ContainsKey(entry.voiceType))
            {
                lookup[entry.voiceType] = entry.eventData;
            }
        }
    }

    /// <summary>
    /// 根据语音类型查找音效事件
    /// </summary>
    public AudioEventData GetEvent(ZombieVoiceType voiceType)
    {
        if (lookup == null)
        {
            Initialize();
        }

        lookup.TryGetValue(voiceType, out AudioEventData /* 当前音频事件配置。 */ data);
        return data;
    }
}
