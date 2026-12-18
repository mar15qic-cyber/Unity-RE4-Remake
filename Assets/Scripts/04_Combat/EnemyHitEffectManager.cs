using UnityEngine;

/// <summary>
/// 敌人受击视觉反馈管理器 — 只负责生成血液特效和发布受击音效事件
/// 不再直接保存 AudioClip，改为引用 AudioEventData 配置资产
/// 音效通过 AudioManager 对象池播放
/// </summary>
public class EnemyHitEffectManager : Singleton<EnemyHitEffectManager>
{
    protected override bool Persistent => false;

    /// <summary>身体/胸部受击音效事件。</summary>
    [Header("受击音效事件")]
    [Tooltip("身体/胸部受击音效事件")]
    [SerializeField]
    private AudioEventData bodyHitEvent;
    [Tooltip("爆头受击音效事件")]
    [SerializeField]
    private AudioEventData headHitEvent;
    [Tooltip("四肢受击音效事件")]
    [SerializeField]
    private AudioEventData limbHitEvent;
    // 缺失警告去重
    private bool bodyHitWarned;
    private bool headHitWarned;
    private bool limbHitWarned;
    private readonly System.Collections.Generic.HashSet<GameObject> presentedTargets = new System.Collections.Generic.HashSet<GameObject>();
    private int lastPresentationFrame = -1;
    private void OnEnable()
    {
        CombatEventDispatcher.OnHitConfirmed += PresentHasResolveHit;
    }

    private void OnDisable()
    {
        CombatEventDispatcher.OnHitConfirmed -= PresentHasResolveHit;
    }

    private void PresentHasResolveHit(HitResult result)
    {
        if (result.deferBloodPresentation)
        {
            return;
        }
        if (lastPresentationFrame != Time.frameCount)
        {
            lastPresentationFrame = Time.frameCount;
            presentedTargets.Clear();
        }

        // 同一枪的多颗弹丸仍独立结算伤害，表现按目标合并。
        if (presentedTargets.Add(result.target))
        {
            bool playFallback = !result.impactSoundHandled;
            if (playFallback && result.bloodEffect == ChapterOneEffect.None && AudioManager.HasInstance &&
                result.target != null && result.target.TryGetComponent<VillagerController>(out var actor) &&
                actor.combatModule != null && !actor.IsPhaseFourPlagaActive)
            {
                bool head = result.hitboxType == HitboxType.Head;
                playFallback = !AudioManager.Instance.PlayMeleeContact("blow", head, actor.combatModule.CurrentImpactGrade(), result.hitPoint);
            }
            PlayBloodEffect(result.hitPoint, result.bloodDirection, result.hitboxType, playFallback, result.bloodEffect);
        }
    }

    void Start()
    {
        ChapterOneEffects.Prewarm();
        ExecutionGeometry.Preload();
    }

    /// <summary>
    /// 在命中位置生成血液特效 + 播放受击音效
    /// </summary>
    public void PlayBloodEffect(Vector3 position, Vector3 normal, HitboxType hitPart = HitboxType.Chest, bool playImpactSound = true,
        ChapterOneEffect bloodEffect = ChapterOneEffect.None)
    {
        if (bloodEffect == ChapterOneEffect.None)
        {
            bloodEffect = ChapterOneEffect.SlashBlood;
        }
        bool played = ChapterOneEffects.TryPlay(bloodEffect, position, normal);
        if (played && normal.sqrMagnitude > .001f)
        {
            ExecutionBlood.MarkImpact(position, normal.normalized);
        }

        if (!playImpactSound)
        {
            return;
        }

        // 受击音效（根据命中部位选择事件）
        AudioEventData eventData = hitPart switch
        {
            HitboxType.Head => headHitEvent,
            HitboxType.LeftArm or HitboxType.RightArm or HitboxType.LeftLeg or HitboxType.RightLeg => limbHitEvent,
            _ => bodyHitEvent
        };
        if (eventData != null)
        {
            global::AudioManager receiverValue7 = AudioManager.Instance;
            global::AudioPlayHandle? optionalValue8;
            if (!global::System.Object.ReferenceEquals(receiverValue7, null))
            {
                optionalValue8 = receiverValue7.Play3D(eventData, position);
            }
            else
            {
                optionalValue8 = default;
            }
        }
        else
        {
            // 空配置时输出一次警告
            switch (hitPart)
            {
                case HitboxType.Head:
                    if (!headHitWarned)
                    {
                        headHitWarned = true;
                        Debug.LogWarning("[受击音效] 爆头受击音效未配置，请在检视面板中绑定 AudioEventData。");
                    }

                    break;
                case HitboxType.LeftArm:
                case HitboxType.RightArm:
                case HitboxType.LeftLeg:
                case HitboxType.RightLeg:
                    if (!limbHitWarned)
                    {
                        limbHitWarned = true;
                        Debug.LogWarning("[受击音效] 四肢受击音效未配置，请在检视面板中绑定 AudioEventData。");
                    }

                    break;
                default:
                    if (!bodyHitWarned)
                    {
                        bodyHitWarned = true;
                        Debug.LogWarning("[受击音效] 身体受击音效未配置，请在检视面板中绑定 AudioEventData。");
                    }

                    break;
            }
        }
    }

    /// <summary>
    /// 只生成血液视觉特效，不播放敌人受击音效。
    /// 用于里昂快速反应事件失败等玩家侧受伤场景。
    /// </summary>
    public void PlayBloodVisualOnly(Vector3 position, Vector3 normal)
    {
        ChapterOneEffects.TryPlay(ChapterOneEffect.StabBlood, position, normal);
    }
}
