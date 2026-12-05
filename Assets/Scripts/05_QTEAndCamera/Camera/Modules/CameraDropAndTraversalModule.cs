using System;
using UnityEngine;

/// <summary>
/// 窗口高落差下落镜头与穿窗/推门通路过渡模块。
/// </summary>
public sealed class CameraDropAndTraversalModule
{
    private enum DropCameraPhase
    {
        None,
        Falling,
        Impact,
        Recovering
    }

    private DropCameraPhase dropCameraPhase;
    private float dropCameraWeight;
    private float dropImpactElapsed;
    private float dropImpactStrength;
    private float dropImpactPulse;

    private WindowTraversalPoint activeTraversalWindow;
    private float exitEaseRemaining;
    private float passageCameraWeight;
    private bool wasInPassage;

    public float DropCameraWeight
    {
        get { return dropCameraWeight; }
    }

    public float DropImpactStrength
    {
        get { return dropImpactStrength; }
    }

    public float DropImpactPulse
    {
        get { return dropImpactPulse; }
    }

    public WindowTraversalPoint ActiveTraversalWindow
    {
        get { return activeTraversalWindow; }
    }

    public float PassageCameraWeight
    {
        get { return passageCameraWeight; }
    }

    public float ReadExitEaseWeight(float exitEaseDuration)
    {
        if (exitEaseDuration <= 0.001f)
        {
            return 0f;
        }

        return Mathf.Clamp01(exitEaseRemaining / exitEaseDuration);
    }

    public void BeginDropCamera()
    {
        dropCameraPhase = DropCameraPhase.Falling;
        dropImpactElapsed = 0f;
        dropImpactStrength = 0f;
        dropImpactPulse = 0f;
    }

    public void NotifyDropImpact(
        float downwardSpeed,
        float minimumDropImpactSpeed,
        float maximumDropImpactSpeed,
        Action<string, string> onFiniteWarning)
    {
        if (dropCameraPhase == DropCameraPhase.None)
        {
            return;
        }

        if (!IsFinite(downwardSpeed))
        {
            if (onFiniteWarning != null)
            {
                onFiniteWarning.Invoke("落地冲击输入", "下落速度");
            }

            downwardSpeed = 0f;
        }

        downwardSpeed = Mathf.Max(0f, downwardSpeed);
        float safeMax = Mathf.Max(minimumDropImpactSpeed + 0.1f, maximumDropImpactSpeed);
        dropImpactStrength = Mathf.Clamp01(Mathf.InverseLerp(minimumDropImpactSpeed, safeMax, downwardSpeed));
        dropImpactElapsed = 0f;
        dropImpactPulse = 0f;
        dropCameraPhase = DropCameraPhase.Impact;
    }

    public void EndDropCamera()
    {
        if (dropCameraPhase == DropCameraPhase.None)
        {
            return;
        }

        if (dropCameraPhase != DropCameraPhase.Impact)
        {
            dropCameraPhase = DropCameraPhase.Recovering;
        }
    }

    public void ClearDropCameraImmediate()
    {
        dropCameraPhase = DropCameraPhase.None;
        dropCameraWeight = 0f;
        dropImpactElapsed = 0f;
        dropImpactStrength = 0f;
        dropImpactPulse = 0f;
    }

    public void BeginWindowTraversalCamera(WindowTraversalPoint window)
    {
        activeTraversalWindow = window;
    }

    public void EndWindowTraversalCamera(WindowTraversalPoint window, bool triggerExitEase, float exitEaseDuration)
    {
        if (window == null || activeTraversalWindow == window)
        {
            activeTraversalWindow = null;
        }

        if (triggerExitEase && exitEaseDuration > 0.001f)
        {
            exitEaseRemaining = Mathf.Max(exitEaseRemaining, exitEaseDuration);
        }
    }

    public void ResetTraversalState()
    {
        activeTraversalWindow = null;
        exitEaseRemaining = 0f;
        wasInPassage = false;
    }

    /// <summary>更新推门或翻窗通道权重与出口舒展计时。</summary>
    public void UpdatePassageWeight(bool inPassage, float dt, float exitEaseDuration)
    {
        if (wasInPassage && !inPassage && exitEaseDuration > 0.001f)
        {
            exitEaseRemaining = Mathf.Max(exitEaseRemaining, exitEaseDuration);
        }

        wasInPassage = inPassage;
        if (exitEaseRemaining > 0f)
        {
            exitEaseRemaining = Mathf.Max(0f, exitEaseRemaining - dt);
        }

        float passageTarget = 0f;
        if (inPassage)
        {
            passageTarget = 1f;
        }

        passageCameraWeight = Mathf.MoveTowards(passageCameraWeight, passageTarget, dt / .18f);
    }

    /// <summary>更新高落差坠落镜头权重与落地冲击脉冲。</summary>
    public void UpdateDropCamera(
        float dt,
        float dropImpactDuration,
        float dropRecoveryDuration,
        Action<string, string> onFiniteWarning)
    {
        if (!IsFiniteState())
        {
            if (onFiniteWarning != null)
            {
                onFiniteWarning.Invoke("坠落镜头更新前", "坠落镜头运行状态");
            }

            ClearDropCameraImmediate();
            return;
        }

        switch (dropCameraPhase)
        {
            case DropCameraPhase.Falling:
                dropCameraWeight = Mathf.MoveTowards(dropCameraWeight, 1f, dt / 0.18f);
                dropImpactPulse = 0f;
                break;
            case DropCameraPhase.Impact:
                dropCameraWeight = 1f;
                dropImpactElapsed += dt;
                float safeImpactDuration = SanitizePositive(dropImpactDuration, 0.12f);
                float impactProgress = Mathf.Clamp01(dropImpactElapsed / safeImpactDuration);
                dropImpactPulse = Mathf.Sin(impactProgress * Mathf.PI);
                if (impactProgress >= 1f)
                {
                    dropImpactPulse = 0f;
                    dropCameraPhase = DropCameraPhase.Recovering;
                }

                break;
            case DropCameraPhase.Recovering:
                dropImpactPulse = 0f;
                float safeRecoveryDuration = SanitizePositive(dropRecoveryDuration, 0.35f);
                dropCameraWeight = Mathf.MoveTowards(dropCameraWeight, 0f, dt / safeRecoveryDuration);
                if (dropCameraWeight <= 0.001f)
                {
                    ClearDropCameraImmediate();
                }

                break;
            default:
                dropCameraWeight = 0f;
                dropImpactPulse = 0f;
                break;
        }
    }

    public bool IsFiniteState()
    {
        return IsFinite(dropCameraWeight)
            && IsFinite(dropImpactElapsed)
            && IsFinite(dropImpactStrength)
            && IsFinite(dropImpactPulse);
    }

    public string GetFirstInvalidFieldName()
    {
        if (!IsFinite(dropCameraWeight))
        {
            return "坠落镜头权重";
        }

        if (!IsFinite(dropImpactElapsed))
        {
            return "落地冲击计时";
        }

        if (!IsFinite(dropImpactStrength))
        {
            return "落地冲击强度";
        }

        if (!IsFinite(dropImpactPulse))
        {
            return "落地冲击脉冲";
        }

        return null;
    }

    private static bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    private static float SanitizePositive(float value, float fallback)
    {
        if (IsFinite(value) && value > 0f)
        {
            return value;
        }

        return fallback;
    }
}
