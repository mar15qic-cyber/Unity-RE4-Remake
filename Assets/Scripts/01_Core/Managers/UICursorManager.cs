using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 全局光标管理器 — 统一管理界面光标的普通与悬停样式。
/// 普通状态使用浅色箭头，悬停可交互控件时使用深色箭头，确保在深色背包界面上清晰可见。
/// 通过 Cursor.SetCursor 设置光标，所有场景统一调用。
/// </summary>
public class UICursorManager : Singleton<UICursorManager>
{
    [Header("光标贴图")]
    public Texture2D defaultCursorTex;
    public Texture2D pressedCursorTex;
    /// <summary>未在检视面板赋值时，是否使用项目内置素材作为后备。</summary>
    [Tooltip("未在检视面板赋值时，是否使用项目内置素材作为后备")]
    public bool loadFallbackFromResources = true;
    [Header("光标热点")]
    public Vector2 hotspot = new Vector2(2f, 2f);
    /// <summary>是否力度软件光标。强制使用软件光标，确保自定义光标贴图和热点在不同平台保持一致。</summary>
    [Header("光标显示")]
    [Tooltip("强制使用软件光标，确保自定义光标贴图和热点在不同平台保持一致")]
    public bool forceSoftwareCursor = true;
    /// <summary>自定义光标相对于原始贴图的显示比例。</summary>
    [Range(0.25f, 1f)]
    [Tooltip("自定义光标相对于原始贴图的显示比例")]
    public float cursorScale = 0.32f;
    private bool customCursorActive;
    private bool isOverButton;
    private Texture2D generatedDefaultCursor;
    private Texture2D generatedPressedCursor;
    private EventSystem cachedEventSystem;
    private PointerEventData hoverPointer;
    private readonly System.Collections.Generic.List<RaycastResult> hoverResults = new System.Collections.Generic.List<RaycastResult>(32);
    void Start()
    {
        CacheHoverPointer();
        LoadCursorTextures();
        if (customCursorActive)
        {
            ApplyCursor();
        }
    }

    void LoadCursorTextures()
    {
        if (!loadFallbackFromResources)
        {
            return;
        }

        if (defaultCursorTex != null && pressedCursorTex != null)
        {
            return;
        }

        var sprites = Resources.LoadAll<Sprite>("Pictures/cs_ui0300_0_iam.tex");
        if (sprites == null || sprites.Length == 0)
        {
            Debug.LogWarning("[界面光标] 未找到后备光标素材，请在检视面板中赋值。");
            return;
        }

        foreach (var s in sprites)
        {
            if (s.name == "cs_ui0300_0_iam.tex_0" && defaultCursorTex == null)
            {
                generatedDefaultCursor = ExtractReadableTexture(s);
                defaultCursorTex = generatedDefaultCursor;
            }

            if (s.name == "cs_ui0300_0_iam.tex_1" && pressedCursorTex == null)
            {
                generatedPressedCursor = ExtractReadableTexture(s);
                pressedCursorTex = generatedPressedCursor;
            }
        }
    }

    /// <summary>
    /// 从 Sprite 的子区域提取独立 Texture2D（Cursor.SetCursor 需要独立 Texture2D）
    /// </summary>
    Texture2D ExtractReadableTexture(Sprite sprite)
    {
        var srcTex = sprite.texture;
        var rect = sprite.rect;
        int x = Mathf.RoundToInt(rect.x);
        int y = Mathf.RoundToInt(rect.y);
        int w = Mathf.RoundToInt(rect.width);
        int h = Mathf.RoundToInt(rect.height);
        // 直接从可读纹理中提取像素
        var pixels = srcTex.GetPixels(x, y, w, h);
        int scaledWidth = Mathf.Max(8, Mathf.RoundToInt(w * Mathf.Clamp(cursorScale, 0.25f, 1f)));
        int scaledHeight = Mathf.Max(8, Mathf.RoundToInt(h * Mathf.Clamp(cursorScale, 0.25f, 1f)));
        var source = new Texture2D(w, h, TextureFormat.RGBA32, false);
        source.filterMode = FilterMode.Bilinear;
        source.SetPixels(pixels);
        source.Apply();
        var readable = new Texture2D(scaledWidth, scaledHeight, TextureFormat.RGBA32, false);
        readable.filterMode = FilterMode.Bilinear;
        for (int targetY = 0; targetY < scaledHeight; targetY++)
        {
            float v = (targetY + 0.5f) / scaledHeight;
            for (int targetX = 0; targetX < scaledWidth; targetX++)
            {
                float u = (targetX + 0.5f) / scaledWidth;
                readable.SetPixel(targetX, targetY, source.GetPixelBilinear(u, v));
            }
        }

        readable.Apply();
        Destroy(source);
        return readable;
    }

    void Update()
    {
        if (!customCursorActive)
        {
            return;
        }

        if (Cursor.lockState != CursorLockMode.None)
        {
            Cursor.lockState = CursorLockMode.None;
        }

        if (!Cursor.visible)
        {
            Cursor.visible = true;
        }

        UpdateHoverState();
    }

    void UpdateHoverState()
    {
        bool nowOverButton = false;
        CacheHoverPointer();
        if (EventSystem.current != null)
        {
            Vector2 pointerPosition;
            if (Mouse.current != null)
            {
                pointerPosition = Mouse.current.position.ReadValue();
            }
            else
            {
                pointerPosition = (Vector2)Input.mousePosition;
            }

            hoverPointer.Reset();
            hoverPointer.position = pointerPosition;
            hoverResults.Clear();
            EventSystem.current.RaycastAll(hoverPointer, hoverResults);
            foreach (var r in hoverResults)
            {
                Selectable selectable = r.gameObject.GetComponentInParent<Selectable>();
                if ((selectable != null && selectable.IsInteractable()) || r.gameObject.GetComponentInParent<ScrollRect>() != null)
                {
                    nowOverButton = true;
                    break;
                }
            }
        }

        if (nowOverButton != isOverButton)
        {
            isOverButton = nowOverButton;
            ApplyCursor();
        }
    }

    void ApplyCursor()
    {
        global::UnityEngine.Texture2D tex;
        if (isOverButton)
        {
            tex = pressedCursorTex;
        }
        else
        {
            tex = defaultCursorTex;
        }

        if (tex != null)
        {
            global::UnityEngine.Texture2D argumentValue4 = tex;
            global::UnityEngine.Vector2 argumentValue5 = hotspot;
            global::UnityEngine.CursorMode selectedValue3;
            if (forceSoftwareCursor)
            {
                selectedValue3 = CursorMode.ForceSoftware;
            }
            else
            {
                selectedValue3 = CursorMode.Auto;
            }

            Cursor.SetCursor(argumentValue4, argumentValue5, selectedValue3);
        }
        else
        {
            Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
        }
    }

    private void CacheHoverPointer()
    {
        bool conditionResult7;
        if (cachedEventSystem == EventSystem.current)
        {
            bool selectedValue6;
            if (EventSystem.current != null)
            {
                selectedValue6 = hoverPointer != null;
            }
            else
            {
                selectedValue6 = hoverPointer == null;
            }

            conditionResult7 = (selectedValue6);
        }
        else
        {
            conditionResult7 = false;
        }

        if (conditionResult7)
        {
            return;
        }

        cachedEventSystem = EventSystem.current;
        if (cachedEventSystem != null)
        {
            hoverPointer = new PointerEventData(cachedEventSystem);
        }
        else
        {
            hoverPointer = null;
        }

        hoverResults.Clear();
    }

    /// <summary>启用自定义光标（UI 场景调用）</summary>
    public void ShowCustomCursor()
    {
        if (defaultCursorTex == null)
        {
            LoadCursorTextures();
        }

        customCursorActive = true;
        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;
        isOverButton = false;
        ApplyCursor();
    }

    /// <summary>隐藏光标并锁定（游戏场景调用）</summary>
    public void HideCustomCursor()
    {
        customCursorActive = false;
        Cursor.visible = false;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
    }

    /// <summary>实现基类的 OnDestroy 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    protected override void OnDestroy()
    {
        base.OnDestroy();
        if (generatedDefaultCursor != null)
        {
            Destroy(generatedDefaultCursor);
        }

        if (generatedPressedCursor != null)
        {
            Destroy(generatedPressedCursor);
        }
    }
}
