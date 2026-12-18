using UnityEngine;

/// <summary>
/// 玩家装备映射与切枪协调宿主：关联背包持有与武器实例，运行弹匣数据经 WeaponRuntimeModule 读写，同步刷新模型、准星与镜头配置。
/// </summary>
public class LeonWeaponHandler : MonoBehaviour, ICrosshairWeaponProvider
{
    private LeonController controller;
    /// <summary>当前玩家动画动作协调器。</summary>
    private LeonAnimationActionCoordinator coordinator;
    private Animator animator;
    private LeonAnimatorDriver driver;
    private LeonAnimRig animRig;
    private LeonWeaponVisualController weaponVisualController;
    private LeonInputBridge inputBridge;
    [Header("临时小刀入口")]
    [UnityEngine.Serialization.FormerlySerializedAs("小刀模块")]
    [UnityEngine.InspectorName("小刀模块")]
    public KnifeCombatModule knifeModule;
    [Header("武器引用")]
    public WeaponBase pistol;
    public WeaponBase rifle;
    public WeaponBase shotgun;
    public WeaponBase springfield;
    [Tooltip("镇暴枪的独立武器实例")]
    public WeaponBase riotGun;
    [Tooltip("刺鳐战术步枪的独立武器实例")]
    public WeaponBase stingray;
    public WeaponBase knife;
    [Header("初始兼容备弹")]
    [UnityEngine.Serialization.FormerlySerializedAs("pistolReserveAmmo")]
    [SerializeField]
    [UnityEngine.Serialization.FormerlySerializedAs("初始手枪备弹")]
    [UnityEngine.InspectorName("初始手枪备弹")]
    private int initialPistolReserveAmmo = 12;
    public int pistolReserveAmmo => RuntimeModule.QueryCompatibleReserveAmmo(WeaponType.Pistol);

    [UnityEngine.Serialization.FormerlySerializedAs("rifleReserveAmmo")]
    [SerializeField]
    [UnityEngine.Serialization.FormerlySerializedAs("初始步枪备弹")]
    [UnityEngine.InspectorName("初始步枪备弹")]
    private int initialRifleReserveAmmo = 5;
    public int rifleReserveAmmo => RuntimeModule.QueryCompatibleReserveAmmo(WeaponType.Rifle);

    [UnityEngine.Serialization.FormerlySerializedAs("shotgunReserveAmmo")]
    [SerializeField]
    [UnityEngine.Serialization.FormerlySerializedAs("初始霰弹备弹")]
    [UnityEngine.InspectorName("初始霰弹备弹")]
    private int initialShotgunAmmoReserveAmmo = 6;
    public int shotgunReserveAmmo => RuntimeModule.QueryCompatibleReserveAmmo(WeaponType.Shotgun);

    [Header("教学提示")]
    [Min(0)]
    public int reloadWarningAmmo = 2;
    public WeaponRuntimeModule RuntimeModule { get; } = new WeaponRuntimeModule();
    public WeaponType CurrentEquipment => RuntimeModule.Equipment;

    public void InitializeRuntimeModule(WeaponType initialEquipment)
    {
        RuntimeModule.InitializeEquipment(initialEquipment, initialPistolReserveAmmo, initialRifleReserveAmmo, initialShotgunAmmoReserveAmmo);
    }

    private WeaponType pendingWeaponType;
    private bool isSwitching;
    /// <summary>是否存在待处理的斩击快速选择武器。</summary>
    private bool hasPendingSlashQuickSelectWeapon;
    /// <summary>待处理斩击快速选择武器。</summary>
    private WeaponType pendingSlashQuickSelectWeapon;
    private int currentSwitchTxId = -1;
    /// <summary>是否已经发出动作管线未就绪的警告。</summary>
    private bool newPipelineWarned;
    private bool eventsBound;
    private System.Action<bool> pendingStorageSwitchCompletion;
    /// <summary>已保存动画控制器更新模式。</summary>
    private AnimatorUpdateMode savedAnimatorUpdateMode;
    /// <summary>是否动画控制器更新模式被覆盖的。</summary>
    private bool animatorUpdateModeOverridden;
    /// <summary>是否等待中损坏恢复小刀。</summary>
    private bool waitingBrokenRecoverKnife;
    private static readonly WeaponType[] brokenBackCandidateWeapon =
    {
        WeaponType.Pistol,
        WeaponType.Rifle,
        WeaponType.Shotgun,
        WeaponType.SpringfieldM1903,
        WeaponType.RiotGun,
        WeaponType.Stingray
    };
    /// <summary>武器已切换时的通知回调。</summary>
    public event System.Action<WeaponType> OnWeaponSwitched;
    /// <summary>数据提供者已切换时的通知回调。</summary>
    public event System.Action<ICrosshairDataProvider> OnDataProviderSwitched;
    /// <summary>当前弹匣弹量变化时的通知回调。</summary>
    public event System.Action<WeaponType, int, int> OnCurrentAmmoChanged;
    /// <summary>当前武器低弹药时的通知回调。</summary>
    public event System.Action<WeaponType, int, int> OnCurrentWeaponLowAmmo;
    public bool IsSwitching => isSwitching;

    public WeaponType QuickSelectSelectTarget
    {
        get
        {
            if (hasPendingSlashQuickSelectWeapon)
            {
                return pendingSlashQuickSelectWeapon;
            }
            else
            {
                if (isSwitching)
                {
                    return pendingWeaponType;
                }
                else
                {
                    return CurrentEquipment;
                }
            }
        }
    }

    /// <summary>是否开火阻挡依据武器动作。</summary>
    public bool IsFireBlockedByWeaponAction
    {
        get
        {
            if (isSwitching)
            {
                return true;
            }

            return coordinator != null && (coordinator.HasPendingWeaponSwitch || coordinator.WaitingForWeaponExit || coordinator.IsWeaponSwitchInProgress);
        }
    }

    // 模型坐标以米计。护木锚点对应手套内的中指根骨，预留掌面厚度。
    internal static void ReadLongGunGrip(WeaponType type, out Vector3 trigger, out Vector3 support)
    {
        if (type == WeaponType.Stingray)
        {
            trigger = new Vector3(0f, 0.004f, 0.022f);
            support = new Vector3(-0.008f, 0.030f, 0.34f);
        }
        else
        {
            trigger = new Vector3(0f, 0.019f, 0.051f);
            support = new Vector3(-0.014f, 0.005f, 0.39f);
        }
    }

    private WeaponBase BindLongGun(string key, WeaponBase reference)
    {
        if (reference == null || reference.VisualModel == null)
        {
            return null;
        }
        Transform mount = reference.VisualModel.transform;
        if (mount.parent == null || mount.parent.name != "RE4_WeaponSocket")
        {
            return null;
        }
        GameObject prefab = Resources.Load<GameObject>("P1Equipment/" + key);
        if (prefab == null || !prefab.TryGetComponent(out WeaponBase source) || source.VisualModel == null || source.data == null)
        {
            return null;
        }
        WeaponBase weapon = Instantiate(source, mount.parent, false);
        // 插槽空间的原始双手位置，仅用作换弹和收拔时的静态握把参照。
        Vector3 index = new Vector3(0.109f, -0.096f, -0.018f);
        Vector3 handAxis = new Vector3(0.303f, -0.108f, -0.052f);
        if (source.data.weaponType == WeaponType.Stingray)
        {
            index = new Vector3(0.131f, -0.093f, 0.008f);
            handAxis = new Vector3(0.285f, -0.115f, 0.063f);
        }
        ReadLongGunGrip(source.data.weaponType, out Vector3 trigger, out Vector3 support);
        Vector3 rail = support - trigger;
        Quaternion rotation = Quaternion.FromToRotation(mount.localRotation * rail, handAxis) * mount.localRotation;
        weapon.transform.SetLocalPositionAndRotation(index - rotation * trigger, rotation);
        weapon.VisualModel.SetActive(false);
        return weapon;
    }

    void Start()
    {
        if (knifeModule == null)
        {
            knifeModule = GetComponent<KnifeCombatModule>();
        }

        EnsureReferences();
        if (riotGun == null)
        {
            riotGun = BindLongGun("RiotGun", shotgun);
        }
        if (stingray == null)
        {
            stingray = BindLongGun("Stingray", rifle);
        }
        if (TryGetComponent(out LeonWeaponVisualController visuals))
        {
            visuals.BindLongGunBackModels(riotGun, stingray);
        }
        global::WeaponType selectedValue3;
        if (controller != null)
        {
            selectedValue3 = controller.InitialEquipment;
        }
        else
        {
            selectedValue3 = WeaponType.Pistol;
        }

        InitializeRuntimeModule(selectedValue3);
        global::WeaponBase receiverValue4 = pistol;
        if (!global::System.Object.ReferenceEquals(receiverValue4, null))
        {
            receiverValue4.Initialize(controller);
        }

        global::WeaponBase receiverValue5 = rifle;
        if (!global::System.Object.ReferenceEquals(receiverValue5, null))
        {
            receiverValue5.Initialize(controller);
        }

        global::WeaponBase receiverValue6 = shotgun;
        if (!global::System.Object.ReferenceEquals(receiverValue6, null))
        {
            receiverValue6.Initialize(controller);
        }

        if (springfield != null)
        {
            springfield.Initialize(controller);
        }
        if (riotGun != null)
        {
            riotGun.Initialize(controller);
        }
        if (stingray != null)
        {
            stingray.Initialize(controller);
        }

        global::WeaponBase receiverValue7 = knife;
        if (!global::System.Object.ReferenceEquals(receiverValue7, null))
        {
            receiverValue7.Initialize(controller);
        }

        BindCoordinatorEvents();
    }

    void Update()
    {
        RecoverStaleSwitchLock();
        AdvanceBrokenRecoverKnife();
        AdvanceQuickSelectSwitch();
        AdvanceThrowable();
    }

    void OnEnable()
    {
        BindCoordinatorEvents();
    }

    void OnDisable()
    {
        waitingBrokenRecoverKnife = false;
        hasPendingSlashQuickSelectWeapon = false;
        waitingForCancelledReload = false;
        previewDuration = 0f;
        ThrowHeight = 0f;
        UseLowThrow = false;
        releaseDuration = 0f;
        UnbindCoordinatorEvents();
        global::WeaponBase receiverValue8 = pistol;
        if (!global::System.Object.ReferenceEquals(receiverValue8, null))
        {
            receiverValue8.CancelReload();
        }

        global::WeaponBase receiverValue9 = rifle;
        if (!global::System.Object.ReferenceEquals(receiverValue9, null))
        {
            receiverValue9.CancelReload();
        }

        global::WeaponBase receiverValue10 = shotgun;
        if (!global::System.Object.ReferenceEquals(receiverValue10, null))
        {
            receiverValue10.CancelReload();
        }

        if (springfield != null)
        {
            springfield.CancelReload();
        }
        if (riotGun != null)
        {
            riotGun.CancelReload();
        }
        if (stingray != null)
        {
            stingray.CancelReload();
        }

        global::WeaponBase receiverValue11 = knife;
        if (!global::System.Object.ReferenceEquals(receiverValue11, null))
        {
            receiverValue11.CancelReload();
        }

        CompletePendingStorageSwitch(false);
    }

    void EnsureReferences()
    {
        if (controller == null)
        {
            controller = GetComponent<LeonController>();
        }

        if (coordinator == null)
        {
            coordinator = GetComponent<LeonAnimationActionCoordinator>();
        }

        if (animator == null)
        {
            animator = GetComponent<Animator>();
        }

        if (driver == null)
        {
            driver = GetComponent<LeonAnimatorDriver>();
        }

        if (animRig == null)
        {
            animRig = GetComponent<LeonAnimRig>();
        }

        if (weaponVisualController == null)
        {
            weaponVisualController = GetComponent<LeonWeaponVisualController>();
        }

        if (inputBridge == null)
        {
            inputBridge = GetComponent<LeonInputBridge>();
        }

        if (pistol == null)
        {
            Transform pistolTransform = transform.Find("手枪");
            if (pistolTransform != null)
            {
                pistol = pistolTransform.GetComponent<WeaponBase>();
            }
        }

        if (rifle == null)
        {
            Transform rifleTransform = transform.Find("Rifle");
            if (rifleTransform != null)
            {
                rifle = rifleTransform.GetComponent<WeaponBase>();
            }
        }

        if (shotgun == null)
        {
            Transform shotgunTransform = transform.Find("Shotgun");
            if (shotgunTransform == null)
            {
                shotgunTransform = FindChildByName(transform, "Mossberg 590 Shotgun (Shooting)");
            }

            if (shotgunTransform == null)
            {
                shotgunTransform = FindChildByName(transform, "霰弹枪");
            }

            if (shotgunTransform != null)
            {
                shotgun = shotgunTransform.GetComponent<WeaponBase>();
            }
        }

        if (springfield == null)
        {
            Transform springfieldTransform = transform.Find("Springfield");
            if (springfieldTransform == null)
            {
                springfieldTransform = FindChildByName(transform, "SpringfieldM1903");
            }

            if (springfieldTransform != null)
            {
                springfield = springfieldTransform.GetComponent<WeaponBase>();
            }
        }

        if (knife == null)
        {
            Transform knifeTransform = transform.Find("小刀");
            if (knifeTransform != null)
            {
                knife = knifeTransform.GetComponent<WeaponBase>();
            }
        }
    }

    private void BindCoordinatorEvents()
    {
        if (eventsBound || coordinator == null)
        {
            return;
        }

        coordinator.OnVisualMarker += OnWeaponAudioMarker;
        coordinator.OnHolsterAnimationCompleted += OnHolsterAnimCompleted;
        coordinator.OnEquipAnimationCompleted += OnEquipAnimCompleted;
        coordinator.OnKnifeTransitionExited += OnKnifeTransitionExited;
        coordinator.OnWeaponActionInterrupted += OnWeaponActionInterrupted;
        eventsBound = true;
    }

    private void OnWeaponAudioMarker(AnimationActionTransaction tx, VisualMarker marker)
    {
        WeaponType type = tx.sourceWeaponType;
        if (tx.weaponActionType == WeaponActionType.Equip || tx.weaponActionType == WeaponActionType.KnifeTake)
        {
            type = tx.pendingWeaponType;
        }

        if (marker == VisualMarker.MagazineAttached && type == WeaponType.Shotgun && controller != null
            && controller.TryGetComponent(out LeonCombat combat) && combat.IsShotgunReloadTransaction(tx))
        {
            return;
        }

        if (marker == VisualMarker.MagazineAttached && driver != null
            && (type == WeaponType.Rifle && driver.NativeCqbrReloadActive
                || type == WeaponType.Stingray && driver.StingrayReloadActive
                || type == WeaponType.Pistol && driver.NativePistolReloadActive))
        {
            CompleteReload(tx.transactionId);
        }

        if (TryGetComponent<NativeActionAudio>(out var nativeAudio) && nativeAudio.isActiveAndEnabled
            && nativeAudio.nativeWeaponMarkers && UsesSourceWeaponAudio(type, marker))
        {
            return;
        }

        WeaponBase weapon = GetWeapon(type);
        if (weapon != null && weapon.WeaponAudioRef != null)
        {
            weapon.WeaponAudioRef.PlayActionMarker(marker);
        }
    }

    private bool UsesSourceWeaponAudio(WeaponType type, VisualMarker marker)
    {
        if (driver == null)
        {
            return false;
        }
        if (type == WeaponType.Rifle && driver.NativeCqbrReloadActive)
        {
            return marker == VisualMarker.MagazineAttached || marker == VisualMarker.ReloadMechanism;
        }
        if (type == WeaponType.Pistol)
        {
            if (marker == VisualMarker.EquipVisualReveal && driver.NativePistolEquipActive)
            {
                return true;
            }
            if (driver.NativePistolReloadActive)
            {
                return marker == VisualMarker.MagazineDetached || marker == VisualMarker.MagazineAttached
                    || marker == VisualMarker.ReloadMechanism;
            }
        }
        if (type == WeaponType.Shotgun)
        {
            return (driver.NativeW870ReloadActive && marker == VisualMarker.ReloadMechanism)
                || (driver.IsNativeW870SwitchPlaying() && (marker == VisualMarker.EquipVisualReveal || marker == VisualMarker.HolsterVisualCommit));
        }
        return false;
    }

    private void UnbindCoordinatorEvents()
    {
        if (!eventsBound)
        {
            return;
        }

        if (coordinator != null)
        {
            coordinator.OnVisualMarker -= OnWeaponAudioMarker;
            coordinator.OnHolsterAnimationCompleted -= OnHolsterAnimCompleted;
            coordinator.OnEquipAnimationCompleted -= OnEquipAnimCompleted;
            coordinator.OnKnifeTransitionExited -= OnKnifeTransitionExited;
            coordinator.OnWeaponActionInterrupted -= OnWeaponActionInterrupted;
        }

        eventsBound = false;
    }

[Header("投掷物与抛物线")]
    [SerializeField] private ProjectileBase fragProjectile;
    [SerializeField] private ProjectileBase heavyProjectile;
    [SerializeField] private ProjectileBase flashProjectile;
    [SerializeField] private LineRenderer throwableTrajectory;
    private WeaponType equipmentBeforeThrowable = WeaponType.Pistol;
    private bool throwableReleased;
    private Vector3 previewLanding;
    private float previewDuration;
    internal float ThrowHeight { get; private set; }
    internal bool UseLowThrow { get; private set; }
    private float releaseDuration;
    private Vector3 releaseLanding;
    private float quickSelectExpiresAt;
    private bool waitingForCancelledReload;

    private ProjectileBase GetThrowableProjectile(WeaponType type)
    {
        switch (type)
        {
            case WeaponType.FragGrenade:
                return fragProjectile;
            case WeaponType.HeavyGrenade:
                return heavyProjectile;
            case WeaponType.FlashGrenade:
                return flashProjectile;
            default:
                return null;
        }
    }

    public bool HasEquippableWeapon(WeaponType type)
    {
        if (ProjectileBase.IsThrowable(type))
        {
            return GetThrowableProjectile(type) != null;
        }

        return GetWeapon(type) != null;
    }

    internal int GetThrowableCount(WeaponType type)
    {
        if (!ProjectileBase.IsThrowable(type) || !InventoryManager.HasInstance)
        {
            return 0;
        }

        return InventoryManager.Instance.GetItemCount(GetWeaponItemId(type));
    }

    internal ItemData ReadThrowableItem(WeaponType type)
    {
        if (!ProjectileBase.IsThrowable(type))
        {
            return null;
        }

        return Resources.Load<ItemData>("Items/" + GetWeaponItemId(type));
    }

    private bool IsInventoryBlockingThrowable()
    {
        return GameUIManager.HasInstance && GameUIManager.Instance.IsInventoryOpen;
    }

    internal bool TryThrowEquipped()
    {
        WeaponType type = CurrentEquipment;
        if (coordinator == null || IsInventoryBlockingThrowable() || GetThrowableProjectile(type) == null
            || !HasWeaponInInventory(type) || !coordinator.RequestThrow(type))
        {
            return false;
        }

        releaseDuration = previewDuration;
        releaseLanding = previewLanding;
        return true;
    }

    internal void CommitThrowableRelease()
    {
        WeaponType type = CurrentEquipment;
        ProjectileBase prefab = GetThrowableProjectile(type);
        if (prefab == null || isSwitching || IsInventoryBlockingThrowable() || Time.timeScale <= 0f
            || weaponVisualController == null || !InventoryManager.HasInstance || !GameObjectPoolManager.HasInstance)
        {
            return;
        }

        Transform held = weaponVisualController.GetWeaponVisualRoot(type);
        // 离手标记可能早于帧末摄像机更新，沿用统一瞄准解算器采样当前可用视线。
        if (controller != null && controller.CameraController != null && controller.CameraController.aimResolver != null)
        {
            AimResolver resolver = controller.CameraController.aimResolver;
            resolver.Resolve(resolver.fallbackDistance);
        }
        if (held == null || !held.gameObject.activeInHierarchy || !TryGetLaunchVelocity(prefab, out Vector3 velocity)
            || Physics.CheckSphere(held.position, prefab.CollisionRadius, prefab.PreviewMask, QueryTriggerInteraction.Ignore))
        {
            return;
        }

        // 保留确认时看到的落点，补偿离手动画和移动造成的起点变化。
        if (releaseDuration > 0f)
        {
            Vector3 displacement = releaseLanding - held.position;
            float duration = Mathf.Max(releaseDuration, displacement.magnitude / prefab.LaunchSpeed);
            velocity = ThrowableCombatModule.ResolvePreviewVelocity(displacement, Physics.gravity, duration, Time.fixedDeltaTime);
        }

        GameObjectPoolManager pool = GameObjectPoolManager.Instance;
        GameObject borrowed = pool.Get(prefab.gameObject, held.position, held.rotation);
        if (borrowed == null)
        {
            return;
        }

        ProjectileBase projectile = borrowed.GetComponent<ProjectileBase>();
        if (projectile == null || !InventoryManager.Instance.RemoveItem(GetWeaponItemId(type), 1))
        {
            pool.Return(borrowed);
            return;
        }

        throwableReleased = true;
        weaponVisualController.SetHeldThrowableVisible(type, false);
        projectile.PrepareOwner(controller);
        projectile.Launch(velocity);
    }

    internal void FinishThrowable()
    {
        if (throwableReleased && HasWeaponInInventory(CurrentEquipment))
        {
            throwableReleased = false;
            if (weaponVisualController != null)
            {
                weaponVisualController.SetHeldThrowableVisible(CurrentEquipment, true);
            }
        }
    }

    private void AdvanceThrowable()
    {
        WeaponType type = CurrentEquipment;
        bool equipped = ProjectileBase.IsThrowable(type);
        if (equipped && coordinator != null && IsInventoryBlockingThrowable())
        {
            coordinator.CancelUnreleasedThrow();
        }

        if (equipped && throwableReleased && !isSwitching && coordinator != null && !coordinator.HasActiveWeaponAction
            && !coordinator.WaitingForWeaponExit && Time.timeScale > 0f && !IsInventoryBlockingThrowable() && !coordinator.IsDead)
        {
            FinishThrowable();
            if (throwableReleased)
            {
                WeaponType fallback = equipmentBeforeThrowable;
                if (!HasWeaponInInventory(fallback) || fallback == WeaponType.Knife)
                {
                    TryGetOwnedFallbackWeapon(type, out fallback);
                }

                SwitchTo(fallback);
            }
        }

        previewDuration = 0f;
        if (!equipped || isSwitching || controller == null || !controller.IsAiming)
        {
            ThrowHeight = 0f;
            UseLowThrow = false;
        }
        DrawThrowableTrajectory(equipped);
    }

    private bool TryGetLaunchVelocity(ProjectileBase prefab, out Vector3 velocity)
    {
        velocity = Vector3.zero;
        RE4CameraController camera = controller.CameraController;
        if (camera == null || camera.aimResolver == null || !camera.aimResolver.IsConfigured)
        {
            return false;
        }

        Vector3 direction = camera.aimResolver.worldAimTarget.forward + Vector3.up * 0.20f;
        velocity = direction.normalized * prefab.LaunchSpeed;
        return true;
    }

    private void DrawThrowableTrajectory(bool equipped)
    {
        if (throwableTrajectory == null)
        {
            return;
        }

        throwableTrajectory.enabled = false;
        if (!equipped || throwableReleased || isSwitching || IsInventoryBlockingThrowable() || Time.timeScale <= 0f
            || controller == null || controller.IsFirearmStanceBlocked || !controller.IsAiming
            || coordinator == null || coordinator.HasActiveWeaponAction || weaponVisualController == null)
        {
            return;
        }

        ProjectileBase prefab = GetThrowableProjectile(CurrentEquipment);
        Transform held = weaponVisualController.GetWeaponVisualRoot(CurrentEquipment);
        if (prefab == null || held == null || !held.gameObject.activeInHierarchy || !TryGetLaunchVelocity(prefab, out Vector3 velocity))
        {
            return;
        }

        Vector3 origin = held.position;
        if (Physics.CheckSphere(origin, prefab.CollisionRadius, prefab.PreviewMask, QueryTriggerInteraction.Ignore))
        {
            return;
        }

        float timestep = Time.fixedDeltaTime;
        int steps = Mathf.CeilToInt(prefab.FuseSeconds / timestep);
        throwableTrajectory.positionCount = steps + 1;
        float horizontalRange = 13f;
        Vector3 previous = origin;
        throwableTrajectory.SetPosition(0, origin);
        for (int index = 1; index <= steps; index++)
        {
            velocity += Physics.gravity * timestep;
            Vector3 point = previous + velocity * timestep;
            Vector3 delta = point - previous;
            if (Physics.SphereCast(previous, prefab.CollisionRadius, delta.normalized, out RaycastHit hit,
                delta.magnitude, prefab.PreviewMask, QueryTriggerInteraction.Ignore))
            {
                throwableTrajectory.positionCount = index + 1;
                throwableTrajectory.SetPosition(index, hit.point);
                Vector3 center = previous + delta.normalized * hit.distance;
                horizontalRange = Vector3.ProjectOnPlane(center - controller.transform.position, Vector3.up).magnitude;
                if (hit.normal.y >= 0.75f && hit.rigidbody == null)
                {
                    previewLanding = center;
                    previewDuration = (index - 1 + hit.distance / delta.magnitude) * timestep;
                }
                break;
            }

            throwableTrajectory.SetPosition(index, point);
            previous = point;
        }

        // 近处采用低抛，分开进入和退出距离，避免临界处因持物姿态变化反复切换。
        if (horizontalRange <= 5f)
        {
            UseLowThrow = true;
        }
        else if (horizontalRange >= 6f)
        {
            UseLowThrow = false;
        }
        ThrowHeight = Mathf.SmoothStep(-1f, 1f, Mathf.InverseLerp(3f, 12f, horizontalRange));
        throwableTrajectory.enabled = true;
    }

    public bool QuickSelectSwitch(WeaponType type)
    {
        EnsureReferences();
        if (!CanKeepQuickSelectInput() || (!IsGunWeapon(type) && !ProjectileBase.IsThrowable(type))
            || !HasWeaponInInventory(type) || !HasEquippableWeapon(type))
        {
            return false;
        }

        if (controller.currentState == LeonState.Staggered && coordinator != null && coordinator.IsPlayingHitRecovery)
        {
            coordinator.TryInterruptHitRecoveryForAction();
        }

        if (!isSwitching && controller.currentState == LeonState.Reloading && controller.currentWeapon != type
            && TryGetComponent(out LeonCombat reloadOwner))
        {
            if (driver != null && reloadOwner.TryCancelReloadForSwitch())
            {
                driver.ExitReloadForQuickSelect();
                waitingForCancelledReload = true;
            }
        }

        if (isSwitching || !CanExecuteQuickSelect())
        {
            quickSelectExpiresAt = Time.time + 2.5f;
            // 连续滚动只保留最后选择，正在播放的收枪、掏枪动作正常完成。
            pendingSlashQuickSelectWeapon = type;
            hasPendingSlashQuickSelectWeapon = !isSwitching || type != pendingWeaponType;
            return true;
        }

        hasPendingSlashQuickSelectWeapon = false;
        return controller.currentWeapon == type || SwitchTo(type);
    }

    private bool CanKeepQuickSelectInput()
    {
        return controller != null && coordinator != null && controller.NewPipelineValid &&
            controller.currentState != LeonState.Dead && controller.currentState != LeonState.QTE &&
            (!GameManager.HasInstance || GameManager.Instance.Permission.Current.AllowInput) &&
            (!GameUIManager.HasInstance || !GameUIManager.Instance.IsPlayerInputBlocked);
    }

    private bool CanExecuteQuickSelect()
    {
        if (waitingForCancelledReload)
        {
            if (driver != null && !driver.IsQuickSelectLayerReady())
            {
                return false;
            }
            waitingForCancelledReload = false;
        }
        return controller.CanAct() && controller.currentState != LeonState.Reloading &&
            controller.currentState != LeonState.Shooting && !coordinator.HasActiveFullBodyAction &&
            !coordinator.HasActiveWeaponAction && !coordinator.WaitingForWeaponExit && !coordinator.HasPendingWeaponSwitch;
    }

    private void AdvanceQuickSelectSwitch()
    {
        if (!hasPendingSlashQuickSelectWeapon)
        {
            return;
        }

        // 已接受的连续预选要等本次收拔结束。输入许可丢失、事务中断和禁用仍立即作废。
        if (isSwitching || coordinator != null && coordinator.HasPendingWeaponSwitch)
        {
            quickSelectExpiresAt = Time.time + 2.5f;
        }
        if (!CanKeepQuickSelectInput() || Time.time > quickSelectExpiresAt)
        {
            waitingForCancelledReload = false;
            hasPendingSlashQuickSelectWeapon = false;
            return;
        }

        if (isSwitching || !CanExecuteQuickSelect())
        {
            return;
        }

        WeaponType target = pendingSlashQuickSelectWeapon;
        hasPendingSlashQuickSelectWeapon = false;
        QuickSelectSwitch(target);
    }

    public bool SwitchTo(WeaponType type)
    {
        EnsureReferences();
        BindCoordinatorEvents();
        if (controller == null || coordinator == null)
        {
            return false;
        }

        if (isSwitching)
        {
            RecoverStaleSwitchLock();
            if (isSwitching)
            {
                return false;
            }
        }

        var oldType = controller.currentWeapon;
        if (oldType == type)
        {
            return false;
        }

        if (!controller.NewPipelineValid)
        {
            return false;
        }

        if (!IsSupportedWeapon(type))
        {
            if (!newPipelineWarned)
            {
                Debug.LogWarning("[LeonWeaponHandler] 新管线不支持该武器");
                newPipelineWarned = true;
            }

            return false;
        }

        if (type == WeaponType.Knife && knifeModule != null)
        {
            return false;
        }

        if (type == WeaponType.Knife && (knife == null || !HasWeaponInInventory(WeaponType.Knife) || !HasUsableKnife()))
        {
            return false;
        }

        if (type == WeaponType.Shotgun && shotgun == null)
        {
            return false;
        }

        // 必须先有成对的独立收拔状态，避免进入后无法退出或借用旧枪状态。
        if (type is WeaponType.RiotGun or WeaponType.Stingray)
        {
            if (driver == null || !driver.HasDedicatedSwitchPair(type))
            {
                return false;
            }
        }

        if (type == WeaponType.RiotGun && riotGun == null)
        {
            return false;
        }

        if (type == WeaponType.Stingray && stingray == null)
        {
            return false;
        }

        if (type == WeaponType.SpringfieldM1903 && springfield == null)
        {
            return false;
        }

        if (type != WeaponType.Knife && !HasWeaponInInventory(type))
        {
            return false;
        }

        // 枪械之间切换时保留蹲伏；切到小刀前必须安全站起。
        if (type == WeaponType.Knife && controller.IsCrouching && !controller.TrySetCrouching(false))
        {
            return false;
        }

        if (ProjectileBase.IsThrowable(type) && (GetThrowableProjectile(type) == null
            || controller.IsCrouching && !controller.TrySetCrouching(false)))
        {
            return false;
        }

        isSwitching = true;
        pendingWeaponType = type;
        bool ok = coordinator.RequestWeaponAction(coordinator.CreateActionRequest("玩家武器入口", GameArchitecture.ActionKind.SwitchWeapon), oldType, type).HasAccept;
        if (!ok)
        {
            isSwitching = false;
            return false;
        }

        currentSwitchTxId = coordinator.CurrentWeaponTransactionId;
        if (ProjectileBase.IsThrowable(type) && !ProjectileBase.IsThrowable(oldType))
        {
            equipmentBeforeThrowable = oldType;
        }

        throwableReleased = false;
        return true;
    }

    // 新管线收枪完成事件
    private void OnHolsterAnimCompleted(AnimationActionTransaction tx)
    {
        if (!tx.isWeaponSwitch)
        {
            return;
        }

        if (tx.transactionId != currentSwitchTxId)
        {
            return;
        }

        if (coordinator == null)
        {
            return;
        }

        bool continued;
        if (tx.pendingWeaponType == WeaponType.Knife)
        {
            continued = coordinator.ContinueKnifeTakeAfterWeaponCommit(tx.transactionId);
        }
        else
        {
            RuntimeModule.CommitEquipment(tx.pendingWeaponType);
            NotifyEquipmentListeners();
            continued = coordinator.ContinueEquipAfterWeaponCommit(tx.transactionId);
        }

        if (!continued)
        {
            isSwitching = false;
            currentSwitchTxId = -1;
            CompletePendingStorageSwitch(false);
        }
    }

    private void OnKnifeTransitionExited(AnimationActionTransaction tx)
    {
        if (!tx.isWeaponSwitch)
        {
            return;
        }

        if (tx.transactionId != currentSwitchTxId)
        {
            return;
        }

        if (tx.weaponActionType == WeaponActionType.KnifeTake && tx.pendingWeaponType == WeaponType.Knife)
        {
            RuntimeModule.CommitEquipment(WeaponType.Knife);
            global::LeonAnimatorDriver receiverValue12 = driver;
            if (!global::System.Object.ReferenceEquals(receiverValue12, null))
            {
                receiverValue12.SetKnifeMode(true);
            }

            global::LeonAnimRig receiverValue13 = animRig;
            if (!global::System.Object.ReferenceEquals(receiverValue13, null))
            {
                receiverValue13.CommitWeaponSwitchIK(WeaponType.Knife);
            }

            global::LeonWeaponVisualController receiverValue14 = weaponVisualController;
            if (!global::System.Object.ReferenceEquals(receiverValue14, null))
            {
                receiverValue14.FinishKnifeEquip();
            }

            FinishWeaponSwitch();
            return;
        }

        if (tx.weaponActionType == WeaponActionType.KnifeHide && (IsGunWeapon(tx.pendingWeaponType) || ProjectileBase.IsThrowable(tx.pendingWeaponType)))
        {
            RuntimeModule.CommitEquipment(tx.pendingWeaponType);
            NotifyEquipmentListeners();
            global::LeonAnimatorDriver receiverValue15 = driver;
            if (!global::System.Object.ReferenceEquals(receiverValue15, null))
            {
                receiverValue15.SetKnifeMode(false);
            }

            global::LeonWeaponVisualController receiverValue16 = weaponVisualController;
            if (!global::System.Object.ReferenceEquals(receiverValue16, null))
            {
                receiverValue16.PrepareGunEquipAfterKnifeHide(tx.pendingWeaponType);
            }

            if (!coordinator.ContinueEquipAfterKnifeHide(tx.transactionId))
            {
                isSwitching = false;
                currentSwitchTxId = -1;
                CompletePendingStorageSwitch(false);
            }
        }
    }

    // 新管线拔枪完成事件
    private void OnEquipAnimCompleted(AnimationActionTransaction tx)
    {
        if (!tx.isWeaponSwitch)
        {
            return;
        }

        if (tx.transactionId != currentSwitchTxId)
        {
            return;
        }

        FinishWeaponSwitch();
    }

    private void NotifyEquipmentListeners()
    {
        if (controller == null)
        {
            return;
        }

        global::System.Action<global::WeaponType> switchedHandler = OnWeaponSwitched;
        if (!global::System.Object.ReferenceEquals(switchedHandler, null))
        {
            switchedHandler.Invoke(controller.currentWeapon);
        }

        global::System.Action<global::ICrosshairDataProvider> providerHandler = OnDataProviderSwitched;
        if (!global::System.Object.ReferenceEquals(providerHandler, null))
        {
            providerHandler.Invoke(GetCurrentWeapon() as ICrosshairDataProvider);
        }
    }

    private void FinishWeaponSwitch()
    {
        isSwitching = false;
        currentSwitchTxId = -1;
        NotifyEquipmentListeners();

        CompletePendingStorageSwitch(true);
        if (inputBridge != null)
        {
            inputBridge.NotifyActionWindowOpened();
        }
    }

    private void RecoverStaleSwitchLock()
    {
        if (!isSwitching)
        {
            return;
        }

        if (coordinator == null)
        {
            isSwitching = false;
            currentSwitchTxId = -1;
            NotifyEquipmentListeners();
            CompletePendingStorageSwitch(false);
            return;
        }

        if (coordinator.HasActiveWeaponAction || coordinator.HasPendingWeaponSwitch || coordinator.WaitingForWeaponExit)
        {
            return;
        }

        isSwitching = false;
        currentSwitchTxId = -1;
        NotifyEquipmentListeners();
        CompletePendingStorageSwitch(false);
    }

    // 新管线武器动作中断
    private void OnWeaponActionInterrupted(AnimationActionTransaction tx)
    {
        if (!controller.NewPipelineValid)
        {
            return;
        }

        if (!tx.isWeaponSwitch)
        {
            return;
        }

        if (tx.transactionId != currentSwitchTxId)
        {
            return;
        }

        hasPendingSlashQuickSelectWeapon = false;
        isSwitching = false;
        currentSwitchTxId = -1;
        if (tx.weaponActionType == WeaponActionType.KnifeHide && controller.currentWeapon == WeaponType.Knife && driver != null)
        {
            driver.SetKnifeMode(true);
        }
        NotifyEquipmentListeners();
        CompletePendingStorageSwitch(false);
    }

    /// <summary>
    /// 为寄存当前武器请求一次完整的收枪、业务提交和拔枪事务。
    /// 游戏暂停时仅让角色动画器使用非缩放时间，事务结束后恢复原模式。
    /// </summary>
    public bool TrySwitchAwayForStorage(WeaponType weaponToStore, System.Action<bool> onCompleted)
    {
        EnsureReferences();
        if (controller == null || pendingStorageSwitchCompletion != null)
        {
            return false;
        }

        if (controller.currentWeapon != weaponToStore)
        {
            global::System.Action<bool> receiverValue19 = onCompleted;
            if (!global::System.Object.ReferenceEquals(receiverValue19, null))
            {
                receiverValue19.Invoke(true);
            }

            return true;
        }

        if (!TryGetOwnedFallbackWeapon(weaponToStore, out WeaponType /* 后备。 */ fallback))
        {
            return false;
        }

        pendingStorageSwitchCompletion = onCompleted;
        BeginUnscaledAnimatorForPausedMenu();
        if (SwitchTo(fallback))
        {
            return true;
        }

        CompletePendingStorageSwitch(false);
        return false;
    }

    /// <summary>当前背包中是否仍然拥有指定的正式枪械。</summary>
    public bool HasWeaponInInventory(WeaponType type)
    {
        string itemId = GetWeaponItemId(type);
        if (string.IsNullOrEmpty(itemId))
        {
            return false;
        }

        InventoryManager inventoryManager;
        if (InventoryManager.HasInstance)
        {
            inventoryManager = InventoryManager.Instance;
        }
        else
        {
            inventoryManager = null;
        }

        if (inventoryManager != null)
        {
            return inventoryManager.HasItem(itemId);
        }

        return GetWeapon(type) != null;
    }

    public bool HasUsableKnife()
    {
        InventoryManager inventoryManager;
        if (InventoryManager.HasInstance)
        {
            inventoryManager = InventoryManager.Instance;
        }
        else
        {
            inventoryManager = null;
        }

        return knife != null && (inventoryManager == null || inventoryManager.GetPreferredKnife() != null);
    }

    public void HandleKnifeBroken()
    {
        if (!isActiveAndEnabled || controller == null || coordinator == null || !coordinator.isActiveAndEnabled || coordinator.IsDead || controller.currentWeapon != WeaponType.Knife || HasUsableKnife())
        {
            return;
        }

        // 损坏通常发生在挥刀或格挡事务中；保留请求，等原事务真正释放后再审批。
        waitingBrokenRecoverKnife = true;
        AdvanceBrokenRecoverKnife();
    }

    private void AdvanceBrokenRecoverKnife()
    {
        if (!waitingBrokenRecoverKnife)
        {
            return;
        }

        if (controller == null || coordinator == null || !coordinator.isActiveAndEnabled || coordinator.IsDead || (controller.Health != null && controller.Health.IsDead) || controller.currentWeapon != WeaponType.Knife || HasUsableKnife())
        {
            waitingBrokenRecoverKnife = false;
            return;
        }

        if (isSwitching || coordinator.HasActiveWeaponAction || coordinator.HasActiveFullBodyAction || coordinator.WaitingForWeaponExit || coordinator.HasPendingWeaponSwitch)
        {
            return;
        }

        // 切换获准后仍保留请求，直到装备提交；受击打断收刀时可以在恢复后继续。
        if (TryGetOwnedFallbackWeapon(WeaponType.Knife, out WeaponType /* 后备。 */ fallback))
        {
            SwitchTo(fallback);
        }
    }

    bool TryGetOwnedFallbackWeapon(WeaponType excluded, out WeaponType fallback)
    {
        WeaponType[] supportedWeapons = brokenBackCandidateWeapon;
        for (int i = 0; i < supportedWeapons.Length; i++)
        {
            WeaponType candidate = supportedWeapons[i];
            if (candidate == excluded || !HasWeaponInInventory(candidate))
            {
                continue;
            }

            fallback = candidate;
            return true;
        }

        fallback = WeaponType.Pistol;
        return false;
    }

    string GetWeaponItemId(WeaponType type)
    {
        if (type == WeaponType.Pistol)
        {
            return "pistol";
        }
        else if (type == WeaponType.Rifle)
        {
            return "rifle";
        }
        else if (type == WeaponType.Shotgun)
        {
            return "shotgun";
        }
        else if (type == WeaponType.SpringfieldM1903)
        {
            return "springfield_m1903";
        }
        else if (type == WeaponType.Stingray)
        {
            return "stingray";
        }
        else if (type == WeaponType.RiotGun)
        {
            return "riot_gun";
        }
        else if (type == WeaponType.FragGrenade)
        {
            return "frag_grenade";
        }
        else if (type == WeaponType.HeavyGrenade)
        {
            return "heavy_grenade";
        }
        else if (type == WeaponType.FlashGrenade)
        {
            return "flash_grenade";
        }
        else if (type == WeaponType.Knife)
        {
            return "knife";
        }

        return null;
    }

    void BeginUnscaledAnimatorForPausedMenu()
    {
        if (animator == null || Time.timeScale > 0f || animatorUpdateModeOverridden)
        {
            return;
        }

        savedAnimatorUpdateMode = animator.updateMode;
        animator.updateMode = AnimatorUpdateMode.UnscaledTime;
        animatorUpdateModeOverridden = true;
    }

    void CompletePendingStorageSwitch(bool success)
    {
        if (animatorUpdateModeOverridden && animator != null)
        {
            animator.updateMode = savedAnimatorUpdateMode;
            animatorUpdateModeOverridden = false;
        }

        System.Action<bool> completion = pendingStorageSwitchCompletion;
        pendingStorageSwitchCompletion = null;
        global::System.Action<bool> receiverValue22 = completion;
        if (!global::System.Object.ReferenceEquals(receiverValue22, null))
        {
            receiverValue22.Invoke(success);
        }
    }

    public bool Fire()
    {
        EnsureReferences();
        if (coordinator == null || !coordinator.isActiveAndEnabled || controller == null || controller.Health == null || controller.Health.IsDead)
        {
            return false;
        }

        if (IsFireBlockedByWeaponAction || controller.IsFirearmStanceBlocked
            || driver != null && (driver.NativeCqbrBlocksFire || driver.NativeW870BlocksFire || driver.NativeW870ReloadActive
                || driver.IsNativeW870ReloadPlaying()))
        {
            return false;
        }

        WeaponBase weapon = GetCurrentWeapon();
        if (weapon == null)
        {
            return false;
        }

        var cam = controller.playerCamera;
        if (cam == null)
        {
            return false;
        }

        float range;
        if (weapon.data != null)
        {
            range = weapon.data.range;
        }
        else
        {
            range = 100f;
        }

        // 让准星和枪口射线使用同一帧的敌人部位碰撞体。
        Physics.SyncTransforms();
        Vector3 aimPoint;
        if (controller.CameraController != null)
        {
            aimPoint = controller.CameraController.ResolveAimPoint(range);
        }
        else
        {
            aimPoint = cam.transform.position + cam.transform.forward * range;
        }

        bool fired = weapon.FireAt(aimPoint);
        if (fired)
        {
            NotifyCurrentAmmoChanged(weapon);
        }

        return fired;
    }

    public WeaponBase GetCurrentWeapon()
    {
        return GetWeapon(CurrentEquipment);
    }

    public WeaponBase GetWeapon(WeaponType weaponType)
    {
        if (weaponType == WeaponType.Pistol)
        {
            return pistol;
        }
        else if (weaponType == WeaponType.Rifle)
        {
            return rifle;
        }
        else if (weaponType == WeaponType.Shotgun)
        {
            return shotgun;
        }
        else if (weaponType == WeaponType.SpringfieldM1903)
        {
            return springfield;
        }
        else if (weaponType == WeaponType.RiotGun)
        {
            return riotGun;
        }
        else if (weaponType == WeaponType.Stingray)
        {
            return stingray;
        }
        else if (weaponType == WeaponType.Knife)
        {
            return knife;
        }

        if (ProjectileBase.IsThrowable(weaponType))
        {
            return null;
        }

        return pistol;
    }

    public void ForceSyncCurrentWeapon(WeaponType type, bool notify)
    {
        if (!IsSupportedWeapon(type))
        {
            return;
        }

        EnsureReferences();
        bool weaponChanged = controller != null && controller.currentWeapon != type;
        if (controller != null)
        {
            RuntimeModule.CommitEquipment(type);
        }

        global::LeonWeaponVisualController receiverValue25 = weaponVisualController;
        if (!global::System.Object.ReferenceEquals(receiverValue25, null))
        {
            receiverValue25.SetEquippedWeapon(type);
        }

        global::LeonAnimRig receiverValue26 = animRig;
        if (!global::System.Object.ReferenceEquals(receiverValue26, null))
        {
            receiverValue26.SetWeapon(type);
        }

        if (driver != null)
        {
            driver.SetKnifeMode(type == WeaponType.Knife);
            if (IsGunWeapon(type) || ProjectileBase.IsThrowable(type))
            {
                driver.SetWeaponType(type);
            }
        }

        if (!notify)
        {
            return;
        }

        NotifyEquipmentListeners();
        if (!weaponChanged)
        {
            return;
        }

        NotifyCurrentAmmoChanged(GetCurrentWeapon());
    }

    public void CompleteReload()
    {
        // 分支选出的动作协调组件的当前武器事务编号。
        int selectedValue29;
        if (coordinator != null)
        {
            selectedValue29 = coordinator.CurrentWeaponTransactionId;
        }
        else
        {
            selectedValue29 = -1;
        }

        CompleteReload(selectedValue29);
    }

    public void CompleteReload(int transactionId)
    {
        var weapon = GetCurrentWeapon();
        if (weapon == null)
        {
            return;
        }

        WeaponType wt = controller.currentWeapon;
        int toLoad = weapon.CommitReload(transactionId, GetReserveAmmo(wt), false, /* 中文含义：大小。 */ amount => ConsumeReserveAmmo(wt, amount));
        if (toLoad > 0)
        {
            NotifyCurrentAmmoChanged(weapon);
        }
    }

    public bool CanLoadOneRoundFromReserve(WeaponType weaponType)
    {
        WeaponBase weapon = GetWeapon(weaponType);
        if (weapon == null || weapon.data == null)
        {
            return false;
        }

        return weapon.currentAmmo < weapon.MagazineCapacity && GetReserveAmmo(weaponType) > 0;
    }

    public bool LoadOneRoundFromReserve(WeaponType weaponType)
    {
        global::WeaponType argumentValue31 = weaponType;
        // 分支选出的动作协调组件的当前武器事务编号。
        int selectedValue30;
        if (coordinator != null)
        {
            selectedValue30 = coordinator.CurrentWeaponTransactionId;
        }
        else
        {
            selectedValue30 = -1;
        }

        return LoadOneRoundFromReserve(argumentValue31, selectedValue30);
    }

    public bool LoadOneRoundFromReserve(WeaponType weaponType, int transactionId)
    {
        if (!CanLoadOneRoundFromReserve(weaponType))
        {
            return false;
        }

        WeaponBase weapon = GetWeapon(weaponType);
        int loaded = weapon.CommitReload(transactionId, GetReserveAmmo(weaponType), true, /* 中文含义：大小。 */ amount => ConsumeReserveAmmo(weaponType, amount));
        if (loaded == 0)
        {
            return false;
        }

        NotifyCurrentAmmoChanged(weapon);
        if (weaponType == WeaponType.SpringfieldM1903 && weapon.WeaponAudioRef != null)
        {
            weapon.WeaponAudioRef.PlayActionMarker(VisualMarker.MagazineAttached);
        }
        else if (weaponType == WeaponType.Shotgun && weapon.WeaponAudioRef != null)
        {
            bool hasSourceCue = driver != null && driver.NativeW870ReloadActive
                && TryGetComponent<NativeActionAudio>(out var nativeAudio) && nativeAudio.isActiveAndEnabled && nativeAudio.w870InsertMarkers;
            if (!hasSourceCue)
            {
                weapon.WeaponAudioRef.PlayActionMarker(VisualMarker.MagazineAttached);
            }
        }

        return true;
    }

    public void CancelReload(WeaponType weaponType)
    {
        WeaponBase weapon = GetWeapon(weaponType);
        if (weapon != null)
        {
            weapon.CancelReload();
        }
    }

    private void NotifyCurrentAmmoChanged(WeaponBase weapon)
    {
        if (weapon == null || weapon.data == null || controller == null)
        {
            return;
        }

        WeaponType weaponType = weapon.data.weaponType;
        int magazineSize = weapon.MagazineCapacity;
        global::System.Action<global::WeaponType, int, int> receiverValue32 = OnCurrentAmmoChanged;
        if (!global::System.Object.ReferenceEquals(receiverValue32, null))
        {
            receiverValue32.Invoke(weaponType, weapon.currentAmmo, magazineSize);
        }

        if (weaponType == WeaponType.Knife)
        {
            return;
        }

        if (controller.currentWeapon != weaponType)
        {
            return;
        }

        if (weapon.currentAmmo > reloadWarningAmmo)
        {
            return;
        }

        global::System.Action<global::WeaponType, int, int> receiverValue33 = OnCurrentWeaponLowAmmo;
        if (!global::System.Object.ReferenceEquals(receiverValue33, null))
        {
            receiverValue33.Invoke(weaponType, weapon.currentAmmo, magazineSize);
        }
    }

    public void StartReload()
    {
        var weapon = GetCurrentWeapon();
        if (weapon == null)
        {
            return;
        }

        if (weapon.isReloading || weapon.currentAmmo >= weapon.MagazineCapacity)
        {
            return;
        }

        if (GetReserveAmmo(controller.currentWeapon) <= 0)
        {
            return;
        }

        if (weapon.BeginReload(coordinator.CurrentWeaponTransactionId))
        {
            global::WeaponAudio receiverValue34 = weapon.WeaponAudioRef;
            if (receiverValue34 != null && !receiverValue34.UsesStagedReload)
            {
                receiverValue34.PlayReload();
            }
        }
    }

    public bool CanReload()
    {
        var weapon = GetCurrentWeapon();
        if (weapon == null)
        {
            return false;
        }

        return weapon.currentAmmo < weapon.MagazineCapacity && GetReserveAmmo(controller.currentWeapon) > 0;
    }

    public int GetReserveAmmo(WeaponType weapon)
    {
        if (InventoryManager.HasInstance)
        {
            string itemId = null;
            if (weapon == WeaponType.Pistol)
            {
                itemId = "pistol_ammo";
            }
            else if (weapon == WeaponType.Rifle || weapon == WeaponType.SpringfieldM1903 || weapon == WeaponType.Stingray)
            {
                itemId = "rifle_ammo";
            }
            else if (weapon == WeaponType.Shotgun || weapon == WeaponType.RiotGun)
            {
                itemId = "shotgun_ammo";
            }

            if (itemId != null)
            {
                return InventoryManager.Instance.GetItemCount(itemId);
            }
        }

        if (weapon == WeaponType.Pistol)
        {
            return pistolReserveAmmo;
        }
        else if (weapon == WeaponType.Rifle || weapon == WeaponType.SpringfieldM1903 || weapon == WeaponType.Stingray)
        {
            return rifleReserveAmmo;
        }
        else if (weapon == WeaponType.Shotgun || weapon == WeaponType.RiotGun)
        {
            return shotgunReserveAmmo;
        }

        return 0;
    }

    public void AddReserveAmmo(WeaponType weapon, int amount)
    {
        if (weapon != WeaponType.Knife)
        {
            RuntimeModule.IncreaseCompatibleReserveAmmo(weapon, amount);
        }
    }

    public void ConsumeReserveAmmo(WeaponType weapon, int amount)
    {
        if (InventoryManager.HasInstance)
        {
            string itemId = null;
            if (weapon == WeaponType.Pistol)
            {
                itemId = "pistol_ammo";
            }
            else if (weapon == WeaponType.Rifle || weapon == WeaponType.SpringfieldM1903 || weapon == WeaponType.Stingray)
            {
                itemId = "rifle_ammo";
            }
            else if (weapon == WeaponType.Shotgun || weapon == WeaponType.RiotGun)
            {
                itemId = "shotgun_ammo";
            }

            if (itemId != null)
            {
                InventoryManager.Instance.RemoveItem(itemId, amount);
                return;
            }
        }

        if (weapon != WeaponType.Knife)
        {
            RuntimeModule.ConsumptionCompatibleReserveAmmo(weapon, amount);
        }
    }

    private static bool IsGunWeapon(WeaponType type)
    {
        return type == WeaponType.Pistol
            || type == WeaponType.Rifle
            || type == WeaponType.Shotgun
            || type == WeaponType.SpringfieldM1903
            || type == WeaponType.Stingray
            || type == WeaponType.RiotGun;
    }

    private static bool IsSupportedWeapon(WeaponType type)
    {
        return IsGunWeapon(type) || type == WeaponType.Knife || ProjectileBase.IsThrowable(type);
    }

    private static Transform FindChildByName(Transform root, string childName)
    {
        if (root == null || string.IsNullOrEmpty(childName))
        {
            return null;
        }

        Transform[] children = root.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < children.Length; i++)
        {
            if (children[i].name == childName)
            {
                return children[i];
            }
        }

        return null;
    }

    public int GetCurrentAmmo()
    {
        global::WeaponBase receiverValue35 = GetCurrentWeapon();
        // 空值判断前缓存的接收者值35的当前弹匣弹量。
        int? availableValue37;
        if (!global::System.Object.ReferenceEquals(receiverValue35, null))
        {
            availableValue37 = receiverValue35.currentAmmo;
        }
        else
        {
            availableValue37 = default;
        }

        if (availableValue37.HasValue)
        {
            return availableValue37.Value;
        }
        else
        {
            return 0;
        }
    }

    public int GetMaxAmmo()
    {
        WeaponBase weapon = GetCurrentWeapon();
        if (weapon == null)
        {
            return 0;
        }
        return weapon.MagazineCapacity;
    }

    internal void RestoreStoryMagazines()
    {
        if (riotGun != null)
        {
            riotGun.RestoreStoryMagazine();
        }
        if (stingray != null)
        {
            stingray.RestoreStoryMagazine();
        }
        if (pistol != null)
        {
            pistol.RestoreStoryMagazine();
        }
        if (shotgun != null)
        {
            shotgun.RestoreStoryMagazine();
        }
        if (springfield != null)
        {
            springfield.RestoreStoryMagazine();
        }
        if (rifle != null)
        {
            rifle.RestoreStoryMagazine();
        }
    }

    private readonly System.Collections.Generic.Dictionary<string, WeaponBase> externalWeapons =
        new System.Collections.Generic.Dictionary<string, WeaponBase>(System.StringComparer.Ordinal);
    private readonly System.Collections.Generic.Dictionary<GameArchitecture.WeaponAttachmentSlotKind, GameArchitecture.IWeaponAttachment> equippedAttachments =
        new System.Collections.Generic.Dictionary<GameArchitecture.WeaponAttachmentSlotKind, GameArchitecture.IWeaponAttachment>();

    public bool RegisterExternalWeapon(string weaponId, WeaponBase weaponInstance)
    {
        if (string.IsNullOrWhiteSpace(weaponId) || weaponInstance == null)
        {
            return false;
        }

        externalWeapons[weaponId] = weaponInstance;
        return true;
    }

    public bool TryGetExternalWeapon(string weaponId, out WeaponBase weaponInstance)
    {
        if (string.IsNullOrWhiteSpace(weaponId))
        {
            weaponInstance = null;
            return false;
        }

        return externalWeapons.TryGetValue(weaponId, out weaponInstance);
    }

    public bool EquipAttachment(GameArchitecture.IWeaponAttachment attachment)
    {
        if (attachment == null || attachment.SlotKind == GameArchitecture.WeaponAttachmentSlotKind.None)
        {
            return false;
        }

        equippedAttachments[attachment.SlotKind] = attachment;
        return true;
    }

    public bool UnequipAttachment(GameArchitecture.WeaponAttachmentSlotKind slotKind)
    {
        return equippedAttachments.Remove(slotKind);
    }

    public bool HasAttachment(GameArchitecture.WeaponAttachmentSlotKind slotKind)
    {
        return equippedAttachments.ContainsKey(slotKind);
    }

    public WeaponAimStyle ResolveEffectiveAimStyle(WeaponData weaponData)
    {
        if (weaponData == null)
        {
            return WeaponAimStyle.OverShoulder;
        }

        bool supportsOpticScope = weaponData.weaponType == WeaponType.SpringfieldM1903
            || weaponData.weaponType == WeaponType.Stingray
            || weaponData.weaponType == WeaponType.Rifle;
        if (supportsOpticScope)
        {
            if (!InventoryManager.HasInstance && HasAttachment(GameArchitecture.WeaponAttachmentSlotKind.OpticScope))
            {
                return WeaponAimStyle.ScopeAds;
            }

            if (InventoryManager.Instance != null
                && InventoryManager.Instance.HasWeaponWithAttachedScope(weaponData.weaponType))
            {
                return WeaponAimStyle.ScopeAds;
            }

            return WeaponAimStyle.IronSightAds;
        }

        if (weaponData.defaultAimStyle == WeaponAimStyle.OverShoulder)
        {
            return WeaponAimStyle.OverShoulder;
        }

        return weaponData.defaultAimStyle;
    }
}
