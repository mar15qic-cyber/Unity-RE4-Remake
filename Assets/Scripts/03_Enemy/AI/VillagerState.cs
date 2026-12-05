/// <summary>
/// 敌人当前可观察状态。
/// 状态值由 VillagerController 统一写入；行为设计器外部行为树只读取状态并选择行为意图。
/// 动画状态行为只报告动画事实，不直接切换可观察状态。
/// Dead 是终态；门洞、楼梯、翻窗和外平台属于受保护导航事务。
/// </summary>
public enum VillagerState
{
    Idle,
    Patrol,
    Chase,
    Attack,
    Staggered,
    Crawl,
    StandUp,
    Dead,
    Alert,
    CrawlAttack
}
