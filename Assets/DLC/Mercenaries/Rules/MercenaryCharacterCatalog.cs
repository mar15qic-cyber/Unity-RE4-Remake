using System.Collections.Generic;
using GameArchitecture;

namespace DlcMercenaries
{
    /// <summary>佣兵可选角色配置项（数据驱动，支持 8 槽位立绘、剪影与同源公文包配装）。</summary>
    public sealed class MercenaryCharacterProfile
    {
        public readonly string CharacterId;
        public readonly string DisplayName;
        public readonly string Subtitle;
        public readonly string Description;
        public readonly string UnlockCondition;
        public readonly bool IsUnlocked;
        public readonly string PortraitAssetAddress;
        public readonly string ThumbnailAssetAddress;
        public readonly string LockedThumbnailAssetAddress;
        public readonly string MayhemAbilityTitle;
        public readonly string MayhemAbilityDescription;
        public readonly string[] InitialLoadoutDisplayLines;
        public readonly IReadOnlyList<MercenaryLoadoutSlotSpec> InitialLoadoutSlots;

        public MercenaryCharacterProfile(
            string characterId,
            string displayName,
            string subtitle,
            string description,
            string unlockCondition,
            bool isUnlocked,
            string portraitAssetAddress,
            string thumbnailAssetAddress,
            string lockedThumbnailAssetAddress,
            string mayhemAbilityTitle,
            string mayhemAbilityDescription,
            string[] initialLoadoutDisplayLines,
            IReadOnlyList<MercenaryLoadoutSlotSpec> initialLoadoutSlots)
        {
            CharacterId = characterId;
            DisplayName = displayName;
            Subtitle = subtitle;
            Description = description;
            UnlockCondition = unlockCondition;
            IsUnlocked = isUnlocked;
            PortraitAssetAddress = portraitAssetAddress;
            ThumbnailAssetAddress = thumbnailAssetAddress;
            LockedThumbnailAssetAddress = lockedThumbnailAssetAddress;
            MayhemAbilityTitle = mayhemAbilityTitle;
            MayhemAbilityDescription = mayhemAbilityDescription;
            InitialLoadoutDisplayLines = initialLoadoutDisplayLines;
            InitialLoadoutSlots = initialLoadoutSlots;
        }
    }

    /// <summary>佣兵关卡配置项（一期开放村庄主场景，其余三张地图预留锁定槽位）。</summary>
    public sealed class MercenaryStageProfile
    {
        public readonly string StageId;
        public readonly string DisplayName;
        public readonly string ScenePath;
        public readonly bool IsUnlocked;
        public readonly string ThumbnailAssetAddress;
        public readonly string LoadingBackdropAssetAddress;

        public MercenaryStageProfile(
            string stageId,
            string displayName,
            string scenePath,
            bool isUnlocked,
            string thumbnailAssetAddress,
            string loadingBackdropAssetAddress)
        {
            StageId = stageId;
            DisplayName = displayName;
            ScenePath = scenePath;
            IsUnlocked = isUnlocked;
            ThumbnailAssetAddress = thumbnailAssetAddress;
            LoadingBackdropAssetAddress = loadingBackdropAssetAddress;
        }
    }

    /// <summary>佣兵模式 8 角色与 4 关卡目录（仅里昂初始解锁，其余 7 位含艾达王使用黑色剪影，配装与局内同源）。</summary>
    public static class MercenaryCharacterCatalog
    {
        public const int AttacheCaseWidth = 10;
        public const int AttacheCaseHeight = 7;

        /// <summary>普通服装里昂的初装与预览共用同一份配置。</summary>
        public static IReadOnlyList<MercenaryLoadoutSlotSpec> CreateLeonEquipmentPreview()
        {
            return new MercenaryLoadoutSlotSpec[]
            {
                new MercenaryLoadoutSlotSpec("pistol", "Items/Pistol", 0, 0, true, 1, 18, 1, "pistol_laser", string.Empty, 3),
                new MercenaryLoadoutSlotSpec("knife", "Items/Knife", 3, 0, true, 1, 0, 0, string.Empty, string.Empty),
                new MercenaryLoadoutSlotSpec("pistol_ammo", "Items/PistolAmmo", 3, 1, false, 50, 0, 0, string.Empty, string.Empty),
                new MercenaryLoadoutSlotSpec("shotgun_ammo", "Items/ShotgunAmmo", 6, 0, false, 20, 0, 0, string.Empty, string.Empty),
                new MercenaryLoadoutSlotSpec("rifle_ammo", "Items/RifleAmmo", 6, 1, false, 13, 0, 0, string.Empty, string.Empty),
                new MercenaryLoadoutSlotSpec("first_aid_spray", "Items/FirstAidSpray", 8, 0, false, 1, 0, 0, string.Empty, string.Empty),
                new MercenaryLoadoutSlotSpec("riot_gun", "Items/RiotGun", 0, 2, false, 1, 10, 2, string.Empty, string.Empty),
                new MercenaryLoadoutSlotSpec("stingray", "Items/Stingray", 0, 4, false, 1, 13, 4, "optic_scope_rifle", string.Empty),
                new MercenaryLoadoutSlotSpec("optic_scope_rifle", "Items/RifleOpticScope", 0, 6, false, 1, 0, 0, string.Empty, string.Empty),
                new MercenaryLoadoutSlotSpec("pistol_laser", "Items/PistolLaser", 2, 6, false, 1, 0, 0, string.Empty, string.Empty)
            };
        }

        public static IReadOnlyList<MercenaryCharacterProfile> CreateDefaultCharacters()
        {
            IReadOnlyList<MercenaryLoadoutSlotSpec> leonSlots = CreateLeonEquipmentPreview();

            List<MercenaryLoadoutSlotSpec> emptySlots = new List<MercenaryLoadoutSlotSpec>();

            List<MercenaryCharacterProfile> list = new List<MercenaryCharacterProfile>(8);
            list.Add(new MercenaryCharacterProfile(
                "leon",
                "里昂",
                "特工标准配置",
                "能力全面且均衡的战士。\n在狂攻状态下，包括攻击力与速度\n在内的能力会大幅增强。",
                string.Empty,
                true,
                "mc_ui1030_cha00_0_iam",
                "mc_ui1030_thumb_cha00_0_iam",
                "mc_ui1030_thumb_cha00_0_lock_iam",
                "狂攻状态 · 极速火力",
                "大幅提升移动速度、射速、装填速度与攻击硬直倍率。",
                new[]
                {
                    "SG-09 R 手枪 (18) + 备弹 50（已装配激光瞄准器）",
                    "镇暴枪 (10) + 备弹 20",
                    "刺鳐战术步枪 (13)（已装配可变倍率瞄准镜）+ 备弹 13",
                    "战斗小刀 + 急救喷雾 ×1"
                },
                leonSlots));

            list.Add(new MercenaryCharacterProfile(
                "leon_pinstripe",
                "里昂（黑手党）",
                "未解锁",
                "能力全面且均衡的战士。",
                "使用里昂在任意关卡中取得S级或以上评价",
                false,
                "mc_ui1030_cha00_1_iam",
                "mc_ui1030_thumb_cha00_1_lock_iam",
                "mc_ui1030_thumb_cha00_1_lock_iam",
                "狂攻状态",
                "敬请期待。",
                new[] { "尚未解锁" },
                emptySlots));

            list.Add(new MercenaryCharacterProfile(
                "luis",
                "路易斯",
                "未解锁",
                "携带高爆装备的研究员。",
                "在村庄关卡中取得A级或以上评价",
                false,
                "mc_ui1030_cha01_0_iam",
                "mc_ui1030_thumb_cha01_0_lock_iam",
                "mc_ui1030_thumb_cha01_0_lock_iam",
                "狂攻状态 · 炸药",
                "敬请期待。",
                new[] { "尚未解锁" },
                emptySlots));

            list.Add(new MercenaryCharacterProfile(
                "krauser",
                "克劳萨",
                "未解锁",
                "精通近战格斗与变异臂刃。",
                "在城堡关卡中取得A级或以上评价",
                false,
                "mc_ui1030_cha02_0_iam",
                "mc_ui1030_thumb_cha02_0_lock_iam",
                "mc_ui1030_thumb_cha02_0_lock_iam",
                "狂攻状态 · 变异臂刃",
                "敬请期待。",
                new[] { "尚未解锁" },
                emptySlots));

            list.Add(new MercenaryCharacterProfile(
                "hunk",
                "汉克",
                "未解锁",
                "冷静致命的特别行动队员。",
                "在孤岛关卡中取得A级或以上评价",
                false,
                "mc_ui1030_cha03_0_iam",
                "mc_ui1030_thumb_cha03_0_lock_iam",
                "mc_ui1030_thumb_cha03_0_lock_iam",
                "狂攻状态 · 无限弹药",
                "敬请期待。",
                new[] { "尚未解锁" },
                emptySlots));

            list.Add(new MercenaryCharacterProfile(
                "ada",
                "艾达",
                "未解锁（本期不做，使用黑色剪影替代）",
                "行动敏捷的神秘特工。",
                "使用里昂在村庄关卡中取得S级或以上评价",
                false,
                "mc_ui1030_cha04_0_iam",
                "mc_ui1030_thumb_cha04_0_lock_iam",
                "mc_ui1030_thumb_cha04_0_lock_iam",
                "狂攻状态",
                "暂未开放。",
                new[] { "尚未解锁" },
                emptySlots));

            list.Add(new MercenaryCharacterProfile(
                "ada_dress",
                "艾达（礼服）",
                "未解锁",
                "行动敏捷的神秘特工。",
                "使用艾达在任意关卡中取得A级或以上评价",
                false,
                "mc_ui1030_cha04_1_iam",
                "mc_ui1030_thumb_cha04_1_lock_iam",
                "mc_ui1030_thumb_cha04_1_lock_iam",
                "狂攻状态",
                "暂未开放。",
                new[] { "尚未解锁" },
                emptySlots));

            list.Add(new MercenaryCharacterProfile(
                "wesker",
                "威斯克",
                "未解锁",
                "拥有超常力量与体术的特工。",
                "在所有关卡中取得A级或以上评价",
                false,
                "mc_ui1030_cha05_0_iam",
                "mc_ui1030_thumb_cha05_0_lock_iam",
                "mc_ui1030_thumb_cha05_0_lock_iam",
                "狂攻状态",
                "暂未开放。",
                new[] { "尚未解锁" },
                emptySlots));

            return list;
        }

        public static IReadOnlyList<MercenaryStageProfile> CreateDefaultStages()
        {
            List<MercenaryStageProfile> list = new List<MercenaryStageProfile>(4);
            list.Add(new MercenaryStageProfile(
                "village",
                "村庄",
                "Assets/RE4ChapterOneVillage/Lighting/VillageBattleLighting.unity",
                true,
                "mc_ui1010_stage00_im",
                "mc_ui5020_stage00_im"));

            list.Add(new MercenaryStageProfile(
                "castle",
                "???",
                string.Empty,
                false,
                "mc_ui1010_stage01_im",
                "mc_ui5020_stage01_im"));

            list.Add(new MercenaryStageProfile(
                "island",
                "???",
                string.Empty,
                false,
                "mc_ui1010_stage02_im",
                "mc_ui5020_stage02_im"));

            list.Add(new MercenaryStageProfile(
                "docks",
                "???",
                string.Empty,
                false,
                "mc_ui1010_stage03_im",
                "mc_ui5020_stage03_im"));

            return list;
        }
    }
}
