using UnityEngine;
using UnityEngine.UI;
using System;
using System.Collections;
using System.Collections.Generic;

/// <summary>
/// RE4 风格分层多级主菜单系统
/// 支持一级菜单 + 二级子面板，带滑动和淡入淡出过渡
/// </summary>
public class MultiLevelMenuManager : MonoBehaviour
{
    [Header("一级菜单")]
    public Transform primaryMenuContainer;
    public GameObject primaryMenuItemPrefab;
    public Color primarySelectedColor = new Color(0.85f, 0.1f, 0.1f, 1f);
    public Color primaryNormalColor = new Color(1f, 1f, 1f, 0.7f);
    public Color primaryDisabledColor = new Color(0.4f, 0.4f, 0.4f, 0.5f);
    [Header("二级子面板")]
    public Transform secondaryPanelContainer;
    public GameObject secondaryPanelPrefab;
    public float secondarySlideOffset = 800f;
    public float secondarySlideDuration = 0.3f;
    [Header("背景变暗")]
    public Image dimmerImage;
    public float dimmerFadeDuration = 0.25f;
    public float dimmerAlpha = 0.6f;
    [Header("菜单层级")]
    public CanvasGroup primaryMenuGroup;
    public CanvasGroup secondaryPanelGroup;
    [Header("菜单项定义")]
    public List<PrimaryMenuItem> primaryMenuItems = new List<PrimaryMenuItem>();
    [Header("声音效果")]
    public string hoverSound = "ui_hover";
    public string confirmSound = "ui_confirm";
    public string cancelSound = "ui_cancel";
    // 私有状态
    private int currentPrimaryIndex = -1;
    private int currentSecondaryIndex = -1;
    private bool isSecondaryPanelOpen = false;
    private bool isAnimating = false;
    private List<GameObject> instantiatedPrimaryItems = new List<GameObject>();
    private List<GameObject> instantiatedSecondaryPanels = new List<GameObject>();
    private PrimaryMenuItem currentPrimaryMenuItem;
    // 事件
    /// <summary>主要菜单选定时的通知回调。</summary>
    public event Action<int> OnPrimaryMenuSelected;
    /// <summary>次要菜单选定时的通知回调。</summary>
    public event Action<int, int> OnSecondaryMenuSelected;
    /// <summary>菜单已关闭时的通知回调。</summary>
    public event Action OnMenuClosed;
    /// <summary>
    /// 一级菜单项数据结构
    /// </summary>
    [Serializable]
    public class PrimaryMenuItem
    {
        public string displayName;
        public Sprite icon;
        public bool isEnabled = true;
        public List<SecondaryMenuItem> secondaryItems = new List<SecondaryMenuItem>();
        public Action<int> onSelected;
    }

    /// <summary>
    /// 二级菜单项数据结构
    /// </summary>
    [Serializable]
    public class SecondaryMenuItem
    {
        public string displayName;
        public Sprite icon;
        public bool isEnabled = true;
        public GameObject customPanel; // 可选的自定义面板
        public Action<int, int> onSelected;
    }

    void Start()
    {
        InitializeMenu();
        SetupEventListeners();
        ShowPrimaryMenu();
    }

    void Update()
    {
        if (isAnimating)
        {
            return;
        }

        // 键盘导航
        if (isSecondaryPanelOpen)
        {
            HandleSecondaryKeyboardNavigation();
        }
        else
        {
            HandlePrimaryKeyboardNavigation();
        }

        // ESC 返回
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (isSecondaryPanelOpen)
            {
                CloseSecondaryPanel();
            }
        }
    }

    /// <summary>
    /// 初始化菜单
    /// </summary>
    private void InitializeMenu()
    {
        // 确保组件存在
        if (primaryMenuGroup == null)
        {
            primaryMenuGroup = gameObject.AddComponent<CanvasGroup>();
        }

        if (secondaryPanelGroup == null && secondaryPanelContainer != null)
        {
            secondaryPanelGroup = secondaryPanelContainer.GetComponent<CanvasGroup>();
            if (secondaryPanelGroup == null)
            {
                secondaryPanelGroup = secondaryPanelContainer.gameObject.AddComponent<CanvasGroup>();
            }
        }

        // 设置背景变暗
        if (dimmerImage != null)
        {
            dimmerImage.color = new Color(0, 0, 0, 0);
            dimmerImage.raycastTarget = false;
        }

        // 生成一级菜单项
        GeneratePrimaryMenuItems();
    }

    /// <summary>
    /// 生成一级菜单项
    /// </summary>
    private void GeneratePrimaryMenuItems()
    {
        // 清除现有项
        foreach (var item in instantiatedPrimaryItems)
        {
            if (item != null)
            {
                Destroy(item);
            }
        }

        instantiatedPrimaryItems.Clear();
        if (primaryMenuContainer == null || primaryMenuItemPrefab == null)
        {
            return;
        }

        for (int i = 0; i < primaryMenuItems.Count; i++)
        {
            var menuItem = primaryMenuItems[i];
            GameObject itemObj = Instantiate(primaryMenuItemPrefab, primaryMenuContainer);
            itemObj.name = $"PrimaryItem_{i}_{menuItem.displayName}";
            // 设置显示文本
            Text textComponent = itemObj.GetComponentInChildren<Text>();
            if (textComponent != null)
            {
                textComponent.text = menuItem.displayName;
            }

            // 设置图标
            global::UnityEngine.Transform receiverValue1 = itemObj.transform.Find("Icon");
            Image iconComponent;
            if (!global::System.Object.ReferenceEquals(receiverValue1, null))
            {
                iconComponent = receiverValue1.GetComponent<Image>();
            }
            else
            {
                iconComponent = default;
            }

            if (iconComponent != null && menuItem.icon != null)
            {
                iconComponent.sprite = menuItem.icon;
            }

            // 设置按钮交互
            Button button = itemObj.GetComponent<Button>();
            if (button != null)
            {
                int index = i;
                button.onClick.AddListener(() => OnPrimaryMenuItemClicked(index));
                button.interactable = menuItem.isEnabled;
            }

            // 设置颜色
            UpdatePrimaryItemColor(i, false);
            instantiatedPrimaryItems.Add(itemObj);
        }
    }

    /// <summary>
    /// 设置事件监听器
    /// </summary>
    private void SetupEventListeners()
    {
    // 可以在这里添加更多事件监听
    }

    /// <summary>
    /// 显示一级菜单
    /// </summary>
    public void ShowPrimaryMenu()
    {
        currentPrimaryIndex = -1;
        currentSecondaryIndex = -1;
        isSecondaryPanelOpen = false;
        // 淡入一级菜单
        StartCoroutine(FadeInPrimaryMenu());
        // 隐藏二级面板
        if (secondaryPanelContainer != null)
        {
            secondaryPanelContainer.gameObject.SetActive(false);
        }
    }

    /// <summary>
    /// 一级菜单项点击事件
    /// </summary>
    private void OnPrimaryMenuItemClicked(int index)
    {
        if (isAnimating)
        {
            return;
        }

        if (index < 0 || index >= primaryMenuItems.Count)
        {
            return;
        }

        if (!primaryMenuItems[index].isEnabled)
        {
            return;
        }

        currentPrimaryIndex = index;
        currentPrimaryMenuItem = primaryMenuItems[index];
        PlaySound(confirmSound);
        global::System.Action<int> receiverValue3 = OnPrimaryMenuSelected;
        if (!global::System.Object.ReferenceEquals(receiverValue3, null))
        {
            receiverValue3.Invoke(index);
        }

        // 打开对应的二级面板
        OpenSecondaryPanel(index);
    }

    /// <summary>
    /// 打开二级面板
    /// </summary>
    private void OpenSecondaryPanel(int primaryIndex)
    {
        if (isAnimating)
        {
            return;
        }

        isSecondaryPanelOpen = true;
        // 清除现有二级面板
        ClearSecondaryPanels();
        // 生成新的二级面板
        if (primaryIndex >= 0 && primaryIndex < primaryMenuItems.Count)
        {
            var primaryItem = primaryMenuItems[primaryIndex];
            // 创建二级面板容器
            GameObject panelContainer = new GameObject($"SecondaryPanel_{primaryItem.displayName}");
            RectTransform containerRect = panelContainer.AddComponent<RectTransform>();
            containerRect.SetParent(secondaryPanelContainer, false);
            // 设置容器位置（从右侧滑入）
            containerRect.anchorMin = new Vector2(1, 0);
            containerRect.anchorMax = new Vector2(1, 1);
            containerRect.pivot = new Vector2(1, 0.5f);
            containerRect.sizeDelta = new Vector2(secondarySlideOffset, 0);
            containerRect.anchoredPosition = new Vector2(secondarySlideOffset, 0);
            // 添加CanvasGroup用于动画
            CanvasGroup containerGroup = panelContainer.AddComponent<CanvasGroup>();
            // 生成二级菜单项
            for (int i = 0; i < primaryItem.secondaryItems.Count; i++)
            {
                var secondaryItem = primaryItem.secondaryItems[i];
                GameObject itemObj = Instantiate(secondaryPanelPrefab, containerRect);
                itemObj.name = $"SecondaryItem_{i}_{secondaryItem.displayName}";
                // 设置显示文本
                Text textComponent = itemObj.GetComponentInChildren<Text>();
                if (textComponent != null)
                {
                    textComponent.text = secondaryItem.displayName;
                }

                // 设置图标
                global::UnityEngine.Transform receiverValue4 = itemObj.transform.Find("Icon");
                Image iconComponent;
                if (!global::System.Object.ReferenceEquals(receiverValue4, null))
                {
                    iconComponent = receiverValue4.GetComponent<Image>();
                }
                else
                {
                    iconComponent = default;
                }

                if (iconComponent != null && secondaryItem.icon != null)
                {
                    iconComponent.sprite = secondaryItem.icon;
                }

                // 设置按钮交互
                Button button = itemObj.GetComponent<Button>();
                if (button != null)
                {
                    int primaryIdx = primaryIndex;
                    int secondaryIdx = i;
                    button.onClick.AddListener(() => OnSecondaryMenuItemClicked(primaryIdx, secondaryIdx));
                    button.interactable = secondaryItem.isEnabled;
                }

                instantiatedSecondaryPanels.Add(itemObj);
            }

            // 播放滑入动画
            StartCoroutine(SlideInSecondaryPanel(containerRect, containerGroup));
        }

        // 背景变暗
        StartCoroutine(FadeDimmer(true));
    }

    /// <summary>
    /// 二级菜单项点击事件
    /// </summary>
    private void OnSecondaryMenuItemClicked(int primaryIndex, int secondaryIndex)
    {
        if (isAnimating)
        {
            return;
        }

        currentSecondaryIndex = secondaryIndex;
        PlaySound(confirmSound);
        global::System.Action<int, int> receiverValue6 = OnSecondaryMenuSelected;
        if (!global::System.Object.ReferenceEquals(receiverValue6, null))
        {
            receiverValue6.Invoke(primaryIndex, secondaryIndex);
        }

        // 这里可以添加具体的菜单项逻辑
        ExecuteSecondaryMenuAction(primaryIndex, secondaryIndex);
    }

    /// <summary>
    /// 执行二级菜单动作
    /// </summary>
    private void ExecuteSecondaryMenuAction(int primaryIndex, int secondaryIndex)
    {
        if (primaryIndex < 0 || primaryIndex >= primaryMenuItems.Count)
        {
            return;
        }

        var primaryItem = primaryMenuItems[primaryIndex];
        if (secondaryIndex < 0 || secondaryIndex >= primaryItem.secondaryItems.Count)
        {
            return;
        }

        var secondaryItem = primaryItem.secondaryItems[secondaryIndex];
        // 执行自定义动作
        global::System.Action<int, int> receiverValue7 = // 执行自定义动作
 secondaryItem.onSelected;
        if (!global::System.Object.ReferenceEquals(receiverValue7, null))
        {
            receiverValue7.Invoke(primaryIndex, secondaryIndex);
        }

        // 这里可以根据菜单项名称执行特定逻辑
        switch (primaryItem.displayName)
        {
            case "设置选项":
                HandleSettingsSecondaryMenu(secondaryIndex);
                break;
            case "退出游戏":
                HandleExitGame();
                break;
        // 其他菜单项处理...
        }
    }

    /// <summary>
    /// 处理设置选项的二级菜单
    /// </summary>
    private void HandleSettingsSecondaryMenu(int secondaryIndex)
    {
        // 这里可以打开具体的设置面板
        Debug.Log($"打开设置子菜单: {secondaryIndex}");
    // 示例：打开音频设置
    // AudioManager.Instance?.OpenAudioSettings();
    }

    /// <summary>
    /// 处理退出游戏
    /// </summary>
    private void HandleExitGame()
    {
        Debug.Log("退出游戏");
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    /// <summary>
    /// 关闭二级面板
    /// </summary>
    public void CloseSecondaryPanel()
    {
        if (isAnimating || !isSecondaryPanelOpen)
        {
            return;
        }

        PlaySound(cancelSound);
        StartCoroutine(CloseSecondaryPanelCoroutine());
    }

    /// <summary>
    /// 关闭二级面板协程
    /// </summary>
    private IEnumerator CloseSecondaryPanelCoroutine()
    {
        isAnimating = true;
        // 背景恢复
        StartCoroutine(FadeDimmer(false));
        // 滑出动画
        yield return StartCoroutine(SlideOutSecondaryPanels());
        // 清除面板
        ClearSecondaryPanels();
        isSecondaryPanelOpen = false;
        currentSecondaryIndex = -1;
        isAnimating = false;
        global::System.Action receiverValue8 = OnMenuClosed;
        if (!global::System.Object.ReferenceEquals(receiverValue8, null))
        {
            receiverValue8.Invoke();
        }
    }

    /// <summary>
    /// 清除二级面板
    /// </summary>
    private void ClearSecondaryPanels()
    {
        foreach (var panel in instantiatedSecondaryPanels)
        {
            if (panel != null)
            {
                Destroy(panel);
            }
        }

        instantiatedSecondaryPanels.Clear();
    }

#region ===== 动画系统 =====
    /// <summary>
    /// 淡入一级菜单
    /// </summary>
    private IEnumerator FadeInPrimaryMenu()
    {
        if (primaryMenuGroup == null)
        {
            yield break;
        }

        primaryMenuGroup.alpha = 0f;
        primaryMenuGroup.interactable = true;
        primaryMenuGroup.blocksRaycasts = true;
        float elapsed = 0f;
        float duration = 0.3f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = elapsed / duration;
            t = t * t * (3f - 2f * t); // 平滑步进
            primaryMenuGroup.alpha = Mathf.Lerp(0f, 1f, t);
            yield return null;
        }

        primaryMenuGroup.alpha = 1f;
    }

    /// <summary>
    /// 滑入二级面板
    /// </summary>
    private IEnumerator SlideInSecondaryPanel(RectTransform panelRect, CanvasGroup panelGroup)
    {
        if (panelRect == null)
        {
            yield break;
        }

        isAnimating = true;
        Vector2 startPos = panelRect.anchoredPosition;
        Vector2 endPos = Vector2.zero;
        float elapsed = 0f;
        while (elapsed < secondarySlideDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = elapsed / secondarySlideDuration;
            t = t * t * (3f - 2f * t); // 平滑步进
            panelRect.anchoredPosition = Vector2.Lerp(startPos, endPos, t);
            if (panelGroup != null)
            {
                panelGroup.alpha = Mathf.Lerp(0f, 1f, t);
            }

            yield return null;
        }

        panelRect.anchoredPosition = endPos;
        if (panelGroup != null)
        {
            panelGroup.alpha = 1f;
        }

        isAnimating = false;
    }

    /// <summary>
    /// 滑出二级面板
    /// </summary>
    private IEnumerator SlideOutSecondaryPanels()
    {
        float elapsed = 0f;
        while (elapsed < secondarySlideDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = elapsed / secondarySlideDuration;
            t = t * t * (3f - 2f * t);
            foreach (var panel in instantiatedSecondaryPanels)
            {
                if (panel != null)
                {
                    RectTransform rect = panel.GetComponent<RectTransform>();
                    if (rect != null)
                    {
                        Vector2 pos = rect.anchoredPosition;
                        pos.x = Mathf.Lerp(0, secondarySlideOffset, t);
                        rect.anchoredPosition = pos;
                    }

                    CanvasGroup group = panel.GetComponent<CanvasGroup>();
                    if (group != null)
                    {
                        group.alpha = Mathf.Lerp(1f, 0f, t);
                    }
                }
            }

            yield return null;
        }
    }

    /// <summary>
    /// 背景变暗/恢复
    /// </summary>
    private IEnumerator FadeDimmer(bool fadeIn)
    {
        if (dimmerImage == null)
        {
            yield break;
        }

        dimmerImage.raycastTarget = fadeIn;
        float elapsed = 0f;
        float startAlpha = dimmerImage.color.a;
        float endAlpha;
        if (fadeIn)
        {
            endAlpha = dimmerAlpha;
        }
        else
        {
            endAlpha = 0f;
        }

        while (elapsed < dimmerFadeDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = elapsed / dimmerFadeDuration;
            t = t * t * (3f - 2f * t);
            float currentAlpha = Mathf.Lerp(startAlpha, endAlpha, t);
            dimmerImage.color = new Color(0, 0, 0, currentAlpha);
            yield return null;
        }

        dimmerImage.color = new Color(0, 0, 0, endAlpha);
    }

#endregion
#region ===== 键盘导航 =====
    /// <summary>
    /// 一级菜单键盘导航
    /// </summary>
    private void HandlePrimaryKeyboardNavigation()
    {
        if (Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W))
        {
            NavigatePrimaryMenu(-1);
        }
        else if (Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S))
        {
            NavigatePrimaryMenu(1);
        }
        else if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Space))
        {
            if (currentPrimaryIndex >= 0)
            {
                OnPrimaryMenuItemClicked(currentPrimaryIndex);
            }
        }
    }

    /// <summary>
    /// 二级菜单键盘导航
    /// </summary>
    private void HandleSecondaryKeyboardNavigation()
    {
        if (Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W))
        {
            NavigateSecondaryMenu(-1);
        }
        else if (Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S))
        {
            NavigateSecondaryMenu(1);
        }
        else if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Space))
        {
            if (currentPrimaryIndex >= 0 && currentSecondaryIndex >= 0)
            {
                OnSecondaryMenuItemClicked(currentPrimaryIndex, currentSecondaryIndex);
            }
        }
    }

    /// <summary>
    /// 导航一级菜单
    /// </summary>
    private void NavigatePrimaryMenu(int direction)
    {
        if (primaryMenuItems.Count == 0)
        {
            return;
        }

        int oldIndex = currentPrimaryIndex;
        int newIndex = oldIndex + direction;
        // 循环导航
        if (newIndex < 0)
        {
            newIndex = primaryMenuItems.Count - 1;
        }

        if (newIndex >= primaryMenuItems.Count)
        {
            newIndex = 0;
        }

        // 跳过禁用项
        int attempts = 0;
        while (!primaryMenuItems[newIndex].isEnabled && attempts < primaryMenuItems.Count)
        {
            newIndex = (newIndex + direction + primaryMenuItems.Count) % primaryMenuItems.Count;
            attempts++;
        }

        if (newIndex != oldIndex)
        {
            currentPrimaryIndex = newIndex;
            UpdatePrimaryMenuSelection();
            PlaySound(hoverSound);
        }
    }

    /// <summary>
    /// 导航二级菜单
    /// </summary>
    private void NavigateSecondaryMenu(int direction)
    {
        if (currentPrimaryIndex < 0 || currentPrimaryIndex >= primaryMenuItems.Count)
        {
            return;
        }

        var primaryItem = primaryMenuItems[currentPrimaryIndex];
        if (primaryItem.secondaryItems.Count == 0)
        {
            return;
        }

        int oldIndex = currentSecondaryIndex;
        int newIndex = oldIndex + direction;
        // 循环导航
        if (newIndex < 0)
        {
            newIndex = primaryItem.secondaryItems.Count - 1;
        }

        if (newIndex >= primaryItem.secondaryItems.Count)
        {
            newIndex = 0;
        }

        // 跳过禁用项
        int attempts = 0;
        while (!primaryItem.secondaryItems[newIndex].isEnabled && attempts < primaryItem.secondaryItems.Count)
        {
            newIndex = (newIndex + direction + primaryItem.secondaryItems.Count) % primaryItem.secondaryItems.Count;
            attempts++;
        }

        if (newIndex != oldIndex)
        {
            currentSecondaryIndex = newIndex;
            UpdateSecondaryMenuSelection();
            PlaySound(hoverSound);
        }
    }

    /// <summary>
    /// 更新一级菜单选择状态
    /// </summary>
    private void UpdatePrimaryMenuSelection()
    {
        for (int i = 0; i < instantiatedPrimaryItems.Count; i++)
        {
            bool isSelected = (i == currentPrimaryIndex);
            UpdatePrimaryItemColor(i, isSelected);
        }
    }

    /// <summary>
    /// 更新二级菜单选择状态
    /// </summary>
    private void UpdateSecondaryMenuSelection()
    {
        for (int i = 0; i < instantiatedSecondaryPanels.Count; i++)
        {
            bool isSelected = (i == currentSecondaryIndex);
            UpdateSecondaryItemColor(i, isSelected);
        }
    }

    /// <summary>
    /// 更新一级菜单项颜色
    /// </summary>
    private void UpdatePrimaryItemColor(int index, bool isSelected)
    {
        if (index < 0 || index >= instantiatedPrimaryItems.Count)
        {
            return;
        }

        GameObject item = instantiatedPrimaryItems[index];
        if (item == null)
        {
            return;
        }

        Text textComponent = item.GetComponentInChildren<Text>();
        if (textComponent != null)
        {
            if (primaryMenuItems[index].isEnabled)
            {
                global::UnityEngine.UI.Text assignmentReceiver10 = textComponent;
                if (isSelected)
                {
                    assignmentReceiver10.color = primarySelectedColor;
                }
                else
                {
                    assignmentReceiver10.color = primaryNormalColor;
                }

                global::UnityEngine.UI.Text assignmentReceiver12 = textComponent;
                if (isSelected)
                {
                    assignmentReceiver12.fontStyle = FontStyle.Bold;
                }
                else
                {
                    assignmentReceiver12.fontStyle = FontStyle.Normal;
                }
            }
            else
            {
                textComponent.color = primaryDisabledColor;
                textComponent.fontStyle = FontStyle.Normal;
            }
        }
    }

    /// <summary>
    /// 更新二级菜单项颜色
    /// </summary>
    private void UpdateSecondaryItemColor(int index, bool isSelected)
    {
        if (index < 0 || index >= instantiatedSecondaryPanels.Count)
        {
            return;
        }

        GameObject item = instantiatedSecondaryPanels[index];
        if (item == null)
        {
            return;
        }

        Text textComponent = item.GetComponentInChildren<Text>();
        if (textComponent != null)
        {
            if (currentPrimaryMenuItem != null && index < currentPrimaryMenuItem.secondaryItems.Count)
            {
                var secondaryItem = currentPrimaryMenuItem.secondaryItems[index];
                if (secondaryItem.isEnabled)
                {
                    global::UnityEngine.UI.Text assignmentReceiver14 = textComponent;
                    if (isSelected)
                    {
                        assignmentReceiver14.color = primarySelectedColor;
                    }
                    else
                    {
                        assignmentReceiver14.color = primaryNormalColor;
                    }

                    global::UnityEngine.UI.Text assignmentReceiver16 = textComponent;
                    if (isSelected)
                    {
                        assignmentReceiver16.fontStyle = FontStyle.Bold;
                    }
                    else
                    {
                        assignmentReceiver16.fontStyle = FontStyle.Normal;
                    }
                }
                else
                {
                    textComponent.color = primaryDisabledColor;
                    textComponent.fontStyle = FontStyle.Normal;
                }
            }
        }
    }

#endregion
#region ===== 音效 =====
    /// <summary>
    /// 播放音效
    /// </summary>
    private void PlaySound(string soundName)
    {
        if (AudioManager.Instance != null)
        {
            AudioManager.Instance.PlaySfx(soundName);
        }
    }

#endregion
#region ===== 公共接口 =====
    /// <summary>
    /// 添加一级菜单项
    /// </summary>
    public void AddPrimaryMenuItem(string displayName, Sprite icon = null, bool isEnabled = true)
    {
        PrimaryMenuItem newItem = new PrimaryMenuItem
        {
            displayName = displayName,
            icon = icon,
            isEnabled = isEnabled
        };
        primaryMenuItems.Add(newItem);
        GeneratePrimaryMenuItems();
    }

    /// <summary>
    /// 添加二级菜单项
    /// </summary>
    public void AddSecondaryMenuItem(int primaryIndex, string displayName, Sprite icon = null, bool isEnabled = true)
    {
        if (primaryIndex < 0 || primaryIndex >= primaryMenuItems.Count)
        {
            return;
        }

        SecondaryMenuItem newItem = new SecondaryMenuItem
        {
            displayName = displayName,
            icon = icon,
            isEnabled = isEnabled
        };
        primaryMenuItems[primaryIndex].secondaryItems.Add(newItem);
    }

    /// <summary>
    /// 设置菜单项启用状态
    /// </summary>
    public void SetMenuItemEnabled(int primaryIndex, int secondaryIndex, bool isEnabled)
    {
        if (primaryIndex < 0 || primaryIndex >= primaryMenuItems.Count)
        {
            return;
        }

        if (secondaryIndex < 0)
        {
            primaryMenuItems[primaryIndex].isEnabled = isEnabled;
        }
        else if (secondaryIndex < primaryMenuItems[primaryIndex].secondaryItems.Count)
        {
            primaryMenuItems[primaryIndex].secondaryItems[secondaryIndex].isEnabled = isEnabled;
        }

        GeneratePrimaryMenuItems();
    }

    /// <summary>
    /// 清空所有菜单项
    /// </summary>
    public void ClearAllMenuItems()
    {
        primaryMenuItems.Clear();
        GeneratePrimaryMenuItems();
        ClearSecondaryPanels();
    }
#endregion
}
