/// <summary>
/// 单敌只读战术能力视图契约，用于解除 EnemyAIManager 对 EnemyCombatModule 的直接类型依赖。
/// 敌群调度器仅通过本契约查询单敌当下是否具备攻击与接近资格，攻击并发名额由敌群独占分配。
/// </summary>
internal interface IEnemyTacticalCombatView
{
    /// <summary>查询单敌当前是否具备站立攻击起手资格。</summary>
    bool CanStartStandingAttack();

    /// <summary>查询单敌当前是否具备爬行攻击起手资格。</summary>
    bool CanStartCrawlAttack();

    /// <summary>查询单敌当前在近距离是否满足交战视线或贴身条件。</summary>
    bool CanEngagePlayerAtCloseRange();

    /// <summary>读取当前生效的站立攻击起手距离阈值。</summary>
    float StandingAttackStartRange { get; }

    /// <summary>读取当前站立攻击是否已进入弹反窗口。</summary>
    bool IsStandingParryWindowOpen { get; }

    /// <summary>读取当前是否正处于原版抓取起手前摇。</summary>
    bool HasGrabWindup { get; }

    /// <summary>读取是否配置了原版抓取、倒地与复起档案。</summary>
    bool HasNativeCombatProfile { get; }
}
