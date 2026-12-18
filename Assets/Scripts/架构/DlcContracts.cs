using System;
using System.Collections.Generic;
using UnityEngine;

namespace GameArchitecture
{
    /// <summary>主场景运行的游戏模式类别。</summary>
    public enum GameModeKind
    {
        StoryChapterOne = 0,
        Mercenaries = 1
    }

    /// <summary>跨场景传递的当前局启动模式上下文（纯 C#，不访问场景对象）。</summary>
    public static class GameModeLaunchContext
    {
        private static GameModeKind currentMode = GameModeKind.StoryChapterOne;
        private static string selectedCharacterId = "leon";
        private static string selectedStageId = "village";

        public static GameModeKind CurrentMode
        {
            get
            {
                return currentMode;
            }
        }

        public static bool IsMercenariesMode
        {
            get
            {
                return currentMode == GameModeKind.Mercenaries;
            }
        }

        public static string SelectedCharacterId
        {
            get
            {
                return selectedCharacterId;
            }
        }

        public static string SelectedStageId
        {
            get
            {
                return selectedStageId;
            }
        }

        public static void ConfigureForStory()
        {
            currentMode = GameModeKind.StoryChapterOne;
            selectedCharacterId = "leon";
            selectedStageId = "village";
        }

        public static void ConfigureForMercenaries(string characterId, string stageId)
        {
            currentMode = GameModeKind.Mercenaries;
            if (!string.IsNullOrWhiteSpace(characterId))
            {
                selectedCharacterId = characterId;
            }
            else
            {
                selectedCharacterId = "leon";
            }

            if (!string.IsNullOrWhiteSpace(stageId))
            {
                selectedStageId = stageId;
            }
            else
            {
                selectedStageId = "village";
            }
        }
    }

    /// <summary>
    /// 场景模式启动策略窄契约：
    /// SceneStartupEntry 完成公共场景底座校验后，委托当前模式策略完成专属校验、初始化与启动，
    /// 从而让佣兵模式彻底跳过第一章波次配置、仓库、教学和主线专用结算 UI。
    /// </summary>
    public interface ISceneModeBootstrapper
    {
        string OwnerDlcId { get; }
        GameModeKind ModeKind { get; }
        string ValidateModeConfiguration(object startupEntryHost);
        bool PrepareMode(object startupEntryHost);
        bool OpenMode(object startupEntryHost);
        void ShutdownMode();
    }

    /// <summary>武器配件槽位类型，用于春田瞄具与手枪下挂激光器等后续配件扩展。</summary>
    public enum WeaponAttachmentSlotKind
    {
        None = 0,
        OpticScope = 1,
        UnderbarrelLaser = 2,
        Stock = 3
    }

    /// <summary>DLC 包只读元数据描述，用于版本核对、界面展示与诊断日志。</summary>
    public readonly struct DlcPackageDescriptor
    {
        public readonly string DlcId;
        public readonly string DisplayName;
        public readonly string Version;
        public readonly string PackageName;
        public readonly string HotUpdateAssemblyName;
        public readonly string EntryTypeName;

        public DlcPackageDescriptor(
            string dlcId,
            string displayName,
            string version,
            string packageName,
            string hotUpdateAssemblyName,
            string entryTypeName)
        {
            DlcId = dlcId;
            DisplayName = displayName;
            Version = version;
            PackageName = packageName;
            HotUpdateAssemblyName = hotUpdateAssemblyName;
            EntryTypeName = entryTypeName;
        }
    }

    /// <summary>DLC 注册的扩展游戏模式描述（例如佣兵模式）。</summary>
    public readonly struct DlcGameModeRegistration
    {
        public readonly string ModeId;
        public readonly string OwnerDlcId;
        public readonly string DisplayName;
        public readonly string TargetScenePath;
        public readonly string Description;

        public DlcGameModeRegistration(
            string modeId,
            string ownerDlcId,
            string displayName,
            string targetScenePath,
            string description)
        {
            ModeId = modeId;
            OwnerDlcId = ownerDlcId;
            DisplayName = displayName;
            TargetScenePath = targetScenePath;
            Description = description;
        }
    }

    /// <summary>DLC 注册的扩展武器或投掷物描述。</summary>
    public readonly struct DlcWeaponRegistration
    {
        public readonly string WeaponId;
        public readonly string OwnerDlcId;
        public readonly string DisplayName;
        public readonly string AssetAddress;
        public readonly bool IsThrowable;
        public readonly bool SupportsAds;

        public DlcWeaponRegistration(
            string weaponId,
            string ownerDlcId,
            string displayName,
            string assetAddress,
            bool isThrowable,
            bool supportsAds)
        {
            WeaponId = weaponId;
            OwnerDlcId = ownerDlcId;
            DisplayName = displayName;
            AssetAddress = assetAddress;
            IsThrowable = isThrowable;
            SupportsAds = supportsAds;
        }
    }

    /// <summary>DLC 注册的扩展敌人描述（草叉、投斧、弓箭手等）。</summary>
    public readonly struct DlcEnemyRegistration
    {
        public readonly string EnemyId;
        public readonly string OwnerDlcId;
        public readonly string DisplayName;
        public readonly string PrefabAddress;
        public readonly string BehaviorTreeAddress;
        public readonly bool IsRanged;
        public readonly bool SupportsPlagaMutation;
        public readonly bool AllowInStory;

        public DlcEnemyRegistration(
            string enemyId,
            string ownerDlcId,
            string displayName,
            string prefabAddress,
            string behaviorTreeAddress,
            bool isRanged,
            bool supportsPlagaMutation)
            : this(
                enemyId,
                ownerDlcId,
                displayName,
                prefabAddress,
                behaviorTreeAddress,
                isRanged,
                supportsPlagaMutation,
                false)
        {
        }

        public DlcEnemyRegistration(
            string enemyId,
            string ownerDlcId,
            string displayName,
            string prefabAddress,
            string behaviorTreeAddress,
            bool isRanged,
            bool supportsPlagaMutation,
            bool allowInStory)
        {
            EnemyId = enemyId;
            OwnerDlcId = ownerDlcId;
            DisplayName = displayName;
            PrefabAddress = prefabAddress;
            BehaviorTreeAddress = behaviorTreeAddress;
            IsRanged = isRanged;
            SupportsPlagaMutation = supportsPlagaMutation;
            AllowInStory = allowInStory;
        }
    }

    /// <summary>武器配件窄契约，供瞄准镜、激光发射器等热更或主包配件挂载。</summary>
    public interface IWeaponAttachment
    {
        string AttachmentId { get; }
        WeaponAttachmentSlotKind SlotKind { get; }
        string DisplayName { get; }
    }

    /// <summary>可被里昂小刀弹反或枪械子弹击落的空中投射物契约（飞斧、箭矢等）。</summary>
    public interface IParryableProjectile
    {
        int ProjectileRentalVersion { get; }
        bool CanBeParriedByKnife { get; }
        bool CanBeShotDown { get; }
        AudioClip SelectParrySound();
        bool TryParryByKnife();
        bool TryShootDown();
    }

    /// <summary>敌人受闪光弹影响接收契约：普通村民触发群体致盲，爆虫变异组件触发畏光一击必杀。</summary>
    public interface IEnemyFlashReactionReceiver
    {
        void OnFlashbangHit(float blindDurationSeconds, bool hasDirectLineOfSight);
    }

    /// <summary>远程敌人与主包 AOT 薄行为树节点壳之间的窄宿主接口，隔离热更策略实现。</summary>
    public interface IEnemyRangedCombatHost
    {
        bool HasLineOfSightToPlayer();
        bool IsInRangedAttackBand();
        bool IsRangedAmmoLoaded();
        bool ShouldRetreatFromPlayer();
        bool TryReserveRangedAttack();
        void ReleaseRangedAttackReservation();
        bool TickMoveToRangedVantagePoint();
        bool TickRangedReload();
        bool TickRangedAimAndFire();
    }

    /// <summary>主包向热更 DLC 注入的窄服务上下文。</summary>
    public interface IDlcServiceContext
    {
        IDlcContentRegistry Registry { get; }
        string PackageName { get; }
        string PackageVersion { get; }
        void LogInfo(string message);
        void LogWarning(string message);
    }

    /// <summary>所有热更 DLC 程序集必须实现的统一模块入口。</summary>
    public interface IDlcModule
    {
        string DlcId { get; }
        string DisplayName { get; }
        string Version { get; }
        void OnLoad(IDlcServiceContext context);
        void OnUnload();
    }

    /// <summary>主包 DLC 内容注册中心只读与受控写入契约。</summary>
    public interface IDlcContentRegistry
    {
        event Action RegistryChanged;

        IReadOnlyList<DlcPackageDescriptor> LoadedPackages { get; }
        IReadOnlyList<DlcGameModeRegistration> GameModes { get; }
        IReadOnlyList<DlcWeaponRegistration> Weapons { get; }
        IReadOnlyList<DlcEnemyRegistration> Enemies { get; }

        bool IsDlcLoaded(string dlcId);
        bool TryGetDiagnosticBanner(string dlcId, out string bannerText);
        void SetDiagnosticBanner(string dlcId, string bannerText);
        bool RegisterGameMode(DlcGameModeRegistration registration);
        bool RegisterWeapon(DlcWeaponRegistration registration);
        bool RegisterEnemy(DlcEnemyRegistration registration);
        bool RegisterSceneModeBootstrapper(ISceneModeBootstrapper bootstrapper);
        bool TryGetSceneModeBootstrapper(GameModeKind modeKind, out ISceneModeBootstrapper bootstrapper);
        bool RegisterMercenaryMenuFlow(IMercenaryMenuFlowController controller);
        bool TryGetMercenaryMenuFlow(out IMercenaryMenuFlowController controller);
    }

    /// <summary>佣兵模式单格公文包配装描述（选人界面预览与开局真实背包同源）。</summary>
    public readonly struct MercenaryLoadoutSlotSpec
    {
        public readonly string ItemId;
        public readonly string ResourcesPath;
        public readonly int GridX;
        public readonly int GridY;
        public readonly bool Rotated;
        public readonly int StackCount;
        public readonly int MagazineAmmo;
        public readonly int ShortcutSlot;
        public readonly string AttachedScopeItemId;
        public readonly string ReserveAttachmentLabel;
        public readonly int RotationQuarterTurns;

        public int EffectiveRotationQuarterTurns
        {
            get
            {
                if (RotationQuarterTurns >= 0)
                {
                    return RotationQuarterTurns % 4;
                }

                if (Rotated)
                {
                    return 1;
                }

                return 0;
            }
        }

        public MercenaryLoadoutSlotSpec(
            string itemId,
            string resourcesPath,
            int gridX,
            int gridY,
            bool rotated,
            int stackCount,
            int magazineAmmo,
            int shortcutSlot,
            string attachedScopeItemId,
            string reserveAttachmentLabel)
            : this(
                itemId,
                resourcesPath,
                gridX,
                gridY,
                rotated,
                stackCount,
                magazineAmmo,
                shortcutSlot,
                attachedScopeItemId,
                reserveAttachmentLabel,
                -1)
        {
        }

        public MercenaryLoadoutSlotSpec(
            string itemId,
            string resourcesPath,
            int gridX,
            int gridY,
            bool rotated,
            int stackCount,
            int magazineAmmo,
            int shortcutSlot,
            string attachedScopeItemId,
            string reserveAttachmentLabel,
            int rotationQuarterTurns)
        {
            ItemId = itemId;
            ResourcesPath = resourcesPath;
            GridX = gridX;
            GridY = gridY;
            Rotated = rotated;
            StackCount = stackCount;
            MagazineAmmo = magazineAmmo;
            ShortcutSlot = shortcutSlot;
            AttachedScopeItemId = attachedScopeItemId;
            ReserveAttachmentLabel = reserveAttachmentLabel;
            RotationQuarterTurns = rotationQuarterTurns;
        }
    }

    /// <summary>主包向佣兵选人界面提供物品图标、格子尺寸与弹匣容量的只读快照。</summary>
    public readonly struct MercenaryItemPreviewInfo
    {
        public readonly string ItemId;
        public readonly string DisplayName;
        public readonly Sprite IconSprite;
        public readonly int GridWidth;
        public readonly int GridHeight;
        public readonly int DefaultMagazineCapacity;
        public readonly bool IsWeapon;
        public readonly bool IsKnife;

        public MercenaryItemPreviewInfo(
            string itemId,
            string displayName,
            Sprite iconSprite,
            int gridWidth,
            int gridHeight,
            int defaultMagazineCapacity,
            bool isWeapon,
            bool isKnife)
        {
            ItemId = itemId;
            DisplayName = displayName;
            IconSprite = iconSprite;
            GridWidth = gridWidth;
            GridHeight = gridHeight;
            DefaultMagazineCapacity = defaultMagazineCapacity;
            IsWeapon = isWeapon;
            IsKnife = isKnife;
        }
    }

    /// <summary>主包向佣兵 DLC 提供的只读物品、字体与 3D 公文包渲染解析契约。</summary>
    public interface IMercenaryItemPreviewProvider
    {
        bool TryResolveItemPreview(string itemId, string resourcesPath, out MercenaryItemPreviewInfo info);
        Font ResolveChineseFont();
        Font ResolveNumericFont();
        Texture RenderAttacheCase3DPreview(IReadOnlyList<MercenaryLoadoutSlotSpec> slots, bool showItems);
        bool TryProjectCaseCellToNormalizedRect(int col, int row, int width, int height, out Rect normalizedRect);
        void ReleaseAttacheCase3DPreview();
    }

    /// <summary>佣兵模式标题、选关、选人三段界面流转控制契约（归属 DLC.Mercenaries）。</summary>
    public interface IMercenaryMenuFlowController
    {
        string OwnerDlcId { get; }
        bool IsFlowOpen { get; }

        void OpenMercenariesFlow(
            IMercenaryItemPreviewProvider previewProvider,
            Action onExitToMainTitle,
            Action<Action> onOpenOptions,
            Action<string, Texture2D> onLaunchStageScene);

        void CloseMercenariesFlow();
    }

    /// <summary>佣兵模式开局向主包背包写入同源公文包配装的窄宿主契约。</summary>
    public interface IMercenaryInventoryLoadoutHost
    {
        bool ApplyMercenaryLoadout(IReadOnlyList<MercenaryLoadoutSlotSpec> loadout);
    }

    /// <summary>可被枪械射线或近战击碎的佣兵模式能量球窄契约。</summary>
    public interface IMercenaryShootableOrb
    {
        void TriggerOrbShatterFromShot();
    }

    /// <summary>玩家侧投射物命中与小刀弹反/格挡窄接收契约。</summary>
    public interface IPlayerProjectileImpactReceiver
    {
        bool TryDeflectIncomingProjectile(IParryableProjectile projectile, Vector3 incomingOrigin, Vector3 hitPoint, Vector3 velocity);
        void ReceiveProjectileHit(float damage, Vector3 hitPoint, Vector3 hitNormal, Vector3 incomingOrigin);
    }

    /// <summary>佣兵模式战场刷怪、敌人清点与死亡转发窄宿主契约（隔离主包与 DLC.Mercenaries）。</summary>
    public interface IMercenaryBattlefieldBridge
    {
        IReadOnlyList<DlcEnemyRegistration> RegisteredDlcEnemies { get; }
        int AliveEnemyCount { get; }
        int AliveRangedCount { get; }
        int AliveChainsawCount { get; }

        event Action<int, int, bool> EnemyKilled;
        event Action<int, int, int, bool> EnemyKilledDetailed;
        event Action<float> MayhemChargeEarned;
        event Action PlayerHealthDepleted;
        event Action PlayerDied;
        event Action<bool> EliteEnemySpawned;

        bool TryGetPlayerWorldPosition(out Vector3 worldPosition);
        bool TrySnapToWalkableGround(Vector3 probePosition, out Vector3 groundedPosition);
        void SetPlayerMayhemVisualState(bool active, bool triggerBurst);
        void SetMatchFinishSlowMotion(bool active);
        void SetMercenaryResultFreeze(bool active);
        void PlayMercenaryAudioCue(string cueKey);
        void SetMercenaryBgmState(string bgmStateKey);

        bool TrySpawnMercenaryEnemy(
            string preferredPrefabAddress,
            bool isRanged,
            bool isChainsaw,
            float plagaMutationChance,
            out int spawnedIdentity);

        void DespawnAllMercenaryEnemies();
    }
}
