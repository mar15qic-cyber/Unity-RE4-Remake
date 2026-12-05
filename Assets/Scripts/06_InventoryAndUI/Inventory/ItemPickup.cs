using UnityEngine;

/// <summary>
/// 世界空间可拾取物品 — 旋转 + 范围检测 + 拾取
/// 实现 IInteractable 接口，通过 InteractionSystem 统一调度
/// </summary>
[RequireComponent(typeof(Collider))]
public class ItemPickup : MonoBehaviour, IInteractable
{
    /// <summary>当前物品数据配置。物品数据，为空时可通过 itemId 从 Resources 加载。</summary>
    [Header("物品")]
    [Tooltip("物品数据，为空时可通过 itemId 从 Resources 加载")]
    public ItemData item;
    [Tooltip("拾取数量")]
    public int count = 1;
    /// <summary>物品编号。itemId（用于运行时从 Resources/Items 加载）。</summary>
    [Tooltip("itemId（用于运行时从 Resources/Items 加载）")]
    public string itemId;
    /// <summary>模型覆盖。覆盖 ItemData 中的世界模型预制体（留空则使用 ItemData 中的设定）。</summary>
    [Header("模型")]
    [Tooltip("覆盖 ItemData 中的世界模型预制体（留空则使用 ItemData 中的设定）")]
    public GameObject modelOverride;
    [Header("拾取")]
    [Tooltip("拾取交互距离")]
    public float pickupRange = 2f;
    [Tooltip("旋转速度")]
    public float rotateSpeed = 90f;
    [Tooltip("上下浮动幅度")]
    public float bobAmplitude = 0.1f;
    [Tooltip("上下浮动速度")]
    public float bobSpeed = 2f;
    [Header("音效")]
    public string pickupSfx = "item_pickup";
    private string promptItemName;
    private string cachedPickupPrompt;

    private Transform displayPivot;
    private Vector3 displayStartPosition;
    private Quaternion displayStartRotation;
    private float displayAngle;
    private bool pickedUp;
    private bool inventoryFull;
    private bool groundedDrop;
    private Vector3 groundedContact;
    public float InteractRange => pickupRange;
    internal Vector3 ContactPoint
    {
        get
        {
            if (groundedDrop)
            {
                return transform.TransformPoint(groundedContact);
            }

            return transform.position;
        }
    }

    internal void ConfigureGroundDrop()
    {
        groundedDrop = true;
    }

    void Start()
    {
        if (item == null && !string.IsNullOrEmpty(itemId))
        {
            item = Resources.Load<ItemData>($"Items/{itemId}");
        }

        var col = GetComponent<Collider>();
        if (col != null)
        {
            col.isTrigger = true;
        }

        // 模型替换：如有真实模型预制体，替换占位几何体
        global::UnityEngine.GameObject availableValue1 = modelOverride;
        GameObject modelPrefab;
        if (!global::System.Object.ReferenceEquals(availableValue1, null))
        {
            modelPrefab = availableValue1;
        }
        else
        {
            // 分支选出的物品的世界空间模型预制件。
            global::UnityEngine.GameObject selectedValue2;
            if (item != null)
            {
                selectedValue2 = item.worldModelPrefab;
            }
            else
            {
                selectedValue2 = null;
            }

            modelPrefab = (selectedValue2);
        }

        if (modelPrefab != null)
        {
            // 移除占位 MeshFilter + MeshRenderer（保留 Collider 用于交互检测）
            var mf = GetComponent<MeshFilter>();
            var mr = GetComponent<MeshRenderer>();
            if (mf != null)
            {
                Destroy(mf);
            }

            if (mr != null)
            {
                // 销毁在帧末执行，先隐藏占位模型，避免被展示转轴重复收集。
                mr.enabled = false;
                Destroy(mr);
            }

            // 实例化真实模型作为子物体
            Transform existingModel = transform.Find("Model");
            if (existingModel != null && modelOverride == null)
            {
                existingModel.gameObject.SetActive(false);
                Destroy(existingModel.gameObject);
                existingModel = null;
            }

            foreach (Transform child in transform)
            {
                if (child.name.StartsWith("图集拾取标识"))
                {
                    child.gameObject.SetActive(false);
                }
            }

            global::UnityEngine.GameObject model;
            if (existingModel != null)
            {
                model = existingModel.gameObject;
            }
            else
            {
                model = Instantiate(modelPrefab, transform);
            }

            model.name = "Model";
            if (existingModel == null)
            {
                global::UnityEngine.Transform assignmentReceiver5 = model.transform;
                if (item != null)
                {
                    assignmentReceiver5.localPosition = item.modelOffset;
                }
                else
                {
                    assignmentReceiver5.localPosition = Vector3.zero;
                }

                global::UnityEngine.Transform assignmentReceiver7 = model.transform;
                global::UnityEngine.Vector3 selectedValue8;
                if (item != null)
                {
                    selectedValue8 = item.modelRotation;
                }
                else
                {
                    selectedValue8 = Vector3.zero;
                }

                assignmentReceiver7.localRotation = Quaternion.Euler(selectedValue8);
                global::UnityEngine.Transform assignmentReceiver9 = model.transform;
                if (item != null)
                {
                    assignmentReceiver9.localScale = item.modelScale;
                }
                else
                {
                    assignmentReceiver9.localScale = Vector3.one;
                }
            }

            // 移除子物体上的 Collider（交互由父物体 Collider 负责）
            foreach (var c in model.GetComponentsInChildren<Collider>())
            {
                Destroy(c);
            }
        }

        if (groundedDrop)
        {
            SeatGroundDrop();
        }
        else
        {
            CreateDisplayPivot();
        }
    }

    private void SeatGroundDrop()
    {
        Bounds bounds = default;
        bool hasBounds = false;
        foreach (Renderer renderer in GetComponentsInChildren<Renderer>())
        {
            if (!renderer.enabled)
            {
                continue;
            }

            if (!hasBounds)
            {
                bounds = renderer.bounds;
                hasBounds = true;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }

        groundedContact = transform.InverseTransformPoint(transform.position + Vector3.up * .06f);
        if (hasBounds)
        {
            float lift = transform.position.y - bounds.min.y + .008f;
            Vector3 contact = bounds.center;
            contact.y = Mathf.Max(bounds.min.y + .04f, bounds.center.y);
            groundedContact = transform.InverseTransformPoint(contact);
            transform.position += Vector3.up * lift;
        }
    }

    void OnEnable()
    {
        InteractionSystem.Register(this);
    }

    void OnDisable()
    {
        InteractionSystem.Unregister(this);
    }

    void Update()
    {
        if (pickedUp)
        {
            return;
        }

        if (displayPivot == null)
        {
            return;
        }

        displayAngle = Mathf.Repeat(displayAngle + rotateSpeed * Time.deltaTime, 360f);
        float bob = Mathf.Sin(Time.time * bobSpeed) * bobAmplitude;
        displayPivot.rotation = Quaternion.AngleAxis(displayAngle, Vector3.up) * displayStartRotation;
        displayPivot.position = transform.TransformPoint(displayStartPosition) + Vector3.up * bob;
    }

    private void CreateDisplayPivot()
    {
        // 只驱动展示模型，交互根与碰撞体始终留在地图摆放位置。
        // 使用渲染中心作为转轴，避免偏离原点的模型绕旧位置公转。
        Renderer[] renderers = GetComponentsInChildren<Renderer>();
        bool hasBounds = false;
        Bounds bounds = default;
        foreach (Renderer renderer in renderers)
        {
            if (!renderer.enabled)
            {
                continue;
            }

            if (!hasBounds)
            {
                bounds = renderer.bounds;
                hasBounds = true;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }

        if (!hasBounds)
        {
            return;
        }

        GameObject pivotObject = new GameObject("拾取物展示转轴");
        displayPivot = pivotObject.transform;
        displayPivot.SetParent(transform, false);
        displayPivot.position = bounds.center;
        displayStartPosition = displayPivot.localPosition;
        displayStartRotation = displayPivot.rotation;
        // 子级上的模型和图集保持编辑器中设置的世界位置。
        var visualRoots = new System.Collections.Generic.HashSet<Transform>();
        foreach (Renderer renderer in renderers)
        {
            if (!renderer.enabled)
            {
                continue;
            }

            if (renderer.transform == transform)
            {
                MeshFilter source = GetComponent<MeshFilter>();
                if (source == null || !(renderer is MeshRenderer))
                {
                    continue;
                }

                GameObject visual = new GameObject("拾取物展示模型");
                visual.transform.SetParent(transform, false);
                visual.AddComponent<MeshFilter>().sharedMesh = source.sharedMesh;
                MeshRenderer copy = visual.AddComponent<MeshRenderer>();
                copy.sharedMaterials = renderer.sharedMaterials;
                copy.shadowCastingMode = renderer.shadowCastingMode;
                copy.receiveShadows = renderer.receiveShadows;
                visualRoots.Add(visual.transform);
                renderer.enabled = false;
                continue;
            }

            Transform root = renderer.transform;
            while (root.parent != transform && root.parent != null)
            {
                root = root.parent;
            }

            visualRoots.Add(root);
        }

        foreach (Transform visualRoot in visualRoots)
        {
            visualRoot.SetParent(displayPivot, true);
        }
    }

    public bool CanInteract(Transform interactor)
    {
        if (pickedUp)
        {
            return false;
        }

        if (interactor.TryGetComponent(out LeonItemPickup pickup))
        {
            return pickup.CanReach(this);
        }

        return true;
    }

    public void Interact()
    {
        var player = LeonController.Instance;
        if (player != null && player.TryGetComponent(out LeonItemPickup pickup))
        {
            pickup.TryBegin(this);
            return;
        }

        if (TryCollect(out bool firstAcquisition) && firstAcquisition && ItemInspectionUI.Instance != null)
        {
            ItemInspectionUI.Instance.Show(item);
        }
    }

    public string GetPromptText()
    {
        if (inventoryFull)
        {
            return "公文包空间不足";
        }
        string itemName = itemId;
        if (item != null)
        {
            itemName = item.displayName;
        }

        if (cachedPickupPrompt == null || promptItemName != itemName)
        {
            promptItemName = itemName;
            cachedPickupPrompt = "拾取 " + itemName;
        }

        return cachedPickupPrompt;
    }

    internal bool TryCollect(out bool firstAcquisition)
    {
        firstAcquisition = false;
        if (pickedUp)
        {
            return false;
        }

        if (item == null)
        {
            Debug.LogWarning($"[ItemPickup] 物品数据为空: {itemId}");
            return false;
        }

        if (InventoryManager.Instance == null)
        {
            return false;
        }

        InventoryManager inventory = InventoryManager.Instance;
        // firstAcquisition（是否首个获取）：使用位置：ItemPickup.Pickup()。
        bool newlyAcquired = !inventory.HasAcquiredThisRun(item.itemId);
        bool success = inventory.AddItem(item, count);
        if (!success && count == 1 && item.itemType == ItemType.Weapon && item.itemId == "shotgun")
        {
            success = inventory.Model.TryAddWeaponWithRearrangement(item);
        }
        inventoryFull = !success;
        if (inventoryFull)
        {
            AudioManager.PlayInterface(AudioEventNames.UIError);
        }

        if (success)
        {
            pickedUp = true;
            global::AudioManager receiverValue12 = AudioManager.Instance;
            if (!global::System.Object.ReferenceEquals(receiverValue12, null))
            {
                string sound = pickupSfx;
                if (sound == AudioEventNames.ItemPickup && receiverValue12.library != null)
                {
                    string typedSound = AudioEventNames.ItemPickup;
                    if (item.itemType == ItemType.Ammo)
                    {
                        typedSound = AudioEventNames.ItemPickupAmmo;
                    }
                    else if (item.itemType == ItemType.Healing)
                    {
                        typedSound = AudioEventNames.ItemPickupHealing;
                    }
                    else if (item.itemType == ItemType.CraftingIngredient)
                    {
                        typedSound = AudioEventNames.ItemPickupMaterial;
                    }
                    else if (item.itemType == ItemType.Key)
                    {
                        typedSound = AudioEventNames.ItemPickupKey;
                    }
                    else if (item.itemType == ItemType.Weapon && item.itemId == "shotgun")
                    {
                        typedSound = AudioEventNames.ItemPickupW870;
                    }

                    if (receiverValue12.library.HasEvent(typedSound))
                    {
                        sound = typedSound;
                    }
                }

                receiverValue12.PlaySfx(sound);
            }

            firstAcquisition = newlyAcquired;
            if (newlyAcquired && item.itemId == "shotgun")
            {
                VillageLeonDialogue.Report(LeonController.Instance, VillageSpeechCue.ShotgunPickup);
            }
            gameObject.SetActive(false);
            Destroy(gameObject);
        }

        return success;
    }
}
