using UnityEngine;
using System;

/// <summary>
/// 近战命中窗口通知器。
/// 只报告动画已经到达命中帧，不处理伤害、目标选择或动画参数。
/// </summary>
public class MeleeDamageSMB : StateMachineBehaviour
{
    /// <summary>必须与同一状态上的全身动作类型一致。</summary>
    [Header("动作")]
    [Tooltip("必须与同一状态上的全身动作类型一致")]
    public FullBodyActionType actionType = FullBodyActionType.KnifeQuickAttack;
    /// <summary>标准化时间达到此值时发送一次命中窗口通知。</summary>
    [Header("命中时刻")]
    [Tooltip("标准化时间达到此值时发送一次命中窗口通知")]
    [Range(0.05f, 0.95f)]
    public float hitNormalizedTime = 0.4f;
    private bool hitSent;
    /// <summary>命中窗口时的通知回调。</summary>
    public static event Action<Animator, FullBodyActionType> OnHitWindow;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetEvents()
    {
        OnHitWindow = null;
    }

    /// <summary>实现基类的 OnStateEnter 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    /// <param name="stateInfo">中文含义：当前动画状态信息。</param>
    public override void OnStateEnter(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        hitSent = false;
    }

    /// <summary>实现基类的 OnStateUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    public override void OnStateUpdate(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        if (hitSent || stateInfo.normalizedTime < hitNormalizedTime)
        {
            return;
        }

        hitSent = true;
        global::System.Action<global::UnityEngine.Animator, global::FullBodyActionType> receiverValue1 = OnHitWindow;
        if (!global::System.Object.ReferenceEquals(receiverValue1, null))
        {
            receiverValue1.Invoke(animator, actionType);
        }
    }
}
