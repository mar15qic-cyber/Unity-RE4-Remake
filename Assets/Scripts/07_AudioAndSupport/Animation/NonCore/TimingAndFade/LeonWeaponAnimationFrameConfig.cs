/// <summary>
/// 里昂枪械与小刀动作关键帧常量表（动画非核心配置）。
/// 从核心驱动类抽离，保持源帧编号单一事实来源。
/// </summary>
public static class LeonWeaponAnimationFrameConfig
{
    public const int PistolDrawFrames = 50;
    public const int PistolHolsterFrames = 35;
    public const int PistolDrawContactFrame = 20;
    public const int PistolRevealFrame = 21;
    public const int PistolStowFrame = 18;

    public const int PistolReloadFrames = 195;
    public const int PistolMagazineCommitFrame = 99;
    public const int PistolEmptyMagazineDetachFrame = 27;
    public const int PistolTacticalMagazineDetachFrame = 53;
    public const int PistolSlideReleaseFrame = 139;

    public const int W870DrawFrames = 121;
    public const int W870HolsterFrames = 35;
    public const int W870RevealFrame = 10;
    public const int W870GripFrame = 32;
    public const int W870StowFrame = 22;

    public const int CqbrReloadFrames = 230;
    public const float CqbrMagazineDetachNormalized = 54f / CqbrReloadFrames;
    public const float CqbrMagazineCommitNormalized = 142f / CqbrReloadFrames;
    public const float CqbrBoltReleaseNormalized = 182f / CqbrReloadFrames;

    public const int KnifeHideFrames = 36;
    public const int KnifeConcealFrame = 15;
}
