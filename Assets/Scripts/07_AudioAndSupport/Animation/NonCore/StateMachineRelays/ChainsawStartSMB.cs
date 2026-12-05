using UnityEngine;

/// <summary>
/// 启动电锯完成通知。在 PullStart 动画接近结束时通知 ChainsawManAnimationBridge。
/// </summary>
public class ChainsawStartSMB : StateMachineBehaviour
{
    [Range(0.01f, 0.99f)]
    public float completeNormalizedTime = 0.95f;
    private bool completeSent;
    /// <summary>实现基类的 OnStateEnter 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    /// <param name="stateInfo">中文含义：当前动画状态信息。</param>
    public override void OnStateEnter(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        completeSent = false;
    }

    /// <summary>实现基类的 OnStateUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    public override void OnStateUpdate(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        if (!completeSent && stateInfo.normalizedTime >= completeNormalizedTime)
        {
            completeSent = true;
            animator.gameObject.SendMessage(EnemyAnimationMessageNames.ChainsawStartComplete, SendMessageOptions.DontRequireReceiver);
        }
    }
}
