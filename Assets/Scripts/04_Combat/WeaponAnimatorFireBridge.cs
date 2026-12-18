using UnityEngine;

/// <summary>
/// 将武器业务开火事件转发给枪模自身 Animator，并把枪模动画总时长提供给射击锁。
/// </summary>
[DisallowMultipleComponent]
public class WeaponAnimatorFireBridge : MonoBehaviour, IWeaponFireAnimation, IWeaponFireCadenceProvider
{
    [Header("枪模动画器")]
    public Animator gunAnimator;
    [Header("开火触发")]
    public string fireTriggerName = "Fire";
    /// <summary>是否重置触发器之前集合。</summary>
    public bool resetTriggerBeforeSet = true;
    /// <summary>是否自动解算动画片段集合。</summary>
    [Header("动画片段")]
    public bool autoResolveClips = true;
    public string fireClipName = "Mossberg@Fire";
    public string pumpClipName = "Mossberg@LoadNext";
    public AnimationClip fireClip;
    public AnimationClip pumpClip;
    [Header("射击节奏")]
    [Min(0f)]
    public float manualFireInterval = 0f;
    [Min(0f)]
    public float extraLockTime = 0.05f;
    [Min(0.01f)]
    public float fallbackFireInterval = 0.8f;
    private int fireTriggerHash;
    private float cachedFireInterval;
    public float FireInterval
    {
        get
        {
            if (cachedFireInterval <= 0f)
            {
                cachedFireInterval = ResolveFireInterval();
            }

            return cachedFireInterval;
        }
    }

    void Start()
    {
        if (gunAnimator == null)
        {
            gunAnimator = GetComponent<Animator>();
        }

        if (gunAnimator == null)
        {
            gunAnimator = GetComponentInChildren<Animator>();
        }

        fireTriggerHash = Animator.StringToHash(fireTriggerName);
        if (autoResolveClips)
        {
            ResolveClipsFromAnimator();
        }

        cachedFireInterval = ResolveFireInterval();
    }

    public void TriggerFireAnimation()
    {
        if (gunAnimator == null || !gunAnimator.isActiveAndEnabled)
        {
            return;
        }

        if (string.IsNullOrEmpty(fireTriggerName))
        {
            return;
        }

        if (fireTriggerHash == 0)
        {
            fireTriggerHash = Animator.StringToHash(fireTriggerName);
        }

        if (resetTriggerBeforeSet)
        {
            gunAnimator.ResetTrigger(fireTriggerHash);
        }

        gunAnimator.SetTrigger(fireTriggerHash);
    }

    internal void SetFireAnimationSpeed(float speedMultiplier)
    {
        if (gunAnimator == null)
        {
            return;
        }

        float clamped = Mathf.Max(0.1f, speedMultiplier);
        if (!Mathf.Approximately(gunAnimator.speed, clamped))
        {
            gunAnimator.speed = clamped;
        }
    }

    private void OnDisable()
    {
        if (gunAnimator != null)
        {
            gunAnimator.speed = 1f;
        }
    }

    private void ResolveClipsFromAnimator()
    {
        if (gunAnimator == null || gunAnimator.runtimeAnimatorController == null)
        {
            return;
        }

        AnimationClip[] clips = gunAnimator.runtimeAnimatorController.animationClips;
        for (int i = 0; i < clips.Length; i++)
        {
            AnimationClip clip = clips[i];
            if (clip == null)
            {
                continue;
            }

            if (fireClip == null && clip.name == fireClipName)
            {
                fireClip = clip;
            }

            if (pumpClip == null && clip.name == pumpClipName)
            {
                pumpClip = clip;
            }
        }
    }

    private float ResolveFireInterval()
    {
        if (manualFireInterval > 0f)
        {
            return manualFireInterval;
        }

        float interval = 0f;
        if (fireClip != null)
        {
            interval += fireClip.length;
        }

        if (pumpClip != null && pumpClip != fireClip)
        {
            interval += pumpClip.length;
        }

        if (interval > 0f)
        {
            return interval + extraLockTime;
        }

        return fallbackFireInterval;
    }
}
