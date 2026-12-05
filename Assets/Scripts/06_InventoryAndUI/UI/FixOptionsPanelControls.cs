using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 修复OptionsPanel中的UI控件
/// 确保Slider、Toggle等控件有正确的子对象结构和尺寸
/// </summary>
public class FixOptionsPanelControls : MonoBehaviour
{
    [Header("面板引用")]
    public OptionsTabManager optionsTabManager;
    [Header("修复设置")]
    public bool fixOnStart = true;
    public bool fixSliders = true;
    public bool fixToggles = true;
    public bool fixLayout = true;
    void Start()
    {
        if (fixOnStart)
        {
            FixAllControls();
        }
    }

    /// <summary>
    /// 修复所有控件
    /// </summary>
    public void FixAllControls()
    {
        if (optionsTabManager == null)
        {
            optionsTabManager = FindFirstObjectByType<OptionsTabManager>();
        }

        if (optionsTabManager == null)
        {
            Debug.LogError("未找到OptionsTabManager！");
            return;
        }

        Debug.Log("开始修复OptionsPanel控件...");
        if (fixSliders)
        {
            FixSliders();
        }

        if (fixToggles)
        {
            FixToggles();
        }

        if (fixLayout)
        {
            FixLayout();
        }

        Debug.Log("OptionsPanel控件修复完成！");
    }

    /// <summary>
    /// 修复所有Slider控件
    /// </summary>
    private void FixSliders()
    {
        Debug.Log("修复Slider控件...");
        // 修复背景音乐滑块
        if (optionsTabManager.bgmSlider != null)
        {
            FixSlider(optionsTabManager.bgmSlider, "BGM音量");
        }

        // 修复音效滑块
        if (optionsTabManager.sfxSlider != null)
        {
            FixSlider(optionsTabManager.sfxSlider, "音效音量");
        }

        // 修复灵敏度滑块X
        if (optionsTabManager.sensitivitySliderX != null)
        {
            FixSlider(optionsTabManager.sensitivitySliderX, "灵敏度X");
        }

        // 修复灵敏度滑块Y
        if (optionsTabManager.sensitivitySliderY != null)
        {
            FixSlider(optionsTabManager.sensitivitySliderY, "灵敏度Y");
        }

        // 修复瞄准灵敏度滑块
        if (optionsTabManager.aimSensitivitySlider != null)
        {
            FixSlider(optionsTabManager.aimSensitivitySlider, "瞄准灵敏度");
        }
    }

    /// <summary>
    /// 修复单个Slider控件
    /// </summary>
    private void FixSlider(Slider slider, string sliderName)
    {
        if (slider == null)
        {
            return;
        }

        Debug.Log($"修复Slider: {sliderName}");
        // 确保Slider可交互
        slider.interactable = true;
        // 修复RectTransform
        RectTransform sliderRect = slider.GetComponent<RectTransform>();
        if (sliderRect != null)
        {
            // 设置合理的尺寸
            sliderRect.sizeDelta = new Vector2(200, 20);
            // 确保锚点正确
            sliderRect.anchorMin = new Vector2(0.5f, 0.5f);
            sliderRect.anchorMax = new Vector2(0.5f, 0.5f);
            sliderRect.pivot = new Vector2(0.5f, 0.5f);
        }

        // 修复子对象结构
        FixSliderChildObjects(slider);
    }

    /// <summary>
    /// 修复Slider的子对象结构
    /// </summary>
    private void FixSliderChildObjects(Slider slider)
    {
        RectTransform sliderRect = slider.GetComponent<RectTransform>();
        if (sliderRect == null)
        {
            return;
        }

        // 确保有Background子对象
        Transform backgroundTransform = sliderRect.Find("Background");
        if (backgroundTransform == null)
        {
            GameObject background = new GameObject("Background");
            background.transform.SetParent(sliderRect, false);
            backgroundTransform = background.transform;
        }

        RectTransform backgroundRect = backgroundTransform.GetComponent<RectTransform>();
        if (backgroundRect == null)
        {
            backgroundRect = backgroundTransform.gameObject.AddComponent<RectTransform>();
        }

        // 设置Background
        backgroundRect.anchorMin = Vector2.zero;
        backgroundRect.anchorMax = Vector2.one;
        backgroundRect.sizeDelta = Vector2.zero;
        backgroundRect.anchoredPosition = Vector2.zero;
        Image backgroundImage = backgroundTransform.GetComponent<Image>();
        if (backgroundImage == null)
        {
            backgroundImage = backgroundTransform.gameObject.AddComponent<Image>();
        }

        backgroundImage.color = new Color(0.2f, 0.2f, 0.2f, 0.8f);
        // 确保有Fill Area子对象
        Transform fillAreaTransform = sliderRect.Find("Fill Area");
        if (fillAreaTransform == null)
        {
            GameObject fillArea = new GameObject("Fill Area");
            fillArea.transform.SetParent(sliderRect, false);
            fillAreaTransform = fillArea.transform;
        }

        RectTransform fillAreaRect = fillAreaTransform.GetComponent<RectTransform>();
        if (fillAreaRect == null)
        {
            fillAreaRect = fillAreaTransform.gameObject.AddComponent<RectTransform>();
        }

        // 设置Fill Area
        fillAreaRect.anchorMin = new Vector2(0, 0.25f);
        fillAreaRect.anchorMax = new Vector2(1, 0.75f);
        fillAreaRect.sizeDelta = Vector2.zero;
        fillAreaRect.anchoredPosition = Vector2.zero;
        // 确保Fill Area有Fill子对象
        Transform fillTransform = fillAreaTransform.Find("Fill");
        if (fillTransform == null)
        {
            GameObject fill = new GameObject("Fill");
            fill.transform.SetParent(fillAreaTransform, false);
            fillTransform = fill.transform;
        }

        RectTransform fillRect = fillTransform.GetComponent<RectTransform>();
        if (fillRect == null)
        {
            fillRect = fillTransform.gameObject.AddComponent<RectTransform>();
        }

        // 设置Fill
        fillRect.anchorMin = Vector2.zero;
        fillRect.anchorMax = new Vector2(0, 1);
        fillRect.sizeDelta = Vector2.zero;
        fillRect.anchoredPosition = Vector2.zero;
        Image fillImage = fillTransform.GetComponent<Image>();
        if (fillImage == null)
        {
            fillImage = fillTransform.gameObject.AddComponent<Image>();
        }

        fillImage.color = new Color(0.2f, 0.6f, 1f, 0.8f);
        // 设置Slider的fillRect引用
        slider.fillRect = fillRect;
        // 确保有Handle Slide Area子对象
        Transform handleAreaTransform = sliderRect.Find("Handle Slide Area");
        if (handleAreaTransform == null)
        {
            GameObject handleArea = new GameObject("Handle Slide Area");
            handleArea.transform.SetParent(sliderRect, false);
            handleAreaTransform = handleArea.transform;
        }

        RectTransform handleAreaRect = handleAreaTransform.GetComponent<RectTransform>();
        if (handleAreaRect == null)
        {
            handleAreaRect = handleAreaTransform.gameObject.AddComponent<RectTransform>();
        }

        // 设置Handle Slide Area
        handleAreaRect.anchorMin = Vector2.zero;
        handleAreaRect.anchorMax = Vector2.one;
        handleAreaRect.sizeDelta = Vector2.zero;
        handleAreaRect.anchoredPosition = Vector2.zero;
        // 确保Handle Slide Area有Handle子对象
        Transform handleTransform = handleAreaTransform.Find("Handle");
        if (handleTransform == null)
        {
            GameObject handle = new GameObject("Handle");
            handle.transform.SetParent(handleAreaTransform, false);
            handleTransform = handle.transform;
        }

        RectTransform handleRect = handleTransform.GetComponent<RectTransform>();
        if (handleRect == null)
        {
            handleRect = handleTransform.gameObject.AddComponent<RectTransform>();
        }

        // 设置Handle
        handleRect.anchorMin = new Vector2(0, 0.5f);
        handleRect.anchorMax = new Vector2(0, 0.5f);
        handleRect.sizeDelta = new Vector2(20, 0);
        handleRect.anchoredPosition = Vector2.zero;
        Image handleImage = handleTransform.GetComponent<Image>();
        if (handleImage == null)
        {
            handleImage = handleTransform.gameObject.AddComponent<Image>();
        }

        handleImage.color = new Color(0.9f, 0.9f, 0.9f, 1f);
        // 设置Slider的handleRect引用
        slider.handleRect = handleRect;
    }

    /// <summary>
    /// 修复所有Toggle控件
    /// </summary>
    private void FixToggles()
    {
        Debug.Log("修复Toggle控件...");
        // 修复全屏Toggle
        if (optionsTabManager.fullscreenToggle != null)
        {
            FixToggle(optionsTabManager.fullscreenToggle, "全屏");
        }

        // 修复反转Y轴Toggle
        if (optionsTabManager.invertYToggle != null)
        {
            FixToggle(optionsTabManager.invertYToggle, "反转Y轴");
        }
    }

    /// <summary>
    /// 修复单个Toggle控件
    /// </summary>
    private void FixToggle(Toggle toggle, string toggleName)
    {
        if (toggle == null)
        {
            return;
        }

        Debug.Log($"修复Toggle: {toggleName}");
        // 确保Toggle可交互
        toggle.interactable = true;
        // 修复RectTransform
        RectTransform toggleRect = toggle.GetComponent<RectTransform>();
        if (toggleRect != null)
        {
            // 设置合理的尺寸
            toggleRect.sizeDelta = new Vector2(200, 30);
            // 确保锚点正确
            toggleRect.anchorMin = new Vector2(0.5f, 0.5f);
            toggleRect.anchorMax = new Vector2(0.5f, 0.5f);
            toggleRect.pivot = new Vector2(0.5f, 0.5f);
        }

        // 修复Toggle的背景
        Image toggleBackground = toggle.GetComponent<Image>();
        if (toggleBackground == null)
        {
            toggleBackground = toggle.gameObject.AddComponent<Image>();
        }

        toggleBackground.color = new Color(0.1f, 0.1f, 0.1f, 0.8f);
        // 确保有Checkmark子对象
        Transform checkmarkTransform = toggle.transform.Find("Checkmark");
        if (checkmarkTransform == null)
        {
            GameObject checkmark = new GameObject("Checkmark");
            checkmark.transform.SetParent(toggle.transform, false);
            checkmarkTransform = checkmark.transform;
        }

        RectTransform checkmarkRect = checkmarkTransform.GetComponent<RectTransform>();
        if (checkmarkRect == null)
        {
            checkmarkRect = checkmarkTransform.gameObject.AddComponent<RectTransform>();
        }

        // 设置Checkmark
        checkmarkRect.anchorMin = new Vector2(0.1f, 0.1f);
        checkmarkRect.anchorMax = new Vector2(0.9f, 0.9f);
        checkmarkRect.sizeDelta = Vector2.zero;
        checkmarkRect.anchoredPosition = Vector2.zero;
        Image checkmarkImage = checkmarkTransform.GetComponent<Image>();
        if (checkmarkImage == null)
        {
            checkmarkImage = checkmarkTransform.gameObject.AddComponent<Image>();
        }

        checkmarkImage.color = new Color(0.2f, 0.8f, 0.2f, 1f);
        // 设置Toggle的checkmark引用
        toggle.graphic = checkmarkImage;
    }

    /// <summary>
    /// 修复布局
    /// </summary>
    private void FixLayout()
    {
        Debug.Log("修复布局...");
        // 修复音频面板布局
        if (optionsTabManager.panelAudio != null)
        {
            FixPanelLayout(optionsTabManager.panelAudio);
        }

        // 修复显示面板布局
        if (optionsTabManager.panelDisplay != null)
        {
            FixPanelLayout(optionsTabManager.panelDisplay);
        }

        // 修复游戏面板布局
        if (optionsTabManager.panelGameplay != null)
        {
            FixPanelLayout(optionsTabManager.panelGameplay);
        }
    }

    /// <summary>
    /// 修复面板布局
    /// </summary>
    private void FixPanelLayout(GameObject panel)
    {
        if (panel == null)
        {
            return;
        }

        // 确保有RectTransform
        RectTransform panelRect = panel.GetComponent<RectTransform>();
        if (panelRect == null)
        {
            panelRect = panel.AddComponent<RectTransform>();
        }

        // 设置面板尺寸
        panelRect.sizeDelta = new Vector2(800, 600);
        // 添加垂直布局组
        VerticalLayoutGroup layoutGroup = panel.GetComponent<VerticalLayoutGroup>();
        if (layoutGroup == null)
        {
            layoutGroup = panel.AddComponent<VerticalLayoutGroup>();
        }

        // 设置布局参数
        layoutGroup.childAlignment = TextAnchor.UpperCenter;
        layoutGroup.childControlWidth = true;
        layoutGroup.childControlHeight = true;
        layoutGroup.childForceExpandWidth = true;
        layoutGroup.childForceExpandHeight = false;
        layoutGroup.spacing = 20;
        layoutGroup.padding = new RectOffset(20, 20, 20, 20);
    }

    /// <summary>
    /// 在编辑器中测试修复
    /// </summary>
    [ContextMenu("修复所有控件")]
    public void FixAllControlsContextMenu()
    {
        FixAllControls();
    }
}
