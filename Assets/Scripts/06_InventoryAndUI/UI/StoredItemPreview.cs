using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

/// <summary>独立预览不注册模态，也不参与存取拖放，仅在需要时渲染。</summary>
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "寄存物品预览")]
public class StoredItemPreview : MonoBehaviour, IDragHandler, IBeginDragHandler, IEndDragHandler
{
    [Header("展示资源与界面")]
    [UnityEngine.Serialization.FormerlySerializedAs("配置")]
    [UnityEngine.InspectorName("配置")]
    public InventoryPresentationConfiguration configuration;
    [UnityEngine.Serialization.FormerlySerializedAs("画面")]
    [UnityEngine.InspectorName("画面")]
    public RawImage view;
    [UnityEngine.Serialization.FormerlySerializedAs("名称")]
    [UnityEngine.InspectorName("名称")]
    public Text nameValue;
    [UnityEngine.Serialization.FormerlySerializedAs("说明")]
    [UnityEngine.InspectorName("说明")]
    public Text descriptionValue;
    [UnityEngine.Serialization.FormerlySerializedAs("数量")]
    [UnityEngine.InspectorName("数量")]
    public Text countValue;
    [UnityEngine.Serialization.FormerlySerializedAs("提示")]
    [UnityEngine.InspectorName("提示")]
    public Text prompt;
    [Header("展示参数")]
    [UnityEngine.Serialization.FormerlySerializedAs("展示层")]
    [UnityEngine.InspectorName("展示层")]
    public int presentationLayer = 29;
    [UnityEngine.Serialization.FormerlySerializedAs("纹理尺寸")]
    [UnityEngine.InspectorName("纹理尺寸")]
    public int textureSize = 768;
    [UnityEngine.Serialization.FormerlySerializedAs("旋转速度")]
    [UnityEngine.InspectorName("旋转速度")]
    public float rotationSpeed = .35f;
    GameObject stage;
    Transform rotateAxis;
    GameObject model;
    Camera camera;
    RenderTexture textureValue;
    ItemData currentItem;
    bool needsDraw;
    bool drag;
    public void Select(GridItem item)
    {
        if (item == null || item.item == null)
        {
            Clear();
            return;
        }

        nameValue.text = item.item.displayName;
        descriptionValue.text = item.item.description;
        string scopeSuffix;
        if (item.HasAttachedScope)
        {
            scopeSuffix = "　　配件　已装瞄准镜";
        }
        else
        {
            scopeSuffix = string.Empty;
        }

        countValue.text = "数量　" + item.count + "　　占格　" + item.Width + " × " + item.Height + scopeSuffix;
        if (ShowModel(item.item))
        {
            InventoryPresentationConfiguration.ApplyWeaponOpticScopeVisual(model, item.HasAttachedScope);
            needsDraw = true;
        }
        else
        {
            prompt.text = "暂无三维模型";
        }
    }

    internal bool ShowModel(ItemData item)
    {
        if (item == null || view == null)
        {
            ClearModel();
            return false;
        }
        if (currentItem == item && model != null)
        {
            return true;
        }

        CreateStage();
        if (model != null)
        {
            model.SetActive(false);
            Destroy(model);
        }

        currentItem = item;
        global::InventoryPresentationConfiguration.ItemPresentation c;
        if (configuration != null)
        {
            c = configuration.Find(item.itemId);
        }
        else
        {
            c = null;
        }

        global::UnityEngine.GameObject prefab;
        if (c != null)
        {
            prefab = c.model;
        }
        else
        {
            prefab = item.GetInspectionModelPrefab();
        }

        if (prefab == null)
        {
            ClearModel();
            return false;
        }

        rotateAxis.localRotation = Quaternion.identity;
        model = Instantiate(prefab, rotateAxis);
        model.transform.localPosition = Vector3.zero;
        global::UnityEngine.Transform assignmentReceiver3 = model.transform;
        global::UnityEngine.Vector3 selectedValue4;
        if (c != null)
        {
            selectedValue4 = c.orientation;
        }
        else
        {
            selectedValue4 = item.inspectionModelRotation;
        }

        assignmentReceiver3.localRotation = Quaternion.Euler(selectedValue4);
        foreach (var b in model.GetComponentsInChildren<Behaviour>())
        {
            b.enabled = false;
        }

        foreach (var collider in model.GetComponentsInChildren<Collider>())
        {
            collider.enabled = false;
        }

        foreach (var t in model.GetComponentsInChildren<Transform>())
        {
            t.gameObject.layer = presentationLayer;
        }

        var rr = model.GetComponentsInChildren<Renderer>();
        if (rr.Length == 0)
        {
            ClearModel();
            return false;
        }

        Bounds bounds = rr[0].bounds;
        foreach (var r in rr)
        {
            bounds.Encapsulate(r.bounds);
        }

        float scale = 2.05f / Mathf.Max(.001f, bounds.size.magnitude);
        model.transform.localScale *= scale;
        model.transform.position = rotateAxis.position - (bounds.center - rotateAxis.position) * scale;
        rotateAxis.localRotation = Quaternion.Euler(8, -18, 0);
        if (prompt != null)
        {
            prompt.text = "拖动此处旋转物品";
        }
        view.color = Color.white;
        needsDraw = true;
        return true;
    }

    void CreateStage()
    {
        if (stage != null)
        {
            return;
        }

        stage = new GameObject("寄存物品预览舞台");
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(stage, gameObject.scene);
        stage.transform.position = new Vector3(0, -1000, 0);
        rotateAxis = new GameObject("检视转轴").transform;
        rotateAxis.SetParent(stage.transform, false);
        camera = new GameObject("寄存预览相机", typeof(Camera)).GetComponent<Camera>();
        camera.transform.SetParent(stage.transform, false);
        camera.transform.localPosition = new Vector3(0, 0, -4);
        camera.orthographic = true;
        camera.orthographicSize = 1.25f;
        camera.nearClipPlane = .05f;
        camera.farClipPlane = 10;
        camera.cullingMask = 1 << presentationLayer;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.clear;
        camera.enabled = false;
        float aspect = Mathf.Max(.2f, view.rectTransform.rect.width / Mathf.Max(1, view.rectTransform.rect.height));
        textureValue = new RenderTexture(textureSize, Mathf.RoundToInt(textureSize / aspect), 24, RenderTextureFormat.ARGB32)
        {
            name = "寄存物品预览纹理",
            antiAliasing = 2,
            filterMode = FilterMode.Bilinear
        };
        textureValue.Create();
        view.texture = textureValue;
        camera.targetTexture = textureValue;
        camera.aspect = aspect;
        foreach (int i in new[]
        {
            0,
            1
        }

        )
        {
            var l = new GameObject("预览柔光", typeof(Light)).GetComponent<Light>();
            l.transform.SetParent(stage.transform, false);
            l.type = LightType.Directional;
            global::UnityEngine.Transform assignmentReceiver5 = l.transform;
            // 分支选出的25。
            int selectedValue6;
            if (i == 0)
            {
                selectedValue6 = 25;
            }
            else
            {
                selectedValue6 = -20;
            }

            float argumentValue8 = selectedValue6;
            // 分支选出的130。
            int selectedValue7;
            if (i == 0)
            {
                selectedValue7 = -35;
            }
            else
            {
                selectedValue7 = 130;
            }

            assignmentReceiver5.localRotation = Quaternion.Euler(argumentValue8, selectedValue7, 0);
            global::UnityEngine.Light assignmentReceiver9 = l;
            if (i == 0)
            {
                assignmentReceiver9.color = new Color(1, .97f, .91f);
            }
            else
            {
                assignmentReceiver9.color = new Color(.77f, .85f, 1);
            }

            global::UnityEngine.Light assignmentReceiver11 = l;
            if (i == 0)
            {
                assignmentReceiver11.intensity = 1.5f;
            }
            else
            {
                assignmentReceiver11.intensity = .75f;
            }

            l.cullingMask = 1 << presentationLayer;
            l.shadows = LightShadows.None;
        }
    }

    void LateUpdate()
    {
        if (!needsDraw || camera == null)
        {
            return;
        }

        needsDraw = false;
        bool fog = RenderSettings.fog;
        try
        {
            RenderSettings.fog = false;
#if UNITY_EDITOR
            bool async = UnityEditor.ShaderUtil.allowAsyncCompilation;
            try
            {
                UnityEditor.ShaderUtil.allowAsyncCompilation = false;
                camera.Render();
            }
            finally
            {
                UnityEditor.ShaderUtil.allowAsyncCompilation = async;
            }
#else
            camera.Render();
#endif
        }
        finally
        {
            RenderSettings.fog = fog;
        }
    }

    public void OnBeginDrag(PointerEventData e)
    {
        drag = e.button == PointerEventData.InputButton.Left;
    }

    public void OnDrag(PointerEventData e)
    {
        if (!drag || rotateAxis == null)
        {
            return;
        }

        rotateAxis.Rotate(Vector3.up, -e.delta.x * rotationSpeed, Space.World);
        rotateAxis.Rotate(Vector3.right, e.delta.y * rotationSpeed, Space.World);
        needsDraw = true;
    }

    public void OnEndDrag(PointerEventData e)
    {
        drag = false;
    }

    private void ClearModel()
    {
        if (model != null)
        {
            model.SetActive(false);
            Destroy(model);
        }
        model = null;
        currentItem = null;
        if (view != null)
        {
            view.color = Color.clear;
        }
    }

    public void Clear()
    {
        ClearModel();
        if (nameValue != null)
        {
            nameValue.text = "物品详情";
        }

        if (descriptionValue != null)
        {
            descriptionValue.text = "选择寄存箱或背包中的物品以查看详情。";
        }

        if (countValue != null)
        {
            countValue.text = "";
        }

        if (prompt != null)
        {
            prompt.text = "";
        }
    }

    public void Close()
    {
        Clear();
        drag = false;
        needsDraw = false;
        if (view != null)
        {
            view.texture = null;
        }

        if (camera != null)
        {
            camera.targetTexture = null;
        }

        if (textureValue != null)
        {
            textureValue.Release();
            Destroy(textureValue);
        }

        textureValue = null;
        if (stage != null)
        {
            stage.SetActive(false);
            Destroy(stage);
        }

        stage = null;
        camera = null;
        rotateAxis = null;
    }

    void OnDisable()
    {
        Close();
    }

    void OnDestroy()
    {
        Close();
    }
}
