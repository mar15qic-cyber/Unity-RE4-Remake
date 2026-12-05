using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 选项面板纯视图构建器：负责生成顶部页签、音量/画面/操控三页 uGUI 层级及控件样式。
/// 不持有设置持久化、音频或改键业务状态，通过回调与门面及子模块连接。
/// </summary>
public sealed class OptionsUIBuilder
{
    private readonly OptionsTabManager owner;
    private readonly OptionsViewReferences view;

    /// <summary>
    /// 构造视图构建器。
    /// </summary>
    /// <param name="owner">选项门面实例，提供视觉主题与素材引用。</param>
    /// <param name="view">用于收集生成控件引用的容器。</param>
    public OptionsUIBuilder(OptionsTabManager owner, OptionsViewReferences view)
    {
        this.owner = owner;
        this.view = view;
    }

    /// <summary>
    /// 构建整套选项面板 UI，并连接按钮与悬停说明回调。
    /// </summary>
    public void BuildInterface(
        InputActionAsset inputActionAsset,
        List<OptionsTabManager.BindingConfig> bindingConfigs,
        Func<InputAction, string, int> findBindingIndex,
        Action<int> onSelectTab,
        Action onHide,
        Action<int> onSetAimMode,
        Action<OptionsBindingRow> onBeginRebinding,
        Action<GameObject, string, string> onFocusSettingRow)
    {
        GameObject panelRoot = owner.panelRoot;
        foreach (Transform child in panelRoot.transform)
        {
            child.gameObject.SetActive(false);
        }

        Image backdrop = panelRoot.GetComponent<Image>();
        if (backdrop != null)
        {
            backdrop.sprite = null;
            backdrop.color = Color.clear;
            backdrop.raycastTarget = false;
        }

        Transform oldRoot = panelRoot.transform.Find("现代选项布局");
        if (oldRoot != null)
        {
            UnityEngine.Object.Destroy(oldRoot.gameObject);
        }

        view.tabButtons.Clear();
        view.tabTexts.Clear();
        view.pages.Clear();
        view.bindingRows.Clear();

        GameObject root = CreatePanel("现代选项布局", panelRoot.transform, owner.overlayColor);
        Stretch(root.GetComponent<RectTransform>());

        GameObject header = CreatePanel("顶部栏", root.transform, new Color(0f, 0f, 0f, 0.45f));
        SetAnchors(header, new Vector2(0f, 0.86f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);

        Text title = CreateText("标题", header.transform, "选项", 24, TextAnchor.MiddleLeft, Color.white);
        SetAnchors(title.gameObject, new Vector2(0.05f, 0.22f), new Vector2(0.22f, 0.82f), Vector2.zero, Vector2.zero);
        title.fontStyle = FontStyle.Normal;

        string[] tabNames = { "音量", "画面设置", "操控选项" };
        for (int i = 0; i < tabNames.Length; i++)
        {
            int tabIndex = i;
            Button tab = CreateButton(tabNames[i] + "页签", header.transform, tabNames[i], 20);
            float tabLeft = 0.29f + i * 0.15f;
            SetAnchors(tab.gameObject, new Vector2(tabLeft, 0.18f), new Vector2(tabLeft + 0.13f, 0.82f), Vector2.zero, Vector2.zero);
            tab.onClick.AddListener(() =>
            {
                if (onSelectTab != null)
                {
                    onSelectTab.Invoke(tabIndex);
                }
            });
            view.tabButtons.Add(tab);
            view.tabTexts.Add(tab.GetComponentInChildren<Text>());
        }

        Text shortcut = CreateText("页签提示", header.transform, "Q  上一页    E  下一页", 16, TextAnchor.MiddleRight, new Color(1f, 1f, 1f, 0.55f));
        SetAnchors(shortcut.gameObject, new Vector2(0.72f, 0.02f), new Vector2(0.95f, 0.19f), Vector2.zero, Vector2.zero);

        GameObject content = CreatePanel("内容区域", root.transform, owner.panelColor);
        SetAnchors(content, new Vector2(0.075f, 0.13f), new Vector2(0.925f, 0.83f), Vector2.zero, Vector2.zero);

        GameObject left = CreatePanel("设置列表", content.transform, new Color(0f, 0f, 0f, 0.2f));
        SetAnchors(left, new Vector2(0f, 0f), new Vector2(0.54f, 1f), Vector2.zero, Vector2.zero);

        GameObject separator = CreatePanel("分隔线", content.transform, new Color(1f, 1f, 1f, 0.32f));
        SetAnchors(separator, new Vector2(0.54f, 0.02f), new Vector2(0.5407f, 0.96f), Vector2.zero, Vector2.zero);

        GameObject right = CreatePanel("说明区域", content.transform, new Color(0f, 0f, 0f, 0.12f));
        SetAnchors(right, new Vector2(0.542f, 0f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);

        view.descriptionTitle = CreateText("说明标题", right.transform, "全局音量", 22, TextAnchor.UpperLeft, Color.white);
        SetAnchors(view.descriptionTitle.gameObject, new Vector2(0.07f, 0.79f), new Vector2(0.98f, 0.94f), Vector2.zero, Vector2.zero);
        view.descriptionTitle.fontStyle = FontStyle.Normal;

        view.descriptionBody = CreateText("说明内容", right.transform, "调节游戏中音乐、环境声、枪声和界面音效的总体音量。", 18, TextAnchor.UpperLeft, new Color(1f, 1f, 1f, 0.7f));
        SetAnchors(view.descriptionBody.gameObject, new Vector2(0.07f, 0.42f), new Vector2(0.98f, 0.76f), Vector2.zero, Vector2.zero);

        view.statusText = CreateText("状态提示", right.transform, string.Empty, 17, TextAnchor.LowerLeft, new Color(0.95f, 0.82f, 0.32f, 1f));
        SetAnchors(view.statusText.gameObject, new Vector2(0.1f, 0.08f), new Vector2(0.9f, 0.28f), Vector2.zero, Vector2.zero);

        BuildVolumePage(left.transform, onFocusSettingRow);
        BuildDisplayPage(left.transform, onFocusSettingRow);
        BuildControlsPage(
            left.transform,
            inputActionAsset,
            bindingConfigs,
            findBindingIndex,
            onSetAimMode,
            onBeginRebinding,
            onFocusSettingRow);

        Button back = CreateButton("返回按钮", root.transform, "返回", 18);
        SetAnchors(back.gameObject, new Vector2(0.82f, 0.035f), new Vector2(0.93f, 0.085f), Vector2.zero, Vector2.zero);
        back.onClick.AddListener(() =>
        {
            if (onHide != null)
            {
                onHide.Invoke();
            }
        });

        view.restoreButton = CreateButton("恢复默认按钮", root.transform, "恢复默认", 18);
        SetAnchors(view.restoreButton.gameObject, new Vector2(0.63f, 0.035f), new Vector2(0.79f, 0.085f), Vector2.zero, Vector2.zero);
    }

    private void BuildVolumePage(Transform parent, Action<GameObject, string, string> onFocusSettingRow)
    {
        GameObject page = CreatePage("音量页面", parent);
        view.pages.Add(page);
        CreateSectionTitle(page.transform, "音量设置");

        GameObject row = CreateSettingRow(page.transform, "总音量", 0.75f, 0.85f);
        view.masterVolumeSlider = CreateSlider("总音量滑块", row.transform);
        SetAnchors(view.masterVolumeSlider.gameObject, new Vector2(0.42f, 0.24f), new Vector2(0.78f, 0.76f), Vector2.zero, Vector2.zero);

        view.masterVolumeValue = CreateText("总音量数值", row.transform, "100%", 20, TextAnchor.MiddleRight, Color.white);
        SetAnchors(view.masterVolumeValue.gameObject, new Vector2(0.80f, 0f), new Vector2(0.90f, 1f), Vector2.zero, Vector2.zero);

        GameObject iconGo = new GameObject("音量图标", typeof(RectTransform), typeof(Image));
        iconGo.transform.SetParent(row.transform, false);
        view.volumeIcon = iconGo.GetComponent<Image>();
        view.volumeIcon.raycastTarget = false;
        view.volumeIcon.preserveAspect = true;
        SetAnchors(iconGo, new Vector2(0.90f, 0.2f), new Vector2(0.98f, 0.8f), Vector2.zero, Vector2.zero);

        AddHoverDescription(row, "全局音量", "拖动滑块即可同时调整音乐、音效和环境声音量。", onFocusSettingRow);
    }

    private void BuildDisplayPage(Transform parent, Action<GameObject, string, string> onFocusSettingRow)
    {
        GameObject page = CreatePage("画面页面", parent);
        view.pages.Add(page);
        CreateSectionTitle(page.transform, "画面设置");

        GameObject resolutionRow = CreateSettingRow(page.transform, "分辨率", 0.75f, 0.85f);
        view.resolutionDropdown = CreateStandardDropdown("分辨率下拉框", resolutionRow.transform);
        SetAnchors(view.resolutionDropdown.gameObject, new Vector2(0.42f, 0.12f), new Vector2(0.96f, 0.88f), Vector2.zero, Vector2.zero);
        AddHoverDescription(resolutionRow, "分辨率", "选择游戏输出画面的宽度和高度。选择后立即生效。", onFocusSettingRow);

        GameObject fullscreenRow = CreateSettingRow(page.transform, "全屏显示", 0.63f, 0.73f);
        view.fullscreenToggle = CreateToggle("全屏开关", fullscreenRow.transform);
        SetAnchors(view.fullscreenToggle.gameObject, new Vector2(0.82f, 0.18f), new Vector2(0.94f, 0.82f), Vector2.zero, Vector2.zero);
        AddHoverDescription(fullscreenRow, "全屏显示", "开启后使用全屏模式；关闭后切换为窗口模式。", onFocusSettingRow);

        GameObject qualityRow = CreateSettingRow(page.transform, "画质预设", 0.51f, 0.61f);
        view.qualityDropdown = CreateStandardDropdown("画质预设下拉框", qualityRow.transform);
        SetAnchors(view.qualityDropdown.gameObject, new Vector2(0.62f, 0.12f), new Vector2(0.96f, 0.88f), Vector2.zero, Vector2.zero);
        AddHoverDescription(qualityRow, "画质预设", "高画质为默认档。最高画质提供更远的阴影和更高的细节等级。", onFocusSettingRow);

        GameObject frameRateRow = CreateSettingRow(page.transform, "帧率上限", 0.39f, 0.49f);
        view.frameRateDropdown = CreateStandardDropdown("帧率上限下拉框", frameRateRow.transform);
        SetAnchors(view.frameRateDropdown.gameObject, new Vector2(0.62f, 0.12f), new Vector2(0.96f, 0.88f), Vector2.zero, Vector2.zero);
        AddHoverDescription(frameRateRow, "帧率上限", "关闭垂直同步后生效，可限制显卡负载、温度和功耗。", onFocusSettingRow);

        GameObject vSyncRow = CreateSettingRow(page.transform, "垂直同步", 0.27f, 0.37f);
        view.vSyncToggle = CreateToggle("垂直同步开关", vSyncRow.transform);
        SetAnchors(view.vSyncToggle.gameObject, new Vector2(0.82f, 0.18f), new Vector2(0.94f, 0.82f), Vector2.zero, Vector2.zero);
        AddHoverDescription(vSyncRow, "垂直同步", "使画面输出与显示器刷新同步，减少撕裂；启用时帧率上限由显示器刷新率决定。", onFocusSettingRow);

        GameObject antiAliasingRow = CreateSettingRow(page.transform, "多重采样抗锯齿", 0.15f, 0.25f);
        view.antiAliasingDropdown = CreateStandardDropdown("抗锯齿下拉框", antiAliasingRow.transform);
        SetAnchors(view.antiAliasingDropdown.gameObject, new Vector2(0.62f, 0.12f), new Vector2(0.96f, 0.88f), Vector2.zero, Vector2.zero);
        AddHoverDescription(antiAliasingRow, "多重采样抗锯齿", "减少物体边缘锯齿。采样倍率越高，画面越平滑，显卡负担也越高。", onFocusSettingRow);

        GameObject graphicsApiRow = CreateSettingRow(page.transform, "图形接口", 0.03f, 0.13f);
        view.graphicsApiDropdown = CreateStandardDropdown("图形接口下拉框", graphicsApiRow.transform);
        SetAnchors(view.graphicsApiDropdown.gameObject, new Vector2(0.62f, 0.12f), new Vector2(0.96f, 0.88f), Vector2.zero, Vector2.zero);
        AddHoverDescription(graphicsApiRow, "图形接口", "项目构建同时支持第十一版和第十二版微软图形接口。所选接口将在下次启动时自动重启一次后生效。", onFocusSettingRow);
    }

    private void BuildControlsPage(
        Transform parent,
        InputActionAsset inputActionAsset,
        List<OptionsTabManager.BindingConfig> bindingConfigs,
        Func<InputAction, string, int> findBindingIndex,
        Action<int> onSetAimMode,
        Action<OptionsBindingRow> onBeginRebinding,
        Action<GameObject, string, string> onFocusSettingRow)
    {
        GameObject page = CreatePage("操控页面", parent);
        view.pages.Add(page);
        CreateSectionTitle(page.transform, "操控选项");

        GameObject invertRow = CreateSettingRow(page.transform, "反转纵轴", 0.78f, 0.88f);
        view.invertYToggle = CreateToggle("反转纵轴开关", invertRow.transform);
        SetAnchors(view.invertYToggle.gameObject, new Vector2(0.82f, 0.18f), new Vector2(0.94f, 0.82f), Vector2.zero, Vector2.zero);
        AddHoverDescription(invertRow, "反转纵轴", "开启后，鼠标向上移动会让镜头向下转动。", onFocusSettingRow);

        GameObject aimRow = CreatePanel("瞄准操作方式行", page.transform, new Color(1f, 1f, 1f, 0.055f));
        SetAnchors(aimRow, new Vector2(0.04f, 0.68f), new Vector2(0.96f, 0.78f), Vector2.zero, Vector2.zero);
        Text aimLabel = CreateText("瞄准模式名称", aimRow.transform, "瞄准操作方式", 20, TextAnchor.MiddleLeft, new Color(1f, 1f, 1f, 0.86f));
        SetAnchors(aimLabel.gameObject, new Vector2(0.04f, 0f), new Vector2(0.4f, 1f), Vector2.zero, Vector2.zero);

        view.aimModeHoldButton = CreateButton("长按按钮", aimRow.transform, "长按", 18);
        SetAnchors(view.aimModeHoldButton.gameObject, new Vector2(0.44f, 0.1f), new Vector2(0.66f, 0.9f), Vector2.zero, Vector2.zero);
        view.aimModeHoldButton.onClick.AddListener(() =>
        {
            if (onSetAimMode != null)
            {
                onSetAimMode.Invoke(0);
            }
        });

        view.aimModeToggleButton = CreateButton("切换按钮", aimRow.transform, "切换", 18);
        SetAnchors(view.aimModeToggleButton.gameObject, new Vector2(0.68f, 0.1f), new Vector2(0.90f, 0.9f), Vector2.zero, Vector2.zero);
        view.aimModeToggleButton.onClick.AddListener(() =>
        {
            if (onSetAimMode != null)
            {
                onSetAimMode.Invoke(1);
            }
        });
        AddHoverDescription(aimRow, "瞄准操作方式", "长按=按住瞄准键进入瞄准，松开退出。切换=按一次进入瞄准，再按一次退出。", onFocusSettingRow);

        GameObject sep = CreatePanel("分隔线", page.transform, new Color(1f, 1f, 1f, 0.2f));
        SetAnchors(sep, new Vector2(0.04f, 0.665f), new Vector2(0.96f, 0.67f), Vector2.zero, Vector2.zero);

        GameObject viewport = CreatePanel("按键滚动视口", page.transform, new Color(0f, 0f, 0f, 0.15f));
        SetAnchors(viewport, new Vector2(0.04f, 0.05f), new Vector2(0.95f, 0.66f), Vector2.zero, Vector2.zero);
        viewport.AddComponent<RectMask2D>();

        GameObject scrollbarGo = new GameObject("滚动条", typeof(RectTransform), typeof(Image), typeof(Scrollbar));
        scrollbarGo.transform.SetParent(page.transform, false);
        SetAnchors(scrollbarGo, new Vector2(0.958f, 0.05f), new Vector2(0.972f, 0.66f), Vector2.zero, Vector2.zero);
        Image sbBg = scrollbarGo.GetComponent<Image>();
        sbBg.color = new Color(1f, 1f, 1f, 0.1f);

        Scrollbar scrollbar = scrollbarGo.GetComponent<Scrollbar>();
        scrollbar.direction = Scrollbar.Direction.BottomToTop;

        GameObject slidingArea = new GameObject("滑动区域", typeof(RectTransform));
        slidingArea.transform.SetParent(scrollbarGo.transform, false);
        RectTransform saRt = slidingArea.GetComponent<RectTransform>();
        saRt.anchorMin = Vector2.zero;
        saRt.anchorMax = Vector2.one;
        saRt.offsetMin = new Vector2(2, 2);
        saRt.offsetMax = new Vector2(-2, -2);

        GameObject handle = CreatePanel("滑块", slidingArea.transform, new Color(0.72f, 0.72f, 0.68f, 0.8f));
        Stretch(handle.GetComponent<RectTransform>());
        scrollbar.targetGraphic = handle.GetComponent<Image>();
        scrollbar.handleRect = handle.GetComponent<RectTransform>();

        GameObject list = new GameObject("按键列表", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        list.transform.SetParent(viewport.transform, false);
        RectTransform listRect = list.GetComponent<RectTransform>();
        listRect.anchorMin = new Vector2(0f, 1f);
        listRect.anchorMax = new Vector2(1f, 1f);
        listRect.pivot = new Vector2(0.5f, 1f);
        listRect.anchoredPosition = Vector2.zero;
        listRect.sizeDelta = new Vector2(0f, 0f);

        VerticalLayoutGroup layout = list.GetComponent<VerticalLayoutGroup>();
        layout.spacing = 4f;
        layout.childControlHeight = true;
        layout.childControlWidth = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        ContentSizeFitter fitter = list.GetComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        ScrollRect scroll = viewport.AddComponent<ScrollRect>();
        scroll.viewport = viewport.GetComponent<RectTransform>();
        scroll.content = listRect;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 60f;
        scroll.verticalScrollbar = scrollbar;
        scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

        BuildSensitivityRows(list.transform, onFocusSettingRow);
        CreateLayoutSectionTitle(list.transform, "按键绑定");
        BuildBindingRows(list.transform, inputActionAsset, bindingConfigs, findBindingIndex, onBeginRebinding, onFocusSettingRow);

        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(listRect);
    }

    private void BuildSensitivityRows(Transform parent, Action<GameObject, string, string> onFocusSettingRow)
    {
        CreateLayoutSectionTitle(parent, "镜头灵敏度");
        view.sensitivitySliderX = CreateSensitivityRow(
            parent,
            "横向灵敏度",
            "调节镜头左右旋转的响应速度。",
            RE4CameraController.MinimumLookSensitivity,
            RE4CameraController.MaximumLookSensitivity,
            out view.sensitivityValueX,
            onFocusSettingRow);
        view.sensitivitySliderY = CreateSensitivityRow(
            parent,
            "纵向灵敏度",
            "调节镜头上下旋转的响应速度。",
            RE4CameraController.MinimumLookSensitivity,
            RE4CameraController.MaximumLookSensitivity,
            out view.sensitivityValueY,
            onFocusSettingRow);
        view.aimSensitivitySlider = CreateSensitivityRow(
            parent,
            "瞄准灵敏度",
            "调节进入瞄准状态后的镜头响应倍率。",
            RE4CameraController.MinimumLookSensitivity,
            RE4CameraController.MaximumAimSensitivity,
            out view.aimSensitivityValue,
            onFocusSettingRow);
    }

    private Slider CreateSensitivityRow(
        Transform parent,
        string label,
        string description,
        float minimum,
        float maximum,
        out Text valueText,
        Action<GameObject, string, string> onFocusSettingRow)
    {
        GameObject row = CreatePanel(label + "行", parent, new Color(1f, 1f, 1f, 0.055f));
        LayoutElement layoutElement = row.AddComponent<LayoutElement>();
        layoutElement.preferredHeight = 54f;
        layoutElement.minHeight = 54f;

        Text labelText = CreateText("名称", row.transform, label, 18, TextAnchor.MiddleLeft, new Color(1f, 1f, 1f, 0.86f));
        SetAnchors(labelText.gameObject, new Vector2(0.04f, 0f), new Vector2(0.31f, 1f), Vector2.zero, Vector2.zero);

        Slider slider = CreateSlider(label + "滑块", row.transform);
        slider.minValue = minimum;
        slider.maxValue = maximum;
        SetAnchors(slider.gameObject, new Vector2(0.33f, 0.22f), new Vector2(0.80f, 0.78f), Vector2.zero, Vector2.zero);

        valueText = CreateText("数值", row.transform, "1.0", 18, TextAnchor.MiddleRight, Color.white);
        SetAnchors(valueText.gameObject, new Vector2(0.82f, 0f), new Vector2(0.95f, 1f), Vector2.zero, Vector2.zero);

        AddHoverDescription(row, label, description, onFocusSettingRow);
        return slider;
    }

    private void CreateLayoutSectionTitle(Transform parent, string title)
    {
        Text text = CreateText(title + "标题", parent, title, 19, TextAnchor.MiddleLeft, new Color(1f, 1f, 1f, 0.62f));
        LayoutElement element = text.gameObject.AddComponent<LayoutElement>();
        element.preferredHeight = 34f;
        element.minHeight = 34f;
    }

    private void BuildBindingRows(
        Transform parent,
        InputActionAsset inputActionAsset,
        List<OptionsTabManager.BindingConfig> bindingConfigs,
        Func<InputAction, string, int> findBindingIndex,
        Action<OptionsBindingRow> onBeginRebinding,
        Action<GameObject, string, string> onFocusSettingRow)
    {
        view.bindingRows.Clear();
        InputActionMap playerMap = null;
        if (inputActionAsset != null)
        {
            playerMap = inputActionAsset.FindActionMap("Player");
        }

        if (playerMap == null)
        {
            view.statusText.text = "未绑定玩家输入资源，无法修改按键。";
            return;
        }

        foreach (OptionsTabManager.BindingConfig config in bindingConfigs)
        {
            // 兼容仍序列化旧近战配置的场景。
            if (config.actionName == "Melee")
            {
                continue;
            }

            if (string.IsNullOrEmpty(config.actionName))
            {
                Debug.LogWarning("[选项] 绑定配置缺少 actionName: " + config.displayName);
                continue;
            }

            InputAction action = playerMap.FindAction(config.actionName);
            if (action == null)
            {
                Debug.LogWarning("[选项] 输入动作不存在: " + config.actionName + " (" + config.displayName + ")");
                continue;
            }

            int bindingIndex = -1;
            if (findBindingIndex != null)
            {
                bindingIndex = findBindingIndex.Invoke(action, config.compositePart);
            }

            if (bindingIndex < 0)
            {
                Debug.LogWarning("[选项] 绑定索引未找到: " + config.actionName + " part=" + config.compositePart);
                continue;
            }

            Button button = CreateButton("按键_" + config.displayName, parent, string.Empty, 18);
            LayoutElement element = button.gameObject.AddComponent<LayoutElement>();
            element.preferredHeight = 48f;
            element.minHeight = 48f;

            Text nameText = CreateText("功能名称", button.transform, config.displayName, 18, TextAnchor.MiddleLeft, new Color(1f, 1f, 1f, 0.82f));
            SetAnchors(nameText.gameObject, new Vector2(0.04f, 0f), new Vector2(0.58f, 1f), Vector2.zero, Vector2.zero);

            Text valueText = CreateText("当前按键", button.transform, string.Empty, 18, TextAnchor.MiddleRight, Color.white);
            SetAnchors(valueText.gameObject, new Vector2(0.6f, 0f), new Vector2(0.94f, 1f), Vector2.zero, Vector2.zero);

            OptionsBindingRow row = new OptionsBindingRow
            {
                action = action,
                bindingIndex = bindingIndex,
                displayName = config.displayName,
                button = button,
                valueText = valueText
            };
            button.onClick.AddListener(() =>
            {
                if (onBeginRebinding != null)
                {
                    onBeginRebinding.Invoke(row);
                }
            });
            AddHoverDescription(button.gameObject, config.displayName, config.description, onFocusSettingRow);
            view.bindingRows.Add(row);
        }

        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(parent as RectTransform);
    }

    private void AddHoverDescription(
        GameObject target,
        string title,
        string body,
        Action<GameObject, string, string> onFocusSettingRow)
    {
        EventTrigger trigger = target.GetComponent<EventTrigger>();
        if (trigger == null)
        {
            trigger = target.AddComponent<EventTrigger>();
        }

        EventTrigger.Entry entry = new EventTrigger.Entry
        {
            eventID = EventTriggerType.PointerEnter
        };
        entry.callback.AddListener(_ =>
        {
            if (onFocusSettingRow != null)
            {
                onFocusSettingRow.Invoke(target, title, body);
            }
        });
        trigger.triggers.Add(entry);

        foreach (Selectable control in target.GetComponentsInChildren<Selectable>(true))
        {
            EventTrigger navigationTrigger = control.GetComponent<EventTrigger>();
            if (navigationTrigger == null)
            {
                navigationTrigger = control.gameObject.AddComponent<EventTrigger>();
            }

            EventTrigger.Entry selected = new EventTrigger.Entry
            {
                eventID = EventTriggerType.Select
            };
            selected.callback.AddListener(_ =>
            {
                if (onFocusSettingRow != null)
                {
                    onFocusSettingRow.Invoke(target, title, body);
                }
            });
            navigationTrigger.triggers.Add(selected);

            EventTrigger.Entry hover = new EventTrigger.Entry
            {
                eventID = EventTriggerType.PointerEnter
            };
            hover.callback.AddListener(_ =>
            {
                if (onFocusSettingRow != null)
                {
                    onFocusSettingRow.Invoke(target, title, body);
                }
            });
            navigationTrigger.triggers.Add(hover);

            MenuRowFeedback feedback = control.GetComponent<MenuRowFeedback>();
            if (feedback == null)
            {
                feedback = control.gameObject.AddComponent<MenuRowFeedback>();
            }

            selected.callback.AddListener(_ => feedback.ScrollIntoViewport());
        }
    }

    private GameObject CreatePage(string name, Transform parent)
    {
        GameObject page = new GameObject(name, typeof(RectTransform));
        page.transform.SetParent(parent, false);
        Stretch(page.GetComponent<RectTransform>());
        return page;
    }

    private void CreateSectionTitle(Transform parent, string title)
    {
        Text text = CreateText("分组标题", parent, title, 24, TextAnchor.MiddleLeft, new Color(1f, 1f, 1f, 0.62f));
        SetAnchors(text.gameObject, new Vector2(0.05f, 0.86f), new Vector2(0.95f, 0.96f), Vector2.zero, Vector2.zero);
    }

    private GameObject CreateSettingRow(Transform parent, string label, float bottom, float top)
    {
        GameObject row = CreatePanel(label + "行", parent, new Color(1f, 1f, 1f, 0.055f));
        SetAnchors(row, new Vector2(0.04f, bottom), new Vector2(0.96f, top), Vector2.zero, Vector2.zero);
        Text text = CreateText("名称", row.transform, label, 20, TextAnchor.MiddleLeft, new Color(1f, 1f, 1f, 0.86f));
        SetAnchors(text.gameObject, new Vector2(0.04f, 0f), new Vector2(0.4f, 1f), Vector2.zero, Vector2.zero);
        return row;
    }

    private GameObject CreatePanel(string name, Transform parent, Color color)
    {
        GameObject panel = new GameObject(name, typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(parent, false);
        Image image = panel.GetComponent<Image>();
        image.sprite = owner.panelSprite;
        if (owner.panelSprite != null)
        {
            image.type = Image.Type.Sliced;
        }
        else
        {
            image.type = Image.Type.Simple;
        }

        image.color = color;
        image.raycastTarget = true;
        return panel;
    }

    private Text CreateText(string name, Transform parent, string value, int size, TextAnchor alignment, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        Text text = go.GetComponent<Text>();
        text.font = owner.interfaceFont;
        text.text = value;
        text.fontSize = size;
        text.alignment = alignment;
        text.color = color;
        text.resizeTextForBestFit = false;
        text.resizeTextMinSize = Mathf.Max(12, size - 8);
        text.resizeTextMaxSize = size;
        text.raycastTarget = false;
        return text;
    }

    private Button CreateButton(string name, Transform parent, string label, int size)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        Image image = go.GetComponent<Image>();
        if (owner.buttonSprite != null)
        {
            image.sprite = owner.buttonSprite;
        }
        else
        {
            image.sprite = owner.rowSprite;
        }

        if (image.sprite != null)
        {
            image.type = Image.Type.Sliced;
            image.color = new Color(1f, 1f, 1f, 0.72f);
        }
        else
        {
            image.type = Image.Type.Simple;
            image.color = new Color(1f, 1f, 1f, 0.07f);
        }

        Button button = go.GetComponent<Button>();
        ColorBlock colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(1f, 0.88f, 0.78f, 1f);
        colors.pressedColor = new Color(0.75f, 0.75f, 0.75f, 1f);
        colors.selectedColor = colors.highlightedColor;
        colors.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.35f);
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.08f;
        button.colors = colors;

        if (!string.IsNullOrEmpty(label))
        {
            Text text = CreateText("文字", go.transform, label, size, TextAnchor.MiddleCenter, Color.white);
            Stretch(text.rectTransform);
        }

        return button;
    }

    private Slider CreateSlider(string name, Transform parent)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Slider));
        go.transform.SetParent(parent, false);
        Slider slider = go.GetComponent<Slider>();
        slider.minValue = 0f;
        slider.maxValue = 1f;

        GameObject background = CreatePanel("轨道", go.transform, new Color(1f, 1f, 1f, 0.22f));
        SetAnchors(background, new Vector2(0f, 0.47f), new Vector2(1f, 0.53f), Vector2.zero, Vector2.zero);
        Image bgImg = background.GetComponent<Image>();
        if (owner.sliderTrackSprite != null)
        {
            bgImg.sprite = owner.sliderTrackSprite;
            bgImg.type = Image.Type.Sliced;
            bgImg.color = Color.white;
        }

        GameObject fillArea = new GameObject("填充区域", typeof(RectTransform));
        fillArea.transform.SetParent(go.transform, false);
        SetAnchors(fillArea, new Vector2(0f, 0.46f), new Vector2(1f, 0.54f), Vector2.zero, Vector2.zero);
        GameObject fill = CreatePanel("填充", fillArea.transform, new Color(0.82f, 0.82f, 0.78f, 1f));
        Stretch(fill.GetComponent<RectTransform>());

        GameObject handleArea = new GameObject("滑块区域", typeof(RectTransform));
        handleArea.transform.SetParent(go.transform, false);
        Stretch(handleArea.GetComponent<RectTransform>());
        GameObject handle = CreatePanel("滑块", handleArea.transform, Color.white);
        RectTransform handleRect = handle.GetComponent<RectTransform>();
        handleRect.sizeDelta = new Vector2(7f, 22f);

        Image handleImg = handle.GetComponent<Image>();
        if (owner.sliderKnobSprite != null)
        {
            handleImg.sprite = owner.sliderKnobSprite;
            handleImg.type = Image.Type.Simple;
            handleImg.preserveAspect = true;
            handleImg.color = Color.white;
        }

        slider.fillRect = fill.GetComponent<RectTransform>();
        slider.handleRect = handleRect;
        slider.targetGraphic = handleImg;
        slider.direction = Slider.Direction.LeftToRight;
        return slider;
    }

    private Toggle CreateToggle(string name, Transform parent)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Toggle));
        go.transform.SetParent(parent, false);
        Toggle toggle = go.GetComponent<Toggle>();

        GameObject background = CreatePanel("边框", go.transform, new Color(1f, 1f, 1f, 0.24f));
        Stretch(background.GetComponent<RectTransform>());
        Image bgImg = background.GetComponent<Image>();
        if (owner.tickBoxOffSprite != null)
        {
            bgImg.sprite = owner.tickBoxOffSprite;
            bgImg.type = Image.Type.Simple;
            bgImg.color = Color.white;
            bgImg.preserveAspect = true;
        }

        GameObject checkmark = CreatePanel("选中标记", background.transform, Color.white);
        SetAnchors(checkmark, new Vector2(0f, 0f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);
        Image checkImg = checkmark.GetComponent<Image>();
        if (owner.tickBoxOnSprite != null)
        {
            checkImg.sprite = owner.tickBoxOnSprite;
            checkImg.type = Image.Type.Simple;
            checkImg.preserveAspect = true;
            checkImg.color = Color.white;
        }
        else
        {
            checkImg.color = owner.accentColor;
        }

        toggle.targetGraphic = bgImg;
        toggle.graphic = checkImg;
        return toggle;
    }

    /// <summary>
    /// 使用 DefaultControls.CreateDropdown 创建标准下拉框结构并替换为选项样式。
    /// </summary>
    private Dropdown CreateStandardDropdown(string name, Transform parent)
    {
        DefaultControls.Resources defaultResources = new DefaultControls.Resources();
        if (owner.buttonSprite != null)
        {
            defaultResources.standard = owner.buttonSprite;
        }
        else
        {
            defaultResources.standard = null;
        }

        if (owner.panelSprite != null)
        {
            defaultResources.background = owner.panelSprite;
        }
        else
        {
            defaultResources.background = defaultResources.standard;
        }

        defaultResources.inputField = defaultResources.standard;
        defaultResources.knob = defaultResources.standard;

        if (owner.tickBoxOnSprite != null)
        {
            defaultResources.checkmark = owner.tickBoxOnSprite;
        }
        else
        {
            defaultResources.checkmark = defaultResources.standard;
        }

        defaultResources.dropdown = defaultResources.standard;
        defaultResources.mask = null;

        GameObject go = DefaultControls.CreateDropdown(defaultResources);
        go.name = name;
        go.transform.SetParent(parent, false);
        Dropdown dropdown = go.GetComponent<Dropdown>();
        RectTransform dropdownRt = go.GetComponent<RectTransform>();
        Stretch(dropdownRt);

        Image mainImg = go.GetComponent<Image>();
        mainImg.sprite = owner.buttonSprite;
        if (owner.buttonSprite != null)
        {
            mainImg.type = Image.Type.Sliced;
        }
        else
        {
            mainImg.type = Image.Type.Simple;
        }

        mainImg.color = new Color(1f, 1f, 1f, 0.15f);

        Transform labelNode = dropdownRt.Find("Label");
        Text captionText = null;
        if (labelNode != null)
        {
            captionText = labelNode.GetComponent<Text>();
        }

        if (captionText != null)
        {
            captionText.font = owner.interfaceFont;
            captionText.fontSize = 18;
            captionText.color = Color.white;
            captionText.alignment = TextAnchor.MiddleLeft;
            captionText.raycastTarget = false;
        }

        dropdown.captionText = captionText;

        Transform arrowNode = dropdownRt.Find("Arrow");
        Image arrow = null;
        if (arrowNode != null)
        {
            arrow = arrowNode.GetComponent<Image>();
        }

        if (arrow != null)
        {
            arrow.color = new Color(1f, 1f, 1f, 0.6f);
        }

        RectTransform template = dropdownRt.Find("Template") as RectTransform;
        if (template != null)
        {
            template.anchorMin = new Vector2(0f, 0f);
            template.anchorMax = new Vector2(1f, 0f);
            template.pivot = new Vector2(0.5f, 1f);
            template.anchoredPosition = new Vector2(0f, 5f);
            template.sizeDelta = new Vector2(0f, 220f);

            Image templateImg = template.GetComponent<Image>();
            templateImg.color = new Color(0.06f, 0.06f, 0.06f, 0.98f);
            templateImg.raycastTarget = true;

            ScrollRect scroll = template.GetComponent<ScrollRect>();
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.horizontal = false;
            scroll.vertical = true;

            RectTransform viewport = template.Find("Viewport") as RectTransform;
            if (viewport != null)
            {
                Image vpImg = viewport.GetComponent<Image>();
                // 遮罩必须写入模板缓冲；隐藏遮罩图形由遮罩组件负责。
                vpImg.color = Color.white;
                vpImg.raycastTarget = true;

                Mask mask = viewport.GetComponent<Mask>();
                if (mask != null)
                {
                    mask.showMaskGraphic = false;
                }

                RectTransform content = viewport.Find("Content") as RectTransform;
                if (content != null)
                {
                    VerticalLayoutGroup contentLayout = content.GetComponent<VerticalLayoutGroup>();
                    if (contentLayout != null)
                    {
                        contentLayout.spacing = 2f;
                        contentLayout.childControlHeight = true;
                        contentLayout.childForceExpandWidth = true;
                        contentLayout.childForceExpandHeight = false;
                    }

                    ContentSizeFitter contentFitter = content.GetComponent<ContentSizeFitter>();
                    if (contentFitter != null)
                    {
                        contentFitter.verticalFit = ContentSizeFitter.FitMode.MinSize;
                    }

                    Transform item = content.Find("Item");
                    if (item != null)
                    {
                        RectTransform itemRt = item.GetComponent<RectTransform>();
                        itemRt.sizeDelta = new Vector2(0f, 36f);

                        Toggle itemToggle = item.GetComponent<Toggle>();
                        if (itemToggle != null)
                        {
                            Transform itemBgNode = item.transform.Find("Item Background");
                            Image itemBg = null;
                            if (itemBgNode != null)
                            {
                                itemBg = itemBgNode.GetComponent<Image>();
                            }

                            if (itemBg != null)
                            {
                                itemBg.color = new Color(0.15f, 0.15f, 0.15f, 0.9f);
                            }

                            Transform itemCheckNode = item.transform.Find("Item Checkmark");
                            Image checkmark = null;
                            if (itemCheckNode != null)
                            {
                                checkmark = itemCheckNode.GetComponent<Image>();
                            }

                            if (checkmark != null)
                            {
                                if (owner.tickBoxOnSprite != null)
                                {
                                    checkmark.sprite = owner.tickBoxOnSprite;
                                    checkmark.type = Image.Type.Simple;
                                    checkmark.preserveAspect = true;
                                }

                                checkmark.color = new Color(0.72f, 0.72f, 0.68f, 0.8f);
                            }

                            Transform itemLabelNode = item.transform.Find("Item Label");
                            Text itemLabel = null;
                            if (itemLabelNode != null)
                            {
                                itemLabel = itemLabelNode.GetComponent<Text>();
                            }

                            if (itemLabel != null)
                            {
                                itemLabel.font = owner.interfaceFont;
                                itemLabel.fontSize = 18;
                                itemLabel.color = Color.white;
                                itemLabel.alignment = TextAnchor.MiddleLeft;
                                itemLabel.raycastTarget = false;
                            }

                            dropdown.itemText = itemLabel;
                        }
                    }
                }
            }

            RectTransform scrollbar = template.Find("Scrollbar") as RectTransform;
            if (scrollbar != null)
            {
                Image sbImg = scrollbar.GetComponent<Image>();
                sbImg.color = new Color(0.1f, 0.1f, 0.1f, 0.8f);

                Scrollbar sb = scrollbar.GetComponent<Scrollbar>();
                if (sb != null)
                {
                    RectTransform slidingArea = scrollbar.Find("Sliding Area") as RectTransform;
                    if (slidingArea != null)
                    {
                        Transform handleNode = slidingArea.Find("Handle");
                        Image handle = null;
                        if (handleNode != null)
                        {
                            handle = handleNode.GetComponent<Image>();
                        }

                        if (handle != null)
                        {
                            handle.color = new Color(0.72f, 0.72f, 0.68f, 0.8f);
                        }
                    }
                }

                scroll.verticalScrollbar = sb;
            }

            dropdown.template = template;
            template.gameObject.SetActive(false);
        }

        return dropdown;
    }

    private static void SetAnchors(GameObject go, Vector2 min, Vector2 max, Vector2 offsetMin, Vector2 offsetMax)
    {
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = offsetMin;
        rect.offsetMax = offsetMax;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }
}
