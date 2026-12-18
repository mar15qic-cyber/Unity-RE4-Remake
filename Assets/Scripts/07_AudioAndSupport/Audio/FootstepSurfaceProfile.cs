using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// 地表类型枚举
/// </summary>
public enum SurfaceType
{
    Concrete,
    Grass,
    Sand,
    Snow,
    Wood,
    Water,
    Mud,
    Default,
    Metal
}

/// <summary>
/// 脚步地表音效配置：按地表类型映射走路和跑步音效事件
/// 替代 FootstepController 中硬编码的 AudioClip[] 数组
/// </summary>
[CreateAssetMenu(fileName = "FootstepSurfaceProfile", menuName = "音频/脚步地表配置")]
public class FootstepSurfaceProfile : ScriptableObject
{
    [System.Serializable]
    public class SurfaceEntry
    {
        [Tooltip("地表类型")]
        public SurfaceType surfaceType;
        [Tooltip("走路音效事件")]
        public AudioEventData walkEvent;
        [Tooltip("跑步音效事件")]
        public AudioEventData runEvent;
        [Tooltip("冲刺专用事件，未配置时沿用跑步")]
        public AudioEventData sprintEvent;
        [Tooltip("蹲行音效事件，空时使用该地表的走路声")]
        public AudioEventData crouchEvent;
    }

    /// <summary>按地表类型配置的脚步音效事件。</summary>
    [Header("地表音效列表")]
    [Tooltip("按地表类型配置的脚步音效事件")]
    public List<SurfaceEntry> surfaces = new List<SurfaceEntry>();
    /// <summary>未匹配到特定地表时使用的走路音效。</summary>
    [Header("默认音效")]
    [Tooltip("未匹配到特定地表时使用的走路音效")]
    public AudioEventData defaultWalkEvent;
    /// <summary>未匹配到特定地表时使用的跑步音效。</summary>
    [Tooltip("未匹配到特定地表时使用的跑步音效")]
    public AudioEventData defaultRunEvent;
    // 运行时查找字典
    private Dictionary<SurfaceType, SurfaceEntry> lookup;
    /// <summary>
    /// 初始化查找字典
    /// </summary>
    public void Initialize()
    {
        lookup = new Dictionary<SurfaceType, SurfaceEntry>();
        if (surfaces == null)
        {
            return;
        }

        for (int i = 0; i < surfaces.Count; i++)
        {
            var entry = surfaces[i];
            if (entry == null)
            {
                continue;
            }

            if (!lookup.ContainsKey(entry.surfaceType))
            {
                lookup[entry.surfaceType] = entry;
            }
        }
    }

    /// <summary>
    /// 获取走路音效事件
    /// </summary>
    public AudioEventData GetWalkEvent(SurfaceType surfaceType)
    {
        if (lookup == null)
        {
            Initialize();
        }

        if (lookup.TryGetValue(surfaceType, out SurfaceEntry /* 当前表面入口。 */ entry))
        {
            return entry.walkEvent;
        }

        return defaultWalkEvent;
    }

    /// <summary>
    /// 获取跑步音效事件
    /// </summary>
    public AudioEventData GetCrouchEvent(SurfaceType surfaceType)
    {
        if (lookup == null)
        {
            Initialize();
        }

        if (lookup.TryGetValue(surfaceType, out SurfaceEntry entry) && entry.crouchEvent != null)
        {
            return entry.crouchEvent;
        }

        return GetWalkEvent(surfaceType);
    }

    public AudioEventData GetRunEvent(SurfaceType surfaceType)
    {
        return GetRunEvent(surfaceType, false);
    }

    public AudioEventData GetRunEvent(SurfaceType surfaceType, bool sprint)
    {
        if (lookup == null)
        {
            Initialize();
        }

        if (lookup.TryGetValue(surfaceType, out SurfaceEntry /* 当前表面入口。 */ entry))
        {
            if (sprint && entry.sprintEvent != null)
            {
                return entry.sprintEvent;
            }
            return entry.runEvent;
        }

        return defaultRunEvent;
    }
}
