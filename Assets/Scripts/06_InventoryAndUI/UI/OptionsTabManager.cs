using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 标题与局内选项面板部门总控门面：负责面板生命周期、淡入淡出、页签调度，
/// 并将视图构建与音量/画面/操控业务下发给各自子模块执行。
/// </summary>
public class OptionsTabManager : MonoBehaviour
{
    /// <summary>界面视觉主题配置。</summary>
    [Header("统一视觉主题")]
    public UIVisualTheme visualTheme;

    /// <summary>面板根节点。</summary>
    [Header("基础引用")]
    public GameObject panelRoot;
    /// <summary>画布组。</summary>
    public CanvasGroup canvasGroup;
    /// <summary>输入动作资源。</summary>
    public InputActionAsset inputActionAsset;

    /// <summary>面板背景精灵图。</summary>
    [Header("可替换视觉素材")]
    public Sprite panelSprite;
    /// <summary>行背景精灵图。</summary>
    public Sprite rowSprite;
    /// <summary>界面字体。</summary>
    public Font interfaceFont;
    /// <summary>叠加遮罩颜色。</summary>
    public Color overlayColor = new Color(0f, 0f, 0f, 0.78f);
    /// <summary>面板主颜色。</summary>
    public Color panelColor = new Color(0.035f, 0.035f, 0.035f, 0.9f);
    /// <summary>选中高亮颜色。</summary>
    public Color selectedColor = new Color(0.72f, 0.72f, 0.68f, 0.42f);
    /// <summary>强调色。</summary>
    public Color accentColor = new Color(0.72f, 0.08f, 0.06f, 1f);

    /// <summary>按钮悬停样式图片。</summary>
    [Header("按钮素材")]
    [Tooltip("按钮悬停样式图片")]
    public Sprite buttonSprite;
    /// <summary>勾选框开启图片。</summary>
    [Tooltip("勾选框启用图片")]
    public Sprite tickBoxOnSprite;
    /// <summary>勾选框关闭图片。</summary>
    [Tooltip("勾选框关闭图片")]
    public Sprite tickBoxOffSprite;

    /// <summary>滑块轨道图片。</summary>
    [Header("滑块素材")]
    [Tooltip("滑块轨道图片")]
    public Sprite sliderTrackSprite;
    /// <summary>滑块拖动方块图片。</summary>
    [Tooltip("滑块拖动方块图片")]
    public Sprite sliderKnobSprite;

    /// <summary>声音开启图标。</summary>
    [Header("音量图标")]
    [Tooltip("音量大于零时显示的图标")]
    public Sprite soundOnIcon;
    /// <summary>声音关闭图标。</summary>
    [Tooltip("音量为零时显示的图标")]
    public Sprite soundOffIcon;

    /// <summary>可扩展按键绑定配置清单。</summary>
    [Header("可扩展按键绑定配置")]
    [Tooltip("在检视面板中增加或修改按键绑定项")]
    public List<BindingConfig> bindingConfigs = new List<BindingConfig>();

    /// <summary>旧版场景兼容引用：背景音乐滑块。</summary>
    [Header("旧版场景兼容引用")]
    [HideInInspector]
    public Slider bgmSlider;
    /// <summary>旧版场景兼容引用：音效滑块。</summary>
    [HideInInspector]
    public Slider sfxSlider;
    /// <summary>旧版场景兼容引用：横向灵敏度滑块。</summary>
    [HideInInspector]
    public Slider sensitivitySliderX;
    /// <summary>旧版场景兼容引用：纵向灵敏度滑块。</summary>
    [HideInInspector]
    public Slider sensitivitySliderY;
    /// <summary>旧版场景兼容引用：瞄准灵敏度滑块。</summary>
    [HideInInspector]
    public Slider aimSensitivitySlider;
    /// <summary>旧版场景兼容引用：音量面板。</summary>
    [HideInInspector]
    public GameObject panelAudio;
    /// <summary>旧版场景兼容引用：画面面板。</summary>
    [HideInInspector]
    public GameObject panelDisplay;
    /// <summary>旧版场景兼容引用：操控面板。</summary>
    [HideInInspector]
    public GameObject panelGameplay;
    /// <summary>关闭面板时的回调通知。</summary>
    [HideInInspector]
    public Action onClosed;
    /// <summary>由上层 UI 控制器注入的状态查询，用于解耦与 GameUIManager 的直接引用。</summary>
    internal Func<bool> isManagedByGameUI;
    /// <summary>旧版场景兼容引用：全屏开关。</summary>
    [HideInInspector]
    public Toggle fullscreenToggle;
    /// <summary>旧版场景兼容引用：纵轴反转开关。</summary>
    [HideInInspector]
    public Toggle invertYToggle;

    /// <summary>按键绑定配置数据结构。</summary>
    [Serializable]
    public class BindingConfig
    {
        /// <summary>显示名称。</summary>
        public string displayName = "新按键";
        /// <summary>输入动作名称。</summary>
        public string actionName = "";
        /// <summary>组合绑定部件名。</summary>
        public string compositePart = "";
        /// <summary>悬停说明正文。</summary>
        public string description = "点击当前按键后，再按下新的键即可完成绑定；按退出键可取消。";
        /// <summary>是否允许重绑定。</summary>
        public bool allowRebind = true;
        /// <summary>是否允许键盘按键。</summary>
        public bool allowKeyboard = true;
        /// <summary>是否允许鼠标按键。</summary>
        public bool allowMouse = true;
    }

    private readonly OptionsViewReferences view = new OptionsViewReferences();
    private OptionsUIBuilder uiBuilder;
    private OptionsVolumeDisplayModule volumeDisplayModule;
    private OptionsControlsRebindModule controlsRebindModule;

    private int currentTab;
    private bool initialized;
    private bool hiding;
    private bool showRequested;
    private bool restoringDefaults;
    private GameObject focusedSettingRow;
    private float fadeDuration = 0.2f;

    /// <summary>设置界面当前是否处于打开且未关闭状态。</summary>
    public bool IsOpen
    {
        get { return initialized && panelRoot != null && panelRoot.activeSelf && !hiding; }
    }

    /// <summary>当前是否正在等待按键重绑定输入。</summary>
    public bool IsRebinding
    {
        get
        {
            if (controlsRebindModule == null)
            {
                return false;
            }

            return controlsRebindModule.IsRebinding;
        }
    }

    /// <summary>本帧是否应屏蔽退格/ESC 关闭（正在重绑定或刚通过 ESC 取消重绑定）。</summary>
    public bool ShouldSuppressEscapeThisFrame
    {
        get
        {
            if (controlsRebindModule == null)
            {
                return false;
            }

            return controlsRebindModule.ShouldSuppressEscapeThisFrame;
        }
    }

    void Start()
    {
        EnsureModules();
        volumeDisplayModule.TryBindAudioService();
        Initialize();
        if (!showRequested)
        {
            panelRoot.SetActive(false);
        }
    }

    void Update()
    {
        if (!initialized || panelRoot == null || !panelRoot.activeSelf || hiding)
        {
            return;
        }

        // 重新绑定期间及刚通过退出键取消重绑定的同一帧，禁止所有页签快捷键和关闭操作。
        if (ShouldSuppressEscapeThisFrame)
        {
            return;
        }

        Keyboard keyboard = Keyboard.current;
        if (keyboard == null)
        {
            return;
        }

        bool managedByGameUI = false;
        if (isManagedByGameUI != null)
        {
            managedByGameUI = isManagedByGameUI();
        }
        bool escapePressed = !managedByGameUI && keyboard.escapeKey.wasPressedThisFrame;
        bool backspacePressed = keyboard.backspaceKey.wasPressedThisFrame;
        if (escapePressed || backspacePressed)
        {
            Hide();
        }

        if (view.pages.Count > 0)
        {
            if (keyboard.qKey.wasPressedThisFrame)
            {
                SelectTab((currentTab + view.pages.Count - 1) % view.pages.Count);
            }
            else if (keyboard.eKey.wasPressedThisFrame)
            {
                SelectTab((currentTab + 1) % view.pages.Count);
            }
        }
    }

    void OnEnable()
    {
        EnsureModules();
        volumeDisplayModule.TryBindAudioService();
    }

    void OnDisable()
    {
        if (volumeDisplayModule != null)
        {
            volumeDisplayModule.UnbindAudioService();
        }

        if (controlsRebindModule != null)
        {
            controlsRebindModule.CancelRebinding();
        }
    }

    /// <summary>打开选项面板并加载最新设置。</summary>
    public void Show()
    {
        bool wasShowing = showRequested;
        showRequested = true;
        Initialize();
        if (panelRoot == null)
        {
            return;
        }

        hiding = false;
        panelRoot.SetActive(true);
        panelRoot.transform.SetAsLastSibling();

        RectTransform panelRect = panelRoot.GetComponent<RectTransform>();
        if (panelRect != null)
        {
            panelRect.localScale = Vector3.one;
        }

        LoadSettings();

        foreach (Toggle toggle in panelRoot.GetComponentsInChildren<Toggle>(true))
        {
            Transform label = toggle.transform.Find("开关状态");
            if (label != null)
            {
                Text labelText = label.GetComponent<Text>();
                if (toggle.isOn)
                {
                    labelText.text = "开启";
                }
                else
                {
                    labelText.text = "关闭";
                }
            }
        }

        focusedSettingRow = null;
        SelectTab(currentTab);
        StartCoroutine(FadeIn());
        if (!wasShowing)
        {
            AudioManager.PlayInterface(AudioEventNames.UISettingsOpen);
        }
    }

    /// <summary>保存设置并关闭选项面板。</summary>
    public void Hide()
    {
        if (!initialized || hiding || panelRoot == null || !panelRoot.activeSelf)
        {
            return;
        }

        hiding = true;
        showRequested = false;
        if (controlsRebindModule != null)
        {
            controlsRebindModule.CancelRebinding();
        }

        AudioManager.PlayInterface(AudioEventNames.UISettingsCancel);
        if (volumeDisplayModule != null)
        {
            volumeDisplayModule.SaveVolumeSettings();
        }

        GameSettingsData.SaveValue();
        StartCoroutine(FadeOut());
    }

    /// <summary>返回与标题设置页一致的最新默认按键绑定清单。</summary>
    public static List<BindingConfig> CreateDefaultBindingConfigs()
    {
        return OptionsControlsRebindModule.CreateDefaultBindingConfigs();
    }

    private void EnsureModules()
    {
        if (uiBuilder == null)
        {
            uiBuilder = new OptionsUIBuilder(this, view);
        }

        if (volumeDisplayModule == null)
        {
            volumeDisplayModule = new OptionsVolumeDisplayModule(this, view, PlaySettingAdjustment);
        }

        if (controlsRebindModule == null)
        {
            controlsRebindModule = new OptionsControlsRebindModule(
                this,
                view,
                PlaySettingAdjustment,
                () => hiding);
        }
    }

    private void Initialize()
    {
        if (initialized)
        {
            return;
        }

        initialized = true;
        EnsureModules();

        if (panelRoot == null)
        {
            panelRoot = gameObject;
        }

        if (canvasGroup == null)
        {
            canvasGroup = panelRoot.GetComponent<CanvasGroup>();
        }

        if (canvasGroup == null)
        {
            canvasGroup = panelRoot.AddComponent<CanvasGroup>();
        }

        if (interfaceFont == null)
        {
            interfaceFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        if (inputActionAsset == null)
        {
            inputActionAsset = controlsRebindModule.ResolveInputActionAssetFromPlayer();
#if UNITY_EDITOR
            if (inputActionAsset == null)
            {
                inputActionAsset = UnityEditor.AssetDatabase.LoadAssetAtPath<InputActionAsset>(
                    "Assets/Scripts/02_Player/Input/LeonInputActions.inputactions");
            }
#endif
        }

        // 如果检视面板未配置绑定列表，使用最新默认列表。
        if (bindingConfigs == null || bindingConfigs.Count == 0)
        {
            bindingConfigs = CreateDefaultBindingConfigs();
        }

        InputBindingPersistence.Load(inputActionAsset);
        if (visualTheme != null)
        {
            if (visualTheme.interfaceFont != null)
            {
                interfaceFont = visualTheme.interfaceFont;
            }

            panelColor = visualTheme.menuPanel;
            selectedColor = visualTheme.menuSelection;
            overlayColor = new Color(0.008f, 0.010f, 0.012f, 0.96f);
            accentColor = visualTheme.menuText;
            buttonSprite = null;
            rowSprite = null;
            panelSprite = null;
            sliderTrackSprite = null;
            sliderKnobSprite = null;
        }

        uiBuilder.BuildInterface(
            inputActionAsset,
            bindingConfigs,
            controlsRebindModule.FindBindingIndex,
            SelectTab,
            Hide,
            controlsRebindModule.SetAimMode,
            controlsRebindModule.BeginRebinding,
            FocusSettingRow);

        SyncLegacyCompatibilityReferences();

        MenuThemeApplier.Apply(panelRoot.transform, visualTheme);
        RefinedMenuStyle.ApplySet(panelRoot.transform, visualTheme);
        OriginalMenuPresentation.ApplySettings(panelRoot.transform, visualTheme);

        volumeDisplayModule.BindEvents();
        controlsRebindModule.BindEvents();
        view.restoreButton.onClick.AddListener(RestoreDefaults);
    }

    private void SyncLegacyCompatibilityReferences()
    {
        fullscreenToggle = view.fullscreenToggle;
        invertYToggle = view.invertYToggle;
        sensitivitySliderX = view.sensitivitySliderX;
        sensitivitySliderY = view.sensitivitySliderY;
        aimSensitivitySlider = view.aimSensitivitySlider;
    }

    private void LoadSettings()
    {
        volumeDisplayModule.LoadSettings();
        controlsRebindModule.LoadSettings();
        view.statusText.text = string.Empty;
    }

    private void RestoreDefaults()
    {
        restoringDefaults = true;
        try
        {
            ApplyDefaults();
        }
        finally
        {
            restoringDefaults = false;
        }

        AudioManager.PlayInterface(AudioEventNames.UISettingsConfirm);
    }

    private void ApplyDefaults()
    {
        if (currentTab == 0)
        {
            volumeDisplayModule.ApplyVolumeDefaults();
        }
        else if (currentTab == 1)
        {
            volumeDisplayModule.ApplyDisplayDefaults();
        }
        else
        {
            controlsRebindModule.ApplyControlsDefaults();
        }
    }

    private void SelectTab(int index)
    {
        if (view.pages.Count == 0)
        {
            return;
        }

        int nextTab = Mathf.Clamp(index, 0, view.pages.Count - 1);
        if (showRequested && !hiding && nextTab != currentTab)
        {
            focusedSettingRow = null;
            AudioManager.PlayInterface(AudioEventNames.UISettingsTab);
        }

        currentTab = nextTab;
        view.statusText.text = string.Empty;

        for (int i = 0; i < view.pages.Count; i++)
        {
            view.pages[i].SetActive(i == currentTab);

            if (i == currentTab)
            {
                view.tabTexts[i].color = Color.white;
                view.tabTexts[i].fontStyle = FontStyle.Bold;
            }
            else
            {
                view.tabTexts[i].color = new Color(1f, 1f, 1f, 0.52f);
                view.tabTexts[i].fontStyle = FontStyle.Normal;
            }

            view.tabButtons[i].image.color = Color.clear;
            Transform underline = view.tabButtons[i].transform.Find("行分隔");
            if (underline != null)
            {
                Image underlineImage = underline.GetComponent<Image>();
                if (i == currentTab)
                {
                    underlineImage.color = new Color(.88f, .86f, .80f, .9f);
                }
                else
                {
                    underlineImage.color = new Color(.64f, .65f, .59f, .15f);
                }
            }
        }

        if (currentTab == 0)
        {
            SetDescription("全局音量", "调节游戏中音乐、环境声、枪声和界面音效的总体音量。");
        }
        else if (currentTab == 1)
        {
            SetDescription("画面设置", "可调整分辨率、显示模式、画质、帧率、垂直同步、抗锯齿与图形接口。图形接口在下次启动时生效。");
        }
        else
        {
            SetDescription("操控选项", "可调整镜头灵敏度、纵轴方向、瞄准模式，并重新绑定全部操作按键。");
        }
    }

    private void SetDescription(string title, string body)
    {
        view.descriptionTitle.text = title;
        view.descriptionBody.text = body;
    }

    private void FocusSettingRow(GameObject row, string title, string body)
    {
        SetDescription(title, body);
        if (showRequested && !hiding && !IsRebinding && focusedSettingRow != row)
        {
            focusedSettingRow = row;
            AudioManager.PlayInterface(AudioEventNames.UISettingsHover);
        }
    }

    private void PlaySettingAdjustment()
    {
        if (showRequested && !hiding && !restoringDefaults)
        {
            AudioManager.PlayInterface(AudioEventNames.UISettingsAdjust);
        }
    }

    private IEnumerator FadeIn()
    {
        canvasGroup.interactable = true;
        canvasGroup.blocksRaycasts = true;
        float elapsed = 0f;
        while (elapsed < fadeDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            canvasGroup.alpha = Mathf.Clamp01(elapsed / fadeDuration);
            yield return null;
        }

        canvasGroup.alpha = 1f;
    }

    private IEnumerator FadeOut()
    {
        float elapsed = 0f;
        canvasGroup.interactable = false;
        canvasGroup.blocksRaycasts = false;
        float startAlpha = canvasGroup.alpha;
        while (elapsed < fadeDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            canvasGroup.alpha = Mathf.Lerp(startAlpha, 0f, elapsed / fadeDuration);
            yield return null;
        }

        canvasGroup.alpha = 1f;
        hiding = false;
        if (onClosed != null)
        {
            onClosed.Invoke();
        }

        panelRoot.SetActive(false);
    }
}
