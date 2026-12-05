using UnityEngine;
using UnityEngine.UI;
using System;
using System.Collections;

/// <summary>
/// 菜单动画控制器
/// 管理菜单项的悬停、选择、过渡动画
/// 支持DOTween以外的纯协程动画
/// </summary>
public class MenuAnimationController : MonoBehaviour
{
    [Header("悬停动画")]
    public float hoverScaleMultiplier = 1.1f;
    public float hoverDuration = 0.2f;
    public AnimationCurve hoverCurve = AnimationCurve.EaseInOut(0, 0, 1, 1);
    [Header("选择动画")]
    public float selectPunchScale = 1.2f;
    public float selectDuration = 0.3f;
    public AnimationCurve selectCurve = AnimationCurve.EaseInOut(0, 0, 1, 1);
    /// <summary>界面淡入淡出的持续时间。</summary>
    [Header("过渡动画")]
    public float fadeDuration = 0.3f;
    public float slideDuration = 0.4f;
    public AnimationCurve slideCurve = AnimationCurve.EaseInOut(0, 0, 1, 1);
    [Header("颜色动画")]
    public Color highlightColor = new Color(0.85f, 0.1f, 0.1f, 1f);
    public Color normalColor = new Color(1f, 1f, 1f, 0.7f);
    public float colorTransitionDuration = 0.2f;
    // 私有状态
    private Hashtable activeAnimations = new Hashtable();
    /// <summary>
    /// 悬停动画
    /// </summary>
    public void PlayHoverAnimation(GameObject target, bool isHovering)
    {
        if (target == null)
        {
            return;
        }

        string animationId = "hover_" + target.GetInstanceID();
        StopAnimation(animationId);
        StartCoroutine(HoverAnimationCoroutine(target, isHovering, animationId));
    }

    /// <summary>
    /// 悬停动画协程
    /// </summary>
    private IEnumerator HoverAnimationCoroutine(GameObject target, bool isHovering, string animationId)
    {
        activeAnimations[animationId] = true;
        RectTransform rectTransform = target.GetComponent<RectTransform>();
        if (rectTransform == null)
        {
            yield break;
        }

        Vector3 startScale = rectTransform.localScale;
        Vector3 targetScale;
        if (isHovering)
        {
            targetScale = Vector3.one * hoverScaleMultiplier;
        }
        else
        {
            targetScale = Vector3.one;
        }

        float elapsed = 0f;
        while (elapsed < hoverDuration)
        {
            if (!activeAnimations.ContainsKey(animationId))
            {
                yield break;
            }

            elapsed += Time.unscaledDeltaTime;
            float t = elapsed / hoverDuration;
            t = hoverCurve.Evaluate(t);
            rectTransform.localScale = Vector3.Lerp(startScale, targetScale, t);
            yield return null;
        }

        rectTransform.localScale = targetScale;
        activeAnimations.Remove(animationId);
    }

    /// <summary>
    /// 选择动画（按下效果）
    /// </summary>
    public void PlaySelectAnimation(GameObject target, Action onComplete = null)
    {
        if (target == null)
        {
            return;
        }

        string animationId = "select_" + target.GetInstanceID();
        StopAnimation(animationId);
        StartCoroutine(SelectAnimationCoroutine(target, onComplete, animationId));
    }

    /// <summary>
    /// 选择动画协程
    /// </summary>
    private IEnumerator SelectAnimationCoroutine(GameObject target, Action onComplete, string animationId)
    {
        activeAnimations[animationId] = true;
        RectTransform rectTransform = target.GetComponent<RectTransform>();
        if (rectTransform == null)
        {
            global::System.Action receiverValue2 = onComplete;
            if (!global::System.Object.ReferenceEquals(receiverValue2, null))
            {
                receiverValue2.Invoke();
            }

            yield break;
        }

        Vector3 originalScale = Vector3.one;
        Vector3 punchScale = originalScale * selectPunchScale;
        // 放大阶段
        float elapsed = 0f;
        while (elapsed < selectDuration * 0.5f)
        {
            if (!activeAnimations.ContainsKey(animationId))
            {
                yield break;
            }

            elapsed += Time.unscaledDeltaTime;
            float t = elapsed / (selectDuration * 0.5f);
            t = selectCurve.Evaluate(t);
            rectTransform.localScale = Vector3.Lerp(originalScale, punchScale, t);
            yield return null;
        }

        // 缩小阶段
        elapsed = 0f;
        while (elapsed < selectDuration * 0.5f)
        {
            if (!activeAnimations.ContainsKey(animationId))
            {
                yield break;
            }

            elapsed += Time.unscaledDeltaTime;
            float t = elapsed / (selectDuration * 0.5f);
            t = selectCurve.Evaluate(t);
            rectTransform.localScale = Vector3.Lerp(punchScale, originalScale, t);
            yield return null;
        }

        rectTransform.localScale = originalScale;
        activeAnimations.Remove(animationId);
        global::System.Action receiverValue3 = onComplete;
        if (!global::System.Object.ReferenceEquals(receiverValue3, null))
        {
            receiverValue3.Invoke();
        }
    }

    /// <summary>
    /// 淡入动画
    /// </summary>
    public void FadeIn(CanvasGroup canvasGroup, Action onComplete = null)
    {
        if (canvasGroup == null)
        {
            return;
        }

        string animationId = "fade_in_" + canvasGroup.GetInstanceID();
        StopAnimation(animationId);
        StartCoroutine(FadeAnimationCoroutine(canvasGroup, 0f, 1f, fadeDuration, onComplete, animationId));
    }

    /// <summary>
    /// 淡出动画
    /// </summary>
    public void FadeOut(CanvasGroup canvasGroup, Action onComplete = null)
    {
        if (canvasGroup == null)
        {
            return;
        }

        string animationId = "fade_out_" + canvasGroup.GetInstanceID();
        StopAnimation(animationId);
        StartCoroutine(FadeAnimationCoroutine(canvasGroup, 1f, 0f, fadeDuration, onComplete, animationId));
    }

    /// <summary>
    /// 淡入淡出动画协程
    /// </summary>
    private IEnumerator FadeAnimationCoroutine(CanvasGroup canvasGroup, float from, float to, float duration, Action onComplete, string animationId)
    {
        activeAnimations[animationId] = true;
        canvasGroup.alpha = from;
        canvasGroup.interactable = (to > 0.5f);
        canvasGroup.blocksRaycasts = (to > 0.5f);
        float elapsed = 0f;
        while (elapsed < duration)
        {
            if (!activeAnimations.ContainsKey(animationId))
            {
                yield break;
            }

            elapsed += Time.unscaledDeltaTime;
            float t = elapsed / duration;
            t = hoverCurve.Evaluate(t);
            canvasGroup.alpha = Mathf.Lerp(from, to, t);
            yield return null;
        }

        canvasGroup.alpha = to;
        activeAnimations.Remove(animationId);
        global::System.Action receiverValue4 = onComplete;
        if (!global::System.Object.ReferenceEquals(receiverValue4, null))
        {
            receiverValue4.Invoke();
        }
    }

    /// <summary>
    /// 滑入动画
    /// </summary>
    public void SlideIn(RectTransform target, Vector2 fromPosition, Vector2 toPosition, Action onComplete = null)
    {
        if (target == null)
        {
            return;
        }

        string animationId = "slide_in_" + target.GetInstanceID();
        StopAnimation(animationId);
        StartCoroutine(SlideAnimationCoroutine(target, fromPosition, toPosition, slideDuration, onComplete, animationId));
    }

    /// <summary>
    /// 滑出动画
    /// </summary>
    public void SlideOut(RectTransform target, Vector2 fromPosition, Vector2 toPosition, Action onComplete = null)
    {
        if (target == null)
        {
            return;
        }

        string animationId = "slide_out_" + target.GetInstanceID();
        StopAnimation(animationId);
        StartCoroutine(SlideAnimationCoroutine(target, fromPosition, toPosition, slideDuration, onComplete, animationId));
    }

    /// <summary>
    /// 滑动动画协程
    /// </summary>
    private IEnumerator SlideAnimationCoroutine(RectTransform target, Vector2 from, Vector2 to, float duration, Action onComplete, string animationId)
    {
        activeAnimations[animationId] = true;
        target.anchoredPosition = from;
        float elapsed = 0f;
        while (elapsed < duration)
        {
            if (!activeAnimations.ContainsKey(animationId))
            {
                yield break;
            }

            elapsed += Time.unscaledDeltaTime;
            float t = elapsed / duration;
            t = slideCurve.Evaluate(t);
            target.anchoredPosition = Vector2.Lerp(from, to, t);
            yield return null;
        }

        target.anchoredPosition = to;
        activeAnimations.Remove(animationId);
        global::System.Action receiverValue5 = onComplete;
        if (!global::System.Object.ReferenceEquals(receiverValue5, null))
        {
            receiverValue5.Invoke();
        }
    }

    /// <summary>
    /// 颜色渐变动画
    /// </summary>
    public void ColorTransition(Text textComponent, Color targetColor, Action onComplete = null)
    {
        if (textComponent == null)
        {
            return;
        }

        string animationId = "color_" + textComponent.GetInstanceID();
        StopAnimation(animationId);
        StartCoroutine(ColorTransitionCoroutine(textComponent, targetColor, colorTransitionDuration, onComplete, animationId));
    }

    /// <summary>
    /// 颜色渐变动画协程
    /// </summary>
    private IEnumerator ColorTransitionCoroutine(Text textComponent, Color targetColor, float duration, Action onComplete, string animationId)
    {
        activeAnimations[animationId] = true;
        Color startColor = textComponent.color;
        float elapsed = 0f;
        while (elapsed < duration)
        {
            if (!activeAnimations.ContainsKey(animationId))
            {
                yield break;
            }

            elapsed += Time.unscaledDeltaTime;
            float t = elapsed / duration;
            t = hoverCurve.Evaluate(t);
            textComponent.color = Color.Lerp(startColor, targetColor, t);
            yield return null;
        }

        textComponent.color = targetColor;
        activeAnimations.Remove(animationId);
        global::System.Action receiverValue6 = onComplete;
        if (!global::System.Object.ReferenceEquals(receiverValue6, null))
        {
            receiverValue6.Invoke();
        }
    }

    /// <summary>
    /// 停止指定动画
    /// </summary>
    public void StopAnimation(string animationId)
    {
        if (activeAnimations.ContainsKey(animationId))
        {
            activeAnimations.Remove(animationId);
        }
    }

    /// <summary>
    /// 停止所有动画
    /// </summary>
    public void StopAllAnimations()
    {
        activeAnimations.Clear();
    }

    /// <summary>
    /// 检查动画是否正在播放
    /// </summary>
    public bool IsAnimationPlaying(string animationId)
    {
        return activeAnimations.ContainsKey(animationId);
    }
}
