using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using System.Collections;

/// <summary>
/// RE4 公文包式背包 UI — 使用 InventoryGridView 共享网格视图
/// </summary>
/// <remarks>背包交互宿主，接收网格、拖放、使用和配方意图，通过已有服务提交；显示与模态占用分别读取规则结果并释放自身许可。</remarks>
public partial class InventoryUI : MonoBehaviour
{
    public static InventoryUI Instance { get; private set; }

    /// <summary>公文包与物品的三维展示组件。</summary>
    [Header("三维公文包")]
    [UnityEngine.Serialization.FormerlySerializedAs("三维展示")]
    [UnityEngine.InspectorName("三维展示")]
    public AttacheCasePresentationController threeDimensionalPresentation;
    public bool Interactive => isVisible && inventoryPanel != null && inventoryPanel.interactable
        && (threeDimensionalPresentation == null || threeDimensionalPresentation.Interactive);

    [Header("相机")]
    public Camera mainCamera;
    public Camera inventoryCamera;
    [Header("分层贴图素材")]
    public Sprite skinShell;
    public Sprite foamGrid;
    public Sprite metalFrame;
    public Sprite cellHighlight;
    public Sprite tabPage;
    /// <summary>显示背包皮革外壳的图像组件。</summary>
    [Header("贴图引用")]
    public Image skinShellImage;
    /// <summary>显示背包泡棉网格的图像组件。</summary>
    public Image foamGridImage;
    /// <summary>显示背包金属边框的图像组件。</summary>
    public Image metalFrameImage;
    /// <summary>显示背包格子高亮的图像组件。</summary>
    public Image cellHighlightImage;
    /// <summary>显示背包分页页签的图像组件。</summary>
    public Image tabPageImage;
    [Header("面板引用")]
    public CanvasGroup inventoryPanel;
    [Header("共享网格视图")]
    [Tooltip("背包网格视图组件")]
    public InventoryGridView gridView;
    [Header("合成分页")]
    public InventoryCraftingPanel craftingPanel;
    [Header("描述面板")]
    public RectTransform descriptionPanel;
    /// <summary>物品说明面板中的物品图标。</summary>
    public Image descIcon;
    /// <summary>物品说明面板中的名称文字。</summary>
    public Text descName;
    /// <summary>物品说明面板中的详细描述文字。</summary>
    public Text descDescription;
    /// <summary>物品说明面板中的数量文字。</summary>
    public Text descCount;
    public Button useButton;
    /// <summary>未选中物品时的提示文字。未选中时的提示文本。</summary>
    [Tooltip("未选中时的提示文本")]
    public Text emptyHintText;
    [Header("提示栏")]
    public Text hintText;
    [Header("右键上下文菜单")]
    public RectTransform contextMenu;
    /// <summary>上下文菜单中的使用按钮。</summary>
    public Button ctxUseButton;
    /// <summary>上下文菜单中的丢弃按钮。</summary>
    public Button ctxDiscardButton;
    /// <summary>上下文菜单中的寄存按钮。</summary>
    public Button ctxStoreButton;
    /// <summary>上下文菜单使用按钮上的文字。</summary>
    public Text ctxUseButtonText;
    [Header("自定义光标")]
    public Sprite cursorSprite;
    public Image cursorImage;
    /// <summary>界面视觉主题配置。可选。赋值后，两个使用按钮会读取主题中的按钮图片状态。</summary>
    [Header("界面主题")]
    [Tooltip("可选。赋值后，两个使用按钮会读取主题中的按钮图片状态")]
    public UIVisualTheme visualTheme;
    /// <summary>使用按钮未悬停时显示的美术素材。</summary>
    [Header("使用按钮样式")]
    [Tooltip("使用按钮未悬停时显示的美术素材")]
    public Sprite actionButtonNormalSprite;
    /// <summary>使用按钮悬停时显示的美术素材。</summary>
    [Tooltip("使用按钮悬停时显示的美术素材")]
    public Sprite actionButtonHoverSprite;
    public Color actionNormalColor = new Color(0.15f, 0.4f, 0.15f, 1f);
    public Color actionHighlightedColor = new Color(0.28f, 0.65f, 0.24f, 1f);
    public Color actionPressedColor = new Color(0.07f, 0.2f, 0.07f, 1f);
    public Color actionDisabledColor = new Color(0.35f, 0.35f, 0.35f, 0.65f);
    [Header("拾取通知")]
    public Text toastText;
    public float toastDuration = 2f;
    /// <summary>界面淡入淡出的持续时间。</summary>
    [Header("动画")]
    public float fadeDuration = 0.25f;
    [Header("选中高亮颜色（传给 gridView）")]
    public Color highlightColor = new Color(0.15f, 1f, 0.35f, 0.85f);
    public float highlightPadding = 2f;
    private bool isVisible;
    public bool IsVisible => isVisible;

    private Coroutine fadeRoutine;
    private Coroutine toastRoutine;
    private bool gridWarningShown;
    // 拖拽状态
    private GridItem draggingItem;
    private Vector2 dragOffset;
    private bool dragCompleted;
    private bool dragMoved;
    // 隐藏期间只记录脏标记，同一帧的多次事件合并一次。
    private bool refreshPending;
    private Vector2 lastMeshRegion;
    /// <summary>物品选中态与菜单命令控制器。</summary>
    private readonly InventoryItemCommandController itemCommandController = new InventoryItemCommandController();
    internal InventoryItemCommandController ItemCommandController => itemCommandController;
    void Start()
    {
        // 背包的全屏底色只负责绘制，关闭背包时同画布的拾取提示仍会保留。
        Transform backdrop = transform.Find("DarkOverlay");
        if (backdrop != null && backdrop.TryGetComponent<Graphic>(out var backdropGraphic))
        {
            backdropGraphic.raycastTarget = false;
        }

        if (!isVisible && inventoryPanel != null)
        {
            inventoryPanel.alpha = 0f;
            inventoryPanel.blocksRaycasts = false;
            inventoryPanel.interactable = false;
        }
        if (gridView == null && (FindRectTransform("GridContainer") == null || FindRectTransform("GridArea") == null))
        {
            return;
        }
        ApplySkinTextures();
        ResolveGridView();
        if (toastText != null)
        {
            toastText.gameObject.SetActive(false);
        }

        if (emptyHintText != null)
        {
            emptyHintText.gameObject.SetActive(true);
        }

        if (contextMenu != null)
        {
            contextMenu.gameObject.SetActive(false);
        }

        ConfigureActionButtons();
        ApplyActionButtonStyle();
        ConfigureCursorImage();
        if (craftingPanel == null)
        {
            craftingPanel = GetComponentInChildren<InventoryCraftingPanel>(true);
        }

        global::InventoryCraftingPanel receiverValue1 = craftingPanel;
        if (!global::System.Object.ReferenceEquals(receiverValue1, null))
        {
            receiverValue1.Initialize(this);
        }

        if (mainCamera == null)
        {
            mainCamera = Camera.main;
        }

        ConfigureGridCallbacks();
        if (InventoryManager.Instance != null)
        {
            InventoryManager.Instance.OnInventoryChanged += RequestRefreshGrid;
        }
    }

    /// <summary>实现基类的 OnDestroy 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    private void OnDestroy()
    {
        ClearToast();
        if (InventoryManager.HasInstance)
        {
            InventoryManager.Instance.OnInventoryChanged -= RequestRefreshGrid;
        }

        if (Instance == this)
        {
            Instance = null;
        }
    }

    void OnDisable()
    {
        ClearToast();
    }

    void ApplySkinTextures()
    {
        if (skinShellImage != null)
        {
            skinShellImage.raycastTarget = false;
            if (skinShell != null)
            {
                skinShellImage.sprite = skinShell;
                skinShellImage.color = Color.white;
            }
        }

        if (foamGridImage != null)
        {
            foamGridImage.raycastTarget = false;
            if (foamGrid != null)
            {
                foamGridImage.sprite = foamGrid;
                foamGridImage.color = Color.white;
            }
        }

        if (metalFrameImage != null)
        {
            metalFrameImage.raycastTarget = false;
            if (metalFrame != null)
            {
                metalFrameImage.sprite = metalFrame;
                metalFrameImage.color = Color.white;
            }
        }

        if (cellHighlightImage != null)
        {
            cellHighlightImage.raycastTarget = false;
            if (cellHighlight != null)
            {
                cellHighlightImage.sprite = cellHighlight;
                cellHighlightImage.color = Color.white;
            }

            global::UnityEngine.UI.Image receiverValue2 = cellHighlightImage;
            if (!global::System.Object.ReferenceEquals(receiverValue2, null))
            {
                receiverValue2.gameObject.SetActive(false);
            }
        }

        if (tabPageImage != null)
        {
            tabPageImage.raycastTarget = false;
            if (tabPage != null)
            {
                tabPageImage.sprite = tabPage;
                tabPageImage.color = Color.white;
            }
        }
    }

    void Update()
    {
        if (!isVisible)
        {
            return;
        }

        UpdateCursor();
        UpdateItemShortcuts();
        UpdateHighlightPulse();
    }

    void LateUpdate()
    {
        if (!isVisible)
        {
            return;
        }

        if (gridView != null && gridView.gridArea != null && gridView.gridArea.rect.size != lastMeshRegion)
        {
            lastMeshRegion = gridView.gridArea.rect.size;
            refreshPending = true;
        }

        if (!refreshPending)
        {
            return;
        }

        refreshPending = false;
        RefreshGridInternal();
    }

    void UpdateHighlightPulse()
    {
    // gridView 内部管理 overlay 显隐，此处仅做脉动
    }

    void UpdateCursor()
    {
        if (cursorImage == null || cursorSprite == null)
        {
            return;
        }

        // 光标图层只负责显示，不能挡住按钮和网格的射线检测。
        cursorImage.raycastTarget = false;
        Vector2 mousePos;
        if (UnityEngine.InputSystem.Mouse.current != null)
        {
            mousePos = UnityEngine.InputSystem.Mouse.current.position.ReadValue();
        }
        else
        {
            mousePos = new Vector2(UnityEngine.Input.mousePosition.x, UnityEngine.Input.mousePosition.y);
        }

        cursorImage.gameObject.SetActive(true);
        var rt = (RectTransform)cursorImage.transform;
        var parentRt = rt.parent as RectTransform;
        Vector2 localPos;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(parentRt, mousePos, null, out localPos);
        rt.anchoredPosition = localPos;
    }

    internal void PrewarmPresentation(Camera gameplayMainCamera, Camera invCamera)
    {
        Instance = this;
        isVisible = false;
        mainCamera = gameplayMainCamera;
        inventoryCamera = invCamera;
        if (inventoryCamera != null)
        {
            inventoryCamera.enabled = false;
        }

        bool panelWasActive = false;
        if (inventoryPanel != null)
        {
            panelWasActive = inventoryPanel.gameObject.activeSelf;
            inventoryPanel.alpha = 0f;
            inventoryPanel.interactable = false;
            inventoryPanel.blocksRaycasts = false;
            inventoryPanel.gameObject.SetActive(true);
        }

        Canvas.ForceUpdateCanvases();
        if (craftingPanel != null)
        {
            craftingPanel.Initialize(this);
        }

        refreshPending = false;
        ClearToast();
        ApplySkinTextures();
        ResolveGridView();
        ConfigureGridCallbacks();
        ConfigureActionButtons();
        ApplyActionButtonStyle();
        ConfigureCursorImage();
        MenuThemeApplier.Apply(transform.root, visualTheme, contextMenu);
        BuildControlHints();
        RefreshGridInternal();

        if (threeDimensionalPresentation != null)
        {
            System.Collections.Generic.IReadOnlyList<GridItem> items = null;
            if (InventoryManager.Instance != null)
            {
                items = InventoryManager.Instance.GetItems();
            }

            threeDimensionalPresentation.Prewarm(items);
        }

        if (inventoryPanel != null)
        {
            inventoryPanel.alpha = 0f;
            inventoryPanel.interactable = false;
            inventoryPanel.blocksRaycasts = false;
            inventoryPanel.gameObject.SetActive(panelWasActive && isVisible);
        }

        if (inventoryCamera != null)
        {
            inventoryCamera.enabled = false;
        }
    }

    public void OnSceneLoaded()
    {
        Instance = this;
        isVisible = true;
        if (craftingPanel != null)
        {
            craftingPanel.Initialize(this);
        }
        refreshPending = false;
        ClearToast();
        ResolveGridView();
        ConfigureGridCallbacks();
        ConfigureActionButtons();
        ApplyActionButtonStyle();
        ConfigureCursorImage();
        global::InventoryCraftingPanel receiverValue3 = craftingPanel;
        if (!global::System.Object.ReferenceEquals(receiverValue3, null))
        {
            receiverValue3.ShowItemsPage();
        }

        global::InventoryCraftingPanel receiverValue4 = craftingPanel;
        if (!global::System.Object.ReferenceEquals(receiverValue4, null))
        {
            receiverValue4.Refresh();
        }

        global::UICursorManager receiverValue5 = UICursorManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue5, null))
        {
            receiverValue5.ShowCustomCursor();
        }

        if (inventoryCamera != null)
        {
            inventoryCamera.enabled = true;
        }

        if (inventoryPanel != null)
        {
            inventoryPanel.alpha = 0f;
            inventoryPanel.interactable = false;
            inventoryPanel.blocksRaycasts = false;
            inventoryPanel.gameObject.SetActive(true);
        }

        // 物品操作菜单自行设置各行的底色、选中和禁用状态。
        MenuThemeApplier.Apply(transform.root, visualTheme, contextMenu);
        BuildControlHints();
        global::AttacheCasePresentationController receiverValue6 = threeDimensionalPresentation;
        if (!global::System.Object.ReferenceEquals(receiverValue6, null))
        {
            receiverValue6.Show();
        }

        // 首次打开需要立即同步当前数据，后续事件统一在本帧末合并刷新。
        RefreshGridInternal();
        if (fadeRoutine != null)
        {
            StopCoroutine(fadeRoutine);
        }

        fadeRoutine = StartCoroutine(FadeIn());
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
            gridView.gridContainer = FindRectTransform("GridContainer");
        }

        if (gridView.gridArea == null)
        {
            gridView.gridArea = FindRectTransform("GridArea");
        }

        if ((gridView.gridContainer == null || gridView.gridArea == null) && !gridWarningShown)
        {
            gridWarningShown = true;
            Debug.LogError("[背包界面] 无法恢复网格区域引用，请检查 GridContainer 和 GridArea。", this);
        }
    }

    void ConfigureGridCallbacks()
    {
        if (gridView == null)
        {
            return;
        }

        gridView.sourceType = InventoryGridView.GridSource.Inventory;
        gridView.onItemPointerDown = OnItemPointerDown;
        gridView.onItemDrag = OnItemDrag;
        gridView.onItemPointerUp = OnItemPointerUp;
        gridView.onItemClicked = OnItemClicked;
        gridView.onCellClicked = OnCellClicked;
        gridView.onItemHoverEnter = OnItemHoverEnter;
        gridView.onItemHoverExit = OnItemHoverExit;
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

    public void PlayExitAnimation(System.Action onComplete)
    {
        isVisible = false;
        if (fadeRoutine != null)
        {
            StopCoroutine(fadeRoutine);
            fadeRoutine = null;
        }

        if (inventoryPanel != null)
        {
            inventoryPanel.interactable = false;
            inventoryPanel.blocksRaycasts = false;
        }

        ClearDragState();
        itemCommandController.ClearHover();
        global::AttacheCasePresentationController receiverValue7 = threeDimensionalPresentation;
        if (!global::System.Object.ReferenceEquals(receiverValue7, null))
        {
            receiverValue7.EndDrag();
        }

        RefreshGridInternal();
        ClearToast();
        itemCommandController.ClearSelection();
        HideContextMenu();
        global::InventoryGridView receiverValue8 = gridView;
        if (!global::System.Object.ReferenceEquals(receiverValue8, null))
        {
            receiverValue8.HideSelected();
        }

        global::InventoryGridView receiverValue9 = gridView;
        if (!global::System.Object.ReferenceEquals(receiverValue9, null))
        {
            receiverValue9.HideHover();
        }

        global::UICursorManager receiverValue10 = UICursorManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue10, null))
        {
            receiverValue10.HideCustomCursor();
        }

        StartCoroutine(FadeOutAndCallback(onComplete));
    }

    IEnumerator FadeOutAndCallback(System.Action onComplete)
    {
        if (threeDimensionalPresentation != null)
        {
            yield return threeDimensionalPresentation.CloseLid();
        }

        yield return StartCoroutine(FadeOut());
        global::System.Action receiverValue11 = onComplete;
        if (!global::System.Object.ReferenceEquals(receiverValue11, null))
        {
            receiverValue11.Invoke();
        }

        // 完成回调必须先于对象停用，否则承载该协程的对象会让回调永远无法执行。
        if (inventoryPanel != null)
        {
            inventoryPanel.gameObject.SetActive(false);
        }
    }

    IEnumerator FadeIn()
    {
        if (inventoryPanel == null)
        {
            yield break;
        }

        float elapsed = 0f;
        while (elapsed < fadeDuration)
        {
            float t = elapsed / fadeDuration;
            float eased = 1f - (1f - t) * (1f - t) * (1f - t);
            inventoryPanel.alpha = eased;
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }

        inventoryPanel.alpha = 1f;
        while (threeDimensionalPresentation != null && !threeDimensionalPresentation.Interactive)
        {
            yield return null;
        }

        inventoryPanel.interactable = isVisible;
        inventoryPanel.blocksRaycasts = isVisible;
    }

    IEnumerator FadeOut()
    {
        if (inventoryPanel == null)
        {
            yield break;
        }

        float elapsed = 0f;
        float startAlpha = inventoryPanel.alpha;
        while (elapsed < fadeDuration)
        {
            float t = elapsed / fadeDuration;
            float eased = 1f - t * t * t;
            inventoryPanel.alpha = startAlpha * eased;
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }

        inventoryPanel.alpha = 0f;
        inventoryPanel.interactable = false;
        inventoryPanel.blocksRaycasts = false;
    }

    // ========================== 网格刷新 ==========================
    public void RefreshGrid()
    {
        refreshPending = true;
    }

    void RefreshGridInternal()
    {
        var mgr = InventoryManager.Instance;
        if (mgr == null || gridView == null)
        {
            return;
        }

        GridItem activeDragItem = draggingItem;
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
        global::InventoryCraftingPanel receiverValue12 = craftingPanel;
        if (!global::System.Object.ReferenceEquals(receiverValue12, null))
        {
            receiverValue12.Refresh();
        }

        if (activeDragItem != null)
        {
            RectTransform refreshedDragWidget = gridView.GetItemWidget(activeDragItem);
            if (refreshedDragWidget == null)
            {
                ClearDragState();
            }
            else if (hadDragVisual && !dragCompleted)
            {
                // 刷新没有替换拖拽物品时，保留拖拽中的位置和透明度。
                gridView.SetItemWidgetPosition(activeDragItem, dragVisualPosition);
                gridView.SetItemDragAlpha(activeDragItem, true);
            }
        }

        itemCommandController.SyncSelectionAfterRefresh(
            mgr,
            currentItem =>
            {
                ShowDescription(currentItem);
                gridView.ShowSelected(currentItem);
            },
            () =>
            {
                ShowEmptyDescription();
                gridView.HideSelected();
            });
    }

    // ========================== 拖拽 ==========================
    void OnItemPointerDown(GridItem gi, Vector2 screenPos)
    {
        if (!keyboardItemMove)
        {
            BeginItemMove(gi, screenPos);
        }
    }

    void BeginItemMove(GridItem gi, Vector2 screenPos)
    {
        if (gi == null || !Interactive)
        {
            return;
        }

        global::AttacheCasePresentationController receiverValue13 = threeDimensionalPresentation;
        if (!global::System.Object.ReferenceEquals(receiverValue13, null))
        {
            receiverValue13.BeginDrag(gi);
        }

        if (itemCommandController.SelectedItem != gi)
        {
            AudioManager.PlayInterface(AudioEventNames.UICaseConfirm);
        }

        itemCommandController.SelectItem(gi);
        ShowDescription(gi);
        HideContextMenu();
        gridView.ShowSelected(gi);
        draggingItem = gi;
        dragCompleted = false;
        dragMoved = false;
        // 记录拖拽偏移
        if (gridView.TryScreenPointToLocal(screenPos, out Vector2 /* 指针局部。 */ pointerLocal))
        {
            Vector2 itemPos;
            gridView.GetItemRect(gi, gridView.CurrentCell, out itemPos, out _);
            dragOffset = pointerLocal - itemPos;
        }

        gridView.SetItemDragAlpha(gi, true);
    }

    void OnItemDrag(GridItem gi, Vector2 screenPos)
    {
        if (!keyboardItemMove)
        {
            PreviewItemMove(gi, screenPos);
        }
    }

    void PreviewItemMove(GridItem gi, Vector2 screenPos)
    {
        if (draggingItem != gi || dragCompleted)
        {
            return;
        }

        // 跟随光标移动物品控件
        if (gridView.TryScreenPointToLocal(screenPos, out Vector2 /* 局部坐标点。 */ localPoint))
        {
            dragMoved = true;
            gridView.SetItemWidgetPosition(gi, localPoint - dragOffset);
            global::AttacheCasePresentationController receiverValue14 = threeDimensionalPresentation;
            if (!global::System.Object.ReferenceEquals(receiverValue14, null))
            {
                receiverValue14.PreviewLandPoint(gi, screenPos, dragOffset);
            }
        }
    }

    void OnItemPointerUp(GridItem gi, Vector2 screenPos)
    {
        if (!keyboardItemMove)
        {
            CommitItemMove(gi, screenPos);
        }
    }

    void CommitItemMove(GridItem gi, Vector2 screenPos)
    {
        if (draggingItem != gi || dragCompleted)
        {
            return;
        }

        dragCompleted = true;
        global::AttacheCasePresentationController receiverValue15 = threeDimensionalPresentation;
        if (!global::System.Object.ReferenceEquals(receiverValue15, null))
        {
            receiverValue15.EndDrag();
        }

        gridView.SetItemDragAlpha(gi, false);
        if (!dragMoved && !keyboardItemMove)
        {
            draggingItem = null;
            dragCompleted = false;
            return;
        }

        // 计算落点格子
        if (gridView.TryGetDropGrid(gi, screenPos, dragOffset, out int /* 目标横向。 */ targetX, out int /* 目标纵向。 */ targetY))
        {
            var mgr = InventoryManager.Instance;
            if (mgr != null)
            {
                GridItem targetItem = mgr.GetItemAt(targetX, targetY);
                if (targetItem != null && mgr.TryCombine(gi, targetItem, out ItemData /* 当前物品数据配置。 */ result))
                {
                    draggingItem = null;
                    dragMoved = false;
                    itemCommandController.ClearSelection();
                    ShowPickupToast("合成完成：" + result.displayName);
                    RefreshGrid();
                    return;
                }

                int originalX = gi.gridX;
                int originalY = gi.gridY;
                if (!mgr.MoveItemNear(gi, targetX, targetY, 1))
                {
                    if (dragMoved)
                    {
                        AudioManager.PlayInterface(AudioEventNames.UICaseError);
                    }

                    RefreshGrid();
                }
                else if (gi.gridX != originalX || gi.gridY != originalY)
                {
                    AudioManager.PlayInterface(AudioEventNames.UICaseManipulate);
                }
            }
        }
        else
        {
            if (dragMoved)
            {
                AudioManager.PlayInterface(AudioEventNames.UICaseError);
            }

            RefreshGrid();
        }

        draggingItem = null;
        dragMoved = false;
    }

    // ========================== 点击/悬停 ==========================
    void OnItemClicked(GridItem gi, PointerEventData.InputButton button, Vector2 screenPos)
    {
        if (!Interactive || keyboardItemMove)
        {
            return;
        }

        if (dragCompleted)
        {
            dragCompleted = false;
            if (button == PointerEventData.InputButton.Left)
            {
                return;
            }
        }

        itemCommandController.SelectItem(gi);
        ShowDescription(gi);
        gridView.ShowSelected(gi);
        bool hasDetailsPanel = descriptionPanel != null && descriptionPanel.gameObject.activeSelf;
        bool openItemCommands = button == PointerEventData.InputButton.Right
            || (button == PointerEventData.InputButton.Left && !hasDetailsPanel);
        if (openItemCommands)
        {
            ShowContextMenu(gi, screenPos);
        }
        else
        {
            HideContextMenu();
        }
    }

    void OnCellClicked(int x, int y)
    {
        if (keyboardItemMove)
        {
            return;
        }

        global::InventoryManager receiverValue16 = InventoryManager.Instance;
        global::GridItem gi;
        if (!global::System.Object.ReferenceEquals(receiverValue16, null))
        {
            gi = receiverValue16.GetItemAt(x, y);
        }
        else
        {
            gi = default;
        }

        if (gi == null)
        {
            itemCommandController.ClearSelection();
            ShowEmptyDescription();
            gridView.HideSelected();
        }

        if (contextMenu != null && contextMenu.gameObject.activeSelf)
        {
            AudioManager.PlayInterface(AudioEventNames.UICaseCancel);
        }

        HideContextMenu();
    }

    void OnItemHoverEnter(GridItem gi)
    {
        if (Interactive && gi != null && itemCommandController.HoveredItem != gi && draggingItem == null)
        {
            AudioManager.PlayInterface(AudioEventNames.UICaseHover);
        }

        itemCommandController.SetHoveredItem(gi);
        gridView.ShowHover(gi);
    }

    void OnItemHoverExit()
    {
        itemCommandController.ClearHover();
        gridView.HideHover();
    }

    /// <summary>旋转当前选中的物品</summary>
    public void RotateSelectedItem()
    {
        GridItem currentSelected = itemCommandController.SelectedItem;
        if (currentSelected == null || !Interactive)
        {
            return;
        }

        InventoryManager inventory = InventoryManager.Instance;
        if (inventory != null && inventory.RotateItem(currentSelected))
        {
            AudioManager.PlayInterface(AudioEventNames.UICaseManipulate);
        }
        else
        {
            AudioManager.PlayInterface(AudioEventNames.UICaseError);
        }
    }

    // ========================== 描述面板 ==========================
    void ShowDescription(GridItem gi)
    {
        if (descriptionPanel != null && !descriptionPanel.gameObject.activeSelf)
        {
            return;
        }

        if (emptyHintText != null)
        {
            emptyHintText.gameObject.SetActive(false);
        }

        if (descIcon != null)
        {
            descIcon.sprite = gi.item.icon;
            // 赋值前保存的目标物品说明面板中的物品图标。
            global::UnityEngine.UI.Image assignmentReceiver20 = descIcon;
            if (gi.item.icon != null)
            {
                assignmentReceiver20.color = Color.white;
            }
            else
            {
                assignmentReceiver20.color = new Color(0.6f, 0.5f, 0.2f, 0.8f);
            }
        }

        if (descName != null)
        {
            descName.text = gi.item.displayName;
        }

        if (descDescription != null)
        {
            global::InventoryManager receiverValue22 = InventoryManager.Instance;
            string craftingHint;
            if (!global::System.Object.ReferenceEquals(receiverValue22, null))
            {
                craftingHint = receiverValue22.GetCraftingHint(gi.item);
            }
            else
            {
                craftingHint = default;
            }

            // 赋值前保存的目标物品说明面板中的详细描述文字。
            global::UnityEngine.UI.Text assignmentReceiver24 = descDescription;
            if (string.IsNullOrEmpty(craftingHint))
            {
                assignmentReceiver24.text = gi.item.description;
            }
            else
            {
                assignmentReceiver24.text = gi.item.description + "\n\n" + craftingHint;
            }
        }

        if (descCount != null)
        {
            descCount.text = $"x{gi.count}";
        }

        if (useButton != null)
        {
            bool canUse = InventoryManager.Instance != null && InventoryManager.Instance.CanUseItem(gi.item) && !(gi.item.itemType == ItemType.Weapon && gi.item.weaponType == WeaponType.Knife);
            useButton.gameObject.SetActive(canUse);
            SetButtonText(useButton, ResolveUseText(gi.item));
        }
    }

    void ShowEmptyDescription()
    {
        if (descriptionPanel != null && !descriptionPanel.gameObject.activeSelf)
        {
            return;
        }

        if (emptyHintText != null)
        {
            emptyHintText.gameObject.SetActive(true);
        }

        if (descIcon != null)
        {
            descIcon.color = new Color(1, 1, 1, 0);
        }

        if (descName != null)
        {
            descName.text = "";
        }

        if (descDescription != null)
        {
            descDescription.text = "";
        }

        if (descCount != null)
        {
            descCount.text = "";
        }

        if (useButton != null)
        {
            useButton.gameObject.SetActive(false);
        }
    }

    // ========================== 右键上下文菜单 ==========================
    void ShowContextMenu(GridItem gi, Vector2 screenPos)
    {
        if (contextMenu == null)
        {
            return;
        }

        if (itemCommandController.ContextMenuItem != gi || !contextMenu.gameObject.activeSelf)
        {
            AudioManager.PlayInterface(AudioEventNames.UICaseConfirm);
        }

        if (gi == null || gi.item == null)
        {
            return;
        }

        itemCommandController.SetContextMenuItem(gi);
        contextMenu.gameObject.SetActive(true);
        PresentItemCommands(gi, screenPos);
    }

    internal void SetCraftingBackdrop(bool visible)
    {
        if (visible)
        {
            HideContextMenu();
        }
        craftingBackdropVisible = visible;
        if (controlHints != null)
        {
            controlHints.gameObject.SetActive(!visible);
        }
        if (threeDimensionalPresentation != null)
        {
            threeDimensionalPresentation.SetCraftingBackdrop(visible);
        }
    }

    void HideContextMenu()
    {
        if (contextMenu != null)
        {
            contextMenu.gameObject.SetActive(false);
        }

        itemCommandController.ClearContextMenuItem();
    }

    void ConfigureActionButtons()
    {
        if (useButton != null)
        {
            useButton.onClick.RemoveListener(HandleUseButtonClicked);
            useButton.onClick.AddListener(HandleUseButtonClicked);
        }

        if (ctxUseButton != null)
        {
            ctxUseButton.onClick.RemoveListener(HandleContextUseButtonClicked);
            ctxUseButton.onClick.AddListener(HandleContextUseButtonClicked);
        }

        if (ctxDiscardButton != null)
        {
            ctxDiscardButton.onClick.RemoveListener(HandleContextDiscardButtonClicked);
            ctxDiscardButton.onClick.AddListener(HandleContextDiscardButtonClicked);
        }

        if (ctxStoreButton != null)
        {
            ctxStoreButton.onClick.RemoveListener(HandleContextStoreButtonClicked);
            ctxStoreButton.onClick.AddListener(HandleContextStoreButtonClicked);
        }
    }

    void HandleUseButtonClicked()
    {
        UseItem(itemCommandController.SelectedItem);
    }

    void HandleContextUseButtonClicked()
    {
        UseItem(itemCommandController.ContextMenuItem);
        HideContextMenu();
    }

    void HandleContextDiscardButtonClicked()
    {
        itemCommandController.ExecuteContextDiscard(Interactive, HideContextMenu, () =>
        {
            ShowEmptyDescription();
            if (gridView != null)
            {
                gridView.HideSelected();
            }
        });
    }

    void HandleContextStoreButtonClicked()
    {
        itemCommandController.ExecuteContextStore(Interactive, HideContextMenu, () =>
        {
            ShowEmptyDescription();
            if (gridView != null)
            {
                gridView.HideSelected();
            }
        });
    }

    void UseItem(GridItem item)
    {
        if (!Interactive || item == null || InventoryManager.Instance == null)
        {
            return;
        }

        if (item.item != null && item.item.itemType == ItemType.Weapon)
        {
            RegisterWeaponToWheel(item);
            return;
        }

        InventoryManager.Instance.UseItemAt(item.gridX, item.gridY);
    }

    void RegisterWeaponToWheel(GridItem item)
    {
        WeaponWheelUI wheel = null;
        if (LeonController.Instance != null)
        {
            wheel = LeonController.Instance.GetComponent<WeaponWheelUI>();
        }

        if (wheel == null)
        {
            wheel = Object.FindObjectOfType<WeaponWheelUI>(true);
        }

        bool registered = wheel != null && wheel.RegisterWeaponFromInventory(item.item);
        if (registered)
        {
            AudioManager.PlayInterface(AudioEventNames.UICaseConfirm);
            ShowPickupToast(item.item.displayName + " 已登记到快捷栏");
        }
        else
        {
            AudioManager.PlayInterface(AudioEventNames.UICaseError);
            ShowPickupToast("该武器暂不能登记到快捷栏");
        }
    }

    string ResolveUseText(ItemData item)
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

    void SetButtonText(Button button, string text)
    {
        if (button == null)
        {
            return;
        }

        Text label = button.GetComponentInChildren<Text>(true);
        if (label != null)
        {
            label.text = text;
        }
    }

    void ConfigureCursorImage()
    {
        if (cursorImage == null)
        {
            return;
        }

        cursorImage.raycastTarget = false;
    }

    void ApplyActionButtonStyle()
    {
        ApplyActionButtonStyle(useButton);
        ApplyActionButtonStyle(ctxUseButton);
    }

    void ApplyActionButtonStyle(Button button)
    {
        if (button == null)
        {
            return;
        }

        Image image = button.targetGraphic as Image;
        if (image == null)
        {
            image = button.GetComponent<Image>();
        }

        if (image != null)
        {
            image.raycastTarget = true;
            if (visualTheme != null && visualTheme.buttonNormal != null)
            {
                image.sprite = visualTheme.buttonNormal;
                image.color = Color.white;
                SpriteState spriteState = button.spriteState;
                if (actionButtonHoverSprite != null)
                {
                    spriteState.highlightedSprite = actionButtonHoverSprite;
                }
                else
                {
                    spriteState.highlightedSprite = visualTheme.buttonHighlighted;
                }

                if (actionButtonHoverSprite != null)
                {
                    spriteState.pressedSprite = actionButtonHoverSprite;
                }
                else
                {
                    spriteState.pressedSprite = visualTheme.buttonPressed;
                }

                if (actionButtonHoverSprite != null)
                {
                    spriteState.selectedSprite = actionButtonHoverSprite;
                }
                else
                {
                    spriteState.selectedSprite = visualTheme.buttonHighlighted;
                }

                spriteState.disabledSprite = visualTheme.buttonDisabled;
                button.spriteState = spriteState;
                button.transition = Selectable.Transition.SpriteSwap;
            }
            else if (actionButtonNormalSprite != null || actionButtonHoverSprite != null)
            {
                image.sprite = actionButtonNormalSprite;
                image.color = Color.white;
                SpriteState spriteState = button.spriteState;
                spriteState.highlightedSprite = actionButtonHoverSprite;
                spriteState.pressedSprite = actionButtonHoverSprite;
                spriteState.selectedSprite = actionButtonHoverSprite;
                button.spriteState = spriteState;
                button.transition = Selectable.Transition.SpriteSwap;
            }
            else
            {
                image.sprite = null;
                ColorBlock colors = button.colors;
                colors.normalColor = actionNormalColor;
                colors.highlightedColor = actionHighlightedColor;
                colors.pressedColor = actionPressedColor;
                colors.selectedColor = actionHighlightedColor;
                colors.disabledColor = actionDisabledColor;
                colors.colorMultiplier = 1f;
                button.colors = colors;
                button.transition = Selectable.Transition.ColorTint;
                image.color = actionNormalColor;
            }
        }

        Text label = button.GetComponentInChildren<Text>(true);
        if (label != null)
        {
            label.color = Color.white;
        }
    }

    // ========================== 拾取通知 ==========================
    /// <summary>
    /// 统一清理临时提示：停止协程、清空文本、重置透明度、隐藏对象、清空引用。
    /// 可重复调用，不会报错。
    /// </summary>
    private void ClearToast()
    {
        if (toastRoutine != null)
        {
            StopCoroutine(toastRoutine);
            toastRoutine = null;
        }

        if (toastText != null)
        {
            toastText.text = string.Empty;
            toastText.color = Color.white;
            toastText.gameObject.SetActive(false);
        }
    }

    public void ShowPickupToast(string text)
    {
        if (toastText == null)
        {
            return;
        }

        ClearToast();
        toastRoutine = StartCoroutine(ToastRoutine(text));
    }

    IEnumerator ToastRoutine(string text)
    {
        toastText.gameObject.SetActive(true);
        toastText.text = text;
        float elapsed = 0f;
        while (elapsed < toastDuration)
        {
            float t = elapsed / toastDuration;
            float alpha;
            if (t < 0.1f)
            {
                alpha = t / 0.1f;
            }
            else
            {
                // 分支选出的1f。
                float selectedValue32;
                if (t > 0.7f)
                {
                    selectedValue32 = (1f - t) / 0.3f;
                }
                else
                {
                    selectedValue32 = 1f;
                }

                alpha = (selectedValue32);
            }

            toastText.color = new Color(1, 1, 1, alpha);
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }

        toastRoutine = null;
        ClearToast();
    }

    void RequestRefreshGrid()
    {
        refreshPending = true;
    }

    void ClearDragState()
    {
        keyboardItemMove = false;
        draggingItem = null;
        dragOffset = Vector2.zero;
        dragCompleted = false;
        dragMoved = false;
        itemCommandController.ClearSelection();
        ShowEmptyDescription();
        global::InventoryGridView receiverValue34 = gridView;
        if (!global::System.Object.ReferenceEquals(receiverValue34, null))
        {
            receiverValue34.HideSelected();
        }
    }
}
