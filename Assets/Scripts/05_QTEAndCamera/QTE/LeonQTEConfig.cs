using UnityEngine;

/// <summary>配对动作使用的共享配置资产 LeonQTEConfig；通过序列化引用交给宿主读取，不在此说明中推断实例状态归属。</summary>
[CreateAssetMenu(fileName = "里昂正面抓取配置", menuName = "战斗/快速反应事件/里昂正面抓取配置")]
public class LeonQTEConfig : ScriptableObject
{
    [Tooltip("正式场景通过验收的原版配对镜头。")]
    public NativeQTECameraTracks nativeCameras;
    [Tooltip("启用原版正面抓取双人动画与镜头。")]
    public bool useNativeFrontGrab;

    [System.Serializable]
    public sealed class FrontGrabKnifeMotion
    {
        [Tooltip("这一双人动作对应的正式敌人控制器。")]
        public RuntimeAnimatorController enemyController;
        [Tooltip("绑定里昂骨架并登记根轨的专用反制片段。")]
        public AnimationClip playerClip;
        [Tooltip("绑定当前村民骨架并登记根轨的配对片段。")]
        public AnimationClip enemyClip;
        [Min(0)] public int knifeShowFrame;
        [Min(1)] public int contactFrame;
        [Min(1)] public int knifeHideFrame;
        [Min(1)] public int endFrame;
    }

    [Tooltip("只有双方片段、根轨和接触帧都齐备时才显示小刀反制。")]
    public FrontGrabKnifeMotion[] frontGrabKnifeMotions = System.Array.Empty<FrontGrabKnifeMotion>();
    [Tooltip("背抱使用原版的双人进入、抓持和挣脱动作。")]
    public bool useNativeRearGrab;
    [Tooltip("启用原版站姿与蹲姿暗杀双人动画与镜头。")]
    public bool useNativeAssassination;
    [Tooltip("补刀使用原版双人动作、根轨和镜头；缺少资源时禁止进入。")]
    public bool useNativeGroundFinisher;
    [Tooltip("补刀开始距离，以当前项目的米制角色空间检查。")]
    public float groundFinisherDistance = 1.65f;
    [Header("输入")]
    [Min(1)]
    public int requiredPresses = 8;

    [Header("背后环抱")]
    [Range(0f, .1f)] public float rearDrainPerSecond = .02f;
    [Tooltip("挣脱抱摔波及普通敌人的轻微伤害")]
    [Min(0f)] public float rearImpactDamage = 5f;
    public AnimationClip rearPushStagger;
    [Header("正面与背后抓取共用")]
    [Min(0.1f)]
    public float inputDuration = 3f;
    [Tooltip("吞头捕获后小刀反制时长，白盒暂定秒数，独立于普通挣脱。")]
    [Min(0.1f)] public float plagaKnifeSeconds = 0.75f;
    [Header("失败伤害")]
    [Min(0f)]
    public float biteDamage = 20f;
    [Header("发起验证")]
    [Min(0.1f)]
    public float maximumStartDistance = 2.1f;
    [Range(0f, 180f)]
    public float maximumEnemyFacingAngle = 55f;
    [Range(0f, 180f)]
    public float maximumPlayerFacingAngle = 80f;
    [Min(0f)]
    public float maximumHeightDifference = 0.35f;
    [Header("背刺刺杀")]
    [Min(0.1f)]
    public float assassinationStartDistance = 2.25f;
    [Range(0f, 180f)]
    public float assassinationRearAngle = 85f;
    /// <summary>战斗站立硬直期间从背后与后斜侧发起站姿背刺（1101）的后方半角，与正面体术形成无缝分区。</summary>
    [Tooltip("战斗站立硬直期间从背后与后斜侧发起站姿背刺（1101）的后方半角，与正面体术形成无缝分区。")]
    [Range(0f, 180f)]
    public float staggerBackstabRearAngle = 95f;
    [Range(0f, 180f)]
    public float assassinationPlayerFacingAngle = 115f;
    /// <summary>已进入背刺基础判定后，敌人轻微转身时的滞回锁存保持时间（秒）。</summary>
    [Tooltip("已进入背刺基础判定后，敌人轻微转身时的滞回锁存保持时间（秒）。")]
    [Min(0f)]
    public float assassinationTurnGraceDuration = 0.35f;
    /// <summary>背刺滞回锁存期内允许的额外后侧角度容差（度）。</summary>
    [Tooltip("背刺滞回锁存期内允许的额外后侧角度容差（度）。")]
    [Range(0f, 60f)]
    public float assassinationTurnGraceAngleBonus = 20f;
    /// <summary>背刺滞回锁存期内允许的额外触发距离容差（米）。</summary>
    [Tooltip("背刺滞回锁存期内允许的额外触发距离容差（米）。")]
    [Min(0f)]
    public float assassinationTurnGraceDistanceBonus = 0.25f;
    [Min(0f)]
    public float ganadoAssassinationDamage = 9999f;
    [Min(0f)]
    public float sawmanAssassinationDamage = 85f;
    /// <summary>暗杀玩家释放归一化时间。</summary>
    [Range(0.5f, 1f)]
    public float assassinationPlayerReleaseNormalizedTime = 0.98f;
    [Header("配对对齐")]
    [Min(0.2f)]
    public float pairingDistance = 0.68f;
    [Min(0.01f)]
    public float alignmentDuration = 0.12f;
    [Min(0.1f)]
    public float clearanceRadius = 0.3f;
    public LayerMask clearanceMask = ~0;
    [Header("结果分离")]
    [Min(0f)]
    public float playerSeparationDistance = 0.55f;
    [Min(0f)]
    public float enemySeparationDistance = 0.45f;
    [Min(0.01f)]
    public float separationDuration = 0.18f;
    /// <summary>成功推开期间里昂向后移动的距离。</summary>
    [Header("结果动画实体位移")]
    [Tooltip("成功推开期间里昂向后移动的距离")]
    [Min(0f)]
    public float successPlayerMotionDistance = 0.18f;
    /// <summary>成功推开期间敌人被推离的距离。</summary>
    [Tooltip("成功推开期间敌人被推离的距离")]
    [Min(0f)]
    public float successEnemyMotionDistance = 0.65f;
    /// <summary>失败咬颈期间双方共同后移的距离。</summary>
    [Tooltip("失败咬颈期间双方共同后移的距离")]
    [Min(0f)]
    public float failurePairMotionDistance = 0.45f;
    /// <summary>结果位移随动画进度的平滑曲线。</summary>
    [Tooltip("结果位移随动画进度的平滑曲线")]
    public AnimationCurve resultMotionCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
    /// <summary>成功玩家恢复归一化时间。成功动画中里昂提前退出的标准化时间点（约对应3秒动画的1.65秒处）。</summary>
    [Header("成功恢复与退出保护")]
    [Tooltip("成功动画中里昂提前退出的标准化时间点（约对应3秒动画的1.65秒处）")]
    [Range(0.45f, 0.75f)]
    public float successPlayerRecoveryNormalizedTime = 0.55f;
    /// <summary>里昂恢复点退出请求后等待实际退出的安全超时（秒）。</summary>
    [Tooltip("里昂恢复点退出请求后等待实际退出的安全超时（秒）")]
    [Min(0.1f)]
    public float playerExitSafetyTimeout = 0.35f;
    /// <summary>暗杀成功提交后等待自动释放里昂的最短时间（秒）。</summary>
    [Tooltip("暗杀成功提交后等待自动释放里昂的最短时间（秒）")]
    [Min(0.05f)]
    public float assassinationSuccessForceExitDelay = 0.35f;
    /// <summary>敌人收到结束请求后等待实际退出的安全超时（秒）。</summary>
    [Tooltip("敌人收到结束请求后等待实际退出的安全超时（秒）")]
    [Min(0.1f)]
    public float enemyExitSafetyTimeout = 0.5f;
    /// <summary>成功后双方最小水平距离，不足时只补足敌人一侧。</summary>
    [Tooltip("成功后双方最小水平距离，不足时只补足敌人一侧")]
    [Min(0f)]
    public float minimumSuccessFinalDistance = 1.2f;
    [Header("故障保护")]
    [Min(2f)]
    public float animationSafetyTimeout = 12f;
    [Header("快速反应事件变体")]
    public QTEAnimationVariant[] variants;

    [Tooltip("地面补刀或暗杀实际刺中时播放的小刀命中声。")]
    public AudioEventData knifeContactAudio;

    [Tooltip("正面擒抱和背后抱挣脱成功时的身体动作声。")]
    public AudioEventData grabEscapeAudio;
    public QTEAnimationVariant GetVariant(QTEKind kind)
    {
        if (variants != null)
        {
            foreach (var variant in variants)
            {
                if (variant != null && variant.kind == kind)
                {
                    return variant;
                }
            }
        }

        if (kind == QTEKind.PlagaSwallow)
        {
            return new QTEAnimationVariant { kind = kind, singleShot = true };
        }

        if (kind == QTEKind.GroundFinisher && useNativeGroundFinisher)
        {
            return new QTEAnimationVariant
            {
                kind = kind,
                playerIsAttacker = true,
                automaticSuccess = true,
                singleShot = true,
                failureDamage = 0f
            };
        }

        if (kind != QTEKind.FrontGrab)
        {
            return null;
        }

        return new QTEAnimationVariant
        {
            kind = QTEKind.FrontGrab,
            pairingDistance = pairingDistance,
            failureDamage = biteDamage
        };
    }
}
