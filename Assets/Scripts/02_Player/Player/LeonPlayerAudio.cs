using UnityEngine;

/// <summary>
/// 里昂角色音效：负责持续呼吸、跑步呼吸、死亡和切枪等玩家专属声音。
/// </summary>
[DisallowMultipleComponent]
public class LeonPlayerAudio : MonoBehaviour
{
    [Header("事件名")]
    public string breathingEventName = AudioEventNames.PlayerBreathing;
    public string runBreathingEventName = AudioEventNames.PlayerRunBreathing;
    [Tooltip("原地、战斗与受伤时使用的独立喘息事件")]
    public string idleBreathingEventName = "player_breathing_idle";
    public string combatBreathingEventName = "player_breathing_combat";
    public string injuredBreathingEventName = "player_breathing_injured";
    public string deathEventName = AudioEventNames.PlayerDeath;
    public string weaponSwitchEventName = AudioEventNames.PlayerWeaponSwitch;
    [Header("呼吸切换")]
    [Min(0f)]
    public float movingThreshold = 0.1f;
    private LeonController controller;
    /// <summary>管理当前装备与武器切换的组件。</summary>
    private LeonWeaponHandler weaponHandler;
    private AudioPlayHandle breathingHandle;
    private AudioPlayHandle hurtHandle;
    private string currentLoopEventName;
    private float nextBreathTime;
    private bool eventsBound;
    void Start()
    {
        controller = GetComponent<LeonController>();
        weaponHandler = GetComponent<LeonWeaponHandler>();
        BindEvents();
    }

    void OnEnable()
    {
        BindEvents();
    }

    void OnDisable()
    {
        StopBreathingLoop();
        StopHurt();
        UnbindEvents();
    }

    void Update()
    {
        UpdateBreathingLoop();
        UpdateLoopPosition();
    }

    public void PlayHurt(float healthFractionLost)
    {
        AudioManager audio = AudioManager.Instance;
        if (audio == null)
        {
            return;
        }

        string key = AudioEventNames.PlayerHit;
        if (audio.library != null)
        {
            if (healthFractionLost < 0.10f && audio.library.HasEvent(AudioEventNames.PlayerHitLight))
            {
                key = AudioEventNames.PlayerHitLight;
            }
            else if (healthFractionLost >= 0.25f && audio.library.HasEvent(AudioEventNames.PlayerHitHeavy))
            {
                key = AudioEventNames.PlayerHitHeavy;
            }
        }

        StopHurt();
        hurtHandle = audio.Play3D(key, transform.position);
    }

    private void StopHurt()
    {
        if (hurtHandle.IsValid && AudioManager.Instance != null)
        {
            AudioManager.Instance.Stop(hurtHandle);
        }

        hurtHandle = default;
    }

    public void PlayDeath()
    {
        StopBreathingLoop();
        StopHurt();
        global::AudioManager receiverValue1 = AudioManager.Instance;
        global::AudioPlayHandle? optionalValue2;
        if (!global::System.Object.ReferenceEquals(receiverValue1, null))
        {
            optionalValue2 = receiverValue1.Play3D(deathEventName, transform.position);
        }
        else
        {
            optionalValue2 = default;
        }
    }

    private void BindEvents()
    {
        if (eventsBound)
        {
            return;
        }

        if (weaponHandler == null)
        {
            weaponHandler = GetComponent<LeonWeaponHandler>();
        }

        if (weaponHandler == null)
        {
            return;
        }

        weaponHandler.OnWeaponSwitched += HandleWeaponSwitched;
        eventsBound = true;
    }

    private void UnbindEvents()
    {
        if (!eventsBound)
        {
            return;
        }

        if (weaponHandler != null)
        {
            weaponHandler.OnWeaponSwitched -= HandleWeaponSwitched;
        }

        eventsBound = false;
    }

    private void HandleWeaponSwitched(WeaponType weaponType)
    {
        // 正式角色由原版动作音轨播放拔刀、收刀和换枪，装备事实不再叠加旧切换声。
        if (TryGetComponent<NativeActionAudio>(out var nativeAudio)
            && nativeAudio.isActiveAndEnabled && nativeAudio.nativeWeaponMarkers)
        {
            return;
        }
        WeaponBase weapon = weaponHandler.GetWeapon(weaponType);
        if (weapon != null && weapon.WeaponAudioRef != null && weapon.WeaponAudioRef.UsesStagedReload)
        {
            return;
        }

        global::AudioManager receiverValue3 = AudioManager.Instance;
        global::AudioPlayHandle? optionalValue4;
        if (!global::System.Object.ReferenceEquals(receiverValue3, null))
        {
            optionalValue4 = receiverValue3.Play3D(weaponSwitchEventName, transform.position);
        }
        else
        {
            optionalValue4 = default;
        }
    }

    private void UpdateBreathingLoop()
    {
        if (controller == null)
        {
            controller = GetComponent<LeonController>();
        }

        if (controller == null || controller.currentState == LeonState.Dead)
        {
            StopBreathingLoop();
            return;
        }

        bool isRunning = controller.IsEffectiveSprinting;
        bool isMoving = controller.MoveInput.magnitude > movingThreshold;
        var audio = AudioManager.Instance;
        if (audio == null || audio.IsAudioPaused || hurtHandle.IsValid)
        {
            StopBreathingLoop();
            return;
        }

        string targetEventName;
        if (controller.IsInjured)
        {
            targetEventName = injuredBreathingEventName;
        }
        else if (controller.IsAiming || controller.currentState is LeonState.Shooting or LeonState.MeleeAttacking)
        {
            targetEventName = combatBreathingEventName;
        }
        else if (isRunning && isMoving)
        {
            targetEventName = runBreathingEventName;
        }
        else if (isMoving)
        {
            targetEventName = breathingEventName;
        }
        else
        {
            targetEventName = idleBreathingEventName;
        }

        if (audio.library == null || !audio.library.HasEvent(targetEventName))
        {
            if (!isMoving)
            {
                StopBreathingLoop();
                return;
            }
            targetEventName = breathingEventName;
        }

        if (currentLoopEventName == targetEventName && (breathingHandle.IsValid || Time.time < nextBreathTime))
        {
            return;
        }

        StopBreathingLoop();
        currentLoopEventName = targetEventName;
        breathingHandle = audio.Play3D(targetEventName, transform.position);
        nextBreathTime = Time.time + 0.75f;
        if (breathingHandle.IsValid && breathingHandle.source.clip != null)
        {
            nextBreathTime += breathingHandle.source.clip.length / Mathf.Max(0.01f, Mathf.Abs(breathingHandle.source.pitch));
        }
    }

    private void UpdateLoopPosition()
    {
        if (breathingHandle.IsValid && breathingHandle.source != null)
        {
            breathingHandle.source.transform.position = transform.position;
        }
    }

    private void StopBreathingLoop()
    {
        if (breathingHandle.IsValid && AudioManager.Instance != null)
        {
            AudioManager.Instance.Stop(breathingHandle);
        }

        breathingHandle = default;
        currentLoopEventName = null;
    }
}
