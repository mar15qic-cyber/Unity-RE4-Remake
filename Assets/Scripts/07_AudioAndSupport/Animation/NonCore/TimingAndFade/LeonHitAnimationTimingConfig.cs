using System;
using UnityEngine;

/// <summary>
/// 里昂受击源片段帧配置项。区分僵直/移动释放帧与完整自然尾帧，不裁剪源片。
/// </summary>
public readonly struct LeonHitTimingEntry
{
    /// <summary>源片段总帧数（60fps）。</summary>
    public readonly int totalFrames;

    /// <summary>僵直锁结束并允许移动/操作接管恢复的源帧；非分离片段取与尾帧一致或接近尾段。</summary>
    public readonly int staggerReleaseFrame;

    /// <summary>是否允许在释放帧后由 Native Hit Upper 上身层续播恢复尾段。</summary>
    public readonly bool supportsUpperBodySplit;

    /// <summary>是否为不锁移动的轻受击反应。</summary>
    public readonly bool isLightFlinch;

    /// <summary>到达该帧后若已处于自然收尾态，则向基础/移动/待机平滑交接。</summary>
    public readonly int visualExitBlendStartFrame;

    public LeonHitTimingEntry(int totalFrames, int staggerReleaseFrame, bool supportsUpperBodySplit, bool isLightFlinch, int visualExitBlendStartFrame)
    {
        this.totalFrames = totalFrames;
        this.staggerReleaseFrame = staggerReleaseFrame;
        this.supportsUpperBodySplit = supportsUpperBodySplit;
        this.isLightFlinch = isLightFlinch;
        this.visualExitBlendStartFrame = visualExitBlendStartFrame;
    }
}

/// <summary>
/// 里昂第一类与第二类受击动作完整源帧时序表（动画非核心配置）。
/// </summary>
public static class LeonHitAnimationTimingConfig
{
    private const int DefaultStaggerReleaseFrame = 46;
    private const int DefaultCenterReleaseFrame = 42;
    private const int DefaultBackReleaseFrame = 44;

    /// <summary>
    /// 按片段名查询里昂受击源帧时序，绝不硬编码截断。
    /// </summary>
    public static bool TryGet(string clipName, LeonHitDirection direction, out LeonHitTimingEntry entry)
    {
        if (string.IsNullOrEmpty(clipName))
        {
            entry = default;
            return false;
        }

        // 轻度受击（均 120 帧 / 2.00 秒）：0100 左受击、0102 右受击、0104 正前受击、0106 背后受击。
        if (clipName.IndexOf("LeonDamage_0100", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            entry = new LeonHitTimingEntry(120, DefaultStaggerReleaseFrame, true, false, 104);
            return true;
        }

        if (clipName.IndexOf("LeonDamage_0102", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            entry = new LeonHitTimingEntry(120, DefaultStaggerReleaseFrame, true, false, 104);
            return true;
        }

        if (clipName.IndexOf("LeonDamage_0104", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            entry = new LeonHitTimingEntry(120, DefaultCenterReleaseFrame, true, false, 104);
            return true;
        }

        if (clipName.IndexOf("LeonDamage_0106", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            entry = new LeonHitTimingEntry(120, DefaultBackReleaseFrame, true, false, 104);
            return true;
        }

        // 中度受击：0110 左中受击(150f)、0112 右中受击(150f)、0114 正前中受击(150f)、0116 背中受击(160f)。
        if (clipName.IndexOf("LeonDamage_0110", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            entry = new LeonHitTimingEntry(150, 58, true, false, 133);
            return true;
        }

        if (clipName.IndexOf("LeonDamage_0112", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            entry = new LeonHitTimingEntry(150, 58, true, false, 133);
            return true;
        }

        if (clipName.IndexOf("LeonDamage_0114", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            entry = new LeonHitTimingEntry(150, 56, true, false, 133);
            return true;
        }

        if (clipName.IndexOf("LeonDamage_0116", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            entry = new LeonHitTimingEntry(160, 62, true, false, 143);
            return true;
        }

        int releaseFrame;
        if (direction == LeonHitDirection.Center)
        {
            releaseFrame = DefaultCenterReleaseFrame;
        }
        else if (direction == LeonHitDirection.Back)
        {
            releaseFrame = DefaultBackReleaseFrame;
        }
        else
        {
            releaseFrame = DefaultStaggerReleaseFrame;
        }

        entry = new LeonHitTimingEntry(0, releaseFrame, true, false, 0);
        return false;
    }

    /// <summary>
    /// 解析指定受击动画的完整播完触发秒数（按真实源帧尾段交接，配合退出混合完整演完，绝不提前腰斩）。
    /// </summary>
    public static float ResolveVisualExitSeconds(string clipName, float clipLengthSeconds)
    {
        if (clipLengthSeconds <= 0f)
        {
            return 0f;
        }

        if (TryGet(clipName, LeonHitDirection.Center, out LeonHitTimingEntry entry))
        {
            if (entry.visualExitBlendStartFrame > 0)
            {
                float blendStartSeconds = entry.visualExitBlendStartFrame / AnimationLayerFadeConfig.SourceFrameRate;
                if (clipLengthSeconds < blendStartSeconds)
                {
                    return clipLengthSeconds;
                }
                return blendStartSeconds;
            }
        }

        float exitReserve = AnimationLayerFadeConfig.FullBodyHitExitSeconds;
        float fallbackSeconds = Mathf.Max(0.15f, clipLengthSeconds - exitReserve);
        if (clipLengthSeconds < fallbackSeconds)
        {
            return clipLengthSeconds;
        }

        return fallbackSeconds;
    }
}
