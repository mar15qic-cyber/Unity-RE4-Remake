using PP = UnityEngine.Rendering.PostProcessing;
using Unity.Cinemachine;
using UnityEngine;

/// <summary>
/// RE4 Remake 第三人称相机控制器（部门总控门面）— Cinemachine 驱动版。
/// 负责持有序列化调参、Cinemachine 引用、基础跟随/旋转与有限值守卫，
/// 并按固定帧内流水线顺序显式调度下辖五个独立镜头子模块（反冲震动、坠落通路、战斗反馈、呼吸、越肩轨道）。
/// </summary>
[DefaultExecutionOrder(-100)]
public class RE4RThirdPersonCamera : MonoBehaviour
{
    private static readonly int AimParameterHash = Animator.StringToHash("Aim");

    // ========================================================================
    // 模块 1：跟随设置
    // ========================================================================
    [Header("【1】跟随设置")]
    [Tooltip("目标角色 Transform，为空则使用本物体")]
    [SerializeField]
    private Transform target;
    [Tooltip("常态相机偏移（X=左右肩, Y=高度, Z=-距离）")]
    [SerializeField]
    private Vector3 normalOffset = new Vector3(0.5f, 1.6f, -1.8f);
    [Tooltip("瞄准时相机偏移（拉近 + 专属肩位）")]
    [SerializeField]
    private Vector3 aimOffset = new Vector3(0.62f, 1.56f, -0.82f);
    [Tooltip("奔跑时相机偏移（轻微拉远）")]
    [SerializeField]
    private Vector3 sprintOffset = new Vector3(0.5f, 1.65f, -2.0f);

    [Header("蹲伏镜头")]
    [Tooltip("非瞄准蹲伏时的垂直臂偏移")]
    [SerializeField]
    private float crouchExploreVerticalOffset = -0.42f;
    [Tooltip("瞄准蹲伏时的垂直臂偏移")]
    [SerializeField]
    private float crouchAimVerticalOffset = -0.36f;
    [Tooltip("蹲伏时额外拉远的距离")]
    [SerializeField]
    private float crouchDistanceOffset = 0.1f;
    [Tooltip("蹲伏镜头过渡速度")]
    [SerializeField, Min(0.01f)]
    private float crouchCameraBlendSpeed = 8f;

    [Tooltip("位置阻尼时间（秒，越小越跟手）")]
    [SerializeField]
    private float positionDamping = 0.12f;
    [Tooltip("瞄准时位置阻尼时间（更紧密）")]
    [SerializeField]
    private float aimPositionDamping = 0.05f;
    [Tooltip("旋转平滑速度（越大越快收敛）")]
    [SerializeField]
    private float rotationSmoothing = 10f;
    [Tooltip("角色转向时相机自动对齐速度（0=禁用）")]
    [Range(0f, 5f)]
    [SerializeField]
    private float autoAlignSpeed = 0.5f;
    [Tooltip("转向延迟时间（秒，RE4 经典滞后跟随手感）")]
    [Range(0f, 1f)]
    [SerializeField]
    private float turnLagDelay = 0.15f;

    [Header("自由视角回正")]
    [Tooltip("松开自由视角键后，水平回到角色背后的时长；移动鼠标会立即打断")]
    [Min(0.01f)]
    [UnityEngine.Serialization.FormerlySerializedAs("自由视角回正时长")]
    [UnityEngine.InspectorName("自由视角回正时长")]
    public float freeViewRecenteringDuration = 0.3f;

    // ========================================================================
    // 模块 2：鼠标旋转与灵敏度
    // ========================================================================
    [Header("【2】鼠标旋转")]
    [SerializeField]
    private bool invertY = false;
    [SerializeField]
    private Vector2 pitchRange = new Vector2(-65f, 70f);

    [Header("瞄准俯仰高度联动")]
    [Tooltip("抬头达到上限时，相机相对基础高度下降的距离")]
    [SerializeField]
    private float aimLookUpHeightOffset = -0.22f;
    [Tooltip("低头达到下限时，相机相对基础高度升高的距离")]
    [SerializeField]
    private float aimLookDownHeightOffset = 0.32f;
    [Tooltip("水平附近不触发高度联动的角度范围")]
    [SerializeField, Min(0f)]
    private float pitchHeightDeadZone = 2.5f;
    [Tooltip("俯仰高度联动的平滑时间")]
    [SerializeField, Min(0.01f)]
    private float pitchHeightSmoothTime = 0.07f;
    [Tooltip("使用相机碰撞层约束俯仰产生的垂直位移")]
    [SerializeField]
    private bool constrainPitchHeightByCollision = true;

    public const string HorizontalSensitivityPreferenceKey = "Sensitivity_X";
    public const string VerticalSensitivityPreferenceKey = "Sensitivity_Y";
    public const string AimSensitivityPreferenceKey = "AimSensitivity";
    public const float MinimumLookSensitivity = 0.1f;
    public const float MaximumLookSensitivity = 3f;
    public const float MaximumAimSensitivity = 1f;
    public const float DefaultHorizontalSensitivity = 1f;
    public const float DefaultVerticalSensitivity = 1f;
    public const float DefaultAimSensitivity = 0.5f;
    private const float HorizontalDegreesPerPixel = 0.08f;
    private const float VerticalDegreesPerPixel = 0.06f;

    private float horizontalSensitivity = DefaultHorizontalSensitivity;
    private float verticalSensitivity = DefaultVerticalSensitivity;
    private float aimSensitivity = DefaultAimSensitivity;

    // ========================================================================
    // 模块 3：碰撞检测与保护
    // ========================================================================
    [Header("【3】碰撞检测")]
    [Tooltip("碰撞检测层（Start 中自动排除玩家自身层）")]
    [SerializeField]
    private LayerMask collisionMask = ~0;
    [Tooltip("球形碰撞检测半径")]
    [SerializeField]
    private float collisionRadius = 0.25f;
    [Tooltip("碰撞安全边距，防止镜头贴住墙面")]
    [SerializeField]
    private float collisionSkin = 0.06f;
    [Tooltip("上身观察点占镜头臂高度的比例")]
    [Range(0.5f, 1f)]
    [SerializeField]
    private float collisionFocusHeightRatio = 0.85f;
    [Tooltip("战斗镜头距离下限，防止近战或遮挡把镜头压得过近")]
    [SerializeField]
    private float cameraDistanceFloor = 0.72f;
    [Tooltip("遭遇墙体遮挡时镜头仍须保持在角色体积外的最短距离")]
    [SerializeField, Min(0.35f)]
    private float minimumExternalCameraDistance = 0.72f;

    [Header("角色渲染保护")]
    [SerializeField]
    private bool protectPlayerSkinnedRenderers = true;
    [SerializeField]
    private Vector3 minimumPlayerRendererBoundsExtents = new Vector3(2f, 2.5f, 2f);
    [SerializeField]
    private float gameplayNearClipPlane = 0.01f;

    [Header("开局镜头")]
    [SerializeField]
    private bool alignBehindPlayerOnStart = true;
    [SerializeField]
    private float startPitch = 0f;

    [Header("遮挡平滑")]
    [Tooltip("离开遮挡后恢复正常距离的阻尼时间")]
    [SerializeField]
    private float collisionDamping = 0.18f;
    [Tooltip("失去碰撞命中后保持当前距离的时间，防止门框边缘反复切换")]
    [SerializeField]
    private float collisionReleaseDelay = 0.12f;
    [Tooltip("离开窗洞或狭窄通道后的出口舒展平滑时长")]
    [SerializeField, Range(0.15f, 1.0f)]
    private float exitEaseDuration = 0.42f;
    [Tooltip("出口舒展期允许的最大相机拉远速度")]
    [SerializeField, Range(1.5f, 10.0f)]
    private float exitMaxRecoverySpeed = 4.2f;
    [Tooltip("头顶遇到低矮天花板或房梁时允许向下压低的最大高度")]
    [SerializeField, Range(0.1f, 0.8f)]
    private float ceilingDropLimit = 0.52f;
    [Tooltip("是否在 Scene 视图绘制三级避障求解器调试线")]
    [SerializeField]
    private bool debugDrawCollisionSolver = false;

    // ========================================================================
    // 模块 4–11：状态与反馈配置
    // ========================================================================
    [Header("【4】瞄准模式")]
    [SerializeField]
    private float normalFOV = 48f;
    [SerializeField]
    private float aimFOV = 40f;
    [SerializeField]
    private float sprintFOV = 55f;
    [SerializeField]
    private float paramBlendSpeed = 8f;

    [Tooltip("只在独立验收场景中预览待实测的原版姿态。")]
    [SerializeField]
    private bool previewUnverifiedNativeShoulder;

    [Header("【5】镜头震动")]
    [SerializeField]
    private float defaultShakeDuration = 0.3f;

    [Header("【6】剧情锁定")]
    [SerializeField]
    private float unlockRecoverSpeed = 3f;
    internal System.Action<Vector3, Quaternion, float> onExternalLockCamera;
    internal System.Action onExternalUnlockCamera;

    [Header("【7】奔跑效果")]
    [SerializeField]
    private float sprintShakeIntensity = 0.03f;
    [SerializeField]
    private float sprintShakeFrequency = 8f;

    [Header("有效奔跑镜头")]
    [Tooltip("实际水平速度达到此值后才进入奔跑镜头")]
    [SerializeField, Min(0.1f)]
    private float sprintCameraEnterSpeed = 2.25f;
    [Tooltip("实际水平速度低于此值后退出奔跑镜头，避免临界速度反复切换")]
    [SerializeField, Min(0.05f)]
    private float sprintCameraExitSpeed = 1.8f;

    [Header("【8】待机呼吸")]
    [SerializeField]
    private float idleBreathAmplitude = 1.5f;
    [SerializeField]
    private float idleBreathSpeed = 0.3f;
    [SerializeField]
    private float idleBobAmplitude = 0.03f;
    [SerializeField]
    private float aimBreathYawAmplitude = 0.35f;
    [SerializeField]
    private float aimBreathPitchAmplitude = 0.22f;
    [SerializeField]
    private float aimBreathBobAmplitude = 0.012f;
    [SerializeField]
    private float aimBreathSpeed = 1.15f;
    [SerializeField]
    private float aimBreathBlendSpeed = 4f;

    [Header("开火反冲")]
    [SerializeField]
    private float weaponRecoilPitchScale = 0.95f;
    [SerializeField]
    private float weaponRecoilYawScale = 0.02f;
    [SerializeField]
    private float weaponRecoilMinimumPitch = 1.1f;
    [SerializeField]
    private float weaponRecoilMaximumPitch = 4.8f;
    [SerializeField]
    private float weaponRecoilReturnTime = 0.17f;
    [SerializeField]
    private float weaponRecoilShakeScale = 0.25f;
    [SerializeField]
    private float weaponRecoilMaximumShake = 0.45f;
    [SerializeField]
    private float weaponRecoilShakeDuration = 0.075f;
    [SerializeField]
    private float heavyRecoilThreshold = 3f;
    [SerializeField]
    private float heavyRecoilMaximumPitch = 5.6f;
    [SerializeField]
    private float heavyRecoilReturnTime = 0.2f;
    [SerializeField]
    private float heavyRecoilFOVScale = 0.03f;
    [SerializeField]
    private float heavyRecoilMaximumFOV = 0.12f;
    [SerializeField]
    private float heavyRecoilDistanceScale = 0f;
    [SerializeField]
    private float heavyRecoilMaximumDistance = 0f;
    [SerializeField]
    private float heavyRecoilShoulderScale = 0f;
    [SerializeField]
    private float heavyRecoilMaximumShoulder = 0f;
    [SerializeField, Range(0f, 1f), Tooltip("站定手枪点射时，每发上扬保留至下一发的比例。")]
    private float pistolRecoilRetention = .55f;
    [SerializeField, Min(0f), Tooltip("最后一发后保留上扬角的时间（秒）。")]
    private float pistolRecoilHoldTime = .65f;

    [Header("【9】近战镜头微推")]
    [SerializeField]
    private float meleePushDistance = 0.3f;
    [SerializeField]
    private float meleePushDuration = 0.1f;
    [SerializeField]
    private float meleeRecoverDuration = 0.3f;
    [SerializeField]
    private float meleeShakeIntensity = 0.5f;
    [SerializeField]
    private bool autoDetectMelee = true;

    [Header("【11】窗口高落差镜头")]
    [SerializeField, Range(0.05f, 0.5f)]
    private float dropHorizontalDamping = 0.12f;
    [SerializeField, Range(0.1f, 0.8f)]
    private float dropVerticalDamping = 0.36f;
    [SerializeField, Range(0f, 0.8f)]
    private float dropCameraPullback = 0.2f;
    [SerializeField, Range(0f, 10f)]
    private float dropLookDownAngle = 4f;
    [SerializeField, Range(0f, 0.4f)]
    private float dropImpactCompression = 0.12f;
    [SerializeField, Range(0f, 8f)]
    private float dropImpactPitch = 2f;
    [SerializeField, Range(0.05f, 0.5f)]
    private float dropImpactDuration = 0.22f;
    [SerializeField, Range(0.1f, 1f)]
    private float dropRecoveryDuration = 0.42f;
    [SerializeField, Range(2f, 10f)]
    private float minimumDropImpactSpeed = 4f;
    [SerializeField, Range(4f, 14f)]
    private float maximumDropImpactSpeed = 8f;

    [Header("【10】敌人近距离自动拉远")]
    [SerializeField]
    private LayerMask enemyLayerMask = 0;
    [SerializeField]
    private float enemyProximityRange = 3f;
    [SerializeField]
    private float enemyZoomOutFactor = 1.3f;
    [SerializeField]
    private float enemyZoomSpeed = 3f;
    [SerializeField]
    private int enemyCheckFrameInterval = 5;

    // ========================================================================
    // 组合子模块（部门下辖积木，由总控按单向流水线调度）
    // ========================================================================
    private readonly CameraRecoilAndShakeModule recoilAndShakeModule = new CameraRecoilAndShakeModule();
    private readonly CameraDropAndTraversalModule dropAndTraversalModule = new CameraDropAndTraversalModule();
    private readonly CameraCombatFeedbackModule combatFeedbackModule = new CameraCombatFeedbackModule();
    private readonly CameraBreathingModule breathingModule = new CameraBreathingModule();
    private readonly WeaponAdsCameraModule adsCameraModule = new WeaponAdsCameraModule();
    private WeaponBase springfieldAdsWeapon;
    private float springfieldBoltFraming;
    private int springfieldRenderFrame = -1;

    private bool UsesSpringfieldSight => controller != null && controller.currentWeapon == WeaponType.SpringfieldM1903;

    internal bool IsSpringfieldSightView => springfieldAdsWeapon != null && adsCameraModule.AdsWeight > 0.01f
        && !isLocked && !inputSuppressed && !externalVillageCameraSampling;

    internal bool IsSpringfieldIronSight => UsesSpringfieldSight && IsSpringfieldSightView
        && adsCameraModule.ActiveAimStyle == WeaponAimStyle.IronSightAds;

    public float AdsWeight
    {
        get
        {
            return adsCameraModule.AdsWeight;
        }
    }

    internal bool HasScopeHousing => springfieldAdsWeapon != null && springfieldAdsWeapon.HasScopeHousing;
    internal int ScopeMagnification => adsCameraModule.Magnification;
    internal float ScopeGlassBlur => adsCameraModule.GlassBlur;

    internal bool TryToggleScopeZoom()
    {
        if (!IsSpringfieldSightView || controller == null || !controller.IsAiming
            || controller.currentState is not (LeonState.Aiming or LeonState.Shooting) || !controller.TryGetComponent(out LeonWeaponHandler holder) || holder.IsSwitching)
        {
            return false;
        }
        return adsCameraModule.TryToggleMagnification();
    }

    public float ScopeOverlayWeight
    {
        get
        {
            return adsCameraModule.ScopeOverlayWeight;
        }
    }

    public bool IsScopeRttActive
    {
        get
        {
            return adsCameraModule.IsScopeRttActive;
        }
    }

    public void UpdateWeaponAdsState(
        bool isAiming,
        WeaponAimStyle aimStyle,
        float ironSightFov,
        float scopeFov,
        bool usesScopeRtt,
        float deltaTime)
    {
        adsCameraModule.TickAds(isAiming, aimStyle, curFOV, ironSightFov, scopeFov, usesScopeRtt, 10f, deltaTime);
    }

    public void ResetWeaponAdsState()
    {
        if (springfieldAdsWeapon != null)
        {
            springfieldAdsWeapon.SetSpringfieldScopedView(false);
        }
        adsCameraModule.Reset(normalFOV);
        springfieldAdsWeapon = null;
        springfieldBoltFraming = 0f;
    }
    private readonly CameraShoulderOrbitModule shoulderOrbitModule = new CameraShoulderOrbitModule();

    // ========================================================================
    // 场景绑定与基础状态
    // ========================================================================
    private LeonController controller;
    private Animator anim;
    private Camera cam;
    private const float FlashDuration = .9f;
    private double flashExposureUntil;
    private float flashStrength;
    private PP.PostProcessVolume flashBloom;

    private void PresentThrowableFlash(Vector3 center, float range, LayerMask terrain, AudioEventData listenerAudio)
    {
        var player = LeonController.Instance;
        if (cam == null || player == null || range <= 0f)
        {
            return;
        }
        float distance = Vector3.Distance(player.transform.position, center);
        Vector3 toward = center - cam.transform.position;
        float facing = Vector3.Dot(cam.transform.forward,toward.normalized);
        if (distance >= range * 1.65f || !ThrowableCombatModule.HasExposure(cam.transform.position,center,terrain))
        {
            return;
        }
        // 保留原有听觉范围，只扩展画面泛白的过渡区。
        if (distance <= range && facing >= .5f && listenerAudio != null && AudioManager.HasInstance)
        {
            AudioManager.Instance.Play(listenerAudio);
        }
        float falloff = 1f - Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.16f,1.65f,distance / range));
        float view = Mathf.SmoothStep(.13f,1f,Mathf.InverseLerp(-.45f,.91f,facing));
        float strength = falloff * view;
        if (strength < CurrentFlash() || strength < .005f)
        {
            return;
        }
        flashStrength = strength;
        flashExposureUntil = Time.timeAsDouble + FlashDuration;
        if (flashBloom == null && cam.TryGetComponent<PP.PostProcessLayer>(out var layer) && layer.enabled)
        {
            for (int index = 0; index < 32; index++)
            {
                if ((layer.volumeLayer.value & (1 << index)) == 0)
                {
                    continue;
                }
                var bloom = ScriptableObject.CreateInstance<PP.Bloom>();
                bloom.enabled.Override(true);
                bloom.intensity.Override(6f);
                bloom.threshold.Override(.48f);
                flashBloom = PP.PostProcessManager.instance.QuickVolume(index,110f,bloom);
                break;
            }
        }
        UpdateFlashBloom();
    }

    private float CurrentFlash()
    {
        float remaining = Mathf.Clamp01((float)(flashExposureUntil-Time.timeAsDouble) / FlashDuration);
        float age = (1f - remaining) * FlashDuration;
        float pulse = 1f - Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.034f,.19f,age));
        return flashStrength * (.7f * pulse + .3f * remaining * remaining);
    }

    private void UpdateFlashBloom()
    {
        if (flashBloom != null)
        {
            flashBloom.weight = CurrentFlash();
            if (flashExposureUntil <= Time.timeAsDouble)
            {
                PP.RuntimeUtilities.DestroyVolume(flashBloom,true,true);
                flashBloom = null;
            }
        }
    }

    private void OnGUI()
    {
        if (Event.current.type != EventType.Repaint || flashExposureUntil <= Time.timeAsDouble)
        {
            return;
        }
        Color previous = GUI.color;
        GUI.color = new Color(.94f,.97f,1f,CurrentFlash() * .94f);
        GUI.DrawTexture(new Rect(0f,0f,Screen.width,Screen.height),Texture2D.whiteTexture);
        GUI.color = previous;
    }

    private CinemachineBrain gameplayBrain;
    private CinemachineCamera vcam;
    private CinemachineThirdPersonFollow tpf;
    private CinemachinePanTilt panTilt;
    private CinemachineDeoccluder deoccluder;
    private RE4StableCameraCollision stableCollision;
    private Transform followPivot;

    private Vector3 basePivotPos;
    private Vector3 pivotVel;
    private float yaw;
    private float pitch;
    private bool currentFrameIsRecentering;
    private int aimTakeOverFrame = -1;
    private float aimPushWeight;
    private Vector3 gateFollowOffset;
    private bool gateFollowActive;
    private float currentCollisionCompression;
    private bool hasOverrideCollisionFocus;
    private Vector3 overrideCollisionFocusRoot;
    private bool externalVillageCameraSampling;
    private float turnLagTimer;
    private float lastTargetYaw;

    private CameraPoseStateParams[] states;
    private float curDistance;
    private float curVerticalArm;
    private float curShoulderX;
    private float curFOV;
    private Vector3 curDamping = new Vector3(0.1f, 0.1f, 0.1f);

    private bool sceneRigConfigured;
    private bool inputSuppressed;
    private CameraProfile activeProfile;
    private bool isLocked;
    private Vector3 lockedPosition;
    private Quaternion lockedRotation;
    private float lockedFOV;
    private float unlockBoost;
    private bool cameraSprintActive;
    private float crouchCameraWeight;
    private float pitchHeightOffset;
    private float pitchHeightVelocity;

    private int lastFiniteFailureFrame = -1;
    private float nextFiniteWarningTime;

    // ========================================================================
    // 内部只读快照与外部接口
    // ========================================================================
    internal float PassageCameraWeight
    {
        get { return dropAndTraversalModule.PassageCameraWeight; }
    }

    internal WindowTraversalPoint ActiveTraversalWindow
    {
        get { return dropAndTraversalModule.ActiveTraversalWindow; }
    }

    internal float ExitEaseWeight
    {
        get { return dropAndTraversalModule.ReadExitEaseWeight(exitEaseDuration); }
    }

    internal float CollisionCompressionRatio
    {
        get { return currentCollisionCompression; }
    }

    internal float AimShoulderLockWeight
    {
        get { return shoulderOrbitModule.ShoulderModeWeight; }
    }

    internal float PistolFramingWeight
    {
        get { return shoulderOrbitModule.PistolFramingWeight; }
    }

    internal Vector3 CurrentAimWorldForward
    {
        get
        {
            if (!isLocked && !inputSuppressed && followPivot != null && panTilt != null)
            {
                Quaternion orientation = followPivot.rotation
                    * Quaternion.Euler(panTilt.TiltAxis.Value, panTilt.PanAxis.Value, 0f);
                return orientation * Vector3.forward;
            }

            if (cam != null)
            {
                return cam.transform.forward;
            }

            return Vector3.forward;
        }
    }

    internal Transform ControllerTransform
    {
        get
        {
            if (controller != null)
            {
                return controller.transform;
            }

            return null;
        }
    }

    public bool IsLocked
    {
        get { return isLocked; }
    }

    public float DistanceScale
    {
        get { return 1f; }
    }

    public float HorizontalLookSensitivity
    {
        get { return horizontalSensitivity; }
    }

    public float VerticalLookSensitivity
    {
        get { return verticalSensitivity; }
    }

    public float AimLookSensitivity
    {
        get { return aimSensitivity; }
    }

    public bool IsVerticalLookInverted
    {
        get { return invertY; }
    }

    internal void SetExternalVillageCameraSampling(bool active)
    {
        externalVillageCameraSampling = active;
    }

    public void ConfigureSceneRig(
        LeonController playerController,
        Transform cameraAnchor,
        Camera mainCamera,
        CinemachineCamera gameplayCamera,
        CinemachineThirdPersonFollow thirdPersonFollow,
        CinemachinePanTilt cameraPanTilt,
        CinemachineDeoccluder cameraDeoccluder,
        Transform cameraFollowTarget)
    {
        controller = playerController;
        if (playerController != null)
        {
            anim = playerController.GetComponent<Animator>();
        }
        else
        {
            anim = null;
        }

        target = cameraAnchor;
        cam = mainCamera;
        if (cam != null)
        {
            cam.depthTextureMode |= DepthTextureMode.Depth;
        }
        vcam = gameplayCamera;
        tpf = thirdPersonFollow;
        panTilt = cameraPanTilt;
        deoccluder = cameraDeoccluder;
        followPivot = cameraFollowTarget;
        sceneRigConfigured = true;
    }

    public void ApplyProfile(CameraProfile profile)
    {
        if (profile == null)
        {
            return;
        }

        bool shouldBlendFromCurrent = states != null && Application.isPlaying && sceneRigConfigured;
        activeProfile = profile;
        normalOffset = profile.explorePose.offset;
        aimOffset = profile.aimPose.offset;
        sprintOffset = profile.sprintPose.offset;
        normalFOV = profile.explorePose.fieldOfView;
        aimFOV = profile.aimPose.fieldOfView;
        sprintFOV = profile.sprintPose.fieldOfView;
        paramBlendSpeed = Mathf.Max(0.01f, profile.blendSpeed);

        if (states != null)
        {
            BuildStates();
            if (!shouldBlendFromCurrent)
            {
                ApplyStateParams(states[ResolveCameraStateIndex()]);
            }
        }
    }

    public void SetInputSuppressed(bool value)
    {
        inputSuppressed = value;
        if (value)
        {
            ResetWeaponAdsState();
            if (controller != null)
            {
                controller.ResetFreeView();
            }

            ClearDropCameraImmediate();
        }
    }

    public void BeginDropCamera()
    {
        if (isLocked || inputSuppressed)
        {
            return;
        }

        dropAndTraversalModule.BeginDropCamera();
    }

    public void NotifyDropImpact(float downwardSpeed)
    {
        dropAndTraversalModule.NotifyDropImpact(
            downwardSpeed,
            minimumDropImpactSpeed,
            maximumDropImpactSpeed,
            LogRecoveredFiniteWarning);
    }

    public void EndDropCamera()
    {
        dropAndTraversalModule.EndDropCamera();
    }

    public void ClearDropCameraImmediate()
    {
        dropAndTraversalModule.ClearDropCameraImmediate();
    }

    /// <summary>翻窗或通道动作进入时记录当前穿越窗口，避免窗框与碎玻璃触发近距避障闪烁。</summary>
    public void BeginWindowTraversalCamera(WindowTraversalPoint window)
    {
        dropAndTraversalModule.BeginWindowTraversalCamera(window);
    }

    /// <summary>翻窗或通道动作退出时释放窗口上下文，并触发窄到宽的出口舒展期。</summary>
    public void EndWindowTraversalCamera(WindowTraversalPoint window, bool triggerExitEase = true)
    {
        dropAndTraversalModule.EndWindowTraversalCamera(window, triggerExitEase, exitEaseDuration);
    }

    internal void SetOverrideCollisionFocusRoot(bool enabled, Vector3 rootPosition)
    {
        hasOverrideCollisionFocus = enabled;
        overrideCollisionFocusRoot = rootPosition;
    }

    internal Vector3 ReadStableCollisionFocusPosition(Vector3 up)
    {
        Vector3 safeUp;
        if (up.sqrMagnitude > 0.001f)
        {
            safeUp = up.normalized;
        }
        else
        {
            safeUp = Vector3.up;
        }

        float torsoHeight = Mathf.Lerp(1.36f, 1.04f, crouchCameraWeight);
        if (hasOverrideCollisionFocus)
        {
            return overrideCollisionFocusRoot + safeUp * torsoHeight;
        }

        if ((inputSuppressed || isLocked || gateFollowActive) && followPivot != null)
        {
            return followPivot.position;
        }

        if (controller != null)
        {
            return controller.transform.position + shoulderOrbitModule.NativeAnchorDelta + safeUp * torsoHeight;
        }

        if (target != null)
        {
            return target.position + safeUp * torsoHeight;
        }

        if (followPivot != null)
        {
            return followPivot.position;
        }

        return transform.position + safeUp * torsoHeight;
    }

    internal void SetCollisionCompressionRatio(float ratio)
    {
        if (IsFinite(ratio))
        {
            currentCollisionCompression = Mathf.Clamp01(ratio);
        }
    }

    internal CameraCollisionSolver.SolveSettings ReadCollisionSolverSettings()
    {
        CameraCollisionSolver.SolveSettings settings = CameraCollisionSolver.SolveSettings.CreateDefault();
        settings.releaseDelay = Mathf.Clamp(collisionReleaseDelay, 0f, 0.25f);
        settings.normalRecoveryDamping = Mathf.Max(0.05f, collisionDamping);
        settings.exitEaseRecoveryDamping = Mathf.Max(settings.normalRecoveryDamping, exitEaseDuration * 0.58f);
        settings.maxExitRecoverySpeed = Mathf.Max(1.0f, exitMaxRecoverySpeed);
        settings.ceilingDropLimit = Mathf.Max(0.05f, ceilingDropLimit);
        return settings;
    }

    /// <summary>从玩家正在看到的方向接管，保留跟随位置和碰撞状态。</summary>
    public void SynchronizeObserveDirection(bool aimTakeOver = false)
    {
        if (cam == null)
        {
            return;
        }

        Vector3 angle = cam.transform.eulerAngles;
        yaw = Mathf.DeltaAngle(0f, angle.y);
        pitch = Mathf.Clamp(Mathf.DeltaAngle(0f, angle.x), pitchRange.x, pitchRange.y);
        if (followPivot != null)
        {
            followPivot.rotation = Quaternion.Euler(0f, yaw, 0f);
        }

        lastTargetYaw = GetCharacterYaw();
        turnLagTimer = 0f;
        if (aimTakeOver)
        {
            aimTakeOverFrame = Time.frameCount;
        }
    }

    public void SynchronizeFromCamera()
    {
        if (cam == null)
        {
            return;
        }

        Vector3 euler = cam.transform.eulerAngles;
        yaw = Mathf.Repeat(euler.y + 180f, 360f) - 180f;
        float cameraPitch = euler.x;
        if (cameraPitch > 180f)
        {
            cameraPitch -= 360f;
        }

        pitch = Mathf.Clamp(cameraPitch, pitchRange.x, pitchRange.y);
        pivotVel = Vector3.zero;
        unlockBoost = 0f;
    }

    public void SetCollisionMask(LayerMask mask)
    {
        collisionMask = mask;
        ApplyCollisionSettings();
    }

    public void Shake(float duration, float magnitude)
    {
        CameraShake(magnitude, duration);
    }

    /// <summary>震屏公共方法。</summary>
    public void CameraShake(float intensity, float duration)
    {
        recoilAndShakeModule.TriggerShake(intensity, duration, defaultShakeDuration);
    }

    /// <summary>触发武器开火后坐反馈。</summary>
    public void TriggerWeaponRecoil(
        float recoilAmount,
        float shakeMultiplier = 1f,
        float accumulatedAngleMaximum = 0f,
        float recenteringTime = 0f)
    {
        CameraRecoilAndShakeModule.Settings settings = BuildRecoilSettings();
        recoilAndShakeModule.TriggerWeaponRecoil(
            recoilAmount,
            shakeMultiplier,
            accumulatedAngleMaximum,
            recenteringTime,
            in settings,
            IsAiming,
            controller,
            activeProfile,
            curShoulderX,
            GetMoveMagnitude());
    }

    /// <summary>触发近战镜头微推。</summary>
    public void TriggerMeleePush()
    {
        combatFeedbackModule.TriggerMeleePush(
            meleePushDuration,
            meleeRecoverDuration,
            CameraShake,
            meleeShakeIntensity);
    }

    /// <summary>锁定相机到指定位置/旋转（剧情用）。</summary>
    public void LockCamera(Vector3 position, Quaternion rotation, float fov = 55f)
    {
        if (controller != null)
        {
            controller.ResetFreeView();
        }

        ClearDropCameraImmediate();
        if (onExternalLockCamera != null)
        {
            onExternalLockCamera(position, rotation, fov);
            return;
        }

        isLocked = true;
        lockedPosition = position;
        lockedRotation = rotation;
        lockedFOV = fov;
        if (vcam != null)
        {
            vcam.enabled = false;
        }

        CinemachineBrain brain = null;
        if (cam != null)
        {
            brain = cam.GetComponent<CinemachineBrain>();
        }

        if (brain != null)
        {
            brain.enabled = false;
        }
    }

    public void LockCamera(Transform lockTransform, float fov = 55f)
    {
        LockCamera(lockTransform.position, lockTransform.rotation, fov);
    }

    /// <summary>解除锁定，平滑回弹至跟随状态。</summary>
    public void UnlockCamera()
    {
        if (onExternalUnlockCamera != null)
        {
            onExternalUnlockCamera();
            return;
        }

        if (!isLocked)
        {
            return;
        }

        isLocked = false;
        unlockBoost = 1f;
        if (vcam != null)
        {
            vcam.enabled = true;
        }

        CinemachineBrain brain = null;
        if (cam != null)
        {
            brain = cam.GetComponent<CinemachineBrain>();
        }

        if (brain != null)
        {
            brain.enabled = true;
        }

        Vector3 e = cam.transform.eulerAngles;
        yaw = Mathf.Repeat(e.y + 180f, 360f) - 180f;
        float p = e.x;
        if (p > 180f)
        {
            p -= 360f;
        }

        pitch = Mathf.Clamp(p, pitchRange.x, pitchRange.y);
        Quaternion yawRot = Quaternion.Euler(0f, yaw, 0f);
        Vector3 offset = yawRot * new Vector3(curShoulderX, curVerticalArm, -curDistance);
        basePivotPos = cam.transform.position - offset;
        shoulderOrbitModule.SnapShoulderPitch(pitch);
        pivotVel = Vector3.zero;
    }

    public void SetInvertY(bool inverted, bool saveToPreferences = true)
    {
        invertY = inverted;
        if (!saveToPreferences)
        {
            return;
        }

        int value = 0;
        if (inverted)
        {
            value = 1;
        }

        PlayerPrefs.SetInt("InvertY", value);
        PlayerPrefs.Save();
    }

    public void ReloadInvertY()
    {
        int defaultValue = 0;
        if (invertY)
        {
            defaultValue = 1;
        }

        SetInvertY(PlayerPrefs.GetInt("InvertY", defaultValue) == 1, false);
    }

    public void SetLookSensitivity(float horizontal, float vertical, float aim, bool saveToPreferences = true)
    {
        if (!IsFinite(horizontal))
        {
            horizontal = DefaultHorizontalSensitivity;
        }

        if (!IsFinite(vertical))
        {
            vertical = DefaultVerticalSensitivity;
        }

        if (!IsFinite(aim))
        {
            aim = DefaultAimSensitivity;
        }

        horizontalSensitivity = Mathf.Clamp(horizontal, MinimumLookSensitivity, MaximumLookSensitivity);
        verticalSensitivity = Mathf.Clamp(vertical, MinimumLookSensitivity, MaximumLookSensitivity);
        aimSensitivity = Mathf.Clamp(aim, MinimumLookSensitivity, MaximumAimSensitivity);
        if (!saveToPreferences)
        {
            return;
        }

        PlayerPrefs.SetFloat(HorizontalSensitivityPreferenceKey, horizontalSensitivity);
        PlayerPrefs.SetFloat(VerticalSensitivityPreferenceKey, verticalSensitivity);
        PlayerPrefs.SetFloat(AimSensitivityPreferenceKey, aimSensitivity);
        PlayerPrefs.Save();
    }

    public void SetHorizontalLookSensitivity(float value, bool saveToPreferences = true)
    {
        SetLookSensitivity(value, verticalSensitivity, aimSensitivity, saveToPreferences);
    }

    public void SetVerticalLookSensitivity(float value, bool saveToPreferences = true)
    {
        SetLookSensitivity(horizontalSensitivity, value, aimSensitivity, saveToPreferences);
    }

    public void SetAimLookSensitivity(float value, bool saveToPreferences = true)
    {
        SetLookSensitivity(horizontalSensitivity, verticalSensitivity, value, saveToPreferences);
    }

    public void ReloadLookSensitivity()
    {
        SetLookSensitivity(
            PlayerPrefs.GetFloat(HorizontalSensitivityPreferenceKey, DefaultHorizontalSensitivity),
            PlayerPrefs.GetFloat(VerticalSensitivityPreferenceKey, DefaultVerticalSensitivity),
            PlayerPrefs.GetFloat(AimSensitivityPreferenceKey, DefaultAimSensitivity),
            false);
    }

    // ========================================================================
    // 越肩模块内部协同入口（供入村交接、碰撞扩展与单元测试调用）
    // ========================================================================
    internal void SnapAfterVillageEntrance(Quaternion facing)
    {
        if (target == null || vcam == null || followPivot == null || panTilt == null || cam == null)
        {
            return;
        }

        SetVillageViewAngles(facing);
        // 复用平滑末镜已收敛的肩位与避障历史，不再重置碰撞状态，避免交接瞬间左右震荡。
        shoulderOrbitModule.ClearNativeAnchorDelta();
        basePivotPos = target.position + shoulderOrbitModule.NativeAnchorDelta;
        pivotVel = Vector3.zero;
        unlockBoost = 0f;
        breathingModule.ResetIdleForHandoff();
        adsCameraModule.Reset(normalFOV);
        combatFeedbackModule.ResetForHandoff();
        lastTargetYaw = GetCharacterYaw();
        turnLagTimer = 0f;
        shoulderOrbitModule.ResetPitchAndClearance(true);
        AlignShoulderRig(basePivotPos);
        vcam.PreviousStateIsValid = true;

        Vector3 savedDamping = Vector3.zero;
        if (tpf != null)
        {
            savedDamping = tpf.Damping;
            tpf.Damping = Vector3.zero;
        }

        try
        {
            vcam.InternalUpdateCameraState(Vector3.up, Mathf.Max(0.001f, Time.unscaledDeltaTime));
        }
        finally
        {
            if (tpf != null)
            {
                tpf.Damping = savedDamping;
            }
        }

        CameraState state = vcam.State;
        cam.transform.SetPositionAndRotation(state.GetFinalPosition(), state.GetFinalOrientation());
        cam.fieldOfView = state.Lens.FieldOfView;
    }

    internal bool TrySampleVillageShoulder(
        Vector3 exitPosition,
        Quaternion facing,
        bool resetCollisionState,
        out CameraState state)
    {
        state = default;
        if (vcam == null || followPivot == null || tpf == null || panTilt == null || target == null)
        {
            return false;
        }

        // 暂停期间刚体的显示位置可能仍在门口，使用源演员本帧的交还站位采样并同步避障观察原点。
        SetVillageViewAngles(facing);
        AlignShoulderRig(exitPosition);
        SetOverrideCollisionFocusRoot(true, exitPosition);

        Vector3 savedDamping = tpf.Damping;
        tpf.Damping = Vector3.zero;
        vcam.PreviousStateIsValid = !resetCollisionState;
        float sampleDeltaTime;
        if (resetCollisionState)
        {
            sampleDeltaTime = -1f;
        }
        else
        {
            sampleDeltaTime = Mathf.Max(0.001f, Time.unscaledDeltaTime);
        }

        try
        {
            vcam.InternalUpdateCameraState(Vector3.up, sampleDeltaTime);
            state = vcam.State;
        }
        finally
        {
            tpf.Damping = savedDamping;
            SetOverrideCollisionFocusRoot(false, Vector3.zero);
        }

        return true;
    }

    internal Vector2 CaptureShoulderViewAngles()
    {
        if (cam == null)
        {
            return new Vector2(yaw, pitch);
        }

        // 输入角在相机阻尼之前，转身途中要记住玩家最后实际看到的视角。
        Vector3 view = cam.transform.eulerAngles;
        return new Vector2(Mathf.DeltaAngle(0f, view.y), Mathf.DeltaAngle(0f, view.x));
    }

    internal void ResumeShoulderAtAngles(Vector2 angles)
    {
        yaw = angles.x;
        pitch = Mathf.Clamp(angles.y, pitchRange.x, pitchRange.y);
        pivotVel = Vector3.zero;
        unlockBoost = 0f;
        RefreshShoulderAfterExternalCamera();
    }

    internal void ResumeShoulderFromOutput()
    {
        SynchronizeFromCamera();
        RefreshShoulderAfterExternalCamera();
    }

    internal Vector3 PlaceShoulderCamera(
        in CameraState state,
        Vector3 basePosition,
        float dt,
        bool previousStateValid)
    {
        return shoulderOrbitModule.PlaceShoulderCamera(
            in state,
            basePosition,
            dt,
            previousStateValid,
            followPivot,
            panTilt,
            controller,
            isLocked,
            inputSuppressed,
            crouchCameraWeight,
            yaw,
            recoilAndShakeModule.DistanceOffset);
    }

    internal void KeepUpperBodyInFrame(ref CameraState state, float deltaTime)
    {
        shoulderOrbitModule.KeepUpperBodyInFrame(
            ref state,
            deltaTime,
            controller,
            isLocked,
            inputSuppressed,
            crouchCameraWeight,
            currentCollisionCompression,
            recoilAndShakeModule.VisiblePitchOffset,
            pitchRange);
    }

    /// <summary>求解越肩 ADS 机位。</summary>
    public static Vector3 SolveOverShoulderAimPosition(
        Vector3 earLevelAnchor,
        Vector3 torsoAxisAnchor,
        Quaternion orientation,
        float tanX,
        float tanY,
        float nearDepth,
        float lookPitch,
        bool isLongGun,
        float recoilDistanceOffset)
    {
        return CameraShoulderOrbitModule.SolveOverShoulderAimPosition(
            earLevelAnchor,
            torsoAxisAnchor,
            orientation,
            tanX,
            tanY,
            nearDepth,
            lookPitch,
            isLongGun,
            recoilDistanceOffset);
    }

    /// <summary>计算准星区让位偏移。</summary>
    public static Vector3 ComputeReticleClearanceLocalOffset(
        Vector3 baseGunPosition,
        Quaternion orientation,
        float tanX,
        float tanY,
        float lookPitch,
        Vector3 rightShoulderPos,
        bool hasRightShoulder,
        Vector3 rightElbowPos,
        bool hasRightElbow,
        Vector3 headPos,
        bool hasHead)
    {
        return CameraShoulderOrbitModule.ComputeReticleClearanceLocalOffset(
            baseGunPosition,
            orientation,
            tanX,
            tanY,
            lookPitch,
            rightShoulderPos,
            hasRightShoulder,
            rightElbowPos,
            hasRightElbow,
            headPos,
            hasHead);
    }

    // ========================================================================
    // Unity 生命周期与单一流水线（Single Tick）
    // ========================================================================
    void OnValidate()
    {
        enemyCheckFrameInterval = Mathf.Max(1, enemyCheckFrameInterval);
    }

    void OnEnable()
    {
        CinemachineCore.CameraUpdatedEvent.AddListener(AlignSpringfieldAfterCameraUpdate);
        Camera.onPreCull += ApplySpringfieldSightView;
        CombatEventDispatcher.OnThrowableFlash += PresentThrowableFlash;
    }

    void OnDisable()
    {
        CinemachineCore.CameraUpdatedEvent.RemoveListener(AlignSpringfieldAfterCameraUpdate);
        Camera.onPreCull -= ApplySpringfieldSightView;
        CombatEventDispatcher.OnThrowableFlash -= PresentThrowableFlash;
        flashExposureUntil = 0;
        flashStrength = 0f;
        UpdateFlashBloom();
        ResetWeaponAdsState();
    }

    void Start()
    {
        ReloadInvertY();
        ReloadLookSensitivity();
        if (!sceneRigConfigured)
        {
            Debug.LogError("[RE4RThirdPersonCamera] 未由场景级 RE4CameraController 配置，停止运行。", this);
            enabled = false;
            return;
        }

        if (controller == null
            || target == null
            || cam == null
            || vcam == null
            || tpf == null
            || panTilt == null
            || deoccluder == null
            || followPivot == null)
        {
            Debug.LogError("[RE4RThirdPersonCamera] 场景级摄像机引用不完整，停止运行。", this);
            enabled = false;
            return;
        }

        BuildStates();
        curDistance = states[0].cameraDistance;
        curVerticalArm = states[0].verticalArm;
        curShoulderX = states[0].shoulderX;
        curFOV = states[0].fov;
        curDamping = states[0].damping;
        basePivotPos = target.position;
        yaw = ResolveInitialYaw();
        pitch = Mathf.Clamp(startPitch, pitchRange.x, pitchRange.y);
        lastTargetYaw = yaw;
        if (!ValidateFiniteCameraState("初始化"))
        {
            return;
        }

        vcam.Follow = followPivot;
        vcam.LookAt = null;
        if (cam.TryGetComponent(out gameplayBrain))
        {
            // 跟随轴在 LateUpdate 写入，镜头也在同一渲染帧读取。
            gameplayBrain.UpdateMethod = CinemachineBrain.UpdateMethods.LateUpdate;
        }

        panTilt.ReferenceFrame = CinemachinePanTilt.ReferenceFrames.TrackingTarget;
        panTilt.PanAxis.Range = new Vector2(-180f, 180f);
        panTilt.PanAxis.Wrap = true;
        panTilt.TiltAxis.Range = new Vector2(pitchRange.x, pitchRange.y);
        panTilt.TiltAxis.Wrap = false;

        ApplyCollisionSettings();
        ApplyLensSafetySettings();
        ApplyPlayerRendererVisibilityGuard();
        SnapToInitialCameraPose();

        if (!ChapterLoadingView.IsPresenting)
        {
            UICursorManager cursorManager = UICursorManager.Instance;
            if (cursorManager != null)
            {
                cursorManager.HideCustomCursor();
            }
        }
    }

    void LateUpdate()
    {
        UpdateFlashBloom();
        if (controller == null && target == null)
        {
            return;
        }

        if (cam == null || vcam == null)
        {
            return;
        }

        if (!ValidateFiniteCameraState("帧开始"))
        {
            return;
        }

        if (states == null)
        {
            BuildStates();
        }

        if (controller != null)
        {
            controller.UpdateFreeLookState();
        }

        currentFrameIsRecentering = false;
        if (isLocked || inputSuppressed)
        {
            if (controller != null)
            {
                controller.ResetFreeView();
            }
        }

        float dt = Time.deltaTime;
        if (!IsFinite(dt) || dt < 0f)
        {
            dt = 0f;
        }

        // 剧情锁定最高优先级
        if (isLocked)
        {
            ResetWeaponAdsState();
            ApplyLockedCamera(dt);
            return;
        }

        bool openingGate = controller != null
            && controller.AnimCoordinator != null
            && controller.AnimCoordinator.IsVillageGateOpening;
        bool traversing = controller != null && controller.currentState == LeonState.Traversing;
        bool inPassage = openingGate || traversing;
        dropAndTraversalModule.UpdatePassageWeight(inPassage, dt, exitEaseDuration);

        bool inQteCameraFreeze = controller != null && controller.currentState == LeonState.QTE;
        shoulderOrbitModule.TickExternalHandoffTimer(inQteCameraFreeze, dt);

        if (openingGate && !gateFollowActive && target != null)
        {
            gateFollowOffset = basePivotPos - controller.transform.position;
        }

        gateFollowActive = openingGate;

        float aimTarget = 0f;
        if (IsAiming && !UsesSpringfieldSight && !traversing && controller != null && controller.currentWeapon != WeaponType.Knife)
        {
            aimTarget = 1f;
        }

        aimPushWeight = Mathf.MoveTowards(aimPushWeight, aimTarget, dt / .15f);

        if (!inputSuppressed && !openingGate)
        {
            DriveInput(dt);
        }

        if (!ValidateFiniteCameraState("输入更新后"))
        {
            return;
        }

        if (externalVillageCameraSampling)
        {
            ResetWeaponAdsState();
            return;
        }

        // 按固定流水线顺序调度各镜头子模块
        UpdateCameraSprintState();
        shoulderOrbitModule.UpdateShoulderOrbit(
            dt,
            pitch,
            pitchRange,
            controller,
            activeProfile,
            IsAiming,
            isLocked,
            inputSuppressed);
        UpdateStateBlend(dt);
        UpdateCrouchCamera(dt);
        UpdatePitchHeight(dt);

        combatFeedbackModule.UpdateMeleePush(
            dt,
            autoDetectMelee,
            controller,
            meleePushDuration,
            meleeRecoverDuration,
            CameraShake,
            meleeShakeIntensity);
        dropAndTraversalModule.UpdateDropCamera(
            dt,
            dropImpactDuration,
            dropRecoveryDuration,
            LogRecoveredFiniteWarning);

        bool tracksExploreZoom = !IsAiming || UsesSpringfieldSight
            || (shoulderOrbitModule.UsesPistolShoulder(controller, activeProfile) && !shoulderOrbitModule.NativePoseActive);
        combatFeedbackModule.UpdateEnemyProximity(
            dt,
            target,
            enemyLayerMask,
            enemyCheckFrameInterval,
            enemyProximityRange,
            enemyZoomOutFactor,
            enemyZoomSpeed,
            tracksExploreZoom,
            shoulderOrbitModule.KnifeFramingWeight,
            currentCollisionCompression);

        ApplyCameraParams();
        if (!ValidateFiniteCameraState("镜头参数应用后"))
        {
            return;
        }

        float moveMagnitude = GetMoveMagnitude();
        bool usesPistolShoulder = shoulderOrbitModule.UsesPistolShoulder(controller, activeProfile);
        breathingModule.UpdateIdleBreathing(
            dt,
            moveMagnitude,
            IsSprinting,
            IsAiming,
            usesPistolShoulder,
            shoulderOrbitModule.NativePoseActive,
            shoulderOrbitModule.PistolFramingWeight,
            CameraShoulderOrbitModule.ShoulderTransitionDamping,
            idleBreathSpeed);
        breathingModule.UpdateAimBreathing(
            dt,
            moveMagnitude,
            IsSprinting,
            IsAiming,
            usesPistolShoulder,
            shoulderOrbitModule.NativePoseActive,
            shoulderOrbitModule.PistolFramingWeight,
            controller,
            activeProfile,
            aimBreathBlendSpeed,
            aimBreathSpeed);

        if (controller != null && !inputSuppressed && !openingGate)
        {
            controller.ApplyKnifeCameraHeading(yaw, shoulderOrbitModule.ShoulderLookPitch);
        }

        UpdateFollowPivot(dt);
        if (!ValidateFiniteCameraState("跟随点更新后"))
        {
            return;
        }

        recoilAndShakeModule.UpdateRecoil(
            dt,
            weaponRecoilReturnTime,
            IsAiming,
            controller,
            activeProfile,
            cam);
        UpdatePanTilt();
        recoilAndShakeModule.ApplyShake(dt, vcam);
        ApplyFOV(dt);
        ValidateFiniteCameraState("帧结束");
    }

    // ========================================================================
    // 内部基础管线实现
    // ========================================================================
    private CameraRecoilAndShakeModule.Settings BuildRecoilSettings()
    {
        return new CameraRecoilAndShakeModule.Settings
        {
            defaultShakeDuration = defaultShakeDuration,
            weaponRecoilPitchScale = weaponRecoilPitchScale,
            weaponRecoilYawScale = weaponRecoilYawScale,
            weaponRecoilMinimumPitch = weaponRecoilMinimumPitch,
            weaponRecoilMaximumPitch = weaponRecoilMaximumPitch,
            weaponRecoilReturnTime = weaponRecoilReturnTime,
            weaponRecoilShakeScale = weaponRecoilShakeScale,
            weaponRecoilMaximumShake = weaponRecoilMaximumShake,
            weaponRecoilShakeDuration = weaponRecoilShakeDuration,
            heavyRecoilThreshold = heavyRecoilThreshold,
            heavyRecoilMaximumPitch = heavyRecoilMaximumPitch,
            heavyRecoilReturnTime = heavyRecoilReturnTime,
            heavyRecoilFOVScale = heavyRecoilFOVScale,
            heavyRecoilMaximumFOV = heavyRecoilMaximumFOV,
            heavyRecoilDistanceScale = heavyRecoilDistanceScale,
            heavyRecoilMaximumDistance = heavyRecoilMaximumDistance,
            heavyRecoilShoulderScale = heavyRecoilShoulderScale,
            heavyRecoilMaximumShoulder = heavyRecoilMaximumShoulder,
            pistolRecoilRetention = pistolRecoilRetention,
            pistolRecoilHoldTime = pistolRecoilHoldTime
        };
    }

    private void SetVillageViewAngles(Quaternion facing)
    {
        Vector3 angles = facing.eulerAngles;
        yaw = Mathf.DeltaAngle(0f, angles.y);
        pitch = Mathf.Clamp(Mathf.DeltaAngle(0f, angles.x), pitchRange.x, pitchRange.y);
    }

    private void AlignShoulderRig(Vector3 pivotPosition)
    {
        shoulderOrbitModule.SnapShoulderPitch(pitch);
        float orbitHeight = shoulderOrbitModule.ReadPitchOrbitHeight(controller, crouchCameraWeight);
        followPivot.SetPositionAndRotation(
            pivotPosition + Vector3.up * orbitHeight,
            Quaternion.Euler(shoulderOrbitModule.ShoulderOrbitPitch, yaw, 0f));
        ApplyCameraParams();
        UpdatePanTilt();
        LensSettings lens = vcam.Lens;
        lens.FieldOfView = curFOV;
        lens.Dutch = 0f;
        vcam.Lens = lens;
    }

    private void RefreshShoulderAfterExternalCamera()
    {
        if (cam == null || target == null || followPivot == null || vcam == null || panTilt == null)
        {
            return;
        }

        // 在 Cinemachine 计算交接之前完整对齐越肩支点并清空残余晃动/避障历史，避免交接瞬间抽动。
        basePivotPos = target.position + shoulderOrbitModule.NativeAnchorDelta;
        pivotVel = Vector3.zero;
        unlockBoost = 0f;
        breathingModule.ResetIdleForHandoff();
        adsCameraModule.Reset(normalFOV);
        combatFeedbackModule.ResetForHandoff();
        lastTargetYaw = GetCharacterYaw();
        turnLagTimer = 0f;
        shoulderOrbitModule.ResetPitchAndClearance(true);
        shoulderOrbitModule.SnapShoulderPitch(pitch);
        ApplyCameraParams();

        float orbitHeight = shoulderOrbitModule.ReadPitchOrbitHeight(controller, crouchCameraWeight);
        followPivot.SetPositionAndRotation(
            basePivotPos + Vector3.up * orbitHeight,
            Quaternion.Euler(shoulderOrbitModule.ShoulderOrbitPitch, yaw, 0f));
        UpdatePanTilt();
        vcam.PreviousStateIsValid = false;
        vcam.InternalUpdateCameraState(Vector3.up, -1f);
    }

    private void BuildStates()
    {
        Vector3 defaultDamping = new Vector3(0.1f, 0.1f, 0.1f);
        states = new CameraPoseStateParams[3];

        CameraPoseStateParams exploreState = new CameraPoseStateParams();
        exploreState.fov = normalFOV;
        exploreState.cameraDistance = -normalOffset.z;
        exploreState.verticalArm = normalOffset.y;
        exploreState.shoulderX = normalOffset.x;
        if (activeProfile != null)
        {
            exploreState.damping = activeProfile.explorePose.damping;
        }
        else
        {
            exploreState.damping = defaultDamping;
        }

        states[0] = exploreState;

        CameraPoseStateParams aimState = new CameraPoseStateParams();
        aimState.fov = aimFOV;
        aimState.cameraDistance = -aimOffset.z;
        aimState.verticalArm = aimOffset.y;
        aimState.shoulderX = aimOffset.x;
        if (activeProfile != null)
        {
            aimState.damping = activeProfile.aimPose.damping;
        }
        else
        {
            aimState.damping = defaultDamping;
        }

        states[1] = aimState;

        CameraPoseStateParams sprintState = new CameraPoseStateParams();
        sprintState.fov = sprintFOV;
        sprintState.cameraDistance = -sprintOffset.z;
        sprintState.verticalArm = sprintOffset.y;
        sprintState.shoulderX = sprintOffset.x;
        if (activeProfile != null)
        {
            sprintState.damping = activeProfile.sprintPose.damping;
        }
        else
        {
            sprintState.damping = defaultDamping;
        }

        states[2] = sprintState;
    }

    private float ResolveInitialYaw()
    {
        if (alignBehindPlayerOnStart)
        {
            return GetCharacterYaw();
        }

        if (target != null)
        {
            return target.eulerAngles.y;
        }

        return transform.eulerAngles.y;
    }

    private float GetCharacterYaw()
    {
        if (controller != null)
        {
            return controller.transform.eulerAngles.y;
        }

        if (target != null)
        {
            return target.eulerAngles.y;
        }

        return transform.eulerAngles.y;
    }

    private void SnapToInitialCameraPose()
    {
        if (followPivot == null || tpf == null || panTilt == null || vcam == null)
        {
            return;
        }

        basePivotPos = target.position;
        pivotVel = Vector3.zero;
        unlockBoost = 0f;
        breathingModule.Reset();
        adsCameraModule.Reset(normalFOV);
        recoilAndShakeModule.Reset(weaponRecoilReturnTime);
        pitchHeightOffset = 0f;
        pitchHeightVelocity = 0f;
        dropAndTraversalModule.ResetTraversalState();
        currentCollisionCompression = 0f;
        hasOverrideCollisionFocus = false;
        overrideCollisionFocusRoot = Vector3.zero;
        shoulderOrbitModule.ResetPitchAndClearance(false);

        AlignShoulderRig(basePivotPos);
        if (cam == null)
        {
            return;
        }

        Vector3 cameraOffset = Quaternion.Euler(0f, yaw, 0f) * new Vector3(curShoulderX, curVerticalArm, -curDistance);
        Quaternion cameraRotation = Quaternion.Euler(pitch, yaw, 0f);
        cam.transform.SetPositionAndRotation(basePivotPos + cameraOffset, cameraRotation);
        cam.fieldOfView = curFOV;
    }

    private void ApplyCollisionSettings()
    {
        if (tpf == null || deoccluder == null)
        {
            return;
        }

        LayerMask effectiveMask = collisionMask;
        int playerLayer = LayerMask.NameToLayer("player");
        if (playerLayer >= 0)
        {
            effectiveMask &= ~(1 << playerLayer);
        }

        var followObstacleSettings = tpf.AvoidObstacles;
        followObstacleSettings.Enabled = false;
        followObstacleSettings.CollisionFilter = effectiveMask;
        followObstacleSettings.CameraRadius = Mathf.Max(0.01f, collisionRadius);
        tpf.AvoidObstacles = followObstacleSettings;

        var deoccluderSettings = deoccluder.AvoidObstacles;
        deoccluderSettings.Enabled = false;
        deoccluder.AvoidObstacles = deoccluderSettings;

        if (stableCollision == null)
        {
            stableCollision = vcam.GetComponent<RE4StableCameraCollision>();
        }

        if (stableCollision == null)
        {
            stableCollision = vcam.gameObject.AddComponent<RE4StableCameraCollision>();
        }

        float configuredRadius = Mathf.Max(0.14f, collisionRadius);
        float configuredSkin = Mathf.Max(0.03f, collisionSkin);
        stableCollision.Configure(
            this,
            followPivot,
            tpf,
            effectiveMask,
            configuredRadius,
            configuredSkin,
            collisionFocusHeightRatio,
            collisionReleaseDelay,
            collisionDamping,
            Mathf.Max(cameraDistanceFloor, minimumExternalCameraDistance));
    }

    private void ApplyLensSafetySettings()
    {
        float nearClip = Mathf.Clamp(gameplayNearClipPlane, 0.001f, 0.1f);
        if (cam != null)
        {
            cam.nearClipPlane = nearClip;
        }

        if (vcam == null)
        {
            return;
        }

        LensSettings lens = vcam.Lens;
        lens.NearClipPlane = nearClip;
        vcam.Lens = lens;
    }

    private void ApplyPlayerRendererVisibilityGuard()
    {
        if (!protectPlayerSkinnedRenderers || controller == null)
        {
            return;
        }

        SkinnedMeshRenderer[] renderers = controller.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            SkinnedMeshRenderer skinnedRenderer = renderers[i];
            if (skinnedRenderer == null)
            {
                continue;
            }

            skinnedRenderer.updateWhenOffscreen = true;
            Bounds bounds = skinnedRenderer.localBounds;
            Vector3 extents = bounds.extents;
            extents.x = Mathf.Max(extents.x, minimumPlayerRendererBoundsExtents.x);
            extents.y = Mathf.Max(extents.y, minimumPlayerRendererBoundsExtents.y);
            extents.z = Mathf.Max(extents.z, minimumPlayerRendererBoundsExtents.z);
            bounds.extents = extents;
            skinnedRenderer.localBounds = bounds;
        }
    }

    private void UpdateFollowPivot(float dt)
    {
        bool isAiming = IsAiming;
        float normalDamping;
        if (isAiming && !UsesSpringfieldSight)
        {
            normalDamping = aimPositionDamping;
        }
        else
        {
            normalDamping = positionDamping;
        }

        float dropWeight = dropAndTraversalModule.DropCameraWeight;
        float horizontalDamping = Mathf.Lerp(normalDamping, dropHorizontalDamping, dropWeight);

        // 倒退瞄准跨过阶沿时，只放缓根节点高度传递到越肩镜头的速度。
        bool backwardAim = isAiming && controller != null && controller.IsGrounded && controller.MoveInput.z < -.1f;
        float baseVerticalDamping = normalDamping;
        if (backwardAim)
        {
            baseVerticalDamping = Mathf.Max(normalDamping, positionDamping);
        }

        float verticalDamping = Mathf.Lerp(baseVerticalDamping, dropVerticalDamping, dropWeight);
        if (shoulderOrbitModule.UsesPistolShoulder(controller, activeProfile) && !shoulderOrbitModule.NativePoseActive)
        {
            float followDamping = Mathf.Lerp(positionDamping, aimPositionDamping, shoulderOrbitModule.PistolFramingWeight);
            horizontalDamping = Mathf.Lerp(followDamping, dropHorizontalDamping, dropWeight);
            if (backwardAim)
            {
                followDamping = Mathf.Max(followDamping, positionDamping);
            }

            verticalDamping = Mathf.Lerp(followDamping, dropVerticalDamping, dropWeight);
        }

        if (unlockBoost > 0f)
        {
            unlockBoost -= dt * unlockRecoverSpeed;
            horizontalDamping = Mathf.Min(horizontalDamping, 0.02f);
            verticalDamping = Mathf.Min(verticalDamping, 0.02f);
        }

        Vector3 anchorPosition = target.position + shoulderOrbitModule.NativeAnchorDelta;
        if (gateFollowActive)
        {
            anchorPosition = controller.transform.position + gateFollowOffset;
        }

        Vector3 horizontalTarget = new Vector3(anchorPosition.x, basePivotPos.y, anchorPosition.z);
        Vector3 horizontalVelocity = new Vector3(pivotVel.x, 0f, pivotVel.z);
        basePivotPos = Vector3.SmoothDamp(basePivotPos, horizontalTarget, ref horizontalVelocity, horizontalDamping, Mathf.Infinity, dt);
        pivotVel.x = horizontalVelocity.x;
        pivotVel.z = horizontalVelocity.z;

        float verticalVelocity = pivotVel.y;
        basePivotPos.y = Mathf.SmoothDamp(basePivotPos.y, anchorPosition.y, ref verticalVelocity, verticalDamping, Mathf.Infinity, dt);
        if (dropWeight > 0.001f && dt > 0.0001f)
        {
            // 高差过渡时软性收敛超出最大滞后阈值的垂直偏差，避免硬截断造成镜头顿挫。
            float maximumLag = Mathf.Lerp(0.80f, 0.34f, dropWeight);
            float verticalOffset = basePivotPos.y - anchorPosition.y;
            float absOffset = Mathf.Abs(verticalOffset);
            if (absOffset > maximumLag)
            {
                float excess = absOffset - maximumLag;
                float softPull = excess * (1f - Mathf.Exp(-dt * 18f));
                basePivotPos.y -= Mathf.Sign(verticalOffset) * softPull;
            }
        }

        pivotVel.y = verticalVelocity;

        // 近距避障压缩时按比例衰减微幅抖动，减轻贴墙与狭小空间下的眩晕感。
        float shakeAttenuation = 1f - Mathf.Clamp01(currentCollisionCompression * 0.85f);
        Vector3 finalPos = basePivotPos;
        finalPos.y -= dropImpactCompression
            * dropAndTraversalModule.DropImpactPulse
            * dropAndTraversalModule.DropImpactStrength;
        finalPos.y += Mathf.Sin(breathingModule.BreathPhase)
            * idleBobAmplitude
            * breathingModule.IdleBreathWeight
            * shakeAttenuation;

        if (breathingModule.ProceduralAimBreathWeight > 0f)
        {
            float aimBob = Mathf.Sin(breathingModule.AimBreathPhase)
                * aimBreathBobAmplitude
                * breathingModule.ProceduralAimBreathWeight
                * shakeAttenuation;
            float aimSide = Mathf.Sin(breathingModule.AimBreathPhase + Mathf.PI * 0.4f)
                * aimBreathBobAmplitude
                * 0.45f
                * breathingModule.ProceduralAimBreathWeight
                * shakeAttenuation;
            finalPos += Vector3.up * aimBob + followPivot.right * aimSide;
        }

        if (IsSprinting && !isAiming)
        {
            float sx = (Mathf.PerlinNoise(Time.time * sprintShakeFrequency, 0f) - 0.5f)
                * sprintShakeIntensity
                * shakeAttenuation;
            float sy = (Mathf.PerlinNoise(0f, Time.time * sprintShakeFrequency) - 0.5f)
                * sprintShakeIntensity
                * shakeAttenuation;
            finalPos += followPivot.right * sx + Vector3.up * sy;
        }

        followPivot.position = finalPos + Vector3.up * shoulderOrbitModule.ReadPitchOrbitHeight(controller, crouchCameraWeight);

        float breathYaw = 0f;
        if (!currentFrameIsRecentering)
        {
            breathYaw = Mathf.Sin(breathingModule.BreathPhase)
                * idleBreathAmplitude
                * breathingModule.IdleBreathWeight
                * shakeAttenuation;
        }

        breathYaw += Mathf.Sin(breathingModule.AimBreathPhase + Mathf.PI * 0.25f)
            * aimBreathYawAmplitude
            * breathingModule.ProceduralAimBreathWeight
            * shakeAttenuation;

        if (shoulderOrbitModule.TracksHeldKnifeInput(isLocked, inputSuppressed, controller))
        {
            followPivot.rotation = Quaternion.Euler(shoulderOrbitModule.ShoulderOrbitPitch, yaw, 0f);
            return;
        }

        Quaternion yawRotation = Quaternion.Euler(shoulderOrbitModule.ShoulderOrbitPitch, yaw + breathYaw, 0f);
        // 回正自身已有定时平滑，避免再次阻尼使实际画面迟于移动参考交接。
        if (currentFrameIsRecentering)
        {
            followPivot.rotation = yawRotation;
        }
        else
        {
            float currentYaw = followPivot.eulerAngles.y;
            float nextYaw = Mathf.LerpAngle(currentYaw, yaw + breathYaw, dt * rotationSmoothing);
            followPivot.rotation = Quaternion.Euler(shoulderOrbitModule.ShoulderOrbitPitch, nextYaw, 0f);
        }
    }

    private void DriveInput(float dt)
    {
        Vector2 look = GetLookInput();
        if (!IsFinite(look.x) || !IsFinite(look.y))
        {
            look = Vector2.zero;
        }

        // 接管帧的画面已经包含本帧观察结果，不再重复消费同一份鼠标位移。
        if (aimTakeOverFrame == Time.frameCount)
        {
            look = Vector2.zero;
        }

        if (controller != null && controller.CurrentFreeLookPhase == FreeLookPhase.Recentering)
        {
            if (look.sqrMagnitude > 0.0001f)
            {
                controller.InterruptFreeViewRecentering();
            }
            else
            {
                currentFrameIsRecentering = true;
                yaw = controller.AdvanceFreeViewRecentering(dt, freeViewRecenteringDuration);
                return;
            }
        }

        float inputScale;
        if (controller != null)
        {
            inputScale = 1f;
        }
        else
        {
            inputScale = dt;
        }

        float aimMultiplier;
        if (IsAiming)
        {
            aimMultiplier = aimSensitivity;
        }
        else
        {
            aimMultiplier = 1f;
        }

        yaw += look.x * HorizontalDegreesPerPixel * horizontalSensitivity * aimMultiplier * inputScale;
        float pitchInput;
        if (invertY)
        {
            pitchInput = look.y;
        }
        else
        {
            pitchInput = -look.y;
        }

        pitch += pitchInput * VerticalDegreesPerPixel * verticalSensitivity * aimMultiplier * inputScale;
        pitch = Mathf.Clamp(pitch, pitchRange.x, pitchRange.y);
        yaw = Mathf.Repeat(yaw + 180f, 360f) - 180f;

        bool allowAutoAlign = controller == null
            || (!controller.IsolateObserveCameraSteering
                && (controller.AnimDriver == null || !controller.AnimDriver.IsBasicRunning));
        float alignWeight = 0f;
        if (shoulderOrbitModule.UsesPistolShoulder(controller, activeProfile) && !shoulderOrbitModule.NativePoseActive)
        {
            alignWeight = 1f - shoulderOrbitModule.PistolFramingWeight;
        }
        else if (!IsAiming)
        {
            alignWeight = 1f;
        }

        if (!shoulderOrbitModule.TracksHeldKnifeInput(isLocked, inputSuppressed, controller)
            && autoAlignSpeed > 0f
            && alignWeight > .001f
            && GetMoveMagnitude() > 0.1f
            && allowAutoAlign)
        {
            float targetYaw = GetCharacterYaw();
            float targetDelta = Mathf.DeltaAngle(lastTargetYaw, targetYaw);
            if (Mathf.Abs(targetDelta) > 1f)
            {
                turnLagTimer = turnLagDelay;
            }

            lastTargetYaw = targetYaw;
            if (turnLagTimer > 0f)
            {
                turnLagTimer -= dt;
            }
            else
            {
                float yawDiff = Mathf.DeltaAngle(yaw, targetYaw);
                if (Mathf.Abs(yawDiff) > 45f)
                {
                    yaw = Mathf.LerpAngle(yaw, targetYaw, autoAlignSpeed * alignWeight * dt);
                }
            }
        }
    }

    private void UpdateStateBlend(float dt)
    {
        CameraPoseStateParams currentParams = CaptureCurrentStateParams();
        if (shoulderOrbitModule.TryUpdateNativeShoulderCamera(
            dt,
            activeProfile,
            previewUnverifiedNativeShoulder,
            controller,
            target,
            cam,
            IsAiming && !UsesSpringfieldSight,
            IsSprinting,
            paramBlendSpeed,
            in currentParams,
            out CameraPoseStateParams nativeBlended))
        {
            ApplyStateParams(nativeBlended);
            return;
        }

        int targetIndex = ResolveCameraStateIndex();
        if (shoulderOrbitModule.UsesPistolShoulder(controller, activeProfile) && targetIndex == 1)
        {
            // 手枪的基础机位继续跟随探索，瞄准的机位和镜头由同一权重驱动。
            targetIndex = 0;
        }

        float weight = 1f - Mathf.Exp(-dt * paramBlendSpeed);
        ApplyStateParams(LerpStateParams(currentParams, states[targetIndex], weight));
    }

    private int ResolveCameraStateIndex()
    {
        bool isAiming = IsAiming;
        bool isSprinting = IsSprinting && !isAiming;
        if (isAiming && !UsesSpringfieldSight)
        {
            return 1;
        }

        if (isSprinting)
        {
            return 2;
        }

        return 0;
    }

    private void UpdateCameraSprintState()
    {
        if (controller == null)
        {
            cameraSprintActive = Input.GetKey(KeyCode.LeftShift) && GetMoveMagnitude() > 0.1f;
            return;
        }

        bool canSprint = controller.IsEffectiveSprinting && !IsAiming;
        float threshold;
        if (cameraSprintActive)
        {
            threshold = Mathf.Min(sprintCameraEnterSpeed, sprintCameraExitSpeed);
        }
        else
        {
            threshold = Mathf.Max(sprintCameraEnterSpeed, sprintCameraExitSpeed);
        }

        cameraSprintActive = canSprint && controller.CurrentPlanarSpeed >= threshold;
    }

    private CameraPoseStateParams CaptureCurrentStateParams()
    {
        return new CameraPoseStateParams
        {
            fov = curFOV,
            cameraDistance = curDistance,
            verticalArm = curVerticalArm,
            shoulderX = curShoulderX,
            damping = curDamping
        };
    }

    private static CameraPoseStateParams LerpStateParams(CameraPoseStateParams from, CameraPoseStateParams to, float t)
    {
        return new CameraPoseStateParams
        {
            fov = Mathf.Lerp(from.fov, to.fov, t),
            cameraDistance = Mathf.Lerp(from.cameraDistance, to.cameraDistance, t),
            verticalArm = Mathf.Lerp(from.verticalArm, to.verticalArm, t),
            shoulderX = Mathf.Lerp(from.shoulderX, to.shoulderX, t),
            damping = Vector3.Lerp(from.damping, to.damping, t)
        };
    }

    private void ApplyStateParams(CameraPoseStateParams parameters)
    {
        curDistance = parameters.cameraDistance;
        curVerticalArm = parameters.verticalArm;
        curShoulderX = parameters.shoulderX;
        curFOV = parameters.fov;
        curDamping = parameters.damping;
    }

    private void ApplyCameraParams()
    {
        float finalDist = Mathf.Max(curDistance, shoulderOrbitModule.ReadMinimumShoulderDistance(curFOV));
        float verticalArm = curVerticalArm;
        float shoulderX = curShoulderX;
        float enemyZoom = combatFeedbackModule.CurrentEnemyZoom;
        Vector3 damping = curDamping;

        bool usesPistolShoulder = shoulderOrbitModule.UsesPistolShoulder(controller, activeProfile);
        if (usesPistolShoulder && !shoulderOrbitModule.NativePoseActive)
        {
            CameraPoseStateParams aim = states[1];
            damping = Vector3.Lerp(damping, aim.damping, shoulderOrbitModule.PistolFramingWeight);
            enemyZoom = Mathf.Lerp(enemyZoom, 1f, shoulderOrbitModule.PistolFramingWeight);
        }

        float meleeAttenuation = 1f - Mathf.Clamp01(currentCollisionCompression * 0.85f);
        finalDist -= meleePushDistance * combatFeedbackModule.MeleePushRatio * meleeAttenuation;
        finalDist *= enemyZoom;
        finalDist += recoilAndShakeModule.DistanceOffset;
        finalDist += dropCameraPullback * dropAndTraversalModule.DropCameraWeight;
        finalDist += crouchDistanceOffset * crouchCameraWeight;
        finalDist += shoulderOrbitModule.ReadShoulderOrbitPullback();

        float lookingUp = Mathf.SmoothStep(0f, 1f, -shoulderOrbitModule.ShoulderLookPitch / 65f);
        finalDist -= .18f * lookingUp;
        finalDist -= .16f * Mathf.SmoothStep(0f, 1f, aimPushWeight);
        finalDist = Mathf.Max(cameraDistanceFloor, finalDist);
        tpf.CameraDistance = finalDist;

        float crouchVerticalOffset;
        if (usesPistolShoulder && !shoulderOrbitModule.NativePoseActive)
        {
            crouchVerticalOffset = Mathf.Lerp(crouchExploreVerticalOffset, crouchAimVerticalOffset, shoulderOrbitModule.PistolFramingWeight);
        }
        else if (IsAiming && !UsesSpringfieldSight)
        {
            crouchVerticalOffset = crouchAimVerticalOffset;
        }
        else
        {
            crouchVerticalOffset = crouchExploreVerticalOffset;
        }

        float orbitHeight = shoulderOrbitModule.ReadPitchOrbitHeight(controller, crouchCameraWeight);
        float baseVerticalArm = verticalArm
            + crouchVerticalOffset * crouchCameraWeight * (1f - shoulderOrbitModule.NativePoseWeight)
            - orbitHeight;
        float shoulderOffset = shoulderX + recoilAndShakeModule.ShoulderOffset;
        shoulderOffset += .04f * lookingUp;

        float safePitchHeightOffset = ResolveSafePitchHeightOffset(baseVerticalArm, finalDist, shoulderOffset, pitchHeightOffset);
        tpf.VerticalArmLength = baseVerticalArm + safePitchHeightOffset;
        tpf.ShoulderOffset = new Vector3(shoulderOffset, 0f, 0f);
        tpf.Damping = damping;
    }

    private void UpdateCrouchCamera(float dt)
    {
        float targetWeight = 0f;
        if (controller != null && controller.IsCrouching)
        {
            targetWeight = 1f;
        }

        crouchCameraWeight = Mathf.MoveTowards(crouchCameraWeight, targetWeight, Mathf.Max(0.01f, crouchCameraBlendSpeed) * dt);
    }

    private void UpdatePitchHeight(float dt)
    {
        float aimWeight = 0f;
        if (shoulderOrbitModule.UsesPistolShoulder(controller, activeProfile) && !shoulderOrbitModule.NativePoseActive)
        {
            aimWeight = shoulderOrbitModule.PistolFramingWeight;
        }
        else if (IsAiming && !UsesSpringfieldSight)
        {
            aimWeight = 1f;
        }

        float targetOffset = 0f;
        if (aimWeight > 0f)
        {
            float deadZone = Mathf.Max(0f, pitchHeightDeadZone);
            if (pitch > deadZone)
            {
                float maximumDownPitch = Mathf.Max(deadZone + 0.01f, pitchRange.y);
                float weight = Mathf.InverseLerp(deadZone, maximumDownPitch, pitch);
                targetOffset = Mathf.Lerp(0f, Mathf.Max(0f, aimLookDownHeightOffset), Mathf.SmoothStep(0f, 1f, weight));
            }
            else if (pitch < -deadZone)
            {
                float maximumUpPitch = Mathf.Max(deadZone + 0.01f, -pitchRange.x);
                float weight = Mathf.InverseLerp(deadZone, maximumUpPitch, -pitch);
                targetOffset = Mathf.Lerp(0f, Mathf.Min(0f, aimLookUpHeightOffset), Mathf.SmoothStep(0f, 1f, weight));
            }
        }

        if (dt <= 0f)
        {
            pitchHeightVelocity = 0f;
            return;
        }

        pitchHeightOffset = Mathf.SmoothDamp(
            pitchHeightOffset,
            targetOffset * aimWeight,
            ref pitchHeightVelocity,
            Mathf.Max(0.01f, pitchHeightSmoothTime),
            Mathf.Infinity,
            dt);
    }

    private float ResolveSafePitchHeightOffset(
        float baseVerticalArm,
        float cameraDistance,
        float shoulderOffset,
        float desiredOffset)
    {
        if (!constrainPitchHeightByCollision || Mathf.Abs(desiredOffset) <= 0.0001f || followPivot == null || collisionMask.value == 0)
        {
            return desiredOffset;
        }

        Quaternion pivotRotation = followPivot.rotation;
        Vector3 baseCameraPosition = followPivot.position + pivotRotation * new Vector3(shoulderOffset, baseVerticalArm, -cameraDistance);
        Vector3 movement = pivotRotation * Vector3.up * desiredOffset;
        float distance = movement.magnitude;
        if (distance <= 0.0001f)
        {
            return desiredOffset;
        }

        int effectiveMask = collisionMask.value;
        int playerLayer = LayerMask.NameToLayer("player");
        if (playerLayer >= 0)
        {
            effectiveMask &= ~(1 << playerLayer);
        }

        if (!Physics.SphereCast(
            baseCameraPosition,
            Mathf.Max(0.01f, collisionRadius),
            movement.normalized,
            out RaycastHit hit,
            distance,
            effectiveMask,
            QueryTriggerInteraction.Ignore))
        {
            return desiredOffset;
        }

        if (controller != null && hit.collider != null && hit.collider.transform.IsChildOf(controller.transform))
        {
            return desiredOffset;
        }

        float safeDistance = Mathf.Max(0f, hit.distance - collisionSkin);
        return Mathf.Sign(desiredOffset) * Mathf.Min(distance, safeDistance);
    }

    private float ScopeEyeRelief()
    {
        float halfFov = Mathf.Max(1f, adsCameraModule.CurrentFov) * 0.5f * Mathf.Deg2Rad;
        return 0.116f * Mathf.Tan(10f * Mathf.Deg2Rad) / Mathf.Tan(halfFov);
    }

    private void ApplyFOV(float dt)
    {
        TickCurrentWeaponAds(dt);
        // 后处理在剔除回调前就会缓存投影，变倍和近裁面必须先提交到主镜头。
        vcam.Lens.NearClipPlane = Mathf.Clamp(gameplayNearClipPlane, 0.001f, 0.1f);
        if (springfieldAdsWeapon != null && adsCameraModule.ActiveAimStyle == WeaponAimStyle.ScopeAds
            && adsCameraModule.AdsWeight > 0.0001f)
        {
            vcam.Lens.FieldOfView = adsCameraModule.CurrentFov + recoilAndShakeModule.FovOffset;
            if (HasScopeHousing && adsCameraModule.ScopeOverlayWeight >= 0.72f)
            {
                vcam.Lens.NearClipPlane = Mathf.Max(0.01f, ScopeEyeRelief() - 0.045f);
            }
            return;
        }

        if (shoulderOrbitModule.UsesPistolShoulder(controller, activeProfile) && !shoulderOrbitModule.NativePoseActive)
        {
            vcam.Lens.FieldOfView = Mathf.Lerp(curFOV, aimFOV, shoulderOrbitModule.PistolFramingWeight)
                + recoilAndShakeModule.FovOffset;
            return;
        }

        if (adsCameraModule.AdsWeight > 0.0001f)
        {
            if (springfieldAdsWeapon == null)
            {
                vcam.Lens.FieldOfView = adsCameraModule.CurrentFov + recoilAndShakeModule.FovOffset;
                return;
            }
        }

        vcam.Lens.FieldOfView = Mathf.Lerp(
            vcam.Lens.FieldOfView,
            curFOV + recoilAndShakeModule.FovOffset,
            1f - Mathf.Exp(-dt * paramBlendSpeed));
    }

    private void TickCurrentWeaponAds(float dt)
    {
        if (controller == null)
        {
            ResetWeaponAdsState();
            return;
        }

        LeonWeaponHandler weaponHandler = controller.GetComponent<LeonWeaponHandler>();
        if (weaponHandler == null)
        {
            ResetWeaponAdsState();
            return;
        }

        WeaponBase currentWeapon = weaponHandler.GetCurrentWeapon();
        if (currentWeapon == null || currentWeapon.data == null || currentWeapon.data.defaultAimStyle == WeaponAimStyle.OverShoulder)
        {
            ResetWeaponAdsState();
            return;
        }

        WeaponData data = currentWeapon.data;
        WeaponAimStyle effectiveStyle = weaponHandler.ResolveEffectiveAimStyle(data);
        bool supportsSightAds = data.weaponType == WeaponType.SpringfieldM1903 || data.weaponType == WeaponType.Rifle || data.weaponType == WeaponType.Stingray;
        if (supportsSightAds)
        {
            if (springfieldAdsWeapon != null && springfieldAdsWeapon != currentWeapon)
            {
                springfieldAdsWeapon.SetSpringfieldScopedView(false);
                springfieldBoltFraming = 0f;
            }

            springfieldAdsWeapon = currentWeapon;
            currentWeapon.SetSpringfieldScopeMounted(effectiveStyle == WeaponAimStyle.ScopeAds);
        }
        else
        {
            if (springfieldAdsWeapon != null)
            {
                ResetWeaponAdsState();
            }
        }

        bool blocked = inputSuppressed || weaponHandler.IsSwitching || controller.currentState == LeonState.Dead
            || controller.currentState == LeonState.Reloading || controller.currentState == LeonState.QTE
            || controller.currentState == LeonState.Traversing || controller.currentState == LeonState.Staggered;
        bool aim = controller.IsAiming && !blocked;
        if (springfieldAdsWeapon != null)
        {
            bool cycling = data.isBoltAction && !blocked && controller.AnimDriver != null && controller.AnimDriver.NativeW870FireCycleActive;
            float boltTarget = 0f;
            float blendSpeed = 3.4f;
            if (cycling && aim)
            {
                boltTarget = 1f;
                blendSpeed = 8f;
            }
            else if (!aim)
            {
                blendSpeed = 5.5f;
            }

            springfieldBoltFraming = Mathf.MoveTowards(springfieldBoltFraming, boltTarget, blendSpeed * dt);
            aim = aim && !cycling && currentWeapon.TryGetAdsPose(effectiveStyle, out _, out _);
            float readiness = 1f;
            if (UsesSpringfieldSight && effectiveStyle == WeaponAimStyle.IronSightAds && controller.AnimDriver != null)
            {
                // 抬手过程中先保留越肩视野，避免镜头赶在姿态修正之前进入机瞄。
                readiness = Mathf.SmoothStep(0f, 1f, controller.AnimDriver.NativeW870AimCorrectionWeight);
            }
            adsCameraModule.TickAds(aim, effectiveStyle, curFOV, data.ironSightAdsFov, data.scopeAdsFov,
                false, blendSpeed, dt, readiness);
            return;
        }

        UpdateWeaponAdsState(
            aim,
            effectiveStyle,
            data.ironSightAdsFov,
            data.scopeAdsFov,
            false,
            dt);
    }

    /// <summary>当前是否处于春田步枪开火后的拉栓回退取景阶段。</summary>
    public bool IsSpringfieldBoltCycling
    {
        get
        {
            return springfieldBoltFraming > 0.01f;
        }
    }

    // 在蒙皮更新前完成上身和左臂求解。剔除回调只读取最终姿态，避免手套落后一帧。
    private void AlignSpringfieldAfterCameraUpdate(CinemachineBrain brain)
    {
        if (brain == gameplayBrain && cam != null && brain.OutputCamera == cam && controller != null
            && controller.AnimRig != null && !isLocked && !inputSuppressed && !externalVillageCameraSampling
            && !brain.IsBlending && ReferenceEquals(brain.ActiveVirtualCamera, vcam))
        {
            controller.AnimRig.AlignShoulderFirearmForRender(cam.transform.rotation);
        }
        if (brain != gameplayBrain || cam == null || brain.OutputCamera != cam
            || !UsesSpringfieldSight || controller.AnimRig == null || springfieldAdsWeapon == null
            || isLocked || inputSuppressed || externalVillageCameraSampling || brain.IsBlending
            || !ReferenceEquals(brain.ActiveVirtualCamera, vcam))
        {
            return;
        }
        if (IsSpringfieldIronSight && !IsSpringfieldBoltCycling)
        {
            float weight = Mathf.SmoothStep(0f, 1f, adsCameraModule.AdsWeight);
            controller.AnimRig.AlignIronSightForRender(cam.transform.rotation, weight);
        }
        if (IsSpringfieldSightView || IsSpringfieldBoltCycling)
        {
            controller.AnimRig.RefreshSpringfieldSupportForRender();
        }
    }

    private void ApplySpringfieldSightView(Camera outputCamera)
    {
        // 足部贴地等表现会在 Cinemachine 更新后继续移动骨架，渲染前按最终枪身取景。
        if (springfieldAdsWeapon == null || outputCamera != cam || gameplayBrain == null
            || springfieldRenderFrame == Time.frameCount)
        {
            return;
        }
        springfieldRenderFrame = Time.frameCount;

        bool canApply = !isLocked && !inputSuppressed && !externalVillageCameraSampling
            && !gameplayBrain.IsBlending && ReferenceEquals(gameplayBrain.ActiveVirtualCamera, vcam);
        if (!canApply)
        {
            springfieldAdsWeapon.SetSpringfieldScopedView(false);
            return;
        }

        Transform output = cam.transform;
        Vector3 shoulder = output.position;
        float boltWeight = Mathf.SmoothStep(0f, 1f, springfieldBoltFraming);
        if (boltWeight > 0f)
        {
            // 以角色根节点和相机轴固定近肩构图，手肘与手部动画不参与机位计算。
            float height = Mathf.Lerp(1.58f, 1.26f, crouchCameraWeight);
            Vector3 pivot = controller.transform.position + Vector3.up * height;
            Vector3 boltPosition = pivot + output.right * 0.34f - output.forward * 0.56f;
            shoulder = Vector3.Lerp(shoulder, boltPosition, boltWeight);
        }
        float weight = Mathf.SmoothStep(0f, 1f, adsCameraModule.AdsWeight);
        Vector3 position = shoulder;
        Quaternion rotation = output.rotation;
        bool usingSights = false;
        Vector3 lookTarget = default;
        if (IsSpringfieldSightView && springfieldAdsWeapon.TryGetAdsPose(adsCameraModule.ActiveAimStyle, out Pose sight, out lookTarget))
        {
            usingSights = true;
            Vector3 destination = sight.position;
            if (IsSpringfieldIronSight)
            {
                destination += sight.rotation * new Vector3(0f, 0.0017f, 0.115f);
            }
            if (adsCameraModule.ActiveAimStyle == WeaponAimStyle.ScopeAds)
            {
                // 光学镜 ADS 全程采用镜头主导朝向：沿当前相机瞄准方向推近目镜，避免抬枪过程中枪管朝向把镜头猛甩向左。
                float lensEntry = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.75f, 1f, weight));
                Vector3 aimForward = output.rotation * Vector3.forward;
                destination = sight.position - aimForward * (0.28f * (1f - lensEntry));
                if (HasScopeHousing)
                {
                    // 根据视场角反推眼距，前镜圈在变倍时保持相同的画面占比。
                    float eyeRelief = ScopeEyeRelief();
                    Transform gun = springfieldAdsWeapon.transform;
                    Vector3 eye = gun.TransformPoint(0f, 0.17476f, 0.131f - eyeRelief);
                    destination = Vector3.Lerp(destination, eye, lensEntry);
                    if (adsCameraModule.ScopeOverlayWeight >= 0.72f)
                    {
                        cam.nearClipPlane = Mathf.Max(0.01f, eyeRelief - 0.045f);
                    }
                }
            }

            position = Vector3.Lerp(shoulder, destination, weight);
        }

        Vector3 travel = position - output.position;
        float distance = travel.magnitude;
        int effectiveMask = collisionMask;
        int playerLayer = LayerMask.NameToLayer("player");
        if (playerLayer >= 0)
        {
            effectiveMask &= ~(1 << playerLayer);
        }
        if (distance > 0.001f && Physics.SphereCast(output.position, 0.025f, travel / distance,
            out RaycastHit obstruction, distance, effectiveMask, QueryTriggerInteraction.Ignore)
            && !obstruction.collider.transform.IsChildOf(controller.transform))
        {
            position = output.position + travel.normalized * Mathf.Max(0f, obstruction.distance - 0.025f);
        }

        // 春田机瞄由上身对齐镜头，避免把呼吸动画的枪身偏转再次反馈给镜头。
        if (usingSights && !IsSpringfieldIronSight)
        {
            if (adsCameraModule.ActiveAimStyle == WeaponAimStyle.ScopeAds)
            {
                rotation = output.rotation;
            }
            else
            {
                Vector3 direction = lookTarget - position;
                if (direction.sqrMagnitude > 0.0001f && Vector3.Angle(output.forward, direction) < 18f)
                {
                    rotation = Quaternion.Slerp(rotation, Quaternion.LookRotation(direction, Vector3.up), weight);
                }
            }
        }

        springfieldAdsWeapon.SetSpringfieldScopedView(usingSights && adsCameraModule.ScopeOverlayWeight >= 0.72f);
        output.SetPositionAndRotation(position, rotation);
        if (usingSights)
        {
            float boltFovOffset = (aimFOV - curFOV) * boltWeight * (1f - adsCameraModule.AdsWeight);
            cam.fieldOfView = Mathf.Clamp(adsCameraModule.CurrentFov + boltFovOffset + recoilAndShakeModule.FovOffset, 5f, 150f);
        }
        else if (boltWeight > 0f)
        {
            cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, aimFOV + recoilAndShakeModule.FovOffset, boltWeight);
        }
    }

    private void ApplyLockedCamera(float dt)
    {
        float k = dt * 5f;
        cam.transform.position = Vector3.Lerp(cam.transform.position, lockedPosition, k);
        cam.transform.rotation = Quaternion.Slerp(cam.transform.rotation, lockedRotation, k);
        cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, lockedFOV, k);
    }

    private void UpdatePanTilt()
    {
        Vector2 nativeAimBreathAngles = breathingModule.NativeAimBreathAngles;
        float aimBreathPitch = Mathf.Sin(breathingModule.AimBreathPhase)
            * aimBreathPitchAmplitude
            * breathingModule.ProceduralAimBreathWeight
            - nativeAimBreathAngles.y;
        float dropPitch = dropLookDownAngle * dropAndTraversalModule.DropCameraWeight
            + dropImpactPitch * dropAndTraversalModule.DropImpactPulse * dropAndTraversalModule.DropImpactStrength;
        float finalPitch = Mathf.Clamp(
            shoulderOrbitModule.ShoulderLookPitch + aimBreathPitch + dropPitch,
            pitchRange.x,
            pitchRange.y);

        panTilt.PanAxis.Value = recoilAndShakeModule.YawOffset + nativeAimBreathAngles.x;
        float pivotPitch = Mathf.DeltaAngle(0f, followPivot.eulerAngles.x);
        panTilt.TiltAxis.Value = Mathf.Clamp(finalPitch - pivotPitch, pitchRange.x, pitchRange.y);
    }

    private bool IsAiming
    {
        get
        {
            if (UsesSpringfieldSight || shoulderOrbitModule.UsesPistolShoulder(controller, activeProfile))
            {
                return controller.IsAiming;
            }

            if (activeProfile == null || activeProfile.allowAim)
            {
                if (anim != null)
                {
                    return anim.GetFloat(AimParameterHash) > 0.5f;
                }

                return Input.GetMouseButton(1);
            }

            return false;
        }
    }

    private bool IsSprinting
    {
        get { return cameraSprintActive; }
    }

    private Vector2 GetLookInput()
    {
        if (controller != null)
        {
            return controller.LookInput;
        }

        return new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y"));
    }

    private float GetMoveMagnitude()
    {
        if (controller != null)
        {
            return controller.MoveInput.magnitude;
        }

        float h = Input.GetAxis("Horizontal");
        float v = Input.GetAxis("Vertical");
        return new Vector2(h, v).magnitude;
    }

    // ========================================================================
    // 有限值守卫与调试辅助
    // ========================================================================
    private bool ValidateFiniteCameraState(string stage)
    {
        if (IsFiniteCameraState())
        {
            return true;
        }

        string invalidField = GetFirstInvalidCameraStateName();
        RecoverFiniteCameraState();
        if (!IsFiniteCameraState())
        {
            if (lastFiniteFailureFrame != Time.frameCount)
            {
                lastFiniteFailureFrame = Time.frameCount;
                Debug.LogError(
                    "[RE4RThirdPersonCamera] 在“" + stage + "”检测到非数值且恢复失败，异常字段：" + GetFirstInvalidCameraStateName() + "。",
                    this);
            }

            return false;
        }

        LogRecoveredFiniteWarning(stage, invalidField);
        return false;
    }

    private void RecoverFiniteCameraState()
    {
        ClearDropCameraImmediate();

        Vector3 safeTargetPosition;
        if (target != null && IsFinite(target.position))
        {
            safeTargetPosition = target.position;
        }
        else if (controller != null && IsFinite(controller.transform.position))
        {
            safeTargetPosition = controller.transform.position;
        }
        else
        {
            safeTargetPosition = Vector3.zero;
        }

        float safeYaw;
        if (controller != null && IsFinite(controller.transform.eulerAngles.y))
        {
            safeYaw = controller.transform.eulerAngles.y;
        }
        else
        {
            safeYaw = 0f;
        }

        float safePitch;
        if (IsFinite(startPitch))
        {
            safePitch = Mathf.Clamp(startPitch, pitchRange.x, pitchRange.y);
        }
        else
        {
            safePitch = 0f;
        }

        yaw = safeYaw;
        pitch = safePitch;
        basePivotPos = safeTargetPosition;
        pivotVel = Vector3.zero;
        if (controller != null && controller.IsCrouching)
        {
            crouchCameraWeight = 1f;
        }
        else
        {
            crouchCameraWeight = 0f;
        }

        pitchHeightOffset = 0f;
        pitchHeightVelocity = 0f;
        combatFeedbackModule.ResetForRecovery();
        breathingModule.Reset();
        recoilAndShakeModule.ResetRecoilForRecovery();

        curDistance = SanitizePositive(-normalOffset.z, 1.8f);
        curVerticalArm = Sanitize(normalOffset.y, 1.6f);
        curShoulderX = Sanitize(normalOffset.x, 0.5f);
        curFOV = Mathf.Clamp(Sanitize(normalFOV, 48f), 1f, 179f);
        curDamping = SanitizeVector(curDamping, new Vector3(0.1f, 0.1f, 0.1f));

        if (followPivot != null)
        {
            followPivot.SetPositionAndRotation(safeTargetPosition, Quaternion.Euler(0f, safeYaw, 0f));
        }

        if (tpf != null)
        {
            tpf.CameraDistance = Mathf.Max(cameraDistanceFloor, curDistance);
            tpf.VerticalArmLength = curVerticalArm;
            tpf.ShoulderOffset = new Vector3(curShoulderX, 0f, 0f);
            tpf.Damping = curDamping;
        }

        if (panTilt != null)
        {
            panTilt.PanAxis.Value = 0f;
            panTilt.TiltAxis.Value = safePitch;
        }

        Quaternion safeRotation = Quaternion.Euler(safePitch, safeYaw, 0f);
        Vector3 safeOffset = Quaternion.Euler(0f, safeYaw, 0f) * new Vector3(curShoulderX, curVerticalArm, -curDistance);
        if (cam != null)
        {
            cam.ResetWorldToCameraMatrix();
            cam.ResetProjectionMatrix();
            cam.ResetCullingMatrix();
            cam.transform.SetPositionAndRotation(safeTargetPosition + safeOffset, safeRotation);
            cam.fieldOfView = curFOV;
        }

        if (vcam != null)
        {
            LensSettings lens = vcam.Lens;
            lens.FieldOfView = curFOV;
            lens.NearClipPlane = Mathf.Clamp(gameplayNearClipPlane, 0.001f, 0.1f);
            vcam.Lens = lens;
        }
    }

    private void LogRecoveredFiniteWarning(string stage, string invalidField)
    {
        if (lastFiniteFailureFrame == Time.frameCount)
        {
            return;
        }

        lastFiniteFailureFrame = Time.frameCount;
        float now = Time.realtimeSinceStartup;
        if (now < nextFiniteWarningTime)
        {
            return;
        }

        nextFiniteWarningTime = now + 2f;
        Debug.LogWarning(
            "[RE4RThirdPersonCamera] 在“" + stage + "”检测到非数值（" + invalidField + "），已完成局部恢复并继续运行。",
            this);
    }

    private string GetFirstInvalidCameraStateName()
    {
        if (!IsFinite(yaw))
        {
            return "水平旋转";
        }

        if (!IsFinite(pitch))
        {
            return "垂直旋转";
        }

        if (!IsFinite(basePivotPos))
        {
            return "跟随点基础位置";
        }

        if (!IsFinite(pivotVel))
        {
            return "跟随点平滑速度";
        }

        string dropInvalid = dropAndTraversalModule.GetFirstInvalidFieldName();
        if (dropInvalid != null)
        {
            return dropInvalid;
        }

        if (target == null)
        {
            return "跟随目标引用";
        }

        if (!IsFinite(target.position))
        {
            return "跟随目标位置";
        }

        if (!IsFinite(target.rotation))
        {
            return "跟随目标旋转";
        }

        if (followPivot == null)
        {
            return "跟随点引用";
        }

        if (!IsFinite(followPivot.position))
        {
            return "跟随点位置";
        }

        if (!IsFinite(followPivot.rotation))
        {
            return "跟随点旋转";
        }

        if (cam == null)
        {
            return "主摄像机引用";
        }

        if (!IsFinite(cam.transform.position))
        {
            return "主摄像机位置";
        }

        if (!IsFinite(cam.transform.rotation))
        {
            return "主摄像机旋转";
        }

        if (!IsFinite(cam.projectionMatrix))
        {
            return "投影矩阵";
        }

        if (!IsFinite(cam.worldToCameraMatrix))
        {
            return "观察矩阵";
        }

        if (tpf == null)
        {
            return "第三人称跟随组件";
        }

        return "其他镜头运行字段";
    }

    private bool IsFiniteCameraState()
    {
        return IsFinite(yaw)
            && IsFinite(pitch)
            && IsFinite(curDistance)
            && IsFinite(curVerticalArm)
            && IsFinite(curShoulderX)
            && IsFinite(curFOV)
            && IsFinite(curDamping)
            && IsFinite(basePivotPos)
            && IsFinite(pivotVel)
            && IsFinite(crouchCameraWeight)
            && IsFinite(pitchHeightOffset)
            && IsFinite(pitchHeightVelocity)
            && combatFeedbackModule.IsFiniteState()
            && dropAndTraversalModule.IsFiniteState()
            && recoilAndShakeModule.IsFiniteState()
            && target != null
            && IsFinite(target.position)
            && IsFinite(target.rotation)
            && followPivot != null
            && IsFinite(followPivot.position)
            && IsFinite(followPivot.rotation)
            && cam != null
            && IsFinite(cam.transform.position)
            && IsFinite(cam.transform.rotation)
            && IsFinite(cam.fieldOfView)
            && IsFinite(cam.nearClipPlane)
            && IsFinite(cam.farClipPlane)
            && IsFinite(cam.projectionMatrix)
            && IsFinite(cam.worldToCameraMatrix)
            && tpf != null
            && IsFinite(tpf.CameraDistance)
            && IsFinite(tpf.VerticalArmLength)
            && IsFinite(tpf.ShoulderOffset)
            && IsFinite(tpf.Damping);
    }

    private static float Sanitize(float value, float fallback)
    {
        if (IsFinite(value))
        {
            return value;
        }

        return fallback;
    }

    private static float SanitizePositive(float value, float fallback)
    {
        if (IsFinite(value) && value > 0f)
        {
            return value;
        }

        return fallback;
    }

    private static Vector3 SanitizeVector(Vector3 value, Vector3 fallback)
    {
        if (IsFinite(value))
        {
            return value;
        }

        return fallback;
    }

    private static bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    private static bool IsFinite(Vector3 value)
    {
        return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
    }

    private static bool IsFinite(Quaternion value)
    {
        return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w);
    }

    private static bool IsFinite(Matrix4x4 value)
    {
        for (int row = 0; row < 4; row++)
        {
            for (int column = 0; column < 4; column++)
            {
                if (!IsFinite(value[row, column]))
                {
                    return false;
                }
            }
        }

        return true;
    }

    void OnDrawGizmosSelected()
    {
        if (target == null)
        {
            return;
        }

        float drawYaw;
        if (Application.isPlaying)
        {
            drawYaw = yaw;
        }
        else
        {
            drawYaw = transform.eulerAngles.y;
        }

        Quaternion yawRot = Quaternion.Euler(0f, drawYaw, 0f);
        Vector3 offset;
        if (Application.isPlaying)
        {
            offset = new Vector3(curShoulderX, curVerticalArm, -curDistance);
        }
        else
        {
            offset = normalOffset;
        }

        Vector3 armPos = target.position + Vector3.up * offset.y;
        Vector3 camPos = armPos + yawRot * new Vector3(offset.x, 0f, offset.z);
        Gizmos.color = Color.cyan;
        Gizmos.DrawLine(armPos, camPos);
        Gizmos.DrawWireSphere(camPos, collisionRadius);
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(armPos, 0.1f);

        if (enemyLayerMask != 0)
        {
            Gizmos.color = Color.red;
            Gizmos.DrawWireSphere(target.position + Vector3.up, enemyProximityRange);
        }

        if (debugDrawCollisionSolver && Application.isPlaying && stableCollision != null)
        {
            CameraCollisionSolver.DebugSnapshot snapshot = stableCollision.LastSnapshot;
            if (snapshot.valid)
            {
                Gizmos.color = Color.green;
                Gizmos.DrawWireSphere(snapshot.focusPosition, 0.08f);
                Gizmos.color = Color.magenta;
                Gizmos.DrawLine(snapshot.focusPosition, snapshot.ceilingAdjustedPosition);
                Gizmos.DrawLine(snapshot.ceilingAdjustedPosition, snapshot.shoulderAdjustedPosition);
                if (snapshot.blocked)
                {
                    Gizmos.color = new Color(1f, 0.45f, 0f, 1f);
                }
                else
                {
                    Gizmos.color = Color.white;
                }

                Gizmos.DrawLine(snapshot.focusPosition, snapshot.finalPosition);
                Gizmos.DrawWireSphere(snapshot.finalPosition, collisionRadius);
            }
        }
    }
}
