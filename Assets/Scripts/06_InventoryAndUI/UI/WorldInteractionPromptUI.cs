using UnityEngine;
using UnityEngine.UI;
using System.Collections;

/// <summary>
/// 主游戏场景世界交互提示组件
/// 通过 InteractionSystem.FindNearby() 获取最近可交互对象，
/// 在屏幕下方安全区域显示 F 键图片和行为描述文本。
/// 暂停、死亡、打开背包、打开寄存箱时自动隐藏。
/// </summary>
public class WorldInteractionPromptUI : MonoBehaviour
{
    /// <summary>提示根对象（CanvasGroup）。</summary>
    [Header("引用")]
    [Tooltip("提示根对象（CanvasGroup）")]
    public CanvasGroup promptGroup;
    [Tooltip("F 键图片")]
    public Image keyIcon;
    [Tooltip("行为描述文本")]
    public Text promptText;
    /// <summary>提示相对物品世界位置的屏幕偏移。</summary>
    [Header("物品跟随")]
    [Tooltip("提示相对物品世界位置的屏幕偏移。")]
    public Vector2 itemScreenOffset = new Vector2(0f, 56f);
    [Min(1f)]
    public float followSmoothSpeed = 18f;
    [Header("淡入淡出")]
    public float fadeSpeed = 8f;
    private Coroutine fadeRoutine;
    private bool isShown;
    private RectTransform promptRect;
    private Canvas parentCanvas;
    private Camera worldCamera;
    void Start()
    {
        if (promptGroup != null)
        {
            promptRect = promptGroup.GetComponent<RectTransform>();
            parentCanvas = promptGroup.GetComponentInParent<Canvas>();
        }

        worldCamera = Camera.main;
        ApplyReferenceStyle();
        if (promptGroup != null)
        {
            promptGroup.alpha = 0f;
            promptGroup.interactable = false;
            promptGroup.blocksRaycasts = false;
        }

        // 关闭不必要的 raycastTarget
        if (keyIcon != null)
        {
            keyIcon.raycastTarget = false;
        }

        if (promptText != null)
        {
            promptText.raycastTarget = false;
        }
    }

    void ApplyReferenceStyle()
    {
        if (promptRect != null)
        {
            promptRect.sizeDelta = new Vector2(240f, 56f);
            Image panel = promptRect.GetComponent<Image>();
            if (panel != null)
            {
                panel.color = new Color(0.035f, 0.035f, 0.035f, 0.68f);
            }
        }

        if (keyIcon != null)
        {
            keyIcon.rectTransform.anchoredPosition = new Vector2(30f, -28f);
            keyIcon.rectTransform.sizeDelta = new Vector2(40f, 40f);
            keyIcon.preserveAspect = true;
        }

        if (promptText != null)
        {
            promptText.rectTransform.anchoredPosition = new Vector2(142f, -28f);
            promptText.rectTransform.sizeDelta = new Vector2(180f, 40f);
            promptText.fontSize = 20;
            promptText.alignment = TextAnchor.MiddleLeft;
        }
    }

    void Update()
    {
        if (IsUIBlocking())
        {
            if (isShown)
            {
                Hide();
            }

            return;
        }

        var player = LeonController.Instance;
        if (player == null)
        {
            if (isShown)
            {
                Hide();
            }

            return;
        }

        var nearby = InteractionSystem.FindNearby(player.transform);
        if (nearby != null)
        {
            string text = nearby.GetPromptText();
            if (string.IsNullOrEmpty(text))
            {
                if (isShown)
                {
                    Hide();
                }

                return;
            }

            Show(text, nearby, player);
        }
        else
        {
            if (isShown)
            {
                Hide();
            }
        }
    }

    /// <summary>检查 UI 是否阻断游戏交互</summary>
    bool IsUIBlocking()
    {
        if (GameManager.HasInstance && (GameManager.Instance.IsTerminal || !GameManager.Instance.Permission.Current.AllowInput))
        {
            return true;
        }

        if (GameUIManager.HasInstance && !GameUIManager.Instance.CanPlayerAct())
        {
            return true;
        }

        if (InventorySceneLoader.HasInstance && (InventorySceneLoader.Instance.IsVisible || InventorySceneLoader.Instance.IsLoading))
        {
            return true;
        }

        if (StorageBoxUI.Instance != null && StorageBoxUI.Instance.IsVisible)
        {
            return true;
        }

        return false;
    }

    void Show(string text, IInteractable interactable, LeonController player)
    {
        bool showKeyIcon = true;
        if (interactable is VillageLadderSite && player.TryGetComponent<LeonInputBridge>(out var bridge))
        {
            string binding = bridge.ReadInteractBindingLabel();
            if (!string.IsNullOrWhiteSpace(binding) &&
                (!string.Equals(binding, "F", System.StringComparison.OrdinalIgnoreCase) || keyIcon == null || keyIcon.sprite == null))
            {
                text = "[" + binding + "] " + text;
                showKeyIcon = false;
            }
        }

        if (keyIcon != null)
        {
            keyIcon.enabled = showKeyIcon;
        }

        if (promptText != null)
        {
            promptText.text = text;
        }

        FollowInteractable(interactable);
        if (!isShown)
        {
            isShown = true;
            if (promptGroup != null)
            {
                promptGroup.gameObject.SetActive(true);
            }

            if (fadeRoutine != null)
            {
                StopCoroutine(fadeRoutine);
            }

            fadeRoutine = StartCoroutine(FadeTo(1f));
        }
    }

    void FollowInteractable(IInteractable interactable)
    {
        if (promptRect == null || interactable is not Component /* 组件。 */ component)
        {
            return;
        }

        if (worldCamera == null)
        {
            worldCamera = Camera.main;
        }

        if (worldCamera == null)
        {
            return;
        }

        Collider targetCollider = component.GetComponent<Collider>();
        Vector3 worldPosition;
        if (interactable is VillageLadderSite ladder)
        {
            worldPosition = ladder.PromptPosition;
        }
        else if (targetCollider != null)
        {
            worldPosition = targetCollider.bounds.center;
        }
        else
        {
            worldPosition = component.transform.position;
        }

        Vector3 screenPoint = worldCamera.WorldToScreenPoint(worldPosition);
        if (interactable is VillageLadderSite && (screenPoint.z <= 0f ||
            screenPoint.x < 125f || screenPoint.x > Screen.width - 125f ||
            screenPoint.y < 40f || screenPoint.y > Screen.height - 105f))
        {
            screenPoint = new Vector3(Screen.width * 0.5f, Screen.height * 0.18f, 1f);
        }
        else if (screenPoint.z <= 0f)
        {
            return;
        }

        screenPoint += (Vector3)itemScreenOffset;
        RectTransform canvasRect;
        if (parentCanvas != null)
        {
            canvasRect = parentCanvas.transform as RectTransform;
        }
        else
        {
            canvasRect = null;
        }

        global::UnityEngine.Vector2 localPoint = default;
        bool conditionResult6;
        if (parentCanvas != null && parentCanvas.renderMode != RenderMode.WorldSpace && canvasRect != null)
        {
            global::UnityEngine.RectTransform argumentValue4 = canvasRect;
            global::UnityEngine.Vector2 argumentValue5 = screenPoint;
            // 分支选出的父级画布的世界空间摄像机。
            global::UnityEngine.Camera selectedValue3;
            if (parentCanvas.renderMode == RenderMode.ScreenSpaceOverlay)
            {
                selectedValue3 = null;
            }
            else
            {
                selectedValue3 = parentCanvas.worldCamera;
            }

            conditionResult6 = RectTransformUtility.ScreenPointToLocalPointInRectangle(argumentValue4, argumentValue5, selectedValue3, out localPoint);
        }
        else
        {
            conditionResult6 = false;
        }

        if (conditionResult6)
        {
            if (!isShown && interactable is VillageLadderSite)
            {
                promptRect.anchoredPosition = localPoint;
                return;
            }

            promptRect.anchoredPosition = Vector2.Lerp(promptRect.anchoredPosition, localPoint, 1f - Mathf.Exp(-followSmoothSpeed * Time.unscaledDeltaTime));
        }
        else
        {
            promptRect.position = screenPoint;
        }
    }

    void Hide()
    {
        isShown = false;
        if (fadeRoutine != null)
        {
            StopCoroutine(fadeRoutine);
        }

        fadeRoutine = StartCoroutine(FadeOutAndDeactivate());
    }

    IEnumerator FadeTo(float target)
    {
        if (promptGroup == null)
        {
            yield break;
        }

        while (!Mathf.Approximately(promptGroup.alpha, target))
        {
            promptGroup.alpha = Mathf.MoveTowards(promptGroup.alpha, target, fadeSpeed * Time.unscaledDeltaTime);
            yield return null;
        }

        promptGroup.alpha = target;
    }

    IEnumerator FadeOutAndDeactivate()
    {
        if (promptGroup == null)
        {
            yield break;
        }

        while (promptGroup.alpha > 0.01f)
        {
            promptGroup.alpha = Mathf.MoveTowards(promptGroup.alpha, 0f, fadeSpeed * Time.unscaledDeltaTime);
            yield return null;
        }

        promptGroup.alpha = 0f;
        promptGroup.interactable = false;
        promptGroup.blocksRaycasts = false;
    }
}
