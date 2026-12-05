using UnityEngine;

/// <summary>
/// 可翻越窗口的主动标记。
/// 只有挂载该组件并通过里昂几何校验的窗口才会显示翻越提示。
/// 窗口本地前方向代表正面，本地右方向代表开口宽度方向。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider))]
public class WindowTraversalPoint : MonoBehaviour, IInteractable
{
    [Header("交互碰撞体")]
    public BoxCollider interactTrigger;
    [Header("窗口开口")]
    public Vector3 openingCenter = Vector3.zero;
    [Min(0.1f)]
    public float openingWidth = 0.9f;
    [Min(0.1f)]
    public float openingHeight = 1.1f;
    [Min(0.05f)]
    public float wallThickness = 0.3f;
    [Tooltip("低栅栏使用跨栏动作，且仅提供玩家翻越。")]
    public bool isFence;
    [Header("站位距离")]
    [Min(0.1f)]
    public float approachOffset = 0.45f;
    [Min(0.1f)]
    public float landingOffset = 0.6f;
    [Min(0.1f)]
    public float interactRange = 1.75f;
    [Header("通行方向")]
    public bool allowBothDirections = true;
    /// <summary>大于0时覆盖里昂翻越控制器的最大面对角度。</summary>
    [Header("单点覆盖")]
    [Tooltip("大于0时覆盖里昂翻越控制器的最大面对角度")]
    [Range(0f, 120f)]
    public float maximumFacingAngleOverride = 0f;
    /// <summary>是否大于等于0时覆盖里昂翻越控制器允许的最大落点高差。大于等于0时覆盖里昂翻越控制器允许的最大落点高差。</summary>
    [Tooltip("大于等于0时覆盖里昂翻越控制器允许的最大落点高差")]
    [Header("高落差自动下落")]
    public bool enableAutomaticDropLanding;
    [Min(0.5f)]
    public float minimumAutomaticDropHeight = 2f;
    [Min(0.1f)]
    public float automaticDropReleaseOffset = 0.85f;
    /// <summary>自动掉落释放归一化时间。</summary>
    [Range(0.5f, 0.95f)]
    public float automaticDropReleaseNormalizedTime = 0.72f;
    [Min(0f)]
    public float automaticDropHorizontalSpeed = 1.15f;
    [Min(-1f)]
    public float maximumLandingHeightDifferenceOverride = -1f;
    [Header("物理检测")]
    public LayerMask groundMask = ~0;
    public LayerMask obstacleMask = ~0;
    [Min(0.1f)]
    public float groundProbeHeight = 1.5f;
    [Min(0.5f)]
    public float groundProbeDistance = 4f;
    /// <summary>翻越校验和执行期间允许忽略的窗框或墙体碰撞体。</summary>
    [Tooltip("翻越校验和执行期间允许忽略的窗框或墙体碰撞体")]
    public Collider[] ignoredTraversalColliders;
    /// <summary>预先验证的静态路径碰撞体集合。已在编辑器中确认轨迹安全、运行时只需忽略其路径阻挡的静态地图碰撞体。</summary>
    [Header("地图静态预审")]
    [Tooltip("已在编辑器中确认轨迹安全、运行时只需忽略其路径阻挡的静态地图碰撞体")]
    public Collider[] prevalidatedStaticPathColliders;
    public float InteractRange => interactRange;
    public Vector3 OpeningCenterWorld => transform.TransformPoint(openingCenter);
    public Vector3 NormalWorld => transform.forward.normalized;

    [Header("玻璃或板材")]
    [Tooltip("选填。开口有完整玻璃时绑定可碎窗对象。")]
    public WindowFracture fracture;

    public float ResolveMaximumFacingAngle(float fallback)
    {
        if (maximumFacingAngleOverride > 0f)
        {
            return maximumFacingAngleOverride;
        }
        else
        {
            return fallback;
        }
    }

    public float ResolveMaximumLandingHeightDifference(float fallback)
    {
        if (maximumLandingHeightDifferenceOverride >= 0f)
        {
            return maximumLandingHeightDifferenceOverride;
        }
        else
        {
            return fallback;
        }
    }

    void Start()
    {
        if (interactTrigger == null)
        {
            interactTrigger = GetComponent<BoxCollider>();
        }

        ConfigureInteractionTrigger();
    }

    void OnEnable()
    {
        InteractionSystem.Register(this);
    }

    void OnDisable()
    {
        InteractionSystem.Unregister(this);
    }

    public bool CanInteract(Transform interactor)
    {
        if (!isActiveAndEnabled || interactor == null)
        {
            return false;
        }

        if (!isFence && VillageLadderSite.HasAvailablePush(this, interactor))
        {
            return false;
        }

        LeonWindowTraversal traversal = interactor.GetComponent<LeonWindowTraversal>();
        return traversal != null && traversal.CanTraverse(this);
    }

    private Object passageOwner;
    private bool barricaded;
    internal bool IsBarricaded => barricaded;

    private EnemyWindowTraversal fallingActor;

    internal void HoldForFallingActor(EnemyWindowTraversal actor)
    {
        fallingActor = actor;
    }

    internal bool FallingBodyInOpening
    {
        get
        {
            if (fallingActor != null && fallingActor.IsClearingOpening(this))
            {
                return true;
            }
            fallingActor = null;
            return false;
        }
    }

    internal bool IsPassageReservedByOther(Object actor)
    {
        return barricaded || FallingBodyInOpening || passageOwner != null && passageOwner != actor;
    }

    internal bool TryReservePassage(Object actor)
    {
        if (actor == null || !isActiveAndEnabled || IsPassageReservedByOther(actor))
        {
            return false;
        }

        passageOwner = actor;
        return true;
    }

    internal void ReleasePassage(Object actor)
    {
        if (passageOwner == actor)
        {
            passageOwner = null;
        }
    }

    internal bool CommitBarricade(Object actor)
    {
        if (actor == null || passageOwner != actor || FallingBodyInOpening)
        {
            return false;
        }

        barricaded = true;
        NavigationCollisionCache.MarkerPoseChange();
        return true;
    }

    public void Interact()
    {
        if (LeonController.Instance == null)
        {
            return;
        }

        LeonWindowTraversal traversal = LeonController.Instance.GetComponent<LeonWindowTraversal>();
        global::LeonWindowTraversal receiverValue3 = traversal;
        bool? optionalValue4;
        if (!global::System.Object.ReferenceEquals(receiverValue3, null))
        {
            optionalValue4 = receiverValue3.TryStartTraversal(this);
        }
        else
        {
            optionalValue4 = default;
        }
    }

    public string GetPromptText()
    {
        if (isFence)
        {
            return "翻越栅栏";
        }

        return "翻越";
    }

    public bool ShouldIgnoreCollider(Collider candidate)
    {
        if (candidate == null)
        {
            return false;
        }

        if (candidate == interactTrigger || fracture != null && fracture.OwnsCollider(candidate))
        {
            return true;
        }

        if (ignoredTraversalColliders == null)
        {
            return false;
        }

        for (int i = 0; i < ignoredTraversalColliders.Length; i++)
        {
            if (ignoredTraversalColliders[i] == candidate)
            {
                return true;
            }
        }

        return false;
    }

    public bool ShouldIgnorePathCollider(Collider candidate)
    {
        if (ShouldIgnoreCollider(candidate))
        {
            return true;
        }

        if (prevalidatedStaticPathColliders == null)
        {
            return false;
        }

        for (int i = 0; i < prevalidatedStaticPathColliders.Length; i++)
        {
            if (prevalidatedStaticPathColliders[i] == candidate)
            {
                return true;
            }
        }

        return false;
    }

    public Vector3 GetApproachProbePosition(int sideSign)
    {
        return OpeningCenterWorld + NormalWorld * sideSign * (wallThickness * 0.5f + approachOffset);
    }

    public Vector3 GetLandingProbePosition(int sideSign)
    {
        return OpeningCenterWorld - NormalWorld * sideSign * (wallThickness * 0.5f + landingOffset);
    }

    public Vector3 GetAutomaticDropReleasePosition(int sideSign)
    {
        Vector3 travelDirection = -NormalWorld * sideSign;
        travelDirection.y = 0f;
        if (travelDirection.sqrMagnitude < 0.001f)
        {
            travelDirection = transform.forward;
        }

        travelDirection.Normalize();
        return OpeningCenterWorld + travelDirection * automaticDropReleaseOffset;
    }

    void OnValidate()
    {
        if (interactTrigger == null)
        {
            interactTrigger = GetComponent<BoxCollider>();
        }

        ConfigureInteractionTrigger();
    }

    private void ConfigureInteractionTrigger()
    {
        if (interactTrigger == null)
        {
            return;
        }

        interactTrigger.isTrigger = true;
        interactTrigger.center = openingCenter;
        interactTrigger.size = new Vector3(Mathf.Max(0.1f, openingWidth + 0.8f), Mathf.Max(0.1f, openingHeight + 0.8f), Mathf.Max(0.2f, wallThickness + interactRange * 2f));
    }

    void OnDrawGizmosSelected()
    {
        Vector3 center = OpeningCenterWorld;
        Matrix4x4 previous = Gizmos.matrix;
        Gizmos.matrix = Matrix4x4.TRS(center, transform.rotation, Vector3.one);
        Gizmos.color = new Color(0.15f, 0.9f, 0.35f, 0.8f);
        Gizmos.DrawWireCube(Vector3.zero, new Vector3(openingWidth, openingHeight, wallThickness));
        Gizmos.matrix = previous;
        Gizmos.color = Color.cyan;
        Gizmos.DrawLine(center, center + NormalWorld * 0.75f);
        Gizmos.DrawSphere(GetApproachProbePosition(1), 0.08f);
        Gizmos.DrawSphere(GetLandingProbePosition(1), 0.08f);
        if (allowBothDirections)
        {
            Gizmos.DrawSphere(GetApproachProbePosition(-1), 0.08f);
            Gizmos.DrawSphere(GetLandingProbePosition(-1), 0.08f);
        }
    }
}
