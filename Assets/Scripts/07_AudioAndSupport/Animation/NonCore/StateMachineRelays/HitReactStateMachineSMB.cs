using UnityEngine;
using UnityEngine.Animations;

/// <summary>
/// 受击状态机行为：仅报告 HitReact 子状态机的退出事实。
/// 不修改任何动画参数、图层权重或业务状态。
/// 挂载到 HitReact 子状态机上，通过 OnStateMachineExit 通知 VillagerController
/// 受击状态机已经真正退出，而非仅靠动画事件判断完成。
/// </summary>
public class HitReactStateMachineSMB : StateMachineBehaviour
{
    private EnemyActionCoordinator actionCoordinator;
    private GameArchitecture.ActionHandle actionToken;
    /// <summary>实现基类的 OnStateMachineEnter 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    /// <param name="stateMachinePathHash">中文含义：状态机路径哈希编号。</param>
    /// <param name="controller">中文含义：当前可播放动画控制器。</param>
    public override void OnStateMachineEnter(Animator animator, int stateMachinePathHash, AnimatorControllerPlayable controller)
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

    /// <summary>实现基类的 OnStateMachineExit 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    /// <param name="stateMachinePathHash">中文含义：状态机路径哈希编号。</param>
    /// <param name="controller">中文含义：当前可播放动画控制器。</param>
    public override void OnStateMachineExit(Animator animator, int stateMachinePathHash, AnimatorControllerPlayable controller)
    {
        global::EnemyActionCoordinator receiverValue4 = actionCoordinator;
        bool? optionalValue5;
        if (!global::System.Object.ReferenceEquals(receiverValue4, null))
        {
            optionalValue5 = receiverValue4.NotifyHitStateMachineExited(actionToken);
        }
        else
        {
            optionalValue5 = default;
        }
    }
}
