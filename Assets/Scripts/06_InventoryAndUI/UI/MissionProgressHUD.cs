using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>第一章任务常驻进度界面。</summary>
public class MissionProgressHUD : MonoBehaviour
{
    [Header("界面引用")]
    public CanvasGroup rootGroup;
    public Text titleText;
    public Text timerText;
    public Text ganadoProgressText;
    public Text sawmanProgressText;
    [Header("字体")]
    public Font interfaceFont;
    private ChapterOneMissionManager missionManager;
    private GameManager gameManager;
    private bool interfaceBuilt;
    private bool siegeAnnounced;
    private bool storyHudSuppressed;
    private Text siegeTitle;
    private Coroutine siegeNotice;

    internal void SetStoryHudSuppressed(bool suppressed)
    {
        storyHudSuppressed = suppressed;
        if (suppressed)
        {
            Unbind();
            Hide();
        }
    }

    void Start()
    {
        if (storyHudSuppressed)
        {
            Hide();
            return;
        }

        BuildInterface();
    }

    void OnEnable() => ConnectPresentation();
    void OnDisable() => Unbind();
    internal void BindingCurrentSession(ChapterOneMissionManager mission, GameManager match)
    {
        Unbind();
        siegeAnnounced = false;
        missionManager = mission;
        gameManager = match;
        if (isActiveAndEnabled)
        {
            ConnectPresentation();
        }
    }

    void ConnectPresentation()
    {
        if (storyHudSuppressed || missionManager == null || gameManager == null)
        {
            return;
        }

        missionManager.ProgressChanged += UpdateView;
        gameManager.OnPlayerDied += Hide;
        gameManager.OnMissionCompleted += OnMissionCompleted;
        UpdateView(missionManager.LatestSnapshot);
        if (gameManager.IsTerminal)
        {
            Hide();
        }
    }

    void Unbind()
    {
        Hide();
        if (missionManager != null)
        {
            missionManager.ProgressChanged -= UpdateView;
        }

        if (gameManager != null)
        {
            gameManager.OnPlayerDied -= Hide;
            gameManager.OnMissionCompleted -= OnMissionCompleted;
        }
    }

    void OnMissionCompleted(MissionResult result)
    {
        Hide();
    }

    void Hide()
    {
        if (siegeNotice != null)
        {
            StopCoroutine(siegeNotice);
            siegeNotice = null;
        }

        if (siegeTitle != null)
        {
            siegeTitle.enabled = false;
        }

        if (rootGroup != null)
        {
            rootGroup.alpha = 0f;
            rootGroup.blocksRaycasts = false;
        }
    }

    private int lastRemainingSeconds = int.MinValue;
    private int lastGanadoKills = -1;
    private int lastGanadoTarget = -1;
    private int lastSawmanKills = -1;
    private int lastSawmanTarget = -1;

    void UpdateView(MissionProgressSnapshot progress)
    {
        if (storyHudSuppressed)
        {
            Hide();
            return;
        }

        if (!interfaceBuilt)
        {
            BuildInterface();
        }

        if (missionManager != null && missionManager.UsesBellEnding)
        {
            rootGroup.alpha = 0f;
            rootGroup.blocksRaycasts = false;
            if (progress.IsCompleted || missionManager.IsBellEnding)
            {
                Hide();
            }
            else if (progress.IsRunning && !siegeAnnounced)
            {
                siegeAnnounced = true;
                siegeNotice = StartCoroutine(RevealSiegeTitle());
            }
            return;
        }

        if (rootGroup != null)
        {
            global::UnityEngine.CanvasGroup assignmentReceiver1 = rootGroup;
            if (progress.IsCompleted ||
                (missionManager != null && missionManager.UsesBellEnding && (!progress.IsRunning || missionManager.IsBellEnding)))
            {
                assignmentReceiver1.alpha = 0f;
            }
            else
            {
                assignmentReceiver1.alpha = 1f;
            }
        }

        int remaining = Mathf.CeilToInt(progress.RemainingSeconds);
        if (timerText != null && remaining != lastRemainingSeconds)
        {
            lastRemainingSeconds = remaining;
            int minutes = remaining / 60;
            int seconds = remaining % 60;
            timerText.text = $"生存倒计时  {minutes:00}:{seconds:00}";
        }

        if (ganadoProgressText != null && (lastGanadoKills != progress.GanadoKills || lastGanadoTarget != progress.GanadoTarget))
        {
            lastGanadoKills = progress.GanadoKills;
            lastGanadoTarget = progress.GanadoTarget;
            ganadoProgressText.text = $"普通敌人  {lastGanadoKills}/{lastGanadoTarget}";
        }

        if (sawmanProgressText != null && (lastSawmanKills != progress.SawmanKills || lastSawmanTarget != progress.SawmanTarget))
        {
            lastSawmanKills = progress.SawmanKills;
            lastSawmanTarget = progress.SawmanTarget;
            sawmanProgressText.text = $"电锯敌人  {lastSawmanKills}/{lastSawmanTarget}";
        }
    }

    IEnumerator RevealSiegeTitle()
    {
        if (siegeTitle == null)
        {
            RectTransform canvas = GetComponent<RectTransform>();
            siegeTitle = CreateText("围攻目标", canvas, "抵御围攻", 25, FontStyle.Normal);
            siegeTitle.raycastTarget = false;
            siegeTitle.alignment = TextAnchor.MiddleCenter;
            RectTransform rect = siegeTitle.rectTransform;
            rect.anchorMin = new Vector2(0.26f, 0.78f);
            rect.anchorMax = new Vector2(0.74f, 0.85f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        siegeTitle.enabled = true;
        for (float elapsed = 0f; elapsed < 4.3f; elapsed += Time.unscaledDeltaTime)
        {
            float appear = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.4f, elapsed));
            float disappear = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(3.5f, 4.3f, elapsed));
            siegeTitle.color = new Color(0.94f, 0.9f, 0.81f, appear * disappear);
            yield return null;
        }

        siegeTitle.enabled = false;
        siegeNotice = null;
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

        RectTransform rootRect;
        if (rootGroup == null)
        {
            GameObject root = new GameObject("第一章任务进度", typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
            root.transform.SetParent(transform, false);
            rootRect = root.GetComponent<RectTransform>();
            rootGroup = root.GetComponent<CanvasGroup>();
            Image background = root.GetComponent<Image>();
            background.color = new Color(0.015f, 0.02f, 0.025f, 0.72f);
            background.raycastTarget = false;
        }
        else
        {
            rootRect = rootGroup.GetComponent<RectTransform>();
        }

        rootRect.anchorMin = new Vector2(0f, 1f);
        rootRect.anchorMax = new Vector2(0f, 1f);
        rootRect.pivot = new Vector2(0f, 1f);
        rootRect.anchoredPosition = new Vector2(28f, -28f);
        rootRect.sizeDelta = new Vector2(330f, 150f);
        rootGroup.alpha = 1f;
        rootGroup.interactable = false;
        rootGroup.blocksRaycasts = false;
        if (titleText == null)
        {
            titleText = CreateText("任务标题", rootRect, "第一章任务", 22, FontStyle.Bold);
        }

        if (timerText == null)
        {
            timerText = CreateText("生存倒计时", rootRect, "生存倒计时  04:00", 24, FontStyle.Bold);
        }

        if (ganadoProgressText == null)
        {
            ganadoProgressText = CreateText("普通敌人进度", rootRect, "普通敌人  0/15", 19, FontStyle.Normal);
        }

        if (sawmanProgressText == null)
        {
            sawmanProgressText = CreateText("电锯敌人进度", rootRect, "电锯敌人  0/2", 19, FontStyle.Normal);
        }

        SetLine(titleText.rectTransform, 0.71f, 0.96f);
        SetLine(timerText.rectTransform, 0.46f, 0.72f);
        SetLine(ganadoProgressText.rectTransform, 0.23f, 0.47f);
        SetLine(sawmanProgressText.rectTransform, 0.02f, 0.25f);
    }

    Text CreateText(string objectName, Transform parent, string value, int size, FontStyle style)
    {
        GameObject textObject = new GameObject(objectName, typeof(RectTransform), typeof(Text));
        textObject.transform.SetParent(parent, false);
        Text text = textObject.GetComponent<Text>();
        text.font = interfaceFont;
        text.text = value;
        text.fontSize = size;
        text.fontStyle = style;
        text.alignment = TextAnchor.MiddleLeft;
        text.color = Color.white;
        text.raycastTarget = false;
        return text;
    }

    static void SetLine(RectTransform rect, float minimumY, float maximumY)
    {
        rect.anchorMin = new Vector2(0f, minimumY);
        rect.anchorMax = new Vector2(1f, maximumY);
        rect.offsetMin = new Vector2(18f, 0f);
        rect.offsetMax = new Vector2(-18f, 0f);
    }
}
