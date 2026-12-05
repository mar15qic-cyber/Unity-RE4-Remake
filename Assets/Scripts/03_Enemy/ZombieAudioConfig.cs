using UnityEngine;

/// <summary>
/// Zombie 音效配置组件 — 仅保存 Inspector 可拖拽的 AudioClip 引用
/// 不自动播放，不触发 AI/FSM/Damage/Animator
/// 使用 ContextMenu 进行编辑器试听
/// </summary>
public class ZombieAudioConfig : MonoBehaviour
{
    // ═══════════════════════════════════════════════
    //  攻击类
    // ═══════════════════════════════════════════════
    /// <summary>普通攻击音效（挥击/抓）。</summary>
    [Header("Attack — 攻击")]
    [Tooltip("普通攻击音效（挥击/抓）")]
    [SerializeField]
    private AudioClip[] attackSounds;
    [Tooltip("撕咬音效")]
    [SerializeField]
    private AudioClip[] biteSounds;
    [Tooltip("蓄力攻击音效")]
    [SerializeField]
    private AudioClip[] chargedAttackSounds;
    // ═══════════════════════════════════════════════
    //  受击类
    // ═══════════════════════════════════════════════
    [Header("Hit — 受击")]
    [Tooltip("普通受击/伤害音效")]
    [SerializeField]
    private AudioClip[] hurtSounds;
    /// <summary>爆头受击音效（hit_head）。</summary>
    [Tooltip("爆头受击音效（hit_head）")]
    [SerializeField]
    private AudioClip[] headshotSounds;
    /// <summary>肢体命中音效列表。四肢受击音效（hit_leg / hit_shoulder / hit_spine）。</summary>
    [Tooltip("四肢受击音效（hit_leg / hit_shoulder / hit_spine）")]
    [SerializeField]
    private AudioClip[] limbHitSounds;
    [Tooltip("痛苦叫声（pain）")]
    [SerializeField]
    private AudioClip[] painSounds;
    // ═══════════════════════════════════════════════
    //  死亡类
    // ═══════════════════════════════════════════════
    [Header("Death — 死亡")]
    [Tooltip("死亡音效")]
    [SerializeField]
    private AudioClip[] deathSounds;
    [Tooltip("窒息/掐喉音效")]
    [SerializeField]
    private AudioClip[] chokeSounds;
    /// <summary>血腥/残暴音效（gory）。</summary>
    [Tooltip("血腥/残暴音效（gory）")]
    [SerializeField]
    private AudioClip[] gorySounds;
    // ═══════════════════════════════════════════════
    //  声音/待机类
    // ═══════════════════════════════════════════════
    [Header("Vocal — 待机/低吼")]
    [Tooltip("待机呻吟/低吼音效")]
    [SerializeField]
    private AudioClip[] idleSounds;
    /// <summary>短促低吼音效（grunt）。</summary>
    [Tooltip("短促低吼音效（grunt）")]
    [SerializeField]
    private AudioClip[] gruntSounds;
    /// <summary>喉音音效（throat）。</summary>
    [Tooltip("喉音音效（throat）")]
    [SerializeField]
    private AudioClip[] throatSounds;
    /// <summary>呼吸循环音效（loopable）。</summary>
    [Tooltip("呼吸循环音效（loopable）")]
    [SerializeField]
    private AudioClip[] breathingSounds;
    // ═══════════════════════════════════════════════
    //  警觉/发现类
    // ═══════════════════════════════════════════════
    /// <summary>发现玩家音效（detection）。</summary>
    [Header("Alert — 警觉/发现")]
    [Tooltip("发现玩家音效（detection）")]
    [SerializeField]
    private AudioClip[] detectionSounds;
    /// <summary>尖叫音效（scream）。</summary>
    [Tooltip("尖叫音效（scream）")]
    [SerializeField]
    private AudioClip[] screamSounds;
    // ═══════════════════════════════════════════════
    //  移动类
    // ═══════════════════════════════════════════════
    /// <summary>移动/追逐音效（walk/run/sprint）。</summary>
    [Header("Movement — 移动")]
    [Tooltip("移动/追逐音效（walk/run/sprint）")]
    [SerializeField]
    private AudioClip[] locomotionSounds;
    /// <summary>倒地音效（ground）。</summary>
    [Tooltip("倒地音效（ground）")]
    [SerializeField]
    private AudioClip[] groundSounds;
    // ═══════════════════════════════════════════════
    //  特殊/其他
    // ═══════════════════════════════════════════════
    /// <summary>呕吐音效（vomit）。</summary>
    [Header("Special — 特殊")]
    [Tooltip("呕吐音效（vomit）")]
    [SerializeField]
    private AudioClip[] vomitSounds;
    /// <summary>笑声音效（laugh）。</summary>
    [Tooltip("笑声音效（laugh）")]
    [SerializeField]
    private AudioClip[] laughSounds;
    /// <summary>反应音效（reactions）。</summary>
    [Tooltip("反应音效（reactions）")]
    [SerializeField]
    private AudioClip[] reactionSounds;
    /// <summary>进食音效（eat/eating）。</summary>
    [Tooltip("进食音效（eat/eating）")]
    [SerializeField]
    private AudioClip[] eatingSounds;
    /// <summary>说话/语句音效（words_sentences）。</summary>
    [Tooltip("说话/语句音效（words_sentences）")]
    [SerializeField]
    private AudioClip[] wordSounds;
    // ═══════════════════════════════════════════════
    //  公开只读访问（供未来接入使用，本次不自动调用）
    // ═══════════════════════════════════════════════
    public AudioClip[] AttackSounds => attackSounds;
    public AudioClip[] BiteSounds => biteSounds;
    public AudioClip[] ChargedAttackSounds => chargedAttackSounds;
    public AudioClip[] HurtSounds => hurtSounds;
    public AudioClip[] HeadshotSounds => headshotSounds;
    public AudioClip[] LimbHitSounds => limbHitSounds;
    public AudioClip[] PainSounds => painSounds;
    public AudioClip[] DeathSounds => deathSounds;
    public AudioClip[] ChokeSounds => chokeSounds;
    public AudioClip[] GorySounds => gorySounds;
    public AudioClip[] IdleSounds => idleSounds;
    public AudioClip[] GruntSounds => gruntSounds;
    public AudioClip[] ThroatSounds => throatSounds;
    public AudioClip[] BreathingSounds => breathingSounds;
    public AudioClip[] DetectionSounds => detectionSounds;
    public AudioClip[] ScreamSounds => screamSounds;
    public AudioClip[] LocomotionSounds => locomotionSounds;
    public AudioClip[] GroundSounds => groundSounds;
    public AudioClip[] VomitSounds => vomitSounds;
    public AudioClip[] LaughSounds => laughSounds;
    public AudioClip[] ReactionSounds => reactionSounds;
    public AudioClip[] EatingSounds => eatingSounds;
    public AudioClip[] WordSounds => wordSounds;

    // ═══════════════════════════════════════════════
    //  ContextMenu 试听（仅编辑器，不修改任何游戏逻辑）
    // ═══════════════════════════════════════════════
    [ContextMenu("Test Attack Sound")]
    void TestAttack() => TestClip(attackSounds, "Attack");
    [ContextMenu("Test Bite Sound")]
    void TestBite() => TestClip(biteSounds, "Bite");
    [ContextMenu("Test Charged Attack Sound")]
    void TestChargedAttack() => TestClip(chargedAttackSounds, "ChargedAttack");
    [ContextMenu("Test Hurt Sound")]
    void TestHurt() => TestClip(hurtSounds, "Hurt");
    [ContextMenu("Test Headshot Sound")]
    void TestHeadshot() => TestClip(headshotSounds, "Headshot");
    [ContextMenu("Test Limb Hit Sound")]
    void TestLimbHit() => TestClip(limbHitSounds, "LimbHit");
    [ContextMenu("Test Pain Sound")]
    void TestPain() => TestClip(painSounds, "Pain");
    [ContextMenu("Test Death Sound")]
    void TestDeath() => TestClip(deathSounds, "Death");
    [ContextMenu("Test Choke Sound")]
    void TestChoke() => TestClip(chokeSounds, "Choke");
    [ContextMenu("Test Gory Sound")]
    void TestGory() => TestClip(gorySounds, "Gory");
    [ContextMenu("Test Idle Sound")]
    void TestIdle() => TestClip(idleSounds, "Idle");
    [ContextMenu("Test Grunt Sound")]
    void TestGrunt() => TestClip(gruntSounds, "Grunt");
    [ContextMenu("Test Throat Sound")]
    void TestThroat() => TestClip(throatSounds, "Throat");
    [ContextMenu("Test Breathing Sound")]
    void TestBreathing() => TestClip(breathingSounds, "Breathing");
    [ContextMenu("Test Detection Sound")]
    void TestDetection() => TestClip(detectionSounds, "Detection");
    [ContextMenu("Test Scream Sound")]
    void TestScream() => TestClip(screamSounds, "Scream");
    [ContextMenu("Test Locomotion Sound")]
    void TestLocomotion() => TestClip(locomotionSounds, "Locomotion");
    [ContextMenu("Test Ground Sound")]
    void TestGround() => TestClip(groundSounds, "Ground");
    [ContextMenu("Test Vomit Sound")]
    void TestVomit() => TestClip(vomitSounds, "Vomit");
    [ContextMenu("Test Laugh Sound")]
    void TestLaugh() => TestClip(laughSounds, "Laugh");
    [ContextMenu("Test Reaction Sound")]
    void TestReaction() => TestClip(reactionSounds, "Reaction");
    [ContextMenu("Test Eating Sound")]
    void TestEating() => TestClip(eatingSounds, "Eating");
    [ContextMenu("Test Word Sound")]
    void TestWord() => TestClip(wordSounds, "Word");
    /// <summary>随机播放一个 Clip 用于试听（仅编辑器）</summary>
    void TestClip(AudioClip[] clips, string label)
    {
        if (clips == null || clips.Length == 0)
        {
            Debug.LogWarning($"[ZombieAudioConfig] {label} 没有配置 AudioClip");
            return;
        }

        var clip = clips[Random.Range(0, clips.Length)];
        Debug.Log($"[ZombieAudioConfig] 试听 {label}: {clip.name}");
#if UNITY_EDITOR
        // 编辑器直接播放，无需运行游戏
        UnityEditor.EditorUtility.DisplayDialog("试听", $"正在播放: {clip.name}\n时长: {clip.length:F1}s", "确定");
#endif
        // 如果游戏在运行，使用 AudioManager 播放
        if (Application.isPlaying)
        {
            global::AudioManager receiverValue1 = AudioManager.Instance;
            if (!global::System.Object.ReferenceEquals(receiverValue1, null))
            {
                receiverValue1.PlaySFX(clip);
            }
        }
    }
}
