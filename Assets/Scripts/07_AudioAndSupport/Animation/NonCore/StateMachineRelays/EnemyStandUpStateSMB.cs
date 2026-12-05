using UnityEngine;

/// <summary>
/// 起身状态行为：仅报告 CrawlToStand 状态的退出事实。
/// 不修改任何动画参数或业务状态。
/// 挂载到 CrawlToStand 状态上，通过 OnStateExit 通知 VillagerController
/// 起身动画状态已经真正退出。
/// </summary>
public class EnemyStandUpStateSMB : StateMachineBehaviour
{
    private EnemyActionCoordinator actionCoordinator;
    private GameArchitecture.ActionHandle actionToken;
    /// <summary>实现基类的 OnStateEnter 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    /// <param name="stateInfo">中文含义：当前动画状态信息。</param>
    public override void OnStateEnter(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        global::VillagerController receiverValue1 = animator.GetComponent<VillagerController>();
        if (!global::System.Object.ReferenceEquals(receiverValue1, null))
        {
            actionCoordinator = receiverValue1.actionCoordinator;
        }
        else
        {
            actionCoordinator = default;
        }

        if (actionCoordinator != null)
        {
            actionToken = actionCoordinator.CurrentHandle;
        }
        else
        {
            actionToken = default;
        }
    }

    /// <summary>实现基类的 OnStateExit 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    /// <param name="stateInfo">中文含义：当前动画状态信息。</param>
    public override void OnStateExit(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        global::EnemyActionCoordinator receiverValue4 = actionCoordinator;
        bool? optionalValue5;
        if (!global::System.Object.ReferenceEquals(receiverValue4, null))
        {
            optionalValue5 = receiverValue4.NotifyStandUpStateExited(actionToken);
        }
        else
        {
            optionalValue5 = default;
        }
    }
}
