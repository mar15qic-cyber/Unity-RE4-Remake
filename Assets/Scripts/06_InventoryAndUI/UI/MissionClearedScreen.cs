using System;
using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>章节通关结算界面：播放烟雾过渡与结算文字并支持重新开始或返回标题。</summary>
public class MissionClearedScreen : MonoBehaviour
{
    [Header("面板引用")]
    public CanvasGroup mainPanel;
    public Text titleText;
    private static readonly int SmokeTimeProperty = Shader.PropertyToID("_SmokeTime");
    private RawImage prologueSmoke;
    private Material prologueSmokeMaterial;
    private float smokeStarted;
    private AudioSource prologueCue;
    public Text routeText;
    public Text resultText;
    public Text hintText;
    public RectTransform selectionIndicator;
    [Header("字体")]
    public Font titleFont;
    public Font interfaceFont;
    [Header("视觉主题")]
    [Tooltip("用于读取章节加载背景图与统一字体。")]
    public UIVisualTheme visualTheme;
    [Header("动效")]
    [Min(0.1f)]
    public float revealDuration = 0.65f;
    [Min(0f)]
    public float optionsDelay = 0.45f;
    private Button[] optionButtons = Array.Empty<Button>();
    private Text[] optionTexts = Array.Empty<Text>();
    private bool interfaceBuilt;
    private bool isActive;
    internal bool IsShowing => isActive;
    private bool canInteract;
    private int selectedIndex;
    private Image completionBackground;
    void Start()
    {
        BuildInterface();
        if (!isActive && mainPanel != null)
        {
            mainPanel.gameObject.SetActive(false);
        }
    }

    void Update()
    {
        if (isActive && prologueSmoke != null && prologueSmoke.enabled)
        {
            UpdatePrologueSmoke();
        }

        if (!isActive || !canInteract)
        {
            return;
        }

        if (Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W))
        {
            Navigate(-1);
        }
        else if (Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S))
        {
            Navigate(1);
        }
        else if (Input.GetKeyDown(KeyCode.Space))
        {
            ExecuteOption(0);
        }
        else if (Input.GetKeyDown(KeyCode.Escape))
        {
            ExecuteOption(1);
        }
        else if (Input.GetKeyDown(KeyCode.Return))
        {
            ExecuteOption(selectedIndex);
        }
    }

    private void UpdatePrologueSmoke()
    {
        float elapsed = Time.unscaledTime - smokeStarted;
        float opacity = Mathf.SmoothStep(0f, 1f, elapsed / 1.5f);
        prologueSmoke.color = new Color(1f, 1f, 1f, opacity);
        prologueSmokeMaterial.SetFloat(SmokeTimeProperty, elapsed);
    }

    private void OnDestroy()
    {
        if (prologueSmokeMaterial != null)
        {
            Destroy(prologueSmokeMaterial);
        }
    }

    public void Show(MissionResult result, bool bellEnding = false)
    {
        if (isActive)
        {
            return;
        }

        if (!interfaceBuilt)
        {
            BuildInterface();
        }

        isActive = true;
        canInteract = false;
        selectedIndex = 0;
        transform.SetAsLastSibling();
        mainPanel.gameObject.SetActive(true);
        mainPanel.alpha = 0f;
        mainPanel.interactable = false;
        mainPanel.blocksRaycasts = true;
        UpdateResult(result);
        completionBackground.color = new Color(0.01f, 0.025f, 0.02f, 0.94f);
        if (bellEnding)
        {
            completionBackground.color = Color.black;
            if (prologueCue != null && prologueCue.clip != null)
            {
                prologueCue.Play();
            }
        }
        if (prologueSmoke != null)
        {
            prologueSmoke.enabled = bellEnding;
            prologueSmoke.color = Color.clear;
            smokeStarted = Time.unscaledTime;
            if (bellEnding)
            {
                UpdatePrologueSmoke();
            }
        }
        titleText.enabled = true;
        titleText.text = "第一章完成";
        titleText.alignment = TextAnchor.MiddleCenter;
        SetAnchors(titleText.rectTransform, new Vector2(0.2f, 0.68f), new Vector2(0.8f, 0.84f));
        if (bellEnding)
        {
            titleText.text = "序章完";
            titleText.alignment = TextAnchor.MiddleRight;
            SetAnchors(titleText.rectTransform, new Vector2(0.62f, 0.205f), new Vector2(0.91f, 0.36f));
        }
        routeText.enabled = !bellEnding;
        resultText.enabled = !bellEnding;
        hintText.enabled = !bellEnding;
        UpdateSelection();
        global::UICursorManager receiverValue1 = UICursorManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue1, null))
        {
            receiverValue1.ShowCustomCursor();
        }

        StartCoroutine(RevealSequence());
    }

    public void Hide()
    {
        isActive = false;
        canInteract = false;
        StopAllCoroutines();
        if (prologueCue != null)
        {
            prologueCue.Stop();
        }
        if (mainPanel != null)
        {
            mainPanel.gameObject.SetActive(false);
        }

        if (GameUIManager.HasInstance)
        {
            GameUIManager.Instance.UnregisterModal(this);
        }
    }

    IEnumerator RevealSequence()
    {
        float elapsed = 0f;
        RectTransform rect = mainPanel.GetComponent<RectTransform>();
        while (elapsed < revealDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float progress = Mathf.Clamp01(elapsed / revealDuration);
            progress = 1f - Mathf.Pow(1f - progress, 3f);
            mainPanel.alpha = progress;
            if (rect != null)
            {
                rect.localScale = Vector3.one * Mathf.Lerp(0.97f, 1f, progress);
            }

            yield return null;
        }

        mainPanel.alpha = 1f;
        if (rect != null)
        {
            rect.localScale = Vector3.one;
        }

        yield return new WaitForSecondsRealtime(optionsDelay);
        canInteract = true;
        mainPanel.interactable = true;
        foreach (Button button in optionButtons)
        {
            button.interactable = true;
        }

        UpdateSelection();
    }

    void UpdateResult(MissionResult result)
    {
        MissionProgressSnapshot progress = result.Progress;
        global::UnityEngine.UI.Text assignmentReceiver2 = routeText;
        if (result.CompletionReason == MissionCompletionReason.Extermination)
        {
            assignmentReceiver2.text = "歼灭路线达成";
        }
        else
        {
            assignmentReceiver2.text = "生存路线达成";
        }

        int elapsed = Mathf.FloorToInt(progress.ElapsedSeconds);
        int minutes = elapsed / 60;
        int seconds = elapsed % 60;
        resultText.text = $"用时  {minutes:00}:{seconds:00}\n" + $"普通敌人  {progress.GanadoKills}/{progress.GanadoTarget}\n" + $"电锯敌人  {progress.SawmanKills}/{progress.SawmanTarget}";
    }

    void Navigate(int direction)
    {
        int next = Mathf.Clamp(selectedIndex + direction, 0, optionButtons.Length - 1);
        if (next == selectedIndex)
        {
            return;
        }

        selectedIndex = next;
        global::AudioManager receiverValue4 = AudioManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue4, null))
        {
            receiverValue4.PlaySfx(AudioEventNames.UIHover);
        }

        UpdateSelection();
    }

    void UpdateSelection()
    {
        for (int i = 0; i < optionTexts.Length; i++)
        {
            bool selected = i == selectedIndex;
            global::UnityEngine.UI.Text assignmentReceiver5 = optionTexts[i];
            if (selected)
            {
                assignmentReceiver5.fontStyle = FontStyle.Bold;
            }
            else
            {
                assignmentReceiver5.fontStyle = FontStyle.Normal;
            }

            global::UnityEngine.UI.Text assignmentReceiver7 = optionTexts[i];
            if (selected)
            {
                assignmentReceiver7.color = Color.white;
            }
            else
            {
                assignmentReceiver7.color = new Color(1f, 1f, 1f, 0.62f);
            }
        }

        if (selectionIndicator == null || optionButtons.Length == 0)
        {
            return;
        }

        selectionIndicator.gameObject.SetActive(false);
        selectionIndicator.SetParent(optionButtons[selectedIndex].transform, false);
        selectionIndicator.anchorMin = new Vector2(0f, 0.12f);
        selectionIndicator.anchorMax = new Vector2(0f, 0.88f);
        selectionIndicator.pivot = new Vector2(0f, 0.5f);
        selectionIndicator.anchoredPosition = Vector2.zero;
        selectionIndicator.sizeDelta = new Vector2(5f, 0f);
    }

    /// <summary>确认结算选项，并保持本局暂停直到目标场景加载。</summary>
    void ExecuteOption(int index)
    {
        if (!canInteract)
        {
            return;
        }

        canInteract = false;
        global::AudioManager receiverValue9 = AudioManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue9, null))
        {
            receiverValue9.PlaySfx(AudioEventNames.UIConfirm);
        }

        if (GameManager.HasInstance)
        {
            GameManager.Instance.HoldPauseForSceneExit();
        }

        if (index == 0)
        {
            StartReloadWithLoadingView();
            return;
        }

        if (GameUIManager.HasInstance)
        {
            GameUIManager.Instance.ClearAllModals();
        }

        if (SceneManager.sceneCountInBuildSettings > 0)
        {
            SceneManager.LoadScene(0);
        }
        else if (Application.CanStreamedLevelBeLoaded("TitleScene"))
        {
            SceneManager.LoadScene("TitleScene");
        }
        else
        {
            Debug.LogError("[通关结算] 找不到可用的标题场景。");
        }
    }

    private void StartReloadWithLoadingView()
    {
        isActive = false;
        StopAllCoroutines();
        if (prologueCue != null)
        {
            prologueCue.Stop();
        }

        string scenePath = SceneManager.GetActiveScene().path;
        if (string.IsNullOrEmpty(scenePath))
        {
            scenePath = SceneManagerEx.MainScenePath;
        }

        if (string.IsNullOrEmpty(scenePath) || !Application.CanStreamedLevelBeLoaded(scenePath))
        {
            scenePath = SceneManager.GetActiveScene().name;
        }

        UIVisualTheme resolvedTheme = ResolveVisualTheme();
        Texture2D backdrop = null;
        Font loadingFont = interfaceFont;
        if (resolvedTheme != null)
        {
            backdrop = resolvedTheme.chapterLoadingBackdrop;
            if (loadingFont == null)
            {
                loadingFont = resolvedTheme.interfaceFont;
            }
        }

        if (loadingFont == null)
        {
            loadingFont = titleFont;
        }

        if (mainPanel != null)
        {
            mainPanel.alpha = 0f;
            mainPanel.interactable = false;
            mainPanel.blocksRaycasts = false;
        }

        GameManager.ResetScenePermission();
        if (UICursorManager.Instance != null)
        {
            UICursorManager.Instance.ShowCustomCursor();
        }

        ChapterLoadingView.BeginPersistentSceneLoad(scenePath, backdrop, loadingFont, PlayReloadContinueSound, () =>
        {
            if (GameUIManager.HasInstance)
            {
                GameUIManager.Instance.ClearAllModals();
            }

            SceneManager.LoadScene(SceneManager.GetActiveScene().name);
        });
    }

    private UIVisualTheme ResolveVisualTheme()
    {
        if (visualTheme != null)
        {
            return visualTheme;
        }

        PauseMenu pauseMenu = FindFirstObjectByType<PauseMenu>(FindObjectsInactive.Include);
        if (pauseMenu != null && pauseMenu.visualTheme != null)
        {
            return pauseMenu.visualTheme;
        }

        return null;
    }

    private static void PlayReloadContinueSound()
    {
        AudioManager audioManager = AudioManager.Instance;
        if (audioManager != null)
        {
            audioManager.PlaySfx(AudioEventNames.UIConfirm);
        }
    }

    void BuildInterface()
    {
        if (interfaceBuilt)
        {
            return;
        }

        interfaceBuilt = true;
        if (interfaceFont == null)
        {
            interfaceFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        if (titleFont == null)
        {
            titleFont = interfaceFont;
        }

        if (mainPanel == null)
        {
            mainPanel = GetComponent<CanvasGroup>();
        }

        if (mainPanel == null)
        {
            mainPanel = gameObject.AddComponent<CanvasGroup>();
        }

        RectTransform root = GetComponent<RectTransform>();
        Stretch(root);
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            Destroy(transform.GetChild(i).gameObject);
        }

        Image background = CreateImage("通关暗幕", transform, new Color(0.01f, 0.025f, 0.02f, 0.94f));
        completionBackground = background;
        prologueCue = gameObject.AddComponent<AudioSource>();
        prologueCue.playOnAwake = false;
        prologueCue.ignoreListenerPause = true;
        prologueCue.clip = Resources.Load<AudioClip>("UI/PrologueClose");
        prologueCue.volume = .65f;
        Stretch(background.rectTransform);
        background.raycastTarget = true;
        Shader smokeShader = Resources.Load<Shader>("UI/PrologueSmokeBackdrop");
        if (smokeShader != null && smokeShader.isSupported)
        {
            GameObject smoke = new GameObject("序章烟雾", typeof(RectTransform), typeof(RawImage));
            smoke.transform.SetParent(transform, false);
            prologueSmoke = smoke.GetComponent<RawImage>();
            prologueSmokeMaterial = new Material(smokeShader);
            prologueSmoke.material = prologueSmokeMaterial;
            prologueSmoke.raycastTarget = false;
            prologueSmoke.enabled = false;
            SetAnchors(prologueSmoke.rectTransform, new Vector2(-.10f, -.12f), new Vector2(.76f, .76f));
        }
        titleText = CreateText("通关标题", transform, "第一章完成", titleFont, 72, FontStyle.Bold);
        SetAnchors(titleText.rectTransform, new Vector2(0.2f, 0.68f), new Vector2(0.8f, 0.84f));
        routeText = CreateText("通关路线", transform, string.Empty, interfaceFont, 30, FontStyle.Bold);
        routeText.color = new Color(0.72f, 0.95f, 0.76f, 1f);
        SetAnchors(routeText.rectTransform, new Vector2(0.28f, 0.59f), new Vector2(0.72f, 0.67f));
        resultText = CreateText("通关数据", transform, string.Empty, interfaceFont, 24, FontStyle.Normal);
        resultText.lineSpacing = 1.3f;
        SetAnchors(resultText.rectTransform, new Vector2(0.3f, 0.36f), new Vector2(0.7f, 0.57f));
        optionButtons = new Button[2];
        optionTexts = new Text[2];
        optionButtons[0] = CreateOptionButton("重新挑战按钮", "重新挑战", 0, 0.075f, 0.137f);
        optionButtons[1] = CreateOptionButton("返回标题按钮", "返回标题画面", 1, 0.075f, 0.137f);
        Image indicator = CreateImage("选择指示线", optionButtons[0].transform, new Color(0.6f, 0.95f, 0.7f, 1f));
        selectionIndicator = indicator.rectTransform;
        hintText = CreateText("操作提示", transform, "鼠标左键／回车  确定", interfaceFont, 16, FontStyle.Normal);
        hintText.color = new Color(1f, 1f, 1f, 0.58f);
        SetAnchors(hintText.rectTransform, new Vector2(0.32f, 0.07f), new Vector2(0.68f, 0.12f));
        foreach (Button button in optionButtons)
        {
            button.interactable = false;
        }

        selectionIndicator.gameObject.SetActive(false);
    }

    Button CreateOptionButton(string objectName, string label, int index, float minimumY, float maximumY)
    {
        GameObject buttonObject = new GameObject(objectName, typeof(RectTransform), typeof(Image), typeof(Button));
        buttonObject.transform.SetParent(transform, false);
        float left = 0.57f + index * 0.18f;
        SetAnchors(buttonObject.GetComponent<RectTransform>(), new Vector2(left, minimumY), new Vector2(left + 0.17f, maximumY));
        Image image = buttonObject.GetComponent<Image>();
        image.color = Color.clear;
        Button button = buttonObject.GetComponent<Button>();
        button.transition = Selectable.Transition.None;
        int capturedIndex = index;
        button.onClick.AddListener(() => ExecuteOption(capturedIndex));
        optionTexts[index] = CreateText("文字", buttonObject.transform, label, interfaceFont, 23, FontStyle.Normal);
        GameOverScreen.ConfigureTerminalOption(buttonObject.transform, optionTexts[index], index);
        EventTrigger trigger = buttonObject.AddComponent<EventTrigger>();
        EventTrigger.Entry enter = new EventTrigger.Entry
        {
            eventID = EventTriggerType.PointerEnter
        };
        enter.callback.AddListener( /* 中文含义：当前流程中不使用的传入结果。 */_ =>
        {
            if (!canInteract || selectedIndex == capturedIndex)
            {
                return;
            }

            selectedIndex = capturedIndex;
            global::AudioManager receiverValue10 = AudioManager.Instance;
            if (!global::System.Object.ReferenceEquals(receiverValue10, null))
            {
                receiverValue10.PlaySfx(AudioEventNames.UIHover);
            }

            UpdateSelection();
        });
        trigger.triggers.Add(enter);
        return button;
    }

    static Image CreateImage(string objectName, Transform parent, Color color)
    {
        GameObject imageObject = new GameObject(objectName, typeof(RectTransform), typeof(Image));
        imageObject.transform.SetParent(parent, false);
        Image image = imageObject.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    static Text CreateText(string objectName, Transform parent, string value, Font font, int size, FontStyle style)
    {
        GameObject textObject = new GameObject(objectName, typeof(RectTransform), typeof(Text));
        textObject.transform.SetParent(parent, false);
        Text text = textObject.GetComponent<Text>();
        text.font = font;
        text.text = value;
        text.fontSize = size;
        text.fontStyle = style;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = Color.white;
        text.raycastTarget = false;
        text.resizeTextForBestFit = true;
        text.resizeTextMinSize = Mathf.Max(14, size - 20);
        text.resizeTextMaxSize = size;
        return text;
    }

    static void SetAnchors(RectTransform rect, Vector2 minimum, Vector2 maximum)
    {
        rect.anchorMin = minimum;
        rect.anchorMax = maximum;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    static void Stretch(RectTransform rect)
    {
        if (rect == null)
        {
            return;
        }

        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }
}
