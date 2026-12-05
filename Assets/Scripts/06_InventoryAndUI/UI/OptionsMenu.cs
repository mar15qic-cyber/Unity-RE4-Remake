using UnityEngine;
using UnityEngine.UI;
using System.Collections;
using System.Collections.Generic;

/// <summary>
/// 选项菜单：音量/画面/操作说明
/// 可被标题菜单和暂停菜单复用
/// </summary>
public class OptionsMenu : MonoBehaviour
{
    [Header("统一视觉主题")]
    public UIVisualTheme visualTheme;
    [Header("面板引用")]
    public GameObject panel;
    public CanvasGroup canvasGroup;
    [Header("音量")]
    public Slider bgmSlider;
    public Slider sfxSlider;
    public Text bgmValueText;
    public Text sfxValueText;
    [Header("画面")]
    public Toggle fullscreenToggle;
    public Dropdown resolutionDropdown;
    public Text resolutionLabel;
    [Header("操作说明")]
    public Text controlsText;
    [Header("按钮")]
    public Button backButton;
    /// <summary>留空时会在本对象上自动补齐。优先复用完整的音量、画面和操控设置页面；留空时会在本对象上自动补齐。</summary>
    [Header("三分页设置页面")]
    [Tooltip("优先复用完整的音量、画面和操控设置页面；留空时会在本对象上自动补齐。")]
    public OptionsTabManager enhancedMenu;
    public bool useEnhancedMenu = true;
    /// <summary>设置页签、返回、恢复默认、瞄准模式及按键绑定按钮。</summary>
    [Header("统一视觉素材")]
    [Tooltip("设置页签、返回、恢复默认、瞄准模式及按键绑定按钮")]
    public Sprite buttonSprite;
    /// <summary>音量和镜头灵敏度滑块轨道。</summary>
    [Tooltip("音量和镜头灵敏度滑块轨道")]
    public Sprite sliderTrackSprite;
    /// <summary>音量和镜头灵敏度滑块方块。</summary>
    [Tooltip("音量和镜头灵敏度滑块方块")]
    public Sprite sliderKnobSprite;
    /// <summary>声音开启状态的图标。音量大于零时显示。</summary>
    [Tooltip("音量大于零时显示")]
    public Sprite soundOnIcon;
    /// <summary>声音关闭状态的图标。音量等于零时显示。</summary>
    [Tooltip("音量等于零时显示")]
    public Sprite soundOffIcon;
    /// <summary>勾选框启用状态的图片。勾选项启用时显示。</summary>
    [Tooltip("勾选项启用时显示")]
    public Sprite tickBoxOnSprite;
    /// <summary>勾选框关闭状态的图片。勾选项关闭时显示。</summary>
    [Tooltip("勾选项关闭时显示")]
    public Sprite tickBoxOffSprite;
    /// <summary>关闭选项菜单后的回调</summary>
    [HideInInspector]
    public System.Action onClosed;
    private Resolution[] availableResolutions;
    /// <summary>界面淡入淡出的持续时间。</summary>
    private float fadeDuration = 0.25f;
    private bool initialized;
    private bool isVisible;
    private bool hiding;
    private IAudioVolumeService volumeService;
    void Awake()
    {
        TryBindAudioService();
        Initialize();
    }

    void Start()
    {
        TryBindAudioService();
        Initialize();
        if (!isVisible)
        {
            HideImmediate();
        }
    }

    void Initialize()
    {
        if (initialized)
        {
            return;
        }

        initialized = true;
        if (panel == null)
        {
            panel = gameObject;
        }

        if (canvasGroup == null && panel != null)
        {
            canvasGroup = panel.GetComponent<CanvasGroup>();
        }

        if (canvasGroup == null && panel != null)
        {
            canvasGroup = panel.AddComponent<CanvasGroup>();
        }

        // 初始化音量滑块
        LoadVolumeSettings();
        // 初始化画面设置
        LoadDisplaySettings();
        // 初始化操作说明
        LoadControlsText();
        // 绑定事件
        if (bgmSlider != null)
        {
            bgmSlider.onValueChanged.AddListener(OnBgmChanged);
        }

        if (sfxSlider != null)
        {
            sfxSlider.onValueChanged.AddListener(OnSfxChanged);
        }

        if (fullscreenToggle != null)
        {
            fullscreenToggle.onValueChanged.AddListener(OnFullscreenToggled);
        }

        if (resolutionDropdown != null)
        {
            resolutionDropdown.onValueChanged.AddListener(OnResolutionChanged);
        }

        if (backButton != null)
        {
            backButton.onClick.AddListener(Hide);
        }
    }

    void Update()
    {
        if (volumeService == null)
        {
            TryBindAudioService();
        }

        if (panel == null || !panel.activeSelf)
        {
            return;
        }

        if (enhancedMenu != null && enhancedMenu.enabled)
        {
            return;
        }

        // 按 ESC 或 Backspace 返回
        if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.Backspace))
        {
            Hide();
        }
    }

    private void TryBindAudioService()
    {
        if (AudioManager.HasInstance)
        {
            volumeService = AudioManager.Instance as IAudioVolumeService;
        }
        else
        {
            volumeService = null;
        }
    }

    /// <summary>显示选项菜单</summary>
    public void Show()
    {
        bool wasVisible = isVisible && !hiding;
        Initialize();
        if (panel == null)
        {
            return;
        }

        isVisible = true;
        hiding = false;

        panel.transform.SetAsLastSibling();
        RectTransform panelRect = panel.GetComponent<RectTransform>();
        if (panelRect != null)
        {
            panelRect.localScale = Vector3.one;
        }

        if (useEnhancedMenu && EnsureEnhancedMenu())
        {
            enhancedMenu.Show();
            return;
        }

        panel.SetActive(true);
        if (!wasVisible)
        {
            AudioManager.PlayInterface(AudioEventNames.UISettingsOpen);
        }
        LoadVolumeSettings();
        LoadDisplaySettings();
        StopAllCoroutines();
        StartCoroutine(FadeIn());
    }

    /// <summary>隐藏选项菜单</summary>
    public void Hide()
    {
        if (hiding || !isVisible)
        {
            return;
        }

        if (enhancedMenu != null && enhancedMenu.gameObject.activeSelf)
        {
            enhancedMenu.Hide();
            return;
        }

        isVisible = false;
        hiding = true;
        AudioManager.PlayInterface(AudioEventNames.UISettingsCancel);
        // 保存设置
        SaveAllSettings();
        if (!isActiveAndEnabled)
        {
            FinishHide();
            return;
        }

        StopAllCoroutines();
        StartCoroutine(FadeOut());
    }

    IEnumerator FadeIn()
    {
        if (canvasGroup == null)
        {
            yield break;
        }

        float elapsed = 0f;
        canvasGroup.alpha = 0f;
        canvasGroup.interactable = true;
        canvasGroup.blocksRaycasts = true;
        while (elapsed < fadeDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = elapsed / fadeDuration;
            t = 1f - Mathf.Pow(1f - t, 3f);
            canvasGroup.alpha = Mathf.Lerp(0f, 1f, t);
            yield return null;
        }

        canvasGroup.alpha = 1f;
    }

    IEnumerator FadeOut()
    {
        if (canvasGroup == null)
        {
            FinishHide();
            yield break;
        }

        float elapsed = 0f;
        canvasGroup.interactable = false;
        canvasGroup.blocksRaycasts = false;
        while (elapsed < fadeDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = elapsed / fadeDuration;
            t = 1f - Mathf.Pow(1f - t, 3f);
            canvasGroup.alpha = Mathf.Lerp(1f, 0f, t);
            yield return null;
        }

        FinishHide();
    }

    void FinishHide()
    {
        if (panel != null)
        {
            panel.SetActive(false);
        }

        hiding = false;
        global::System.Action receiverValue2 = onClosed;
        if (!global::System.Object.ReferenceEquals(receiverValue2, null))
        {
            receiverValue2.Invoke();
        }
    }

    bool EnsureEnhancedMenu()
    {
        if (enhancedMenu == null)
        {
            enhancedMenu = GetComponent<OptionsTabManager>();
        }

        if (enhancedMenu == null)
        {
            enhancedMenu = gameObject.AddComponent<OptionsTabManager>();
        }

        if (enhancedMenu == null)
        {
            return false;
        }

        enhancedMenu.visualTheme = visualTheme;
        // 赋值前保存的目标留空时会在本对象上自动补齐。
        global::OptionsTabManager assignmentReceiver3 = enhancedMenu;
        if (panel != null)
        {
            assignmentReceiver3.panelRoot = panel;
        }
        else
        {
            assignmentReceiver3.panelRoot = gameObject;
        }

        enhancedMenu.canvasGroup = canvasGroup;
        if (buttonSprite != null)
        {
            enhancedMenu.buttonSprite = buttonSprite;
        }

        if (sliderTrackSprite != null)
        {
            enhancedMenu.sliderTrackSprite = sliderTrackSprite;
        }

        if (sliderKnobSprite != null)
        {
            enhancedMenu.sliderKnobSprite = sliderKnobSprite;
        }

        if (soundOnIcon != null)
        {
            enhancedMenu.soundOnIcon = soundOnIcon;
        }

        if (soundOffIcon != null)
        {
            enhancedMenu.soundOffIcon = soundOffIcon;
        }

        if (tickBoxOnSprite != null)
        {
            enhancedMenu.tickBoxOnSprite = tickBoxOnSprite;
        }

        if (tickBoxOffSprite != null)
        {
            enhancedMenu.tickBoxOffSprite = tickBoxOffSprite;
        }

        UIThemeBinder themeBinder = GetComponentInParent<UIThemeBinder>();
        if (themeBinder != null && themeBinder.theme != null)
        {
            UIVisualTheme theme = themeBinder.theme;
            if (enhancedMenu.panelSprite == null)
            {
                enhancedMenu.panelSprite = theme.panelBackground;
            }

            if (enhancedMenu.rowSprite == null)
            {
                enhancedMenu.rowSprite = theme.buttonNormal;
            }

            if (enhancedMenu.buttonSprite == null && buttonSprite == null)
            {
                enhancedMenu.buttonSprite = theme.buttonHighlighted;
            }
        }

        enhancedMenu.onClosed = OnEnhancedMenuClosed;
        return true;
    }

    void OnEnhancedMenuClosed()
    {
        isVisible = false;
        hiding = false;
        global::System.Action receiverValue5 = onClosed;
        if (!global::System.Object.ReferenceEquals(receiverValue5, null))
        {
            receiverValue5.Invoke();
        }
    }

    void HideImmediate()
    {
        if (canvasGroup != null)
        {
            canvasGroup.alpha = 0f;
            canvasGroup.interactable = false;
            canvasGroup.blocksRaycasts = false;
        }

        if (panel != null)
        {
            panel.SetActive(false);
        }
    }

#region ===== 音量设置 =====
    void LoadVolumeSettings()
    {
        TryBindAudioService();
        float bgm;
        if (volumeService != null)
        {
            bgm = volumeService.GetCategoryVolume(AudioCategory.BGM);
        }
        else
        {
            bgm = 0.8f;
        }

        float sfx;
        if (volumeService != null)
        {
            sfx = volumeService.GetCategoryVolume(AudioCategory.SFX);
        }
        else
        {
            sfx = 1f;
        }

        if (bgmSlider != null)
        {
            bgmSlider.SetValueWithoutNotify(bgm);
        }

        if (sfxSlider != null)
        {
            sfxSlider.SetValueWithoutNotify(sfx);
        }

        UpdateVolumeTexts(bgm, sfx);
    }

    void OnBgmChanged(float value)
    {
        TryBindAudioService();
        global::IAudioVolumeService receiverValue8 = volumeService;
        if (!global::System.Object.ReferenceEquals(receiverValue8, null))
        {
            receiverValue8.SetCategoryVolume(AudioCategory.BGM, value);
        }

        float argumentValue10 = value;
        float selectedValue9;
        if (sfxSlider != null)
        {
            selectedValue9 = sfxSlider.value;
        }
        else
        {
            selectedValue9 = 1f;
        }

        UpdateVolumeTexts(argumentValue10, selectedValue9);
    }

    void OnSfxChanged(float value)
    {
        TryBindAudioService();
        global::IAudioVolumeService receiverValue11 = volumeService;
        if (!global::System.Object.ReferenceEquals(receiverValue11, null))
        {
            receiverValue11.SetCategoryVolume(AudioCategory.SFX, value);
        }

        float selectedValue12;
        if (bgmSlider != null)
        {
            selectedValue12 = bgmSlider.value;
        }
        else
        {
            selectedValue12 = 0.8f;
        }

        UpdateVolumeTexts(selectedValue12, value);
    }

    void UpdateVolumeTexts(float bgm, float sfx)
    {
        if (bgmValueText != null)
        {
            bgmValueText.text = Mathf.RoundToInt(bgm * 100) + "";
        }

        if (sfxValueText != null)
        {
            sfxValueText.text = Mathf.RoundToInt(sfx * 100) + "";
        }
    }

#endregion
#region ===== 画面设置 =====
    void LoadDisplaySettings()
    {
        // 全屏
        bool isFull = GameSettingsData.ReadInteger("Fullscreen", 1) == 1;
        if (fullscreenToggle != null)
        {
            fullscreenToggle.SetIsOnWithoutNotify(isFull);
        }

        SettingsApplicationAdapter.ApplyFullScreen(isFull);
        // 分辨率
        availableResolutions = new List<Resolution>(Screen.resolutions).ToArray();
        if (resolutionDropdown != null)
        {
            resolutionDropdown.ClearOptions();
            List<string> options = new List<string>();
            int currentIndex = 0;
            for (int i = 0; i < availableResolutions.Length; i++)
            {
                var r = availableResolutions[i];
                string leftOperand14 = r.width + " x " + r.height;
                // 分支选出的轮次目标整数的返回结果。
                string selectedValue13;
                if (r.refreshRateRatio.value > 0)
                {
                    selectedValue13 = " (" + Mathf.RoundToInt((float)r.refreshRateRatio.value) + "Hz)";
                }
                else
                {
                    selectedValue13 = "";
                }

                string label = leftOperand14 + (selectedValue13);
                options.Add(label);
                if (r.width == Screen.currentResolution.width && r.height == Screen.currentResolution.height)
                {
                    currentIndex = i;
                }
            }

            resolutionDropdown.AddOptions(options);
            resolutionDropdown.SetValueWithoutNotify(currentIndex);
        }
    }

    void OnFullscreenToggled(bool isFull)
    {
        SettingsApplicationAdapter.ModifyFullScreen(isFull);
    }

    void OnResolutionChanged(int index)
    {
        if (availableResolutions == null || index >= availableResolutions.Length)
        {
            return;
        }

        var res = availableResolutions[index];
        SettingsApplicationAdapter.ModifyResolution(res.width, res.height, Screen.fullScreen, true);
    }

#endregion
#region ===== 操作说明 =====
    void LoadControlsText()
    {
        if (controlsText == null)
        {
            return;
        }

        controlsText.text = "WASD —— 移动\n" + "鼠标右键(按住) —— 瞄准\n" + "鼠标左键 —— 射击\n" + "LeftShift(按住) —— 跑步\n" + "R —— 换弹\n" + "F —— 近战攻击\n" + "ESC —— 暂停";
    }

#endregion
#region ===== 持久化 =====
    void SaveAllSettings()
    {
        global::IAudioVolumeService receiverValue15 = volumeService;
        if (!global::System.Object.ReferenceEquals(receiverValue15, null))
        {
            receiverValue15.SaveVolumeSettings();
        }

        GameSettingsData.SaveValue();
    }
#endregion
}
