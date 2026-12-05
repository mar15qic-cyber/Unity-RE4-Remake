using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 游戏内暂停菜单。
/// 运行时在现有 PausePanel 下重建界面，避免依赖脆弱的场景子节点引用。
/// </summary>
public class PauseMenu : MonoBehaviour
{
    [Header("统一视觉主题")]
    public UIVisualTheme visualTheme;
    /// <summary>暂停菜单条目触发的操作类型。</summary>
    public enum MenuAction
    {
        Resume,
        LoadGame,
        Options,
        Tutorial,
        ExtraContent,
        Challenges,
        Results,
        QuitToTitle
    }

    [Serializable]
    public sealed class MenuEntry
    {
        public string label;
        [TextArea]
        public string description;
        public MenuAction action;
        public bool enabled = true;
    }

    [Header("面板引用")]
    public CanvasGroup pausePanel;
    public CanvasGroup darkOverlay;
    public Text titleText;
    public Text[] menuItems;
    [Header("指示条")]
    public RectTransform selectionIndicator;
    [Header("确认弹窗")]
    public GameObject confirmDialog;
    public Text confirmTitle;
    public Text confirmMessage;
    public Button confirmYesButton;
    public Button confirmNoButton;
    [Header("可替换视觉素材")]
    public Font interfaceFont;
    public Sprite selectedRowSprite;
    public Sprite dialogFrameSprite;
    public bool captureFrozenBackground = true;
    [Range(1, 4)]
    public int backgroundDownsample = 2;
    [Header("冻结背景柔化")]
    [UnityEngine.Serialization.FormerlySerializedAs("背景柔化着色器")]
    [UnityEngine.InspectorName("背景柔化着色器")]
    public Shader backgroundSofteningShader;
    [Header("菜单配置")]
    public MenuEntry[] entries;
    /// <summary>优先返回构建设置中的首个场景，避免标题场景改名后失效。</summary>
    [Header("标题画面跳转")]
    [Tooltip("优先返回构建设置中的首个场景，避免标题场景改名后失效。")]
    public int titleSceneBuildIndex;
    /// <summary>构建索引不可用时使用的标题场景名称。</summary>
    [Tooltip("构建索引不可用时使用的标题场景名称。")]
    public string titleSceneName = "TitleScreen";
    /// <summary>界面淡入淡出的持续时间。</summary>
    [Header("动效")]
    public float fadeDuration = 0.2f;
    [Header("颜色")]
    public Color selectedColor = Color.white;
    public Color normalColor = new Color(1f, 1f, 1f, 0.68f);
    public Color disabledColor = new Color(0.48f, 0.48f, 0.48f, 0.42f);
    public Color accentColor = new Color(0.72f, 0.08f, 0.06f, 1f);
    public Color overlayColor = new Color(0.015f, 0.02f, 0.035f, 0.82f);
    [HideInInspector]
    public Action onResume;
    [HideInInspector]
    public Action onOpenOptions;
    public bool IsVisible => isVisible;
    public bool HasNestedPanel => isConfirming || isSubpageVisible;

    private readonly List<Image> rowBackgrounds = new List<Image>();
    private readonly List<RectTransform> rowRects = new List<RectTransform>();
    private RawImage frozenBackground;
    private Text descriptionText;
    private Text progressText;
    private Text footerHintText;
    private GameObject subpagePanel;
    private Text subpageTitle;
    private Text subpageBody;
    private Button subpageCloseButton;
    private Texture2D frozenTexture;
    private int selectedIndex;
    private int confirmSelection;
    private bool isVisible;
    private bool isConfirming;
    private bool isSubpageVisible;
    private bool interactionEnabled = true;
    private bool interfaceBuilt;
    private bool isChangingScene;
    void Awake()
    {
        CacheExistingFont();
        EnsureDefaultEntries();
        BuildInterface();
    }

    void Start()
    {
        if (isVisible)
        {
            return;
        }

        if (pausePanel != null)
        {
            pausePanel.alpha = 0f;
            pausePanel.interactable = false;
            pausePanel.blocksRaycasts = false;
        }

        gameObject.SetActive(false);
    }

    void OnDestroy()
    {
        ReleaseFrozenBackground();
    }

    void Update()
    {
        if (!isVisible || !interactionEnabled)
        {
            return;
        }

        if (isConfirming)
        {
            HandleConfirmKeyboard();
            return;
        }

        if (isSubpageVisible)
        {
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Backspace))
            {
                CloseSubpage();
            }

            return;
        }

        HandleKeyboardInput();
    }

    public void Show()
    {
        if (isVisible)
        {
            return;
        }

        isVisible = true;
        isConfirming = false;
        isSubpageVisible = false;
        interactionEnabled = true;
        selectedIndex = FindEnabledIndex(-1, 1);
        gameObject.SetActive(true);
        transform.SetAsLastSibling();
        BuildInterface();
        HideNestedPanels();
        UpdateProgressText();
        UpdateSelection();
        StopAllCoroutines();
        StartCoroutine(ShowRoutine());
        AudioManager.PlayInterface(AudioEventNames.UIOpen);
    }

    public void Hide()
    {
        if (!isVisible)
        {
            return;
        }

        isVisible = false;
        isConfirming = false;
        isSubpageVisible = false;
        interactionEnabled = false;
        StopAllCoroutines();
        StartCoroutine(FadeOut());
        AudioManager.PlayInterface(AudioEventNames.UIClose);
    }

    /// <summary>
    /// 设置页打开时禁止暂停菜单在背后继续响应按键。
    /// </summary>
    public void SetInteractionEnabled(bool enabled)
    {
        interactionEnabled = enabled;
        // 设置保留冻结背景，但隐藏暂停菜单的文字和选中标记。
        var list = transform.Find("菜单列表");
        if (list != null)
        {
            list.gameObject.SetActive(enabled);
        }

        if (titleText != null)
        {
            titleText.gameObject.SetActive(enabled);
        }

        if (descriptionText != null)
        {
            descriptionText.gameObject.SetActive(enabled);
        }

        if (progressText != null)
        {
            progressText.gameObject.SetActive(enabled);
        }

        if (footerHintText != null)
        {
            footerHintText.gameObject.SetActive(enabled);
        }

        if (selectionIndicator != null)
        {
            selectionIndicator.gameObject.SetActive(enabled);
        }

        if (pausePanel != null)
        {
            pausePanel.interactable = enabled;
            pausePanel.blocksRaycasts = enabled;
        }
    }

    /// <summary>
    /// 由统一界面中枢优先处理退出键。返回 true 表示只关闭了子面板。
    /// </summary>
    public bool HandleBackRequest()
    {
        if (isChangingScene)
        {
            return true;
        }

        if (isConfirming)
        {
            OnConfirmNo();
            return true;
        }

        if (isSubpageVisible)
        {
            CloseSubpage();
            return true;
        }

        return false;
    }

    IEnumerator ShowRoutine()
    {
        if (pausePanel == null)
        {
            yield break;
        }

        pausePanel.alpha = 0f;
        pausePanel.interactable = false;
        pausePanel.blocksRaycasts = true;
        if (captureFrozenBackground && frozenBackground != null)
        {
            yield return new WaitForEndOfFrame();
            CaptureFrozenBackground();
        }

        float elapsed = 0f;
        while (elapsed < fadeDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / fadeDuration);
            t = 1f - Mathf.Pow(1f - t, 3f);
            pausePanel.alpha = t;
            yield return null;
        }

        pausePanel.alpha = 1f;
        pausePanel.interactable = true;
        pausePanel.blocksRaycasts = true;
    }

    IEnumerator FadeOut()
    {
        if (pausePanel != null)
        {
            pausePanel.interactable = false;
            pausePanel.blocksRaycasts = false;
            float startAlpha = pausePanel.alpha;
            float elapsed = 0f;
            while (elapsed < fadeDuration)
            {
                elapsed += Time.unscaledDeltaTime;
                pausePanel.alpha = Mathf.Lerp(startAlpha, 0f, elapsed / fadeDuration);
                yield return null;
            }

            pausePanel.alpha = 0f;
        }

        HideNestedPanels();
        ReleaseFrozenBackground();
        gameObject.SetActive(false);
    }

    void CaptureFrozenBackground()
    {
        ReleaseFrozenBackground();
        Texture2D source = ScreenCapture.CaptureScreenshotAsTexture();
        if (source == null)
        {
            return;
        }

        int width = Mathf.Clamp(source.width / Mathf.Max(1, backgroundDownsample), 640, 1280);
        int height = Mathf.RoundToInt(width * source.height / (float)source.width);
        RenderTexture temporary = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
        temporary.filterMode = FilterMode.Bilinear;
        temporary.wrapMode = TextureWrapMode.Clamp;
        Graphics.Blit(source, temporary);
        if (backgroundSofteningShader != null)
        {
            var material = new Material(backgroundSofteningShader);
            var pass = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            pass.filterMode = FilterMode.Bilinear;
            pass.wrapMode = TextureWrapMode.Clamp;
            for (int i = 0; i < 2; i++)
            {
                material.SetVector("_Direction", new Vector4(1f + i * .5f, 0, 0, 0));
                Graphics.Blit(temporary, pass, material);
                material.SetVector("_Direction", new Vector4(0, 1f + i * .5f, 0, 0));
                Graphics.Blit(pass, temporary, material);
            }

            RenderTexture.ReleaseTemporary(pass);
            Destroy(material);
        }

        RenderTexture previous = RenderTexture.active;
        RenderTexture.active = temporary;
        frozenTexture = new Texture2D(width, height, TextureFormat.RGB24, false);
        frozenTexture.name = "暂停背景快照";
        frozenTexture.filterMode = FilterMode.Bilinear;
        frozenTexture.wrapMode = TextureWrapMode.Clamp;
        frozenTexture.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
        frozenTexture.Apply(false, false);
        RenderTexture.active = previous;
        RenderTexture.ReleaseTemporary(temporary);
        Destroy(source);
        frozenBackground.texture = frozenTexture;
        frozenBackground.color = Color.white;
    }

    void ReleaseFrozenBackground()
    {
        if (frozenBackground != null)
        {
            frozenBackground.texture = null;
        }

        if (frozenTexture == null)
        {
            return;
        }

        Destroy(frozenTexture);
        frozenTexture = null;
    }

    void HandleKeyboardInput()
    {
        if (Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W))
        {
            Navigate(-1);
        }
        else if (Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S))
        {
            Navigate(1);
        }
        else if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Space))
        {
            ExecuteSelected();
        }
    }

    void Navigate(int direction)
    {
        int next = FindEnabledIndex(selectedIndex, direction);
        if (next == selectedIndex)
        {
            return;
        }

        selectedIndex = next;
        PlayHoverSound();
        UpdateSelection();
    }

    int FindEnabledIndex(int start, int direction)
    {
        if (entries == null || entries.Length == 0)
        {
            return 0;
        }

        int index = start;
        for (int i = 0; i < entries.Length; i++)
        {
            index = (index + direction + entries.Length) % entries.Length;
            if (entries[index] != null && entries[index].enabled)
            {
                return index;
            }
        }

        return Mathf.Clamp(start, 0, entries.Length - 1);
    }

    void ExecuteSelected()
    {
        if (selectedIndex < 0 || selectedIndex >= entries.Length)
        {
            return;
        }

        MenuEntry entry = entries[selectedIndex];
        if (entry == null || !entry.enabled)
        {
            return;
        }

        switch (entry.action)
        {
            case MenuAction.Resume:
                Hide();
                global::System.Action receiverValue1 = onResume;
                if (!global::System.Object.ReferenceEquals(receiverValue1, null))
                {
                    receiverValue1.Invoke();
                }

                break;
            case MenuAction.Options:
                if (GameUIManager.HasInstance)
                {
                    GameUIManager.Instance.OpenOptionsFromPause();
                }
                else
                {
                    global::System.Action receiverValue2 = onOpenOptions;
                    if (!global::System.Object.ReferenceEquals(receiverValue2, null))
                    {
                        receiverValue2.Invoke();
                    }
                }

                break;
            case MenuAction.Tutorial:
                ShowTutorial();
                break;
            case MenuAction.Results:
                ShowResults();
                break;
            case MenuAction.QuitToTitle:
                PlayConfirmSound();
                ShowConfirmDialog();
                break;
        }
    }

    void UpdateSelection()
    {
        for (int i = 0; i < menuItems.Length; i++)
        {
            bool selected = i == selectedIndex;
            bool enabled = entries[i].enabled;
            Text item = menuItems[i];
            global::UnityEngine.UI.Text assignmentReceiver3 = item;
            if (!enabled)
            {
                assignmentReceiver3.color = disabledColor;
            }
            else
            {
                if (selected)
                {
                    assignmentReceiver3.color = selectedColor;
                }
                else
                {
                    assignmentReceiver3.color = normalColor;
                }
            }

            global::UnityEngine.UI.Text assignmentReceiver6 = item;
            if (selected && enabled)
            {
                assignmentReceiver6.fontStyle = FontStyle.Bold;
            }
            else
            {
                assignmentReceiver6.fontStyle = FontStyle.Normal;
            }

            Image background = rowBackgrounds[i];
            background.enabled = true;
            background.raycastTarget = enabled;
            background.color = Color.clear;
            if (selected && enabled)
            {
                background.sprite = selectedRowSprite;
                global::UnityEngine.UI.Image assignmentReceiver8 = background;
                if (selectedRowSprite != null)
                {
                    assignmentReceiver8.type = Image.Type.Sliced;
                }
                else
                {
                    assignmentReceiver8.type = Image.Type.Simple;
                }

                global::UnityEngine.UI.Image assignmentReceiver10 = background;
                if (selectedRowSprite != null)
                {
                    assignmentReceiver10.color = new Color(1f, 1f, 1f, 0.18f);
                }
                else
                {
                    assignmentReceiver10.color = new Color(1f, 1f, 1f, 0.08f);
                }
            }
        }

        if (selectionIndicator != null)
        {
            bool show = selectedIndex >= 0 && selectedIndex < rowRects.Count && entries[selectedIndex].enabled;
            selectionIndicator.gameObject.SetActive(show);
            if (show)
            {
                RectTransform target = rowRects[selectedIndex];
                selectionIndicator.SetParent(target, false);
                selectionIndicator.anchorMin = new Vector2(0f, 0.12f);
                selectionIndicator.anchorMax = new Vector2(0f, 0.88f);
                selectionIndicator.pivot = new Vector2(0f, 0.5f);
                selectionIndicator.anchoredPosition = Vector2.zero;
                selectionIndicator.sizeDelta = new Vector2(4f, 0f);
            }
        }

        if (descriptionText != null && selectedIndex >= 0 && selectedIndex < entries.Length)
        {
            descriptionText.text = entries[selectedIndex].description;
        }
    }

    void UpdateProgressText()
    {
        MissionProgressSnapshot progress;
        if (ChapterOneMissionManager.HasInstance)
        {
            progress = ChapterOneMissionManager.Instance.LatestSnapshot;
        }
        else
        {
            progress = new MissionProgressSnapshot(0, 15, 0, 2, 0f, 240f, false, false);
        }

        TimeSpan elapsed = TimeSpan.FromSeconds(Mathf.Max(0f, progress.ElapsedSeconds));
        progressText.text = "第一章    │    村庄    │    击杀 " + progress.TotalKills + "    │    " + elapsed.ToString(@"hh\:mm\:ss");
    }

    void ShowTutorial()
    {
        AudioManager.PlayInterface(AudioEventNames.UIPage);
        isSubpageVisible = true;
        subpagePanel.SetActive(true);
        subpageTitle.text = "游戏教程";
        subpageBody.text = "移动：W A S D\n" + "奔跑：左 Shift\n" + "瞄准：鼠标右键\n" + "射击：瞄准时按鼠标左键\n" + "装填：R\n" + "互动／拾取：F\n" + "近战：E\n" + "背包：Tab\n\n" + "击败敌人可以获得分数。注意弹药、距离和敌人的包围路线。";
        footerHintText.text = "查看当前游戏的基础操作";
    }

    void ShowResults()
    {
        AudioManager.PlayInterface(AudioEventNames.UIPage);
        MissionProgressSnapshot progress;
        if (ChapterOneMissionManager.HasInstance)
        {
            progress = ChapterOneMissionManager.Instance.LatestSnapshot;
        }
        else
        {
            progress = new MissionProgressSnapshot(0, 15, 0, 2, 0f, 240f, false, false);
        }

        int remaining = Mathf.CeilToInt(progress.RemainingSeconds);
        int minutes = remaining / 60;
        int seconds = remaining % 60;
        isSubpageVisible = true;
        subpagePanel.SetActive(true);
        subpageTitle.text = "游戏成绩";
        subpageBody.text = "普通敌人                    " + progress.GanadoKills + "/" + progress.GanadoTarget + "\n\n" + "电锯敌人                    " + progress.SawmanKills + "/" + progress.SawmanTarget + "\n\n" + "生存倒计时                  " + $"{minutes:00}:{seconds:00}";
        footerHintText.text = "查看第一章任务的当前进度";
    }

    void CloseSubpage()
    {
        AudioManager.PlayInterface(AudioEventNames.UICancel);
        isSubpageVisible = false;
        subpagePanel.SetActive(false);
        UpdateSelection();
        footerHintText.text = "空格  确定        Esc  返回";
    }

    void ShowConfirmDialog()
    {
        isConfirming = true;
        confirmSelection = 1;
        confirmDialog.SetActive(true);
        confirmDialog.transform.SetAsLastSibling();
        confirmTitle.text = "返回标题画面";
        confirmMessage.text = "当前未保存的进度将会丢失。\n确定要退出本局游戏吗？";
        UpdateConfirmSelection();
    }

    void HandleConfirmKeyboard()
    {
        if (Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.W) || Input.GetKeyDown(KeyCode.S))
        {
            confirmSelection = 1 - confirmSelection;
            PlayHoverSound();
            UpdateConfirmSelection();
        }

        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Space))
        {
            if (confirmSelection == 0)
            {
                OnConfirmYes();
            }
            else
            {
                OnConfirmNo();
            }
        }
    }

    void UpdateConfirmSelection()
    {
        SetButtonVisual(confirmYesButton, confirmSelection == 0);
        SetButtonVisual(confirmNoButton, confirmSelection == 1);
    }

    void SetButtonVisual(Button button, bool selected)
    {
        if (button == null)
        {
            return;
        }

        Image image = button.image;
        if (image != null)
        {
            global::UnityEngine.UI.Image assignmentReceiver14 = image;
            if (selected)
            {
                assignmentReceiver14.color = new Color(0.8f, 0.8f, 0.78f, 0.75f);
            }
            else
            {
                // argumentValue16（按原顺序缓存的实参1f）：从1f读取一次后保存，供后续分支使用。按原表达式顺序保存一次求值结果，后续分支和调用复用此值，避免重新读取接收者或实参。使用位置：作为 Color.Color(float, float, float, float) 的参数。
                assignmentReceiver14.color = Color.clear;
            }
        }

        Text label = button.GetComponentInChildren<Text>();
        if (label != null)
        {
            global::UnityEngine.UI.Text assignmentReceiver20 = label;
            if (selected)
            {
                assignmentReceiver20.color = Color.white;
            }
            else
            {
                assignmentReceiver20.color = normalColor;
            }
        }
    }

    void OnConfirmYes()
    {
        if (!isChangingScene)
        {
            StartCoroutine(QuitToTitle());
        }
    }

    void OnConfirmNo()
    {
        AudioManager.PlayInterface(AudioEventNames.UICancel);
        isConfirming = false;
        confirmDialog.SetActive(false);
        UpdateSelection();
    }

    /// <summary>保持本局暂停，等待确认音播放后返回标题场景。</summary>
    IEnumerator QuitToTitle()
    {
        int sceneBuildIndex = titleSceneBuildIndex;
        string sceneName = titleSceneName;
        bool loadByIndex = sceneBuildIndex >= 0 && sceneBuildIndex < SceneManager.sceneCountInBuildSettings;
        if (!loadByIndex && (string.IsNullOrWhiteSpace(sceneName) || !Application.CanStreamedLevelBeLoaded(sceneName)))
        {
            Debug.LogError("[暂停菜单] 找不到标题场景，请检查构建设置中的第一个场景。");
            yield break;
        }

        isChangingScene = true;
        interactionEnabled = false;
        if (confirmYesButton != null)
        {
            confirmYesButton.interactable = false;
        }

        if (confirmNoButton != null)
        {
            confirmNoButton.interactable = false;
        }

        if (GameManager.HasInstance)
        {
            GameManager.Instance.HoldPauseForSceneExit();
        }

        yield return AudioManager.PlayInterfaceBeforeTransition(AudioEventNames.UIQuitConfirm);
        if (GameUIManager.HasInstance)
        {
            GameUIManager.Instance.ClearAllModals();
        }

        if (loadByIndex)
        {
            SceneManager.LoadScene(sceneBuildIndex, LoadSceneMode.Single);
        }
        else
        {
            SceneManager.LoadScene(sceneName, LoadSceneMode.Single);
        }
    }

    void HideNestedPanels()
    {
        if (confirmDialog != null)
        {
            confirmDialog.SetActive(false);
        }

        if (subpagePanel != null)
        {
            subpagePanel.SetActive(false);
        }
    }

    void EnsureDefaultEntries()
    {
        if (entries != null && entries.Length == 8)
        {
            return;
        }

        entries = new[]
        {
            new MenuEntry
            {
                label = "返回游戏",
                description = "退出暂停菜单并返回游戏",
                action = MenuAction.Resume,
                enabled = true
            },
            new MenuEntry
            {
                label = "加载游戏",
                description = "演示版本暂未开放存档读取功能",
                action = MenuAction.LoadGame,
                enabled = false
            },
            new MenuEntry
            {
                label = "设置选项",
                description = "调整音量、画面和操控设置",
                action = MenuAction.Options,
                enabled = true
            },
            new MenuEntry
            {
                label = "游戏教程",
                description = "查看移动、战斗和互动操作",
                action = MenuAction.Tutorial,
                enabled = true
            },
            new MenuEntry
            {
                label = "额外内容",
                description = "演示版本暂未开放额外内容",
                action = MenuAction.ExtraContent,
                enabled = false
            },
            new MenuEntry
            {
                label = "挑战列表",
                description = "演示版本暂未开放挑战系统",
                action = MenuAction.Challenges,
                enabled = false
            },
            new MenuEntry
            {
                label = "游戏成绩",
                description = "查看当前波次、击败数量和得分",
                action = MenuAction.Results,
                enabled = true
            },
            new MenuEntry
            {
                label = "退出游戏",
                description = "结束当前游戏并返回标题画面",
                action = MenuAction.QuitToTitle,
                enabled = true
            }
        };
    }

    void CacheExistingFont()
    {
        if (interfaceFont != null)
        {
            return;
        }

        if (titleText != null && titleText.font != null)
        {
            interfaceFont = titleText.font;
            return;
        }

        Text existingText = GetComponentInChildren<Text>(true);
        if (existingText != null && existingText.font != null)
        {
            interfaceFont = existingText.font;
        }

        if (interfaceFont == null)
        {
            interfaceFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }
    }

    void BuildInterface()
    {
        if (visualTheme != null)
        {
            if (visualTheme.interfaceFont != null)
            {
                interfaceFont = visualTheme.interfaceFont;
            }
            else
            {
                interfaceFont = interfaceFont;
            }

            selectedColor = visualTheme.menuText;
            normalColor = visualTheme.menuMuted;
            accentColor = visualTheme.menuLine;
            overlayColor = new Color(0.015f, 0.022f, 0.018f, 0.64f);
            selectedRowSprite = null;
        }

        if (interfaceBuilt)
        {
            return;
        }

        interfaceBuilt = true;
        RectTransform rootRect = GetComponent<RectTransform>();
        if (rootRect == null)
        {
            rootRect = gameObject.AddComponent<RectTransform>();
        }

        Stretch(rootRect);
        pausePanel = GetComponent<CanvasGroup>();
        if (pausePanel == null)
        {
            pausePanel = gameObject.AddComponent<CanvasGroup>();
        }

        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            GameObject child = transform.GetChild(i).gameObject;
            child.SetActive(false);
            Destroy(child);
        }

        frozenBackground = CreateRawImage("冻结背景", transform);
        Stretch(frozenBackground.rectTransform);
        frozenBackground.color = Color.black;
        frozenBackground.raycastTarget = false;
        Image overlay = CreateImage("深色遮罩", transform, overlayColor);
        Stretch(overlay.rectTransform);
        darkOverlay = overlay.gameObject.AddComponent<CanvasGroup>();
        Image leftShade = CreateImage("左侧渐暗", transform, new Color(0f, 0f, 0f, 0.48f));
        SetAnchors(leftShade.rectTransform, new Vector2(0f, 0f), new Vector2(0.38f, 1f));
        titleText = CreateText("暂停标题", transform, "暂停", 22, TextAnchor.MiddleLeft, new Color(1f, 1f, 1f, 0.52f));
        SetAnchors(titleText.rectTransform, new Vector2(0.082f, 0.82f), new Vector2(0.28f, 0.88f));
        GameObject menuRoot = new GameObject("菜单列表", typeof(RectTransform), typeof(VerticalLayoutGroup));
        menuRoot.transform.SetParent(transform, false);
        SetAnchors(menuRoot.GetComponent<RectTransform>(), new Vector2(0.075f, 0.25f), new Vector2(0.34f, 0.80f));
        VerticalLayoutGroup menuLayout = menuRoot.GetComponent<VerticalLayoutGroup>();
        menuLayout.childControlWidth = true;
        menuLayout.childForceExpandWidth = true;
        menuLayout.spacing = 4f;
        menuLayout.childControlHeight = false;
        menuLayout.childForceExpandHeight = false;
        menuLayout.childAlignment = TextAnchor.UpperLeft;
        menuItems = new Text[entries.Length];
        rowBackgrounds.Clear();
        rowRects.Clear();
        for (int i = 0; i < entries.Length; i++)
        {
            BuildMenuRow(menuRoot.transform, i);
        }

        selectionIndicator = CreateImage("选择指示线", transform, accentColor).rectTransform;
        descriptionText = CreateText("功能说明", transform, string.Empty, 19, TextAnchor.MiddleCenter, new Color(1f, 1f, 1f, 0.72f));
        SetAnchors(descriptionText.rectTransform, new Vector2(0.34f, 0.055f), new Vector2(0.72f, 0.115f));
        progressText = CreateText("游戏进度", transform, string.Empty, 18, TextAnchor.MiddleLeft, new Color(1f, 1f, 1f, 0.68f));
        SetAnchors(progressText.rectTransform, new Vector2(0.082f, 0.105f), new Vector2(0.54f, 0.165f));
        footerHintText = CreateText("按键提示", transform, "空格  确定        Esc  返回", 16, TextAnchor.MiddleCenter, new Color(1f, 1f, 1f, 0.62f));
        SetAnchors(footerHintText.rectTransform, new Vector2(0.38f, 0.012f), new Vector2(0.68f, 0.06f));
        BuildConfirmDialog();
        BuildSubpage();
        MenuThemeApplier.Apply(transform, visualTheme);
        if (confirmYesButton != null)
        {
            confirmYesButton.transition = Selectable.Transition.None;
        }
        if (confirmNoButton != null)
        {
            confirmNoButton.transition = Selectable.Transition.None;
        }
    }

    void BuildMenuRow(Transform parent, int index)
    {
        GameObject row = new GameObject("菜单项_" + index + "_" + entries[index].label, typeof(RectTransform), typeof(Image), typeof(LayoutElement));
        row.transform.SetParent(parent, false);
        RectTransform rect = row.GetComponent<RectTransform>();
        rect.sizeDelta = new Vector2(0f, 48f);
        LayoutElement layout = row.GetComponent<LayoutElement>();
        layout.preferredHeight = 48f;
        layout.minHeight = 48f;
        Image background = row.GetComponent<Image>();
        background.color = Color.clear;
        background.raycastTarget = true;
        Button button = row.AddComponent<Button>();
        button.targetGraphic = background;
        button.transition = Selectable.Transition.None;
        button.interactable = entries[index].enabled;
        int capturedIndex = index;
        button.onClick.AddListener(() =>
        {
            if (!isVisible || !interactionEnabled || isConfirming || isSubpageVisible)
            {
                return;
            }

            selectedIndex = capturedIndex;
            UpdateSelection();
            ExecuteSelected();
        });
        EventTrigger trigger = row.AddComponent<EventTrigger>();
        EventTrigger.Entry enter = new EventTrigger.Entry
        {
            eventID = EventTriggerType.PointerEnter
        };
        enter.callback.AddListener( /* 中文含义：当前流程中不使用的传入结果。 */_ =>
        {
            if (!isVisible || !interactionEnabled || isConfirming || isSubpageVisible || !entries[capturedIndex].enabled || selectedIndex == capturedIndex)
            {
                return;
            }

            selectedIndex = capturedIndex;
            PlayHoverSound();
            UpdateSelection();
        });
        trigger.triggers.Add(enter);
        // 按原顺序缓存的实参文字“文字”。
        string argumentValue24 = "文字";
        global::UnityEngine.Transform argumentValue25 = row.transform;
        // 按原顺序缓存的实参条目集合的标签。
        string argumentValue26 = entries[index].label;
        // 按原顺序缓存的实参27。
        int argumentValue27 = 27;
        // 按原顺序缓存的实参文字锚点的中间左侧。
        global::UnityEngine.TextAnchor argumentValue28 = TextAnchor.MiddleLeft;
        global::UnityEngine.Color selectedValue23;
        if (entries[index].enabled)
        {
            selectedValue23 = normalColor;
        }
        else
        {
            selectedValue23 = disabledColor;
        }

        Text label = CreateText(argumentValue24, argumentValue25, argumentValue26, argumentValue27, argumentValue28, selectedValue23);
        SetAnchors(label.rectTransform, new Vector2(0.08f, 0f), new Vector2(0.96f, 1f));
        label.resizeTextForBestFit = true;
        label.resizeTextMinSize = 18;
        label.resizeTextMaxSize = 27;
        menuItems[index] = label;
        rowBackgrounds.Add(background);
        rowRects.Add(rect);
    }

    void BuildConfirmDialog()
    {
        confirmDialog = CreateImage("退出确认弹窗", transform, new Color(0.002f, 0.002f, 0.002f, 0.998f)).gameObject;
        SetAnchors(confirmDialog.GetComponent<RectTransform>(), Vector2.zero, Vector2.one);
        confirmTitle = CreateText("标题", confirmDialog.transform, "返回标题画面", 22, TextAnchor.MiddleCenter, Color.white);
        SetAnchors(confirmTitle.rectTransform, new Vector2(0.2f, 0.58f), new Vector2(0.8f, 0.63f));
        confirmMessage = CreateText("正文", confirmDialog.transform, string.Empty, 20, TextAnchor.MiddleCenter, normalColor);
        SetAnchors(confirmMessage.rectTransform, new Vector2(0.2f, 0.49f), new Vector2(0.8f, 0.58f));
        confirmYesButton = CreateButton("确认", confirmDialog.transform, "是");
        SetAnchors(confirmYesButton.GetComponent<RectTransform>(), new Vector2(0.41f, 0.39f), new Vector2(0.59f, 0.44f));
        confirmNoButton = CreateButton("取消", confirmDialog.transform, "否");
        SetAnchors(confirmNoButton.GetComponent<RectTransform>(), new Vector2(0.41f, 0.33f), new Vector2(0.59f, 0.38f));
        OriginalMenuPresentation.ApplyConfirmation(confirmDialog.transform, visualTheme, interfaceFont);
        confirmYesButton.onClick.AddListener(OnConfirmYes);
        confirmNoButton.onClick.AddListener(OnConfirmNo);
        BindConfirmPointer(confirmYesButton, 0);
        BindConfirmPointer(confirmNoButton, 1);
        confirmDialog.SetActive(false);
    }

    void BindConfirmPointer(Button button, int index)
    {
        if (button == null)
        {
            return;
        }

        EventTrigger trigger = button.gameObject.GetComponent<EventTrigger>();
        if (trigger == null)
        {
            trigger = button.gameObject.AddComponent<EventTrigger>();
        }

        EventTrigger.Entry enter = new EventTrigger.Entry
        {
            eventID = EventTriggerType.PointerEnter
        };
        enter.callback.AddListener( /* 中文含义：当前流程中不使用的传入结果。 */_ =>
        {
            if (!isVisible || !interactionEnabled || !isConfirming)
            {
                return;
            }

            confirmSelection = index;
            PlayHoverSound();
            UpdateConfirmSelection();
        });
        trigger.triggers.Add(enter);
    }

    void BuildSubpage()
    {
        subpagePanel = CreateImage("信息子页面", transform, new Color(0.025f, 0.028f, 0.035f, 0.97f)).gameObject;
        SetAnchors(subpagePanel.GetComponent<RectTransform>(), new Vector2(0.36f, 0.2f), new Vector2(0.82f, 0.8f));
        subpageTitle = CreateText("标题", subpagePanel.transform, string.Empty, 30, TextAnchor.MiddleLeft, Color.white);
        SetAnchors(subpageTitle.rectTransform, new Vector2(0.08f, 0.8f), new Vector2(0.92f, 0.93f));
        subpageBody = CreateText("正文", subpagePanel.transform, string.Empty, 21, TextAnchor.UpperLeft, normalColor);
        SetAnchors(subpageBody.rectTransform, new Vector2(0.08f, 0.17f), new Vector2(0.92f, 0.78f));
        subpageBody.horizontalOverflow = HorizontalWrapMode.Wrap;
        subpageBody.verticalOverflow = VerticalWrapMode.Overflow;
        subpageCloseButton = CreateButton("关闭", subpagePanel.transform, "返回");
        SetAnchors(subpageCloseButton.GetComponent<RectTransform>(), new Vector2(0.7f, 0.055f), new Vector2(0.92f, 0.14f));
        subpageCloseButton.onClick.AddListener(CloseSubpage);
        subpagePanel.SetActive(false);
    }

    Text CreateText(string name, Transform parent, string value, int size, TextAnchor alignment, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        Text text = go.GetComponent<Text>();
        text.font = interfaceFont;
        text.text = value;
        text.fontSize = size;
        text.alignment = alignment;
        text.color = color;
        text.raycastTarget = false;
        return text;
    }

    Image CreateImage(string name, Transform parent, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        Image image = go.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    RawImage CreateRawImage(string name, Transform parent)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(RawImage));
        go.transform.SetParent(parent, false);
        return go.GetComponent<RawImage>();
    }

    Button CreateButton(string name, Transform parent, string label)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        Image image = go.GetComponent<Image>();
        global::UnityEngine.UI.Image assignmentReceiver31 = image;
        if (selectedRowSprite != null)
        {
            assignmentReceiver31.color = new Color(1f, 1f, 1f, 0.72f);
        }
        else
        {
            assignmentReceiver31.color = new Color(1f, 1f, 1f, 0.08f);
        }

        image.sprite = selectedRowSprite;
        global::UnityEngine.UI.Image assignmentReceiver33 = image;
        if (selectedRowSprite != null)
        {
            assignmentReceiver33.type = Image.Type.Sliced;
        }
        else
        {
            assignmentReceiver33.type = Image.Type.Simple;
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
        Text text = CreateText("文字", go.transform, label, 19, TextAnchor.MiddleCenter, Color.white);
        Stretch(text.rectTransform);
        return button;
    }

    void SetAnchors(RectTransform rect, Vector2 min, Vector2 max)
    {
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    void PlayHoverSound()
    {
        global::AudioManager receiverValue35 = AudioManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue35, null))
        {
            receiverValue35.PlaySfx(AudioEventNames.UIHover);
        }
    }

    void PlayConfirmSound()
    {
        global::AudioManager receiverValue36 = AudioManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue36, null))
        {
            receiverValue36.PlaySfx(AudioEventNames.UIConfirm);
        }
    }
}
