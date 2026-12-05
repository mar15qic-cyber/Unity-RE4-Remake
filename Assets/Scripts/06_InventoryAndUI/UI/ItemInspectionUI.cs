using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 首次获得物品检视界面。
/// 冻结并柔化当前画面，在右侧以独立相机展示静态三维物品。
/// </summary>
public class ItemInspectionUI : Singleton<ItemInspectionUI>, IManualSingleton
{
    protected override bool Persistent => false;

    /// <summary>留空时自动复用场景内已有中文界面字体。</summary>
    [Header("界面字体")]
    [Tooltip("留空时自动复用场景内已有中文界面字体")]
    public Font interfaceFont;
    [Header("入场与退场")]
    [Min(0.01f)]
    public float enterDuration = 0.25f;
    [Min(0.01f)]
    public float exitDuration = 0.18f;
    [Min(0f)]
    public float inputDebounce = 0.25f;
    [Header("冻结背景")]
    [Range(4, 16)]
    public int backgroundDownsample = 10;
    public Color fullScreenShade = new Color(0f, 0f, 0f, 0.24f);
    [Header("三维展示")]
    [Range(15f, 55f)]
    public float displayFieldOfView = 30f;
    [Range(0.4f, 0.9f)]
    public float automaticFrameFill = 0.72f;
    public Color keyLightColor = new Color(1f, 0.86f, 0.68f, 1f);
    [Range(0f, 3f)]
    public float keyLightIntensity = 1.35f;
    public Color fillLightColor = new Color(0.52f, 0.62f, 0.78f, 1f);
    [Range(0f, 2f)]
    public float fillLightIntensity = 0.45f;
    public bool IsVisible => isVisible || isOpening || isClosing;

    private readonly HashSet<string> missingModelWarnings = new HashSet<string>();
    private GameObject overlayRoot;
    private CanvasGroup overlayGroup;
    private CanvasGroup itemGroup;
    private RectTransform itemContainer;
    private RawImage frozenBackground;
    private RawImage modelImage;
    private Text itemNameText;
    private Text closeHintText;
    private Texture2D frozenTexture;
    private Texture2D gradientTexture;
    private RenderTexture modelTexture;
    private Transform stageRoot;
    private Camera displayCamera;
    private GameObject currentModel;
    private LeonInputBridge inputBridge;
    private Coroutine transitionRoutine;
    private Vector3 lastMousePosition;
    private bool isRotation;
    private Vector3 inspectionCenter;
    private float acceptCloseTime;
    private bool modalRegistered;
    private bool isVisible;
    private bool isOpening;
    private bool isClosing;
    /// <summary>实现基类的 Awake 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    protected override void Awake()
    {
        base.Awake();
        BuildInterface();
    }

    /// <summary>显示指定物品；缺少三维模型或界面正忙时返回失败。</summary>
    public bool Show(ItemData item)
    {
        if (VillageBellSequence.IsPresenting || item == null || IsVisible)
        {
            return false;
        }

        GameObject modelPrefab = item.GetInspectionModelPrefab();
        if (modelPrefab == null)
        {
            ReportMissingModel(item);
            return false;
        }

        transitionRoutine = StartCoroutine(ShowRoutine(item, modelPrefab));
        return true;
    }

    void Update()
    {
        if (!isVisible || isOpening || isClosing || currentModel == null)
        {
            isRotation = false;
            return;
        }

        if (Input.GetMouseButtonDown(0))
        {
            isRotation = RectTransformUtility.RectangleContainsScreenPoint(modelImage.rectTransform, Input.mousePosition);
            lastMousePosition = Input.mousePosition;
        }

        if (Input.GetMouseButtonUp(0))
        {
            isRotation = false;
        }

        if (!isRotation)
        {
            return;
        }

        Vector3 delta = Input.mousePosition - lastMousePosition;
        lastMousePosition = Input.mousePosition;
        if (delta.sqrMagnitude < .01f)
        {
            return;
        }

        currentModel.transform.RotateAround(inspectionCenter, Vector3.up, -delta.x * .35f);
        currentModel.transform.RotateAround(inspectionCenter, Vector3.right, delta.y * .35f);
        RenderDisplayCameraWithoutCompilationPlaceholder();
    }

    public void RequestClose()
    {
        if (!isVisible || isOpening || isClosing || Time.unscaledTime < acceptCloseTime)
        {
            return;
        }

        if (transitionRoutine != null)
        {
            StopCoroutine(transitionRoutine);
        }

        transitionRoutine = StartCoroutine(HideRoutine());
    }

    IEnumerator ShowRoutine(ItemData item, GameObject modelPrefab)
    {
        isOpening = true;
        // 先暂停并隐藏实时战斗信息，随后抓取的冻结背景不会残留准星和状态栏。
        GameUIManager uiManager = GameUIManager.Instance;
        if (uiManager != null)
        {
            uiManager.RegisterModal(this, GameUIManager.State.ItemInspection, true, true, true);
            modalRegistered = true;
        }

        // 屏幕截图只能在当前帧完成渲染后读取，否则部分渲染管线会返回空纹理。
        yield return new WaitForEndOfFrame();
        CaptureFrozenBackground();
        if (!PrepareModel(item, modelPrefab))
        {
            CleanupImmediately();
            transitionRoutine = null;
            yield break;
        }

        itemNameText.text = item.displayName;
        inputBridge = FindFirstObjectByType<LeonInputBridge>();
        string closeKey;
        if (inputBridge != null)
        {
            closeKey = inputBridge.BeginItemInspectionInput(RequestClose);
        }
        else
        {
            closeKey = "F";
        }

        closeHintText.text = closeKey + "　关闭　　拖动物品旋转";
        overlayRoot.SetActive(true);
        overlayGroup.alpha = 0f;
        itemGroup.alpha = 0f;
        itemContainer.localScale = Vector3.one * 0.94f;
        isVisible = true;
        acceptCloseTime = Time.unscaledTime + Mathf.Max(inputDebounce, enterDuration);
        float elapsed = 0f;
        while (elapsed < enterDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / enterDuration);
            float eased = 1f - Mathf.Pow(1f - t, 3f);
            overlayGroup.alpha = eased;
            itemGroup.alpha = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.08f, 1f, t));
            itemContainer.localScale = Vector3.one * Mathf.Lerp(0.94f, 1f, eased);
            yield return null;
        }

        overlayGroup.alpha = 1f;
        itemGroup.alpha = 1f;
        itemContainer.localScale = Vector3.one;
        isOpening = false;
        transitionRoutine = null;
    }

    IEnumerator HideRoutine()
    {
        isClosing = true;
        global::LeonInputBridge receiverValue2 = inputBridge;
        if (!global::System.Object.ReferenceEquals(receiverValue2, null))
        {
            receiverValue2.EndItemInspectionInput();
        }

        float elapsed = 0f;
        while (elapsed < exitDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / exitDuration);
            float eased = t * t;
            overlayGroup.alpha = 1f - eased;
            itemGroup.alpha = 1f - Mathf.SmoothStep(0f, 1f, t);
            itemContainer.localScale = Vector3.one * Mathf.Lerp(1f, 0.97f, eased);
            yield return null;
        }

        overlayGroup.alpha = 0f;
        itemGroup.alpha = 0f;
        overlayRoot.SetActive(false);
        ReleasePresentationResources();
        isVisible = false;
        isClosing = false;
        transitionRoutine = null;
        if (modalRegistered && GameUIManager.HasInstance)
        {
            GameUIManager.Instance.UnregisterModal(this);
        }

        modalRegistered = false;
    }

    void BuildInterface()
    {
        if (overlayRoot != null)
        {
            return;
        }

        ResolveFont();
        GameObject canvasObject = new GameObject("物品检视画布", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        canvasObject.transform.SetParent(transform, false);
        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 900;
        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;
        overlayRoot = new GameObject("检视根节点", typeof(RectTransform), typeof(CanvasGroup));
        overlayRoot.transform.SetParent(canvasObject.transform, false);
        Stretch(overlayRoot.GetComponent<RectTransform>());
        overlayGroup = overlayRoot.GetComponent<CanvasGroup>();
        overlayGroup.interactable = false;
        overlayGroup.blocksRaycasts = true;
        frozenBackground = CreateRawImage("冻结模糊背景", overlayRoot.transform);
        Stretch(frozenBackground.rectTransform);
        Image shade = CreateImage("全屏暗化", overlayRoot.transform, fullScreenShade);
        Stretch(shade.rectTransform);
        RawImage gradient = CreateRawImage("右侧羽化黑幕", overlayRoot.transform);
        Stretch(gradient.rectTransform);
        gradientTexture = CreateGradientTexture();
        gradient.texture = gradientTexture;
        gradient.color = Color.white;
        GameObject itemObject = new GameObject("物品陈列", typeof(RectTransform), typeof(CanvasGroup));
        itemObject.transform.SetParent(overlayRoot.transform, false);
        itemContainer = itemObject.GetComponent<RectTransform>();
        Stretch(itemContainer);
        itemGroup = itemObject.GetComponent<CanvasGroup>();
        itemGroup.interactable = false;
        itemGroup.blocksRaycasts = false;
        modelImage = CreateRawImage("三维物品", itemObject.transform);
        SetAnchors(modelImage.rectTransform, new Vector2(0.48f, 0.36f), new Vector2(0.985f, 0.86f));
        itemNameText = CreateText("物品名称", itemObject.transform, string.Empty, 29, TextAnchor.MiddleCenter, new Color(1f, 1f, 1f, 0.86f));
        SetAnchors(itemNameText.rectTransform, new Vector2(0.62f, 0.25f), new Vector2(0.95f, 0.36f));
        closeHintText = CreateText("关闭提示", itemObject.transform, "F　关闭", 22, TextAnchor.MiddleCenter, new Color(1f, 1f, 1f, 0.78f));
        SetAnchors(closeHintText.rectTransform, new Vector2(0.62f, 0.10f), new Vector2(0.95f, 0.20f));
        BuildDisplayStage();
        overlayRoot.SetActive(false);
    }

    void ResolveFont()
    {
        if (interfaceFont != null)
        {
            return;
        }

        Text existingText = FindFirstObjectByType<Text>(FindObjectsInactive.Include);
        if (existingText != null)
        {
            interfaceFont = existingText.font;
        }

        if (interfaceFont == null)
        {
            interfaceFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }
    }

    void BuildDisplayStage()
    {
        GameObject stageObject = new GameObject("物品检视渲染舞台");
        stageObject.transform.SetParent(transform, false);
        stageObject.transform.position = new Vector3(0f, -10000f, 0f);
        stageRoot = stageObject.transform;
        GameObject cameraObject = new GameObject("物品检视相机", typeof(Camera));
        cameraObject.transform.SetParent(stageRoot, false);
        displayCamera = cameraObject.GetComponent<Camera>();
        displayCamera.enabled = false;
        displayCamera.clearFlags = CameraClearFlags.SolidColor;
        displayCamera.backgroundColor = new Color(0f, 0f, 0f, 0f);
        displayCamera.fieldOfView = displayFieldOfView;
        displayCamera.nearClipPlane = 0.01f;
        displayCamera.allowHDR = true;
        displayCamera.allowMSAA = true;
        CreateLocalLight("暖色主光", new Vector3(-2.4f, 2.2f, -3.2f), keyLightColor, keyLightIntensity);
        CreateLocalLight("冷色补光", new Vector3(2.8f, -0.8f, -2.4f), fillLightColor, fillLightIntensity);
    }

    void CreateLocalLight(string objectName, Vector3 localPosition, Color color, float intensity)
    {
        GameObject lightObject = new GameObject(objectName, typeof(Light));
        lightObject.transform.SetParent(stageRoot, false);
        lightObject.transform.localPosition = localPosition;
        Light light = lightObject.GetComponent<Light>();
        light.type = LightType.Point;
        light.color = color;
        light.intensity = intensity;
        light.range = 12f;
        light.shadows = LightShadows.None;
    }

    bool PrepareModel(ItemData item, GameObject modelPrefab)
    {
        ReleaseModelResources();
        int width = Mathf.Clamp(Mathf.RoundToInt(Screen.width * 0.5f), 512, 1920);
        int height = Mathf.Clamp(Mathf.RoundToInt(Screen.height * 0.5f), 288, 1080);
        modelTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
        {
            name = "物品检视渲染纹理",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            antiAliasing = 2
        };
        modelTexture.Create();
        modelImage.texture = modelTexture;
        displayCamera.targetTexture = modelTexture;
        displayCamera.aspect = width / (float)height;
        displayCamera.fieldOfView = displayFieldOfView;
        currentModel = Instantiate(modelPrefab, stageRoot);
        currentModel.name = "当前检视物品_" + item.itemId;
        currentModel.transform.localPosition = Vector3.zero;
        currentModel.transform.localRotation = Quaternion.Euler(item.inspectionModelRotation);
        currentModel.transform.localScale = Vector3.one;
        currentModel.SetActive(true);
        DisableModelBehaviours(currentModel);
        if (!TryGetRendererBounds(currentModel, out Bounds /* 包围盒。 */ bounds))
        {
            Debug.LogError("[物品检视] 模型没有可渲染网格：" + modelPrefab.name, modelPrefab);
            ReleaseModelResources();
            return false;
        }

        // 防止长枪或弹药模型沿镜头纵深摆放，只能看到枪口或弹壳端面。
        float visibleExtent = Mathf.Max(bounds.extents.x, bounds.extents.y);
        if (bounds.extents.z > visibleExtent * 1.25f)
        {
            currentModel.transform.localRotation *= Quaternion.Euler(0f, 65f, 0f);
            if (!TryGetRendererBounds(currentModel, out bounds))
            {
                ReleaseModelResources();
                return false;
            }
        }

        Vector3 compositionOffset = item.inspectionModelOffset;
        currentModel.transform.position += stageRoot.position - bounds.center + compositionOffset;
        if (!TryGetRendererBounds(currentModel, out bounds))
        {
            ReleaseModelResources();
            return false;
        }

        float aspect = Mathf.Max(0.1f, displayCamera.aspect);
        inspectionCenter = bounds.center;
        float halfSize = bounds.extents.magnitude / Mathf.Min(1f, aspect);
        float fill = Mathf.Clamp(automaticFrameFill * Mathf.Clamp(item.inspectionViewScale, 0.5f, 1.5f), 0.35f, 0.92f);
        float angle = Mathf.Max(1f, displayFieldOfView) * Mathf.Deg2Rad * 0.5f;
        float distance = bounds.extents.z + halfSize / (Mathf.Tan(angle) * fill);
        distance = Mathf.Max(0.25f, distance);
        displayCamera.transform.position = stageRoot.position + Vector3.back * distance;
        displayCamera.transform.rotation = Quaternion.identity;
        displayCamera.farClipPlane = distance + bounds.size.magnitude * 4f + compositionOffset.magnitude + 2f;
        RenderDisplayCameraWithoutCompilationPlaceholder();
        return true;
    }

    /// <summary>
    /// 编辑器异步编译着色器时会用青色占位材质绘制首帧。
    /// 检视界面只显式渲染一次，因此该占位帧会一直保留在渲染纹理中。
    /// 此处仅在这次离屏渲染期间等待编译完成，运行版本不受影响。
    /// </summary>
    void RenderDisplayCameraWithoutCompilationPlaceholder()
    {
        if (displayCamera == null)
        {
            return;
        }

#if UNITY_EDITOR
        bool previousAsyncCompilation = UnityEditor.ShaderUtil.allowAsyncCompilation;
        try
        {
            UnityEditor.ShaderUtil.allowAsyncCompilation = false;
            displayCamera.Render();
        }
        finally
        {
            UnityEditor.ShaderUtil.allowAsyncCompilation = previousAsyncCompilation;
        }
#else
        displayCamera.Render();
#endif
    }

    static void DisableModelBehaviours(GameObject model)
    {
        Behaviour[] behaviours = model.GetComponentsInChildren<Behaviour>(true);
        for (int i = 0; i < behaviours.Length; i++)
        {
            behaviours[i].enabled = false;
        }

        Collider[] colliders = model.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < colliders.Length; i++)
        {
            colliders[i].enabled = false;
        }

        Rigidbody[] bodies = model.GetComponentsInChildren<Rigidbody>(true);
        for (int i = 0; i < bodies.Length; i++)
        {
            bodies[i].isKinematic = true;
            bodies[i].detectCollisions = false;
        }

        Renderer[] renderers = model.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            renderers[i].enabled = true;
        }
    }

    static bool TryGetRendererBounds(GameObject model, out Bounds bounds)
    {
        Renderer[] renderers = model.GetComponentsInChildren<Renderer>(true);
        bounds = default;
        bool found = false;
        for (int i = 0; i < renderers.Length; i++)
        {
            if (!renderers[i].enabled)
            {
                continue;
            }

            if (!found)
            {
                bounds = renderers[i].bounds;
                found = true;
            }
            else
            {
                bounds.Encapsulate(renderers[i].bounds);
            }
        }

        return found && bounds.size.sqrMagnitude > 0.000001f;
    }

    void CaptureFrozenBackground()
    {
        ReleaseFrozenBackground();
        Camera sourceCamera;
        if (Camera.main != null)
        {
            sourceCamera = Camera.main;
        }
        else
        {
            sourceCamera = FindFirstObjectByType<Camera>();
        }

        if (sourceCamera == null)
        {
            return;
        }

        int divisor = Mathf.Clamp(backgroundDownsample, 4, 16);
        int width = Mathf.Max(96, Screen.width / divisor);
        int height = Mathf.Max(54, Screen.height / divisor);
        RenderTexture temporary = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
        temporary.filterMode = FilterMode.Bilinear;
        RenderTexture previousTarget = sourceCamera.targetTexture;
        RenderTexture previousActive = RenderTexture.active;
        int previousCullingMask = sourceCamera.cullingMask;
        var hiddenCanvases = new List<Canvas>();
        Canvas[] canvases = FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < canvases.Length; i++)
        {
            Canvas canvas = canvases[i];
            if (canvas == null || !canvas.enabled || canvas.transform.IsChildOf(transform))
            {
                continue;
            }

            canvas.enabled = false;
            hiddenCanvases.Add(canvas);
        }

        try
        {
            // 单独渲染游戏摄像机，避免把屏幕空间战斗信息烘进冻结背景。
            int uiLayer = LayerMask.NameToLayer("UI");
            if (uiLayer >= 0)
            {
                sourceCamera.cullingMask &= ~(1 << uiLayer);
            }

            sourceCamera.targetTexture = temporary;
            sourceCamera.Render();
            RenderTexture.active = temporary;
            frozenTexture = new Texture2D(width, height, TextureFormat.RGB24, false)
            {
                name = "物品检视冻结背景",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            frozenTexture.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
            frozenTexture.Apply(false, false);
        }
        finally
        {
            sourceCamera.targetTexture = previousTarget;
            sourceCamera.cullingMask = previousCullingMask;
            RenderTexture.active = previousActive;
            for (int i = 0; i < hiddenCanvases.Count; i++)
            {
                if (hiddenCanvases[i] != null)
                {
                    hiddenCanvases[i].enabled = true;
                }
            }
        }

        RenderTexture.ReleaseTemporary(temporary);
        frozenBackground.texture = frozenTexture;
        frozenBackground.color = Color.white;
    }

    Texture2D CreateGradientTexture()
    {
        const int width = 512;
        Texture2D texture = new Texture2D(width, 1, TextureFormat.RGBA32, false)
        {
            name = "物品检视右侧羽化",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        for (int x = 0; x < width; x++)
        {
            float u = x / (float)(width - 1);
            float alpha = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.28f, 0.72f, u));
            texture.SetPixel(x, 0, new Color(0f, 0f, 0f, alpha));
        }

        texture.Apply(false, false);
        return texture;
    }

    void ReportMissingModel(ItemData item)
    {
        string key;
        if (item != null && !string.IsNullOrEmpty(item.itemId))
        {
            key = item.itemId;
        }
        else
        {
            key = "未知物品";
        }

        if (!missingModelWarnings.Add(key))
        {
            return;
        }

        // 运行时不能使用错误级日志，否则编辑器开启“错误时暂停”后会中断游戏。
        Debug.LogWarning("[物品检视] 缺少三维检视模型，已跳过界面：" + key, item);
    }

    void ReleasePresentationResources()
    {
        ReleaseFrozenBackground();
        ReleaseModelResources();
        inputBridge = null;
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

    void ReleaseModelResources()
    {
        if (currentModel != null)
        {
            Destroy(currentModel);
        }

        currentModel = null;
        if (displayCamera != null)
        {
            displayCamera.targetTexture = null;
        }

        if (modelImage != null)
        {
            modelImage.texture = null;
        }

        if (modelTexture != null)
        {
            modelTexture.Release();
            Destroy(modelTexture);
        }

        modelTexture = null;
    }

    void CleanupImmediately()
    {
        global::LeonInputBridge receiverValue5 = inputBridge;
        if (!global::System.Object.ReferenceEquals(receiverValue5, null))
        {
            receiverValue5.EndItemInspectionInput();
        }

        if (modalRegistered && GameUIManager.HasInstance)
        {
            GameUIManager.Instance.UnregisterModal(this);
        }

        modalRegistered = false;
        ReleasePresentationResources();
        if (overlayRoot != null)
        {
            overlayRoot.SetActive(false);
        }

        isVisible = false;
        isOpening = false;
        isClosing = false;
    }

    /// <summary>实现基类的 OnDestroy 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    protected override void OnDestroy()
    {
        CleanupImmediately();
        if (gradientTexture != null)
        {
            Destroy(gradientTexture);
        }

        gradientTexture = null;
        base.OnDestroy();
    }

    static RawImage CreateRawImage(string objectName, Transform parent)
    {
        GameObject gameObject = new GameObject(objectName, typeof(RectTransform), typeof(RawImage));
        gameObject.transform.SetParent(parent, false);
        RawImage image = gameObject.GetComponent<RawImage>();
        image.raycastTarget = false;
        return image;
    }

    static Image CreateImage(string objectName, Transform parent, Color color)
    {
        GameObject gameObject = new GameObject(objectName, typeof(RectTransform), typeof(Image));
        gameObject.transform.SetParent(parent, false);
        Image image = gameObject.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    Text CreateText(string objectName, Transform parent, string content, int fontSize, TextAnchor alignment, Color color)
    {
        GameObject gameObject = new GameObject(objectName, typeof(RectTransform), typeof(Text));
        gameObject.transform.SetParent(parent, false);
        Text text = gameObject.GetComponent<Text>();
        text.font = interfaceFont;
        text.text = content;
        text.fontSize = fontSize;
        text.alignment = alignment;
        text.color = color;
        text.raycastTarget = false;
        text.resizeTextForBestFit = true;
        text.resizeTextMinSize = 16;
        text.resizeTextMaxSize = fontSize;
        return text;
    }

    static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    static void SetAnchors(RectTransform rect, Vector2 min, Vector2 max)
    {
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }
}
