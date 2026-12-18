using UnityEngine;

/// <summary>为双足贴地 IK 提供玩家动作状态开关与静止微调标记。</summary>
[DisallowMultipleComponent]
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "里昂足部动作")]
public sealed class LeonFootAction : MonoBehaviour, IFootActionState
{
    [Tooltip("为本角色启用地面足部修正，攀梯和全身动作自行接管双腿。")]
    [SerializeField] private bool enableTerrainIK;
    internal bool UseTerrainIK => enableTerrainIK;
    [Header("里昂动作与接地状态")]
    [UnityEngine.Serialization.FormerlySerializedAs("里昂")]
    [UnityEngine.InspectorName("里昂")]
    public LeonController leon;
    [UnityEngine.Serialization.FormerlySerializedAs("运动")]
    [UnityEngine.InspectorName("运动")]
    public LeonActionMotionDriver motion;
    [UnityEngine.Serialization.FormerlySerializedAs("动作")]
    [UnityEngine.InspectorName("动作")]
    public LeonAnimationActionCoordinator action;
    [UnityEngine.Serialization.FormerlySerializedAs("高处落地")]
    [UnityEngine.InspectorName("高处落地")]
    public LeonHighDropLanding elevatedLanding;
    private static readonly int turn = Animator.StringToHash("TurnInPlace");
    private static readonly int recoverStep = Animator.StringToHash("WalkStops");
    private static readonly int quickStop = Animator.StringToHash("SprintStop");
    private static readonly int armedQuickStop = Animator.StringToHash("SprintStop_WS");
    private LeonLocomotion movement;
    private Animator animation;
    private LeonAnimatorDriver animatorDriver;
    private Rigidbody rigidbodyValue;
    private CapsuleCollider capsule;
    private bool waitingContact = true;
    private KnifeCombatModule knife;
    private readonly RaycastHit[] contactHits = new RaycastHit[12];
    private void Start()
    {
        movement = GetComponent<LeonLocomotion>();
        animation = GetComponent<Animator>();
        animatorDriver = GetComponent<LeonAnimatorDriver>();
        rigidbodyValue = GetComponent<Rigidbody>();
        capsule = GetComponent<CapsuleCollider>();
        knife = GetComponent<KnifeCombatModule>();
    }

    public bool IsStepping
    {
        get
        {
            if (leon.MoveInput.sqrMagnitude > .001f || movement.IsQuickStopDeceleration)
            {
                return true;
            }

            int current = animation.GetCurrentAnimatorStateInfo(0).shortNameHash;
            int lowerOneElement;
            if (animation.IsInTransition(0))
            {
                lowerOneElement = animation.GetNextAnimatorStateInfo(0).shortNameHash;
            }
            else
            {
                lowerOneElement = 0;
            }

            return IsRecoverFootOrTurn(current) || IsRecoverFootOrTurn(lowerOneElement);
        }
    }

    private static bool IsRecoverFootOrTurn(int state) => state == turn || state == recoverStep || state == quickStop || state == armedQuickStop;
    internal bool LightHitContact => action != null && action.IsHitTransactionActive &&
        animatorDriver != null && animatorDriver.IsLightHitPose;

    internal bool ThrowableContact => action != null && (action.HasActiveThrowable ||
        (leon != null && leon.IsAiming && ProjectileBase.IsThrowable(leon.currentWeapon)));

    private bool SupportsGroundProbe
    {
        get
        {
            if (motion == null)
            {
                return false;
            }
            var source = motion.CurrentMotionToken.Source;
            return source == GameArchitecture.MotionSource.NormalMovement ||
                (source == GameArchitecture.MotionSource.AttackRootMotion && motion.HitMotionActive && LightHitContact);
        }
    }

    public bool AllowGroundContact
    {
        get
        {
            if (!enableTerrainIK || !isActiveAndEnabled || leon == null || !leon.isActiveAndEnabled ||
                !leon.NewPipelineValid || !leon.IsGrounded || waitingContact || leon.IsJumping ||
                leon.IsHeldByTrap || action == null || motion == null ||
                (animatorDriver != null && animatorDriver.IsKnifePoseExiting) || (knife != null && knife.Active) ||
                (elevatedLanding != null && elevatedLanding.IsActive))
            {
                return false;
            }

            var source = motion.CurrentMotionToken.Source;
            if (LightHitContact && leon.currentState == LeonState.Staggered)
            {
                // 轻受击中途释放下半身，根运动交回移动时仍需维持支撑脚。
                return SupportsGroundProbe;
            }
            if (action.HasActiveFullBodyAction || action.IsHitTransactionActive ||
                source != GameArchitecture.MotionSource.NormalMovement)
            {
                return false;
            }
            return leon.currentState is LeonState.Idle or LeonState.Walking or LeonState.Running or LeonState.Sprinting
                or LeonState.Aiming or LeonState.Shooting or LeonState.Reloading;
        }
    }

    private void FixedUpdate()
    {
        if (!enableTerrainIK)
        {
            return;
        }

        // 普通接地射线长于小腿，快速下落后只在胶囊重新接触支撑面时恢复双脚。
        waitingContact = true;
        if (leon == null || capsule == null || rigidbodyValue == null || !SupportsGroundProbe ||
            !leon.IsGrounded || leon.IsJumping || rigidbodyValue.linearVelocity.y < -3f)
        {
            return;
        }

        var boundary = capsule.bounds;
        var radius = Mathf.Min(boundary.extents.x, boundary.extents.z) * .8f;
        var startPoint = new Vector3(boundary.center.x, boundary.min.y + radius + .12f, boundary.center.z);
        int count = Physics.SphereCastNonAlloc(startPoint, radius, Vector3.down, contactHits,
            0.23f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            var hit = contactHits[i];
            if (hit.collider != null && !motion.IsWalkThroughDetail(hit.collider) && hit.rigidbody != rigidbodyValue && hit.normal.y >= 0.6f &&
                hit.collider.GetComponentInParent<VillagerController>() == null)
            {
                waitingContact = false;
                return;
            }
        }
    }
}
