using UnityEngine;
using System;
using System.Collections;

/// <summary>里昂动作与行为主状态。</summary>
public enum LeonState
{
    Idle,
    Walking,
    Running,
    Sprinting,
    Aiming,
    Shooting,
    Reloading,
    MeleeAttacking,
    Parrying,
    Traversing,
    Staggered,
    QTE,
    Dead
}

/// <summary>
/// 里昂受击动画方向，数值必须与受击混合树阈值保持一致。
/// </summary>
public enum LeonHitDirection
{
    Center = 0,
    Right = 1,
    Left = 2,
    Back = 3
}

/// <summary>
/// 里昂普通受击强度分级，对应不同动作反应与时长。
/// </summary>
public enum LeonHitIntensity
{
    /// <summary>轻度受击（赤拳、持斧、死亡脉冲与环境擦伤）。</summary>
    Light = 0,
    /// <summary>中度受击（电锯男常规挥击）。</summary>
    Medium = 1
}

/// <summary>
/// 里昂玩家总外壳与兼容查询入口。
/// 汇总输入、移动、战斗、生命、装备与动作协调组件的运行状态，外部查询与伤害入口在此汇聚，不在外壳复制各子模块内部状态。
/// </summary>
public class LeonController : Singleton<LeonController>, IManualSingleton, IDamageable, IItemUseTarget, ILeonDriverHost, GameArchitecture.IPlayerProjectileImpactReceiver
{
    protected override bool Persistent => false;

    [Header("当前状态")]
    [UnityEngine.Serialization.FormerlySerializedAs("currentState")]
    [SerializeField]
    [UnityEngine.Serialization.FormerlySerializedAs("初始状态")]
    [UnityEngine.InspectorName("初始状态")]
    private LeonState initialState = LeonState.Idle;
    public LeonState currentState
    {
        get
        {
            if (animCoordinator != null)
            {
                return animCoordinator.PlayerSnapshot.CompatibleState;
            }
            else
            {
                return initialState;
            }
        }
    }

    [UnityEngine.Serialization.FormerlySerializedAs("currentWeapon")]
    [SerializeField]
    [UnityEngine.Serialization.FormerlySerializedAs("初始武器")]
    [UnityEngine.InspectorName("初始武器")]
    private WeaponType initialWeaponValue = WeaponType.Pistol;
    public WeaponType InitialEquipment
    {
        get
        {
            if (initialWeaponValue == WeaponType.Rifle || initialWeaponValue == WeaponType.Shotgun || initialWeaponValue == WeaponType.SpringfieldM1903 || initialWeaponValue == WeaponType.Knife)
            {
                return initialWeaponValue;
            }
            else
            {
                return WeaponType.Pistol;
            }
        }
    }

    public WeaponType currentWeapon
    {
        get
        {
            if (weaponHandler != null)
            {
                return weaponHandler.CurrentEquipment;
            }
            else
            {
                return InitialEquipment;
            }
        }
    }

    [Header("引用")]
    public Camera playerCamera;
    public Transform aimTarget;
    public Transform weaponSocket;
    [Header("数值")]
    public float maxHealth = 100f;
    /// <summary>血量组件</summary>
    public HealthComponent Health { get; private set; }

    /// <summary>当前血量（转发到 HealthComponent）</summary>
    public float currentHealth
    {
        get
        {
            if (Health != null)
            {
                return Health.CurrentHealth;
            }
            else
            {
                return maxHealth;
            }
        }
    }

    /// <summary>血量变化事件 (current, max)</summary>
    public event Action<float, float> OnHealthChanged;
    [Header("移动")]
    public float walkSpeed = 1.83f;
    public float runSpeed = 3.90f;
    public float rotationSpeed = 10f;
    public float shootMoveSpeed = 1.83f;
    /// <summary>蹲伏时的胶囊体高度，不能小于直径。</summary>
    [Header("蹲伏碰撞")]
    [Tooltip("蹲伏时的胶囊体高度，不能小于直径")]
    public float crouchColliderHeight = 1.2f;
    /// <summary>起身空间检测额外增加的半径余量。</summary>
    [Tooltip("起身空间检测额外增加的半径余量")]
    public float crouchClearancePadding = 0.02f;
    /// <summary>参与起身空间检测的碰撞层。</summary>
    [Tooltip("参与起身空间检测的碰撞层")]
    public LayerMask crouchObstructionMask = ~0;
    /// <summary>攻击来源横向分量超过此值时，播放对应的左侧或右侧受击动画。</summary>
    [Header("受击方向")]
    [Tooltip("攻击来源横向分量超过此值时，播放对应的左侧或右侧受击动画")]
    [Range(0f, 1f)]
    public float hitSideThreshold = 0.35f;
    /// <summary>生命比例小于等于该值时进入受伤状态。</summary>
    [Header("低血量受伤状态")]
    [Tooltip("生命比例小于等于该值时进入受伤状态")]
    [Range(0.05f, 0.9f)]
    public float injuredEnterRatio = 0.35f;
    /// <summary>生命比例恢复至该值以上才退出受伤状态（迟滞区间防止抖动）。</summary>
    [Tooltip("生命比例恢复至该值以上才退出受伤状态（迟滞区间防止抖动）")]
    [Range(0.05f, 1f)]
    public float injuredExitRatio = 0.40f;
    /// <summary>逻辑受伤状态：进入阈值立即生效，退出需达到恢复阈值</summary>
    public bool IsInjured { get; private set; }

    /// <summary>背后环抱等 QTE 释放后的短暂无敌截止时间。</summary>
    private float qteReleaseInvulnerableUntil;

    /// <summary>当前是否处于 QTE 释放后的短暂无敌窗口内。</summary>
    internal bool IsQTEReleaseInvulnerable
    {
        get
        {
            return Time.time < qteReleaseInvulnerableUntil;
        }
    }

    /// <summary>授予玩家一段短暂的 QTE 释放后普通伤害无敌窗口。</summary>
    internal void GrantQTEReleaseInvulnerability(float duration)
    {
        if (duration > 0f)
        {
            qteReleaseInvulnerableUntil = Mathf.Max(qteReleaseInvulnerableUntil, Time.time + duration);
        }
    }

    /// <summary>死亡动画完成通知丢失时，等待多久后强制进入死亡结算界面。</summary>
    [Header("死亡流程")]
    [Tooltip("死亡动画完成通知丢失时，等待多久后强制进入死亡结算界面")]
    [Min(0.1f)]
    public float deathResultFallbackDelay = 2.5f;
    [Header("Aim Offset 平滑")]
    public float horAimSmooth = 0.75f;
    public float verAimSmooth = 8f;
    /// <summary>纵向瞄准增益。抬头/低头动画触发增益，&gt;1 放大 verAim 让 BlendTree 更容易进入上下方向。</summary>
    [Tooltip("抬头/低头动画触发增益，>1 放大 verAim 让 BlendTree 更容易进入上下方向")]
    public float verAimGain = 1.5f;
    [Tooltip("低头角度下限")]
    public float verAimMin = -45f;
    private float smoothHorAim;
    private float smoothVerAim;
    // === 运行时输入状态 ===
    [SerializeField]
    private InputState inputState;
    /// <summary>输入状态（只读访问）</summary>
    public ref readonly InputState Input => ref inputState;
    // === 向后兼容属性 ===
    public Vector3 MoveInput => inputState.moveInput;
    public Vector2 LookInput => inputState.lookInput;
    public bool IsSprinting => inputState.isSprinting;
    /// <summary>角色当前实际水平移动速度。镜头等表现层必须以此值判断是否已经进入奔跑， 不能只根据按键状态提前切换。</summary>
    public float CurrentPlanarSpeed { get => HorizontalSpeed.magnitude; }
    public bool IsEffectiveSprinting => inputState.isSprinting && !inputState.isCrouching && inputState.moveInput.sqrMagnitude > 0.01f && currentState != LeonState.Aiming && currentState != LeonState.Shooting && currentState != LeonState.Reloading && currentState != LeonState.MeleeAttacking && currentState != LeonState.Parrying && (currentState != LeonState.Staggered || animDriver != null && animDriver.HitMovementReleased) && currentState != LeonState.QTE && currentState != LeonState.Traversing && currentState != LeonState.Dead;

    private readonly FreeLookState freeObserve = new FreeLookState();
    public bool IsFreeLooking => freeObserve.Phase == FreeLookPhase.Observe;
    public FreeLookPhase CurrentFreeLookPhase => freeObserve.Phase;
    /// <summary>是否隔离观察摄像机转向。</summary>
    public bool IsolateObserveCameraSteering => freeObserve.IsolateCameraSteering;
    public bool IsJumping => inputState.isJumping;
    public bool IsCrouching => inputState.isCrouching;
    internal bool IsFirearmStanceBlocked => IsCrouching || animDriver != null && animDriver.IsRisingForFirearm;
    public bool IsGrounded => inputState.isGrounded;

    // === 输入写入方法（由 LeonInputBridge 调用）===
    public void SetMoveInput(Vector3 value)
    {
        inputState.moveInput = value;
        freeObserve.UpdateMovementInput(value);
    }

    internal void ResetMovementInputForWindow()
    {
        if (inputBridge != null)
        {
            inputBridge.RequestMovementInputRefresh();
        }

        SetMoveInput(Vector3.zero);
        SetSprinting(false);
    }

    public void SetLookInput(Vector2 value) => inputState.lookInput = value;
    public void SetSprinting(bool value) => inputState.isSprinting = value && !inputState.isCrouching;
    public void SetFreeLooking(bool value)
    {
        inputState.isFreeLooking = value;
        var originalPhase = freeObserve.Phase;
        freeObserve.SetKeyBinding(value, AllowFreeObserve && !IsAiming, ViewHorizontalAngle);
        if (originalPhase != freeObserve.Phase)
        {
            global::RE4CameraController receiverValue5 = cameraController;
            if (!global::System.Object.ReferenceEquals(receiverValue5, null))
            {
                global::RE4RThirdPersonCamera receiverValue6 = receiverValue5.gameplayDriver;
                if (!global::System.Object.ReferenceEquals(receiverValue6, null))
                {
                    receiverValue6.SynchronizeObserveDirection();
                }
            }
        }
    }

    private float ViewHorizontalAngle
    {
        get
        {
            if (playerCamera != null)
            {
                return playerCamera.transform.eulerAngles.y;
            }
            else
            {
                return transform.eulerAngles.y;
            }
        }
    }

    private bool AllowFreeObserve => isActiveAndEnabled && applyHasFocus && (inputBridge == null || inputBridge.AllowFreeViewInput) && (!GameManager.HasInstance || GameManager.Instance.Permission.Current.AllowInput) && (!GameUIManager.HasInstance || !GameUIManager.Instance.IsPlayerInputBlocked) && (cameraController == null || !cameraController.HasExternalCamera) && currentState != LeonState.Staggered && currentState != LeonState.Dead && currentState != LeonState.QTE && currentState != LeonState.Traversing && currentState != LeonState.MeleeAttacking && currentState != LeonState.Parrying;

    private bool applyHasFocus = true;
    public void UpdateFreeLookState()
    {
        if (!AllowFreeObserve)
        {
            if (freeObserve.IsolateCameraSteering || inputState.isFreeLooking)
            {
                ResetFreeView();
            }
        }
        else if (IsAiming && (freeObserve.IsolateCameraSteering || inputState.isFreeLooking))
        {
            TakeOverFreeViewAim();
        }

        freeObserve.UpdateMovementInput(MoveInput);
    }

    public Vector3 CalculateMovementDirection(Vector3 input)
    {
        global::UnityEngine.Transform reference;
        if (playerCamera != null)
        {
            reference = playerCamera.transform;
        }
        else
        {
            reference = transform;
        }

        return freeObserve.CalculateMovementDirection(input, reference.forward, reference.right);
    }

    public float AdvanceFreeViewRecentering(float timeStepSize, float duration) => freeObserve.AdvanceRecentering(timeStepSize, duration, transform.eulerAngles.y);
    public void InterruptFreeViewRecentering()
    {
        freeObserve.InterruptRecentering();
        global::RE4CameraController receiverValue9 = cameraController;
        if (!global::System.Object.ReferenceEquals(receiverValue9, null))
        {
            global::RE4RThirdPersonCamera receiverValue10 = receiverValue9.gameplayDriver;
            if (!global::System.Object.ReferenceEquals(receiverValue10, null))
            {
                receiverValue10.SynchronizeObserveDirection();
            }
        }
    }

    public void TakeOverFreeViewAim()
    {
        if (freeObserve.IsolateCameraSteering)
        {
            global::RE4CameraController receiverValue11 = cameraController;
            if (!global::System.Object.ReferenceEquals(receiverValue11, null))
            {
                global::RE4RThirdPersonCamera receiverValue12 = receiverValue11.gameplayDriver;
                if (!global::System.Object.ReferenceEquals(receiverValue12, null))
                {
                    receiverValue12.SynchronizeObserveDirection(true);
                }
            }
        }

        freeObserve.Reset();
    }

    public void ResetFreeView()
    {
        freeObserve.Reset();
    }

    void OnApplicationFocus(bool hasFocus)
    {
        applyHasFocus = hasFocus;
        if (!hasFocus)
        {
            ResetFreeView();
        }
    }

    void OnDisable() => ResetFreeView();
    internal Vector3 HorizontalSpeed
    {
        get
        {
            if (rb != null)
            {
                return Vector3.ProjectOnPlane(rb.linearVelocity, Vector3.up);
            }
            else
            {
                return Vector3.zero;
            }
        }
    }

    private Rigidbody rb;
    private LeonLocomotion locomotion;
    private LeonCombat combat;
    /// <summary>管理当前装备与武器切换的组件。</summary>
    private LeonWeaponHandler weaponHandler;
    private RE4CameraController cameraController;
    // === 管线组件缓存 ===
    private LeonAnimatorDriver animDriver;
    private LeonAnimationActionCoordinator animCoordinator;
    private LeonAnimRig animRig;
    private LeonWeaponVisualController weaponVisualController;
    /// <summary>当前里昂配对动作协调器。</summary>
    private LeonQTECoordinator qteCoordinator;
    private LeonHighDropLanding highDropLanding;
    private LeonWindowTraversal windowTraversal;
    private LeonInputBridge inputBridge;
    private LeonPlayerAudio playerAudio;
    private CapsuleCollider capsuleCollider;
    private float standingColliderHeight;
    private Vector3 standingColliderCenter;
    private Vector3 crouchingColliderCenter;
    private readonly Collider[] crouchOverlapResults = new Collider[32];
    private bool newPipelineValid;
    private bool deathSequenceStarted;
    private bool deathCompletionReported;
    private Coroutine deathCompletionFallbackRoutine;
    /// <summary>是否伤害分辨率内部进度。</summary>
    private bool damageResolutionInProgress;
    void Start()
    {
        groundMotion = GetComponent<LeonActionMotionDriver>();
        Health = GetComponent<HealthComponent>();
        if (Health == null)
        {
            Health = gameObject.AddComponent<HealthComponent>();
        }

        Health.Initialize(maxHealth);
        Health.OnHealthChanged += HandleHealthChanged;
        rb = GetComponent<Rigidbody>();
        capsuleCollider = GetComponent<CapsuleCollider>();
        locomotion = GetComponent<LeonLocomotion>();
        combat = GetComponent<LeonCombat>();
        weaponHandler = GetComponent<LeonWeaponHandler>();
        playerAudio = GetComponent<LeonPlayerAudio>();
        if (playerAudio == null)
        {
            playerAudio = gameObject.AddComponent<LeonPlayerAudio>();
        }

        if (rb != null)
        {
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.freezeRotation = true;
            rb.collisionDetectionMode = CollisionDetectionMode.Continuous;
        }

        if (playerCamera == null)
        {
            playerCamera = Camera.main;
        }

        InitializeCrouchCollider();
        InitPipeline();
    }

    /// <summary>
    /// 生命值变化统一处理：先转发外部事件，再更新逻辑受伤状态。
    /// 伤害结算期间不直接修改动画层，由结算流程决定延迟或立即同步。
    /// </summary>
    private void HandleHealthChanged(float current, float max)
    {
        global::System.Action<float, float> receiverValue14 = OnHealthChanged;
        if (!global::System.Object.ReferenceEquals(receiverValue14, null))
        {
            receiverValue14.Invoke(current, max);
        }

        float ratio;
        if (max > 0f)
        {
            ratio = current / max;
        }
        else
        {
            ratio = 0f;
        }

        if (!IsInjured && ratio <= injuredEnterRatio)
        {
            IsInjured = true;
        }
        else if (IsInjured && ratio >= injuredExitRatio)
        {
            IsInjured = false;
        }

        if (damageResolutionInProgress)
        {
            return;
        }

        // 治疗或其他非受击生命变化：立即按普通过渡同步受伤层
        if (newPipelineValid)
        {
            global::LeonAnimatorDriver receiverValue16 = animDriver;
            if (!global::System.Object.ReferenceEquals(receiverValue16, null))
            {
                receiverValue16.RequestInjuredState(IsInjured, false);
            }
        }
    }

    private void InitPipeline()
    {
        animDriver = GetComponent<LeonAnimatorDriver>();
        animCoordinator = GetComponent<LeonAnimationActionCoordinator>();
        animRig = GetComponent<LeonAnimRig>();
        weaponVisualController = GetComponent<LeonWeaponVisualController>();
        qteCoordinator = GetComponent<LeonQTECoordinator>();
        highDropLanding = GetComponent<LeonHighDropLanding>();
        windowTraversal = GetComponent<LeonWindowTraversal>();
        inputBridge = GetComponent<LeonInputBridge>();
        if (animDriver == null)
        {
            Debug.LogError("[LeonController] LeonAnimatorDriver 未找到，管线停止");
            newPipelineValid = false;
            return;
        }

        if (animCoordinator == null)
        {
            Debug.LogError("[LeonController] LeonAnimationActionCoordinator 未找到，管线停止");
            newPipelineValid = false;
            return;
        }

        if (animRig == null)
        {
            Debug.LogError("[LeonController] LeonAnimRig 未找到，管线停止");
            newPipelineValid = false;
            return;
        }

        if (!animDriver.ValidateAnimatorContract())
        {
            Debug.LogError("[LeonController] Animator契约验证失败，管线停止");
            newPipelineValid = false;
            return;
        }

        if (weaponVisualController == null)
        {
            Debug.LogError("[LeonController] LeonWeaponVisualController 未找到，管线停止");
            newPipelineValid = false;
            return;
        }

        animCoordinator.InitializePlayerState(locomotion, initialState);
        newPipelineValid = true;
        animCoordinator.OnDeathAnimationCompleted += HandleDeathAnimationCompleted;
        WeaponType initialWeapon;
        if (currentWeapon == WeaponType.Rifle || currentWeapon == WeaponType.Shotgun || currentWeapon == WeaponType.SpringfieldM1903 || currentWeapon == WeaponType.Knife)
        {
            initialWeapon = currentWeapon;
        }
        else
        {
            initialWeapon = WeaponType.Pistol;
        }

        global::LeonWeaponHandler receiverValue18 = weaponHandler;
        if (!global::System.Object.ReferenceEquals(receiverValue18, null))
        {
            receiverValue18.InitializeRuntimeModule(InitialEquipment);
        }

        initialWeapon = currentWeapon;
        animDriver.InitializeAnimatorContract(initialWeapon);
        animDriver.SetCrouching(inputState.isCrouching);
        // 正式视觉初始化握手
        if (currentWeapon == WeaponType.Pistol || currentWeapon == WeaponType.Rifle || currentWeapon == WeaponType.Shotgun || currentWeapon == WeaponType.SpringfieldM1903 || currentWeapon == WeaponType.Knife)
        {
            weaponVisualController.Initialize(currentWeapon);
        }
        else
        {
            global::LeonWeaponHandler receiverValue19 = weaponHandler;
            if (!global::System.Object.ReferenceEquals(receiverValue19, null))
            {
                receiverValue19.ForceSyncCurrentWeapon(WeaponType.Pistol, false);
            }

            weaponVisualController.Initialize(WeaponType.Pistol);
        }
    }

    /// <summary>当前是否处于下半身已释放走跑且允许被主动操作打断的受击尾段。</summary>
    public bool CanInterruptHitRecovery
    {
        get
        {
            return currentState == LeonState.Staggered
                && animDriver != null
                && animDriver.HitMovementReleased
                && animCoordinator != null
                && animCoordinator.IsPlayingHitRecovery;
        }
    }

    void Update()
    {
        if (awaitingControl && (currentState != LeonState.Staggered || CanInterruptHitRecovery))
        {
            awaitingControl = false;
            nextStandingMeleeDamageAt = Time.time + hitReactionGrace;
        }
        UpdateFreeLookState();
        if (currentState == LeonState.Dead)
        {
            return;
        }

        if (CanInterruptHitRecovery && IsEffectiveSprinting)
        {
            animCoordinator.TryInterruptHitRecoveryForAction();
        }

        UpdateAnimatorParameters();
    }

    void FixedUpdate()
    {
        UpdateFreeLookState();
        global::LeonAnimationActionCoordinator receiverValue20 = animCoordinator;
        if (!global::System.Object.ReferenceEquals(receiverValue20, null))
        {
            receiverValue20.SynchronizeMotionControlAuthority();
        }

        if (currentState == LeonState.Dead)
        {
            return;
        }

        CheckGrounded();
        if (windowTraversal != null && windowTraversal.HandleFixedUpdate())
        {
            return;
        }

        if (highDropLanding != null && highDropLanding.HandleFixedUpdate())
        {
            return;
        }

        if (inputBridge != null)
        {
            inputBridge.RestoreMovementInput();
        }

        global::LeonLocomotion receiverValue21 = locomotion;
        if (!global::System.Object.ReferenceEquals(receiverValue21, null))
        {
            receiverValue21.HandleMovement();
        }
    }

    /// <summary>动作结束当帧立即恢复常规移动控制凭证并同步持续按住的移动输入。</summary>
    internal void SyncNormalMovementAuthorityImmediate()
    {
        if (currentState == LeonState.Dead)
        {
            return;
        }

        if (animCoordinator != null)
        {
            animCoordinator.SynchronizeMotionControlAuthority();
        }

        if (inputBridge != null)
        {
            inputBridge.RestoreMovementInput();
        }
    }

    void UpdateAnimatorParameters()
    {
        if (playerCamera == null)
        {
            return;
        }

        Vector3 localCamDir = transform.InverseTransformDirection(playerCamera.transform.forward);
        float horAim = Mathf.Atan2(localCamDir.x, localCamDir.z) * Mathf.Rad2Deg;
        float verAim = Mathf.Asin(Mathf.Clamp(localCamDir.y, -1f, 1f)) * Mathf.Rad2Deg;
        bool aiming = combat != null && combat.IsAiming;
        if (!aiming)
        {
            verAim = 0f;
        }
        else
        {
            verAim *= verAimGain;
            verAim = Mathf.Clamp(verAim, verAimMin, 90f);
        }

        smoothHorAim = Mathf.Lerp(smoothHorAim, horAim, Time.deltaTime * horAimSmooth);
        smoothVerAim = Mathf.Lerp(smoothVerAim, verAim, Time.deltaTime * verAimSmooth);
        if (newPipelineValid)
        {
            animDriver.SetAimAngles(smoothHorAim, smoothVerAim);
        }
    // 管线无效时不写入Animator，禁止回退旧写入
    }

    public void SynchronizeEnterAimAngle()
    {
        if (playerCamera == null || !newPipelineValid)
        {
            return;
        }

        Vector3 cameraDirection = transform.InverseTransformDirection(playerCamera.transform.forward);
        smoothHorAim = Mathf.Atan2(cameraDirection.x, cameraDirection.z) * Mathf.Rad2Deg;
        smoothVerAim = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(cameraDirection.y, -1f, 1f)) * Mathf.Rad2Deg * verAimGain, verAimMin, 45f);
        animDriver.SetAimAngles(smoothHorAim, smoothVerAim);
    }

    public void Heal(float amount)
    {
        if (currentState == LeonState.Dead)
        {
            return;
        }

        global::HealthComponent receiverValue22 = Health;
        if (!global::System.Object.ReferenceEquals(receiverValue22, null))
        {
            receiverValue22.Heal(amount);
        }
    }

    public void ChangeState(LeonState newState)
    {
        if (currentState == LeonState.Dead)
        {
            return;
        }

        if (inputBridge != null && newState != currentState &&
            (newState == LeonState.Traversing || newState == LeonState.MeleeAttacking))
        {
            inputBridge.RequestMovementInputRefresh();
        }

        global::LeonAnimationActionCoordinator receiverValue23 = animCoordinator;
        if (!global::System.Object.ReferenceEquals(receiverValue23, null))
        {
            receiverValue23.CommitCompatibleState(newState);
        }
    }

    public bool CanAct()
    {
        return !IsHeldByTrap && CanActWithoutTrap();
    }

    internal bool CanActWithoutTrap()
    {
        if (animCoordinator == null || !animCoordinator.isActiveAndEnabled)
        {
            return false;
        }

        return currentState != LeonState.Staggered && currentState != LeonState.Dead && currentState != LeonState.QTE && currentState != LeonState.MeleeAttacking && currentState != LeonState.Parrying && currentState != LeonState.Traversing;
    }

    internal LeonTrapAvatar TrapAvatar { get; set; }
    internal bool IsHeldByTrap => TrapAvatar != null && TrapAvatar.IsPinned;

    private LeonActionMotionDriver groundMotion;
    private readonly RaycastHit[] groundContacts = new RaycastHit[16];

    private void CheckGrounded()
    {
        const float rayLength = 1.2f;
        Vector3 origin = transform.position + Vector3.up * 0.1f;
        if (!Physics.Raycast(origin, Vector3.down, out RaycastHit first, rayLength))
        {
            inputState.isGrounded = false;
            return;
        }
        if (groundMotion == null || !groundMotion.IsWalkThroughDetail(first.collider))
        {
            inputState.isGrounded = true;
            return;
        }
        int count = Physics.RaycastNonAlloc(origin, Vector3.down, groundContacts, rayLength);
        inputState.isGrounded = false;
        for (int i = 0; i < count; i++)
        {
            if (!groundMotion.IsWalkThroughDetail(groundContacts[i].collider))
            {
                inputState.isGrounded = true;
                return;
            }
        }
    }

    public void TakeDamage(float damage)
    {
        ApplyDamage(damage, transform.position + Vector3.up, LeonHitDirection.Center);
    }

    /// <summary>
    /// 在站立和蹲伏之间切换。头顶空间不足时拒绝起身。
    /// </summary>
    public bool ToggleCrouch()
    {
        return TrySetCrouching(!inputState.isCrouching);
    }

    /// <summary>
    /// 请求切换蹲伏姿态。蹲伏只作为姿态标记，不占用角色主状态。
    /// </summary>
    public bool TrySetCrouching(bool crouching)
    {
        if (inputState.isCrouching == crouching)
        {
            return true;
        }

        if (!newPipelineValid || capsuleCollider == null)
        {
            return false;
        }

        if (currentState == LeonState.Dead || currentState == LeonState.Staggered || currentState == LeonState.QTE || currentState == LeonState.MeleeAttacking || currentState == LeonState.Parrying || currentState == LeonState.Traversing)
        {
            return false;
        }

        if (crouching && currentWeapon is not (WeaponType.Pistol or WeaponType.Rifle or WeaponType.Shotgun
            or WeaponType.SpringfieldM1903 or WeaponType.RiotGun or WeaponType.Stingray))
        {
            return false;
        }

        if (crouching && (currentState == LeonState.Shooting || combat != null && combat.HasAimIntent))
        {
            return false;
        }

        if (!crouching && !CanStandUp())
        {
            return false;
        }

        ApplyCrouchState(crouching);
        return true;
    }

    /// <summary>
    /// 判断站立胶囊体是否会与外部碰撞体重叠。
    /// </summary>
    public bool CanStandUp()
    {
        if (capsuleCollider == null)
        {
            return true;
        }

        GetWorldCapsule(standingColliderCenter, standingColliderHeight, Mathf.Max(0f, crouchClearancePadding), out Vector3 /* 站立顶部。 */ standingTop, out _, out float /* 半径。 */ radius);
        GetWorldCapsule(crouchingColliderCenter, crouchColliderHeight, Mathf.Max(0f, crouchClearancePadding), out Vector3 /* 蹲伏中顶部。 */ crouchingTop, out _, out _);
        int count = Physics.OverlapCapsuleNonAlloc(standingTop, crouchingTop, radius, crouchOverlapResults, crouchObstructionMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Collider hit = crouchOverlapResults[i];
            crouchOverlapResults[i] = null;
            if (hit == null || hit == capsuleCollider)
            {
                continue;
            }

            if (hit.attachedRigidbody != null && hit.attachedRigidbody == rb)
            {
                continue;
            }

            if (hit.transform == transform || hit.transform.IsChildOf(transform))
            {
                continue;
            }

            return false;
        }

        return count < crouchOverlapResults.Length;
    }

    private void InitializeCrouchCollider()
    {
        inputState.isCrouching = false;
        if (capsuleCollider == null)
        {
            return;
        }

        standingColliderHeight = capsuleCollider.height;
        standingColliderCenter = capsuleCollider.center;
        float minimumHeight = capsuleCollider.radius * 2f;
        crouchColliderHeight = Mathf.Clamp(crouchColliderHeight, minimumHeight, standingColliderHeight);
        float standingBottom = standingColliderCenter.y - standingColliderHeight * 0.5f;
        crouchingColliderCenter = standingColliderCenter;
        crouchingColliderCenter.y = standingBottom + crouchColliderHeight * 0.5f;
    }

    private void ApplyCrouchState(bool crouching)
    {
        inputState.isCrouching = crouching;
        if (crouching)
        {
            inputState.isSprinting = false;
        }

        global::UnityEngine.CapsuleCollider assignmentReceiver24 = capsuleCollider;
        if (crouching)
        {
            assignmentReceiver24.height = crouchColliderHeight;
        }
        else
        {
            assignmentReceiver24.height = standingColliderHeight;
        }

        global::UnityEngine.CapsuleCollider assignmentReceiver26 = capsuleCollider;
        if (crouching)
        {
            assignmentReceiver26.center = crouchingColliderCenter;
        }
        else
        {
            assignmentReceiver26.center = standingColliderCenter;
        }

        global::LeonAnimatorDriver receiverValue28 = animDriver;
        if (!global::System.Object.ReferenceEquals(receiverValue28, null))
        {
            receiverValue28.SetCrouching(crouching);
        }
    }

    private void ForceExitCrouch()
    {
        if (!inputState.isCrouching)
        {
            return;
        }

        ApplyCrouchState(false);
    }

    internal bool TryGetCurrentWorldCapsule(out Vector3 top, out Vector3 bottom, out float radius)
    {
        top = bottom = default;
        radius = 0f;
        if (capsuleCollider == null || !capsuleCollider.enabled)
        {
            return false;
        }

        GetWorldCapsule(capsuleCollider.center, capsuleCollider.height, 0f, out top, out bottom, out radius);
        return true;
    }

    private void GetWorldCapsule(Vector3 localCenter, float localHeight, float radiusPadding, out Vector3 top, out Vector3 bottom, out float radius)
    {
        Vector3 scale = transform.lossyScale;
        Vector3 axis;
        float heightScale;
        float radiusScale;
        switch (capsuleCollider.direction)
        {
            case 0:
                axis = transform.right;
                heightScale = Mathf.Abs(scale.x);
                radiusScale = Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z));
                break;
            case 2:
                axis = transform.forward;
                heightScale = Mathf.Abs(scale.z);
                radiusScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y));
                break;
            default:
                axis = transform.up;
                heightScale = Mathf.Abs(scale.y);
                radiusScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
                break;
        }

        Vector3 worldCenter = transform.TransformPoint(localCenter);
        radius = capsuleCollider.radius * radiusScale + radiusPadding;
        float halfSegment = Mathf.Max(0f, localHeight * heightScale * 0.5f - radius);
        top = worldCenter + axis * halfSegment;
        bottom = worldCenter - axis * halfSegment;
    }

    public void TakeDamage(float damage, Vector3 hitPoint)
    {
        ApplyDamage(damage, hitPoint, ResolveHitDirection(hitPoint));
    }

    /// <summary>
    /// 带攻击来源的近战伤害入口，用于选择前、后、左、右受击动画。
    /// </summary>
    public void TakeDamageFrom(float damage, Vector3 damageSourcePosition, Vector3 hitPoint)
    {
        TakeDamageFrom(damage, damageSourcePosition, hitPoint, LeonHitIntensity.Light);
    }

    /// <summary>
    /// 带攻击来源与强度的近战伤害入口，用于选择受击方向与轻/中反应。
    /// </summary>
    public void TakeDamageFrom(float damage, Vector3 damageSourcePosition, Vector3 hitPoint, LeonHitIntensity hitIntensity)
    {
        ApplyDamage(damage, hitPoint, ResolveHitDirection(damageSourcePosition), default, true, hitIntensity);
    }

    internal void ApplyRearHoldDamage(float damage)
    {
        if (Health == null || Health.IsDead || damage <= 0f)
        {
            return;
        }
        Health.TakeDamage(damage);
        if (Health.IsDead)
        {
            if (qteCoordinator != null && qteCoordinator.OwnsNativeFailureDeath(qteCoordinator.CurrentSessionId))
            {
                return;
            }
            if (qteCoordinator != null)
            {
                qteCoordinator.Cancel(qteCoordinator.CurrentSessionId, QTECancelReason.PlayerDied);
            }
            BeginDeathSequence();
        }
    }

    [Tooltip("普通受击可重新操作后的反应时间")]
    [Range(.1f, .8f)] public float hitReactionGrace = .45f;
    private bool awaitingControl;
    private float nextStandingMeleeDamageAt;
    internal bool RearStrikeReady(VillagerController actor)
    {
        return qteCoordinator != null && qteCoordinator.RearStrikeReady(actor);
    }

    internal bool ExecutionWarning => qteCoordinator != null && qteCoordinator.TryGetChainsawWarning(out _, out _);
    internal bool RecentlyRecovered => nextStandingMeleeDamageAt > 0f && Time.time < nextStandingMeleeDamageAt + .18f;
    internal bool ReserveRecovery => awaitingControl || Time.time < nextStandingMeleeDamageAt ||
        (combat != null && combat.knifeModule != null && combat.knifeModule.ProtectPerfectRecovery);
    internal float RearStruggleDuration
    {
        get
        {
            if (qteCoordinator != null && qteCoordinator.config != null)
            {
                return qteCoordinator.config.inputDuration;
            }
            return 3f;
        }
    }

    internal void TakeMeleeContactDamage(float damage, Vector3 source, Vector3 point, Vector3 normal)
    {
        TakeMeleeContactDamage(damage, source, point, normal, LeonHitIntensity.Light);
    }

    internal void TakeMeleeContactDamage(float damage, Vector3 source, Vector3 point, Vector3 normal, LeonHitIntensity hitIntensity)
    {
        if (ReserveRecovery || Health == null)
        {
            return;
        }

        float healthBefore = Health.CurrentHealth;
        ApplyDamage(damage, point, ResolveHitDirection(source), normal, true, hitIntensity);
        if (Health.CurrentHealth < healthBefore)
        {
            awaitingControl = currentState == LeonState.Staggered && !CanInterruptHitRecovery;
            nextStandingMeleeDamageAt = Time.time + hitReactionGrace;
        }
    }

    internal void TakeEnvironmentalImpact(float damage, Vector3 source, Vector3 contact, bool knockdown)
    {
        if (Health == null || Health.IsDead)
        {
            return;
        }

        LeonHitDirection direction = ResolveHitDirection(source);
        if (!knockdown || !TryGetComponent(out LeonEnvironmentalFall fall) || !fall.CanStart)
        {
            ApplyDamage(damage, contact, direction);
            return;
        }

        float before = Health.CurrentHealth;
        ApplyDamage(damage, contact, direction, default, false);
        if (Health.IsDead || Health.CurrentHealth >= before)
        {
            return;
        }

        if (TrapAvatar != null)
        {
            TrapAvatar.ReleaseTrap();
        }

        Vector3 away = transform.position - source;
        if (!fall.TryStart(away) && combat != null)
        {
            combat.HandleHit(direction);
        }
    }

    private void ApplyDamage(float damage, Vector3 hitPoint, LeonHitDirection hitDirection, Vector3 hitNormal = default,
        bool useStandingReaction = true, LeonHitIntensity hitIntensity = LeonHitIntensity.Light)
    {
        if (Health == null || Health.IsDead)
        {
            return;
        }

        if (qteCoordinator != null && qteCoordinator.BlocksOrdinaryDamage)
        {
            return;
        }

        if (IsQTEReleaseInvulnerable)
        {
            return;
        }

        if (useStandingReaction && damage < Health.CurrentHealth && ExecutionWarning)
        {
            Health.TakeDamage(damage);
            PlayDamageFeedback(hitPoint, damage, hitNormal);
            return;
        }

        // 伤害结算期间阻止生命事件直接修改动画层
        damageResolutionInProgress = true;
        float previousHealth = Health.CurrentHealth;
        Health.TakeDamage(damage);
        damageResolutionInProgress = false;
        if (Health.CurrentHealth < previousHealth && TrapAvatar != null)
        {
            TrapAvatar.ReactToDamage();
        }
        if (combat != null)
        {
            combat.ForceStopShoot();
        }

        PlayDamageFeedback(hitPoint, previousHealth - Health.CurrentHealth, hitNormal);
        if (Health.IsDead)
        {
            // 死亡优先级最高：清除待处理受伤切换，死亡动画完整覆盖
            global::LeonAnimatorDriver receiverValue29 = // 死亡优先级最高：清除待处理受伤切换，死亡动画完整覆盖
 animDriver;
            if (!global::System.Object.ReferenceEquals(receiverValue29, null))
            {
                receiverValue29.ClearPendingInjuredTransition();
                receiverValue29.PrepareOrdinaryDeath(hitDirection, hitIntensity, IsCrouching);
            }

            BeginDeathSequence();
        }
        else if (!useStandingReaction)
        {
            ForceExitCrouch();
        }
        else if (windowTraversal != null && windowTraversal.IsTraversing)
        {
            // 翻越中的延迟受击：保留待处理受伤目标，等待延迟受击的恢复阶段
            global::LeonAnimatorDriver receiverValue30 = // 翻越中的延迟受击：保留待处理受伤目标，等待延迟受击的恢复阶段
 animDriver;
            if (!global::System.Object.ReferenceEquals(receiverValue30, null))
            {
                receiverValue30.RequestInjuredState(IsInjured, true);
            }

            windowTraversal.QueueDeferredHit(hitDirection, hitIntensity);
        }
        else
        {
            ForceExitCrouch();
            bool hitStarted = combat != null && combat.HandleHit(hitDirection, hitIntensity);
            if (hitStarted || IsHitAnimationActive())
            {
                // 受击成功启动（或已有受击动画在播）：只更新待处理目标
                global::LeonAnimatorDriver receiverValue31 = // 受击成功启动（或已有受击动画在播）：只更新待处理目标
 animDriver;
                if (!global::System.Object.ReferenceEquals(receiverValue31, null))
                {
                    receiverValue31.RequestInjuredState(IsInjured, true);
                }
            }
            else
            {
                // 受击请求失败且无受击动画在播：立即按普通淡入同步受伤层
                global::LeonAnimatorDriver receiverValue32 = // 受击请求失败且无受击动画在播：立即按普通淡入同步受伤层
 animDriver;
                if (!global::System.Object.ReferenceEquals(receiverValue32, null))
                {
                    receiverValue32.RequestInjuredState(IsInjured, false);
                }
            }
        }
    }

    /// <summary>当前是否有受击全身事务正在播放（用于受击期间的再次伤害判断）</summary>
    private bool IsHitAnimationActive()
    {
        return animCoordinator != null && animCoordinator.IsHitTransactionActive;
    }

    /// <summary>
    /// 窗口翻越收尾时播放延迟受击的入口。
    /// 受击请求失败时立即按普通淡入同步受伤层，避免待处理目标永久挂起。
    /// </summary>
    public void HandleDeferredTraversalHit(LeonHitDirection hitDirection)
    {
        HandleDeferredTraversalHit(hitDirection, LeonHitIntensity.Light);
    }

    public void HandleDeferredTraversalHit(LeonHitDirection hitDirection, LeonHitIntensity hitIntensity)
    {
        if (currentState == LeonState.Dead)
        {
            return;
        }

        bool hitStarted = combat != null && combat.HandleHit(hitDirection, hitIntensity);
        if (hitStarted || IsHitAnimationActive())
        {
            global::LeonAnimatorDriver receiverValue33 = animDriver;
            if (!global::System.Object.ReferenceEquals(receiverValue33, null))
            {
                receiverValue33.RequestInjuredState(IsInjured, true);
            }
        }
        else
        {
            global::LeonAnimatorDriver receiverValue34 = animDriver;
            if (!global::System.Object.ReferenceEquals(receiverValue34, null))
            {
                receiverValue34.RequestInjuredState(IsInjured, false);
            }
        }
    }

    /// <summary>按标准四象限（前±45°、后±45°、左右各90°）解析受击来源方向。</summary>
    public static LeonHitDirection ResolveQuadrantHitDirection(Transform receiver, Vector3 damageSourcePosition)
    {
        if (receiver == null)
        {
            return LeonHitDirection.Center;
        }

        Vector3 localSource = receiver.InverseTransformPoint(damageSourcePosition);
        localSource.y = 0f;
        if (localSource.sqrMagnitude <= 0.0001f)
        {
            return LeonHitDirection.Center;
        }

        if (Mathf.Abs(localSource.z) >= Mathf.Abs(localSource.x))
        {
            if (localSource.z >= 0f)
            {
                return LeonHitDirection.Center;
            }
            else
            {
                return LeonHitDirection.Back;
            }
        }

        if (localSource.x >= 0f)
        {
            return LeonHitDirection.Right;
        }
        else
        {
            return LeonHitDirection.Left;
        }
    }

    private LeonHitDirection ResolveHitDirection(Vector3 damageSourcePosition)
    {
        return ResolveQuadrantHitDirection(transform, damageSourcePosition);
    }

    /// <summary>
    /// 快速反应事件失败专用伤害入口。
    /// 只有当前失败会话可以消费一次许可，并且不会启动普通受击事务。
    /// </summary>
    public bool TryApplyQTEFailureDamage(int sessionId, float damage, Vector3 hitPoint, Vector3 hitNormal, bool playBlood = true)
    {
        if (Health == null || Health.IsDead || qteCoordinator == null)
        {
            return false;
        }

        if (!qteCoordinator.TryConsumeFailureDamageAuthorization(sessionId))
        {
            return false;
        }

        float previousHealth = Health.CurrentHealth;
        Health.TakeDamage(damage);
        global::LeonCombat receiverValue35 = combat;
        if (!global::System.Object.ReferenceEquals(receiverValue35, null))
        {
            receiverValue35.ForceStopShoot();
        }

        PlayDamageFeedback(hitPoint, previousHealth - Health.CurrentHealth, hitNormal, false);
        if (hitNormal == Vector3.zero)
        {
            hitNormal = transform.forward;
        }

        global::EnemyHitEffectManager receiverValue36 = EnemyHitEffectManager.Instance;
        if (playBlood && previousHealth > Health.CurrentHealth && receiverValue36 != null)
        {
            ChapterOneEffects.TryPlay(ChapterOneEffect.PlayerHitBlood, hitPoint, hitNormal);
        }

        if (!Health.IsDead)
        {
            return true;
        }

        if (!qteCoordinator.OwnsNativeFailureDeath(sessionId))
        {
            qteCoordinator.Cancel(sessionId, QTECancelReason.PlayerDied);
            BeginDeathSequence();
        }
        return true;
    }

    internal void CompleteNativeQTEDeath()
    {
        if (animCoordinator != null && qteCoordinator != null && qteCoordinator.HoldsNativeDeathPose)
        {
            animCoordinator.UseCompletedPairDeathPose();
        }
        BeginDeathSequence();
        HandleDeathAnimationCompleted();
    }

    /// <summary>
    /// 生命值归零后的唯一死亡入口。这里只锁定玩法并启动死亡动画，
    /// 游戏结束界面由死亡动画完成通知触发。
    /// </summary>
    private void BeginDeathSequence()
    {
        if (deathSequenceStarted)
        {
            return;
        }

        deathSequenceStarted = true;
        inputState.moveInput = Vector3.zero;
        inputState.lookInput = Vector2.zero;
        inputState.isSprinting = false;
        inputState.isFreeLooking = false;
        ForceExitCrouch();
        global::LeonInputBridge receiverValue37 = inputBridge;
        if (!global::System.Object.ReferenceEquals(receiverValue37, null))
        {
            receiverValue37.LockForDeath();
        }

        global::LeonAnimationActionCoordinator receiverValue38 = animCoordinator;
        if (!global::System.Object.ReferenceEquals(receiverValue38, null))
        {
            receiverValue38.StopCurrentHorizontalMotion();
        }

        global::LeonCombat receiverValue39 = combat;
        if (!global::System.Object.ReferenceEquals(receiverValue39, null))
        {
            receiverValue39.HandleDeath();
        }

        global::LeonPlayerAudio receiverValue40 = playerAudio;
        if (!global::System.Object.ReferenceEquals(receiverValue40, null))
        {
            receiverValue40.PlayDeath();
        }

        ChangeState(LeonState.Dead);
        deathCompletionFallbackRoutine = StartCoroutine(WaitForDeathCompletionFallback());
    }

    private void HandleDeathAnimationCompleted()
    {
        if (!deathSequenceStarted || deathCompletionReported || currentState != LeonState.Dead)
        {
            return;
        }

        var motion = GetComponent<LeonActionMotionDriver>();
        if (motion != null && motion.CorpseFalling)
        {
            if (deathCompletionFallbackRoutine != null)
            {
                StopCoroutine(deathCompletionFallbackRoutine);
            }
            deathCompletionFallbackRoutine = StartCoroutine(WaitForCorpseLanding(motion));
            return;
        }
        if (!ReportDeathCompletion())
        {
            return;
        }

        if (deathCompletionFallbackRoutine != null)
        {
            StopCoroutine(deathCompletionFallbackRoutine);
            deathCompletionFallbackRoutine = null;
        }
    }

    private IEnumerator WaitForCorpseLanding(LeonActionMotionDriver motion)
    {
        float elapsed = 0f;
        while (motion != null && motion.CorpseFalling && elapsed < 1.5f)
        {
            yield return null;
            elapsed += Time.unscaledDeltaTime;
        }
        deathCompletionFallbackRoutine = null;
        ReportDeathCompletion();
    }

    private IEnumerator WaitForDeathCompletionFallback()
    {
        yield return new WaitForSecondsRealtime(Mathf.Max(0.1f, deathResultFallbackDelay));
        deathCompletionFallbackRoutine = null;
        var driver = GetComponent<LeonAnimatorDriver>();
        while (!deathCompletionReported && deathSequenceStarted && currentState == LeonState.Dead &&
            (GameManager.Instance == null || driver != null && driver.IsDeathAnimationPlaying()))
        {
            yield return null;
        }

        ReportDeathCompletion();
    }

    private bool ReportDeathCompletion()
    {
        if (!deathSequenceStarted || deathCompletionReported || currentState != LeonState.Dead || GameManager.Instance == null)
        {
            return false;
        }

        deathCompletionReported = true;
        GameManager.Instance.OnPlayerDeath();
        return true;
    }

    private void PlayDamageFeedback(Vector3 hitPoint, float healthLost, Vector3 hitNormal = default, bool spawnGenericImpact = true)
    {
        if (playerAudio != null && Health != null && !Health.IsDead && healthLost > 0f)
        {
            playerAudio.PlayHurt(healthLost / Mathf.Max(1f, Health.MaxHealth));
        }

        global::DamageSystem receiverValue43 = DamageSystem.Instance;
        if (spawnGenericImpact && healthLost > 0f && receiverValue43 != null)
        {
            if (hitNormal.sqrMagnitude < .001f)
            {
                hitNormal = transform.forward;
            }

            receiverValue43.SpawnHitEffect(hitPoint, hitNormal, false);
        }

        global::CombatHUD receiverValue44 = CombatHUD.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue44, null))
        {
            receiverValue44.HitFlash();
        }

        global::RE4CameraController receiverValue45 = cameraController;
        if (!global::System.Object.ReferenceEquals(receiverValue45, null))
        {
            receiverValue45.Shake(0.1f, 1.5f);
        }
    }

    public bool PrepareForQTE()
    {
        if (currentState == LeonState.Dead)
        {
            return false;
        }

        if (inputState.isCrouching && !TrySetCrouching(false))
        {
            return false;
        }

        inputState.moveInput = Vector3.zero;
        inputState.lookInput = Vector2.zero;
        inputState.isSprinting = false;
        inputState.isFreeLooking = false;
        global::LeonCombat receiverValue46 = combat;
        if (!global::System.Object.ReferenceEquals(receiverValue46, null))
        {
            receiverValue46.InterruptForQTE();
        }

        ChangeState(LeonState.QTE);
        return true;
    }

    public void FinishQTEState(bool preserveMovementInput = false)
    {
        if (currentState != LeonState.QTE)
        {
            return;
        }

        if (!preserveMovementInput)
        {
            inputState.moveInput = Vector3.zero;
        }

        inputState.lookInput = Vector2.zero;
        if (!preserveMovementInput)
        {
            inputState.isSprinting = false;
        }

        inputState.isFreeLooking = false;
        ChangeState(LeonState.Idle);
        if (preserveMovementInput)
        {
            global::LeonLocomotion receiverValue47 = locomotion;
            if (!global::System.Object.ReferenceEquals(receiverValue47, null))
            {
                receiverValue47.ResumeAfterQTESuccess();
            }
        }
    }

    bool IItemUseTarget.Valid => this != null;

    float IItemUseTarget.CurrentHealth => currentHealth;

    float IItemUseTarget.HealthMaximum
    {
        get
        {
            if (Health != null)
            {
                return Health.MaxHealth;
            }
            else
            {
                return maxHealth;
            }
        }
    }

    bool IItemUseTarget.HasWeaponModule => weaponHandler != null;

    void IItemUseTarget.IncreaseHealthMaximum(float count)
    {
        if (Health != null)
        {
            Health.IncreaseMaxHealth(count);
            maxHealth = Health.MaxHealth;
        }
    }

    void IItemUseTarget.Healing(float count) => Heal(count);
    void IItemUseTarget.IncreaseCompatibleReserveAmmo(WeaponType type, int count)
    {
        global::LeonWeaponHandler receiverValue49 = weaponHandler;
        if (!global::System.Object.ReferenceEquals(receiverValue49, null))
        {
            receiverValue49.AddReserveAmmo(type, count);
        }
    }

    public bool FireWeapon() => weaponHandler != null && weaponHandler.Fire();

    internal void FlushWeaponMuzzleFlashes()
    {
        weaponHandler?.GetCurrentWeapon()?.FlushChapterOneMuzzleFlashes();
    }
    public void CompleteReload()
    {
        global::LeonWeaponHandler receiverValue50 = weaponHandler;
        if (!global::System.Object.ReferenceEquals(receiverValue50, null))
        {
            receiverValue50.CompleteReload();
        }
    }

    public void StartReload()
    {
        global::LeonWeaponHandler receiverValue51 = weaponHandler;
        if (!global::System.Object.ReferenceEquals(receiverValue51, null))
        {
            receiverValue51.StartReload();
        }
    }

    public bool CanReload()
    {
        return weaponHandler != null && weaponHandler.CanReload();
    }

    public int GetCurrentAmmo()
    {
        if (weaponHandler != null)
        {
            return weaponHandler.GetCurrentAmmo();
        }
        else
        {
            return 0;
        }
    }

    LeonState ILeonDriverHost.CurrentState
    {
        get
        {
            return currentState;
        }
    }

    Vector3 ILeonDriverHost.HorizontalSpeed
    {
        get
        {
            return HorizontalSpeed;
        }
    }

    bool ILeonDriverHost.IsItemPickupActive
    {
        get
        {
            if (animCoordinator != null)
            {
                return animCoordinator.IsItemPickupActive;
            }

            return false;
        }
    }

    bool ILeonDriverHost.HasActiveFullBodyAction
    {
        get
        {
            if (animCoordinator != null)
            {
                return animCoordinator.HasActiveFullBodyAction;
            }

            return false;
        }
    }

    bool ILeonDriverHost.HasPendingWeaponSwitch
    {
        get
        {
            if (animCoordinator != null)
            {
                return animCoordinator.HasPendingWeaponSwitch;
            }

            return false;
        }
    }

    float ILeonDriverHost.GetPistolFireInterval()
    {
        LeonWeaponHandler handler = weaponHandler;
        if (handler == null)
        {
            handler = GetComponent<LeonWeaponHandler>();
        }

        if (handler != null && handler.pistol != null && handler.pistol.data != null)
        {
            return handler.pistol.GetFireInterval();
        }

        return 0f;
    }

    void ILeonDriverHost.PlayShotgunPumpCase()
    {
        LeonWeaponHandler handler = weaponHandler;
        if (handler == null)
        {
            handler = GetComponent<LeonWeaponHandler>();
        }

        if (handler != null)
        {
            WeaponBase shotgun = handler.GetWeapon(WeaponType.Shotgun);
            if (shotgun != null)
            {
                shotgun.PlayChapterOnePumpCase();
            }
        }
    }

    void ILeonDriverHost.CancelShotgunPumpCase()
    {
        LeonWeaponHandler handler = weaponHandler;
        if (handler == null)
        {
            handler = GetComponent<LeonWeaponHandler>();
        }

        if (handler != null)
        {
            WeaponBase shotgun = handler.GetWeapon(WeaponType.Shotgun);
            if (shotgun != null)
            {
                shotgun.CancelChapterOnePumpCase();
            }

            WeaponBase springfield = handler.GetWeapon(WeaponType.SpringfieldM1903);
            if (springfield != null)
            {
                springfield.CancelSpringfieldFireCycle();
            }
        }
    }

    public int GetMaxAmmo()
    {
        if (weaponHandler != null)
        {
            return weaponHandler.GetMaxAmmo();
        }
        else
        {
            return 0;
        }
    }

    public void SwitchWeapon(int slot)
    {
        TrySwitchWeapon((WeaponType)slot);
    }

    public bool TrySwitchWeapon(WeaponType weaponType)
    {
        return weaponHandler != null && weaponHandler.SwitchTo(weaponType);
    }

    public bool IsShooting => currentState == LeonState.Shooting;
    public bool IsAiming => combat != null && combat.IsAiming;
    public bool IsKnifeAttackActive => combat != null && combat.IsKnifeAttackActive;
    public bool IsBusy => currentState == LeonState.Shooting || currentState == LeonState.Reloading || currentState == LeonState.QTE || currentState == LeonState.MeleeAttacking || currentState == LeonState.Traversing;

    public void TriggerMeleeCameraPush()
    {
        global::RE4CameraController receiverValue54 = cameraController;
        if (!global::System.Object.ReferenceEquals(receiverValue54, null))
        {
            receiverValue54.TriggerMeleePush();
        }
    }

    public void RegisterCameraController(RE4CameraController controllerReference, Camera cameraReference, Transform aimTargetReference)
    {
        cameraController = controllerReference;
        if (cameraReference != null)
        {
            playerCamera = cameraReference;
        }

        if (aimTargetReference != null)
        {
            aimTarget = aimTargetReference;
        }
    }

    public void UnregisterCameraController(RE4CameraController controllerReference)
    {
        if (cameraController != controllerReference)
        {
            return;
        }

        ResetFreeView();
        cameraController = null;
    }

    public RE4CameraController CameraController => cameraController;

    internal void ApplyKnifeCameraHeading(float heading, float pitch)
    {
        if (combat != null && combat.knifeModule != null)
        {
            combat.knifeModule.ApplyCameraHeading(heading, pitch);
        }
    }

    internal bool IsHoldingKnifeGuard => combat != null && combat.knifeModule != null && combat.knifeModule.IsHoldingGuardPose;
    internal bool IsKnifeGuardAiming => combat != null && combat.knifeModule != null && combat.knifeModule.IsGuardAiming;
    internal bool IsKnifeThrustAttack
    {
        get
        {
            return combat != null && combat.knifeModule != null && combat.knifeModule.IsThrustAttack;
        }
    }
    // === 管线访问器 ===
    public LeonAnimatorDriver AnimDriver => animDriver;
    public LeonAnimationActionCoordinator AnimCoordinator => animCoordinator;
    public LeonAnimRig AnimRig => animRig;
    public LeonQTECoordinator QTECoordinator => qteCoordinator;
    public bool NewPipelineValid => newPipelineValid;

    /// <summary>实现基类的 OnDestroy 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    public bool TryDeflectIncomingProjectile(
        GameArchitecture.IParryableProjectile projectile,
        Vector3 incomingOrigin,
        Vector3 hitPoint,
        Vector3 velocity)
    {
        if (combat != null && combat.knifeModule != null)
        {
            return combat.knifeModule.TryParryIncomingProjectile(projectile, incomingOrigin, hitPoint, velocity);
        }

        return false;
    }

    public void ReceiveProjectileHit(float damage, Vector3 hitPoint, Vector3 hitNormal, Vector3 incomingOrigin)
    {
        TakeMeleeContactDamage(damage, incomingOrigin, hitPoint, hitNormal);
    }

    protected override void OnDestroy()
    {
        if (deathCompletionFallbackRoutine != null)
        {
            StopCoroutine(deathCompletionFallbackRoutine);
            deathCompletionFallbackRoutine = null;
        }

        if (animCoordinator != null)
        {
            animCoordinator.OnDeathAnimationCompleted -= HandleDeathAnimationCompleted;
        }

        if (Health != null)
        {
            Health.OnHealthChanged -= HandleHealthChanged;
        }

        base.OnDestroy();
    }
}
