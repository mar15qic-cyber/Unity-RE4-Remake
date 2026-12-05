using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 教学操作提示界面，只负责显示按键块、操作文字和淡入淡出。
/// </summary>
public class TutorialPromptUI : MonoBehaviour
{
    [Header("界面引用")]
    public CanvasGroup promptGroup;
    public RectTransform panelRoot;
    public RectTransform keyContainer;
    public Text promptText;
    [Header("样式")]
    public Vector2 anchoredPosition = new Vector2(210f, 58f);
    public Vector2 panelPadding = new Vector2(18f, 10f);
    public Vector2 keySize = new Vector2(42f, 34f);
    public float keySpacing = 8f;
    public Color panelColor = new Color(0.03f, 0.03f, 0.03f, 0.58f);
    public Color keyColor = new Color(0.12f, 0.12f, 0.12f, 0.76f);
    public Color keyBorderColor = new Color(0.82f, 0.82f, 0.82f, 0.62f);
    public Color textColor = new Color(0.96f, 0.94f, 0.9f, 1f);
    /// <summary>界面淡入淡出的持续时间。</summary>
    [Header("淡入淡出")]
    [Min(0.01f)]
    public float fadeDuration = 0.18f;
    private readonly List<GameObject> spawnedObjects = new List<GameObject>();
    private Coroutine fadeRoutine;
    private Coroutine autoHideRoutine;
    private bool hasShownPrompt;
    void Start()
    {
        EnsureRuntimeTree();
        if (!hasShownPrompt)
        {
            HideImmediate();
        }
    }

    public void ShowPrompt(string[] keyLabels, string actionText, float visibleSeconds, bool showPlusSigns)
    {
        EnsureRuntimeTree();
        RebuildKeys(keyLabels, showPlusSigns);
        hasShownPrompt = true;
        if (promptText != null)
        {
            promptText.text = actionText;
        }

        if (promptGroup != null)
        {
            promptGroup.gameObject.SetActive(true);
        }

        StartFade(1f);
        if (autoHideRoutine != null)
        {
            StopCoroutine(autoHideRoutine);
        }

        if (visibleSeconds > 0f)
        {
            autoHideRoutine = StartCoroutine(HideAfterSeconds(visibleSeconds));
        }
        else
        {
            autoHideRoutine = null;
        }
    }

    public void HideAfter(float seconds)
    {
        if (autoHideRoutine != null)
        {
            StopCoroutine(autoHideRoutine);
        }

        autoHideRoutine = StartCoroutine(HideAfterSeconds(seconds));
    }

    public void Hide()
    {
        if (autoHideRoutine != null)
        {
            StopCoroutine(autoHideRoutine);
            autoHideRoutine = null;
        }

        StartFade(0f);
    }

    public void HideImmediate()
    {
        if (promptGroup == null)
        {
            return;
        }

        promptGroup.alpha = 0f;
        promptGroup.interactable = false;
        promptGroup.blocksRaycasts = false;
        promptGroup.gameObject.SetActive(false);
    }

    private void EnsureRuntimeTree()
    {
        if (promptGroup != null && panelRoot != null && keyContainer != null && promptText != null)
        {
            return;
        }

        Canvas canvas = GetComponentInParent<Canvas>();
        if (canvas == null)
        {
            canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 180;
            CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
        }

        if (promptGroup == null)
        {
            GameObject groupObject = new GameObject("教学操作提示", typeof(RectTransform), typeof(CanvasGroup));
            groupObject.transform.SetParent(transform, false);
            promptGroup = groupObject.GetComponent<CanvasGroup>();
            RectTransform groupRect = groupObject.GetComponent<RectTransform>();
            groupRect.anchorMin = new Vector2(0.5f, 0.5f);
            groupRect.anchorMax = new Vector2(0.5f, 0.5f);
            groupRect.pivot = new Vector2(0.5f, 0.5f);
            groupRect.anchoredPosition = anchoredPosition;
        }

        if (panelRoot == null)
        {
            GameObject panelObject = new GameObject("提示框背景", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(ContentSizeFitter));
            panelObject.transform.SetParent(promptGroup.transform, false);
            panelRoot = panelObject.GetComponent<RectTransform>();
            panelRoot.anchorMin = new Vector2(0.5f, 0.5f);
            panelRoot.anchorMax = new Vector2(0.5f, 0.5f);
            panelRoot.pivot = new Vector2(0.5f, 0.5f);
            Image panelImage = panelObject.GetComponent<Image>();
            panelImage.color = panelColor;
            panelImage.raycastTarget = false;
            HorizontalLayoutGroup layout = panelObject.GetComponent<HorizontalLayoutGroup>();
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.spacing = 14f;
            layout.padding = new RectOffset(Mathf.RoundToInt(panelPadding.x), Mathf.RoundToInt(panelPadding.x), Mathf.RoundToInt(panelPadding.y), Mathf.RoundToInt(panelPadding.y));
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            ContentSizeFitter fitter = panelObject.GetComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        }

        if (keyContainer == null)
        {
            GameObject keyRoot = new GameObject("按键组", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            keyRoot.transform.SetParent(panelRoot, false);
            keyContainer = keyRoot.GetComponent<RectTransform>();
            HorizontalLayoutGroup keyLayout = keyRoot.GetComponent<HorizontalLayoutGroup>();
            keyLayout.childAlignment = TextAnchor.MiddleCenter;
            keyLayout.spacing = keySpacing;
            keyLayout.childControlWidth = true;
            keyLayout.childControlHeight = true;
            keyLayout.childForceExpandWidth = false;
            keyLayout.childForceExpandHeight = false;
        }

        if (promptText == null)
        {
            GameObject textObject = new GameObject("操作文字", typeof(RectTransform), typeof(Text), typeof(LayoutElement));
            textObject.transform.SetParent(panelRoot, false);
            promptText = textObject.GetComponent<Text>();
            promptText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            promptText.fontSize = 25;
            promptText.alignment = TextAnchor.MiddleCenter;
            promptText.color = textColor;
            promptText.raycastTarget = false;
            promptText.horizontalOverflow = HorizontalWrapMode.Overflow;
            promptText.verticalOverflow = VerticalWrapMode.Overflow;
            LayoutElement layoutElement = textObject.GetComponent<LayoutElement>();
            layoutElement.minWidth = 96f;
            layoutElement.minHeight = keySize.y;
        }

        promptGroup.interactable = false;
        promptGroup.blocksRaycasts = false;
    }

    private void RebuildKeys(string[] keyLabels, bool showPlusSigns)
    {
        ClearSpawnedObjects();
        if (keyLabels == null)
        {
            return;
        }

        for (int i = 0; i < keyLabels.Length; i++)
        {
            CreateKeyBlock(keyLabels[i]);
            if (showPlusSigns && i < keyLabels.Length - 1)
            {
                CreatePlusSign();
            }
        }
    }

    private void CreateKeyBlock(string label)
    {
        GameObject keyObject = new GameObject("按键_" + label, typeof(RectTransform), typeof(Image), typeof(LayoutElement), typeof(Outline));
        keyObject.transform.SetParent(keyContainer, false);
        spawnedObjects.Add(keyObject);
        Image background = keyObject.GetComponent<Image>();
        background.color = keyColor;
        background.raycastTarget = false;
        Outline outline = keyObject.GetComponent<Outline>();
        outline.effectColor = keyBorderColor;
        outline.effectDistance = new Vector2(1.2f, -1.2f);
        LayoutElement layoutElement = keyObject.GetComponent<LayoutElement>();
        float width;
        if (label != null && label.Length > 1)
        {
            width = Mathf.Max(keySize.x, label.Length * 23f);
        }
        else
        {
            width = keySize.x;
        }

        layoutElement.minWidth = width;
        layoutElement.minHeight = keySize.y;
        layoutElement.preferredWidth = width;
        layoutElement.preferredHeight = keySize.y;
        GameObject textObject = new GameObject("按键文字", typeof(RectTransform), typeof(Text));
        textObject.transform.SetParent(keyObject.transform, false);
        RectTransform textRect = textObject.GetComponent<RectTransform>();
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = Vector2.zero;
        textRect.offsetMax = Vector2.zero;
        Text text = textObject.GetComponent<Text>();
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.text = label;
        global::UnityEngine.UI.Text assignmentReceiver3 = text;
        if (label != null && label.Length > 1)
        {
            assignmentReceiver3.fontSize = 18;
        }
        else
        {
            assignmentReceiver3.fontSize = 23;
        }

        text.fontStyle = FontStyle.Bold;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = textColor;
        text.raycastTarget = false;
    }

    private void CreatePlusSign()
    {
        GameObject plusObject = new GameObject("加号", typeof(RectTransform), typeof(Text), typeof(LayoutElement));
        plusObject.transform.SetParent(keyContainer, false);
        spawnedObjects.Add(plusObject);
        Text text = plusObject.GetComponent<Text>();
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.text = "+";
        text.fontSize = 24;
        text.fontStyle = FontStyle.Bold;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = textColor;
        text.raycastTarget = false;
        LayoutElement layoutElement = plusObject.GetComponent<LayoutElement>();
        layoutElement.minWidth = 12f;
        layoutElement.minHeight = keySize.y;
    }

    private void ClearSpawnedObjects()
    {
        for (int i = 0; i < spawnedObjects.Count; i++)
        {
            if (spawnedObjects[i] != null)
            {
                Destroy(spawnedObjects[i]);
            }
        }

        spawnedObjects.Clear();
    }

    private void StartFade(float targetAlpha)
    {
        if (fadeRoutine != null)
        {
            StopCoroutine(fadeRoutine);
        }

        fadeRoutine = StartCoroutine(FadeTo(targetAlpha));
    }

    private IEnumerator HideAfterSeconds(float seconds)
    {
        yield return new WaitForSecondsRealtime(seconds);
        StartFade(0f);
        autoHideRoutine = null;
    }

    private IEnumerator FadeTo(float targetAlpha)
    {
        if (promptGroup == null)
        {
            yield break;
        }

        float startAlpha = promptGroup.alpha;
        float elapsed = 0f;
        while (elapsed < fadeDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / fadeDuration);
            promptGroup.alpha = Mathf.Lerp(startAlpha, targetAlpha, t);
            yield return null;
        }

        promptGroup.alpha = targetAlpha;
        if (Mathf.Approximately(targetAlpha, 0f))
        {
            promptGroup.gameObject.SetActive(false);
        }
    }
}
