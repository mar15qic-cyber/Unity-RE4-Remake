using UnityEngine;

/// <summary>
/// 武器音效组件：挂载在武器模型上，通过 WeaponAudioProfile 配置播放音效
/// 不再直接保存 AudioClip，改为引用 AudioEventData 配置资产
/// 播放路由到 AudioManager 统一管理混音和对象池
/// </summary>
public class WeaponAudio : MonoBehaviour
{
    /// <summary>武器音效配置资产（包含射击和换弹事件）。</summary>
    [Header("武器音效配置")]
    [Tooltip("武器音效配置资产（包含射击和换弹事件）")]
    public WeaponAudioProfile audioProfile;

    private float previousReloadFrame = -1f;
    private static readonly int[] riotInsertFrames = { 68, 99, 141, 174, 218, 255 };

    internal void ResetReloadCues()
    {
        previousReloadFrame = -1f;
    }

    private void PlayCrossedCue(float frame, int key, AudioEventData sound)
    {
        if (sound != null && previousReloadFrame < key && frame >= key && AudioManager.Instance != null)
        {
            AudioManager.Instance.Play3D(sound, ResolveOrigin(handlingOrigin));
        }
    }

    internal void SampleReloadCues(WeaponType weapon, float progress)
    {
        if (audioProfile == null || !audioProfile.useReloadTimeline)
        {
            return;
        }
        float frame = progress * 230f;
        if (weapon == WeaponType.RiotGun)
        {
            frame = progress * 358f;
            // 直接进入结束段时不补播剩余插弹声。循环重入只重置循环段。
            if (frame >= 275f && previousReloadFrame < 275f)
            {
                previousReloadFrame = 274f;
            }
            else if (frame < previousReloadFrame && frame >= 81f)
            {
                previousReloadFrame = 80f;
            }
            foreach (int key in riotInsertFrames)
            {
                PlayCrossedCue(frame, key, audioProfile.reloadEvent);
            }
            PlayCrossedCue(frame, 295, audioProfile.mechanismEvent);
        }
        else if (weapon == WeaponType.Stingray)
        {
            PlayCrossedCue(frame, 5, audioProfile.handlingEvent);
            PlayCrossedCue(frame, 30, audioProfile.magazineOutEvent);
            PlayCrossedCue(frame, 67, audioProfile.reloadEvent);
            PlayCrossedCue(frame, 135, audioProfile.mechanismEvent);
            PlayCrossedCue(frame, 165, audioProfile.boltReturnEvent);
            PlayCrossedCue(frame, 196, audioProfile.handlingEvent);
        }
        previousReloadFrame = frame;
    }

    private Transform fireOrigin;
    private Transform handlingOrigin;

    internal void BindSpatialOrigins(Transform muzzle, Transform receiver)
    {
        fireOrigin = muzzle;
        handlingOrigin = receiver;
    }

    private Vector3 ResolveOrigin(Transform origin)
    {
        if (origin != null)
        {
            return origin.position;
        }

        return transform.position;
    }

    private System.Collections.IEnumerator PlayCaseAfterEjection(AudioEventData sound, Vector3 origin)
    {
        // 与射击瞬态错开，换场或武器失效时丢弃未播放的声音。
        yield return new WaitForSeconds(0.36f);
        if (isActiveAndEnabled && sound != null && AudioManager.Instance != null)
        {
            AudioManager.Instance.Play3D(sound, origin);
        }
    }

    public bool UsesStagedReload => audioProfile != null && audioProfile.stagedReload;

    public bool HasBulletImpact => audioProfile != null
        && audioProfile.bodyImpactEvent != null && audioProfile.headImpactEvent != null;

    /// <summary>由武器命中处理调用，根据头部或身体命中选择音效并交给 AudioManager 播放。</summary>
    public void PlayBulletImpact(bool head, Vector3 position)
    {
        PlayBulletImpact(head, position, false);
    }

    internal void PlayBulletImpact(bool head, Vector3 position, bool mutated)
    {
        if (!HasBulletImpact || AudioManager.Instance == null)
        {
            return;
        }

        if (mutated)
        {
            string key = "PlagaBody";
            if (head)
            {
                key = "PlagaHead";
            }
            if (AudioManager.Instance.PlayContact(key, position))
            {
                return;
            }
        }
        AudioEventData impact = audioProfile.bodyImpactEvent;
        if (head)
        {
            impact = audioProfile.headImpactEvent;
        }

        AudioManager.Instance.Play3D(impact, position);
    }

    /// <summary>由武器处理器的动作标记调用，选择切枪或分段换弹音效交给 AudioManager 播放。</summary>
    public void PlayActionMarker(VisualMarker marker)
    {
        if (audioProfile == null || AudioManager.Instance == null)
        {
            return;
        }

        AudioEventData sound = null;
        if (marker == VisualMarker.HolsterVisualCommit)
        {
            sound = audioProfile.holsterEvent;
        }
        else if (marker == VisualMarker.EquipVisualReveal)
        {
            sound = audioProfile.equipEvent;
        }
        else if (marker == VisualMarker.EquipSettled)
        {
            sound = audioProfile.equipSettledEvent;
        }
        else if (UsesStagedReload && !audioProfile.useReloadTimeline)
        {
            if (marker == VisualMarker.MagazineDetached)
            {
                sound = audioProfile.magazineOutEvent;
            }
            else if (marker == VisualMarker.MagazineAttached)
            {
                sound = audioProfile.reloadEvent;
            }
            else if (marker == VisualMarker.ReloadMechanism)
            {
                sound = audioProfile.mechanismEvent;
            }
        }

        if (sound != null)
        {
            AudioManager.Instance.Play3D(sound, ResolveOrigin(handlingOrigin));
        }
    }
    /// <summary>
    /// 播放射击音效（三维空间定位）
    /// </summary>
    public void PlayFire()
    {
        if (audioProfile == null || audioProfile.fireEvent == null)
        {
            Debug.LogWarning($"[WeaponAudio] 射击音效未配置: {gameObject.name}", this);
            return;
        }

        AudioManager audio = AudioManager.Instance;
        if (audio == null)
        {
            return;
        }

        audio.Play3D(audioProfile.fireEvent, ResolveOrigin(fireOrigin));
        if (audioProfile.shotTransientEvent != null)
        {
            audio.Play(audioProfile.shotTransientEvent);
        }
        if (audioProfile.shotTailEvent != null)
        {
            audio.Play(audioProfile.shotTailEvent);
        }
        if (audioProfile.shellDropEvent != null && isActiveAndEnabled)
        {
            StartCoroutine(PlayCaseAfterEjection(audioProfile.shellDropEvent, ResolveOrigin(handlingOrigin)));
        }
        if (audioProfile.playerFireReportEvent != null)
        {
            audio.Play(audioProfile.playerFireReportEvent);
        }
    }

    /// <summary>由玩家开火失败时调用，将空枪音效交给 AudioManager 播放。</summary>
    public void PlayDryFire()
    {
        if (audioProfile == null || audioProfile.dryFireEvent == null)
        {
            Debug.LogWarning($"[WeaponAudio] 卡壳音效未配置: {gameObject.name}", this);
            return;
        }

        global::AudioManager receiverValue3 = AudioManager.Instance;
        global::AudioPlayHandle? optionalValue4;
        if (!global::System.Object.ReferenceEquals(receiverValue3, null))
        {
            optionalValue4 = receiverValue3.Play3D(audioProfile.dryFireEvent, ResolveOrigin(handlingOrigin));
        }
        else
        {
            optionalValue4 = default;
        }
    }

    /// <summary>
    /// 播放换弹音效（三维空间定位）
    /// </summary>
    public void PlayReload()
    {
        if (audioProfile == null || audioProfile.reloadEvent == null)
        {
            Debug.LogWarning($"[WeaponAudio] 换弹音效未配置: {gameObject.name}", this);
            return;
        }

        global::AudioManager receiverValue5 = AudioManager.Instance;
        global::AudioPlayHandle? optionalValue6;
        if (!global::System.Object.ReferenceEquals(receiverValue5, null))
        {
            optionalValue6 = receiverValue5.Play3D(audioProfile.reloadEvent, ResolveOrigin(handlingOrigin));
        }
        else
        {
            optionalValue6 = default;
        }
    }

    /// <summary>
    /// 播放近战攻击音效
    /// </summary>
    public void PlayMelee()
    {
        if (audioProfile == null || audioProfile.meleeEvent == null)
        {
            return;
        }

        global::AudioManager receiverValue7 = AudioManager.Instance;
        global::AudioPlayHandle? optionalValue8;
        if (!global::System.Object.ReferenceEquals(receiverValue7, null))
        {
            optionalValue8 = receiverValue7.Play3D(audioProfile.meleeEvent, transform.position);
        }
        else
        {
            optionalValue8 = default;
        }
    }
}
