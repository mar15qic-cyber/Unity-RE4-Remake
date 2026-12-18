using System;
using System.Collections.Generic;
using GameArchitecture;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace DlcEnemies
{
    /// <summary>
    /// Phase 4A 爆虫变异（che2 镰刀触手虫 &amp; che3 大嘴吞头虫）运行时组件（归属 DLC.Enemies）。
    /// 严禁声明 Update/FixedUpdate/LateUpdate，完全由宿主通过 IEnemyPhaseFourLifecycleParticipant、
    /// IEnemyLethalMutationInterceptor 与 IEnemyPhaseFourFlashInterceptor 契约驱动。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EnemyPlagaMutationComponent
        : MonoBehaviour,
          IEnemyPhaseFourLifecycleParticipant,
          IEnemyLethalMutationInterceptor,
          IEnemyFlashReactionReceiver,
          IEnemyPhaseFourFlashInterceptor,
          IEnemyPhaseFourMeleeHost
    {
        public enum PlagaSpeciesKind
        {
            Che2Scythe = 0,
            Che3Jaws = 1
        }

        public enum PlagaTriggerOverrideMode
        {
            UseProbability = 0,
            ForceTrigger = 1,
            ForceDisabled = 2
        }

        public enum PlagaMutationStage
        {
            Dormant = 0,
            StaggerWalk = 1,
            RevealStand = 2,
            RevealFaceDown = 3,
            RevealFaceUp = 4,
            ActiveIdle = 5,
            ActiveMove = 6,
            AttackNear = 7,
            AttackMediumOrFar = 8,
            AttackSpit = 9,
            HitReaction = 10,
            DeadFlash = 11,
            DeadNormal = 12
        }

        [Serializable]
        public struct PlagaMarkerDefinition
        {
            public string markerName;
            public float sourceTimeSeconds;
        }

        [Header("虫种与触发规则")]
        [Tooltip("指定本敌人预制件归属的爆虫种类：che2（镰刀触手虫）或 che3（大嘴吞头虫）。")]
        [SerializeField] private PlagaSpeciesKind speciesKind = PlagaSpeciesKind.Che2Scythe;
        [Tooltip("触发覆盖模式：按概率 / 强制触发 / 强制关闭（测试与佣兵波次配置用）。")]
        [SerializeField] private PlagaTriggerOverrideMode triggerOverrideMode = PlagaTriggerOverrideMode.UseProbability;
        [Range(0f, 1f)]
        [SerializeField] private float mutationProbability = 0.35f;
        [Tooltip("爆虫成功展开后的延续生命值。")]
        [SerializeField] private float mutatedPhaseHealth = 220f;

        [Header("宿主挂点、寄生体从属骨架与弱点受击")]
        [SerializeField] private string headNeckSocketName = "Spine_2";
        [Tooltip("挂载在 Spine_2 下的寄生体模型与骨架根节点（默认隐藏）。")]
        [SerializeField] private GameObject parasiteVisualRoot;
        [Tooltip("寄生体子物体 Animator（仅由本组件通过 Manual PlayableGraph 同步驱动）。")]
        [SerializeField] private Animator parasiteAnimator;
        [Tooltip("寄生体弱点 EnemyHitbox 所在根节点名称（例如 PlagaChe2WeakPoint / PlagaChe3WeakPoint）。")]
        [SerializeField] private string weakPointRootName = "PlagaChe2WeakPoint";

        [Header("专用层状态全路径与宿主期望 Clip")]
        [SerializeField] private string staggerWalkStatePath = EnemyPhaseFourLayerNames.PlagaChe2FullBody + ".PlagaStaggerWalk";
        [SerializeField] private string staggerWalkClipName = "P4_PlagaChe2_StaggerWalk";
        [SerializeField] private string revealFaceDownStatePath = EnemyPhaseFourLayerNames.PlagaChe2FullBody + ".PlagaRevealFaceDown";
        [SerializeField] private string revealFaceDownClipName = "P4_PlagaChe2_RevealFaceDown";
        [SerializeField] private string revealFaceUpStatePath = EnemyPhaseFourLayerNames.PlagaChe2FullBody + ".PlagaRevealFaceUp";
        [SerializeField] private string revealFaceUpClipName = "P4_PlagaChe2_RevealFaceUp";
        [SerializeField] private string activeIdleStatePath = EnemyPhaseFourLayerNames.PlagaChe2FullBody + ".PlagaActiveIdle";
        [SerializeField] private string activeIdleClipName = "P4_PlagaChe2_ActiveIdle";
        [SerializeField] private string activeMoveStatePath = EnemyPhaseFourLayerNames.PlagaChe2FullBody + ".PlagaActiveMove";
        [SerializeField] private string activeMoveClipName = "P4_PlagaChe2_ActiveMove";
        [SerializeField] private string attackNearStatePath = EnemyPhaseFourLayerNames.PlagaChe2FullBody + ".PlagaAttackNear";
        [SerializeField] private string attackNearClipName = "P4_PlagaChe2_AttackNear_Host";
        [SerializeField] private string attackMediumOrFarStatePath = EnemyPhaseFourLayerNames.PlagaChe2FullBody + ".PlagaAttackMedium";
        [SerializeField] private string attackMediumOrFarClipName = "P4_PlagaChe2_AttackMedium_Host";
        [SerializeField] private string attackSpitStatePath = string.Empty;
        [SerializeField] private string attackSpitClipName = string.Empty;
        [SerializeField] private string hitReactionStatePath = EnemyPhaseFourLayerNames.PlagaChe2FullBody + ".PlagaHitReaction";
        [SerializeField] private string hitReactionClipName = "P4_PlagaChe2_HitReaction";
        [SerializeField] private string deadFlashStatePath = EnemyPhaseFourLayerNames.PlagaChe2FullBody + ".PlagaDeadFlash";
        [SerializeField] private string deadFlashClipName = "P4_PlagaChe2_DeadFlash_Host";
        [SerializeField] private string deadNormalStatePath = EnemyPhaseFourLayerNames.PlagaChe2FullBody + ".PlagaDeadNormal";
        [SerializeField] private string deadNormalClipName = "P4_PlagaChe2_DeadNormal_Host";

        [Header("寄生体从属同源 Clip")]
        [SerializeField] private AnimationClip slaveRevealClip;
        [SerializeField] private AnimationClip slaveIdleClip;
        [SerializeField] private AnimationClip slaveMoveClip;
        [SerializeField] private AnimationClip slaveAttackNearClip;
        [SerializeField] private AnimationClip slaveAttackMediumOrFarClip;
        [Tooltip("吞头虫伸颈起手，0200。")]
        [SerializeField] private AnimationClip slaveFarStart;
        [Tooltip("起手时目标离开接触范围，0201 最多等待一轮。")]
        [SerializeField] private AnimationClip slaveFarLoop;
        private bool farWaiting;
        private bool jawStriking;
        private int jawPairSession;
        private AnimationClip jawPairClip;
        private Transform jawHostNeck;
        private Transform jawSlaveNeck;
        private Playable jawReleasePlayable;

        public bool BeginJawPair(int session)
        {
            if (session <= 0 || jawPairSession != 0 || !jawStriking || !parasiteRevealed
                || speciesKind != PlagaSpeciesKind.Che3Jaws || !IsPhaseFourMeleeAttackActive
                || !slaveGraph.IsValid() || !hitCommittedForAttack)
            {
                return false;
            }
            if (parasiteVisualRoot == null)
            {
                return false;
            }
            if (jawHostNeck == null || jawSlaveNeck == null)
            {
                foreach (Transform bone in GetComponentsInChildren<Transform>(true))
                {
                    if (bone.name != "Neck_1")
                    {
                        continue;
                    }
                    if (bone.IsChildOf(parasiteVisualRoot.transform))
                    {
                        jawSlaveNeck = bone;
                    }
                    else
                    {
                        jawHostNeck = bone;
                    }
                }
                if (jawHostNeck == null || jawSlaveNeck == null)
                {
                    return false;
                }
            }
            jawPairSession = session;
            jawReleasePlayable = default;
            attackHitWindowActive = false;
            return true;
        }

        public bool SampleJawPair(int session, AnimationClip clip, float time)
        {
            if (session <= 0 || session != jawPairSession || clip == null || IsDeathPresentation
                || !isActiveAndEnabled || !slaveGraph.IsValid())
            {
                return false;
            }
            if (jawPairClip == null)
            {
                jawPairClip = clip;
                SwitchSlaveClipWithCrossfade(clip, 0f);
            }
            if (clip != jawPairClip)
            {
                return false;
            }
            EvaluateSlavePlayableGraph(0f, Mathf.Clamp(time, 0f, clip.length));
            return true;
        }

        public void EndJawPair(int session)
        {
            if (session <= 0 || session != jawPairSession)
            {
                return;
            }
            jawPairSession = 0;
            if (jawPairClip != null)
            {
                jawReleasePlayable = slaveCurrentPlayable;
            }
            jawPairClip = null;
            if (hasMutatedInRental && !IsDeathPresentation && isActiveAndEnabled && weaponHost != null
                && currentStage != PlagaMutationStage.Dormant && currentStage != PlagaMutationStage.HitReaction)
            {
                TryStartActiveIdle(weaponHost.IssuePhaseFourActionHandle());
            }
        }
        private Animator hostAnimator;
        private int hostLayer;
        private bool movingSlave;
        [SerializeField] private AnimationClip slaveAttackSpitClip;
        [SerializeField] private AnimationClip slaveHitReactionClip;
        [Header("虫体原生受击与近击变体")]
        [SerializeField] private AnimationClip slaveHeadHit;
        [SerializeField] private AnimationClip slaveLegHit;
        [SerializeField] private AnimationClip slaveBodyHitB;
        [SerializeField] private AnimationClip slaveNearB;
        [Tooltip("显露后首次进入待机的过渡，不延长业务硬直")]
        [SerializeField] private AnimationClip slaveBeforeIdle;
        [Tooltip("行走结束后的原生待机变体")]
        [SerializeField] private AnimationClip slaveIdleB;
        [Tooltip("近击第二变体的原生碰撞起止秒数")]
        [SerializeField] private Vector2 nearBContact;
        private bool nextBodyB;
        [SerializeField, Tooltip("强侧击 6000，必须与专用宿主动作同步。")]
        private AnimationClip slaveStrongSide;
        [SerializeField, Tooltip("首次显露 0006，普通再次展开仍保留 0005。")]
        private AnimationClip slaveFirstAppearance;
        [SerializeField, Tooltip("中距离反向侧击 0105。")]
        private AnimationClip slaveReverse;
        [SerializeField, Tooltip("目标低于宿主时向下侧击 0106。")]
        private AnimationClip slaveLow;
        private bool reverseNext;
        private bool UsingReverse => slaveReverse != null && stageSlaveClip == slaveReverse;
        private bool UsingLow => slaveLow != null && stageSlaveClip == slaveLow;
        private int nearSequence;
        private bool UsingStrongSide => currentStage == PlagaMutationStage.AttackNear
            && slaveStrongSide != null && stageSlaveClip == slaveStrongSide;
        private float WhipParryEnd
        {
            get
            {
                if (UsingStrongSide)
                {
                    return 62f / 60f;
                }
                if (UsingLow)
                {
                    return 50f / 60f;
                }
                if (UsingNearB || UsingReverse)
                {
                    return 52f / 60f;
                }
                return WhipEnd;
            }
        }
        private AnimationClip stageSlaveClip;

        private bool UsingNearB => currentStage == PlagaMutationStage.AttackNear
            && speciesKind == PlagaSpeciesKind.Che2Scythe && slaveNearB != null && stageSlaveClip == slaveNearB;

        private float ActiveWhipStart
        {
            get
            {
                if (UsingStrongSide)
                {
                    return 53f / 60f;
                }
                if (UsingLow || UsingReverse)
                {
                    return 44f / 60f;
                }
                if (UsingNearB)
                {
                    return nearBContact.x;
                }
                return WhipStart;
            }
        }

        private float ActiveWhipEnd
        {
            get
            {
                if (UsingStrongSide)
                {
                    return 69f / 60f;
                }
                if (UsingLow)
                {
                    return 53f / 60f;
                }
                if (UsingReverse)
                {
                    return 54f / 60f;
                }
                if (UsingNearB)
                {
                    return nearBContact.y;
                }
                return WhipEnd;
            }
        }
        [SerializeField] private AnimationClip slaveDeadFlashClip;
        [SerializeField] private AnimationClip slaveDeadNormalClip;

        [Header("固定交叉混合时长（秒）")]
        [SerializeField] private float naturalBlendSeconds = 0.15f;
        [SerializeField] private float interruptBlendSeconds = 0.12f;

        [Header("音画同步逻辑事件号（供缺口核查与事件审计）")]
        [SerializeField] private string crackAudioEventId = "Plaga_Crack_Neck";
        [SerializeField] private string revealAudioEventId = "Plaga_Reveal_Burst";
        [SerializeField] private string hissAudioEventId = "Plaga_Hiss_Active";
        [SerializeField] private string flashDeadAudioEventId = "Plaga_Flash_Kill";

        [Header("源片精确标记配置（秒 @ 60fps）")]
        [SerializeField] private PlagaMarkerDefinition[] staggerWalkMarkers =
        {
            new PlagaMarkerDefinition { markerName = "PlagaWoundExpose", sourceTimeSeconds = 0.0500f },
            new PlagaMarkerDefinition { markerName = "PlagaParasiteReveal", sourceTimeSeconds = 2.4000f },
            new PlagaMarkerDefinition { markerName = "PlagaRevealComplete", sourceTimeSeconds = 4.0667f }
        };

        [SerializeField] private PlagaMarkerDefinition[] revealFaceDownMarkers =
        {
            new PlagaMarkerDefinition { markerName = "PlagaWoundExpose", sourceTimeSeconds = 0.0500f },
            new PlagaMarkerDefinition { markerName = "PlagaParasiteReveal", sourceTimeSeconds = 2.3333f },
            new PlagaMarkerDefinition { markerName = "PlagaRevealComplete", sourceTimeSeconds = 4.0000f }
        };

        [SerializeField] private PlagaMarkerDefinition[] revealFaceUpMarkers =
        {
            new PlagaMarkerDefinition { markerName = "PlagaWoundExpose", sourceTimeSeconds = 0.0500f },
            new PlagaMarkerDefinition { markerName = "PlagaParasiteReveal", sourceTimeSeconds = 2.8833f },
            new PlagaMarkerDefinition { markerName = "PlagaRevealComplete", sourceTimeSeconds = 4.4500f }
        };

        [SerializeField] private PlagaMarkerDefinition[] attackNearMarkers =
        {
            new PlagaMarkerDefinition { markerName = "PlagaAttackWindowEnter", sourceTimeSeconds = 0.7167f },
            new PlagaMarkerDefinition { markerName = "PlagaAttackWindowExit", sourceTimeSeconds = 0.8333f }
        };

        [SerializeField] private PlagaMarkerDefinition[] attackMediumOrFarMarkers =
        {
            new PlagaMarkerDefinition { markerName = "PlagaAttackWindowEnter", sourceTimeSeconds = 0.7167f },
            new PlagaMarkerDefinition { markerName = "PlagaAttackWindowExit", sourceTimeSeconds = 0.9000f }
        };

        [SerializeField] private PlagaMarkerDefinition[] attackSpitMarkers =
        {
            new PlagaMarkerDefinition { markerName = "PlagaSpitEmit", sourceTimeSeconds = 2.0000f }
        };

        [SerializeField] private PlagaMarkerDefinition[] deadFlashMarkers =
        {
            new PlagaMarkerDefinition { markerName = "PlagaFlashKillCommit", sourceTimeSeconds = 0.2500f }
        };

        [SerializeField] private PlagaMarkerDefinition[] deadNormalMarkers =
        {
            new PlagaMarkerDefinition { markerName = "PlagaNormalDeathCommit", sourceTimeSeconds = 0.5000f }
        };

        private IEnemyDedicatedAnimationChannel animationChannel;
        private IEnemyWeaponTransactionHost weaponHost;
        private Transform parasiteSpine2Anchor;
        private PlagaMutationStage currentStage = PlagaMutationStage.Dormant;
        private bool hasMutatedInRental;
        private bool hostHeadHidden;
        private bool neckWoundVisible;
        private bool parasiteRevealed;
        private bool revealCompleted;
        private bool weakPointHitboxActive;
        private bool attackHitWindowActive;
        private bool hitCommittedForAttack;
        private ActionHandle activeHandle;
        private long activeRentalVersion;
        private string activeLayerName = string.Empty;
        private string activeStateFullPath = string.Empty;
        private int activeStateHash;
        private float activeClipDurationSeconds;
        private float previousSampleTimeSeconds;
        private float currentSampleTimeSeconds;
        private float slaveClipTimeSeconds;
        private float slaveClipOffsetSeconds;
        private int nextMarkerIndex;
        private float lastAttachmentPoseDeltaMeters;
        private string lastConsumedMarkerName = string.Empty;
        private float lastConsumedMarkerTime = -1f;
        private string lastBusinessCommitResult = "None";
        private string lastValidationFailure = string.Empty;
        private string lastAudioEventId = string.Empty;
        private readonly List<EnemyPhaseFourMarkerRecord> consumedMarkers = new List<EnemyPhaseFourMarkerRecord>(16);

        private PlayableGraph slaveGraph;
        private AnimationPlayableOutput slaveOutput;
        private AnimationMixerPlayable slaveCrossfadeMixer;
        private Playable slaveOutgoingPlayable;
        private Playable slaveCurrentPlayable;
        private double slaveOutgoingStartSeconds;
        private float slaveCrossfadeDurationSeconds;
        private float slaveCrossfadeElapsedSeconds;
        private bool slaveInCrossfade;

        public string ParticipantId
        {
            get
            {
                if (speciesKind == PlagaSpeciesKind.Che3Jaws)
                {
                    return "Plaga_Che3";
                }

                return "Plaga_Che2";
            }
        }

        public PlagaSpeciesKind SpeciesKind
        {
            get
            {
                return speciesKind;
            }
        }

        public PlagaTriggerOverrideMode TriggerOverrideMode
        {
            get
            {
                return triggerOverrideMode;
            }
            set
            {
                triggerOverrideMode = value;
            }
        }

        public PlagaMutationStage CurrentStage
        {
            get
            {
                return currentStage;
            }
        }

        public string ActiveLayerName
        {
            get
            {
                return activeLayerName;
            }
        }

        public string ActiveStateFullPath
        {
            get
            {
                return activeStateFullPath;
            }
        }

        public bool HasMutatedInRental
        {
            get
            {
                return hasMutatedInRental;
            }
        }

        public bool HostHeadHidden
        {
            get
            {
                return hostHeadHidden;
            }
        }

        public bool NeckWoundVisible
        {
            get
            {
                return neckWoundVisible;
            }
        }

        public bool ParasiteRevealed
        {
            get
            {
                return parasiteRevealed;
            }
        }

        public bool RevealCompleted
        {
            get
            {
                return revealCompleted;
            }
        }

        public bool WeakPointHitboxActive
        {
            get
            {
                return weakPointHitboxActive;
            }
        }

        public bool AttackHitWindowActive
        {
            get
            {
                return attackHitWindowActive;
            }
        }

        // 0000 与 0100 的攻击、招架碰撞轨均为 43～50 帧。旧中击标记延至 54 帧，不能延长接触。
        private const float WhipStart = 43f / 60f;
        private const float WhipEnd = 50f / 60f;
        [SerializeField, Min(0f), Tooltip("追击甩动单敌间隔，白盒调试值")]
        private float movingWhipInterval = 1.5f;
        [SerializeField, Range(0f, 1f), Tooltip("自然甩动相对主动鞭击伤害比例，白盒调试值")]
        private float movingWhipRatio = 0.3f;
        private bool hasMovingSample;
        private float nextMovingWhip;
        private Vector3 previousWhipRoot;
        private int movingWhipContacts;
        [SerializeField, Tooltip("原生酸液网格序列，按组号排列")]
        private Mesh[] acidFrames;
        [SerializeField, Tooltip("酸液白盒材质")]
        private Material acidMaterial;
        private PhaseFourEnemyProjectile acid;
        private MeshFilter acidMesh;
        private Transform acidPivot;
        private readonly Transform[] acidJaws = new Transform[4];
        private float nextSpit;
        private int acidLease;
        private static readonly string[] whipBones =
        {
            "Tentacle_00", "Tentacle_01", "Tentacle_02", "Tentacle_03",
            "Tentacle_04", "Tentacle_05", "Tentacle_06", "Tentacle_end"
        };
        private readonly Vector3[] whipStartPoints = new Vector3[8];
        private readonly Vector3[] whipEndPoints = new Vector3[8];
        private static readonly string[] jawBones =
        {
            "ParasiteHead", "L_LowerJaw2", "R_LowerJaw2", "L_UpperJaw2", "R_UpperJaw2"
        };

        public float ParryContactSeconds
        {
            get
            {
                if (speciesKind == PlagaSpeciesKind.Che2Scythe && IsPhaseFourMeleeAttackActive)
                {
                    return ActiveWhipStart;
                }
                return 0f;
            }
        }

        public bool IsPhaseFourMeleeAttackActive
        {
            get
            {
                return currentStage == PlagaMutationStage.AttackNear
                    || currentStage == PlagaMutationStage.AttackMediumOrFar
                    || currentStage == PlagaMutationStage.AttackSpit;
            }
        }

        public bool TryStartPhaseFourMeleeAttack(float targetDistance, ActionHandle handle)
        {
            if (!hasMutatedInRental || !revealCompleted || IsDeathPresentation || currentStage == PlagaMutationStage.HitReaction)
            {
                return false;
            }

            bool started;
            float nearRange = 2.2f;
            if (speciesKind == PlagaSpeciesKind.Che3Jaws)
            {
                nearRange = 1.5f;
            }
            bool low = false;
            if (speciesKind == PlagaSpeciesKind.Che2Scythe && slaveLow != null && weaponHost != null
                && weaponHost.TryReadTargetWorldPosition(out Vector3 target))
            {
                low = CanReachLowTarget(targetDistance, target.y - transform.position.y);
            }
            if (low)
            {
                started = StartMediumVariant(handle, slaveLow);
            }
            else if (targetDistance <= nearRange)
            {
                started = StartNearVariant(handle, targetDistance);
            }
            else if (CanStartAcidSpit(targetDistance))
            {
                started = TryStartAttackSpit(handle);
            }
            else if (speciesKind == PlagaSpeciesKind.Che2Scythe && targetDistance <= 2.5f && slaveReverse != null)
            {
                AnimationClip side = slaveAttackMediumOrFarClip;
                if (reverseNext)
                {
                    side = slaveReverse;
                }
                started = StartMediumVariant(handle, side);
                if (started)
                {
                    reverseNext = !reverseNext;
                }
            }
            else
            {
                started = TryStartAttackMediumOrFar(handle);
            }

            if (started)
            {
                hitCommittedForAttack = false;
            }

            return started;
        }

        public float CurrentSampleTimeSeconds
        {
            get
            {
                return currentSampleTimeSeconds;
            }
        }

        public float SlaveClipTimeSeconds
        {
            get
            {
                return slaveClipTimeSeconds;
            }
        }

        public float LastAttachmentPoseDeltaMeters
        {
            get
            {
                return lastAttachmentPoseDeltaMeters;
            }
        }

        public string LastConsumedMarkerName
        {
            get
            {
                return lastConsumedMarkerName;
            }
        }

        public float LastConsumedMarkerTime
        {
            get
            {
                return lastConsumedMarkerTime;
            }
        }

        public string LastBusinessCommitResult
        {
            get
            {
                return lastBusinessCommitResult;
            }
        }

        public string LastValidationFailure
        {
            get
            {
                return lastValidationFailure;
            }
        }

        public string LastAudioEventId
        {
            get
            {
                return lastAudioEventId;
            }
        }

        public IReadOnlyList<EnemyPhaseFourMarkerRecord> ConsumedMarkers
        {
            get
            {
                return consumedMarkers;
            }
        }

        public string DedicatedLayerName
        {
            get
            {
                if (speciesKind == PlagaSpeciesKind.Che3Jaws)
                {
                    return EnemyPhaseFourLayerNames.PlagaChe3FullBody;
                }

                return EnemyPhaseFourLayerNames.PlagaChe2FullBody;
            }
        }

        public void BindHostChannel(
            IEnemyDedicatedAnimationChannel channel,
            IEnemyWeaponTransactionHost host)
        {
            animationChannel = channel;
            weaponHost = host;
            hostAnimator = GetComponent<Animator>();
            hostLayer = -1;
            if (hostAnimator != null && hostAnimator.runtimeAnimatorController != null)
            {
                hostLayer = hostAnimator.GetLayerIndex(DedicatedLayerName);
            }
            if (parasiteVisualRoot != null && !parasiteRevealed)
            {
                parasiteVisualRoot.SetActive(false);
            }
        }

        public void ConfigureEditorReferences(
            PlagaSpeciesKind targetSpecies,
            GameObject visualRoot,
            Animator slaveAnimator,
            string weakRootName,
            AnimationClip revealClip,
            AnimationClip idleClip,
            AnimationClip moveClip,
            AnimationClip attackNearClip,
            AnimationClip attackMediumOrFarClip,
            AnimationClip attackSpitClip,
            AnimationClip hitClip,
            AnimationClip deadFlashClip,
            AnimationClip deadNormalClip)
        {
            speciesKind = targetSpecies;
            parasiteVisualRoot = visualRoot;
            jawHostNeck = null;
            jawSlaveNeck = null;
            parasiteAnimator = slaveAnimator;
            weakPointRootName = weakRootName;
            slaveRevealClip = revealClip;
            slaveIdleClip = idleClip;
            slaveMoveClip = moveClip;
            slaveAttackNearClip = attackNearClip;
            slaveAttackMediumOrFarClip = attackMediumOrFarClip;
            slaveAttackSpitClip = attackSpitClip;
            slaveHitReactionClip = hitClip;
            slaveDeadFlashClip = deadFlashClip;
            slaveDeadNormalClip = deadNormalClip;

            string layer = DedicatedLayerName;
            string prefix = "P4_PlagaChe2_";
            if (targetSpecies == PlagaSpeciesKind.Che3Jaws)
            {
                prefix = "P4_PlagaChe3_";
            }

            staggerWalkStatePath = layer + ".PlagaStaggerWalk";
            staggerWalkClipName = prefix + "StaggerWalk";
            revealFaceDownStatePath = layer + ".PlagaRevealFaceDown";
            revealFaceDownClipName = prefix + "RevealFaceDown";
            revealFaceUpStatePath = layer + ".PlagaRevealFaceUp";
            revealFaceUpClipName = prefix + "RevealFaceUp";
            activeIdleStatePath = layer + ".PlagaActiveIdle";
            activeIdleClipName = prefix + "ActiveIdle";
            activeMoveStatePath = layer + ".PlagaActiveMove";
            activeMoveClipName = prefix + "ActiveMove";
            attackNearStatePath = layer + ".PlagaAttackNear";
            attackNearClipName = prefix + "AttackNear_Host";
            hitReactionStatePath = layer + ".PlagaHitReaction";
            hitReactionClipName = prefix + "HitReaction";
            deadFlashStatePath = layer + ".PlagaDeadFlash";
            deadFlashClipName = prefix + "DeadFlash_Host";
            deadNormalStatePath = layer + ".PlagaDeadNormal";
            deadNormalClipName = prefix + "DeadNormal_Host";

            if (targetSpecies == PlagaSpeciesKind.Che3Jaws)
            {
                attackMediumOrFarStatePath = layer + ".PlagaAttackFar";
                attackMediumOrFarClipName = "P4_PlagaChe3_AttackFar_Host";
                attackSpitStatePath = layer + ".PlagaAttackSpit";
                attackSpitClipName = "P4_PlagaChe3_AttackSpit_Host";
                attackNearMarkers = new PlagaMarkerDefinition[]
                {
                    new PlagaMarkerDefinition { markerName = "PlagaAttackWindowEnter", sourceTimeSeconds = 1.3500f },
                    new PlagaMarkerDefinition { markerName = "PlagaAttackWindowExit", sourceTimeSeconds = 1.5667f }
                };
                attackMediumOrFarMarkers = new PlagaMarkerDefinition[]
                {
                    new PlagaMarkerDefinition { markerName = "PlagaAttackWindowEnter", sourceTimeSeconds = 0.9333f },
                    new PlagaMarkerDefinition { markerName = "PlagaAttackWindowExit", sourceTimeSeconds = 1.2000f }
                };
                attackSpitMarkers = new PlagaMarkerDefinition[]
                {
                    new PlagaMarkerDefinition { markerName = "PlagaSpitEmit", sourceTimeSeconds = 2.0000f }
                };
                deadFlashMarkers = new PlagaMarkerDefinition[]
                {
                    new PlagaMarkerDefinition { markerName = "PlagaFlashKillCommit", sourceTimeSeconds = 0.1667f }
                };
            }
            else
            {
                attackMediumOrFarStatePath = layer + ".PlagaAttackMedium";
                attackMediumOrFarClipName = "P4_PlagaChe2_AttackMedium_Host";
                attackSpitStatePath = string.Empty;
                attackSpitClipName = string.Empty;
                attackNearMarkers = new PlagaMarkerDefinition[]
                {
                    new PlagaMarkerDefinition { markerName = "PlagaAttackWindowEnter", sourceTimeSeconds = 0.7167f },
                    new PlagaMarkerDefinition { markerName = "PlagaAttackWindowExit", sourceTimeSeconds = 0.8333f }
                };
                attackMediumOrFarMarkers = new PlagaMarkerDefinition[]
                {
                    new PlagaMarkerDefinition { markerName = "PlagaAttackWindowEnter", sourceTimeSeconds = 0.7167f },
                    new PlagaMarkerDefinition { markerName = "PlagaAttackWindowExit", sourceTimeSeconds = 0.9000f }
                };
                deadFlashMarkers = new PlagaMarkerDefinition[]
                {
                    new PlagaMarkerDefinition { markerName = "PlagaFlashKillCommit", sourceTimeSeconds = 0.2500f }
                };
            }
        }

        public void ConfigureRuntimeMutationProbability(float probability)
        {
            if (probability <= 0f)
            {
                triggerOverrideMode = PlagaTriggerOverrideMode.ForceDisabled;
                mutationProbability = 0f;
            }
            else
            {
                triggerOverrideMode = PlagaTriggerOverrideMode.UseProbability;
                mutationProbability = Mathf.Clamp01(probability);
            }
        }

        public bool TryInterceptLethalDamage(
            float incomingDamage,
            EnemyLethalDamageSourceKind sourceKind,
            bool isStanding,
            bool isDownFaceUp,
            long rentalVersion,
            out bool suppressDismemberment)
        {
            suppressDismemberment = false;
            if (incomingDamage <= 0f)
            {
                lastValidationFailure = "致命伤害无效，不触发爆虫。";
                return false;
            }

            if (hasMutatedInRental)
            {
                lastValidationFailure = "同一租用周期内禁止二次触发爆虫变异。";
                return false;
            }

            if (triggerOverrideMode == PlagaTriggerOverrideMode.ForceDisabled)
            {
                lastValidationFailure = "爆虫开关已配置为强制关闭。";
                return false;
            }

            if (weaponHost != null && weaponHost.IsHostInProtectedAction())
            {
                lastValidationFailure = "宿主处于保护动作（门洞/窗/梯/QTE），禁止开启爆虫变异。";
                return false;
            }

            if (sourceKind == EnemyLethalDamageSourceKind.KnifeExecution
                || sourceKind == EnemyLethalDamageSourceKind.QteFinisher
                || sourceKind == EnemyLethalDamageSourceKind.Explosive
                || sourceKind == EnemyLethalDamageSourceKind.Flashbang)
            {
                lastValidationFailure = "禁止来源（" + sourceKind + "）严禁触发爆虫变异。";
                return false;
            }

            if (triggerOverrideMode == PlagaTriggerOverrideMode.UseProbability)
            {
                if (mutationProbability <= 0f)
                {
                    lastValidationFailure = "爆虫概率为 0，未触发。";
                    return false;
                }

                if (mutationProbability < 1f && UnityEngine.Random.value > mutationProbability)
                {
                    lastValidationFailure = "本次概率未命中爆虫变异。";
                    return false;
                }
            }

            PlagaMutationStage entryStage;
            string entryStatePath;
            string entryClipName;
            float defaultDuration;
            string commitLabel;

            if (isStanding)
            {
                entryStage = PlagaMutationStage.StaggerWalk;
                entryStatePath = staggerWalkStatePath;
                entryClipName = staggerWalkClipName;
                defaultDuration = 7.2000f;
                commitLabel = "EnterStaggerWalk";
            }
            else if (isDownFaceUp)
            {
                entryStage = PlagaMutationStage.RevealFaceUp;
                entryStatePath = revealFaceUpStatePath;
                entryClipName = revealFaceUpClipName;
                defaultDuration = 4.9500f;
                commitLabel = "EnterRevealFaceUp";
            }
            else
            {
                entryStage = PlagaMutationStage.RevealFaceDown;
                entryStatePath = revealFaceDownStatePath;
                entryClipName = revealFaceDownClipName;
                defaultDuration = 4.5333f;
                commitLabel = "EnterRevealFaceDown";
            }

            ActionHandle handle = default;
            if (weaponHost != null)
            {
                handle = weaponHost.IssuePhaseFourActionHandle();
            }

            if (!TryCrossFadeHost(DedicatedLayerName, entryStatePath, entryClipName, interruptBlendSeconds, handle))
            {
                return false;
            }

            hasMutatedInRental = true;
            if (rentalVersion > 0)
            {
                activeRentalVersion = rentalVersion;
            }
            else if (handle.Valid)
            {
                activeRentalVersion = handle.Object.LeaseVersion;
            }

            suppressDismemberment = true;

            if (weaponHost != null)
            {
                weaponHost.NotifyPlagaMutationActive(true);
                weaponHost.TryCommitPlagaSurvivalHealth(mutatedPhaseHealth, handle);
            }

            AnimationClip appearance = slaveRevealClip;
            if (speciesKind == PlagaSpeciesKind.Che2Scythe && slaveFirstAppearance != null)
            {
                appearance = slaveFirstAppearance;
            }
            EnterPlagaStage(
                entryStage,
                DedicatedLayerName,
                entryStatePath,
                handle,
                ReadLayerClipLength(DedicatedLayerName, defaultDuration),
                commitLabel,
                appearance,
                interruptBlendSeconds,
                false);

            return true;
        }

        public bool TryStartActiveIdle(ActionHandle handle)
        {
            if (!hasMutatedInRental)
            {
                lastValidationFailure = "尚未进入爆虫变异，禁止启动 ActiveIdle。";
                return false;
            }

            if (!TryCrossFadeHost(DedicatedLayerName, activeIdleStatePath, activeIdleClipName, naturalBlendSeconds, handle))
            {
                return false;
            }

            AnimationClip idle = slaveIdleClip;
            bool afterReveal = currentStage == PlagaMutationStage.StaggerWalk
                || currentStage == PlagaMutationStage.RevealFaceDown || currentStage == PlagaMutationStage.RevealFaceUp;
            if (afterReveal && slaveBeforeIdle != null)
            {
                idle = slaveBeforeIdle;
            }
            EnterPlagaStage(
                PlagaMutationStage.ActiveIdle,
                DedicatedLayerName,
                activeIdleStatePath,
                handle,
                ReadLayerClipLength(DedicatedLayerName, 12.0333f),
                "EnterActiveIdle",
                idle,
                naturalBlendSeconds,
                true);
            return true;
        }

        public bool TryStartActiveMove(ActionHandle handle)
        {
            if (!hasMutatedInRental || !revealCompleted)
            {
                lastValidationFailure = "爆虫尚未完成展开，禁止启动 ActiveMove。";
                return false;
            }

            if (!TryCrossFadeHost(DedicatedLayerName, activeMoveStatePath, activeMoveClipName, naturalBlendSeconds, handle))
            {
                return false;
            }

            EnterPlagaStage(
                PlagaMutationStage.ActiveMove,
                DedicatedLayerName,
                activeMoveStatePath,
                handle,
                ReadLayerClipLength(DedicatedLayerName, 10.3667f),
                "EnterActiveMove",
                slaveMoveClip,
                naturalBlendSeconds,
                true);
            return true;
        }

        public bool TryStartAttackNear(ActionHandle handle)
        {
            return StartNearVariant(handle, float.PositiveInfinity);
        }

        private bool StartNearVariant(ActionHandle handle, float targetDistance)
        {
            if (!hasMutatedInRental || !revealCompleted)
            {
                lastValidationFailure = "爆虫尚未完成展开，禁止开放寄生体近距攻击。";
                return false;
            }

            float fallbackDur = 2.4167f;
            if (speciesKind == PlagaSpeciesKind.Che3Jaws)
            {
                fallbackDur = 3.3333f;
            }

            AnimationClip near = slaveAttackNearClip;
            string path = attackNearStatePath;
            string label = attackNearClipName;
            int next = 0;
            float duration = ReadSlaveClipDuration(near, fallbackDur);
            if (speciesKind == PlagaSpeciesKind.Che2Scythe && slaveNearB != null
                && nearBContact.x > 0f && nearBContact.y > nearBContact.x && nearBContact.y <= slaveNearB.length)
            {
                // 只在前方扫描可接触的距离内使用强侧击。错过距离时回到普通近击。
                if (nearSequence == 2 && targetDistance >= 0.9f && targetDistance <= 1.8f && slaveStrongSide != null)
                {
                    near = slaveStrongSide;
                    path += "Strong";
                    label = "P4_PlagaChe2_AttackStrong_Host";
                    duration = Mathf.Max(near.length, 160f / 60f);
                }
                else if (nearSequence == 1)
                {
                    near = slaveNearB;
                    duration = near.length;
                    next = 2;
                }
                else
                {
                    next = 1;
                }
            }
            // AttackOneShotKillNear 的入口是 0200，随后直接切到 0002，不插入远距等待。
            if (speciesKind == PlagaSpeciesKind.Che3Jaws)
            {
                if (slaveFarStart == null || near == null)
                {
                    lastValidationFailure = "吞头虫缺少近咬起手或接触片段。";
                    return false;
                }
                duration = slaveFarStart.length + near.length;
                near = slaveFarStart;
            }
            if (!TryCrossFadeHost(DedicatedLayerName, path, label, naturalBlendSeconds, handle))
            {
                return false;
            }
            nearSequence = next;
            EnterPlagaStage(
                PlagaMutationStage.AttackNear,
                DedicatedLayerName,
                path,
                handle,
                duration,
                "EnterAttackNear",
                near,
                naturalBlendSeconds,
                true);
            return true;
        }

        private static bool CanReachLowTarget(float distance, float height)
        {
            // 低位分支来自原生高度条件。只开放各高度样本都能触及的交集。
            return height <= -0.5f && height >= -1.5f && distance >= 1.2f && distance <= 2.2f;
        }

        public bool TryStartAttackMediumOrFar(ActionHandle handle)
        {
            return StartMediumVariant(handle, slaveAttackMediumOrFarClip);
        }

        private bool StartMediumVariant(ActionHandle handle, AnimationClip first)
        {
            if (!hasMutatedInRental || !revealCompleted)
            {
                lastValidationFailure = "爆虫尚未完成展开，禁止开放寄生体中远距攻击。";
                return false;
            }

            if (!TryCrossFadeHost(DedicatedLayerName, attackMediumOrFarStatePath, attackMediumOrFarClipName, naturalBlendSeconds, handle))
            {
                return false;
            }

            float fallbackDur = 2.4167f;
            if (speciesKind == PlagaSpeciesKind.Che3Jaws)
            {
                fallbackDur = 3.1667f;
            }

            float duration = ReadSlaveClipDuration(first, fallbackDur);
            if (speciesKind == PlagaSpeciesKind.Che3Jaws && slaveFarStart != null && first != null)
            {
                first = slaveFarStart;
                duration += first.length;
            }
            EnterPlagaStage(
                PlagaMutationStage.AttackMediumOrFar,
                DedicatedLayerName,
                attackMediumOrFarStatePath,
                handle,
                duration,
                "EnterAttackMediumOrFar",
                first,
                naturalBlendSeconds,
                true);
            return true;
        }

        public bool CanStartAcidSpit(float distance)
        {
            return speciesKind == PlagaSpeciesKind.Che3Jaws && revealCompleted && !IsDeathPresentation
                && distance >= 5f && distance <= 7f && Time.time >= nextSpit
                && acidMaterial != null && acidFrames != null && acidFrames.Length > 0
                && (acid == null || !acid.InFlight);
        }

        private bool TryReadAcidMouth(out Vector3 center)
        {
            center = Vector3.zero;
            if (acidPivot == null && parasiteVisualRoot != null)
            {
                foreach (Transform bone in parasiteVisualRoot.GetComponentsInChildren<Transform>(true))
                {
                    if (bone.name == "Neck_Chain_00")
                    {
                        acidPivot = bone;
                    }
                    for (int i = 0; i < acidJaws.Length; i++)
                    {
                        if (bone.name == jawBones[i + 1])
                        {
                            acidJaws[i] = bone;
                        }
                    }
                }
            }
            if (acidPivot == null)
            {
                return false;
            }
            foreach (Transform tip in acidJaws)
            {
                if (tip == null || !tip.IsChildOf(acidPivot))
                {
                    return false;
                }
                center += tip.position * 0.25f;
            }
            return true;
        }

        private void AlignSpitPose()
        {
            if (weaponHost == null || !weaponHost.TryReadTargetWorldPosition(out Vector3 target)
                || !TryReadAcidMouth(out Vector3 center))
            {
                return;
            }
            // 原片下探时颚心穿地。只补偿朝目标的俯仰，保留侧摆和原有链长。
            Vector3 from = center - acidPivot.position;
            Vector3 aim = target + Vector3.up - acidPivot.position;
            Vector3 planar = Vector3.ProjectOnPlane(from, Vector3.up);
            float range = Vector3.ProjectOnPlane(aim, Vector3.up).magnitude;
            if (planar.sqrMagnitude < 0.0001f || range < 0.1f)
            {
                return;
            }
            Vector3 corrected = planar.normalized + Vector3.up * Mathf.Clamp(aim.y / range, -0.25f, 0.25f);
            if (from.normalized.y < corrected.normalized.y)
            {
                acidPivot.rotation = Quaternion.FromToRotation(from, corrected) * acidPivot.rotation;
            }
        }

        private void EmitAcid()
        {
            hitCommittedForAttack = true;
            if (!weaponHost.IsActionHandleValid(activeHandle) || acidFrames == null || acidFrames.Length == 0
                || acidMaterial == null || !weaponHost.TryReadTargetWorldPosition(out Vector3 target)
                || !TryReadAcidMouth(out Vector3 source))
            {
                lastBusinessCommitResult = "SpitRejected";
                return;
            }
            if (acid == null)
            {
                var shell = new GameObject("Che3_Acid");
                shell.SetActive(false);
                acid = shell.AddComponent<PhaseFourEnemyProjectile>();
                acid.ConfigureKind(PhaseFourProjectileKind.Acid, false, false);
                var visual = new GameObject("AcidSurface");
                visual.transform.SetParent(shell.transform, false);
                acidMesh = visual.AddComponent<MeshFilter>();
                visual.AddComponent<MeshRenderer>().sharedMaterial = acidMaterial;
                float length = 0f;
                foreach (Mesh frame in acidFrames)
                {
                    length = Mathf.Max(length, frame.bounds.size.magnitude);
                }
                visual.transform.localScale = Vector3.one * (0.24f / Mathf.Max(length, 0.00001f));
            }
            if (acid.InFlight)
            {
                return;
            }
            Vector3 offset = target + Vector3.up - source;
            if (offset.sqrMagnitude < 0.001f || Vector3.Dot(transform.forward, offset) <= 0f)
            {
                return;
            }
            float fallTime = Mathf.Max(0f, (offset.magnitude - 2.5f) / 15f);
            offset.y += 4f * fallTime * fallTime;
            acidMesh.sharedMesh = acidFrames[0];
            acid.ConfigureCombatSource(transform, 16f);
            acid.Launch(++acidLease, activeHandle.Id, activeHandle.Object.LeaseVersion,
                source, Quaternion.LookRotation(offset), offset.normalized * 15f, 8f, 0f, 2f);
            nextSpit = Time.time + 6f;
            lastBusinessCommitResult = "AcidLaunched";
        }

        private void TickMovingWhip(float deltaTime, long lease)
        {
            bool moving = currentStage == PlagaMutationStage.ActiveMove
                || (currentStage == PlagaMutationStage.ActiveIdle && movingSlave);
            if (speciesKind != PlagaSpeciesKind.Che2Scythe || !moving || slaveInCrossfade
                || !revealCompleted || weaponHost == null || lease != activeRentalVersion || !parasiteRevealed)
            {
                hasMovingSample = false;
                return;
            }
            for (int i = 0; i < whipBones.Length; i++)
            {
                if (!weaponHost.TryReadAttachmentWorldPose(whipBones[i], out whipEndPoints[i], out _))
                {
                    hasMovingSample = false;
                    return;
                }
            }
            float travel = (transform.position - previousWhipRoot).sqrMagnitude;
            bool sweep = hasMovingSample && travel > 0.0000001f && travel < 1f && Time.time >= nextMovingWhip;
            hasMovingSample = true;
            previousWhipRoot = transform.position;
            if (sweep && weaponHost.TryCommitMovingWhip(lease, 20f * movingWhipRatio,
                whipStartPoints, whipEndPoints, deltaTime))
            {
                nextMovingWhip = Time.time + movingWhipInterval;
                movingWhipContacts++;
            }
            System.Array.Copy(whipEndPoints, whipStartPoints, whipEndPoints.Length);
        }

        public bool TryStartAttackSpit(ActionHandle handle)
        {
            if (speciesKind != PlagaSpeciesKind.Che3Jaws)
            {
                lastValidationFailure = "che2 镰刀触手虫不具备喷吐动作，已阻断跨虫种调用。";
                return false;
            }

            if (!hasMutatedInRental || !revealCompleted)
            {
                lastValidationFailure = "che3 尚未完成展开，禁止触发喷吐攻击。";
                return false;
            }

            if (!TryCrossFadeHost(DedicatedLayerName, attackSpitStatePath, attackSpitClipName, naturalBlendSeconds, handle))
            {
                return false;
            }

            EnterPlagaStage(
                PlagaMutationStage.AttackSpit,
                DedicatedLayerName,
                attackSpitStatePath,
                handle,
                Mathf.Max(ReadSlaveClipDuration(slaveAttackSpitClip, 180f / 60f),
                    ReadLayerClipLength(DedicatedLayerName, 260f / 60f)),
                "EnterAttackSpit",
                slaveAttackSpitClip,
                naturalBlendSeconds,
                true);
            return true;
        }

        private AnimationClip SelectHitClip()
        {
            if (speciesKind != PlagaSpeciesKind.Che3Jaws || weaponHost == null)
            {
                return slaveHitReactionClip;
            }
            HitboxType part = weaponHost.PhaseFourHitRegion;
            if (part == HitboxType.Head && slaveHeadHit != null)
            {
                return slaveHeadHit;
            }
            if ((part == HitboxType.LeftLeg || part == HitboxType.RightLeg) && slaveLegHit != null)
            {
                return slaveLegHit;
            }
            if (slaveBodyHitB != null)
            {
                nextBodyB = !nextBodyB;
                if (!nextBodyB)
                {
                    return slaveBodyHitB;
                }
            }
            return slaveHitReactionClip;
        }

        // 这组只有前向扇区。侧后命中保留原有兼容姿态。
        private static string SelectReactionSuffix(float angle, bool heavy)
        {
            if (Mathf.Abs(angle) > 67.5f)
            {
                return string.Empty;
            }
            if (angle < -22.5f)
            {
                if (heavy)
                {
                    return "6364";
                }
                return "6361";
            }
            if (angle > 22.5f)
            {
                if (heavy)
                {
                    return "6365";
                }
                return "6362";
            }
            if (heavy)
            {
                return "6363";
            }
            return string.Empty;
        }

        public bool TryStartHitReaction(ActionHandle handle)
        {
            if (!hasMutatedInRental || !revealCompleted)
            {
                lastValidationFailure = "爆虫尚未完成展开，无法进入寄生体受击动作。";
                return false;
            }

            string state = hitReactionStatePath;
            string clip = hitReactionClipName;
            if (weaponHost != null)
            {
                string suffix = SelectReactionSuffix(weaponHost.PhaseFourHitAngle, weaponHost.PhaseFourHeavyHit);
                state += suffix;
                clip += suffix;
            }
            if (!TryCrossFadeHost(DedicatedLayerName, state, clip, interruptBlendSeconds, handle))
            {
                return false;
            }

            AnimationClip reaction = SelectHitClip();
            float fallbackDur = 2.3333f;
            if (speciesKind == PlagaSpeciesKind.Che3Jaws)
            {
                fallbackDur = 2.9167f;
            }

            EnterPlagaStage(
                PlagaMutationStage.HitReaction,
                DedicatedLayerName,
                state,
                handle,
                Mathf.Max(ReadSlaveClipDuration(reaction, fallbackDur),
                    ReadLayerClipLength(DedicatedLayerName, fallbackDur)),
                "EnterHitReaction",
                reaction,
                interruptBlendSeconds,
                true);
            return true;
        }

        public bool TryStartFlashDeath(ActionHandle handle)
        {
            if (!hasMutatedInRental || !parasiteRevealed || IsDeathPresentation)
            {
                lastValidationFailure = "虫体尚未显露或已进入死亡演出。";
                return false;
            }

            ReleaseHostForDeath(handle);
            attackHitWindowActive = false;
            EnterPlagaStage(
                PlagaMutationStage.DeadFlash,
                DedicatedLayerName,
                deadFlashStatePath,
                handle,
                ReadSlaveClipDuration(slaveDeadFlashClip, 2.5000f),
                "EnterDeadFlash",
                slaveDeadFlashClip,
                interruptBlendSeconds,
                true);
            return true;
        }

        private void ReleaseHostForDeath(ActionHandle deathHandle)
        {
            if (animationChannel != null)
            {
                animationChannel.ReleaseDedicatedLayer(DedicatedLayerName, interruptBlendSeconds);
            }
            if (weaponHost != null && weakPointHitboxActive)
            {
                // 闪光已换发死亡凭证，被中断的攻击凭证不能关闭受击盒。
                weaponHost.TrySetWeakPointHitboxActive(weakPointRootName, false, deathHandle);
            }
            weakPointHitboxActive = false;
        }

        public bool TryStartNormalDeath(ActionHandle handle)
        {
            if (!hasMutatedInRental)
            {
                lastValidationFailure = "尚未进入爆虫阶段，无法触发爆虫常规死亡。";
                return false;
            }

            ReleaseHostForDeath(handle);
            attackHitWindowActive = false;
            float fallbackDur = 4.1667f;
            if (speciesKind == PlagaSpeciesKind.Che3Jaws)
            {
                fallbackDur = 4.3333f;
            }

            EnterPlagaStage(
                PlagaMutationStage.DeadNormal,
                DedicatedLayerName,
                deadNormalStatePath,
                handle,
                ReadSlaveClipDuration(slaveDeadNormalClip, fallbackDur),
                "EnterDeadNormal",
                slaveDeadNormalClip,
                interruptBlendSeconds,
                true);
            return true;
        }

        public void OnFlashbangHit(float blindDurationSeconds, bool hasDirectLineOfSight)
        {
            TryInterceptFlashbangHit(blindDurationSeconds, hasDirectLineOfSight, activeRentalVersion);
        }

        public bool TryInterceptFlashbangHit(float blindDurationSeconds, bool hasDirectLineOfSight, long rentalVersion)
        {
            if (!hasMutatedInRental || !parasiteRevealed || !hasDirectLineOfSight || blindDurationSeconds <= 0f)
            {
                return false;
            }

            if (currentStage == PlagaMutationStage.DeadFlash || currentStage == PlagaMutationStage.DeadNormal)
            {
                return true;
            }

            if (activeRentalVersion > 0 && rentalVersion > 0 && activeRentalVersion != rentalVersion)
            {
                return false;
            }

            ActionHandle handle = activeHandle;
            if (weaponHost != null)
            {
                handle = weaponHost.IssuePhaseFourActionHandle();
            }

            if (TryStartFlashDeath(handle))
            {
                lastAudioEventId = flashDeadAudioEventId;
                lastBusinessCommitResult = "FlashbangInstantKillTriggered";
                if (weaponHost != null)
                {
                    weaponHost.RequestPhaseFourTerminalDeath(EnemyLethalDamageSourceKind.Flashbang, handle);
                }
                return true;
            }

            if (weaponHost != null)
            {
                weaponHost.RequestPhaseFourTerminalDeath(EnemyLethalDamageSourceKind.Flashbang, handle);
            }

            return true;
        }

        public void TickPhaseFour(float deltaTime, float simulationTime, long rentalVersion, bool isPaused)
        {
            if (acid != null && acid.InFlight)
            {
                if (acid.OwnerLeaseVersion != rentalVersion)
                {
                    acid.DeactivateAndReturnToPool();
                }
                else if (!isPaused && deltaTime > 0f)
                {
                    acid.TickProjectile(deltaTime, false);
                    int frame = Mathf.FloorToInt(acid.ElapsedSeconds * 60f) % acidFrames.Length;
                    acidMesh.sharedMesh = acidFrames[frame];
                }
            }
            lastConsumedMarkerName = string.Empty;
            lastConsumedMarkerTime = -1f;
            lastBusinessCommitResult = "None";

            if (isPaused || deltaTime <= 0f || currentStage == PlagaMutationStage.Dormant || (jawPairSession != 0 && !IsDeathPresentation))
            {
                return;
            }

            if (activeHandle.Valid && rentalVersion > 0 && activeHandle.Object.LeaseVersion != rentalVersion)
            {
                OnPhaseFourActionCanceled(activeHandle);
                lastBusinessCommitResult = "RejectedStaleLease";
                return;
            }

            previousSampleTimeSeconds = currentSampleTimeSeconds;
            currentSampleTimeSeconds += deltaTime;
            slaveClipTimeSeconds = currentSampleTimeSeconds;

            SyncLocomotionClip();
            bool nearSequenceActive = currentStage == PlagaMutationStage.AttackNear
                && speciesKind == PlagaSpeciesKind.Che3Jaws && slaveFarStart != null && slaveAttackNearClip != null;
            bool farSequence = currentStage == PlagaMutationStage.AttackMediumOrFar
                && speciesKind == PlagaSpeciesKind.Che3Jaws && slaveFarStart != null && slaveAttackMediumOrFarClip != null;
            bool jawSequence = nearSequenceActive || farSequence;
            if (nearSequenceActive && !jawStriking && currentSampleTimeSeconds >= slaveFarStart.length)
            {
                StartJawStrike(slaveAttackNearClip, slaveFarStart.length);
            }
            else if (farSequence && !jawStriking)
            {
                AdvanceFarAttack();
            }

            float slaveEvalTime = currentSampleTimeSeconds - slaveClipOffsetSeconds;
            if (jawSequence)
            {
                UpdateJawWindupFacing(deltaTime, slaveEvalTime);
            }
            else if (speciesKind == PlagaSpeciesKind.Che2Scythe
                && (currentStage == PlagaMutationStage.AttackNear || currentStage == PlagaMutationStage.AttackMediumOrFar))
            {
                // 鞭击无独立 FollowFix 轨。以原生 ActTiming 起点为保守边界，之后只保留动作自身旋转。
                float lockSeconds = 29f / 60f;
                if (UsingStrongSide)
                {
                    lockSeconds = 39f / 60f;
                }
                if (slaveEvalTime < lockSeconds - 0.00001f)
                {
                    UpdateWindupFacing(deltaTime);
                }
            }
            if (slaveEvalTime < 0f)
            {
                slaveEvalTime = 0f;
            }

            if (currentStage == PlagaMutationStage.HitReaction && stageSlaveClip != null
                && slaveIdleClip != null && slaveClipOffsetSeconds == 0f && slaveEvalTime >= stageSlaveClip.length)
            {
                // 宿主硬直更长时，虫体先自然回到活动姿势，避免定格等待。
                slaveClipOffsetSeconds = stageSlaveClip.length;
                slaveEvalTime -= slaveClipOffsetSeconds;
                stageSlaveClip = slaveIdleClip;
                SwitchSlaveClipWithCrossfade(slaveIdleClip, naturalBlendSeconds);
            }
            if (parasiteRevealed || slaveGraph.IsValid())
            {
                EvaluateSlavePlayableGraph(deltaTime, slaveEvalTime);
                if (currentStage == PlagaMutationStage.AttackSpit)
                {
                    AlignSpitPose();
                }
            }

            PlagaMarkerDefinition[] activeMarkers = ResolveMarkersForStage(currentStage);
            if (jawSequence)
            {
                if (jawStriking)
                {
                    // 近咬 81～94 帧相对 0002，远咬 56～72 帧相对 0202。
                    ConsumeMarkersArray(activeMarkers, previousSampleTimeSeconds - slaveClipOffsetSeconds,
                        currentSampleTimeSeconds - slaveClipOffsetSeconds, rentalVersion);
                }
            }
            else
            {
                ConsumeMarkersArray(activeMarkers, previousSampleTimeSeconds, currentSampleTimeSeconds, rentalVersion);
            }

            if (ParryContactSeconds > 0f)
            {
                attackHitWindowActive = currentSampleTimeSeconds >= ActiveWhipStart && currentSampleTimeSeconds < ActiveWhipEnd;
                if (!hitCommittedForAttack && weaponHost != null && previousSampleTimeSeconds < ActiveWhipEnd
                    && currentSampleTimeSeconds >= ActiveWhipStart && slaveCurrentPlayable.IsValid())
                {
                    hitCommittedForAttack = TrySweepAttackWindow(deltaTime, slaveEvalTime);
                }
            }
            else if (speciesKind == PlagaSpeciesKind.Che3Jaws
                && (currentStage == PlagaMutationStage.AttackNear || currentStage == PlagaMutationStage.AttackMediumOrFar))
            {
                if (!hitCommittedForAttack && weaponHost != null && slaveCurrentPlayable.IsValid()
                    && (!jawSequence || jawStriking))
                {
                    hitCommittedForAttack = TrySweepAttackWindow(deltaTime, slaveEvalTime);
                }
            }
            else if (currentStage == PlagaMutationStage.AttackSpit && attackHitWindowActive
                && !hitCommittedForAttack && weaponHost != null)
            {
                EmitAcid();
            }

            if (currentStage == PlagaMutationStage.Dormant)
            {
                return;
            }

            float completionTime = activeClipDurationSeconds - naturalBlendSeconds;
            if (completionTime <= 0f)
            {
                completionTime = activeClipDurationSeconds;
            }

            if (currentStage == PlagaMutationStage.StaggerWalk
                || currentStage == PlagaMutationStage.RevealFaceDown
                || currentStage == PlagaMutationStage.RevealFaceUp)
            {
                if (currentSampleTimeSeconds >= completionTime)
                {
                    if (!revealCompleted)
                    {
                        revealCompleted = true;
                        SyncRevealedHitboxes(activeHandle);
                    }

                    TryStartActiveIdle(activeHandle);
                }
            }
            else if (currentStage == PlagaMutationStage.AttackNear
                || currentStage == PlagaMutationStage.AttackMediumOrFar
                || currentStage == PlagaMutationStage.AttackSpit
                || currentStage == PlagaMutationStage.HitReaction)
            {
                if (currentSampleTimeSeconds >= completionTime)
                {
                    attackHitWindowActive = false;
                    TryStartActiveIdle(activeHandle);
                }
            }
            else if (IsDeathPresentation && currentSampleTimeSeconds >= activeClipDurationSeconds)
            {
                if (parasiteVisualRoot != null)
                {
                    parasiteVisualRoot.SetActive(false);
                }
                DestroySlaveGraph();
                parasiteRevealed = false;
                revealCompleted = false;
                currentStage = PlagaMutationStage.Dormant;
                activeHandle = default;
                lastBusinessCommitResult = "DeathPresentationCompleted";
            }
        }

        private bool IsDeathPresentation => currentStage == PlagaMutationStage.DeadFlash
            || currentStage == PlagaMutationStage.DeadNormal;

        private void SyncLocomotionClip()
        {
            if (currentStage != PlagaMutationStage.ActiveIdle || hostAnimator == null || hostLayer < 0
                || slaveIdleClip == null || slaveMoveClip == null || !hostAnimator.isInitialized)
            {
                return;
            }
            AnimatorStateInfo state = hostAnimator.GetCurrentAnimatorStateInfo(hostLayer);
            if (hostAnimator.IsInTransition(hostLayer))
            {
                state = hostAnimator.GetNextAnimatorStateInfo(hostLayer);
            }
            bool moving = state.fullPathHash == Animator.StringToHash(activeMoveStatePath);
            if (moving == movingSlave)
            {
                if (!moving && slaveBeforeIdle != null && stageSlaveClip == slaveBeforeIdle
                    && currentSampleTimeSeconds >= slaveBeforeIdle.length)
                {
                    slaveClipOffsetSeconds = slaveBeforeIdle.length;
                    stageSlaveClip = slaveIdleClip;
                    SwitchSlaveClipWithCrossfade(slaveIdleClip, naturalBlendSeconds);
                }
                return;
            }
            movingSlave = moving;
            slaveClipOffsetSeconds = currentSampleTimeSeconds;
            AnimationClip next = slaveIdleClip;
            if (moving)
            {
                next = slaveMoveClip;
            }
            else if (slaveIdleB != null)
            {
                next = slaveIdleB;
            }
            stageSlaveClip = next;
            SwitchSlaveClipWithCrossfade(next, naturalBlendSeconds);
        }

        private void UpdateJawWindupFacing(float deltaTime, float clipTime)
        {
            if (jawStriking)
            {
                // 0202 的 FollowFix 在第 47 帧。0002 缺少同名轨，保守地在 ParryStart 停止修正。
                float lockSeconds = 47f / 60f;
                if (currentStage == PlagaMutationStage.AttackNear)
                {
                    lockSeconds = 66f / 60f;
                }
                if (clipTime >= lockSeconds - 0.00001f)
                {
                    return;
                }
            }
            UpdateWindupFacing(deltaTime);
        }

        private void UpdateWindupFacing(float deltaTime)
        {
            if (weaponHost == null || !weaponHost.IsActionHandleValid(activeHandle)
                || !weaponHost.TryReadTargetWorldPosition(out Vector3 target))
            {
                return;
            }
            Vector3 origin = transform.position;
            Vector3 direction = Vector3.ProjectOnPlane(target - origin, Vector3.up);
            if (direction.sqrMagnitude <= 0.01f)
            {
                return;
            }
            // 采用原生 EnemyRotationBody 参数限制每步修正量，实际朝向仍由宿主运动执行器提交。
            Vector3 forward = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
            float yaw = Vector3.SignedAngle(forward, direction, Vector3.up);
            float maxStep = 240f * deltaTime;
            float step = Mathf.Clamp(yaw, -maxStep, maxStep);
            Vector3 heading = Quaternion.AngleAxis(step, Vector3.up) * forward;
            weaponHost.RequestRangedFaceTarget(origin + heading);
        }

        private void AdvanceFarAttack()
        {
            if (currentSampleTimeSeconds < slaveFarStart.length)
            {
                return;
            }
            bool inRange = weaponHost != null && weaponHost.TryReadTargetWorldPosition(out Vector3 target)
                && Vector3.Distance(transform.position, target) <= 2.7f;
            float strikeStart = slaveFarStart.length;
            if (!inRange && slaveFarLoop != null)
            {
                if (!farWaiting)
                {
                    farWaiting = true;
                    slaveClipOffsetSeconds = slaveFarStart.length;
                    activeClipDurationSeconds += slaveFarLoop.length;
                    SwitchSlaveClipWithCrossfade(slaveFarLoop, naturalBlendSeconds);
                }
                strikeStart += slaveFarLoop.length;
                if (currentSampleTimeSeconds < strikeStart)
                {
                    return;
                }
            }
            else if (farWaiting)
            {
                strikeStart = currentSampleTimeSeconds;
            }
            StartJawStrike(slaveAttackMediumOrFarClip, strikeStart);
        }

        private void StartJawStrike(AnimationClip strike, float strikeStart)
        {
            jawStriking = true;
            stageSlaveClip = strike;
            slaveClipOffsetSeconds = strikeStart;
            activeClipDurationSeconds = strikeStart + strike.length;
            SwitchSlaveClipWithCrossfade(strike, naturalBlendSeconds);
        }

        private bool TrySweepAttackWindow(float deltaTime, float restoreTime)
        {
            bool jaws = speciesKind == PlagaSpeciesKind.Che3Jaws;
            float open = ActiveWhipStart;
            float close = ActiveWhipEnd;
            float damage = 20f;
            string[] bones = whipBones;
            if (jaws)
            {
                bones = jawBones;
                open = 56f / 60f;
                close = 72f / 60f;
                if (currentStage == PlagaMutationStage.AttackNear)
                {
                    open = 81f / 60f;
                    close = 94f / 60f;
                    damage = 42f;
                }
            }
            float previous = previousSampleTimeSeconds - slaveClipOffsetSeconds;
            float start = Mathf.Max(open, previous);
            float stop = Mathf.Min(close, restoreTime);
            if (stop < start || previous >= close)
            {
                return false;
            }
            ActionHandle sampledHandle = activeHandle;
            try
            {
                Vector3[] first = whipStartPoints;
                Vector3[] last = whipEndPoints;
                if (!ReadContactPose(start, first, bones))
                {
                    return false;
                }
                // 低帧时也逐个源帧采样，避免整段挥击被压成一条弦。
                int nextFrame = Mathf.FloorToInt(start * 60f) + 1;
                do
                {
                    float end = Mathf.Min(stop, nextFrame / 60f);
                    if (!ReadContactPose(end, last, bones))
                    {
                        return false;
                    }
                    float from = Mathf.Clamp01((start - previous) / deltaTime);
                    float to = Mathf.Clamp01((end - previous) / deltaTime);
                    bool committed;
                    if (jaws)
                    {
                        committed = weaponHost.TryCommitPhaseFourJawHit(sampledHandle, damage, first, last, from, to, deltaTime);
                    }
                    else
                    {
                        // 每段最多跨一个源帧。防守窗口先于攻击结束，尾段仍可造成接触。
                        bool canParry = start < WhipParryEnd;
                        committed = weaponHost.TryCommitPhaseFourWhipHit(sampledHandle, damage, first, last, from, to, deltaTime, canParry);
                    }
                    if (committed)
                    {
                        return true;
                    }
                    Vector3[] swap = first;
                    first = last;
                    last = swap;
                    start = end;
                    nextFrame++;
                }
                while (start < stop);
                return false;
            }
            finally
            {
                if (activeHandle == sampledHandle && IsPhaseFourMeleeAttackActive)
                {
                    EvaluateSlavePlayableGraph(0f, restoreTime);
                }
            }
        }

        private bool ReadContactPose(float time, Vector3[] points, string[] bones)
        {
            EvaluateSlavePlayableGraph(0f, time);
            for (int index = 0; index < bones.Length; index++)
            {
                if (!weaponHost.TryReadAttachmentWorldPose(bones[index], out points[index], out _))
                {
                    lastValidationFailure = "缺失攻击骨点 " + bones[index];
                    return false;
                }
            }
            return true;
        }

        public void LateTickPhaseFour(float deltaTime, float simulationTime, long rentalVersion, bool isPaused)
        {
            if (parasiteVisualRoot == null || weaponHost == null)
            {
                lastAttachmentPoseDeltaMeters = 0f;
                return;
            }

            if (!isPaused && deltaTime > 0f)
            {
                TickMovingWhip(deltaTime, rentalVersion);
            }
            // 宿主进出配对时仍在混合。仅校正虫体颈骨接点，保留原片关节旋转与双方根位移。
            if (!IsDeathPresentation && jawHostNeck != null && jawSlaveNeck != null)
            {
                if (jawPairSession != 0 && jawPairClip != null)
                {
                    jawSlaveNeck.position = jawHostNeck.position;
                }
                else if (slaveInCrossfade && jawReleasePlayable.IsValid()
                    && jawReleasePlayable.Equals(slaveOutgoingPlayable) && slaveCrossfadeDurationSeconds > 0f)
                {
                    // 随该次配对的淡出权重回到普通姿态，不能在释放首帧直接撤掉校正。
                    float elapsed = slaveCrossfadeElapsedSeconds / slaveCrossfadeDurationSeconds;
                    float weight = Mathf.SmoothStep(1f, 0f, elapsed);
                    jawSlaveNeck.position = Vector3.Lerp(jawSlaveNeck.position, jawHostNeck.position, weight);
                }
            }

            if (parasiteSpine2Anchor == null)
            {
                Transform[] children = parasiteVisualRoot.GetComponentsInChildren<Transform>(true);
                for (int index = 0; index < children.Length; index++)
                {
                    if (children[index] != null && string.Equals(children[index].name, "Spine_2", StringComparison.Ordinal))
                    {
                        parasiteSpine2Anchor = children[index];
                        break;
                    }
                }

                if (parasiteSpine2Anchor == null)
                {
                    parasiteSpine2Anchor = parasiteVisualRoot.transform;
                }
            }

            Vector3 socketPos;
            Quaternion socketRot;
            if (weaponHost.TryReadAttachmentWorldPose(headNeckSocketName, out socketPos, out socketRot))
            {
                lastAttachmentPoseDeltaMeters = Vector3.Distance(parasiteSpine2Anchor.position, socketPos);
            }
        }

        public void OnPhaseFourActionCanceled(ActionHandle canceledHandle)
        {
            if (jawPairSession != 0)
            {
                return;
            }
            if (IsDeathPresentation || (canceledHandle.Valid && activeHandle.Valid && canceledHandle != activeHandle))
            {
                return;
            }

            attackHitWindowActive = false;
            currentStage = PlagaMutationStage.Dormant;
            stageSlaveClip = null;
            activeHandle = default;
            DestroySlaveGraph();
            if (animationChannel != null)
            {
                animationChannel.ReleaseDedicatedLayer(DedicatedLayerName, interruptBlendSeconds);
            }

            lastBusinessCommitResult = "ActionCanceled";
        }

        public void OnPhaseFourHitInterrupted(long rentalVersion)
        {
            attackHitWindowActive = false;
            if (!hasMutatedInRental || !revealCompleted)
            {
                return;
            }

            if (currentStage == PlagaMutationStage.DeadFlash || currentStage == PlagaMutationStage.DeadNormal)
            {
                return;
            }

            if (weaponHost != null && (activeRentalVersion <= 0 || activeRentalVersion == rentalVersion))
            {
                ActionHandle hitHandle = weaponHost.IssuePhaseFourActionHandle();
                TryStartHitReaction(hitHandle);
            }
        }

        public void OnPhaseFourTerminalDeath(long rentalVersion)
        {
            if (IsDeathPresentation || (activeRentalVersion > 0 && rentalVersion != activeRentalVersion))
            {
                return;
            }
            if (hasMutatedInRental && parasiteRevealed && TryStartNormalDeath(activeHandle))
            {
                return;
            }
            attackHitWindowActive = false;
            currentStage = PlagaMutationStage.Dormant;
            stageSlaveClip = null;
            activeHandle = default;
            DestroySlaveGraph();
            if (animationChannel != null)
            {
                animationChannel.ReleaseDedicatedLayer(DedicatedLayerName, interruptBlendSeconds);
            }
            lastBusinessCommitResult = "TerminalDeath";
        }

        public void OnPhaseFourResetForPool(long nextRentalVersion)
        {
            hasMovingSample = false;
            nextMovingWhip = 0f;
            movingWhipContacts = 0;
            nextSpit = 0f;
            if (acid != null)
            {
                acid.DeactivateAndReturnToPool();
            }
            currentStage = PlagaMutationStage.Dormant;
            hasMutatedInRental = false;
            hostHeadHidden = false;
            neckWoundVisible = false;
            parasiteRevealed = false;
            revealCompleted = false;
            weakPointHitboxActive = false;
            attackHitWindowActive = false;
            activeHandle = default;
            jawPairSession = 0;
            jawPairClip = null;
            activeRentalVersion = nextRentalVersion;
            nearSequence = 0;
            reverseNext = false;
            nextBodyB = false;
            stageSlaveClip = null;
            activeLayerName = string.Empty;
            activeStateFullPath = string.Empty;
            activeStateHash = 0;
            activeClipDurationSeconds = 0f;
            previousSampleTimeSeconds = 0f;
            currentSampleTimeSeconds = 0f;
            slaveClipTimeSeconds = 0f;
            slaveClipOffsetSeconds = 0f;
            nextMarkerIndex = 0;
            lastAttachmentPoseDeltaMeters = 0f;
            lastConsumedMarkerName = string.Empty;
            lastConsumedMarkerTime = -1f;
            lastBusinessCommitResult = "PoolReset";
            lastValidationFailure = string.Empty;
            lastAudioEventId = string.Empty;
            consumedMarkers.Clear();

            if (parasiteVisualRoot != null)
            {
                parasiteVisualRoot.SetActive(false);
            }

            DestroySlaveGraph();
            if (animationChannel != null)
            {
                animationChannel.ReleaseDedicatedLayer(DedicatedLayerName, 0.05f);
            }
        }

        public int ConsumeMarkersBetween(PlagaMutationStage stageKind, float previousTime, float currentTime, long rentalVersion)
        {
            PlagaMarkerDefinition[] source = ResolveMarkersForStage(stageKind);
            return ConsumeMarkersArray(source, previousTime, currentTime, rentalVersion);
        }

        public bool TryProcessExternalAnimationMarker(
            string markerName,
            float sourceTimeSeconds,
            int stateHash,
            long actionId,
            long rentalVersion)
        {
            if (string.IsNullOrWhiteSpace(markerName) || currentStage == PlagaMutationStage.Dormant)
            {
                lastBusinessCommitResult = "RejectedInactive";
                return false;
            }

            if (rentalVersion <= 0 || rentalVersion != activeRentalVersion)
            {
                lastBusinessCommitResult = "RejectedStaleRental";
                return false;
            }

            long expectedActionId = 0;
            if (activeHandle.Valid)
            {
                expectedActionId = activeHandle.Id;
            }

            if (expectedActionId > 0 && actionId != expectedActionId)
            {
                lastBusinessCommitResult = "RejectedStaleActionId";
                return false;
            }

            if (weaponHost != null && activeHandle.Valid && !weaponHost.IsActionHandleValid(activeHandle))
            {
                lastBusinessCommitResult = "RejectedInvalidHandle";
                return false;
            }

            if (stateHash != activeStateHash)
            {
                lastBusinessCommitResult = "RejectedStaleStateHash";
                return false;
            }

            for (int index = 0; index < consumedMarkers.Count; index++)
            {
                EnemyPhaseFourMarkerRecord existing = consumedMarkers[index];
                if (existing.RentalVersion == rentalVersion
                    && existing.ActionId == actionId
                    && existing.StateHash == stateHash
                    && string.Equals(existing.MarkerName, markerName, StringComparison.Ordinal))
                {
                    lastBusinessCommitResult = "RejectedDuplicateMarker";
                    return false;
                }
            }

            EnemyPhaseFourMarkerRecord record = new EnemyPhaseFourMarkerRecord(
                markerName,
                sourceTimeSeconds,
                stateHash,
                actionId,
                rentalVersion);
            consumedMarkers.Add(record);
            lastConsumedMarkerName = markerName;
            lastConsumedMarkerTime = sourceTimeSeconds;
            ApplyMarkerBusinessEffect(markerName, sourceTimeSeconds);
            return true;
        }

        private void OnDisable()
        {
            hasMovingSample = false;
            if (acid != null)
            {
                acid.DeactivateAndReturnToPool();
            }
            jawPairSession = 0;
            jawPairClip = null;
            DestroySlaveGraph();
        }

        private void OnDestroy()
        {
            if (acid != null)
            {
                Destroy(acid.gameObject);
            }
            DestroySlaveGraph();
        }

        private bool TryCrossFadeHost(
            string layerName,
            string fullStatePath,
            string expectedClipName,
            float fixedBlendSeconds,
            ActionHandle handle)
        {
            if (animationChannel == null)
            {
                lastValidationFailure = "缺少 IEnemyDedicatedAnimationChannel 宿主绑定。";
                return false;
            }

            string failure;
            if (!animationChannel.TryCrossFadeDedicatedStateInFixedTime(
                layerName,
                fullStatePath,
                expectedClipName,
                fixedBlendSeconds,
                handle,
                out failure))
            {
                lastValidationFailure = failure;
                return false;
            }

            return true;
        }

        private void EnterPlagaStage(
            PlagaMutationStage stage,
            string layerName,
            string statePath,
            ActionHandle handle,
            float clipDuration,
            string commitLabel,
            AnimationClip slaveClip,
            float blendSeconds,
            bool startSlaveImmediately)
        {
            currentStage = stage;
            stageSlaveClip = slaveClip;
            farWaiting = false;
            jawStriking = false;
            movingSlave = false;
            hasMovingSample = false;
            activeHandle = handle;
            if (handle.Valid)
            {
                activeRentalVersion = handle.Object.LeaseVersion;
            }
            activeLayerName = layerName;
            activeStateFullPath = statePath;
            activeStateHash = Animator.StringToHash(statePath);
            activeClipDurationSeconds = clipDuration;
            previousSampleTimeSeconds = 0f;
            currentSampleTimeSeconds = 0f;
            slaveClipTimeSeconds = 0f;
            slaveClipOffsetSeconds = 0f;
            nextMarkerIndex = 0;
            lastValidationFailure = string.Empty;
            lastBusinessCommitResult = commitLabel;

            if (startSlaveImmediately && slaveClip != null)
            {
                if (parasiteVisualRoot != null && parasiteRevealed)
                {
                    parasiteVisualRoot.SetActive(true);
                }

                SwitchSlaveClipWithCrossfade(slaveClip, blendSeconds);
            }
        }

        private PlagaMarkerDefinition[] ResolveMarkersForStage(PlagaMutationStage stage)
        {
            if (stage == PlagaMutationStage.StaggerWalk)
            {
                return staggerWalkMarkers;
            }

            if (stage == PlagaMutationStage.RevealFaceDown)
            {
                return revealFaceDownMarkers;
            }

            if (stage == PlagaMutationStage.RevealFaceUp)
            {
                return revealFaceUpMarkers;
            }

            if (stage == PlagaMutationStage.AttackNear)
            {
                return attackNearMarkers;
            }

            if (stage == PlagaMutationStage.AttackMediumOrFar)
            {
                return attackMediumOrFarMarkers;
            }

            if (stage == PlagaMutationStage.AttackSpit)
            {
                return attackSpitMarkers;
            }

            if (stage == PlagaMutationStage.DeadFlash)
            {
                return deadFlashMarkers;
            }

            if (stage == PlagaMutationStage.DeadNormal)
            {
                return deadNormalMarkers;
            }

            return Array.Empty<PlagaMarkerDefinition>();
        }

        private int ConsumeMarkersArray(
            PlagaMarkerDefinition[] markers,
            float previousTime,
            float currentTime,
            long rentalVersion)
        {
            if (markers == null || markers.Length == 0 || currentTime < previousTime)
            {
                return 0;
            }

            long usedRental = activeRentalVersion;
            if (rentalVersion > 0)
            {
                usedRental = rentalVersion;
            }

            int consumedCount = 0;
            while (nextMarkerIndex < markers.Length)
            {
                PlagaMarkerDefinition marker = markers[nextMarkerIndex];
                if (marker.sourceTimeSeconds > currentTime)
                {
                    break;
                }

                if (marker.sourceTimeSeconds >= previousTime)
                {
                    long actionId = 0;
                    if (activeHandle.Valid)
                    {
                        actionId = activeHandle.Id;
                    }

                    EnemyPhaseFourMarkerRecord record = new EnemyPhaseFourMarkerRecord(
                        marker.markerName,
                        marker.sourceTimeSeconds,
                        activeStateHash,
                        actionId,
                        usedRental);
                    consumedMarkers.Add(record);
                    lastConsumedMarkerName = marker.markerName;
                    lastConsumedMarkerTime = marker.sourceTimeSeconds;
                    ApplyMarkerBusinessEffect(marker.markerName, marker.sourceTimeSeconds);
                    consumedCount++;
                }

                nextMarkerIndex++;
            }

            return consumedCount;
        }

        public void SyncRevealedHitboxes(ActionHandle current)
        {
            // 显露跨越追击动作，保留原动画编号，只同步已发生的表现事实。
            if (!hasMutatedInRental || !parasiteRevealed || currentStage == PlagaMutationStage.Dormant
                || IsDeathPresentation || (hostHeadHidden && weakPointHitboxActive))
            {
                return;
            }
            if (weaponHost == null || !current.Valid || !activeHandle.Valid
                || !current.Object.Equals(activeHandle.Object) || current.Object.LeaseVersion != activeRentalVersion
                || !weaponHost.IsActionHandleValid(current))
            {
                return;
            }
            if (!hostHeadHidden && weaponHost.TryCommitPlagaHeadState(true, true, current))
            {
                hostHeadHidden = true;
                neckWoundVisible = true;
            }
            if (!weakPointHitboxActive)
            {
                weakPointHitboxActive = weaponHost.TrySetWeakPointHitboxActive(weakPointRootName, true, current);
            }
        }

        private void ApplyMarkerBusinessEffect(string markerName, float markerTime)
        {
            if (string.Equals(markerName, "PlagaWoundExpose", StringComparison.Ordinal))
            {
                bool committed = false;
                if (weaponHost != null)
                {
                    committed = weaponHost.TryCommitPlagaHeadState(true, true, activeHandle);
                }

                if (committed || weaponHost == null)
                {
                    hostHeadHidden = true;
                    neckWoundVisible = true;
                    lastAudioEventId = crackAudioEventId;
                    lastBusinessCommitResult = "WoundExposed_HeadHidden";
                }
            }
            else if (string.Equals(markerName, "PlagaParasiteReveal", StringComparison.Ordinal))
            {
                parasiteRevealed = true;
                if (parasiteVisualRoot != null)
                {
                    parasiteVisualRoot.SetActive(true);
                }

                slaveClipOffsetSeconds = markerTime;
                SwitchSlaveClipWithCrossfade(stageSlaveClip, naturalBlendSeconds);

                if (weaponHost != null)
                {
                    SyncRevealedHitboxes(activeHandle);
                }
                else
                {
                    weakPointHitboxActive = true;
                }

                lastAudioEventId = revealAudioEventId;
                lastBusinessCommitResult = "ParasiteRevealed_PendingHitboxes";
                if (weakPointHitboxActive)
                {
                    lastBusinessCommitResult = "ParasiteRevealed_WeakPointActive";
                }
            }
            else if (string.Equals(markerName, "PlagaRevealComplete", StringComparison.Ordinal))
            {
                revealCompleted = true;
                lastAudioEventId = hissAudioEventId;
                lastBusinessCommitResult = "RevealCompleted_AttacksOpen";
            }
            else if (string.Equals(markerName, "PlagaAttackWindowEnter", StringComparison.Ordinal))
            {
                attackHitWindowActive = true;
                lastBusinessCommitResult = "AttackWindowOpen";
            }
            else if (string.Equals(markerName, "PlagaAttackWindowExit", StringComparison.Ordinal))
            {
                attackHitWindowActive = false;
                lastBusinessCommitResult = "AttackWindowClosed";
            }
            else if (string.Equals(markerName, "PlagaSpitEmit", StringComparison.Ordinal))
            {
                attackHitWindowActive = true;
                lastBusinessCommitResult = "SpitProjectileMarker";
            }
            else if (string.Equals(markerName, "PlagaFlashKillCommit", StringComparison.Ordinal))
            {
                lastAudioEventId = flashDeadAudioEventId;
                lastBusinessCommitResult = "FlashKillCommitted";
            }
            else if (string.Equals(markerName, "PlagaNormalDeathCommit", StringComparison.Ordinal))
            {
                lastBusinessCommitResult = "NormalDeathCommitted";
            }
        }

        private float ReadLayerClipLength(string layerName, float fallbackSeconds)
        {
            if (animationChannel != null)
            {
                EnemyDedicatedLayerTelemetry telemetry;
                if (animationChannel.TryReadDedicatedTelemetry(layerName, out telemetry) && telemetry.ActiveClipLength > 0.05f)
                {
                    return telemetry.ActiveClipLength;
                }
            }

            return fallbackSeconds;
        }

        private float ReadSlaveClipDuration(AnimationClip slaveClip, float fallbackSeconds)
        {
            if (slaveClip != null && slaveClip.length > 0.05f)
            {
                return slaveClip.length;
            }

            return fallbackSeconds;
        }

        private void SwitchSlaveClipWithCrossfade(AnimationClip targetClip, float blendSeconds)
        {
            if (parasiteAnimator == null || targetClip == null)
            {
                return;
            }

            if (!slaveGraph.IsValid())
            {
                slaveGraph = PlayableGraph.Create("P4_PlagaSlave_" + GetInstanceID());
                slaveGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                slaveOutput = AnimationPlayableOutput.Create(slaveGraph, "PlagaRig", parasiteAnimator);
                slaveCrossfadeMixer = AnimationMixerPlayable.Create(slaveGraph, 2);
                slaveOutput.SetSourcePlayable(slaveCrossfadeMixer);
                slaveGraph.Play();
            }

            if (slaveOutgoingPlayable.IsValid())
            {
                slaveGraph.Disconnect(slaveCrossfadeMixer, 0);
                slaveGraph.DestroySubgraph(slaveOutgoingPlayable);
                slaveOutgoingPlayable = default;
            }

            bool hasPrevious = slaveCurrentPlayable.IsValid() && blendSeconds > 0f;
            if (hasPrevious)
            {
                slaveGraph.Disconnect(slaveCrossfadeMixer, 1);
                slaveOutgoingPlayable = slaveCurrentPlayable;
                slaveOutgoingStartSeconds = slaveOutgoingPlayable.GetTime();
                slaveGraph.Connect(slaveOutgoingPlayable, 0, slaveCrossfadeMixer, 0);
                slaveCurrentPlayable = default;
            }
            else if (slaveCurrentPlayable.IsValid())
            {
                slaveGraph.Disconnect(slaveCrossfadeMixer, 1);
                slaveGraph.DestroySubgraph(slaveCurrentPlayable);
                slaveCurrentPlayable = default;
            }

            AnimationClipPlayable clipPlayable = AnimationClipPlayable.Create(slaveGraph, targetClip);
            clipPlayable.SetSpeed(0d);
            clipPlayable.SetTime(0d);
            slaveGraph.Connect(clipPlayable, 0, slaveCrossfadeMixer, 1);
            slaveCurrentPlayable = clipPlayable;

            if (hasPrevious && blendSeconds > 0f)
            {
                slaveInCrossfade = true;
                slaveCrossfadeDurationSeconds = blendSeconds;
                slaveCrossfadeElapsedSeconds = 0f;
                slaveCrossfadeMixer.SetInputWeight(0, 1f);
                slaveCrossfadeMixer.SetInputWeight(1, 0f);
            }
            else
            {
                slaveInCrossfade = false;
                slaveCrossfadeDurationSeconds = 0f;
                slaveCrossfadeElapsedSeconds = 0f;
                slaveCrossfadeMixer.SetInputWeight(0, 0f);
                slaveCrossfadeMixer.SetInputWeight(1, 1f);
            }

            slaveGraph.Evaluate(0f);
        }

        private void EvaluateSlavePlayableGraph(float deltaTime, float targetSlaveTime)
        {
            if (!slaveGraph.IsValid())
            {
                return;
            }

            if (slaveCurrentPlayable.IsValid())
            {
                slaveCurrentPlayable.SetTime(targetSlaveTime);
            }

            if (slaveInCrossfade && slaveOutgoingPlayable.IsValid())
            {
                slaveCrossfadeElapsedSeconds += deltaTime;
                float t = 1f;
                if (slaveCrossfadeDurationSeconds > 0f)
                {
                    t = Mathf.Clamp01(slaveCrossfadeElapsedSeconds / slaveCrossfadeDurationSeconds);
                }

                slaveOutgoingPlayable.SetTime(slaveOutgoingStartSeconds + slaveCrossfadeElapsedSeconds);
                slaveCrossfadeMixer.SetInputWeight(0, 1f - t);
                slaveCrossfadeMixer.SetInputWeight(1, t);
                if (t >= 1f)
                {
                    slaveInCrossfade = false;
                    jawReleasePlayable = default;
                    slaveGraph.Disconnect(slaveCrossfadeMixer, 0);
                    slaveGraph.DestroySubgraph(slaveOutgoingPlayable);
                    slaveOutgoingPlayable = default;
                    slaveCrossfadeMixer.SetInputWeight(0, 0f);
                    slaveCrossfadeMixer.SetInputWeight(1, 1f);
                }
            }

            slaveGraph.Evaluate(0f);
        }

        private void DestroySlaveGraph()
        {
            slaveInCrossfade = false;
            jawReleasePlayable = default;
            slaveOutgoingPlayable = default;
            slaveCurrentPlayable = default;
            if (slaveGraph.IsValid())
            {
                slaveGraph.Destroy();
            }
        }
    }
}
