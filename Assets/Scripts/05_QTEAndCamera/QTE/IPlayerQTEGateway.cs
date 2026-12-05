using UnityEngine;

/// <summary>
/// 玩家配对动作（QTE）对外网关接口，用于解耦敌人战斗、敌群调度及行为树与 LeonQTECoordinator 具体实现的双向依赖。
/// </summary>
public interface IPlayerQTEGateway
{
    /// <summary>当前是否处于配对动作会话中。</summary>
    bool IsActive { get; }

    /// <summary>当前活动配对会话编号。</summary>
    int CurrentSessionId { get; }

    /// <summary>上一次拒绝启动配对的原因。</summary>
    QTECancelReason LastRejectionReason { get; }

    /// <summary>判断指定敌人是否为当前背后抓取的后方协助者。</summary>
    bool IsRearHelper(VillagerController enemy);

    /// <summary>检查当前是否可与目标参与者启动指定类型的配对动作。</summary>
    bool CanStart(QTEKind kind, IEnemyQTEParticipant targetParticipant, out QTECancelReason reason);

    /// <summary>尝试启动指定类型的配对动作会话。</summary>
    bool TryStart(QTEKind kind, IEnemyQTEParticipant targetParticipant, out int sessionId);

    /// <summary>尝试启动电锯接触防卫或处决配对动作。</summary>
    bool TryStartChainsawContact(IEnemyQTEParticipant target, bool defended);

    /// <summary>提交背后抓取期间后方协助敌人的补刀命中。</summary>
    bool CommitRearHelperHit(VillagerController enemy, int session, float damage, Vector3 point, Vector3 normal);
}
