using GameArchitecture;
using UnityEngine;

/// <summary>
/// 封装玩家侧电锯处决预警扫描与紧急防卫提交状态。
/// 候选通过主机注入的 IEnemyQTEParticipant 集合获取，接触会话与轨道推进委托给协调器侧接触会话模块。
/// </summary>
internal sealed class QTEChainsawWarningModule
{
    private readonly LeonQTECoordinator owner;

    public QTEChainsawWarningModule(LeonQTECoordinator owner)
    {
        this.owner = owner;
    }

    internal bool TryGetChainsawWarning(out IEnemyQTEParticipant target, out EnemyAttackWarningSnapshot warning)
    {
        target = null;
        warning = default;
        if (owner == null || owner.IsEmergencyDefensePermissionBlockedForModule())
        {
            return false;
        }

        float bestDistanceSqr = float.MaxValue;
        Vector3 playerPosition = owner.transform.position;
        var candidates = owner.GetChainsawWarningCandidatesForModule();
        for (int i = 0; i < candidates.Count; i++)
        {
            IEnemyQTEParticipant candidate = candidates[i];
            if (candidate == null
                || !candidate.IsAlive
                || !candidate.TryReadChainsawWarning(out EnemyAttackWarningSnapshot current))
            {
                continue;
            }

            Transform candidateRoot = candidate.Root;
            if (candidateRoot == null)
            {
                continue;
            }

            float distanceSqr = (candidateRoot.position - playerPosition).sqrMagnitude;
            if (distanceSqr < bestDistanceSqr)
            {
                bestDistanceSqr = distanceSqr;
                target = candidate;
                warning = current;
            }
        }

        return target != null;
    }

    internal bool TrySubmitEmergencyDefense()
    {
        if (!TryGetChainsawWarning(out IEnemyQTEParticipant target, out EnemyAttackWarningSnapshot warning))
        {
            return false;
        }

        return target.SubmitChainsawDefense(owner.controller, warning.Action);
    }

    internal bool TryStartChainsawContact(IEnemyQTEParticipant target, bool defended)
    {
        if (owner == null)
        {
            return false;
        }

        return owner.BeginChainsawContactSessionForModule(target, defended);
    }
}
