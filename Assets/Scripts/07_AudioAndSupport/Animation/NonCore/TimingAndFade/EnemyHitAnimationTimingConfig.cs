using System;

/// <summary>
/// 敌人受击与跪地源片段帧配置项。所有帧号均以 60fps 源片（含非零起始偏置后的本地帧）为准。
/// </summary>
public readonly struct EnemyHitTimingEntry
{
    /// <summary>源片段总帧数（相对源起点的有效长度）。</summary>
    public readonly int totalFrames;

    /// <summary>原始 MOT 起始帧偏置（例如 B04 0650 为 1、0651 为 2）。</summary>
    public readonly int sourceStartFrame;

    /// <summary>体术可触发窗起始帧；无体术窗取 -1。</summary>
    public readonly int bodyTechOpenFrame;

    /// <summary>体术可触发窗结束帧；无体术窗取 -1。</summary>
    public readonly int bodyTechCloseFrame;

    /// <summary>自然恢复尾段允许向追击或待机平滑淡出的源帧。</summary>
    public readonly int recoveryBlendFrame;

    public EnemyHitTimingEntry(int totalFrames, int sourceStartFrame, int bodyTechOpenFrame, int bodyTechCloseFrame, int recoveryBlendFrame)
    {
        this.totalFrames = totalFrames;
        this.sourceStartFrame = sourceStartFrame;
        this.bodyTechOpenFrame = bodyTechOpenFrame;
        this.bodyTechCloseFrame = bodyTechCloseFrame;
        this.recoveryBlendFrame = recoveryBlendFrame;
    }
}

/// <summary>
/// 敌人第一类与第二类受击／弹反／跪地源帧时序表（动画非核心配置）。
/// </summary>
public static class EnemyHitAnimationTimingConfig
{
    /// <summary>
    /// 解析电锯男左／右跪地处的体术源帧窗口（基于完整源片 290f 与 238f）。
    /// </summary>
    public static void GetSalvadorKneelWindow(bool isRightSide, out int totalFrames, out int openFrame, out int closeFrame)
    {
        if (isRightSide)
        {
            totalFrames = 238;
            openFrame = 22;
            closeFrame = 180;
            return;
        }

        totalFrames = 290;
        openFrame = 26;
        closeFrame = 214;
    }

    /// <summary>
    /// 按受击/弹反动画代号或名称查询完整源帧信息。
    /// </summary>
    public static bool TryGetByName(string clipName, out EnemyHitTimingEntry entry)
    {
        if (string.IsNullOrEmpty(clipName))
        {
            entry = default;
            return false;
        }

        if (clipName.IndexOf("0650", StringComparison.Ordinal) >= 0 && clipName.IndexOf("1st_com", StringComparison.Ordinal) >= 0)
        {
            entry = new EnemyHitTimingEntry(295, 1, 9, 160, 260);
            return true;
        }

        if (clipName.IndexOf("0651", StringComparison.Ordinal) >= 0 && clipName.IndexOf("1st_com", StringComparison.Ordinal) >= 0)
        {
            entry = new EnemyHitTimingEntry(239, 2, 12, 130, 210);
            return true;
        }

        if (clipName.IndexOf("0652", StringComparison.Ordinal) >= 0 && clipName.IndexOf("1st_com", StringComparison.Ordinal) >= 0)
        {
            entry = new EnemyHitTimingEntry(347, 0, -1, -1, 315);
            return true;
        }

        if (clipName.IndexOf("0650", StringComparison.Ordinal) >= 0 && clipName.IndexOf("0th_com", StringComparison.Ordinal) >= 0)
        {
            entry = new EnemyHitTimingEntry(253, 0, 10, 161, 225);
            return true;
        }

        if (clipName.IndexOf("0651", StringComparison.Ordinal) >= 0 && clipName.IndexOf("0th_com", StringComparison.Ordinal) >= 0)
        {
            entry = new EnemyHitTimingEntry(208, 0, 14, 148, 185);
            return true;
        }

        if (clipName.IndexOf("0420", StringComparison.Ordinal) >= 0 && clipName.IndexOf("Salvador", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            entry = new EnemyHitTimingEntry(290, 0, 26, 214, 224);
            return true;
        }

        if (clipName.IndexOf("0520", StringComparison.Ordinal) >= 0 && clipName.IndexOf("Salvador", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            entry = new EnemyHitTimingEntry(238, 0, 22, 180, 190);
            return true;
        }

        if (clipName.IndexOf("Salvador", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            if (clipName.IndexOf("0100", StringComparison.Ordinal) >= 0)
            {
                entry = new EnemyHitTimingEntry(231, 0, -1, -1, 72);
                return true;
            }
            if (clipName.IndexOf("0101", StringComparison.Ordinal) >= 0)
            {
                int recovery = 78;
                if (clipName.IndexOf("Heavy_Left", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    recovery = 82;
                }
                entry = new EnemyHitTimingEntry(180, 0, -1, -1, recovery);
                return true;
            }
            if (clipName.IndexOf("0102", StringComparison.Ordinal) >= 0)
            {
                entry = new EnemyHitTimingEntry(140, 0, -1, -1, 74);
                return true;
            }
            if (clipName.IndexOf("0110", StringComparison.Ordinal) >= 0)
            {
                entry = new EnemyHitTimingEntry(249, 0, -1, -1, 108);
                return true;
            }
            if (clipName.IndexOf("0130", StringComparison.Ordinal) >= 0)
            {
                entry = new EnemyHitTimingEntry(183, 0, -1, -1, 88);
                return true;
            }
            if (clipName.IndexOf("0000_damage", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                entry = new EnemyHitTimingEntry(361, 0, -1, -1, 96);
                return true;
            }
            if (clipName.IndexOf("0400", StringComparison.Ordinal) >= 0)
            {
                entry = new EnemyHitTimingEntry(221, 0, -1, -1, 65);
                return true;
            }
            if (clipName.IndexOf("0500", StringComparison.Ordinal) >= 0)
            {
                entry = new EnemyHitTimingEntry(214, 0, -1, -1, 82);
                return true;
            }
        }

        entry = default;
        return false;
    }
}
