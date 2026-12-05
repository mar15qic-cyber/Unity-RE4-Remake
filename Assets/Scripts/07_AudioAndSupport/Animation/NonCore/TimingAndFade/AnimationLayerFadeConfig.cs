/// <summary>
/// 玩家与原生动画图层淡入淡出及交叉混合时长配置（动画非核心配置）。
/// 统一集中管理层级过渡时间，禁止在驱动器各处散布单帧权重置零。
/// </summary>
public static class AnimationLayerFadeConfig
{
    /// <summary>基准源动画采样帧率（帧/秒）。</summary>
    public const float SourceFrameRate = 60f;

    /// <summary>全身动作层标准进入淡入时长（秒）。</summary>
    public const float FullBodyLayerEntrySeconds = 0.08f;

    /// <summary>全身受击层退出并交接至下层动作的平滑淡出时长（秒）。</summary>
    public const float FullBodyHitExitSeconds = 0.28f;

    /// <summary>拾取等非受击全身动作平滑淡出时长（秒）。</summary>
    public const float FullBodyPickupExitSeconds = 0.20f;

    /// <summary>上身受击恢复层（Native Hit Upper）自然淡出或被高优先级动作接管时的平滑淡出时长（秒）。</summary>
    public const float HitUpperRecoveryFadeOutSeconds = 0.18f;

    /// <summary>上身受击恢复层开始把下半身权重让给基础移动层时的过渡帧跨度（帧）。</summary>
    public const float HitLowerBodySplitBlendFrames = 8f;

    /// <summary>站定举枪呼吸层（手枪 / 霰弹枪 / 步枪）淡入与中断平滑淡出时长（秒）。</summary>
    public const float StationaryBreathBlendSeconds = 0.15f;

    /// <summary>步枪原生换弹图层淡入与退出时长（秒）。</summary>
    public const float NativeReloadEnterSeconds = 0.20f;

    /// <summary>步枪原生换弹图层退出时长（秒）。</summary>
    public const float NativeReloadExitSeconds = 0.24f;

    /// <summary>存活处决接续起身（如 SawKneel1020 至 Salvador_3500）两输入混合器交叉淡入时长（秒）。</summary>
    public const float PairedSurvivorContinuationBlendSeconds = 0.22f;
}
