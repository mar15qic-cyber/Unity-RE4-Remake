using UnityEngine;

/// <summary>
/// 敌人硬直体术窗口通知器。
/// 当前体术窗口由参与器运行时读取腿部受击状态开放，本行为保留给后续需要直接挂状态时使用。
/// </summary>
public class EnemyBodyTechniqueOpportunitySMB : StateMachineBehaviour
{
    /// <summary>零为右侧切入踢，一为旋转钩踢。</summary>
    [Header("体术配置")]
    [Tooltip("零为右侧切入踢，一为旋转钩踢。")]
    public int techniqueIndex;
    [Header("窗口时间")]
    [Range(0.05f, 0.95f)]
    public float openNormalizedTime = 0.42f;
    [Range(0.05f, 1f)]
    public float closeNormalizedTime = 0.78f;
    [Min(0.05f)]
    public float minimumWindowDuration = 0.35f;
    private bool opened;
    private bool closed;
    /// <summary>实现基类的 OnStateEnter 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    /// <param name="stateInfo">中文含义：当前动画状态信息。</param>
    public override void OnStateEnter(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        opened = false;
        closed = false;
    }

    /// <summary>实现基类的 OnStateUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    public override void OnStateUpdate(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        if (animator == null)
        {
            return;
        }

        if (!opened && stateInfo.normalizedTime >= openNormalizedTime)
        {
            opened = true;
            VillagerQTEParticipant participant = animator.GetComponent<VillagerQTEParticipant>();
            if (participant != null)
            {
                participant.OpenBodyTechniqueOpportunity(techniqueIndex, minimumWindowDuration);
            }
        }

        if (!closed && stateInfo.normalizedTime >= closeNormalizedTime)
        {
            closed = true;
            VillagerQTEParticipant participant = animator.GetComponent<VillagerQTEParticipant>();
            if (participant != null)
            {
                participant.CloseBodyTechniqueOpportunity();
            }
        }
    }

    /// <summary>实现基类的 OnStateExit 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    /// <param name="stateInfo">中文含义：当前动画状态信息。</param>
    public override void OnStateExit(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        VillagerQTEParticipant participant;
        if (animator != null)
        {
            participant = animator.GetComponent<VillagerQTEParticipant>();
        }
        else
        {
            participant = null;
        }

        if (participant != null)
        {
            participant.CloseBodyTechniqueOpportunity();
        }
    }
}
