using System;
using System.Collections;
using System.Collections.Generic;
using BehaviorDesigner.Runtime;
using GameArchitecture;
using Pathfinding;
using UnityEngine;

[Serializable]
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "小刀敌人攻击段")]
public sealed class KnifeEnemyAttackProfile
{
    // 从动作有效段取穿过身体中线附近的最远端点。预测与实际迈步共用同一剩余距离。
    internal Vector3 LimitApproach(Vector3 travel, Vector3 separation, Vector3 scale)
    {
        if (!usePoseContact || contactSegments == null)
        {
            return travel;
        }
        Vector3 planar = Vector3.ProjectOnPlane(separation, Vector3.up);
        float distance = planar.magnitude;
        Vector3 direction = planar.normalized;
        float advance = Vector3.Dot(travel, direction);
        if (advance <= 0f)
        {
            return travel;
        }

        float extension = 0f;
        foreach (var segment in contactSegments)
        {
            if (segment == null || segment.localEndPoints == null)
            {
                continue;
            }
            foreach (Vector3 point in segment.localEndPoints)
            {
                if (Mathf.Abs(point.x * scale.x) <= .24f + segment.radius)
                {
                    extension = Mathf.Max(extension, point.z * scale.z);
                }
            }
        }
        float allowed = Mathf.Max(0f, distance - Mathf.Max(.70f, extension));
        return travel - direction * Mathf.Max(0f, advance - allowed);
    }

    public const float RootSampleInterval = 1f / 30f;
    [Header("本招式的接触与招架")]
    [UnityEngine.Serialization.FormerlySerializedAs("可招架")]
    [UnityEngine.InspectorName("可招架")]
    [Newtonsoft.Json.JsonProperty("可招架")]
    public bool canParry = true;
    [UnityEngine.Serialization.FormerlySerializedAs("类别")]
    [UnityEngine.InspectorName("类别")]
    [Newtonsoft.Json.JsonProperty("类别")]
    public GameArchitecture.KnifeIncomingAttackCategory category;
    [Range(.05f, .95f)]
    [UnityEngine.Serialization.FormerlySerializedAs("接触归一化点")]
    [UnityEngine.InspectorName("接触归一化点")]
    [Newtonsoft.Json.JsonProperty("接触归一化点")]
    public float contactNormalizedPoint = .55f;
    [Range(0, .5f)]
    [UnityEngine.Serialization.FormerlySerializedAs("提示提前")]
    [UnityEngine.InspectorName("提示提前")]
    [Newtonsoft.Json.JsonProperty("提示提前")]
    public float promptEarly = .18f;
    [Min(.1f)]
    [UnityEngine.Serialization.FormerlySerializedAs("接触距离")]
    [UnityEngine.InspectorName("接触距离")]
    [Newtonsoft.Json.JsonProperty("接触距离")]
    public float contactDistance = 1.25f;
    [HideInInspector] public float swingStartDistance;
    [Tooltip("正面站立目标的最大起手根节点距离。零表示沿用原有起手规则。")]
    [Min(0f)] public float maximumStartDistance;
    [Tooltip("本招边缘接触容差，最多五厘米。")]
    [Range(0f, .05f)] public float contactPadding;
    [Tooltip("挥击有效段结束前减少的横向根位移比例。")]
    [Range(0f, 1f)] public float windupLateralReduction;
    [HideInInspector] public Vector3[] planarRootTrajectory = Array.Empty<Vector3>();
    [HideInInspector] public bool usePoseContact;
    [Range(10, 180)]
    [UnityEngine.Serialization.FormerlySerializedAs("接触角度")]
    [UnityEngine.InspectorName("接触角度")]
    [Newtonsoft.Json.JsonProperty("接触角度")]
    public float contactAngle = 100;
    [Header("逐招标定的接触轨迹；时间使用源片段秒数")]
    public AnimationClip sourceClip;
    public KnifeEnemyAttackSegment[] contactSegments = Array.Empty<KnifeEnemyAttackSegment>();
}

/// <summary>
/// 敌人单体战斗宿主：负责站立近战（委托 EnemyStandingMeleeContactModule）、电锯/抓取接触、
/// 投掷、体术受击、死亡掉落与二次起身复活（委托 EnemyRevivalModule）触发。
/// </summary>
[DisallowMultipleComponent]
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "敌人战斗模块")]
public sealed partial class EnemyCombatModule : MonoBehaviour, IEnemyTacticalCombatView
{
    [Header("角色组装引用")]
    [UnityEngine.Serialization.FormerlySerializedAs("宿主")]
    [UnityEngine.InspectorName("宿主")]
    public VillagerController host;
    [Header("站立攻击对应的招架表现")]
    [SerializeField]
    [UnityEngine.Serialization.FormerlySerializedAs("小刀攻击配置")]
    [UnityEngine.InspectorName("小刀攻击配置")]
    private KnifeEnemyAttackProfile[] knifeAttackConfiguration = Array.Empty<KnifeEnemyAttackProfile>();
    [SerializeField] private KnifeEnemyAttackProfile[] standingWeaponAttackProfiles = Array.Empty<KnifeEnemyAttackProfile>();

    private KnifeEnemyAttackProfile[] ActiveKnifeAttackProfiles
    {
        get
        {
            if (standingWeaponAttackStartRange > 0f)
            {
                return standingWeaponAttackProfiles;
            }
            return knifeAttackConfiguration;
        }
    }

    internal const int ArmedDisarmHitDirection = 6;
    internal const int ArmedStandingLeftLegHitDirection = 7;
    internal const int ArmedStandingRightLegHitDirection = 8;
    internal const int ArmedFallingLeftLegHitDirection = 9;
    internal const int ArmedFallingRightLegHitDirection = 10;
    /// <summary>是否具有小刀攻击配置档集合。</summary>
    internal float EstimatedWindup
    {
        get
        {
            if (host != null && host.UsesPitchfork)
            {
                return 1.6f;
            }
            if (chainsawBridge != null && standingAttackAnimationCount >= 2)
            {
                return 44f / 60f;
            }
            float earliest = float.PositiveInfinity;
            var profiles = ActiveKnifeAttackProfiles;
            if (profiles != null)
            {
                foreach (var profile in profiles)
                {
                    if (profile == null || profile.contactSegments == null)
                    {
                        continue;
                    }
                    foreach (var segment in profile.contactSegments)
                    {
                        if (segment != null && segment.begin > 0f)
                        {
                            earliest = Mathf.Min(earliest, segment.begin);
                        }
                    }
                }
            }
            if (float.IsInfinity(earliest))
            {
                return .7f;
            }
            return earliest;
        }
    }

    public bool HasKnifeAttackProfiles
    {
        get
        {
            var profiles = ActiveKnifeAttackProfiles;
            return profiles != null && profiles.Length > 0;
        }
    }

#if UNITY_EDITOR
    public void ConfigureKnifeAttackProfiles(KnifeEnemyAttackProfile[] profiles)
    {
        if (Application.isPlaying)
        {
            throw new InvalidOperationException("攻击配置只能在编辑模式制作。");
        }

        if (profiles == null)
        {
            knifeAttackConfiguration = Array.Empty<KnifeEnemyAttackProfile>();
        }
        else
        {
            knifeAttackConfiguration = (KnifeEnemyAttackProfile[])profiles.Clone();
        }
    }

    internal void ConfigureStandingWeaponAttacks(KnifeEnemyAttackProfile[] profiles, float standingWeaponRange)
    {
        standingWeaponAttackProfiles = (KnifeEnemyAttackProfile[])profiles.Clone();
        standingWeaponAttackStartRange = standingWeaponRange;
    }
#endif

    internal void SwitchToUnarmedAttacks()
    {
        standingWeaponAttackStartRange = 0f;
        ResetKnifeContactTimeline();
    }

    /// <summary>读取当前站立持械起手距离，供持械组件备份初始武器配置。</summary>
    internal float ReadStandingWeaponAttackStartRange()
    {
        return standingWeaponAttackStartRange;
    }

    /// <summary>恢复持械敌人初始站立攻击距离与接触时间线。</summary>
    internal void RestoreStandingWeaponAttackStartRange(float range)
    {
        standingWeaponAttackStartRange = range;
        ResetKnifeContactTimeline();
    }

    public long KnifeIncomingAttackId { get; private set; }

    private int currentKnifeAttackMove;
    private KnifeEnemyAttackProfile CurrentKnifeConfiguration
    {
        get
        {
            var profiles = ActiveKnifeAttackProfiles;
            if (profiles != null && currentKnifeAttackMove >= 0 && currentKnifeAttackMove < profiles.Length)
            {
                return profiles[currentKnifeAttackMove];
            }
            else
            {
                return null;
            }
        }
    }

    internal bool TryQueueDedicatedContact(float damage, Vector3 contact, double contactTime, bool whip, bool movingWhip = false)
    {
        if (Player == null || (!movingWhip && (!phaseFourAttackStarted || CurrentState != VillagerState.Attack)))
        {
            return false;
        }
        LeonCombat playerCombat = Player.GetComponent<LeonCombat>();
        if (playerCombat == null || playerCombat.knifeModule == null || !playerCombat.knifeModule.Ready)
        {
            return false;
        }
        if (movingWhip)
        {
            if (CurrentState != VillagerState.Chase || !host.IsPhaseFourPlagaActive || host.HasActiveJaws)
            {
                return false;
            }
            KnifeIncomingAttackId++;
        }
        var incoming = CreateKnifeIncomingAttack(0, damage, contact, transform.forward);
        incoming.movingWhip = movingWhip;
        incoming.canParry = enableKnifeParry && chainsawBridge == null;
        incoming.category = GameArchitecture.KnifeIncomingAttackCategory.OutwardDeflection;
        incoming.attackOrigin = transform.position;
        incoming.hasAttackOrigin = true;
        incoming.playerPositionAtContact = Player.transform.position;
        incoming.hasPlayerPositionAtContact = true;
        incoming.playerForwardAtContact = Player.transform.forward;
        incoming.hasPlayerFacingAtContact = true;
        incoming.contactTime = contactTime;
        if (whip)
        {
            incoming.contactEvidence = "鞭条源帧扫掠与玩家胶囊接触";
        }
        else
        {
            incoming.contactEvidence = "草叉突刺命中窗与叉杆投影接触";
        }
        if (movingWhip)
        {
            incoming.contactEvidence = "追击自然甩动骨链扫掠";
            playerCombat.knifeModule.ResolveIncomingAttack(incoming);
        }
        else
        {
            playerCombat.knifeModule.CommitIncomingAttack(incoming);
        }
        return true;
    }

    private KnifeIncomingAttackContext CreateKnifeIncomingAttack(int segment, float damage, Vector3 contact, Vector3 direction)
    {
        global::KnifeIncomingAttackContext createdValue2 = new KnifeIncomingAttackContext();
        createdValue2.attacker = host;
        createdValue2.sourceIdentity = ActionCoordinator.Identity;
        createdValue2.attackId = KnifeIncomingAttackId;
        createdValue2.attackSegment = segment;
        createdValue2.damage = damage;
        createdValue2.contactPosition = contact;
        createdValue2.direction = direction;
        createdValue2.contactTime = Time.timeAsDouble;
        createdValue2.canParry = enableKnifeParry && chainsawBridge == null && CurrentState == VillagerState.Attack && CurrentKnifeConfiguration != null && CurrentKnifeConfiguration.canParry;
        if (CurrentKnifeConfiguration != null)
        {
            createdValue2.category = CurrentKnifeConfiguration.category;
        }
        else
        {
            createdValue2.category = GameArchitecture.KnifeIncomingAttackCategory.CloseRange;
        }

        return createdValue2;
    }

    private EnemyCombatModule CombatModule => host.combatModule;
    private EnemyPerceptionModule PerceptionModule => host.perceptionModule;
    private EnemyActionCoordinator ActionCoordinator => host.actionCoordinator;
    private EnemyAnimationAdapter AnimationPresenter => host.animationPresenter;

    private EnemyChainsawWarningModule chainsawWarningModule;
    private EnemySiegeDoorModule siegeDoorModule;
    private EnemyRevivalModule revivalModule;

    private EnemyChainsawWarningModule ChainsawWarningModule
    {
        get
        {
            if (chainsawWarningModule == null)
            {
                chainsawWarningModule = new EnemyChainsawWarningModule(this);
            }

            return chainsawWarningModule;
        }
    }

    private EnemySiegeDoorModule SiegeDoorModule
    {
        get
        {
            if (siegeDoorModule == null)
            {
                siegeDoorModule = new EnemySiegeDoorModule(this);
            }

            return siegeDoorModule;
        }
    }

    private EnemyRevivalModule RevivalModule
    {
        get
        {
            if (revivalModule == null)
            {
                revivalModule = new EnemyRevivalModule(this);
            }

            return revivalModule;
        }
    }

    internal VillagerController HostForModule => host;
    internal LeonController PlayerForModule => Player;
    internal Animator AnimForModule => anim;
    internal ChainsawManAnimationBridge ChainsawBridgeForModule => chainsawBridge;
    internal EnemyActionCoordinator ActionCoordinatorForModule => ActionCoordinator;
    internal CharacterHealthModule HealthModuleForModule => HealthModule;
    internal bool IsDeadForModule => IsDead;
    internal bool IsQTEControlledForModule => IsQTEControlled;
    internal float CurrentHealthForModule => currentHealth;
    internal MissionEnemyType MissionEnemyTypeForModule => missionEnemyType;

    bool IEnemyTacticalCombatView.CanStartStandingAttack()
    {
        return CanStartStandingAttack();
    }

    bool IEnemyTacticalCombatView.CanStartCrawlAttack()
    {
        return CanStartCrawlAttack();
    }

    bool IEnemyTacticalCombatView.CanEngagePlayerAtCloseRange()
    {
        return CanEngagePlayerAtCloseRange();
    }

    float IEnemyTacticalCombatView.StandingAttackStartRange
    {
        get { return StandingAttackStartRange; }
    }

    bool IEnemyTacticalCombatView.IsStandingParryWindowOpen
    {
        get { return ReadStandingParryWindowOpen; }
    }

    bool IEnemyTacticalCombatView.HasGrabWindup
    {
        get { return HasGrabWindup; }
    }

    bool IEnemyTacticalCombatView.HasNativeCombatProfile
    {
        get { return nativeCombatProfile != null; }
    }
    internal bool NativeDownFaceUpForModule => nativeDownFaceUp;
    internal Transform NativeFinisherHeadForModule => nativeFinisherHead;
    internal AnimationClip NativeCombatClipForModule
    {
        get
        {
            if (nativeCombatTrack != null)
            {
                return nativeCombatTrack.clip;
            }

            return null;
        }
    }

    internal bool TryResumeRevivalTrackForModule(string motion, bool reviving)
    {
        if (!TryReadNativeCombatTrack(motion, out RE4.ChapterOne.ChapterOnePairMotion.Track track))
        {
            return false;
        }

        nativeCombatAction = ActionCoordinator.BeginNativeCombat(false);
        if (!nativeCombatAction.Valid)
        {
            return false;
        }

        nativeCombatOrientation = transform.rotation;
        NativeCombatPhase targetPhase = NativeCombatPhase.DyingLoop;
        if (reviving)
        {
            targetPhase = NativeCombatPhase.Reviving;
        }

        SetNativeCombatTrack(track, targetPhase);
        return true;
    }

    internal bool BeginRevivalKnockdownForModule(Vector3 point)
    {
        return BeginNativeKnockdown(point, true);
    }

    internal bool SwitchRevivalTrackForModule(string motion, bool reviving)
    {
        NativeCombatPhase targetPhase = NativeCombatPhase.DyingLoop;
        if (reviving)
        {
            targetPhase = NativeCombatPhase.Reviving;
        }

        return SwitchNativeCombatTrack(motion, targetPhase);
    }

    internal void RestartCurrentRevivalLoopForModule()
    {
        if (nativeCombatTrack == null)
        {
            return;
        }

        SetNativeCombatTrack(nativeCombatTrack, nativeCombatPhase);
    }

    internal bool TryBeginChainsawThreat() => ChainsawWarningModule.TryBeginChainsawThreat();
    internal bool TryReadChainsawWarning(out GameArchitecture.EnemyAttackWarningSnapshot warning)
        => ChainsawWarningModule.TryReadChainsawWarning(out warning);
    private void UpdateChainsawWarning(float frame, int contactFrame)
        => ChainsawWarningModule.TickChainsawWarning(frame, contactFrame);
    internal bool SubmitChainsawDefense(LeonController player, GameArchitecture.ActionHandle action)
        => ChainsawWarningModule.TrySubmitChainsawDefense(player, action);
    private bool TryCommitChainsawThreatContact(LeonController player, Vector3 bladeCenter, Vector3 contactPoint)
        => ChainsawWarningModule.TryCommitChainsawThreatContact(player, bladeCenter, contactPoint);

    private DoorController ResolveSiegeDoor() => SiegeDoorModule.ResolveSiegeDoor();

    private void PlayRevivalMarkers(float previousTime, float time) => RevivalModule.PlayRevivalMarkers(previousTime, time);

    private void ResumePendingRevival()
    {
        CharacterHealthModule healthModule = HealthModule;
        if (healthModule == null)
        {
            return;
        }

        GameArchitecture.EnemyLifePhase life = healthModule.LifePhase;
        if (life != GameArchitecture.EnemyLifePhase.Dying && life != GameArchitecture.EnemyLifePhase.Reviving)
        {
            return;
        }

        RevivalModule.ResumePendingRevival();
    }

    private bool TryInterceptLethalRevival(float damage, Vector3 point)
    {
        if (nativeCombatProfile == null || !nativeCombatProfile.enableRevival || missionEnemyType != MissionEnemyType.Ganado)
        {
            return false;
        }

        return RevivalModule.TryInterceptLethalRevival(damage, point);
    }

    private bool crawlPose;
    public bool IsInCrawlPose => crawlPose;

    private bool pendingHit;
    internal bool ReadPendingHit => pendingHit;

    private bool pendingCrawl;
    internal bool ReadPendingCrawl => pendingCrawl;

    private bool pendingStandUp;
    internal bool ReadPendingStandUp => pendingStandUp;

    private bool pendingTripOver;
    internal bool ReadPendingTripOver => pendingTripOver;

    private bool attackFinished;
    private bool phaseFourAttackStarted;
    private GameArchitecture.ActionHandle whipParryReaction;
    private float whipParryDistance;
    internal bool HasActiveWhipParryReaction => whipParryReaction.Valid
        && CurrentState == VillagerState.Staggered && ActionCoordinator.CurrentHandle == whipParryReaction;
    internal bool ReadAttackFinished => attackFinished || (phaseFourAttackStarted && !host.IsPhaseFourMeleeAttackActive);

    private bool hitFinished;
    internal bool ReadHitFinished => hitFinished;

    private bool standUpFinished;
    internal bool ReadStandUpFinished => standUpFinished;

    private int pendingHitDirection;
    internal int ReadPendingHitDirection => pendingHitDirection;

    private int pendingStaggerDirection;
    internal int ReadPendingStaggerDirection => pendingStaggerDirection;

    private int pendingStaggerLevel;
    internal int ReadPendingStaggerLevel => pendingStaggerLevel;

    /// <summary>是否存在待处理的站立硬直。</summary>
    private bool pendingStandingStagger;
    /// <summary>是否读取待处理站立硬直。</summary>
    internal bool ReadPendingStandingStagger => pendingStandingStagger;

    /// <summary>是否存在待处理的站立身体硬直体术。</summary>
    private bool pendingStandingStaggerBodyTechnique;
    /// <summary>是否读取待处理站立身体硬直体术。</summary>
    internal bool ReadPendingStandingStaggerBodyTechnique => pendingStandingStaggerBodyTechnique;

    /// <summary>是否当前站立身体硬直体术。</summary>
    private bool currentStandingStaggerBodyTechnique;
    /// <summary>是否读取当前站立身体硬直体术。</summary>
    internal bool ReadCurrentStandingStaggerBodyTechnique => currentStandingStaggerBodyTechnique;

    private float bodyTechniqueWindowEndTime;
    private float pendingFlashDuration;
    internal float ReadBodyTechniqueWindowEndTime => bodyTechniqueWindowEndTime;

    /// <summary>是否延后的站立命中完成。</summary>
    private bool deferredStandingHitCompletion;
    /// <summary>是否读取延后的站立命中完成。</summary>
    internal bool ReadDeferredStandingHitCompletion => deferredStandingHitCompletion;

    private float lastAttackTime = float.NegativeInfinity;
    internal float ReadLastAttackTime => lastAttackTime;

    private float accumulatedLegDamage;
    internal float ReadAccumulatedLegDamage => accumulatedLegDamage;
    [Header("电锯人跪地平衡")]
    [Tooltip("电锯人累计单膝跪地阈值。")]
    [Min(1f)]
    [SerializeField] private float sawmanKneelThreshold = 64f;
    [Tooltip("电锯人腿部命中对跪地累计值的倍率（SG-09 R 约 4–5 枪跪地）。")]
    [Min(0.1f)]
    [SerializeField] private float sawmanLegKneelContributionMultiplier = 1.75f;
    [Tooltip("电锯人头部命中对跪地累计值的倍率（SG-09 R 约 5–6 枪跪地）。")]
    [Min(0.1f)]
    [SerializeField] private float sawmanHeadKneelContributionMultiplier = 0.54f;
    [Tooltip("电锯人躯干与手臂命中对跪地累计值的倍率。")]
    [Min(0.1f)]
    [SerializeField] private float sawmanBodyKneelContributionMultiplier = 0.45f;
    [Tooltip("单发腿部高伤害直接触发电锯人跪地的伤害门槛（例如贴脸霰弹枪）。")]
    [Min(1f)]
    [SerializeField] private float sawmanSingleLegShotKneelDamage = 28f;
    [Tooltip("腿部累计实际伤害触发电锯人跪地的门槛。")]
    [Min(1f)]
    [SerializeField] private float sawmanLegAccumulatedKneelDamage = 38f;
    /// <summary>电锯人累计单膝跪地硬直值。</summary>
    private float sawmanKneelDamage;
    /// <summary>非腿部正中命中触发电锯人跪地时的左右交替记录。</summary>
    private bool lastSawmanKneelRight;

    private float accumulatedPoiseDamage;
    internal float ReadAccumulatedPoiseDamage => accumulatedPoiseDamage;

    private float lastPoiseDamageTime = float.NegativeInfinity;
    /// <summary>读取上一次韧性伤害时间。</summary>
    internal float ReadLastPoiseDamageTime => lastPoiseDamageTime;

    private float hitReactionImmuneUntil;
    internal float ReadHitReactionImmuneUntil => hitReactionImmuneUntil;

    /// <summary>下一次暴击硬直允许的时间。</summary>
    private float nextCriticalStaggerAllowedTime;
    /// <summary>读取下一次暴击硬直允许的时间。</summary>
    internal float ReadNextCriticalStaggerAllowedTime => nextCriticalStaggerAllowedTime;

    private bool permanentCrawl;
    internal bool ReadPermanentCrawl => permanentCrawl;

    private int attackHitMask;
    /// <summary>常规挥击命中是否具有恢复窗口。</summary>
    private bool normalSwingHitHasRecoverWindow;
    internal int ReadAttackHitMask => attackHitMask;

    private bool standingParryWindowOpen;
    /// <summary>读取站立招架窗口是否打开。</summary>
    internal bool ReadStandingParryWindowOpen => standingParryWindowOpen;

    private int forcedNextHitDirection = -1;
    /// <summary>读取强制下一次命中方向。</summary>
    internal int ReadForcedNextHitDirection => forcedNextHitDirection;

    private float staggerRecoveryStartedTime = float.NegativeInfinity;
    internal float ReadStaggerRecoveryStartedTime => staggerRecoveryStartedTime;

    private Vector3 attackRecoveryPosition;
    internal Vector3 ReadAttackRecoveryPosition => attackRecoveryPosition;

    private Quaternion attackRecoveryRotation;
    internal Quaternion ReadAttackRecoveryRotation => attackRecoveryRotation;

    private bool attackRecoveryPending;
    /// <summary>读取攻击恢复是否仍待处理。</summary>
    internal bool ReadAttackRecoveryPending => attackRecoveryPending;

    private float standUpStabilizationEndsAt;
    /// <summary>读取起身稳定化结束点所在。</summary>
    internal float ReadStandUpStabilizationEndsAt => standUpStabilizationEndsAt;
    /// <summary>是否可以评估爬行战斗动作。</summary>
    private bool CanEvaluateCrawlCombatAction => host.CanEvaluateCrawlCombatAction;
    /// <summary>是否可以评估站立战斗动作。</summary>
    private bool CanEvaluateStandingCombatAction => host.CanEvaluateStandingCombatAction;
    private bool CanLogMovementDiagnostic => host.ArchitectureReadCanLogMovementDiagnostic;
    private EnemyMovementMode CurrentMovementMode => host.ArchitectureReadCurrentMovementMode;
    private VillagerState CurrentState => host.ArchitectureReadCurrentState;
    private static int HashATK => VillagerController.ArchitectureReadHashATK;
    /// <summary>攻击01状态的哈希编号。</summary>
    private static int HashAttack01State => VillagerController.ArchitectureReadHashAttack01State;
    /// <summary>攻击02状态的哈希编号。</summary>
    private static int HashAttack02State => VillagerController.ArchitectureReadHashAttack02State;
    /// <summary>攻击03状态的哈希编号。</summary>
    private static int HashAttack03State => VillagerController.ArchitectureReadHashAttack03State;
    private static int HashAttackIndex => VillagerController.ArchitectureReadHashAttackIndex;
    /// <summary>是否可以绊倒的哈希编号。</summary>
    private static int HashCanTripOver => VillagerController.ArchitectureReadHashCanTripOver;
    private static int HashHIT => VillagerController.ArchitectureReadHashHIT;
    private static int HashHitDir => VillagerController.ArchitectureReadHashHitDir;
    private static int HashHitTrigger => VillagerController.ArchitectureReadHashHitTrigger;
    private static int HashIsCrawl => VillagerController.ArchitectureReadHashIsCrawl;
    private static int HashMoveSpeed => VillagerController.ArchitectureReadHashMoveSpeed;
    private static int HashSearchMode => VillagerController.ArchitectureReadHashSearchMode;
    private static int HashStaggerDirection => VillagerController.ArchitectureReadHashStaggerDirection;
    private static int HashStaggerLevel => VillagerController.ArchitectureReadHashStaggerLevel;
    private static int HashStaggerTrigger => VillagerController.ArchitectureReadHashStaggerTrigger;
    private static int HashTurnDir => VillagerController.ArchitectureReadHashTurnDir;
    private bool IsAttackReady => host.IsAttackReady;
    private bool IsDead => host.IsDead;
    private bool IsQTEControlled => host.IsQTEControlled;
    private LeonController Player => host.Player;
    private float PlayerDistance => host.PlayerDistance;
    private PathAgent agent => host.ArchitectureReadAgent;
    private Animator anim => host.ArchitectureReadAnim;
    private float attackContactPadding => host.attackContactPadding;
    private float attackDamage => host.attackDamage;
    private float attackHitAngle => host.attackHitAngle;
    private float attackHitRange => host.attackHitRange;
    private static float attackRangeEpsilon => VillagerController.ArchitectureReadAttackRangeEpsilon;
    [SerializeField] private float standingWeaponAttackStartRange;

    private float attackStartRange => host.attackStartRange;

    internal float StandingAttackStartRange
    {
        get
        {
            if (host.HasActiveJaws)
            {
                if (host.CanStartAcidSpit(PlayerDistance))
                {
                    return 7f;
                }
                // 0202 的第 72 帧虫头前伸约 2.7 米，实际命中仍由四个颚端扫掠确认。
                return 2.7f;
            }
            if (host.IsPhaseFourPlagaActive)
            {
                // 0100、0105 正面扫掠均覆盖 2.4 米。低位目标仍需进入 0106 的近距交集。
                if (Player != null && Player.transform.position.y <= transform.position.y - 0.5f)
                {
                    return 1.5f;
                }
                return 2.4f;
            }
            if (host.UsesPitchfork)
            {
                return VillagerController.PitchforkStartRange;
            }

            float calibratedRange = CalibratedStandingAttackRange();
            if (calibratedRange > 0f)
            {
                return calibratedRange;
            }

            if (standingWeaponAttackStartRange > 0f)
            {
                return standingWeaponAttackStartRange;
            }

            return attackStartRange;
        }
    }
    private float awarenessMemoryDuration => host.awarenessMemoryDuration;
    private BehaviorTree behaviorTree => host.ArchitectureReadBehaviorTree;
    private float bodyCriticalStaggerChance => host.bodyCriticalStaggerChance;
    private LeonController cachedPlayer => host.ArchitectureReadCachedPlayer;
    private ChainsawManAnimationBridge chainsawBridge => host.ArchitectureReadChainsawBridge;
    private float chainsawFriendlyFireAngle => host.chainsawFriendlyFireAngle;
    private float chainsawFriendlyFireDamageMultiplier => host.chainsawFriendlyFireDamageMultiplier;
    private float chainsawFriendlyFireHeightTolerance => host.chainsawFriendlyFireHeightTolerance;
    /// <summary>电锯友伤最多命中目标数。</summary>
    private int chainsawFriendlyFireMaxTargets => host.chainsawFriendlyFireMaxTargets;
    private float chainsawFriendlyFireRange => host.chainsawFriendlyFireRange;
    private EnemyColliderController colliderCtrl => host.ArchitectureReadColliderCtrl;
    private bool combatEngaged => host.perceptionModule.ReadCombatEngaged;
    private float combatHoldExitRange => host.combatHoldExitRange;
    private float crawlAttackStartAngle => host.crawlAttackStartAngle;
    private float crawlCombatVerticalTolerance => host.crawlCombatVerticalTolerance;
    private float criticalStaggerCooldown => host.criticalStaggerCooldown;
    private float criticalStaggerDamageFloor => host.criticalStaggerDamageFloor;
    private bool criticalStaggerOpensBodyTechnique => host.criticalStaggerOpensBodyTechnique;
    private EnemyContext ctx => host.ArchitectureReadCtx;
    private float currentHealth => host.currentHealth;
    private float eliteBodyTechniqueWindow => host.eliteBodyTechniqueWindow;
    private bool enableChainsawFriendlyFire => host.enableChainsawFriendlyFire;
    private bool enableCriticalStagger => host.enableCriticalStagger;
    private bool enableEnemyFriendlyFire => host.enableEnemyFriendlyFire;
    private bool enableKnifeParry => host.enableKnifeParry;
    private float enemyFriendlyFireAngle => host.enemyFriendlyFireAngle;
    private float enemyFriendlyFireDamageMultiplier => host.enemyFriendlyFireDamageMultiplier;
    private float enemyFriendlyFireHeightTolerance => host.enemyFriendlyFireHeightTolerance;
    /// <summary>单次敌人友伤最多命中的目标数。</summary>
    private int enemyFriendlyFireMaxTargets => host.enemyFriendlyFireMaxTargets;
    private float enemyFriendlyFireRange => host.enemyFriendlyFireRange;
    private bool fullyAwareOfPlayer => host.perceptionModule.ReadFullyAwareOfPlayer;
    private float headCriticalStaggerChance => host.headCriticalStaggerChance;
    private float hitReactionImmunity => host.hitReactionImmunity;
    private float lastSeenTime => host.perceptionModule.ReadLastSeenTime;
    private float legCollapseDamage => host.legCollapseDamage;
    private float maxHealth => host.maxHealth;
    private MissionEnemyType missionEnemyType => host.missionEnemyType;
    private float normalBodyTechniqueWindow => host.normalBodyTechniqueWindow;
    private VillagerState observableState => host.actionCoordinator.ReadObservableState;
    /// <summary>电锯敌人身体暴击硬直概率倍率。</summary>
    private float sawmanBodyCriticalStaggerChanceMultiplier => host.sawmanBodyCriticalStaggerChanceMultiplier;
    /// <summary>电锯敌人暴击伤害楼层额外加成。</summary>
    private float sawmanCriticalDamageFloorBonus => host.sawmanCriticalDamageFloorBonus;
    /// <summary>电锯敌人头部暴击硬直概率倍率。</summary>
    private float sawmanHeadCriticalStaggerChanceMultiplier => host.sawmanHeadCriticalStaggerChanceMultiplier;
    /// <summary>电锯敌人受击反应阈值倍率。</summary>
    private float sawmanHitReactionThresholdMultiplier => host.sawmanHitReactionThresholdMultiplier;
    private float sawmanPoiseDamageMultiplier => host.sawmanPoiseDamageMultiplier;
    private float sightRange => host.sightRange;
    private EnemyWindowTraversal specialTraversal => host.ArchitectureReadSpecialTraversal;
    private float staggerThreshold => host.staggerThreshold;
    /// <summary>是否硬直触发器参数可用。</summary>
    private bool staggerTriggerParameterAvailable => host.animationPresenter.ReadStaggerTriggerParameterAvailable;
    private float standUpStabilizationDuration => host.standUpStabilizationDuration;
    private int standingAttackAnimationCount => host.standingAttackAnimationCount;
    /// <summary>站立攻击后备命中归一化时间。</summary>
    private float standingAttackFallbackHitNormalizedTime => host.standingAttackFallbackHitNormalizedTime;
    private float standingCombatVerticalTolerance => host.standingCombatVerticalTolerance;
    private bool supportsCrawl => host.supportsCrawl;
    private bool supportsTripOver => host.supportsTripOver;
    /// <summary>是否使用电锯敌人命中韧性。</summary>
    private bool useSawmanHitToughness => host.useSawmanHitToughness;
    private CharacterHealthModule HealthModule => host.healthModule;

    private void BecomeFullyAwareOfPlayer()
    {
        PerceptionModule.BecomeFullyAwareOfPlayer(true);
    }

    private void BeginChase(bool notifyCombatEngaged = true)
    {
        ActionCoordinator.BeginChase(notifyCombatEngaged);
    }

    private void BeginDeath()
    {
        ActionCoordinator.BeginDeath();
    }

    private bool CanSeePlayer()
    {
        return PerceptionModule.CanSeePlayer();
    }

    private void DiagLog(string tag, string msg)
    {
        host.ArchitectureInvokeDiagLog(tag, msg);
    }

    private void FacePlayerImmediately()
    {
        host.ArchitectureInvokeFacePlayerImmediately();
    }

    private bool HasAttackRecoveryGroundSupport()
    {
        return host.ArchitectureInvokeHasAttackRecoveryGroundSupport();
    }

    private bool HasClearLineToPlayer(bool requireSightAngle, float maximumDistance)
    {
        return PerceptionModule.HasClearLineToPlayer(requireSightAngle, maximumDistance);
    }

    private bool IsStandingAttackSurfaceStable()
    {
        return host.ArchitectureInvokeIsStandingAttackSurfaceStable();
    }

    private void PlayCrawlIdleImmediately()
    {
        AnimationPresenter.PlayCrawlIdleImmediately();
    }

    private void PlayVoice(ZombieVoiceType voiceType)
    {
        AnimationPresenter.PlayVoice(voiceType);
    }

    private bool RefreshChaseDestination()
    {
        return host.ArchitectureInvokeRefreshChaseDestination();
    }

    private bool RequiresNavigationTraversalToPlayer()
    {
        return host.ArchitectureInvokeRequiresNavigationTraversalToPlayer();
    }

    private void SetMovementMode(EnemyMovementMode movementMode, [System.Runtime.CompilerServices.CallerMemberName] string source = "", [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        host.ArchitectureInvokeSetMovementMode(movementMode, source, line);
    }

    private void SetObservableState(VillagerState state, [System.Runtime.CompilerServices.CallerMemberName] string source = "", [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        ActionCoordinator.SetObservableState(state, source, line);
    }

    private void SnapToGround()
    {
        host.ArchitectureInvokeSnapToGround();
    }

    private void SnapToGround(float probeHeight, float probeDistance, bool allowLargeDrop)
    {
        host.ArchitectureInvokeSnapToGround(probeHeight, probeDistance, allowLargeDrop);
    }

    private void StopAndClearMovement()
    {
        host.ArchitectureInvokeStopAndClearMovement();
    }

    private void UpdateHealthAnimationParameter()
    {
        AnimationPresenter.UpdateHealthAnimationParameter();
    }

    internal void TakeDamage(float damage)
    {
        TakeDamage(damage, default, HitboxType.Chest);
    }

    internal void TakeDamage(float damage, Vector3 hitPoint)
    {
        TakeDamage(damage, hitPoint, HitboxType.Chest);
    }

    internal void TakeDamage(float damage, Vector3 hitPoint, HitboxType hitboxType)
    {
        TakeDamage(damage, hitPoint, hitboxType, Vector3.zero);
    }

    internal void TakeDamage(float damage, Vector3 hitPoint, HitboxType hitboxType, Vector3 hitNormal)
    {
        ApplyIncomingDamage(damage, hitPoint, hitboxType, hitNormal, false, out _);
    }

    internal void TakeBlastDamage(float damage, Vector3 center, Vector3 hitPoint, float strength, bool heavy)
    {
        Vector3 outward = Vector3.ProjectOnPlane(transform.position - center, Vector3.up);
        if (outward.sqrMagnitude <= 0.0001f)
        {
            outward = -transform.forward;
        }

        outward.Normalize();
        Vector3 source = transform.position - outward;
        float before = currentHealth;
        ApplyIncomingDamage(
            damage,
            hitPoint,
            HitboxType.Chest,
            outward,
            true,
            out _,
            source,
            GameArchitecture.EnemyLethalDamageSourceKind.Explosive);
        if (IsQTEControlled || host.IsNavigationTraversalProtected || currentHealth >= before)
        {
            return;
        }

        if (IsDead)
        {
            if (!NativeDeathActive)
            {
                BeginTerminalDirectionalKnockdown(source, strength, false, 0, outward, true);
            }

            return;
        }

        if (HealthModule.LifePhase == GameArchitecture.EnemyLifePhase.Dying
            || HealthModule.LifePhase == GameArchitecture.EnemyLifePhase.Reviving)
        {
            if (heavy || strength >= 0.55f)
            {
                InterruptRevivalOnHeavyHit(source);
            }
            return;
        }
        bool commonVillager = missionEnemyType == MissionEnemyType.Ganado;
        if (strength >= 0.55f && (commonVillager || heavy)
            && BeginNativeKnockdown(source, false, strength, false, 0, outward, true))
        {
            if (commonVillager && !host.IsPhaseFourPlagaActive)
            {
                host.ReleaseWeaponForTransformation();
            }
            return;
        }

        int level = 0;
        if (strength >= 0.25f)
        {
            level = 2;
        }

        QueueThrowableStandingReaction(source, level, 0f);
    }

    internal void ApplyFlashReaction(float duration, Vector3 source)
    {
        if (duration <= 0f || missionEnemyType != MissionEnemyType.Ganado || IsDead
            || IsQTEControlled || host.IsNavigationTraversalProtected)
        {
            return;
        }

        // 抓取尚未建立配对时，先归还动作凭证和攻击名额，再由协调器审批闪光硬直。
        if (HasGrabWindup || nativeCombatPhase == NativeCombatPhase.GrabRecovery)
        {
            CancelNativeCombat(true);
        }
        if (NativeCombatActive)
        {
            return;
        }

        float remaining = bodyTechniqueWindowEndTime - Time.time;
        QueueThrowableStandingReaction(source, 1, Mathf.Max(duration, remaining));
    }

    private void QueueThrowableStandingReaction(Vector3 source, int level, float flashDuration)
    {
        PhaseFourHitRegion = HitboxType.Chest;
        PhaseFourHitAngle = 0f;
        PhaseFourHeavyHit = false;
        pendingHit = true;
        hitFinished = false;
        pendingTripOver = false;
        pendingCrawl = false;
        pendingStandingStagger = true;
        pendingStandingStaggerBodyTechnique = flashDuration > 0f;
        pendingFlashDuration = flashDuration;
        ClearNativeBodyReaction();
        if (flashDuration > 0f && UsesNativeBodyTechnique)
        {
            pendingNativeBodyReaction = NativeBodyReaction.HeadStagger;
        }
        pendingHitDirection = 5;
        pendingStaggerDirection = ResolveStaggerDirection(source - transform.position, transform.position, source);
        pendingStaggerLevel = level;
        AnimationPresenter.SetBoolean(HashATK, false);
        StopAndClearMovement();
        ActionCoordinator.RequestAction(GameArchitecture.ActionKind.HitReaction, "投掷物受击");
    }

    private void ApplyIncomingDamage(float damage, Vector3 hitPoint, HitboxType hitboxType, Vector3 hitNormal,
        bool deferReaction, out bool collapse, Vector3 explicitSource = default,
        GameArchitecture.EnemyLethalDamageSourceKind explicitLethalSource = GameArchitecture.EnemyLethalDamageSourceKind.Standard)
    {
        float healthBefore = currentHealth;
        bool previouslyControlled = IsQTEControlled;
        ResolveIncomingDamage(damage, hitPoint, hitboxType, hitNormal, deferReaction, out collapse, explicitSource, explicitLethalSource);
        if (!deferReaction && !previouslyControlled && currentHealth < healthBefore)
        {
            PresentDamageVoice(hitboxType, collapse);
        }
    }

    internal string CurrentImpactGrade()
    {
        if (IsDead || nativeCombatPhase == NativeCombatPhase.Falling || nativeCombatPhase == NativeCombatPhase.Landing)
        {
            return "L";
        }
        if (pendingHit || pendingTripOver || pendingCrawl || pendingNativeBodyReaction != NativeBodyReaction.None ||
            currentNativeBodyReaction != NativeBodyReaction.None)
        {
            return "M";
        }
        return "S";
    }

    private void PresentDamageVoice(HitboxType part, bool collapsed)
    {
        if (IsDead || currentHealth <= 0f || IsQTEControlled || AnimationPresenter == null)
        {
            return;
        }
        string grade = CurrentImpactGrade();
        string intensity = "Light";
        if (collapsed || grade == "L")
        {
            intensity = "Heavy";
        }
        else if (grade == "M")
        {
            intensity = "Medium";
        }
        AnimationPresenter.PlayDamageVoice(part, intensity);
    }

    private void ResolveIncomingDamage(float damage, Vector3 hitPoint, HitboxType hitboxType, Vector3 hitNormal,
        bool deferReaction, out bool collapse, Vector3 explicitSource,
        GameArchitecture.EnemyLethalDamageSourceKind explicitLethalSource)
    {
        collapse = false;
        float diagHealthBefore = currentHealth;
        float diagRatioBefore;
        if (maxHealth > 0f)
        {
            diagRatioBefore = currentHealth / maxHealth;
        }
        else
        {
            diagRatioBefore = 0f;
        }

        if (CanLogMovementDiagnostic)
        {
            DiagLog("伤害入口", $"伤害={damage:F1}, 部位={hitboxType}, 命中前生命={diagHealthBefore:F1}, 比例={diagRatioBefore:F3}");
        }

        if (damage >= currentHealth && damage > 0f && !IsDeadForModule)
        {
            GameArchitecture.EnemyLethalDamageSourceKind sourceKind = explicitLethalSource;
            if (sourceKind == GameArchitecture.EnemyLethalDamageSourceKind.Standard && hitboxType == HitboxType.Head)
            {
                sourceKind = GameArchitecture.EnemyLethalDamageSourceKind.Headshot;
            }

            bool suppressDismemberment;
            if (host != null && host.TryInterceptPhaseFourLethalMutation(damage, sourceKind, out suppressDismemberment))
            {
                UpdateHealthAnimationParameter();
                return;
            }
        }

        bool canAttemptRevival = host == null || !host.HasPhaseFourPlagaMutatedInRental;
        if (canAttemptRevival && TryInterceptLethalRevival(damage, hitPoint))
        {
            // 远程补拔会申请新动作编号，濒死成立后先交还持械动作，避免复起反复重启。
            if (host != null && host.PhaseFourRangedHost != null)
            {
                host.ReleaseWeaponForTransformation();
            }
            UpdateHealthAnimationParameter();
            return;
        }
        if (HasGrabWindup && damage > 0f)
        {
            CancelNativeCombat(true);
        }
        bool revivedBeforeHit = HealthModule.LifePhase == GameArchitecture.EnemyLifePhase.Revived;
        HealthModule.CommitCompatibleDamage(damage);
        UpdateHealthAnimationParameter();
        float diagRatioAfter;
        if (maxHealth > 0f)
        {
            diagRatioAfter = currentHealth / maxHealth;
        }
        else
        {
            diagRatioAfter = 0f;
        }

        if (CanLogMovementDiagnostic)
        {
            DiagLog("伤害结算", $"命中后生命={currentHealth:F1}, 比例={diagRatioAfter:F3}");
        }

        if (currentHealth <= 0f)
        {
            if (CanLogMovementDiagnostic)
            {
                DiagLog("伤害入口", "致命伤害，进入死亡");
            }

            global::EnemyAIManager receiverValue6 = EnemyAIManager.Instance;
            if (!global::System.Object.ReferenceEquals(receiverValue6, null))
            {
                receiverValue6.ReleaseCombatReservation(host);
            }

            // 生命已经提交终局死亡，结算不能依赖行为树是否正在更新。
            // BeginDeath 自身持有一次性保护，行为树后续重复请求不会重复掉落或计数。
            var windowTraversal = host.ArchitectureReadSpecialTraversal;
            Vector3 impactSource = hitPoint - hitNormal;
            if (explicitSource != default)
            {
                impactSource = explicitSource;
            }
            else if (Player != null)
            {
                impactSource = Player.transform.position;
            }
            if (windowTraversal != null && windowTraversal.TryInterruptInOpening(impactSource, out Vector3 fallSource)
                && BeginTerminalDirectionalKnockdown(fallSource, 1f, true))
            {
                return;
            }
            BeginDeath();
            if (explicitSource == default && revivedBeforeHit && !IsQTEControlled && !NativeDeathActive)
            {
                Vector3 away = Vector3.ProjectOnPlane(hitNormal, Vector3.up);
                Vector3 source = transform.position - away;
                if (away.sqrMagnitude < .001f)
                {
                    source = hitPoint;
                }
                BeginTerminalDirectionalKnockdown(source);
            }

            return;
        }

        var traversal = host.ArchitectureReadSpecialTraversal;
        if (currentHealth < diagHealthBefore && traversal != null && traversal.DeferLadderGroundReaction)
        {
            // 枪械由已经提交的整枪命中决定是否脱手，保留散弹的一次判定。
            if (deferReaction || traversal.TryReactToLadderDamage())
            {
                return;
            }
        }

        if (NativeCombatActive)
        {
            return;
        }

        BecomeFullyAwareOfPlayer();
        float poiseMultiplier = hitboxType switch
        {
            HitboxType.Head => 1.4f,
            HitboxType.LeftLeg or HitboxType.RightLeg => 0.7f,
            HitboxType.LeftArm or HitboxType.RightArm => 0.8f,
            _ => 1f
        };
        float poiseDamage = damage * poiseMultiplier * ResolveHitPoiseResistanceMultiplier();
        accumulatedPoiseDamage += poiseDamage;
        lastPoiseDamageTime = Time.time;
        bool isLegHit = hitboxType == HitboxType.LeftLeg || hitboxType == HitboxType.RightLeg;
        bool shouldEnterCrawl = false;
        bool shouldTripOver = false;
        if (isLegHit && (supportsCrawl || missionEnemyType == MissionEnemyType.Sawman))
        {
            accumulatedLegDamage += damage;
        }
        if (missionEnemyType == MissionEnemyType.Sawman)
        {
            float kneelContribution;
            if (isLegHit)
            {
                kneelContribution = damage * sawmanLegKneelContributionMultiplier;
            }
            else if (hitboxType == HitboxType.Head)
            {
                kneelContribution = damage * sawmanHeadKneelContributionMultiplier;
            }
            else
            {
                kneelContribution = damage * sawmanBodyKneelContributionMultiplier;
            }
            sawmanKneelDamage += kneelContribution;
        }

        if (isLegHit && supportsCrawl)
        {
            float healthRatio;
            if (maxHealth > 0f)
            {
                healthRatio = currentHealth / maxHealth;
            }
            else
            {
                healthRatio = 0f;
            }

            shouldTripOver = !permanentCrawl && healthRatio < 0.4f && supportsTripOver;
            if (shouldTripOver && !deferReaction)
            {
                permanentCrawl = true;
                shouldEnterCrawl = true;
            }
            else if (shouldTripOver)
            {
                // 整次射击汇总后再区分散弹击倒与永久爬行。
                shouldEnterCrawl = true;
            }

            if (shouldTripOver)
            {
                pendingTripOver = true;
            }
            else if (!pendingHit)
            {
                pendingTripOver = false;
            }
        }

        if (deferReaction)
        {
            collapse = shouldEnterCrawl;
            return;
        }

        ScheduleDamageReaction(damage, hitPoint, hitboxType, hitNormal, shouldEnterCrawl, default);
    }

    private void ScheduleDamageReaction(float damage, Vector3 hitPoint, HitboxType hitboxType, Vector3 hitNormal, bool shouldEnterCrawl, Vector3 sourcePosition)
    {
        Vector3 resolvedSource = sourcePosition;
        if (resolvedSource == default && Player != null)
        {
            resolvedSource = Player.transform.position;
        }
        bool isLegHit = hitboxType == HitboxType.LeftLeg || hitboxType == HitboxType.RightLeg;
        bool sawmanKneelReady = missionEnemyType == MissionEnemyType.Sawman
            && !pendingCrawl && !IsQTEControlled && forcedNextHitDirection < 0
            && (sawmanKneelDamage >= sawmanKneelThreshold
                || (isLegHit && (damage >= sawmanSingleLegShotKneelDamage || accumulatedLegDamage >= sawmanLegAccumulatedKneelDamage)));
        float resolvedReactionThreshold = ResolveHitReactionThreshold();
        // 是否应当反应（电锯人腿部/跪地累计达标时直接绕过 60 通用韧性门，避免打腿仍需十几枪）。
        // 已明确为强受击的追加命中可以接替普通轻击，不必再次攒满失衡值。
        bool forcedHeavyStagger = forcedNextHitDirection == 5;
        bool upgradeStandingHit = forcedHeavyStagger && host != null && HasUnfinishedStandingHit
            && missionEnemyType == MissionEnemyType.Ganado && !IsQTEControlled
            && !pendingCrawl && !permanentCrawl && !host.IsNavigationTraversalProtected
            && pendingStaggerLevel < 2 && pendingHitDirection != ArmedDisarmHitDirection;
        bool shouldReact = shouldEnterCrawl || upgradeStandingHit
            || (Time.time >= hitReactionImmuneUntil && (sawmanKneelReady || accumulatedPoiseDamage >= resolvedReactionThreshold));
        if (CanLogMovementDiagnostic)
        {
            DiagLog("受击判定", $"腿部={isLegHit}, 转爬行={shouldEnterCrawl}, 韧性伤害={accumulatedPoiseDamage:F1}, 阈值={resolvedReactionThreshold:F1}, 触发={shouldReact}");
        }

        if (!shouldReact)
        {
            if (CanLogMovementDiagnostic)
            {
                DiagLog("受击判定", "不触发受击反应，直接返回");
            }

            return;
        }

        // criticalStandingStagger（是否暴击站立硬直）：使用位置：EnemyCombatModule.TakeDamage(float, Vector3, HitboxType, Vector3)。
        bool armedStandingHit = standingWeaponAttackStartRange > 0f && !pendingCrawl
            && !IsQTEControlled && forcedNextHitDirection < 0;
        bool disarm = armedStandingHit && hitboxType == HitboxType.RightArm;
        bool criticalStandingStagger = !disarm && !forcedHeavyStagger && !pendingCrawl && !isLegHit
            && (!UsesNativeBodyTechnique || hitboxType != HitboxType.Head)
            && ShouldTriggerCriticalStagger(hitboxType, damage);
        bool sawmanKneelStagger = sawmanKneelReady && !disarm && !forcedHeavyStagger;
        bool sawmanHeavyStagger = missionEnemyType == MissionEnemyType.Sawman
            && !sawmanKneelStagger
            && !disarm && !forcedHeavyStagger && !pendingCrawl && !isLegHit
            && (criticalStandingStagger || damage >= 45f || hitboxType == HitboxType.Head);
        bool continuingHit = HasUnfinishedStandingHit && !shouldEnterCrawl && !pendingCrawl
            && forcedNextHitDirection < 0 && !IsQTEControlled;
        bool strongerReaction = criticalStandingStagger || sawmanHeavyStagger || sawmanKneelStagger || disarm;
        bool protectedReaction = pendingStandingStagger || pendingStaggerLevel >= 2
            || pendingHitDirection == ArmedDisarmHitDirection
            || currentNativeBodyReaction != NativeBodyReaction.None || pendingNativeBodyReaction != NativeBodyReaction.None;
        if (continuingHit && (!strongerReaction || (protectedReaction && !disarm && !sawmanKneelStagger)))
        {
            // 行为树仍在等待当前动作的结束通知。普通追击命中只结算韧性和免疫间隔。
            accumulatedPoiseDamage = 0f;
            hitReactionImmuneUntil = Time.time + hitReactionImmunity;
            return;
        }

        ClearNativeBodyReaction();
        bool useStandingStagger = !sawmanKneelStagger && (forcedHeavyStagger || criticalStandingStagger || sawmanHeavyStagger);
        pendingStandingStagger = useStandingStagger;
        if (useStandingStagger)
        {
            pendingHitDirection = 0;
            if (forcedHeavyStagger || (sawmanHeavyStagger && (hitboxType == HitboxType.Head || damage >= 45f)))
            {
                pendingStaggerDirection = 0;
            }
            else
            {
                pendingStaggerDirection = ResolveStaggerDirection(hitNormal, hitPoint, resolvedSource);
            }

            pendingStaggerLevel = ResolveStaggerLevel(hitboxType, forcedHeavyStagger || sawmanHeavyStagger);
            pendingStandingStaggerBodyTechnique = !UsesNativeBodyTechnique && (sawmanHeavyStagger || !criticalStandingStagger || criticalStaggerOpensBodyTechnique);
        }
        else
        {
            if (sawmanKneelStagger)
            {
                accumulatedPoiseDamage = 0f;
                accumulatedLegDamage = 0f;
                sawmanKneelDamage = 0f;
                pendingHitDirection = ResolveSawmanKneelHitDirection(hitboxType, hitPoint, resolvedSource);
            }
            else if (forcedNextHitDirection >= 0)
            {
                pendingHitDirection = forcedNextHitDirection;
            }
            else
            {
                pendingHitDirection = EnemyHitbox.ToHitDir(hitboxType, hitPoint, transform);
                if (disarm)
                {
                    pendingHitDirection = ArmedDisarmHitDirection;
                }
                else if (armedStandingHit && shouldEnterCrawl && hitboxType == HitboxType.LeftLeg)
                {
                    pendingHitDirection = ArmedFallingLeftLegHitDirection;
                }
                else if (armedStandingHit && shouldEnterCrawl && hitboxType == HitboxType.RightLeg)
                {
                    pendingHitDirection = ArmedFallingRightLegHitDirection;
                }
                else if (armedStandingHit && hitboxType == HitboxType.LeftLeg)
                {
                    pendingHitDirection = ArmedStandingLeftLegHitDirection;
                }
                else if (armedStandingHit && hitboxType == HitboxType.RightLeg)
                {
                    pendingHitDirection = ArmedStandingRightLegHitDirection;
                }
                else if (UsesNativeBodyTechnique && !pendingCrawl && !shouldEnterCrawl)
                {
                    if (hitboxType == HitboxType.LeftLeg)
                    {
                        pendingHitDirection = NativeLeftLegFlinchDirection;
                    }
                    else if (hitboxType == HitboxType.RightLeg)
                    {
                        pendingHitDirection = NativeRightLegFlinchDirection;
                    }
                    else if (hitboxType == HitboxType.Chest || hitboxType == HitboxType.Pelvis)
                    {
                        if (HasNativeBodyHitStates())
                        {
                            pendingHitDirection = EnemyHitbox.ToBodyHitDir(hitPoint, resolvedSource, transform,
                                NativeBodyFrontHitDirection, NativeBodyBackHitDirection,
                                NativeBodyLeftHitDirection, NativeBodyRightHitDirection);
                        }
                        else
                        {
                            pendingHitDirection = ResolveLegacyChestArmHitDir(hitPoint);
                        }
                    }
                }
                else if (hitboxType == HitboxType.Chest)
                {
                    if (HasNativeBodyHitStates())
                    {
                        pendingHitDirection = EnemyHitbox.ToBodyHitDir(hitPoint, resolvedSource, transform,
                            NativeBodyFrontHitDirection, NativeBodyBackHitDirection,
                            NativeBodyLeftHitDirection, NativeBodyRightHitDirection);
                    }
                    else
                    {
                        pendingHitDirection = ResolveLegacyChestArmHitDir(hitPoint);
                    }
                }
            }

            pendingStaggerDirection = 0;
            pendingStaggerLevel = 0;
            pendingStandingStaggerBodyTechnique = false;
        }

        MarkDamageReactionPending(shouldEnterCrawl, hitboxType, resolvedSource);
        if (upgradeStandingHit || (continuingHit && strongerReaction))
        {
            // 已在受击任务中时，行为树不会再次调用 OnStart，需要立即进入新的硬直状态。
            ActionCoordinator.RequestAction(GameArchitecture.ActionKind.HitReaction, "追加命中升级受击动作");
        }
    }

    internal HitboxType PhaseFourHitRegion { get; private set; } = HitboxType.Chest;

    internal float PhaseFourHitAngle { get; private set; }
    internal bool PhaseFourHeavyHit { get; private set; }

    private void MarkDamageReactionPending(bool shouldEnterCrawl, HitboxType hitboxType, Vector3 source)
    {
        pendingCrawl = pendingCrawl || shouldEnterCrawl;
        PhaseFourHitRegion = hitboxType;
        PhaseFourHeavyHit = pendingStandingStagger || pendingStaggerLevel >= 2;
        PhaseFourHitAngle = 0f;
        if (source != default)
        {
            Vector3 local = transform.InverseTransformDirection(source - transform.position);
            PhaseFourHitAngle = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
        }
        pendingHit = true;
        hitFinished = false;
        accumulatedPoiseDamage = 0f;
        ActionCoordinator.RevokePreviousAnimationCallback();
        hitReactionImmuneUntil = Time.time + hitReactionImmunity;
        global::EnemyAIManager receiverValue10 = EnemyAIManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue10, null))
        {
            receiverValue10.ReleaseCombatReservation(host);
        }

        if (CanLogMovementDiagnostic)
        {
            DiagLog("受击标记", $"pendingHit={pendingHit}, pendingCrawl={pendingCrawl}, pendingStandUp={pendingStandUp}, " + $"pendingTripOver={pendingTripOver}, permanentCrawl={permanentCrawl}, " + $"允许体术={pendingStandingStaggerBodyTechnique}, HitDir={pendingHitDirection}");
        }
    }

    private int cachedKneelStateForBodyTechnique;
    private float cachedKneelStateTime = float.NegativeInfinity;
    private bool pendingSawKneelExitCrossfade;

    internal int ReadCurrentKneelState()
    {
        if (currentNativeBodyReaction == NativeBodyReaction.LeftKneel)
        {
            return 1;
        }

        if (currentNativeBodyReaction == NativeBodyReaction.RightKneel)
        {
            return 2;
        }

        return AnimationPresenter.ReadActiveKneelStateFromAnimator();
    }

    internal int CaptureBodyTechniqueKneelState()
    {
        int captured = ReadCurrentKneelState();
        if (captured > 0)
        {
            cachedKneelStateForBodyTechnique = captured;
            cachedKneelStateTime = Time.time;
        }

        return captured;
    }

    internal int ConsumeCachedBodyTechniqueKneelState()
    {
        int live = ReadCurrentKneelState();
        if (live > 0)
        {
            cachedKneelStateForBodyTechnique = 0;
            cachedKneelStateTime = float.NegativeInfinity;
            return live;
        }

        if (cachedKneelStateForBodyTechnique > 0 && Time.time - cachedKneelStateTime <= 1.2f)
        {
            int captured = cachedKneelStateForBodyTechnique;
            cachedKneelStateForBodyTechnique = 0;
            cachedKneelStateTime = float.NegativeInfinity;
            return captured;
        }

        cachedKneelStateForBodyTechnique = 0;
        cachedKneelStateTime = float.NegativeInfinity;
        return 0;
    }

    internal void TakeBodyTechniqueDamage(float damage, Vector3 hitPoint)
    {
        int capturedKneel = ReadCurrentKneelState();
        cachedKneelStateForBodyTechnique = capturedKneel;
        if (capturedKneel > 0)
        {
            cachedKneelStateTime = Time.time;
            if (missionEnemyType == MissionEnemyType.Sawman)
            {
                pendingSawKneelExitCrossfade = true;
            }
        }
        else
        {
            cachedKneelStateTime = float.NegativeInfinity;
        }

        // 体术命中的受击语音不允许被全局语音间隔吞掉：
        // 踢击总发生在敌人攻击/吼叫刚结束之后，1.5 秒冷却几乎必然拦截
        AnimationPresenter.AllowLowerOnceVoiceBypassCooldown();
        TakeHeavyFrontDamage(damage, hitPoint);
    }

    internal void TakeHeavyFrontDamage(float damage, Vector3 hitPoint)
    {
        if (cachedKneelStateForBodyTechnique == 0 || Time.time - cachedKneelStateTime > 0.05f)
        {
            int capturedKneel = ReadCurrentKneelState();
            if (capturedKneel > 0)
            {
                cachedKneelStateForBodyTechnique = capturedKneel;
                cachedKneelStateTime = Time.time;
                if (missionEnemyType == MissionEnemyType.Sawman)
                {
                    pendingSawKneelExitCrossfade = true;
                }
            }
        }

        forcedNextHitDirection = 5;
        try
        {
            float before = currentHealth;
            TakeDamage(damage, hitPoint, HitboxType.Chest);
            if (currentHealth > 0f && currentHealth < before)
            {
                InterruptRevivalOnHeavyHit(transform.position + transform.forward);
            }
        }
        finally
        {
            forcedNextHitDirection = -1;
        }
    }

    internal int ResolveStaggerLevel(HitboxType hitboxType, bool forcedHeavyStagger)
    {
        if (forcedHeavyStagger)
        {
            return 2;
        }

        if (hitboxType == HitboxType.Head)
        {
            return 1;
        }
        else
        {
            return 0;
        }
    }

    internal bool ShouldTriggerCriticalStagger(HitboxType hitboxType, float damage)
    {
        float resolvedDamageFloor = criticalStaggerDamageFloor;
        if (UsesSawmanHitToughness())
        {
            resolvedDamageFloor += sawmanCriticalDamageFloorBonus;
        }

        if (!enableCriticalStagger || Time.time < nextCriticalStaggerAllowedTime || damage < resolvedDamageFloor)
        {
            return false;
        }

        float chance;
        if (hitboxType == HitboxType.Head)
        {
            chance = headCriticalStaggerChance;
        }
        else
        {
            if (hitboxType == HitboxType.Chest || hitboxType == HitboxType.Pelvis || hitboxType == HitboxType.LeftArm || hitboxType == HitboxType.RightArm)
            {
                chance = bodyCriticalStaggerChance;
            }
            else
            {
                chance = 0f;
            }
        }

        if (UsesSawmanHitToughness())
        {
            float previousValue14 = chance;
            // 分支选出的电锯敌人头部暴击硬直概率倍率。
            float selectedValue15;
            if (hitboxType == HitboxType.Head)
            {
                selectedValue15 = sawmanHeadCriticalStaggerChanceMultiplier;
            }
            else
            {
                selectedValue15 = sawmanBodyCriticalStaggerChanceMultiplier;
            }

            chance = (float)(previousValue14 * selectedValue15);
        }

        if (chance <= 0f || UnityEngine.Random.value > chance)
        {
            return false;
        }

        nextCriticalStaggerAllowedTime = Time.time + criticalStaggerCooldown;
        return true;
    }

    internal bool UsesSawmanHitToughness()
    {
        return useSawmanHitToughness && missionEnemyType == MissionEnemyType.Sawman;
    }

    internal float ResolveHitPoiseResistanceMultiplier()
    {
        if (UsesSawmanHitToughness())
        {
            return Mathf.Clamp01(sawmanPoiseDamageMultiplier);
        }
        else
        {
            return 1f;
        }
    }

    internal float ResolveHitReactionThreshold()
    {
        float multiplier;
        if (UsesSawmanHitToughness())
        {
            multiplier = Mathf.Max(1f, sawmanHitReactionThresholdMultiplier);
        }
        else if (HealthModule != null && HealthModule.LifePhase == GameArchitecture.EnemyLifePhase.Revived)
        {
            // 与既有复起部位失衡倍率一致，不再通过恢复额外生命延长战斗。
            multiplier = 2f;
        }
        else
        {
            multiplier = 1f;
        }

        return staggerThreshold * multiplier;
    }

    private static readonly int HashHitBodyFrontState = Animator.StringToHash("Base Layer.HitReact.Hit_Body_Front");

    private bool HasNativeBodyHitStates()
    {
        return anim != null && anim.HasState(0, HashHitBodyFrontState);
    }

    private int ResolveLegacyChestArmHitDir(Vector3 hitPoint)
    {
        if (transform == null || hitPoint == default)
        {
            if (UnityEngine.Random.value < 0.5f)
            {
                return 1;
            }
            else
            {
                return 2;
            }
        }

        float localX = transform.InverseTransformPoint(hitPoint).x;
        if (localX <= 0f)
        {
            return 1;
        }
        else
        {
            return 2;
        }
    }

    internal int ResolveStaggerDirection(Vector3 hitNormal, Vector3 hitPoint)
    {
        return ResolveStaggerDirection(hitNormal, hitPoint, default);
    }

    internal int ResolveStaggerDirection(Vector3 hitNormal, Vector3 hitPoint, Vector3 sourcePosition)
    {
        // 优先依据攻击来源或相对敌人的方位，避免表面法线在边缘处误判左右。
        Vector3 worldDirection = Vector3.zero;
        if (sourcePosition != default)
        {
            worldDirection = sourcePosition - transform.position;
            worldDirection.y = 0f;
        }

        if (worldDirection.sqrMagnitude <= 0.0001f)
        {
            worldDirection = hitNormal;
            worldDirection.y = 0f;
        }

        if (worldDirection.sqrMagnitude <= 0.0001f && hitPoint != default)
        {
            worldDirection = hitPoint - transform.position;
            worldDirection.y = 0f;
        }

        if (worldDirection.sqrMagnitude <= 0.0001f)
        {
            worldDirection = transform.forward;
        }

        Vector3 localDirection = transform.InverseTransformDirection(worldDirection.normalized);
        if (Mathf.Abs(localDirection.z) >= Mathf.Abs(localDirection.x))
        {
            if (localDirection.z >= 0f)
            {
                return 0;
            }
            else
            {
                return 1;
            }
        }

        if (localDirection.x < 0f)
        {
            return 2;
        }
        else
        {
            return 3;
        }
    }

    internal bool CanAttack()
    {
        EnemyAIManager manager = EnemyAIManager.Instance;
        return CanStartStandingAttack() && manager != null && manager.CanAcquireAttackReservation(host);
    }

    internal bool CanStartStandingAttack()
    {
        if (chainsawBridge != null && (!chainsawBridge.HasStartedChainsaw || chainsawBridge.InPlaceIntimidationMiddle))
        {
            return false;
        }

        if (!host.ShouldChasePlayer || !CanEvaluateStandingCombatAction || host.IsNavigationTraversalProtected ||
            !IsAttackReady || !IsStandingAttackSurfaceStable())
        {
            return false;
        }

        if (host.HasSiegeBreachOrder)
        {
            return ResolveSiegeDoor() != null;
        }
        return ResolveSiegeDoor() != null || IsPlayerWithinAttackStartRange() &&
            CanEngagePlayerAtCloseRange() && CanReachWithStandingPose();
    }

    internal bool CanCrawlAttack()
    {
        EnemyAIManager manager = EnemyAIManager.Instance;
        return CanStartCrawlAttack() && manager != null && manager.CanAcquireAttackReservation(host);
    }

    internal bool CanStartCrawlAttack()
    {
        if (!CanEvaluateCrawlCombatAction || !IsAttackReady || !IsPlayerWithinAttackStartRange())
        {
            return false;
        }

        bool isBodyContact = IsPlayerWithinBodyContactRange();
        return (isBodyContact || !RequiresNavigationTraversalToPlayer()) &&
            IsFacingPlayerForCrawlAttack() && CanEngagePlayerAtCloseRange();
    }

    private bool skipNextStaggerTriggerPresentation;

    private bool IsAnimatorInStaggerState()
    {
        return AnimationPresenter.IsInStaggerState();
    }

    internal void BeginHit()
    {
        if (!pendingHit || IsDead)
        {
            if (CanLogMovementDiagnostic)
            {
                DiagLog("BeginHit", $"跳过: pendingHit={pendingHit}, IsDead={IsDead}");
            }

            return;
        }

        bool consumeSkipStaggerTrigger = skipNextStaggerTriggerPresentation;
        skipNextStaggerTriggerPresentation = false;
        bool consumeSawKneelExitCrossfade = pendingSawKneelExitCrossfade;
        pendingSawKneelExitCrossfade = false;

        if (CanLogMovementDiagnostic)
        {
            DiagLog("BeginHit", $"进入: pendingCrawl={pendingCrawl}, pendingTripOver={pendingTripOver}, HitDir={pendingHitDirection}");
        }

        staggerRecoveryStartedTime = float.NegativeInfinity;
        StopAndClearMovement();
        global::EnemyAIManager receiverValue20 = EnemyAIManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue20, null))
        {
            receiverValue20.ReleaseCombatReservation(host);
        }

        host.InterruptDedicatedWeaponPose(false);
        SetObservableState(VillagerState.Staggered);
        currentNativeBodyReaction = pendingNativeBodyReaction;
        pendingNativeBodyReaction = NativeBodyReaction.None;
        nativeBodyReactionAction = ActionCoordinator.CurrentHandle;
        currentStandingStaggerBodyTechnique = pendingStandingStagger && pendingStandingStaggerBodyTechnique;
        if (currentStandingStaggerBodyTechnique)
        {
            float window;
            if (pendingFlashDuration > 0f)
            {
                window = pendingFlashDuration;
            }
            else if (UsesSawmanHitToughness())
            {
                window = eliteBodyTechniqueWindow;
            }
            else
            {
                window = normalBodyTechniqueWindow;
            }

            bodyTechniqueWindowEndTime = Time.time + Mathf.Max(0.2f, window);
        }
        else
        {
            bodyTechniqueWindowEndTime = 0f;
        }

        pendingFlashDuration = 0f;
        deferredStandingHitCompletion = false;
        // 分支选出的敌人移动模式的完全已停止。
        global::EnemyMovementMode selectedValue23;
        if (pendingStandingStagger)
        {
            // 重冲击与体术兜底硬直需要保留动作根位移与外部击退，避免原地踏步。
            if (pendingHitDirection == 5 || pendingStaggerLevel >= 2
                || host.PhaseFourRangedHost != null || host.IsPhaseFourPlagaActive)
            {
                selectedValue23 = EnemyMovementMode.ActionRootMotion;
            }
            else
            {
                selectedValue23 = EnemyMovementMode.FullyStopped;
            }
        }
        else
        {
            if (pendingCrawl)
            {
                selectedValue23 = EnemyMovementMode.FullRootMotion;
            }
            else
            {
                selectedValue23 = EnemyMovementMode.ActionRootMotion;
            }
        }

        SetMovementMode(selectedValue23);
        hitFinished = false;
        if (anim != null)
        {
            int effectiveHitDirection = pendingHitDirection;
            if (effectiveHitDirection >= NativeBodyFrontHitDirection
                && effectiveHitDirection <= NativeBodyRightHitDirection
                && !HasNativeBodyHitStates())
            {
                if (effectiveHitDirection == NativeBodyRightHitDirection)
                {
                    effectiveHitDirection = 2;
                }
                else
                {
                    effectiveHitDirection = 1;
                }
            }

            AnimationPresenter.SetIntegerValue(HashHitDir, effectiveHitDirection);
            if (staggerTriggerParameterAvailable)
            {
                AnimationPresenter.SetIntegerValue(HashStaggerDirection, pendingStaggerDirection);
                AnimationPresenter.SetIntegerValue(HashStaggerLevel, pendingStaggerLevel);
            }

            AnimationPresenter.SetBoolean(HashIsCrawl, pendingCrawl);
            AnimationPresenter.SetBoolean(HashCanTripOver, pendingTripOver);
            AnimationPresenter.SetBoolean(HashATK, false);
            AnimationPresenter.SetBoolean(HashHIT, true);
            bool nativeReactionPresented = AnimationPresenter.TryPresentNativeBodyReaction(currentNativeBodyReaction);
            bool alreadyInStagger = consumeSkipStaggerTrigger && IsAnimatorInStaggerState();
            if (!nativeReactionPresented && consumeSawKneelExitCrossfade && pendingStandingStagger && anim != null
                && missionEnemyType == MissionEnemyType.Sawman)
            {
                AnimationPresenter.CrossFadeStaggerStateImmediate("Base Layer.Stagger.Stagger_Heavy_Front", 0.22f, 0f, false);
            }
            else if (!nativeReactionPresented && pendingStandingStagger && staggerTriggerParameterAvailable)
            {
                if (!alreadyInStagger)
                {
                    AnimationPresenter.TriggerPresentation(HashStaggerTrigger);
                }
            }
            else if (!nativeReactionPresented && pendingStandingStagger)
            {
                AnimationPresenter.SetIntegerValue(HashHitDir, 5);
                if (!alreadyInStagger)
                {
                    AnimationPresenter.TriggerPresentation(HashHitTrigger);
                }
            }
            else if (!nativeReactionPresented)
            {
                AnimationPresenter.TriggerPresentation(HashHitTrigger);
            }
        }

        if (CanLogMovementDiagnostic)
        {
            DiagLog("BeginHit", $"退出: 状态={observableState}, 移动模式={CurrentMovementMode}, " + $"IsCrawl={pendingCrawl}, CanTripOver={pendingTripOver}");
        }
    }

    internal void ConsumeHit()
    {
        // 旧行为树任务的退出回调不能夺走原版接触或倒地动作。
        if (NativeCombatActive)
        {
            return;
        }

        if (CanLogMovementDiagnostic)
        {
            DiagLog("ConsumeHit", $"进入: pendingCrawl={pendingCrawl}, fullyAware={fullyAwareOfPlayer}, " + $"Player={Player != null}, inCombatHoldRange={Player != null && IsPlayerWithinCombatHoldRange()}");
        }

        bool shouldBlendStandingStaggerRecovery = pendingStandingStagger;
        ClearNativeBodyReaction();
        PhaseFourHitRegion = HitboxType.Chest;
        PhaseFourHitAngle = 0f;
        PhaseFourHeavyHit = false;
        pendingHit = false;
        hitFinished = false;
        pendingTripOver = false;
        pendingStandingStagger = false;
        pendingStandingStaggerBodyTechnique = false;
        currentStandingStaggerBodyTechnique = false;
        bodyTechniqueWindowEndTime = 0f;
        deferredStandingHitCompletion = false;
        pendingStaggerDirection = 0;
        pendingStaggerLevel = 0;
        if (anim != null)
        {
            AnimationPresenter.SetBoolean(HashHIT, false);
            AnimationPresenter.SetBoolean(HashCanTripOver, false);
            AnimationPresenter.ClearTrigger(HashHitTrigger);
            if (staggerTriggerParameterAvailable)
            {
                AnimationPresenter.ClearTrigger(HashStaggerTrigger);
            }
        }

        if (WillPursueAfterHit())
        {
            if (CanLogMovementDiagnostic)
            {
                DiagLog("ConsumeHit", "受击结束→进入追击(BeginChase)");
            }

            BeginChase();
            if (shouldBlendStandingStaggerRecovery)
            {
                staggerRecoveryStartedTime = Time.time;
                ctx.TargetMoveSpeed = 0f;
            }

            RefreshChaseDestination();
        }
        else
        {
            if (CanLogMovementDiagnostic)
            {
                DiagLog("ConsumeHit", $"受击结束→未进入追击: pendingCrawl={pendingCrawl}, " + $"fullyAware={fullyAwareOfPlayer}, " + $"inCombatHoldRange={Player != null && IsPlayerWithinCombatHoldRange()}");
            }
        }
    }

    internal void BeginPairedSurvivorStagger(float blendSeconds = 0.14f)
    {
        if (IsDead)
        {
            return;
        }

        staggerRecoveryStartedTime = float.NegativeInfinity;
        StopAndClearMovement();
        global::EnemyAIManager aiManager = EnemyAIManager.Instance;
        if (!global::System.Object.ReferenceEquals(aiManager, null))
        {
            aiManager.ReleaseCombatReservation(host);
        }

        ClearNativeBodyReaction();
        pendingCrawl = false;
        pendingTripOver = false;
        pendingStandingStagger = true;
        pendingStandingStaggerBodyTechnique = false;
        currentStandingStaggerBodyTechnique = false;
        bodyTechniqueWindowEndTime = 0f;
        deferredStandingHitCompletion = false;
        pendingHitDirection = 0;
        pendingStaggerDirection = 0;
        pendingStaggerLevel = 1;
        PhaseFourHitRegion = HitboxType.Chest;
        PhaseFourHitAngle = 0f;
        PhaseFourHeavyHit = false;
        pendingHit = true;
        hitFinished = false;
        skipNextStaggerTriggerPresentation = true;
        SetObservableState(VillagerState.Staggered);
        SetMovementMode(EnemyMovementMode.ActionRootMotion);
        ApplyPairedSurvivorStaggerAnimator(true, Mathf.Max(0.05f, blendSeconds), 0.04f, true);
    }

    internal void MaintainPairedSurvivorStaggerState(bool restoreAnimatorIfIdle)
    {
        if (IsDead || !HasUnfinishedStandingHit)
        {
            return;
        }

        SetObservableState(VillagerState.Staggered);
        SetMovementMode(EnemyMovementMode.ActionRootMotion);
        skipNextStaggerTriggerPresentation = true;
        bool needCrossfade = restoreAnimatorIfIdle && !IsAnimatorInStaggerState();
        ApplyPairedSurvivorStaggerAnimator(needCrossfade, 0.08f, 0.14f, false);
    }

    private void ApplyPairedSurvivorStaggerAnimator(bool crossfadeStagger, float blendSeconds, float normalizedOffset, bool updateNow)
    {
        if (anim == null)
        {
            return;
        }

        AnimationPresenter.SetIntegerValue(HashHitDir, 0);
        if (staggerTriggerParameterAvailable)
        {
            AnimationPresenter.SetIntegerValue(HashStaggerDirection, 0);
            AnimationPresenter.SetIntegerValue(HashStaggerLevel, 1);
        }

        AnimationPresenter.SetBoolean(HashIsCrawl, false);
        AnimationPresenter.SetBoolean(HashCanTripOver, false);
        AnimationPresenter.SetBoolean(HashATK, false);
        AnimationPresenter.SetBoolean(HashHIT, true);
        if (crossfadeStagger)
        {
            AnimationPresenter.CrossFadeStaggerStateImmediate("Base Layer.Stagger.Stagger_Body_Front", blendSeconds, normalizedOffset, updateNow);
        }
    }

    internal void BeginCrawl()
    {
        if (IsDead)
        {
            if (CanLogMovementDiagnostic)
            {
                DiagLog("BeginCrawl", "跳过: IsDead=true");
            }

            global::EnemyColliderController receiverValue24 = colliderCtrl;
            if (!global::System.Object.ReferenceEquals(receiverValue24, null))
            {
                receiverValue24.SetDisabled();
            }

            return;
        }

        if (!supportsCrawl)
        {
            if (CanLogMovementDiagnostic)
            {
                DiagLog("BeginCrawl", "跳过: supportsCrawl=false");
            }

            pendingCrawl = false;
            pendingStandUp = false;
            if (ctx != null)
            {
                crawlPose = false;
                ctx.HasCrawlMoveIntent = false;
            }

            AnimationPresenter.SetBoolean(HashIsCrawl, false);
            global::EnemyColliderController receiverValue25 = colliderCtrl;
            if (!global::System.Object.ReferenceEquals(receiverValue25, null))
            {
                receiverValue25.SetStanding();
            }

            return;
        }

        if (CanLogMovementDiagnostic)
        {
            DiagLog("BeginCrawl", $"进入: permanentCrawl={permanentCrawl}");
        }

        pendingCrawl = true;
        global::EnemyAIManager receiverValue26 = EnemyAIManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue26, null))
        {
            receiverValue26.ReleaseCombatReservation(host);
        }

        pendingStandUp = false;
        SetObservableState(VillagerState.Crawl);
        SetMovementMode(EnemyMovementMode.CrawlCodeDriven);
        host.ResetCrawlOrientationCache();
        crawlPose = true;
        ctx.HasCrawlMoveIntent = true;
        global::EnemyColliderController receiverValue27 = colliderCtrl;
        if (!global::System.Object.ReferenceEquals(receiverValue27, null))
        {
            receiverValue27.SetCrawl();
        }

        SnapToGround();
        AnimationPresenter.SetBoolean(HashIsCrawl, true);
        if (agent != null)
        {
            agent.isStopped = false;
        }

        if (CanLogMovementDiagnostic)
        {
            DiagLog("BeginCrawl", $"退出: 状态={observableState}, 移动模式={CurrentMovementMode}, " + $"IsCrawl={ctx.IsCrawl}, permanentCrawl={permanentCrawl}");
        }
    }

    internal void RequestStandUp()
    {
        if (permanentCrawl)
        {
            if (CanLogMovementDiagnostic)
            {
                DiagLog("RequestStandUp", "跳过: permanentCrawl=true, 永久爬行不允许起身");
            }

            return;
        }

        if (CanLogMovementDiagnostic)
        {
            DiagLog("RequestStandUp", "进入: 请求起身");
        }

        pendingCrawl = false;
        pendingStandUp = true;
        global::EnemyAIManager receiverValue28 = EnemyAIManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue28, null))
        {
            receiverValue28.ReleaseCombatReservation(host);
        }

        crawlPose = false;
        ctx.HasCrawlMoveIntent = false;
        AnimationPresenter.SetBoolean(HashIsCrawl, false);
        StopAndClearMovement();
        // 起身动画包含约零点七六米的纵向根位移。使用动作根运动只保留
        // 水平位移并持续贴地，避免模型先被抬高再被地面校正瞬间拉回。
        SetMovementMode(EnemyMovementMode.ActionRootMotion);
    }

    internal void BeginStandUp()
    {
        if (IsDead)
        {
            if (CanLogMovementDiagnostic)
            {
                DiagLog("BeginStandUp", "跳过: IsDead");
            }

            return;
        }

        if (CanLogMovementDiagnostic)
        {
            DiagLog("BeginStandUp", "进入");
        }

        SetObservableState(VillagerState.StandUp);
        SetMovementMode(EnemyMovementMode.ActionRootMotion);
        standUpFinished = false;
        StopAndClearMovement();
        AnimationPresenter.SetBoolean(HashIsCrawl, false);
    }

    internal void CompleteStandUp()
    {
        if (permanentCrawl)
        {
            if (CanLogMovementDiagnostic)
            {
                DiagLog("CompleteStandUp", "跳过: permanentCrawl=true, 永久爬行不允许完成起身");
            }

            return;
        }

        if (CanLogMovementDiagnostic)
        {
            DiagLog("CompleteStandUp", "进入: 起身完成");
        }

        pendingStandUp = false;
        accumulatedLegDamage = Mathf.Min(accumulatedLegDamage, legCollapseDamage * 0.25f);
        global::EnemyColliderController receiverValue29 = colliderCtrl;
        if (!global::System.Object.ReferenceEquals(receiverValue29, null))
        {
            receiverValue29.SetStanding();
        }

        SnapToGround();
        standUpStabilizationEndsAt = Time.time + Mathf.Max(0f, standUpStabilizationDuration);
        ActionCoordinator.ResumeAfterStandUp();
    }

    internal void CancelStandUpAndResumeCrawl()
    {
        if (IsDead)
        {
            return;
        }

        if (CanLogMovementDiagnostic)
        {
            DiagLog("CancelStandUp", "起身超时→恢复爬行");
        }

        pendingStandUp = false;
        pendingCrawl = true;
        standUpFinished = false;
        crawlPose = true;
        ctx.HasCrawlMoveIntent = true;
        SetObservableState(VillagerState.Crawl);
        SetMovementMode(EnemyMovementMode.CrawlCodeDriven);
        host.ResetCrawlOrientationCache();
        global::EnemyColliderController receiverValue30 = colliderCtrl;
        if (!global::System.Object.ReferenceEquals(receiverValue30, null))
        {
            receiverValue30.SetCrawl();
        }

        AnimationPresenter.SetBoolean(HashATK, false);
        AnimationPresenter.SetBoolean(HashIsCrawl, true);
        if (agent != null)
        {
            agent.isStopped = false;
        }

        SnapToGround();
    }

    internal void ForceCrawlPoseAfterQTE()
    {
        if (IsDead || !supportsCrawl)
        {
            return;
        }

        pendingCrawl = true;
        pendingStandUp = false;
        pendingTripOver = false;
        if (ctx != null)
        {
            crawlPose = true;
            ctx.HasCrawlMoveIntent = true;
        }

        SetObservableState(VillagerState.Crawl);
        SetMovementMode(EnemyMovementMode.CrawlCodeDriven);
        host.ResetCrawlOrientationCache();
        global::EnemyColliderController receiverValue31 = colliderCtrl;
        if (!global::System.Object.ReferenceEquals(receiverValue31, null))
        {
            receiverValue31.SetCrawl();
        }

        if (anim != null)
        {
            AnimationPresenter.SetBoolean(HashATK, false);
            AnimationPresenter.SetBoolean(HashHIT, false);
            AnimationPresenter.SetBoolean(HashIsCrawl, true);
            AnimationPresenter.SetBoolean(HashCanTripOver, false);
            PlayCrawlIdleImmediately();
        }

        SnapToGround();
    }

    internal bool TryResolvePitchforkAssist(Vector3 point, float damage)
    {
        if (rearAssistSession == 0)
        {
            return false;
        }
        if (Player != null && Player.TryGetComponent<IPlayerQTEGateway>(out var gateway))
        {
            gateway.CommitRearHelperHit(host, rearAssistSession, damage, point, -transform.forward);
        }
        return true;
    }

    private int rearAssistSession;
    internal bool BeginAttack()
    {
        SiegeDoorModule.BeginAttackSession();
        DoorController activeSiegeDoor = SiegeDoorModule.ActiveDoor;
        rearAssistSession = 0;
        if (Player != null && Player.TryGetComponent<IPlayerQTEGateway>(out var rearPair) && rearPair.IsRearHelper(host))
        {
            rearAssistSession = rearPair.CurrentSessionId;
        }
        if (rearAssistSession == 0 && HealthModule.LifePhase == GameArchitecture.EnemyLifePhase.Revived)
        {
            return TryBeginGrabAttack(Player, QTEKind.FrontGrab);
        }

        bool useDedicatedMelee = (rearAssistSession == 0 || host.UsesPitchfork) && activeSiegeDoor == null
            && (host.UsesPitchfork || host.PhaseFourRangedHost is GameArchitecture.IEnemyPhaseFourMeleeHost || host.IsPhaseFourPlagaActive);
        if (useDedicatedMelee)
        {
            // 切换状态会签发新动作编号，必须用切换后的凭证启动专用动画和命中窗。
            VillagerState previousState = CurrentState;
            SetObservableState(VillagerState.Attack);
            if (!host.TryStartPhaseFourMeleeAttack(PlayerDistance, ActionCoordinator.CurrentHandle))
            {
                SetObservableState(previousState);
                return false;
            }

            KnifeIncomingAttackId++;
            CaptureAttackRecoveryAnchor();
            ActionCoordinator.ExitCombatOccupancy();
            StopAndClearMovement();
            SetMovementMode(EnemyMovementMode.FullyStopped);
            attackFinished = false;
            phaseFourAttackStarted = true;
            if (rearAssistSession == 0 && enableKnifeParry && Player != null)
            {
                float contactSeconds = host.ReadParryContactSeconds();
                LeonCombat playerCombat = Player.GetComponent<LeonCombat>();
                if (contactSeconds > 0f && playerCombat != null && playerCombat.knifeModule != null && playerCombat.knifeModule.Ready)
                {
                    var prompt = CreateKnifeIncomingAttack(0, attackDamage, transform.position + Vector3.up, transform.forward);
                    prompt.canParry = true;
                    prompt.category = GameArchitecture.KnifeIncomingAttackCategory.OutwardDeflection;
                    prompt.expectedContactTime = Time.timeAsDouble + contactSeconds;
                    playerCombat.knifeModule.RegisterIncomingAttackPrompt(prompt);
                }
            }
            attackRecoveryPending = true;
            lastAttackTime = Time.time;
            FacePlayerImmediately();
            PlayVoice(ZombieVoiceType.Attack);
            return true;
        }

        int attackIndex;
        if (chainsawBridge != null)
        {
            float attackDistance = PlayerDistance;
            if (activeSiegeDoor != null)
            {
                attackDistance = Vector3.Distance(transform.position, activeSiegeDoor.PassageCenter);
            }
            if (rearAssistSession > 0 && standingAttackAnimationCount >= 2)
            {
                // 协攻使用首个接触标记在第 44 帧的单击，避免随机长动作跨过配对结束点。
                attackIndex = 1;
            }
            else
            {
                attackIndex = chainsawBridge.SelectAttackIndex(attackDistance, standingAttackAnimationCount);
            }
        }
        else
        {
            attackIndex = SelectStandingAttack();
            if (attackIndex < 0)
            {
                return false;
            }
        }

        phaseFourAttackStarted = false;
        KnifeIncomingAttackId++;
        CaptureAttackRecoveryAnchor();
        ActionCoordinator.ExitCombatOccupancy();
        StopAndClearMovement();
        SetObservableState(VillagerState.Attack);
        SetMovementMode(EnemyMovementMode.ActionRootMotion);
        attackFinished = false;
        attackHitMask = 0;
        normalSwingHitHasRecoverWindow = false;
        standingParryWindowOpen = false;
        lastAttackTime = Time.time;
        if (activeSiegeDoor != null)
        {
            host.ArchitectureInvokeFacePosition(activeSiegeDoor.PassageCenter, 50f);
        }
        else
        {
            FacePlayerImmediately();
        }

        AnimationPresenter.SetIntegerValue(HashAttackIndex, attackIndex);
        currentKnifeAttackMove = attackIndex;
        ResetKnifeContactTimeline();
        AnimationPresenter.SetBoolean(HashATK, true);
        if (activeSiegeDoor == null && PerceptionModule != null)
        {
            PerceptionModule.MarkPersonallyDetectedPlayer();
        }

        PlayVoice(ZombieVoiceType.Attack);
        return true;
    }

    internal bool BeginCrawlAttack()
    {
        if (!supportsCrawl)
        {
            return false;
        }

        phaseFourAttackStarted = false;
        KnifeIncomingAttackId++;
        ActionCoordinator.ExitCombatOccupancy();
        StopAndClearMovement();
        pendingCrawl = true;
        crawlPose = true;
        global::EnemyColliderController receiverValue33 = colliderCtrl;
        if (!global::System.Object.ReferenceEquals(receiverValue33, null))
        {
            receiverValue33.SetCrawl();
        }

        SetObservableState(VillagerState.CrawlAttack);
        SetMovementMode(EnemyMovementMode.ActionRootMotion);
        attackFinished = false;
        attackHitMask = 0;
        lastAttackTime = Time.time;
        FacePlayerImmediately();
        AnimationPresenter.SetFloatValue(HashMoveSpeed, 0f);
        AnimationPresenter.SetBoolean(HashIsCrawl, true);
        AnimationPresenter.SetBoolean(HashATK, true);
        if (SiegeDoorModule.ActiveDoor == null && PerceptionModule != null)
        {
            PerceptionModule.MarkPersonallyDetectedPlayer();
        }

        PlayVoice(ZombieVoiceType.Attack);
        return true;
    }

    internal void EndAttack()
    {
        // 旧行为树任务的退出回调不能夺走原版接触或倒地动作。
        if (NativeCombatActive)
        {
            return;
        }

        if (host == null)
        {
            return;
        }

        standingParryWindowOpen = false;
        HandleOnParryWindowClose();
        if (anim != null)
        {
            AnimationPresenter.SetBoolean(HashATK, false);
        }

        if (EnemyAIManager.HasInstance)
        {
            EnemyAIManager.Instance.ReleaseAttack(host, ActionCoordinator.CurrentHandle);
        }

        if (phaseFourAttackStarted && host.IsPhaseFourMeleeAttackActive)
        {
            host.CancelPhaseFourMeleeAttack(ActionCoordinator.CurrentHandle);
        }

        attackFinished = true;
        phaseFourAttackStarted = false;
        // 行为树停用与场景卸载只能结束动作，不能再访问玩家、贴地或发起追击。
        if (!ActionCoordinator.CanReceiveRequest || !host.isActiveAndEnabled || !isActiveAndEnabled || !gameObject.activeInHierarchy || !gameObject.scene.isLoaded || behaviorTree == null || !behaviorTree.isActiveAndEnabled)
        {
            attackRecoveryPending = false;
            SetMovementMode(EnemyMovementMode.FullyStopped);
            return;
        }

        if (!attackRecoveryPending)
        {
            return;
        }

        attackRecoveryPending = false;
        SetMovementMode(EnemyMovementMode.FullyStopped);
        SnapToGround();
        // 已标记的屋顶和木板仍由追击贴地接管。缝隙可能同时漏过射线与
        // 小范围支撑探测，不能因此把敌人写回数米外的攻击起点。
        if (!host.HasPhysicalEnemySupport() && specialTraversal != null && specialTraversal.TryBeginUnsupportedDrop())
        {
            return;
        }

        if (IsDead || IsQTEControlled || pendingHit || pendingCrawl || pendingStandUp || !combatEngaged || Player == null)
        {
            return;
        }

        BeginChase();
        RefreshChaseDestination();
    }

    internal void EndCrawlAttack()
    {
        AnimationPresenter.SetBoolean(HashATK, false);
        SetMovementMode(EnemyMovementMode.FullyStopped);
        global::EnemyAIManager receiverValue34 = EnemyAIManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue34, null))
        {
            receiverValue34.ReleaseCombatReservation(host);
        }
    }

    internal void RestoreCrawlAfterAttack()
    {
        if (IsDead || !pendingCrawl)
        {
            return;
        }

        if (pendingHit || pendingStandUp)
        {
            return;
        }

        crawlPose = true;
        SetObservableState(VillagerState.Crawl);
        SetMovementMode(EnemyMovementMode.CrawlCodeDriven);
    }

    internal void ClearActionParameters()
    {
        bool bodyTechniqueReserved = false;
        if (host != null && host.ArchitectureReadQteParticipant != null)
        {
            bodyTechniqueReserved = host.ArchitectureReadQteParticipant.IsBodyTechniqueReserved;
        }
        if (HasUnfinishedStandingHit && (!IsQTEControlled || bodyTechniqueReserved))
        {
            return;
        }

        ClearNativeBodyReaction();
        AnimationPresenter.SetBoolean(HashATK, false);
        AnimationPresenter.SetBoolean(HashHIT, false);
        AnimationPresenter.SetBoolean(HashSearchMode, false);
        AnimationPresenter.SetIntegerValue(HashTurnDir, 0);
        pendingStandingStaggerBodyTechnique = false;
        currentStandingStaggerBodyTechnique = false;
        if (anim != null)
        {
            AnimationPresenter.ClearTrigger(HashHitTrigger);
            if (staggerTriggerParameterAvailable)
            {
                AnimationPresenter.ClearTrigger(HashStaggerTrigger);
            }
        }
    }

    internal bool IsPlayerWithinBodyContactRange()
    {
        LeonController player = Player;
        if (player == null)
        {
            return false;
        }

        if (!IsPlayerWithinCombatVerticalRange(player))
        {
            return false;
        }

        Vector3 toPlayer = GetHorizontalVectorToPlayerBody(player);
        float distance = toPlayer.magnitude;
        if (distance <= 0.001f)
        {
            return true;
        }

        float bodyReach;
        if (colliderCtrl != null)
        {
            bodyReach = colliderCtrl.GetHorizontalReach(toPlayer / distance);
        }
        else
        {
            bodyReach = 0.35f;
        }

        return distance <= bodyReach + attackContactPadding + attackRangeEpsilon;
    }

    internal bool CanEngagePlayerAtCloseRange()
    {
        if (!IsPlayerWithinAttackStartRange())
        {
            return false;
        }

        // 贴身时，角色碰撞体的重叠会使视线射线偶发落在无关碰撞体上。
        // 攻击动画仍会在命中帧再次校验视线，因此这里允许已接触目标的敌人稳定出招。
        if (IsPlayerWithinBodyContactRange())
        {
            return true;
        }

        if (CanSeePlayer())
        {
            return true;
        }

        if (Time.time - lastSeenTime > awarenessMemoryDuration)
        {
            return false;
        }

        return HasClearLineToPlayer(false, sightRange);
    }

    internal bool IsPlayerWithinAttackStartRange()
    {
        LeonController player = Player;
        if (player == null)
        {
            return false;
        }

        if (!IsPlayerWithinCombatVerticalRange(player))
        {
            return false;
        }

        if (!crawlPose && player.TryGetComponent<IPlayerQTEGateway>(out var pair) && pair.IsRearHelper(host))
        {
            // 保留协攻者迈步接近的空间，避免直接停在最远出手半径上。
            float approachRange = 1.38f;
            if (host.UsesPitchfork)
            {
                approachRange = 2.55f;
            }
            else if (standingWeaponAttackStartRange > 2f && chainsawBridge == null)
            {
                approachRange = 2.48f;
            }
            if (HorizontalSwingDistance(player) > approachRange)
            {
                return false;
            }
        }

        if (!crawlPose && (host.UsesPitchfork || host.IsPhaseFourPlagaActive))
        {
            return HorizontalSwingDistance(player) <= StandingAttackStartRange;
        }

        float calibratedRange = CalibratedStandingAttackRange();
        if (!crawlPose && calibratedRange > 0f)
        {
            return HorizontalSwingDistance(player) <= calibratedRange;
        }

        if (!crawlPose && standingWeaponAttackStartRange > 0f)
        {
            return HorizontalSwingDistance(player) <= standingWeaponAttackStartRange;
        }

        return GetHorizontalVectorToPlayerBody(player).magnitude <= attackStartRange;
    }

    internal bool IsPlayerWithinCombatHoldRange()
    {
        LeonController player = Player;
        if (player == null)
        {
            return false;
        }

        if (!IsPlayerWithinCombatVerticalRange(player))
        {
            return false;
        }

        // exitRange（退出范围）：保存 Mathf.Max(float, float) 的返回结果，供当前步骤使用。使用位置：EnemyCombatModule.IsPlayerWithinCombatHoldRange()。
        if (!crawlPose && (host.UsesPitchfork || host.IsPhaseFourPlagaActive))
        {
            return HorizontalSwingDistance(player) <= StandingAttackStartRange + 0.25f;
        }

        if (!crawlPose && standingWeaponAttackStartRange > 0f)
        {
            return HorizontalSwingDistance(player) <= standingWeaponAttackStartRange + 0.25f;
        }
        float exitRange = Mathf.Max(attackStartRange, combatHoldExitRange);
        return GetHorizontalVectorToPlayerBody(player).magnitude <= exitRange;
    }

    internal bool IsPlayerWithinCombatVerticalRange(LeonController player)
    {
        if (player == null)
        {
            return false;
        }

        var region = HouseThreeRegionNavigation.Current;
        if (region != null)
        {
            bool enemyAtPlatform = region.TreadRegion(transform.position) == VillageTraversalRegion.SecondFloorOuterPlatform;
            bool playerAtPlatform = region.TreadRegion(player.transform.position) == VillageTraversalRegion.SecondFloorOuterPlatform;
            if (TryGetComponent<EnemyWindowTraversal>(out var /* 敌人通行。 */ enemyTraversal) && enemyTraversal.TryGetPlatformRegionState(region.outerPlatformIdentifier, out var /* 是否敌人归属。 */ enemyOwnership))
            {
                enemyAtPlatform = enemyOwnership;
            }

            if (player.TryGetComponent<LeonWindowTraversal>(out var /* 玩家通行。 */ playerTraversal) && playerTraversal.TryGetEnemyPlatformRegionState(region.outerPlatformIdentifier, out var /* 是否玩家归属。 */ playerOwnership))
            {
                playerAtPlatform = playerOwnership;
            }

            if (enemyAtPlatform != playerAtPlatform)
            {
                return false;
            }
        }

        float tolerance;
        if (pendingCrawl || CurrentState == VillagerState.Crawl || CurrentState == VillagerState.CrawlAttack)
        {
            tolerance = crawlCombatVerticalTolerance;
        }
        else
        {
            tolerance = standingCombatVerticalTolerance;
        }

        return Mathf.Abs(player.transform.position.y - transform.position.y) <= Mathf.Max(0.1f, tolerance);
    }

    internal void CaptureAttackRecoveryAnchor()
    {
        attackRecoveryPosition = transform.position;
        attackRecoveryRotation = transform.rotation;
        attackRecoveryPending = true;
    }

    internal bool IsFacingPlayerForAttack()
    {
        LeonController player = Player;
        if (player == null)
        {
            return false;
        }

        Vector3 direction = player.transform.position - transform.position;
        direction.y = 0f;
        return direction.sqrMagnitude > 0.001f && Vector3.Angle(transform.forward, direction) <= attackHitAngle * 0.5f;
    }

    internal bool IsFacingPlayerForCrawlAttack()
    {
        LeonController player = Player;
        if (player == null)
        {
            return false;
        }

        Vector3 direction = player.transform.position - transform.position;
        direction.y = 0f;
        if (direction.sqrMagnitude <= 0.001f)
        {
            return true;
        }

        return Vector3.Angle(transform.forward, direction) <= crawlAttackStartAngle * 0.5f;
    }

    internal Vector3 GetHorizontalVectorToPlayerBody(LeonController player)
    {
        Vector3 fallback = player.transform.position - transform.position;
        fallback.y = 0f;
        Collider[] playerColliders = player.GetComponentsInChildren<Collider>();
        if (playerColliders == null || playerColliders.Length == 0)
        {
            return fallback;
        }

        Vector3 origin = transform.position;
        float nearestDistance = float.MaxValue;
        Vector3 nearestVector = fallback;
        bool found = false;
        foreach (Collider playerCollider in playerColliders)
        {
            if (playerCollider == null || !playerCollider.enabled || playerCollider.isTrigger || playerCollider.transform.IsChildOf(transform))
            {
                continue;
            }

            Bounds bounds = playerCollider.bounds;
            Vector3 closestPoint = new Vector3(Mathf.Clamp(origin.x, bounds.min.x, bounds.max.x), origin.y, Mathf.Clamp(origin.z, bounds.min.z, bounds.max.z));
            Vector3 horizontalVector = closestPoint - origin;
            horizontalVector.y = 0f;
            float distance = horizontalVector.magnitude;
            if (distance >= nearestDistance)
            {
                continue;
            }

            nearestDistance = distance;
            nearestVector = horizontalVector;
            found = true;
        }

        if (found)
        {
            return nearestVector;
        }
        else
        {
            return fallback;
        }
    }

    internal HitboxType ResolveFallbackHitboxType(Vector3 hitPoint)
    {
        Vector3 localPoint = transform.InverseTransformPoint(hitPoint);
        if (localPoint.y >= 1.42f)
        {
            return HitboxType.Head;
        }

        if (localPoint.y >= 0.82f)
        {
            if (Mathf.Abs(localPoint.x) >= 0.24f)
            {
                if (localPoint.x <= 0f)
                {
                    return HitboxType.LeftArm;
                }
                else
                {
                    return HitboxType.RightArm;
                }
            }

            return HitboxType.Chest;
        }

        if (localPoint.y >= 0.5f)
        {
            return HitboxType.Pelvis;
        }

        if (localPoint.x <= 0f)
        {
            return HitboxType.LeftLeg;
        }
        else
        {
            return HitboxType.RightLeg;
        }
    }

    internal void HandleOnAttackComplete()
    {
        if (IsDead || IsQTEControlled || (CurrentState != VillagerState.Attack && CurrentState != VillagerState.CrawlAttack))
        {
            return;
        }

        if (CurrentState == VillagerState.Attack && chainsawBridge == null)
        {
            normalSwingHitHasRecoverWindow = true;
        }

        standingParryWindowOpen = false;
        HandleOnParryWindowClose();
        AnimationPresenter.SetBoolean(HashATK, false);
        SetMovementMode(EnemyMovementMode.FullyStopped);
    }

    internal void NotifyAttackStateMachineExited()
    {
        if (IsDead || IsQTEControlled || (CurrentState != VillagerState.Attack && !attackRecoveryPending))
        {
            return;
        }

        attackFinished = true;
    }

    internal void NotifyCrawlAttackStateExited()
    {
        if (IsDead || IsQTEControlled || CurrentState != VillagerState.CrawlAttack)
        {
            return;
        }

        attackFinished = true;
    }

    internal void HandleOnAttackStateMachineExit()
    {
        NotifyAttackStateMachineExited();
    }

    internal void HandleOnCrawlAttackExit()
    {
        NotifyCrawlAttackStateExited();
    }

    internal void HandleOnColliderStand()
    {
        if (colliderCtrl == null)
        {
            return;
        }

        // 起身动画中段的旧事件不能提前扩张站立胶囊体。此时身体仍处于
        // 低姿态，提前切换会与地面和周围敌人重叠，制造单帧吸附。
        // 站立碰撞体统一在 CompleteStandUp 中恢复。
        if (pendingStandUp || CurrentState == VillagerState.StandUp)
        {
            return;
        }

        if (IsDead)
        {
            colliderCtrl.SetDisabled();
        }
        else if (supportsCrawl && pendingCrawl)
        {
            colliderCtrl.SetCrawl();
        }
        else
        {
            colliderCtrl.SetStanding();
        }

        SnapToGround();
    }

    internal void HandleOnColliderCrawl()
    {
        if (colliderCtrl == null)
        {
            return;
        }

        if (IsDead)
        {
            colliderCtrl.SetDisabled();
            return;
        }

        // 腿部受击动画也携带此事件。只有控制器已经确认进入爬行时，
        // 才允许把站立胶囊体切换为低矮盒体。
        if (!supportsCrawl || !pendingCrawl)
        {
            colliderCtrl.SetStanding();
            if (CanLogMovementDiagnostic)
            {
                DiagLog("OnColliderCrawl", $"忽略无效爬行碰撞事件: supportsCrawl={supportsCrawl}, pendingCrawl={pendingCrawl}");
            }

            return;
        }

        colliderCtrl.SetCrawl();
    }

    internal void HandleOnColliderDisable()
    {
        if (colliderCtrl == null)
        {
            return;
        }

        if (IsDead)
        {
            colliderCtrl.SetDisabled();
        }
        else if (supportsCrawl && pendingCrawl)
        {
            colliderCtrl.SetCrawl();
        }
        else
        {
            colliderCtrl.SetStanding();
        }

        SnapToGround();
    }

    internal void HandleOnHitComplete()
    {
        if (IsDead || IsQTEControlled || CurrentState != VillagerState.Staggered || StandingHitRecoveryActive)
        {
            return;
        }

        ClearNativeBodyReaction();
        if (currentStandingStaggerBodyTechnique && Time.time < bodyTechniqueWindowEndTime)
        {
            deferredStandingHitCompletion = true;
            return;
        }

        if (CanLogMovementDiagnostic)
        {
            DiagLog("OnHitComplete", "进入: HIT→false，保留当前移动模式");
        }

        if (!TryBeginStandingHitRecovery())
        {
            ReleaseStandingHitPose();
        }
    }

    internal void UpdateStandingHitCompletion()
    {
        if (UpdateNativeStandingHitRecovery())
        {
            return;
        }

        if (!deferredStandingHitCompletion || Time.time < bodyTechniqueWindowEndTime)
        {
            return;
        }

        deferredStandingHitCompletion = false;
        currentStandingStaggerBodyTechnique = false;
        bodyTechniqueWindowEndTime = 0f;
        if (TryBeginStandingHitRecovery()) return;
        ReleaseStandingHitPose();
        hitFinished = true;
    }

    private bool WillPursueAfterHit()
    {
        return !pendingCrawl && fullyAwareOfPlayer && Player != null
            && (!IsPlayerWithinCombatHoldRange() || !CanEngagePlayerAtCloseRange());
    }

    private void ReleaseStandingHitPose()
    {
        AnimationPresenter.SetBoolean(HashHIT, false);
        bool isBodyHitDir = pendingHitDirection >= NativeBodyFrontHitDirection
            && pendingHitDirection <= NativeBodyRightHitDirection;
        bool upperBodyHit = pendingHitDirection == 1 || pendingHitDirection == 2
            || isBodyHitDir
            || (pendingStandingStagger && pendingStaggerLevel == 0);
        if (upperBodyHit && chainsawBridge != null && chainsawBridge.HasStartedChainsaw && chainsawBridge.HasResolvedIntroTaunt
            && !host.IsNavigationTraversalProtected && WillPursueAfterHit()
            && AnimationPresenter.BlendSawHitIntoPursuit())
        {
            // 直接过渡会绕过受击子状态机的 Exit 节点，沿用该节点的受击结束处理。
            NotifyHitStateMachineExited();
        }
    }

    internal void NotifyHitStateMachineExited()
    {
        if (IsDead || IsQTEControlled || CurrentState != VillagerState.Staggered || !pendingHit || StandingHitRecoveryActive)
        {
            return;
        }

        if (CanLogMovementDiagnostic)
        {
            DiagLog("OnHitStateMachineExit", $"受击状态机退出, hitFinished→true, " + $"pendingCrawl={pendingCrawl}, permanentCrawl={permanentCrawl}");
        }

        ClearNativeBodyReaction();
        hitFinished = !currentStandingStaggerBodyTechnique || Time.time >= bodyTechniqueWindowEndTime;
        if (!hitFinished)
        {
            deferredStandingHitCompletion = true;
        }
    }

    internal void HandleOnHitStateMachineExit()
    {
        NotifyHitStateMachineExited();
    }

    internal void HandleOnStandUpComplete()
    {
        if (IsDead || IsQTEControlled || CurrentState != VillagerState.StandUp)
        {
            return;
        }

        if (CanLogMovementDiagnostic)
        {
            DiagLog("OnStandUpComplete", "起身完成事件, 等待状态退出统一恢复碰撞体与贴地");
        }

        SetMovementMode(EnemyMovementMode.FullyStopped);
    }

    internal void NotifyStandUpStateExited()
    {
        if (IsDead || IsQTEControlled || (CurrentState != VillagerState.StandUp && !pendingStandUp))
        {
            return;
        }

        if (CanLogMovementDiagnostic)
        {
            DiagLog("OnStandUpStateExit", $"起身状态退出, standUpFinished→true, permanentCrawl={permanentCrawl}");
        }

        standUpFinished = true;
    }

    internal void HandleOnStandUpStateExit()
    {
        NotifyStandUpStateExited();
    }

    internal void HandleOnAttackHit()
    {
        if (IsDead || IsQTEControlled || (CurrentState != VillagerState.Attack && CurrentState != VillagerState.CrawlAttack))
        {
            return;
        }

        TryApplyAttackHit(0);
    }

    internal void HandleOnParryWindowOpen()
    {
        if (phaseFourAttackStarted)
        {
            return;
        }
        if (IsDead || IsQTEControlled || (CurrentState != VillagerState.Attack && CurrentState != VillagerState.CrawlAttack))
        {
            return;
        }

        if (!enableKnifeParry || chainsawBridge != null || CurrentState != VillagerState.Attack || normalSwingHitHasRecoverWindow || attackFinished)
        {
            return;
        }

        // player（玩家）：使用位置：EnemyCombatModule.HandleOnParryWindowOpen()。
        if (UsesKnifeContactTimeline)
        {
            return;
        }

LeonController player = Player;
        if (player == null)
        {
            return;
        }

        var combat = player.GetComponent<LeonCombat>();
        if (combat != null && combat.knifeModule != null && combat.knifeModule.Ready)
        {
            var incomingAttack = CreateKnifeIncomingAttack(0, attackDamage, transform.position + Vector3.up, transform.forward);
            var state = anim.GetCurrentAnimatorStateInfo(0);
            float marker;
            if (CurrentKnifeConfiguration != null)
            {
                marker = CurrentKnifeConfiguration.contactNormalizedPoint;
            }
            else
            {
                marker = standingAttackFallbackHitNormalizedTime;
            }

            incomingAttack.expectedContactTime = Time.timeAsDouble + Mathf.Max(0, marker - state.normalizedTime) * state.length;
            combat.knifeModule.RegisterIncomingAttackPrompt(incomingAttack);
        }
        else
        {
            global::LeonCombat receiverValue41 = combat;
            if (!global::System.Object.ReferenceEquals(receiverValue41, null))
            {
                receiverValue41.OpenParryOpportunity(host);
            }
        }
    }

    internal void HandleOnParryWindowClose()
    {
        LeonController player = cachedPlayer;
        if (player == null)
        {
            return;
        }

        var combat = player.GetComponent<LeonCombat>();
        global::LeonCombat receiverValue42 = combat;
        if (!global::System.Object.ReferenceEquals(receiverValue42, null))
        {
            global::KnifeCombatModule receiverValue43 = receiverValue42.knifeModule;
            if (!global::System.Object.ReferenceEquals(receiverValue43, null))
            {
                receiverValue43.CloseIncomingAttackPrompt(host);
            }
        }

        global::LeonCombat receiverValue44 = combat;
        if (!global::System.Object.ReferenceEquals(receiverValue44, null))
        {
            receiverValue44.CloseParryOpportunity(host);
        }
    }

    internal void HandleOnAttackFirstHit()
    {
        if (IsDead || IsQTEControlled || (CurrentState != VillagerState.Attack && CurrentState != VillagerState.CrawlAttack))
        {
            return;
        }

        TryApplyAttackHit(0);
    }

    internal void HandleOnAttackSecondHit()
    {
        if (IsDead || IsQTEControlled || (CurrentState != VillagerState.Attack && CurrentState != VillagerState.CrawlAttack))
        {
            return;
        }

        TryApplyAttackHit(1);
    }

    internal void TryApplyAttackHit(int hitIndex)
    {
        if (phaseFourAttackStarted || UsesKnifeContactTimeline)
        {
            // 旧事件只报告标记，逐帧轨迹是普通攻击的唯一接触入口。
            return;
        }

        int safeHitIndex = Mathf.Clamp(hitIndex, 0, 30);
        int hitMask = 1 << safeHitIndex;
        bool nativeSawContact = UsesNativeSawContact;
        if (currentHealth <= 0 || (!nativeSawContact && (attackHitMask & hitMask) != 0))
        {
            return;
        }

        if (SiegeDoorModule.TryCommitAnimationEventDoorHit(nativeSawContact))
        {
            return;
        }

        // 普通站立攻击只在挥击点取样一次，动画事件和逐帧兜底共用这次机会。
        if (CurrentState == VillagerState.Attack && chainsawBridge == null)
        {
            if (normalSwingHitHasRecoverWindow || attackFinished)
            {
                return;
            }

            normalSwingHitHasRecoverWindow = true;
        }

        HandleOnParryWindowClose();
        standingParryWindowOpen = false;
        Vector3 origin;
        if (chainsawBridge != null)
        {
            origin = chainsawBridge.GetChainsawDamageOrigin();
        }
        else
        {
            origin = transform.position + Vector3.up;
        }

        Vector3 attackForward;
        if (chainsawBridge != null)
        {
            attackForward = chainsawBridge.GetChainsawDamageForward();
        }
        else
        {
            attackForward = transform.forward;
        }

        float resolvedDamage;
        if (chainsawBridge != null)
        {
            resolvedDamage = chainsawBridge.ResolveAttackDamage(attackDamage);
        }
        else
        {
            resolvedDamage = attackDamage;
        }

        // normalConfiguration（常规配置）：使用位置：EnemyCombatModule.TryApplyAttackHit(int)。
        if (nativeSawContact)
        {
            // 原有动画事件继续处理友伤和提示。里昂的受击由刀链扫掠结算。
            if ((nativeSawFriendlyHitMask & hitMask) == 0)
            {
                nativeSawFriendlyHitMask |= hitMask;
                if (TryApplyFriendlyFire(origin, attackForward, resolvedDamage))
                {
                    chainsawBridge.PlayChainsawHit();
                }
            }
            return;
        }

global::KnifeEnemyAttackProfile normalConfiguration;
        if (CurrentState == VillagerState.Attack && chainsawBridge == null)
        {
            normalConfiguration = CurrentKnifeConfiguration;
        }
        else
        {
            normalConfiguration = null;
        }

        float currentRange;
        if (normalConfiguration != null)
        {
            currentRange = normalConfiguration.contactDistance;
        }
        else
        {
            currentRange = attackHitRange;
        }

        float currentAngle;
        if (normalConfiguration != null)
        {
            currentAngle = normalConfiguration.contactAngle;
        }
        else
        {
            currentAngle = attackHitAngle;
        }

        bool appliedHit = false;
        LeonController player = Player;
        if (player != null)
        {
            Vector3 target = player.transform.position + Vector3.up;
            Vector3 bodyDirection = GetHorizontalVectorToPlayerBody(player);
            Vector3 facingDirection = player.transform.position - transform.position;
            facingDirection.y = 0f;
            if (facingDirection.sqrMagnitude <= 0.001f)
            {
                facingDirection = bodyDirection;
            }

            bool isWithinHitRange = bodyDirection.magnitude <= currentRange + attackRangeEpsilon;
            bool isWithinHitAngle = facingDirection.sqrMagnitude <= 0.001f || Vector3.Angle(attackForward, facingDirection) <= currentAngle * 0.5f;
            bool hasClearAttackLine = HasClearLineToPlayer(false, Mathf.Max(attackHitRange + 0.5f, PlayerDistance + 0.1f));
            if (isWithinHitRange && isWithinHitAngle && hasClearAttackLine)
            {
                global::LeonCombat receiverValue51 = player.GetComponent<LeonCombat>();
                global::KnifeCombatModule newKnife;
                if (!global::System.Object.ReferenceEquals(receiverValue51, null))
                {
                    newKnife = receiverValue51.knifeModule;
                }
                else
                {
                    newKnife = default;
                }

                if (chainsawBridge == null && newKnife != null && newKnife.Ready)
                {
                    newKnife.CommitIncomingAttack(CreateKnifeIncomingAttack(safeHitIndex, resolvedDamage, Vector3.Lerp(origin, target, .65f), attackForward));
                    appliedHit = true;
                }
                else
                {
                    KnifeParryResult parryResult;
                    if (enableKnifeParry && chainsawBridge == null)
                    {
                        global::LeonCombat receiverValue53 = player.GetComponent<LeonCombat>();
                        // 空值判断前缓存的尝试解算招架的返回结果。
                        global::KnifeParryResult? availableValue55;
                        if (!global::System.Object.ReferenceEquals(receiverValue53, null))
                        {
                            availableValue55 = receiverValue53.TryResolveParry(host, origin, attackForward);
                        }
                        else
                        {
                            availableValue55 = default;
                        }

                        if (availableValue55.HasValue)
                        {
                            parryResult = availableValue55.Value;
                        }
                        else
                        {
                            parryResult = KnifeParryResult.None;
                        }
                    }
                    else
                    {
                        parryResult = KnifeParryResult.None;
                    }

                    if (parryResult != KnifeParryResult.None)
                    {
                        ApplyKnifeParryStagger(parryResult == KnifeParryResult.Perfect);
                    }
                    else
                    {
                        player.TakeDamageFrom(resolvedDamage, transform.position, target, LeonHitIntensity.Light);
                        if (host.TryGetComponent<EnemyHeldWeapon>(out var heldWeapon))
                        {
                            heldWeapon.PlayHitAudio(target);
                        }
                    }

                    appliedHit = true;
                }
            }
        }

        if (TryApplyFriendlyFire(origin, attackForward, resolvedDamage))
        {
            appliedHit = true;
        }

        if (appliedHit)
        {
            global::ChainsawManAnimationBridge receiverValue58 = chainsawBridge;
            if (!global::System.Object.ReferenceEquals(receiverValue58, null))
            {
                receiverValue58.PlayChainsawHit();
            }

            attackHitMask |= hitMask;
        }
    }

    internal void ApplyKnifeParryStagger(bool perfect)
    {
        BeginStandingRecoil(perfect, "小刀弹反接触");
    }

    internal void BeginStandingRecoil(bool perfect, string reason)
    {
        standingParryWindowOpen = false;
        HandleOnParryWindowClose();
        attackFinished = true;
        attackRecoveryPending = false;
        PhaseFourHitRegion = HitboxType.Chest;
        PhaseFourHitAngle = 0f;
        PhaseFourHeavyHit = false;
        pendingHit = true;
        hitFinished = false;
        pendingCrawl = false;
        pendingTripOver = false;
        pendingStandingStagger = !UsesNativeBodyTechnique;
        ClearNativeBodyReaction();
        bool allowTechnique = perfect && !host.IsPhaseFourPlagaActive;
        pendingStandingStaggerBodyTechnique = allowTechnique && !UsesNativeBodyTechnique;
        if (allowTechnique && UsesNativeBodyTechnique)
        {
            pendingNativeBodyReaction = NativeBodyReaction.PerfectParry;
        }
        pendingStaggerDirection = 0;
        if (perfect)
        {
            pendingStaggerLevel = 2;
        }
        else
        {
            pendingStaggerLevel = 1;
        }

        if (UsesNativeBodyTechnique)
        {
            bool armedHeld = false;
            if (UsesArmedNativeBodyTechnique && host != null && host.TryGetComponent<EnemyHeldWeapon>(out var heldParryWeapon) && heldParryWeapon.IsHeld)
            {
                armedHeld = true;
            }
            if (perfect)
            {
                pendingHitDirection = NativeParryVerBHitDirection;
            }
            else if (armedHeld)
            {
                pendingHitDirection = NativeArmedParryVerCHitDirection;
            }
            else
            {
                pendingHitDirection = NativeParryVerAHitDirection;
            }
        }
        else
        {
            pendingHitDirection = 5;
        }
        accumulatedPoiseDamage = 0f;
        AnimationPresenter.SetBoolean(HashATK, false);
        global::EnemyAIManager receiverValue60 = EnemyAIManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue60, null))
        {
            receiverValue60.ReleaseCombatReservation(host);
        }

        SetMovementMode(EnemyMovementMode.FullyStopped);
        StopAndClearMovement();
        // 接触已经确认，同帧经动作协调器提交敌人反应，不等待行为树下一次轮询。
        bool whipContact = host.IsPhaseFourPlagaActive && !host.HasActiveJaws
            && (CurrentState == VillagerState.Chase || (phaseFourAttackStarted && host.ReadParryContactSeconds() > 0f));
        var reaction = ActionCoordinator.RequestAction(GameArchitecture.ActionKind.HitReaction, reason);
        whipParryReaction = default;
        if (whipContact && reaction.HasAccept && Player != null)
        {
            whipParryReaction = reaction.Handle;
            Vector3 offset = Player.transform.position - transform.position;
            whipParryDistance = Vector3.ProjectOnPlane(offset, Vector3.up).magnitude;
        }
    }

    internal Vector3 AdjustWhipParryTravel(Vector3 movement)
    {
        if (!HasActiveWhipParryReaction || Player == null)
        {
            return movement;
        }
        Vector3 offset = Player.transform.position - transform.position;
        return LimitWhipParryAdvance(movement, offset, whipParryDistance);
    }

    internal static Vector3 LimitWhipParryAdvance(Vector3 movement, Vector3 offset, float separation)
    {
        // 6360 向前踉跄，受挡后不能继续挤进刚被格开的鞭条内侧。保留侧移、后退和玩家让出的空间。
        Vector3 planar = Vector3.ProjectOnPlane(offset, Vector3.up);
        float distance = planar.magnitude;
        if (distance <= 0.0001f || separation <= 0f)
        {
            return movement;
        }
        Vector3 towardPlayer = planar / distance;
        float advance = Vector3.Dot(movement, towardPlayer);
        float available = Mathf.Max(0f, distance - separation);
        if (advance > available)
        {
            movement -= towardPlayer * (advance - available);
        }
        return movement;
    }

    internal void UpdateStandingAttackHitFallback()
    {
        if (phaseFourAttackStarted || UsesKnifeContactTimeline)
        {
            return;
        }

        if (anim == null || chainsawBridge != null || CurrentState != VillagerState.Attack || normalSwingHitHasRecoverWindow || attackFinished)
        {
            if (standingParryWindowOpen)
            {
                standingParryWindowOpen = false;
                HandleOnParryWindowClose();
            }

            return;
        }

        AnimatorStateInfo stateInfo = anim.GetCurrentAnimatorStateInfo(0);
        if (!IsStandingAttackAnimation(stateInfo) && anim.IsInTransition(0))
        {
            stateInfo = anim.GetNextAnimatorStateInfo(0);
        }

        if (!IsStandingAttackAnimation(stateInfo))
        {
            return;
        }

        float contactPoint;
        if (CurrentKnifeConfiguration != null)
        {
            contactPoint = CurrentKnifeConfiguration.contactNormalizedPoint;
        }
        else
        {
            contactPoint = standingAttackFallbackHitNormalizedTime;
        }

        // 按原顺序缓存的实参0.05f。
        float argumentValue64 = 0.05f;
        float leftOperand63 = contactPoint;
        // 分支选出的当前小刀配置的提示提前。
        float selectedValue62;
        if (CurrentKnifeConfiguration != null)
        {
            selectedValue62 = CurrentKnifeConfiguration.promptEarly;
        }
        else
        {
            selectedValue62 = .18f;
        }

        float parryOpenTime = Mathf.Max(argumentValue64, leftOperand63 - (selectedValue62));
        if (!standingParryWindowOpen && stateInfo.normalizedTime >= parryOpenTime && stateInfo.normalizedTime < contactPoint)
        {
            standingParryWindowOpen = true;
            HandleOnParryWindowOpen();
        }

        if (stateInfo.normalizedTime < contactPoint)
        {
            return;
        }

        // 动画事件未到时由兜底完成同一次取样。
        TryApplyAttackHit(0);
    }

    internal static bool IsStandingAttackAnimation(AnimatorStateInfo stateInfo)
    {
        return stateInfo.shortNameHash == HashAttack01State || stateInfo.shortNameHash == HashAttack02State || stateInfo.shortNameHash == HashAttack03State;
    }

    internal bool TryApplyFriendlyFire(Vector3 origin, Vector3 forward, float baseDamage)
    {
        bool useChainsawTuning = enableChainsawFriendlyFire && chainsawBridge != null && missionEnemyType == MissionEnemyType.Sawman;
        bool enabled;
        if (useChainsawTuning)
        {
            enabled = enableChainsawFriendlyFire;
        }
        else
        {
            enabled = enableEnemyFriendlyFire;
        }

        float range;
        if (useChainsawTuning)
        {
            range = chainsawFriendlyFireRange;
        }
        else
        {
            range = enemyFriendlyFireRange;
        }

        float angle;
        if (useChainsawTuning)
        {
            angle = chainsawFriendlyFireAngle;
        }
        else
        {
            angle = enemyFriendlyFireAngle;
        }

        float damageMultiplier;
        if (useChainsawTuning)
        {
            damageMultiplier = chainsawFriendlyFireDamageMultiplier;
        }
        else
        {
            damageMultiplier = enemyFriendlyFireDamageMultiplier;
        }

        int maxTargets;
        if (useChainsawTuning)
        {
            maxTargets = chainsawFriendlyFireMaxTargets;
        }
        else
        {
            maxTargets = enemyFriendlyFireMaxTargets;
        }

        float heightTolerance;
        if (useChainsawTuning)
        {
            heightTolerance = chainsawFriendlyFireHeightTolerance;
        }
        else
        {
            heightTolerance = enemyFriendlyFireHeightTolerance;
        }

        if (!enabled || range <= 0f || damageMultiplier <= 0f || maxTargets == 0)
        {
            return false;
        }

        forward.y = 0f;
        if (forward.sqrMagnitude <= 0.0001f)
        {
            forward = transform.forward;
        }

        forward.Normalize();
        float rangeSqr = range * range;
        float halfAngle = angle * 0.5f;
        float damage = baseDamage * damageMultiplier;
        bool applied = false;
        int appliedCount = 0;
        VillagerController[] candidates = FindObjectsByType<VillagerController>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var candidate in candidates)
        {
            if (candidate == null || candidate == host || candidate.IsDead)
            {
                continue;
            }

            Vector3 hitPoint = candidate.transform.position + Vector3.up * 1.1f;
            Vector3 offset = hitPoint - origin;
            float height = Mathf.Abs(offset.y);
            offset.y = 0f;
            if (height > heightTolerance || offset.sqrMagnitude <= 0.0001f || offset.sqrMagnitude > rangeSqr)
            {
                continue;
            }

            Vector3 direction = offset.normalized;
            if (Vector3.Angle(forward, direction) > halfAngle)
            {
                continue;
            }

            // 受击者在确认硬直或死亡后自行接管移动。
            candidate.TakeHeavyFrontDamage(damage, hitPoint);
            if (chainsawBridge == null && host.TryGetComponent<EnemyHeldWeapon>(out var heldWeapon))
            {
                heldWeapon.PlayHitAudio(hitPoint);
            }
            global::EnemyHitEffectManager receiverValue71 = EnemyHitEffectManager.Instance;
            if (!global::System.Object.ReferenceEquals(receiverValue71, null))
            {
                receiverValue71.PlayBloodEffect(hitPoint, -direction, HitboxType.Chest, playImpactSound: false);
            }

            applied = true;
            appliedCount++;
            if (maxTargets > 0 && appliedCount >= maxTargets)
            {
                break;
            }
        }

        return applied;
    }

    internal void AbandonAttackRestore()
    {
        attackRecoveryPending = false;
    }

    internal void ClearDeathCombatRequest()
    {
        ClearNativeBodyReaction();
        PhaseFourHitRegion = HitboxType.Chest;
        PhaseFourHitAngle = 0f;
        PhaseFourHeavyHit = false;
        pendingHit = false;
        pendingCrawl = false;
        pendingStandUp = false;
        pendingTripOver = false;
        pendingStandingStagger = false;
        pendingStandingStaggerBodyTechnique = false;
        currentStandingStaggerBodyTechnique = false;
    }

    internal void AdvanceStaggerRestore()
    {
        if (Time.time - lastPoiseDamageTime >= host.poiseDecayDelay)
        {
            float decayStep = host.poiseDecayPerSecond * Time.deltaTime;
            if (accumulatedPoiseDamage > 0f)
            {
                accumulatedPoiseDamage = Mathf.Max(0f, accumulatedPoiseDamage - decayStep);
            }
            if (missionEnemyType == MissionEnemyType.Sawman)
            {
                float kneelDecayStep = decayStep * 0.5f;
                if (sawmanKneelDamage > 0f)
                {
                    sawmanKneelDamage = Mathf.Max(0f, sawmanKneelDamage - kneelDecayStep);
                }
                if (accumulatedLegDamage > 0f)
                {
                    accumulatedLegDamage = Mathf.Max(0f, accumulatedLegDamage - kneelDecayStep);
                }
            }
        }
    }

    internal int ResolveSawmanKneelHitDirection(HitboxType hitboxType, Vector3 hitPoint, Vector3 resolvedSource)
    {
        if (hitboxType == HitboxType.LeftLeg)
        {
            lastSawmanKneelRight = false;
            return NativeLeftKneelHitDirection;
        }
        if (hitboxType == HitboxType.RightLeg)
        {
            lastSawmanKneelRight = true;
            return NativeRightKneelHitDirection;
        }
        if (hitboxType == HitboxType.LeftArm)
        {
            lastSawmanKneelRight = false;
            return NativeLeftKneelHitDirection;
        }
        if (hitboxType == HitboxType.RightArm)
        {
            lastSawmanKneelRight = true;
            return NativeRightKneelHitDirection;
        }

        Vector3 referenceWorld = hitPoint;
        if (referenceWorld == default)
        {
            referenceWorld = resolvedSource;
        }
        if (referenceWorld != default)
        {
            float localX = transform.InverseTransformPoint(referenceWorld).x;
            if (localX > 0.03f)
            {
                lastSawmanKneelRight = true;
                return NativeRightKneelHitDirection;
            }
            if (localX < -0.03f)
            {
                lastSawmanKneelRight = false;
                return NativeLeftKneelHitDirection;
            }
        }

        lastSawmanKneelRight = !lastSawmanKneelRight;
        if (lastSawmanKneelRight)
        {
            return NativeRightKneelHitDirection;
        }
        return NativeLeftKneelHitDirection;
    }

    internal float CalculateStaggerRestoreMultiplier()
    {
        if (float.IsNegativeInfinity(staggerRecoveryStartedTime))
        {
            return 1f;
        }

        float ratio = Mathf.Clamp01((Time.time - staggerRecoveryStartedTime - host.staggerRecoveryMovementDelay) / Mathf.Max(0.1f, host.staggerRecoveryAccelerationDuration));
        if (ratio >= 1f)
        {
            staggerRecoveryStartedTime = float.NegativeInfinity;
        }

        return Mathf.SmoothStep(0f, 1f, ratio);
    }

    private IEnumerator ApplyDeadChainsawDanger()
    {
        float endTime = Time.time + deadChainsawDangerDuration;
        WaitForSeconds wait = new WaitForSeconds(Mathf.Max(0.05f, deadChainsawDamageInterval));
        var identity = ActionCoordinator.Identity;
        while (Time.time < endTime && isActiveAndEnabled && host.isActiveAndEnabled && identity == ActionCoordinator.Identity)
        {
            ApplyDeadChainsawPulse();
            yield return wait;
        }
    }

    private void ApplyDeadChainsawPulse()
    {
        if (chainsawBridge == null || deadChainsawDangerRadius <= 0f || deadChainsawDamageMultiplier <= 0f)
        {
            return;
        }

        Vector3 origin = chainsawBridge.GetChainsawDamageOrigin();
        float radiusSqr = deadChainsawDangerRadius * deadChainsawDangerRadius;
        float damage = attackDamage * deadChainsawDamageMultiplier;
        deadChainsawHitPlayers.Clear();
        LeonController player = Player;
        if (player != null && player.currentState != LeonState.Dead && IsPointInsideDeadChainsawDanger(player.transform.position + Vector3.up, origin, radiusSqr))
        {
            deadChainsawHitPlayers.Add(player);
            player.TakeDamageFrom(damage, transform.position, player.transform.position + Vector3.up, LeonHitIntensity.Light);
        }

        deadChainsawHitEnemies.Clear();
        VillagerController[] candidates = FindObjectsByType<VillagerController>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var candidate in candidates)
        {
            if (candidate == null || candidate == host || candidate.IsDead || deadChainsawHitEnemies.Contains(candidate))
            {
                continue;
            }

            Vector3 hitPoint = candidate.transform.position + Vector3.up;
            if (!IsPointInsideDeadChainsawDanger(hitPoint, origin, radiusSqr))
            {
                continue;
            }

            deadChainsawHitEnemies.Add(candidate);
            // 受击者在确认硬直或死亡后自行接管移动。
            candidate.TakeHeavyFrontDamage(damage, hitPoint);
            Vector3 normal = hitPoint - origin;
            if (normal.sqrMagnitude <= 0.0001f)
            {
                normal = -transform.forward;
            }

            global::EnemyHitEffectManager receiverValue72 = EnemyHitEffectManager.Instance;
            if (!global::System.Object.ReferenceEquals(receiverValue72, null))
            {
                receiverValue72.PlayBloodEffect(hitPoint, normal.normalized, HitboxType.Chest, playImpactSound: false);
            }
        }
    }

    private bool IsPointInsideDeadChainsawDanger(Vector3 point, Vector3 origin, float radiusSqr)
    {
        Vector3 offset = point - origin;
        if (Mathf.Abs(offset.y) > chainsawFriendlyFireHeightTolerance)
        {
            return false;
        }

        offset.y = 0f;
        return offset.sqrMagnitude <= radiusSqr;
    }

    private readonly HashSet<LeonController> deadChainsawHitPlayers = new HashSet<LeonController>();
    private readonly HashSet<VillagerController> deadChainsawHitEnemies = new HashSet<VillagerController>();
    private Coroutine deadBackDamageCoroutine;
    internal void BeginDeathContinuousDamage()
    {
        if (deadBackDamageCoroutine == null)
        {
            deadBackDamageCoroutine = StartCoroutine(ApplyDeadChainsawDanger());
        }
    }

    internal void StopContinuousDamage()
    {
        if (deadBackDamageCoroutine == null)
        {
            return;
        }

        StopCoroutine(deadBackDamageCoroutine);
        deadBackDamageCoroutine = null;
    }

    private void OnDisable()
    {
        CancelNativeCombat(false);
        nativeDeathTrack = null;
        assassinationEndTime = 0f;
        nativeDeathAction = default;
        ClearStandingMelee();
        ClearNativeBodyReaction();
        lastBodyTechniqueShot = default;
        bodyTechniquePoise = default;
        bodyTechniquePoiseTime = default;
        StopContinuousDamage();
    }

    private float deadChainsawDangerDuration => host.deadChainsawDangerDuration;
    private float deadChainsawDamageInterval => host.deadChainsawDamageInterval;
    private float deadChainsawDangerRadius => host.deadChainsawDangerRadius;
    private float deadChainsawDamageMultiplier => host.deadChainsawDamageMultiplier;

    /// <summary>供对象池回收前重置战斗状态、受击硬直、倒地与持续伤害协程。</summary>
    internal void ResetForPool()
    {
        StopContinuousDamage();
        CancelNativeCombat(false);
        if (revivalModule != null)
        {
            revivalModule.ResetForPool();
        }
        ClearStandingMelee();
        ClearNativeBodyReaction();
        ResetKnifeContactTimeline();
        pendingFlashDuration = 0f;

        crawlPose = false;
        PhaseFourHitRegion = HitboxType.Chest;
        PhaseFourHitAngle = 0f;
        PhaseFourHeavyHit = false;
        pendingHit = false;
        pendingCrawl = false;
        pendingStandUp = false;
        pendingTripOver = false;
        attackFinished = false;
        hitFinished = false;
        standUpFinished = false;
        pendingHitDirection = 0;
        pendingStaggerDirection = 0;
        pendingStaggerLevel = 0;
        pendingStandingStagger = false;
        pendingStandingStaggerBodyTechnique = false;
        currentStandingStaggerBodyTechnique = false;
        bodyTechniqueWindowEndTime = 0f;
        deferredStandingHitCompletion = false;
        lastAttackTime = float.NegativeInfinity;
        accumulatedLegDamage = 0f;
        sawmanKneelDamage = 0f;
        lastSawmanKneelRight = false;
        accumulatedPoiseDamage = 0f;
        lastPoiseDamageTime = float.NegativeInfinity;
        hitReactionImmuneUntil = 0f;
        nextCriticalStaggerAllowedTime = 0f;
        permanentCrawl = false;
        attackHitMask = 0;
        normalSwingHitHasRecoverWindow = false;
        standingParryWindowOpen = false;
        forcedNextHitDirection = -1;
        staggerRecoveryStartedTime = float.NegativeInfinity;
        attackRecoveryPosition = Vector3.zero;
        attackRecoveryRotation = Quaternion.identity;
        attackRecoveryPending = false;
        standUpStabilizationEndsAt = 0f;
        phaseFourAttackStarted = false;
        KnifeIncomingAttackId = 0;
        whipParryReaction = default;
        whipParryDistance = 0f;
        currentKnifeAttackMove = 0;
        nativeDeathTrack = null;
        assassinationEndTime = 0f;
        nativeDeathAction = default;
        lastBodyTechniqueShot = default;
        bodyTechniquePoise = default;
        bodyTechniquePoiseTime = default;
        deadChainsawHitPlayers.Clear();
        deadChainsawHitEnemies.Clear();
    }
}
