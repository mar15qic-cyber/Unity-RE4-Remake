using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using System;
using System.Collections.Generic;

/// <summary>
/// 可复用的背包网格视图组件。
/// InventoryUI 和 StorageBoxUI 共同使用，统一格子创建、物品控件创建、坐标换算、高亮管理。
/// </summary>
public class InventoryGridView : MonoBehaviour
{
    /// <summary>公文包与物品的三维展示组件。</summary>
    [Header("可选三维表现")]
    [UnityEngine.Serialization.FormerlySerializedAs("三维展示")]
    [UnityEngine.InspectorName("三维展示")]
    public AttacheCasePresentationController threeDimensionalPresentation;
    public UIVisualTheme visualTheme;
    /// <summary>网格内容容器（格子+物品的父节点）。</summary>
    [Header("网格区域")]
    [Tooltip("网格内容容器（格子+物品的父节点）")]
    public RectTransform gridContainer;
    /// <summary>网格区域。网格可用区域的 RectTransform，格子尺寸根据此区域计算。</summary>
    [Tooltip("网格可用区域的 RectTransform，格子尺寸根据此区域计算")]
    public RectTransform gridArea;
    /// <summary>格子底图 Sprite（留空则使用纯色方块）。</summary>
    [Header("格子外观")]
    [Tooltip("格子底图 Sprite（留空则使用纯色方块）")]
    public Sprite cellBackgroundSprite;
    [Tooltip("格子间距（像素）")]
    public float cellSpacing = 1f;
    /// <summary>格子底色（无 Sprite 时使用）。</summary>
    [Tooltip("格子底色（无 Sprite 时使用）")]
    public Color cellFallbackColor = new Color(0.15f, 0.15f, 0.15f, 0.5f);
    [Header("选中高亮")]
    [Tooltip("选中高亮颜色")]
    public Color selectedColor = new Color(0.15f, 1f, 0.35f, 0.85f);
    [Tooltip("选中高亮边框外扩像素")]
    public float selectedPadding = 2f;
    [Header("悬停高亮")]
    [Tooltip("悬停高亮颜色")]
    public Color hoverColor = new Color(1f, 0.85f, 0.3f, 0.6f);
    [Tooltip("悬停高亮边框外扩像素")]
    public float hoverPadding = 1f;
    [Header("拖拽高亮")]
    [Tooltip("拖拽中物品的透明度")]
    public float dragAlpha = 0.5f;
    /// <summary>拖拽来源标识</summary>
    public enum GridSource
    {
        Inventory,
        Storage
    }

    /// <summary>当前网格代表的数据源类型</summary>
    public GridSource sourceType = GridSource.Inventory;
    /// <summary>当前单元格像素尺寸</summary>
    public float CurrentCell { get; private set; }
    /// <summary>网格总宽（像素）</summary>
    public float TotalWidth { get; private set; }
    /// <summary>网格总高（像素）</summary>
    public float TotalHeight { get; private set; }

    // 高亮覆盖层
    private Image selectedOverlay;
    private Image hoverOverlay;
    public Image SelectedOverride => selectedOverlay;
    public Image HoverOverride => hoverOverlay;

    private Sprite glowSprite;
    private readonly Dictionary<GridItem, RectTransform> itemWidgets = new Dictionary<GridItem, RectTransform>();
    private readonly List<RectTransform> reusableCells = new List<RectTransform>();
    private readonly List<RectTransform> pooledItemWidgets = new List<RectTransform>();
    private readonly Dictionary<RectTransform, GridItem> widgetBindings = new Dictionary<RectTransform, GridItem>();
    private readonly Dictionary<GridItem, RectTransform> previousWidgets = new Dictionary<GridItem, RectTransform>();
    private readonly List<GridItem> desiredItems = new List<GridItem>();
    private readonly HashSet<GridItem> desiredSet = new HashSet<GridItem>();
    private readonly List<KeyValuePair<GridItem, RectTransform>> previousEntries = new List<KeyValuePair<GridItem, RectTransform>>();
    private bool rebuilding, rebuildPending;
    private int pendingWidth, pendingHeight;
    private IReadOnlyList<GridItem> pendingItems;
    private void LateUpdate()
    {
        if (!rebuildPending || rebuilding)
        {
            return;
        }

        rebuildPending = false;
        IReadOnlyList<GridItem> nextItems = pendingItems;
        pendingItems = null;
        Rebuild(pendingWidth, pendingHeight, nextItems);
    }

    public void Rebuild(int caseWidth, int caseHeight, IReadOnlyList<GridItem> items)
    {
        if (rebuilding)
        {
            pendingWidth = caseWidth;
            pendingHeight = caseHeight;
            pendingItems = items;
            rebuildPending = true;
            return;
        }

        rebuildPending = false;
        pendingItems = null;
        rebuilding = true;
        try
        {
            RebuildInternal(caseWidth, caseHeight, items);
        }
        finally
        {
            previousWidgets.Clear();
            desiredItems.Clear();
            desiredSet.Clear();
            previousEntries.Clear();
            rebuilding = false;
        }
    }

    // 回调
    /// <summary>物品指针向下时的通知回调。</summary>
    public Action<GridItem, Vector2> onItemPointerDown;
    public Action<GridItem, Vector2> onItemDrag;
    /// <summary>物品指针向上时的通知回调。</summary>
    public Action<GridItem, Vector2> onItemPointerUp;
    /// <summary>物品已点击时的通知回调。</summary>
    public Action<GridItem, PointerEventData.InputButton, Vector2> onItemClicked;
    /// <summary>单元格已点击时的通知回调。</summary>
    public Action<int, int> onCellClicked;
    /// <summary>物品悬停进入时的通知回调。</summary>
    public Action<GridItem> onItemHoverEnter;
    /// <summary>物品悬停退出时的通知回调。</summary>
    public Action onItemHoverExit;
    /// <summary>
    /// 重建整个网格（格子+物品），尺寸根据 gridArea 计算。
    /// </summary>
    private void RebuildInternal(int caseWidth, int caseHeight, IReadOnlyList<GridItem> items)
    {
        if (gridContainer == null)
        {
            return;
        }

        CacheReusableChildren();
        HideSelected();
        HideHover();
        previousWidgets.Clear();
        foreach (var entry in itemWidgets)
        {
            previousWidgets.Add(entry.Key, entry.Value);
        }

        itemWidgets.Clear();
        desiredItems.Clear();
        desiredSet.Clear();
        if (items != null)
        {
            foreach (var gi in items)
            {
                if (gi == null || gi.item == null || !desiredSet.Add(gi))
                {
                    continue;
                }

                desiredItems.Add(gi);
            }
        }

        // 先回收本轮不再需要的物品，确保同容量替换优先使用已有池对象。
        previousEntries.Clear();
        foreach (var entry in previousWidgets)
        {
            previousEntries.Add(entry);
        }

        foreach (var previous in previousEntries)
        {
            if (desiredSet.Contains(previous.Key))
            {
                continue;
            }

            ReleaseItemWidget(previous.Value);
            previousWidgets.Remove(previous.Key);
        }

        if (caseWidth <= 0 || caseHeight <= 0)
        {
            foreach (var cellRt in reusableCells)
            {
                if (cellRt != null)
                {
                    cellRt.gameObject.SetActive(false);
                }
            }

            foreach (var oldWidget in previousWidgets.Values)
            {
                ReleaseItemWidget(oldWidget);
            }

            gridContainer.sizeDelta = Vector2.zero;
            CurrentCell = 0f;
            TotalWidth = 0f;
            TotalHeight = 0f;
            return;
        }

        // 根据网格区域实际尺寸计算单元格大小
        Rect areaRect;
        if (gridArea != null)
        {
            areaRect = gridArea.rect;
        }
        else
        {
            areaRect = new Rect(0, 0, Screen.width, Screen.height);
        }

        float availW = areaRect.width;
        float availH = areaRect.height;
        float fitW = (availW - (caseWidth - 1) * cellSpacing) / caseWidth;
        float fitH = (availH - (caseHeight - 1) * cellSpacing) / caseHeight;
        float cell = Mathf.Min(fitW, fitH);
        CurrentCell = cell;
        float totalW = caseWidth * (cell + cellSpacing) - cellSpacing;
        float totalH = caseHeight * (cell + cellSpacing) - cellSpacing;
        TotalWidth = totalW;
        TotalHeight = totalH;
        // 居中放置网格
        gridContainer.anchorMin = new Vector2(0.5f, 0.5f);
        gridContainer.anchorMax = new Vector2(0.5f, 0.5f);
        gridContainer.pivot = new Vector2(0.5f, 0.5f);
        gridContainer.anchoredPosition = Vector2.zero;
        gridContainer.sizeDelta = new Vector2(totalW, totalH);
        int requiredCellCount = caseWidth * caseHeight;
        while (reusableCells.Count < requiredCellCount)
        {
            reusableCells.Add(CreateEmptyCell());
        }

        for (int i = 0; i < reusableCells.Count; i++)
        {
            RectTransform cellRt = reusableCells[i];
            bool active = i < requiredCellCount;
            if (cellRt == null)
            {
                continue;
            }

            cellRt.gameObject.SetActive(active);
            if (!active)
            {
                continue;
            }

            int x = i % caseWidth;
            int y = i / caseWidth;
            string expectedName = $"Cell_{x}_{y}";
            Image cellImage = cellRt.GetComponent<Image>();
            bool expectedColor;
            if (cellBackgroundSprite != null)
            {
                expectedColor = cellImage != null && cellImage.sprite == cellBackgroundSprite && cellImage.color == Color.white;
            }
            else
            {
                expectedColor = cellImage != null && cellImage.sprite == null && cellImage.color == cellFallbackColor;
            }

            bool configured = cellRt.name == expectedName && Mathf.Approximately(cellRt.sizeDelta.x, cell) && Mathf.Approximately(cellRt.sizeDelta.y, cell) && Vector2.Distance(cellRt.anchoredPosition, GridToLocal(x, y, cell)) < 0.001f && expectedColor && cellImage != null && cellImage.raycastTarget && cellRt.GetComponent<EventTrigger>() != null && cellRt.GetComponent<EventTrigger>().triggers.Count == 1;
            if (!configured)
            {
                ConfigureCell(cellRt, x, y, cell);
            }

            // 底格固定在前面，避免扩容时覆盖物品控件。
            cellRt.SetSiblingIndex(i);
        }

        foreach (var gi in desiredItems)
        {
            RectTransform widget;
            bool sameBinding = false;
            if (previousWidgets.TryGetValue(gi, out widget))
            {
                previousWidgets.Remove(gi);
                sameBinding = widgetBindings.TryGetValue(widget, out GridItem /* 已绑定物品。 */ boundItem) && boundItem == gi;
            }
            else if (pooledItemWidgets.Count > 0)
            {
                int lastIndex = pooledItemWidgets.Count - 1;
                widget = pooledItemWidgets[lastIndex];
                pooledItemWidgets.RemoveAt(lastIndex);
            }
            else
            {
                widget = CreateEmptyItemWidget();
            }

            ConfigureItemWidget(widget, gi, cell, !sameBinding);
            itemWidgets.Add(gi, widget);
            widgetBindings[widget] = gi;
            widget.SetAsLastSibling();
        }

        foreach (var oldWidget in previousWidgets.Values)
        {
            ReleaseItemWidget(oldWidget);
        }

        global::AttacheCasePresentationController receiverValue3 = threeDimensionalPresentation;
        if (!global::System.Object.ReferenceEquals(receiverValue3, null))
        {
            receiverValue3.Synchronize(items);
        }

        if (hoverOverlay != null)
        {
            hoverOverlay.transform.SetAsLastSibling();
        }

        if (selectedOverlay != null)
        {
            selectedOverlay.transform.SetAsLastSibling();
        }
    }

    /// <summary>网格坐标转局部坐标（中心对齐）</summary>
    public Vector2 GridToLocal(int gridX, int gridY, float cell)
    {
        float step = cell + cellSpacing;
        return new Vector2(gridX * step - TotalWidth / 2f + cell / 2f, -(gridY * step) + TotalHeight / 2f - cell / 2f);
    }

    /// <summary>局部坐标转网格坐标</summary>
    /// <param name="gridX">网格横向。输出参数，由本入口写入并交给调用方。</param>
    /// <param name="gridY">网格纵向。输出参数，由本入口写入并交给调用方。</param>
    public bool LocalToGrid(Vector2 localPoint, float cell, out int gridX, out int gridY)
    {
        float step = cell + cellSpacing;
        gridX = Mathf.FloorToInt((localPoint.x + TotalWidth / 2f) / step);
        gridY = Mathf.FloorToInt((TotalHeight / 2f - localPoint.y) / step);
        return gridX >= 0 && gridY >= 0;
    }

    /// <summary>屏幕坐标转换为网格容器内的局部坐标。</summary>
    /// <param name="localPoint">局部坐标点。输出参数，由本入口写入并交给调用方。</param>
    public bool TryScreenPointToLocal(Vector2 screenPoint, out Vector2 localPoint)
    {
        localPoint = Vector2.zero;
        if (threeDimensionalPresentation != null)
        {
            return threeDimensionalPresentation.ScreenRotateMesh(screenPoint, out localPoint);
        }

        if (gridContainer == null)
        {
            return false;
        }

        Canvas canvas = gridContainer.GetComponentInParent<Canvas>();
        Camera eventCamera;
        if (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay)
        {
            eventCamera = canvas.worldCamera;
        }
        else
        {
            eventCamera = null;
        }

        return RectTransformUtility.ScreenPointToLocalPointInRectangle(gridContainer, screenPoint, eventCamera, out localPoint);
    }

    /// <summary>
    /// 根据物品视觉中心计算落格坐标，保留玩家按下时的抓取偏移。
    /// </summary>
    /// <param name="gridX">网格横向。输出参数，由本入口写入并交给调用方。</param>
    /// <param name="gridY">网格纵向。输出参数，由本入口写入并交给调用方。</param>
    public bool TryGetDropGrid(GridItem item, Vector2 screenPoint, Vector2 pointerOffset, out int gridX, out int gridY)
    {
        gridX = 0;
        gridY = 0;
        if (item == null || CurrentCell <= 0f)
        {
            return false;
        }

        if (!TryScreenPointToLocal(screenPoint, out Vector2 /* 指针局部。 */ pointerLocal))
        {
            return false;
        }

        Vector2 itemCenter = pointerLocal - pointerOffset;
        float step = CurrentCell + cellSpacing;
        float pixelWidth = item.Width * CurrentCell + (item.Width - 1) * cellSpacing;
        float pixelHeight = item.Height * CurrentCell + (item.Height - 1) * cellSpacing;
        gridX = Mathf.RoundToInt((itemCenter.x + TotalWidth * 0.5f - pixelWidth * 0.5f) / step);
        gridY = Mathf.RoundToInt((TotalHeight * 0.5f - pixelHeight * 0.5f - itemCenter.y) / step);
        return true;
    }

    /// <summary>物品占据区域的像素位置和尺寸</summary>
    /// <param name="pos">位置。输出参数，由本入口写入并交给调用方。</param>
    /// <param name="size">尺寸。输出参数，由本入口写入并交给调用方。</param>
    public void GetItemRect(GridItem gi, float cell, out Vector2 pos, out Vector2 size)
    {
        float step = cell + cellSpacing;
        int w = gi.Width;
        int h = gi.Height;
        float pixelW = w * cell + (w - 1) * cellSpacing;
        float pixelH = h * cell + (h - 1) * cellSpacing;
        size = new Vector2(pixelW, pixelH);
        pos = new Vector2(gi.gridX * step + pixelW / 2f - TotalWidth / 2f, -(gi.gridY * step + pixelH / 2f) + TotalHeight / 2f);
    }

    RectTransform CreateCell(int x, int y, float cell)
    {
        RectTransform rt = CreateEmptyCell();
        ConfigureCell(rt, x, y, cell);
        return rt;
    }

    RectTransform CreateEmptyCell()
    {
        var go = new GameObject("Cell_复用", typeof(Image), typeof(EventTrigger));
        go.transform.SetParent(gridContainer, false);
        return go.GetComponent<RectTransform>();
    }

    void ConfigureCell(RectTransform rt, int x, int y, float cell)
    {
        if (rt == null)
        {
            return;
        }

        rt.gameObject.name = $"Cell_{x}_{y}";
        rt.SetParent(gridContainer, false);
        rt.sizeDelta = new Vector2(cell, cell);
        rt.anchoredPosition = GridToLocal(x, y, cell);
        var img = rt.GetComponent<Image>();
        if (img != null)
        {
            if (cellBackgroundSprite != null)
            {
                img.sprite = cellBackgroundSprite;
                img.type = Image.Type.Simple;
                img.color = Color.white;
                img.preserveAspect = false;
            }
            else
            {
                img.sprite = null;
                img.color = cellFallbackColor;
            }

            img.raycastTarget = true;
        }

        var trigger = rt.GetComponent<EventTrigger>();
        if (trigger == null)
        {
            trigger = rt.gameObject.AddComponent<EventTrigger>();
        }

        trigger.triggers.Clear();
        var entry = new EventTrigger.Entry
        {
            eventID = EventTriggerType.PointerClick
        };
        int cx = x;
        int cy = y;
        entry.callback.AddListener( /* 中文含义：当前流程中不使用的传入结果。 */_ =>
        {
            global::System.Action<int, int> receiverValue5 = onCellClicked;
            if (!global::System.Object.ReferenceEquals(receiverValue5, null))
            {
                receiverValue5.Invoke(cx, cy);
            }
        });
        trigger.triggers.Add(entry);
    }

    void CreateItemWidget(GridItem gi, float cell)
    {
        if (gi == null || gi.item == null)
        {
            return;
        }

        RectTransform widget = CreateEmptyItemWidget();
        ConfigureItemWidget(widget, gi, cell, true);
        itemWidgets[gi] = widget;
        widgetBindings[widget] = gi;
    }

    RectTransform CreateEmptyItemWidget()
    {
        var go = new GameObject("Item_复用", typeof(RectMask2D), typeof(EventTrigger));
        go.transform.SetParent(gridContainer, false);
        var rt = go.GetComponent<RectTransform>();
        var iconGo = new GameObject("Icon", typeof(Image));
        iconGo.transform.SetParent(rt, false);
        var iconRt = iconGo.GetComponent<RectTransform>();
        iconRt.anchorMin = new Vector2(0.5f, 0.5f);
        iconRt.anchorMax = new Vector2(0.5f, 0.5f);
        iconRt.pivot = new Vector2(0.5f, 0.5f);
        iconGo.GetComponent<Image>().raycastTarget = true;
        var countGo = new GameObject("Count", typeof(Text));
        countGo.transform.SetParent(rt, false);
        var countRt = countGo.GetComponent<RectTransform>();
        countRt.anchorMin = Vector2.one;
        countRt.anchorMax = Vector2.one;
        countRt.pivot = Vector2.one;
        countRt.anchoredPosition = new Vector2(-4, -4);
        countRt.sizeDelta = new Vector2(60, 30);
        var count = countGo.GetComponent<Text>();
        global::UnityEngine.UI.Text assignmentReceiver6 = count;
        if (visualTheme != null && visualTheme.interfaceFont != null)
        {
            assignmentReceiver6.font = visualTheme.interfaceFont;
        }
        else
        {
            assignmentReceiver6.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        count.fontSize = 18;
        count.color = Color.white;
        count.raycastTarget = false;
        countGo.SetActive(false);
        return rt;
    }

    void ConfigureItemWidget(RectTransform rt, GridItem gi, float cell, bool rebindCallbacks)
    {
        if (rt == null || gi == null || gi.item == null)
        {
            return;
        }

        rt.gameObject.SetActive(true);
        rt.gameObject.name = $"Item_{gi.item.displayName}";
        GetItemRect(gi, cell, out var /* 位置。 */ pos, out var /* 尺寸。 */ size);
        rt.sizeDelta = size;
        rt.anchoredPosition = pos;
        var mask = rt.GetComponent<RectMask2D>();
        if (mask == null)
        {
            mask = rt.gameObject.AddComponent<RectMask2D>();
        }

        float padding = gi.item.iconPadding;
        mask.padding = new Vector4(padding, padding, padding, padding);
        var iconRt = rt.Find("Icon") as RectTransform;
        if (iconRt == null)
        {
            var iconGo = new GameObject("Icon", typeof(Image));
            iconGo.transform.SetParent(rt, false);
            iconRt = iconGo.GetComponent<RectTransform>();
            iconRt.anchorMin = new Vector2(0.5f, 0.5f);
            iconRt.anchorMax = new Vector2(0.5f, 0.5f);
            iconRt.pivot = new Vector2(0.5f, 0.5f);
        }

        var img = iconRt.GetComponent<Image>();
        if (img == null)
        {
            img = iconRt.gameObject.AddComponent<Image>();
        }

        float finalRotation = gi.item.iconRotation + gi.rotation * 90f;
        iconRt.localRotation = Quaternion.Euler(0, 0, finalRotation);
        iconRt.localScale = Vector3.one;
        iconRt.anchoredPosition = gi.item.iconOffset;
        if (gi.item.icon != null)
        {
            img.sprite = gi.item.icon;
            img.color = Color.white;
            img.preserveAspect = false;
            FitIconWithoutDistortion(iconRt, gi.item.icon, size, finalRotation, gi.item.iconPadding, gi.item.iconScale);
        }
        else
        {
            img.sprite = null;
            img.color = new Color(0.6f, 0.5f, 0.2f, 0.8f);
            iconRt.sizeDelta = size;
        }

        if (threeDimensionalPresentation != null)
        {
            img.sprite = null;
            img.color = Color.clear;
            iconRt.localRotation = Quaternion.identity;
            iconRt.anchoredPosition = Vector2.zero;
            iconRt.sizeDelta = size;
        }

        img.raycastTarget = true;
        var trigger = rt.GetComponent<EventTrigger>();
        if (trigger == null)
        {
            trigger = rt.gameObject.AddComponent<EventTrigger>();
        }

        // 数据实例未更换时保留原有回调，避免重复分配闭包。
        if (rebindCallbacks)
        {
            trigger.triggers.Clear();
            var downEntry = new EventTrigger.Entry
            {
                eventID = EventTriggerType.PointerDown
            };
            downEntry.callback.AddListener( /* 中文含义：当前基础事件配置。 */e =>
            {
                var pe = (PointerEventData)e;
                if (pe.button == PointerEventData.InputButton.Left)
                {
                    global::System.Action<global::GridItem, global::UnityEngine.Vector2> receiverValue8 = onItemPointerDown;
                    if (!global::System.Object.ReferenceEquals(receiverValue8, null))
                    {
                        receiverValue8.Invoke(gi, pe.position);
                    }
                }
            });
            trigger.triggers.Add(downEntry);
            var dragEntry = new EventTrigger.Entry
            {
                eventID = EventTriggerType.Drag
            };
            dragEntry.callback.AddListener( /* 中文含义：当前基础事件配置。 */e =>
            {
                var pe = (PointerEventData)e;
                global::System.Action<global::GridItem, global::UnityEngine.Vector2> receiverValue9 = onItemDrag;
                if (!global::System.Object.ReferenceEquals(receiverValue9, null))
                {
                    receiverValue9.Invoke(gi, pe.position);
                }
            });
            trigger.triggers.Add(dragEntry);
            var upEntry = new EventTrigger.Entry
            {
                eventID = EventTriggerType.PointerUp
            };
            upEntry.callback.AddListener( /* 中文含义：当前基础事件配置。 */e =>
            {
                var pe = (PointerEventData)e;
                global::System.Action<global::GridItem, global::UnityEngine.Vector2> receiverValue10 = onItemPointerUp;
                if (!global::System.Object.ReferenceEquals(receiverValue10, null))
                {
                    receiverValue10.Invoke(gi, pe.position);
                }
            });
            trigger.triggers.Add(upEntry);
            var clickEntry = new EventTrigger.Entry
            {
                eventID = EventTriggerType.PointerClick
            };
            clickEntry.callback.AddListener( /* 中文含义：当前基础事件配置。 */e =>
            {
                var pe = (PointerEventData)e;
                global::System.Action<global::GridItem, global::UnityEngine.EventSystems.PointerEventData.InputButton, global::UnityEngine.Vector2> receiverValue11 = onItemClicked;
                if (!global::System.Object.ReferenceEquals(receiverValue11, null))
                {
                    receiverValue11.Invoke(gi, pe.button, pe.position);
                }
            });
            trigger.triggers.Add(clickEntry);
            var enterEntry = new EventTrigger.Entry
            {
                eventID = EventTriggerType.PointerEnter
            };
            enterEntry.callback.AddListener( /* 中文含义：当前流程中不使用的传入结果。 */_ =>
            {
                global::System.Action<global::GridItem> receiverValue12 = onItemHoverEnter;
                if (!global::System.Object.ReferenceEquals(receiverValue12, null))
                {
                    receiverValue12.Invoke(gi);
                }
            });
            trigger.triggers.Add(enterEntry);
            var exitEntry = new EventTrigger.Entry
            {
                eventID = EventTriggerType.PointerExit
            };
            exitEntry.callback.AddListener( /* 中文含义：当前流程中不使用的传入结果。 */_ =>
            {
                global::System.Action receiverValue13 = onItemHoverExit;
                if (!global::System.Object.ReferenceEquals(receiverValue13, null))
                {
                    receiverValue13.Invoke();
                }
            });
            trigger.triggers.Add(exitEntry);
        }

        global::UnityEngine.RectTransform receiverValue14 = (rt.Find("Count") as RectTransform);
        global::UnityEngine.UI.Text count;
        if (!global::System.Object.ReferenceEquals(receiverValue14, null))
        {
            count = receiverValue14.GetComponent<Text>();
        }
        else
        {
            count = default;
        }

        if (count == null)
        {
            var countGo = new GameObject("Count", typeof(Text));
            countGo.transform.SetParent(rt, false);
            count = countGo.GetComponent<Text>();
            count.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var countRt = countGo.GetComponent<RectTransform>();
            Vector2 bottomRight = new Vector2(1f, 0f);
            countRt.anchorMin = bottomRight;
            countRt.anchorMax = bottomRight;
            countRt.pivot = bottomRight;
            countRt.anchoredPosition = new Vector2(-4f, 4f);
            count.alignment = TextAnchor.LowerRight;
            countRt.sizeDelta = new Vector2(60, 30);
            count.fontSize = 18;
            count.color = Color.white;
            count.raycastTarget = false;
        }

        bool showCount = TryReadItemNumber(gi, out int number, out Color numberColor) && threeDimensionalPresentation == null;
        count.gameObject.SetActive(showCount);
        UpdateAttachmentBadge(rt, gi.HasAttachedScope);
        if (showCount)
        {
            UpdateItemNumber(count, number, numberColor);
        }
    }

    private static void UpdateAttachmentBadge(RectTransform itemWidget, bool hasScope)
    {
        if (itemWidget == null)
        {
            return;
        }

        Transform badgeTransform = itemWidget.Find("ScopeBadge");
        Image badgeImage = null;
        if (badgeTransform != null)
        {
            badgeImage = badgeTransform.GetComponent<Image>();
        }
        else if (hasScope)
        {
            GameObject badgeGo = new GameObject("ScopeBadge", typeof(Image));
            badgeGo.transform.SetParent(itemWidget, false);
            RectTransform badgeRt = badgeGo.GetComponent<RectTransform>();
            Vector2 bottomLeft = new Vector2(0f, 0f);
            badgeRt.anchorMin = bottomLeft;
            badgeRt.anchorMax = bottomLeft;
            badgeRt.pivot = bottomLeft;
            badgeRt.anchoredPosition = new Vector2(6f, 6f);
            badgeRt.sizeDelta = new Vector2(22f, 22f);
            badgeImage = badgeGo.GetComponent<Image>();
            badgeImage.sprite = InventoryPresentationConfiguration.GetAttachmentBadgeSprite();
            badgeImage.color = Color.white;
            badgeImage.raycastTarget = false;
        }

        if (badgeImage != null)
        {
            badgeImage.gameObject.SetActive(hasScope);
            if (hasScope)
            {
                badgeImage.transform.SetAsLastSibling();
            }
        }
    }

    internal static bool TryReadItemNumber(GridItem entry, out int number, out Color color)
    {
        number = entry.count;
        color = Color.white;
        ItemData item = entry.item;
        if (item == null)
        {
            return false;
        }

        if (item.itemType == ItemType.Weapon && item.weaponType != WeaponType.Knife)
        {
            LeonController player = LeonController.Instance;
            if (player == null || !player.TryGetComponent(out LeonWeaponHandler weapons))
            {
                return false;
            }

            WeaponBase weapon = weapons.GetWeapon(item.weaponType);
            if (weapon == null || weapon.data == null)
            {
                return false;
            }

            number = weapon.currentAmmo;
            if (number == 0)
            {
                color = new Color32(238, 94, 83, 255);
            }
            else if (number >= weapon.MagazineCapacity && weapon.MagazineCapacity > 0)
            {
                color = new Color32(164, 215, 113, 255);
            }

            return true;
        }

        if (item.maxStack > 1 && number >= item.maxStack)
        {
            color = new Color32(164, 215, 113, 255);
        }

        return item.maxStack > 1 || number > 1;
    }

    internal static void UpdateItemNumber(Text label, int number, Color color)
    {
        string numberText = number.ToString();
        if (label.text != numberText)
        {
            label.text = numberText;
        }

        if (label.color != color)
        {
            label.color = color;
        }
    }

    void ReleaseItemWidget(RectTransform widget)
    {
        if (widget == null)
        {
            return;
        }

        var trigger = widget.GetComponent<EventTrigger>();
        if (trigger != null)
        {
            trigger.triggers.Clear();
        }

        widgetBindings.Remove(widget);
        var canvasGroup = widget.GetComponent<CanvasGroup>();
        if (canvasGroup != null)
        {
            canvasGroup.alpha = 1f;
            canvasGroup.blocksRaycasts = true;
            canvasGroup.interactable = true;
        }

        widget.gameObject.SetActive(false);
        if (!pooledItemWidgets.Contains(widget))
        {
            pooledItemWidgets.Add(widget);
        }
    }

    void CacheReusableChildren()
    {
        if (gridContainer == null)
        {
            return;
        }

        for (int i = 0; i < gridContainer.childCount; i++)
        {
            Transform child = gridContainer.GetChild(i);
            if (child == null)
            {
                continue;
            }

            global::UnityEngine.Object leftOperand18 = child;
            global::UnityEngine.UI.Image receiverValue16 = selectedOverlay;
            global::UnityEngine.Transform optionalValue17;
            if (!global::System.Object.ReferenceEquals(receiverValue16, null))
            {
                optionalValue17 = receiverValue16.transform;
            }
            else
            {
                optionalValue17 = default;
            }

            if (leftOperand18 == optionalValue17)
            {
                continue;
            }

            global::UnityEngine.Object leftOperand21 = child;
            global::UnityEngine.UI.Image receiverValue19 = hoverOverlay;
            global::UnityEngine.Transform optionalValue20;
            if (!global::System.Object.ReferenceEquals(receiverValue19, null))
            {
                optionalValue20 = receiverValue19.transform;
            }
            else
            {
                optionalValue20 = default;
            }

            if (leftOperand21 == optionalValue20)
            {
                continue;
            }

            if (child.name.StartsWith("Cell_", StringComparison.Ordinal))
            {
                var rt = child as RectTransform;
                if (rt != null && !reusableCells.Contains(rt))
                {
                    reusableCells.Add(rt);
                }
            }
            else if (child.name.StartsWith("Item_", StringComparison.Ordinal))
            {
                var rt = child as RectTransform;
                if (rt != null && !itemWidgets.ContainsValue(rt) && !pooledItemWidgets.Contains(rt))
                {
                    pooledItemWidgets.Add(rt);
                }
            }
            else if (child.name == "SelectedHighlight")
            {
                selectedOverlay = child.GetComponent<Image>();
            }
            else if (child.name == "HoverHighlight")
            {
                hoverOverlay = child.GetComponent<Image>();
            }
        }
    }

    /// <summary>
    /// 先按旋转后的可用宽高等比适配，再旋转图标。
    /// 这样九十度旋转不会继续沿用旋转前的拉伸矩形，也不会改变贴图比例。
    /// </summary>
    static void FitIconWithoutDistortion(RectTransform iconRect, Sprite sprite, Vector2 containerSize, float rotationDegrees, float padding, float scale)
    {
        if (iconRect == null || sprite == null)
        {
            return;
        }

        float safePadding = Mathf.Max(0f, padding);
        Vector2 available = new Vector2(Mathf.Max(1f, containerSize.x - safePadding * 2f), Mathf.Max(1f, containerSize.y - safePadding * 2f));
        int quarterTurns = Mathf.Abs(Mathf.RoundToInt(rotationDegrees / 90f)) % 2;
        if (quarterTurns == 1)
        {
            available = new Vector2(available.y, available.x);
        }

        float spriteWidth = Mathf.Max(1f, sprite.rect.width);
        float spriteHeight = Mathf.Max(1f, sprite.rect.height);
        float spriteAspect = spriteWidth / spriteHeight;
        float availableAspect = available.x / available.y;
        Vector2 fittedSize;
        if (availableAspect > spriteAspect)
        {
            fittedSize = new Vector2(available.y * spriteAspect, available.y);
        }
        else
        {
            fittedSize = new Vector2(available.x, available.x / spriteAspect);
        }

        iconRect.sizeDelta = fittedSize * Mathf.Max(0.01f, scale);
    }

    // ====================== 高亮管理 ======================
    Sprite EnsureGlowSprite()
    {
        if (glowSprite != null)
        {
            return glowSprite;
        }

        int size = 128;
        int border = 4;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int dx = Mathf.Min(x, size - 1 - x);
                int dy = Mathf.Min(y, size - 1 - y);
                int dist = Mathf.Min(dx, dy);
                float alpha = 0f;
                if (dist < border)
                {
                    // 像素到高亮边界距离的归一化比例。
                    float t = (float)dist / border;
                    alpha = 1f - (1f - t) * (1f - t) * (1f - t);
                }

                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255));
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply();
        glowSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100, 0, SpriteMeshType.FullRect, new Vector4(border, border, border, border));
        return glowSprite;
    }

    Image EnsureOverlay(string name, Color color, float padding)
    {
        var go = new GameObject(name, typeof(Image));
        go.transform.SetParent(gridContainer, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        var img = go.GetComponent<Image>();
        img.sprite = EnsureGlowSprite();
        img.type = Image.Type.Sliced;
        img.raycastTarget = false;
        img.color = color;
        go.SetActive(false);
        return img;
    }

    /// <summary>显示选中高亮</summary>
    public void ShowSelected(GridItem gi)
    {
        if (gi == null)
        {
            HideSelected();
            return;
        }

        if (selectedOverlay == null)
        {
            selectedOverlay = EnsureOverlay("SelectedHighlight", selectedColor, selectedPadding);
        }

        PositionOverlay(selectedOverlay, gi, selectedPadding);
        selectedOverlay.gameObject.SetActive(true);
        selectedOverlay.transform.SetAsLastSibling();
    }

    /// <summary>隐藏选中高亮</summary>
    public void HideSelected()
    {
        if (selectedOverlay != null)
        {
            selectedOverlay.gameObject.SetActive(false);
        }
    }

    /// <summary>显示悬停高亮</summary>
    public void ShowHover(GridItem gi)
    {
        if (gi == null)
        {
            HideHover();
            return;
        }

        if (hoverOverlay == null)
        {
            hoverOverlay = EnsureOverlay("HoverHighlight", hoverColor, hoverPadding);
        }

        PositionOverlay(hoverOverlay, gi, hoverPadding);
        hoverOverlay.gameObject.SetActive(true);
        // 悬停层在选中层之下
        if (selectedOverlay != null && selectedOverlay.gameObject.activeSelf)
        {
            hoverOverlay.transform.SetSiblingIndex(selectedOverlay.transform.GetSiblingIndex());
        }
    }

    /// <summary>隐藏悬停高亮</summary>
    public void HideHover()
    {
        if (hoverOverlay != null)
        {
            hoverOverlay.gameObject.SetActive(false);
        }
    }

    void PositionOverlay(Image overlay, GridItem gi, float padding)
    {
        GetItemRect(gi, CurrentCell, out var /* 位置。 */ pos, out var /* 尺寸。 */ size);
        var rt = overlay.rectTransform;
        rt.sizeDelta = new Vector2(size.x + padding * 2f, size.y + padding * 2f);
        rt.anchoredPosition = pos;
    }

    /// <summary>设置物品控件的拖拽透明度</summary>
    public void SetItemDragAlpha(GridItem gi, bool dragging)
    {
        RectTransform widget = GetItemWidget(gi);
        if (widget == null)
        {
            return;
        }

        CanvasGroup canvasGroup = widget.GetComponent<CanvasGroup>();
        if (canvasGroup == null)
        {
            canvasGroup = widget.gameObject.AddComponent<CanvasGroup>();
        }

        global::UnityEngine.CanvasGroup assignmentReceiver22 = canvasGroup;
        if (dragging)
        {
            assignmentReceiver22.alpha = dragAlpha;
        }
        else
        {
            assignmentReceiver22.alpha = 1f;
        }

        canvasGroup.blocksRaycasts = true;
        canvasGroup.interactable = true;
        if (dragging)
        {
            widget.SetAsLastSibling();
        }
    }

    /// <summary>获取指定数据实例对应的物品控件。</summary>
    public RectTransform GetItemWidget(GridItem item)
    {
        if (item == null)
        {
            return null;
        }

        if (itemWidgets.TryGetValue(item, out RectTransform /* 界面控件。 */ widget))
        {
            return widget;
        }
        else
        {
            return null;
        }
    }

    /// <summary>拖拽期间移动指定物品控件。</summary>
    public void SetItemWidgetPosition(GridItem item, Vector2 anchoredPosition)
    {
        RectTransform widget = GetItemWidget(item);
        if (widget != null)
        {
            widget.anchoredPosition = anchoredPosition;
        }
    }
}
