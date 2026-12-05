using UnityEngine;
using GameArchitecture;

/// <summary>
/// 敌人根对象位姿的唯一提交入口。
/// 外部运动模块（常规移动、翻窗、受击、QTE 等）都必须持有效运动凭证，由本组件统一落盘 Transform 与刚体位姿。
/// </summary>
[DisallowMultipleComponent]
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "角色运动执行器")]
public sealed class CharacterMotionExecutor : MonoBehaviour
{
    [Header("角色引用")]
    [UnityEngine.Serialization.FormerlySerializedAs("宿主")]
    [UnityEngine.InspectorName("宿主")]
    public VillagerController host;
    private EnemyMovementMode currentMode = EnemyMovementMode.FullyStopped;
    private MotionControlToken controlToken;
    private long handoffId;
    private Rigidbody rigidbody;
    private Vector3 latestActualDisplacement;

    public EnemyMovementMode Mode => currentMode;
    public MotionControlToken CurrentToken => controlToken;
    public Vector3 ActualDisplacement => latestActualDisplacement;

    private void Start()
    {
        rigidbody = GetComponent<Rigidbody>();
    }

    internal void BindingRigidbody(Rigidbody reference)
    {
        rigidbody = reference;
    }

    private void OnDisable()
    {
        Revoke();
    }

    /// <summary>为当前动作签发新的运动控制凭证；若模式或动作变化会先作废旧凭证，防止旧回调继续写位姿。</summary>
    internal void Authorize(EnemyMovementMode mode, ActionHandle action)
    {
        if (host == null || !action.Valid || !isActiveAndEnabled)
        {
            return;
        }

        if (host.IsDead && host.CurrentState != VillagerState.Dead && (host.ArchitectureReadQteParticipant == null || !host.ArchitectureReadQteParticipant.IsPreservingAssassinationDeathPose))
        {
            return;
        }

        global::GameArchitecture.MotionSource source;
        if (host.IsQTEControlled)
        {
            source = MotionSource.PairedActionAction;
        }
        else
        {
            if (host.IsDead)
            {
                source = MotionSource.Death;
            }
            else
            {
                if (mode == EnemyMovementMode.TraversalCodeDriven)
                {
                    source = MotionSource.Traversal;
                }
                else
                {
                    if (mode == EnemyMovementMode.ActionRootMotion || mode == EnemyMovementMode.FullRootMotion)
                    {
                        source = MotionSource.AttackRootMotion;
                    }
                    else
                    {
                        if (host.DoorwayTraverseMiddle)
                        {
                            source = MotionSource.Traversal;
                        }
                        else
                        {
                            source = MotionSource.NormalMovement;
                        }
                    }
                }
            }
        }

        if (controlToken.Valid && controlToken.Action == action && controlToken.Source == source && currentMode == mode)
        {
            return;
        }

        // 先作废旧凭证，再登记新来源；旧回调不能借同一模式复用旧授权。
        Revoke();
        currentMode = mode;
        controlToken = new MotionControlToken(action, source, ++handoffId);
    }

    /// <summary>作废当前运动凭证并清零本帧位移记录（组件停用或动作结束时调用）。</summary>
    internal void Revoke()
    {
        controlToken = default;
        latestActualDisplacement = Vector3.zero;
    }

    /// <summary>校验传入凭证是否仍与当前生效动作及交接编号匹配。</summary>
    public bool Valid(MotionControlToken token)
    {
        return isActiveAndEnabled && host != null && host.isActiveAndEnabled && (!host.IsDead || token.Source == MotionSource.Death || token.Source == MotionSource.PairedActionAction && host.ArchitectureReadQteParticipant != null && host.ArchitectureReadQteParticipant.IsPreservingAssassinationDeathPose) && token.Valid && controlToken.Valid && token.Action == controlToken.Action && token.Source == controlToken.Source && token.HandoffId == controlToken.HandoffId && host.actionCoordinator != null && token.Action == host.actionCoordinator.CurrentHandle;
    }

    /// <summary>凭有效凭证提交敌人最终位置与朝向（顿帧期间跳过，可选同步刚体并通知导航缓存刷新）。</summary>
    public bool CommitPose(MotionControlToken token, Vector3 positionValue, Quaternion orientation, bool synchronizeRigidbody = false)
    {
        if (!Valid(token))
        {
            return false;
        }

        if (host.knifeLocalHitStop != null && host.knifeLocalHitStop.IsHitStop)
        {
            return false;
        }

        latestActualDisplacement = positionValue - transform.position;
        if (synchronizeRigidbody && rigidbody != null)
        {
            rigidbody.position = positionValue;
            rigidbody.rotation = orientation;
        }

        if (!transform.position.Equals(positionValue) || !transform.rotation.Equals(orientation))
        {
            NavigationCollisionCache.MarkerPoseChange();
        }

        transform.SetPositionAndRotation(positionValue, orientation);
        return true;
    }

    /// <summary>凭有效凭证仅更新位置，保持当前旋转。</summary>
    public bool CommitPosition(MotionControlToken token, Vector3 position) => CommitPose(token, position, transform.rotation);

    /// <summary>凭有效凭证仅更新朝向，保持当前位置。</summary>
    public bool CommitOrientation(MotionControlToken token, Quaternion orientation) => CommitPose(token, transform.position, orientation);

    // 同步兼容桥仅供当前角色的原运动算法使用；跨帧流程必须保存并提交凭证。
    /// <summary>提交常规移动位置；处于代码驱动通行期时拒绝写入，常规/RootMotion 模式下会先执行可通行约束。</summary>
    internal bool CommitNormalPosition(Vector3 position)
    {
        MotionControlToken token = controlToken;
        if (currentMode == EnemyMovementMode.TraversalCodeDriven || !Valid(token))
        {
            return false;
        }

        if (token.Source == MotionSource.NormalMovement || token.Source == MotionSource.AttackRootMotion)
        {
            position = host.ConstrainSupportedEnemyMotion(position);
        }
        return CommitPosition(token, position);
    }

    /// <summary>提交常规转向；处于代码驱动通行期时拒绝写入。</summary>
    internal bool CommitNormalOrientation(Quaternion orientation) => currentMode != EnemyMovementMode.TraversalCodeDriven && CommitOrientation(controlToken, orientation);

    /// <summary>提交动作期位姿（例如攻击结束复位）；若当前授权属于通行期则拒绝写入。</summary>
    internal bool CommitActionPose(Vector3 position, Quaternion orientation) => controlToken.Source != MotionSource.Traversal && CommitPose(controlToken, position, orientation);
}
