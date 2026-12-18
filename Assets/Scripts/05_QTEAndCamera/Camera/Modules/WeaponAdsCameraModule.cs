using UnityEngine;

/// <summary>
/// 武器 ADS（机瞄 / 开镜）相机模块（归属 05_QTEAndCamera/Camera/Modules，零 Update，禁止同级互引与反引 RE4CameraController）：
/// 由 RE4RThirdPersonCamera 按帧序驱动，春田步枪（SR M1903）与 CQBR 步枪共享此 ADS 过渡、FOV 收束与 Camera_RTT 瞄具状态。
/// </summary>
public sealed class WeaponAdsCameraModule
{
    private bool highMagnification;
    private float magnificationBlend;
    public int Magnification
    {
        get
        {
            if (highMagnification)
            {
                return 2;
            }
            return 1;
        }
    }
    public float GlassBlur => 4f * magnificationBlend * (1f - magnificationBlend);

    public bool TryToggleMagnification()
    {
        if (activeAimStyle != WeaponAimStyle.ScopeAds || scopeOverlayWeight < 0.95f)
        {
            return false;
        }
        highMagnification = !highMagnification;
        return true;
    }

    private float adsWeight;
    private float scopeOverlayWeight;
    private float currentFov = 60f;
    private bool isScopeRttActive;
    private WeaponAimStyle activeAimStyle = WeaponAimStyle.OverShoulder;

    public float AdsWeight
    {
        get
        {
            return adsWeight;
        }
    }

    public float ScopeOverlayWeight
    {
        get
        {
            return scopeOverlayWeight;
        }
    }

    public float CurrentFov
    {
        get
        {
            return currentFov;
        }
    }

    public bool IsScopeRttActive
    {
        get
        {
            return isScopeRttActive;
        }
    }

    public WeaponAimStyle ActiveAimStyle
    {
        get
        {
            return activeAimStyle;
        }
    }

    public void Reset(float fallbackBaseFov = 60f)
    {
        adsWeight = 0f;
        scopeOverlayWeight = 0f;
        highMagnification = false;
        magnificationBlend = 0f;
        currentFov = fallbackBaseFov;
        isScopeRttActive = false;
        activeAimStyle = WeaponAimStyle.OverShoulder;
    }

    public void TickAds(
        bool isAiming,
        WeaponAimStyle requestedAimStyle,
        float baseFov,
        float ironSightFov,
        float scopeFov,
        bool usesScopeRenderTexture,
        float blendSpeed,
        float deltaTime,
        float poseReadiness = 1f)
    {
        bool shouldEnterAds = isAiming && requestedAimStyle != WeaponAimStyle.OverShoulder;
        float targetWeight;
        if (shouldEnterAds)
        {
            targetWeight = Mathf.Clamp01(poseReadiness);
            activeAimStyle = requestedAimStyle;
        }
        else
        {
            targetWeight = 0f;
        }

        float step = Mathf.Max(0.01f, blendSpeed) * Mathf.Max(0f, deltaTime);
        adsWeight = Mathf.MoveTowards(adsWeight, targetWeight, step);

        if (adsWeight <= 0.0001f)
        {
            adsWeight = 0f;
            scopeOverlayWeight = 0f;
            highMagnification = false;
            magnificationBlend = 0f;
            currentFov = baseFov;
            isScopeRttActive = false;
            activeAimStyle = WeaponAimStyle.OverShoulder;
            return;
        }

        float targetFov;
        if (activeAimStyle == WeaponAimStyle.ScopeAds)
        {
            float goal = 0f;
            if (highMagnification)
            {
                goal = 1f;
            }
            magnificationBlend = Mathf.MoveTowards(magnificationBlend, goal, Mathf.Max(0f, deltaTime) / 0.24f);
            float zoom = 1f + Mathf.SmoothStep(0f, 1f, magnificationBlend);
            float halfAngle = scopeFov * Mathf.Deg2Rad * 0.5f;
            targetFov = 2f * Mathf.Atan(Mathf.Tan(halfAngle) / zoom) * Mathf.Rad2Deg;
        }
        else
        {
            targetFov = ironSightFov;
        }

        currentFov = Mathf.Lerp(baseFov, targetFov, adsWeight);

        if (activeAimStyle == WeaponAimStyle.ScopeAds && adsWeight >= 0.65f)
        {
            scopeOverlayWeight = Mathf.InverseLerp(0.65f, 1f, adsWeight);
            isScopeRttActive = usesScopeRenderTexture;
        }
        else
        {
            scopeOverlayWeight = 0f;
            isScopeRttActive = false;
        }
    }
}
