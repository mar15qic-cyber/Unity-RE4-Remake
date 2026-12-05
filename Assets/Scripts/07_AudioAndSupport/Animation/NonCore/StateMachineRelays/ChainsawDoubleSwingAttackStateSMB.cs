using UnityEngine;

/// <summary>
/// 电锯双挥攻击的双命中窗口通知器。
/// 每一挥仅发送一次独立命中通知，避免第一挥被第二挥覆盖。
/// </summary>
public class ChainsawDoubleSwingAttackStateSMB : StateMachineBehaviour
{
    private EnemyActionCoordinator actionCoordinator;
    private GameArchitecture.ActionHandle actionToken;
    [Header("命中时刻")]
    [Range(0.01f, 0.99f)]
    public float firstHitNormalizedTime = 0.3f;
    [Range(0.01f, 0.99f)]
    public float secondHitNormalizedTime = 0.7f;
    [Range(0.01f, 0.99f)]
    public float completeNormalizedTime = 0.93f;
    private bool firstHitSent;
    private bool secondHitSent;
    private bool completeSent;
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

        firstHitSent = false;
        secondHitSent = false;
        completeSent = false;
        animator.gameObject.SendMessage(EnemyAnimationMessageNames.ChainsawAttackAudioEnter, SendMessageOptions.DontRequireReceiver);
    }

    /// <summary>实现基类的 OnStateUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    public override void OnStateUpdate(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        if (!firstHitSent && stateInfo.normalizedTime >= firstHitNormalizedTime)
        {
            firstHitSent = true;
            global::EnemyActionCoordinator receiverValue4 = actionCoordinator;
            bool? optionalValue5;
            if (!global::System.Object.ReferenceEquals(receiverValue4, null))
            {
                optionalValue5 = receiverValue4.ReceiveAnimationNotification(actionToken, "OnAttackFirstHit");
            }
            else
            {
                optionalValue5 = default;
            }
        }

        if (!secondHitSent && stateInfo.normalizedTime >= secondHitNormalizedTime)
        {
            secondHitSent = true;
            global::EnemyActionCoordinator receiverValue6 = actionCoordinator;
            bool? optionalValue7;
            if (!global::System.Object.ReferenceEquals(receiverValue6, null))
            {
                optionalValue7 = receiverValue6.ReceiveAnimationNotification(actionToken, "OnAttackSecondHit");
            }
            else
            {
                optionalValue7 = default;
            }
        }

        if (!completeSent && stateInfo.normalizedTime >= completeNormalizedTime)
        {
            completeSent = true;
            global::EnemyActionCoordinator receiverValue8 = actionCoordinator;
            bool? optionalValue9;
            if (!global::System.Object.ReferenceEquals(receiverValue8, null))
            {
                optionalValue9 = receiverValue8.ReceiveAnimationNotification(actionToken, EnemyAnimationMessageNames.AttackComplete);
            }
            else
            {
                optionalValue9 = default;
            }
        }
    }

    /// <summary>实现基类的 OnStateExit 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    /// <param name="stateInfo">中文含义：当前动画状态信息。</param>
    public override void OnStateExit(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        animator.gameObject.SendMessage(EnemyAnimationMessageNames.ChainsawActionAudioExit, SendMessageOptions.DontRequireReceiver);
    }
}
