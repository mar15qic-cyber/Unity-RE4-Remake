using UnityEngine;
using UnityEngine.UI;
using System.Collections;

/// <summary>
/// 波次清空结算面板
/// 从下方滑入，数字跳表动画，2.5秒后自动消失
/// </summary>
public class WaveClearedUI : MonoBehaviour
{
    [Header("面板引用")]
    public CanvasGroup panel;
    public RectTransform panelRect;
    [Header("结算文本")]
    public Text scoreText;
    public Text killsText;
    [Header("动效参数")]
    public float slideUpDuration = 0.35f;
    public float countUpDuration = 0.5f;
    public float autoHideDelay = 2.5f;
    /// <summary>自动消失后的回调</summary>
    [HideInInspector]
    public System.Action onHidden;
    private Vector2 originalPosition;
    private Coroutine autoHideRoutine;
    void Start()
    {
        if (panelRect == null && panel != null)
        {
            panelRect = panel.GetComponent<RectTransform>();
        }

        if (panelRect != null)
        {
            originalPosition = panelRect.anchoredPosition;
        }

        if (panel != null)
        {
            panel.alpha = 0f;
            panel.gameObject.SetActive(false);
        }
    }

    /// <summary>显示波次结算</summary>
    public void Show(int score, int kills)
    {
        if (panel == null)
        {
            return;
        }

        if (autoHideRoutine != null)
        {
            StopCoroutine(autoHideRoutine);
        }

        panel.gameObject.SetActive(true);
        StartCoroutine(ShowSequence(score, kills));
    }

    IEnumerator ShowSequence(int score, int kills)
    {
        // 从下方滑入
        if (panelRect != null)
        {
            Vector2 startPos = originalPosition + Vector2.down * 120f;
            panelRect.anchoredPosition = startPos;
            float elapsed = 0f;
            while (elapsed < slideUpDuration)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = elapsed / slideUpDuration;
                t = 1f - Mathf.Pow(1f - t, 3f);
                panelRect.anchoredPosition = Vector2.Lerp(startPos, originalPosition, t);
                yield return null;
            }

            panelRect.anchoredPosition = originalPosition;
        }

        // 淡入
        float fadeElapsed = 0f;
        while (fadeElapsed < 0.2f)
        {
            fadeElapsed += Time.unscaledDeltaTime;
            panel.alpha = Mathf.Lerp(0f, 1f, fadeElapsed / 0.2f);
            yield return null;
        }

        panel.alpha = 1f;
        // 数字跳表
        yield return StartCoroutine(CountUpDisplay(score, kills));
        // 等待后自动消失
        yield return new WaitForSecondsRealtime(autoHideDelay);
        yield return StartCoroutine(HideSequence());
    }

    IEnumerator CountUpDisplay(int targetScore, int targetKills)
    {
        float elapsed = 0f;
        float startScore = 0f;
        float startKills = 0f;
        while (elapsed < countUpDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = elapsed / countUpDuration;
            t = 1f - Mathf.Pow(1f - t, 3f);
            int currentScore = Mathf.RoundToInt(Mathf.Lerp(startScore, targetScore, t));
            int currentKills = Mathf.RoundToInt(Mathf.Lerp(startKills, targetKills, t));
            if (scoreText != null)
            {
                scoreText.text = currentScore.ToString();
            }

            if (killsText != null)
            {
                killsText.text = currentKills.ToString();
            }

            yield return null;
        }

        if (scoreText != null)
        {
            scoreText.text = targetScore.ToString();
        }

        if (killsText != null)
        {
            killsText.text = targetKills.ToString();
        }
    }

    IEnumerator HideSequence()
    {
        // 向下滑出 + 淡出
        float elapsed = 0f;
        float duration = 0.3f;
        float startAlpha = panel.alpha;
        Vector2 startPos;
        if (panelRect != null)
        {
            startPos = panelRect.anchoredPosition;
        }
        else
        {
            startPos = Vector2.zero;
        }

        Vector2 endPos = startPos + Vector2.down * 80f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = elapsed / duration;
            t = 1f - Mathf.Pow(1f - t, 3f);
            panel.alpha = Mathf.Lerp(startAlpha, 0f, t);
            if (panelRect != null)
            {
                panelRect.anchoredPosition = Vector2.Lerp(startPos, endPos, t);
            }

            yield return null;
        }

        panel.alpha = 0f;
        panel.gameObject.SetActive(false);
        if (panelRect != null)
        {
            panelRect.anchoredPosition = originalPosition;
        }

        global::System.Action receiverValue2 = onHidden;
        if (!global::System.Object.ReferenceEquals(receiverValue2, null))
        {
            receiverValue2.Invoke();
        }
    }

    /// <summary>立即隐藏（不带动画）</summary>
    public void HideImmediate()
    {
        if (autoHideRoutine != null)
        {
            StopCoroutine(autoHideRoutine);
        }

        if (panel != null)
        {
            panel.alpha = 0f;
            panel.gameObject.SetActive(false);
        }

        if (panelRect != null)
        {
            panelRect.anchoredPosition = originalPosition;
        }
    }
}
