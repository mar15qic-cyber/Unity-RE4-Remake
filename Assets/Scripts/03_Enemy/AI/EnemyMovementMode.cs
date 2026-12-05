/// <summary>敌人当前允许采用的位移驱动模式（站立 RootMotion、代码驱动爬行/通行等）。</summary>
public enum EnemyMovementMode
{
    FullyStopped,
    StandingPathRootMotion,
    ActionRootMotion,
    CrawlCodeDriven,
    TraversalCodeDriven,
    FullRootMotion
}
