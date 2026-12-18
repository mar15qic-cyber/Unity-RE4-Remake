using UnityEngine;
using System;

/// <summary>
/// 正式武器视觉控制者。
/// 唯一负责手枪、手持步枪和背部步枪视觉对象显隐的正式组件。
/// 不修改WeaponType、Animator参数、IK权重或弹药。
/// 通过订阅Coordinator的视觉标记事件驱动显隐时序。
/// </summary>
public partial class LeonWeaponVisualController : MonoBehaviour
{
    private KnifeCombatConfiguration combatKnifeConfiguration;
    private Transform combatBladeBase, combatRightHand;
    private Vector3 combatKnifeOriginalPosition, combatKnifeHandInnerPosition;
    private Quaternion combatKnifeOriginalRotation, combatKnifeHandInnerRotation;
    private float combatGripPoseWeight, combatGripPoseTarget, combatGripPoseBlend = .08f;
    private Transform[] combatFingerBone;
    public void ApplyKnifeGripAfterPose()
    {
        if (combatKnifeConfiguration == null || combatBladeBase == null || combatRightHand == null || assassinationKnifePoseActive)
        {
            return;
        }

        Vector3 position = combatKnifeConfiguration.combinedGripCenter + combatKnifeConfiguration.combinedRotation * (combatKnifeHandInnerPosition - combatKnifeConfiguration.originalGripCenter);
        combatBladeBase.position = combatRightHand.TransformPoint(Vector3.Lerp(combatKnifeHandInnerPosition, position, combatGripPoseWeight));
        combatBladeBase.rotation = combatRightHand.rotation * Quaternion.Slerp(combatKnifeHandInnerRotation, combatKnifeConfiguration.combinedRotation * combatKnifeHandInnerRotation, combatGripPoseWeight);
    }

    public void SetCombatKnifeGripPose(KnifeCombatConfiguration configuration, bool originalGripPose, float blend)
    {
        if (combatBladeBase == null || combatRightHand == null)
        {
            return;
        }

        combatKnifeConfiguration = configuration;
        if (originalGripPose)
        {
            combatGripPoseTarget = 0f;
        }
        else
        {
            combatGripPoseTarget = 1f;
        }

        combatGripPoseBlend = Mathf.Max(.001f, blend);
    }

    public void EndCombatKnifeGripPose()
    {
        combatKnifeConfiguration = null;
        combatGripPoseWeight = combatGripPoseTarget = 0;
        if (combatBladeBase != null)
        {
            combatBladeBase.localPosition = combatKnifeOriginalPosition;
            combatBladeBase.localRotation = combatKnifeOriginalRotation;
        }
    }

    private void UpdateCombatKnifeGripPose()
    {
        if (combatKnifeConfiguration == null || combatBladeBase == null || combatRightHand == null || assassinationKnifePoseActive)
        {
            return;
        }

        combatGripPoseWeight = Mathf.MoveTowards(combatGripPoseWeight, combatGripPoseTarget, Time.deltaTime / combatGripPoseBlend);
        var positionValue = combatKnifeConfiguration.combinedGripCenter + combatKnifeConfiguration.combinedRotation * (combatKnifeHandInnerPosition - combatKnifeConfiguration.originalGripCenter);
        combatBladeBase.position = combatRightHand.TransformPoint(Vector3.Lerp(combatKnifeHandInnerPosition, positionValue, combatGripPoseWeight));
        combatBladeBase.rotation = combatRightHand.rotation * Quaternion.Slerp(combatKnifeHandInnerRotation, combatKnifeConfiguration.combinedRotation * combatKnifeHandInnerRotation, combatGripPoseWeight);
        if (combatFingerBone != null && combatKnifeConfiguration.fingerBoneName != null && combatKnifeConfiguration.fingerBoneRotation != null)
        {
            foreach (var bone in combatFingerBone)
            {
                for (int index = 0; index < combatKnifeConfiguration.fingerBoneName.Length && index < combatKnifeConfiguration.fingerBoneRotation.Length; index++)
                {
                    if (bone.name == combatKnifeConfiguration.fingerBoneName[index])
                    {
                        bone.localRotation = Quaternion.Slerp(bone.localRotation, combatKnifeConfiguration.fingerBoneRotation[index], combatGripPoseWeight);
                        break;
                    }
                }
            }
        }
    }

    /// <summary>当前玩家动画动作协调器。</summary>
    [Header("组件引用")]
    [SerializeField]
    private LeonAnimationActionCoordinator coordinator;
    [SerializeField]
    private LeonController controller;
    /// <summary>纯视觉对象（SetActive控制）。</summary>
    [Header("手枪视觉绑定")]
    [Tooltip("纯视觉对象（SetActive控制）")]
    [SerializeField]
    private GameObject[] pistolVisualObjects;
    /// <summary>手枪视觉表现渲染器集合。Renderer（enabled控制，与必要组件共享GameObject）。</summary>
    [Tooltip("Renderer（enabled控制，与必要组件共享GameObject）")]
    [SerializeField]
    private Renderer[] pistolVisualRenderers;
    /// <summary>纯视觉对象（SetActive控制）。</summary>
    [Header("步枪视觉绑定")]
    [Tooltip("纯视觉对象（SetActive控制）")]
    [SerializeField]
    private GameObject[] rifleVisualObjects;
    /// <summary>步枪视觉表现渲染器集合。Renderer（enabled控制，与必要组件共享GameObject）。</summary>
    [Tooltip("Renderer（enabled控制，与必要组件共享GameObject）")]
    [SerializeField]
    private Renderer[] rifleVisualRenderers;
    /// <summary>纯视觉对象（SetActive控制）。</summary>
    [Header("霰弹枪视觉绑定")]
    [Tooltip("纯视觉对象（SetActive控制）")]
    [SerializeField]
    private GameObject[] shotgunVisualObjects;
    /// <summary>霰弹枪视觉表现渲染器集合。Renderer（enabled控制，与必要组件共享GameObject）。</summary>
    [Tooltip("Renderer（enabled控制，与必要组件共享GameObject）")]
    [SerializeField]
    private Renderer[] shotgunVisualRenderers;
    [Header("春田步枪视觉绑定")]
    [Tooltip("纯视觉对象（SetActive控制）")]
    [SerializeField]
    private GameObject[] springfieldVisualObjects;
    [Tooltip("春田步枪手持渲染器集合（独立于 CQBR 与 W870）")]
    [SerializeField]
    private Renderer[] springfieldVisualRenderers;
    [Tooltip("春田步枪背部背枪渲染器集合（收枪切手枪/小刀时独立显示）")]
    [SerializeField]
    private Renderer[] springfieldBackRenderers;
    /// <summary>背部步枪Renderer（enabled控制）。</summary>
    [Header("背部步枪视觉绑定")]
    [Tooltip("背部步枪Renderer（enabled控制）")]
    [SerializeField]
    private Renderer[] rifleBackRenderers;
    /// <summary>背部霰弹枪Renderer（enabled控制）。</summary>
    [Header("背部霰弹枪视觉绑定")]
    [Tooltip("背部霰弹枪Renderer（enabled控制）")]
    [SerializeField]
    private Renderer[] shotgunBackRenderers;
    /// <summary>手持手枪时隐藏，切换到其他枪械时显示。</summary>
    [Header("腰间待机手枪视觉绑定")]
    [Tooltip("手持手枪时隐藏，切换到其他枪械时显示")]
    public Renderer[] holsteredPistolRenderers;
    [Header("小刀视觉绑定")]
    [Tooltip("小刀纯视觉对象")]
    [SerializeField]
    private GameObject[] knifeVisualObjects;
    [Tooltip("小刀渲染器")]
    [SerializeField]
    private Renderer[] knifeVisualRenderers;
    /// <summary>掏刀动作进行到此比例后显示小刀。</summary>
    [Header("小刀显隐时机")]
    [Tooltip("掏刀动作进行到此比例后显示小刀")]
    [Range(0f, 0.8f)]
    [SerializeField]
    private float knifeTakeRevealNormalizedTime = 0.12f;
    /// <summary>收刀动作进行到此比例后隐藏小刀。</summary>
    [Tooltip("收刀动作进行到此比例后隐藏小刀")]
    [Range(0.2f, 1f)]
    [SerializeField]
    private float knifeHideConcealNormalizedTime = 0.52f;
    /// <summary>留空时从小刀视觉绑定查找。整把刀的公共视觉根节点，必须位于右手骨骼下；留空时从小刀视觉绑定查找。</summary>
    [Header("暗杀专用刀姿态")]
    [Tooltip("整把刀的公共视觉根节点，必须位于右手骨骼下；留空时从小刀视觉绑定查找")]
    public Transform assassinationKnifePoseRoot;
    /// <summary>刀柄握持中心在公共视觉根节点中的局部坐标。</summary>
    [Tooltip("刀柄握持中心在公共视觉根节点中的局部坐标")]
    public Vector3 assassinationKnifeGripLocalPosition = new Vector3(0.60403f, -1.3868f, 0.0044f);
    /// <summary>刀柄握持中心在右手骨骼中的局部坐标。</summary>
    [Tooltip("刀柄握持中心在右手骨骼中的局部坐标")]
    public Vector3 assassinationKnifeHandGripLocalPosition = new Vector3(0.01556f, 0.07819f, 0.02582f);
    /// <summary>整把刀相对右手的刺杀旋转，刀刃朝向喉部。</summary>
    [Tooltip("整把刀相对右手的刺杀旋转，刀刃朝向喉部")]
    public Vector3 assassinationKnifeHandLocalEulerAngles = new Vector3(0f, 85.42607f, 78.72514f);
    private Transform assassinationRightHand;
    /// <summary>生效暗杀小刀姿态根节点。</summary>
    private Transform activeAssassinationKnifePoseRoot;
    private Vector3 assassinationKnifeOriginalPosition;
    private Quaternion assassinationKnifeOriginalRotation;
    private bool assassinationKnifePoseActive;
    /// <summary>尚未切换过长枪时，背部默认显示的武器。</summary>
    [Header("背部长枪互斥状态")]
    [Tooltip("尚未切换过长枪时，背部默认显示的武器")]
    [SerializeField]
    private WeaponType defaultBackLongGun = WeaponType.Shotgun;
    [SerializeField]
    private WeaponType backLongGun = WeaponType.Shotgun;
    [Header("状态")]
    [SerializeField]
    private WeaponType currentWeapon = WeaponType.Pistol;
    /// <summary>当前视觉表现动作事务编号。</summary>
    private int currentVisualTxId = -1;
    /// <summary>已隐藏依据配对动作会话编号。</summary>
    private int hiddenByQTESessionId = -1;
    private bool eventsBound;
    private InventoryManager inventoryManager;
    private bool inventoryEventsBound;
    private ItemData presentedKnife;
    private GameObject spareKnifeVisual;
    private GameObject loadedSparePrefab;
    private Renderer[] bladeRenderers;
    private Transform spareKnifeMount;

    internal void SetKnifeAppearance(GridItem item)
    {
        presentedKnife = null;
        if (item != null)
        {
            presentedKnife = item.item;
        }
    }

    private void UpdateSpareKnifeAppearance(Transform mount, bool visible, Vector3 bladeStart, Vector3 bladeEnd)
    {
        GameObject model = null;
        if (visible && presentedKnife != null &&
            (presentedKnife.itemId == InventoryManager.KitchenKnifeId || presentedKnife.itemId == InventoryManager.BootKnifeId))
        {
            model = presentedKnife.worldModelPrefab;
        }

        if (spareKnifeMount != mount || loadedSparePrefab != model)
        {
            if (spareKnifeVisual != null)
            {
                spareKnifeVisual.SetActive(false);
                Destroy(spareKnifeVisual);
                spareKnifeVisual = null;
            }
            if (bladeRenderers != null)
            {
                foreach (Renderer mesh in bladeRenderers)
                {
                    if (mesh != null)
                    {
                        mesh.enabled = true;
                    }
                }
            }
            spareKnifeMount = mount;
            loadedSparePrefab = model;
            bladeRenderers = null;
            if (mount != null && model != null)
            {
                bladeRenderers = mount.GetComponentsInChildren<Renderer>(true);
                spareKnifeVisual = Instantiate(model, mount, false);
                Vector3 bladeAxis = bladeEnd - bladeStart;
                if (bladeAxis.sqrMagnitude > .00001f)
                {
                    Quaternion localRotation = Quaternion.FromToRotation(Vector3.forward, bladeAxis.normalized);
                    float scale = bladeAxis.magnitude / .183f;
                    spareKnifeVisual.transform.localRotation = localRotation;
                    spareKnifeVisual.transform.localScale = Vector3.one * scale;
                    spareKnifeVisual.transform.localPosition = bladeStart - localRotation * (Vector3.forward * (.076f * scale));
                }
            }
        }
        if (spareKnifeVisual != null && bladeRenderers != null)
        {
            foreach (Renderer mesh in bladeRenderers)
            {
                if (mesh != null)
                {
                    mesh.enabled = false;
                }
            }
        }
    }

    private bool knifeModeVisible;
    private bool nativePistolHolsterBound;
    internal bool IsCombatKnifeVisible => knifeModeVisible;
    private bool backLongGunInitialized;
    private int knifeTimingTxId = -1;
    private WeaponActionType knifeTimingAction = WeaponActionType.None;
    private bool knifeTimingApplied;
    private bool springfieldWaitingForContact;
    [SerializeField] private Transform fragHeld;
    [SerializeField] private Transform heavyHeld;
    [SerializeField] private Transform flashHeld;

    internal void SetHeldThrowableVisible(WeaponType weapon, bool visible)
    {
        Transform held = GetWeaponVisualRoot(weapon);
        if (ProjectileBase.IsThrowable(weapon) && held != null)
        {
            held.gameObject.SetActive(visible);
        }
    }
    public WeaponType CurrentEquippedWeapon => currentWeapon;

    public Transform GetWeaponVisualRoot(WeaponType weapon)
    {
        switch (weapon)
        {
            case WeaponType.Pistol:
                return FindCommonVisualRoot(pistolVisualObjects, pistolVisualRenderers);
            case WeaponType.Rifle:
                return FindCommonVisualRoot(rifleVisualObjects, rifleVisualRenderers);
            case WeaponType.Shotgun:
                return FindCommonVisualRoot(shotgunVisualObjects, shotgunVisualRenderers);
            case WeaponType.SpringfieldM1903:
                return FindCommonVisualRoot(springfieldVisualObjects, springfieldVisualRenderers);
            case WeaponType.RiotGun:
            case WeaponType.Stingray:
                if (TryGetComponent(out LeonWeaponHandler holder))
                {
                    WeaponBase held = holder.GetWeapon(weapon);
                    if (held != null && held.VisualModel != null)
                    {
                        return held.VisualModel.transform;
                    }
                }
                return null;
            case WeaponType.FragGrenade:
                return fragHeld;
            case WeaponType.HeavyGrenade:
                return heavyHeld;
            case WeaponType.FlashGrenade:
                return flashHeld;
            case WeaponType.Knife:
                return FindCommonVisualRoot(knifeVisualObjects, knifeVisualRenderers);
            default:
                return null;
        }
    }

    private static Transform FindCommonVisualRoot(GameObject[] objects, Renderer[] renderers)
    {
        Transform common = null;
        if (objects != null)
        {
            foreach (GameObject visualObject in objects)
            {
                if (visualObject == null)
                {
                    continue;
                }

                if (common == null)
                {
                    common = visualObject.transform;
                }
                else
                {
                    common = FindCommonAncestor(common, visualObject.transform);
                }
            }
        }

        if (renderers != null)
        {
            foreach (Renderer visualRenderer in renderers)
            {
                if (visualRenderer == null)
                {
                    continue;
                }

                if (common == null)
                {
                    common = visualRenderer.transform;
                }
                else
                {
                    common = FindCommonAncestor(common, visualRenderer.transform);
                }
            }
        }

        return common;
    }

    private static Transform FindCommonAncestor(Transform first, Transform second)
    {
        if (first == null || second == null)
        {
            return null;
        }

        Transform candidate = first;
        while (candidate != null)
        {
            if (second == candidate || second.IsChildOf(candidate))
            {
                return candidate;
            }

            candidate = candidate.parent;
        }

        return null;
    }

    void Start()
    {
        if (controller == null)
        {
            controller = GetComponent<LeonController>();
        }

        if (coordinator == null)
        {
            coordinator = GetComponent<LeonAnimationActionCoordinator>();
        }

        if (inventoryManager == null)
        {
            inventoryManager = InventoryManager.Instance;
        }

        Animator animator = GetComponent<Animator>();
        assassinationRightHand = AnimatorBoneBindings.Resolve(animator, HumanBodyBones.RightHand);

        combatRightHand = assassinationRightHand;
        if (combatRightHand != null)
        {
            combatFingerBone = combatRightHand.GetComponentsInChildren<Transform>(true);
        }

        combatBladeBase = GetWeaponVisualRoot(WeaponType.Knife);
        if (combatBladeBase != null && combatRightHand != null)
        {
            combatKnifeOriginalPosition = combatBladeBase.localPosition;
            combatKnifeOriginalRotation = combatBladeBase.localRotation;
            combatKnifeHandInnerPosition = combatRightHand.InverseTransformPoint(combatBladeBase.position);
            combatKnifeHandInnerRotation = Quaternion.Inverse(combatRightHand.rotation) * combatBladeBase.rotation;
        }

        if (defaultBackLongGun == WeaponType.Rifle)
        {
            backLongGun = WeaponType.Rifle;
        }
        else
        {
            backLongGun = WeaponType.Shotgun;
        }

        backLongGunInitialized = false;
        BindCoordinatorEvents();
        BindInventoryEvents();
        BindDriverEvents();
        OnInventoryChanged();
    }

    void OnEnable()
    {
        BindCoordinatorEvents();
        BindInventoryEvents();
        BindDriverEvents();
    }

    void OnDisable()
    {
        springfieldWaitingForContact = false;
        EndNativePairKnife();
        EndCombatKnifeGripPose();
        EndAssassinationKnifePose();
        UnbindCoordinatorEvents();
        UnbindInventoryEvents();
        UnbindDriverEvents();
    }

    private LeonAnimatorDriver subscribedDriver;

    private void BindDriverEvents()
    {
        LeonAnimatorDriver driverComponent = GetComponent<LeonAnimatorDriver>();
        if (driverComponent == null || ReferenceEquals(subscribedDriver, driverComponent))
        {
            return;
        }

        UnbindDriverEvents();
        driverComponent.OnKnifePoseApplied += ApplyKnifeGripAfterPose;
        subscribedDriver = driverComponent;
    }

    private void UnbindDriverEvents()
    {
        if (subscribedDriver != null)
        {
            subscribedDriver.OnKnifePoseApplied -= ApplyKnifeGripAfterPose;
            subscribedDriver = null;
        }
    }

    private void BindCoordinatorEvents()
    {
        if (eventsBound || coordinator == null)
        {
            return;
        }

        coordinator.OnHolsterAnimationCompleted += OnHolsterCompleted;
        coordinator.OnEquipAnimationCompleted += OnEquipCompleted;
        coordinator.OnWeaponActionInterrupted += OnWeaponInterrupted;
        coordinator.OnWeaponActionProgress += OnWeaponActionProgress;
        coordinator.OnVisualMarker += OnVisualMarker;
        coordinator.OnQTEWeaponVisibilityRequested += OnQTEWeaponVisibilityRequested;
        eventsBound = true;
    }

    private void UnbindCoordinatorEvents()
    {
        if (!eventsBound)
        {
            return;
        }

        if (coordinator != null)
        {
            coordinator.OnHolsterAnimationCompleted -= OnHolsterCompleted;
            coordinator.OnEquipAnimationCompleted -= OnEquipCompleted;
            coordinator.OnWeaponActionInterrupted -= OnWeaponInterrupted;
            coordinator.OnWeaponActionProgress -= OnWeaponActionProgress;
            coordinator.OnVisualMarker -= OnVisualMarker;
            coordinator.OnQTEWeaponVisibilityRequested -= OnQTEWeaponVisibilityRequested;
        }

        eventsBound = false;
    }

    private void BindInventoryEvents()
    {
        if (inventoryEventsBound || inventoryManager == null)
        {
            return;
        }

        inventoryManager.OnInventoryChanged += OnInventoryChanged;
        inventoryEventsBound = true;
    }

    private void UnbindInventoryEvents()
    {
        if (!inventoryEventsBound)
        {
            return;
        }

        if (inventoryManager != null)
        {
            inventoryManager.OnInventoryChanged -= OnInventoryChanged;
        }

        inventoryEventsBound = false;
    }

    private bool CanProcessVisuals()
    {
        return controller != null && controller.NewPipelineValid;
    }

    /// <summary>初始化指定武器可见</summary>
    public void Initialize(WeaponType weapon)
    {
        if (!CanProcessVisuals())
        {
            return;
        }

        SetEquippedWeapon(weapon);
    }

    /// <summary>
    /// 设置常驻装备的视觉状态。小刀属于正式武器模式，不经过枪械收拔事务。
    /// </summary>
    public void SetEquippedWeapon(WeaponType weapon)
    {
        if (!CanProcessVisuals())
        {
            return;
        }

        currentWeapon = weapon;
        knifeModeVisible = weapon == WeaponType.Knife;
        SetWeaponVisible(WeaponType.Pistol, weapon == WeaponType.Pistol);
        SetWeaponVisible(WeaponType.Rifle, weapon == WeaponType.Rifle);
        SetWeaponVisible(WeaponType.Shotgun, weapon == WeaponType.Shotgun);
        SetWeaponVisible(WeaponType.SpringfieldM1903, weapon == WeaponType.SpringfieldM1903);
        SetWeaponVisible(WeaponType.RiotGun, weapon == WeaponType.RiotGun);
        SetWeaponVisible(WeaponType.Stingray, weapon == WeaponType.Stingray);
        SetHeldThrowableVisible(WeaponType.FragGrenade, weapon == WeaponType.FragGrenade);
        SetHeldThrowableVisible(WeaponType.HeavyGrenade, weapon == WeaponType.HeavyGrenade);
        SetHeldThrowableVisible(WeaponType.FlashGrenade, weapon == WeaponType.FlashGrenade);
        SetKnifeVisible(knifeModeVisible);
        RefreshHolsteredPistolVisual();
        RefreshBackLongGunVisuals();
    }

    /// <summary>
    /// 翻越期间隐藏当前手持武器，结束后按当前正式武器状态恢复。
    /// 不修改弹药、武器槽位或武器切换事务。
    /// </summary>
    public void SetTraversalWeaponVisible(bool visible)
    {
        if (!CanProcessVisuals())
        {
            return;
        }

        if (visible)
        {
            SetEquippedWeapon(controller.currentWeapon);
            return;
        }

        SetWeaponVisible(WeaponType.Pistol, false);
        SetWeaponVisible(WeaponType.Rifle, false);
        SetWeaponVisible(WeaponType.Shotgun, false);
        SetWeaponVisible(WeaponType.SpringfieldM1903, false);
        SetWeaponVisible(WeaponType.RiotGun, false);
        SetWeaponVisible(WeaponType.Stingray, false);
        SetHeldThrowableVisible(WeaponType.FragGrenade, false);
        SetHeldThrowableVisible(WeaponType.HeavyGrenade, false);
        SetHeldThrowableVisible(WeaponType.FlashGrenade, false);
        SetKnifeVisible(false);
    }

    /// <summary>
    /// 进入或退出临时持刀姿态。
    /// 不改变当前枪械类型、弹药或枪械切换事务。
    /// </summary>
    public void SetKnifeModeVisible(bool visible)
    {
        if (!CanProcessVisuals())
        {
            return;
        }

        knifeModeVisible = visible;
        SetKnifeVisible(visible);
        if (IsGunWeapon(currentWeapon))
        {
            SetWeaponVisible(currentWeapon, !visible && hiddenByQTESessionId < 0);
        }
        RefreshHolsteredPistolVisual();
        RefreshBackLongGunVisuals();
    }

    /// <summary>
    /// 以刀柄中心为锚点统一调整整把刀，保留配对动画对右手骨骼的控制。
    /// </summary>
    public void BeginAssassinationKnifePose()
    {
        if (!CanProcessVisuals() || assassinationKnifePoseActive || assassinationRightHand == null)
        {
            return;
        }

        Transform root;
        if (assassinationKnifePoseRoot != null)
        {
            root = assassinationKnifePoseRoot;
        }
        else
        {
            root = GetWeaponVisualRoot(WeaponType.Knife);
        }

        // 只接受右手下的视觉节点，避免错误绑定把旋转施加到角色骨骼。
        if (root == null || root == assassinationRightHand || !root.IsChildOf(assassinationRightHand))
        {
            return;
        }

        activeAssassinationKnifePoseRoot = root;
        assassinationKnifeOriginalPosition = root.localPosition;
        assassinationKnifeOriginalRotation = root.localRotation;
        assassinationKnifePoseActive = true;
        ApplyAssassinationKnifePose();
    }

    void LateUpdate()
    {
        UpdateCombatKnifeGripPose();
        if (assassinationKnifePoseActive)
        {
            ApplyAssassinationKnifePose();
        }
    }

    private void ApplyAssassinationKnifePose()
    {
        if (activeAssassinationKnifePoseRoot == null || assassinationRightHand == null)
        {
            return;
        }

        Transform root = activeAssassinationKnifePoseRoot;
        root.rotation = assassinationRightHand.rotation * Quaternion.Euler(assassinationKnifeHandLocalEulerAngles);
        // 先旋转，再补偿模型原点到刀柄中心的距离，保证刀柄始终留在掌心。
        root.position = assassinationRightHand.TransformPoint(assassinationKnifeHandGripLocalPosition) - root.TransformVector(assassinationKnifeGripLocalPosition);
    }

    /// <summary>
    /// 恢复暗杀前的局部位置和旋转，覆盖成功、失败、中断及组件禁用。
    /// </summary>
    public void EndAssassinationKnifePose()
    {
        if (!assassinationKnifePoseActive)
        {
            return;
        }

        if (activeAssassinationKnifePoseRoot != null)
        {
            activeAssassinationKnifePoseRoot.localPosition = assassinationKnifeOriginalPosition;
            activeAssassinationKnifePoseRoot.localRotation = assassinationKnifeOriginalRotation;
        }

        activeAssassinationKnifePoseRoot = null;
        assassinationKnifePoseActive = false;
    }

    /// <summary>
    /// 掏刀动作完成后，提交小刀的常驻可见状态。
    /// </summary>
    public void FinishKnifeEquip()
    {
        SetEquippedWeapon(WeaponType.Knife);
        currentVisualTxId = -1;
        ResetKnifeTiming();
    }

    /// <summary>
    /// 收刀动作结束后，为下一把枪的掏枪动画准备视觉状态。
    /// </summary>
    public void PrepareGunEquipAfterKnifeHide(WeaponType weapon)
    {
        if (!CanProcessVisuals())
        {
            return;
        }

        // 投掷物也经过收刀事务，拔出完成前保持隐藏，由同一事务显示正确的手模。
        if (!IsGunWeapon(weapon) && !ProjectileBase.IsThrowable(weapon))
        {
            return;
        }

        SetKnifeVisible(false);
        knifeModeVisible = false;
        currentWeapon = weapon;
        springfieldWaitingForContact = weapon == WeaponType.SpringfieldM1903;
        SetWeaponVisible(weapon, false);
        PrepareHolsteredPistolForEquip();
        RefreshBackLongGunVisuals();
        ResetKnifeTiming();
    }

    private bool TryBindOrValidateVisualTransaction(AnimationActionTransaction tx)
    {
        if (!tx.isWeaponSwitch)
        {
            return false;
        }

        if (tx.pendingWeaponType != WeaponType.Pistol
            && tx.pendingWeaponType != WeaponType.Rifle
            && tx.pendingWeaponType != WeaponType.Shotgun
            && tx.pendingWeaponType != WeaponType.RiotGun
            && tx.pendingWeaponType != WeaponType.Stingray
            && tx.pendingWeaponType != WeaponType.SpringfieldM1903
            && tx.pendingWeaponType != WeaponType.Knife
            && !ProjectileBase.IsThrowable(tx.pendingWeaponType))
        {
            return false;
        }

        if (currentVisualTxId == -1)
        {
            currentVisualTxId = tx.transactionId;
            return true;
        }

        if (currentVisualTxId == tx.transactionId)
        {
            return true;
        }

        // 事务编号单调递增；即使上一动作的退出通知被状态机切换吞掉，
        // 新事务也必须能够接管视觉，避免后续长枪循环全部被旧编号拒绝。
        if (tx.transactionId > currentVisualTxId)
        {
            springfieldWaitingForContact = false;
            currentVisualTxId = tx.transactionId;
            ResetKnifeTiming();
            return true;
        }

        return false;
    }

    private void OnHolsterCompleted(AnimationActionTransaction tx)
    {
        if (!CanProcessVisuals())
        {
            return;
        }

        if (!TryBindOrValidateVisualTransaction(tx))
        {
            return;
        }

        // 隐藏旧武器
        SetWeaponVisible(currentWeapon, false);
        // 更新当前武器为目标武器（视觉暂不显示）
        currentWeapon = tx.pendingWeaponType;
        if (currentWeapon == WeaponType.SpringfieldM1903)
        {
            springfieldWaitingForContact = true;
            RefreshBackLongGunVisuals();
        }
        PrepareHolsteredPistolForEquip();
        if (knifeModeVisible)
        {
            SetWeaponVisible(currentWeapon, false);
        }
    }

    private void OnEquipCompleted(AnimationActionTransaction tx)
    {
        if (!CanProcessVisuals())
        {
            return;
        }

        if (!TryBindOrValidateVisualTransaction(tx))
        {
            return;
        }

        springfieldWaitingForContact = false;
        // 兜底：确保新武器可见
        SetWeaponVisible(currentWeapon, !knifeModeVisible);
        RefreshHolsteredPistolVisual();
        // 兜底：背部长枪状态正确
        RefreshBackLongGunVisuals();
        currentVisualTxId = -1;
        ResetKnifeTiming();
    }

    private void OnWeaponInterrupted(AnimationActionTransaction tx)
    {
        if (!CanProcessVisuals())
        {
            return;
        }

        if (!TryBindOrValidateVisualTransaction(tx))
        {
            return;
        }

        springfieldWaitingForContact = false;
        if (ProjectileBase.IsThrowable(tx.sourceWeaponType) || ProjectileBase.IsThrowable(tx.pendingWeaponType))
        {
            SetEquippedWeapon(controller.currentWeapon);
        }
        else if (currentWeapon == WeaponType.Knife)
        {
            knifeModeVisible = true;
            SetKnifeVisible(true);
        }
        else
        {
            SetWeaponVisible(currentWeapon, !knifeModeVisible);
        }

        RefreshBackLongGunVisuals();
        RefreshHolsteredPistolVisual();
        currentVisualTxId = -1;
        ResetKnifeTiming();
    }

    private void OnWeaponActionProgress(AnimationActionTransaction tx, float normalizedTime)
    {
        if (!CanProcessVisuals() || !tx.isWeaponSwitch)
        {
            return;
        }

        if (tx.weaponActionType != WeaponActionType.KnifeTake && tx.weaponActionType != WeaponActionType.KnifeHide)
        {
            return;
        }

        if (!TryBindOrValidateVisualTransaction(tx))
        {
            return;
        }

        if (knifeTimingTxId != tx.transactionId || knifeTimingAction != tx.weaponActionType)
        {
            knifeTimingTxId = tx.transactionId;
            knifeTimingAction = tx.weaponActionType;
            knifeTimingApplied = false;
        }

        if (knifeTimingApplied)
        {
            return;
        }

        if (tx.weaponActionType == WeaponActionType.KnifeTake && normalizedTime >= knifeTakeRevealNormalizedTime)
        {
            knifeModeVisible = true;
            SetWeaponVisible(WeaponType.Pistol, false);
            SetWeaponVisible(WeaponType.Rifle, false);
            SetWeaponVisible(WeaponType.Shotgun, false);
            SetWeaponVisible(WeaponType.SpringfieldM1903, false);
            SetWeaponVisible(WeaponType.RiotGun, false);
            SetWeaponVisible(WeaponType.Stingray, false);
            SetKnifeVisible(true);
            knifeTimingApplied = true;
        }
        else if (tx.weaponActionType == WeaponActionType.KnifeHide)
        {
            float concealTime = knifeHideConcealNormalizedTime;
            if (TryGetComponent<LeonAnimatorDriver>(out var driver) && driver.SupportsNativeKnifeGait)
            {
                concealTime = LeonAnimatorDriver.NativeKnifeConcealFrame / (float)LeonAnimatorDriver.NativeKnifeHideFrames;
            }

            if (normalizedTime >= concealTime)
            {
                SetKnifeVisible(false);
                knifeModeVisible = false;
                knifeTimingApplied = true;
            }
        }
    }

    private void OnVisualMarker(AnimationActionTransaction tx, VisualMarker marker)
    {
        if (!CanProcessVisuals())
        {
            return;
        }

        if (!TryBindOrValidateVisualTransaction(tx))
        {
            return;
        }

        if (marker == VisualMarker.HolsterVisualCommit)
        {
            // 收枪视觉提交：隐藏当前武器
            SetWeaponVisible(currentWeapon, false);
            if (currentWeapon == WeaponType.Pistol)
            {
                SetHolsteredPistolVisible(true);
            }

            RefreshBackLongGunVisualsForHolsteredWeapon(currentWeapon, tx.pendingWeaponType);
        }
        else if (marker == VisualMarker.RifleBackHideBeforeReveal)
        {
            // 背部长枪在手持长枪显示前一帧隐藏
            if (tx.pendingWeaponType == WeaponType.Rifle)
            {
                SetBackRifleVisible(false);
            }
            else if (tx.pendingWeaponType == WeaponType.Shotgun)
            {
                SetBackShotgunVisible(false);
            }
        }
        else if (marker == VisualMarker.EquipVisualReveal)
        {
            if (tx.pendingWeaponType == WeaponType.SpringfieldM1903)
            {
                springfieldWaitingForContact = false;
            }
            // 拔枪视觉显示：显示新武器
            SetWeaponVisible(currentWeapon, true);
            if (currentWeapon == WeaponType.Pistol)
            {
                SetHolsteredPistolVisible(false);
            }
            RefreshBackLongGunVisuals();
        }
    }

    private void OnQTEWeaponVisibilityRequested(int sessionId, bool visible)
    {
        if (!CanProcessVisuals() || sessionId <= 0)
        {
            return;
        }

        if (!visible)
        {
            if (hiddenByQTESessionId != -1 && hiddenByQTESessionId != sessionId)
            {
                return;
            }

            hiddenByQTESessionId = sessionId;
            SetWeaponVisible(currentWeapon, false);
            return;
        }

        if (hiddenByQTESessionId != sessionId)
        {
            return;
        }

        hiddenByQTESessionId = -1;
        SetWeaponVisible(currentWeapon, !knifeModeVisible);
        RefreshBackLongGunVisuals();
    }

    private void OnInventoryChanged()
    {
        if (UsesNativePistolVisual && (coordinator == null || !coordinator.HasPendingWeaponSwitch))
        {
            RefreshHolsteredPistolVisual();
        }
        RefreshBackLongGunVisuals();
        RefreshOpticScopeVisuals();
    }

    private void RefreshOpticScopeVisuals()
    {
        if (inventoryManager == null)
        {
            return;
        }

        if (stingrayScopeNodes != null)
        {
            bool mounted = inventoryManager.HasWeaponWithAttachedScope(WeaponType.Stingray);
            foreach (Transform node in stingrayScopeNodes)
            {
                if (node.name == "IronSightMount")
                {
                    node.gameObject.SetActive(!mounted);
                }
                else
                {
                    node.gameObject.SetActive(mounted);
                }
            }
        }
        bool springfieldHasScope = inventoryManager.HasWeaponWithAttachedScope(WeaponType.SpringfieldM1903);
        bool rifleHasScope = inventoryManager.HasWeaponWithAttachedScope(WeaponType.Rifle);
        ApplyScopeNodesOnObjects(springfieldVisualObjects, springfieldHasScope);
        ApplyScopeNodesOnObjects(rifleVisualObjects, rifleHasScope);
        ApplyScopeNodesOnRenderers(springfieldBackRenderers, springfieldHasScope);
        ApplyScopeNodesOnRenderers(rifleBackRenderers, rifleHasScope);
    }

    private static void ApplyScopeNodesOnObjects(GameObject[] roots, bool hasScope)
    {
        if (roots == null)
        {
            return;
        }

        for (int i = 0; i < roots.Length; i++)
        {
            GameObject root = roots[i];
            if (root == null)
            {
                continue;
            }

            Transform[] nodes = root.GetComponentsInChildren<Transform>(true);
            for (int n = 0; n < nodes.Length; n++)
            {
                Transform node = nodes[n];
                if (node == null)
                {
                    continue;
                }

                string nodeName = node.name;
                if (nodeName == "OpticScopeMount"
                    || nodeName.StartsWith("Group_12_", System.StringComparison.Ordinal)
                    || nodeName.StartsWith("Group_15_", System.StringComparison.Ordinal))
                {
                    if (node.gameObject.activeSelf != hasScope)
                    {
                        node.gameObject.SetActive(hasScope);
                    }
                }
                else if (nodeName.StartsWith("Group_13_", System.StringComparison.Ordinal)
                    || nodeName.StartsWith("Group_14_", System.StringComparison.Ordinal))
                {
                    if (node.gameObject.activeSelf)
                    {
                        node.gameObject.SetActive(false);
                    }
                }
            }
        }
    }

    private static void ApplyScopeNodesOnRenderers(Renderer[] renderers, bool hasScope)
    {
        if (renderers == null)
        {
            return;
        }

        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer r = renderers[i];
            if (r == null)
            {
                continue;
            }

            string nodeName = r.name;
            if (nodeName == "OpticScopeMount"
                || nodeName.StartsWith("Group_12_", System.StringComparison.Ordinal)
                || nodeName.StartsWith("Group_15_", System.StringComparison.Ordinal))
            {
                if (r.gameObject.activeSelf != hasScope)
                {
                    r.gameObject.SetActive(hasScope);
                }
            }
            else if (nodeName.StartsWith("Group_13_", System.StringComparison.Ordinal)
                || nodeName.StartsWith("Group_14_", System.StringComparison.Ordinal))
            {
                if (r.gameObject.activeSelf)
                {
                    r.gameObject.SetActive(false);
                }
            }
        }
    }

    private bool UsesNativePistolVisual => TryGetComponent<LeonAnimatorDriver>(out var driver) && driver.SupportsNativePistolSwitch;

    private GameObject riotGunBack;
    private GameObject stingrayBack;
    private Transform[] stingrayScopeNodes;
    private static readonly WeaponType[] backPreference =
    {
        WeaponType.Shotgun, WeaponType.SpringfieldM1903, WeaponType.Rifle, WeaponType.RiotGun, WeaponType.Stingray
    };

    internal void BindLongGunBackModels(WeaponBase riot, WeaponBase sting)
    {
        riotGunBack = CreateBackModel(riot, shotgunBackRenderers);
        if (rifleBackRenderers != null && rifleBackRenderers.Length > 0 && rifleBackRenderers[0] != null)
        {
            Transform mount = rifleBackRenderers[0].transform.parent;
            if (mount != null && mount.parent != null && mount.parent.name == "spine upper")
            {
                // 只移动背挂副本，枪身侧面贴背，按枪托至枪口的中点校正偏移。
                Vector3 barrel = new Vector3(-0.24f, -0.97f, 0.09f).normalized;
                Quaternion rotation = Quaternion.LookRotation(barrel, Vector3.right);
                mount.SetLocalPositionAndRotation(new Vector3(-0.027f, 0.035f, -0.161f), rotation);
            }
        }
        stingrayBack = CreateBackModel(sting, rifleBackRenderers);
        if (sting != null && sting.VisualModel != null && stingrayBack != null)
        {
            var nodes = new System.Collections.Generic.List<Transform>();
            foreach (var root in new[] { sting.VisualModel, stingrayBack })
            {
                foreach (Transform node in root.GetComponentsInChildren<Transform>(true))
                {
                    if (node.name == "OpticScopeMount" || node.name == "IronSightMount")
                    {
                        nodes.Add(node);
                    }
                }
            }
            stingrayScopeNodes = nodes.ToArray();
        }
        RefreshOpticScopeVisuals();
        RefreshBackLongGunVisuals();
    }

    private static GameObject CreateBackModel(WeaponBase weapon, Renderer[] reference)
    {
        if (weapon == null || weapon.VisualModel == null || reference == null || reference.Length == 0 || reference[0] == null)
        {
            return null;
        }
        Transform anchor = reference[0].transform.parent;
        if (anchor == null || anchor.parent == null || anchor.parent.name != "spine upper")
        {
            return null;
        }
        GameObject model = Instantiate(weapon.VisualModel, anchor.parent, false);
        model.name = weapon.VisualModel.name + " Back";
        // 刺鳐的枪口至枪托距离较长，单独补偿中心位置。
        Vector3 backPosition = anchor.localPosition;
        if (weapon.data.weaponType == WeaponType.Stingray)
        {
            backPosition = new Vector3(-0.020f, 0.055f, -0.156f);
        }
        model.transform.SetLocalPositionAndRotation(backPosition, anchor.localRotation);
        model.SetActive(false);
        return model;
    }

    private bool HasOwnedLongGun(WeaponType weapon)
    {
        if (inventoryManager == null)
        {
            return false;
        }

        if (weapon == WeaponType.Rifle)
        {
            return inventoryManager.HasItem("rifle");
        }

        if (weapon == WeaponType.Shotgun)
        {
            return inventoryManager.HasItem("shotgun");
        }

        if (weapon == WeaponType.SpringfieldM1903)
        {
            return inventoryManager.HasItem("springfield_m1903");
        }

        if (weapon == WeaponType.RiotGun)
        {
            return inventoryManager.HasItem("riot_gun");
        }
        if (weapon == WeaponType.Stingray)
        {
            return inventoryManager.HasItem("stingray");
        }
        return false;
    }

    private WeaponType? ResolveBackLongGun()
    {
        WeaponType preferred = defaultBackLongGun;
        if (backLongGunInitialized)
        {
            preferred = backLongGun;
        }
        if (preferred != currentWeapon && HasOwnedLongGun(preferred))
        {
            return preferred;
        }
        foreach (WeaponType type in backPreference)
        {
            if (type != currentWeapon && HasOwnedLongGun(type))
            {
                return type;
            }
        }
        return null;
    }

    private void RefreshBackLongGunVisuals()
    {
        if (springfieldWaitingForContact)
        {
            SetExclusiveBackLongGun(WeaponType.SpringfieldM1903);
            return;
        }

        SetExclusiveBackLongGun(ResolveBackLongGun());
    }

    private void RefreshHolsteredPistolVisual()
    {
        if (UsesNativePistolVisual)
        {
            SetHolsteredPistolVisible((currentWeapon != WeaponType.Pistol || knifeModeVisible)
                && inventoryManager != null && inventoryManager.HasItem("pistol"));
            return;
        }
        bool shouldShow = currentWeapon == WeaponType.Rifle
            || currentWeapon == WeaponType.Shotgun
            || currentWeapon == WeaponType.SpringfieldM1903
            || currentWeapon == WeaponType.RiotGun
            || currentWeapon == WeaponType.Stingray;
        SetHolsteredPistolVisible(shouldShow);
    }

    private void PrepareHolsteredPistolForEquip()
    {
        if (currentWeapon == WeaponType.Pistol && TryGetComponent<LeonAnimatorDriver>(out var driver)
            && driver.SupportsNativePistolSwitch)
        {
            SetHolsteredPistolVisible(true);
            return;
        }
        RefreshHolsteredPistolVisual();
    }

    private void RefreshBackLongGunVisualsForHolsteredWeapon(WeaponType holsteredWeapon, WeaponType pendingWeapon)
    {
        bool isLongGun = holsteredWeapon == WeaponType.Rifle
            || holsteredWeapon == WeaponType.Shotgun
            || holsteredWeapon == WeaponType.SpringfieldM1903
            || holsteredWeapon == WeaponType.RiotGun || holsteredWeapon == WeaponType.Stingray;
        if (!isLongGun || !HasOwnedLongGun(holsteredWeapon))
        {
            RefreshBackLongGunVisuals();
            return;
        }

        backLongGun = holsteredWeapon;
        backLongGunInitialized = true;
        if (holsteredWeapon == WeaponType.Rifle && pendingWeapon == WeaponType.Shotgun
            && HasOwnedLongGun(pendingWeapon) && TryGetComponent<LeonAnimatorDriver>(out var driver) && driver.SupportsNativeW870Switch)
        {
            SetExclusiveBackLongGun(pendingWeapon);
            return;
        }
        SetExclusiveBackLongGun(holsteredWeapon);
    }

    private void SetExclusiveBackLongGun(WeaponType? weapon)
    {
        SetBackRifleVisible(weapon == WeaponType.Rifle);
        SetBackShotgunVisible(weapon == WeaponType.Shotgun);
        SetBackSpringfieldVisible(weapon == WeaponType.SpringfieldM1903);
        if (riotGunBack != null)
        {
            riotGunBack.SetActive(weapon == WeaponType.RiotGun);
        }
        if (stingrayBack != null)
        {
            stingrayBack.SetActive(weapon == WeaponType.Stingray);
        }
    }

    private void SetBackSpringfieldVisible(bool visible)
    {
        if (springfieldBackRenderers == null)
        {
            return;
        }

        for (int index = 0; index < springfieldBackRenderers.Length; index++)
        {
            if (springfieldBackRenderers[index] != null)
            {
                springfieldBackRenderers[index].enabled = visible;
            }
        }
    }

    private void ResetKnifeTiming()
    {
        knifeTimingTxId = -1;
        knifeTimingAction = WeaponActionType.None;
        knifeTimingApplied = false;
    }

    private void SetWeaponVisible(WeaponType type, bool visible)
    {
        if (ProjectileBase.IsThrowable(type))
        {
            SetHeldThrowableVisible(type, visible);
            return;
        }

        if (type == WeaponType.RiotGun || type == WeaponType.Stingray)
        {
            if (TryGetComponent(out LeonWeaponHandler holder))
            {
                WeaponBase weapon = holder.GetWeapon(type);
                if (weapon != null && weapon.VisualModel != null)
                {
                    weapon.VisualModel.SetActive(visible);
                }
            }
            return;
        }

        GameObject[] objects;
        Renderer[] renderers;
        if (type == WeaponType.Pistol)
        {
            objects = pistolVisualObjects;
            renderers = pistolVisualRenderers;
        }
        else if (type == WeaponType.Rifle)
        {
            objects = rifleVisualObjects;
            renderers = rifleVisualRenderers;
        }
        else if (type == WeaponType.Shotgun)
        {
            objects = shotgunVisualObjects;
            renderers = shotgunVisualRenderers;
        }
        else if (type == WeaponType.SpringfieldM1903)
        {
            objects = springfieldVisualObjects;
            renderers = springfieldVisualRenderers;
        }
        else if (type == WeaponType.Knife)
        {
            SetKnifeVisible(visible);
            return;
        }
        else
        {
            return;
        }

        if (objects != null)
        {
            foreach (var obj in objects)
            {
                if (obj != null)
                {
                    obj.SetActive(visible);
                }
            }
        }

        if (renderers != null)
        {
            foreach (var r in renderers)
            {
                if (r != null)
                {
                    r.enabled = visible;
                }
            }
        }
    }

    private void SetKnifeVisible(bool visible)
    {
        if (nativePairKnifeActive)
        {
            visible = false;
        }
        else if (!visible)
        {
            UpdateSpareKnifeAppearance(null, false, Vector3.zero, Vector3.zero);
        }

        if (knifeVisualObjects != null)
        {
            foreach (var obj in knifeVisualObjects)
            {
                if (obj != null)
                {
                    obj.SetActive(visible);
                }
            }
        }

        if (knifeVisualRenderers != null)
        {
            foreach (var rendererItem in knifeVisualRenderers)
            {
                if (rendererItem != null)
                {
                    rendererItem.enabled = visible;
                }
            }
        }

        if (visible && combatBladeBase != null)
        {
            KnifeCombatModule module = GetComponent<KnifeCombatModule>();
            if (module != null && module.configuration != null)
            {
                UpdateSpareKnifeAppearance(combatBladeBase, true, module.configuration.bladeBaseLocal, module.configuration.bladeTipLocal);
            }
        }
    }

    private void SetBackRifleVisible(bool visible)
    {
        if (rifleBackRenderers == null)
        {
            return;
        }

        foreach (var r in rifleBackRenderers)
        {
            if (r != null)
            {
                r.enabled = visible;
            }
        }
    }

    private void SetBackShotgunVisible(bool visible)
    {
        if (shotgunBackRenderers == null)
        {
            return;
        }

        foreach (var r in shotgunBackRenderers)
        {
            if (r != null)
            {
                r.enabled = visible;
            }
        }
    }

    private void SetHolsteredPistolVisible(bool visible)
    {
        if (!nativePistolHolsterBound && UsesNativePistolVisual)
        {
            nativePistolHolsterBound = true;
            // 已保存的正式场景可能仍引用历史挂枪模型。优先使用角色服装自带的枪套内手枪。
            var fittedPistol = transform.Find("24_pistol_0.45_0_0");
            if (fittedPistol != null && fittedPistol.TryGetComponent(out SkinnedMeshRenderer renderer))
            {
                if (holsteredPistolRenderers != null)
                {
                    foreach (var previous in holsteredPistolRenderers)
                    {
                        if (previous != null && previous != renderer)
                        {
                            previous.enabled = false;
                        }
                    }
                }
                holsteredPistolRenderers = new Renderer[] { renderer };
            }
        }

        if (holsteredPistolRenderers == null)
        {
            return;
        }

        foreach (var rendererItem in holsteredPistolRenderers)
        {
            if (rendererItem != null)
            {
                rendererItem.enabled = visible;
            }
        }
    }

    private static bool IsGunWeapon(WeaponType weapon)
    {
        return weapon == WeaponType.Pistol
            || weapon == WeaponType.Rifle
            || weapon == WeaponType.Shotgun
            || weapon == WeaponType.SpringfieldM1903
            || weapon == WeaponType.RiotGun
            || weapon == WeaponType.Stingray;
    }
}
