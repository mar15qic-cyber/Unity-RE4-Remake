using System;
using System.Collections.Generic;
using UnityEngine;

namespace DlcMercenaries
{
    /// <summary>佣兵关卡单颗固定奖励宝珠点位定义。</summary>
    public readonly struct MercenaryOrbPlacementSpec
    {
        public readonly MercenaryOrbKind OrbKind;
        public readonly Vector3 ProbePosition;
        public readonly float BonusValue;

        public MercenaryOrbPlacementSpec(MercenaryOrbKind orbKind, Vector3 probePosition, float bonusValue)
        {
            OrbKind = orbKind;
            ProbePosition = probePosition;
            BonusValue = bonusValue;
        }
    }

    /// <summary>佣兵模式按关卡与角色划分的固定奖励宝珠（时间沙漏/狂攻球）点位表。</summary>
    public static class MercenaryStageLayoutCatalog
    {
        private static readonly MercenaryOrbPlacementSpec[] VillageLeonPlacements =
        {
            // 00:09 破屋内木箱与翻越口之间
            new MercenaryOrbPlacementSpec(MercenaryOrbKind.TimeBonus, new Vector3(17.5f, 3.87f, 24f), 30f),
            // 00:47 三号屋二楼翻窗后外侧瓦顶
            new MercenaryOrbPlacementSpec(MercenaryOrbKind.TimeBonus, new Vector3(-10f, 5.52f, -12f), 30f),
            // 01:03 五号屋一层炉灶前
            new MercenaryOrbPlacementSpec(MercenaryOrbKind.TimeBonus, new Vector3(-10.5f, 2.07f, 8f), 30f),
            // 01:15 双开口牛棚内，避开牛的碰撞体
            new MercenaryOrbPlacementSpec(MercenaryOrbKind.TimeBonus, new Vector3(5f, 1.16f, 12f), 30f),
            // 01:52 二号屋后窗右手边桌旁
            new MercenaryOrbPlacementSpec(MercenaryOrbKind.TimeBonus, new Vector3(7.25f, 1.2f, -14.5f), 30f),
            // 00:19 村口高侧木箱与低栅栏之间
            new MercenaryOrbPlacementSpec(MercenaryOrbKind.MayhemCharge, new Vector3(27f, 2.51f, 11f), 1f),
            // 00:35 二号屋梯口上方的屋脊
            new MercenaryOrbPlacementSpec(MercenaryOrbKind.MayhemCharge, new Vector3(7f, 6.06f, -11.5f), 1f)
        };

        public static IReadOnlyList<MercenaryOrbPlacementSpec> GetOrbPlacements(string stageId, string characterId)
        {
            string normalizedStage = string.Empty;
            if (!string.IsNullOrWhiteSpace(stageId))
            {
                normalizedStage = stageId.Trim().ToLowerInvariant();
            }

            string normalizedChar = string.Empty;
            if (!string.IsNullOrWhiteSpace(characterId))
            {
                normalizedChar = characterId.Trim().ToLowerInvariant();
            }

            if (normalizedStage == "village" && normalizedChar == "leon")
            {
                return VillageLeonPlacements;
            }

            return VillageLeonPlacements;
        }
    }
}
