using UnityEngine;

/// <summary>
/// LeonQTECoordinator 为电锯接触会话分支模块提供的宿主回调契约。
/// 会话编号分配、双方授权和 FinishCleanup 统一收尾保留在协调器宿主侧。
/// </summary>
internal interface ILeonChainsawContactSessionHost
{
    int ActiveSessionId { get; }
    QTEKind ActiveKind { get; }
    QTEPhase CurrentPhase { get; }

    bool TryStartChainsawSession(IEnemyQTEParticipant target);
    void SetKnifeModeVisibleOnWeaponVisual(bool visible);
    void CommitChainsawDiscreteContactOnHost(int sessionId);
    void BeginResultFromChainsawModule(bool escaped);
    void CancelChainsawSessionFromModule(int sessionId, QTECancelReason reason);
    void ChangePhaseFromChainsawModule(QTEPhase nextPhase);
}

/// <summary>
/// 电锯接触会话分支与轨道推进模块。
/// 独占管理电锯接触起手分支、短刀视觉显隐状态、离散接触点上报校验与会话期进度推进，
/// 动画只上报选定的离散接触点并由模块与协调器联合按活动会话编号校验。
/// </summary>
internal sealed class QTEChainsawContactSessionModule
{
    private readonly ILeonChainsawContactSessionHost host;

    private bool contactFailure;
    private IEnemyQTEParticipant contactTarget;
    private bool sawKnifeVisible;
    private int activeContactSessionId;
    private bool contactCommittedForSession;

    internal QTEChainsawContactSessionModule(ILeonChainsawContactSessionHost host)
    {
        this.host = host;
    }

    internal bool ContactFailure
    {
        get { return contactFailure; }
    }

    internal IEnemyQTEParticipant ContactTarget
    {
        get { return contactTarget; }
    }

    internal bool SawKnifeVisible
    {
        get { return sawKnifeVisible; }
    }

    internal int ActiveContactSessionId
    {
        get { return activeContactSessionId; }
    }

    internal bool HasCommittedDiscreteContact
    {
        get { return contactCommittedForSession; }
    }

    internal bool TryStartChainsawContact(IEnemyQTEParticipant target, bool defended)
    {
        contactFailure = !defended;
        contactTarget = target;
        contactCommittedForSession = false;
        activeContactSessionId = 0;
        try
        {
            bool started = host.TryStartChainsawSession(target);
            if (started)
            {
                activeContactSessionId = host.ActiveSessionId;
            }

            return started;
        }
        finally
        {
            contactFailure = false;
            contactTarget = null;
        }
    }

    internal void BeginNativeChainsawStage(
        out bool useFailureStartStage,
        out bool startImmediateFailure)
    {
        useFailureStartStage = contactFailure;
        startImmediateFailure = contactFailure;
        activeContactSessionId = host.ActiveSessionId;
        contactCommittedForSession = false;
        if (!contactFailure)
        {
            host.SetKnifeModeVisibleOnWeaponVisual(true);
            sawKnifeVisible = true;
        }
        else
        {
            sawKnifeVisible = false;
        }
    }

    internal void AdvancePlaybackProgress(
        int sessionId,
        QTEPhase currentPhase,
        float sourceFrame,
        int inputFrame,
        float finalFrame,
        float frameRate,
        bool escapeQueued,
        bool finished,
        out float remainingSeconds)
    {
        remainingSeconds = 0f;
        if (sessionId <= 0 || sessionId != host.ActiveSessionId || host.ActiveKind != QTEKind.ChainsawExecution)
        {
            return;
        }

        activeContactSessionId = sessionId;
        if (currentPhase == QTEPhase.Entering && sourceFrame >= inputFrame)
        {
            host.ChangePhaseFromChainsawModule(QTEPhase.WaitingForInput);
            currentPhase = host.CurrentPhase;
        }

        if (sessionId != host.ActiveSessionId)
        {
            return;
        }

        if (currentPhase == QTEPhase.WaitingForInput)
        {
            if (frameRate > 0f)
            {
                remainingSeconds = Mathf.Max(0f, (finalFrame - sourceFrame) / frameRate);
            }

            if (finished)
            {
                host.BeginResultFromChainsawModule(escapeQueued);
            }
        }
    }

    internal void OnResultBranchSelected(bool escaped)
    {
        if (!escaped)
        {
            HideSawKnife();
        }
    }

    internal bool TryReportDiscreteContact(int sessionId, int contactPointIndex)
    {
        if (sessionId <= 0 || sessionId != host.ActiveSessionId)
        {
            return false;
        }

        if (host.ActiveKind != QTEKind.ChainsawExecution || host.CurrentPhase != QTEPhase.FailureResult)
        {
            return false;
        }

        if (contactPointIndex < 0 || contactCommittedForSession)
        {
            return false;
        }

        contactCommittedForSession = true;
        activeContactSessionId = sessionId;
        host.CommitChainsawDiscreteContactOnHost(sessionId);
        return true;
    }

    internal void HideSawKnife()
    {
        if (sawKnifeVisible)
        {
            host.SetKnifeModeVisibleOnWeaponVisual(false);
        }

        sawKnifeVisible = false;
    }

    internal void ResetSessionState()
    {
        HideSawKnife();
        contactFailure = false;
        contactTarget = null;
        activeContactSessionId = 0;
        contactCommittedForSession = false;
    }
}
