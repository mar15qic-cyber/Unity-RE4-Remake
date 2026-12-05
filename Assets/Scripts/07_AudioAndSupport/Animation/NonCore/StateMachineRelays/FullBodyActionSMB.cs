using UnityEngine;
using System;

/// <summary>
/// 全身动作类型枚举，用于序列化配置。
/// </summary>
public enum FullBodyActionType
{
    /// <summary>无动作</summary>
    None = 0,
    /// <summary>受击</summary>
    Hit = 1,
    /// <summary>死亡</summary>
    Death = 2,
    /// <summary>正面抓取进入</summary>
    QTEEnter = 3,
    /// <summary>正面抓取挣扎保持</summary>
    QTEHold = 4,
    /// <summary>成功推开</summary>
    QTESuccess = 5,
    /// <summary>失败咬颈</summary>
    QTEFail = 6,
    /// <summary>小刀拔出起手</summary>
    KnifeTake = 7,
    /// <summary>保留编号：旧小刀拔出衔接，正式状态机不再使用</summary>
    ReservedKnifeEquip = 8,
    /// <summary>小刀收回</summary>
    KnifeHide = 9,
    /// <summary>小刀快速攻击</summary>
    KnifeQuickAttack = 10,
    /// <summary>小刀普通攻击第一段</summary>
    KnifeAttack04 = 11,
    /// <summary>小刀普通攻击第二段</summary>
    KnifeAttack02 = 12,
    /// <summary>快速反应事件右侧切入踢</summary>
    QTERightCutKick = 13,
    /// <summary>快速反应事件旋转钩踢</summary>
    QTESpinningHookKick = 14,
    /// <summary>小刀瞬时弹反</summary>
    KnifeParry = 15,
    /// <summary>从窗口普通爬越</summary>
    WindowClimbThrough = 16,
    /// <summary>窗口自动下落循环</summary>
    WindowDropFall = 17,
    /// <summary>窗口自动下落落地</summary>
    WindowDropLand = 18,
    WoodenBoxKick = 19,
    WoodenBoxStomp = 20,
    WoodenBoxElbow = 21,
    WoodenBoxPistolElbow = 22,
    VillageGateOpen = 23,
    ItemPickup = 24,
    LadderPush = 25,
    LadderTraversal = 26,
    CabinetPush = 27,
    TrapCatch = 28,
    TrapEscape = 29,
    EnvironmentalFall = 30,
    DoorBrace = 31
}

internal static class MeleeActionKinds
{
    internal static bool IsWoodenBox(FullBodyActionType action)
    {
        return action is FullBodyActionType.WoodenBoxKick or FullBodyActionType.WoodenBoxStomp
            or FullBodyActionType.WoodenBoxElbow or FullBodyActionType.WoodenBoxPistolElbow;
    }

    internal static bool IsEnemyKick(FullBodyActionType action)
    {
        return action is FullBodyActionType.QTERightCutKick or FullBodyActionType.QTESpinningHookKick;
    }

    internal static int EnemyKickFrames(FullBodyActionType action)
    {
        if (action == FullBodyActionType.QTESpinningHookKick)
        {
            return 137;
        }
        return 135;
    }

    internal static float EnemyKickContactTime(FullBodyActionType action)
    {
        if (action == FullBodyActionType.QTESpinningHookKick)
        {
            return 58f / EnemyKickFrames(action);
        }
        return 57f / EnemyKickFrames(action);
    }
}

/// <summary>
/// 全身动作状态行为。
/// 只负责发送动作进入、完成、中断和退出通知，不修改任何参数、图层权重或业务状态。
/// 挂载到全身动作层需要完成握手的动作状态。
/// 死亡状态用完成通知结束死亡流程，但不会恢复或退出该状态。
/// </summary>
public class FullBodyActionSMB : StateMachineBehaviour
{
    /// <summary>当前状态对应的全身动作类型，不通过状态名判断。</summary>
    [Header("动作类型")]
    [Tooltip("当前状态对应的全身动作类型，不通过状态名判断")]
    public FullBodyActionType actionType = FullBodyActionType.Hit;
    /// <summary>标准化时间达到此值时发送正常完成通知。</summary>
    [Header("通知时刻")]
    [Tooltip("标准化时间达到此值时发送正常完成通知")]
    [Range(0.1f, 1f)]
    public float completeNormalizedTime = 0.9f;
    /// <summary>是否关闭时由业务代码主动推进（下落/落地等循环或预测状态）。开启后达到完成阈值时自动发送完成通知；关闭时由业务代码主动推进（下落/落地等循环或预测状态）。</summary>
    [Header("自动完成")]
    [Tooltip("开启后达到完成阈值时自动发送完成通知；关闭时由业务代码主动推进（下落/落地等循环或预测状态）")]
    public bool autoComplete = true;
    [SerializeField]
    private bool hasCompleted;
    /// <summary>全局递增的状态进入序号</summary>
    private static int globalEntrySequence;
    /// <summary>本次进入的序号</summary>
    private int entrySequence;
    // ================================================================
    // 通知事件（全部携带 Animator、动作类型、进入序号）
    // ================================================================
    /// <summary>状态进入通知</summary>
    public static event Action<Animator, FullBodyActionType, int> OnActionEntered;
    /// <summary>动作完成通知（标准化时间达到阈值）</summary>
    public static event Action<Animator, FullBodyActionType, int> OnActionCompleted;
    /// <summary>动作中断通知（未正常完成就退出）</summary>
    public static event Action<Animator, FullBodyActionType, int> OnActionInterrupted;
    /// <summary>状态退出通知（无论正常完成还是中断都发送）</summary>
    public static event Action<Animator, FullBodyActionType, int, bool> OnActionExited;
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
    private float nativeHitExitSeconds;
    private readonly System.Collections.Generic.List<AnimatorClipInfo> hitClips = new();

    public override void OnStateEnter(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        nativeHitExitSeconds = 0f;
        if (actionType == FullBodyActionType.Hit)
        {
            animator.GetCurrentAnimatorClipInfo(layerIndex, hitClips);
            for (int index = 0; index < hitClips.Count; index++)
            {
                AnimatorClipInfo item = hitClips[index];
                if (item.weight < 0.5f || item.clip == null)
                {
                    continue;
                }
                nativeHitExitSeconds = LeonHitAnimationTimingConfig.ResolveVisualExitSeconds(item.clip.name, item.clip.length);
            }
        }
        hasCompleted = false;
        entrySequence = ++globalEntrySequence;
        global::System.Action<global::UnityEngine.Animator, global::FullBodyActionType, int> receiverValue1 = OnActionEntered;
        if (!global::System.Object.ReferenceEquals(receiverValue1, null))
        {
            receiverValue1.Invoke(animator, actionType, entrySequence);
        }
    }

    /// <summary>实现基类的 OnStateUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    public override void OnStateUpdate(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        if (hasCompleted || !autoComplete)
        {
            return;
        }

        float completionTime = completeNormalizedTime;
        if (actionType == FullBodyActionType.Hit && nativeHitExitSeconds > 0f && stateInfo.length > 0f)
        {
            completionTime = nativeHitExitSeconds / stateInfo.length;
        }
        if (actionType == FullBodyActionType.Death)
        {
            completionTime = Mathf.Max(completionTime, 1f);
        }

        if (stateInfo.normalizedTime >= completionTime)
        {
            hasCompleted = true;
            global::System.Action<global::UnityEngine.Animator, global::FullBodyActionType, int> receiverValue2 = OnActionCompleted;
            if (!global::System.Object.ReferenceEquals(receiverValue2, null))
            {
                receiverValue2.Invoke(animator, actionType, entrySequence);
            }
        }
    }

    /// <summary>实现基类的 OnStateExit 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    /// <param name="stateInfo">中文含义：当前动画状态信息。</param>
    public override void OnStateExit(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        if (!hasCompleted)
        {
            global::System.Action<global::UnityEngine.Animator, global::FullBodyActionType, int> receiverValue3 = OnActionInterrupted;
            if (!global::System.Object.ReferenceEquals(receiverValue3, null))
            {
                receiverValue3.Invoke(animator, actionType, entrySequence);
            }
        }

        global::System.Action<global::UnityEngine.Animator, global::FullBodyActionType, int, bool> receiverValue4 = OnActionExited;
        if (!global::System.Object.ReferenceEquals(receiverValue4, null))
        {
            receiverValue4.Invoke(animator, actionType, entrySequence, hasCompleted);
        }
    }
}
