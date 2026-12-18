using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 快速反应提示界面。仅订阅只读事件，不参与成功或失败判定。
/// </summary>
[DefaultExecutionOrder(10200)]
public class QTEPromptView : MonoBehaviour
{
    /// <summary>当前里昂配对动作协调器。</summary>
    [Header("会话来源")]
    public LeonQTECoordinator coordinator;
    [Header("界面引用")]
    public CanvasGroup rootGroup;
    public Text keyLabel;
    public Image keyIcon;
    public Text timeLabel;
    public Image timeFill;
    public Image progressRing;
    public Image[] progressSegments;
    [Header("世界跟随")]
    public RectTransform promptRoot;
    public Vector2 screenOffset = new Vector2(0f, 105f);
    [Min(1f)]
    public float followSmoothSpeed = 18f;
    [Header("颜色")]
    public Color inactiveColor = new Color(1f, 1f, 1f, 0.2f);
    public Color activeColor = new Color(0.95f, 0.75f, 0.12f, 1f);
    private int visibleSessionId;
    private bool started;
    private bool eventsBound;
    private Canvas parentCanvas;
    private Camera worldCamera;
    private Transform currentTarget;
    private string currentActionText = string.Empty;
    void Start()
    {
        if (promptRoot == null && keyLabel != null)
        {
            promptRoot = keyLabel.transform.parent as RectTransform;
        }

        if (promptRoot == null && rootGroup != null)
        {
            promptRoot = rootGroup.transform as RectTransform;
        }

        if (promptRoot != null)
        {
            parentCanvas = promptRoot.GetComponentInParent<Canvas>();
        }

        worldCamera = Camera.main;
        DisableDisplayRaycasterIfUnused();
        ApplyReferenceStyle();
        started = true;
        BindEvents();
        HandlePromptAvailabilityChanged(coordinator != null && coordinator.IsPromptAvailable);
    }

    void DisableDisplayRaycasterIfUnused()
    {
        if (parentCanvas == null)
        {
            return;
        }

        GraphicRaycaster raycaster = parentCanvas.GetComponent<GraphicRaycaster>();
        if (raycaster == null)
        {
            return;
        }

        if (parentCanvas.GetComponentsInChildren<QTEPromptView>(true).Length != 1)
        {
            return;
        }

        if (parentCanvas.GetComponentsInChildren<Selectable>(true).Length > 0)
        {
            return;
        }

        if (parentCanvas.GetComponentsInChildren<UnityEngine.EventSystems.EventTrigger>(true).Length > 0)
        {
            return;
        }

        raycaster.enabled = false;
    }

    void OnEnable()
    {
        if (started)
        {
            BindEvents();
        }
    }

    void OnDisable()
    {
        UnbindEvents();
    }

    void LateUpdate()
    {
        if (rootGroup == null || rootGroup.alpha <= 0.001f)
        {
            return;
        }

        if (coordinator != null && coordinator.TryGetPromptPresentation(out Transform /* 目标变换节点。 */ target, out string /* 动作文字。 */ actionText))
        {
            currentTarget = target;
            currentActionText = actionText;
            UpdateKeyLabel(true);
        }

        FollowTarget();
    }

    private void BindEvents()
    {
        if (eventsBound || coordinator == null)
        {
            return;
        }

        coordinator.OnQTESessionStarted += HandleSessionStarted;
        coordinator.OnQTEPhaseChanged += HandlePhaseChanged;
        coordinator.OnQTEProgressChanged += HandleProgressChanged;
        coordinator.OnQTESessionEnded += HandleSessionEnded;
        coordinator.OnQTEPromptAvailabilityChanged += HandlePromptAvailabilityChanged;
        eventsBound = true;
    }

    private void UnbindEvents()
    {
        if (!eventsBound || coordinator == null)
        {
            return;
        }

        coordinator.OnQTESessionStarted -= HandleSessionStarted;
        coordinator.OnQTEPhaseChanged -= HandlePhaseChanged;
        coordinator.OnQTEProgressChanged -= HandleProgressChanged;
        coordinator.OnQTESessionEnded -= HandleSessionEnded;
        coordinator.OnQTEPromptAvailabilityChanged -= HandlePromptAvailabilityChanged;
        eventsBound = false;
    }

    private void HandlePromptAvailabilityChanged(bool available)
    {
        if (visibleSessionId != 0)
        {
            return;
        }

        if (!available)
        {
            currentTarget = null;
            currentActionText = string.Empty;
            SetVisible(false);
            return;
        }

        global::LeonQTECoordinator receiverValue1 = coordinator;
        bool? optionalValue2;
        if (!global::System.Object.ReferenceEquals(receiverValue1, null))
        {
            optionalValue2 = receiverValue1.TryGetPromptPresentation(out currentTarget, out currentActionText);
        }
        else
        {
            optionalValue2 = default;
        }

        UpdateKeyLabel(true);
        if (keyIcon != null)
        {
            keyIcon.enabled = true;
        }

        if (progressRing != null)
        {
            progressRing.fillAmount = 0f;
        }

        SetProgress(0);
        SetVisible(true);
    }

    private void HandleSessionStarted(int sessionId, QTEKind kind)
    {
        visibleSessionId = sessionId;
        if (kind == QTEKind.KnifeAssassination)
        {
            currentActionText = "暗杀";
        }
        else if (kind == QTEKind.RearGrab || kind == QTEKind.FrontGrab)
        {
            currentActionText = "连按挣脱";
        }
        else
        {
            currentActionText = "挣脱";
        }

        if (coordinator != null && coordinator.TryGetPromptPresentation(out Transform /* 目标变换节点。 */ target, out _))
        {
            currentTarget = target;
        }

        UpdateKeyLabel(true);
        if (keyIcon != null)
        {
            keyIcon.enabled = true;
        }

        if (timeLabel != null)
        {
            timeLabel.text = string.Empty;
        }

        SetProgress(0);
        if (timeFill != null)
        {
            timeFill.fillAmount = 1f;
        }

        if (progressRing != null)
        {
            progressRing.fillAmount = 0f;
        }

        SetVisible(true);
    }

    private void HandlePhaseChanged(int sessionId, QTEPhase phase)
    {
        if (sessionId != visibleSessionId)
        {
            return;
        }

        if (phase == QTEPhase.SuccessResult || phase == QTEPhase.FailureResult)
        {
            SetVisible(false);
            return;
        }

        bool inputOpen = phase == QTEPhase.WaitingForInput;
        if (keyLabel != null)
        {
            global::UnityEngine.UI.Text assignmentReceiver4 = keyLabel;
            if (inputOpen)
            {
                assignmentReceiver4.color = activeColor;
            }
            else
            {
                assignmentReceiver4.color = inactiveColor;
            }

            global::UnityEngine.UI.Text assignmentReceiver6 = keyLabel;
            if (inputOpen)
            {
                assignmentReceiver6.text = "F  " + currentActionText;
            }
            else
            {
                assignmentReceiver6.text = "准备";
            }
        }

        if (keyIcon != null)
        {
            keyIcon.enabled = inputOpen || phase == QTEPhase.Requested || phase == QTEPhase.Aligning || phase == QTEPhase.Entering;
        }
    }

    private void HandleProgressChanged(QTEProgressInfo progress)
    {
        if (progress.sessionId != visibleSessionId)
        {
            return;
        }

        SetProgress(progress.presses);
        if (timeFill != null)
        {
            timeFill.fillAmount = progress.NormalizedTime;
        }

        if (progressRing != null)
        {
            progressRing.fillAmount = progress.NormalizedProgress;
        }

        if (timeLabel != null)
        {
            timeLabel.text = progress.remainingTime.ToString("0.0");
        }
    }

    private void HandleSessionEnded(QTESessionEndInfo endInfo)
    {
        if (endInfo.sessionId != visibleSessionId)
        {
            return;
        }

        visibleSessionId = 0;
        currentTarget = null;
        currentActionText = string.Empty;
        SetVisible(false);
    }

    private void SetProgress(int presses)
    {
        if (progressSegments == null)
        {
            return;
        }

        for (int i = 0; i < progressSegments.Length; i++)
        {
            if (progressSegments[i] != null)
            {
                global::UnityEngine.UI.Image assignmentReceiver8 = progressSegments[i];
                if (i < presses)
                {
                    assignmentReceiver8.color = activeColor;
                }
                else
                {
                    assignmentReceiver8.color = inactiveColor;
                }
            }
        }
    }

    private void SetVisible(bool visible)
    {
        if (rootGroup == null)
        {
            return;
        }

        global::UnityEngine.CanvasGroup assignmentReceiver10 = rootGroup;
        if (visible)
        {
            assignmentReceiver10.alpha = 1f;
        }
        else
        {
            assignmentReceiver10.alpha = 0f;
        }

        rootGroup.interactable = false;
        rootGroup.blocksRaycasts = false;
    }

    private void UpdateKeyLabel(bool active)
    {
        if (keyLabel == null)
        {
            return;
        }

        string actionText;
        if (string.IsNullOrEmpty(currentActionText))
        {
            actionText = "交互";
        }
        else
        {
            actionText = currentActionText;
        }

        keyLabel.text = "F  " + actionText;
        global::UnityEngine.UI.Text assignmentReceiver13 = keyLabel;
        if (active)
        {
            assignmentReceiver13.color = activeColor;
        }
        else
        {
            assignmentReceiver13.color = inactiveColor;
        }
    }

    private void FollowTarget()
    {
        if (promptRoot == null || currentTarget == null)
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

        Collider targetCollider = currentTarget.GetComponentInChildren<Collider>();
        Vector3 worldPosition;
        if (targetCollider != null)
        {
            worldPosition = targetCollider.bounds.center;
        }
        else
        {
            worldPosition = currentTarget.position + Vector3.up * 1.25f;
        }

        Vector3 screenPoint = worldCamera.WorldToScreenPoint(worldPosition);
        if (screenPoint.z <= 0f)
        {
            return;
        }

        screenPoint += (Vector3)screenOffset;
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
        bool conditionResult20;
        if (parentCanvas != null && parentCanvas.renderMode != RenderMode.WorldSpace && canvasRect != null)
        {
            global::UnityEngine.RectTransform argumentValue18 = canvasRect;
            global::UnityEngine.Vector2 argumentValue19 = screenPoint;
            // 分支选出的父级画布的世界空间摄像机。
            global::UnityEngine.Camera selectedValue17;
            if (parentCanvas.renderMode == RenderMode.ScreenSpaceOverlay)
            {
                selectedValue17 = null;
            }
            else
            {
                selectedValue17 = parentCanvas.worldCamera;
            }

            conditionResult20 = RectTransformUtility.ScreenPointToLocalPointInRectangle(argumentValue18, argumentValue19, selectedValue17, out localPoint);
        }
        else
        {
            conditionResult20 = false;
        }

        if (conditionResult20)
        {
            promptRoot.anchoredPosition = Vector2.Lerp(promptRoot.anchoredPosition, localPoint, 1f - Mathf.Exp(-followSmoothSpeed * Time.unscaledDeltaTime));
        }
        else
        {
            promptRoot.position = screenPoint;
        }
    }

    private void ApplyReferenceStyle()
    {
        if (promptRoot != null)
        {
            promptRoot.sizeDelta = new Vector2(190f, 64f);
            Image panel = promptRoot.GetComponent<Image>();
            if (panel != null)
            {
                panel.color = new Color(0.035f, 0.035f, 0.035f, 0.72f);
                panel.raycastTarget = false;
            }
        }

        if (keyLabel != null)
        {
            keyLabel.rectTransform.anchorMin = keyLabel.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            keyLabel.rectTransform.anchoredPosition = new Vector2(8f, 8f);
            keyLabel.rectTransform.sizeDelta = new Vector2(160f, 38f);
            keyLabel.fontSize = 22;
            keyLabel.alignment = TextAnchor.MiddleCenter;
            keyLabel.raycastTarget = false;
            keyLabel.transform.SetAsLastSibling();
        }

        if (timeLabel != null)
        {
            timeLabel.raycastTarget = false;
            timeLabel.gameObject.SetActive(false);
        }

        if (timeFill != null)
        {
            RectTransform timeRect = timeFill.rectTransform;
            timeRect.anchorMin = timeRect.anchorMax = new Vector2(0.5f, 0.5f);
            timeRect.anchoredPosition = new Vector2(0f, -25f);
            timeRect.sizeDelta = new Vector2(152f, 3f);
            timeFill.raycastTarget = false;
        }

        if (keyIcon != null)
        {
            keyIcon.rectTransform.anchorMin = keyIcon.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            keyIcon.rectTransform.anchoredPosition = new Vector2(-62f, 8f);
            keyIcon.rectTransform.sizeDelta = new Vector2(40f, 40f);
            keyIcon.raycastTarget = false;
        }

        if (progressRing != null)
        {
            progressRing.rectTransform.anchorMin = progressRing.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            progressRing.rectTransform.anchoredPosition = new Vector2(-62f, 8f);
            progressRing.rectTransform.sizeDelta = new Vector2(48f, 48f);
            progressRing.raycastTarget = false;
        }

        if (progressSegments != null)
        {
            for (int i = 0; i < progressSegments.Length; i++)
            {
                if (progressSegments[i] != null)
                {
                    progressSegments[i].raycastTarget = false;
                    progressSegments[i].gameObject.SetActive(false);
                }
            }
        }
    }
}
