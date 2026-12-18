using UnityEngine;
using System.Collections.Generic;
using GameArchitecture;

/// <summary>
/// 背包场景宿主：持有 InventoryRulesModel 规则模型并向拾取、装备与界面暴露入口，
/// 物品数量、格位布局与耐久均由规则模型统一提交写入。
/// </summary>
[DefaultExecutionOrder(-100)]
public class InventoryManager : Singleton<InventoryManager>, IManualSingleton, IMercenaryInventoryLoadoutHost
{
    protected override bool Persistent => false;

    [System.Serializable]
    public class InitialInventoryEntry
    {
        public ItemData item;
        public string resourcesPath;
        public int count = 1;
    }

    [Header("本局玩家")]
    [UnityEngine.Serialization.FormerlySerializedAs("本局玩家")]
    [UnityEngine.InspectorName("本局玩家")]
    public LeonController currentSessionPlayer;
    [Header("公文包尺寸")]
    public int caseWidth = 10;
    public int caseHeight = 6;
    /// <summary>是否启用后自动加入演示所需的枪械和基础弹药。启用后自动加入演示所需的枪械和基础弹药。</summary>
    [Header("初始装备")]
    [Tooltip("启用后自动加入演示所需的枪械和基础弹药。")]
    public bool includeDefaultDemoLoadout = true;
    /// <summary>物品引用为空时会尝试使用资源路径加载。可在检视面板继续追加初始物品；物品引用为空时会尝试使用资源路径加载。</summary>
    [Tooltip("可在检视面板继续追加初始物品；物品引用为空时会尝试使用资源路径加载。")]
    public List<InitialInventoryEntry> initialItems = new List<InitialInventoryEntry>();
    [Header("音效")]
    public string useItemSfx = "item_use";
    private bool deferringHealAudio;
    private string presentationAudioEvent;
    public string pickupSfx = "item_pickup";
    public InventoryRulesModel Model { get; } = new InventoryRulesModel();

    private readonly ItemUseService useService = new ItemUseService();
    internal int RunVersion => Model.RunVersion;
    public int CaseWidth => Model.CaseWidth;
    public int CaseHeight => Model.CaseHeight;

    public event System.Action OnInventoryChanged { add => Model.OnInventoryChanged += value; remove => Model.OnInventoryChanged -= value; }

    public IReadOnlyList<GridItem> GetItems() => Model.GetItems();
    void PlayUseAudioEffect()
    {
        if (deferringHealAudio)
        {
            return;
        }

        global::AudioManager receiverValue1 = AudioManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue1, null))
        {
            string sound = useItemSfx;
            if (!string.IsNullOrEmpty(presentationAudioEvent))
            {
                sound = presentationAudioEvent;
            }

            receiverValue1.PlaySfx(sound);
        }
    }

    void RecordDiagnostics(string content) => Debug.LogWarning("[背包] " + content, this);
    /// <summary>实现基类的 OnDestroy 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    protected override void OnDestroy()
    {
        Model.PresentationRequest -= PlayUseAudioEffect;
        Model.Diagnostics -= RecordDiagnostics;
        base.OnDestroy();
    }

    void Start()
    {
        Model.PresentationRequest += PlayUseAudioEffect;
        Model.Diagnostics += RecordDiagnostics;
        ResetForNewRun();
    }

    public void ResetForNewRun()
    {
        if (GameModeLaunchContext.IsMercenariesMode)
        {
            int targetW = caseWidth;
            if (targetW < 10)
            {
                targetW = 10;
            }

            int targetH = caseHeight;
            if (targetH < 7)
            {
                targetH = 7;
            }

            Model.Initialize(targetW, targetH, Resources.LoadAll<ItemData>("Items"));
            Model.NotificationViewRefresh();
            return;
        }

        Model.Initialize(caseWidth, caseHeight, Resources.LoadAll<ItemData>("Items"));
        if (includeDefaultDemoLoadout)
        {
            EnsureInitialItem("knife", "Items/Knife", 1);
            EnsureInitialItem("pistol", "Items/Pistol", 1);
            EnsureInitialItem("pistol_ammo", "Items/PistolAmmo", 24);
            EnsureInitialItem("first_aid_spray", "Items/FirstAidSpray", 1);
        }
        else
        {
            for (int i = 0; i < initialItems.Count; i++)
            {
                InitialInventoryEntry entry = initialItems[i];
                if (entry == null || entry.count <= 0)
                {
                    continue;
                }

                ItemData item = entry.item;
                if (item == null && !string.IsNullOrWhiteSpace(entry.resourcesPath))
                {
                    item = Resources.Load<ItemData>(entry.resourcesPath);
                }

                if (item != null && !HasItem(item.itemId))
                {
                    AddItem(item, entry.count);
                }
            }
        }

        Model.NotificationViewRefresh();
    }

    public bool ApplyMercenaryLoadout(IReadOnlyList<MercenaryLoadoutSlotSpec> loadout)
    {
        if (loadout == null || loadout.Count == 0)
        {
            return false;
        }

        int targetW = caseWidth;
        if (targetW < 10)
        {
            targetW = 10;
        }

        int targetH = caseHeight;
        if (targetH < 7)
        {
            targetH = 7;
        }

        ItemData[] catalog = Resources.LoadAll<ItemData>("Items");
        Model.Initialize(targetW, targetH, catalog);

        LeonWeaponHandler weapons = null;
        if (GameModeLaunchContext.IsMercenariesMode && currentSessionPlayer != null)
        {
            weapons = currentSessionPlayer.GetComponent<LeonWeaponHandler>();
        }
        List<GridItem> placedWeaponsWithScopeRequest = new List<GridItem>();
        List<string> requestedScopeIds = new List<string>();

        for (int index = 0; index < loadout.Count; index++)
        {
            MercenaryLoadoutSlotSpec spec = loadout[index];
            ItemData itemData = ResolveLoadoutItemData(spec.ItemId, spec.ResourcesPath, catalog);
            if (itemData == null || spec.StackCount <= 0)
            {
                continue;
            }

            if (!Model.AddItem(itemData, spec.StackCount))
            {
                Debug.LogWarning("[背包] 佣兵初始配装加入失败：" + spec.ItemId, this);
                continue;
            }

            // 当前佣兵配装以满弹匣入场，角色选择页和实战共用同一份容量。
            if (spec.MagazineAmmo > 0 && weapons != null)
            {
                WeaponBase weapon = weapons.GetWeapon(itemData.weaponType);
                if (weapon != null)
                {
                    weapon.ApplyMercenaryMagazine(spec.MagazineAmmo);
                }
            }
            GridItem placed = FindLatestItemById(itemData.itemId);
            if (placed != null)
            {
                int turns = spec.EffectiveRotationQuarterTurns;
                for (int turnIndex = 0; turnIndex < turns; turnIndex++)
                {
                    Model.RotateItem(placed);
                }

                Model.MoveItem(placed, spec.GridX, spec.GridY);
                if (!string.IsNullOrWhiteSpace(spec.AttachedScopeItemId))
                {
                    placedWeaponsWithScopeRequest.Add(placed);
                    requestedScopeIds.Add(spec.AttachedScopeItemId);
                }
            }
        }

        for (int index = 0; index < placedWeaponsWithScopeRequest.Count; index++)
        {
            GridItem weaponItem = placedWeaponsWithScopeRequest[index];
            string scopeId = requestedScopeIds[index];
            ItemData scopeData = ResolveLoadoutItemData(scopeId, string.Empty, catalog);
            if (scopeData == null)
            {
                return false;
            }

            GridItem scopeInstance = FindLatestItemById(scopeId);
            if (scopeInstance == null && Model.AddItem(scopeData, 1))
            {
                scopeInstance = FindLatestItemById(scopeId);
            }
            if (scopeInstance == null || !Model.TryAttachScope(scopeInstance, weaponItem))
            {
                return false;
            }
        }

        Model.NotificationViewRefresh();
        return true;
    }

    private static ItemData ResolveLoadoutItemData(string itemId, string resourcesPath, ItemData[] catalog)
    {
        if (!string.IsNullOrWhiteSpace(resourcesPath))
        {
            ItemData direct = Resources.Load<ItemData>(resourcesPath);
            if (direct != null)
            {
                return direct;
            }
        }

        if (catalog != null && !string.IsNullOrWhiteSpace(itemId))
        {
            for (int index = 0; index < catalog.Length; index++)
            {
                if (catalog[index] != null && string.Equals(catalog[index].itemId, itemId, System.StringComparison.Ordinal))
                {
                    return catalog[index];
                }
            }
        }

        return null;
    }

    private GridItem FindLatestItemById(string itemId)
    {
        IReadOnlyList<GridItem> list = Model.GetItems();
        for (int index = list.Count - 1; index >= 0; index--)
        {
            if (list[index] != null && list[index].item != null && string.Equals(list[index].item.itemId, itemId, System.StringComparison.Ordinal))
            {
                return list[index];
            }
        }

        return null;
    }

    void EnsureInitialItem(string itemId, string resourcesPath, int count)
    {
        if (HasItem(itemId))
        {
            return;
        }

        ItemData item = Resources.Load<ItemData>(resourcesPath);
        if (item == null)
        {
            Debug.LogWarning("[背包] 无法加载初始物品：" + resourcesPath, this);
            return;
        }

        if (!AddItem(item, count))
        {
            Debug.LogWarning("[背包] 公文包空间不足，无法加入：" + item.displayName, this);
        }
    }

    public GridItem GetItemAt(int x, int y) => Model.GetItemAt(x, y);
    public bool AddItem(ItemData item, int count = 1) => Model.AddItem(item, count);
    public bool HasAcquiredThisRun(string itemId) => Model.HasAcquiredThisRun(itemId);
    public bool MoveItem(GridItem item, int newX, int newY) => Model.MoveItem(item, newX, newY);
    public bool MoveItemNear(GridItem item, int preferredX, int preferredY, int snapRadius = 1) => Model.MoveItemNear(item, preferredX, preferredY, snapRadius);
    public bool RotateItem(GridItem item) => Model.RotateItem(item);
    public void Sort()
    {
        string previous = presentationAudioEvent;
        presentationAudioEvent = AudioEventNames.UICaseManipulate;
        try
        {
            Model.Sort();
        }
        finally
        {
            presentationAudioEvent = previous;
        }
    }
    public bool CanUseItem(ItemData item) => Model.CanUseItem(item);
    public bool CanCombine(GridItem first, GridItem second) => Model.CanCombine(first, second);
    public bool CanAttachScope(GridItem scopeItem, GridItem weaponItem) => Model.CanAttachScope(scopeItem, weaponItem);
    public bool TryAttachScope(GridItem scopeItem, GridItem weaponItem)
    {
        string previous = presentationAudioEvent;
        presentationAudioEvent = AudioEventNames.UICaseCraft;
        try
        {
            return Model.TryAttachScope(scopeItem, weaponItem);
        }
        finally
        {
            presentationAudioEvent = previous;
        }
    }
    public bool CanDetachScope(GridItem weaponItem) => Model.CanDetachScope(weaponItem);
    public bool TryDetachScope(GridItem weaponItem, out string failureMessage)
    {
        string previous = presentationAudioEvent;
        presentationAudioEvent = AudioEventNames.UICaseManipulate;
        try
        {
            return Model.TryDetachScope(weaponItem, out failureMessage);
        }
        finally
        {
            presentationAudioEvent = previous;
        }
    }
    public bool HasWeaponWithAttachedScope(WeaponType weaponType) => Model.HasWeaponWithAttachedScope(weaponType);
    public bool HasPistolLaser => Model.HasWeaponAttachment(WeaponType.Pistol, InventoryRulesModel.PistolLaserItemId);
    public GridItem FindScopeInInventory(bool laser = false) => Model.FindScopeInInventory(laser);
    public List<GridItem> GetScopeCompatibleWeapons(bool onlyWithoutScope, bool laser = false) => Model.GetScopeCompatibleWeapons(onlyWithoutScope, laser);
    public bool TryCombine(GridItem first, GridItem second, out ItemData result)
    {
        string previous = presentationAudioEvent;
        presentationAudioEvent = AudioEventNames.UICaseCraft;
        try
        {
            return Model.TryCombine(first, second, out result);
        }
        finally
        {
            presentationAudioEvent = previous;
        }
    }
    public List<ItemData> GetCraftingRecipes() => Model.GetCraftingRecipes();
    public bool CanCraft(ItemData result) => Model.CanCraft(result);
    public bool TryCraft(ItemData result, out int craftedCount)
    {
        string previous = presentationAudioEvent;
        presentationAudioEvent = AudioEventNames.UICaseCraft;
        try
        {
            return Model.TryCraft(result, out craftedCount);
        }
        finally
        {
            presentationAudioEvent = previous;
        }
    }
    public string GetCraftingRequirementText(ItemData result) => Model.GetCraftingRequirementText(result);
    public string GetCraftingHint(ItemData ingredient) => Model.GetCraftingHint(ingredient);
    public void DiscardItemAt(int x, int y) => Model.DiscardItemAt(x, y);
    public bool RemoveItem(string itemId, int count = 1) => Model.RemoveItem(itemId, count);
    public int GetItemCount(string itemId) => Model.GetItemCount(itemId);
    public bool HasItem(string itemId, int count = 1) => Model.HasItem(itemId, count);
    public GridItem GetFirstItem(string itemId) => Model.GetFirstItem(itemId);
    public bool HasUsableDurability(string itemId) => Model.HasUsableDurability(itemId);
    public bool TryConsumeDurability(string itemId, int amount, out bool broken) => Model.TryConsumeDurability(itemId, amount, out broken);

    internal const string KitchenKnifeId = "kitchen_knife";
    internal const string BootKnifeId = "boot_knife";

    public GridItem GetPreferredKnife()
    {
        return SelectKnifeWithDurability(0);
    }

    // 补刀先筛除付不起本次消耗的刀，然后沿用菜刀、靴刀、战斗刀的现有选刀顺序。
    internal GridItem SelectKnifeWithDurability(int minimum)
    {
        GridItem preferred = null;
        int priority = int.MaxValue;
        int durability = int.MaxValue;
        foreach (GridItem item in Model.GetItems())
        {
            if (item.item == null || !item.item.usesDurability || item.currentDurability == 0)
            {
                continue;
            }

            int rank;
            switch (item.item.itemId)
            {
                case KitchenKnifeId:
                    rank = 0;
                    break;
                case BootKnifeId:
                    rank = 1;
                    break;
                case "knife":
                    rank = 2;
                    break;
                default:
                    continue;
            }

            int remaining = item.currentDurability;
            if (remaining < 0)
            {
                remaining = item.item.maxDurability;
            }
            if (remaining < minimum)
            {
                continue;
            }
            if (rank < priority || rank == priority && remaining < durability)
            {
                preferred = item;
                priority = rank;
                durability = remaining;
            }
        }
        return preferred;
    }

    internal bool TryConsumeKnife(GridItem knife, int amount, out bool broken)
    {
        broken = false;
        if (knife == null || knife.item == null)
        {
            return false;
        }

        string id = knife.item.itemId;
        bool disposable = id == KitchenKnifeId || id == BootKnifeId;
        if (!disposable && id != "knife")
        {
            return false;
        }

        bool consumed = Model.TryConsumeDurability(knife, amount, out broken, disposable);
        if (consumed && broken && GetPreferredKnife() == null)
        {
            VillageLeonDialogue.Report(currentSessionPlayer, VillageSpeechCue.KnifeBroken);
        }
        return consumed;
    }

    internal static float GetKnifeDamageScale(GridItem knife)
    {
        if (knife != null && knife.item != null)
        {
            if (knife.item.itemId == KitchenKnifeId)
            {
                return .65f;
            }
            if (knife.item.itemId == BootKnifeId)
            {
                return .80f;
            }
        }
        return 1f;
    }
    public string Serialize() => Model.Serialize();
    public void Deserialize(string json) => Model.Deserialize(json);
    public void UseItemAt(int x, int y)
    {
        var itemValue = Model.GetItemAt(x, y);
        if (itemValue == null || (itemValue.item.itemType != ItemType.Healing && itemValue.item.itemType != ItemType.Ammo))
        {
            return;
        }

        var identity = new GameArchitecture.ObjectIdentity(GetInstanceID(), RunVersion);
        // result（当前物品使用结果）：保存 ItemUseService.RequestUse(RequestContext, InventoryRulesModel, GridItem, IItemUseTarget) 的返回结果，供当前步骤使用。使用位置：InventoryManager.UseItemAt(int, int)。
        var request = new GameArchitecture.RequestContext("背包使用", identity, identity, useService.NewUseId());
        AudioManager audio = AudioManager.Instance;
        LeonController player = currentSessionPlayer;
        bool useHealSound = itemValue.item.itemType == ItemType.Healing && player != null && player.Health != null
            && audio != null && audio.library != null && audio.library.HasEvent(AudioEventNames.ItemHeal);
        float beforeHealth = 0f;
        float beforeMaximum = 0f;
        if (useHealSound)
        {
            beforeHealth = player.Health.CurrentHealth;
            beforeMaximum = player.Health.MaxHealth;
        }

        bool previousDeferral = deferringHealAudio;
        bool committed;
        try
        {
            deferringHealAudio = previousDeferral || useHealSound;
            committed = useService.RequestUse(request, Model, itemValue, player).Committed;
        }
        finally
        {
            deferringHealAudio = previousDeferral;
        }

        if (committed && useHealSound)
        {
            if (player.Health.CurrentHealth > beforeHealth || player.Health.MaxHealth > beforeMaximum)
            {
                audio.PlaySfx(AudioEventNames.ItemHeal);
            }
        }
        else if (!committed)
        {
            AudioManager.PlayInterface(AudioEventNames.UICaseError);
            Model.NotificationViewRefresh();
        }
        if (committed && itemValue.item.itemType == ItemType.Healing)
        {
            foreach (GridItem remaining in Model.GetItems())
            {
                if (remaining.item != null && remaining.item.itemType == ItemType.Healing)
                {
                    return;
                }
            }

            var enemies = EnemyAIManager.Instance;
            if (enemies != null && enemies.HasEngagedEnemy())
            {
                VillageLeonDialogue.Report(player, VillageSpeechCue.LastHealCombat);
            }
            else
            {
                VillageLeonDialogue.Report(player, VillageSpeechCue.LastHealQuiet);
            }
        }
    }
}
