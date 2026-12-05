using UnityEngine;
using UnityEngine.UI;
using System;
using System.Collections.Generic;

/// <summary>
/// 设置面板管理器
/// 管理图像、音频、控制、操作、游戏、语言、显示HUD、重置设置等子面板
/// </summary>
public class SettingsPanelManager : MonoBehaviour
{
    [Header("面板引用")]
    public GameObject settingsPanelRoot;
    public CanvasGroup settingsCanvasGroup;
    [Header("子面板")]
    public GameObject imageSettingsPanel;
    public GameObject audioSettingsPanel;
    public GameObject controlSettingsPanel;
    public GameObject gameplaySettingsPanel;
    public GameObject languageSettingsPanel;
    public GameObject hudSettingsPanel;
    [Header("导航按钮")]
    public Button imageButton;
    public Button audioButton;
    public Button controlButton;
    public Button gameplayButton;
    public Button languageButton;
    public Button hudButton;
    public Button resetButton;
    public Button backButton;
    [Header("导航按钮文本")]
    public Text imageButtonText;
    public Text audioButtonText;
    public Text controlButtonText;
    public Text gameplayButtonText;
    public Text languageButtonText;
    public Text hudButtonText;
    [Header("颜色设置")]
    public Color activeButtonColor = new Color(0.85f, 0.1f, 0.1f, 1f);
    public Color inactiveButtonColor = new Color(1f, 1f, 1f, 0.7f);
    [Header("确认对话框")]
    public GameObject confirmDialog;
    public Text confirmDialogTitle;
    public Text confirmDialogMessage;
    public Button confirmDialogYesButton;
    public Button confirmDialogNoButton;
    // 私有状态
    private int currentPanelIndex = -1;
    private List<GameObject> allPanels = new List<GameObject>();
    private List<Text> allButtonTexts = new List<Text>();
    private IAudioVolumeService volumeService;
    // 事件
    /// <summary>设置已关闭时的通知回调。</summary>
    public event Action OnSettingsClosed;
    /// <summary>设置重置时的通知回调。</summary>
    public event Action OnSettingsReset;
    void Start()
    {
        TryBindAudioService();
        InitializeSettings();
        SetupEventListeners();
        HideSettings();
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

    /// <summary>
    /// 初始化设置面板
    /// </summary>
    private void InitializeSettings()
    {
        // 收集所有子面板
        allPanels.Clear();
        if (imageSettingsPanel != null)
        {
            allPanels.Add(imageSettingsPanel);
        }

        if (audioSettingsPanel != null)
        {
            allPanels.Add(audioSettingsPanel);
        }

        if (controlSettingsPanel != null)
        {
            allPanels.Add(controlSettingsPanel);
        }

        if (gameplaySettingsPanel != null)
        {
            allPanels.Add(gameplaySettingsPanel);
        }

        if (languageSettingsPanel != null)
        {
            allPanels.Add(languageSettingsPanel);
        }

        if (hudSettingsPanel != null)
        {
            allPanels.Add(hudSettingsPanel);
        }

        // 收集所有按钮文本
        allButtonTexts.Clear();
        if (imageButtonText != null)
        {
            allButtonTexts.Add(imageButtonText);
        }

        if (audioButtonText != null)
        {
            allButtonTexts.Add(audioButtonText);
        }

        if (controlButtonText != null)
        {
            allButtonTexts.Add(controlButtonText);
        }

        if (gameplayButtonText != null)
        {
            allButtonTexts.Add(gameplayButtonText);
        }

        if (languageButtonText != null)
        {
            allButtonTexts.Add(languageButtonText);
        }

        if (hudButtonText != null)
        {
            allButtonTexts.Add(hudButtonText);
        }

        // 确保CanvasGroup存在
        if (settingsCanvasGroup == null && settingsPanelRoot != null)
        {
            settingsCanvasGroup = settingsPanelRoot.GetComponent<CanvasGroup>();
            if (settingsCanvasGroup == null)
            {
                settingsCanvasGroup = settingsPanelRoot.AddComponent<CanvasGroup>();
            }
        }

        // 隐藏确认对话框
        if (confirmDialog != null)
        {
            confirmDialog.SetActive(false);
        }
    }

    /// <summary>
    /// 设置事件监听器
    /// </summary>
    private void SetupEventListeners()
    {
        // 导航按钮
        if (imageButton != null)
        {
            imageButton.onClick.AddListener(() => ShowPanel(0));
        }

        if (audioButton != null)
        {
            audioButton.onClick.AddListener(() => ShowPanel(1));
        }

        if (controlButton != null)
        {
            controlButton.onClick.AddListener(() => ShowPanel(2));
        }

        if (gameplayButton != null)
        {
            gameplayButton.onClick.AddListener(() => ShowPanel(3));
        }

        if (languageButton != null)
        {
            languageButton.onClick.AddListener(() => ShowPanel(4));
        }

        if (hudButton != null)
        {
            hudButton.onClick.AddListener(() => ShowPanel(5));
        }

        // 功能按钮
        if (resetButton != null)
        {
            resetButton.onClick.AddListener(OnResetClicked);
        }

        if (backButton != null)
        {
            backButton.onClick.AddListener(HideSettings);
        }

        // 确认对话框按钮
        if (confirmDialogYesButton != null)
        {
            confirmDialogYesButton.onClick.AddListener(OnConfirmReset);
        }

        if (confirmDialogNoButton != null)
        {
            confirmDialogNoButton.onClick.AddListener(OnCancelReset);
        }
    }

    /// <summary>
    /// 显示设置面板
    /// </summary>
    public void ShowSettings()
    {
        if (settingsPanelRoot == null)
        {
            return;
        }

        settingsPanelRoot.SetActive(true);
        LoadAllSettings();
        ShowPanel(0); // 默认显示图像设置
        // 淡入动画
        StartCoroutine(FadeInSettings());
    }

    /// <summary>
    /// 隐藏设置面板
    /// </summary>
    public void HideSettings()
    {
        StartCoroutine(FadeOutSettings());
    }

    /// <summary>
    /// 显示指定子面板
    /// </summary>
    private void ShowPanel(int panelIndex)
    {
        if (panelIndex < 0 || panelIndex >= allPanels.Count)
        {
            return;
        }

        currentPanelIndex = panelIndex;
        // 隐藏所有面板
        for (int i = 0; i < allPanels.Count; i++)
        {
            if (allPanels[i] != null)
            {
                allPanels[i].SetActive(i == panelIndex);
            }
        }

        // 更新按钮颜色
        UpdateButtonColors(panelIndex);
        // 加载对应面板的设置
        LoadPanelSettings(panelIndex);
    }

    /// <summary>
    /// 更新按钮颜色
    /// </summary>
    private void UpdateButtonColors(int activeIndex)
    {
        for (int i = 0; i < allButtonTexts.Count; i++)
        {
            if (allButtonTexts[i] != null)
            {
                // 赋值前保存的目标全部按钮文字集合。
                global::UnityEngine.UI.Text assignmentReceiver2 = allButtonTexts[i];
                if ((i == activeIndex))
                {
                    assignmentReceiver2.color = activeButtonColor;
                }
                else
                {
                    assignmentReceiver2.color = inactiveButtonColor;
                }

                // 赋值前保存的目标全部按钮文字集合。
                global::UnityEngine.UI.Text assignmentReceiver4 = allButtonTexts[i];
                if ((i == activeIndex))
                {
                    assignmentReceiver4.fontStyle = FontStyle.Bold;
                }
                else
                {
                    assignmentReceiver4.fontStyle = FontStyle.Normal;
                }
            }
        }
    }

    /// <summary>
    /// 加载指定面板的设置
    /// </summary>
    private void LoadPanelSettings(int panelIndex)
    {
        switch (panelIndex)
        {
            case 0: // 图像设置
                LoadImageSettings();
                break;
            case 1: // 音频设置
                LoadAudioSettings();
                break;
            case 2: // 控制设置
                LoadControlSettings();
                break;
            case 3: // 游戏设置
                LoadGameplaySettings();
                break;
            case 4: // 语言设置
                LoadLanguageSettings();
                break;
            case 5: // HUD设置
                LoadHudSettings();
                break;
        }
    }

    /// <summary>
    /// 加载所有设置
    /// </summary>
    private void LoadAllSettings()
    {
        for (int i = 0; i < allPanels.Count; i++)
        {
            LoadPanelSettings(i);
        }
    }

#region ===== 各面板设置加载 =====
    private void LoadImageSettings()
    {
        // 图像设置加载逻辑
        Debug.Log("加载图像设置");
    }

    private void LoadAudioSettings()
    {
        // 音频设置加载逻辑
        Debug.Log("加载音频设置");
    }

    private void LoadControlSettings()
    {
        // 控制设置加载逻辑
        Debug.Log("加载控制设置");
    }

    private void LoadGameplaySettings()
    {
        // 游戏设置加载逻辑
        Debug.Log("加载游戏设置");
    }

    private void LoadLanguageSettings()
    {
        // 语言设置加载逻辑
        Debug.Log("加载语言设置");
    }

    private void LoadHudSettings()
    {
        // HUD设置加载逻辑
        Debug.Log("加载HUD设置");
    }

#endregion
#region ===== 重置设置 =====
    /// <summary>
    /// 重置按钮点击
    /// </summary>
    private void OnResetClicked()
    {
        if (confirmDialog != null)
        {
            if (confirmDialogTitle != null)
            {
                confirmDialogTitle.text = "重置设置";
            }

            if (confirmDialogMessage != null)
            {
                confirmDialogMessage.text = "确定要将所有设置恢复为默认值吗？";
            }

            confirmDialog.SetActive(true);
        }
    }

    /// <summary>
    /// 确认重置
    /// </summary>
    private void OnConfirmReset()
    {
        if (confirmDialog != null)
        {
            confirmDialog.SetActive(false);
        }

        ResetAllSettings();
        global::System.Action receiverValue6 = OnSettingsReset;
        if (!global::System.Object.ReferenceEquals(receiverValue6, null))
        {
            receiverValue6.Invoke();
        }
    }

    /// <summary>
    /// 取消重置
    /// </summary>
    private void OnCancelReset()
    {
        if (confirmDialog != null)
        {
            confirmDialog.SetActive(false);
        }
    }

    /// <summary>
    /// 重置所有设置
    /// </summary>
    private void ResetAllSettings()
    {
        TryBindAudioService();
        SettingsApplicationAdapter.ResetPreviousPanelSet(volumeService);
        // 重新加载当前面板设置
        if (currentPanelIndex >= 0)
        {
            LoadPanelSettings(currentPanelIndex);
        }
    }

#endregion
#region ===== 动画 =====
    /// <summary>
    /// 淡入设置面板
    /// </summary>
    private System.Collections.IEnumerator FadeInSettings()
    {
        if (settingsCanvasGroup == null)
        {
            yield break;
        }

        settingsCanvasGroup.alpha = 0f;
        settingsCanvasGroup.interactable = true;
        settingsCanvasGroup.blocksRaycasts = true;
        float elapsed = 0f;
        float duration = 0.3f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = elapsed / duration;
            t = t * t * (3f - 2f * t);
            settingsCanvasGroup.alpha = Mathf.Lerp(0f, 1f, t);
            yield return null;
        }

        settingsCanvasGroup.alpha = 1f;
    }

    /// <summary>
    /// 淡出设置面板
    /// </summary>
    private System.Collections.IEnumerator FadeOutSettings()
    {
        if (settingsCanvasGroup == null)
        {
            FinishHideSettings();
            yield break;
        }

        float elapsed = 0f;
        float duration = 0.3f;
        settingsCanvasGroup.interactable = false;
        settingsCanvasGroup.blocksRaycasts = false;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = elapsed / duration;
            t = t * t * (3f - 2f * t);
            settingsCanvasGroup.alpha = Mathf.Lerp(1f, 0f, t);
            yield return null;
        }

        FinishHideSettings();
    }

    /// <summary>
    /// 完成隐藏设置面板
    /// </summary>
    private void FinishHideSettings()
    {
        if (settingsPanelRoot != null)
        {
            settingsPanelRoot.SetActive(false);
        }

        global::System.Action receiverValue7 = OnSettingsClosed;
        if (!global::System.Object.ReferenceEquals(receiverValue7, null))
        {
            receiverValue7.Invoke();
        }
    }

#endregion
#region ===== 公共接口 =====
    /// <summary>
    /// 获取当前激活的面板索引
    /// </summary>
    public int GetCurrentPanelIndex()
    {
        return currentPanelIndex;
    }

    /// <summary>
    /// 设置面板启用状态
    /// </summary>
    public void SetPanelEnabled(int panelIndex, bool isEnabled)
    {
        if (panelIndex < 0 || panelIndex >= allPanels.Count)
        {
            return;
        }

        // 这里可以添加面板启用/禁用逻辑
        Debug.Log($"设置面板 {panelIndex} 启用状态: {isEnabled}");
    }
#endregion
}
