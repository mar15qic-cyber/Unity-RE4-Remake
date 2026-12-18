using System;
using UnityEngine;

/// <summary>
/// 快速反应事件类型。
/// </summary>
public enum QTEKind
{
    FrontGrab = 0,
    RearBiteNeck = 1,
    RearGrab = RearBiteNeck,
    LegBite = 2,
    KnifeAssassination = 3,
    ChainsawExecution = 4,
    /// <summary>俯卧、仰卧或跪姿的小刀补刀。</summary>
    GroundFinisher = 5,
    PlagaSwallow = 6
}

/// <summary>
/// 一类快速反应事件的双方动画与业务约束。
/// 动画片段通过检视面板或编辑器构建器绑定，运行时只覆盖快速反应状态的动作片段。
/// </summary>
[Serializable]
public sealed class QTEAnimationVariant
{
    public QTEKind kind = QTEKind.FrontGrab;
    public AnimationClip playerEnter;
    public AnimationClip playerHold;
    public AnimationClip playerSuccess;
    public AnimationClip playerFailure;
    public AnimationClip enemyEnter;
    public AnimationClip enemyHold;
    public AnimationClip enemySuccess;
    public AnimationClip enemyFailure;
    public AudioEventData startAudioEvent;
    public AudioEventData struggleAudioEvent;
    public AudioEventData failureAudioEvent;
    [Min(0.2f)]
    public float pairingDistance = 0.68f;
    [Min(0f)]
    public float failureDamage = 20f;
    public bool playerIsAttacker;
    public bool automaticSuccess;
    public bool automaticFailure;
    public bool singleShot;
    public bool requiresCrawlingEnemy;
    public bool requiresRearApproach;
    /// <summary>是否具有玩家动画片段集合。</summary>
    public bool HasPlayerClips => playerEnter != null && playerHold != null && playerSuccess != null && playerFailure != null;
    /// <summary>是否具有敌人动画片段集合。</summary>
    public bool HasEnemyClips => enemyEnter != null && enemyHold != null && enemySuccess != null && enemyFailure != null;
    public bool IsComplete => HasPlayerClips && HasEnemyClips;
}

/// <summary>
/// 快速反应事件会话阶段。
/// </summary>
public enum QTEPhase
{
    None,
    Requested,
    Aligning,
    Entering,
    WaitingForInput,
    SuccessResult,
    FailureResult,
    Exiting,
    Completed,
    Cancelled
}

/// <summary>QTE 配对结算结果。</summary>
public enum QTEResult
{
    None,
    Success,
    Failure,
    Cancelled
}

/// <summary>QTE 配对未启动或中途取消的具体原因码。</summary>
public enum QTECancelReason
{
    None,
    UnsupportedKind,
    GlobalSessionBusy,
    InvalidParticipant,
    ResourceMissing,
    PlayerUnavailable,
    EnemyUnavailable,
    DistanceInvalid,
    FacingInvalid,
    HeightInvalid,
    SpaceBlocked,
    AlignmentFailed,
    PlayerDied,
    EnemyDied,
    EnemyDestroyed,
    ParticipantDisabled,
    CoordinatorDisabled,
    SceneUnloaded,
    AnimationInterrupted,
    SafetyTimeout
}

/// <summary>
/// 快速反应事件会话的只读取景上下文。
/// 摄像机只能读取参与者根节点与动画器，不能通过此结构修改会话状态。
/// </summary>
public readonly struct QTESessionContext
{
    public readonly int sessionId;
    public readonly QTEKind kind;
    public readonly Transform playerRoot;
    public readonly Animator playerAnimator;
    public readonly Transform enemyRoot;
    public readonly Animator enemyAnimator;
    public readonly bool startedCrouching;
    public QTESessionContext(int sessionId, QTEKind kind, Transform playerRoot, Animator playerAnimator, Transform enemyRoot, Animator enemyAnimator, bool startedCrouching = false)
    {
        this.sessionId = sessionId;
        this.kind = kind;
        this.playerRoot = playerRoot;
        this.playerAnimator = playerAnimator;
        this.enemyRoot = enemyRoot;
        this.enemyAnimator = enemyAnimator;
        this.startedCrouching = startedCrouching;
    }

    public bool IsValid => sessionId != 0 && playerRoot != null && enemyRoot != null;
}

/// <summary>
/// 只读输入进度快照，界面只能显示，不能据此提交结果。
/// </summary>
public readonly struct QTEProgressInfo
{
    public readonly int sessionId;
    public readonly int presses;
    public readonly int requiredPresses;
    public readonly float remainingTime;
    public readonly float duration;
    public QTEProgressInfo(int sessionId, int presses, int requiredPresses, float remainingTime, float duration)
    {
        this.sessionId = sessionId;
        this.presses = presses;
        this.requiredPresses = requiredPresses;
        this.remainingTime = remainingTime;
        this.duration = duration;
    }

    public float NormalizedProgress
    {
        get
        {
            if (requiredPresses > 0)
            {
                return Math.Min(1f, (float)presses / requiredPresses);
            }
            else
            {
                return 0f;
            }
        }
    }

    public float NormalizedTime
    {
        get
        {
            if (duration > 0f)
            {
                return Math.Max(0f, Math.Min(1f, remainingTime / duration));
            }
            else
            {
                return 0f;
            }
        }
    }
}

/// <summary>
/// 会话结束快照。
/// </summary>
public readonly struct QTESessionEndInfo
{
    public readonly int sessionId;
    public readonly QTEResult result;
    public readonly QTECancelReason cancelReason;
    public readonly bool damageCommitted;
    public QTESessionEndInfo(int sessionId, QTEResult result, QTECancelReason cancelReason, bool damageCommitted)
    {
        this.sessionId = sessionId;
        this.result = result;
        this.cancelReason = cancelReason;
        this.damageCommitted = damageCommitted;
    }
}
