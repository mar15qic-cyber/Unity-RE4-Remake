using UnityEngine;

/// <summary>
/// 镜头呼吸模块：负责待机呼吸与瞄准呼吸的权重混合与相位推进。
/// </summary>
public sealed class CameraBreathingModule
{
    private float idleTimer;
    private float breathPhase;
    private float idleBreathWeight;
    private float idleBreathVelocity;

    private float aimBreathPhase;
    private float aimBreathWeight;
    private float proceduralAimBreathWeight;
    private Vector2 nativeAimBreathAngles;

    public float BreathPhase
    {
        get { return breathPhase; }
    }

    public float IdleBreathWeight
    {
        get { return idleBreathWeight; }
    }

    public float AimBreathPhase
    {
        get { return aimBreathPhase; }
    }

    public float ProceduralAimBreathWeight
    {
        get { return proceduralAimBreathWeight; }
    }

    public Vector2 NativeAimBreathAngles
    {
        get { return nativeAimBreathAngles; }
    }

    public void Reset()
    {
        breathPhase = 0f;
        idleTimer = 0f;
        idleBreathWeight = 0f;
        idleBreathVelocity = 0f;
        aimBreathPhase = 0f;
        aimBreathWeight = 0f;
        proceduralAimBreathWeight = 0f;
        nativeAimBreathAngles = Vector2.zero;
    }

    public void ResetIdleForHandoff()
    {
        breathPhase = 0f;
        idleTimer = 0f;
        idleBreathWeight = 0f;
        idleBreathVelocity = 0f;
    }

    public void UpdateIdleBreathing(
        float dt,
        float moveMagnitude,
        bool isSprinting,
        bool isAiming,
        bool usesPistolShoulder,
        bool nativePoseActive,
        float pistolFramingWeight,
        float shoulderTransitionDamping,
        float idleBreathSpeed)
    {
        float targetWeight = 0f;
        if (moveMagnitude < 0.1f && !isSprinting)
        {
            idleTimer += dt;
            if (idleTimer > .5f)
            {
                if (usesPistolShoulder && !nativePoseActive)
                {
                    targetWeight = 1f - pistolFramingWeight;
                }
                else if (!isAiming)
                {
                    targetWeight = 1f;
                }
            }
        }
        else
        {
            idleTimer = 0f;
        }

        if (dt > 0f)
        {
            idleBreathWeight = Mathf.SmoothDamp(
                idleBreathWeight,
                targetWeight,
                ref idleBreathVelocity,
                shoulderTransitionDamping,
                Mathf.Infinity,
                dt);
        }

        if (idleBreathWeight > .001f)
        {
            breathPhase = Mathf.Repeat(breathPhase + dt * idleBreathSpeed, 2f * Mathf.PI);
        }
    }

    public void UpdateAimBreathing(
        float dt,
        float moveMagnitude,
        bool isSprinting,
        bool isAiming,
        bool usesPistolShoulder,
        bool nativePoseActive,
        float pistolFramingWeight,
        LeonController controller,
        CameraProfile activeProfile,
        float aimBreathBlendSpeed,
        float aimBreathSpeed)
    {
        float targetWeight = 0f;
        if (usesPistolShoulder && !nativePoseActive)
        {
            targetWeight = pistolFramingWeight;
        }
        else if (isAiming && !isSprinting)
        {
            targetWeight = 1f;
        }

        if (controller != null && controller.currentState == LeonState.Shooting)
        {
            targetWeight *= 0.25f;
        }

        float moveFade = Mathf.Clamp01(moveMagnitude);
        targetWeight *= Mathf.Lerp(1f, 0.45f, moveFade);
        aimBreathWeight = Mathf.MoveTowards(aimBreathWeight, targetWeight, dt * aimBreathBlendSpeed);

        nativeAimBreathAngles = Vector2.zero;
        proceduralAimBreathWeight = aimBreathWeight;
        if (controller != null
            && controller.AnimDriver != null
            && controller.AnimDriver.TryReadStandingBreath(out float phase, out float weight))
        {
            if (controller.currentWeapon == WeaponType.SpringfieldM1903)
            {
                // 春田两种 ADS 直接跟随瞄具，呼吸已经包含在枪身姿态中。
                proceduralAimBreathWeight *= 1f - weight;
            }
            else if (activeProfile != null && activeProfile.nativeShoulder != null
                && activeProfile.nativeShoulder.TrySampleBreath(phase, out Vector2 angles))
            {
                nativeAimBreathAngles = angles * weight;
                proceduralAimBreathWeight *= 1f - weight;
            }
        }

        if (aimBreathWeight > 0.001f)
        {
            aimBreathPhase = Mathf.Repeat(aimBreathPhase + dt * aimBreathSpeed, 2f * Mathf.PI);
        }
    }
}
