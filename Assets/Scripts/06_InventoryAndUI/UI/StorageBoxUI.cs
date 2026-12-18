using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using System.Collections;

/// <summary>
/// 寄存箱 UI — 左侧箱子列表 + 右侧共享网格视图
/// 支持从背包拖入箱子和从箱子拖回背包
/// </summary>
/// <remarks>仓库与背包的存取界面，把选择和转移意图交给已有宿主及规则服务，完成后读取双方当前结果刷新显示。</remarks>
public class StorageBoxUI : MonoBehaviour
{
    [Header("统一视觉主题")]
    public UIVisualTheme visualTheme;
    [Header("物品三维预览")]
    [UnityEngine.Serialization.FormerlySerializedAs("物品预览")]
    [UnityEngine.InspectorName("物品预览")]
    public StoredItemPreview itemPreview;
    public static StorageBoxUI Instance { get; private set; }

    [Header("面板引用")]
    public CanvasGroup panel;
    public RectTransform storageListContainer;
    public RectTransform inventoryGridContainer;
    /// <summary>留空时自动使用箱子滚动区域。背包物品拖入箱子时使用的投放区域；留空时自动使用箱子滚动区域。</summary>
    [Tooltip("背包物品拖入箱子时使用的投放区域；留空时自动使用箱子滚动区域。")]
    public RectTransform storageDropArea;
    [Header("标题")]
    public Text titleText;
    public Text storageTitleText;
    public Text inventoryTitleText;
    [Header("提示")]
    public Text hintText;
    /// <summary>界面淡入淡出的持续时间。</summary>
    [Header("动画")]
    public float fadeDuration = 0.25f;
    /// <summary>背包网格视图组件。右侧背包网格视图组件。</summary>
    [Header("共享网格视图")]
    [Tooltip("右侧背包网格视图组件")]
    public InventoryGridView gridView;
    /// <summary>左侧箱子区域投放高亮 Image。</summary>
    [Header("投放高亮")]
    [Tooltip("左侧箱子区域投放高亮 Image")]
    public Image dropZoneHighlight;
    [Tooltip("投放高亮颜色")]
    public Color dropZoneColor = new Color(0.15f, 1f, 0.35f, 0.3f);
    /// <summary>右侧背包区域投放高亮 Image。</summary>
    [Tooltip("右侧背包区域投放高亮 Image")]
    public Image inventoryDropZoneHighlight;
    [Tooltip("右侧投放高亮颜色")]
    public Color inventoryDropZoneColor = new Color(0.3f, 0.6f, 1f, 0.3f);
    [Header("失败提示")]
    [Tooltip("操作失败提示文本")]
    public Text failHintText;
    public float failHintDuration = 1.5f;
    /// <summary>拖拽时跟随光标的图标（留空则自动创建）。</summary>
    [Header("拖拽幽灵图标")]
    [Tooltip("拖拽时跟随光标的图标（留空则自动创建）")]
    public Image dragGhost;
    private RectTransform dragGhostRt;
    private bool isVisible;
    public bool IsVisible => isVisible;

    private Coroutine fadeRoutine;
    private StorageBoxController activeController;
    private bool gridWarningShown;
    private StorageBoxManager subscribedStorageManager;
    // 复用寄存箱行，隐藏时只保留一次待刷新标记。
    private readonly System.Collections.Generic.Dictionary<GridItem, GameObject> storageEntries = new System.Collections.Generic.Dictionary<GridItem, GameObject>();
    private readonly System.Collections.Generic.List<GameObject> pooledStorageEntries = new System.Collections.Generic.List<GameObject>();
    private bool storageRefreshPending;
    private bool inventoryRefreshPending;
    /// <summary>是否可复用的仓库条目集合缓存。</summary>
    private bool reusableStorageEntriesCached;
    private InventoryManager subscribedInventoryManager;
    /// <summary>焦点、拖拽转移与失败反馈表现器。</summary>
    private readonly StorageBoxSelectionPresenter selectionPresenter = new StorageBoxSelectionPresenter();
    internal StorageBoxSelectionPresenter SelectionPresenter => selectionPresenter;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
    }

    private bool viewInitialized;

    void Start()
    {
        InitializeView();
    }

    private void InitializeView()
    {
        if (viewInitialized)
        {
            return;
        }

        ResolveGridView();
        if (panel != null)
        {
            panel.alpha = 0f;
            panel.interactable = false;
            panel.blocksRaycasts = false;
            panel.gameObject.SetActive(false);
        }

        if (hintText != null)
        {
            hintText.text = "左键拖拽存取  |  右键背包物品快速存入  |  左键箱子物品取回  |  E/Esc/Tab 关闭";
        }

        if (failHintText != null)
        {
            failHintText.gameObject.SetActive(false);
        }

        if (dropZoneHighlight != null)
        {
            dropZoneHighlight.gameObject.SetActive(false);
        }

        // 初始化拖拽幽灵图标
        EnsureDragGhost();
        BindManagerEvents();
        ConfigureGridCallbacks();
        viewInitialized = true;
    }

    void OnDestroy()
    {
        if (GameUIManager.HasInstance)
        {
            GameUIManager.Instance.UnregisterModal(this);
        }

        UnbindManagerEvents();
        if (Instance == this)
        {
            Instance = null;
        }
    }

    void Update()
    {
        if (!isVisible)
        {
            return;
        }

        if (storageRefreshPending)
        {
            storageRefreshPending = false;
            RefreshStorageList();
        }

        if (inventoryRefreshPending)
        {
            inventoryRefreshPending = false;
            RefreshInventoryGridInternal();
        }

        if (!Input.GetKeyDown(KeyCode.Escape) && !Input.GetKeyDown(KeyCode.Tab) && !Input.GetKeyDown(KeyCode.E))
        {
            return;
        }

        if (GameUIManager.HasInstance && !GameUIManager.Instance.TryClaimModalInput())
        {
            return;
        }

        Close();
    }

    public void Show(StorageBoxController controller = null)
    {
        TryShow(controller);
    }

    internal bool TryShow(StorageBoxController controller)
    {
        if (isVisible || !isActiveAndEnabled || panel == null)
        {
            return false;
        }

        InventorySceneLoader loader = InventorySceneLoader.Instance;
        if (loader != null && (loader.IsVisible || loader.IsLoading))
        {
            return false;
        }

        // Additive 加载的调用方可能早于本组件的 Start 收到完成通知。
        InitializeView();
        MenuThemeApplier.Apply(transform, visualTheme);
        if (visualTheme != null && LeonController.Instance != null)
        {
            OriginalMenuBackdrop.Show(panel.transform, visualTheme.originalBackdropMaterial,
                LeonController.Instance.playerCamera);
        }

        ConfigureGridCallbacks();
        BindManagerEvents();
        activeController = controller;
        isVisible = true;
        global::StorageBoxManager receiverValue1 = StorageBoxManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue1, null))
        {
            receiverValue1.Open();
        }

        global::GameUIManager receiverValue2 = GameUIManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue2, null))
        {
            receiverValue2.RegisterModal(this, GameUIManager.State.Storage);
        }

        if (panel != null)
        {
            panel.alpha = 0f;
            panel.interactable = false;
            panel.blocksRaycasts = false;
            panel.gameObject.SetActive(true);
        }

        RefreshStorageList();
        storageRefreshPending = false;
        inventoryRefreshPending = false;
        RefreshInventoryGridInternal();
        if (gridView != null && gridView.threeDimensionalPresentation != null)
        {
            gridView.threeDimensionalPresentation.Show();
            RefreshInventoryGridInternal();
        }
        selectionPresenter.ClearFocus(itemPreview);

        if (fadeRoutine != null)
        {
            StopCoroutine(fadeRoutine);
        }

        fadeRoutine = StartCoroutine(FadeIn());
        return true;
    }

    void ResolveGridView()
    {
        if (gridView == null)
        {
            gridView = GetComponent<InventoryGridView>();
        }

        if (gridView == null)
        {
            gridView = GetComponentInChildren<InventoryGridView>(true);
        }

        if (gridView == null)
        {
            gridView = gameObject.AddComponent<InventoryGridView>();
        }

        if (gridView.gridContainer == null)
        {
            // 赋值前保存的目标背包网格视图组件。
            global::InventoryGridView assignmentReceiver3 = gridView;
            if (inventoryGridContainer != null)
            {
                assignmentReceiver3.gridContainer = inventoryGridContainer;
            }
            else
            {
                assignmentReceiver3.gridContainer = FindRectTransform("GridContainer");
            }
        }

        if (gridView.gridArea == null)
        {
            gridView.gridArea = FindRectTransform("GridArea");
        }

        if ((gridView.gridContainer == null || gridView.gridArea == null) && !gridWarningShown)
        {
            gridWarningShown = true;
            Debug.LogError("[寄存箱界面] 无法恢复右侧背包网格引用。", this);
        }
    }

    void ConfigureGridCallbacks()
    {
        if (gridView == null)
        {
            return;
        }

        gridView.sourceType = InventoryGridView.GridSource.Inventory;
        gridView.onItemPointerDown = OnInventoryItemPointerDown;
        gridView.onItemDrag = OnInventoryItemDrag;
        gridView.onItemPointerUp = OnInventoryItemPointerUp;
        gridView.onItemClicked = OnInventoryItemClicked;
        gridView.onCellClicked = OnInventoryCellClicked;
        gridView.onItemHoverEnter = OnInventoryItemHoverEnter;
        gridView.onItemHoverExit = OnInventoryItemHoverExit;
    }

    void BindManagerEvents()
    {
        StorageBoxManager storageManager = StorageBoxManager.Instance;
        if (subscribedStorageManager != storageManager)
        {
            if (subscribedStorageManager != null)
            {
                subscribedStorageManager.OnStorageChanged -= RequestStorageRefresh;
                subscribedStorageManager.OnTransferFailed -= ShowFailHint;
            }

            subscribedStorageManager = storageManager;
            if (subscribedStorageManager != null)
            {
                subscribedStorageManager.OnStorageChanged += RequestStorageRefresh;
                subscribedStorageManager.OnTransferFailed += ShowFailHint;
            }
        }

        InventoryManager inventoryManager = InventoryManager.Instance;
        if (subscribedInventoryManager == inventoryManager)
        {
            return;
        }

        if (subscribedInventoryManager != null)
        {
            subscribedInventoryManager.OnInventoryChanged -= RequestInventoryRefresh;
        }

        subscribedInventoryManager = inventoryManager;
        if (subscribedInventoryManager != null)
        {
            subscribedInventoryManager.OnInventoryChanged += RequestInventoryRefresh;
        }
    }

    void UnbindManagerEvents()
    {
        if (subscribedStorageManager != null)
        {
            subscribedStorageManager.OnStorageChanged -= RequestStorageRefresh;
            subscribedStorageManager.OnTransferFailed -= ShowFailHint;
        }

        if (subscribedInventoryManager != null)
        {
            subscribedInventoryManager.OnInventoryChanged -= RequestInventoryRefresh;
        }

        subscribedStorageManager = null;
        subscribedInventoryManager = null;
    }

    RectTransform FindRectTransform(string objectName)
    {
        RectTransform[] rects = GetComponentsInChildren<RectTransform>(true);
        for (int i = 0; i < rects.Length; i++)
        {
            if (rects[i].name == objectName)
            {
                return rects[i];
            }
        }

        return null;
    }

    public void Close()
    {
        if (gridView != null && gridView.threeDimensionalPresentation != null)
        {
            gridView.threeDimensionalPresentation.ImmediateHide();
        }
        if (!isVisible)
        {
            return;
        }

        isVisible = false;
        selectionPresenter.ResetForClose(this, failHintText, itemPreview, ClearDragVisuals);
        if (itemPreview != null)
        {
            itemPreview.Close();
        }

        global::StorageBoxManager receiverValue5 = StorageBoxManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue5, null))
        {
            receiverValue5.Close();
        }

        global::GameUIManager receiverValue6 = GameUIManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue6, null))
        {
            receiverValue6.UnregisterModal(this);
        }

        global::StorageBoxController receiverValue7 = activeController;
        if (!global::System.Object.ReferenceEquals(receiverValue7, null))
        {
            receiverValue7.CloseBox();
        }

        activeController = null;
        if (fadeRoutine != null)
        {
            StopCoroutine(fadeRoutine);
        }

        fadeRoutine = StartCoroutine(FadeOut());
    }

    IEnumerator FadeIn()
    {
        if (panel == null)
        {
            yield break;
        }

        float elapsed = 0f;
        while (elapsed < fadeDuration)
        {
            float t = elapsed / fadeDuration;
            float eased = 1f - (1f - t) * (1f - t) * (1f - t);
            panel.alpha = eased;
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }

        panel.alpha = 1f;
        panel.interactable = true;
        panel.blocksRaycasts = true;
    }

    IEnumerator FadeOut()
    {
        if (panel == null)
        {
            yield break;
        }

        float elapsed = 0f;
        float startAlpha = panel.alpha;
        while (elapsed < fadeDuration)
        {
            float t = elapsed / fadeDuration;
            float eased = 1f - t * t * t;
            panel.alpha = startAlpha * eased;
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }

        panel.alpha = 0f;
        panel.interactable = false;
        panel.blocksRaycasts = false;
        panel.gameObject.SetActive(false);
    }

    // ===== 左侧：箱子物品列表 =====
    void RefreshStorageList()
    {
        if (storageListContainer == null)
        {
            return;
        }

        CacheReusableStorageEntries();
        var desiredItems = new System.Collections.Generic.List<GridItem>();
        StorageBoxManager mgr = StorageBoxManager.Instance;
        if (mgr != null)
        {
            foreach (GridItem gi in mgr.GetStorageItems())
            {
                if (gi != null && !desiredItems.Contains(gi))
                {
                    desiredItems.Add(gi);
                }
            }
        }

        // 先回收失效行，再申请新行，保证同容量换物品时不会额外增长。
        var activeItems = new System.Collections.Generic.List<GridItem>(storageEntries.Keys);
        for (int i = 0; i < activeItems.Count; i++)
        {
            GridItem activeItem = activeItems[i];
            if (desiredItems.Contains(activeItem))
            {
                continue;
            }

            GameObject staleEntry;
            if (storageEntries.TryGetValue(activeItem, out staleEntry))
            {
                storageEntries.Remove(activeItem);
                ReleaseStorageEntry(staleEntry);
            }

            selectionPresenter.ClearIfMatchingItem(activeItem, ClearDragVisuals);
        }

        for (int i = 0; i < desiredItems.Count; i++)
        {
            GridItem gi = desiredItems[i];
            GameObject entry;
            if (storageEntries.TryGetValue(gi, out entry))
            {
                ConfigureStorageEntry(entry, gi, false);
            }
            else if (pooledStorageEntries.Count > 0)
            {
                int lastIndex = pooledStorageEntries.Count - 1;
                entry = pooledStorageEntries[lastIndex];
                pooledStorageEntries.RemoveAt(lastIndex);
                ConfigureStorageEntry(entry, gi, true);
            }
            else
            {
                entry = CreateStorageEntry(gi);
            }

            entry.transform.SetSiblingIndex(i);
            entry.SetActive(true);
            storageEntries[gi] = entry;
        }

        if (selectionPresenter.ActiveDragItem != null
            && selectionPresenter.ActiveDragSource == InventoryGridView.GridSource.Storage
            && !storageEntries.ContainsKey(selectionPresenter.ActiveDragItem))
        {
            selectionPresenter.ClearDragContext(ClearDragVisuals);
        }
    }

    GameObject CreateStorageEntry(GridItem gi)
    {
        GameObject go = new GameObject("StorageEntry", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement), typeof(Image), typeof(EventTrigger));
        go.transform.SetParent(storageListContainer, false);
        HorizontalLayoutGroup layoutGroup = go.GetComponent<HorizontalLayoutGroup>();
        layoutGroup.spacing = 12f;
        layoutGroup.childControlWidth = true;
        layoutGroup.childControlHeight = false;
        layoutGroup.childForceExpandWidth = false;
        layoutGroup.childForceExpandHeight = true;
        layoutGroup.padding = new RectOffset(10, 10, 4, 4);
        LayoutElement layoutElement = go.GetComponent<LayoutElement>();
        layoutElement.preferredHeight = 44f;
        layoutElement.flexibleWidth = 1f;
        Image background = go.GetComponent<Image>();
        background.raycastTarget = true;
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.sizeDelta = new Vector2(0f, 44f);
        GameObject iconObject = new GameObject("Icon", typeof(RectTransform), typeof(Image));
        iconObject.transform.SetParent(go.transform, false);
        LayoutElement iconLayout = iconObject.AddComponent<LayoutElement>();
        iconLayout.preferredWidth = 64f;
        iconLayout.preferredHeight = 36f;
        iconLayout.flexibleWidth = 0f;
        iconObject.GetComponent<Image>().raycastTarget = false;
        GameObject labelObject = new GameObject("Label", typeof(RectTransform), typeof(Text));
        labelObject.transform.SetParent(go.transform, false);
        LayoutElement labelLayout = labelObject.AddComponent<LayoutElement>();
        labelLayout.flexibleWidth = 1f;
        labelLayout.preferredHeight = 44f;
        Text label = labelObject.GetComponent<Text>();
        global::UnityEngine.UI.Text assignmentReceiver8 = label;
        if (visualTheme != null)
        {
            assignmentReceiver8.font = visualTheme.interfaceFont;
        }
        else
        {
            assignmentReceiver8.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        label.fontSize = 20;
        label.alignment = TextAnchor.MiddleLeft;
        label.raycastTarget = false;
        RefinedMenuStyle.AddRowLine(go.transform);
        ConfigureStorageEntry(go, gi, true);
        go.SetActive(false);
        return go;
    }

    void ConfigureStorageEntry(GameObject go, GridItem gi, bool rebindCallbacks)
    {
        if (go == null || gi == null || gi.item == null)
        {
            return;
        }

        go.name = "Storage_" + gi.item.displayName;
        Color normalColor = Color.clear;
        Color hoverColor = new Color(.75f, .77f, .73f, .52f);
        Image background = go.GetComponent<Image>();
        if (background != null)
        {
            if (visualTheme != null)
            {
                background.sprite = visualTheme.originalSelectionBand;
                background.material = visualTheme.originalSelectionMaterial;
                background.type = Image.Type.Simple;
            }
            if (rebindCallbacks)
            {
                background.color = normalColor;
            }

            background.raycastTarget = true;
        }

        Transform iconTransform = go.transform.Find("Icon");
        Image icon;
        if (iconTransform != null)
        {
            icon = iconTransform.GetComponent<Image>();
        }
        else
        {
            icon = null;
        }

        if (icon != null)
        {
            icon.sprite = gi.item.icon;
            icon.preserveAspect = true;
            global::UnityEngine.UI.Image assignmentReceiver11 = icon;
            if (gi.item.icon != null)
            {
                assignmentReceiver11.color = Color.white;
            }
            else
            {
                assignmentReceiver11.color = new Color(0.3f, 0.3f, 0.3f, 0.8f);
            }

            icon.raycastTarget = false;
            Transform badgeTransform = iconTransform.Find("ScopeBadge");
            Image badgeImage = null;
            if (badgeTransform != null)
            {
                badgeImage = badgeTransform.GetComponent<Image>();
            }
            else if (gi.HasAttachedScope)
            {
                GameObject badgeGo = new GameObject("ScopeBadge", typeof(Image));
                badgeGo.transform.SetParent(iconTransform, false);
                RectTransform badgeRt = badgeGo.GetComponent<RectTransform>();
                Vector2 bottomRight = new Vector2(1f, 0f);
                badgeRt.anchorMin = bottomRight;
                badgeRt.anchorMax = bottomRight;
                badgeRt.pivot = bottomRight;
                badgeRt.anchoredPosition = new Vector2(-2f, 2f);
                badgeRt.sizeDelta = new Vector2(18f, 18f);
                badgeImage = badgeGo.GetComponent<Image>();
                badgeImage.sprite = InventoryPresentationConfiguration.GetAttachmentBadgeSprite();
                badgeImage.color = Color.white;
                badgeImage.raycastTarget = false;
            }

            if (badgeImage != null)
            {
                badgeImage.gameObject.SetActive(gi.HasAttachedScope);
            }
        }

        Transform labelTransform = go.transform.Find("Label");
        Text label;
        if (labelTransform != null)
        {
            label = labelTransform.GetComponent<Text>();
        }
        else
        {
            label = null;
        }

        if (label != null)
        {
            string scopeTag;
            if (gi.HasAttachedScope)
            {
                scopeTag = " [瞄准镜]";
            }
            else
            {
                scopeTag = string.Empty;
            }

            label.text = gi.item.displayName + scopeTag + "　× " + gi.count;
            label.color = Color.white;
        }

        if (!rebindCallbacks)
        {
            return;
        }

        EventTrigger trigger = go.GetComponent<EventTrigger>();
        if (trigger == null)
        {
            trigger = go.AddComponent<EventTrigger>();
        }

        trigger.triggers.Clear();
        EventTrigger.Entry enterEntry = new EventTrigger.Entry
        {
            eventID = EventTriggerType.PointerEnter
        };
        enterEntry.callback.AddListener( /* 中文含义：当前流程中不使用的传入结果。 */_ =>
        {
            AudioManager.PlayInterface(AudioEventNames.UICaseHover);
            selectionPresenter.SetFocusedItem(gi, itemPreview);

            Image image = go.GetComponent<Image>();
            if (image != null)
            {
                image.color = hoverColor;
            }
        });
        trigger.triggers.Add(enterEntry);
        EventTrigger.Entry exitEntry = new EventTrigger.Entry
        {
            eventID = EventTriggerType.PointerExit
        };
        exitEntry.callback.AddListener( /* 中文含义：当前流程中不使用的传入结果。 */_ =>
        {
            Image image = go.GetComponent<Image>();
            if (image != null)
            {
                image.color = normalColor;
            }
        });
        trigger.triggers.Add(exitEntry);
        EventTrigger.Entry downEntry = new EventTrigger.Entry
        {
            eventID = EventTriggerType.PointerDown
        };
        downEntry.callback.AddListener( /* 中文含义：当前基础事件配置。 */e =>
        {
            PointerEventData pointer = (PointerEventData)e;
            if (pointer.button != PointerEventData.InputButton.Left)
            {
                return;
            }

            selectionPresenter.BeginStorageDrag(gi);
            ShowDragGhost(gi);
            UpdateDragGhostPos(pointer.position);
        });
        trigger.triggers.Add(downEntry);
        EventTrigger.Entry dragEntry = new EventTrigger.Entry
        {
            eventID = EventTriggerType.Drag
        };
        dragEntry.callback.AddListener( /* 中文含义：当前基础事件配置。 */e =>
        {
            if (!selectionPresenter.IsDraggingFromStorage(null))
            {
                return;
            }

            PointerEventData pointer = (PointerEventData)e;
            UpdateDragGhostPos(pointer.position);
            bool overGrid = IsPointerOverInventoryGrid(pointer.position);
            var presentation = gridView.threeDimensionalPresentation;
            if (presentation != null && presentation.Interactive)
            {
                presentation.ShowTransferTarget(overGrid, inventoryDropZoneColor);
            }
            else if (inventoryDropZoneHighlight != null)
            {
                inventoryDropZoneHighlight.gameObject.SetActive(overGrid);
                inventoryDropZoneHighlight.color = inventoryDropZoneColor;
            }
        });
        trigger.triggers.Add(dragEntry);
        EventTrigger.Entry upEntry = new EventTrigger.Entry
        {
            eventID = EventTriggerType.PointerUp
        };
        upEntry.callback.AddListener( /* 中文含义：当前基础事件配置。 */e =>
        {
            if (!selectionPresenter.TryFinishStorageDrag(out _))
            {
                return;
            }

            HideDragGhost();
            if (gridView.threeDimensionalPresentation != null)
            {
                gridView.threeDimensionalPresentation.EndDrag();
            }
            PointerEventData pointer = (PointerEventData)e;
            if (inventoryDropZoneHighlight != null)
            {
                inventoryDropZoneHighlight.gameObject.SetActive(false);
            }

            if (IsPointerOverInventoryGrid(pointer.position))
            {
                selectionPresenter.TryTransferToInventory(gi, this, failHintText, failHintDuration);
            }
        });
        trigger.triggers.Add(upEntry);
        EventTrigger.Entry clickEntry = new EventTrigger.Entry
        {
            eventID = EventTriggerType.PointerClick
        };
        clickEntry.callback.AddListener( /* 中文含义：当前基础事件配置。 */e =>
        {
            if (selectionPresenter.ConsumeDragCompletedForClick())
            {
                return;
            }

            PointerEventData pointer = (PointerEventData)e;
            if (pointer.button == PointerEventData.InputButton.Left)
            {
                selectionPresenter.TryTransferToInventory(gi, this, failHintText, failHintDuration);
            }
        });
        trigger.triggers.Add(clickEntry);
    }

    private void ClearDragVisuals()
    {
        HideDragGhost();
        if (dropZoneHighlight != null)
        {
            dropZoneHighlight.gameObject.SetActive(false);
        }

        if (inventoryDropZoneHighlight != null)
        {
            inventoryDropZoneHighlight.gameObject.SetActive(false);
        }
    }

    void ClearDragContext()
    {
        selectionPresenter.ClearDragContext(ClearDragVisuals);
    }

    void CacheReusableStorageEntries()
    {
        if (reusableStorageEntriesCached || storageListContainer == null)
        {
            return;
        }

        reusableStorageEntriesCached = true;
        for (int i = storageListContainer.childCount - 1; i >= 0; i--)
        {
            Transform child = storageListContainer.GetChild(i);
            if (!child.name.StartsWith("Storage_", System.StringComparison.Ordinal))
            {
                continue;
            }

            GameObject entry = child.gameObject;
            if (storageEntries.ContainsValue(entry) || pooledStorageEntries.Contains(entry))
            {
                continue;
            }

            pooledStorageEntries.Add(entry);
            entry.SetActive(false);
        }
    }

    void ReleaseStorageEntry(GameObject entry)
    {
        if (entry == null)
        {
            return;
        }

        EventTrigger trigger = entry.GetComponent<EventTrigger>();
        if (trigger != null)
        {
            trigger.triggers.Clear();
        }

        entry.SetActive(false);
        if (!pooledStorageEntries.Contains(entry))
        {
            pooledStorageEntries.Add(entry);
        }
    }

    // ===== 右侧：背包网格（委托给 gridView）=====
    void RefreshInventoryGridInternal()
    {
        var mgr = InventoryManager.Instance;
        if (mgr == null || gridView == null)
        {
            return;
        }

        GridItem activeDragItem = selectionPresenter.ReadActiveInventoryDragItem();
        Vector2 dragVisualPosition = Vector2.zero;
        bool hadDragVisual = false;
        if (activeDragItem != null)
        {
            RectTransform dragWidget = gridView.GetItemWidget(activeDragItem);
            if (dragWidget != null)
            {
                dragVisualPosition = dragWidget.anchoredPosition;
                hadDragVisual = true;
            }
        }

        gridView.Rebuild(mgr.CaseWidth, mgr.CaseHeight, mgr.GetItems());
        if (activeDragItem == null)
        {
            return;
        }

        RectTransform refreshedDragWidget = gridView.GetItemWidget(activeDragItem);
        if (refreshedDragWidget == null)
        {
            ClearDragContext();
        }
        else if (hadDragVisual && !selectionPresenter.IsDragCompleted)
        {
            // 刷新没有替换拖拽物品时，保留右侧网格拖拽位置和透明度。
            gridView.SetItemWidgetPosition(activeDragItem, dragVisualPosition);
            gridView.SetItemDragAlpha(activeDragItem, true);
        }
    }

    // ===== 拖拽：从背包拖入箱子 =====
    void OnInventoryItemPointerDown(GridItem gi, Vector2 screenPos)
    {
        if (gi == null)
        {
            return;
        }

        HideDragGhost();
        selectionPresenter.BeginInventoryDrag(gi, GetItemAnchoredPos(gi), itemPreview, gridView);
        gridView.SetItemDragAlpha(gi, true);
    }

    void OnInventoryItemDrag(GridItem gi, Vector2 screenPos)
    {
        if (!selectionPresenter.IsDraggingFromInventory())
        {
            return;
        }

        // 移动物品控件
        if (gridView.TryScreenPointToLocal(screenPos, out Vector2 /* 局部坐标点。 */ localPoint))
        {
            gridView.SetItemWidgetPosition(gi, localPoint);
        }

        // 检测是否进入左侧投放区
        bool overDropZone = IsPointerOverStorageList(screenPos);
        if (dropZoneHighlight != null)
        {
            dropZoneHighlight.gameObject.SetActive(overDropZone);
            dropZoneHighlight.color = dropZoneColor;
        }
    }

    void OnInventoryItemPointerUp(GridItem gi, Vector2 screenPos)
    {
        if (!selectionPresenter.TryFinishInventoryDrag())
        {
            return;
        }

        gridView.SetItemDragAlpha(gi, false);
        if (dropZoneHighlight != null)
        {
            dropZoneHighlight.gameObject.SetActive(false);
        }

        bool overDropZone = IsPointerOverStorageList(screenPos);
        if (overDropZone)
        {
            // 执行转移
            if (!selectionPresenter.TryTransferToStorage(gi, this, failHintText, failHintDuration))
            {
                RequestInventoryRefresh();
            }
        // 转移成功后两侧各自通过事件刷新
        }
        else
        {
            // 未在投放区松开，恢复原位
            RequestInventoryRefresh();
        }

        selectionPresenter.CompleteInventoryDropCleanup();
    }

    void OnInventoryItemClicked(GridItem gi, PointerEventData.InputButton button, Vector2 screenPos)
    {
        if (button == PointerEventData.InputButton.Right)
        {
            selectionPresenter.ResetClickSuppressionAfterRightClick();
            // 右键快速存入
            selectionPresenter.TryTransferToStorage(gi, this, failHintText, failHintDuration);
            return;
        }

        selectionPresenter.ConsumeDragCompletedForClick();
    }

    void OnInventoryCellClicked(int x, int y)
    {
    }

    void OnInventoryItemHoverEnter(GridItem gi)
    {
        AudioManager.PlayInterface(AudioEventNames.UICaseHover);
        gridView.ShowHover(gi);
        selectionPresenter.SetFocusedItem(gi, itemPreview);
    }

    void OnInventoryItemHoverExit()
    {
        gridView.HideHover();
    }

    // ===== 辅助 =====
    void EnsureDragGhost()
    {
        if (dragGhost != null)
        {
            dragGhostRt = dragGhost.rectTransform;
            dragGhost.gameObject.SetActive(false);
            dragGhost.raycastTarget = false;
            return;
        }

        var canvas = GetComponentInParent<Canvas>();
        if (canvas == null)
        {
            return;
        }

        var go = new GameObject("DragGhost", typeof(Image));
        go.transform.SetParent(canvas.transform, false);
        dragGhost = go.GetComponent<Image>();
        dragGhost.raycastTarget = false;
        dragGhost.color = new Color(1, 1, 1, 0.7f);
        dragGhost.preserveAspect = true;
        dragGhostRt = dragGhost.rectTransform;
        dragGhostRt.sizeDelta = new Vector2(64, 64);
        go.SetActive(false);
    }

    void ShowDragGhost(GridItem gi)
    {
        if (dragGhost == null)
        {
            EnsureDragGhost();
        }

        if (dragGhost == null)
        {
            return;
        }

        dragGhost.sprite = gi.item.icon;
        // assignmentReceiver15（赋值前保存的目标拖拽时跟随光标的图标（留空则自动创建））：从拖拽幽灵预览读取一次后保存，供后续分支使用。按原表达式顺序保存一次求值结果，后续分支和调用复用此值，避免重新读取接收者或实参。使用位置：StorageBoxUI.ShowDragGhost(GridItem)。
        global::UnityEngine.UI.Image assignmentReceiver15 = dragGhost;
        if (gi.item.icon != null)
        {
            assignmentReceiver15.color = new Color(1, 1, 1, 0.7f);
        }
        else
        {
            assignmentReceiver15.color = new Color(0.6f, 0.5f, 0.2f, 0.7f);
        }

        dragGhost.gameObject.SetActive(true);
    }

    void UpdateDragGhostPos(Vector2 screenPos)
    {
        if (dragGhostRt == null)
        {
            return;
        }

        var parent = dragGhostRt.parent as RectTransform;
        if (parent == null)
        {
            return;
        }

        Vector2 localPos;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screenPos, null, out localPos);
        dragGhostRt.anchoredPosition = localPos;
    }

    void HideDragGhost()
    {
        if (dragGhost != null)
        {
            dragGhost.gameObject.SetActive(false);
        }
    }

    bool IsPointerOverStorageList(Vector2 screenPos)
    {
        RectTransform target = storageDropArea;
        if (target == null && storageListContainer != null)
        {
            target = storageListContainer.parent as RectTransform;
        }

        if (target == null)
        {
            target = storageListContainer;
        }

        if (target == null)
        {
            return false;
        }

        Canvas canvas = target.GetComponentInParent<Canvas>();
        Camera eventCamera;
        if (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay)
        {
            eventCamera = canvas.worldCamera;
        }
        else
        {
            eventCamera = null;
        }

        return RectTransformUtility.RectangleContainsScreenPoint(target, screenPos, eventCamera);
    }

    bool IsPointerOverInventoryGrid(Vector2 screenPos)
    {
        if (gridView == null || gridView.gridArea == null)
        {
            return false;
        }

        var presentation = gridView.threeDimensionalPresentation;
        if (presentation != null)
        {
            if (!presentation.Interactive || !presentation.ScreenRotateMesh(screenPos, out var localPoint))
            {
                return false;
            }

            return Mathf.Abs(localPoint.x) <= gridView.TotalWidth * 0.5f
                && Mathf.Abs(localPoint.y) <= gridView.TotalHeight * 0.5f;
        }

        return RectTransformUtility.RectangleContainsScreenPoint(gridView.gridArea, screenPos);
    }

    Vector2 GetItemAnchoredPos(GridItem gi)
    {
        RectTransform widget;
        if (gridView != null)
        {
            widget = gridView.GetItemWidget(gi);
        }
        else
        {
            widget = null;
        }

        if (widget != null)
        {
            return widget.anchoredPosition;
        }
        else
        {
            return Vector2.zero;
        }
    }

    void ShowFailHint(string message)
    {
        selectionPresenter.ShowFailHint(this, failHintText, failHintDuration, message);
    }

    void RequestStorageRefresh()
    {
        storageRefreshPending = true;
        selectionPresenter.ClearFocus(itemPreview);
    }

    void RequestInventoryRefresh()
    {
        inventoryRefreshPending = true;
    }
}
