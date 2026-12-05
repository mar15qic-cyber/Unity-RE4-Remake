using System;
using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 游戏死亡结算画面：红色闪现、暗化、结算数据、重新挑战与返回标题。
/// </summary>
public class GameOverScreen : MonoBehaviour
{
    [Header("面板引用")]
    public CanvasGroup mainPanel;
    public Image darkOverlay;
    public Image redFlashOverlay;
    public Text youAreDeadText;
    public Text resultText;
    public Text hintText;
    public Text[] optionTexts;
    [Header("指示条")]
    public RectTransform selectionIndicator;
    /// <summary>留空时从资源目录读取默认配置。优先使用集中配置；留空时从资源目录读取默认配置。</summary>
    [Header("视觉资源")]
    [Tooltip("优先使用集中配置；留空时从资源目录读取默认配置。")]
    public GameOverVisualConfig visualConfig;
    /// <summary>死亡标题字体，默认与开始界面标题一致。</summary>
    [Tooltip("死亡标题字体，默认与开始界面标题一致。")]
    public Font titleFont;
    public Font interfaceFont;
    public Sprite buttonSprite;
    [Header("动效参数")]
    public float redFlashDuration = 0.4f;
    public float darkenDelay = 0.3f;
    public float darkenDuration = 0.6f;
    public float textRevealDuration = 1.2f;
    public float optionsDelay = 1.5f;
    [Header("颜色")]
    public Color selectedColor = new Color(0.85f, 0.1f, 0.1f, 1f);
    public Color normalColor = new Color(1f, 1f, 1f, 0.72f);
    public Color darkColor = new Color(0.01f, 0.012f, 0.016f, 0.9f);
    private RawImage deathTitleFilm;
    private const int DeathTitleColumns = 6;
    private const int DeathTitleRows = 8;
    private const int DeathTitleFrames = DeathTitleColumns * DeathTitleRows;
    private Button[] optionButtons = Array.Empty<Button>();
    private int selectedIndex;
    private bool canInteract;
    private bool isActive;
    private bool interfaceBuilt;
    void Start()
    {
        ResolveVisualAssets();
        BuildInterface();
        if (isActive)
        {
            return;
        }

        ResetVisualState();
        if (mainPanel != null)
        {
            mainPanel.gameObject.SetActive(false);
        }
    }

    /// <summary>触发展示死亡结算画面（模态登记与暂停/输入许可由 GameUIManager 统一发起）。</summary>
    public void Show()
    {
        if (isActive)
        {
            return;
        }

        if (!interfaceBuilt)
        {
            ResolveVisualAssets();
            BuildInterface();
        }

        isActive = true;
        selectedIndex = 0;
        transform.SetAsLastSibling();
        if (mainPanel != null)
        {
            mainPanel.gameObject.SetActive(true);
        }

        ResetVisualState();
        UpdateResultText();
        global::UICursorManager receiverValue1 = UICursorManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue1, null))
        {
            receiverValue1.ShowCustomCursor();
        }

        StartCoroutine(GameOverSequence());
    }

    public void Hide()
    {
        isActive = false;
        canInteract = false;
        StopAllCoroutines();
        if (mainPanel != null)
        {
            mainPanel.gameObject.SetActive(false);
        }

        if (GameUIManager.HasInstance)
        {
            GameUIManager.Instance.UnregisterModal(this);
        }
    }

    void ResolveVisualAssets()
    {
        if (visualConfig == null)
        {
            visualConfig = Resources.Load<GameOverVisualConfig>("UI/死亡结算视觉配置");
        }

        if (visualConfig != null)
        {
            if (titleFont == null)
            {
                titleFont = visualConfig.titleFont;
            }

            if (interfaceFont == null)
            {
                interfaceFont = visualConfig.interfaceFont;
            }

            if (buttonSprite == null)
            {
                buttonSprite = visualConfig.buttonSprite;
            }
        }

        if (interfaceFont == null && optionTexts != null)
        {
            for (int i = 0; i < optionTexts.Length; i++)
            {
                if (optionTexts[i] == null || optionTexts[i].font == null)
                {
                    continue;
                }

                interfaceFont = optionTexts[i].font;
                break;
            }
        }

        if (interfaceFont == null)
        {
            interfaceFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        if (titleFont == null)
        {
            titleFont = interfaceFont;
        }
    }

    void BuildInterface()
    {
        if (interfaceBuilt)
        {
            return;
        }

        interfaceBuilt = true;
        if (mainPanel == null)
        {
            mainPanel = GetComponent<CanvasGroup>();
        }

        if (mainPanel == null)
        {
            mainPanel = gameObject.AddComponent<CanvasGroup>();
        }

        RectTransform root = GetComponent<RectTransform>();
        if (root != null)
        {
            Stretch(root);
        }

        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            GameObject child = transform.GetChild(i).gameObject;
            child.SetActive(false);
            Destroy(child);
        }

        darkOverlay = CreateImage("死亡暗幕", transform, new Color(darkColor.r, darkColor.g, darkColor.b, 0f));
        Stretch(darkOverlay.rectTransform);
        darkOverlay.raycastTarget = true;
        Image leftShade = CreateImage("左侧渐暗", transform, new Color(0f, 0f, 0f, 0.38f));
        SetAnchors(leftShade.rectTransform, new Vector2(0f, 0f), new Vector2(0.28f, 1f));
        Image rightShade = CreateImage("右侧渐暗", transform, new Color(0f, 0f, 0f, 0.38f));
        SetAnchors(rightShade.rectTransform, new Vector2(0.72f, 0f), new Vector2(1f, 1f));
        redFlashOverlay = CreateImage("受击红色闪现", transform, new Color(0.55f, 0f, 0f, 0f));
        Stretch(redFlashOverlay.rectTransform);
        redFlashOverlay.raycastTarget = false;
        youAreDeadText = CreateText("死亡标题", transform, "YOU ARE DEAD", titleFont, 92, TextAnchor.MiddleCenter, new Color(0.78f, 0.06f, 0.045f, 0f));
        SetAnchors(youAreDeadText.rectTransform, new Vector2(0.16f, 0.62f), new Vector2(0.84f, 0.81f));
        youAreDeadText.horizontalOverflow = HorizontalWrapMode.Overflow;
        youAreDeadText.verticalOverflow = VerticalWrapMode.Overflow;
        Texture2D titleFilm = Resources.Load<Texture2D>("UI/DeathTitleFilm");
        if (titleFilm != null)
        {
            var film = new GameObject("死亡标题原版动效", typeof(RectTransform), typeof(RawImage));
            film.transform.SetParent(transform, false);
            deathTitleFilm = film.GetComponent<RawImage>();
            deathTitleFilm.texture = titleFilm;
            deathTitleFilm.raycastTarget = false;
            deathTitleFilm.enabled = false;
            SetAnchors(deathTitleFilm.rectTransform, new Vector2(.1875f, .535185f), new Vector2(.8125f, .775926f));
            youAreDeadText.enabled = false;
        }
        Outline outline = youAreDeadText.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color(0f, 0f, 0f, 0.92f);
        outline.effectDistance = new Vector2(4f, -4f);
        Image divider = CreateImage("标题分隔线", transform, new Color(0.7f, 0.07f, 0.05f, 0.78f));
        SetAnchors(divider.rectTransform, new Vector2(0.28f, 0.59f), new Vector2(0.72f, 0.594f));
        if (deathTitleFilm != null)
        {
            divider.gameObject.SetActive(false);
        }
        resultText = CreateText("本局结算", transform, string.Empty, interfaceFont, 22, TextAnchor.MiddleCenter, new Color(1f, 1f, 1f, 0f));
        SetAnchors(resultText.rectTransform, new Vector2(0.22f, 0.39f), new Vector2(0.78f, 0.56f));
        resultText.lineSpacing = 1.25f;
        optionButtons = new Button[2];
        optionTexts = new Text[2];
        optionButtons[0] = CreateOptionButton("重新挑战按钮", "重新挑战", 0, new Vector2(0.31f, 0.115f), new Vector2(0.49f, 0.177f));
        optionButtons[1] = CreateOptionButton("返回标题按钮", "返回标题画面", 1, new Vector2(0.51f, 0.115f), new Vector2(0.69f, 0.177f));
        Image indicator = CreateImage("选择指示线", optionButtons[0].transform, selectedColor);
        selectionIndicator = indicator.rectTransform;
        selectionIndicator.anchorMin = new Vector2(0f, 0.12f);
        selectionIndicator.anchorMax = new Vector2(0f, 0.88f);
        selectionIndicator.pivot = new Vector2(0f, 0.5f);
        selectionIndicator.anchoredPosition = Vector2.zero;
        selectionIndicator.sizeDelta = new Vector2(5f, 0f);
        hintText = CreateText("操作提示", transform, string.Empty, interfaceFont, 16, TextAnchor.MiddleCenter, new Color(1f, 1f, 1f, 0f));
        SetAnchors(hintText.rectTransform, new Vector2(0.34f, 0.07f), new Vector2(0.66f, 0.12f));
    }

    Button CreateOptionButton(string objectName, string label, int index, Vector2 anchorMin, Vector2 anchorMax)
    {
        GameObject go = new GameObject(objectName, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(transform, false);
        SetAnchors(go.GetComponent<RectTransform>(), anchorMin, anchorMax);
        Image image = go.GetComponent<Image>();
        image.color = Color.clear;
        Button button = go.GetComponent<Button>();
        button.transition = Selectable.Transition.None;
        button.interactable = false;
        Text labelText = CreateText("文字", go.transform, label, interfaceFont, 23, TextAnchor.MiddleCenter, new Color(1f, 1f, 1f, 0f));
        optionTexts[index] = labelText;
        ConfigureTerminalOption(go.transform, labelText, index);
        int capturedIndex = index;
        button.onClick.AddListener(() => ExecuteOption(capturedIndex));
        EventTrigger trigger = go.AddComponent<EventTrigger>();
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
            PlayHoverSound();
            UpdateSelection();
        });
        trigger.triggers.Add(enter);
        return button;
    }

    IEnumerator GameOverSequence()
    {
        if (redFlashOverlay != null)
        {
            redFlashOverlay.gameObject.SetActive(true);
            Color flash = redFlashOverlay.color;
            float elapsed = 0f;
            while (elapsed < redFlashDuration)
            {
                elapsed += Time.unscaledDeltaTime;
                float progress = Mathf.Clamp01(elapsed / redFlashDuration);
                if (progress < 0.3f)
                {
                    flash.a = Mathf.Lerp(0f, 0.72f, progress / 0.3f);
                }
                else
                {
                    flash.a = Mathf.Lerp(0.72f, 0f, (progress - 0.3f) / 0.7f);
                }

                redFlashOverlay.color = flash;
                yield return null;
            }

            flash.a = 0f;
            redFlashOverlay.color = flash;
            redFlashOverlay.gameObject.SetActive(false);
        }

        yield return new WaitForSecondsRealtime(darkenDelay);
        if (darkOverlay != null)
        {
            float elapsed = 0f;
            Color dark = darkOverlay.color;
            while (elapsed < darkenDuration)
            {
                elapsed += Time.unscaledDeltaTime;
                float progress = Mathf.Clamp01(elapsed / darkenDuration);
                progress = 1f - Mathf.Pow(1f - progress, 3f);
                dark.a = Mathf.Lerp(0f, darkColor.a, progress);
                darkOverlay.color = dark;
                yield return null;
            }

            dark.a = darkColor.a;
            darkOverlay.color = dark;
        }

        if (deathTitleFilm != null)
        {
            deathTitleFilm.enabled = true;
            float start = Time.unscaledTime;
            int frame = 0;
            while (frame < DeathTitleFrames - 1)
            {
                frame = Mathf.Min(DeathTitleFrames - 1, Mathf.FloorToInt((Time.unscaledTime - start) * 24f));
                float x = (frame % DeathTitleColumns) / (float)DeathTitleColumns;
                float y = (DeathTitleRows - 1 - frame / DeathTitleColumns) / (float)DeathTitleRows;
                deathTitleFilm.uvRect = new Rect(x, y, 1f / DeathTitleColumns, 1f / DeathTitleRows);
                yield return null;
            }
        }
        else if (youAreDeadText != null)
        {
            float elapsed = 0f;
            RectTransform titleRect = youAreDeadText.rectTransform;
            while (elapsed < textRevealDuration)
            {
                elapsed += Time.unscaledDeltaTime;
                float progress = Mathf.Clamp01(elapsed / textRevealDuration);
                if (progress < 0.5f)
                {
                    progress = 2f * progress * progress;
                }
                else
                {
                    progress = 1f - Mathf.Pow(-2f * progress + 2f, 2f) / 2f;
                }

                Color titleColor = youAreDeadText.color;
                titleColor.a = progress;
                youAreDeadText.color = titleColor;
                titleRect.localScale = Vector3.one * Mathf.Lerp(0.92f, 1f, progress);
                yield return null;
            }
        }

        yield return FadeText(resultText, 0.45f, 0.82f);
        yield return new WaitForSecondsRealtime(optionsDelay);
        for (int i = 0; i < optionButtons.Length; i++)
        {
            yield return FadeOption(i, 0.18f);
        }

        yield return FadeText(hintText, 0.2f, 0.55f);
        selectedIndex = 0;
        canInteract = true;
        mainPanel.interactable = true;
        for (int i = 0; i < optionButtons.Length; i++)
        {
            optionButtons[i].interactable = true;
        }

        UpdateSelection();
    }

    IEnumerator FadeOption(int index, float duration)
    {
        if (index < 0 || index >= optionButtons.Length)
        {
            yield break;
        }

        Text label = optionTexts[index];
        CanvasGroup option = optionButtons[index].GetComponent<CanvasGroup>();
        label.color = Color.white;
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            option.alpha = Mathf.Clamp01(elapsed / duration);
            yield return null;
        }

        option.alpha = 1f;
    }

    IEnumerator FadeText(Text text, float duration, float targetAlpha)
    {
        if (text == null)
        {
            yield break;
        }

        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            Color color = text.color;
            color.a = Mathf.Lerp(0f, targetAlpha, Mathf.Clamp01(elapsed / duration));
            text.color = color;
            yield return null;
        }
    }

    void ResetVisualState()
    {
        StopAllCoroutines();
        canInteract = false;
        if (mainPanel != null)
        {
            mainPanel.alpha = 1f;
            mainPanel.interactable = false;
            mainPanel.blocksRaycasts = true;
        }

        SetImageAlpha(darkOverlay, 0f);
        SetImageAlpha(redFlashOverlay, 0f);
        if (redFlashOverlay != null)
        {
            redFlashOverlay.gameObject.SetActive(false);
        }

        SetTextAlpha(youAreDeadText, 0f);
        if (deathTitleFilm != null)
        {
            deathTitleFilm.enabled = false;
        }
        SetTextAlpha(resultText, 0f);
        SetTextAlpha(hintText, 0f);
        for (int i = 0; i < optionButtons.Length; i++)
        {
            optionButtons[i].interactable = false;
            optionButtons[i].GetComponent<CanvasGroup>().alpha = 0f;
            SetTextAlpha(optionTexts[i], 0f);
        }

        if (selectionIndicator != null)
        {
            selectionIndicator.gameObject.SetActive(false);
        }
    }

    void Update()
    {
        if (!isActive || !canInteract)
        {
            return;
        }

        HandleKeyboardInput();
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

    void Navigate(int direction)
    {
        int next = Mathf.Clamp(selectedIndex + direction, 0, optionTexts.Length - 1);
        if (next == selectedIndex)
        {
            return;
        }

        selectedIndex = next;
        PlayHoverSound();
        UpdateSelection();
    }

    void UpdateSelection()
    {
        for (int index = 0; index < optionTexts.Length; index++)
        {
            Text label = optionTexts[index];
            label.color = normalColor;
            if (index == selectedIndex)
            {
                label.color = Color.white;
            }
        }
    }

    internal static void ConfigureTerminalOption(Transform button, Text label, int index)
    {
        button.gameObject.AddComponent<CanvasGroup>();
        string glyphName = "Key_Space";
        if (index == 1)
        {
            glyphName = "Key_Escape";
        }

        Texture2D texture = Resources.Load<Texture2D>("NativeInteractionArt/" + glyphName);
        if (texture != null)
        {
            GameObject holder = new GameObject("键位范围", typeof(RectTransform));
            holder.transform.SetParent(button, false);
            SetAnchors(holder.GetComponent<RectTransform>(), new Vector2(0.04f, 0.23f), new Vector2(0.30f, 0.77f));
            GameObject glyph = new GameObject("原版键位", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter));
            glyph.transform.SetParent(holder.transform, false);
            RawImage image = glyph.GetComponent<RawImage>();
            image.texture = texture;
            image.raycastTarget = false;
            AspectRatioFitter aspect = glyph.GetComponent<AspectRatioFitter>();
            aspect.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            aspect.aspectRatio = (float)texture.width / texture.height;
        }

        label.alignment = TextAnchor.MiddleLeft;
        SetAnchors(label.rectTransform, new Vector2(0.35f, 0f), Vector2.one);
    }

    void UpdateResultText()
    {
        if (resultText == null)
        {
            return;
        }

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
        resultText.text = "本局结算\n" + "普通敌人  " + progress.GanadoKills + "/" + progress.GanadoTarget + "     电锯敌人  " + progress.SawmanKills + "/" + progress.SawmanTarget + "     时间  " + elapsed.ToString(@"mm\:ss");
    }

    /// <summary>确认结算选项，并保持本局暂停直到目标场景加载。</summary>
    void ExecuteOption(int index)
    {
        if (!canInteract)
        {
            return;
        }

        canInteract = false;
        PlayConfirmSound();
        if (GameManager.HasInstance)
        {
            GameManager.Instance.HoldPauseForSceneExit();
        }

        if (GameUIManager.HasInstance)
        {
            GameUIManager.Instance.ClearAllModals();
        }

        if (index == 0)
        {
            SceneManager.LoadScene(SceneManager.GetActiveScene().name);
            return;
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
            Debug.LogError("[死亡结算] 找不到可用的开始场景。");
        }
    }

    Image CreateImage(string objectName, Transform parent, Color color)
    {
        GameObject go = new GameObject(objectName, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        Image image = go.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    Text CreateText(string objectName, Transform parent, string value, Font font, int size, TextAnchor alignment, Color color)
    {
        GameObject go = new GameObject(objectName, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        Text text = go.GetComponent<Text>();
        text.font = font;
        text.text = value;
        text.fontSize = size;
        text.alignment = alignment;
        text.color = color;
        text.raycastTarget = false;
        text.resizeTextForBestFit = true;
        text.resizeTextMinSize = Mathf.Max(14, size - 24);
        text.resizeTextMaxSize = size;
        return text;
    }

    static void SetAnchors(RectTransform rect, Vector2 min, Vector2 max)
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

    void SetImageAlpha(Image image, float alpha)
    {
        if (image == null)
        {
            return;
        }

        Color color = image.color;
        color.a = alpha;
        image.color = color;
    }

    void SetTextAlpha(Text text, float alpha)
    {
        if (text == null)
        {
            return;
        }

        Color color = text.color;
        color.a = alpha;
        text.color = color;
    }

    void PlayHoverSound()
    {
        global::AudioManager receiverValue19 = AudioManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue19, null))
        {
            receiverValue19.PlaySfx(AudioEventNames.UIHover);
        }
    }

    void PlayConfirmSound()
    {
        global::AudioManager receiverValue20 = AudioManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue20, null))
        {
            receiverValue20.PlaySfx(AudioEventNames.UIConfirm);
        }
    }
}
