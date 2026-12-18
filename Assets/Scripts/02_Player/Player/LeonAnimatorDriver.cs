using UnityEngine;
using System;

/// <summary>
/// 受伤显示模式。两个受伤层的职责互斥：
/// 全身层（Injured Movement）负责单手武器非瞄准的完整受伤表演；
/// 下身层（Injured Lower Body）负责长枪与手枪瞄准时的下身受伤步态。
/// </summary>
public enum InjuredPresentationMode
{
    /// <summary>未受伤：两个受伤层均为零</summary>
    Normal = 0,
    /// <summary>手枪或小刀非瞄准：全身受伤层为一，下身层为零</summary>
    SingleHandFullBody = 1,
    /// <summary>手枪瞄准/射击或长枪：全身层为零，下身层为一</summary>
    LowerBodyOnly = 2,
    /// <summary>蹲伏：两个受伤层均为零</summary>
    Suppressed = 3
}

/// <summary>
/// 里昂动画控制器运行驱动器。
/// 接收玩家动作和移动链的表现意图，写入 Animator 参数、图层权重并播放对应动画。
/// 动画事件继续交给现有动作事务校验和业务宿主处理。
/// </summary>
/// <remarks>玩家 Animator 表现适配器，接收控制器、移动和动作协调链的参数与播放意图；层索引、动画参数和事件方法保留既有绑定。</remarks>
[DefaultExecutionOrder(10000)]
public class LeonAnimatorDriver : MonoBehaviour
{
    internal enum NativeDirection
    {
        Forward,
        ForwardLeft,
        Left,
        BackLeft,
        Back,
        BackRight,
        Right,
        ForwardRight
    }

    [Header("引用")]
    [SerializeField]
    private Animator animator;
    [Tooltip("开启后在控制台输出动画器契约通过日志")]
    [SerializeField]
    private bool enableDebugLog;
    private KnifeCombatModule knifeModule;
    /// <summary>宿主状态契约（保留原字段名兼容测试注入）。</summary>
    private ILeonDriverHost ownerController;
    private KnifePoseSampler knifePoseSampler;
    private FootstepController knifeFootsteps;
    private LeonItemPickup itemPickup;
    internal event Action BeforeDriverUpdate;
    internal event Action OnSyncHeldMovementRequested;
    internal event Action OnActionWindowOpened;
    /// <summary>小刀姿态求值完成后请求叠加视线俯仰 IK，严格先于 OnKnifePoseApplied 派发。</summary>
    internal event Action OnKnifeAimAfterPoseRequested;
    internal event Action OnKnifePoseApplied;
    internal bool OwnsKnifeLocomotionFootsteps => knifePoseActive && knifeModule != null && knifeModule.Active;
    private long knifeHitBlendInstance;
    private bool knifePoseActive;
    private bool slashRecoveryPose;
    private bool knifePoseExiting;
    private int knifeMovementMode;
    private const int KnifeGuardTurnLeftMode = 7;
    private const int KnifeGuardTurnRightMode = 8;
    private const float KnifeGuardTurnCycleAngle = 180f;
    private float knifeGuardTurnTime;
    private float knifeGuardTurnWeight;
    private int knifeGuardTurnMode;
    private float knifeLocomotionTime;
    [Header("小刀与枪械姿态交接")]
    [SerializeField, Range(.08f, .16f)]
    private float knifePoseEnterBlendDuration = .14f;
    [SerializeField, Range(.12f, .3f)]
    private float knifePoseExitBlendDuration = .18f;
    private static readonly int weaponActionEmptyState = Animator.StringToHash("Weapon Action SM.Empty");
    private static readonly int HashHorizontal = Animator.StringToHash("Horizontal");
    private static readonly int HashVertical = Animator.StringToHash("Vertical");
    private static readonly int HashInputMagnitude = Animator.StringToHash("InputMagnitude");
    private static readonly int HashSprint = Animator.StringToHash("Sprint");
    private static readonly int HashAim = Animator.StringToHash("Aim");
    private static readonly int aimPoseHash = Animator.StringToHash("AimPose");
    private static readonly int HashHorAimAngle = Animator.StringToHash("HorAimAngle");
    private static readonly int HashVerAimAngle = Animator.StringToHash("VerAimAngle");
    private static readonly int HashWeaponType = Animator.StringToHash("WeaponType");
    private int throwablePoseLayer = -1;
    private float throwablePoseWeight;
    internal float ThrowablePoseWeight => throwablePoseWeight;
    private static readonly int throwHeightHash = Animator.StringToHash("ThrowHeight");
    private static readonly int lowThrowHash = Animator.StringToHash("Throwable_ThrowDown");
    private const int lowThrowAction = 64;
    private LeonWeaponHandler throwableHandler;
    private bool supportsLowThrow;
    private bool supportsDeathVariants;
    private bool supportsReloadSpeedMultiplier;
    private static readonly int HashReloadSpeedMultiplier = Animator.StringToHash("ReloadSpeedMultiplier");

    // 只覆盖投掷物的腿部动作，角色位移仍由移动组件提交。
    private int throwableLegLayer = -1;
    private int throwableLegState;
    private int throwableLastSector;
    private float throwableLegWeight;
    private float throwableLastYaw;
    private bool throwableFacingValid;
    private bool throwableWalking;
    private static readonly int[] throwableStarts = BuildThrowableStates("Start", 8);
    private static readonly int[] throwableStops = BuildThrowableStates("Stop", 4);
    private static readonly int throwableStride = Animator.StringToHash("Throwable Legs.Stride");
    private static readonly int throwableLeft = Animator.StringToHash("Throwable Legs.TurnLeft");
    private static readonly int throwableRight = Animator.StringToHash("Throwable Legs.TurnRight");

    private static int[] BuildThrowableStates(string stem, int count)
    {
        int[] hashes = new int[count];
        for (int i = 0; i < count; i++)
        {
            hashes[i] = Animator.StringToHash("Throwable Legs." + stem + i);
        }
        return hashes;
    }

    private void ResetThrowableLegs()
    {
        if (animator != null && throwableLegLayer >= 0 && throwableLegLayer < animator.layerCount
            && animator.GetLayerName(throwableLegLayer) == "Throwable Legs")
        {
            animator.SetLayerWeight(throwableLegLayer, 0f);
        }
        throwableLegLayer = -1;
        throwableLegState = 0;
        throwableLegWeight = 0f;
        throwableFacingValid = false;
        throwableWalking = false;
    }

    private void UpdateThrowableLegs(float pose)
    {
        if (pose <= 0f || !currentAiming || injuredLayerActive || animator.GetBool(HashSprint)
            || activeFullBodyAction != FullBodyActionType.None || traversalLandingBasePoseLocked)
        {
            if (throwableLegLayer >= 0)
            {
                ResetThrowableLegs();
            }
            return;
        }
        if (throwableLegLayer < 0)
        {
            throwableLegLayer = animator.GetLayerIndex("Throwable Legs");
            if (throwableLegLayer < 0 || !animator.HasState(throwableLegLayer, throwableStride))
            {
                throwableLegLayer = -1;
                return;
            }
        }
        float dt = Time.deltaTime;
        if (dt <= 0f)
        {
            return;
        }
        float yaw = transform.eulerAngles.y;
        float turn = 0f;
        if (throwableFacingValid)
        {
            turn = Mathf.DeltaAngle(throwableLastYaw, yaw);
        }
        throwableLastYaw = yaw;
        throwableFacingValid = true;
        Vector2 move = new Vector2(animator.GetFloat(HashHorizontal), animator.GetFloat(HashVertical));
        bool walking = move.sqrMagnitude > 0.01f;
        int next = 0;
        if (walking)
        {
            int sector = (Mathf.RoundToInt(Mathf.Atan2(-move.x, move.y) * Mathf.Rad2Deg / 45f) + 8) % 8;
            int start = sector;
            if (sector == 1 || sector == 5)
            {
                if (Mathf.Abs(move.x) > Mathf.Abs(move.y))
                {
                    start++;
                }
            }
            else if (sector == 2 || sector == 3)
            {
                start = 3;
            }
            else if (sector == 6 || sector == 7)
            {
                start = 7;
            }
            if (!throwableWalking)
            {
                next = throwableStarts[start];
            }
            else if (sector != throwableLastSector)
            {
                next = throwableStride;
            }
            throwableLastSector = sector;
        }
        else if (throwableWalking)
        {
            next = throwableStops[((throwableLastSector + 1) / 2) % 4];
        }
        else if (Mathf.Abs(turn) > Mathf.Max(.12f, dt * 10f))
        {
            next = throwableRight;
            if (turn < 0f)
            {
                next = throwableLeft;
            }
        }
        throwableWalking = walking;
        if (next != 0 && next != throwableLegState)
        {
            animator.CrossFadeInFixedTime(next, .1f, throwableLegLayer, 0f);
            throwableLegState = next;
        }
        var state = animator.GetCurrentAnimatorStateInfo(throwableLegLayer);
        if (state.fullPathHash == throwableStride && !animator.IsInTransition(throwableLegLayer) && walking)
        {
            throwableLegState = throwableStride;
        }
        bool stopping = !walking && System.Array.IndexOf(throwableStops, throwableLegState) >= 0
            && (animator.IsInTransition(throwableLegLayer) || state.normalizedTime < .9f);
        float target = 0f;
        if (walking || stopping || next != 0)
        {
            target = pose;
        }
        throwableLegWeight = Mathf.MoveTowards(throwableLegWeight, target, dt * 10f);
        animator.SetLayerWeight(throwableLegLayer, Mathf.Min(throwableLegWeight, pose));
        if (throwableLegWeight <= 0f)
        {
            throwableLegState = 0;
        }
    }

    private void UpdateThrowablePose()
    {
        if (throwablePoseLayer < 0)
        {
            throwablePoseLayer = animator.GetLayerIndex("Throwable Pose");
            if (throwablePoseLayer < 0)
            {
                return;
            }
        }

        float target = 0f;
        if (ProjectileBase.IsThrowable(currentWeaponType) && !isCrouching)
        {
            target = 1f - Mathf.Max(animator.GetLayerWeight(LayerWeaponAction), animator.GetLayerWeight(LayerFullBodyAction));
        }

        throwablePoseWeight = Mathf.MoveTowards(throwablePoseWeight, target, Time.deltaTime * 10f);
        animator.SetLayerWeight(throwablePoseLayer, throwablePoseWeight);
        if (supportsLowThrow && throwableHandler != null && target > 0f)
        {
            animator.SetFloat(throwHeightHash, throwableHandler.ThrowHeight, 0.09f, Time.deltaTime);
        }
        UpdateThrowableLegs(target);
    }
    private static readonly int HashFire = Animator.StringToHash("Fire");
    private static readonly int HashWeaponAction = Animator.StringToHash("WeaponAction");
    private static readonly int HashFullBodyAction = Animator.StringToHash("FullBodyAction");
    private static readonly int HashHitDir = Animator.StringToHash("HitDir");
    private static readonly int HashHitIntensity = Animator.StringToHash("HitIntensity");
    private static readonly int HashKnifeMode = Animator.StringToHash("KnifeMode");
    private static readonly int HashTurnAngle = Animator.StringToHash("TurnAngle");
    private static readonly int HashCrouch = Animator.StringToHash("Crouch");
    private static readonly int HashRifleCrouchEmpty = Animator.StringToHash("Empty");
    private static readonly int HashBaseIdle = Animator.StringToHash("Idle");
    private static readonly int startStepState = Animator.StringToHash("WalkStarts");
    private static readonly int recoverStepState = Animator.StringToHash("WalkStops");
    private static readonly int inPlaceTurnState = Animator.StringToHash("TurnInPlace");
    private static readonly int HashFullBodyEmpty = Animator.StringToHash("Empty");
    private static readonly int HashFullBodyHit = Animator.StringToHash("Hit");
    private static readonly int HashFullBodyDeath = Animator.StringToHash("Death");
    private static readonly int HashDeathVariant = Animator.StringToHash("DeathVariant");
    private float ordinaryDeathStart;
    private static readonly int HashFullBodyQTEEnter = Animator.StringToHash("QTEEnter");
    private static readonly int HashFullBodyRightCutKick = Animator.StringToHash("QTERightCutKick");
    internal const string WoodenBoxKickStateName = "NativeWoodenBoxKick";
    private static readonly int HashFullBodyWoodenBoxKick = Animator.StringToHash(WoodenBoxKickStateName);
    internal bool HasPreparedMeleeState(FullBodyActionType action)
    {
        return IsValid && TryGetPreparedFullBodyStateHash(action, out int hash) && animator.HasState(LayerFullBodyAction, hash);
    }

    internal bool TryReadMeleeProgress(FullBodyActionType action, out float progress)
    {
        progress = 0f;
        if (!IsValid || ActionLayerWeights.WaitingForFullBodyStateEntry || activeFullBodyAction != action
            || !TryGetPreparedFullBodyStateHash(action, out int hash))
        {
            return false;
        }

        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(LayerFullBodyAction);
        if (state.shortNameHash != hash && animator.IsInTransition(LayerFullBodyAction))
        {
            state = animator.GetNextAnimatorStateInfo(LayerFullBodyAction);
        }
        progress = state.normalizedTime;
        return state.shortNameHash == hash;
    }
    private static readonly int HashFullBodySpinningHookKick = Animator.StringToHash("QTESpinningHookKick");
    private static readonly int HashFullBodyWindowClimb = Animator.StringToHash("WindowClimbThrough");
    internal static readonly string[] ItemPickupStateNames = { "NativePickupLow", "NativePickupMiddle", "NativePickupHigh" };
    internal static readonly string[] MovingItemPickupStateNames = { "NativePickupMovingLow", "NativePickupMovingMiddle", "NativePickupMovingHigh" };
    private int pickupStateHash;
    private bool pickupEarlyCancelExit;

    internal bool IsItemPickupLayerBlending
    {
        get
        {
            if (animator == null || activeFullBodyAction != FullBodyActionType.ItemPickup)
            {
                return false;
            }

            if (ActionLayerWeights.WaitingForFullBodyStateEntry || ActionLayerWeights.BlendFullBodyLayerWeight)
            {
                return true;
            }

            return animator.GetLayerWeight(LayerFullBodyAction) > 0.001f;
        }
    }

    internal float ItemPickupLayerWeight
    {
        get
        {
            if (animator == null || activeFullBodyAction != FullBodyActionType.ItemPickup)
            {
                return 0f;
            }

            return Mathf.Clamp01(animator.GetLayerWeight(LayerFullBodyAction));
        }
    }

    internal bool PrepareItemPickup(int height, bool moving)
    {
        string name = ItemPickupStateNames[height];
        if (moving)
        {
            name = MovingItemPickupStateNames[height];
        }
        int hash = Animator.StringToHash(name);
        if (!IsValid || !animator.HasState(LayerFullBodyAction, hash))
        {
            return false;
        }

        pickupEarlyCancelExit = false;
        pickupStateHash = hash;
        return true;
    }

    internal bool TryReadItemPickupTime(out float elapsed)
    {
        elapsed = 0f;
        if (!IsValid || ActionLayerWeights.WaitingForFullBodyStateEntry || activeFullBodyAction != FullBodyActionType.ItemPickup)
        {
            return false;
        }

        var state = animator.GetCurrentAnimatorStateInfo(LayerFullBodyAction);
        if (state.shortNameHash != pickupStateHash)
        {
            return false;
        }

        elapsed = state.normalizedTime * state.length;
        return true;
    }

    private static readonly int HashFullBodyGateOpen = Animator.StringToHash("VillageGateOpen");

    internal bool TryReadGateOpeningProgress(out float progress)
    {
        progress = 0f;
        if (!IsValid || ActionLayerWeights.WaitingForFullBodyStateEntry || activeFullBodyAction != FullBodyActionType.VillageGateOpen)
        {
            return false;
        }

        var state = animator.GetCurrentAnimatorStateInfo(LayerFullBodyAction);
        if (state.shortNameHash != HashFullBodyGateOpen)
        {
            return false;
        }

        progress = Mathf.Clamp01(state.normalizedTime);
        return true;
    }
    private static readonly int HashFullBodyHighWindowClimb = Animator.StringToHash("NativeHighWindowClimb");
    private static readonly int HashFullBodyFenceVault = Animator.StringToHash("FenceVault");
    private bool useHighWindowClimb;
    private bool useFenceVault;
    internal bool HasNativeWindowVariants => IsValid && animator.HasState(LayerFullBodyAction, HashFullBodyHighWindowClimb);
    internal bool HasFenceVault => IsValid && animator.HasState(LayerFullBodyAction, HashFullBodyFenceVault);

    internal void PrepareWindowClimb(bool high, bool fence = false)
    {
        useHighWindowClimb = high && HasNativeWindowVariants;
        useFenceVault = fence && HasFenceVault;
    }
    private static readonly int HashFullBodyWindowDropFall = Animator.StringToHash("WindowDropFall");
    private static readonly int HashFullBodyWindowDropLand = Animator.StringToHash("WindowDropLand");
    private const float MinimumQTEFullBodyLayerExitBlendDuration = 0.12f;
    private const float MaximumQTEFullBodyLayerExitBlendDuration = 0.18f;
    public static int LayerBase => AnimatorLayerID.Base;
    public static int LayerInjured => AnimatorLayerID.Injured;
    public static int LayerInjuredLowerBody => AnimatorLayerID.InjuredLowerBody;
    public static int LayerRifleCrouch => AnimatorLayerID.RifleCrouch;
    public static int LayerAim => AnimatorLayerID.Aim;
    public static int LayerFire => AnimatorLayerID.Fire;
    public static int LayerWeaponAction => AnimatorLayerID.WeaponAction;
    public static int LayerFullBodyAction => AnimatorLayerID.FullBodyAction;

    [NonSerialized]
    private bool validationPerformed;
    [NonSerialized]
    private bool validationResult;
    [SerializeField]
    private float weaponActionLayerBlendDuration = 0.1f;
    [SerializeField]
    private float knifeFullBodyLayerBlendDuration = 0.08f;
    [SerializeField]
    private float fullBodyLayerEntryBlendDuration = 0.08f;
    /// <summary>配对动作全身图层退出混合时长。</summary>
    [SerializeField]
    private float qteFullBodyLayerExitBlendDuration = 0.16f;
    [Header("小刀基础姿态过渡")]
    [SerializeField, Range(0.08f, 0.6f)]
    private float knifeModeBlendDuration = 0.24f;
    [Header("长枪蹲姿层过渡")]
    [Range(0.08f, 0.6f)]
    public float longGunCrouchLayerBlendDuration = 0.24f;
    /// <summary>普通进入受伤状态的淡入时长。</summary>
    [Header("受伤层过渡")]
    [Tooltip("普通进入受伤状态的淡入时长")]
    [Range(0.05f, 1f)]
    public float injuredLayerEnterDuration = 0.20f;
    /// <summary>受击恢复阶段交接专用的淡入时长。</summary>
    [Tooltip("受击恢复阶段交接专用的淡入时长")]
    [Range(0.05f, 1f)]
    public float injuredHitRecoveryEnterDuration = 0.14f;
    /// <summary>恢复正常状态的淡出时长。</summary>
    [Tooltip("恢复正常状态的淡出时长")]
    [Range(0.05f, 1f)]
    public float injuredLayerExitDuration = 0.25f;
    /// <summary>手枪进入瞄准时全身受伤层与下身受伤层的交换时长。</summary>
    [Tooltip("手枪进入瞄准时全身受伤层与下身受伤层的交换时长")]
    [Range(0.05f, 1f)]
    public float injuredAimSwapDuration = 0.14f;
    /// <summary>手枪退出瞄准时全身受伤层与下身受伤层的交换时长。</summary>
    [Tooltip("手枪退出瞄准时全身受伤层与下身受伤层的交换时长")]
    [Range(0.05f, 1f)]
    public float injuredAimReleaseSwapDuration = 0.18f;
    /// <summary>单手与双手武器切换时两个受伤层的交叉淡化时长。</summary>
    [Tooltip("单手与双手武器切换时两个受伤层的交叉淡化时长")]
    [Range(0.05f, 0.4f)]
    public float injuredWeaponSwapDuration = 0.16f;
    /// <summary>受伤方向迟滞。八方向吸附切换的点积滞回，数值越大越不容易在相邻方向间抖动。</summary>
    [Header("受伤方向稳定")]
    [Tooltip("八方向吸附切换的点积滞回，数值越大越不容易在相邻方向间抖动")]
    [Range(0f, 0.3f)]
    public float injuredDirectionHysteresis = 0.12f;
    /// <summary>武器动作层退出Equip后的平滑淡出时长。</summary>
    [Tooltip("武器动作层退出Equip后的平滑淡出时长")]
    [Range(0.05f, 1f)]
    public float weaponActionLayerSmoothExitDuration = 0.14f;
    private InjuredPresentationMode injuredPresentation = InjuredPresentationMode.Normal;
    private InjuredPresentationMode pendingInjuredPresentation = InjuredPresentationMode.Normal;
    /// <summary>是否存在待处理的受伤表现。</summary>
    private bool hasPendingInjuredPresentation;
    private bool injuredLayerActive;
    /// <summary>是否存在待处理的受伤目标。</summary>
    private bool hasPendingInjuredTarget;
    /// <summary>是否存在待处理的受伤目标。</summary>
    private bool pendingInjuredTarget;
    private float injuredLayerWeight;
    private float injuredLayerBlendStart;
    private float injuredLayerTarget;
    private float injuredLayerBlendDuration;
    private float injuredLayerBlendElapsed;
    private bool blendInjuredLayer;
    private float injuredLowerLayerWeight;
    private float injuredLowerBlendStart;
    private float injuredLowerTarget;
    private float injuredLowerBlendDuration;
    private float injuredLowerBlendElapsed;
    private bool blendInjuredLowerLayer;
    private bool currentAiming;
    private Vector2 injuredSnappedDirection;
    /// <summary>是否具有受伤吸附后的方向。</summary>
    private bool hasInjuredSnappedDirection;
    /// <summary>武器与全身动作层权重、淡入淡出和复位状态拥有者模块。</summary>
    private readonly LeonActionLayerWeightModule actionLayerWeights = new LeonActionLayerWeightModule();
    internal LeonActionLayerWeightModule ActionLayerWeights => actionLayerWeights;
    /// <summary>通行落地基础姿态是否锁定。</summary>
    private bool traversalLandingBasePoseLocked;
    private FullBodyActionType activeFullBodyAction = FullBodyActionType.None;
    private FullBodyActionType activeMeleeOnWeaponLayer = FullBodyActionType.None;
    private float currentKnifeMode;
    private float targetKnifeMode;
    private bool blendKnifeMode;
    private WeaponType currentWeaponType = WeaponType.Pistol;
    private bool isCrouching;
    /// <summary>长枪蹲伏图层退出是否仍待处理。</summary>
    private bool longGunCrouchLayerExitPending;
    private float longGunCrouchLayerWeight;
    /// <summary>长枪蹲伏图层混合开始时刻。</summary>
    private float longGunCrouchLayerBlendStart;
    private float longGunCrouchLayerTarget;
    private float longGunCrouchLayerBlendElapsed;
    private bool blendLongGunCrouchLayer;
    public Animator Animator => animator;
    public bool IsValid => validationPerformed && validationResult;

    private float compatibilityAimLayerWeight;
    private LeonNativeGaitModule nativeGaitModule;
    private LeonStationaryBreathModule stationaryBreathModule;
    private LeonNativePistolAimModule nativePistolAimModule;
    private LeonNativeCqbrAimModule nativeCqbrAimModule;
    private LeonNativeW870AimModule nativeW870AimModule;
    private LeonNativeWeaponActionModule nativeWeaponActionModule;

    private LeonNativeGaitModule GaitModule
    {
        get
        {
            if (nativeGaitModule == null)
            {
                nativeGaitModule = new LeonNativeGaitModule(this);
            }

            return nativeGaitModule;
        }
    }

    private LeonStationaryBreathModule BreathModule
    {
        get
        {
            if (stationaryBreathModule == null)
            {
                stationaryBreathModule = new LeonStationaryBreathModule(this);
            }

            return stationaryBreathModule;
        }
    }

    private LeonNativePistolAimModule PistolAimModule
    {
        get
        {
            if (nativePistolAimModule == null)
            {
                nativePistolAimModule = new LeonNativePistolAimModule(this);
            }

            return nativePistolAimModule;
        }
    }

    private LeonNativeCqbrAimModule CqbrAimModule
    {
        get
        {
            if (nativeCqbrAimModule == null)
            {
                nativeCqbrAimModule = new LeonNativeCqbrAimModule(this);
            }

            return nativeCqbrAimModule;
        }
    }

    private LeonNativeW870AimModule W870AimModule
    {
        get
        {
            if (nativeW870AimModule == null)
            {
                nativeW870AimModule = new LeonNativeW870AimModule(this);
            }

            return nativeW870AimModule;
        }
    }

    private LeonNativeWeaponActionModule WeaponActionModule
    {
        get
        {
            if (nativeWeaponActionModule == null)
            {
                nativeWeaponActionModule = new LeonNativeWeaponActionModule(this);
            }

            return nativeWeaponActionModule;
        }
    }

    private void EnsureModulesInitialized()
    {
        if (nativeGaitModule == null)
        {
            nativeGaitModule = new LeonNativeGaitModule(this);
        }

        if (stationaryBreathModule == null)
        {
            stationaryBreathModule = new LeonStationaryBreathModule(this);
        }

        if (nativePistolAimModule == null)
        {
            nativePistolAimModule = new LeonNativePistolAimModule(this);
        }

        if (nativeCqbrAimModule == null)
        {
            nativeCqbrAimModule = new LeonNativeCqbrAimModule(this);
        }

        if (nativeW870AimModule == null)
        {
            nativeW870AimModule = new LeonNativeW870AimModule(this);
        }

        if (nativeWeaponActionModule == null)
        {
            nativeWeaponActionModule = new LeonNativeWeaponActionModule(this);
        }
    }

    void Awake()
    {
        EnsureModulesInitialized();
    }

    internal ILeonDriverHost OwnerHost => ownerController;
    internal WeaponType CurrentWeaponType => currentWeaponType;
    internal bool IsCrouchingState => isCrouching;
    internal bool CurrentAimingState => currentAiming;
    internal FullBodyActionType ActiveFullBodyAction => activeFullBodyAction;
    internal bool TraversalLandingBasePoseLocked => traversalLandingBasePoseLocked;
    internal bool LongGunCrouchLayerExitPending => longGunCrouchLayerExitPending;
    internal bool BlendLongGunCrouchLayer => blendLongGunCrouchLayer;
    internal float LongGunCrouchLayerTarget => longGunCrouchLayerTarget;
    internal float CompatibilityAimLayerWeight => compatibilityAimLayerWeight;
    internal static int ParamHashWeaponAction => HashWeaponAction;
    internal int ParamHashHorizontal => HashHorizontal;
    internal int ParamHashVertical => HashVertical;
    internal int ParamHashCrouch => HashCrouch;
    internal int StateHashBaseIdle => HashBaseIdle;
    internal static int StateHashRifleCrouchEmpty => HashRifleCrouchEmpty;

    internal void ClearLongGunCrouchExitPendingForModule()
    {
        longGunCrouchLayerExitPending = false;
    }

    internal void StopLongGunCrouchLayerBlendForModule()
    {
        blendLongGunCrouchLayer = false;
    }

    internal void ResetLongGunCrouchBlendFlagsForModule()
    {
        longGunCrouchLayerExitPending = false;
        blendLongGunCrouchLayer = false;
    }

    internal void BlendLongGunCrouchLayerForModule(float targetWeight)
    {
        BlendLongGunCrouchLayerTo(targetWeight);
    }

    internal void ApplyPresentationModeForModule(float duration)
    {
        ApplyPresentationMode(duration);
    }

    internal static bool IsLongGunWeapon(WeaponType type)
    {
        return IsLongGun(type);
    }

    // 供外部模块、相机、视觉表现层及编辑器工具兼容调用的步态/呼吸/瞄准/动作转发成员。
    internal const string NativeIdleName = LeonNativeGaitModule.NativeIdleName;
    internal const string NativeCrouchIdleName = LeonNativeGaitModule.NativeCrouchIdleName;
    internal const string NativeHurtIdleName = LeonNativeGaitModule.NativeHurtIdleName;
    internal const string NativeCqbrIdleName = LeonNativeGaitModule.NativeCqbrIdleName;
    internal const string NativeCqbrHurtIdleName = LeonNativeGaitModule.NativeCqbrHurtIdleName;
    internal const string NativeKnifeIdleName = LeonNativeGaitModule.NativeKnifeIdleName;
    internal static readonly int NativeIdleState = LeonNativeGaitModule.NativeIdleState;
    internal static readonly int NativeHurtIdleState = LeonNativeGaitModule.NativeHurtIdleState;
    internal static readonly int NativeCqbrIdleState = LeonNativeGaitModule.NativeCqbrIdleState;
    internal static readonly int NativeKnifeIdleState = LeonNativeGaitModule.NativeKnifeIdleState;
    internal static (string name, string start, string loop, string stop, int startExit, int loopEntry, int loopFrames, int stopExit, float commonPhase)[] NativeGaits => LeonNativeGaitModule.NativeGaits;
    internal const string BasicRunLeanParameter = LeonNativeGaitModule.BasicRunLeanParameter;
    internal static (string clip, int exitFrame, int loopEntry)[] BasicRunTurns => LeonNativeGaitModule.BasicRunTurns;
    internal static (string state, string clip, int exitFrame, int loopEntry)[] NativeStances => LeonNativeGaitModule.NativeStances;
    internal static string[] NativeIdleVariationNames => LeonNativeGaitModule.NativeIdleVariationNames;
    internal const float NativeCqbrRevealTime = LeonNativeGaitModule.NativeCqbrRevealTime;
    internal const float NativeCqbrGripTime = LeonNativeGaitModule.NativeCqbrGripTime;

    internal const string PistolBreathLayerName = LeonStationaryBreathModule.PistolBreathLayerName;
    internal const string PistolBreathStateName = LeonStationaryBreathModule.PistolBreathStateName;
    internal const string W870BreathLayerName = LeonStationaryBreathModule.W870BreathLayerName;
    internal const string W870BreathStateName = LeonStationaryBreathModule.W870BreathStateName;
    internal const string CqbrBreathLayerName = LeonStationaryBreathModule.CqbrBreathLayerName;
    internal const string CqbrBreathStateName = LeonStationaryBreathModule.CqbrBreathStateName;

    internal const float NativeCqbrShotSeconds = LeonNativeCqbrAimModule.NativeCqbrShotSeconds;
    internal const string NativeCqbrStandingReload = LeonNativeWeaponActionModule.NativeCqbrStandingReload;
    internal const string NativeCqbrCrouchReload = LeonNativeWeaponActionModule.NativeCqbrCrouchReload;
    internal const int NativeCqbrStandingReloadAction = LeonNativeWeaponActionModule.NativeCqbrStandingReloadAction;
    internal const int NativeCqbrCrouchReloadAction = LeonNativeWeaponActionModule.NativeCqbrCrouchReloadAction;
    internal const int NativeCqbrReloadFrames = LeonNativeWeaponActionModule.NativeCqbrReloadFrames;
    internal const float NativeCqbrMagazineDetachTime = LeonNativeWeaponActionModule.NativeCqbrMagazineDetachTime;
    internal const float NativeCqbrMagazineCommitTime = LeonNativeWeaponActionModule.NativeCqbrMagazineCommitTime;
    internal const float NativeCqbrBoltReleaseTime = LeonNativeWeaponActionModule.NativeCqbrBoltReleaseTime;

    internal const int PistolHolsterAction = LeonNativeWeaponActionModule.PistolHolsterAction;
    internal const int PistolEquipAction = LeonNativeWeaponActionModule.PistolEquipAction;
    internal const string PistolHolsterState = LeonNativeWeaponActionModule.PistolHolsterState;
    internal const string PistolEquipState = LeonNativeWeaponActionModule.PistolEquipState;
    internal const int PistolDrawFrames = LeonNativeWeaponActionModule.PistolDrawFrames;
    internal const int PistolHolsterFrames = LeonNativeWeaponActionModule.PistolHolsterFrames;
    internal const int PistolDrawContactFrame = LeonNativeWeaponActionModule.PistolDrawContactFrame;
    internal const int PistolRevealFrame = LeonNativeWeaponActionModule.PistolRevealFrame;
    internal const int PistolStowFrame = LeonNativeWeaponActionModule.PistolStowFrame;
    internal const int PistolReloadFrames = LeonNativeWeaponActionModule.PistolReloadFrames;
    internal const int PistolMagazineCommitFrame = LeonNativeWeaponActionModule.PistolMagazineCommitFrame;
    internal const int PistolEmptyMagazineDetachFrame = LeonNativeWeaponActionModule.PistolEmptyMagazineDetachFrame;
    internal const int PistolTacticalMagazineDetachFrame = LeonNativeWeaponActionModule.PistolTacticalMagazineDetachFrame;
    internal const int PistolSlideReleaseFrame = LeonNativeWeaponActionModule.PistolSlideReleaseFrame;

    internal const int W870HolsterAction = LeonNativeWeaponActionModule.W870HolsterAction;
    internal const int W870EquipAction = LeonNativeWeaponActionModule.W870EquipAction;
    internal const string W870HolsterName = LeonNativeWeaponActionModule.W870HolsterName;
    internal const string W870EquipName = LeonNativeWeaponActionModule.W870EquipName;
    internal const string HolsterSourceWeapon = LeonNativeWeaponActionModule.HolsterSourceWeapon;
    internal const int W870DrawFrames = LeonNativeWeaponActionModule.W870DrawFrames;
    internal const int W870HolsterFrames = LeonNativeWeaponActionModule.W870HolsterFrames;
    internal const int W870RevealFrame = LeonNativeWeaponActionModule.W870RevealFrame;
    internal const int W870GripFrame = LeonNativeWeaponActionModule.W870GripFrame;
    internal const int W870StowFrame = LeonNativeWeaponActionModule.W870StowFrame;

    internal static string BasicRunTurnStateName(string prefix, string clip) => LeonNativeGaitModule.BasicRunTurnStateName(prefix, clip);
    internal static string NativeGaitStateName(string pace, string phase) => LeonNativeGaitModule.NativeGaitStateName(pace, phase);
    internal static string NativeCqbrStateName(string pace, string phase) => LeonNativeGaitModule.NativeCqbrStateName(pace, phase);
    internal static string NativeKnifeStateName(string pace, string phase) => LeonNativeGaitModule.NativeKnifeStateName(pace, phase);
    internal static bool TryCheckLoopFootstepPhaseCrossing(float previousPhase, float currentPhase, float leftContact, float rightContact, out bool isLeftFoot)
        => LeonNativeGaitModule.TryCheckLoopFootstepPhaseCrossing(previousPhase, currentPhase, leftContact, rightContact, out isLeftFoot);
    internal static string PistolAimStateName(PistolAimPose pose) => LeonNativePistolAimModule.PistolAimStateName(pose);
    internal static string NativeCqbrPoseName(string pose) => LeonNativeCqbrAimModule.NativeCqbrPoseName(pose);
    internal static string W870PoseName(W870Pose pose) => LeonNativeW870AimModule.W870PoseName(pose);
    internal static string PistolReloadStateName(bool empty, bool crouched) => LeonNativeWeaponActionModule.PistolReloadStateName(empty, crouched);
    internal static int PistolReloadAction(bool empty, bool crouched) => LeonNativeWeaponActionModule.PistolReloadAction(empty, crouched);
    internal static string W870ReloadStateName(W870ReloadStage stage, bool crouched) => LeonNativeWeaponActionModule.W870ReloadStateName(stage, crouched);
    internal static int W870ReloadAction(W870ReloadStage stage, bool crouched) => LeonNativeWeaponActionModule.W870ReloadAction(stage, crouched);

    internal Vector3 NativeGaitDirection => GaitModule.NativeGaitDirection;
    internal bool CanUseBasicGait => GaitModule.CanUseBasicGait;
    internal bool IsBasicGaitActive => GaitModule.IsBasicGaitActive;
    internal bool IsBasicWalkBraking => GaitModule.IsBasicWalkBraking;
    internal bool IsBasicRunTurning => GaitModule.IsBasicRunTurning;
    internal bool IsBasicRunning => GaitModule.IsBasicRunning;
    internal bool IsNativeDirectionalMoving => GaitModule.IsNativeDirectionalMoving;
    internal bool IsNativeGaitMoving => GaitModule.IsNativeGaitMoving;
    internal bool IsNativeJogging => GaitModule.IsNativeJogging;
    internal bool IsNativeSprintStopping => GaitModule.IsNativeSprintStopping;
    internal bool IsRisingForFirearm => GaitModule.IsRisingForFirearm;
    internal bool SupportsNativeCrouch => GaitModule.SupportsNativeCrouch;
    internal bool SupportsNativeInjury => GaitModule.SupportsNativeInjury;
    internal bool SupportsNativeCqbr => GaitModule.SupportsNativeCqbr;
    internal bool SupportsNativeKnifeGait => GaitModule.SupportsNativeKnifeGait;
    internal bool IsNativeCqbrCarrying => GaitModule.IsNativeCqbrCarrying;
    internal bool IsNativeW870Carrying => GaitModule.IsNativeW870Carrying;
    internal bool IsNativePistolCarrying => GaitModule.IsNativePistolCarrying;
    internal bool SupportsNativeLongGunCrouch => GaitModule.SupportsNativeLongGunCrouch;
    internal bool OwnsNativeLoopFootsteps => GaitModule.OwnsNativeLoopFootsteps;

    internal void CancelBasicGaitTransition() => GaitModule.CancelBasicGaitTransition();
    internal bool CanUseNativeDirectionalGait(NativeDirection direction, bool nativeAim, bool injured)
        => GaitModule.CanUseNativeDirectionalGait(direction, nativeAim, injured);
    internal bool UsesNativeDirectionalRootMotion() => GaitModule.UsesNativeDirectionalRootMotion();
    internal bool CanUseNativeGait(bool crouching, bool injured) => GaitModule.CanUseNativeGait(crouching, injured);
    internal void DriveNativeGait(Vector3 heading, float inputMagnitude, bool sprint, bool crouching, bool injured,
        NativeDirection direction, bool nativeAim, bool basicGait, bool running, bool forwardRun, float runLean,
        Vector3 facing, float planarSpeed)
        => GaitModule.DriveNativeGait(heading, inputMagnitude, sprint, crouching, injured, direction, nativeAim,
            basicGait, running, forwardRun, runLean, facing, planarSpeed);
    internal void HoldNativeInjuryDuringKnifeAction() => GaitModule.HoldNativeInjuryDuringKnifeAction();
    internal void ResetNativeGaitToIdleImmediate() => GaitModule.ResetNativeGaitToIdleImmediate();
    internal void ReleaseNativeGait(bool moving, bool crouching = false) => GaitModule.ReleaseNativeGait(moving, crouching);
    internal bool TryReadNativeGaitDirection(out Vector3 direction) => GaitModule.TryReadNativeGaitDirection(out direction);
    internal bool TrySampleNativeLoopFootstep(float planarSpeed, out bool isLeftFoot, out NativeActionAudio.Pace pace)
        => GaitModule.TrySampleNativeLoopFootstep(planarSpeed, out isLeftFoot, out pace);
    internal void ReadNativeFootContacts(out bool left, out bool right) => GaitModule.ReadNativeFootContacts(out left, out right);
    private void WriteLegacyCrouchParameter() => GaitModule.WriteLegacyCrouchParameter();

    internal bool TryReadStandingBreath(out float phase, out float weight) => BreathModule.TryReadStandingBreath(out phase, out weight);

    internal bool UsesNativePistolAim => PistolAimModule.UsesNativePistolAim;
    internal bool NativePistolOwnsAimArms => PistolAimModule.NativePistolOwnsAimArms;
    internal bool NativePistolFireCycleActive => PistolAimModule.NativePistolFireCycleActive;
    internal bool NativePistolBlocksFire => PistolAimModule.NativePistolBlocksFire;
    internal bool CanShowAimReticle => PistolAimModule.CanShowAimReticle;
    internal float NativePistolAimCorrectionWeight => PistolAimModule.NativePistolAimCorrectionWeight;
    internal bool TryPlayNativePistolDryFire() => PistolAimModule.TryPlayDryFire();

    internal bool NativeCqbrOwnsAimArms => CqbrAimModule.NativeCqbrOwnsAimArms;
    internal bool NativeCqbrBlocksFire => CqbrAimModule.NativeCqbrBlocksFire;
    internal float NativeCqbrAimCorrectionWeight => CqbrAimModule.NativeCqbrAimCorrectionWeight;
    internal bool ReadNativeCqbrMechanism(out float progress, out bool last, out bool dry)
        => CqbrAimModule.ReadNativeCqbrMechanism(out progress, out last, out dry);
    internal void TryPlayNativeCqbrDryFire() => CqbrAimModule.TryPlayDryFire();

    internal bool SupportsNativeW870Aim => W870AimModule.SupportsNativeW870Aim;
    internal bool NativeW870OwnsAimArms => W870AimModule.NativeW870OwnsAimArms;
    internal bool NativeW870ShotActive => W870AimModule.NativeW870ShotActive;
    internal bool NativeW870FireCycleActive => W870AimModule.NativeW870FireCycleActive;
    internal bool TryReadSpringfieldBolt(out float progress)
    {
        return W870AimModule.TryReadSpringfieldBolt(out progress);
    }

    internal bool TryReadSpringfieldWeaponAction(out WeaponActionType action, out W870ReloadStage reloadStage, out float progress)
    {
        return WeaponActionModule.TryReadSpringfieldWeaponAction(out action, out reloadStage, out progress);
    }
    internal bool NativeW870BlocksFire => W870AimModule.NativeW870BlocksFire;
    internal float NativeW870AimCorrectionWeight => W870AimModule.NativeW870AimCorrectionWeight;
    internal bool TryReadW870ShotPumpPhase(out float phase) => W870AimModule.TryReadW870ShotPumpPhase(out phase);
    internal bool TryPlayNativeW870DryFire() => W870AimModule.TryPlayDryFire();

    internal bool SupportsNativePistolSwitch => WeaponActionModule.SupportsNativePistolSwitch;
    internal bool NativePistolHolsterActive => WeaponActionModule.NativePistolHolsterActive;
    internal bool NativePistolEquipActive => WeaponActionModule.NativePistolEquipActive;
    internal bool NativePistolReloadActive => WeaponActionModule.NativePistolReloadActive;
    internal bool NativePistolEmptyReload => WeaponActionModule.NativePistolEmptyReload;
    internal W870ReloadStage W870Stage => WeaponActionModule.W870Stage;
    internal bool NativeW870ReloadActive => WeaponActionModule.NativeW870ReloadActive;
    internal bool SupportsNativeW870Switch => WeaponActionModule.SupportsNativeW870Switch;
    internal bool NativeCqbrReloadActive => WeaponActionModule.NativeCqbrReloadActive;
    internal bool StingrayReloadActive => WeaponActionModule.StingrayReloadActive;

    internal bool HasDedicatedSwitchPair(WeaponType weapon)
    {
        return WeaponActionModule.HasDedicatedSwitchPair(weapon);
    }
    internal bool UsesNativeReloadLayerFade => WeaponActionModule.UsesNativeReloadLayerFade;
    internal bool PreservesNativeReloadGait => WeaponActionModule.PreservesNativeReloadGait;
    internal bool IsNativePistolSwitchPlaying() => WeaponActionModule.IsNativePistolSwitchPlaying();
    internal bool TryReadNativePistolReload(out float progress) => WeaponActionModule.TryReadNativePistolReload(out progress);
    internal bool IsNativeW870SwitchPlaying() => WeaponActionModule.IsNativeW870SwitchPlaying();
    internal bool IsNativeW870ReloadPlaying() => WeaponActionModule.IsNativeW870ReloadPlaying();
    internal void AdvanceNativeW870Reload(W870ReloadStage stage) => WeaponActionModule.AdvanceNativeW870Reload(stage);
    internal bool TryReadNativeCqbrReload(out float progress) => WeaponActionModule.TryReadNativeCqbrReload(out progress);

    public bool IsFullBodyLayerExitComplete
    {
        get
        {
            if (animator == null || !IsValid)
            {
                return true;
            }

            return actionLayerWeights.IsFullBodyLayerExitComplete(animator, LayerFullBodyAction);
        }
    }

    void Start()
    {
        knifeModule = GetComponent<KnifeCombatModule>();
        throwableHandler = GetComponent<LeonWeaponHandler>();
        ownerController = GetComponent<ILeonDriverHost>();
        if (animator == null)
        {
            animator = GetComponent<Animator>();
        }

        validationPerformed = false;
        ValidateAnimatorContract();
        qteFullBodyLayerExitBlendDuration = Mathf.Clamp(qteFullBodyLayerExitBlendDuration, MinimumQTEFullBodyLayerExitBlendDuration, MaximumQTEFullBodyLayerExitBlendDuration);
        if (animator != null)
        {
            actionLayerWeights.SyncFromAnimator(animator, LayerWeaponAction, LayerFullBodyAction);
            injuredLayerWeight = animator.GetLayerWeight(LayerInjured);
            injuredLowerLayerWeight = animator.GetLayerWeight(LayerInjuredLowerBody);
        }
    }

    /// <summary>
    /// 初始化动画器契约：设置图层权重和参数默认值。
    /// 在写任何参数前先验证。
    /// </summary>
    public bool InitializeAnimatorContract(WeaponType initialWeaponType)
    {
        if (animator == null)
        {
            return false;
        }

        if (initialWeaponType != WeaponType.Pistol && initialWeaponType != WeaponType.Rifle && initialWeaponType != WeaponType.Shotgun
            && initialWeaponType != WeaponType.SpringfieldM1903 && initialWeaponType != WeaponType.RiotGun
            && initialWeaponType != WeaponType.Stingray && initialWeaponType != WeaponType.Knife)
        {
            return false;
        }

        if (!ValidateAnimatorContract())
        {
            return false;
        }

        animator.SetLayerWeight(LayerBase, 1f);
        currentWeaponType = initialWeaponType;
        isCrouching = false;
        currentAiming = false;
        ResetThrowableLegs();
        longGunCrouchLayerExitPending = false;
        animator.SetLayerWeight(LayerRifleCrouch, 0f);
        longGunCrouchLayerWeight = 0f;
        longGunCrouchLayerBlendStart = 0f;
        longGunCrouchLayerTarget = 0f;
        longGunCrouchLayerBlendElapsed = 0f;
        blendLongGunCrouchLayer = false;
        animator.SetLayerWeight(LayerAim, 0f);
        animator.SetLayerWeight(LayerFire, 1f);
        ResetInjuredLayerState();
        actionLayerWeights.ResetAllState(animator, LayerWeaponAction, LayerFullBodyAction);
        activeFullBodyAction = FullBodyActionType.None;
        activeMeleeOnWeaponLayer = FullBodyActionType.None;
        animator.SetInteger(HashWeaponAction, 0);
        animator.SetInteger(HashFullBodyAction, 0);
        animator.SetFloat(HashAim, 0f);
        SetKnifeModeImmediate(initialWeaponType == WeaponType.Knife);
        animator.SetFloat(HashTurnAngle, 0f);
        animator.SetBool(HashSprint, false);
        animator.SetBool(HashCrouch, false);
        animator.ResetTrigger(HashFire);
        CancelNormalDoorPass(true);
        if (initialWeaponType == WeaponType.Knife)
        {
            animator.SetFloat(HashWeaponType, 0f);
        }
        else
        {
            SetWeaponType(initialWeaponType);
        }

        return true;
    }

    private bool CanWrite()
    {
        return animator != null && ValidateAnimatorContract();
    }

    void Update()
    {
        if (itemPickup == null)
        {
            TryGetComponent(out itemPickup);
        }
        if (itemPickup != null)
        {
            itemPickup.RestoreBoneOverridesBeforeDriver();
        }
        Action beforeDriverUpdateHandler = BeforeDriverUpdate;
        if (beforeDriverUpdateHandler != null)
        {
            beforeDriverUpdateHandler();
        }
        if (knifePoseSampler != null)
        {
            knifePoseSampler.RestoreUnderlyingPose();
        }

        if (animator == null)
        {
            return;
        }

        if (supportsReloadSpeedMultiplier)
        {
            animator.SetFloat(HashReloadSpeedMultiplier, DamageResolutionModule.ActiveReloadSpeedMultiplier);
        }

        UpdateWeaponActionLayerWeight();
        UpdateFullBodyLayerWeight();
        UpdateThrowablePose();
        UpdateHitRecoveryLayers();
        UpdateInjuredLayerWeight();
        UpdateInjuredLowerLayerWeight();
        UpdateKnifeModeBlend();
        UpdateLongGunCrouchLayerExit();
        UpdateLongGunCrouchLayerBlend();
        UpdateNativeGunPose();
        BreathModule.UpdateAll(
            PistolAimModule.IsHoldingAim,
            PistolAimModule.NativePistolFireCycleActive,
            W870AimModule.IsW870AimPose,
            W870AimModule.NativeW870FireCycleActive || W870AimModule.IsDryFiring,
            CqbrAimModule.IsHoldingAim,
            CqbrAimModule.IsFiringOrDryFiring);
        UpdateNormalDoorPassLayer();
    }

    private void UpdateNativeGunPose()
    {
        if (currentWeaponType != WeaponType.Pistol)
        {
            PistolAimModule.End();
        }

        if (currentWeaponType == WeaponType.Shotgun)
        {
            CqbrAimModule.Tick();
            W870AimModule.Tick();
        }
        else
        {
            W870AimModule.Tick();
            CqbrAimModule.Tick();
        }

        if (currentWeaponType == WeaponType.Pistol)
        {
            PistolAimModule.Tick();
        }

        UpdateNativeKnifeCarry();
    }

    private void UpdateKnifeModeBlend()
    {
        if (!blendKnifeMode)
        {
            return;
        }

        float duration = Mathf.Max(0.01f, knifeModeBlendDuration);
        currentKnifeMode = Mathf.MoveTowards(currentKnifeMode, targetKnifeMode, Time.deltaTime / duration);
        animator.SetFloat(HashKnifeMode, Mathf.SmoothStep(0f, 1f, currentKnifeMode));
        if (Mathf.Approximately(currentKnifeMode, targetKnifeMode))
        {
            blendKnifeMode = false;
        }
    }

    private void UpdateWeaponActionLayerWeight()
    {
        actionLayerWeights.TickWeaponLayerWeight(
            animator,
            LayerWeaponAction,
            HashWeaponAction,
            WeaponActionModule.UsesNativeWeaponLayerFade,
            weaponActionLayerSmoothExitDuration,
            LeonNativeWeaponActionModule.NativeReloadEnterBlendSeconds,
            LeonNativeWeaponActionModule.NativeReloadExitBlendSeconds,
            weaponActionLayerBlendDuration,
            Time.deltaTime);
    }

    // ================================================================
    // 受伤显示模式：两个受伤层职责互斥
    // ================================================================
    /// <summary>当前受伤显示模式</summary>
    public InjuredPresentationMode InjuredPresentation => injuredPresentation;

    /// <summary>
    /// 根据武器、瞄准、蹲伏与逻辑受伤状态求值目标显示模式。
    /// </summary>
    private InjuredPresentationMode ResolvePresentationMode()
    {
        if (!injuredLayerActive)
        {
            return InjuredPresentationMode.Normal;
        }

        if (isCrouching)
        {
            return InjuredPresentationMode.Suppressed;
        }

        return ResolveModeForWeapon(currentWeaponType);
    }

    /// <summary>
    /// 请求受伤状态切换。延迟请求只记录逻辑目标，等待受击恢复阶段消费。
    /// </summary>
    public void RequestInjuredState(bool injured, bool deferUntilHitRecovery)
    {
        injuredLayerActive = injured;
        if (deferUntilHitRecovery)
        {
            hasPendingInjuredTarget = true;
            pendingInjuredTarget = injured;
            return;
        }

        hasPendingInjuredTarget = false;
        // 分支选出的受伤图层进入持续时间。
        float selectedValue1;
        if (injuredLayerActive)
        {
            selectedValue1 = injuredLayerEnterDuration;
        }
        else
        {
            selectedValue1 = injuredLayerExitDuration;
        }

        ApplyPresentationMode(selectedValue1);
    }

    /// <summary>
    /// 消费待处理的受伤目标，在受击开始退出的同一帧以受击恢复专用时长执行交接。
    /// </summary>
    public void BeginPendingInjuredTransition()
    {
        if (!hasPendingInjuredTarget)
        {
            return;
        }

        hasPendingInjuredTarget = false;
        // 分支选出的受伤命中恢复进入持续时间。
        float selectedValue2;
        if (injuredLayerActive)
        {
            selectedValue2 = injuredHitRecoveryEnterDuration;
        }
        else
        {
            selectedValue2 = injuredLayerExitDuration;
        }

        ApplyPresentationMode(selectedValue2);
    }

    /// <summary>
    /// 清除待处理的受伤层目标（死亡、初始化或管线失效时使用）。
    /// </summary>
    public void ClearPendingInjuredTransition()
    {
        hasPendingInjuredTarget = false;
        hasPendingInjuredPresentation = false;
    }

    /// <summary>是否存在等待受击恢复阶段消费的受伤层目标</summary>
    public bool HasPendingInjuredTransition => hasPendingInjuredTarget;
    /// <summary>受伤移动层当前逻辑目标状态（蹲伏抑制期间仍保持该目标）。</summary>
    public bool InjuredLayerActive => injuredLayerActive;

    /// <summary>
    /// 请求切枪时只记录目标受伤显示模式，不改变两个受伤层。
    /// Holster 播放期间保持旧模式。
    /// </summary>
    public void PrepareInjuredWeaponSwitch(WeaponType target)
    {
        if (!injuredLayerActive || isCrouching)
        {
            hasPendingInjuredPresentation = false;
            return;
        }

        hasPendingInjuredPresentation = true;
        pendingInjuredPresentation = ResolveModeForWeapon(target);
    }

    private InjuredPresentationMode ResolveModeForWeapon(WeaponType weapon)
    {
        if (weapon == WeaponType.Rifle || weapon == WeaponType.Shotgun)
        {
            if (currentAiming && (weapon == WeaponType.Rifle && SupportsNativeCqbr
                || weapon == WeaponType.Shotgun && SupportsNativeW870Aim))
            {
                // 举枪移动的基础层提供前后及横移腿部，伤势步速由移动控制器处理。
                return InjuredPresentationMode.Suppressed;
            }
            return InjuredPresentationMode.LowerBodyOnly;
        }

        if (weapon == WeaponType.Pistol && currentAiming)
        {
            return InjuredPresentationMode.LowerBodyOnly;
        }

        return InjuredPresentationMode.SingleHandFullBody;
    }

    /// <summary>
    /// 武器提交阶段在武器动作层遮挡下交叉淡化两个受伤层。
    /// 避免单手全身姿态和双手下身姿态在同一帧硬切。
    /// </summary>
    public void CommitInjuredWeaponSwitchPresentation(WeaponType target)
    {
        if (!injuredLayerActive)
        {
            hasPendingInjuredPresentation = false;
            injuredPresentation = InjuredPresentationMode.Normal;
            SetInjuredLayersImmediate(0f, 0f);
            return;
        }

        if (isCrouching)
        {
            injuredPresentation = InjuredPresentationMode.Suppressed;
        }
        else
        {
            if (hasPendingInjuredPresentation)
            {
                injuredPresentation = pendingInjuredPresentation;
            }
            else
            {
                injuredPresentation = ResolveModeForWeapon(target);
            }
        }

        hasPendingInjuredPresentation = false;
        StartInjuredBlendsForMode(injuredPresentation, injuredWeaponSwapDuration, injuredWeaponSwapDuration);
    }

    /// <summary>
    /// 手枪瞄准不属于切枪，保留平滑交换：
    /// 进入瞄准：全身层 1→0，下身层 0→1，时长 0.14 秒；
    /// 退出瞄准：全身层 0→1，下身层 1→0，时长 0.18 秒。
    /// 两个受伤层同步同一状态机与归一化时间，腿部保持同一姿势。
    /// </summary>
    public void RefreshInjuredPresentationForAim(bool aiming)
    {
        if (!injuredLayerActive || isCrouching)
        {
            return;
        }

        InjuredPresentationMode target = ResolvePresentationMode();
        if (target == injuredPresentation)
        {
            return;
        }

        injuredPresentation = target;
        float swapDuration;
        if (aiming)
        {
            swapDuration = injuredAimSwapDuration;
        }
        else
        {
            swapDuration = injuredAimReleaseSwapDuration;
        }

        StartInjuredBlendsForMode(target, swapDuration, swapDuration);
    }

    /// <summary>
    /// 重置受伤显示模式到当前状态的求值结果（蹲伏变化、小刀模式等使用）。
    /// </summary>
    public void ResetInjuredPresentation()
    {
        // 分支选出的受伤图层进入持续时间。
        float selectedValue6;
        if (injuredLayerActive)
        {
            selectedValue6 = injuredLayerEnterDuration;
        }
        else
        {
            selectedValue6 = injuredLayerExitDuration;
        }

        ApplyPresentationMode(selectedValue6);
    }

    private void ApplyPresentationMode(float duration)
    {
        if (animator == null)
        {
            return;
        }

        InjuredPresentationMode target = ResolvePresentationMode();
        injuredPresentation = target;
        StartInjuredBlendsForMode(target, duration, duration);
    }

    private void StartInjuredBlendsForMode(InjuredPresentationMode mode, float moveDuration, float lowerDuration)
    {
        float moveTarget;
        float lowerTarget;
        ResolveLayerWeightsForMode(mode, out moveTarget, out lowerTarget);
        if (GaitModule.NativeInjuryPoseActive)
        {
            moveTarget = 0f;
            lowerTarget = 0f;
        }
        StartInjuredMoveBlend(moveTarget, moveDuration);
        StartInjuredLowerBlend(lowerTarget, lowerDuration);
    }

    /// <summary>
    /// 计算指定模式下两个受伤层的目标权重。
    /// 单手全身层与双手下身层保持互斥。
    /// </summary>
    /// <param name="moveTarget">移动目标。输出参数，由本入口写入并交给调用方。</param>
    /// <param name="lowerTarget">下部目标。输出参数，由本入口写入并交给调用方。</param>
    private static void ResolveLayerWeightsForMode(InjuredPresentationMode mode, out float moveTarget, out float lowerTarget)
    {
        switch (mode)
        {
            case InjuredPresentationMode.SingleHandFullBody:
                moveTarget = 1f;
                lowerTarget = 0f;
                break;
            case InjuredPresentationMode.LowerBodyOnly:
                moveTarget = 0f;
                lowerTarget = 1f;
                break;
            case InjuredPresentationMode.Normal:
            case InjuredPresentationMode.Suppressed:
            default:
                moveTarget = 0f;
                lowerTarget = 0f;
                break;
        }
    }

    private void StartInjuredMoveBlend(float target, float duration)
    {
        // 正在向同一目标混合时保持现有进度，避免重复受击时重置权重
        if (blendInjuredLayer && Mathf.Approximately(injuredLayerTarget, target))
        {
            return;
        }

        injuredLayerWeight = animator.GetLayerWeight(LayerInjured);
        if (!blendInjuredLayer && Mathf.Approximately(injuredLayerWeight, target))
        {
            return;
        }

        injuredLayerBlendStart = injuredLayerWeight;
        injuredLayerTarget = target;
        injuredLayerBlendDuration = Mathf.Max(0.01f, duration);
        injuredLayerBlendElapsed = 0f;
        blendInjuredLayer = true;
    }

    private void StartInjuredLowerBlend(float target, float duration)
    {
        if (blendInjuredLowerLayer && Mathf.Approximately(injuredLowerTarget, target))
        {
            return;
        }

        injuredLowerLayerWeight = animator.GetLayerWeight(LayerInjuredLowerBody);
        if (!blendInjuredLowerLayer && Mathf.Approximately(injuredLowerLayerWeight, target))
        {
            return;
        }

        injuredLowerBlendStart = injuredLowerLayerWeight;
        injuredLowerTarget = target;
        injuredLowerBlendDuration = Mathf.Max(0.01f, duration);
        injuredLowerBlendElapsed = 0f;
        blendInjuredLowerLayer = true;
    }

    private void UpdateInjuredLayerWeight()
    {
        if (!blendInjuredLayer || animator == null)
        {
            return;
        }

        injuredLayerBlendElapsed = Mathf.Min(injuredLayerBlendElapsed + Time.deltaTime, injuredLayerBlendDuration);
        float progress = injuredLayerBlendElapsed / injuredLayerBlendDuration;
        injuredLayerWeight = Mathf.Lerp(injuredLayerBlendStart, injuredLayerTarget, progress);
        animator.SetLayerWeight(LayerInjured, injuredLayerWeight);
        if (injuredLayerBlendElapsed >= injuredLayerBlendDuration)
        {
            injuredLayerWeight = injuredLayerTarget;
            blendInjuredLayer = false;
        }
    }

    private void UpdateInjuredLowerLayerWeight()
    {
        if (!blendInjuredLowerLayer || animator == null)
        {
            return;
        }

        injuredLowerBlendElapsed = Mathf.Min(injuredLowerBlendElapsed + Time.deltaTime, injuredLowerBlendDuration);
        float progress = injuredLowerBlendElapsed / injuredLowerBlendDuration;
        injuredLowerLayerWeight = Mathf.Lerp(injuredLowerBlendStart, injuredLowerTarget, progress);
        animator.SetLayerWeight(LayerInjuredLowerBody, injuredLowerLayerWeight);
        if (injuredLowerBlendElapsed >= injuredLowerBlendDuration)
        {
            injuredLowerLayerWeight = injuredLowerTarget;
            blendInjuredLowerLayer = false;
        }
    }

    /// <summary>
    /// 同帧立即写入两个受伤层权重（仅切枪提交与死亡/初始化使用）。
    /// </summary>
    private void SetInjuredLayersImmediate(float moveWeight, float lowerWeight)
    {
        blendInjuredLayer = false;
        injuredLayerWeight = moveWeight;
        injuredLayerTarget = moveWeight;
        animator.SetLayerWeight(LayerInjured, moveWeight);
        blendInjuredLowerLayer = false;
        injuredLowerLayerWeight = lowerWeight;
        injuredLowerTarget = lowerWeight;
        animator.SetLayerWeight(LayerInjuredLowerBody, lowerWeight);
    }

    /// <summary>
    /// 立即清零两个受伤层并清除待处理目标。
    /// 仅用于初始化和死亡。
    /// </summary>
    private void ResetInjuredLayerState()
    {
        injuredLayerActive = false;
        injuredPresentation = InjuredPresentationMode.Normal;
        hasPendingInjuredTarget = false;
        pendingInjuredTarget = false;
        hasPendingInjuredPresentation = false;
        SetInjuredLayersImmediate(0f, 0f);
    }

    private void UpdateFullBodyLayerWeight()
    {
        actionLayerWeights.TickFullBodyLayerWeight(
            animator,
            LayerFullBodyAction,
            Time.frameCount,
            activeFullBodyAction,
            qteFullBodyLayerExitBlendDuration,
            fullBodyLayerEntryBlendDuration,
            knifeFullBodyLayerBlendDuration,
            Time.deltaTime,
            out bool shouldCheckClearAfterFade);
        if (shouldCheckClearAfterFade)
        {
            ClearFullBodyActionAfterFadeIfReady();
        }
    }

    internal bool IsFullBodyLayerFadingOut
    {
        get
        {
            return activeFullBodyAction == FullBodyActionType.None && VisibleFullBodyWeight > 0.01f;
        }
    }

    private void ClearFullBodyActionAfterFadeIfReady()
    {
        if (!actionLayerWeights.TryConsumeClearAfterFade(animator, HashFullBodyAction, VisibleFullBodyWeight))
        {
            return;
        }

        if (activeFullBodyAction == FullBodyActionType.ItemPickup)
        {
            activeFullBodyAction = FullBodyActionType.None;
            pickupEarlyCancelExit = false;
        }
    }

    private void PrepareFullBodyLayerEntry(int stateHash, float normalizedStart = 0f)
    {
        actionLayerWeights.PrepareFullBodyLayerEntry(animator, LayerFullBodyAction, stateHash, normalizedStart, Time.frameCount);
    }

    private void CancelPendingFullBodyLayerEntry()
    {
        actionLayerWeights.CancelPendingFullBodyLayerEntry();
    }

    private void BlendWeaponActionLayerTo(float targetWeight)
    {
        actionLayerWeights.BlendWeaponActionLayerTo(animator, LayerWeaponAction, targetWeight);
    }

    /// <summary>武器动作层的瞬时权重（供切枪提交检查是否达到遮挡阈值）。</summary>
    public float WeaponActionLayerWeight
    {
        get
        {
            if (animator != null)
            {
                return animator.GetLayerWeight(LayerWeaponAction);
            }
            else
            {
                return 0f;
            }
        }
    }

    /// <summary>
    /// 切枪提交前确保武器动作层达到满权重，禁止暴露底层切换。
    /// </summary>
    public void EnsureWeaponActionLayerFullWeight()
    {
        if (animator == null || !IsValid)
        {
            return;
        }

        actionLayerWeights.EnsureWeaponActionLayerFullWeight(animator, LayerWeaponAction);
    }

    public float ReadStartStepDisplacementRatio()
    {
        if (animator == null || !animator.isActiveAndEnabled)
        {
            return 1f;
        }

        var state = animator.GetCurrentAnimatorStateInfo(LayerBase);
        if (animator.IsInTransition(LayerBase))
        {
            var lowerOneState = animator.GetNextAnimatorStateInfo(LayerBase);
            if (lowerOneState.shortNameHash == startStepState)
            {
                state = lowerOneState;
            }
        }

        if (state.shortNameHash == HashBaseIdle || state.shortNameHash == recoverStepState || state.shortNameHash == inPlaceTurnState)
        {
            return 0f;
        }

        if (state.shortNameHash != startStepState)
        {
            return 1f;
        }

        // 脚尚在承重时只转移重心，迈出第一步后再接上循环步速。
        return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.03f, 0.48f, state.normalizedTime));
    }

    public void SetMovement(float horizontal, float vertical, float magnitude, bool sprint)
    {
        if (!CanWrite())
        {
            return;
        }

        if (traversalLandingBasePoseLocked)
        {
            hasInjuredSnappedDirection = false;
            animator.SetFloat(HashHorizontal, 0f);
            animator.SetFloat(HashVertical, 0f);
            animator.SetFloat(HashInputMagnitude, 0f);
            animator.SetBool(HashSprint, false);
            return;
        }

        Vector2 animationDirection = new Vector2(horizontal, vertical);
        if (injuredLayerActive && !isCrouching && magnitude > 0.01f && animationDirection.sqrMagnitude > 0.0001f)
        {
            animationDirection.Normalize();
            Vector2 candidate = SnapToEightDirections(animationDirection);
            if (hasInjuredSnappedDirection)
            {
                float candidateDot = Vector2.Dot(animationDirection, candidate);
                float currentDot = Vector2.Dot(animationDirection, injuredSnappedDirection);
                if (candidateDot - currentDot < injuredDirectionHysteresis)
                {
                    candidate = injuredSnappedDirection;
                }
            }

            injuredSnappedDirection = candidate;
            hasInjuredSnappedDirection = true;
            horizontal = candidate.x;
            vertical = candidate.y;
        }
        else
        {
            hasInjuredSnappedDirection = false;
        }

        animator.SetFloat(HashHorizontal, horizontal);
        animator.SetFloat(HashVertical, vertical);
        animator.SetFloat(HashInputMagnitude, magnitude);
        animator.SetBool(HashSprint, sprint);
    }

    /// <summary>
    /// 着地动作开始前把基础移动层归入中性站立姿态。
    /// 防止全身层淡出时暴露其下方的冲刺停止状态。
    /// </summary>
    public void PrepareTraversalLandingBasePose()
    {
        if (animator == null || !IsValid)
        {
            return;
        }

        // 玩家持续按住移动输入时直接保留当前位移驱动，不得强切基础待机导致闪回 Idle。
        if (ownerController != null && ownerController.MoveInput.sqrMagnitude > 0.0025f)
        {
            traversalLandingBasePoseLocked = false;
            Action syncHandler = OnSyncHeldMovementRequested;
            if (syncHandler != null)
            {
                syncHandler();
            }
            return;
        }

        traversalLandingBasePoseLocked = true;
        hasInjuredSnappedDirection = false;
        animator.SetFloat(HashHorizontal, 0f);
        animator.SetFloat(HashVertical, 0f);
        animator.SetFloat(HashInputMagnitude, 0f);
        animator.SetBool(HashSprint, false);

        int targetIdleState = HashBaseIdle;
        if (currentWeaponType == WeaponType.Rifle && animator.HasState(0, NativeCqbrIdleState))
        {
            targetIdleState = NativeCqbrIdleState;
        }
        else if (currentWeaponType == WeaponType.Knife && animator.HasState(0, NativeKnifeIdleState))
        {
            targetIdleState = NativeKnifeIdleState;
        }
        else if (animator.HasState(0, NativeIdleState))
        {
            if (injuredLayerActive && animator.HasState(0, NativeHurtIdleState))
            {
                targetIdleState = NativeHurtIdleState;
            }
            else
            {
                targetIdleState = NativeIdleState;
            }
        }

        animator.CrossFadeInFixedTime(targetIdleState, 0.08f, LayerBase, 0f);
    }

    /// <summary>
    /// 着地事务完全退出后允许基础移动层重新读取玩家输入。
    /// </summary>
    public void ReleaseTraversalLandingBasePose()
    {
        traversalLandingBasePoseLocked = false;
    }

    private static Vector2 SnapToEightDirections(Vector2 direction)
    {
        float sectorAngle = Mathf.PI * 0.25f;
        float angle = Mathf.Atan2(direction.x, direction.y);
        float snappedAngle = Mathf.Round(angle / sectorAngle) * sectorAngle;
        return new Vector2(Mathf.Sin(snappedAngle), Mathf.Cos(snappedAngle));
    }

    public void SetCrouching(bool crouching)
    {
        if (!CanWrite())
        {
            return;
        }

        isCrouching = crouching;
        WriteLegacyCrouchParameter();
        // 蹲伏时两个受伤层临时淡出，站起后按当前状态恢复
        ResetInjuredPresentation();
        if (crouching)
        {
            longGunCrouchLayerExitPending = false;
            // 分支选出的1f。
            float selectedValue11;
            if (IsLongGun(currentWeaponType) && !SupportsNativeLongGunCrouch)
            {
                selectedValue11 = 1f;
            }
            else
            {
                selectedValue11 = 0f;
            }

            BlendLongGunCrouchLayerTo(selectedValue11);
        }
        else if (IsLongGun(currentWeaponType) && animator.GetLayerWeight(LayerRifleCrouch) > 0f)
        {
            longGunCrouchLayerExitPending = true;
        }
        else
        {
            longGunCrouchLayerExitPending = false;
            BlendLongGunCrouchLayerTo(0f);
        }
    }

    public void SetAimAngles(float horizontalAngle, float verticalAngle)
    {
        if (!CanWrite())
        {
            return;
        }

        animator.SetFloat(HashHorAimAngle, Mathf.Clamp(horizontalAngle, -60f, 60f));
        animator.SetFloat(HashVerAimAngle, Mathf.Clamp(verticalAngle, -45f, 45f));
    }

    public void SetAimState(bool aiming)
    {
        if (!CanWrite())
        {
            return;
        }

        global::UnityEngine.Animator callReceiver14 = animator;
        // argumentValue13（按原顺序缓存的实参瞄准的哈希编号（动画参数或状态路径的哈希编号））：从瞄准的哈希编号读取一次后保存，供后续分支使用。按原表达式顺序保存一次求值结果，后续分支和调用复用此值，避免重新读取接收者或实参。使用位置：作为 Animator.SetFloat(int, float) 的参数。
        int argumentValue13 = HashAim;
        // 分支选出的1f。
        float selectedValue12;
        if (aiming)
        {
            selectedValue12 = 1f;
        }
        else
        {
            selectedValue12 = 0f;
        }

        callReceiver14.SetFloat(argumentValue13, selectedValue12);
        if (aiming && !currentAiming && !UsesNativePistolAim && !ProjectileBase.IsThrowable(currentWeaponType)
            && animator.HasState(LayerAim, aimPoseHash))
        {
            // 角度素材包含从平视转向目标的一秒过程；偏移层直接采样末端姿态。
            // 仅定位瞄准层，不跳过基础动作、收枪、掏枪或其他动作层。
            animator.Play(aimPoseHash, LayerAim, 1f);
        }

        currentAiming = aiming;
        UpdateNativeGunPose();
        // 手枪瞄准的受伤层交换保留平滑切换（0.14 秒进入 / 0.18 秒退出）
        RefreshInjuredPresentationForAim(aiming);
    }

    public void SetAimLayerWeight(float weight)
    {
        if (!CanWrite())
        {
            return;
        }

        compatibilityAimLayerWeight = Mathf.Clamp01(weight);
        float layerWeight = compatibilityAimLayerWeight;
        if (ProjectileBase.IsThrowable(currentWeaponType) || CqbrAimModule.CanDriveNativeCqbrAim || NativeCqbrOwnsAimArms
            || W870AimModule.CanDriveNativeW870Aim || NativeW870OwnsAimArms
            || NativePistolOwnsAimArms || (currentAiming && UsesNativePistolAim))
        {
            layerWeight = 0f;
        }
        animator.SetLayerWeight(LayerAim, layerWeight);
    }

    /// <summary>
    /// 切换基础层的小刀姿态分支。
    /// 该参数只在状态内部选择动画，不参与状态转换。
    /// </summary>
    public void SetKnifeMode(bool active)
    {
        if (!CanWrite())
        {
            return;
        }

        if (active && currentWeaponType != WeaponType.Knife)
        {
            currentWeaponType = WeaponType.Knife;
            longGunCrouchLayerExitPending = false;
            BlendLongGunCrouchLayerTo(0f);
        }

        currentKnifeMode = Mathf.Clamp01(animator.GetFloat(HashKnifeMode));
        if (active)
        {
            targetKnifeMode = 1f;
        }
        else
        {
            targetKnifeMode = 0f;
        }

        blendKnifeMode = !Mathf.Approximately(currentKnifeMode, targetKnifeMode);
        if (!blendKnifeMode)
        {
            animator.SetFloat(HashKnifeMode, targetKnifeMode);
        }
    }

    private void SetKnifeModeImmediate(bool active)
    {
        if (active)
        {
            currentKnifeMode = 1f;
        }
        else
        {
            currentKnifeMode = 0f;
        }

        targetKnifeMode = currentKnifeMode;
        blendKnifeMode = false;
        animator.SetFloat(HashKnifeMode, currentKnifeMode);
    }

    public float KnifeModeBlendValue => currentKnifeMode;

    public void SetTurnAngle(float angle)
    {
        if (!CanWrite())
        {
            return;
        }

        animator.SetFloat(HashTurnAngle, Mathf.Clamp(angle, -180f, 180f));
    }

    public void TriggerFire() => TriggerFire(false);

    internal void TriggerFire(bool lastRound)
    {
        if (!CanWrite())
        {
            return;
        }

        if (!PistolAimModule.TryPlayShot(lastRound) && !CqbrAimModule.TryPlayShot(lastRound) && !W870AimModule.TryPlayShot(lastRound))
        {
            animator.SetTrigger(HashFire);
        }
    }

    public bool SetWeaponType(WeaponType type)
    {
        if (!CanWrite())
        {
            return false;
        }

        float value;
        switch (type)
        {
            case WeaponType.Pistol:
                value = 0f;
                break;
            case WeaponType.Rifle:
                value = 1f;
                break;
            case WeaponType.Shotgun:
                value = 3f;
                break;
            case WeaponType.RiotGun:
                value = 8f;
                break;
            case WeaponType.Stingray:
                value = 9f;
                break;
            case WeaponType.SpringfieldM1903:
                value = 1f;
                break;
            case WeaponType.FragGrenade:
            case WeaponType.HeavyGrenade:
            case WeaponType.FlashGrenade:
                value = 6f;
                break;
            default:
                Debug.LogWarning("[LeonAnimatorDriver] 不支持的武器类型: " + type + "，已拒绝写入");
                return false;
        }

        animator.SetFloat(HashWeaponType, value);
        currentWeaponType = type;
        // SetWeaponType 不自动启动受伤层混合：
        // 切枪期间的受伤层切换由 CommitInjuredWeaponSwitchPresentation 在武器提交帧同帧执行。
        if (!isCrouching && !longGunCrouchLayerExitPending)
        {
            longGunCrouchLayerExitPending = false;
            BlendLongGunCrouchLayerTo(0f);
        }
        else if (isCrouching)
        {
            longGunCrouchLayerExitPending = false;
            // 分支选出的1f。
            float selectedValue17;
            if (IsLongGun(currentWeaponType) && !SupportsNativeLongGunCrouch)
            {
                selectedValue17 = 1f;
            }
            else
            {
                selectedValue17 = 0f;
            }

            BlendLongGunCrouchLayerTo(selectedValue17);
        }

        return true;
    }

    /// <summary>
    /// 长枪蹲伏层只在角色蹲下且持有步枪或霰弹枪时启用。
    /// 站立时保持零权重，避免空状态覆盖基础姿势。
    /// </summary>
    private void BlendLongGunCrouchLayerTo(float targetWeight)
    {
        if (animator == null)
        {
            return;
        }

        longGunCrouchLayerWeight = animator.GetLayerWeight(LayerRifleCrouch);
        longGunCrouchLayerBlendStart = longGunCrouchLayerWeight;
        longGunCrouchLayerTarget = Mathf.Clamp01(targetWeight);
        longGunCrouchLayerBlendElapsed = 0f;
        blendLongGunCrouchLayer = !Mathf.Approximately(longGunCrouchLayerWeight, longGunCrouchLayerTarget);
        if (!blendLongGunCrouchLayer)
        {
            animator.SetLayerWeight(LayerRifleCrouch, longGunCrouchLayerTarget);
        }
    }

    private void UpdateLongGunCrouchLayerBlend()
    {
        if (!blendLongGunCrouchLayer || animator == null)
        {
            return;
        }

        float duration = Mathf.Max(0.01f, longGunCrouchLayerBlendDuration);
        longGunCrouchLayerBlendElapsed = Mathf.Min(longGunCrouchLayerBlendElapsed + Time.deltaTime, duration);
        float progress = Mathf.SmoothStep(0f, 1f, longGunCrouchLayerBlendElapsed / duration);
        longGunCrouchLayerWeight = Mathf.Lerp(longGunCrouchLayerBlendStart, longGunCrouchLayerTarget, progress);
        animator.SetLayerWeight(LayerRifleCrouch, longGunCrouchLayerWeight);
        if (longGunCrouchLayerBlendElapsed >= duration)
        {
            blendLongGunCrouchLayer = false;
        }
    }

    private void UpdateLongGunCrouchLayerExit()
    {
        if (!longGunCrouchLayerExitPending || animator == null)
        {
            return;
        }

        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(LayerRifleCrouch);
        if (animator.IsInTransition(LayerRifleCrouch) || state.shortNameHash != HashRifleCrouchEmpty)
        {
            return;
        }

        longGunCrouchLayerExitPending = false;
        BlendLongGunCrouchLayerTo(0f);
    }

    private static bool IsLongGun(WeaponType type)
    {
        return type is WeaponType.Rifle or WeaponType.Shotgun or WeaponType.SpringfieldM1903
            or WeaponType.RiotGun or WeaponType.Stingray;
    }

    public void BeginWeaponAction(WeaponActionType actionType)
    {
        if (animator == null || !IsValid)
        {
            return;
        }

        if (actionType == WeaponActionType.None)
        {
            return;
        }

        CancelNormalDoorPass(false);

        if (actionType == WeaponActionType.Holster && SupportsNativeW870Switch)
        {
            animator.SetFloat(LeonNativeWeaponActionModule.HolsterSourceWeaponHash, animator.GetFloat(HashWeaponType));
        }
        BlendWeaponActionLayerTo(1f);
        int action = WeaponActionModule.ResolveWeaponActionParameter(actionType);
        if (actionType == WeaponActionType.Throw && supportsLowThrow
            && throwableHandler != null && throwableHandler.UseLowThrow)
        {
            action = lowThrowAction;
        }
        animator.SetInteger(HashWeaponAction, action);
    }

    internal void ExitReloadForQuickSelect()
    {
        if (animator == null || !IsValid)
        {
            return;
        }
        // 先交还换弹层，再允许下一次收枪命令。仅降权会让当前状态继续停在换弹尾帧。
        animator.SetInteger(HashWeaponAction, 0);
        animator.CrossFadeInFixedTime(weaponActionEmptyState, 0.12f, LayerWeaponAction, 0f);
        BlendWeaponActionLayerTo(0f);
    }

    internal bool IsQuickSelectLayerReady()
    {
        return animator != null && IsValid && !animator.IsInTransition(LayerWeaponAction)
            && animator.GetCurrentAnimatorStateInfo(LayerWeaponAction).shortNameHash == Animator.StringToHash("Empty");
    }

    internal void ExitInterruptedThrowableSwitch()
    {
        if (animator == null || !IsValid)
        {
            return;
        }

        animator.SetInteger(HashWeaponAction, 0);
        BlendWeaponActionLayerTo(0f);
    }

    public void EndWeaponAction()
    {
        if (animator == null || !IsValid)
        {
            return;
        }

        if (UsesNativeReloadLayerFade && (TryReadNativeCqbrReload(out _) || IsNativeW870ReloadPlaying() || TryReadNativePistolReload(out _))
            || WeaponActionModule.UsesWeaponEquipLayerFade || (NativePistolHolsterActive && IsNativePistolSwitchPlaying()))
        {
            if (actionLayerWeights.TargetWeaponActionLayerWeight > 0f)
            {
                BlendWeaponActionLayerTo(0f);
            }
            return;
        }

        animator.SetInteger(HashWeaponAction, 0);
    }

    /// <summary>
    /// 状态完全退出后将武器动作层权重平滑降为零。
    /// 不得在状态退出前调用。
    /// </summary>
    public void FinalizeWeaponActionLayer()
    {
        if (animator == null || !IsValid)
        {
            return;
        }

        BlendWeaponActionLayerTo(0f);
    }

    /// <summary>
    /// 从 Holster 连续进入 Equip，保持 L3 权重为1。
    /// 不清零 WeaponAction，不降图层权重。
    /// </summary>
    public void TransitionToEquip()
    {
        if (animator == null || !IsValid)
        {
            return;
        }

        animator.SetInteger(HashWeaponAction, WeaponActionModule.ResolveWeaponActionParameter(WeaponActionType.Equip));
    }

    private int hitUpperLayer = -1;
    private float hitUpperLayerWeight;
    private bool hitHandedOff;
    private float lightHitMoveStartFrame = -1f;
    private LeonHitDirection hitDirectionForRecovery;
    private readonly System.Collections.Generic.List<AnimatorClipInfo> hitLayerClipInfos = new System.Collections.Generic.List<AnimatorClipInfo>(2);
    internal bool HitMovementReleased { get; private set; }
    internal bool IsLightHitPose { get; private set; }
    // 分层回收时，全身层只保留下肢的剩余权重。动作退出按上身仍在播放的权重结算。
    private float VisibleFullBodyWeight
    {
        get
        {
            if (hitHandedOff && activeFullBodyAction == FullBodyActionType.Hit)
            {
                return actionLayerWeights.FullBodyLayerWeight;
            }
            return animator.GetLayerWeight(LayerFullBodyAction);
        }
    }

    private string ReadActiveHitClipName()
    {
        if (animator == null)
        {
            return null;
        }
        hitLayerClipInfos.Clear();
        animator.GetCurrentAnimatorClipInfo(LayerFullBodyAction, hitLayerClipInfos);
        for (int index = 0; index < hitLayerClipInfos.Count; index++)
        {
            AnimatorClipInfo info = hitLayerClipInfos[index];
            if (info.weight >= 0.5f && info.clip != null)
            {
                return info.clip.name;
            }
        }
        return null;
    }

    private void UpdateHitRecoveryLayers()
    {
        if (hitUpperLayer < 0)
        {
            return;
        }
        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(LayerFullBodyAction);
        if (activeFullBodyAction != FullBodyActionType.Hit || state.shortNameHash != HashFullBodyHit || actionLayerWeights.WaitingForFullBodyStateEntry)
        {
            if (hitUpperLayerWeight > 0f)
            {
                hitUpperLayerWeight = Mathf.MoveTowards(hitUpperLayerWeight, 0f, Time.deltaTime / AnimationLayerFadeConfig.HitUpperRecoveryFadeOutSeconds);
                animator.SetLayerWeight(hitUpperLayer, hitUpperLayerWeight);
            }
            else
            {
                animator.SetLayerWeight(hitUpperLayer, 0f);
            }
            if (activeFullBodyAction != FullBodyActionType.Hit && hitUpperLayerWeight <= 0f)
            {
                IsLightHitPose = false;
            }
            HitMovementReleased = false;
            hitHandedOff = false;
            return;
        }

        string activeClipName = ReadActiveHitClipName();
        LeonHitAnimationTimingConfig.TryGet(activeClipName, hitDirectionForRecovery, out LeonHitTimingEntry hitTiming);
        float releaseFrame = hitTiming.staggerReleaseFrame;
        if (releaseFrame <= 0f)
        {
            if (hitDirectionForRecovery == LeonHitDirection.Center)
            {
                releaseFrame = 42f;
            }
            else
            {
                releaseFrame = 46f;
            }
        }

        float splitFrames = AnimationLayerFadeConfig.HitLowerBodySplitBlendFrames;
        if (splitFrames < 1f)
        {
            splitFrames = 8f;
        }

        float handoffStartFrame = releaseFrame;
        if (hitTiming.supportsUpperBodySplit && releaseFrame > splitFrames)
        {
            handoffStartFrame = releaseFrame - splitFrames;
        }

        float frame = state.normalizedTime * state.length * AnimationLayerFadeConfig.SourceFrameRate;
        if (frame < handoffStartFrame)
        {
            return;
        }
        if (!IsLightHitPose && !hitHandedOff)
        {
            animator.Play("HitRecovery", hitUpperLayer, state.normalizedTime);
            hitHandedOff = true;
        }
        if (!HitMovementReleased && frame >= releaseFrame)
        {
            HitMovementReleased = true;
            var motion = GetComponent<LeonActionMotionDriver>();
            if (motion != null && motion.HitMotionActive)
            {
                motion.EndHitMotion();
                motion.SynchronizeNormalMotionPermission(LeonState.Walking);
            }
            Action actionWindowHandler = OnActionWindowOpened;
            if (actionWindowHandler != null)
            {
                actionWindowHandler();
            }
            if (ownerController != null && ownerController.MoveInput.sqrMagnitude > 0.0025f)
            {
                Action syncHandler = OnSyncHeldMovementRequested;
                if (syncHandler != null)
                {
                    syncHandler();
                }
            }
        }

        if (IsLightHitPose)
        {
            // 上身遮罩包含骨盆。站定时保留原片的压低、分腿和起身，不让待机双腿提前接管。
            // 移动许可仍按原帧开放，实际迈步时才让骨盆和双腿一起过渡到步态。
            if (!HitMovementReleased || activeFullBodyAction != FullBodyActionType.Hit)
            {
                return;
            }
            if (lightHitMoveStartFrame < 0f)
            {
                if (ownerController == null || ownerController.MoveInput.sqrMagnitude <= .0025f)
                {
                    return;
                }
                lightHitMoveStartFrame = frame;
            }
            float progress = (frame - lightHitMoveStartFrame) / splitFrames;
            actionLayerWeights.BlendLightHitToMovement(animator, LayerFullBodyAction, progress);
            return;
        }

        float lower = 1f - Mathf.SmoothStep(0f, 1f, (frame - handoffStartFrame) / splitFrames);
        // 保持 Hit 状态的时钟运转，退出事件仍由同一个动作事务接收。
        hitUpperLayerWeight = actionLayerWeights.CaptureHitHandoffWeight(animator, LayerFullBodyAction, lower, hitUpperLayer);
    }

    public void BeginHit(LeonHitDirection hitDirection)
    {
        BeginHit(hitDirection, LeonHitIntensity.Light);
    }

    public void BeginHit(LeonHitDirection hitDirection, LeonHitIntensity hitIntensity)
    {
        if (animator == null || !IsValid)
        {
            return;
        }

        hitUpperLayer = animator.GetLayerIndex("Native Hit Upper");
        HitMovementReleased = false;
        IsLightHitPose = hitIntensity == LeonHitIntensity.Light;
        lightHitMoveStartFrame = -1f;
        if (IsLightHitPose && hitUpperLayer >= 0)
        {
            hitUpperLayerWeight = 0f;
            animator.SetLayerWeight(hitUpperLayer, 0f);
        }
        hitDirectionForRecovery = hitDirection;
        hitHandedOff = false;
        animator.SetFloat(HashHitDir, (float)hitDirection);
        animator.SetFloat(HashHitIntensity, (float)hitIntensity);
        BeginFullBodyAction(FullBodyActionType.Hit);
    }

    /// <summary>在下半身释放走跑后主动打断受击上身尾段，平滑淡出两层受击权重并立即响应战斗或冲刺输入。</summary>
    public void CancelHitRecoveryForAction()
    {
        if (animator == null || !IsValid)
        {
            return;
        }

        CancelPendingFullBodyLayerEntry();
        actionLayerWeights.SetClearFullBodyActionAfterFade(false);
        activeFullBodyAction = FullBodyActionType.None;
        animator.SetInteger(HashFullBodyAction, 0);
        actionLayerWeights.BeginFullBodySimpleExitBlend();
        HitMovementReleased = false;
        hitHandedOff = false;
        if (hitUpperLayer >= 0 && hitUpperLayerWeight > 0f)
        {
            hitUpperLayerWeight = Mathf.MoveTowards(hitUpperLayerWeight, 0f, Time.deltaTime / AnimationLayerFadeConfig.HitUpperRecoveryFadeOutSeconds);
            animator.SetLayerWeight(hitUpperLayer, hitUpperLayerWeight);
        }
        BeginPendingInjuredTransition();
    }

    public void EndHit()
    {
        EndFullBodyAction();
    }

    /// <summary>开始或推进全身动作。第4层权重在整个事务期间保持为一。</summary>
    internal const string NativeKnifeCarryStateName = "NativeKnifeCarry";
    internal const int NativeKnifeHideFrames = 36;
    internal const int NativeKnifeConcealFrame = 15;
    private static readonly int NativeKnifeCarryState = Animator.StringToHash(NativeKnifeCarryStateName);
    private bool nativeKnifeCarryActive;
    internal bool SupportsNativeKnifeCarry => IsValid && animator.HasState(LayerRifleCrouch, NativeKnifeCarryState);
    internal bool IsBlendingOutKnifePose => knifePoseExiting && !releasedThrustPose;
    internal bool IsKnifePoseExiting
    {
        get
        {
            return knifePoseExiting;
        }
    }

    private void UpdateNativeKnifeCarry()
    {
        bool carry = currentWeaponType == WeaponType.Knife && targetKnifeMode > 0f && SupportsNativeKnifeCarry
            && !GaitModule.IsKnifeCarrySuppressedByGait;
        if (nativeKnifeCarryActive == carry)
        {
            return;
        }

        nativeKnifeCarryActive = carry;
        if (carry)
        {
            animator.Play(NativeKnifeCarryState, LayerRifleCrouch, 0f);
            BlendLongGunCrouchLayerTo(1f);
        }
        else if (currentWeaponType == WeaponType.Knife)
        {
            BlendLongGunCrouchLayerTo(0f);
        }
    }

    private bool independentKnifePause;
    private float legacyParrySpeed;
    private bool releasedThrustPose;
    private float releasedThrustElapsed;

    internal void SetLegacyParryHitStop(bool enabled)
    {
        if (animator == null)
        {
            legacyParrySpeed = 0f;
            return;
        }
        if (enabled)
        {
            if (animator.speed > 0f)
            {
                legacyParrySpeed = animator.speed;
                animator.speed = 0f;
            }
            return;
        }
        if (legacyParrySpeed > 0f && Mathf.Approximately(animator.speed, 0f))
        {
            animator.speed = legacyParrySpeed;
        }
        legacyParrySpeed = 0f;
    }
    private float knifePauseFrontSpeed = 1f;
    public bool PlayIndependentKnifeClip(KnifeActionConfiguration clip, float blend, float offset)
    {
        if (animator == null || !IsValid || clip == null || clip.clip == null)
        {
            return false;
        }

        int state = Animator.StringToHash(clip.StatePath);
        if (!animator.HasState(LayerWeaponAction, state))
        {
            return false;
        }

        activeMeleeOnWeaponLayer = FullBodyActionType.KnifeQuickAttack;
        activeFullBodyAction = FullBodyActionType.KnifeQuickAttack;
        animator.SetInteger(HashFullBodyAction, (int)FullBodyActionType.KnifeQuickAttack);
        animator.SetInteger(HashWeaponAction, 0);
        CancelPendingFullBodyLayerEntry();
        actionLayerWeights.ResetFullBodyLayerImmediate(animator, LayerFullBodyAction, false);
        BlendWeaponActionLayerTo(1f);
        animator.CrossFadeInFixedTime(state, Mathf.Max(.001f, blend), LayerWeaponAction, Mathf.Max(0, offset));
        if (knifeModule != null && knifeModule.configuration.poseSkeleton != null)
        {
            if (knifePoseSampler == null)
            {
                knifePoseSampler = new KnifePoseSampler(knifeModule.configuration, animator);
            }

            float poseBlend = blend;
            float elapsedBlend = 0f;
            if (GameArchitecture.KnifeCombatRules.IsReaction(clip.action))
            {
                // 弹反动作从接触标记开始取姿势，接触当帧就显示出来。
                elapsedBlend = Mathf.Max(.001f, poseBlend);
            }
            else if (!knifePoseActive)
            {
                poseBlend = Mathf.Max(poseBlend, knifePoseEnterBlendDuration);
            }

            knifePoseSampler.BeginBlend(poseBlend, elapsedBlend);
            if (!knifePoseActive)
            {
                knifeLocomotionTime = 0;
                knifeMovementMode = 0;
                knifeGuardTurnTime = 0f;
                knifeGuardTurnWeight = 0f;
                knifeGuardTurnMode = 0;
            }

            slashRecoveryPose = clip.action == GameArchitecture.KnifeAction.PrimarySlashRecovery ||
                clip.action == GameArchitecture.KnifeAction.BackslashRecovery ||
                clip.action == GameArchitecture.KnifeAction.ThirdSlashRecovery;
            knifePoseActive = true;
            knifePoseExiting = false;
            // 独立采样器负责完整姿态。底层保留正常枪械求值，供退出时连续衔接。
            actionLayerWeights.ResetWeaponLayerImmediate(animator, LayerWeaponAction);
        }

        return true;
    }

    public void SetKnifeLocalHitStop(bool pause)
    {
        if (animator == null || pause == independentKnifePause)
        {
            return;
        }

        independentKnifePause = pause;
        if (pause)
        {
            knifePauseFrontSpeed = animator.speed;
            animator.speed = 0;
        }
        else if (Mathf.Approximately(animator.speed, 0))
        {
            animator.speed = knifePauseFrontSpeed;
        }
    }

    public void EndIndependentKnifeClip(bool releasedThrust = false)
    {
        BeginKnifePoseExit();
        releasedThrustPose = releasedThrust && knifePoseExiting;
        releasedThrustElapsed = 0f;
        if (releasedThrustPose)
        {
            knifePoseSampler.BeginBlend(.08f, 0f);
        }
        SetKnifeLocalHitStop(false);
        EndFullBodyAction();
        FinalizeFullBodyActionLayer();
    }

    private void BeginKnifePoseExit()
    {
        if (!knifePoseActive)
        {
            return;
        }

        if (knifePoseSampler != null)
        {
            float duration = knifePoseExitBlendDuration;
            if (slashRecoveryPose)
            {
                // 待机层在全身动作释放后重新求值，保留收刀余势跨过这一段。
                duration = Mathf.Max(duration, .34f);
            }
            knifePoseSampler.BeginBlend(duration, 0);
            knifePoseExiting = true;
        }

        knifePoseActive = false;
        // 降权不会退出状态。必须回到武器空状态，后续换弹和收放枪才有合法入口。
        animator.SetInteger(HashWeaponAction, 0);
        animator.Play(weaponActionEmptyState, LayerWeaponAction, 0f);
        actionLayerWeights.ResetWeaponLayerImmediate(animator, LayerWeaponAction);
    }

    private void LateUpdate()
    {
        if (EnemyAIManager.HasInstance)
        {
            EnemyAIManager.Instance.ResolveStandingImpacts();
        }

        if (knifeModule != null)
        {
            // 敌人已在动画求值后提交接触，先裁定反应，再提交本帧实际刀姿。
            knifeModule.ResolveIncomingContacts();
        }

        if (itemPickup == null)
        {
            TryGetComponent(out itemPickup);
        }
        if (itemPickup != null)
        {
            itemPickup.RestoreBoneOverridesBeforeDriver();
        }

        if (knifePoseActive && (knifeModule == null || !knifeModule.Active))
        {
            // 规则结束的同一帧就保住最后显示姿态，不能等接触结算后再启动过渡。
            BeginKnifePoseExit();
        }

        if (knifePoseActive && knifeModule != null && knifeModule.Active)
        {
            KnifeActionConfiguration action = knifeModule.configuration.Find(knifeModule.CurrentAction);
            if (action != null && action.sourceClip != null && knifePoseSampler != null)
            {
                float delta = Time.deltaTime;
                if (knifeModule.IsHitStop)
                {
                    delta = 0;
                }

                Vector3 velocity = transform.InverseTransformDirection(ownerController.HorizontalSpeed);
                int mode = 0;
                float nominalSpeed = 1.83f;
                if (!action.HasPlanarRoot && velocity.sqrMagnitude > .0025f)
                {
                    if (Mathf.Abs(velocity.x) > Mathf.Abs(velocity.z))
                    {
                        mode = 3;
                        nominalSpeed = 1.51f;
                        if (velocity.x > 0)
                        {
                            mode = 4;
                            nominalSpeed = 1.95f;
                        }
                    }
                    else
                    {
                        mode = 1;
                        if (velocity.z < 0)
                        {
                            mode = 2;
                            nominalSpeed = 1.68f;
                        }
                    }
                }

                bool guardStanding = mode == 0 && knifeModule.IsHoldingGuardPose && ownerController.IsGrounded;
                AnimationClip guardTurn = null;
                if (guardStanding)
                {
                    guardTurn = UpdateKnifeGuardTurn(delta);
                    if (guardTurn != null)
                    {
                        mode = knifeGuardTurnMode;
                    }
                }
                else
                {
                    knifeGuardTurnMode = 0;
                    knifeGuardTurnTime = 0f;
                    knifeGuardTurnWeight = 0f;
                }

                if (mode != knifeMovementMode)
                {
                    if (guardStanding && mode == 0 && ownerController.MoveInput.sqrMagnitude <= .01f
                        && (knifeMovementMode == KnifeGuardTurnLeftMode || knifeMovementMode == KnifeGuardTurnRightMode))
                    {
                        knifePoseSampler.BeginGuardTurnSettle();
                    }
                    else
                    {
                        knifePoseSampler.BeginBlend(.12f, 0);
                    }
                    knifeMovementMode = mode;
                }

                knifeLocomotionTime += delta * velocity.magnitude / nominalSpeed;
                bool originalGrip = action.action == GameArchitecture.KnifeAction.OutwardDeflectionNormal || action.action == GameArchitecture.KnifeAction.OutwardDeflectionPerfect;
                AnimationClip source = action.sourceClip;
                if (knifeModule.HasConfirmedThrustHit && action.confirmedHitClip != null)
                {
                    source = action.confirmedHitClip;
                    if (knifeHitBlendInstance != knifeModule.CurrentInstance)
                    {
                        knifeHitBlendInstance = knifeModule.CurrentInstance;
                        knifePoseSampler.BeginBlend(knifeModule.configuration.contactBlend, 0f);
                    }
                }
                // 抬刀按动作时间连续采样，弹反输入过期由 HUD 提示。
                float sampleTime = action.SourceTimeAt(knifeModule.CurrentActionTime);
                float lowerBodyTime = knifeLocomotionTime;
                float movementWeight = 1f;
                float guardTorsoLead = 0f;
                if (guardTurn != null)
                {
                    lowerBodyTime = knifeGuardTurnTime;
                    movementWeight = knifeGuardTurnWeight;
                    guardTorsoLead = Mathf.Clamp(knifeModule.GuardEntryHeadingError * .24f, -24f, 24f) * movementWeight;
                }
                knifePoseSampler.Sample(source, sampleTime, mode, lowerBodyTime, movementWeight, originalGrip, guardTurn, guardTorsoLead);
                float poseDelta = delta;
                if (GameArchitecture.KnifeCombatRules.IsReaction(action.action))
                {
                    // 接触姿态需要在局部停顿中完成短混合，动作时间仍停在接触标记。
                    poseDelta = Time.deltaTime;
                }

                float lowerBodySettle = 0f;
                float standingGuardRelease = -1f;
                bool steadySlashHips = false;
                float poseWeight = 1f;
                if (action.action == GameArchitecture.KnifeAction.LowerGuard && !knifeModule.IsFinishingThrust)
                {
                    float progress = Mathf.InverseLerp(action.sourceStart, action.sourceStart + action.timing.duration, sampleTime);
                    poseWeight = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.38f, .96f, progress));
                    if (mode == 0)
                    {
                        standingGuardRelease = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, .96f, progress));
                    }
                }
                else if (mode == 0 && (action.action == GameArchitecture.KnifeAction.PrimarySlashRecovery ||
                    action.action == GameArchitecture.KnifeAction.BackslashRecovery ||
                    action.action == GameArchitecture.KnifeAction.ThirdSlashRecovery))
                {
                    steadySlashHips = true;
                    // 原地横挥的收刀片段带横向踏步。下盘从最后一帧挥击连续回到实时待机。
                    float progress = Mathf.Clamp01((float)knifeModule.CurrentActionTime / Mathf.Max(.01f, (float)action.timing.duration));
                    standingGuardRelease = Mathf.SmoothStep(0f, .9f, progress);
                    poseWeight = 1f - Mathf.SmoothStep(0f, .82f, Mathf.InverseLerp(.12f, 1f, progress));
                }
                else if (mode == 0 && !action.sourceClip.humanMotion && action.action == GameArchitecture.KnifeAction.ThrustRecovery)
                {
                    // 在收招尾段先把站姿交回基础层，再让接地系统恢复。
                    float progress = Mathf.InverseLerp(action.timing.duration - .26f, action.timing.duration,
                        (float)knifeModule.CurrentActionTime);
                    lowerBodySettle = Mathf.SmoothStep(0f, 1f, progress);
                }
                knifePoseSampler.Apply(poseDelta, lowerBodySettle, poseWeight, standingGuardRelease: standingGuardRelease,
                    guardTurning: guardTurn != null, guardStanding: guardStanding && ownerController.MoveInput.sqrMagnitude <= .01f,
                    steadySlashHips: steadySlashHips);
                if (knifeFootsteps == null)
                {
                    TryGetComponent(out knifeFootsteps);
                }

                if (knifeFootsteps != null)
                {
                    knifeFootsteps.SampleKnifeFootsteps(mode, knifePoseSampler.LocomotionClip, lowerBodyTime,
                        knifePoseSampler.ReadLeftFootHeightDifference(), delta > 0f);
                }
                // 原版刀姿求值之后先通知 IK 叠加视线俯仰，再派发握持视觉应用，锁定三步执行顺序。
                DispatchKnifePostPoseCallbacks();
            }
        }
        else if (knifePoseExiting && knifePoseSampler != null)
        {
            bool pickup = ownerController != null && ownerController.IsItemPickupActive;
            bool interrupted = ownerController == null || ownerController.CurrentState == LeonState.Dead || ownerController.CurrentState == LeonState.Staggered || ownerController.CurrentState == LeonState.QTE
                || ownerController.CurrentState == LeonState.Traversing && !pickup;
            if (interrupted)
            {
                knifePoseExiting = false;
                releasedThrustPose = false;
                knifePoseSampler.ReleasePresentation();
            }
            else if (releasedThrustPose)
            {
                if (pickup || ownerController.HasActiveFullBodyAction
                    || ownerController.HasPendingWeaponSwitch)
                {
                    // 拾取伸手时从当前收势快速交接，避免过长刀姿覆盖吃掉伸手动作前段造成快进感。
                    releasedThrustPose = false;
                    float handoffDuration = .10f;
                    if (pickup)
                    {
                        handoffDuration = .06f;
                    }
                    knifePoseSampler.BeginBlend(handoffDuration, 0f);
                    knifePoseExiting = knifePoseSampler.ApplyExit(Time.deltaTime);
                }
                else
                {
                    UpdateReleasedThrustPose();
                }
            }
            else
            {
                knifePoseExiting = knifePoseSampler.ApplyExit(Time.deltaTime);
            }
        }

        if (knifeModule != null)
        {
            knifeModule.ResolveContactsAfterPose();
        }
    }

    /// <summary>
    /// 按严格两阶段顺序派发小刀姿态后处理事件：先请求视线俯仰 IK，再通知握持视觉更新。
    /// </summary>
    internal void DispatchKnifePostPoseCallbacks()
    {
        Action knifeAimHandler = OnKnifeAimAfterPoseRequested;
        if (knifeAimHandler != null)
        {
            knifeAimHandler();
        }

        Action knifePoseAppliedHandler = OnKnifePoseApplied;
        if (knifePoseAppliedHandler != null)
        {
            knifePoseAppliedHandler();
        }
    }

    private AnimationClip UpdateKnifeGuardTurn(float delta)
    {
        var configuration = knifeModule.configuration;
        if (configuration.guardTurnLeft == null || configuration.guardTurnRight == null)
        {
            return null;
        }

        float turn = 0f;
        if (delta > 0f && knifeModule.GuardViewFrame == Time.frameCount)
        {
            turn = knifeModule.GuardTurnDelta;
        }

        bool turning = Mathf.Abs(turn) > Mathf.Max(.12f, 10f * delta);
        if (!turning && delta > 0f)
        {
            knifeGuardTurnMode = 0;
            knifeGuardTurnTime = 0f;
            knifeGuardTurnWeight = 0f;
            return null;
        }
        if (turning)
        {
            int requestedMode = KnifeGuardTurnRightMode;
            if (turn < 0f)
            {
                requestedMode = KnifeGuardTurnLeftMode;
            }
            if (knifeGuardTurnMode != requestedMode)
            {
                knifeGuardTurnMode = requestedMode;
                knifeGuardTurnTime = 0f;
            }
            knifeGuardTurnWeight = Mathf.MoveTowards(knifeGuardTurnWeight, 1f, delta * 8f);
        }
        if (knifeGuardTurnWeight <= 0f)
        {
            return null;
        }

        AnimationClip clip = configuration.guardTurnRight;
        if (knifeGuardTurnMode == KnifeGuardTurnLeftMode)
        {
            clip = configuration.guardTurnLeft;
        }
        if (turning)
        {
            knifeGuardTurnTime += Mathf.Abs(turn) / KnifeGuardTurnCycleAngle * clip.length;
        }
        return clip;
    }

    private void UpdateReleasedThrustPose()
    {
        var lower = knifeModule.configuration.Find(GameArchitecture.KnifeAction.LowerGuard);
        releasedThrustElapsed += Time.deltaTime;
        if (lower == null || lower.sourceClip == null || releasedThrustElapsed >= lower.timing.duration)
        {
            releasedThrustPose = false;
            knifePoseExiting = false;
            knifePoseSampler.ReleasePresentation();
            return;
        }

        float sampleTime = lower.sourceStart + releasedThrustElapsed;
        float weight = 1f - Mathf.SmoothStep(0f, 1f,
            Mathf.InverseLerp(lower.timing.duration - .18f, lower.timing.duration, releasedThrustElapsed));
        knifePoseSampler.Sample(lower.sourceClip, sampleTime, 0, 0f);
        knifePoseSampler.Apply(Time.deltaTime, 1f, weight);
    }

    private void OnDisable()
    {
        ResetThrowableLegs();
        CancelNormalDoorPass(true);
        SetLegacyParryHitStop(false);
        releasedThrustPose = false;
        knifePoseActive = false;
        knifePoseExiting = false;
        SetKnifeLocalHitStop(false);
        activeFullBodyAction = FullBodyActionType.None;
        activeMeleeOnWeaponLayer = FullBodyActionType.None;
        actionLayerWeights.ResetAllState(animator, LayerWeaponAction, LayerFullBodyAction);
        if (knifePoseSampler != null)
        {
            knifePoseSampler.Dispose();
            knifePoseSampler = null;
        }
    }

    public bool BeginFullBodyAction(FullBodyActionType actionType, float normalizedStart = 0f)
    {
        if (animator == null || !IsValid)
        {
            return false;
        }

        if (actionType == FullBodyActionType.None || actionType == FullBodyActionType.Death)
        {
            return false;
        }

        if (actionType == FullBodyActionType.VillageGateOpen && !animator.HasState(LayerFullBodyAction, HashFullBodyGateOpen))
        {
            return false;
        }

        animator.SetInteger(HashFullBodyAction, (int)actionType);
        activeFullBodyAction = actionType;
        actionLayerWeights.SetClearFullBodyActionAfterFade(false);
        CancelPendingFullBodyLayerEntry();
        CancelNormalDoorPass(false);
        actionLayerWeights.ClearQTEFullBodyExitFlag();
        if (actionType == FullBodyActionType.KnifeQuickAttack || actionType == FullBodyActionType.KnifeParry)
        {
            activeMeleeOnWeaponLayer = actionType;
            BlendWeaponActionLayerTo(1f);
            actionLayerWeights.ResetFullBodyLayerImmediate(animator, LayerFullBodyAction, true);
            return true;
        }

        if (activeMeleeOnWeaponLayer != FullBodyActionType.None)
        {
            activeMeleeOnWeaponLayer = FullBodyActionType.None;
            BlendWeaponActionLayerTo(0f);
        }

        if (actionType == FullBodyActionType.ItemPickup)
        {
            PrepareFullBodyLayerEntry(pickupStateHash, 0f);
            return true;
        }

        if (TryGetPreparedFullBodyStateHash(actionType, out int /* 状态哈希编号。 */ stateHash))
        {
            if (actionType == FullBodyActionType.WindowClimbThrough)
            {
                if (useHighWindowClimb)
                {
                    stateHash = HashFullBodyHighWindowClimb;
                }
                else if (useFenceVault)
                {
                    stateHash = HashFullBodyFenceVault;
                }
                useHighWindowClimb = false;
                useFenceVault = false;
            }

            PrepareFullBodyLayerEntry(stateHash, normalizedStart);
            return true;
        }

        if (ShouldBlendFullBodyLayer(actionType))
        {
            actionLayerWeights.BeginFullBodyEntryBlend(animator, LayerFullBodyAction);
        }
        else
        {
            actionLayerWeights.BeginFullBodyImmediate(animator, LayerFullBodyAction);
        }

        return true;
    }

    public bool AdvanceFullBodyAction(FullBodyActionType actionType, float transitionDuration, float normalizedTime = 0f)
    {
        if (animator == null || !IsValid)
        {
            return false;
        }

        if (!TryGetPreparedFullBodyStateHash(actionType, out int /* 状态哈希编号。 */ stateHash))
        {
            return false;
        }

        animator.SetInteger(HashFullBodyAction, (int)actionType);
        activeFullBodyAction = actionType;
        actionLayerWeights.SetClearFullBodyActionAfterFade(false);
        activeMeleeOnWeaponLayer = FullBodyActionType.None;
        CancelPendingFullBodyLayerEntry();
        actionLayerWeights.BeginFullBodyImmediate(animator, LayerFullBodyAction);
        float offset = Mathf.Clamp01(normalizedTime);
        if (actionType == FullBodyActionType.WindowDropLand && offset <= 0f)
        {
            offset = Mathf.Max(0f, LeonDropContact.RollContactTime - transitionDuration);
        }
        animator.CrossFadeInFixedTime(stateHash, Mathf.Max(0.01f, transitionDuration), LayerFullBodyAction, offset);
        return true;
    }

    /// <summary>
    /// 着地收尾与基础移动层做短暂权重交接。
    /// </summary>
    private readonly System.Collections.Generic.List<AnimatorClipInfo> landingClips = new();

    internal bool TryReadLandingRollTime(out float time)
    {
        time = 0f;
        if (animator == null || activeFullBodyAction != FullBodyActionType.WindowDropLand)
        {
            return false;
        }

        var state = animator.GetCurrentAnimatorStateInfo(LayerFullBodyAction);
        landingClips.Clear();
        if (animator.IsInTransition(LayerFullBodyAction))
        {
            var next = animator.GetNextAnimatorStateInfo(LayerFullBodyAction);
            if (next.shortNameHash == HashFullBodyWindowDropLand)
            {
                state = next;
                animator.GetNextAnimatorClipInfo(LayerFullBodyAction, landingClips);
            }
        }
        if (landingClips.Count == 0)
        {
            animator.GetCurrentAnimatorClipInfo(LayerFullBodyAction, landingClips);
        }

        if (state.shortNameHash != HashFullBodyWindowDropLand)
        {
            return false;
        }

        foreach (var info in landingClips)
        {
            if (info.clip != null && (info.clip.name == LeonDropContact.RollLandingClipName || info.clip.name == "LeonTraverse_0374"))
            {
                time = state.normalizedTime * info.clip.length;
                return true;
            }
        }
        return false;
    }

    public void EndTraversalLanding(bool fastPickupExit = false)
    {
        if (animator == null || !IsValid)
        {
            return;
        }

        if (activeFullBodyAction == FullBodyActionType.ItemPickup)
        {
            pickupEarlyCancelExit = fastPickupExit;
        }
        else
        {
            pickupEarlyCancelExit = false;
        }

        CancelPendingFullBodyLayerEntry();
        actionLayerWeights.BeginFullBodyExitBlend(VisibleFullBodyWeight, true);
        ClearFullBodyActionAfterFadeIfReady();
    }

    public void EndFullBodyAction()
    {
        if (animator == null || !IsValid)
        {
            return;
        }

        CancelPendingFullBodyLayerEntry();
        bool qteAction = IsQTEAction(activeFullBodyAction);
        bool fullBodyLayerVisible = VisibleFullBodyWeight > 0.01f;
        if (activeMeleeOnWeaponLayer != FullBodyActionType.None)
        {
            actionLayerWeights.SetClearFullBodyActionAfterFade(false);
            animator.SetInteger(HashFullBodyAction, 0);
            BlendWeaponActionLayerTo(0f);
            return;
        }

        bool fadeWhileStateIsPlaying = qteAction || activeFullBodyAction == FullBodyActionType.Hit
            || MeleeActionKinds.IsWoodenBox(activeFullBodyAction) || MeleeActionKinds.IsEnemyKick(activeFullBodyAction);
        if (fadeWhileStateIsPlaying && fullBodyLayerVisible)
        {
            actionLayerWeights.BeginFullBodyExitBlend(VisibleFullBodyWeight, true);
            ClearFullBodyActionAfterFadeIfReady();
            return;
        }

        actionLayerWeights.SetClearFullBodyActionAfterFade(false);
        animator.SetInteger(HashFullBodyAction, 0);
        if (ShouldBlendFullBodyLayer(activeFullBodyAction))
        {
            actionLayerWeights.BeginFullBodySimpleExitBlend();
        }
        else if (qteAction)
        {
            BeginQTEFullBodyExitBlend();
        }
    }

    public void FinalizeFullBodyActionLayer()
    {
        if (animator == null || !IsValid)
        {
            return;
        }

        CancelPendingFullBodyLayerEntry();
        if (activeMeleeOnWeaponLayer != FullBodyActionType.None)
        {
            activeMeleeOnWeaponLayer = FullBodyActionType.None;
            BlendWeaponActionLayerTo(0f);
            actionLayerWeights.ResetFullBodyLayerImmediate(animator, LayerFullBodyAction, false);
            activeFullBodyAction = FullBodyActionType.None;
            return;
        }

        bool shouldSmoothQTEExit = IsQTEAction(activeFullBodyAction) || activeFullBodyAction == FullBodyActionType.Hit || activeFullBodyAction == FullBodyActionType.WindowDropLand ||
            activeFullBodyAction == FullBodyActionType.WindowClimbThrough || activeFullBodyAction == FullBodyActionType.VillageGateOpen ||
            activeFullBodyAction == FullBodyActionType.ItemPickup || (activeFullBodyAction == FullBodyActionType.DoorBrace && doorBraceStateHash != 0);
        doorBraceStateHash = 0;
        activeFullBodyAction = FullBodyActionType.None;
        if (shouldSmoothQTEExit)
        {
            BeginQTEFullBodyExitBlend();
            return;
        }

        actionLayerWeights.ResetFullBodyLayerImmediate(animator, LayerFullBodyAction, true);
    }

    private void BeginQTEFullBodyExitBlend()
    {
        actionLayerWeights.BeginFullBodyExitBlend(VisibleFullBodyWeight, false);
    }

    private int doorBraceStateHash;

    internal bool PrepareDoorBrace(bool fromInteractKey, bool isMoving, bool isSprinting, bool isCrouchingState)
    {
        doorBraceStateHash = 0;
        if (animator == null || !IsValid)
        {
            return false;
        }

        string stateName;
        if (isCrouchingState)
        {
            stateName = "NativeDoorLockedCrouch";
        }
        else if (fromInteractKey)
        {
            if (isMoving && isSprinting)
            {
                stateName = "NativeDoorLockedJog";
            }
            else if (isMoving)
            {
                stateName = "NativeDoorLockedWalk";
            }
            else
            {
                stateName = "NativeDoorLockedRepeat";
            }
        }
        else if (isSprinting)
        {
            stateName = "NativeDoorLockedLightJog";
        }
        else
        {
            stateName = "NativeDoorLockedLightWalk";
        }

        int hash = Animator.StringToHash(stateName);
        if (!animator.HasState(LayerFullBodyAction, hash))
        {
            return false;
        }

        doorBraceStateHash = hash;
        return true;
    }

    internal const string DoorPassUpperBaseLayerName = "DoorPass Upper Base";
    internal const string DoorPassUpperAdditiveLayerName = "DoorPass Upper Additive";
    private const float DoorPassFadeInDuration = 0.06f;
    private const float DoorPassFadeOutDuration = 0.18f;
    private const float DoorPassExitNormalizedTime = 0.78f;
    private const float DoorPassAdditiveWeightRatio = 0.85f;
    private static readonly int HashDoorPassEmpty = Animator.StringToHash("Empty");

    private int layerDoorPassUpperBase = -1;
    private int layerDoorPassUpperAdditive = -1;
    private bool doorPassActive;
    private bool doorPassFadingOut;
    private float doorPassWeight;
    private int doorPassBaseStateHash;
    private int doorPassAddStateHash;
    private float doorPassElapsed;
    private float doorPassMaxDuration;

    private void ResolveDoorPassLayerIndices()
    {
        if (animator == null)
        {
            layerDoorPassUpperBase = -1;
            layerDoorPassUpperAdditive = -1;
            return;
        }

        layerDoorPassUpperBase = animator.GetLayerIndex(DoorPassUpperBaseLayerName);
        layerDoorPassUpperAdditive = animator.GetLayerIndex(DoorPassUpperAdditiveLayerName);
    }

    private void ApplyDoorPassLayerWeights(float baseWeight)
    {
        if (animator == null)
        {
            return;
        }

        if (layerDoorPassUpperBase >= 0 && layerDoorPassUpperBase < animator.layerCount)
        {
            animator.SetLayerWeight(layerDoorPassUpperBase, baseWeight);
        }

        if (layerDoorPassUpperAdditive >= 0 && layerDoorPassUpperAdditive < animator.layerCount)
        {
            animator.SetLayerWeight(layerDoorPassUpperAdditive, baseWeight * DoorPassAdditiveWeightRatio);
        }
    }

    internal bool TriggerNormalDoorPass(DoorController.NormalDoorPassStyle style)
    {
        if (animator == null || !IsValid)
        {
            return false;
        }

        ResolveDoorPassLayerIndices();
        if (layerDoorPassUpperBase < 0 || layerDoorPassUpperAdditive < 0)
        {
            return false;
        }

        string baseStateName;
        string addStateName;
        float fallbackDuration;
        if (style == DoorController.NormalDoorPassStyle.JogLeftHinge)
        {
            baseStateName = "NativeDoorPassJogL";
            addStateName = "NativeDoorPassJogLAdd";
            fallbackDuration = 1.333f;
        }
        else if (style == DoorController.NormalDoorPassStyle.WalkRightHinge)
        {
            baseStateName = "NativeDoorPassWalkR";
            addStateName = "NativeDoorPassWalkRAdd";
            fallbackDuration = 1.333f;
        }
        else if (style == DoorController.NormalDoorPassStyle.JogRightHinge)
        {
            baseStateName = "NativeDoorPassJogR";
            addStateName = "NativeDoorPassJogRAdd";
            fallbackDuration = 1.367f;
        }
        else if (style == DoorController.NormalDoorPassStyle.WalkCenter)
        {
            baseStateName = "NativeDoorPassWalkCenter";
            addStateName = "NativeDoorPassWalkCenterAdd";
            fallbackDuration = 1.833f;
        }
        else
        {
            baseStateName = "NativeDoorPassWalkL";
            addStateName = "NativeDoorPassWalkLAdd";
            fallbackDuration = 1.500f;
        }

        int baseHash = Animator.StringToHash(baseStateName);
        int addHash = Animator.StringToHash(addStateName);
        if (!animator.HasState(layerDoorPassUpperBase, baseHash) || !animator.HasState(layerDoorPassUpperAdditive, addHash))
        {
            return false;
        }

        doorPassBaseStateHash = baseHash;
        doorPassAddStateHash = addHash;
        doorPassElapsed = 0f;
        doorPassMaxDuration = fallbackDuration;
        doorPassActive = true;
        doorPassFadingOut = false;
        animator.CrossFadeInFixedTime(baseHash, DoorPassFadeInDuration, layerDoorPassUpperBase, 0f);
        animator.CrossFadeInFixedTime(addHash, DoorPassFadeInDuration, layerDoorPassUpperAdditive, 0f);
        if (doorPassWeight <= 0.001f)
        {
            doorPassWeight = 0.05f;
        }
        ApplyDoorPassLayerWeights(doorPassWeight);
        return true;
    }

    internal void CancelNormalDoorPass(bool immediate)
    {
        if (immediate)
        {
            doorPassActive = false;
            doorPassFadingOut = false;
            doorPassWeight = 0f;
            doorPassBaseStateHash = 0;
            doorPassAddStateHash = 0;
            doorPassElapsed = 0f;
            ResolveDoorPassLayerIndices();
            ApplyDoorPassLayerWeights(0f);
            if (animator != null && layerDoorPassUpperBase >= 0 && animator.HasState(layerDoorPassUpperBase, HashDoorPassEmpty))
            {
                animator.Play(HashDoorPassEmpty, layerDoorPassUpperBase, 0f);
            }
            if (animator != null && layerDoorPassUpperAdditive >= 0 && animator.HasState(layerDoorPassUpperAdditive, HashDoorPassEmpty))
            {
                animator.Play(HashDoorPassEmpty, layerDoorPassUpperAdditive, 0f);
            }
            return;
        }

        if (doorPassActive || doorPassWeight > 0.001f)
        {
            doorPassFadingOut = true;
        }
    }

    private void UpdateNormalDoorPassLayer()
    {
        if (!doorPassActive && doorPassWeight <= 0.001f)
        {
            return;
        }

        if (animator == null)
        {
            doorPassActive = false;
            doorPassFadingOut = false;
            doorPassWeight = 0f;
            return;
        }

        ResolveDoorPassLayerIndices();
        if (layerDoorPassUpperBase < 0 || layerDoorPassUpperAdditive < 0)
        {
            doorPassActive = false;
            doorPassFadingOut = false;
            doorPassWeight = 0f;
            return;
        }

        float dt = Time.deltaTime;
        doorPassElapsed += dt;

        if (!doorPassFadingOut)
        {
            bool interrupted = currentAiming
                || activeFullBodyAction != FullBodyActionType.None
                || animator.GetLayerWeight(LayerFullBodyAction) > 0.05f
                || animator.GetLayerWeight(LayerWeaponAction) > 0.05f
                || isCrouching;
            if (interrupted)
            {
                doorPassFadingOut = true;
            }
            else
            {
                AnimatorStateInfo currentState = animator.GetCurrentAnimatorStateInfo(layerDoorPassUpperBase);
                if (currentState.shortNameHash == doorPassBaseStateHash && currentState.normalizedTime >= DoorPassExitNormalizedTime)
                {
                    doorPassFadingOut = true;
                }
                else if (doorPassElapsed >= doorPassMaxDuration)
                {
                    doorPassFadingOut = true;
                }
            }
        }

        if (doorPassFadingOut)
        {
            doorPassWeight = Mathf.MoveTowards(doorPassWeight, 0f, dt / Mathf.Max(0.01f, DoorPassFadeOutDuration));
            ApplyDoorPassLayerWeights(doorPassWeight);
            if (doorPassWeight <= 0.001f)
            {
                CancelNormalDoorPass(true);
            }
            return;
        }

        doorPassWeight = Mathf.MoveTowards(doorPassWeight, 1f, dt / Mathf.Max(0.01f, DoorPassFadeInDuration));
        ApplyDoorPassLayerWeights(doorPassWeight);
    }

    internal void ClearPreparedDoorBrace()
    {
        doorBraceStateHash = 0;
    }

    private bool TryGetPreparedFullBodyStateHash(FullBodyActionType actionType, out int stateHash)
    {
        switch (actionType)
        {
            case FullBodyActionType.DoorBrace:
                if (doorBraceStateHash != 0)
                {
                    stateHash = doorBraceStateHash;
                    return true;
                }
                stateHash = 0;
                return false;
            case FullBodyActionType.Hit:
                stateHash = HashFullBodyHit;
                return true;
            case FullBodyActionType.QTEEnter:
                stateHash = HashFullBodyQTEEnter;
                return true;
            case FullBodyActionType.QTERightCutKick:
                stateHash = HashFullBodyRightCutKick;
                return true;
            case FullBodyActionType.QTESpinningHookKick:
                stateHash = HashFullBodySpinningHookKick;
                return true;
            case FullBodyActionType.WoodenBoxKick:
                stateHash = HashFullBodyWoodenBoxKick;
                return true;
            case FullBodyActionType.WoodenBoxStomp:
            case FullBodyActionType.WoodenBoxElbow:
            case FullBodyActionType.WoodenBoxPistolElbow:
                stateHash = Animator.StringToHash("Native" + actionType);
                return true;
            case FullBodyActionType.WindowDropFall:
                stateHash = HashFullBodyWindowDropFall;
                return true;
            case FullBodyActionType.WindowDropLand:
                stateHash = HashFullBodyWindowDropLand;
                return true;
            case FullBodyActionType.WindowClimbThrough:
                stateHash = HashFullBodyWindowClimb;
                return true;
            case FullBodyActionType.VillageGateOpen:
                stateHash = HashFullBodyGateOpen;
                return true;
            default:
                stateHash = 0;
                return false;
        }
    }

    private static bool ShouldBlendFullBodyLayer(FullBodyActionType actionType)
    {
        return actionType == FullBodyActionType.KnifeTake || actionType == FullBodyActionType.KnifeHide || actionType == FullBodyActionType.QTERightCutKick || actionType == FullBodyActionType.QTESpinningHookKick
            || actionType == FullBodyActionType.DoorBrace || MeleeActionKinds.IsWoodenBox(actionType);
    }

    private static bool IsQTEAction(FullBodyActionType actionType)
    {
        return actionType == FullBodyActionType.QTEEnter || actionType == FullBodyActionType.QTEHold || actionType == FullBodyActionType.QTESuccess || actionType == FullBodyActionType.QTEFail;
    }

    internal bool IsDeathAnimationPlaying()
    {
        if (!IsValid || animator == null || !animator.isActiveAndEnabled)
        {
            return false;
        }

        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(LayerFullBodyAction);
        if (state.shortNameHash == HashFullBodyDeath)
        {
            return state.normalizedTime < 1f;
        }

        if (animator.IsInTransition(LayerFullBodyAction))
        {
            return animator.GetNextAnimatorStateInfo(LayerFullBodyAction).shortNameHash == HashFullBodyDeath;
        }

        return false;
    }

    internal void PrepareOrdinaryDeath(LeonHitDirection direction, LeonHitIntensity intensity, bool crouching)
    {
        ordinaryDeathStart = 0f;
        if (!IsValid || animator == null)
        {
            return;
        }

        if (!supportsDeathVariants)
        {
            return;
        }

        // 使用致死帧实际髋高，避免倒地或蹲姿先回到完整站姿。
        Transform hip = AnimatorBoneBindings.Resolve(animator, HumanBodyBones.Hips);
        float height = 1f;
        if (hip != null)
        {
            height = transform.InverseTransformPoint(hip.position).y;
        }

        float variant = 0f;
        if (height < 0.42f)
        {
            variant = 1f;
            ordinaryDeathStart = 0.5f;
        }
        else if (crouching || height < 0.72f)
        {
            variant = 1f;
            ordinaryDeathStart = 0.42f;
        }
        else if (intensity == LeonHitIntensity.Medium)
        {
            variant = 4f;
        }
        else if (direction == LeonHitDirection.Center)
        {
            variant = 1f;
        }
        else if (direction == LeonHitDirection.Left)
        {
            variant = 2f;
        }
        else if (direction == LeonHitDirection.Right)
        {
            variant = 3f;
        }
        animator.SetFloat(HashDeathVariant, variant);
    }

    public void EnterDeath()
    {
        if (animator == null || !IsValid)
        {
            return;
        }

        CancelPendingFullBodyLayerEntry();
        CancelNormalDoorPass(true);
        // 死亡优先级最高：清除待处理受伤切换并立即归零两个受伤层
        ResetInjuredLayerState();
        currentAiming = false;
        ResetThrowableLegs();
        actionLayerWeights.ClearWeaponLayerBlendForDeath();
        traversalLandingBasePoseLocked = false;
        activeFullBodyAction = FullBodyActionType.Death;
        activeMeleeOnWeaponLayer = FullBodyActionType.None;
        animator.SetInteger(HashFullBodyAction, 2);
        AnimatorStateInfo currentFullBodyState = animator.GetCurrentAnimatorStateInfo(LayerFullBodyAction);
        float currentFullBodyWeight = animator.GetLayerWeight(LayerFullBodyAction);
        if (currentFullBodyWeight > 0.01f && currentFullBodyState.shortNameHash != HashFullBodyEmpty)
        {
            // 覆盖层已有有效姿态时保留当前输出，让控制器自然混入死亡。
            if (ordinaryDeathStart > 0f)
            {
                animator.Play(HashFullBodyDeath, LayerFullBodyAction, ordinaryDeathStart);
            }
            actionLayerWeights.BeginDeathFullBodyBlend(currentFullBodyWeight);
        }
        else
        {
            // 从空覆盖层死亡时，先在零权重下进入并求值死亡状态。
            PrepareFullBodyLayerEntry(HashFullBodyDeath, ordinaryDeathStart);
        }
        ordinaryDeathStart = 0f;

        animator.SetFloat(HashAim, 0f);
        animator.SetLayerWeight(LayerAim, 0f);
        animator.SetInteger(HashWeaponAction, 0);
        animator.SetLayerWeight(LayerWeaponAction, 0f);
        animator.SetBool(HashSprint, false);
        isCrouching = false;
        longGunCrouchLayerExitPending = false;
        animator.SetBool(HashCrouch, false);
        BlendLongGunCrouchLayerTo(0f);
        animator.ResetTrigger(HashFire);
    }

    public bool ValidateAnimatorContract()
    {
        if (validationPerformed)
        {
            return validationResult;
        }

        validationPerformed = true;
        if (animator == null)
        {
            Debug.LogError("[LeonAnimatorDriver] Animator 未赋值");
            return validationResult = false;
        }

        if (animator.layerCount < 8)
        {
            Debug.LogError("[LeonAnimatorDriver] 图层数量不足: " + animator.layerCount);
            return validationResult = false;
        }

        string[] expectedLayers =
        {
            "Base Movement",
            "Injured Movement",
            "Injured Lower Body",
            "Rifle Crouch Upper",
            "Aim Offset",
            "Fire Additive",
            "Weapon Action",
            "Full Body Action"
        };
        for (int i = 0; i < expectedLayers.Length; i++)
        {
            if (animator.GetLayerName(i) != expectedLayers[i])
            {
                Debug.LogError("[LeonAnimatorDriver] 图层" + i + "名称不匹配: " + animator.GetLayerName(i));
                return validationResult = false;
            }
        }

        var required = new (string /* 中文含义：动画参数名称。 */ name, AnimatorControllerParameterType /* 中文含义：动画参数值的类型。 */ type)[]
        {
            ("Horizontal", AnimatorControllerParameterType.Float),
            ("Vertical", AnimatorControllerParameterType.Float),
            ("InputMagnitude", AnimatorControllerParameterType.Float),
            ("Sprint", AnimatorControllerParameterType.Bool),
            ("Aim", AnimatorControllerParameterType.Float),
            ("HorAimAngle", AnimatorControllerParameterType.Float),
            ("VerAimAngle", AnimatorControllerParameterType.Float),
            ("WeaponType", AnimatorControllerParameterType.Float),
            ("Fire", AnimatorControllerParameterType.Trigger),
            ("WeaponAction", AnimatorControllerParameterType.Int),
            ("FullBodyAction", AnimatorControllerParameterType.Int),
            ("HitDir", AnimatorControllerParameterType.Float),
            ("KnifeMode", AnimatorControllerParameterType.Float),
            ("TurnAngle", AnimatorControllerParameterType.Float),
            ("Crouch", AnimatorControllerParameterType.Bool),
            ("IKSourceRight", AnimatorControllerParameterType.Float),
            ("IKSourceLeft", AnimatorControllerParameterType.Float),
            ("IKTargetRight", AnimatorControllerParameterType.Float),
            ("IKTargetLeft", AnimatorControllerParameterType.Float),
        };
        var ps = animator.parameters;
        int expectedParameterCount = required.Length;
        supportsDeathVariants = System.Array.Exists(ps, parameter => parameter.nameHash == HashDeathVariant);
        if (supportsDeathVariants)
        {
            expectedParameterCount++;
            if (!System.Array.Exists(ps, parameter => parameter.nameHash == HashDeathVariant
                && parameter.type == AnimatorControllerParameterType.Float))
            {
                Debug.LogError("[LeonAnimatorDriver] 普通死亡变体需要浮点参数 DeathVariant");
                return validationResult = false;
            }
        }
        supportsLowThrow = animator.HasState(LayerWeaponAction, lowThrowHash);
        if (supportsLowThrow)
        {
            expectedParameterCount++;
            if (!System.Array.Exists(ps, parameter => parameter.nameHash == throwHeightHash
                && parameter.type == AnimatorControllerParameterType.Float))
            {
                Debug.LogError("[LeonAnimatorDriver] 低抛状态缺少浮点参数 ThrowHeight");
                return validationResult = false;
            }
        }
        if (WeaponActionModule.HasNativeW870SwitchStates)
        {
            expectedParameterCount++;
            if (!System.Array.Exists(ps, parameter => parameter.nameHash == LeonNativeWeaponActionModule.HolsterSourceWeaponHash
                && parameter.type == AnimatorControllerParameterType.Float))
            {
                Debug.LogError("[LeonAnimatorDriver] 参数缺失或类型错误: " + HolsterSourceWeapon);
                return validationResult = false;
            }
        }
        if (animator.HasState(0, LeonNativeGaitModule.PrimaryBasicRunLoopState))
        {
            expectedParameterCount++;
            if (!System.Array.Exists(ps, parameter => parameter.nameHash == LeonNativeGaitModule.BasicRunLeanHash
                && parameter.type == AnimatorControllerParameterType.Float))
            {
                Debug.LogError("[LeonAnimatorDriver] 参数缺失或类型错误: " + BasicRunLeanParameter);
                return validationResult = false;
            }
        }
        if (System.Array.Exists(ps, parameter => parameter.nameHash == HashHitIntensity
            && parameter.type == AnimatorControllerParameterType.Float))
        {
            expectedParameterCount++;
        }
        supportsReloadSpeedMultiplier = System.Array.Exists(ps, parameter => parameter.nameHash == HashReloadSpeedMultiplier
            && parameter.type == AnimatorControllerParameterType.Float);
        if (supportsReloadSpeedMultiplier)
        {
            expectedParameterCount++;
        }
        if (ps.Length != expectedParameterCount)
        {
            Debug.LogError("[LeonAnimatorDriver] 参数总数不匹配: " + ps.Length + " (期望" + expectedParameterCount + ")");
            return validationResult = false;
        }

        bool ok = true;
        foreach (var(/* 名称。 */ name, /* 当前动画控制器控制器参数类型。 */ type)in required)
        {
            bool found = false;
            foreach (var p in ps)
            {
                if (p.name == name && p.type == type)
                {
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                Debug.LogError("[LeonAnimatorDriver] 参数缺失或类型错误: " + name);
                ok = false;
            }
        }

        string[] forbidden =
        {
            "RotateAngle",
            "WeaponTypeF",
            "isRightLegUp",
            "PistolRightIKWeight",
            "PistolLeftIKWeight",
            "RifleRightIKWeight",
            "RifleLeftIKWeight"
        };
        foreach (var name in forbidden)
        {
            foreach (var p in ps)
            {
                if (p.name == name)
                {
                    Debug.LogError("[LeonAnimatorDriver] 存在禁止参数: " + name);
                    ok = false;
                    break;
                }
            }
        }

        var requiredFullBodyStates = new (string /* 中文含义：动画参数名称。 */ name, int /* 中文含义：动画参数名称对应的哈希编号。 */ hash)[]
        {
            ("Hit", HashFullBodyHit),
            ("Death", HashFullBodyDeath),
            ("QTEEnter", HashFullBodyQTEEnter),
            ("QTERightCutKick", HashFullBodyRightCutKick),
            ("QTESpinningHookKick", HashFullBodySpinningHookKick),
            ("WindowClimbThrough", HashFullBodyWindowClimb),
            ("WindowDropFall", HashFullBodyWindowDropFall),
            ("WindowDropLand", HashFullBodyWindowDropLand)
        };
        foreach (var(/* 名称。 */ name, /* 哈希编号。 */ hash)in requiredFullBodyStates)
        {
            if (animator.HasState(LayerFullBodyAction, hash))
            {
                continue;
            }

            Debug.LogError("[LeonAnimatorDriver] 全身动作状态缺失: " + name);
            ok = false;
        }

        if (ok && enableDebugLog)
        {
            Debug.Log("[LeonAnimatorDriver] 契约验证通过");
        }

        return validationResult = ok;
    }

    [ContextMenu("验证动画器契约")]
    private void ContextMenuValidate()
    {
        validationPerformed = false;
        if (animator == null)
        {
            animator = GetComponent<Animator>();
        }

        if (animator != null)
        {
            ValidateAnimatorContract();
        }
        else
        {
            Debug.LogError("[LeonAnimatorDriver] 无法找到 Animator");
        }
    }
}
