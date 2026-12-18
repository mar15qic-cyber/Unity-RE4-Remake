using System;
using UnityEngine;

/// <summary>
/// 武器动作状态机标记的计时基准模式。
/// </summary>
public enum WeaponActionMarkerTimingMode
{
    /// <summary>按动画归一化时间（0~1，循环动作可超过 1）配置。</summary>
    NormalizedTime = 0,
    /// <summary>按源动画片段帧号与总帧数配置。</summary>
    SourceFrame = 1
}

/// <summary>
/// 武器动作标记的适用武器过滤条件（用于共享 BlendTree 状态，避免不同武器互相串扰）。
/// </summary>
public enum WeaponActionMarkerFilter
{
    /// <summary>任意武器均生效。</summary>
    Any = 0,
    /// <summary>仅手枪生效。</summary>
    Pistol = 1,
    /// <summary>仅步枪（如 CQBR）生效。</summary>
    Rifle = 2,
    /// <summary>仅霰弹枪（如 W870）生效。</summary>
    Shotgun = 3,
    /// <summary>仅小刀生效。</summary>
    Knife = 4,
    /// <summary>仅长枪（步枪或霰弹枪）生效。</summary>
    LongGunOnly = 5,
    /// <summary>仅非步枪武器生效（用于共享混合树状态的通用回退）。</summary>
    NonRifle = 6
}

/// <summary>
/// 武器动作状态机派发的强类型语义标记种类。
/// </summary>
public enum WeaponActionTimelineMarkerKind
{
    HolsterVisualCommit = 0,
    EquipVisualReveal = 1,
    RifleBackHideBeforeReveal = 2,
    LongGunSupportHandGrip = 3,
    MagazineDetached = 4,
    MagazineAttached = 5,
    ReloadMechanism = 6,
    EquipSettled = 7,
    ShellInsert = 8,
    StageAdvance = 9,
    ReloadFireInterruptLock = 10,
    ReloadFireInterruptUnlock = 11,
    ReloadEmptyFireReady = 12,
    ThrowableRelease = 13
}

/// <summary>
/// 配置在 Animator State 的 WeaponActionSMB 上的单条语义时间标记。
/// </summary>
[Serializable]
public struct WeaponActionTimelineMarker
{
    [Tooltip("到达该时间点时向外派发的语义标记类型")]
    public WeaponActionTimelineMarkerKind markerKind;

    [Tooltip("按归一化时间或按源动画帧号配置")]
    public WeaponActionMarkerTimingMode timingMode;

    [Range(0f, 1f)]
    [Tooltip("归一化时间阈值（当计时模式为 NormalizedTime 时使用）")]
    public float normalizedTime;

    [Min(0)]
    [Tooltip("源动画触发帧号（当计时模式为 SourceFrame 时使用）")]
    public int triggerFrame;

    [Min(1)]
    [Tooltip("源动画总帧数（当计时模式为 SourceFrame 时使用）")]
    public int totalFrames;

    [Tooltip("半帧取整容差偏移（例如 0.501 或 0.5），与物理步采样边界保持一致")]
    public float frameRoundingOffset;

    [Tooltip("仅循环状态（如霰弹枪逐发插弹）开启：每一圈按累计圈数重复触发")]
    public bool repeatPerLoop;

    [Tooltip("限制该标记仅在特定武器类型下生效")]
    public WeaponActionMarkerFilter weaponFilter;

    /// <summary>
    /// 判断指定播放进度（可含循环圈数）是否已到达第 loopIndex 次触发阈值。
    /// </summary>
    public bool IsReached(float progress, int loopIndex)
    {
        if (loopIndex < 0)
        {
            return false;
        }

        if (timingMode == WeaponActionMarkerTimingMode.SourceFrame)
        {
            int safeTotal = 1;
            if (totalFrames > 0)
            {
                safeTotal = totalFrames;
            }

            float framePosition = progress * safeTotal + frameRoundingOffset;
            float targetFrame = triggerFrame + (float)safeTotal * loopIndex;
            return framePosition >= targetFrame;
        }

        return progress >= normalizedTime + loopIndex;
    }

    /// <summary>
    /// 计算第 loopIndex 次触发对应的累计归一化进度，用于跨圈统一按时间先后排序派发。
    /// </summary>
    public float GetTriggerProgress(int loopIndex)
    {
        if (timingMode == WeaponActionMarkerTimingMode.SourceFrame)
        {
            int safeTotal = 1;
            if (totalFrames > 0)
            {
                safeTotal = totalFrames;
            }

            return (triggerFrame - frameRoundingOffset) / safeTotal + loopIndex;
        }

        return normalizedTime + loopIndex;
    }

    /// <summary>
    /// 构造按源帧号触发的标记配置。
    /// </summary>
    public static WeaponActionTimelineMarker FromFrame(
        WeaponActionTimelineMarkerKind kind,
        int frame,
        int framesTotal,
        float roundingOffset = 0f,
        bool repeat = false,
        WeaponActionMarkerFilter filter = WeaponActionMarkerFilter.Any)
    {
        return new WeaponActionTimelineMarker
        {
            markerKind = kind,
            timingMode = WeaponActionMarkerTimingMode.SourceFrame,
            normalizedTime = 0f,
            triggerFrame = frame,
            totalFrames = framesTotal,
            frameRoundingOffset = roundingOffset,
            repeatPerLoop = repeat,
            weaponFilter = filter
        };
    }

    /// <summary>
    /// 构造按归一化时间触发的标记配置。
    /// </summary>
    public static WeaponActionTimelineMarker FromNormalized(
        WeaponActionTimelineMarkerKind kind,
        float normTime,
        bool repeat = false,
        WeaponActionMarkerFilter filter = WeaponActionMarkerFilter.Any)
    {
        return new WeaponActionTimelineMarker
        {
            markerKind = kind,
            timingMode = WeaponActionMarkerTimingMode.NormalizedTime,
            normalizedTime = normTime,
            triggerFrame = 0,
            totalFrames = 1,
            frameRoundingOffset = 0f,
            repeatPerLoop = repeat,
            weaponFilter = filter
        };
    }
}
