using System;
using UnityEngine;

/// <summary>敌人侧 QTE 配对动作指令阶段。</summary>
public enum EnemyQTEAction
{
    None = 0,
    Enter = 1,
    Hold = 2,
    Success = 3,
    Failure = 4
}

/// <summary>
/// 敌人配对动作参与者契约。行为树只需持有该接口并调用里昂协调器。
/// </summary>
public interface IEnemyQTEParticipant
{
    Transform Root { get; }

    Animator Animator { get; }

    Collider[] Colliders { get; }

    bool IsAvailable { get; }

    bool IsAlive { get; }

    int ActiveSessionId { get; }

    event Action<int, EnemyQTEAction, int> ActionEntered;
    /// <summary>动作完成。</summary>
    event Action<int, EnemyQTEAction, int> ActionCompleted;
    /// <summary>动作退出。</summary>
    event Action<int, EnemyQTEAction, int, bool> ActionExited;
    /// <summary>撕咬接触。</summary>
    event Action<int> BiteContact;
    /// <summary>暗杀接触。</summary>
    event Action<int> AssassinationContact;
    /// <summary>已失效。</summary>
    event Action<int, QTECancelReason> Invalidated;
    bool CanStart(LeonController leon, QTEKind kind, out QTECancelReason reason);
    bool ApplyAnimationVariant(QTEAnimationVariant variant);
    void ClearAnimationVariant();
    bool TryAcquire(int sessionId, QTEKind kind);
    bool CommitPairedActionPose(int session, Vector3 position, Quaternion orientation);
    bool CommitAssassinationResult(int session, float damage);
    bool BeginAction(int sessionId, EnemyQTEAction action);
    bool EndAction(int sessionId);
    void Release(int sessionId);
    /// <summary>触发配对动作存活后的受击硬直过渡。</summary>
    void BeginPairedSurvivorStagger(float blendSeconds = 0.14f);
    /// <summary>读取配对存活后的后续起身动画片段。</summary>
    bool TryReadPairedSurvivorFollowUpClip(out AnimationClip followUpClip);
    /// <summary>延续处决/暗杀死亡的后半段原版轨道表现。</summary>
    void ContinueAssassinationDeath(RE4.ChapterOne.ChapterOnePairMotion.Track enemyTrack, float startTime, float endTime);
    /// <summary>当前参与者是否具备提交配对小刀伤害的战斗模块。</summary>
    bool CanCommitPairedKnifeDamage { get; }
    /// <summary>提交配对过程中的小刀接触伤害。</summary>
    void CommitPairedKnifeDamage(float damage, Vector3 point);
    bool TryReadChainsawWarning(out GameArchitecture.EnemyAttackWarningSnapshot warning);
    /// <summary>提交针对电锯预警的防御反制动作。</summary>
    bool SubmitChainsawDefense(LeonController attacker, GameArchitecture.ActionHandle action);
}
