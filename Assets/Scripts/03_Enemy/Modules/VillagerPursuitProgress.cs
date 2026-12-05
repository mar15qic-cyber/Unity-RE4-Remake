using System;
using UnityEngine;

/// <summary>
/// 追击停滞检测的恢复动作类型。
/// </summary>
internal enum VillagerPursuitRecoveryAction
{
    None = 0,
    RecoverIncompleteArrival = 1,
    RefreshChasePath = 2
}

/// <summary>
/// 追击停滞检测调参快照，由宿主按当前序列化配置传入。
/// </summary>
internal readonly struct VillagerPursuitProgressSettings
{
    internal readonly float ProgressTimeout;
    internal readonly float ProgressDistance;
    internal readonly float RecoveryInterval;

    internal VillagerPursuitProgressSettings(float progressTimeout, float progressDistance, float recoveryInterval)
    {
        ProgressTimeout = progressTimeout;
        ProgressDistance = progressDistance;
        RecoveryInterval = recoveryInterval;
    }
}

/// <summary>
/// 追击停滞检测单帧输入快照，由宿主采集后提交给进度模块求值。
/// </summary>
internal readonly struct VillagerPursuitProgressSample
{
    internal readonly bool InPlaceIntimidation;
    internal readonly bool ExpectsMovement;
    internal readonly Vector3 Position;
    internal readonly Vector3 Destination;
    internal readonly float RemainingDistance;
    internal readonly float DestinationChangeThreshold;
    internal readonly bool HasValidPath;
    internal readonly bool HasIncompletePursuitArrival;
    internal readonly float DeltaTime;
    internal readonly float CurrentTime;

    internal VillagerPursuitProgressSample(
        bool inPlaceIntimidation,
        bool expectsMovement,
        Vector3 position,
        Vector3 destination,
        float remainingDistance,
        float destinationChangeThreshold,
        bool hasValidPath,
        bool hasIncompletePursuitArrival,
        float deltaTime,
        float currentTime)
    {
        InPlaceIntimidation = inPlaceIntimidation;
        ExpectsMovement = expectsMovement;
        Position = position;
        Destination = destination;
        RemainingDistance = remainingDistance;
        DestinationChangeThreshold = destinationChangeThreshold;
        HasValidPath = hasValidPath;
        HasIncompletePursuitArrival = hasIncompletePursuitArrival;
        DeltaTime = deltaTime;
        CurrentTime = currentTime;
    }
}

/// <summary>
/// 村民追击停滞检测与路径恢复决策模块。
/// 独占追击进度锚点、无进度计时、恢复冷却与尝试计数；不持有宿主引用，不直接修改根位姿或寻路状态。
/// </summary>
internal sealed class VillagerPursuitProgress
{
    private Vector3 progressPosition;
    private float noProgressDuration;
    private float nextRecoveryTime;
    private bool initialized;
    private int recoveryAttempts;
    private float bestRemainingDistance;
    private Vector3 progressDestination;

    /// <summary>当前连续无进展停滞时长，供人群拥堵判断只读消费。</summary>
    internal float NoProgressDuration
    {
        get { return noProgressDuration; }
    }

    /// <summary>当前是否已完成追击锚点初始化。</summary>
    internal bool IsInitialized
    {
        get { return initialized; }
    }

    /// <summary>当前连续停滞期间已执行的恢复尝试计数。</summary>
    internal int RecoveryAttempts
    {
        get { return recoveryAttempts; }
    }

    /// <summary>下一次允许执行路径恢复的时间戳。</summary>
    internal float NextRecoveryTime
    {
        get { return nextRecoveryTime; }
    }

    /// <summary>上一次记录的追击进度位置锚点。</summary>
    internal Vector3 ProgressPosition
    {
        get { return progressPosition; }
    }

    /// <summary>上一次记录的追击目标锚点。</summary>
    internal Vector3 ProgressDestination
    {
        get { return progressDestination; }
    }

    /// <summary>上一次记录的最佳剩余距离。</summary>
    internal float BestRemainingDistance
    {
        get { return bestRemainingDistance; }
    }

    /// <summary>
    /// 基于宿主采样的当前状态求值，决定维持现状、处理未完整到达或发起追击路径刷新。
    /// 瓶颈查询与平台出口净空查询均仅在对应分支确实需要时惰性求值。
    /// </summary>
    internal VillagerPursuitRecoveryAction Evaluate(
        in VillagerPursuitProgressSample sample,
        in VillagerPursuitProgressSettings settings,
        Func<bool> isInsideBottleneckQuery,
        Func<bool> isWaitingPlatformExitQuery)
    {
        if (sample.InPlaceIntimidation)
        {
            initialized = false;
            return VillagerPursuitRecoveryAction.None;
        }

        if (!sample.ExpectsMovement)
        {
            initialized = false;
            noProgressDuration = 0f;
            recoveryAttempts = 0;
            return VillagerPursuitRecoveryAction.None;
        }

        if (!initialized)
        {
            initialized = true;
            progressPosition = sample.Position;
            bestRemainingDistance = sample.RemainingDistance;
            progressDestination = sample.Destination;
            noProgressDuration = 0f;
            recoveryAttempts = 0;
            return VillagerPursuitRecoveryAction.None;
        }

        float thresholdSquared = sample.DestinationChangeThreshold * sample.DestinationChangeThreshold;
        Vector3 destinationDelta = sample.Destination - progressDestination;
        if (destinationDelta.sqrMagnitude >= thresholdSquared)
        {
            progressPosition = sample.Position;
            bestRemainingDistance = sample.RemainingDistance;
            progressDestination = sample.Destination;
            noProgressDuration = 0f;
            recoveryAttempts = 0;
            return VillagerPursuitRecoveryAction.None;
        }

        float currentRemainingDistance = sample.RemainingDistance;
        float requiredProgress = Mathf.Max(0.01f, settings.ProgressDistance);
        bool movedEnough = Vector3.Distance(sample.Position, progressPosition) >= requiredProgress;
        bool reducedRemainingDistance = bestRemainingDistance - currentRemainingDistance >= requiredProgress;

        bool insideBottleneck = false;
        if (movedEnough && !reducedRemainingDistance)
        {
            if (isInsideBottleneckQuery != null)
            {
                insideBottleneck = isInsideBottleneckQuery();
            }
        }

        if (movedEnough && (reducedRemainingDistance || insideBottleneck))
        {
            progressPosition = sample.Position;
            bestRemainingDistance = currentRemainingDistance;
            noProgressDuration = 0f;
            recoveryAttempts = 0;
            return VillagerPursuitRecoveryAction.None;
        }

        noProgressDuration += sample.DeltaTime;
        float timeoutThreshold = Mathf.Max(0.2f, settings.ProgressTimeout);
        if (noProgressDuration < timeoutThreshold || sample.CurrentTime < nextRecoveryTime)
        {
            return VillagerPursuitRecoveryAction.None;
        }

        if (sample.HasValidPath)
        {
            bool waitingPlatformExit = false;
            if (isWaitingPlatformExitQuery != null)
            {
                waitingPlatformExit = isWaitingPlatformExitQuery();
            }

            if (waitingPlatformExit)
            {
                // 窗外窄处的前一名村民可能仍在离开窗台，先维持当前路径与停滞计数。
                return VillagerPursuitRecoveryAction.None;
            }
        }

        nextRecoveryTime = sample.CurrentTime + Mathf.Max(0.1f, settings.RecoveryInterval);
        noProgressDuration = 0f;
        recoveryAttempts = Mathf.Min(recoveryAttempts + 1, 1);
        if (sample.HasIncompletePursuitArrival)
        {
            return VillagerPursuitRecoveryAction.RecoverIncompleteArrival;
        }

        return VillagerPursuitRecoveryAction.RefreshChasePath;
    }

    /// <summary>宿主执行路径恢复命令后，将最新位姿、剩余距离与目标写回进度锚点。</summary>
    internal void RecordPostRecoverySample(Vector3 position, float remainingDistance, Vector3 destination)
    {
        progressPosition = position;
        bestRemainingDistance = remainingDistance;
        progressDestination = destination;
    }

    /// <summary>在死亡、停用、启用、回池与池复用时统一清除追击停滞与恢复冷却。</summary>
    internal void Reset()
    {
        progressPosition = Vector3.zero;
        noProgressDuration = 0f;
        nextRecoveryTime = 0f;
        initialized = false;
        recoveryAttempts = 0;
        bestRemainingDistance = 0f;
        progressDestination = Vector3.zero;
    }
}
