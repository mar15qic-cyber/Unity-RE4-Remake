using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 背包物品选中态与右键命令菜单控制器，独占当前选中、悬停、菜单目标与动态命令按钮状态。
/// 物品数量、网格位置与耐久写入继续由 InventoryManager / InventoryRulesModel 负责。
/// </summary>
internal sealed class InventoryItemCommandController
{
    private const int ItemCommandCapacity = 7;

    private GridItem selectedItem;
    private GridItem hoveredItem;
    private GridItem contextMenuItem;
    private readonly Button[] itemCommandButtons = new Button[ItemCommandCapacity];
    private int itemCommandCount;
    private Texture2D itemCommandIcons;

    internal GridItem SelectedItem => selectedItem;
    internal GridItem HoveredItem => hoveredItem;
    internal GridItem ContextMenuItem => contextMenuItem;
    internal int ItemCommandCount => itemCommandCount;

    internal void SelectItem(GridItem item)
    {
        selectedItem = item;
    }

    internal void ClearSelection()
    {
        selectedItem = null;
    }

    internal void SetHoveredItem(GridItem item)
    {
        hoveredItem = item;
    }

    internal void ClearHover()
    {
        hoveredItem = null;
    }

    internal void SetContextMenuItem(GridItem item)
    {
        contextMenuItem = item;
    }

    internal void ClearContextMenuItem()
    {
        contextMenuItem = null;
    }

    internal void ResetAllSelectionState()
    {
        selectedItem = null;
        hoveredItem = null;
        contextMenuItem = null;
    }

    internal void SyncSelectionAfterRefresh(
        InventoryManager manager,
        System.Action<GridItem> onItemSelected,
        System.Action onSelectionCleared)
    {
        if (selectedItem == null)
        {
            if (onSelectionCleared != null)
            {
                onSelectionCleared.Invoke();
            }

            return;
        }

        // 使用或整理后，原网格对象可能已经被移除，必须重新取得当前格子对象。
        GridItem currentItem = null;
        if (manager != null)
        {
            currentItem = manager.GetItemAt(selectedItem.gridX, selectedItem.gridY);
        }

        if (currentItem != null)
        {
            selectedItem = currentItem;
            if (onItemSelected != null)
            {
                onItemSelected.Invoke(currentItem);
            }
        }
        else
        {
            selectedItem = null;
            if (onSelectionCleared != null)
            {
                onSelectionCleared.Invoke();
            }
        }
    }

    internal void PresentItemCommands(
        InventoryUI host,
        RectTransform contextMenu,
        InventoryGridView gridView,
        GridItem item,
        Vector2 pointer,
        Sprite actionButtonHoverSprite,
        Text ctxUseButtonText,
        UnityAction onContextUse,
        UnityAction onContextStore,
        UnityAction onContextDiscard,
        System.Action hideContextMenu,
        System.Action<GridItem> registerWeaponToWheel)
    {
        if (host == null || contextMenu == null || item == null || item.item == null)
        {
            return;
        }

        RectTransform parent = contextMenu.parent as RectTransform;
        if (parent == null)
        {
            return;
        }

        if (itemCommandButtons[0] == null)
        {
            InitializeItemCommands(contextMenu, actionButtonHoverSprite, ctxUseButtonText);
        }

        itemCommandCount = 0;
        bool weapon = item.item.itemType == ItemType.Weapon && item.item.weaponType != WeaponType.Knife;
        if (weapon)
        {
            AddItemCommand("装备", 0, () =>
            {
                if (hideContextMenu != null)
                {
                    hideContextMenu.Invoke();
                }

                if (InventorySceneLoader.HasInstance)
                {
                    InventorySceneLoader.Instance.EquipAndClose(item.item.weaponType);
                }
            });
            bool laser = InventoryRulesModel.SupportsPistolLaser(item.item);
            string partName = "瞄准镜";
            if (laser)
            {
                partName = "激光瞄准器";
            }
            if ((laser || InventoryRulesModel.SupportsOpticScope(item.item)) && InventoryManager.Instance != null)
            {
                if (item.HasAttachedScope)
                {
                    AddItemCommand("拆下" + partName, 1, () =>
                    {
                        if (hideContextMenu != null)
                        {
                            hideContextMenu.Invoke();
                        }

                        if (InventoryManager.Instance != null)
                        {
                            if (!InventoryManager.Instance.TryDetachScope(item, out string failureMessage)
                                && !string.IsNullOrEmpty(failureMessage))
                            {
                                Debug.LogWarning("[背包] " + failureMessage);
                            }
                        }
                    });
                }
                else
                {
                    GridItem availableScope = InventoryManager.Instance.FindScopeInInventory(laser);
                    if (availableScope != null)
                    {
                        AddItemCommand("装上" + partName, 1, () =>
                        {
                            if (hideContextMenu != null)
                            {
                                hideContextMenu.Invoke();
                            }

                            if (InventoryManager.Instance != null)
                            {
                                InventoryManager.Instance.TryAttachScope(availableScope, item);
                            }
                        });
                    }
                    else
                    {
                        AddItemCommand("零件", 1, null);
                    }
                }
            }
            else
            {
                AddItemCommand("零件", 1, null);
            }
        }
        else if ((InventoryRulesModel.IsOpticScopeItem(item.item) || InventoryRulesModel.IsPistolLaser(item.item)) && InventoryManager.Instance != null)
        {
            System.Collections.Generic.List<GridItem> compatibleWeapons = InventoryManager.Instance.GetScopeCompatibleWeapons(true, InventoryRulesModel.IsPistolLaser(item.item));
            for (int w = 0; w < compatibleWeapons.Count; w++)
            {
                GridItem targetWeapon = compatibleWeapons[w];
                if (targetWeapon == null || targetWeapon.item == null)
                {
                    continue;
                }

                AddItemCommand("装至 " + targetWeapon.item.displayName, 1, () =>
                {
                    if (hideContextMenu != null)
                    {
                        hideContextMenu.Invoke();
                    }

                    if (InventoryManager.Instance != null)
                    {
                        InventoryManager.Instance.TryAttachScope(item, targetWeapon);
                    }
                });
            }
        }
        else if (item.item.itemType != ItemType.Weapon
            && InventoryManager.Instance != null
            && InventoryManager.Instance.CanUseItem(item.item))
        {
            AddItemCommand(ResolveUseText(item.item), 0, onContextUse);
        }

        if (host.TryGetComponent<InventoryCraftingPanel>(out InventoryCraftingPanel craftingPanel))
        {
            ItemData recipe = craftingPanel.FindRecipeForIngredient(item.item);
            if (recipe != null)
            {
                AddItemCommand("合成", 1, () =>
                {
                    if (hideContextMenu != null)
                    {
                        hideContextMenu.Invoke();
                    }

                    craftingPanel.ShowIngredientRecipe(recipe);
                });
            }
        }

        if (ItemInspectionUI.HasInstance && item.item.GetInspectionModelPrefab() != null)
        {
            AddItemCommand("检视", 2, () =>
            {
                if (hideContextMenu != null)
                {
                    hideContextMenu.Invoke();
                }

                ItemInspectionUI.Instance.Show(item.item);
            });
        }

        if (StorageBoxManager.HasInstance)
        {
            LeonController player = LeonController.Instance;
            bool canStore = StorageBoxManager.Instance.IsOpen
                || (weapon && player != null && player.currentWeapon != item.item.weaponType);
            if (canStore)
            {
                AddItemCommand("移至寄存箱", 3, onContextStore);
            }
            else if (weapon)
            {
                AddItemCommand("移至寄存箱", 3, null);
            }
        }

        if (weapon)
        {
            AddItemCommand("登记快捷栏", 4, () =>
            {
                if (hideContextMenu != null)
                {
                    hideContextMenu.Invoke();
                }

                if (registerWeaponToWheel != null)
                {
                    registerWeaponToWheel.Invoke(item);
                }
            });
        }

        AddItemCommand("丢弃", 5, onContextDiscard);
        for (int index = itemCommandCount; index < ItemCommandCapacity; index++)
        {
            if (itemCommandButtons[index] != null)
            {
                itemCommandButtons[index].gameObject.SetActive(false);
            }
        }

        const float rowHeight = 37f;
        const float width = 210f;
        contextMenu.SetAsLastSibling();
        contextMenu.sizeDelta = new Vector2(width, rowHeight * itemCommandCount);
        Vector2 origin;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, pointer, null, out origin);
        if (gridView != null)
        {
            RectTransform widget = gridView.GetItemWidget(item);
            if (widget != null)
            {
                Vector3[] corners = new Vector3[4];
                widget.GetWorldCorners(corners);
                Vector3 upperRight = parent.InverseTransformPoint(corners[2]);
                origin = new Vector2(upperRight.x + 2f, upperRight.y);
                if (origin.x + width > parent.rect.xMax)
                {
                    origin.x = parent.InverseTransformPoint(corners[1]).x - width - 2f;
                }
            }
        }

        origin.x = Mathf.Clamp(origin.x, parent.rect.xMin, Mathf.Max(parent.rect.xMin, parent.rect.xMax - width));
        origin.y = Mathf.Clamp(origin.y, Mathf.Min(parent.rect.yMax, parent.rect.yMin + contextMenu.rect.height), parent.rect.yMax);
        contextMenu.localPosition = origin;
        if (EventSystem.current != null && itemCommandButtons[0] != null)
        {
            EventSystem.current.SetSelectedGameObject(itemCommandButtons[0].gameObject);
        }
    }

    internal bool ExecuteContextDiscard(bool interactive, System.Action hideMenu, System.Action clearSelectionDisplay)
    {
        if (contextMenuItem == null || !interactive)
        {
            return false;
        }

        InventoryManager manager = InventoryManager.Instance;
        if (manager != null)
        {
            manager.DiscardItemAt(contextMenuItem.gridX, contextMenuItem.gridY);
            AudioManager.PlayInterface(AudioEventNames.UICaseConfirm);
        }

        if (hideMenu != null)
        {
            hideMenu.Invoke();
        }

        selectedItem = null;
        if (clearSelectionDisplay != null)
        {
            clearSelectionDisplay.Invoke();
        }

        return true;
    }

    internal bool ExecuteContextStore(bool interactive, System.Action hideMenu, System.Action clearSelectionDisplay)
    {
        if (contextMenuItem == null || !interactive)
        {
            return false;
        }

        StorageBoxManager storageManager = StorageBoxManager.Instance;
        if (storageManager != null)
        {
            bool transferred = storageManager.TransferToStorage(contextMenuItem);
            if (!transferred)
            {
                AudioManager.PlayInterface(AudioEventNames.UICaseError);
            }
        }

        if (hideMenu != null)
        {
            hideMenu.Invoke();
        }

        selectedItem = null;
        if (clearSelectionDisplay != null)
        {
            clearSelectionDisplay.Invoke();
        }

        return true;
    }

    internal static string ResolveUseText(ItemData item)
    {
        if (item == null)
        {
            return "使用";
        }

        if (item.itemType == ItemType.Ammo)
        {
            return "装填";
        }

        if (item.itemType == ItemType.Weapon)
        {
            return "登记快捷栏";
        }

        return "使用";
    }

    private void InitializeItemCommands(RectTransform contextMenu, Sprite actionButtonHoverSprite, Text ctxUseButtonText)
    {
        foreach (Transform child in contextMenu)
        {
            child.gameObject.SetActive(false);
        }

        if (contextMenu.TryGetComponent<LayoutGroup>(out LayoutGroup layout))
        {
            layout.enabled = false;
        }

        if (contextMenu.TryGetComponent<Shadow>(out Shadow shadow))
        {
            shadow.enabled = false;
        }

        if (contextMenu.TryGetComponent<Image>(out Image panel))
        {
            panel.sprite = null;
            panel.color = new Color(0.045f, 0.043f, 0.04f, 0.93f);
        }

        itemCommandIcons = Resources.Load<Texture2D>("UI/ItemCommandIcons");
        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (ctxUseButtonText != null && ctxUseButtonText.font != null)
        {
            font = ctxUseButtonText.font;
        }

        for (int index = 0; index < ItemCommandCapacity; index++)
        {
            GameObject row = new GameObject("物品菜单项", typeof(RectTransform), typeof(Image), typeof(Button));
            RectTransform rect = (RectTransform)row.transform;
            rect.SetParent(contextMenu, false);
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.sizeDelta = new Vector2(0f, 37f);
            rect.anchoredPosition = new Vector2(0f, -37f * index);

            Image background = row.GetComponent<Image>();
            Button button = row.GetComponent<Button>();
            background.color = Color.white;
            background.sprite = actionButtonHoverSprite;
            button.targetGraphic = background;
            button.colors = new ColorBlock
            {
                normalColor = new Color(0f, 0f, 0f, 0.01f),
                highlightedColor = new Color(0.70f, 0.68f, 0.61f, 0.81f),
                selectedColor = new Color(0.70f, 0.68f, 0.61f, 0.81f),
                pressedColor = new Color(0.55f, 0.54f, 0.48f, 0.8f),
                disabledColor = new Color(0f, 0f, 0f, 0.01f),
                colorMultiplier = 1f,
                fadeDuration = 0f
            };
            background.canvasRenderer.SetColor(button.colors.normalColor);

            EventTrigger trigger = row.AddComponent<EventTrigger>();
            EventTrigger.Entry hover = new EventTrigger.Entry
            {
                eventID = EventTriggerType.PointerEnter
            };
            hover.callback.AddListener(_ =>
            {
                if (button.interactable && EventSystem.current != null)
                {
                    EventSystem.current.SetSelectedGameObject(button.gameObject);
                }
            });
            trigger.triggers.Add(hover);

            RawImage icon = new GameObject("图标", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
            icon.transform.SetParent(rect, false);
            icon.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            icon.rectTransform.anchorMax = icon.rectTransform.anchorMin;
            icon.rectTransform.anchoredPosition = new Vector2(23f, 0f);
            icon.rectTransform.sizeDelta = new Vector2(23f, 23f);
            icon.texture = itemCommandIcons;
            icon.enabled = itemCommandIcons != null;
            icon.raycastTarget = false;

            Text label = new GameObject("命令文字", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
            label.transform.SetParent(rect, false);
            label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.offsetMin = new Vector2(42f, 0f);
            label.rectTransform.offsetMax = new Vector2(-8f, 0f);
            label.font = font;
            label.alignment = TextAnchor.MiddleLeft;
            label.fontSize = 18;
            label.raycastTarget = false;
            itemCommandButtons[index] = button;
        }
    }

    private void AddItemCommand(string caption, int iconIndex, UnityAction invoke)
    {
        if (itemCommandCount >= ItemCommandCapacity)
        {
            return;
        }

        Button button = itemCommandButtons[itemCommandCount];
        itemCommandCount++;
        if (button == null)
        {
            return;
        }

        button.gameObject.SetActive(true);
        button.interactable = invoke != null;
        button.onClick.RemoveAllListeners();
        Text label = button.GetComponentInChildren<Text>();
        RawImage icon = button.GetComponentInChildren<RawImage>();
        Color color = new Color(0.92f, 0.91f, 0.87f);
        if (invoke == null)
        {
            color = new Color(0.42f, 0.41f, 0.38f);
        }

        if (label != null)
        {
            label.text = caption;
            label.color = color;
        }

        if (icon != null)
        {
            icon.color = color;
            icon.uvRect = new Rect(iconIndex / 6f, 0f, 1f / 6f, 1f);
        }

        if (invoke != null)
        {
            button.onClick.AddListener(invoke);
        }
    }
}
