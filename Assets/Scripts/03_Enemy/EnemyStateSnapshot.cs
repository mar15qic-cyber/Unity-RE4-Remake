using GameArchitecture;

/// <summary>按当前拥有者组合的值快照，不保存第二份可写角色状态。</summary>
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "敌人状态快照")]
public readonly struct EnemyStateSnapshot
{
    public ActionHandle Action { get; }
    public VillagerState CanObserveState { get; }
    public float Health { get; }
    public bool HasDeath { get; }
    /// <summary>是否存在待处理的受击反应。</summary>
    public bool PendingHitReaction { get; }
    public bool PendingCrawl { get; }
    /// <summary>是否存在待处理的取得向上。</summary>
    public bool PendingGetUp { get; }
    public bool HasEnterCombat { get; }
    public bool HasAlert { get; }
    public bool TargetVisible { get; }
    public bool AttackReady { get; }
    public bool AttackEnd { get; }
    public bool HitReactionEnd { get; }
    public bool GetUpEnd { get; }

    internal EnemyStateSnapshot(VillagerController character)
    {
        if (character.actionCoordinator != null)
        {
            Action = character.actionCoordinator.CurrentHandle;
        }
        else
        {
            Action = default;
        }

        CanObserveState = character.CurrentState;
        Health = character.currentHealth;
        HasDeath = character.IsDead;
        PendingHitReaction = character.HasPendingHit;
        PendingCrawl = character.HasPendingCrawl;
        PendingGetUp = character.HasPendingStandUp;
        HasEnterCombat = character.IsCombatEngaged;
        HasAlert = character.HasAnyPlayerAwareness;
        TargetVisible = character.perceptionModule != null && character.perceptionModule.CanSeePlayer();
        AttackReady = character.IsAttackReady;
        AttackEnd = character.AttackFinished;
        HitReactionEnd = character.HitFinished;
        GetUpEnd = character.StandUpFinished;
    }
}
