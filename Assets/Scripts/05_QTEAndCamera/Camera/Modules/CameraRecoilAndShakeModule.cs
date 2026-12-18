using Unity.Cinemachine;
using UnityEngine;

/// <summary>
/// 镜头开火反冲与屏幕震动模块：负责后坐力累积/回中、手枪点射上扬保留、W870 上扬联动及 Dutch 震屏。
/// </summary>
public sealed class CameraRecoilAndShakeModule
{
    /// <summary>反冲与震屏调参快照。</summary>
    public struct Settings
    {
        public float defaultShakeDuration;
        public float weaponRecoilPitchScale;
        public float weaponRecoilYawScale;
        public float weaponRecoilMinimumPitch;
        public float weaponRecoilMaximumPitch;
        public float weaponRecoilReturnTime;
        public float weaponRecoilShakeScale;
        public float weaponRecoilMaximumShake;
        public float weaponRecoilShakeDuration;
        public float heavyRecoilThreshold;
        public float heavyRecoilMaximumPitch;
        public float heavyRecoilReturnTime;
        public float heavyRecoilFOVScale;
        public float heavyRecoilMaximumFOV;
        public float heavyRecoilDistanceScale;
        public float heavyRecoilMaximumDistance;
        public float heavyRecoilShoulderScale;
        public float heavyRecoilMaximumShoulder;
        public float pistolRecoilRetention;
        public float pistolRecoilHoldTime;
    }

    private float shakeTimer;
    private float shakeStartDuration;
    private float currentShakeMag;

    private float weaponRecoilPitchOffset;
    private float visibleWeaponRecoilPitch;
    private float pistolRetainedPitch;
    private float pistolRecoilHoldUntil;
    private bool w870RecoilActive;
    private float weaponRecoilYawOffset;
    private float weaponRecoilFOVOffset;
    private float weaponRecoilDistanceOffset;
    private float weaponRecoilShoulderOffset;

    private float weaponRecoilPitchVelocity;
    private float weaponRecoilYawVelocity;
    private float weaponRecoilFOVVelocity;
    private float weaponRecoilDistanceVelocity;
    private float weaponRecoilShoulderVelocity;
    private float currentWeaponRecoilReturnTime;

    public float VisiblePitchOffset
    {
        get { return visibleWeaponRecoilPitch; }
    }

    public float YawOffset
    {
        get { return weaponRecoilYawOffset; }
    }

    public float FovOffset
    {
        get { return weaponRecoilFOVOffset; }
    }

    public float DistanceOffset
    {
        get { return weaponRecoilDistanceOffset; }
    }

    public float ShoulderOffset
    {
        get { return weaponRecoilShoulderOffset; }
    }

    /// <summary>重置所有反冲与震屏状态。</summary>
    public void Reset(float defaultReturnTime)
    {
        weaponRecoilPitchOffset = 0f;
        visibleWeaponRecoilPitch = 0f;
        w870RecoilActive = false;
        pistolRetainedPitch = 0f;
        pistolRecoilHoldUntil = 0f;
        weaponRecoilYawOffset = 0f;
        weaponRecoilFOVOffset = 0f;
        weaponRecoilDistanceOffset = 0f;
        weaponRecoilShoulderOffset = 0f;
        weaponRecoilPitchVelocity = 0f;
        weaponRecoilYawVelocity = 0f;
        weaponRecoilFOVVelocity = 0f;
        weaponRecoilDistanceVelocity = 0f;
        weaponRecoilShoulderVelocity = 0f;
        currentWeaponRecoilReturnTime = defaultReturnTime;
    }

    /// <summary>仅清空已累积的后坐力偏移与速度（用于有限值异常恢复）。</summary>
    public void ResetRecoilForRecovery()
    {
        weaponRecoilPitchOffset = 0f;
        visibleWeaponRecoilPitch = 0f;
        w870RecoilActive = false;
        pistolRecoilHoldUntil = 0f;
        weaponRecoilYawOffset = 0f;
        weaponRecoilFOVOffset = 0f;
        weaponRecoilDistanceOffset = 0f;
        weaponRecoilShoulderOffset = 0f;
        weaponRecoilPitchVelocity = 0f;
        weaponRecoilYawVelocity = 0f;
        weaponRecoilFOVVelocity = 0f;
        weaponRecoilDistanceVelocity = 0f;
        weaponRecoilShoulderVelocity = 0f;
    }

    /// <summary>触发屏幕震动。</summary>
    public void TriggerShake(float intensity, float duration, float defaultDuration)
    {
        if (duration <= 0f)
        {
            duration = defaultDuration;
        }

        if (shakeTimer <= 0f || intensity >= currentShakeMag)
        {
            shakeTimer = duration;
            shakeStartDuration = duration;
            currentShakeMag = intensity;
        }
    }

    /// <summary>触发武器开火后坐反馈。</summary>
    public void TriggerWeaponRecoil(
        float recoilAmount,
        float shakeMultiplier,
        float accumulatedAngleMaximum,
        float recenteringTime,
        in Settings settings,
        bool isAiming,
        LeonController controller,
        CameraProfile activeProfile,
        float curShoulderX,
        float moveMagnitude)
    {
        float amount = Mathf.Max(0f, recoilAmount);
        if (amount <= 0f)
        {
            return;
        }

        float heavyWeight = Mathf.InverseLerp(
            settings.heavyRecoilThreshold,
            settings.heavyRecoilThreshold * 1.8f,
            amount);
        float maxPitch = Mathf.Lerp(settings.weaponRecoilMaximumPitch, settings.heavyRecoilMaximumPitch, heavyWeight);
        float pitchScale = Mathf.Lerp(settings.weaponRecoilPitchScale, settings.weaponRecoilPitchScale * 1.12f, heavyWeight);
        float pitchKick = Mathf.Clamp(amount * pitchScale, settings.weaponRecoilMinimumPitch, maxPitch);

        float accumulatedLimit = accumulatedAngleMaximum;
        if (accumulatedLimit <= 0f)
        {
            accumulatedLimit = maxPitch * 1.5f;
        }

        w870RecoilActive = isAiming
            && controller != null
            && controller.currentWeapon == WeaponType.Shotgun
            && controller.IsGrounded
            && !controller.IsCrouching
            && controller.MoveInput.sqrMagnitude <= .0025f
            && controller.AnimDriver != null
            && controller.AnimDriver.SupportsNativeW870Aim
            && activeProfile != null
            && activeProfile.nativeShoulder != null
            && activeProfile.nativeShoulder.HasShotPumpRise;
        if (w870RecoilActive)
        {
            return;
        }

        bool stationaryPistol = isAiming
            && controller != null
            && controller.currentWeapon == WeaponType.Pistol
            && controller.IsGrounded
            && !controller.IsCrouching
            && controller.MoveInput.sqrMagnitude <= .0025f;

        if (stationaryPistol)
        {
            // 连点在同一个俯仰偏移上累积，射停后再回中；实际射线取渲染相机的瞄点。
            pistolRetainedPitch = Mathf.Clamp(
                weaponRecoilPitchOffset - pitchKick * settings.pistolRecoilRetention,
                -accumulatedLimit,
                0f);
            pistolRecoilHoldUntil = Time.time + settings.pistolRecoilHoldTime;
        }
        else if (isAiming)
        {
            // 移动中保留较小的抬镜幅度，枪械动作仍反馈每一发射击。
            float movement = moveMagnitude;
            if (controller != null)
            {
                movement = Mathf.Max(movement, controller.CurrentPlanarSpeed / 1.2f);
            }

            if (controller != null && controller.currentWeapon is WeaponType.RiotGun or WeaponType.Stingray)
            {
                // 两把半自动枪使用各自镜头配置的抬升量和回正时间，低倍率步枪保留细小后坐。
                pitchKick = amount * Mathf.Lerp(1f, 0.76f, Mathf.Clamp01(movement));
            }
            else
            {
                float kickScale = Mathf.Lerp(.52f, .34f, Mathf.Clamp01(movement));
                pitchKick *= kickScale;
                accumulatedLimit = Mathf.Min(1.45f, accumulatedLimit * kickScale);
            }
        }
        else
        {
            float yawKick = amount * Mathf.Lerp(settings.weaponRecoilYawScale, settings.weaponRecoilYawScale * 1.1f, heavyWeight);
            weaponRecoilYawOffset = Mathf.Clamp(weaponRecoilYawOffset + Random.Range(-yawKick, yawKick), -maxPitch, maxPitch);

            if (heavyWeight > 0f)
            {
                float fovKick = Mathf.Min(settings.heavyRecoilMaximumFOV, amount * settings.heavyRecoilFOVScale * heavyWeight);
                float distanceKick = Mathf.Min(settings.heavyRecoilMaximumDistance, amount * settings.heavyRecoilDistanceScale * heavyWeight);
                float shoulderKick = Mathf.Min(settings.heavyRecoilMaximumShoulder, amount * settings.heavyRecoilShoulderScale * heavyWeight);
                if (curShoulderX < 0f)
                {
                    shoulderKick = -shoulderKick;
                }

                weaponRecoilFOVOffset = Mathf.Max(weaponRecoilFOVOffset, fovKick);
                weaponRecoilDistanceOffset = Mathf.Max(weaponRecoilDistanceOffset, distanceKick);
                weaponRecoilShoulderOffset = Mathf.Clamp(
                    weaponRecoilShoulderOffset + shoulderKick,
                    -settings.heavyRecoilMaximumShoulder,
                    settings.heavyRecoilMaximumShoulder);
            }

            float shakeScale = Mathf.Lerp(settings.weaponRecoilShakeScale, settings.weaponRecoilShakeScale * 1.1f, heavyWeight);
            float shakeIntensity = Mathf.Min(settings.weaponRecoilMaximumShake, amount * shakeScale);
            TriggerShake(
                shakeIntensity * Mathf.Max(0f, shakeMultiplier),
                settings.weaponRecoilShakeDuration + heavyWeight * .08f,
                settings.defaultShakeDuration);
        }

        weaponRecoilPitchOffset = Mathf.Clamp(weaponRecoilPitchOffset - pitchKick, -accumulatedLimit, maxPitch);
        weaponRecoilPitchVelocity = 0f;
        weaponRecoilYawVelocity = 0f;
        weaponRecoilFOVVelocity = 0f;
        weaponRecoilDistanceVelocity = 0f;
        weaponRecoilShoulderVelocity = 0f;
        currentWeaponRecoilReturnTime = Mathf.Lerp(settings.weaponRecoilReturnTime, settings.heavyRecoilReturnTime, heavyWeight);
        if (recenteringTime > 0f)
        {
            currentWeaponRecoilReturnTime = recenteringTime;
        }
    }

    /// <summary>每帧更新武器后坐回弹。</summary>
    public void UpdateRecoil(
        float dt,
        float defaultReturnTime,
        bool isAiming,
        LeonController controller,
        CameraProfile activeProfile,
        Camera cam)
    {
        float selectedReturnTime;
        if (currentWeaponRecoilReturnTime > 0f)
        {
            selectedReturnTime = currentWeaponRecoilReturnTime;
        }
        else
        {
            selectedReturnTime = defaultReturnTime;
        }

        float returnTime = Mathf.Max(0.01f, selectedReturnTime);
        bool pistolAiming = isAiming && controller != null && controller.currentWeapon == WeaponType.Pistol;
        if (!pistolAiming)
        {
            pistolRecoilHoldUntil = 0f;
        }

        float targetPitch = 0f;
        if (Time.time < pistolRecoilHoldUntil)
        {
            targetPitch = pistolRetainedPitch;
        }

        weaponRecoilPitchOffset = Mathf.SmoothDamp(
            weaponRecoilPitchOffset,
            targetPitch,
            ref weaponRecoilPitchVelocity,
            returnTime,
            Mathf.Infinity,
            dt);
        visibleWeaponRecoilPitch = Mathf.Lerp(
            visibleWeaponRecoilPitch,
            weaponRecoilPitchOffset,
            1f - Mathf.Exp(-dt / .032f));

        if (w870RecoilActive)
        {
            if (isAiming
                && controller != null
                && controller.currentWeapon == WeaponType.Shotgun
                && controller.AnimDriver != null
                && controller.AnimDriver.TryReadW870ShotPumpPhase(out float phase)
                && activeProfile != null
                && activeProfile.nativeShoulder != null
                && cam != null)
            {
                visibleWeaponRecoilPitch = -activeProfile.nativeShoulder.ShotPumpPitch(phase, cam.fieldOfView);
                weaponRecoilPitchOffset = visibleWeaponRecoilPitch;
                weaponRecoilPitchVelocity = 0f;
            }
            else
            {
                w870RecoilActive = false;
            }
        }

        weaponRecoilYawOffset = Mathf.SmoothDamp(weaponRecoilYawOffset, 0f, ref weaponRecoilYawVelocity, returnTime, Mathf.Infinity, dt);
        weaponRecoilFOVOffset = Mathf.SmoothDamp(weaponRecoilFOVOffset, 0f, ref weaponRecoilFOVVelocity, returnTime, Mathf.Infinity, dt);
        weaponRecoilDistanceOffset = Mathf.SmoothDamp(weaponRecoilDistanceOffset, 0f, ref weaponRecoilDistanceVelocity, returnTime, Mathf.Infinity, dt);
        weaponRecoilShoulderOffset = Mathf.SmoothDamp(weaponRecoilShoulderOffset, 0f, ref weaponRecoilShoulderVelocity, returnTime, Mathf.Infinity, dt);
    }

    /// <summary>应用屏幕震动到虚拟相机镜头 Dutch 角。</summary>
    public void ApplyShake(float dt, CinemachineCamera vcam)
    {
        if (shakeTimer > 0f)
        {
            shakeTimer -= dt;
            float ratio = 0f;
            if (shakeStartDuration > 0f)
            {
                ratio = Mathf.Max(0f, shakeTimer / shakeStartDuration);
            }

            float shake = (Mathf.PerlinNoise(Time.time * 25f, 0f) - 0.5f) * currentShakeMag * ratio;
            LensSettings lens = vcam.Lens;
            lens.Dutch = shake * 2f;
            vcam.Lens = lens;
        }
        else if (vcam.Lens.Dutch != 0f)
        {
            LensSettings lens = vcam.Lens;
            lens.Dutch = 0f;
            vcam.Lens = lens;
        }
    }

    /// <summary>校验反冲状态均为有限数值。</summary>
    public bool IsFiniteState()
    {
        return IsFinite(weaponRecoilPitchOffset)
            && IsFinite(visibleWeaponRecoilPitch)
            && IsFinite(weaponRecoilYawOffset)
            && IsFinite(weaponRecoilFOVOffset)
            && IsFinite(weaponRecoilDistanceOffset)
            && IsFinite(weaponRecoilShoulderOffset);
    }

    private static bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
