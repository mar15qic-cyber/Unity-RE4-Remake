using UnityEngine;

/// <summary>
/// 爬行攻击动画事实通知器，只报告命中与结束时刻，
/// 不负责距离判断、伤害计算或智能状态转换。
/// </summary>
public class EnemyCrawlAttackStateSMB : StateMachineBehaviour
{
    private EnemyActionCoordinator actionCoordinator;
    private GameArchitecture.ActionHandle actionToken;
    [Header("通知时刻")]
    [Range(0.01f, 0.99f)]
    public float hitNormalizedTime = 0.55f;
    [Range(0.01f, 0.99f)]
    public float completeNormalizedTime = 0.95f;
    private bool hitNotified;
    private bool completeNotified;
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

        hitNotified = false;
        completeNotified = false;
    }

    /// <summary>实现基类的 OnStateUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    public override void OnStateUpdate(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        if (!hitNotified && stateInfo.normalizedTime >= hitNormalizedTime)
        {
            hitNotified = true;
            global::EnemyActionCoordinator receiverValue4 = actionCoordinator;
            bool? optionalValue5;
            if (!global::System.Object.ReferenceEquals(receiverValue4, null))
            {
                optionalValue5 = receiverValue4.ReceiveAnimationNotification(actionToken, EnemyAnimationMessageNames.AttackHit);
            }
            else
            {
                optionalValue5 = default;
            }
        }

        if (!completeNotified && stateInfo.normalizedTime >= completeNormalizedTime)
        {
            completeNotified = true;
            global::EnemyActionCoordinator receiverValue6 = actionCoordinator;
            bool? optionalValue7;
            if (!global::System.Object.ReferenceEquals(receiverValue6, null))
            {
                optionalValue7 = receiverValue6.ReceiveAnimationNotification(actionToken, EnemyAnimationMessageNames.AttackComplete);
            }
            else
            {
                optionalValue7 = default;
            }
        }
    }

    /// <summary>实现基类的 OnStateExit 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    /// <param name="stateInfo">中文含义：当前动画状态信息。</param>
    public override void OnStateExit(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        global::EnemyActionCoordinator receiverValue8 = actionCoordinator;
        bool? optionalValue9;
        if (!global::System.Object.ReferenceEquals(receiverValue8, null))
        {
            optionalValue9 = receiverValue8.NotifyCrawlAttackStateExited(actionToken);
        }
        else
        {
            optionalValue9 = default;
        }
    }
}
