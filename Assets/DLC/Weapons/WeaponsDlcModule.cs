using GameArchitecture;
using UnityEngine;

namespace DlcWeapons
{
    /// <summary>武器配件数据实现（瞄准镜 / 手枪下挂激光发射器）。</summary>
    public sealed class WeaponAttachmentItem : IWeaponAttachment
    {
        public string AttachmentId { get; }
        public WeaponAttachmentSlotKind SlotKind { get; }
        public string DisplayName { get; }
        public float SpreadReductionMultiplier { get; }
        public float ScopeFovOverride { get; }

        public WeaponAttachmentItem(
            string attachmentId,
            WeaponAttachmentSlotKind slotKind,
            string displayName,
            float spreadReductionMultiplier,
            float scopeFovOverride)
        {
            AttachmentId = attachmentId;
            SlotKind = slotKind;
            DisplayName = displayName;
            SpreadReductionMultiplier = spreadReductionMultiplier;
            ScopeFovOverride = scopeFovOverride;
        }
    }

    /// <summary>手雷/闪光弹背包尺寸（1x2 对齐 RE4R 原作）与合成表构建器（复用 Game.InventoryRules ItemData）。</summary>
    public static class ThrowableCraftingCatalog
    {
        public const string FragGrenadeItemId = "frag_grenade";
        public const string FlashGrenadeItemId = "flash_grenade";
        public const string HeavyGrenadeItemId = "heavy_grenade";
        public const string GunpowderItemId = "gunpowder";
        public const string ResourceLargeItemId = "resources_large";
        public const string ResourceSmallItemId = "resources_small";

        public static ItemData CreateFragGrenadeItemData()
        {
            ItemData item = ScriptableObject.CreateInstance<ItemData>();
            item.itemId = FragGrenadeItemId;
            item.weaponType = WeaponType.FragGrenade;
            item.displayName = "普通手雷";
            item.itemType = ItemType.Weapon;
            item.gridWidth = 1;
            item.gridHeight = 2;
            item.maxStack = 1;
            return item;
        }

        public static ItemData CreateHeavyGrenadeItemData()
        {
            ItemData item = ScriptableObject.CreateInstance<ItemData>();
            item.itemId = HeavyGrenadeItemId;
            item.weaponType = WeaponType.HeavyGrenade;
            item.displayName = "重型手雷";
            item.itemType = ItemType.Weapon;
            item.gridWidth = 1;
            item.gridHeight = 2;
            item.maxStack = 1;
            item.craftingIngredients = new[]
            {
                new CraftingIngredientRequirement { itemId = GunpowderItemId, count = 12 },
                new CraftingIngredientRequirement { itemId = ResourceLargeItemId, count = 1 }
            };
            return item;
        }

        public static ItemData CreateFlashGrenadeItemData()
        {
            ItemData item = ScriptableObject.CreateInstance<ItemData>();
            item.itemId = FlashGrenadeItemId;
            item.weaponType = WeaponType.FlashGrenade;
            item.displayName = "闪光弹";
            item.itemType = ItemType.Weapon;
            item.gridWidth = 1;
            item.gridHeight = 2;
            item.maxStack = 1;
            item.craftingIngredients = new[]
            {
                new CraftingIngredientRequirement { itemId = GunpowderItemId, count = 5 },
                new CraftingIngredientRequirement { itemId = ResourceLargeItemId, count = 1 }
            };
            return item;
        }

        public static WeaponAttachmentItem CreateRifleOpticScope()
        {
            return new WeaponAttachmentItem(
                "optic_scope_rifle",
                WeaponAttachmentSlotKind.OpticScope,
                "狙击瞄准镜（春田 / CQBR 通用）",
                0.75f,
                20f);
        }

        public static WeaponAttachmentItem CreatePistolLaserSight()
        {
            return new WeaponAttachmentItem(
                "underbarrel_laser_pistol",
                WeaponAttachmentSlotKind.UnderbarrelLaser,
                "手枪下挂激光发射器",
                0.65f,
                0f);
        }
    }

    /// <summary>Phase 3 武器与投掷物 DLC 热更新入口模块。</summary>
    public sealed class WeaponsDlcModule : IDlcModule
    {
        public const string ModuleDlcId = "dlc_weapons";
        public const string ModuleVersion = "1.0.0";

        private IDlcServiceContext serviceContext;

        public string DlcId
        {
            get
            {
                return ModuleDlcId;
            }
        }

        public string DisplayName
        {
            get
            {
                return "春田步枪与投掷物扩展包";
            }
        }

        public string Version
        {
            get
            {
                return ModuleVersion;
            }
        }

        public void OnLoad(IDlcServiceContext context)
        {
            serviceContext = context;
            if (serviceContext == null || serviceContext.Registry == null)
            {
                return;
            }

            serviceContext.Registry.RegisterWeapon(new DlcWeaponRegistration(
                "springfield_m1903",
                ModuleDlcId,
                "SR M1903 春田步枪",
                "wp4400",
                false,
                true));

            serviceContext.Registry.RegisterWeapon(new DlcWeaponRegistration(
                ThrowableCraftingCatalog.FragGrenadeItemId,
                ModuleDlcId,
                "普通手雷",
                "wp5400",
                true,
                false));

            serviceContext.Registry.RegisterWeapon(new DlcWeaponRegistration(
                ThrowableCraftingCatalog.HeavyGrenadeItemId,
                ModuleDlcId,
                "重型手雷",
                "wp5401",
                true,
                false));

            serviceContext.Registry.RegisterWeapon(new DlcWeaponRegistration(
                ThrowableCraftingCatalog.FlashGrenadeItemId,
                ModuleDlcId,
                "闪光弹",
                "wp5402",
                true,
                false));

            serviceContext.Registry.SetDiagnosticBanner(ModuleDlcId, "武器与投掷物 DLC 已热加载 | v" + ModuleVersion);
            serviceContext.LogInfo("已注册春田步枪（支持 ADS/瞄具）及普通手雷/重型手雷/闪光弹。");
        }

        public void OnUnload()
        {
            if (serviceContext != null)
            {
                serviceContext.LogInfo("武器与投掷物 DLC 已卸载。");
                serviceContext = null;
            }
        }
    }
}
