using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>只负责公文包和物品的三维表现，背包规则仍由原管理器提交。</summary>
/// <remarks>公文包三维展示宿主，读取物品与展示配置建立模型和渲染纹理，并向界面提供屏幕投影换算；背包数量和布局规则仍归数据模型。</remarks>
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "公文包展示控制器")]
public class AttacheCasePresentationController : MonoBehaviour
{
    /// <summary>公文包 3D 展示阶段。</summary>
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "公文包展示控制器+展示状态")]
    public enum PresentationState
    {
        [UnityEngine.InspectorName("关闭")]
        Close,
        [UnityEngine.InspectorName("打开中")]
        OpenMiddle,
        [UnityEngine.InspectorName("可操作")]
        Interactive,
        [UnityEngine.InspectorName("关闭中")]
        CloseMiddle
    }

    [Header("显式引用")]
    [UnityEngine.Serialization.FormerlySerializedAs("网格")]
    [UnityEngine.InspectorName("网格")]
    public InventoryGridView mesh;
    [UnityEngine.Serialization.FormerlySerializedAs("配置")]
    [UnityEngine.InspectorName("配置")]
    public InventoryPresentationConfiguration configuration;
    [Header("开合时间")]
    [UnityEngine.Serialization.FormerlySerializedAs("打开时长")]
    [UnityEngine.InspectorName("打开时长")]
    public float openDuration = 0.45f;
    [UnityEngine.Serialization.FormerlySerializedAs("关闭时长")]
    [UnityEngine.InspectorName("关闭时长")]
    public float closeDuration = 0.3f;
    [Header("透视构图")]
    [UnityEngine.Serialization.FormerlySerializedAs("整理倾角")]
    [UnityEngine.InspectorName("整理倾角")]
    public float arrangeTiltAngle = 18f;
    [UnityEngine.Serialization.FormerlySerializedAs("合箱倾角")]
    [UnityEngine.InspectorName("合箱倾角")]
    public float closeCaseTiltAngle = 32f;
    [UnityEngine.Serialization.FormerlySerializedAs("箱盖打开角度")]
    [UnityEngine.InspectorName("箱盖打开角度")]
    public float caseLidOpenAngle = 95f;
    public PresentationState CurrentState { get; private set; }
    public bool Interactive => CurrentState == PresentationState.Interactive;

    /// <summary>打开完成。</summary>
    public event Action OpenComplete;
    /// <summary>关闭完成。</summary>
    public event Action CloseComplete;
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "公文包展示控制器+展示实例")]
    class PresentationInstance
    {
        [UnityEngine.Serialization.FormerlySerializedAs("数据")]
        [UnityEngine.InspectorName("数据")]
        public GridItem data;
        [UnityEngine.Serialization.FormerlySerializedAs("根")]
        [UnityEngine.InspectorName("根")]
        public GameObject root;
        [UnityEngine.Serialization.FormerlySerializedAs("中心")]
        [UnityEngine.InspectorName("中心")]
        public Vector3 center;
        [UnityEngine.Serialization.FormerlySerializedAs("尺寸")]
        [UnityEngine.InspectorName("尺寸")]
        public Vector3 size;
        [UnityEngine.Serialization.FormerlySerializedAs("配置")]
        [UnityEngine.InspectorName("配置")]
        public InventoryPresentationConfiguration.ItemPresentation configuration;
    }

    readonly Dictionary<GridItem, PresentationInstance> presentationItem = new Dictionary<GridItem, PresentationInstance>();
    readonly List<GridItem> recoveryList = new List<GridItem>();
    readonly Dictionary<string, Stack<PresentationInstance>> objectPool = new Dictionary<string, Stack<PresentationInstance>>();
    GameObject stage;
    Transform caseBody;
    Transform caseLid;
    AttacheCaseModelBinding caseModelBinding;
    Transform itemRoot;
    Camera presentationCamera;
    RenderTexture textureValue;
    RawImage view;
    private bool craftingBackdrop;
    Image landPointPrompt;
    GridItem dragItem;
    float pixelRatio;
    float expandExtent;
    float lastWidth;
    float lastHeight;
    float compositionCenter;
    CanvasGroup planeMeshGroup;
    GameObject spaceCellLine;
    Mesh cellLineMesh;
    Material cellLineMaterial;
    readonly List<Material> spaceMaterial = new List<Material>();
    readonly Dictionary<Image, MeshRenderer> overrideMapping = new Dictionary<Image, MeshRenderer>();
    readonly Dictionary<GridItem, Text> countMapping = new Dictionary<GridItem, Text>();
    readonly Stack<Text> countPool = new Stack<Text>();
    void Start()
    {
    }

    public void Prewarm(IReadOnlyList<GridItem> initialItems)
    {
        if (CurrentState != PresentationState.Close)
        {
            return;
        }

        if (mesh == null || configuration == null || configuration.attacheCaseModel == null)
        {
            return;
        }

        CreateStage();
        expandExtent = 1f;
        stage.SetActive(true);
        if (view != null)
        {
            view.gameObject.SetActive(false);
        }

        UpdateCaseLid();
        if (initialItems != null)
        {
            Synchronize(initialItems);
        }

        if (presentationCamera != null && textureValue != null)
        {
            presentationCamera.Render();
        }

        ImmediateHide();
    }

    public void Show()
    {
        if (CurrentState != PresentationState.Close)
        {
            return;
        }

        if (mesh == null || configuration == null || configuration.attacheCaseModel == null)
        {
            Debug.LogError("公文包缺少三维展示引用", this);
            CurrentState = PresentationState.Interactive;
            return;
        }

        CreateStage();
        expandExtent = 0f;
        UpdateCaseLid();
        stage.SetActive(true);
        view.gameObject.SetActive(true);
        CurrentState = PresentationState.OpenMiddle;
        StartCoroutine(PlayOpenLid());
    }

    IEnumerator PlayOpenLid()
    {
        float time = 0f;
        while (time < openDuration)
        {
            time += Time.unscaledDeltaTime;
            expandExtent = Mathf.SmoothStep(0f, 1f, time / Mathf.Max(0.01f, openDuration));
            UpdateCaseLid();
            yield return null;
        }

        expandExtent = 1f;
        UpdateCaseLid();
        CurrentState = PresentationState.Interactive;
        global::System.Action receiverValue1 = OpenComplete;
        if (!global::System.Object.ReferenceEquals(receiverValue1, null))
        {
            receiverValue1.Invoke();
        }
    }

    public IEnumerator CloseLid()
    {
        while (CurrentState == PresentationState.OpenMiddle)
        {
            yield return null;
        }

        if (CurrentState == PresentationState.Close)
        {
            yield break;
        }

        CurrentState = PresentationState.CloseMiddle;
        EndDrag();
        float time = 0f;
        while (time < closeDuration)
        {
            time += Time.unscaledDeltaTime;
            expandExtent = 1f - Mathf.SmoothStep(0f, 1f, time / Mathf.Max(0.01f, closeDuration));
            UpdateCaseLid();
            yield return null;
        }

        ImmediateHide();
        global::System.Action receiverValue2 = CloseComplete;
        if (!global::System.Object.ReferenceEquals(receiverValue2, null))
        {
            receiverValue2.Invoke();
        }
    }

    public void ImmediateHide()
    {
        StopAllCoroutines();
        EndDrag();
        CurrentState = PresentationState.Close;
        if (stage != null)
        {
            stage.SetActive(false);
        }

        if (view != null)
        {
            view.gameObject.SetActive(false);
        }
    }

    void UpdateCaseLid()
    {
        if (caseModelBinding != null)
        {
            caseModelBinding.ApplyOpenPose(expandExtent);
        }
        else if (caseLid != null)
        {
            caseLid.localRotation = Quaternion.Euler(caseLidOpenAngle * expandExtent, 0, 0);
        }

        if (itemRoot != null)
        {
            itemRoot.gameObject.SetActive(expandExtent > .18f);
        }

        if (presentationCamera != null)
        {
            float angle = Mathf.Lerp(closeCaseTiltAngle, arrangeTiltAngle, expandExtent) * Mathf.Deg2Rad;
            Vector3 target = new Vector3(0, compositionCenter, 0);
            presentationCamera.transform.localPosition = target + new Vector3(0, -Mathf.Sin(angle), -Mathf.Cos(angle)) * 20f;
            presentationCamera.transform.LookAt(stage.transform.TransformPoint(target), stage.transform.up);
        }
    }

    void CreateStage()
    {
        if (stage != null)
        {
            return;
        }

        stage = new GameObject("公文包独立展示台");
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(stage, gameObject.scene);
        stage.transform.position = Vector3.zero;
        caseBody = Instantiate(configuration.attacheCaseModel, stage.transform).transform;
        caseLid = caseBody.Find("箱盖铰链");
        caseModelBinding = caseBody.GetComponent<AttacheCaseModelBinding>();
        itemRoot = new GameObject("物品陈列").transform;
        itemRoot.SetParent(stage.transform, false);
        var cameraObject = new GameObject("公文包展示相机", typeof(Camera));
        cameraObject.transform.SetParent(stage.transform, false);
        presentationCamera = cameraObject.GetComponent<Camera>();
        presentationCamera.orthographic = false;
        presentationCamera.nearClipPlane = 0.1f;
        presentationCamera.farClipPlane = 50f;
        presentationCamera.clearFlags = CameraClearFlags.SolidColor;
        presentationCamera.backgroundColor = new Color(0, 0, 0, 0);
        presentationCamera.cullingMask = 1 << configuration.presentationLayer;
        presentationCamera.allowHDR = false;
        CreateLight("暖色主光", new Vector3(-4f, 5f, -7f), new Color(1f, 0.89f, 0.72f), 3.4f);
        CreateLight("冷色补光", new Vector3(5f, 1f, -5f), new Color(0.65f, 0.73f, 0.83f), 2.1f);
        SetLayer(stage);
        var imageObject = new GameObject("三维公文包画面", typeof(RectTransform), typeof(RawImage));
        imageObject.transform.SetParent(mesh.gridArea, false);
        view = imageObject.GetComponent<RawImage>();
        SetCraftingBackdrop(craftingBackdrop);
        var input = imageObject.AddComponent<AttacheCaseProjectionInput>();
        input.presentation = this;
        input.mesh = mesh;
        planeMeshGroup = mesh.gridContainer.GetComponent<CanvasGroup>();
        if (planeMeshGroup == null)
        {
            planeMeshGroup = mesh.gridContainer.gameObject.AddComponent<CanvasGroup>();
        }

        planeMeshGroup.alpha = 0;
        planeMeshGroup.blocksRaycasts = false;
        planeMeshGroup.interactable = false;
        var hintObject = new GameObject("落点轮廓", typeof(RectTransform), typeof(Image));
        hintObject.transform.SetParent(mesh.gridContainer, false);
        landPointPrompt = hintObject.GetComponent<Image>();
        landPointPrompt.raycastTarget = false;
        landPointPrompt.gameObject.SetActive(false);
        UpdateComposition();
    }

    void CreateLight(string name, Vector3 position, Color colorValue, float brightness)
    {
        var go = new GameObject(name, typeof(Light));
        go.transform.SetParent(stage.transform, false);
        go.transform.localPosition = position;
        var light = go.GetComponent<Light>();
        light.type = LightType.Point;
        light.range = 22f;
        light.color = colorValue;
        light.intensity = brightness;
        light.cullingMask = 1 << configuration.presentationLayer;
        light.shadows = LightShadows.Soft;
        light.shadowStrength = 0.45f;
    }

    void SetLayer(GameObject root)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
        {
            t.gameObject.layer = configuration.presentationLayer;
        }
    }

    void UpdateComposition()
    {
        if (mesh.TotalWidth <= 0 || mesh.TotalHeight <= 0)
        {
            return;
        }

        lastWidth = mesh.TotalWidth;
        lastHeight = mesh.TotalHeight;
        pixelRatio = 10f / lastWidth;
        float heightValue = lastHeight * pixelRatio;
        caseBody.localScale = new Vector3(1f, heightValue / 6f, 1f);
        float upperEdge = heightValue * 0.42f + 0.7f;
        if (caseModelBinding != null)
        {
            // 原版箱盖向外转动时会靠近展示相机，给投影保留上沿空间。
            upperEdge += heightValue * 0.36f;
        }
        float lowerEdge = 1.5f;
        float renderHeight = heightValue + upperEdge + lowerEdge;
        float centerHeight = (upperEdge - lowerEdge) * 0.5f;
        compositionCenter = centerHeight;
        presentationCamera.fieldOfView = 2f * Mathf.Atan(renderHeight * .5f / 20f) * Mathf.Rad2Deg;
        UpdateCaseLid();
        presentationCamera.aspect = 17f / renderHeight;
        var rt = view.rectTransform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(17f, renderHeight) / pixelRatio;
        ApplyCaseBackdropPlacement();
        int widthValue = Mathf.Min(configuration.textureWidth, SystemInfo.maxTextureSize);
        // 高度值2。
        int heightValue2 = Mathf.RoundToInt(widthValue / presentationCamera.aspect);
        if (textureValue == null || textureValue.width != widthValue || textureValue.height != heightValue2)
        {
            ReleaseTexture();
            textureValue = new RenderTexture(widthValue, heightValue2, 24, RenderTextureFormat.ARGB32);
            textureValue.name = "公文包展示纹理";
            textureValue.antiAliasing = 2;
            textureValue.Create();
            presentationCamera.targetTexture = textureValue;
            view.texture = textureValue;
        }

        RebuildSpaceCellLine();
    }

    public void Synchronize(IReadOnlyList<GridItem> data)
    {
        if (stage == null || data == null)
        {
            return;
        }

        recoveryList.Clear();
        foreach (var pair in presentationItem)
        {
            bool exists = false;
            foreach (var item in data)
            {
                if (ReferenceEquals(item, pair.Key))
                {
                    exists = true;
                    break;
                }
            }

            if (!exists)
            {
                recoveryList.Add(pair.Key);
            }
        }

        foreach (var key in recoveryList)
        {
            var instance = presentationItem[key];
            instance.root.SetActive(false);
            string identifier = key.item.itemId;
            if (!objectPool.TryGetValue(identifier, out var /* 对象池。 */ pool))
            {
                objectPool[identifier] = pool = new Stack<PresentationInstance>();
            }

            pool.Push(instance);
            presentationItem.Remove(key);
            if (countMapping.TryGetValue(key, out var /* 数量。 */ count))
            {
                count.gameObject.SetActive(false);
                countPool.Push(count);
                countMapping.Remove(key);
            }
        }

        foreach (var item in data)
        {
            if (item == null || item.item == null || presentationItem.ContainsKey(item))
            {
                continue;
            }

            var config = configuration.Find(item.item.itemId);
            if ((config == null || config.model == null) && item.item.worldModelPrefab != null)
            {
                config = new InventoryPresentationConfiguration.ItemPresentation();
                config.itemIdentifier = item.item.itemId;
                config.model = item.item.worldModelPrefab;
                config.orientation = new Vector3(0f, 90f, 0f);
                config.gridOccupancyRatio = 0.85f;
            }

            if (config == null || config.model == null)
            {
                Debug.LogError("缺少背包模型：" + item.item.displayName, this);
                continue;
            }

            PresentationInstance instance;
            if (objectPool.TryGetValue(item.item.itemId, out var /* 对象池。 */ pool) && pool.Count > 0)
            {
                instance = pool.Pop();
                instance.root.SetActive(true);
            }
            else
            {
                var root = new GameObject("陈列_" + item.item.displayName);
                root.transform.SetParent(itemRoot, false);
                var model = Instantiate(config.model, root.transform);
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.Euler(config.orientation);
                root.transform.localPosition = Vector3.zero;
                var renderers = model.GetComponentsInChildren<Renderer>();
                Bounds bounds = new Bounds(root.transform.position, Vector3.zero);
                bool firstElement = true;
                foreach (var renderer in renderers)
                {
                    if (firstElement)
                    {
                        bounds = renderer.bounds;
                        firstElement = false;
                    }
                    else
                    {
                        bounds.Encapsulate(renderer.bounds);
                    }
                }

                Vector3 center = bounds.center - root.transform.position;
                model.transform.localPosition = -center;
                instance = new PresentationInstance
                {
                    root = root,
                    size = bounds.size,
                    configuration = config
                };
                SetLayer(root);
            }

            instance.data = item;
            presentationItem.Add(item, instance);
            CreateCountText(item);
        }
    }

    void LateUpdate()
    {
        if (CurrentState == PresentationState.Close || stage == null)
        {
            return;
        }

        if (!Mathf.Approximately(lastWidth, mesh.TotalWidth) || !Mathf.Approximately(lastHeight, mesh.TotalHeight))
        {
            UpdateComposition();
        }

        if (textureValue != null && !textureValue.IsCreated())
        {
            textureValue.Create();
        }

        UpdateSpaceOverride(mesh.SelectedOverride);
        UpdateSpaceOverride(mesh.HoverOverride);
        UpdateSpaceOverride(landPointPrompt);
        if (view.transform.GetSiblingIndex() != 0)
        {
            view.transform.SetAsFirstSibling();
        }

        foreach (var pair in presentationItem)
        {
            var item = pair.Key;
            var instance = pair.Value;
            RectTransform widget = mesh.GetItemWidget(item);
            if (widget == null)
            {
                continue;
            }

            // width（宽度）：使用位置：作为 Mathf.Min(float, float) 的参数。
            InventoryPresentationConfiguration.ApplyWeaponOpticScopeVisual(instance.root, item.HasAttachedScope);
            PlaceItemModel(instance, item, widget);
            instance.root.SetActive(widget.gameObject.activeInHierarchy);
            UpdateCountText(item, widget);
        }
    }

    private void PlaceItemModel(PresentationInstance instance, GridItem item, RectTransform widget)
    {
        Vector3 size = instance.size;
        if ((item.rotation & 1) != 0)
        {
            (size.x, size.y) = (size.y, size.x);
        }

        Vector3 cameraPosition = presentationCamera.transform.localPosition;
        Vector3 positionOnGrid = (Vector3)widget.anchoredPosition * pixelRatio + instance.configuration.offset;
        float cameraDistance = -cameraPosition.z;
        float clearance = 0.08f - positionOnGrid.z;
        if (dragItem == item)
        {
            clearance += 0.28f;
        }
        positionOnGrid.z = 0f;

        // 按透视镜头投影后的占格尺寸计算比例，模型靠近镜头时仍留在对应格子内。
        Vector2 footprint = widget.rect.size * (pixelRatio * instance.configuration.gridOccupancyRatio);
        float skewX = Mathf.Abs(positionOnGrid.x - cameraPosition.x) / cameraDistance;
        float skewY = Mathf.Abs(positionOnGrid.y - cameraPosition.y) / cameraDistance;
        float width = size.x + size.z * (skewX + footprint.x / cameraDistance);
        float height = size.y + size.z * (skewY + footprint.y / cameraDistance);
        float scale = Mathf.Min(footprint.x / Mathf.Max(0.001f, width), footprint.y / Mathf.Max(0.001f, height))
            * (1f - clearance / cameraDistance);
        float depth = 1f - (clearance + size.z * scale * 0.5f) / cameraDistance;

        Transform root = instance.root.transform;
        root.localPosition = Vector3.LerpUnclamped(cameraPosition, positionOnGrid, depth);
        root.localScale = Vector3.one * scale;
        root.localRotation = Quaternion.Euler(0f, 0f, item.rotation * 90f);
    }

    public void BeginDrag(GridItem item)
    {
        dragItem = item;
    }

    internal void ShowTransferTarget(bool visible, Color color)
    {
        if (landPointPrompt == null)
        {
            return;
        }

        // 寄存取回由背包规则寻找空位，高亮整个可投放的箱内网格。
        landPointPrompt.rectTransform.anchoredPosition = Vector2.zero;
        landPointPrompt.rectTransform.sizeDelta = new Vector2(mesh.TotalWidth, mesh.TotalHeight);
        landPointPrompt.color = color;
        landPointPrompt.gameObject.SetActive(visible);
    }

    public void EndDrag()
    {
        dragItem = null;
        if (landPointPrompt != null)
        {
            landPointPrompt.gameObject.SetActive(false);
        }
    }

    public void PreviewLandPoint(GridItem item, Vector2 screenPosition, Vector2 offset)
    {
        if (landPointPrompt == null || InventoryManager.Instance == null)
        {
            return;
        }

        var mgr = InventoryManager.Instance;
        if (!mesh.TryGetDropGrid(item, screenPosition, offset, out int /* 横向。 */ x, out int /* 纵向。 */ y))
        {
            landPointPrompt.gameObject.SetActive(false);
            return;
        }

        bool valid = x >= 0 && y >= 0 && x + item.Width <= mgr.CaseWidth && y + item.Height <= mgr.CaseHeight;
        if (valid)
        {
            for (int row = y; row < y + item.Height; row++)
            {
                for (int col = x; col < x + item.Width; col++)
                {
                    var other = mgr.GetItemAt(col, row);
                    if (other != null && other != item && !mgr.CanCombine(item, other))
                    {
                        valid = false;
                    }
                }
            }
        }

        float step = mesh.CurrentCell + mesh.cellSpacing;
        Vector2 size = new Vector2(item.Width * step - mesh.cellSpacing, item.Height * step - mesh.cellSpacing);
        landPointPrompt.rectTransform.sizeDelta = size;
        landPointPrompt.rectTransform.anchoredPosition = new Vector2(x * step + size.x / 2f - mesh.TotalWidth / 2f, -y * step - size.y / 2f + mesh.TotalHeight / 2f);
        global::UnityEngine.UI.Image assignmentReceiver5 = landPointPrompt;
        if (valid)
        {
            assignmentReceiver5.color = new Color(0.68f, 0.72f, 0.61f, 0.2f);
        }
        else
        {
            assignmentReceiver5.color = new Color(0.65f, 0.15f, 0.1f, 0.3f);
        }

        landPointPrompt.gameObject.SetActive(true);
        landPointPrompt.transform.SetAsLastSibling();
    }

    // 鼠标先经过展示相机反投影，再使用原网格规则计算占格。
    public bool ScreenRotateMesh(Vector2 screenPosition, out Vector2 meshPosition)
    {
        meshPosition = Vector2.zero;
        if (view == null || presentationCamera == null || pixelRatio <= 0)
        {
            return false;
        }

        Canvas canvas = view.GetComponentInParent<Canvas>();
        Camera camera;
        if (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay)
        {
            camera = canvas.worldCamera;
        }
        else
        {
            camera = null;
        }

        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(view.rectTransform, screenPosition, camera, out var /* 局部。 */ local))
        {
            return false;
        }

        Rect rect = view.rectTransform.rect;
        Vector2 uv = new Vector2((local.x - rect.xMin) / rect.width, (local.y - rect.yMin) / rect.height);
        Ray ray = presentationCamera.ViewportPointToRay(uv);
        Plane plane = new Plane(stage.transform.forward, stage.transform.TransformPoint(new Vector3(0, 0, -.04f)));
        if (!plane.Raycast(ray, out float /* 距离。 */ distance))
        {
            return false;
        }

        Vector3 point = stage.transform.InverseTransformPoint(ray.GetPoint(distance));
        meshPosition = new Vector2(point.x, point.y) / pixelRatio;
        return true;
    }

    public Vector2 MeshRotateScreen(Vector2 meshPosition)
    {
        Vector3 world = stage.transform.TransformPoint(new Vector3(meshPosition.x * pixelRatio, meshPosition.y * pixelRatio, -.04f));
        Vector3 uv = presentationCamera.WorldToViewportPoint(world);
        Rect rect = view.rectTransform.rect;
        Vector3 point = view.rectTransform.TransformPoint(new Vector3(rect.xMin + uv.x * rect.width, rect.yMin + uv.y * rect.height, 0));
        Canvas canvas = view.GetComponentInParent<Canvas>();
        // 分支选出的画布的世界空间摄像机。
        global::UnityEngine.Camera selectedValue8;
        if (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay)
        {
            selectedValue8 = canvas.worldCamera;
        }
        else
        {
            selectedValue8 = null;
        }

        return RectTransformUtility.WorldToScreenPoint(selectedValue8, point);
    }

    void RebuildSpaceCellLine()
    {
        if (spaceCellLine == null)
        {
            spaceCellLine = new GameObject("箱内实体格线", typeof(MeshFilter), typeof(MeshRenderer));
            spaceCellLine.transform.SetParent(stage.transform, false);
            if (configuration.cellLineMaterial != null)
            {
                cellLineMaterial = new Material(configuration.cellLineMaterial);
            }
            else
            {
                cellLineMaterial = new Material(Shader.Find("Unlit/Color"));
            }

            cellLineMaterial.color = new Color(.34f, .36f, .33f);
            spaceCellLine.GetComponent<MeshRenderer>().sharedMaterial = cellLineMaterial;
            spaceCellLine.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            SetLayer(spaceCellLine);
        }

        if (cellLineMesh != null)
        {
            Destroy(cellLineMesh);
        }

        var vertices = new List<Vector3>();
        var indices = new List<int>();

        float width = mesh.TotalWidth * pixelRatio, height = mesh.TotalHeight * pixelRatio;
        float step = (mesh.CurrentCell + mesh.cellSpacing) * pixelRatio;
        int columns = Mathf.RoundToInt((mesh.TotalWidth + mesh.cellSpacing) / (mesh.CurrentCell + mesh.cellSpacing));
        int rows = Mathf.RoundToInt((mesh.TotalHeight + mesh.cellSpacing) / (mesh.CurrentCell + mesh.cellSpacing));
        for (int i = 0; i <= columns; i++)
        {
            float x = Mathf.Min(width, i * step) - width * .5f;
            AddCellLine(vertices, indices, x - .008f, -height * .5f, x + .008f, height * .5f);
        }

        for (int i = 0; i <= rows; i++)
        {
            float y = height * .5f - Mathf.Min(height, i * step);
            AddCellLine(vertices, indices, -width * .5f, y - .008f, width * .5f, y + .008f);
        }

        cellLineMesh = new Mesh
        {
            name = "箱内格线网格"
        };
        cellLineMesh.SetVertices(vertices);
        cellLineMesh.SetTriangles(indices, 0);
        cellLineMesh.RecalculateBounds();
        spaceCellLine.GetComponent<MeshFilter>().sharedMesh = cellLineMesh;
    }

    static void AddCellLine(List<Vector3> v, List<int> t, float left, float bottom, float right, float top)
    {
        int n = v.Count;
        v.Add(new Vector3(left, bottom, -.04f));
        v.Add(new Vector3(left, top, -.04f));
        v.Add(new Vector3(right, top, -.04f));
        v.Add(new Vector3(right, bottom, -.04f));
        t.Add(n);
        t.Add(n + 1);
        t.Add(n + 2);
        t.Add(n);
        t.Add(n + 2);
        t.Add(n + 3);
    }

    void UpdateSpaceOverride(Image source)
    {
        if (source == null)
        {
            return;
        }

        if (!overrideMapping.TryGetValue(source, out var /* 渲染器。 */ renderer))
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "箱内" + source.name;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(stage.transform, false);
            renderer = go.GetComponent<MeshRenderer>();
            global::UnityEngine.Material material;
            if (configuration.overrideMaterial != null)
            {
                material = new Material(configuration.overrideMaterial);
            }
            else
            {
                material = new Material(Shader.Find("菜单/箱内覆盖"));
            }

            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            spaceMaterial.Add(material);
            overrideMapping.Add(source, renderer);
            SetLayer(go);
        }

        renderer.gameObject.SetActive(Interactive && source.gameObject.activeInHierarchy);
        if (!renderer.gameObject.activeSelf)
        {
            return;
        }

        Vector2 pos = source.rectTransform.anchoredPosition * pixelRatio;
        renderer.transform.localPosition = new Vector3(pos.x, pos.y, -.055f);
        renderer.transform.localScale = new Vector3(source.rectTransform.rect.width * pixelRatio, source.rectTransform.rect.height * pixelRatio, 1);
        renderer.sharedMaterial.color = source.color;
    }

    void CreateCountText(GridItem item)
    {
        Text text;
        if (countPool.Count > 0)
        {
            text = countPool.Pop();
        }
        else
        {
            var go = new GameObject("三维物品数量", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(view.transform, false);
            text = go.GetComponent<Text>();
            global::UnityEngine.UI.Text assignmentReceiver11 = text;
            if (mesh.visualTheme != null)
            {
                assignmentReceiver11.font = mesh.visualTheme.interfaceFont;
            }
            else
            {
                assignmentReceiver11.font = null;
            }

            text.fontSize = 18;
            text.alignment = TextAnchor.LowerRight;
            text.raycastTarget = false;
            text.rectTransform.anchorMin = text.rectTransform.anchorMax = new Vector2(.5f, .5f);
            text.rectTransform.pivot = new Vector2(1, 0);
            text.rectTransform.sizeDelta = new Vector2(64, 30);
        }

        countMapping[item] = text;
    }

    internal void SetCraftingBackdrop(bool visible)
    {
        craftingBackdrop = visible;
        if (view != null)
        {
            view.raycastTarget = !visible;
            if (pixelRatio > 0f)
            {
                ApplyCaseBackdropPlacement();
            }
        }
    }

    private void ApplyCaseBackdropPlacement()
    {
        RectTransform rect = view.rectTransform;
        if (craftingBackdrop)
        {
            view.color = new Color(.56f, .56f, .56f, .65f);
            rect.localScale = Vector3.one * .87f;
            rect.anchoredPosition = new Vector2(rect.sizeDelta.x * .21f, compositionCenter / pixelRatio);
        }
        else
        {
            view.color = Color.white;
            rect.localScale = Vector3.one;
            rect.anchoredPosition = new Vector2(0f, compositionCenter / pixelRatio);
        }
    }

    void UpdateCountText(GridItem item, RectTransform widget)
    {
        if (!countMapping.TryGetValue(item, out var /* 文字。 */ text))
        {
            return;
        }

        bool showCount = InventoryGridView.TryReadItemNumber(item, out int number, out Color numberColor)
            && !craftingBackdrop && Interactive && widget.gameObject.activeInHierarchy;
        text.gameObject.SetActive(showCount);
        if (!text.gameObject.activeSelf)
        {
            return;
        }

        InventoryGridView.UpdateItemNumber(text, number, numberColor);
        Vector2 corner = widget.anchoredPosition + new Vector2(widget.rect.width * .5f - 4, -widget.rect.height * .5f + 4);
        Vector3 world = stage.transform.TransformPoint(new Vector3(corner.x * pixelRatio, corner.y * pixelRatio, -.04f));
        Vector3 uv = presentationCamera.WorldToViewportPoint(world);
        Rect rect = view.rectTransform.rect;
        text.rectTransform.anchoredPosition = new Vector2(rect.xMin + uv.x * rect.width, rect.yMin + uv.y * rect.height);
    }

    void OnDisable()
    {
        ImmediateHide();
    }

    void ReleaseTexture()
    {
        if (presentationCamera != null)
        {
            presentationCamera.targetTexture = null;
        }

        if (view != null)
        {
            view.texture = null;
        }

        if (textureValue != null)
        {
            textureValue.Release();
            Destroy(textureValue);
        }

        textureValue = null;
    }

    void OnDestroy()
    {
        ReleaseTexture();
        if (cellLineMesh != null)
        {
            Destroy(cellLineMesh);
        }

        if (cellLineMaterial != null)
        {
            Destroy(cellLineMaterial);
        }

        foreach (var material in spaceMaterial)
        {
            if (material != null)
            {
                Destroy(material);
            }
        }

        if (stage != null)
        {
            Destroy(stage);
        }

        if (view != null)
        {
            Destroy(view.gameObject);
        }

        if (landPointPrompt != null)
        {
            Destroy(landPointPrompt.gameObject);
        }
    }
}
