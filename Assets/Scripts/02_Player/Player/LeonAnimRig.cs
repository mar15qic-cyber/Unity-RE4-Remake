using UnityEngine;
using RootMotion.FinalIK;

/// <summary>
/// 武器IK阶段
/// </summary>
public enum WeaponIKPhase
{
    None,
    Stable,
    Reload,
    Holster,
    WeaponCommitted,
    Equip,
    Hit,
    QTE,
    Dead
}

/// <summary>
/// LeonAnimRig FinalIK 版本。
/// 使用 LimbIK 组件，在 Update 中设置 IKPositionWeight 和 IKPosition。
/// 不依赖 PlayableGraph，不存在图冲突。
/// </summary>
[DefaultExecutionOrder(-50)]
public partial class LeonAnimRig : MonoBehaviour
{
    [Header("LimbIK 引用")]
    public LimbIK pistolRightIK;
    public LimbIK pistolLeftIK;
    public LimbIK rifleRightIK;
    public LimbIK rifleLeftIK;
    public LimbIK shotgunRightIK;
    public LimbIK shotgunLeftIK;
    public LimbIK knifeRightIK;
    public LimbIK knifeLeftIK;
    [Header("外部 IK 目标")]
    public Transform pistolRightTarget;
    public Transform pistolLeftTarget;
    public Transform pistolLeftHint;
    public Transform rifleRightTarget;
    public Transform rifleLeftTarget;
    public Transform rifleLeftHint;
    public Transform shotgunRightTarget;
    public Transform shotgunLeftTarget;
    public Transform shotgunLeftHint;
    public Transform knifeRightTarget;
    public Transform knifeLeftTarget;
    public Transform knifeLeftHint;
    [Header("手枪待机左手握持")]
    [Range(0f, 1f)]
    [UnityEngine.Serialization.FormerlySerializedAs("手枪待机左手权重")]
    [UnityEngine.InspectorName("手枪待机左手权重")]
    public float pistolIdleLeftHandWeight = 1f;
    [Range(0.05f, 0.5f)]
    [UnityEngine.Serialization.FormerlySerializedAs("手枪左手过渡时间")]
    [UnityEngine.InspectorName("手枪左手过渡时间")]
    public float pistolLeftHandTransitionTime = 0.18f;
    [Header("小刀姿态约束")]
    [Range(0f, 1f)]
    public float knifeRightHandWeight = 0.68f;
    [Range(0f, 1f)]
    public float knifeLeftHandWeight = 0.06f;
    /// <summary>小刀反向动力学混合时长。</summary>
    [Range(0.08f, 0.6f)]
    public float knifeIKBlendDuration = 0.24f;
    /// <summary>掏刀动作到达此比例后，才让手臂约束逐步统一到持刀姿态。</summary>
    [Tooltip("掏刀动作到达此比例后，才让手臂约束逐步统一到持刀姿态")]
    [Range(0.2f, 0.9f)]
    public float knifeEquipIKStartNormalizedTime = 0.48f;
    [Header("瞄准参数")]
    public float aimDistance = 10f;
    /// <summary>掏枪或换弹状态退出后，约束恢复到稳定权重所需的时间。</summary>
    [Header("动作结束过渡")]
    [Tooltip("掏枪或换弹状态退出后，约束恢复到稳定权重所需的时间")]
    [Range(0.05f, 0.5f)]
    public float stableIKBlendDuration = 0.18f;
    /// <summary>武器提交后，原武器手臂约束平滑退出所需时间。</summary>
    [Header("切枪约束过渡")]
    [Tooltip("武器提交后，原武器手臂约束平滑退出所需时间")]
    [Range(0.05f, 0.4f)]
    public float weaponCommitIKBlendDuration = 0.14f;
    /// <summary>非瞄准蹲姿移动时，左手保持在霰弹枪护木上的约束权重。</summary>
    [Header("霰弹枪蹲姿握持")]
    [Tooltip("非瞄准蹲姿移动时，左手保持在霰弹枪护木上的约束权重")]
    [Range(0f, 1f)]
    public float shotgunCrouchLeftHandWeight = 0.82f;
    /// <summary>霰弹枪蹲姿左手约束进入和退出的平滑时间。</summary>
    [Tooltip("霰弹枪蹲姿左手约束进入和退出的平滑时间")]
    [Range(0.05f, 0.5f)]
    public float shotgunCrouchLeftHandBlendDuration = 0.2f;
    /// <summary>是否仅当右手目标位于右手骨链外时，才允许主手约束参与解算。仅当右手目标位于右手骨链外时，才允许主手约束参与解算。</summary>
    [Header("主手约束保护")]
    [Tooltip("仅当右手目标位于右手骨链外时，才允许主手约束参与解算")]
    public bool allowExternalRightHandIK;
    /// <summary>装备反向动力学淡入持续时间。EquipVisualReveal 标记后新武器约束的淡入时长。</summary>
    [Header("Equip 拔枪反向动力学时机")]
    [Tooltip("EquipVisualReveal 标记后新武器约束的淡入时长")]
    [Range(0.04f, 0.5f)]
    public float equipIKFadeInDuration = 0.12f;
    /// <summary>手枪装备视觉揭示标记未收到时，在此归一化时间触发兜底淡入。</summary>
    [Tooltip("手枪装备视觉揭示标记未收到时，在此归一化时间触发兜底淡入")]
    [Range(0.3f, 0.9f)]
    public float equipIKRevealFallbackNormalizedTime = 0.62f;
    /// <summary>长枪副手握把标记后的反向动力学淡入时长。</summary>
    [Tooltip("长枪副手握把标记后的反向动力学淡入时长")]
    [Range(0.04f, 0.5f)]
    public float longGunSupportHandFadeInDuration = 0.18f;
    /// <summary>长枪支撑手部权重。长枪拔枪与低血量稳定姿态中，副手维持护木握持的最低约束权重。</summary>
    [Tooltip("长枪拔枪与低血量稳定姿态中，副手维持护木握持的最低约束权重")]
    [Range(0f, 1f)]
    public float longGunSupportHandWeight = 0.90f;
    private LeonController controller;
    private LeonAnimatorDriver driver;
    private LeonAnimatorDriver subscribedDriver;
    internal System.Func<bool> queryLadderActionActive;
    private Animator anim;
    private float targetArmWeight;
    private float currentArmWeight;
    private float equipCurveRightWeight;
    private float equipCurveLeftWeight;
    /// <summary>是否装备反向动力学显露已接收。</summary>
    private bool equipIKRevealReceived;
    /// <summary>是否装备反向动力学显露后备已警告。</summary>
    private bool equipIKRevealFallbackWarned;
    /// <summary>是否长枪支撑手部握持已接收。</summary>
    private bool longGunSupportHandGripReceived;
    private float rifleCompatibilityIkWeight = 1f;
    internal float RifleCompatibilityIkWeight => rifleCompatibilityIkWeight;
    internal float ShotgunCompatibilityIkWeight
    {
        get
        {
            if (driver == null)
            {
                return 1f;
            }
            if (driver.SupportsNativeW870Aim && driver.SupportsNativeLongGunCrouch)
            {
                return 0f;
            }
            float weight = 1f;
            if (driver.NativeW870OwnsAimArms && anim != null)
            {
                weight -= anim.GetLayerWeight(LeonAnimatorDriver.LayerRifleCrouch);
            }
            if (driver.NativeW870ReloadActive || driver.IsNativeW870SwitchPlaying())
            {
                weight *= 1f - driver.WeaponActionLayerWeight;
            }
            return weight;
        }
    }
    /// <summary>装备反向动力学淡入淡出起始右侧权重。</summary>
    private float equipIKFadeStartRightWeight;
    /// <summary>装备反向动力学淡入淡出起始左侧权重。</summary>
    private float equipIKFadeStartLeftWeight;
    /// <summary>装备反向动力学淡入淡出已用。</summary>
    private float equipIKFadeElapsed;
    /// <summary>稳定混合开始时刻右侧权重。</summary>
    private float stableBlendStartRightWeight;
    /// <summary>稳定混合开始时刻左侧权重。</summary>
    private float stableBlendStartLeftWeight;
    private float stableBlendElapsed;
    private bool stableBlendActive;
    private WeaponType committedSourceWeapon = WeaponType.Pistol;
    private float committedSourceRightWeight;
    private float committedSourceLeftWeight;
    private float committedBlendElapsed;
    private float shotgunCrouchLeftWeight;
    private float shotgunCrouchLeftVelocity;
    private float pistolLeftHandCurrentWeight;
    private float pistolLeftHandWeightSpeed;
    private float knifePoseWeight;
    private float knifePoseTargetWeight;
    private float knifePoseVelocity;
    private static readonly int HashIKSourceRight = Animator.StringToHash("IKSourceRight");
    private static readonly int HashIKSourceLeft = Animator.StringToHash("IKSourceLeft");
    private static readonly int HashIKTargetRight = Animator.StringToHash("IKTargetRight");
    private static readonly int HashIKTargetLeft = Animator.StringToHash("IKTargetLeft");
    private WeaponIKPhase ikPhase = WeaponIKPhase.Stable;
    private WeaponType currentWeapon = WeaponType.Pistol;
    private WeaponType sourceWeapon = WeaponType.Pistol;
    private WeaponType qteExitWeapon = WeaponType.Pistol;
    private bool isAiming;
    private bool isDead;
    /// <summary>配对动作武器类型恢复是否仍待处理。</summary>
    private bool qteWeaponTypeRestorePending;
    /// <summary>配对动作武器类型恢复帧集合。</summary>
    private int qteWeaponTypeRestoreFrames;
    private string lastPhaseChangeReason = "init";
    private float rawSourceRight, rawSourceLeft, rawTargetRight, rawTargetLeft;
    [Tooltip("开启后在控制台输出武器与IK阶段切换的调试日志")]
    [SerializeField]
    private bool enableDebugLog;
    private WeaponType lastDebugWeapon = (WeaponType)(-1);
    private WeaponIKPhase lastDebugPhase = (WeaponIKPhase)(-1);
    void Start()
    {
        nativeKnifeAim = GetComponent<KnifeCombatModule>();
        PositionNativeCqbrOnBack();
        if (anim == null)
        {
            anim = GetComponent<Animator>();
        }

        if (controller == null)
        {
            controller = GetComponent<LeonController>();
        }

        if (driver == null)
        {
            driver = GetComponent<LeonAnimatorDriver>();
        }
        BindDriverEvents();

        if (controller != null)
        {
            currentWeapon = controller.currentWeapon;
        }
        else
        {
            currentWeapon = WeaponType.Pistol;
        }

        if (currentWeapon == WeaponType.Knife)
        {
            knifePoseWeight = 1f;
        }
        else
        {
            knifePoseWeight = 0f;
        }

        knifePoseTargetWeight = knifePoseWeight;
        knifePoseVelocity = 0f;
        qteExitWeapon = currentWeapon;
        qteWeaponTypeRestorePending = false;
        qteWeaponTypeRestoreFrames = 0;
        ikPhase = WeaponIKPhase.Stable;
        lastPhaseChangeReason = "Start: Stable Pistol (FinalIK)";
        ResetActionBlendState();
        // 左手位置目标只约束手腕，弯肘方向必须由提示目标单独约束。
        // 否则换弹结束后会沿用动作末帧的弯曲平面，造成左手虽到达握把、手臂姿态却错误。
        ConfigureLeftArmBendGoal(pistolLeftIK, pistolLeftHint);
        ConfigureLeftArmBendGoal(rifleLeftIK, rifleLeftHint);
        ConfigureLeftArmBendGoal(shotgunLeftIK, shotgunLeftHint);
        ConfigureLeftArmBendGoal(knifeLeftIK, knifeLeftHint);
        // 初始化：IK 权重 = 0，IK 位置 = 手腕位置
        SyncIKPositionsToWrists();
        SetAllIKWeights(0f);
    }

    void OnEnable()
    {
        BindDriverEvents();
    }

    private void BindDriverEvents()
    {
        if (driver == null)
        {
            driver = GetComponent<LeonAnimatorDriver>();
        }

        if (driver == null || ReferenceEquals(subscribedDriver, driver))
        {
            return;
        }

        UnbindDriverEvents();
        driver.BeforeDriverUpdate += RestoreNativePresentationOffsets;
        driver.OnKnifeAimAfterPoseRequested += ApplyKnifeAimAfterPose;
        subscribedDriver = driver;
    }

    private void UnbindDriverEvents()
    {
        if (subscribedDriver != null)
        {
            subscribedDriver.BeforeDriverUpdate -= RestoreNativePresentationOffsets;
            subscribedDriver.OnKnifeAimAfterPoseRequested -= ApplyKnifeAimAfterPose;
            subscribedDriver = null;
        }
    }

    void OnDisable()
    {
        UnbindDriverEvents();
        RestoreSpringfieldSupport();
        ResetSpringfieldMechanism();
        RestoreNativeCqbrReloadMechanism();
        RestoreStingrayReload();
        ResetActionBlendState();
        targetArmWeight = 0f;
        currentArmWeight = 0f;
        pistolLeftHandCurrentWeight = 0f;
        pistolLeftHandWeightSpeed = 0f;
        knifePoseTargetWeight = 0f;
        knifePoseVelocity = 0f;
        equipIKRevealReceived = false;
        longGunSupportHandGripReceived = false;
        stableBlendActive = false;
        ForceAllWeaponIKOff();
        ikPhase = WeaponIKPhase.None;
    }

    private static void ConfigureLeftArmBendGoal(LimbIK ik, Transform hint)
    {
        if (ik == null || hint == null)
        {
            return;
        }

        ik.solver.bendModifier = IKSolverLimb.BendModifier.Goal;
        ik.solver.bendGoal = hint;
        ik.solver.bendModifierWeight = 1f;
    }

    private void SyncIKPositionsToWrists()
    {
        if (anim == null)
        {
            return;
        }

        var rHand = AnimatorBoneBindings.Resolve(anim, HumanBodyBones.RightHand);
        var lHand = AnimatorBoneBindings.Resolve(anim, HumanBodyBones.LeftHand);
        BindSpringfieldSupport(lHand);
        if (rHand != null)
        {
            rightGripPalm = rHand.Find("arm right finger middle a");
            rightIndexContact = rHand.Find("arm right finger index a/arm right finger index b/arm right finger index c");
        }
        // lFore（左侧前部）：保存 Animator.GetBoneTransform(HumanBodyBones) 的返回结果，供当前步骤使用。
        var lFore = AnimatorBoneBindings.Resolve(anim, HumanBodyBones.LeftLowerArm);
        if (pistolRightIK != null && rHand != null)
        {
            pistolRightIK.solver.IKPosition = rHand.position;
            pistolRightIK.solver.IKRotation = rHand.rotation;
        }

        if (pistolLeftIK != null && lHand != null)
        {
            pistolLeftIK.solver.IKPosition = lHand.position;
            pistolLeftIK.solver.IKRotation = lHand.rotation;
        }

        if (rifleRightIK != null && rHand != null)
        {
            rifleRightIK.solver.IKPosition = rHand.position;
            rifleRightIK.solver.IKRotation = rHand.rotation;
        }

        if (rifleLeftIK != null && lHand != null)
        {
            rifleLeftIK.solver.IKPosition = lHand.position;
            rifleLeftIK.solver.IKRotation = lHand.rotation;
        }

        if (shotgunRightIK != null && rHand != null)
        {
            shotgunRightIK.solver.IKPosition = rHand.position;
            shotgunRightIK.solver.IKRotation = rHand.rotation;
        }

        if (shotgunLeftIK != null && lHand != null)
        {
            shotgunLeftIK.solver.IKPosition = lHand.position;
            shotgunLeftIK.solver.IKRotation = lHand.rotation;
        }

        if (knifeRightIK != null && rHand != null)
        {
            knifeRightIK.solver.IKPosition = rHand.position;
            knifeRightIK.solver.IKRotation = rHand.rotation;
        }

        if (knifeLeftIK != null && lHand != null)
        {
            knifeLeftIK.solver.IKPosition = lHand.position;
            knifeLeftIK.solver.IKRotation = lHand.rotation;
        }
    }

    private void SetAllIKWeights(float w)
    {
        if (pistolRightIK != null)
        {
            pistolRightIK.solver.IKPositionWeight = w;
            pistolRightIK.solver.IKRotationWeight = w;
        }

        if (pistolLeftIK != null)
        {
            pistolLeftIK.solver.IKPositionWeight = w;
            pistolLeftIK.solver.IKRotationWeight = w;
        }

        if (rifleRightIK != null)
        {
            rifleRightIK.solver.IKPositionWeight = w;
            rifleRightIK.solver.IKRotationWeight = w;
        }

        if (rifleLeftIK != null)
        {
            rifleLeftIK.solver.IKPositionWeight = w;
            rifleLeftIK.solver.IKRotationWeight = w;
        }

        if (shotgunRightIK != null)
        {
            shotgunRightIK.solver.IKPositionWeight = w;
            shotgunRightIK.solver.IKRotationWeight = w;
        }

        if (shotgunLeftIK != null)
        {
            shotgunLeftIK.solver.IKPositionWeight = w;
            shotgunLeftIK.solver.IKRotationWeight = w;
        }

        if (knifeRightIK != null)
        {
            knifeRightIK.solver.IKPositionWeight = w;
            knifeRightIK.solver.IKRotationWeight = w;
        }

        if (knifeLeftIK != null)
        {
            knifeLeftIK.solver.IKPositionWeight = w;
            knifeLeftIK.solver.IKRotationWeight = w;
        }
    }

    public void ForceAllWeaponIKOff()
    {
        SetAllIKWeights(0f);
    }

    public void ForceIKOff()
    {
        targetArmWeight = 0f;
        currentArmWeight = 0f;
        knifePoseTargetWeight = 0f;
        ForceAllWeaponIKOff();
        ikPhase = WeaponIKPhase.None;
    }

    public float GetIKWeight()
    {
        return currentArmWeight;
    }

    public void SetWeapon(WeaponType type)
    {
        currentWeapon = type;
    }

    public void SetIKMode(IKMode mode)
    {
        if (mode == IKMode.Aim)
        {
            targetArmWeight = 1f;
            isAiming = true;
        }
        else if (mode == IKMode.None || mode == IKMode.Hit)
        {
            targetArmWeight = 0f;
            isAiming = false;
        }
        else
        {
            targetArmWeight = 0f;
            isAiming = false;
        }
    }

    // ================================================================
    // 武器IK阶段接口
    // ================================================================
    public void BeginReloadIK(WeaponType weapon)
    {
        if (isDead)
        {
            return;
        }

        stableBlendActive = false;
        ikPhase = WeaponIKPhase.Reload;
        lastPhaseChangeReason = "BeginReloadIK: " + weapon;
    }

    public void BeginWeaponSwitchIK(WeaponType source, WeaponType target)
    {
        if (isDead)
        {
            return;
        }

        sourceWeapon = source;
        stableBlendActive = false;
        ikPhase = WeaponIKPhase.Holster;
        lastPhaseChangeReason = "BeginWeaponSwitchIK: " + source + " -> " + target;
    }

    public void BeginKnifeEquipIK()
    {
        if (isDead)
        {
            return;
        }

        // 前半段保留素材原有的掏刀轨迹，避免手腕目标过早拉扯肩肘。
        knifePoseTargetWeight = 0f;
        knifePoseVelocity = 0f;
    }

    public void UpdateKnifeTransitionIK(WeaponActionType actionType, float normalizedTime)
    {
        if (isDead)
        {
            return;
        }

        if (actionType == WeaponActionType.KnifeTake && normalizedTime >= knifeEquipIKStartNormalizedTime)
        {
            knifePoseTargetWeight = 1f;
        }
        else if (actionType == WeaponActionType.KnifeHide)
        {
            knifePoseTargetWeight = 0f;
        }
    }

    public void BeginKnifeHideIK()
    {
        knifePoseTargetWeight = 0f;
        knifePoseVelocity = 0f;
    }

    public void BeginKnifeActionIK()
    {
        knifeActionSuppression = true;
        SetAllIKWeights(0f);
        knifePoseTargetWeight = 0f;
        knifePoseVelocity = 0f;
    }

    public void EndKnifeActionIK()
    {
        knifeActionSuppression = false;
        if (currentWeapon == WeaponType.Knife && (driver == null || !driver.SupportsNativeKnifeCarry))
        {
            knifePoseTargetWeight = 1f;
        }
        else
        {
            knifePoseTargetWeight = 0f;
        }

        knifePoseVelocity = 0f;
    }

    public void CommitWeaponSwitchIK(WeaponType target)
    {
        if (isDead)
        {
            return;
        }

        // 提交时保存旧武器约束的真实权重，由 WeaponCommitted 阶段连续淡出。
        // 新武器约束保持为零，直到对应装备标记到达后再淡入。
        committedSourceWeapon = sourceWeapon;
        committedSourceRightWeight = GetSolverWeight(GetRightIK(committedSourceWeapon));
        committedSourceLeftWeight = GetSolverWeight(GetLeftIK(committedSourceWeapon));
        committedBlendElapsed = 0f;
        currentWeapon = target;
        knifePoseTargetWeight = 0f;
        knifePoseWeight = 0f;
        knifePoseVelocity = 0f;
        SetWeapon(target);
        equipIKRevealReceived = false;
        equipIKRevealFallbackWarned = false;
        longGunSupportHandGripReceived = false;
        equipIKFadeStartRightWeight = 0f;
        equipIKFadeStartLeftWeight = 0f;
        equipIKFadeElapsed = 0f;
        stableBlendActive = false;
        ikPhase = WeaponIKPhase.WeaponCommitted;
        lastPhaseChangeReason = "CommitWeaponSwitchIK: " + target;
    }

    /// <summary>
    /// Equip 拔枪视觉揭示标记：从此刻才开始新武器反向动力学淡入。
    /// </summary>
    public void NotifyEquipVisualRevealIK()
    {
        if (isDead || IsLongGunWeapon(currentWeapon))
        {
            return;
        }

        if (ikPhase != WeaponIKPhase.Equip && ikPhase != WeaponIKPhase.WeaponCommitted)
        {
            return;
        }

        if (equipIKRevealReceived)
        {
            return;
        }

        equipIKRevealReceived = true;
        equipIKFadeElapsed = 0f;
        equipIKFadeStartRightWeight = 0f;
        equipIKFadeStartLeftWeight = 0f;
    }

    /// <summary>
    /// 长枪副手握把标记：从副手真正到达护木后才开始长枪反向动力学淡入。
    /// </summary>
    public void NotifyLongGunSupportHandGripIK()
    {
        if (isDead || !IsLongGunWeapon(currentWeapon))
        {
            return;
        }

        if (ikPhase != WeaponIKPhase.Equip && ikPhase != WeaponIKPhase.WeaponCommitted)
        {
            return;
        }

        if (longGunSupportHandGripReceived)
        {
            return;
        }

        longGunSupportHandGripReceived = true;
        equipIKFadeElapsed = 0f;
        equipIKFadeStartRightWeight = 0f;
        equipIKFadeStartLeftWeight = 0f;
    }

    public void BeginEquipIK(WeaponType target)
    {
        if (isDead)
        {
            return;
        }

        bool continuingCommittedSwitch = ikPhase == WeaponIKPhase.WeaponCommitted && currentWeapon == target;
        currentWeapon = target;
        equipCurveRightWeight = 0f;
        equipCurveLeftWeight = 0f;
        if (!continuingCommittedSwitch)
        {
            equipIKRevealReceived = false;
            equipIKRevealFallbackWarned = false;
            longGunSupportHandGripReceived = false;
            equipIKFadeStartRightWeight = 0f;
            equipIKFadeStartLeftWeight = 0f;
            equipIKFadeElapsed = 0f;
        }

        stableBlendActive = false;
        ikPhase = WeaponIKPhase.Equip;
        lastPhaseChangeReason = "BeginEquipIK: " + target;
    }

    public void CompleteWeaponActionIK(WeaponType weapon)
    {
        if (isDead)
        {
            return;
        }

        currentWeapon = weapon;
        SetWeapon(weapon);
        BeginStableBlendFromCurrentPose(weapon);
        ikPhase = WeaponIKPhase.Stable;
        lastPhaseChangeReason = "CompleteWeaponActionIK: " + weapon;
    }

    public void InterruptWeaponActionIK(WeaponType committedWeapon)
    {
        if (isDead)
        {
            return;
        }

        currentWeapon = committedWeapon;
        SetWeapon(committedWeapon);
        ResetActionBlendState();
        if (committedWeapon == WeaponType.Knife && (driver == null || !driver.SupportsNativeKnifeCarry))
        {
            knifePoseTargetWeight = 1f;
        }
        else
        {
            knifePoseTargetWeight = 0f;
        }

        ForceAllWeaponIKOff();
        ikPhase = WeaponIKPhase.None;
        lastPhaseChangeReason = "InterruptWeaponActionIK: " + committedWeapon;
    }

    public void EnterHitIK()
    {
        if (isDead)
        {
            return;
        }

        isAiming = targetArmWeight > 0.5f;
        targetArmWeight = 0f;
        ResetActionBlendState();
        ForceAllWeaponIKOff();
        ikPhase = WeaponIKPhase.Hit;
        lastPhaseChangeReason = "EnterHitIK aim=" + isAiming;
    }

    public void ExitHitIK(WeaponType weapon)
    {
        if (isDead)
        {
            return;
        }

        currentWeapon = weapon;
        SetWeapon(weapon);
        // 优先读取正式业务瞄准状态，兜底使用受击前保存的状态
        bool shouldAim = isAiming;
        if (controller != null)
        {
            shouldAim = controller.IsAiming;
        }

        if (shouldAim)
        {
            SetIKMode(IKMode.Aim);
        }
        else
        {
            SetIKMode(IKMode.None);
        }

        ikPhase = WeaponIKPhase.Stable;
        lastPhaseChangeReason = "ExitHitIK: " + weapon + " aim=" + shouldAim;
    }

    public void EnterQTEIK()
    {
        if (isDead)
        {
            return;
        }

        qteWeaponTypeRestorePending = false;
        qteWeaponTypeRestoreFrames = 0;
        targetArmWeight = 0f;
        currentArmWeight = 0f;
        ResetActionBlendState();
        knifePoseTargetWeight = 0f;
        isAiming = false;
        ForceAllWeaponIKOff();
        ikPhase = WeaponIKPhase.QTE;
        lastPhaseChangeReason = "进入快速反应事件";
    }

    public void ExitQTEIK(WeaponType weapon)
    {
        if (isDead)
        {
            return;
        }

        currentWeapon = weapon;
        SetWeapon(weapon);
        qteExitWeapon = weapon;
        qteWeaponTypeRestorePending = CanRestoreAnimatorWeaponType(weapon);
        if (qteWeaponTypeRestorePending)
        {
            qteWeaponTypeRestoreFrames = 12;
        }
        else
        {
            qteWeaponTypeRestoreFrames = 0;
        }

        if (driver == null)
        {
            driver = GetComponent<LeonAnimatorDriver>();
        }

        if (qteWeaponTypeRestorePending)
        {
            global::LeonAnimatorDriver receiverValue6 = driver;
            bool? optionalValue7;
            if (!global::System.Object.ReferenceEquals(receiverValue6, null))
            {
                optionalValue7 = receiverValue6.SetWeaponType(weapon);
            }
            else
            {
                optionalValue7 = default;
            }
        }

        SetIKMode(IKMode.None);
        ikPhase = WeaponIKPhase.Stable;
        lastPhaseChangeReason = "退出快速反应事件: " + weapon;
    }

    public void EnterDeathIK()
    {
        RestoreNativeCqbrReloadMechanism();
        isDead = true;
        qteWeaponTypeRestorePending = false;
        qteWeaponTypeRestoreFrames = 0;
        targetArmWeight = 0f;
        currentArmWeight = 0f;
        ResetActionBlendState();
        knifePoseTargetWeight = 0f;
        ForceAllWeaponIKOff();
        ikPhase = WeaponIKPhase.Dead;
        lastPhaseChangeReason = "EnterDeathIK";
    }

    // ================================================================
    // 每帧执行
    // ================================================================
    void Update()
    {
        if (isDead)
        {
            ForceAllWeaponIKOff();
            return;
        }

        bool isPickupLayerActive = driver != null && driver.IsItemPickupLayerBlending;
        if (isPickupLayerActive)
        {
            pickupWeaponIkScale = 1f - Mathf.SmoothStep(0f, 1f, driver.ItemPickupLayerWeight);
        }
        else
        {
            pickupWeaponIkScale = 1f;
        }

        // 全身动作淡出期间保持武器约束为零，避免动作末段重新拉扯手臂；拾取期间按层权重平滑淡出淡入。
        bool fullBodyBlocked = IsFullBodyActionLayerInfluencingPose() && !isPickupLayerActive;
        bool ladderActive = false;
        if (queryLadderActionActive != null)
        {
            ladderActive = queryLadderActionActive();
        }
        if (fullBodyBlocked || (controller != null && controller.IsHeldByTrap) || ladderActive)
        {
            currentArmWeight = 0f;
            ForceAllWeaponIKOff();
            return;
        }

        // 手枪视觉揭示事件丢失时保留原有兜底；长枪兜底由装备状态进度统一处理。
        if (ikPhase == WeaponIKPhase.Equip && anim != null && currentWeapon == WeaponType.Pistol && !equipIKRevealReceived
            && (driver == null || !driver.NativePistolEquipActive))
        {
            AnimatorStateInfo equipState = anim.GetCurrentAnimatorStateInfo(AnimatorLayerID.WeaponAction);
            // 切层期间当前状态可能仍为收起或空闲，不能用上一段的进度触发揭示。
            if (anim.IsInTransition(AnimatorLayerID.WeaponAction))
            {
                equipState = anim.GetNextAnimatorStateInfo(AnimatorLayerID.WeaponAction);
            }
            if (equipState.shortNameHash == Animator.StringToHash("Equip")
                && equipState.normalizedTime >= equipIKRevealFallbackNormalizedTime)
            {
                if (!equipIKRevealFallbackWarned)
                {
                    equipIKRevealFallbackWarned = true;
                    Debug.LogWarning("[LeonAnimRig] 手枪装备视觉揭示事件未收到，已在归一化时间 " + equipIKRevealFallbackNormalizedTime + " 触发反向动力学兜底淡入。");
                }

                NotifyEquipVisualRevealIK();
            }
        }

        knifePoseWeight = Mathf.SmoothDamp(knifePoseWeight, knifePoseTargetWeight, ref knifePoseVelocity, Mathf.Max(0.01f, knifeIKBlendDuration), Mathf.Infinity, Time.deltaTime);
        float crouchGripTarget;
        if (controller != null && controller.IsCrouching && currentWeapon == WeaponType.Shotgun && ikPhase == WeaponIKPhase.Stable)
        {
            crouchGripTarget = shotgunCrouchLeftHandWeight;
        }
        else
        {
            crouchGripTarget = 0f;
        }

        shotgunCrouchLeftWeight = Mathf.SmoothDamp(shotgunCrouchLeftWeight, crouchGripTarget, ref shotgunCrouchLeftVelocity, Mathf.Max(0.01f, shotgunCrouchLeftHandBlendDuration), Mathf.Infinity, Time.deltaTime);
        currentArmWeight = Mathf.Lerp(currentArmWeight, targetArmWeight, Time.deltaTime * 15f);
        // 原版自由待机为单手低持。瞄准时的左手支撑继续跟随瞄准权重。
        bool pistolIdle = currentWeapon == WeaponType.Pistol && ikPhase == WeaponIKPhase.Stable
            && (driver == null || !driver.SupportsNativePistolSwitch) && !InjuredSingleHandPoseSuppressionActive()
            && controller != null && controller.MoveInput.sqrMagnitude < 0.001f && controller.CurrentPlanarSpeed < 0.15f;
        // 按原顺序缓存的实参手枪左手当前权重。
        float argumentValue10 = pistolLeftHandCurrentWeight;
        float selectedValue9;
        if (pistolIdle)
        {
            selectedValue9 = pistolIdleLeftHandWeight;
        }
        else
        {
            selectedValue9 = 0f;
        }

        pistolLeftHandCurrentWeight = Mathf.SmoothDamp(argumentValue10, selectedValue9, ref pistolLeftHandWeightSpeed, Mathf.Max(0.01f, pistolLeftHandTransitionTime), Mathf.Infinity, Time.deltaTime);
        // 原版步枪动作完整记录双臂和手指，所有武器阶段直接使用动画姿态。
        rifleCompatibilityIkWeight = 1f;
        if (driver != null && driver.SupportsNativeCqbr)
        {
            rifleCompatibilityIkWeight = 0f;
        }
        ReadIKCurves();
        ApplyPhaseWeights();
        if (controller != null)
        {
            if (controller.IsFreeLooking && !controller.IsAiming && targetArmWeight > 0f)
            {
            // 自由视角不修改业务权重，只由姿态阶段控制视觉反向动力学。
            }
        }
    }

    void LateUpdate()
    {
        UpdateNativeGunPresentation();
        if (controller != null)
        {
            controller.FlushWeaponMuzzleFlashes();
        }
        if (isDead)
        {
            return;
        }

        RestoreQTEWeaponTypeAfterFullBodyExit();
        // Update aim target position
        if (controller != null && controller.playerCamera != null)
        {
        // aimTarget logic can go here if needed
        }
    }

    private void RestoreQTEWeaponTypeAfterFullBodyExit()
    {
        if (!qteWeaponTypeRestorePending || anim == null)
        {
            return;
        }

        if (!CanRestoreAnimatorWeaponType(qteExitWeapon))
        {
            qteWeaponTypeRestorePending = false;
            qteWeaponTypeRestoreFrames = 0;
            return;
        }

        if (anim.GetLayerWeight(LeonAnimatorDriver.LayerFullBodyAction) > 0.001f)
        {
            return;
        }

        if (driver == null)
        {
            driver = GetComponent<LeonAnimatorDriver>();
        }

        if (driver == null || !driver.SetWeaponType(qteExitWeapon))
        {
            return;
        }

        qteWeaponTypeRestoreFrames--;
        if (qteWeaponTypeRestoreFrames <= 0)
        {
            qteWeaponTypeRestorePending = false;
        }
    }

    private static bool CanRestoreAnimatorWeaponType(WeaponType weapon)
    {
        return weapon == WeaponType.Pistol || weapon == WeaponType.Rifle || weapon == WeaponType.Shotgun || weapon == WeaponType.SpringfieldM1903
            || weapon == WeaponType.RiotGun || weapon == WeaponType.Stingray;
    }

    private void ReadIKCurves()
    {
        if (anim == null)
        {
            rawSourceRight = rawSourceLeft = rawTargetRight = rawTargetLeft = 0f;
            return;
        }

        rawSourceRight = Mathf.Clamp01(anim.GetFloat(HashIKSourceRight));
        rawSourceLeft = Mathf.Clamp01(anim.GetFloat(HashIKSourceLeft));
        rawTargetRight = Mathf.Clamp01(anim.GetFloat(HashIKTargetRight));
        rawTargetLeft = Mathf.Clamp01(anim.GetFloat(HashIKTargetLeft));
    }

    private bool knifeActionSuppression;
    private float pickupWeaponIkScale = 1f;
    private void ApplyPhaseWeights()
    {
        if (knifeActionSuppression || ProjectileBase.IsThrowable(currentWeapon))
        {
            SetAllIKWeights(0f);
            return;
        }

        float bw = currentArmWeight;
        // DEBUG: 打印当前武器和目标信息（含父级路径以区分手枪/步枪）
        if (enableDebugLog && (currentWeapon != lastDebugWeapon || ikPhase != lastDebugPhase))
        {
            Debug.Log($"[LeonAnimRig] Weapon={currentWeapon} Phase={ikPhase} bw={bw:F2}\n" + $"  PistolR target={GetTargetPath(pistolRightTarget)}\n" + $"  PistolL target={GetTargetPath(pistolLeftTarget)}\n" + $"  RifleR  target={GetTargetPath(rifleRightTarget)}\n" + $"  RifleL  target={GetTargetPath(rifleLeftTarget)}\n" + $"  ShotgunR target={GetTargetPath(shotgunRightTarget)}\n" + $"  ShotgunL target={GetTargetPath(shotgunLeftTarget)}");
            lastDebugWeapon = currentWeapon;
            lastDebugPhase = ikPhase;
        }

        switch (ikPhase)
        {
            case WeaponIKPhase.Stable:
                if (InjuredSingleHandPoseSuppressionActive())
                {
                    // 受伤单手非瞄准状态：完全卸除手臂位置IK，保留受伤动画原生姿态
                    SetAllIKWeights(0f);
                    break;
                }

                float stableRightWeight = bw;
                float stableLeftWeight = bw;
                if (currentWeapon == WeaponType.Pistol)
                {
                    stableLeftWeight = Mathf.Max(stableLeftWeight, pistolLeftHandCurrentWeight);
                }

                EvaluateStableBlend(bw, stableLeftWeight, ref stableRightWeight, ref stableLeftWeight);
                // 长枪在非瞄准时也需要左掌承托护木，手指贴合以此为基准。
                if (IsLongGunWeapon(currentWeapon))
                {
                    stableLeftWeight = Mathf.Max(stableLeftWeight, longGunSupportHandWeight);
                }

                if (controller != null && controller.IsInjured && IsLongGunWeapon(currentWeapon))
                {
                    stableLeftWeight = Mathf.Max(stableLeftWeight, longGunSupportHandWeight);
                }

                ApplyWeaponIK(currentWeapon, stableRightWeight, stableLeftWeight);
                break;
            case WeaponIKPhase.Reload:
                ApplyWeaponIK(currentWeapon, bw * rawSourceRight, bw * rawSourceLeft);
                break;
            case WeaponIKPhase.Holster:
                ApplyWeaponIK(sourceWeapon, bw * rawSourceRight, bw * rawSourceLeft);
                break;
            case WeaponIKPhase.WeaponCommitted:
                float commitDuration = Mathf.Max(0.01f, weaponCommitIKBlendDuration);
                committedBlendElapsed = Mathf.Min(committedBlendElapsed + Time.deltaTime, commitDuration);
                float commitProgress = Mathf.SmoothStep(0f, 1f, committedBlendElapsed / commitDuration);
                if (InjuredSingleHandPoseSuppressionActive())
                {
                    // 受伤单手非瞄准状态：跳过旧武器约束渐出，直接归零
                    SetAllIKWeights(0f);
                    break;
                }

                ApplyWeaponIK(committedSourceWeapon, Mathf.Lerp(committedSourceRightWeight, 0f, commitProgress), Mathf.Lerp(committedSourceLeftWeight, 0f, commitProgress));
                break;
            case WeaponIKPhase.Equip:
                // 长枪必须等待独立副手握把标记，手枪仍沿用视觉揭示标记。
                bool longGunEquip = IsLongGunWeapon(currentWeapon);
                // 分支选出的装备反向动力学是否就绪。
                bool selectedValue11;
                if (longGunEquip)
                {
                    selectedValue11 = longGunSupportHandGripReceived;
                }
                else
                {
                    selectedValue11 = equipIKRevealReceived;
                }

                bool equipIKReady = selectedValue11;
                if (!equipIKReady)
                {
                    SetAllIKWeights(0f);
                    break;
                }

                // 按原顺序缓存的实参0.01f。
                float argumentValue13 = 0.01f;
                // 分支选出的长枪支撑手部淡入持续时间。
                float selectedValue12;
                if (longGunEquip)
                {
                    selectedValue12 = longGunSupportHandFadeInDuration;
                }
                else
                {
                    selectedValue12 = equipIKFadeInDuration;
                }

                float equipFadeDuration = Mathf.Max(argumentValue13, selectedValue12);
                equipIKFadeElapsed = Mathf.Min(equipIKFadeElapsed + Time.deltaTime, equipFadeDuration);
                float equipFadeProgress = Mathf.SmoothStep(0f, 1f, equipIKFadeElapsed / equipFadeDuration);
                float equipRightTarget = bw;
                float selectedValue14;
                if (longGunEquip)
                {
                    selectedValue14 = Mathf.Max(bw, longGunSupportHandWeight);
                }
                else
                {
                    selectedValue14 = bw;
                }

                float equipLeftTarget = selectedValue14;
                ApplyWeaponIK(currentWeapon, Mathf.Lerp(equipIKFadeStartRightWeight, equipRightTarget, equipFadeProgress), Mathf.Lerp(equipIKFadeStartLeftWeight, equipLeftTarget, equipFadeProgress));
                break;
            case WeaponIKPhase.Hit:
            case WeaponIKPhase.QTE:
            case WeaponIKPhase.None:
            default:
                SetAllIKWeights(0f);
                break;
        }

        ApplyKnifePoseIK();
    }

    private void ApplyKnifePoseIK()
    {
        bool blocked = isDead || ikPhase == WeaponIKPhase.Hit || ikPhase == WeaponIKPhase.QTE || InjuredSingleHandPoseSuppressionActive();
        float poseWeight;
        if (blocked)
        {
            poseWeight = 0f;
        }
        else
        {
            poseWeight = Mathf.Clamp01(knifePoseWeight) * pickupWeaponIkScale;
        }

        SetIK(knifeRightIK, poseWeight * knifeRightHandWeight, knifeRightTarget);
        SetIK(knifeLeftIK, poseWeight * knifeLeftHandWeight, knifeLeftTarget);
    }

    private bool IsFullBodyActionLayerInfluencingPose()
    {
        return anim != null && anim.GetLayerWeight(LeonAnimatorDriver.LayerFullBodyAction) > 0.001f;
    }

    /// <summary>
    /// 受伤单手姿态抑制：
    /// 受伤且未蹲伏、持手枪或小刀、未瞄准的稳定阶段
    /// （Stable 或切枪收尾后的 WeaponCommitted），
    /// 手臂位置反向动力学不得把受伤动画的左手扶腹、右手下垂姿势拉回正常持枪姿态。
    /// 武器仍挂在手部骨骼上；进入瞄准后由现有流程恢复瞄准反向动力学。
    /// </summary>
    private bool InjuredSingleHandPoseSuppressionActive()
    {
        bool inStablePhase = ikPhase == WeaponIKPhase.Stable || ikPhase == WeaponIKPhase.WeaponCommitted;
        return controller != null && controller.IsInjured && !controller.IsCrouching && !isAiming && inStablePhase && (currentWeapon == WeaponType.Pistol || currentWeapon == WeaponType.Knife);
    }

    private void BeginStableBlendFromCurrentPose(WeaponType weapon)
    {
        LimbIK rightIK = GetRightIK(weapon);
        LimbIK leftIK = GetLeftIK(weapon);
        stableBlendStartRightWeight = GetSolverWeight(rightIK);
        stableBlendStartLeftWeight = GetSolverWeight(leftIK);
        stableBlendElapsed = 0f;
        stableBlendActive = IsIKWeapon(weapon);
    }

    private void ApplyWeaponIK(WeaponType weapon, float rightWeight, float leftWeight)
    {
        if (!IsIKWeapon(weapon))
        {
            SetAllIKWeights(0f);
            return;
        }

        rightWeight = rightWeight * pickupWeaponIkScale;
        leftWeight = leftWeight * pickupWeaponIkScale;

        // 按原顺序缓存的实参手枪右侧反向动力学。
        global::RootMotion.FinalIK.LimbIK argumentValue18 = pistolRightIK;
        // 按原顺序缓存的实参0f。
        float argumentValue19;
        if (weapon == WeaponType.Pistol)
        {
            argumentValue19 = GetSafeRightHandWeight(rightWeight, pistolRightTarget) * PistolCompatibilityIkWeight;
        }
        else
        {
            argumentValue19 = 0f;
        }

        global::UnityEngine.Transform selectedValue17;
        if (weapon == WeaponType.Pistol)
        {
            selectedValue17 = pistolRightTarget;
        }
        else
        {
            selectedValue17 = null;
        }

        SetIK(argumentValue18, argumentValue19, selectedValue17);
        // 按原顺序缓存的实参手枪左侧反向动力学。
        global::RootMotion.FinalIK.LimbIK argumentValue22 = pistolLeftIK;
        float argumentValue23;
        if (weapon == WeaponType.Pistol)
        {
            argumentValue23 = leftWeight * PistolCompatibilityIkWeight;
        }
        else
        {
            argumentValue23 = 0f;
        }

        global::UnityEngine.Transform selectedValue21;
        if (weapon == WeaponType.Pistol)
        {
            selectedValue21 = pistolLeftTarget;
        }
        else
        {
            selectedValue21 = null;
        }

        SetIK(argumentValue22, argumentValue23, selectedValue21);
        // 按原顺序缓存的实参步枪右侧反向动力学。
        global::RootMotion.FinalIK.LimbIK argumentValue26 = rifleRightIK;
        // 按原顺序缓存的实参0f。
        float argumentValue27;
        if (weapon == WeaponType.Rifle)
        {
            argumentValue27 = GetSafeRightHandWeight(rightWeight, rifleRightTarget) * rifleCompatibilityIkWeight;
        }
        else
        {
            argumentValue27 = 0f;
        }

        global::UnityEngine.Transform selectedValue25;
        if (weapon == WeaponType.Rifle)
        {
            selectedValue25 = rifleRightTarget;
        }
        else
        {
            selectedValue25 = null;
        }

        SetIK(argumentValue26, argumentValue27, selectedValue25);
        // 按原顺序缓存的实参步枪左侧反向动力学。
        global::RootMotion.FinalIK.LimbIK argumentValue30 = rifleLeftIK;
        float argumentValue31;
        if (weapon == WeaponType.Rifle)
        {
            argumentValue31 = leftWeight * rifleCompatibilityIkWeight;
        }
        else
        {
            argumentValue31 = 0f;
        }

        global::UnityEngine.Transform selectedValue29;
        if (weapon == WeaponType.Rifle)
        {
            selectedValue29 = rifleLeftTarget;
        }
        else
        {
            selectedValue29 = null;
        }

        SetIK(argumentValue30, argumentValue31, selectedValue29);
        // 按原顺序缓存的实参霰弹枪右侧反向动力学。
        global::RootMotion.FinalIK.LimbIK argumentValue34 = shotgunRightIK;
        // 按原顺序缓存的实参0f。
        float argumentValue35;
        if (weapon == WeaponType.Shotgun)
        {
            argumentValue35 = GetSafeRightHandWeight(rightWeight, shotgunRightTarget) * ShotgunCompatibilityIkWeight;
        }
        else
        {
            argumentValue35 = 0f;
        }

        global::UnityEngine.Transform selectedValue33;
        if (weapon == WeaponType.Shotgun)
        {
            selectedValue33 = shotgunRightTarget;
        }
        else
        {
            selectedValue33 = null;
        }

        SetIK(argumentValue34, argumentValue35, selectedValue33);
        // 按原顺序缓存的实参霰弹枪左侧反向动力学。
        global::RootMotion.FinalIK.LimbIK argumentValue38 = shotgunLeftIK;
        float argumentValue39;
        if (weapon == WeaponType.Shotgun)
        {
            argumentValue39 = leftWeight * ShotgunCompatibilityIkWeight;
        }
        else
        {
            argumentValue39 = 0f;
        }

        global::UnityEngine.Transform selectedValue37;
        if (weapon == WeaponType.Shotgun)
        {
            selectedValue37 = shotgunLeftTarget;
        }
        else
        {
            selectedValue37 = null;
        }

        SetIK(argumentValue38, argumentValue39, selectedValue37);
    }

    private LimbIK GetRightIK(WeaponType weapon)
    {
        switch (weapon)
        {
            case WeaponType.Pistol:
                return pistolRightIK;
            case WeaponType.Rifle:
                return rifleRightIK;
            case WeaponType.Shotgun:
                return shotgunRightIK;
            default:
                return null;
        }
    }

    private LimbIK GetLeftIK(WeaponType weapon)
    {
        switch (weapon)
        {
            case WeaponType.Pistol:
                return pistolLeftIK;
            case WeaponType.Rifle:
                return rifleLeftIK;
            case WeaponType.Shotgun:
                return shotgunLeftIK;
            default:
                return null;
        }
    }

    private static bool IsIKWeapon(WeaponType weapon)
    {
        return weapon == WeaponType.Pistol || weapon == WeaponType.Rifle || weapon == WeaponType.Shotgun;
    }

    private static bool IsLongGunWeapon(WeaponType weapon)
    {
        return weapon == WeaponType.Rifle
            || weapon == WeaponType.Shotgun
            || weapon == WeaponType.SpringfieldM1903
            || weapon == WeaponType.RiotGun || weapon == WeaponType.Stingray;
    }

    private void EvaluateStableBlend(float targetWeight, float leftHandTargetWeight, ref float rightWeight, ref float leftWeight)
    {
        if (!stableBlendActive)
        {
            return;
        }

        float duration = Mathf.Max(0.01f, stableIKBlendDuration);
        stableBlendElapsed = Mathf.Min(stableBlendElapsed + Time.deltaTime, duration);
        float progress = Mathf.SmoothStep(0f, 1f, stableBlendElapsed / duration);
        rightWeight = Mathf.Lerp(stableBlendStartRightWeight, targetWeight, progress);
        leftWeight = Mathf.Lerp(stableBlendStartLeftWeight, leftHandTargetWeight, progress);
        if (stableBlendElapsed >= duration)
        {
            stableBlendActive = false;
        }
    }

    private float GetSafeRightHandWeight(float requestedWeight, Transform target)
    {
        if (!allowExternalRightHandIK || requestedWeight <= 0f || target == null || anim == null)
        {
            return 0f;
        }

        Transform rightHand = AnimatorBoneBindings.Resolve(anim, HumanBodyBones.RightHand);
        if (rightHand == null || target == rightHand || target.IsChildOf(rightHand))
        {
            return 0f;
        }

        return requestedWeight;
    }

    private static float GetSolverWeight(LimbIK ik)
    {
        if (ik != null)
        {
            return ik.solver.IKPositionWeight;
        }
        else
        {
            return 0f;
        }
    }

    private void ResetActionBlendState()
    {
        equipCurveRightWeight = 0f;
        equipCurveLeftWeight = 0f;
        stableBlendStartRightWeight = 0f;
        stableBlendStartLeftWeight = 0f;
        stableBlendElapsed = 0f;
        stableBlendActive = false;
        committedSourceRightWeight = 0f;
        committedSourceLeftWeight = 0f;
        committedBlendElapsed = 0f;
        equipIKRevealReceived = false;
        equipIKRevealFallbackWarned = false;
        longGunSupportHandGripReceived = false;
    }

    private void SetIK(LimbIK ik, float weight, Transform target)
    {
        if (ik == null)
        {
            return;
        }

        ik.solver.IKPositionWeight = weight;
        ik.solver.IKRotationWeight = weight;
        if (target != null && weight > 0.001f)
        {
            ik.solver.IKPosition = target.position;
            ik.solver.IKRotation = target.rotation;
        }
    }

    private static string GetTargetPath(Transform t)
    {
        if (t == null)
        {
            return "NULL";
        }

        if (t.parent == null)
        {
            return t.name;
        }

        return t.parent.name + "/" + t.name;
    }

    // ================================================================
    // 诊断属性
    // ================================================================
    public WeaponIKPhase IKPhase => ikPhase;
    public WeaponType CurrentWeapon => currentWeapon;
    public bool IsDead => isDead;
    public bool IsAiming => isAiming;
    public string LastPhaseChangeReason => lastPhaseChangeReason;
    public float RawSourceRight => rawSourceRight;
    public float RawSourceLeft => rawSourceLeft;
    public float RawTargetRight => rawTargetRight;
    public float RawTargetLeft => rawTargetLeft;

    internal float PistolCompatibilityIkWeight
    {
        get
        {
            if (driver == null)
            {
                return 1f;
            }
            // 进退瞄中的握持已经烘焙，禁止旧求解器在动作层淡入时提前拉回左手。
            if (driver.NativePistolOwnsAimArms)
            {
                return 0f;
            }
            if (driver.IsNativePistolSwitchPlaying() || driver.NativePistolReloadActive)
            {
                return 1f - driver.WeaponActionLayerWeight;
            }
            return 1f;
        }
    }

    public float PistolRightWeight
    {
        get
        {
            if (pistolRightIK != null)
            {
                return pistolRightIK.solver.IKPositionWeight;
            }
            else
            {
                return 0f;
            }
        }
    }

    public float PistolLeftWeight
    {
        get
        {
            if (pistolLeftIK != null)
            {
                return pistolLeftIK.solver.IKPositionWeight;
            }
            else
            {
                return 0f;
            }
        }
    }

    public float RifleRightWeight
    {
        get
        {
            if (rifleRightIK != null)
            {
                return rifleRightIK.solver.IKPositionWeight;
            }
            else
            {
                return 0f;
            }
        }
    }

    public float RifleLeftWeight
    {
        get
        {
            if (rifleLeftIK != null)
            {
                return rifleLeftIK.solver.IKPositionWeight;
            }
            else
            {
                return 0f;
            }
        }
    }

    public float ShotgunRightWeight
    {
        get
        {
            if (shotgunRightIK != null)
            {
                return shotgunRightIK.solver.IKPositionWeight;
            }
            else
            {
                return 0f;
            }
        }
    }

    public float ShotgunLeftWeight
    {
        get
        {
            if (shotgunLeftIK != null)
            {
                return shotgunLeftIK.solver.IKPositionWeight;
            }
            else
            {
                return 0f;
            }
        }
    }

    public float KnifeRightWeight
    {
        get
        {
            if (knifeRightIK != null)
            {
                return knifeRightIK.solver.IKPositionWeight;
            }
            else
            {
                return 0f;
            }
        }
    }

    public float KnifeLeftWeight
    {
        get
        {
            if (knifeLeftIK != null)
            {
                return knifeLeftIK.solver.IKPositionWeight;
            }
            else
            {
                return 0f;
            }
        }
    }

    public float KnifePoseWeight => knifePoseWeight;
    public float PistolRigWeight => PistolRightWeight;
    public float RifleRigWeight => RifleRightWeight;
    public float ShotgunRigWeight => ShotgunRightWeight;
}
