using UnityEngine;
using System.Collections.Generic;
using Pathfinding;

/// <summary>
/// 门交互控制器 — 实现 IInteractable 接口
/// 挂载到 DoorRoot，通过 Animator 状态机驱动门叶围绕世界竖直轴旋转
/// 动画片段驱动 doorOpenProgress（0=关闭，1=完全打开），脚本读取该值并应用到 DoorHingePivot 旋转
/// </summary>
[RequireComponent(typeof(Animator))]
[RequireComponent(typeof(Collider))]
public partial class DoorController : MonoBehaviour, IInteractable
{
    private static readonly List<DoorController> sceneDoors = new();
    /// <summary>门叶铰链轴节点，旋转此节点来开关门。</summary>
    [Header("引用")]
    [Tooltip("门叶铰链轴节点，旋转此节点来开关门")]
    [SerializeField]
    private Transform hingePivot;
    /// <summary>门叶物理碰撞体（随门旋转，关闭时阻挡通行）。</summary>
    [Tooltip("门叶物理碰撞体（随门旋转，关闭时阻挡通行）")]
    [SerializeField]
    private Collider physicalCollider;
    /// <summary>交互触发碰撞体（供 InteractionSystem 计算距离）。</summary>
    [Tooltip("交互触发碰撞体（供 InteractionSystem 计算距离）")]
    [SerializeField]
    private Collider interactTrigger;
    [Header("动画参数")]
    [Tooltip("开门角度（度）")]
    [SerializeField]
    private float openAngle = 95f;
    [Tooltip("开门动画时长（秒）")]
    [SerializeField]
    private float openDuration = 1.0f;
    [Tooltip("关门动画时长（秒）")]
    [SerializeField]
    private float closeDuration = 0.85f;
    /// <summary>开门速度倍率（1=正常，ChapelDoor 用 0.83 实现更慢动作）。</summary>
    [Tooltip("开门速度倍率（1=正常，ChapelDoor 用 0.83 实现更慢动作）")]
    [SerializeField]
    private float openSpeedMultiplier = 1f;
    [Header("交互")]
    [Tooltip("交互有效距离（米）")]
    [SerializeField, Min(0.25f)]
    private float interactRange = 1.2f;
    [SerializeField, Tooltip("关闭时允许里昂向门叶走动并推开，开启后仍可手动关门。")]
    private bool openOnPlayerContact;
    [Header("战斗期锁门设置")]
    [Tooltip("开启后战斗阶段禁止玩家与敌人打开，仅提示并播放受阻反馈；不影响过场动画。")]
    public bool lockedInCombat;
    [Tooltip("战斗期锁门交互提示文案。")]
    [SerializeField]
    private string lockedPromptText = "门已锁";
    /// <summary>智能路线侧向留白。直线路线穿过门洞时允许偏离门洞中心的额外宽度，避免把整扇门的无限平面当作通道。</summary>
    [Header("敌人门洞路由")]
    [Tooltip("直线路线穿过门洞时允许偏离门洞中心的额外宽度，避免把整扇门的无限平面当作通道。")]
    [SerializeField, Min(0f)]
    private float aiRouteLateralPadding = 0.35f;
    /// <summary>验证门两侧导航区域时，取样点离门洞中心的距离。</summary>
    [Tooltip("验证门两侧导航区域时，取样点离门洞中心的距离。")]
    [SerializeField, Min(0.1f)]
    private float aiRouteSideProbeDistance = 0.85f;
    /// <summary>构建追击区域时，从寻路图中切除门洞节点的法线深度。</summary>
    [Tooltip("构建追击区域时，从寻路图中切除门洞节点的法线深度。")]
    [SerializeField, Min(0.25f)]
    private float topologyCutDepth = 1.1f;
    /// <summary>构建追击区域时，在门洞有效宽度外增加的切口宽度。</summary>
    [Tooltip("构建追击区域时，在门洞有效宽度外增加的切口宽度。")]
    [SerializeField, Min(0.1f)]
    private float topologyCutPadding = 0.45f;
    /// <summary>门洞两侧区域节点相对门洞中心允许的高度差。</summary>
    [Tooltip("门洞两侧区域节点相对门洞中心允许的高度差。")]
    [SerializeField, Min(0.5f)]
    private float topologyVerticalTolerance = 2.2f;
    /// <summary>是否仅用于兼容旧门逻辑。默认关闭时，门叶始终摆向室内侧。仅用于兼容旧门逻辑。默认关闭时，门叶始终摆向室内侧。</summary>
    [Header("开门方向")]
    [Tooltip("仅用于兼容旧门逻辑。默认关闭时，门叶始终摆向室内侧。")]
    [SerializeField]
    private bool useAutomaticOpenDirection;
    [Tooltip("开启后在控制台输出开门方向诊断日志")]
    [SerializeField]
    private bool enableDebugLog;
    /// <summary>打开村庄建筑木门时播放的音效事件。</summary>
    [Header("音效")]
    [Tooltip("打开村庄建筑木门时播放的音效事件")]
    [SerializeField]
    private AudioEventData openAudioEvent;
    [SerializeField, Tooltip("门实际关闭时播放的空间音效")]
    private AudioEventData closeAudioEvent;
    [Header("普通推门步态同步与动力学")]
    [Tooltip("步行接触普通木门时提前触发推门动作的距离余量（米）。")]
    [SerializeField, Min(0.05f)]
    private float walkContactTriggerMargin = 0.36f;
    [Tooltip("奔跑接触普通木门时提前触发推门动作的距离余量（米，参考原版 PushOffset）。")]
    [SerializeField, Min(0.05f)]
    private float jogContactTriggerMargin = 0.50f;
    [Tooltip("步行推门时从抬臂起势到肘部发力推开木门的延迟（秒）。")]
    [SerializeField, Min(0f)]
    private float walkImpulseDelay = 0.08f;
    [Tooltip("奔跑推门时从肘肩前顶起势到发力推开木门的延迟（秒）。")]
    [SerializeField, Min(0f)]
    private float jogImpulseDelay = 0.05f;
    [Tooltip("步行推门且人物居中偏心小于该阈值时，使用正中双臂推门作为兜底。")]
    [SerializeField, Min(0f)]
    private float centerPassLateralThreshold = 0.14f;
    [Tooltip("步行推开木门时的初始角速度（度/秒）。")]
    [SerializeField, Min(10f)]
    private float walkOpenStartAngularSpeed = 135f;
    [Tooltip("步行推开木门时的角加速度（度/秒²）。")]
    [SerializeField, Min(0f)]
    private float walkOpenAcceleration = 220f;
    [Tooltip("奔跑冲开木门时的初始角速度（度/秒）。")]
    [SerializeField, Min(10f)]
    private float jogOpenStartAngularSpeed = 260f;
    [Tooltip("奔跑冲开木门时的角加速度（度/秒²）。")]
    [SerializeField, Min(0f)]
    private float jogOpenAcceleration = 360f;
    [Tooltip("步态动力学开门最大角速度（度/秒）。")]
    [SerializeField, Min(30f)]
    private float maxOpenAngularSpeed = 320f;
    [Tooltip("接近目标角度最后收尾段的角减速度（度/秒²）。")]
    [SerializeField, Min(0f)]
    private float openDeceleration = 240f;
    /// <summary>门开合进度，0=关闭 1=完全打开。</summary>
    [Header("运行时（由 AnimationClip 驱动，请勿手动修改）")]
    [Tooltip("门开合进度，0=关闭 1=完全打开")]
    [SerializeField]
    private float doorOpenProgress = 0f;
    private DoorwayTraversalOccupancy occupancy;
    internal DoorwayTraversalOccupancy TraversalOccupancy => occupancy;

    public bool TraversalValid(GameArchitecture.TraversalToken token) => isActiveAndEnabled && occupancy != null && occupancy.TraversalValid(token);
    public bool ReleaseTraversal(GameArchitecture.TraversalToken token, GameArchitecture.ReleaseReason reason) => occupancy != null && occupancy.ReleaseTraversal(token, reason);
    private Animator animator;
    private Quaternion initialHingeWorldRotation;
    private int openDirection = 1;
    private bool isOpen;
    private bool isAnimating;
    private AudioPlayHandle openAudioHandle;
    private Vector3 passageCenter;
    private Vector3 passageNormal;
    private Vector3 passageTangent;
    private float passageHalfWidth;
    private bool passageGeometryReady;
    /// <summary>普通木门玩家接触推门时的动作分型。</summary>
    public enum NormalDoorPassStyle
    {
        /// <summary>铰链位于玩家左侧：步行左臂推门（cha0_other 0130/0131）。</summary>
        WalkLeftHinge = 0,
        /// <summary>铰链位于玩家左侧：跑动左臂推门（cha0_other 0132/0133）。</summary>
        JogLeftHinge = 1,
        /// <summary>铰链位于玩家右侧：步行右铰链推门（cha0_other 0104/0105）。</summary>
        WalkRightHinge = 2,
        /// <summary>铰链位于玩家右侧：跑动右铰链推门（cha0_other 0106/0107）。</summary>
        JogRightHinge = 3,
        /// <summary>步行居中正对门中线兜底：双臂推门（cha0_other 0108/0109）。</summary>
        WalkCenter = 4
    }

    private bool pendingDynamicOpen;
    private bool pendingDynamicOpenIsJog;
    private float pendingDynamicOpenTimer;
    private bool dynamicOpenActive;
    private float dynamicOpenAngularSpeed;
    private float dynamicOpenCurrentAngle;
    private Collider ignoredPlayerCollider;
    private float ignoredPlayerReleaseTime;
    private LeonController dynamicOpenPlayer;

    private static readonly int IsOpenHash = Animator.StringToHash("isOpen");
    private static readonly int OpenDirHash = Animator.StringToHash("openDirection");
    /// <summary>是否战斗期锁死（仅门交互与AI逻辑受限，不影响过场动画）。</summary>
    public bool IsCombatLocked
    {
        get
        {
            return lockedInCombat;
        }
    }
    /// <summary>最近一次锁门受阻反馈时间。</summary>
    private float nextLockedFeedbackTime;
    /// <summary>战斗期尝试推开锁定木门时通知外部播放角色受阻反馈动作。</summary>
    public static event System.Action<DoorController, LeonController> OnCombatLockedAttempted;
    /// <summary>战斗期尝试推开锁定木门时通知外部（含交互键/碰撞来源）触发受阻反馈动作。</summary>
    public static event System.Action<DoorController, LeonController, bool> OnCombatLockedAttemptedWithSource;
    /// <summary>玩家正常推开未锁木门时通知角色上身播放对应肘开动作。</summary>
    public static event System.Action<DoorController, LeonController, NormalDoorPassStyle> OnNormalDoorPassTriggered;
    public float InteractRange => interactRange;
    public bool IsOpen => isOpen || siegeBroken;
    public bool IsPassageReady
    {
        get
        {
            if (lockedInCombat)
            {
                return false;
            }

            if (siegeBroken)
            {
                return true;
            }

            return !siegeLatched && isOpen && !isAnimating;
        }
    }

    public Vector3 PassageCenter
    {
        get
        {
            EnsurePassageGeometry();
            return passageCenter;
        }
    }

    public Vector3 PassageNormal
    {
        get
        {
            EnsurePassageGeometry();
            return passageNormal;
        }
    }

    public Vector3 PassageTangent
    {
        get
        {
            EnsurePassageGeometry();
            return passageTangent;
        }
    }

    public float PassageHalfWidth
    {
        get
        {
            EnsurePassageGeometry();
            return passageHalfWidth;
        }
    }

    public float TopologyCutDepth => Mathf.Max(1.1f, topologyCutDepth);
    public float TopologyCutPadding => topologyCutPadding;
    public float TopologyVerticalTolerance => topologyVerticalTolerance;

    void Awake()
    {
        animator = GetComponent<Animator>();
    }

    void OnEnable()
    {
        if (occupancy == null)
        {
            occupancy = new DoorwayTraversalOccupancy(this);
        }

        occupancy.OpenRelease();
        if (!sceneDoors.Contains(this))
        {
            sceneDoors.Add(this);
        }

        PursuitNavigationTopology.Invalidate();
        InteractionSystem.Register(this);
    }

    void OnDisable()
    {
        RestoreIgnoredPlayerCollision();
        pendingDynamicOpen = false;
        dynamicOpenActive = false;
        global::DoorwayTraversalOccupancy receiverValue1 = occupancy;
        if (!global::System.Object.ReferenceEquals(receiverValue1, null))
        {
            receiverValue1.ClearValue();
        }

        sceneDoors.Remove(this);
        PursuitNavigationTopology.Invalidate();
        InteractionSystem.Unregister(this);
    }

    public static void CopyActiveSceneDoors(List<DoorController> results)
    {
        if (results == null)
        {
            return;
        }

        results.Clear();
        for (int index = 0; index < sceneDoors.Count; index++)
        {
            DoorController door = sceneDoors[index];
            if (door != null && door.isActiveAndEnabled)
            {
                results.Add(door);
            }
        }
    }

    void Start()
    {
        if (hingePivot == null)
        {
            Debug.LogError($"[DoorController] {gameObject.name} 未绑定 hingePivot", this);
            return;
        }

        initialHingeWorldRotation = hingePivot.rotation;
        SetPhysicalColliderBlocking();
        EnsurePassageGeometry();
        DetermineOpenDirection();
        if (animator != null)
        {
            animator.SetBool(IsOpenHash, false);
            animator.SetInteger(OpenDirHash, openDirection);
        }
    }

    public bool CanInteract(Transform interactor)
    {
        if (siegeLatched || siegeBroken || isAnimating)
        {
            return false;
        }

        if (!lockedInCombat && openOnPlayerContact && !isOpen)
        {
            return false;
        }

        if (IsPlayerBlocked())
        {
            return false;
        }

        return true;
    }

    public void Interact()
    {
        if (siegeLatched || siegeBroken || isAnimating)
        {
            return;
        }

        if (lockedInCombat)
        {
            TryPlayCombatLockedFeedback(LeonController.Instance, true);
            return;
        }

        if (animator == null)
        {
            return;
        }

        SetOpen(!isOpen);
    }

    public string GetPromptText()
    {
        if (lockedInCombat)
        {
            if (!string.IsNullOrEmpty(lockedPromptText))
            {
                return lockedPromptText;
            }

            return "门已锁";
        }

        if (isOpen)
        {
            return "关门";
        }
        else
        {
            return "开门";
        }
    }

    /// <summary>根据门铰链与玩家站位、步态决定本次正常推门动作。</summary>
    public NormalDoorPassStyle ResolveNormalDoorPassStyle(Vector3 playerPosition, Vector3 approachDirection, bool isJogging)
    {
        EnsurePassageGeometry();
        Vector3 flatApproach = approachDirection;
        flatApproach.y = 0f;
        if (flatApproach.sqrMagnitude <= 0.0001f)
        {
            flatApproach = PassageNormal;
        }
        flatApproach.Normalize();

        Vector3 approachRight = Vector3.Cross(Vector3.up, flatApproach).normalized;
        float hingeSide = 0f;
        if (hingePivot != null)
        {
            Vector3 hingeOffset = hingePivot.position - PassageCenter;
            hingeOffset.y = 0f;
            hingeSide = Vector3.Dot(hingeOffset, approachRight);
        }

        Vector3 playerOffset = playerPosition - PassageCenter;
        playerOffset.y = 0f;
        float lateralOffset = Mathf.Abs(Vector3.Dot(playerOffset, PassageTangent));

        if (!isJogging && lateralOffset <= centerPassLateralThreshold)
        {
            return NormalDoorPassStyle.WalkCenter;
        }

        if (hingeSide < 0f)
        {
            if (isJogging)
            {
                return NormalDoorPassStyle.JogLeftHinge;
            }
            return NormalDoorPassStyle.WalkLeftHinge;
        }

        if (isJogging)
        {
            return NormalDoorPassStyle.JogRightHinge;
        }
        return NormalDoorPassStyle.WalkRightHinge;
    }

    private void FixedUpdate()
    {
        if (pendingDynamicOpen)
        {
            LeonController pendingLeon = dynamicOpenPlayer;
            if (pendingLeon != null && VillageEntranceGate.TryReadPlayerPush(pendingLeon, out _, out CapsuleCollider pendingCapsule))
            {
                Vector3 pendingCenter = pendingCapsule.bounds.center;
                Vector3 pendingLeafPoint = physicalCollider.ClosestPoint(pendingCenter);
                float tightDist = Mathf.Min(pendingCapsule.bounds.extents.x, pendingCapsule.bounds.extents.z) + 0.08f;
                if ((pendingLeafPoint - pendingCenter).sqrMagnitude <= tightDist * tightDist)
                {
                    pendingDynamicOpenTimer = 0f;
                    StartDynamicSwing();
                }
            }
            return;
        }

        if (siegeLatched || siegeBroken || isOpen || isAnimating || dynamicOpenActive || animator == null
            || physicalCollider == null || !physicalCollider.enabled || physicalCollider.isTrigger)
        {
            return;
        }

        if (!openOnPlayerContact && !lockedInCombat)
        {
            return;
        }

        var leon = LeonController.Instance;
        if (leon == null || (leon.transform.position - PassageCenter).sqrMagnitude > 6.25f
            || IsPlayerBlocked() || !leon.CanAct() || !leon.IsGrounded
            || !VillageEntranceGate.TryReadPlayerPush(leon, out Vector3 movement, out CapsuleCollider capsule))
        {
            return;
        }

        Vector3 center = capsule.bounds.center;
        Vector3 leafPoint = physicalCollider.ClosestPoint(center);
        float capsuleRadius = Mathf.Min(capsule.bounds.extents.x, capsule.bounds.extents.z);
        float side = Vector3.Dot(center - PassageCenter, PassageNormal);
        float intoDoor = Vector3.Dot(movement, PassageNormal);
        if (intoDoor * Mathf.Sign(side) >= -0.3f)
        {
            return;
        }

        if (lockedInCombat)
        {
            float lockedDistance = capsuleRadius + 0.1f;
            if ((leafPoint - center).sqrMagnitude <= lockedDistance * lockedDistance)
            {
                TryPlayCombatLockedFeedback(leon, false);
            }
            return;
        }

        Vector3 flatOffset = center - PassageCenter;
        flatOffset.y = 0f;
        float lateralDistance = Mathf.Abs(Vector3.Dot(flatOffset, PassageTangent));
        if (lateralDistance > PassageHalfWidth + 0.18f)
        {
            return;
        }

        bool isJogging = leon.IsEffectiveSprinting;
        float margin;
        if (isJogging)
        {
            margin = jogContactTriggerMargin;
        }
        else
        {
            margin = walkContactTriggerMargin;
        }

        float triggerDistance = capsuleRadius + margin;
        if ((leafPoint - center).sqrMagnitude <= triggerDistance * triggerDistance)
        {
            Vector3 approachDir = -PassageNormal * Mathf.Sign(side);
            NormalDoorPassStyle style = ResolveNormalDoorPassStyle(center, approachDir, isJogging);
            if (OnNormalDoorPassTriggered != null)
            {
                OnNormalDoorPassTriggered(this, leon, style);
            }

            bool immediateTightContact = (leafPoint - center).sqrMagnitude <= (capsuleRadius + 0.08f) * (capsuleRadius + 0.08f);
            BeginDynamicPlayerOpen(leon, capsule, isJogging, immediateTightContact);
        }
    }

    private void BeginDynamicPlayerOpen(LeonController leon, CapsuleCollider playerCapsule, bool isJogging, bool immediate)
    {
        if (lockedInCombat || siegeLatched || siegeBroken || isOpen || dynamicOpenActive)
        {
            return;
        }

        dynamicOpenPlayer = leon;
        ignoredPlayerCollider = playerCapsule;
        pendingDynamicOpenIsJog = isJogging;
        if (immediate)
        {
            pendingDynamicOpen = true;
            pendingDynamicOpenTimer = 0f;
            StartDynamicSwing();
            return;
        }

        if (isJogging)
        {
            pendingDynamicOpenTimer = jogImpulseDelay;
        }
        else
        {
            pendingDynamicOpenTimer = walkImpulseDelay;
        }
        pendingDynamicOpen = true;
    }

    private void StartDynamicSwing()
    {
        if (!pendingDynamicOpen)
        {
            return;
        }

        pendingDynamicOpen = false;
        if (lockedInCombat || siegeLatched || siegeBroken || isOpen || hingePivot == null)
        {
            return;
        }

        isOpen = true;
        isAnimating = true;
        dynamicOpenActive = true;
        dynamicOpenCurrentAngle = Mathf.Clamp(doorOpenProgress, 0f, 1f) * openAngle;
        if (pendingDynamicOpenIsJog)
        {
            dynamicOpenAngularSpeed = jogOpenStartAngularSpeed;
        }
        else
        {
            dynamicOpenAngularSpeed = walkOpenStartAngularSpeed;
        }

        if (physicalCollider != null && ignoredPlayerCollider != null)
        {
            Physics.IgnoreCollision(physicalCollider, ignoredPlayerCollider, true);
            ignoredPlayerReleaseTime = Time.time + 1.2f;
        }

        PlayDoorAudio(true);
        EnemyAIManager manager = EnemyAIManager.Instance;
        if (manager != null)
        {
            manager.NotifyEnvironmentalDisturbance(transform.position, manager.doorDisturbanceRadius);
        }

        NavigationCollisionCache.MarkerPoseChange();
    }

    private void UpdateDynamicSwing()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f)
        {
            return;
        }

        float remainingAngle = openAngle - dynamicOpenCurrentAngle;
        float accel;
        if (pendingDynamicOpenIsJog)
        {
            accel = jogOpenAcceleration;
        }
        else
        {
            accel = walkOpenAcceleration;
        }

        if (remainingAngle <= 25f)
        {
            dynamicOpenAngularSpeed = Mathf.Max(45f, dynamicOpenAngularSpeed - openDeceleration * dt);
        }
        else
        {
            dynamicOpenAngularSpeed = Mathf.Min(maxOpenAngularSpeed, dynamicOpenAngularSpeed + accel * dt);
        }

        dynamicOpenCurrentAngle = Mathf.Min(openAngle, dynamicOpenCurrentAngle + dynamicOpenAngularSpeed * dt);
        if (openAngle > 0.001f)
        {
            doorOpenProgress = Mathf.Clamp01(dynamicOpenCurrentAngle / openAngle);
        }
        else
        {
            doorOpenProgress = 1f;
        }

        float angle = dynamicOpenCurrentAngle * openDirection;
        hingePivot.rotation = Quaternion.AngleAxis(angle, Vector3.up) * initialHingeWorldRotation;
        NavigationCollisionCache.MarkerPoseChange();

        if (dynamicOpenCurrentAngle >= openAngle - 0.01f)
        {
            dynamicOpenActive = false;
            isAnimating = false;
            HandleAnimationEnd();
            if (animator != null)
            {
                animator.SetBool(IsOpenHash, true);
                animator.Play("Open", 0, 1f);
            }
        }
    }

    private void UpdateIgnoredPlayerCollision()
    {
        if (ignoredPlayerCollider == null || physicalCollider == null)
        {
            return;
        }

        if (dynamicOpenActive)
        {
            return;
        }

        bool shouldRelease = Time.time >= ignoredPlayerReleaseTime;
        if (!shouldRelease)
        {
            Vector3 center = ignoredPlayerCollider.bounds.center;
            float depth = Mathf.Abs(Vector3.Dot(center - PassageCenter, PassageNormal));
            if (depth > 0.9f)
            {
                shouldRelease = true;
            }
        }

        if (shouldRelease)
        {
            RestoreIgnoredPlayerCollision();
        }
    }

    private void RestoreIgnoredPlayerCollision()
    {
        if (ignoredPlayerCollider != null && physicalCollider != null)
        {
            Physics.IgnoreCollision(physicalCollider, ignoredPlayerCollider, false);
        }
        ignoredPlayerCollider = null;
        dynamicOpenPlayer = null;
    }

    private void TryPlayCombatLockedFeedback(LeonController leon, bool fromInteractKey)
    {
        if (Time.time < nextLockedFeedbackTime)
        {
            return;
        }

        nextLockedFeedbackTime = Time.time + 1.35f;
        PlayDoorAudio(true);
        if (OnCombatLockedAttempted != null)
        {
            OnCombatLockedAttempted(this, leon);
        }
        if (OnCombatLockedAttemptedWithSource != null)
        {
            OnCombatLockedAttemptedWithSource(this, leon, fromInteractKey);
        }
    }

    void Update()
    {
        if (siegeLatchPending)
        {
            TryLatchForSiege();
        }
        if (pendingDynamicOpen)
        {
            pendingDynamicOpenTimer -= Time.deltaTime;
            if (pendingDynamicOpenTimer <= 0f)
            {
                StartDynamicSwing();
            }
        }
        if (isAnimating)
        {
            NavigationCollisionCache.MarkerPoseChange();
        }

        if (siegeBroken || animator == null || hingePivot == null)
        {
            UpdateIgnoredPlayerCollision();
            return;
        }

        if (dynamicOpenActive)
        {
            UpdateDynamicSwing();
            SetPhysicalColliderBlocking();
            UpdateIgnoredPlayerCollision();
            return;
        }

        var stateInfo = animator.GetCurrentAnimatorStateInfo(0);
        bool wasAnimating = isAnimating;
        isAnimating = stateInfo.IsName("Opening") || stateInfo.IsName("Closing");
        if (wasAnimating && !isAnimating)
        {
            HandleAnimationEnd();
        }

        if (isAnimating)
        {
            float angle = doorOpenProgress * openAngle * openDirection;
            hingePivot.rotation = Quaternion.AngleAxis(angle, Vector3.up) * initialHingeWorldRotation;
        }

        SetPhysicalColliderBlocking();
        UpdateIgnoredPlayerCollision();
    }

    /// <summary>动画结束时的最终姿态校正</summary>
    void HandleAnimationEnd()
    {
        if (isOpen)
        {
            float angle = openAngle * openDirection;
            hingePivot.rotation = Quaternion.AngleAxis(angle, Vector3.up) * initialHingeWorldRotation;
            doorOpenProgress = 1f;
            SetPhysicalColliderBlocking();
        }
        else
        {
            hingePivot.rotation = initialHingeWorldRotation;
            doorOpenProgress = 0f;
            SetPhysicalColliderBlocking();
        }
    }

    private void SetPhysicalColliderBlocking()
    {
        NavigationCollisionCache.MarkerPoseChange();
        if (physicalCollider == null)
        {
            return;
        }

        if (!physicalCollider.enabled)
        {
            physicalCollider.enabled = true;
        }

        if (physicalCollider.isTrigger)
        {
            physicalCollider.isTrigger = false;
        }
    }

    /// <summary>
    /// 默认始终向室内开门。旧实现会根据哪一侧碰撞空隙更大而翻转门叶，
    /// 导致部分门向外扫到正在接近的敌群。只有明确关闭室内优先时，才
    /// 使用旧的碰撞空隙选择作为兼容回退。
    /// </summary>
    void DetermineOpenDirection()
    {
        if (!useAutomaticOpenDirection)
        {
            openDirection = ResolveInteriorOpenDirection();
            bool interiorClear = CheckDirectionClear(openDirection);
            if (!interiorClear)
            {
                Debug.LogWarning($"[DoorController] {gameObject.name} 室内开门方向存在静态碰撞，仍保持向内开门以保护门外追击通道。", this);
            }

            if (enableDebugLog)
            {
                Debug.Log($"[DoorController] {gameObject.name} 开门方向: {openDirection}（统一向室内）", this);
            }
            return;
        }

        bool positiveClear = CheckDirectionClear(1);
        bool negativeClear = CheckDirectionClear(-1);
        if (positiveClear)
        {
            openDirection = 1;
        }
        else if (negativeClear)
        {
            openDirection = -1;
        }
        else
        {
            openDirection = 1;
        }

        if (enableDebugLog)
        {
            Debug.Log($"[DoorController] {gameObject.name} 开门方向: {openDirection} (正:{positiveClear} 负:{negativeClear})", this);
        }
    }

    private int ResolveInteriorOpenDirection()
    {
        if (physicalCollider is not BoxCollider /* 盒形碰撞体。 */ boxCollider || hingePivot == null)
        {
            return 1;
        }

        int interiorSide = ResolveInteriorPassageSide();
        float positiveScore = GetOpenLeafInteriorScore(boxCollider, 1, interiorSide);
        float negativeScore = GetOpenLeafInteriorScore(boxCollider, -1, interiorSide);
        // 两种旋转在特殊模型上可能投影相同，此时保持模型默认正方向。
        if (positiveScore >= negativeScore)
        {
            return 1;
        }
        else
        {
            return -1;
        }
    }

    private int ResolveInteriorPassageSide()
    {
        Vector3 interiorDirection = transform.up;
        HouseThreeTraversalGeometry route = HouseThreeTraversalGeometry.Active;
        if (route != null && route.IsReady && route.entranceDoor == this)
        {
            interiorDirection = route.InteriorGate - route.DoorGate;
        }

        interiorDirection.y = 0f;
        if (interiorDirection.sqrMagnitude <= 0.0001f)
        {
            return 1;
        }

        if (Vector3.Dot(interiorDirection.normalized, PassageNormal) >= 0f)
        {
            return 1;
        }
        else
        {
            return -1;
        }
    }

    private float GetOpenLeafInteriorScore(BoxCollider boxCollider, int direction, int interiorSide)
    {
        Vector3 closedCenter = boxCollider.transform.TransformPoint(boxCollider.center);
        Vector3 centerInHinge = hingePivot.InverseTransformPoint(closedCenter);
        Quaternion openRotation = Quaternion.AngleAxis(openAngle * direction, Vector3.up) * initialHingeWorldRotation;
        Vector3 openCenter = hingePivot.position + openRotation * centerInHinge;
        Vector3 offset = openCenter - PassageCenter;
        offset.y = 0f;
        return Vector3.Dot(offset, PassageNormal) * interiorSide;
    }

    bool CheckDirectionClear(int direction)
    {
        if (physicalCollider == null || hingePivot == null)
        {
            return true;
        }

        BoxCollider boxCollider = physicalCollider as BoxCollider;
        if (boxCollider == null)
        {
            return true;
        }

        Vector3 closedCenter = boxCollider.transform.TransformPoint(boxCollider.center);
        Vector3 centerInHinge = hingePivot.InverseTransformPoint(closedCenter);
        Quaternion colliderRotationInHinge = Quaternion.Inverse(hingePivot.rotation) * boxCollider.transform.rotation;
        Quaternion testHingeRotation = Quaternion.AngleAxis(openAngle * direction, Vector3.up) * initialHingeWorldRotation;
        Vector3 checkCenter = hingePivot.position + testHingeRotation * centerInHinge;
        Quaternion checkRotation = testHingeRotation * colliderRotationInHinge;
        Vector3 halfExtents = Vector3.Scale(boxCollider.size * 0.5f, AbsVector(boxCollider.transform.lossyScale));
        bool colWasEnabled = physicalCollider.enabled;
        physicalCollider.enabled = false;
        Collider[] overlaps = Physics.OverlapBox(checkCenter, halfExtents, checkRotation);
        physicalCollider.enabled = colWasEnabled;
        foreach (var col in overlaps)
        {
            if (col.isTrigger)
            {
                continue;
            }

            if (col.transform.IsChildOf(transform))
            {
                continue;
            }

            return false;
        }

        return true;
    }

    private static Vector3 AbsVector(Vector3 value)
    {
        return new Vector3(Mathf.Abs(value.x), Mathf.Abs(value.y), Mathf.Abs(value.z));
    }

    /// <summary>检查玩家是否处于无法交互的状态</summary>
    bool IsPlayerBlocked()
    {
        if (GameUIManager.HasInstance && !GameUIManager.Instance.CanPlayerAct())
        {
            return true;
        }

        if (InventorySceneLoader.HasInstance && (InventorySceneLoader.Instance.IsVisible || InventorySceneLoader.Instance.IsLoading))
        {
            return true;
        }

        if (StorageBoxUI.Instance != null && StorageBoxUI.Instance.IsVisible)
        {
            return true;
        }

        var player = LeonController.Instance;
        if (player == null)
        {
            return true;
        }

        var animRig = player.GetComponent<LeonAnimRig>();
        if (animRig != null && animRig.IsDead)
        {
            return true;
        }

        return false;
    }

    void PlayDoorAudio(bool opening)
    {
        AudioEventData sound = closeAudioEvent;
        if (opening)
        {
            sound = openAudioEvent;
        }

        if (AudioManager.Instance == null || (!opening && sound == null))
        {
            return;
        }

        if (openAudioHandle.IsValid)
        {
            AudioManager.Instance.Stop(openAudioHandle);
        }

        if (sound != null)
        {
            openAudioHandle = AudioManager.Instance.Play3D(sound, transform.position);
            return;
        }

        openAudioHandle = AudioManager.Instance.Play3D(AudioEventNames.VillageDoorOpen, transform.position);
    }

    public bool TryOpenForAI(Transform opener)
    {
        if (lockedInCombat || siegeLatched || siegeBroken)
        {
            return false;
        }

        if (isOpen || isAnimating || animator == null)
        {
            return false;
        }

        SetOpen(true);
        return true;
    }

    public static bool TryOpenNearestForAI(Vector3 position, Vector3 forward, float radius, float facingAngle, Transform opener)
    {
        if (radius <= 0f)
        {
            return false;
        }

        DoorController bestDoor = null;
        float bestDistanceSqr = radius * radius;
        Vector3 flatForward = forward;
        flatForward.y = 0f;
        if (flatForward.sqrMagnitude <= 0.0001f && opener != null)
        {
            flatForward = opener.forward;
        }

        flatForward.y = 0f;
        if (flatForward.sqrMagnitude > 0.0001f)
        {
            flatForward.Normalize();
        }

        foreach (DoorController door in sceneDoors)
        {
            if (door == null || !door.isActiveAndEnabled || door.lockedInCombat || door.isOpen || door.isAnimating)
            {
                continue;
            }

            Vector3 offset = door.PassageCenter - position;
            offset.y = 0f;
            float distanceSqr = offset.sqrMagnitude;
            if (distanceSqr > bestDistanceSqr)
            {
                continue;
            }

            if (flatForward.sqrMagnitude > 0.0001f && offset.sqrMagnitude > 0.0001f && Vector3.Angle(flatForward, offset.normalized) > facingAngle)
            {
                continue;
            }

            bestDistanceSqr = distanceSqr;
            bestDoor = door;
        }

        return bestDoor != null && bestDoor.TryOpenForAI(opener);
    }

    public static bool IsInsideOpenPassage(Vector3 point, float radius)
    {
        foreach (DoorController door in sceneDoors)
        {
            if (door == null || !door.isActiveAndEnabled || !door.isOpen)
            {
                continue;
            }

            if (door.ContainsPassageGeometry(point, radius))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 目标位于门的另一侧时，返回必须先经过的门洞中心。该方法只负责
    /// 追击阶段的路由，不改变门的开关状态；实际靠近后仍由敌人开门逻辑处理。
    /// </summary>
    /// <param name="passageDestination">通道目的地。输出参数，由本入口写入并交给调用方。</param>
    public static bool TryGetPassageTowardDestination(Vector3 source, Vector3 destination, out Vector3 passageDestination)
    {
        passageDestination = destination;
        if (!TryFindPassageTowardDestination(source, destination, out DoorController /* 通道门。 */ passageDoor))
        {
            return false;
        }

        passageDestination = passageDoor.PassageCenter;
        return true;
    }

    /// <summary>
    /// 查找真正连接敌人与目标的门洞。门的法线只用于判断两侧；它本身
    /// 不是无限长的分界面。只有直线路线穿过有限门洞，或门两侧分别与
    /// 敌人、目标所在的不同导航区域相连，才允许将追击改为穿门阶段。
    /// </summary>
    /// <param name="passageDoor">通道门。输出参数，由本入口写入并交给调用方。</param>
    public static bool TryFindPassageTowardDestination(Vector3 source, Vector3 destination, out DoorController passageDoor)
    {
        return TryFindPassageTowardDestination(source, destination, out passageDoor, out _);
    }

    /// <summary>
    /// 返回区域拓扑路线上的第一扇门，并同时返回来源区域位于门法线的
    /// 哪一侧。只要区域拓扑能够识别两端，就不再退回直线穿门猜测。
    /// </summary>
    /// <param name="passageDoor">通道门。输出参数，由本入口写入并交给调用方。</param>
    /// <param name="sourceSideSign">来源侧边符号。输出参数，由本入口写入并交给调用方。</param>
    public static bool TryFindPassageTowardDestination(Vector3 source, Vector3 destination, out DoorController passageDoor, out int sourceSideSign)
    {
        passageDoor = null;
        sourceSideSign = 0;
        if (PursuitNavigationTopology.TryResolveRegions(source, destination, out int /* 来源区域。 */ sourceRegion, out int /* 目的地区域。 */ destinationRegion))
        {
            if (sourceRegion == destinationRegion)
            {
                return false;
            }

            return PursuitNavigationTopology.TryFindFirstPortal(source, destination, out passageDoor, out sourceSideSign);
        }

        // 寻路图尚未完成扫描时保留旧判定作为启动阶段兼容回退。
        // 一旦区域拓扑可用，这段逻辑不再参与普通追击决策。
        DoorController bestDoor = null;
        float bestTargetDistanceSqr = float.PositiveInfinity;
        float bestSourceDistanceSqr = float.PositiveInfinity;
        const float sideTolerance = 0.12f;
        foreach (DoorController door in sceneDoors)
        {
            if (door == null || !door.isActiveAndEnabled || door.lockedInCombat)
            {
                continue;
            }

            Vector3 center = door.PassageCenter;
            Vector3 normal = door.PassageNormal;
            float sourceSide = Vector3.Dot(source - center, normal);
            float destinationSide = Vector3.Dot(destination - center, normal);
            if (Mathf.Abs(sourceSide) <= sideTolerance || Mathf.Abs(destinationSide) <= sideTolerance || Mathf.Sign(sourceSide) == Mathf.Sign(destinationSide))
            {
                continue;
            }

            if (!door.IsPassageRequiredForRoute(source, destination, sourceSide, destinationSide))
            {
                continue;
            }

            Vector3 destinationOffset = destination - center;
            destinationOffset.y = 0f;
            float targetDistanceSqr = destinationOffset.sqrMagnitude;
            Vector3 sourceOffset = source - center;
            sourceOffset.y = 0f;
            float sourceDistanceSqr = sourceOffset.sqrMagnitude;
            if (targetDistanceSqr > bestTargetDistanceSqr + 0.01f || (Mathf.Abs(targetDistanceSqr - bestTargetDistanceSqr) <= 0.01f && sourceDistanceSqr >= bestSourceDistanceSqr))
            {
                continue;
            }

            // 跨层路线的目标是固定的楼梯入口。门的选择必须优先贴近
            // 该入口，不能因为敌人离另一扇门较近就把它带到错误建筑。
            bestTargetDistanceSqr = targetDistanceSqr;
            bestSourceDistanceSqr = sourceDistanceSqr;
            bestDoor = door;
        }

        passageDoor = bestDoor;
        if (passageDoor != null)
        {
            float side = Vector3.Dot(source - passageDoor.PassageCenter, passageDoor.PassageNormal);
            if (side >= 0f)
            {
                sourceSideSign = 1;
            }
            else
            {
                sourceSideSign = -1;
            }
        }

        return passageDoor != null;
    }

    /// <summary>
    /// 验证这扇门是否真是当前追击路线上的有限通道。这样屋外两个点即使
    /// 恰好落在门法线两侧，也不会被错误吸附到无关房屋的门前。
    /// </summary>
    private bool IsPassageRequiredForRoute(Vector3 source, Vector3 destination, float sourceSide, float destinationSide)
    {
        if (DoesRouteCrossFinitePassage(source, destination, sourceSide, destinationSide))
        {
            return true;
        }

        return ConnectsSeparateNavigationAreas(source, destination, sourceSide);
    }

    private bool DoesRouteCrossFinitePassage(Vector3 source, Vector3 destination, float sourceSide, float destinationSide)
    {
        float sideDelta = sourceSide - destinationSide;
        if (Mathf.Abs(sideDelta) <= 0.0001f)
        {
            return false;
        }

        float crossingRatio = Mathf.Clamp01(sourceSide / sideDelta);
        Vector3 crossingPoint = Vector3.Lerp(source, destination, crossingRatio);
        Vector3 offset = crossingPoint - PassageCenter;
        offset.y = 0f;
        float lateralDistance = Mathf.Abs(Vector3.Dot(offset, PassageTangent));
        return lateralDistance <= PassageHalfWidth + Mathf.Max(0f, aiRouteLateralPadding);
    }

    private bool ConnectsSeparateNavigationAreas(Vector3 source, Vector3 destination, float sourceSide)
    {
        if (AstarPath.active == null)
        {
            return false;
        }

        NNInfo sourceInfo = AstarPath.active.GetNearest(source, NearestNodeConstraint.Walkable);
        NNInfo destinationInfo = AstarPath.active.GetNearest(destination, NearestNodeConstraint.Walkable);
        if (sourceInfo.node == null || destinationInfo.node == null || sourceInfo.node.Area == destinationInfo.node.Area)
        {
            return false;
        }

        float probeDistance = Mathf.Max(0.1f, aiRouteSideProbeDistance);
        float sourceDirection = Mathf.Sign(sourceSide);
        Vector3 sourceProbe = PassageCenter + PassageNormal * sourceDirection * probeDistance;
        Vector3 destinationProbe = PassageCenter - PassageNormal * sourceDirection * probeDistance;
        NNInfo sourceProbeInfo = AstarPath.active.GetNearest(sourceProbe, NearestNodeConstraint.Walkable);
        NNInfo destinationProbeInfo = AstarPath.active.GetNearest(destinationProbe, NearestNodeConstraint.Walkable);
        return sourceProbeInfo.node != null && destinationProbeInfo.node != null && sourceProbeInfo.node.Area == sourceInfo.node.Area && destinationProbeInfo.node.Area == destinationInfo.node.Area;
    }

    /// <summary>
    /// 返回距指定目标最近的门洞。跨层路线先锁定与楼梯入口同属建筑的门，
    /// 再由敌人判断自己是否位于该门的另一侧，避免远处敌人被分派到别的门。
    /// </summary>
    /// <param name="passageDoor">通道门。输出参数，由本入口写入并交给调用方。</param>
    public static bool TryFindNearestPassageToDestination(Vector3 destination, out DoorController passageDoor)
    {
        passageDoor = null;
        float bestDistanceSqr = float.PositiveInfinity;
        foreach (DoorController door in sceneDoors)
        {
            if (door == null || !door.isActiveAndEnabled || door.lockedInCombat)
            {
                continue;
            }

            Vector3 offset = destination - door.PassageCenter;
            offset.y = 0f;
            float distanceSqr = offset.sqrMagnitude;
            if (distanceSqr >= bestDistanceSqr)
            {
                continue;
            }

            bestDistanceSqr = distanceSqr;
            passageDoor = door;
        }

        return passageDoor != null;
    }

    public static bool IsOpenDoorCollider(Collider collider)
    {
        if (collider == null)
        {
            return false;
        }

        DoorController door = collider.GetComponentInParent<DoorController>();
        return door != null && door.isOpen;
    }

    public static bool TryResolveOpenPassageDirection(Vector3 position, Vector3 destination, float captureDistance, out Vector3 direction)
    {
        direction = Vector3.zero;
        // 门边转向也必须遵守真实通道路线。屋外追击屋后目标时，不能
        // 因目标落在门的无限平面另一侧，就把刚出门的敌人再次引回屋内。
        if (!TryFindPassageTowardDestination(position, destination, out DoorController /* 所需门。 */ requiredDoor, out int /* 来源侧边。 */ sourceSide))
        {
            return false;
        }

        DoorController nearestDoor = null;
        float nearestDistanceSqr = Mathf.Max(0.25f, captureDistance * captureDistance);
        foreach (DoorController door in sceneDoors)
        {
            if (door != requiredDoor || door == null || !door.isActiveAndEnabled || !door.isOpen)
            {
                continue;
            }

            Vector3 offset = door.PassageCenter - position;
            offset.y = 0f;
            float distanceSqr = offset.sqrMagnitude;
            if (distanceSqr >= nearestDistanceSqr || !door.ContainsPassageGeometry(position, Mathf.Max(0.8f, captureDistance)))
            {
                continue;
            }

            nearestDistanceSqr = distanceSqr;
            nearestDoor = door;
        }

        if (nearestDoor == null)
        {
            return false;
        }

        Vector3 normal = nearestDoor.PassageNormal * -sourceSide;
        Vector3 toCenter = nearestDoor.PassageCenter - position;
        toCenter.y = 0f;
        Vector3 lateralCorrection = Vector3.Project(toCenter, nearestDoor.passageTangent);
        direction = normal + lateralCorrection * 1.5f;
        direction.y = 0f;
        if (direction.sqrMagnitude <= 0.0001f)
        {
            direction = normal;
        }

        direction.Normalize();
        return true;
    }

    public bool ContainsPassageGeometry(Vector3 point, float halfDepth)
    {
        EnsurePassageGeometry();
        Vector3 offset = point - passageCenter;
        // 门洞只约束本高度层，不能把屋顶上的角色当作楼下门洞的通行者。
        float centerHeight = passageCenter.y + 1f;
        float halfHeight = 1.25f;
        if (physicalCollider is BoxCollider /* 箱体。 */ box)
        {
            centerHeight = box.transform.TransformPoint(box.center).y;
            halfHeight = (Mathf.Abs(box.transform.TransformVector(Vector3.right * box.size.x).y) + Mathf.Abs(box.transform.TransformVector(Vector3.up * box.size.y).y) + Mathf.Abs(box.transform.TransformVector(Vector3.forward * box.size.z).y)) * 0.5f;
        }

        if (Mathf.Abs(point.y - centerHeight) > halfHeight + 0.35f)
        {
            return false;
        }

        offset.y = 0f;
        float lateralDistance = Mathf.Abs(Vector3.Dot(offset, passageTangent));
        float depthDistance = Mathf.Abs(Vector3.Dot(offset, passageNormal));
        return lateralDistance <= passageHalfWidth && depthDistance <= Mathf.Max(0.1f, halfDepth);
    }

    private void EnsurePassageGeometry()
    {
        if (passageGeometryReady)
        {
            return;
        }

        passageGeometryReady = true;
        passageCenter = transform.position;
        passageNormal = FlattenDirection(transform.up, Vector3.forward);
        passageTangent = new Vector3(-passageNormal.z, 0f, passageNormal.x);
        passageHalfWidth = 0.55f;
        if (physicalCollider is not BoxCollider /* 盒形碰撞体。 */ boxCollider)
        {
            return;
        }

        passageCenter = boxCollider.transform.TransformPoint(boxCollider.center);
        passageCenter.y = transform.position.y;
        Vector3[] axes =
        {
            boxCollider.transform.TransformVector(Vector3.right * boxCollider.size.x),
            boxCollider.transform.TransformVector(Vector3.up * boxCollider.size.y),
            boxCollider.transform.TransformVector(Vector3.forward * boxCollider.size.z)
        };
        int verticalAxis = 0;
        float strongestVertical = -1f;
        for (int i = 0; i < axes.Length; i++)
        {
            float verticalStrength = Mathf.Abs(Vector3.Dot(axes[i].normalized, Vector3.up));
            if (verticalStrength <= strongestVertical)
            {
                continue;
            }

            strongestVertical = verticalStrength;
            verticalAxis = i;
        }

        Vector3 firstHorizontal = axes[(verticalAxis + 1) % axes.Length];
        Vector3 secondHorizontal = axes[(verticalAxis + 2) % axes.Length];
        firstHorizontal.y = 0f;
        secondHorizontal.y = 0f;
        Vector3 widthAxis;
        if (firstHorizontal.sqrMagnitude >= secondHorizontal.sqrMagnitude)
        {
            widthAxis = firstHorizontal;
        }
        else
        {
            widthAxis = secondHorizontal;
        }

        Vector3 depthAxis;
        if (firstHorizontal.sqrMagnitude < secondHorizontal.sqrMagnitude)
        {
            depthAxis = firstHorizontal;
        }
        else
        {
            depthAxis = secondHorizontal;
        }

        passageTangent = FlattenDirection(widthAxis, passageTangent);
        passageNormal = FlattenDirection(depthAxis, passageNormal);
        passageHalfWidth = Mathf.Max(0.45f, widthAxis.magnitude * 0.5f + 0.12f);
    }

    private static Vector3 FlattenDirection(Vector3 direction, Vector3 fallback)
    {
        direction.y = 0f;
        if (direction.sqrMagnitude <= 0.0001f)
        {
            fallback.y = 0f;
            direction = fallback;
        }

        if (direction.sqrMagnitude > 0.0001f)
        {
            return direction.normalized;
        }
        else
        {
            return Vector3.forward;
        }
    }

    private void SetOpen(bool open)
    {
        if (lockedInCombat || siegeLatched || siegeBroken || isOpen == open)
        {
            return;
        }

        if (!open)
        {
            pendingDynamicOpen = false;
            dynamicOpenActive = false;
            RestoreIgnoredPlayerCollision();
        }

        isOpen = open;
        animator.SetBool(IsOpenHash, isOpen);
        PlayDoorAudio(open);
        if (isOpen)
        {
            EnemyAIManager manager = EnemyAIManager.Instance;
            if (manager != null)
            {
                manager.NotifyEnvironmentalDisturbance(transform.position, manager.doorDisturbanceRadius);
            }
        }
    }
}
