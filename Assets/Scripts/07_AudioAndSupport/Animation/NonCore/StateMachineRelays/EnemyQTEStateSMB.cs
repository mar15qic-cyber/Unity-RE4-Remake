using System;
using UnityEngine;

/// <summary>
/// 敌人快速反应事件状态通知器，只发送带进入序号的动画通知。
/// </summary>
public class EnemyQTEStateSMB : StateMachineBehaviour
{
    [Header("动作")]
    public EnemyQTEAction action = EnemyQTEAction.Enter;
    [Header("通知时刻")]
    [Range(0.01f, 0.99f)]
    public float completeNormalizedTime = 0.9f;
    private static int globalEntrySequence;
    private int entrySequence;
    private bool hasCompleted;
    /// <summary>动作进入时的通知回调。</summary>
    public static event Action<Animator, EnemyQTEAction, int> OnActionEntered;
    /// <summary>动作完成时的通知回调。</summary>
    public static event Action<Animator, EnemyQTEAction, int> OnActionCompleted;
    /// <summary>动作中断时的通知回调。</summary>
    public static event Action<Animator, EnemyQTEAction, int> OnActionInterrupted;
    /// <summary>动作退出时的通知回调。</summary>
    public static event Action<Animator, EnemyQTEAction, int, bool> OnActionExited;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetEvents()
    {
        globalEntrySequence = 0;
        OnActionEntered = null;
        OnActionCompleted = null;
        OnActionInterrupted = null;
        OnActionExited = null;
    }

    /// <summary>实现基类的 OnStateEnter 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    /// <param name="stateInfo">中文含义：当前动画状态信息。</param>
    public override void OnStateEnter(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        hasCompleted = false;
        entrySequence = ++globalEntrySequence;
        global::System.Action<global::UnityEngine.Animator, global::EnemyQTEAction, int> receiverValue1 = OnActionEntered;
        if (!global::System.Object.ReferenceEquals(receiverValue1, null))
        {
            receiverValue1.Invoke(animator, action, entrySequence);
        }
    }

    /// <summary>实现基类的 OnStateUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    public override void OnStateUpdate(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        if (hasCompleted || stateInfo.normalizedTime < completeNormalizedTime)
        {
            return;
        }

        hasCompleted = true;
        global::System.Action<global::UnityEngine.Animator, global::EnemyQTEAction, int> receiverValue2 = OnActionCompleted;
        if (!global::System.Object.ReferenceEquals(receiverValue2, null))
        {
            receiverValue2.Invoke(animator, action, entrySequence);
        }
    }

    /// <summary>实现基类的 OnStateExit 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    /// <param name="stateInfo">中文含义：当前动画状态信息。</param>
    public override void OnStateExit(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        if (!hasCompleted)
        {
            global::System.Action<global::UnityEngine.Animator, global::EnemyQTEAction, int> receiverValue3 = OnActionInterrupted;
            if (!global::System.Object.ReferenceEquals(receiverValue3, null))
            {
                receiverValue3.Invoke(animator, action, entrySequence);
            }
        }

        global::System.Action<global::UnityEngine.Animator, global::EnemyQTEAction, int, bool> receiverValue4 = OnActionExited;
        if (!global::System.Object.ReferenceEquals(receiverValue4, null))
        {
            receiverValue4.Invoke(animator, action, entrySequence, hasCompleted);
        }
    }
}
