using System;
using System.Collections.Generic;
using GameArchitecture;
using UnityEngine;

/// <summary>
/// 佣兵模式与主包物品/字体/3D公文包只读桥接器（归属 06_InventoryAndUI）：
/// 向 DLC.Mercenaries 选人界面提供真实 ItemData 信息以及与对局内 AttacheCasePresentationController 同源的 3D 公文包渲染。
/// </summary>
public sealed class MercenaryItemPreviewBridge : IMercenaryItemPreviewProvider
{
    private const int CaseWidth = 10;
    private const int CaseHeight = 7;

    private readonly Font chineseFont;
    private readonly Font numericFont;
    private ItemData[] cachedAllItems;

    private GameObject previewStage;
    private Camera previewCamera;
    private RenderTexture previewTexture;
    private Transform itemRoot;
    private int previewLayer = 30;
    private readonly List<GameObject> spawnedModels = new List<GameObject>();
    private readonly List<Material> createdMaterials = new List<Material>();
    private Mesh generatedGridMesh;

    public MercenaryItemPreviewBridge(Font chineseFontRef, Font numericFontRef)
    {
        chineseFont = chineseFontRef;
        numericFont = numericFontRef;
    }

    public bool TryResolveItemPreview(string itemId, string resourcesPath, out MercenaryItemPreviewInfo info)
    {
        ItemData itemData = ResolveItemData(itemId, resourcesPath);
        if (itemData == null)
        {
            info = default(MercenaryItemPreviewInfo);
            return false;
        }

        bool isWeapon = itemData.itemType == ItemType.Weapon;
        bool isKnife = isWeapon && itemData.weaponType == WeaponType.Knife;
        int defaultMag = 0;
        if (isWeapon && !isKnife)
        {
            if (itemData.weaponType == WeaponType.Pistol)
            {
                defaultMag = 18;
            }
            else if (itemData.weaponType == WeaponType.Shotgun)
            {
                defaultMag = 8;
            }
            else if (itemData.weaponType == WeaponType.Rifle)
            {
                defaultMag = 5;
            }
        }

        info = new MercenaryItemPreviewInfo(
            itemData.itemId,
            itemData.displayName,
            itemData.icon,
            itemData.gridWidth,
            itemData.gridHeight,
            defaultMag,
            isWeapon,
            isKnife);
        return true;
    }

    public Font ResolveChineseFont()
    {
        if (chineseFont != null)
        {
            return chineseFont;
        }

        GameObject holder = Resources.Load<GameObject>("MercenariesUI/MercenaryFontHolder");
        if (holder != null)
        {
            UnityEngine.UI.Text cn = holder.GetComponent<UnityEngine.UI.Text>();
            if (cn != null && cn.font != null)
            {
                return cn.font;
            }
        }

        return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
    }

    public Font ResolveNumericFont()
    {
        if (numericFont != null)
        {
            return numericFont;
        }

        Font oswald = Resources.Load<Font>("MercenariesUI/Oswald-Medium");
        if (oswald != null)
        {
            return oswald;
        }

        return ResolveChineseFont();
    }

    public Texture RenderAttacheCase3DPreview(IReadOnlyList<MercenaryLoadoutSlotSpec> slots, bool showItems)
    {
        InventoryPresentationConfiguration config = LoadPresentationConfig();
        if (config == null || config.attacheCaseModel == null)
        {
            return null;
        }

        EnsureStageBuilt(config);
        ClearSpawnedItems();

        if (showItems && slots != null)
        {
            for (int index = 0; index < slots.Count; index++)
            {
                SpawnAndPlaceSlotItem(config, slots[index]);
            }
        }

        if (previewCamera != null && previewTexture != null)
        {
            if (!previewTexture.IsCreated())
            {
                previewTexture.Create();
            }

            RenderIsolatedPreviewCamera();
        }

        return previewTexture;
    }

    public bool TryProjectCaseCellToNormalizedRect(int col, int row, int width, int height, out Rect normalizedRect)
    {
        normalizedRect = default(Rect);
        if (previewCamera == null || previewStage == null || width <= 0 || height <= 0)
        {
            return false;
        }

        float left = -CaseWidth * 0.5f + col;
        float right = left + width;
        float top = CaseHeight * 0.5f - row;
        float bottom = top - height;

        Vector3 bl = previewCamera.WorldToViewportPoint(previewStage.transform.TransformPoint(new Vector3(left, bottom, -0.05f)));
        Vector3 tr = previewCamera.WorldToViewportPoint(previewStage.transform.TransformPoint(new Vector3(right, top, -0.05f)));
        Vector3 br = previewCamera.WorldToViewportPoint(previewStage.transform.TransformPoint(new Vector3(right, bottom, -0.05f)));
        Vector3 tl = previewCamera.WorldToViewportPoint(previewStage.transform.TransformPoint(new Vector3(left, top, -0.05f)));

        float minX = Mathf.Min(Mathf.Min(bl.x, tl.x), Mathf.Min(br.x, tr.x));
        float maxX = Mathf.Max(Mathf.Max(bl.x, tl.x), Mathf.Max(br.x, tr.x));
        float minY = Mathf.Min(Mathf.Min(bl.y, br.y), Mathf.Min(tl.y, tr.y));
        float maxY = Mathf.Max(Mathf.Max(bl.y, br.y), Mathf.Max(tl.y, tr.y));

        normalizedRect = new Rect(minX, minY, Mathf.Max(0.01f, maxX - minX), Mathf.Max(0.01f, maxY - minY));
        return true;
    }

    public void ReleaseAttacheCase3DPreview()
    {
        ClearSpawnedItems();

        if (previewCamera != null)
        {
            previewCamera.targetTexture = null;
            previewCamera = null;
        }

        if (previewTexture != null)
        {
            previewTexture.Release();
            UnityEngine.Object.Destroy(previewTexture);
            previewTexture = null;
        }

        if (generatedGridMesh != null)
        {
            UnityEngine.Object.Destroy(generatedGridMesh);
            generatedGridMesh = null;
        }

        for (int index = 0; index < createdMaterials.Count; index++)
        {
            if (createdMaterials[index] != null)
            {
                UnityEngine.Object.Destroy(createdMaterials[index]);
            }
        }

        createdMaterials.Clear();

        if (previewStage != null)
        {
            UnityEngine.Object.Destroy(previewStage);
            previewStage = null;
        }

        itemRoot = null;
    }

    private ItemData ResolveItemData(string itemId, string resourcesPath)
    {
        ItemData itemData = null;
        if (!string.IsNullOrWhiteSpace(resourcesPath))
        {
            itemData = Resources.Load<ItemData>(resourcesPath);
        }

        if (itemData == null && !string.IsNullOrWhiteSpace(itemId))
        {
            if (cachedAllItems == null)
            {
                cachedAllItems = Resources.LoadAll<ItemData>("Items");
            }

            if (cachedAllItems != null)
            {
                for (int index = 0; index < cachedAllItems.Length; index++)
                {
                    ItemData candidate = cachedAllItems[index];
                    if (candidate != null && string.Equals(candidate.itemId, itemId, StringComparison.Ordinal))
                    {
                        itemData = candidate;
                        break;
                    }
                }
            }
        }

        return itemData;
    }

    private static InventoryPresentationConfiguration LoadPresentationConfig()
    {
        GameObject holderObj = Resources.Load<GameObject>("MercenariesUI/MercenarySharedAssets");
        if (holderObj != null)
        {
            MercenarySharedAssetHolder holder = holderObj.GetComponent<MercenarySharedAssetHolder>();
            if (holder != null && holder.presentationConfiguration != null)
            {
                return holder.presentationConfiguration;
            }
        }

        InventoryPresentationConfiguration[] loaded = Resources.FindObjectsOfTypeAll<InventoryPresentationConfiguration>();
        if (loaded != null && loaded.Length > 0)
        {
            return loaded[0];
        }

        return null;
    }

    private void EnsureStageBuilt(InventoryPresentationConfiguration config)
    {
        if (previewStage != null && previewCamera != null && previewTexture != null)
        {
            return;
        }

        previewLayer = config.presentationLayer;
        previewStage = new GameObject("佣兵选人3D公文包展示台");
        UnityEngine.Object.DontDestroyOnLoad(previewStage);
        previewStage.transform.position = new Vector3(0f, -180f, 0f);

        GameObject caseInstance = UnityEngine.Object.Instantiate(config.attacheCaseModel, previewStage.transform);
        caseInstance.transform.localPosition = Vector3.zero;
        caseInstance.transform.localScale = new Vector3(1f, (float)CaseHeight / 6f, 1f);

        AttacheCaseModelBinding caseBinding = caseInstance.GetComponent<AttacheCaseModelBinding>();
        if (caseBinding != null)
        {
            caseBinding.ApplyOpenPose(1f);
            if (caseBinding.lid != null)
            {
                caseBinding.lid.localRotation = caseBinding.closedLidRotation * Quaternion.AngleAxis(116f, caseBinding.localOpenAxis);
            }
        }
        else
        {
            Transform caseLid = caseInstance.transform.Find("箱盖铰链");
            if (caseLid != null)
            {
                caseLid.localRotation = Quaternion.Euler(116f, 0f, 0f);
            }
        }

        BuildGridLinesObject(previewStage.transform, config);

        GameObject itemRootObj = new GameObject("陈列物品根节点");
        itemRootObj.transform.SetParent(previewStage.transform, false);
        itemRoot = itemRootObj.transform;

        GameObject camObj = new GameObject("选人公文包展示相机", typeof(Camera));
        camObj.transform.SetParent(previewStage.transform, false);
        previewCamera = camObj.GetComponent<Camera>();
        previewCamera.orthographic = false;
        previewCamera.nearClipPlane = 0.1f;
        previewCamera.farClipPlane = 50f;
        previewCamera.clearFlags = CameraClearFlags.SolidColor;
        previewCamera.backgroundColor = new Color(0f, 0f, 0f, 0f);
        previewCamera.cullingMask = 1 << previewLayer;
        previewCamera.allowHDR = false;
        previewCamera.enabled = false;

        float heightValue = CaseHeight;
        float upperEdge = 1.65f;
        float lowerEdge = 0.85f;
        float renderHeight = heightValue + upperEdge + lowerEdge;
        float centerHeight = (upperEdge - lowerEdge) * 0.5f;
        float angle = 2.5f * Mathf.Deg2Rad;
        Vector3 target = new Vector3(0f, centerHeight, 0f);

        previewCamera.fieldOfView = 2f * Mathf.Atan(renderHeight * 0.5f / 20f) * Mathf.Rad2Deg;
        previewCamera.aspect = 12.6f / renderHeight;
        previewCamera.transform.localPosition = target + new Vector3(0f, -Mathf.Sin(angle), -Mathf.Cos(angle)) * 20f;
        previewCamera.transform.LookAt(previewStage.transform.TransformPoint(target), previewStage.transform.up);

        CreateStageLight(previewStage.transform, "暖色主光", new Vector3(-4f, 5f, -7f), new Color(1f, 0.89f, 0.72f), 2.3f);
        CreateStageLight(previewStage.transform, "冷色补光", new Vector3(5f, 1f, -5f), new Color(0.65f, 0.73f, 0.83f), 1.1f);

        int texWidth = Mathf.Min(1280, SystemInfo.maxTextureSize);
        int texHeight = Mathf.RoundToInt(texWidth / previewCamera.aspect);
        previewTexture = new RenderTexture(texWidth, texHeight, 24, RenderTextureFormat.ARGB32);
        previewTexture.name = "佣兵选人公文包RT";
        previewTexture.antiAliasing = 2;
        previewTexture.Create();
        previewCamera.targetTexture = previewTexture;

        SetLayerRecursive(previewStage, previewLayer);
    }

    private void BuildGridLinesObject(Transform parent, InventoryPresentationConfiguration config)
    {
        GameObject linesObj = new GameObject("三维格线", typeof(MeshFilter), typeof(MeshRenderer));
        linesObj.transform.SetParent(parent, false);
        MeshRenderer renderer = linesObj.GetComponent<MeshRenderer>();
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        Material lineMat;
        if (config.cellLineMaterial != null)
        {
            lineMat = new Material(config.cellLineMaterial);
            lineMat.color = new Color(0.24f, 0.25f, 0.23f, 0.85f);
        }
        else
        {
            lineMat = new Material(Shader.Find("Unlit/Color"));
            lineMat.color = new Color(0.24f, 0.25f, 0.23f, 0.85f);
        }

        createdMaterials.Add(lineMat);
        renderer.sharedMaterial = lineMat;

        generatedGridMesh = new Mesh();
        generatedGridMesh.name = "MercenaryCaseGridLines";
        List<Vector3> verts = new List<Vector3>();
        List<int> tris = new List<int>();
        float halfW = CaseWidth * 0.5f;
        float halfH = CaseHeight * 0.5f;
        float halfThick = 0.018f;

        for (int col = 0; col <= CaseWidth; col++)
        {
            float x = -halfW + col;
            AddQuad(verts, tris, x - halfThick, -halfH, x + halfThick, halfH);
        }

        for (int row = 0; row <= CaseHeight; row++)
        {
            float y = -halfH + row;
            AddQuad(verts, tris, -halfW, y - halfThick, halfW, y + halfThick);
        }

        generatedGridMesh.SetVertices(verts);
        generatedGridMesh.SetTriangles(tris, 0);
        generatedGridMesh.RecalculateBounds();
        linesObj.GetComponent<MeshFilter>().sharedMesh = generatedGridMesh;
    }

    private static void AddQuad(List<Vector3> verts, List<int> tris, float left, float bottom, float right, float top)
    {
        int n = verts.Count;
        verts.Add(new Vector3(left, bottom, -0.04f));
        verts.Add(new Vector3(left, top, -0.04f));
        verts.Add(new Vector3(right, top, -0.04f));
        verts.Add(new Vector3(right, bottom, -0.04f));
        tris.Add(n);
        tris.Add(n + 1);
        tris.Add(n + 2);
        tris.Add(n);
        tris.Add(n + 2);
        tris.Add(n + 3);
    }

    private void CreateStageLight(Transform parent, string lightName, Vector3 localPos, Color color, float intensity)
    {
        GameObject obj = new GameObject(lightName, typeof(Light));
        obj.transform.SetParent(parent, false);
        obj.transform.localPosition = localPos;
        Light lightComp = obj.GetComponent<Light>();
        lightComp.type = LightType.Point;
        lightComp.range = 24f;
        lightComp.color = color;
        lightComp.intensity = intensity;
        lightComp.cullingMask = 1 << previewLayer;
        lightComp.shadows = LightShadows.None;
    }

    private void SpawnAndPlaceSlotItem(InventoryPresentationConfiguration config, MercenaryLoadoutSlotSpec slot)
    {
        ItemData itemData = ResolveItemData(slot.ItemId, slot.ResourcesPath);
        if (itemData == null)
        {
            return;
        }

        InventoryPresentationConfiguration.ItemPresentation itemCfg = config.Find(slot.ItemId);
        if ((itemCfg == null || itemCfg.model == null) && itemData.worldModelPrefab != null)
        {
            itemCfg = new InventoryPresentationConfiguration.ItemPresentation();
            itemCfg.itemIdentifier = slot.ItemId;
            itemCfg.model = itemData.worldModelPrefab;
            itemCfg.orientation = new Vector3(0f, 90f, 0f);
            itemCfg.gridOccupancyRatio = 0.85f;
        }

        if (itemCfg == null || itemCfg.model == null)
        {
            return;
        }

        GameObject root = new GameObject("PreviewItem_" + slot.ItemId);
        root.transform.SetParent(itemRoot, false);
        root.transform.position = Vector3.zero;
        root.transform.rotation = Quaternion.identity;
        root.transform.localScale = Vector3.one;

        GameObject model = UnityEngine.Object.Instantiate(itemCfg.model, root.transform);
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.Euler(itemCfg.orientation);

        bool hasScope = !string.IsNullOrEmpty(slot.AttachedScopeItemId);
        InventoryPresentationConfiguration.ApplyWeaponOpticScopeVisual(model, hasScope);

        Renderer[] renderers = model.GetComponentsInChildren<Renderer>(true);
        Bounds bounds = new Bounds(root.transform.position, Vector3.zero);
        bool first = true;
        for (int index = 0; index < renderers.Length; index++)
        {
            Renderer rend = renderers[index];
            if (rend == null || !rend.gameObject.activeInHierarchy)
            {
                continue;
            }

            if (first)
            {
                bounds = rend.bounds;
                first = false;
            }
            else
            {
                bounds.Encapsulate(rend.bounds);
            }
        }

        Vector3 centerOffset = bounds.center - root.transform.position;
        model.transform.localPosition = -centerOffset;

        int turns = slot.EffectiveRotationQuarterTurns;
        bool swapAxes = turns == 1 || turns == 3;
        int gridW;
        int gridH;
        if (swapAxes)
        {
            gridW = itemData.gridHeight;
            gridH = itemData.gridWidth;
        }
        else
        {
            gridW = itemData.gridWidth;
            gridH = itemData.gridHeight;
        }
        Vector3 size = bounds.size;
        if (swapAxes)
        {
            float tmp = size.x;
            size.x = size.y;
            size.y = tmp;
        }

        float centerX = -CaseWidth * 0.5f + (slot.GridX + gridW * 0.5f);
        float centerY = CaseHeight * 0.5f - (slot.GridY + gridH * 0.5f);
        Vector3 positionOnGrid = new Vector3(centerX, centerY, 0f) + itemCfg.offset;
        Vector3 cameraPos = previewCamera.transform.localPosition;
        float cameraDist = -cameraPos.z;
        float clearance = 0.08f - positionOnGrid.z;
        positionOnGrid.z = 0f;

        Vector2 footprint = new Vector2(gridW * 0.94f, gridH * 0.94f) * itemCfg.gridOccupancyRatio;
        float skewX = Mathf.Abs(positionOnGrid.x - cameraPos.x) / cameraDist;
        float skewY = Mathf.Abs(positionOnGrid.y - cameraPos.y) / cameraDist;
        float projW = size.x + size.z * (skewX + footprint.x / cameraDist);
        float projH = size.y + size.z * (skewY + footprint.y / cameraDist);
        float scale = Mathf.Min(footprint.x / Mathf.Max(0.001f, projW), footprint.y / Mathf.Max(0.001f, projH))
            * (1f - clearance / cameraDist);
        float depth = 1f - (clearance + size.z * scale * 0.5f) / cameraDist;

        root.transform.localPosition = Vector3.LerpUnclamped(cameraPos, positionOnGrid, depth);
        root.transform.localScale = Vector3.one * scale;
        if (turns != 0)
        {
            root.transform.localRotation = Quaternion.Euler(0f, 0f, turns * 90f);
        }
        else
        {
            root.transform.localRotation = Quaternion.identity;
        }

        SetLayerRecursive(root, previewLayer);
        spawnedModels.Add(root);
    }

    private void RenderIsolatedPreviewCamera()
    {
        if (previewCamera == null || previewStage == null)
        {
            return;
        }

        int layerBit = 1 << previewLayer;
        UnityEngine.Rendering.AmbientMode prevAmbientMode = RenderSettings.ambientMode;
        Color prevAmbientLight = RenderSettings.ambientLight;
        float prevAmbientIntensity = RenderSettings.ambientIntensity;

        Light[] allLights = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        List<Light> maskedLights = new List<Light>();
        List<int> prevMasks = new List<int>();
        for (int index = 0; index < allLights.Length; index++)
        {
            Light l = allLights[index];
            if (l == null || l.transform.IsChildOf(previewStage.transform))
            {
                continue;
            }

            if ((l.cullingMask & layerBit) != 0)
            {
                maskedLights.Add(l);
                prevMasks.Add(l.cullingMask);
                l.cullingMask &= ~layerBit;
            }
        }

        try
        {
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.035f, 0.036f, 0.040f, 1f);
            RenderSettings.ambientIntensity = 0.45f;
            previewCamera.Render();
        }
        finally
        {
            RenderSettings.ambientMode = prevAmbientMode;
            RenderSettings.ambientLight = prevAmbientLight;
            RenderSettings.ambientIntensity = prevAmbientIntensity;

            for (int index = 0; index < maskedLights.Count; index++)
            {
                if (maskedLights[index] != null)
                {
                    maskedLights[index].cullingMask = prevMasks[index];
                }
            }
        }
    }

    private void ClearSpawnedItems()
    {
        for (int index = 0; index < spawnedModels.Count; index++)
        {
            if (spawnedModels[index] != null)
            {
                // Destroy 在帧末才移除对象；必须先立即隐藏并脱离舞台，避免同帧 Render() 仍拍到上一角色武器。
                spawnedModels[index].SetActive(false);
                spawnedModels[index].transform.SetParent(null, false);
                UnityEngine.Object.Destroy(spawnedModels[index]);
            }
        }

        spawnedModels.Clear();
    }

    private static void SetLayerRecursive(GameObject root, int layer)
    {
        Transform[] transforms = root.GetComponentsInChildren<Transform>(true);
        for (int index = 0; index < transforms.Length; index++)
        {
            transforms[index].gameObject.layer = layer;
        }
    }
}
