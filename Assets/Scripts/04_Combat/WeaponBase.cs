using UnityEngine;

/// <summary>
/// 抽象武器开火动画触发接口，由武器模型的视觉组件实现（如 SimpleShoot）。
/// WeaponBase 在确认开火成功后通过此接口通知视觉层播放 Fire 动画。
/// </summary>
public interface IWeaponFireAnimation
{
    void TriggerFireAnimation();
}

/// <summary>
/// 武器视觉动画可选提供开火节奏，用于泵动散弹枪这类需要等待枪械动画结束的武器。
/// </summary>
public interface IWeaponFireCadenceProvider
{
    float FireInterval { get; }
}

/// <summary>
/// 枪械武器基类：处理射线/散弹命中检测，弹匣、装填与冷却经 WeaponRuntimeModule 提交，
/// 命中经 EnemyHitbox 与 DamageResolutionModule 结算并驱动开火与受击表现。
/// </summary>
public partial class WeaponBase : MonoBehaviour, ICrosshairDataProvider
{
    public WeaponData data;
    [Header("视觉模型引用（Inspector 绑定）")]
    [SerializeField]
    private GameObject visualModel;
    [SerializeField]
    private WeaponAudio weaponAudio;
    [SerializeField]
    private MonoBehaviour visualFire;
    [Header("枪口")]
    public Transform muzzlePoint;
    [Header("命中检测")]
    public LayerMask shotMask;
    private int mercenaryMagazineSize;
    private int originalMagazineAmmo;

    public int MagazineCapacity
    {
        get
        {
            if (mercenaryMagazineSize > 0)
            {
                return mercenaryMagazineSize;
            }
            if (data == null)
            {
                return 0;
            }
            return data.magazineSize;
        }
    }

    internal void ApplyMercenaryMagazine(int capacity)
    {
        if (capacity <= 0 || data == null)
        {
            return;
        }
        if (mercenaryMagazineSize == 0)
        {
            originalMagazineAmmo = currentAmmo;
        }
        CancelReload();
        mercenaryMagazineSize = capacity;
        runtimeModule.InitializeWeapon(GetInstanceID(), capacity);
    }

    internal void RestoreStoryMagazine()
    {
        if (mercenaryMagazineSize <= 0)
        {
            return;
        }
        CancelReload();
        mercenaryMagazineSize = 0;
        runtimeModule.InitializeWeapon(GetInstanceID(), originalMagazineAmmo);
    }

    public int currentAmmo => runtimeModule.Query(GetInstanceID()).magazine;
    public bool isReloading => runtimeModule.Query(GetInstanceID()).isReload;

    private WeaponRuntimeModule runtimeModule = new WeaponRuntimeModule();
    private int compatibleReloadTransaction;
    private int pendingCompleteCompatibleTransaction = -1;
    private long shootId;
    private long weaponLeaseVersion;
    private int hitSequence;
    // 暴击判定使用独立随机源，避免改变既有弹道散布和敌人复起的随机序列。
    private static readonly System.Random pistolCriticalRandom = new System.Random();
    private readonly System.Collections.Generic.List<(VillagerController target, Vector3 position, Vector3 direction, HitboxType part, int index)> pelletBlood
        = new System.Collections.Generic.List<(VillagerController, Vector3, Vector3, HitboxType, int)>(6);
    private Vector3 pelletDirection;
    private Vector3 activeShotDirection;
    private Vector3 activeShotSourcePosition;
    private readonly System.Collections.Generic.Dictionary<VillagerController, ShotgunTerminalHit> terminalHits
        = new System.Collections.Generic.Dictionary<VillagerController, ShotgunTerminalHit>();
    private readonly System.Collections.Generic.Dictionary<VillagerController, (Vector3 position, bool head)> pelletImpacts
        = new System.Collections.Generic.Dictionary<VillagerController, (Vector3 position, bool head)>();
    protected LeonController controller;
    protected float currentSpread;
    /// <summary>缓存 Inspector 绑定的 WeaponAudio</summary>
    public WeaponAudio WeaponAudioRef => weaponAudio;
    /// <summary>Inspector 绑定的视觉模型</summary>
    public GameObject VisualModel => visualModel;

    [SerializeField, Tooltip("与人物换弹动作同步的枪械机构片段，只控制弹匣和枪机外观。")]
    private AnimationClip reloadMechanism;
    private bool samplingReloadMechanism;

    internal void SampleReloadMechanism(float progress)
    {
        if (reloadMechanism == null || visualModel == null)
        {
            return;
        }
        reloadMechanism.SampleAnimation(visualModel, Mathf.Clamp01(progress) * reloadMechanism.length);
        samplingReloadMechanism = true;
    }

    internal void RestoreReloadMechanism()
    {
        if (!samplingReloadMechanism)
        {
            return;
        }
        SampleReloadMechanism(1f);
        samplingReloadMechanism = false;
    }

    private Transform springfieldTriggerContact;
    private Transform ironSightEye;
    private Transform ironSightFront;
    private Transform scopeView;
    private GameObject[] springfieldScopeMeshes;
    private Renderer[] springfieldHeldRenderers;
    private bool springfieldScopedView;
    private Renderer scopeHousing;
    internal bool HasScopeHousing => scopeHousing != null;

    internal Transform SpringfieldTriggerContact => springfieldTriggerContact;

    internal void SetSpringfieldScopeMounted(bool mounted)
    {
        if (springfieldScopeMeshes == null)
        {
            return;
        }

        foreach (GameObject mesh in springfieldScopeMeshes)
        {
            if (mesh != null && mesh.activeSelf != mounted)
            {
                mesh.SetActive(mounted);
            }
        }
    }

    internal void SetSpringfieldScopedView(bool scoped)
    {
        if (springfieldHeldRenderers == null || springfieldScopedView == scoped)
        {
            return;
        }

        springfieldScopedView = scoped;
        foreach (Renderer renderer in springfieldHeldRenderers)
        {
            if (renderer != null)
            {
                renderer.forceRenderingOff = scoped && renderer != scopeHousing;
            }
        }
    }

    internal bool TryGetAdsPose(WeaponAimStyle style, out Pose pose, out Vector3 sightTarget)
    {
        pose = default;
        sightTarget = default;
        if (style == WeaponAimStyle.ScopeAds && scopeView != null)
        {
            pose = new Pose(scopeView.position, Quaternion.LookRotation(scopeView.forward, Vector3.up));
            sightTarget = scopeView.position + scopeView.forward * 25f;
            return true;
        }

        if (style == WeaponAimStyle.IronSightAds && ironSightEye != null && ironSightFront != null)
        {
            Vector3 direction = ironSightFront.position - ironSightEye.position;
            if (direction.sqrMagnitude > 0.0001f)
            {
                pose = new Pose(ironSightEye.position, Quaternion.LookRotation(direction, Vector3.up));
                sightTarget = ironSightFront.position;
                return true;
            }
        }

        return false;
    }

    /// <summary>缓存 Inspector 绑定的开火动画控制器</summary>
    private IWeaponFireAnimation _visualFire;
    private IWeaponFireCadenceProvider visualFireCadence;
    private WeaponAnimatorFireBridge visualFireBridge;
    private Animator visualFireFallbackAnimator;
    private float appliedFireAnimSpeed = 1f;
    /// <summary>旧武器查询接口的局部命中通知，保留原基础伤害语义。新的受击表现订阅已结算命中。</summary>
    public event System.Action<HitInfo> OnHit;
    /// <summary>成功开火事件 — 用于驱动本地准心开火扩张等即时反馈</summary>
    public event System.Action OnFired;
    private static int defaultShotLayerMask = -1;
    private bool missingMuzzleWarned;
    private static int GetDefaultShotMask()
    {
        if (defaultShotLayerMask < 0)
        {
            defaultShotLayerMask = 1 << 0;
            AddLayerToMask("Enemy");
            AddLayerToMask("EnemyHitbox");
        }

        return defaultShotLayerMask;
    }

    private static void AddLayerToMask(string layerName)
    {
        int layer = LayerMask.NameToLayer(layerName);
        if (layer >= 0)
        {
            defaultShotLayerMask |= 1 << layer;
        }
    }

    public virtual void Initialize(LeonController ctrl)
    {
        controller = ctrl;
        if (weaponLeaseVersion <= 0)
        {
            weaponLeaseVersion = 1;
        }

        if (data == null)
        {
            data = Resources.Load<WeaponData>("Weapon");
        }

        if (ctrl != null)
        {
            var holder = ctrl.GetComponent<LeonWeaponHandler>();
            if (holder != null)
            {
                runtimeModule = holder.RuntimeModule;
            }
        }

        global::WeaponRuntimeModule callReceiver3 = runtimeModule;
        int argumentValue2 = GetInstanceID();
        callReceiver3.InitializeWeapon(argumentValue2, MagazineCapacity);
        if (visualFire != null)
        {
            _visualFire = visualFire as IWeaponFireAnimation;
            visualFireCadence = visualFire as IWeaponFireCadenceProvider;
            visualFireBridge = visualFire as WeaponAnimatorFireBridge;
            if (visualFireBridge == null)
            {
                visualFireFallbackAnimator = visualFire.GetComponentInChildren<Animator>(true);
            }
        }

        if (_visualFire == null && visualFire != null)
        {
            Debug.LogWarning($"[{name}] visualFire 未实现 IWeaponFireAnimation", this);
        }

        if (weaponAudio == null)
        {
            Debug.LogWarning($"[{name}] weaponAudio 未绑定", this);
        }

        if (data != null
            && (data.weaponType == WeaponType.SpringfieldM1903 || data.weaponType == WeaponType.Rifle || data.weaponType == WeaponType.Stingray)
            && visualModel != null)
        {
            Transform modelRoot = visualModel.transform;
            springfieldTriggerContact = modelRoot.Find("TriggerContact");
            ironSightEye = modelRoot.Find("IronSightEye");
            ironSightFront = modelRoot.Find("IronSightFront");
            scopeView = modelRoot.Find("ScopeView");

            if (data.weaponType == WeaponType.Rifle)
            {
                if (ironSightEye == null)
                {
                    GameObject eyeGo = new GameObject("IronSightEye");
                    eyeGo.transform.SetParent(modelRoot, false);
                    eyeGo.transform.localPosition = new Vector3(0f, 0.168f, -0.06f);
                    ironSightEye = eyeGo.transform;
                }

                if (ironSightFront == null)
                {
                    GameObject frontGo = new GameObject("IronSightFront");
                    frontGo.transform.SetParent(modelRoot, false);
                    frontGo.transform.localPosition = new Vector3(0f, 0.168f, 0.45f);
                    ironSightFront = frontGo.transform;
                }

                if (scopeView == null)
                {
                    GameObject scopeViewGo = new GameObject("ScopeView");
                    scopeViewGo.transform.SetParent(modelRoot, false);
                    scopeViewGo.transform.localPosition = new Vector3(0f, 0.175f, 0.10f);
                    scopeViewGo.transform.localRotation = Quaternion.identity;
                    scopeView = scopeViewGo.transform;
                }
            }

            var scopeMeshes = new System.Collections.Generic.List<GameObject>();
            springfieldHeldRenderers = visualModel.GetComponentsInChildren<Renderer>(true);
            Transform[] allNodes = visualModel.GetComponentsInChildren<Transform>(true);
            for (int n = 0; n < allNodes.Length; n++)
            {
                Transform node = allNodes[n];
                if (node == null)
                {
                    continue;
                }

                string nodeName = node.name;
                if (nodeName == "OpticScopeMount"
                    || nodeName.StartsWith("Group_12_", System.StringComparison.Ordinal)
                    || nodeName.StartsWith("Group_15_", System.StringComparison.Ordinal))
                {
                    scopeMeshes.Add(node.gameObject);
                    if (data.weaponType == WeaponType.Stingray && node.name == "OpticScopeMount"
                        && node.TryGetComponent(out SkinnedMeshRenderer part) && part.sharedMesh != null
                        && part.sharedMesh.name.StartsWith("Group_12_Sub_0", System.StringComparison.Ordinal))
                    {
                        scopeHousing = part;
                    }
                }
                else if (nodeName.StartsWith("Group_13_", System.StringComparison.Ordinal)
                    || nodeName.StartsWith("Group_14_", System.StringComparison.Ordinal))
                {
                    node.gameObject.SetActive(false);
                }
            }

            springfieldScopeMeshes = scopeMeshes.ToArray();
            if (data.weaponType == WeaponType.SpringfieldM1903 && weaponAudio != null)
            {
                weaponAudio.BindSpatialOrigins(muzzlePoint, springfieldTriggerContact);
            }
        }
    }

    public virtual bool CanFire()
    {
        if (data == null)
        {
            return false;
        }

        return runtimeModule.CheckFire(GetInstanceID(), data.weaponType == WeaponType.Knife, Time.time, GetFireInterval()) == GameArchitecture.RejectionReason.None;
    }

    public float GetFireInterval()
    {
        float interval;
        if (data != null)
        {
            interval = data.fireRate;
        }
        else
        {
            interval = 0f;
        }

        if (visualFireCadence != null)
        {
            interval = Mathf.Max(interval, visualFireCadence.FireInterval);
        }

        float fireRateScale = DamageResolutionModule.ActiveFireRateMultiplier;
        if (fireRateScale > 0.01f)
        {
            interval = interval / fireRateScale;
        }

        return Mathf.Max(0f, interval);
    }

    public virtual bool Fire(Vector3 origin, Vector3 direction)
    {
        return FireInternal(origin, direction);
    }

    public virtual bool FireAt(Vector3 aimPoint)
    {
        if (data != null && data.weaponType == WeaponType.Knife)
        {
            Vector3 meleeOrigin;
            if (controller != null)
            {
                meleeOrigin = controller.transform.position + Vector3.up;
            }
            else
            {
                meleeOrigin = transform.position;
            }

            Vector3 meleeDirection;
            if (controller != null)
            {
                meleeDirection = controller.transform.forward;
            }
            else
            {
                meleeDirection = transform.forward;
            }

            return FireInternal(meleeOrigin, meleeDirection);
        }

        Transform originTransform;
        if (muzzlePoint != null)
        {
            originTransform = muzzlePoint;
        }
        else
        {
            originTransform = transform;
        }

        if (muzzlePoint == null && !missingMuzzleWarned)
        {
            Debug.LogWarning($"[{name}] 未绑定 MuzzlePoint，暂时使用武器根节点。", this);
            missingMuzzleWarned = true;
        }

        // direction（方向）：使用位置：作为 WeaponBase.FireInternal(Vector3, Vector3) 的参数、WeaponBase.FireAt(Vector3)。
        Vector3 origin = ResolveMuzzleTraceOrigin(originTransform.position);
        Vector3 direction = aimPoint - origin;
        if (direction.sqrMagnitude < 0.0001f)
        {
            direction = originTransform.forward;
        }

        return FireInternal(origin, direction.normalized);
    }

    private Vector3 ResolveMuzzleTraceOrigin(Vector3 muzzle)
    {
        if (controller == null)
        {
            return muzzle;
        }

        // 枪口穿入近身敌人或墙体时，从枪管进入表面之前发射射线。
        Vector3 anchor = controller.transform.position;
        anchor.y = muzzle.y;
        Vector3 barrel = muzzle - anchor;
        float length = barrel.magnitude;
        if (length <= 0.001f)
        {
            return muzzle;
        }

        int mask = shotMask.value;
        if (mask == 0)
        {
            mask = GetDefaultShotMask();
        }

        Vector3 direction = barrel / length;
        if (TryResolveRayHit(anchor, direction, length, mask, out RaycastHit obstruction))
        {
            return anchor + direction * Mathf.Max(0f, obstruction.distance - 0.02f);
        }

        return muzzle;
    }

    bool FireInternal(Vector3 origin, Vector3 direction)
    {
        if (!CanFire())
        {
            return false;
        }

        if (runtimeModule.TryFire(GetInstanceID(), data.weaponType == WeaponType.Knife, Time.time, GetFireInterval()) != GameArchitecture.RejectionReason.None)
        {
            return false;
        }

        shootId++;
        hitSequence = 0;
        if (direction.sqrMagnitude > 0.0001f)
        {
            activeShotDirection = direction.normalized;
        }
        else
        {
            activeShotDirection = transform.forward;
        }
        if (controller != null)
        {
            activeShotSourcePosition = controller.transform.position;
        }
        else
        {
            activeShotSourcePosition = origin;
        }
        if (data.fireSound != null)
        {
            global::AudioManager receiverValue8 = AudioManager.Instance;
            if (!global::System.Object.ReferenceEquals(receiverValue8, null))
            {
                receiverValue8.PlaySFX3D(data.fireSound, transform.position);
            }
        }
        else
        {
            global::WeaponAudio receiverValue9 = weaponAudio;
            if (!global::System.Object.ReferenceEquals(receiverValue9, null))
            {
                receiverValue9.PlayFire();
            }
        }

        SyncFireAnimationSpeed(DamageResolutionModule.ActiveFireRateMultiplier);
        global::IWeaponFireAnimation receiverValue10 = _visualFire;
        if (!global::System.Object.ReferenceEquals(receiverValue10, null))
        {
            receiverValue10.TriggerFireAnimation();
        }

        global::System.Action receiverValue11 = OnFired;
        if (!global::System.Object.ReferenceEquals(receiverValue11, null))
        {
            receiverValue11.Invoke();
        }

        if (data.weaponType != WeaponType.Knife)
        {
            PlayChapterOneShotEffects();
            CombatEventDispatcher.PublishWeaponFired(origin, data.gunshotHearingRadius);
        }

        int mask;
        if (shotMask.value != 0)
        {
            mask = shotMask.value;
        }
        else
        {
            mask = GetDefaultShotMask();
        }

        global::LeonController receiverValue13 = controller;
        if (!global::System.Object.ReferenceEquals(receiverValue13, null))
        {
            global::RE4CameraController receiverValue14 = receiverValue13.CameraController;
            if (!global::System.Object.ReferenceEquals(receiverValue14, null))
            {
                receiverValue14.AddWeaponRecoil(data.recoilAmount);
            }
        }

        if (data.weaponType == WeaponType.Knife)
        {
            bool hitResolved = TryResolveSphereHit(origin, 0.5f, direction, 2f, mask, out RaycastHit /* 命中。 */ hit);
            if (hitResolved)
            {
                ProcessHit(hit, data.baseDamage);
            }

            return hitResolved;
        }

        currentSpread = Mathf.Min(data.maxSpread, currentSpread + data.baseSpread);
        if (data.fireMode == FireMode.Pellet)
        {
            pelletImpacts.Clear();
            pelletBlood.Clear();
            terminalHits.Clear();
            Vector3 forward = direction.normalized;
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            if (right.sqrMagnitude < .0001f)
            {
                right = Vector3.right;
            }
            right.Normalize();
            Vector3 up = Vector3.Cross(forward, right);
            float rotation = Random.value * 2f * Mathf.PI;
            var reactionShots = new System.Collections.Generic.Dictionary<VillagerController, FirearmBodyTechniqueShot>();
            for (int i = 0; i < data.pelletCount; i++)
            {
                // a1（起点1）：使用位置：作为 Quaternion.Euler(float, float, float) 的参数。
                float sector = rotation + (i - 1) * (2f * Mathf.PI / Mathf.Max(1, data.pelletCount - 1));
                float radial = Random.Range(.62f, 1f);
                if (i == 0)
                {
                    radial = Random.Range(0f, .16f);
                }
                float spread = Mathf.Tan(data.pelletSpreadAngle * Mathf.Deg2Rad) * radial;
                Vector3 offset = right * Mathf.Cos(sector) + up * Mathf.Sin(sector);
                pelletDirection = (forward + offset * spread).normalized;
                if (TryResolveRayHit(origin, pelletDirection, data.range, mask, out RaycastHit hit))
                {
                    ProcessHit(hit, data.baseDamage / data.pelletCount, reactionShots);
                }
            }

            foreach (var entry in reactionShots)
            {
                if (entry.Key != null && entry.Key.combatModule != null)
                {
                    entry.Key.combatModule.CompleteBodyTechniqueShot(entry.Value);
                }
            }

            if (weaponAudio != null)
            {
                foreach (var entry in pelletImpacts)
                {
                    var impact = entry.Value;
                    bool mutated = entry.Key != null && entry.Key.IsPhaseFourPlagaActive;
                    weaponAudio.PlayBulletImpact(impact.head, impact.position, mutated);
                }
            }

            foreach (var terminal in terminalHits)
            {
                VillagerDismemberment.Present(terminal.Key, terminal.Value, origin);
            }
            terminalHits.Clear();
            PresentPelletBlood();
            pelletImpacts.Clear();
            pelletBlood.Clear();
            return true;
        }

        Vector3 spreadDir = ApplySpread(direction);
        if (TryResolveRayHit(origin, spreadDir, data.range, mask, out RaycastHit /* 命中2。 */ hit2))
        {
            ProcessHit(hit2, data.baseDamage);
        }

        return true;
    }

    private readonly HitQueryBuffer hitQueries = new HitQueryBuffer();
    private static readonly System.Collections.Generic.IComparer<RaycastHit> hitDistanceComparer = System.Collections.Generic.Comparer<RaycastHit>.Create(( /* 中文含义：第一个射线命中结果。 */first, /* 中文含义：第二个射线命中结果。 */ second) => first.distance.CompareTo(second.distance));
    private bool TryResolveRayHit(Vector3 origin, Vector3 direction, float distance, int mask, out RaycastHit resolvedHit)
    {
        RaycastHit[] hits = hitQueries.Raycast(origin, direction, distance, mask, QueryTriggerInteraction.Collide, out int /* 命中数量。 */ hitCount);
        return TrySelectCombatHit(hits, hitCount, out resolvedHit);
    }

    private bool TryResolveSphereHit(Vector3 origin, float radius, Vector3 direction, float distance, int mask, out RaycastHit resolvedHit)
    {
        RaycastHit[] hits = hitQueries.SphereCast(origin, radius, direction, distance, mask, QueryTriggerInteraction.Collide, out int /* 命中数量。 */ hitCount);
        return TrySelectCombatHit(hits, hitCount, out resolvedHit);
    }

    internal static bool TrySelectCombatHit(RaycastHit[] hits, int hitCount, out RaycastHit resolvedHit)
    {
        resolvedHit = default;
        if (hits == null || hitCount == 0)
        {
            return false;
        }

        System.Array.Sort(hits, 0, hitCount, hitDistanceComparer);
        for (int i = 0; i < hitCount; i++)
        {
            Collider candidate = hits[i].collider;
            if (candidate == null || candidate.GetComponentInParent<LeonController>() != null)
            {
                continue;
            }

            EnemyHitbox hitbox = candidate.GetComponent<EnemyHitbox>();
            if (hitbox != null)
            {
                if (hitbox.Owner == null || hitbox.Owner.IsDead)
                {
                    continue;
                }

                resolvedHit = hits[i];
                return true;
            }

            GameArchitecture.IParryableProjectile projectile = candidate.GetComponentInParent<GameArchitecture.IParryableProjectile>();
            if (projectile != null && projectile.CanBeShotDown)
            {
                resolvedHit = hits[i];
                return true;
            }

            GameArchitecture.IMercenaryShootableOrb shootableOrb = candidate.GetComponentInParent<GameArchitecture.IMercenaryShootableOrb>();
            if (shootableOrb != null)
            {
                resolvedHit = hits[i];
                return true;
            }

            if (candidate.isTrigger)
            {
                continue;
            }

            // 角色移动用的包围体会超出身体，只有没有部位碰撞体的旧对象才需要兜底。
            VillagerController enemy = candidate.GetComponentInParent<VillagerController>();
            if (enemy != null && (enemy.IsDead || enemy.GetComponentInChildren<EnemyHitbox>() != null))
            {
                continue;
            }

            resolvedHit = hits[i];
            return true;
        }

        return false;
    }

    /// <summary>
    /// 处理命中：优先走 Bone Hitbox，回退到 IDamageable。
    /// </summary>
    void ProcessHit(RaycastHit hit, float baseDamage,
        System.Collections.Generic.Dictionary<VillagerController, FirearmBodyTechniqueShot> reactionShots = null)
    {
        // 优先检查 EnemyHitbox（Bone Hitbox 系统）
        var hitbox = hit.collider.GetComponent<EnemyHitbox>();
        if (hitbox != null)
        {
            CommitEnemyDamage(hitbox.Owner, hitbox.hitboxType, baseDamage, hit.point, hit.normal, reactionShots, hasBodyPartHitbox: true);
            global::System.Action<global::HitInfo> receiverValue15 = OnHit;
            if (!global::System.Object.ReferenceEquals(receiverValue15, null))
            {
                receiverValue15.Invoke(new HitInfo(HitType.Normal, hit.point, baseDamage));
            }

            return;
        }

        var villager = hit.collider.GetComponentInParent<VillagerController>();
        if (villager != null)
        {
            HitboxType resolvedType = villager.ResolveFallbackHitboxType(hit.point);
            CommitEnemyDamage(villager, resolvedType, baseDamage, hit.point, hit.normal, reactionShots, hasBodyPartHitbox: false);
            global::System.Action<global::HitInfo> receiverValue16 = OnHit;
            if (!global::System.Object.ReferenceEquals(receiverValue16, null))
            {
                receiverValue16.Invoke(new HitInfo(HitType.Normal, hit.point, baseDamage));
            }

            return;
        }

        GameArchitecture.IParryableProjectile projectile = hit.collider.GetComponentInParent<GameArchitecture.IParryableProjectile>();
        if (projectile != null && projectile.CanBeShotDown && projectile.TryShootDown())
        {
            global::System.Action<global::HitInfo> hitReceiver = OnHit;
            if (!global::System.Object.ReferenceEquals(hitReceiver, null))
            {
                hitReceiver.Invoke(new HitInfo(HitType.Normal, hit.point, baseDamage));
            }

            return;
        }

        // 回退：IDamageable（玩家或其他未使用 Hitbox 的对象）或佣兵能量球
        var d = hit.collider.GetComponentInParent<IDamageable>();
        if (d == null)
        {
            GameArchitecture.IMercenaryShootableOrb orbTarget = hit.collider.GetComponentInParent<GameArchitecture.IMercenaryShootableOrb>();
            if (orbTarget != null)
            {
                orbTarget.TriggerOrbShatterFromShot();
                return;
            }

            PlayChapterOneSurfaceImpact(hit);
            return;
        }

        DamageResolutionModule.CommitNormalHit(d, baseDamage, hit.point);
        if (d is DestructibleWoodenBox box && !box.IsBroken && data.weaponType != WeaponType.Knife)
        {
            PlayChapterOneImpactBurst(hit);
        }
        OnHit?.Invoke(new HitInfo(HitType.Normal, hit.point, baseDamage));
    }

    private void CommitEnemyDamage(VillagerController target, HitboxType bodyPart, float baseDamage, Vector3 position, Vector3 normal,
        System.Collections.Generic.Dictionary<VillagerController, FirearmBodyTechniqueShot> reactionShots, bool hasBodyPartHitbox)
    {
        if (target == null || target.actionCoordinator == null)
        {
            return;
        }

        float criticalMultiplier = 1f;
        bool pistolCritical = hasBodyPartHitbox && baseDamage > 0f
            && TryRollPistolCritical(target, bodyPart, out criticalMultiplier);
        float tunedDamage = DamageResolutionModule.ResolveFirearmBaseDamage(target, data.weaponType, baseDamage);
        float requestedDamage = tunedDamage * criticalMultiplier;

        var identity = new GameArchitecture.ObjectIdentity(GetInstanceID(), weaponLeaseVersion);
        var context = new GameArchitecture.RequestContext("武器命中", identity, target.actionCoordinator.Identity, shootId);
        var request = new GameArchitecture.DamageRequest(context, new GameArchitecture.ActionHandle(identity, shootId),
            hitSequence++, requestedDamage, (int)bodyPart, position);
        bool hasImpactAudio = weaponAudio != null && weaponAudio.HasBulletImpact && data.weaponType != WeaponType.Knife;
        GameArchitecture.DamageResult result;
        if (data.weaponType == WeaponType.Knife)
        {
            result = DamageResolutionModule.Commit(request, target, bodyPart, normal, hasImpactAudio, ChapterOneEffect.SlashBlood);
        }
        else
        {
            FirearmBodyTechniqueShot shot = default;
            if (reactionShots != null)
            {
                reactionShots.TryGetValue(target, out shot);
            }

            shot.weaponType = data.weaponType;
            shot.pistol = data.weaponType == WeaponType.Pistol;
            var blood = ChapterOneEffect.HandgunBlood;
            if (data.weaponType == WeaponType.Shotgun || data.weaponType == WeaponType.RiotGun)
            {
                blood = ChapterOneEffect.ShotgunBlood;
                shot.shotgun = true;
            }
            else if (data.weaponType == WeaponType.Rifle || data.weaponType == WeaponType.SpringfieldM1903 || data.weaponType == WeaponType.Stingray)
            {
                blood = ChapterOneEffect.RifleBlood;
            }
            if (activeShotSourcePosition != default)
            {
                shot.sourcePosition = activeShotSourcePosition;
            }
            else
            {
                shot.sourcePosition = transform.position;
            }
            if (shot.shotDirection.sqrMagnitude <= 0.0001f)
            {
                if (activeShotDirection.sqrMagnitude > 0.0001f)
                {
                    shot.shotDirection = activeShotDirection;
                }
                else
                {
                    shot.shotDirection = (position - shot.sourcePosition).normalized;
                }
            }
            bool deferredBlood = reactionShots != null;
            Vector3 bloodDirection = normal;
            if (blood == ChapterOneEffect.RifleBlood)
            {
                bloodDirection = (position - shot.sourcePosition).normalized;
            }
            result = DamageResolutionModule.CommitFirearm(request, target, bodyPart, normal, hasImpactAudio, ref shot, blood, deferredBlood, bloodDirection);
            if (deferredBlood && result.Committed && result.ActualDeductHealth > 0f)
            {
                RecordPelletBlood(target, position, normal, bodyPart);
                if (data.weaponType == WeaponType.Shotgun || data.weaponType == WeaponType.RiotGun)
                {
                    terminalHits.TryGetValue(target, out var terminal);
                    terminal.Record(bodyPart, result.ActualDeductHealth, position, target.IsDead);
                    terminalHits[target] = terminal;
                }
            }
            if (shot.action.Valid && target != null && target.combatModule != null)
            {
                if (reactionShots == null)
                {
                    target.combatModule.CompleteBodyTechniqueShot(shot);
                }
                else
                {
                    reactionShots[target] = shot;
                }
            }
        }
        if (pistolCritical && result.Committed && result.ActualDeductHealth > 0f && result.CurrentLethal && target != null && target.IsDead)
        {
            VillagerDismemberment.PresentPistolCritical(target, bodyPart, position, transform.position);
        }

        if (!hasImpactAudio || !result.Committed)
        {
            return;
        }

        bool head = bodyPart == HitboxType.Head;
        if (data.fireMode == FireMode.Pellet)
        {
            bool alreadyHit = pelletImpacts.TryGetValue(target, out var previous);
            if ((alreadyHit && head && !previous.head) || (!alreadyHit && result.ActualDeductHealth > 0f))
            {
                pelletImpacts[target] = (position, head);
            }
        }
        else if (result.ActualDeductHealth > 0f)
        {
            weaponAudio.PlayBulletImpact(head, position, target != null && target.IsPhaseFourPlagaActive);
        }
    }

    private bool TryRollPistolCritical(VillagerController target, HitboxType bodyPart, out float damageMultiplier)
    {
        damageMultiplier = 1f;
        if (data.weaponType != WeaponType.Pistol || data.fireMode != FireMode.Single
            || target.IsDead || target.missionEnemyType != MissionEnemyType.Ganado)
        {
            return false;
        }

        float chance;
        float configuredMultiplier;
        if (bodyPart == HitboxType.Head)
        {
            chance = data.headCriticalChance;
            configuredMultiplier = data.headCriticalDamageMultiplier;
        }
        else if (bodyPart == HitboxType.LeftArm || bodyPart == HitboxType.RightArm)
        {
            chance = data.armCriticalChance;
            configuredMultiplier = data.armCriticalDamageMultiplier;
        }
        else
        {
            return false;
        }

        if (chance > 0f && pistolCriticalRandom.NextDouble() < chance)
        {
            damageMultiplier = Mathf.Max(1f, configuredMultiplier);
            return true;
        }

        return false;
    }

    private void RecordPelletBlood(VillagerController target, Vector3 position, Vector3 normal, HitboxType part)
    {
        int index = 0;
        foreach (var sample in pelletBlood)
        {
            if (sample.target != target)
            {
                continue;
            }
            if ((sample.position - position).sqrMagnitude < .0225f)
            {
                return;
            }
            index++;
        }
        if (index < 2)
        {
            Vector3 emission = (normal - pelletDirection * .45f).normalized;
            pelletBlood.Add((target, position, emission, part, index));
        }
    }

    private void PresentPelletBlood()
    {
        var presenter = EnemyHitEffectManager.Instance;
        if (presenter == null)
        {
            return;
        }
        int presented = 0;
        // 优先覆盖不同目标，再补同一目标上较远的弹着。
        for (int sampleIndex = 0; sampleIndex < 2; sampleIndex++)
        {
            foreach (var sample in pelletBlood)
            {
                if (sample.index != sampleIndex || presented >= 5)
                {
                    continue;
                }
                presenter.PlayBloodEffect(sample.position, sample.direction, sample.part,
                    playImpactSound: !pelletImpacts.ContainsKey(sample.target) && sampleIndex == 0,
                    bloodEffect: ChapterOneEffect.ShotgunBlood);
                presented++;
            }
        }
    }

    protected virtual Vector3 ApplySpread(Vector3 dir)
    {
        float angle = currentSpread * Random.Range(-1f, 1f);
        return Quaternion.Euler(Random.Range(-angle, angle), Random.Range(-angle, angle), 0) * dir;
    }

    private float compatibleReloadDeadline = float.PositiveInfinity;

    public virtual void Reload()
    {
        if (!BeginReload(++compatibleReloadTransaction))
        {
            return;
        }

        pendingCompleteCompatibleTransaction = compatibleReloadTransaction;
        float reloadScale = DamageResolutionModule.ActiveReloadSpeedMultiplier;
        if (reloadScale <= 0.01f)
        {
            reloadScale = 1f;
        }
        compatibleReloadDeadline = Time.time + Mathf.Max(0f, data.reloadTime) / reloadScale;
    }

    protected virtual void FinishReload()
    {
        compatibleReloadDeadline = float.PositiveInfinity;
        if (data == null)
        {
            return;
        }

        CommitReload(pendingCompleteCompatibleTransaction, MagazineCapacity, false, null);
        pendingCompleteCompatibleTransaction = -1;
    }

    public void CompleteReload()
    {
        FinishReload();
    }

    public void StartReload()
    {
        if (BeginReload(++compatibleReloadTransaction))
        {
            global::WeaponAudio receiverValue18 = weaponAudio;
            if (!global::System.Object.ReferenceEquals(receiverValue18, null))
            {
                receiverValue18.PlayReload();
            }
        }
    }

    public bool BeginReload(int transaction)
    {
        return data != null && runtimeModule.BeginReload(GetInstanceID(), MagazineCapacity, transaction);
    }

    public int CommitReload(int transaction, int reserveAmmo, bool singleShot, System.Action<int> deductReserveAmmo)
    {
        if (data == null)
        {
            return 0;
        }
        else
        {
            return runtimeModule.CommitReload(GetInstanceID(), MagazineCapacity, transaction, reserveAmmo, singleShot, deductReserveAmmo);
        }
    }

    public void CancelReload()
    {
        compatibleReloadDeadline = float.PositiveInfinity;
        pendingCompleteCompatibleTransaction = -1;
        runtimeModule.CancelReload(GetInstanceID());
    }

    public bool CanReload()
    {
        return data != null && currentAmmo < MagazineCapacity && !isReloading;
    }

    private void OnEnable()
    {
        weaponLeaseVersion++;
    }

    private void SyncFireAnimationSpeed(float speedMultiplier)
    {
        float clamped = Mathf.Max(0.1f, speedMultiplier);
        if (visualFireBridge != null)
        {
            visualFireBridge.SetFireAnimationSpeed(clamped);
            appliedFireAnimSpeed = clamped;
            return;
        }

        if (visualFireFallbackAnimator != null)
        {
            if (!Mathf.Approximately(visualFireFallbackAnimator.speed, clamped))
            {
                visualFireFallbackAnimator.speed = clamped;
            }
            appliedFireAnimSpeed = clamped;
        }
    }

    private void OnDisable()
    {
        SyncFireAnimationSpeed(1f);
        RestoreReloadMechanism();
        pendingMuzzleFlashes = 0;
        CancelChapterOnePumpCase();
        CancelReload();
    }

    void Update()
    {
        float targetAnimSpeed = DamageResolutionModule.ActiveFireRateMultiplier;
        if (!Mathf.Approximately(appliedFireAnimSpeed, targetAnimSpeed))
        {
            SyncFireAnimationSpeed(targetAnimSpeed);
        }

        if (Time.time >= compatibleReloadDeadline)
        {
            compatibleReloadDeadline = float.PositiveInfinity;
            FinishReload();
        }

        if (data == null)
        {
            return;
        }

        currentSpread = Mathf.Max(0, currentSpread - data.spreadRecovery * Time.deltaTime);
    }

    public float GetSpreadNormalized()
    {
        if (data == null)
        {
            return 0f;
        }

        if (data.maxSpread <= 0f)
        {
            return 0f;
        }

        return Mathf.Clamp01(currentSpread / data.maxSpread);
    }

    /// <summary>ICrosshairDataProvider — 返回当前武器的准心配置</summary>
    public CrosshairConfig GetCrosshairConfig()
    {
        if (data != null)
        {
            return data.crosshairConfig;
        }
        else
        {
            return null;
        }
    }
}

/// <summary>场景中可承受伤害的对象接口（敌人、木箱、捕兽夹等）。</summary>
public interface IDamageable
{
    void TakeDamage(float damage);
    void TakeDamage(float damage, Vector3 hitPoint);
}
