using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// 寄存箱管理器。存储玩家寄存的物品。
/// 武器视觉显隐唯一由 LeonWeaponVisualController 负责。
/// 当前武器必须先通过正式武器事务切换到仍在背包中的另一把枪，事务完成后才提交寄存。
/// 转移操作保证原子性：成功时来源与目标数量一致，失败时双方不变。
/// </summary>
/// <remarks>仓库场景宿主，连接已绑定玩家、背包及仓库规则；跨容器存取通过既有原子交接提交，界面不直接修改物品归属。</remarks>
[DefaultExecutionOrder(-100)]
public class StorageBoxManager : Singleton<StorageBoxManager>, IManualSingleton
{
    protected override bool Persistent => false;

    [Header("本局引用")]
    [UnityEngine.Serialization.FormerlySerializedAs("本局背包")]
    [UnityEngine.InspectorName("本局背包")]
    public InventoryManager currentSessionInventory;
    [UnityEngine.Serialization.FormerlySerializedAs("本局玩家")]
    [UnityEngine.InspectorName("本局玩家")]
    public LeonController currentSessionPlayer;
    /// <summary>是否关闭时保持旧版限制。启用后允许把当前手持武器存入箱子；关闭时保持旧版限制。</summary>
    [Header("存取规则")]
    [Tooltip("启用后允许把当前手持武器存入箱子；关闭时保持旧版限制。")]
    public bool allowStoringEquippedWeapon = true;
    /// <summary>是否新游戏的寄存箱中预置一把满弹匣、无备用弹药的奖励步枪。新游戏的寄存箱中预置一把满弹匣、无备用弹药的奖励步枪。</summary>
    [Header("初始奖励")]
    [Tooltip("新游戏的寄存箱中预置一把满弹匣、无备用弹药的奖励步枪。")]
    public bool includeRewardRifle = true;
    public StorageRulesModel Model { get; } = new StorageRulesModel();

    private readonly ItemUseService useService = new ItemUseService();
    public event System.Action OnStorageChanged { add => Model.OnStorageChanged += value; remove => Model.OnStorageChanged -= value; }

    /// <summary>转移已失败时的通知回调。</summary>
    public event System.Action<string> OnTransferFailed;
    public bool IsOpen { get; private set; }
    public bool IsTransferPending => useService.WaitingStored;

    public IReadOnlyList<GridItem> GetStorageItems() => Model.GetStorageItems();
    void Start()
    {
        ResetForNewRun();
    }

    /// <summary>清空上一局寄存内容，并恢复新局的初始奖励。</summary>
    public void ResetForNewRun()
    {
        ClearPendingTransfer();
        IsOpen = false;
        ItemData reward;
        if (includeRewardRifle)
        {
            reward = Resources.Load<ItemData>("Items/Rifle");
        }
        else
        {
            reward = null;
        }

        if (includeRewardRifle && reward == null)
        {
            Debug.LogWarning("[寄存箱] 无法加载奖励步枪物品数据。", this);
        }

        Model.Initialize(reward);
    }

    bool ValidateInventorySource(GridItem item, InventoryManager invMgr) => invMgr != null && Model.ValidateInventorySource(item, invMgr.Model);
    bool CommitTransferToStorage(GridItem source, InventoryManager invMgr)
    {
        if (invMgr == null || !Model.CommitTransferToStorage(source, invMgr.Model))
        {
            return false;
        }

        AudioManager.PlayInterface(AudioEventNames.UICaseConfirm);
        return true;
    }
    public bool TransferToInventory(GridItem item)
    {
        if (this == null || !isActiveAndEnabled || !gameObject.scene.isLoaded)
        {
            return false;
        }

        InventoryManager inventory = currentSessionInventory;
        if (inventory == null || !Model.TransferToInventory(item, inventory.Model))
        {
            return false;
        }

        AudioManager.PlayInterface(AudioEventNames.UICaseConfirm);
        return true;
    }

    /// <summary>
    /// 从背包存入箱子（原子操作）。
    /// 先验证全部条件，确认后再执行修改。
    /// </summary>
    public bool TransferToStorage(GridItem item)
    {
        if (this == null || !isActiveAndEnabled || !gameObject.scene.isLoaded)
        {
            return false;
        }

        if (item == null || item.item == null)
        {
            return false;
        }

        if (IsTransferPending)
        {
            return false;
        }

        InventoryManager invMgr = currentSessionInventory;
        if (!ValidateInventorySource(item, invMgr))
        {
            return false;
        }

        if (item.item.itemType == ItemType.Weapon)
        {
            LeonController leon = currentSessionPlayer;
            bool isEquipped = leon != null && leon.currentWeapon == item.item.weaponType;
            if (isEquipped)
            {
                if (!allowStoringEquippedWeapon)
                {
                    return false;
                }

                LeonWeaponHandler weaponHandler = leon.GetComponent<LeonWeaponHandler>();
                if (weaponHandler == null)
                {
                    return false;
                }

                int requestVersion = useService.BeginStored(invMgr.Model, item, gameObject.scene.handle);
                if (requestVersion == 0)
                {
                    return false;
                }

                if (!weaponHandler.TrySwitchAwayForStorage(item.item.weaponType, /* 中文含义：是否成功。 */ success => OnStorageWeaponSwitchCompleted(success, requestVersion)))
                {
                    if (requestVersion == useService.StoredId)
                    {
                        ClearPendingTransfer();
                    }

                    return false;
                }

                return true;
            }
        }

        return CommitTransferToStorage(item, invMgr);
    }

    void OnStorageWeaponSwitchCompleted(bool success, int requestVersion)
    {
        bool valid = this != null && isActiveAndEnabled && gameObject.scene.isLoaded;
        global::ItemUseService callReceiver6 = useService;
        int argumentValue3 = requestVersion;
        bool argumentValue4 = success;
        bool argumentValue5 = valid;
        // 分支选出的游戏对象的场景的句柄。
        int selectedValue2;
        if (valid)
        {
            selectedValue2 = gameObject.scene.handle;
        }
        else
        {
            selectedValue2 = -1;
        }

        int result = callReceiver6.CompleteStored(argumentValue3, argumentValue4, argumentValue5, selectedValue2, Model);
        if (result == 1)
        {
            AudioManager.PlayInterface(AudioEventNames.UICaseConfirm);
        }
        else if (result == -1)
        {
            global::System.Action<string> receiverValue7 = OnTransferFailed;
            if (!global::System.Object.ReferenceEquals(receiverValue7, null))
            {
                receiverValue7.Invoke("武器切换被中断，未执行寄存。");
            }
        }
        else if (result == -2)
        {
            global::System.Action<string> receiverValue8 = OnTransferFailed;
            if (!global::System.Object.ReferenceEquals(receiverValue8, null))
            {
                receiverValue8.Invoke("背包内容已变化，武器未能存入寄存箱。");
            }
        }
    }

    void ClearPendingTransfer() => useService.CancelStored();
    void OnDisable() => ClearPendingTransfer();
    /// <summary>使用背包实际添加的完整放置规划，失败不改变任何物品实例。</summary>
    public void Open()
    {
        IsOpen = true;
        NotifyChanged();
    }

    public void Close()
    {
        IsOpen = false;
        NotifyChanged();
    }

    void NotifyChanged()
    {
        Model.NotifyChanged();
    }
}
