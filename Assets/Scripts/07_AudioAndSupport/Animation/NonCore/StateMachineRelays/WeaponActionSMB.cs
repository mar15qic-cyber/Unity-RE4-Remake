using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 武器动作类型枚举，用于序列化配置。
/// </summary>
public enum WeaponActionType
{
    /// <summary>无动作</summary>
    None = 0,
    /// <summary>换弹</summary>
    Reload = 1,
    /// <summary>收起</summary>
    Holster = 2,
    /// <summary>拔出</summary>
    Equip = 3,
    /// <summary>小刀拔出</summary>
    KnifeTake = 4,
    /// <summary>小刀收回</summary>
    KnifeHide = 5,
    Throw = 6
}

/// <summary>
/// 武器动作状态行为。
/// 负责发送动作进入、进度、语义时间标记、完成、中断和退出通知，
/// 不修改任何 Animator 参数、图层权重或业务状态。
/// </summary>
public class WeaponActionSMB : StateMachineBehaviour
{
    private const int MaxLoopsPerUpdateGuard = 32;

    /// <summary>当前状态对应的武器动作类型，不通过状态名判断。</summary>
    [Header("动作类型")]
    [Tooltip("当前状态对应的武器动作类型，不通过状态名判断")]
    public WeaponActionType actionType = WeaponActionType.Reload;

    /// <summary>标准化时间达到此值时发送正常完成通知。</summary>
    [Header("通知时刻")]
    [Tooltip("标准化时间达到此值时发送正常完成通知")]
    [Range(0.1f, 0.999f)]
    public float completeNormalizedTime = 0.9f;

    [Tooltip("逐发装填循环保留累计圈数，供跨循环的插弹标记去重")]
    public bool reportUnwrappedProgress;

    [Header("语义标记")]
    [Tooltip("开启后由本状态的 markers 列表负责动作语义节点（不再触发旧版通用归一化回退）")]
    public bool useConfiguredMarkers;

    [Tooltip("按源帧或归一化时间声明的关键语义节点列表")]
    public WeaponActionTimelineMarker[] markers;

    [SerializeField]
    private bool hasCompleted;

    private readonly struct ScheduledMarkerDispatch
    {
        public readonly float triggerProgress;
        public readonly int markerIndex;
        public readonly WeaponActionTimelineMarkerKind markerKind;
        public readonly WeaponActionMarkerFilter weaponFilter;

        public ScheduledMarkerDispatch(
            float triggerProgress,
            int markerIndex,
            WeaponActionTimelineMarkerKind markerKind,
            WeaponActionMarkerFilter weaponFilter)
        {
            this.triggerProgress = triggerProgress;
            this.markerIndex = markerIndex;
            this.markerKind = markerKind;
            this.weaponFilter = weaponFilter;
        }
    }

    private static int globalEntrySequence;
    private static readonly Dictionary<int, bool> ActiveEntryUsesConfiguredMarkers = new Dictionary<int, bool>();
    private int entrySequence;
    private int[] markerFiredCounts;
    private readonly List<ScheduledMarkerDispatch> pendingDispatches = new List<ScheduledMarkerDispatch>();

    // ================================================================
    // 通知事件（全部携带 Animator、动作类型、进入序号）
    // ================================================================
    /// <summary>状态进入通知</summary>
    public static event Action<Animator, WeaponActionType, int> OnActionEntered;
    /// <summary>动作完成通知（标准化时间达到阈值）</summary>
    public static event Action<Animator, WeaponActionType, int> OnActionCompleted;
    /// <summary>动作进度通知，用于不依赖固定秒数的视觉时序</summary>
    public static event Action<Animator, WeaponActionType, int, float> OnActionProgress;
    /// <summary>语义时间标记通知（由状态机配置的 markers 在到达关键时刻时派发）</summary>
    public static event Action<Animator, WeaponActionType, int, WeaponActionTimelineMarkerKind, WeaponActionMarkerFilter> OnActionMarker;
    /// <summary>动作中断通知（未正常完成就退出）</summary>
    public static event Action<Animator, WeaponActionType, int> OnActionInterrupted;
    /// <summary>状态退出通知（无论正常完成还是中断都发送）</summary>
    public static event Action<Animator, WeaponActionType, int, bool> OnActionExited;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetEvents()
    {
        globalEntrySequence = 0;
        ActiveEntryUsesConfiguredMarkers.Clear();
        OnActionEntered = null;
        OnActionCompleted = null;
        OnActionProgress = null;
        OnActionMarker = null;
        OnActionInterrupted = null;
        OnActionExited = null;
    }

    /// <summary>
    /// 查询指定进入序号对应的状态是否启用了状态机内嵌语义标记配置。
    /// </summary>
    public static bool UsesConfiguredMarkersForEntry(int seq)
    {
        if (ActiveEntryUsesConfiguredMarkers.TryGetValue(seq, out bool configured))
        {
            return configured;
        }

        return false;
    }

    public override void OnStateEnter(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        hasCompleted = false;
        entrySequence = ++globalEntrySequence;
        ActiveEntryUsesConfiguredMarkers[entrySequence] = useConfiguredMarkers;
        ResetMarkerFiredCounts();

        Action<Animator, WeaponActionType, int> enterHandler = OnActionEntered;
        if (enterHandler != null)
        {
            enterHandler.Invoke(animator, actionType, entrySequence);
        }
    }

    public override void OnStateUpdate(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        float progress = stateInfo.normalizedTime;
        if (!reportUnwrappedProgress)
        {
            progress = Mathf.Clamp01(progress);
        }

        Action<Animator, WeaponActionType, int, float> progressHandler = OnActionProgress;
        if (progressHandler != null)
        {
            progressHandler.Invoke(animator, actionType, entrySequence, progress);
        }

        EvaluateAndDispatchMarkers(animator, progress);

        if (hasCompleted)
        {
            return;
        }

        if (stateInfo.normalizedTime >= completeNormalizedTime)
        {
            hasCompleted = true;
            Action<Animator, WeaponActionType, int> completeHandler = OnActionCompleted;
            if (completeHandler != null)
            {
                completeHandler.Invoke(animator, actionType, entrySequence);
            }
        }
    }

    public override void OnStateExit(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        if (!hasCompleted)
        {
            Action<Animator, WeaponActionType, int> interruptHandler = OnActionInterrupted;
            if (interruptHandler != null)
            {
                interruptHandler.Invoke(animator, actionType, entrySequence);
            }
        }

        Action<Animator, WeaponActionType, int, bool> exitHandler = OnActionExited;
        if (exitHandler != null)
        {
            exitHandler.Invoke(animator, actionType, entrySequence, hasCompleted);
        }

        ActiveEntryUsesConfiguredMarkers.Remove(entrySequence);
    }

    private void ResetMarkerFiredCounts()
    {
        if (markers == null || markers.Length == 0)
        {
            markerFiredCounts = null;
            return;
        }

        if (markerFiredCounts == null || markerFiredCounts.Length != markers.Length)
        {
            markerFiredCounts = new int[markers.Length];
        }
        else
        {
            Array.Clear(markerFiredCounts, 0, markerFiredCounts.Length);
        }
    }

    private void EvaluateAndDispatchMarkers(Animator animator, float progress)
    {
        if (!useConfiguredMarkers || markers == null || markers.Length == 0)
        {
            return;
        }

        if (markerFiredCounts == null || markerFiredCounts.Length != markers.Length)
        {
            ResetMarkerFiredCounts();
        }

        pendingDispatches.Clear();
        for (int i = 0; i < markers.Length; i++)
        {
            WeaponActionTimelineMarker marker = markers[i];
            if (!marker.repeatPerLoop)
            {
                if (markerFiredCounts[i] == 0 && marker.IsReached(progress, 0))
                {
                    markerFiredCounts[i] = 1;
                    pendingDispatches.Add(new ScheduledMarkerDispatch(
                        marker.GetTriggerProgress(0),
                        i,
                        marker.markerKind,
                        marker.weaponFilter));
                }
            }
            else
            {
                int guard = 0;
                while (guard < MaxLoopsPerUpdateGuard && marker.IsReached(progress, markerFiredCounts[i]))
                {
                    int loopIndex = markerFiredCounts[i];
                    markerFiredCounts[i] = loopIndex + 1;
                    guard++;
                    pendingDispatches.Add(new ScheduledMarkerDispatch(
                        marker.GetTriggerProgress(loopIndex),
                        i,
                        marker.markerKind,
                        marker.weaponFilter));
                }
            }
        }

        if (pendingDispatches.Count == 0)
        {
            return;
        }

        if (pendingDispatches.Count > 1)
        {
            pendingDispatches.Sort(CompareScheduledMarkerDispatch);
        }

        Action<Animator, WeaponActionType, int, WeaponActionTimelineMarkerKind, WeaponActionMarkerFilter> markerHandler = OnActionMarker;
        if (markerHandler == null)
        {
            return;
        }

        for (int i = 0; i < pendingDispatches.Count; i++)
        {
            ScheduledMarkerDispatch dispatch = pendingDispatches[i];
            markerHandler.Invoke(animator, actionType, entrySequence, dispatch.markerKind, dispatch.weaponFilter);
        }
    }

    private static int CompareScheduledMarkerDispatch(ScheduledMarkerDispatch left, ScheduledMarkerDispatch right)
    {
        int timeComparison = left.triggerProgress.CompareTo(right.triggerProgress);
        if (timeComparison != 0)
        {
            return timeComparison;
        }

        return left.markerIndex.CompareTo(right.markerIndex);
    }
}
