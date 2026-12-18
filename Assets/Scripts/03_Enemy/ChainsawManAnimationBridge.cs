using UnityEngine;

/// <summary>
/// ChainsawMan 专属动画桥接组件。
/// 只管理 ChainsawStart 和 TauntTrigger 专属参数。
/// 不写 VillagerController 管理的通用参数（ATK/HIT/DIE/MoveSpeed 等）。
/// 电锯音效以“启动后持续运转”为核心，攻击、受击等状态只临时切走，状态结束后回到待机循环。
/// </summary>
[DisallowMultipleComponent]
public class ChainsawManAnimationBridge : MonoBehaviour
{
    private static readonly int HashChainsawStart = Animator.StringToHash("ChainsawStart");
    private static readonly int HashTauntTrigger = Animator.StringToHash("TauntTrigger");
    private static readonly int HashTauntState = Animator.StringToHash("Base Layer.Taunt_Stomp");
    private static readonly int struggleState = Animator.StringToHash("Base Layer.PullStart");
    private float chainsawStartedTime;
    internal bool InPlaceIntimidationMiddle
    {
        get
        {
            if (!anim)
            {
                return false;
            }

            // 正式原版步态在启动与入战威慑之间保持待机，等行为树交还追击；超过安全时间窗则自动解除避免永久停步。
            if (!anim.isHuman && HasStartedChainsaw && !HasResolvedIntroTaunt && Time.time - chainsawStartedTime <= 3.0f)
            {
                return true;
            }

            var current = anim.GetCurrentAnimatorStateInfo(0).fullPathHash;
            int successor;
            if (anim.IsInTransition(0))
            {
                successor = anim.GetNextAnimatorStateInfo(0).fullPathHash;
            }
            else
            {
                successor = 0;
            }

            return current == struggleState || current == HashTauntState || successor == struggleState || successor == HashTauntState;
        }
    }

    private static readonly int HashAttackIndex = Animator.StringToHash("AttackIndex");
    [Header("入战威慑")]
    [Min(0f)]
    public float minimumIntroTauntDistance = 3.5f;
    [Range(0.5f, 0.99f)]
    public float tauntCompleteNormalizedTime = 0.9f;
    [Header("追猎节奏")]
    [Range(0.5f, 1.5f)]
    public float farChaseMoveSpeed = 1.25f;
    [Min(0f)]
    public float farChaseDistance = 7f;
    [Range(0f, 1f)]
    public float enragedHealthRatio = 0.45f;
    [Range(0f, 0.5f)]
    public float enragedMoveSpeedBonus = 0.1f;
    [Header("攻击选择")]
    [Min(0f)]
    public float closeAttackDistance = 1f;
    [Range(0f, 1f)]
    public float closeFullSpinChance = 0.45f;
    [Range(0f, 1f)]
    public float doubleSwingChance = 0.35f;
    [Header("攻击伤害")]
    [Min(0f)]
    public float doubleSwingDamageMultiplier = 0.55f;
    [Min(0f)]
    public float fullSpinDamageMultiplier = 1.15f;
    [Header("电锯音效")]
    public AudioEventData chainsawStartEvent;
    public AudioEventData chainsawIdleLoopEvent;
    public AudioEventData chainsawRevEvent;
    public AudioEventData chainsawAttackEvent;
    public AudioEventData chainsawHitEvent;
    [Tooltip("锯齿接触的原版音效，与武器受击分开")]
    public AudioEventData chainsawContactEvent;
    public AudioEventData chainsawStopEvent;
    [Header("电锯伤害原点")]
    public Transform chainsawDamageOrigin;
    public Vector3 fallbackDamageOriginOffset = new Vector3(0f, 1f, 0f);
    [Header("动画表现引用")]
    [UnityEngine.Serialization.FormerlySerializedAs("动画表现")]
    [UnityEngine.InspectorName("动画表现")]
    public EnemyAnimationAdapter animationPresenter;
    private Animator anim;
    private bool tauntStateEntered;
    private int lastAttackIndex = -1;
    private AudioSource chainsawLoopSource;
    private AudioSource chainsawStateSource;
    private AudioPlayHandle chainsawLoopHandle;
    private AudioPlayHandle chainsawStateHandle;
    private Coroutine deathShutdownRoutine;
    private bool chainsawStopped = true;
    private bool temporaryChainsawAudioActive;
    public bool HasStartedChainsaw { get; private set; }
    /// <summary>本次启动电锯动画是否已经完成。</summary>
    public bool StartActionFinished { get; private set; }
    /// <summary>入战威慑是否已经播放或因距离过近而跳过。</summary>
    public bool HasResolvedIntroTaunt { get; private set; }
    /// <summary>本次威慑动作是否已经完成。</summary>
    public bool TauntActionFinished { get; private set; }

    private bool prepareWhiteboxAssist;

    internal void PrepareWhiteboxAssist()
    {
        if (gameObject.scene.path == "Assets/Scenes/EnemyCombatWhitebox.unity")
        {
            prepareWhiteboxAssist = true;
        }
    }

    void Start()
    {
        anim = GetComponent<Animator>();
        ResolveChainsawDamageOrigin();
        EnsureChainsawLoopSource();
        ResetRuntimeState();
        // 专项预览在第一次行为树决策前就进入已完成入场的状态。
        if (prepareWhiteboxAssist)
        {
            prepareWhiteboxAssist = false;
            OnChainsawStartComplete();
            CompleteIntroTaunt();
        }
    }

    void OnEnable()
    {
        // 如果是池化复用场景，重置状态
        ResetRuntimeState();
        AudioManager audioManager = AudioManager.Instance;
        if (audioManager != null)
        {
            audioManager.RegisterExternalSource(chainsawLoopSource);
            audioManager.RegisterExternalSource(chainsawStateSource);
        }
    }

    void OnDisable()
    {
        prepareWhiteboxAssist = false;
        if (deathShutdownRoutine != null)
        {
            StopCoroutine(deathShutdownRoutine);
            deathShutdownRoutine = null;
        }

        StopTemporaryChainsawAudio(false);
        StopIdleLoop(false, true);
        if (chainsawLoopSource != null)
        {
            global::AudioManager receiverValue2 = AudioManager.Instance;
            if (!global::System.Object.ReferenceEquals(receiverValue2, null))
            {
                receiverValue2.UnregisterExternalSource(chainsawLoopSource);
            }
        }

        if (chainsawStateSource != null)
        {
            global::AudioManager receiverValue3 = AudioManager.Instance;
            if (!global::System.Object.ReferenceEquals(receiverValue3, null))
            {
                receiverValue3.UnregisterExternalSource(chainsawStateSource);
            }
        }
    }

    void LateUpdate()
    {
        if (AudioManager.Instance != null && AudioManager.Instance.IsAudioPaused)
        {
            return;
        }

        UpdateChainsawAudioPosition();
        UpdateTemporaryChainsawAudio();
    }

    /// <summary>
    /// 由 ExecuteChainsawStart BT Task 调用。
    /// 停止移动并设置 Trigger 播放 PullStart 动画。
    /// </summary>
    public void BeginChainsawStart()
    {
        if (anim == null)
        {
            return;
        }

        if (HasStartedChainsaw && !chainsawStopped)
        {
            StartActionFinished = true;
            StartIdleLoop();
            return;
        }

        chainsawStopped = false;
        StopTemporaryChainsawAudio(false);
        StartActionFinished = false;
        var nativeAudio = GetComponentInParent<NativeActionAudio>();
        if (nativeAudio == null || !nativeAudio.isActiveAndEnabled || !nativeAudio.nativeChainsawIgnition)
        {
            PlayOneShot(chainsawStartEvent, AudioEventNames.ChainsawStart);
        }
        animationPresenter.TriggerPresentation(HashChainsawStart);
    }

    /// <summary>
    /// 由 BT Task 在被中断时调用。
    /// 清除 Trigger，不标记为已完成。
    /// </summary>
    public void CancelChainsawStart()
    {
        if (anim == null)
        {
            return;
        }

        animationPresenter.ClearTrigger(HashChainsawStart);
        StartActionFinished = false;
    }

    /// <summary>
    /// 由 ChainsawStartSMB 在动画接近完成时通过 SendMessage 调用。
    /// </summary>
    public void OnChainsawStartComplete()
    {
        if (StartActionFinished)
        {
            return;
        }

        StartActionFinished = true;
        HasStartedChainsaw = true;
        chainsawStartedTime = Time.time;
        chainsawStopped = false;
        StartIdleLoop();
    }

    /// <summary>
    /// 池化复用时重置全部状态。
    /// </summary>
    public void ResetRuntimeState()
    {
        StopTemporaryChainsawAudio(false);
        StopIdleLoop(false, true);
        HasStartedChainsaw = false;
        StartActionFinished = false;
        HasResolvedIntroTaunt = false;
        TauntActionFinished = false;
        tauntStateEntered = false;
        lastAttackIndex = -1;
        if (anim != null)
        {
            animationPresenter.ClearTrigger(HashChainsawStart);
            animationPresenter.ClearTrigger(HashTauntTrigger);
        }
    }

    /// <summary>
    /// 开始一次入战威慑。距离过近时直接标记为已处理，避免敌人在玩家脸前白送输出窗口。
    /// </summary>
    public void BeginIntroTaunt(float playerDistance)
    {
        TauntActionFinished = false;
        tauntStateEntered = false;
        if (anim == null || playerDistance < minimumIntroTauntDistance)
        {
            CompleteIntroTaunt();
            return;
        }

        PlayTemporaryChainsawAudio(chainsawRevEvent, AudioEventNames.ChainsawRev);
        animationPresenter.ClearTrigger(HashTauntTrigger);
        animationPresenter.TriggerPresentation(HashTauntTrigger);
    }

    /// <summary>轮询威慑动画状态，兼容没有动画事件的现有动作资源。</summary>
    public bool UpdateIntroTaunt()
    {
        if (TauntActionFinished || anim == null)
        {
            return true;
        }

        AnimatorStateInfo stateInfo = anim.GetCurrentAnimatorStateInfo(0);
        bool isInTaunt = stateInfo.fullPathHash == HashTauntState;
        if (isInTaunt)
        {
            tauntStateEntered = true;
            if (stateInfo.normalizedTime >= tauntCompleteNormalizedTime)
            {
                CompleteIntroTaunt();
            }
        }
        else if (tauntStateEntered && !anim.IsInTransition(0))
        {
            CompleteIntroTaunt();
        }

        return TauntActionFinished;
    }

    public void CompleteIntroTaunt()
    {
        if (TauntActionFinished)
        {
            return;
        }

        if (anim != null)
        {
            animationPresenter.ClearTrigger(HashTauntTrigger);
        }
        TauntActionFinished = true;
        HasResolvedIntroTaunt = true;
        ResumeIdleLoop();
    }

    internal void MarkIntroTauntResolvedAfterTraversal()
    {
        if (anim == null || anim.isHuman || !HasStartedChainsaw || HasResolvedIntroTaunt)
        {
            return;
        }

        if (animationPresenter != null)
        {
            animationPresenter.ClearTrigger(HashTauntTrigger);
        }

        TauntActionFinished = true;
        HasResolvedIntroTaunt = true;
        ResumeIdleLoop();
    }

    public void CancelIntroTaunt()
    {
        if (anim != null)
        {
            animationPresenter.ClearTrigger(HashTauntTrigger);
        }

        TauntActionFinished = false;
        tauntStateEntered = false;
        ResumeIdleLoop();
    }

    /// <summary>根据距离挑选四种电锯招式，并尽量避免连续重复。</summary>
    public int SelectAttackIndex(float playerDistance, int attackCount)
    {
        int safeCount = Mathf.Max(1, attackCount);
        if (safeCount == 1)
        {
            return 0;
        }

        int selectedIndex;
        if (safeCount >= 4)
        {
            float randomValue = Random.value;
            if (playerDistance <= closeAttackDistance)
            {
                if (randomValue < closeFullSpinChance)
                {
                    selectedIndex = 3;
                }
                else if (randomValue < closeFullSpinChance + doubleSwingChance)
                {
                    selectedIndex = 2;
                }
                else
                {
                    selectedIndex = Random.Range(0, 2);
                }
            }
            else if (randomValue < doubleSwingChance)
            {
                selectedIndex = 2;
            }
            else
            {
                selectedIndex = Random.Range(0, 2);
            }
        }
        else
        {
            selectedIndex = Random.Range(0, safeCount);
        }

        if (selectedIndex == lastAttackIndex)
        {
            selectedIndex = (selectedIndex + Random.Range(1, safeCount)) % safeCount;
        }

        lastAttackIndex = selectedIndex;
        return selectedIndex;
    }

    /// <summary>双挥采用两次较轻伤害，回旋挥击采用一次重伤害。</summary>
    public float ResolveAttackDamage(float baseDamage)
    {
        if (anim == null)
        {
            return baseDamage;
        }

        int attackIndex = anim.GetInteger(HashAttackIndex);
        if (attackIndex == 2)
        {
            return baseDamage * doubleSwingDamageMultiplier;
        }

        if (attackIndex == 3)
        {
            return baseDamage * fullSpinDamageMultiplier;
        }

        return baseDamage;
    }

    /// <summary>远距离加速追猎，低生命阶段进一步提高压迫速度。</summary>
    public float ResolveChaseMoveSpeed(float baseMoveSpeed, float playerDistance, float healthRatio)
    {
        float resolvedSpeed;
        if (playerDistance >= farChaseDistance)
        {
            resolvedSpeed = Mathf.Max(baseMoveSpeed, farChaseMoveSpeed);
        }
        else
        {
            resolvedSpeed = baseMoveSpeed;
        }

        if (healthRatio <= enragedHealthRatio)
        {
            resolvedSpeed += enragedMoveSpeedBonus;
        }

        return Mathf.Clamp(resolvedSpeed, 0.5f, 1.5f);
    }

    public void PlayChainsawHit()
    {
        var sound = chainsawContactEvent;
        if (sound == null)
        {
            sound = chainsawHitEvent;
        }
        PlayOneShot(sound, AudioEventNames.ChainsawHit);
    }

    public void OnChainsawAttackAudioEnter()
    {
        PlayTemporaryChainsawAudio(chainsawAttackEvent, AudioEventNames.ChainsawAttack);
    }

    public void OnChainsawHitAudioEnter()
    {
        PlayTemporaryChainsawAudio(chainsawHitEvent, AudioEventNames.ChainsawHit);
    }

    public void OnChainsawActionAudioExit()
    {
        ResumeIdleLoop();
    }

    public void StopChainsawLoop(bool playStop)
    {
        StopTemporaryChainsawAudio(false);
        StopIdleLoop(playStop, true);
        HasStartedChainsaw = false;
    }

    public void BeginDeathShutdown(float duration)
    {
        if (deathShutdownRoutine != null)
        {
            StopCoroutine(deathShutdownRoutine);
        }

        StopTemporaryChainsawAudio(false);
        HasStartedChainsaw = true;
        chainsawStopped = false;
        StartIdleLoop(true);
        deathShutdownRoutine = StartCoroutine(DeathShutdownRoutine(duration));
    }

    public Vector3 GetChainsawDamageOrigin()
    {
        if (chainsawDamageOrigin == null)
        {
            ResolveChainsawDamageOrigin();
        }

        if (chainsawDamageOrigin != null)
        {
            return chainsawDamageOrigin.position;
        }
        else
        {
            return transform.position + fallbackDamageOriginOffset;
        }
    }

    public Vector3 GetChainsawDamageForward()
    {
        if (anim != null && !anim.isHuman)
        {
            return transform.forward;
        }
        if (chainsawDamageOrigin == null)
        {
            ResolveChainsawDamageOrigin();
        }

        Vector3 forward;
        if (chainsawDamageOrigin != null)
        {
            forward = chainsawDamageOrigin.forward;
        }
        else
        {
            forward = transform.forward;
        }

        forward.y = 0f;
        if (forward.sqrMagnitude <= 0.0001f)
        {
            forward = transform.forward;
        }

        forward.y = 0f;
        if (forward.sqrMagnitude > 0.0001f)
        {
            return forward.normalized;
        }
        else
        {
            return Vector3.forward;
        }
    }

    private void PlayOneShot(AudioEventData eventData, string eventName)
    {
        eventData = ResolveAudioEvent(eventData, eventName);
        if (eventData == null || AudioManager.Instance == null)
        {
            return;
        }

        AudioManager.Instance.Play3D(eventData, GetChainsawDamageOrigin());
    }

    private void StartIdleLoop(bool force = false)
    {
        if (!force && (!HasStartedChainsaw || chainsawStopped || temporaryChainsawAudioActive))
        {
            return;
        }

        EnsureChainsawLoopSource();
        AudioEventData eventData = ResolveAudioEvent(chainsawIdleLoopEvent, AudioEventNames.ChainsawIdleLoop);
        if (eventData == null || chainsawLoopHandle.IsValid || (chainsawLoopSource != null && chainsawLoopSource.isPlaying))
        {
            return;
        }

        if (AudioManager.Instance != null)
        {
            chainsawLoopHandle = AudioManager.Instance.Play3D(eventData, GetChainsawDamageOrigin());
            if (chainsawLoopHandle.IsValid)
            {
                return;
            }
        }

        if (AudioManager.Instance != null && AudioManager.Instance.IsAudioPaused)
        {
            return;
        }

        if (chainsawLoopSource == null)
        {
            return;
        }

        AudioClip clip = eventData.SelectClip();
        if (clip == null)
        {
            return;
        }

        chainsawLoopSource.clip = clip;
        chainsawLoopSource.volume = eventData.GetVolume();
        chainsawLoopSource.pitch = eventData.GetPitch();
        chainsawLoopSource.priority = eventData.priority;
        chainsawLoopSource.minDistance = eventData.minDistance;
        chainsawLoopSource.maxDistance = eventData.maxDistance;
        chainsawLoopSource.rolloffMode = eventData.rolloffMode;
        chainsawLoopSource.loop = true;
        chainsawLoopSource.spatialBlend = 1f;
        chainsawLoopSource.dopplerLevel = 0f;
        chainsawLoopSource.Play();
    }

    private void StopIdleLoop(bool playStop, bool markStopped = false)
    {
        if (chainsawLoopHandle.IsValid && AudioManager.Instance != null)
        {
            AudioManager.Instance.Stop(chainsawLoopHandle);
        }

        chainsawLoopHandle = default;
        if (chainsawLoopSource != null)
        {
            chainsawLoopSource.Stop();
        }

        if (playStop)
        {
            PlayOneShot(chainsawStopEvent, AudioEventNames.ChainsawStop);
        }

        if (markStopped)
        {
            chainsawStopped = true;
        }
    }

    private void PlayTemporaryChainsawAudio(AudioEventData eventData, string eventName)
    {
        if (!HasStartedChainsaw || chainsawStopped)
        {
            return;
        }

        eventData = ResolveAudioEvent(eventData, eventName);
        if (eventData == null)
        {
            return;
        }

        StopTemporaryChainsawAudio(false);
        if (chainsawContactEvent == null)
        {
            StopIdleLoop(false);
        }
        temporaryChainsawAudioActive = true;
        if (AudioManager.Instance != null)
        {
            chainsawStateHandle = AudioManager.Instance.Play3D(eventData, GetChainsawDamageOrigin());
            if (chainsawStateHandle.IsValid)
            {
                return;
            }
        }

        if (AudioManager.Instance != null && AudioManager.Instance.IsAudioPaused)
        {
            temporaryChainsawAudioActive = false;
            ResumeIdleLoop();
            return;
        }

        EnsureChainsawStateSource();
        AudioClip clip = eventData.SelectClip();
        if (clip == null)
        {
            temporaryChainsawAudioActive = false;
            ResumeIdleLoop();
            return;
        }

        chainsawStateSource.clip = clip;
        chainsawStateSource.volume = eventData.GetVolume();
        chainsawStateSource.pitch = eventData.GetPitch();
        chainsawStateSource.priority = eventData.priority;
        chainsawStateSource.minDistance = eventData.minDistance;
        chainsawStateSource.maxDistance = eventData.maxDistance;
        chainsawStateSource.rolloffMode = eventData.rolloffMode;
        chainsawStateSource.loop = eventData.loop;
        chainsawStateSource.spatialBlend = 1f;
        chainsawStateSource.dopplerLevel = 0f;
        chainsawStateSource.Play();
    }

    private void StopTemporaryChainsawAudio(bool resumeIdle)
    {
        if (chainsawStateHandle.IsValid && AudioManager.Instance != null)
        {
            AudioManager.Instance.Stop(chainsawStateHandle);
        }

        chainsawStateHandle = default;
        if (chainsawStateSource != null)
        {
            chainsawStateSource.Stop();
        }

        temporaryChainsawAudioActive = false;
        if (resumeIdle)
        {
            ResumeIdleLoop();
        }
    }

    private void ResumeIdleLoop()
    {
        if (!HasStartedChainsaw || chainsawStopped)
        {
            return;
        }

        StopTemporaryChainsawAudio(false);
        StartIdleLoop();
    }

    private void EnsureChainsawStateSource()
    {
        if (chainsawStateSource != null)
        {
            return;
        }

        EnsureChainsawLoopSource();
        chainsawStateSource = chainsawLoopSource.gameObject.AddComponent<AudioSource>();
        chainsawStateSource.playOnAwake = false;
        chainsawStateSource.loop = false;
        chainsawStateSource.spatialBlend = 1f;
        chainsawStateSource.dopplerLevel = 0f;
        global::AudioManager receiverValue8 = AudioManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue8, null))
        {
            receiverValue8.RegisterExternalSource(chainsawStateSource);
        }
    }

    private void EnsureChainsawLoopSource()
    {
        if (chainsawLoopSource != null)
        {
            return;
        }

        // 备用音源跟随刀链。独立的音源节点让角色根位姿继续由运动执行器控制。
        var audioEmitter = new GameObject("ChainsawAudio");
        audioEmitter.transform.SetParent(transform, false);
        audioEmitter.transform.position = GetChainsawDamageOrigin();
        chainsawLoopSource = audioEmitter.AddComponent<AudioSource>();
        chainsawLoopSource.playOnAwake = false;
        chainsawLoopSource.loop = true;
        chainsawLoopSource.spatialBlend = 1f;
        chainsawLoopSource.dopplerLevel = 0f;
        global::AudioManager receiverValue9 = AudioManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue9, null))
        {
            receiverValue9.RegisterExternalSource(chainsawLoopSource);
        }
    }

    private void UpdateChainsawAudioPosition()
    {
        Vector3 origin = GetChainsawDamageOrigin();
        if (chainsawLoopHandle.IsValid && chainsawLoopHandle.source != null)
        {
            chainsawLoopHandle.source.transform.position = origin;
        }

        if (chainsawStateHandle.IsValid && chainsawStateHandle.source != null)
        {
            chainsawStateHandle.source.transform.position = origin;
        }

        if (chainsawLoopSource != null)
        {
            chainsawLoopSource.transform.position = origin;
        }
    }

    private void UpdateTemporaryChainsawAudio()
    {
        if (!temporaryChainsawAudioActive)
        {
            return;
        }

        bool stateHandlePlaying = chainsawStateHandle.IsValid;
        bool stateSourcePlaying = chainsawStateSource != null && chainsawStateSource.isPlaying;
        if (stateHandlePlaying || stateSourcePlaying)
        {
            return;
        }

        temporaryChainsawAudioActive = false;
        ResumeIdleLoop();
    }

    private AudioEventData ResolveAudioEvent(AudioEventData eventData, string eventName)
    {
        if (eventData != null)
        {
            return eventData;
        }

        if (AudioManager.Instance == null || AudioManager.Instance.library == null || string.IsNullOrEmpty(eventName))
        {
            return null;
        }

        return AudioManager.Instance.library.GetEvent(eventName);
    }

    private void ResolveChainsawDamageOrigin()
    {
        if (chainsawDamageOrigin != null)
        {
            return;
        }

        Transform[] children = GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < children.Length; i++)
        {
            Transform child = children[i];
            if (child == null)
            {
                continue;
            }

            string childName = child.name.ToLowerInvariant();
            if (childName.Contains("chainsaw") || childName.Contains("saw") || childName.Contains("电锯"))
            {
                chainsawDamageOrigin = child;
                return;
            }
        }
    }

    private System.Collections.IEnumerator DeathShutdownRoutine(float duration)
    {
        float waitTime = Mathf.Max(0f, duration);
        if (waitTime > 0f)
        {
            yield return new WaitForSeconds(waitTime);
        }

        StopIdleLoop(true, true);
        HasStartedChainsaw = false;
        deathShutdownRoutine = null;
    }
}
