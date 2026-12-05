using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// 音频事件库：集中管理所有音效事件，通过事件名称索引
/// 业务脚本通过事件名称从此库查找对应的 AudioEventData
/// </summary>
[CreateAssetMenu(fileName = "AudioLibrary", menuName = "音频/事件库")]
public class AudioLibrary : ScriptableObject
{
    [System.Serializable]
    public class Entry
    {
        /// <summary>事件名称（业务脚本通过此名称查找）。</summary>
        [Tooltip("事件名称（业务脚本通过此名称查找）")]
        public string name;
        [Tooltip("对应的音效事件数据")]
        public AudioEventData eventData;
    }

    [Header("事件列表")]
    [Tooltip("所有音效事件条目")]
    public List<Entry> entries = new List<Entry>();
    // 运行时查找字典
    private Dictionary<string, AudioEventData> lookup;
    /// <summary>
    /// 初始化查找字典
    /// </summary>
    public void Initialize()
    {
        lookup = new Dictionary<string, AudioEventData>();
        if (entries == null)
        {
            return;
        }

        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry == null || string.IsNullOrEmpty(entry.name) || entry.eventData == null)
            {
                continue;
            }

            if (!lookup.ContainsKey(entry.name))
            {
                lookup[entry.name] = entry.eventData;
            }
        }
    }

    /// <summary>
    /// 重置库内所有事件的运行时状态，避免播放模式重启后沿用旧冷却时间和并发计数。
    /// </summary>
    public void ResetRuntimeState()
    {
        if (entries == null)
        {
            return;
        }

        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i] != null && entries[i].eventData != null)
            {
                entries[i].eventData.ResetState();
            }
        }
    }

    /// <summary>
    /// 根据事件名称查找音效事件数据
    /// </summary>
    public AudioEventData GetEvent(string eventName)
    {
        if (string.IsNullOrEmpty(eventName))
        {
            return null;
        }

        if (lookup == null)
        {
            Initialize();
        }

        lookup.TryGetValue(eventName, out AudioEventData /* 当前音频事件配置。 */ data);
        return data;
    }

    /// <summary>
    /// 检查是否包含指定事件
    /// </summary>
    public bool HasEvent(string eventName)
    {
        return GetEvent(eventName) != null;
    }
}
