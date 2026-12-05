using GameArchitecture;
using UnityEngine;

/// <summary>
/// 敌人电锯威胁预警与紧急格挡防御外围子模块。
/// 独占管理电锯预警动作句柄、预警窗口快照与紧急格挡提交，不直接写入 EnemyCombatModule 私有状态字段。
/// </summary>
internal sealed class EnemyChainsawWarningModule
{
    private readonly EnemyCombatModule owner;
    private ActionHandle chainsawThreatAction;
    private EnemyAttackWarningSnapshot chainsawWarning;
    private bool chainsawDefenseAccepted;
    private bool chainsawThreatConsumed;

    public EnemyChainsawWarningModule(EnemyCombatModule owner)
    {
        this.owner = owner;
    }

    internal bool TryBeginChainsawThreat()
    {
        Animator anim = owner.AnimForModule;
        if (owner.IsDeadForModule
            || owner.IsQTEControlledForModule
            || owner.ChainsawBridgeForModule == null
            || anim == null
            || anim.isHuman)
        {
            return false;
        }

        EnemyAIManager manager = EnemyAIManager.Instance;
        if (manager == null)
        {
            return false;
        }

        // 从配对候选名额交接到正式攻击名额，起手期间不锁定玩家。
        manager.CompleteQTEAttempt(owner.HostForModule, QTEKind.ChainsawExecution, false);
        ActionResult result = owner.ActionCoordinatorForModule.RequestAction(ActionKind.Attack, "电锯紧急格挡起手");
        if (!result.HasAccept)
        {
            return false;
        }

        chainsawThreatAction = result.Handle;
        chainsawWarning = default;
        chainsawDefenseAccepted = false;
        chainsawThreatConsumed = false;
        return true;
    }

    internal bool TryReadChainsawWarning(out EnemyAttackWarningSnapshot warning)
    {
        warning = chainsawWarning;
        return !owner.IsDeadForModule
            && !owner.IsQTEControlledForModule
            && !owner.ReadAttackFinished
            && !chainsawThreatConsumed
            && warning.IsCurrent(owner.ActionCoordinatorForModule.CurrentHandle, Time.timeAsDouble);
    }

    internal void TickChainsawWarning(float frame, int contactFrame)
    {
        if (!chainsawThreatAction.Valid
            || chainsawThreatAction != owner.ActionCoordinatorForModule.CurrentHandle
            || chainsawThreatConsumed
            || frame > contactFrame)
        {
            chainsawWarning = default;
            return;
        }

        double remaining = (contactFrame - frame) / 60d;
        if (remaining > 0.75d)
        {
            chainsawWarning = default;
            return;
        }

        LeonController player = owner.PlayerForModule;
        bool hasKnife = player != null && player.TryGetComponent<KnifeCombatModule>(out KnifeCombatModule knife) && knife.ValidKnife;
        chainsawWarning = new EnemyAttackWarningSnapshot(
            chainsawThreatAction,
            Time.timeAsDouble,
            Time.timeAsDouble + remaining + 0.05d,
            hasKnife);
    }

    internal bool TrySubmitChainsawDefense(LeonController player, ActionHandle action)
    {
        if (player == null
            || player != owner.PlayerForModule
            || action != chainsawThreatAction
            || chainsawDefenseAccepted
            || !TryReadChainsawWarning(out EnemyAttackWarningSnapshot warning)
            || !warning.CanDefend)
        {
            return false;
        }

        chainsawDefenseAccepted = true;
        return true;
    }

    internal bool TryCommitChainsawThreatContact(LeonController player, Vector3 bladeCenter, Vector3 contactPoint)
    {
        if (!chainsawThreatAction.Valid
            || chainsawThreatAction != owner.ActionCoordinatorForModule.CurrentHandle
            || chainsawThreatConsumed)
        {
            return false;
        }

        chainsawThreatConsumed = true;
        chainsawWarning = default;
        VillagerController host = owner.HostForModule;
        VillagerQTEParticipant target = host.GetComponent<VillagerQTEParticipant>();
        IPlayerQTEGateway coordinator = player.GetComponent<IPlayerQTEGateway>();
        if (target == null || coordinator == null)
        {
            return false;
        }

        player.TryGetComponent<KnifeCombatModule>(out KnifeCombatModule knife);
        bool defended = chainsawDefenseAccepted && knife != null && knife.ValidKnife;
        if (!coordinator.TryStartChainsawContact(target, defended))
        {
            if (coordinator.LastRejectionReason != QTECancelReason.SpaceBlocked)
            {
                return false;
            }

            if (defended)
            {
                // 贴墙无法展开双人动作时，已确认的格挡仍按一次接触结算。
                knife.CommitEmergencyParryCost();
                if (player.TryGetComponent<LeonCombat>(out LeonCombat combat))
                {
                    combat.PresentChainsawDefense(host, contactPoint, contactPoint - bladeCenter);
                }
            }
            else
            {
                player.TakeDamageFrom(player.currentHealth, owner.transform.position, contactPoint, LeonHitIntensity.Medium);
                owner.ChainsawBridgeForModule.PlayChainsawHit();
            }

            return true;
        }

        if (defended)
        {
            knife.CommitEmergencyParryCost();
        }

        return true;
    }
}
