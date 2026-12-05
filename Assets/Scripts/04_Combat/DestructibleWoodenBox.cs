using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>可破坏木箱与木桶组件：支持枪械击碎与玩家体术踢碎，破碎后生成碎片并按掉落表产出补给。</summary>
[DisallowMultipleComponent]
public class DestructibleWoodenBox : MonoBehaviour, IDamageable, IInteractable
{
    private static readonly List<DestructibleWoodenBox> sceneBoxes = new List<DestructibleWoodenBox>();
    private static readonly RaycastHit[] meleeLosHits = new RaycastHit[16];
    private static readonly List<Collider> interactorColliderBuffer = new List<Collider>(32);
    [Header("耐久")]
    public float maxHealth = 15f;
    [Header("破碎表现")]
    public float breakDuration = 0.75f;
    public float scatterDistance = 0.75f;
    public float upwardScatter = 0.25f;
    public float spinDegrees = 75f;
    public float finalScale = 0.15f;
    public bool hideAfterBreak = true;
    [Header("导入模型清理")]
    public bool removeChildLights = true;
    public bool removeChildCameras = true;
    [Header("程序化碎片")]
    public bool useProceduralDebris = true;
    [SerializeField] private GameObject nativeBreakPieces;
    public int plankFragmentCount = 10;
    public int chipFragmentCount = 18;
    public Vector2 plankLengthRange = new Vector2(0.35f, 0.75f);
    public Vector2 plankWidthRange = new Vector2(0.06f, 0.14f);
    public Vector2 plankThicknessRange = new Vector2(0.025f, 0.055f);
    public float fragmentImpulse = 3.2f;
    public float fragmentUpwardImpulse = 1.2f;
    public float fragmentTorque = 9f;
    public float fragmentLifetime = 3.5f;
    public float fragmentShrinkDuration = 0.8f;
    public bool spawnDustEffect = true;
    public int dustParticleCount = 28;
    public Color dustColor = new Color(0.48f, 0.36f, 0.24f, 0.55f);
    [Header("碎片材质")]
    public Material fragmentMaterialOverride;
    public bool forceRuntimeFragmentMaterial = true;
    public Color fragmentTint = new Color(0.72f, 0.52f, 0.31f, 1f);
    [Header("体术交互")]
    public bool allowMeleeBreak = true;
    public float meleeBreakRange = 2f;
    public bool requireMeleeFacing = false;
    [Range(10f, 180f)]
    public float meleeFacingAngle = 130f;
    public string meleePromptText = "破坏木箱";
    [Tooltip("木桶使用踢击桶身。放在高处时仍使用肘击。")]
    public bool isBarrel;
    [Header("箱内掉落")]
    public bool spawnLootOnBreak = true;
    public bool useDropTableLoot = true;
    [Tooltip("启用后与敌人死亡一样独立摇取金钱")]
    public bool includeMoneyDrop = true;
    [Tooltip("关闭时保留与敌人死亡相同的不掉落权重；仅用于特殊奖励箱时开启")]
    public bool guaranteeDropTableLoot = false;
    public ItemData[] fixedLoot;
    public Vector2Int fixedLootCountRange = new Vector2Int(1, 1);
    public float lootScatterRadius = 0.35f;
    [Header("可选特效")]
    public ParticleSystem breakEffect;
    public AudioSource breakAudio;
    [Tooltip("木箱尚未破坏时的碰撞声")]
    public AudioEventData hitAudioEvent;
    [Tooltip("木箱首次破坏时的断裂声")]
    public AudioEventData breakAudioEvent;
    [Tooltip("随破坏播放一次的碎片声")]
    public AudioEventData debrisAudioEvent;

    internal bool HasDamageAudio => hitAudioEvent != null || breakAudioEvent != null;
    private float currentHealth;
    private bool broken;
    internal bool IsBroken => broken;
    private Collider[] cachedColliders;
    private Renderer[] cachedRenderers;
    private FragmentState[] fragments;
    private Material runtimeFragmentMaterial;
    private Material runtimeDustMaterial;
    private Transform lastInteractor;
    public float InteractRange => meleeBreakRange;

    private struct FragmentState
    {
        public Transform transform;
        public Vector3 startPosition;
        public Quaternion startRotation;
        public Vector3 startScale;
        public Vector3 targetPosition;
        public Quaternion targetRotation;
        public Vector3 targetScale;
    }

    private void Start()
    {
        RemoveImportedChildLights();
        RemoveImportedChildCameras();
        CacheSceneReferences();
        CacheFragments(transform.position + Vector3.up * 0.5f);
    }

    private void OnEnable()
    {
        if (!sceneBoxes.Contains(this))
        {
            sceneBoxes.Add(this);
        }

        InteractionSystem.Register(this);
    }

    private void OnDisable()
    {
        sceneBoxes.Remove(this);
        InteractionSystem.Unregister(this);
    }

    private void OnDestroy()
    {
        if (runtimeFragmentMaterial != null)
        {
            Destroy(runtimeFragmentMaterial);
        }

        if (runtimeDustMaterial != null)
        {
            Destroy(runtimeDustMaterial);
        }
    }

    private void CacheSceneReferences()
    {
        currentHealth = Mathf.Max(1f, maxHealth);
        cachedColliders = GetComponentsInChildren<Collider>(true);
        cachedRenderers = GetComponentsInChildren<Renderer>(true);
    }

    private void RemoveImportedChildLights()
    {
        if (!removeChildLights)
        {
            return;
        }

        Light[] childLights = GetComponentsInChildren<Light>(true);
        for (int i = childLights.Length - 1; i >= 0; i--)
        {
            Light childLight = childLights[i];
            if (childLight == null)
            {
                continue;
            }

            if (Application.isPlaying)
            {
                Destroy(childLight);
            }
            else
            {
                childLight.enabled = false;
            }
        }
    }

    private void RemoveImportedChildCameras()
    {
        if (!removeChildCameras)
        {
            return;
        }

        Camera[] childCameras = GetComponentsInChildren<Camera>(true);
        for (int i = childCameras.Length - 1; i >= 0; i--)
        {
            Camera childCamera = childCameras[i];
            if (childCamera == null)
            {
                continue;
            }

            if (Application.isPlaying)
            {
                Destroy(childCamera);
            }
            else
            {
                childCamera.enabled = false;
            }
        }
    }

    public void TakeDamage(float damage)
    {
        TakeDamage(damage, transform.position + Vector3.up * 0.5f);
    }

    public void TakeDamage(float damage, Vector3 hitPoint)
    {
        if (broken || damage <= 0f)
        {
            return;
        }

        currentHealth -= damage;
        if (currentHealth > 0f)
        {
            if (hitAudioEvent != null && AudioManager.Instance != null)
            {
                AudioManager.Instance.Play3D(hitAudioEvent, hitPoint);
            }

            return;
        }

        Break(hitPoint);
    }

    public bool CanInteract(Transform interactor)
    {
        if (!allowMeleeBreak || broken || interactor == null)
        {
            return false;
        }

        Vector3 contact = ResolveMeleeHitPoint(interactor);
        Vector3 horizontalOffset = contact - interactor.position;
        horizontalOffset.y = 0f;
        if (horizontalOffset.magnitude > Mathf.Min(meleeBreakRange, 1.15f) ||
            Mathf.Abs(contact.y - ResolveMeleeOrigin(interactor).y) > 0.95f)
        {
            return false;
        }

        if (requireMeleeFacing && !IsInteractorFacingBox(interactor))
        {
            return false;
        }

        if (!IsMeleePathClear(interactor))
        {
            return false;
        }

        lastInteractor = interactor;
        return true;
    }

    public void Interact()
    {
        Transform interactor;
        if (lastInteractor != null)
        {
            interactor = lastInteractor;
        }
        else
        {
            if (LeonController.Instance != null)
            {
                interactor = LeonController.Instance.transform;
            }
            else
            {
                interactor = null;
            }
        }

        LeonCombat combat;
        if (interactor != null)
        {
            combat = interactor.GetComponent<LeonCombat>();
        }
        else
        {
            combat = null;
        }

        if (combat != null)
        {
            combat.TryStartWoodenBoxMelee(this);
            return;
        }

        TryBreakByMelee(interactor);
    }

    public string GetPromptText()
    {
        if (broken)
        {
            return string.Empty;
        }
        else
        {
            return meleePromptText;
        }
    }

    public bool TryBreakByMelee(Transform interactor)
    {
        if (!CanInteract(interactor))
        {
            return false;
        }

        Break(ResolveMeleeHitPoint(interactor));
        return true;
    }

    internal Vector3 GetMeleeKickPoint(Transform interactor)
    {
        return ResolveMeleeHitPoint(interactor);
    }

    internal float GetMeleeDistance(Transform interactor)
    {
        Vector3 offset = ResolveMeleeHitPoint(interactor) - interactor.position;
        offset.y = 0f;
        return offset.magnitude;
    }

    internal bool TryBreakAtAlignedContact(Transform interactor, FullBodyActionType action)
    {
        float reach = 0.74f;
        if (action == FullBodyActionType.WoodenBoxKick)
        {
            reach = 0.86f;
        }

        if (!CanInteract(interactor) || GetMeleeDistance(interactor) > reach)
        {
            return false;
        }

        Vector3 contact = ResolveMeleeHitPoint(interactor);
        Vector3 toContact = Vector3.ProjectOnPlane(contact - interactor.position, Vector3.up);
        if (toContact.sqrMagnitude > 0.0025f && Vector3.Angle(interactor.forward, toContact) > 38f)
        {
            return false;
        }

        Break(contact);
        return true;
    }

    internal FullBodyActionType SelectMeleeAction(Transform interactor, WeaponType weapon)
    {
        Bounds bounds = ResolveWorldBounds();
        if (bounds.min.y - interactor.position.y >= 0.44f)
        {
            if (weapon == WeaponType.Pistol)
            {
                return FullBodyActionType.WoodenBoxPistolElbow;
            }
            return FullBodyActionType.WoodenBoxElbow;
        }

        if (isBarrel)
        {
            return FullBodyActionType.WoodenBoxKick;
        }

        Vector3 near = bounds.ClosestPoint(interactor.position);
        near.y = interactor.position.y;
        if ((near - interactor.position).sqrMagnitude > 0.60f * 0.60f)
        {
            // 踩踏用于脚边箱体；较远的地面箱体使用前踢，避免隔着板沿原地踩空。
            return FullBodyActionType.WoodenBoxKick;
        }
        return FullBodyActionType.WoodenBoxStomp;
    }

    internal bool TryBreakAtContact(Transform interactor, Vector3 start, Vector3 end, float radius)
    {
        if (!CanInteract(interactor))
        {
            return false;
        }

        Vector3 tip = end + (end - start).normalized * radius;
        foreach (Collider shape in cachedColliders)
        {
            if (shape == null || !shape.enabled || shape.isTrigger)
            {
                continue;
            }

            for (int sample = 0; sample <= 3; sample++)
            {
                Vector3 strike = Vector3.Lerp(start, tip, sample / 3f);
                Vector3 contact = shape.ClosestPoint(strike);
                if ((contact - strike).sqrMagnitude <= radius * radius)
                {
                    Break(contact);
                    return true;
                }
            }
        }

        return false;
    }

    public static bool TryBreakNearestByMelee(Transform interactor, out DestructibleWoodenBox target)
    {
        if (!TryFindNearestByMelee(interactor, out target))
        {
            return false;
        }

        return target.TryBreakByMelee(interactor);
    }

    public static bool TryFindNearestByMelee(Transform interactor, out DestructibleWoodenBox target)
    {
        target = null;
        if (interactor == null)
        {
            return false;
        }

        float bestDistance = float.MaxValue;
        for (int i = sceneBoxes.Count - 1; i >= 0; i--)
        {
            DestructibleWoodenBox box = sceneBoxes[i];
            if (box == null)
            {
                sceneBoxes.RemoveAt(i);
                continue;
            }

            if (!box.CanInteract(interactor))
            {
                continue;
            }

            float distance = box.GetMeleeDistance(interactor);
            if (distance >= bestDistance)
            {
                continue;
            }

            bestDistance = distance;
            target = box;
        }

        return target != null;
    }

    [ContextMenu("测试破碎")]
    public void TestBreak()
    {
        Break(transform.position + transform.forward * -0.5f + Vector3.up * 0.5f);
    }

    private void Break(Vector3 hitPoint)
    {
        if (broken)
        {
            return;
        }

        broken = true;
        CacheFragments(hitPoint);
        Bounds breakBounds = ResolveWorldBounds();
        Material fragmentMaterial = ResolveFragmentMaterial();
        InteractionSystem.Unregister(this);
        if (cachedColliders != null)
        {
            foreach (Collider item in cachedColliders)
            {
                if (item != null)
                {
                    item.enabled = false;
                }
            }
        }

        if (breakEffect != null)
        {
            breakEffect.Play(true);
        }

        AudioManager audio = AudioManager.Instance;
        if (breakAudioEvent != null && audio != null)
        {
            audio.Play3D(breakAudioEvent, hitPoint);
        }
        else if (breakAudio != null)
        {
            breakAudio.Play();
        }

        if (debrisAudioEvent != null && audio != null)
        {
            audio.Play3D(debrisAudioEvent, hitPoint);
        }

        StopAllCoroutines();
        SpawnLoot(breakBounds.center);
        if (EnemyAIManager.HasInstance && EnemyAIManager.Instance.AwaitsVillageDiscovery)
        {
            EnemyAIManager.Instance.NotifyVillageStealthSound(breakBounds.center, EnemyAIManager.VillageStealthSoundKind.CrateBreak);
        }
        if (useProceduralDebris)
        {
            SetRenderersVisible(false);
            if (nativeBreakPieces != null)
            {
                SpawnNativeBreakPieces(hitPoint);
            }
            else
            {
                SpawnProceduralDebris(hitPoint, breakBounds, fragmentMaterial);
            }
            SpawnDust(hitPoint, breakBounds);
            return;
        }

        StartCoroutine(PlayBreakAnimation());
    }

    private void SpawnLoot(Vector3 center)
    {
        if (!spawnLootOnBreak)
        {
            return;
        }

        DropManager dropManager = DropManager.Instance;
        bool spawnedFixedLoot = SpawnFixedLoot(dropManager, center);
        if (!useDropTableLoot || dropManager == null)
        {
            return;
        }

        bool guaranteeItem = guaranteeDropTableLoot || gameObject.scene.path ==
            "Assets/RE4ChapterOneVillage/Lighting/VillageBattleLighting.unity";
        dropManager.OnContainerBreak(ResolveLootPosition(center), guaranteeItem && !spawnedFixedLoot, includeMoneyDrop);
    }

    private bool SpawnFixedLoot(DropManager dropManager, Vector3 center)
    {
        if (dropManager == null || fixedLoot == null || fixedLoot.Length == 0)
        {
            return false;
        }

        bool spawnedAny = false;
        int minCount = Mathf.Max(1, Mathf.Min(fixedLootCountRange.x, fixedLootCountRange.y));
        int maxCount = Mathf.Max(minCount, Mathf.Max(fixedLootCountRange.x, fixedLootCountRange.y));
        for (int i = 0; i < fixedLoot.Length; i++)
        {
            ItemData item = fixedLoot[i];
            if (item == null)
            {
                continue;
            }

            int count = Random.Range(minCount, maxCount + 1);
            dropManager.SpawnItemPickup(item, count, ResolveLootPosition(center));
            spawnedAny = true;
        }

        return spawnedAny;
    }

    private Vector3 ResolveLootPosition(Vector3 center)
    {
        Vector2 offset = Random.insideUnitCircle * Mathf.Max(0f, lootScatterRadius);
        return center + new Vector3(offset.x, 0f, offset.y);
    }

    private bool IsInteractorFacingBox(Transform interactor)
    {
        Vector3 toBox = ResolveMeleeHitPoint(interactor) - interactor.position;
        toBox.y = 0f;
        if (toBox.sqrMagnitude < 0.0001f)
        {
            return true;
        }

        Vector3 forward = interactor.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.0001f)
        {
            return true;
        }

        return Vector3.Angle(forward.normalized, toBox.normalized) <= meleeFacingAngle * 0.5f;
    }

    /// <summary>
    /// 近战路径遮挡校验：从角色腰部向木箱最近碰撞点发射射线，
    /// 若先命中墙体/门/建筑等非木箱实体碰撞体则判定不可交互。
    /// </summary>
    private bool IsMeleePathClear(Transform interactor)
    {
        CacheSceneReferencesIfNeeded();
        if (cachedColliders == null || cachedColliders.Length == 0)
        {
            return true;
        }

        Vector3 origin = ResolveMeleeOrigin(interactor);
        Vector3 closest = ResolveMeleeHitPoint(interactor);
        if (HasClearMeleeLine(interactor, origin, closest))
        {
            return true;
        }

        // 抬高视线检测桌面和货架上的箱体，仍由场景碰撞体判断遮挡。
        Bounds bounds = ResolveWorldBounds();
        Vector3 upperOrigin = interactor.position + Vector3.up * 1.45f;
        Vector3 upperContact = bounds.ClosestPoint(upperOrigin);
        return HasClearMeleeLine(interactor, upperOrigin, upperContact);
    }

    private bool HasClearMeleeLine(Transform interactor, Vector3 origin, Vector3 targetPoint)
    {
        // targetPoint（目标点）：保存 DestructibleWoodenBox.ResolveMeleeHitPoint(Transform) 的返回结果，供当前步骤使用。使用位置：DestructibleWoodenBox.IsMeleePathClear(Transform)。
        Vector3 direction = targetPoint - origin;
        float distance = direction.magnitude;
        if (distance < 0.05f)
        {
            return true;
        }

        Vector3 normalizedDir = direction / distance;
        int hitCount = Physics.RaycastNonAlloc(origin, normalizedDir, meleeLosHits, distance, ~0, QueryTriggerInteraction.Ignore);
        // 收集交互者自身碰撞体，射线需忽略它们
        interactorColliderBuffer.Clear();
        interactor.GetComponentsInChildren(false, interactorColliderBuffer);
        float nearestBlockingDistance = float.MaxValue;
        Collider nearestBlockingCollider = null;
        for (int i = 0; i < hitCount; i++)
        {
            ref RaycastHit hit = ref meleeLosHits[i];
            if (hit.collider == null || hit.distance >= nearestBlockingDistance)
            {
                continue;
            }

            // 跳过交互者自身碰撞体
            if (interactorColliderBuffer.Contains(hit.collider))
            {
                continue;
            }

            nearestBlockingDistance = hit.distance;
            nearestBlockingCollider = hit.collider;
        }

        if (nearestBlockingCollider == null)
        {
            return true;
        }

        // 最近有效碰撞体必须属于当前木箱
        return IsColliderInArray(nearestBlockingCollider, cachedColliders);
    }

    private static bool IsColliderInArray(Collider collider, Collider[] array)
    {
        if (array == null)
        {
            return false;
        }

        for (int i = 0; i < array.Length; i++)
        {
            if (array[i] == collider)
            {
                return true;
            }
        }

        return false;
    }

    private Vector3 ResolveMeleeHitPoint(Transform interactor)
    {
        CacheSceneReferencesIfNeeded();
        Vector3 fallback = transform.position + Vector3.up * 0.5f;
        if (interactor == null)
        {
            return fallback;
        }

        if (cachedColliders == null || cachedColliders.Length == 0)
        {
            return fallback;
        }

        Vector3 origin = ResolveMeleeOrigin(interactor);
        float bestDistance = float.MaxValue;
        Vector3 bestPoint = fallback;
        for (int i = 0; i < cachedColliders.Length; i++)
        {
            Collider item = cachedColliders[i];
            if (item == null || !item.enabled || item.isTrigger)
            {
                continue;
            }

            Vector3 point = item.ClosestPoint(origin);
            float distance = (point - origin).sqrMagnitude;
            if (distance >= bestDistance)
            {
                continue;
            }

            bestDistance = distance;
            bestPoint = point;
        }

        return bestPoint;
    }

    private Vector3 ResolveMeleeOrigin(Transform interactor)
    {
        Vector3 origin = interactor.position + Vector3.up * 0.8f;
        Bounds bounds = ResolveWorldBounds();
        if (bounds.min.y - interactor.position.y >= 0.44f)
        {
            // 桌面的近战从肘部高度检查净空，避免射线先命中桌沿。
            origin.y = Mathf.Clamp(bounds.center.y, origin.y, interactor.position.y + 1.38f);
        }

        return origin;
    }

    private void CacheSceneReferencesIfNeeded()
    {
        if (cachedColliders == null || cachedRenderers == null)
        {
            CacheSceneReferences();
        }
    }

    private void SpawnNativeBreakPieces(Vector3 hitPoint)
    {
        GameObject fragmentsRoot = Instantiate(nativeBreakPieces, transform);
        foreach (MeshFilter mesh in fragmentsRoot.GetComponentsInChildren<MeshFilter>())
        {
            if (mesh.sharedMesh == null || !mesh.TryGetComponent(out MeshRenderer renderer))
            {
                continue;
            }

            // 碎片使用原版拆分网格和物理散落。
            GameObject part = mesh.gameObject;
            Bounds localBounds = mesh.sharedMesh.bounds;
            BoxCollider shape = part.AddComponent<BoxCollider>();
            shape.center = localBounds.center;
            shape.size = Vector3.Max(localBounds.size, Vector3.one * 0.012f);
            ConfigureFragmentCollision(shape);
            Rigidbody body = part.AddComponent<Rigidbody>();
            body.mass = Mathf.Clamp(renderer.bounds.size.magnitude * 0.4f, 0.025f, 0.3f);
            Vector3 direction = Vector3.ProjectOnPlane(renderer.bounds.center - hitPoint, Vector3.up).normalized;
            body.AddForce(direction * Random.Range(0.35f, 1.1f) * fragmentImpulse
                + Vector3.up * Random.Range(0.25f, 0.8f) * fragmentUpwardImpulse, ForceMode.VelocityChange);
            body.AddTorque(Random.insideUnitSphere * fragmentTorque, ForceMode.VelocityChange);
        }

        Destroy(fragmentsRoot, fragmentLifetime);
    }

    private void SpawnProceduralDebris(Vector3 hitPoint, Bounds bounds, Material fragmentMaterial)
    {
        int plankCount = Mathf.Max(0, plankFragmentCount);
        int chipCount = Mathf.Max(0, chipFragmentCount);
        for (int i = 0; i < plankCount; i++)
        {
            Vector3 size = new Vector3(Random.Range(plankWidthRange.x, plankWidthRange.y), Random.Range(plankThicknessRange.x, plankThicknessRange.y), Random.Range(plankLengthRange.x, plankLengthRange.y));
            CreateFragment(bounds, hitPoint, size, fragmentMaterial, "木箱木板碎片");
        }

        for (int i = 0; i < chipCount; i++)
        {
            float chipSize = Random.Range(0.045f, 0.12f);
            Vector3 size = new Vector3(chipSize * Random.Range(0.6f, 1.4f), chipSize * Random.Range(0.35f, 0.8f), chipSize * Random.Range(0.7f, 1.8f));
            CreateFragment(bounds, hitPoint, size, fragmentMaterial, "木箱木屑");
        }
    }

    private void CreateFragment(Bounds bounds, Vector3 hitPoint, Vector3 size, Material fragmentMaterial, string objectName)
    {
        Vector3 spawnPosition = new Vector3(Random.Range(bounds.min.x, bounds.max.x), Random.Range(bounds.min.y, bounds.max.y), Random.Range(bounds.min.z, bounds.max.z));
        GameObject fragment = GameObject.CreatePrimitive(PrimitiveType.Cube);
        fragment.name = objectName;
        ConfigureFragmentCollision(fragment.GetComponent<BoxCollider>());
        fragment.transform.position = spawnPosition;
        fragment.transform.rotation = transform.rotation * Random.rotationUniform;
        fragment.transform.localScale = ClampFragmentSize(size, bounds.size);
        Renderer renderer = fragment.GetComponent<Renderer>();
        if (renderer != null && fragmentMaterial != null)
        {
            renderer.sharedMaterial = fragmentMaterial;
        }

        Rigidbody body = fragment.AddComponent<Rigidbody>();
        body.mass = Random.Range(0.05f, 0.16f);
        body.linearDamping = 0.25f;
        body.angularDamping = 0.05f;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        Vector3 direction = spawnPosition - hitPoint;
        if (direction.sqrMagnitude < 0.01f)
        {
            direction = Random.onUnitSphere;
        }

        direction.y = Mathf.Abs(direction.y) * 0.35f + Random.Range(0.15f, 0.45f);
        direction.Normalize();
        Vector3 impulse = direction * Random.Range(fragmentImpulse * 0.65f, fragmentImpulse * 1.35f);
        impulse += Vector3.up * Random.Range(fragmentUpwardImpulse * 0.45f, fragmentUpwardImpulse * 1.2f);
        body.AddForce(impulse, ForceMode.Impulse);
        body.AddTorque(Random.onUnitSphere * Random.Range(fragmentTorque * 0.45f, fragmentTorque * 1.2f), ForceMode.Impulse);
        StartCoroutine(ShrinkAndDestroy(fragment.transform, fragmentLifetime, fragmentShrinkDuration));
    }

    private static void ConfigureFragmentCollision(Collider fragment)
    {
        // 木屑可以撞地滚落，玩家连贯移动与敌人寻路不会被弹起的碎片卡住。
        fragment.gameObject.layer = LayerMask.NameToLayer("Ignore Raycast");
        fragment.excludeLayers |= LayerMask.GetMask("player", "Enemy", "EnemyHitbox");
        LeonController leon = LeonController.Instance;
        if (leon == null)
        {
            leon = Object.FindFirstObjectByType<LeonController>();
        }
        if (leon != null)
        {
            Collider[] playerColliders = leon.GetComponentsInChildren<Collider>(true);
            for (int index = 0; index < playerColliders.Length; index++)
            {
                Collider playerCollider = playerColliders[index];
                if (playerCollider != null && playerCollider != fragment)
                {
                    Physics.IgnoreCollision(fragment, playerCollider, true);
                }
            }
        }
    }

    private Vector3 ClampFragmentSize(Vector3 size, Vector3 boundsSize)
    {
        float maxExtent = Mathf.Max(0.08f, Mathf.Max(boundsSize.x, Mathf.Max(boundsSize.y, boundsSize.z)) * 0.75f);
        return new Vector3(Mathf.Clamp(size.x, 0.02f, maxExtent), Mathf.Clamp(size.y, 0.015f, maxExtent), Mathf.Clamp(size.z, 0.03f, maxExtent));
    }

    private IEnumerator ShrinkAndDestroy(Transform target, float lifetime, float shrinkDuration)
    {
        yield return new WaitForSeconds(Mathf.Max(0f, lifetime));
        if (target == null)
        {
            yield break;
        }

        Vector3 startScale = target.localScale;
        float duration = Mathf.Max(0.05f, shrinkDuration);
        float elapsed = 0f;
        while (elapsed < duration)
        {
            if (target == null)
            {
                yield break;
            }

            elapsed += Time.deltaTime;
            float alpha = Mathf.Clamp01(elapsed / duration);
            target.localScale = Vector3.Lerp(startScale, Vector3.zero, Mathf.SmoothStep(0f, 1f, alpha));
            yield return null;
        }

        if (target != null)
        {
            Destroy(target.gameObject);
        }
    }

    private void SpawnDust(Vector3 hitPoint, Bounds bounds)
    {
        if (!spawnDustEffect || dustParticleCount <= 0)
        {
            return;
        }

        if (ChapterOneEffects.TryPlay(ChapterOneEffect.CrateBreak, bounds.ClosestPoint(hitPoint), Vector3.up))
        {
            return;
        }

        GameObject dustObject = new GameObject("木箱破碎尘屑");
        dustObject.transform.position = Vector3.Lerp(hitPoint, bounds.center, 0.35f);
        ParticleSystem particles = dustObject.AddComponent<ParticleSystem>();
        particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = particles.main;
        main.playOnAwake = false;
        main.duration = 0.45f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.75f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.55f, 1.85f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.035f, 0.12f);
        main.startColor = dustColor;
        main.gravityModifier = 0.2f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)Mathf.Clamp(dustParticleCount, 1, short.MaxValue)) });
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = Mathf.Max(0.15f, Mathf.Max(bounds.extents.x, bounds.extents.z) * 0.6f);
        ParticleSystemRenderer particleRenderer = dustObject.GetComponent<ParticleSystemRenderer>();
        if (particleRenderer != null)
        {
            particleRenderer.renderMode = ParticleSystemRenderMode.Billboard;
            Material dustMaterial = ResolveDustMaterial();
            if (dustMaterial != null)
            {
                particleRenderer.sharedMaterial = dustMaterial;
            }
        }

        particles.Play(true);
        Destroy(dustObject, 1.5f);
    }

    private Bounds ResolveWorldBounds()
    {
        bool hasBounds = false;
        Bounds bounds = new Bounds(transform.position + Vector3.up * 0.5f, Vector3.one);
        if (cachedRenderers != null)
        {
            foreach (Renderer item in cachedRenderers)
            {
                if (item == null)
                {
                    continue;
                }

                if (!hasBounds)
                {
                    bounds = item.bounds;
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(item.bounds);
                }
            }
        }

        if (cachedColliders != null)
        {
            foreach (Collider item in cachedColliders)
            {
                if (item == null)
                {
                    continue;
                }

                if (!hasBounds)
                {
                    bounds = item.bounds;
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(item.bounds);
                }
            }
        }

        Vector3 size = bounds.size;
        if (size.sqrMagnitude < 0.01f)
        {
            bounds.size = Vector3.one;
        }

        return bounds;
    }

    private Material ResolveFragmentMaterial()
    {
        if (fragmentMaterialOverride != null && IsUsableMaterial(fragmentMaterialOverride) && !forceRuntimeFragmentMaterial)
        {
            return fragmentMaterialOverride;
        }

        Material sourceMaterial = ResolveSourceMaterial();
        if (forceRuntimeFragmentMaterial || !IsUsableMaterial(sourceMaterial))
        {
            return BuildRuntimeFragmentMaterial(sourceMaterial);
        }

        return sourceMaterial;
    }

    private Material ResolveSourceMaterial()
    {
        if (cachedRenderers == null)
        {
            return null;
        }

        foreach (Renderer item in cachedRenderers)
        {
            if (item != null && item.sharedMaterial != null)
            {
                return item.sharedMaterial;
            }
        }

        return null;
    }

    private Material BuildRuntimeFragmentMaterial(Material sourceMaterial)
    {
        if (runtimeFragmentMaterial != null)
        {
            return runtimeFragmentMaterial;
        }

        Shader shader = ResolveShader("Standard", "Legacy Shaders/Diffuse", "Universal Render Pipeline/Lit", "Unlit/Texture");
        if (shader == null)
        {
            if (IsUsableMaterial(sourceMaterial))
            {
                return sourceMaterial;
            }
            else
            {
                return null;
            }
        }

        runtimeFragmentMaterial = new Material(shader);
        runtimeFragmentMaterial.name = "木箱碎片运行时材质";
        runtimeFragmentMaterial.hideFlags = HideFlags.DontSave;
        Texture texture = ResolveMainTexture(sourceMaterial);
        ApplyMaterialTexture(runtimeFragmentMaterial, texture);
        ApplyMaterialColor(runtimeFragmentMaterial, fragmentTint);
        if (runtimeFragmentMaterial.HasProperty("_Glossiness"))
        {
            runtimeFragmentMaterial.SetFloat("_Glossiness", 0f);
        }

        if (runtimeFragmentMaterial.HasProperty("_Metallic"))
        {
            runtimeFragmentMaterial.SetFloat("_Metallic", 0f);
        }

        return runtimeFragmentMaterial;
    }

    private Material ResolveDustMaterial()
    {
        if (runtimeDustMaterial != null)
        {
            return runtimeDustMaterial;
        }

        Shader shader = ResolveShader("Particles/Standard Unlit", "Legacy Shaders/Particles/Alpha Blended", "Mobile/Particles/Alpha Blended", "Sprites/Default", "Unlit/Transparent");
        if (shader == null)
        {
            return null;
        }

        runtimeDustMaterial = new Material(shader);
        runtimeDustMaterial.name = "木箱尘屑运行时材质";
        runtimeDustMaterial.hideFlags = HideFlags.DontSave;
        ApplyMaterialColor(runtimeDustMaterial, dustColor);
        if (runtimeDustMaterial.HasProperty("_Mode"))
        {
            runtimeDustMaterial.SetFloat("_Mode", 2f);
        }

        if (runtimeDustMaterial.HasProperty("_SrcBlend"))
        {
            runtimeDustMaterial.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        }

        if (runtimeDustMaterial.HasProperty("_DstBlend"))
        {
            runtimeDustMaterial.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        }

        if (runtimeDustMaterial.HasProperty("_ZWrite"))
        {
            runtimeDustMaterial.SetFloat("_ZWrite", 0f);
        }

        return runtimeDustMaterial;
    }

    private Shader ResolveShader(params string[] shaderNames)
    {
        for (int i = 0; i < shaderNames.Length; i++)
        {
            Shader shader = Shader.Find(shaderNames[i]);
            if (shader != null && !IsErrorShader(shader))
            {
                return shader;
            }
        }

        return null;
    }

    private bool IsUsableMaterial(Material material)
    {
        return material != null && material.shader != null && !IsErrorShader(material.shader);
    }

    private bool IsErrorShader(Shader shader)
    {
        return shader == null || shader.name.Contains("InternalErrorShader");
    }

    private Texture ResolveMainTexture(Material sourceMaterial)
    {
        if (sourceMaterial == null)
        {
            return null;
        }

        if (sourceMaterial.HasProperty("_MainTex"))
        {
            return sourceMaterial.GetTexture("_MainTex");
        }

        if (sourceMaterial.HasProperty("_BaseMap"))
        {
            return sourceMaterial.GetTexture("_BaseMap");
        }

        return null;
    }

    private void ApplyMaterialTexture(Material material, Texture texture)
    {
        if (material == null || texture == null)
        {
            return;
        }

        if (material.HasProperty("_MainTex"))
        {
            material.SetTexture("_MainTex", texture);
        }

        if (material.HasProperty("_BaseMap"))
        {
            material.SetTexture("_BaseMap", texture);
        }
    }

    private void ApplyMaterialColor(Material material, Color color)
    {
        if (material == null)
        {
            return;
        }

        if (material.HasProperty("_Color"))
        {
            material.SetColor("_Color", color);
        }

        if (material.HasProperty("_BaseColor"))
        {
            material.SetColor("_BaseColor", color);
        }

        if (material.HasProperty("_TintColor"))
        {
            material.SetColor("_TintColor", color);
        }
    }

    private void SetRenderersVisible(bool visible)
    {
        if (cachedRenderers == null)
        {
            return;
        }

        foreach (Renderer item in cachedRenderers)
        {
            if (item != null)
            {
                item.enabled = visible;
            }
        }
    }

    private void CacheFragments(Vector3 hitPoint)
    {
        Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
        fragments = new FragmentState[renderers.Length];
        for (int i = 0; i < renderers.Length; i++)
        {
            Transform part = renderers[i].transform;
            Vector3 worldDirection = part.position - hitPoint;
            if (worldDirection.sqrMagnitude < 0.01f)
            {
                worldDirection = part.position - transform.position;
            }

            if (worldDirection.sqrMagnitude < 0.01f)
            {
                worldDirection = Random.insideUnitSphere;
            }

            worldDirection.y = Mathf.Abs(worldDirection.y) + upwardScatter;
            worldDirection.Normalize();
            Vector3 localOffset = transform.InverseTransformDirection(worldDirection) * scatterDistance * Random.Range(0.75f, 1.25f);
            Vector3 spinAxis = Random.onUnitSphere;
            if (spinAxis.sqrMagnitude < 0.01f)
            {
                spinAxis = Vector3.up;
            }

            fragments[i] = new FragmentState
            {
                transform = part,
                startPosition = part.localPosition,
                startRotation = part.localRotation,
                startScale = part.localScale,
                targetPosition = part.localPosition + localOffset,
                targetRotation = part.localRotation * Quaternion.AngleAxis(spinDegrees * Random.Range(0.7f, 1.3f), spinAxis),
                targetScale = part.localScale * Mathf.Clamp(finalScale, 0f, 1f)
            };
        }
    }

    private IEnumerator PlayBreakAnimation()
    {
        float duration = Mathf.Max(0.05f, breakDuration);
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float alpha = Mathf.Clamp01(elapsed / duration);
            float eased = Mathf.SmoothStep(0f, 1f, alpha);
            for (int i = 0; i < fragments.Length; i++)
            {
                FragmentState fragment = fragments[i];
                if (fragment.transform == null)
                {
                    continue;
                }

                fragment.transform.localPosition = Vector3.Lerp(fragment.startPosition, fragment.targetPosition, eased);
                fragment.transform.localRotation = Quaternion.Slerp(fragment.startRotation, fragment.targetRotation, eased);
                fragment.transform.localScale = Vector3.Lerp(fragment.startScale, fragment.targetScale, eased);
            }

            yield return null;
        }

        if (!hideAfterBreak || cachedRenderers == null)
        {
            yield break;
        }

        foreach (Renderer item in cachedRenderers)
        {
            if (item != null)
            {
                item.enabled = false;
            }
        }
    }
}
