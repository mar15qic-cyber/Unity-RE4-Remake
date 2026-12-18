using UnityEngine;

/// <summary>
/// 里昂武器动作层与全身动作层的权重、淡入淡出和复位状态拥有者。
/// 与宿主动画驱动器分离：只处理动作层权重、平滑混合计时、等待进入与淡出清参标志，不直接持有角色或武器视觉引用。
/// </summary>
internal sealed class LeonActionLayerWeightModule
{
    private float weaponActionLayerWeight;
    private float targetWeaponActionLayerWeight;
    private bool blendWeaponActionLayerWeight;
    private float weaponActionLayerBlendStartWeight;
    private float weaponActionLayerBlendElapsed;
    private bool weaponActionSmoothExit;

    private float fullBodyLayerWeight;
    private float targetFullBodyLayerWeight;
    private bool blendFullBodyLayerWeight;
    private bool blendingFullBodyLayerEntry;
    private bool blendingQTEFullBodyExit;
    private bool clearFullBodyActionAfterFade;
    private bool waitingForFullBodyStateEntry;
    private int pendingFullBodyStateHash;
    private int fullBodyEntryRequestFrame = -1;

    internal float WeaponActionLayerWeight => weaponActionLayerWeight;
    internal float TargetWeaponActionLayerWeight => targetWeaponActionLayerWeight;
    internal bool BlendWeaponActionLayerWeight => blendWeaponActionLayerWeight;
    internal float FullBodyLayerWeight => fullBodyLayerWeight;
    internal bool BlendFullBodyLayerWeight => blendFullBodyLayerWeight;
    internal bool BlendingFullBodyLayerEntry => blendingFullBodyLayerEntry;
    internal bool BlendingQTEFullBodyExit => blendingQTEFullBodyExit;
    internal bool ClearFullBodyActionAfterFade => clearFullBodyActionAfterFade;
    internal bool WaitingForFullBodyStateEntry => waitingForFullBodyStateEntry;

    internal bool IsFullBodyLayerExitComplete(Animator animator, int fullBodyLayerIndex)
    {
        if (clearFullBodyActionAfterFade || blendingQTEFullBodyExit)
        {
            return false;
        }

        if (animator == null)
        {
            return true;
        }

        return animator.GetLayerWeight(fullBodyLayerIndex) <= 0.01f;
    }

    internal void SyncFromAnimator(Animator animator, int weaponLayerIndex, int fullBodyLayerIndex)
    {
        if (animator == null)
        {
            return;
        }

        weaponActionLayerWeight = animator.GetLayerWeight(weaponLayerIndex);
        fullBodyLayerWeight = animator.GetLayerWeight(fullBodyLayerIndex);
    }

    internal void ResetAllState(Animator animator, int weaponLayerIndex, int fullBodyLayerIndex)
    {
        weaponActionLayerWeight = 0f;
        targetWeaponActionLayerWeight = 0f;
        blendWeaponActionLayerWeight = false;
        weaponActionLayerBlendStartWeight = 0f;
        weaponActionLayerBlendElapsed = 0f;
        weaponActionSmoothExit = false;

        fullBodyLayerWeight = 0f;
        targetFullBodyLayerWeight = 0f;
        blendFullBodyLayerWeight = false;
        blendingFullBodyLayerEntry = false;
        blendingQTEFullBodyExit = false;
        clearFullBodyActionAfterFade = false;
        waitingForFullBodyStateEntry = false;
        pendingFullBodyStateHash = 0;
        fullBodyEntryRequestFrame = -1;

        if (animator != null)
        {
            animator.SetLayerWeight(weaponLayerIndex, 0f);
            animator.SetLayerWeight(fullBodyLayerIndex, 0f);
        }
    }

    internal void ResetWeaponLayerImmediate(Animator animator, int weaponLayerIndex)
    {
        blendWeaponActionLayerWeight = false;
        weaponActionSmoothExit = false;
        weaponActionLayerWeight = 0f;
        targetWeaponActionLayerWeight = 0f;
        weaponActionLayerBlendStartWeight = 0f;
        weaponActionLayerBlendElapsed = 0f;
        if (animator != null)
        {
            animator.SetLayerWeight(weaponLayerIndex, 0f);
        }
    }

    internal void ResetFullBodyLayerImmediate(Animator animator, int fullBodyLayerIndex, bool clearEntryAndExitFlags = true)
    {
        blendFullBodyLayerWeight = false;
        fullBodyLayerWeight = 0f;
        targetFullBodyLayerWeight = 0f;
        if (clearEntryAndExitFlags)
        {
            blendingFullBodyLayerEntry = false;
            blendingQTEFullBodyExit = false;
            clearFullBodyActionAfterFade = false;
        }

        if (animator != null)
        {
            animator.SetLayerWeight(fullBodyLayerIndex, 0f);
        }
    }

    internal void ClearWeaponLayerBlendForDeath()
    {
        blendWeaponActionLayerWeight = false;
        weaponActionSmoothExit = false;
        weaponActionLayerWeight = 0f;
        targetWeaponActionLayerWeight = 0f;
        blendFullBodyLayerWeight = false;
        blendingFullBodyLayerEntry = false;
        blendingQTEFullBodyExit = false;
    }

    internal void BlendWeaponActionLayerTo(Animator animator, int weaponLayerIndex, float targetWeight)
    {
        if (animator == null)
        {
            return;
        }

        weaponActionLayerWeight = animator.GetLayerWeight(weaponLayerIndex);
        targetWeaponActionLayerWeight = Mathf.Clamp01(targetWeight);
        weaponActionSmoothExit = targetWeaponActionLayerWeight < 0.5f;
        weaponActionLayerBlendStartWeight = weaponActionLayerWeight;
        weaponActionLayerBlendElapsed = 0f;
        blendWeaponActionLayerWeight = true;
        animator.SetLayerWeight(weaponLayerIndex, weaponActionLayerWeight);
    }

    internal void EnsureWeaponActionLayerFullWeight(Animator animator, int weaponLayerIndex)
    {
        if (animator == null)
        {
            return;
        }

        float weight = animator.GetLayerWeight(weaponLayerIndex);
        if (weight >= 0.95f)
        {
            return;
        }

        blendWeaponActionLayerWeight = false;
        weaponActionSmoothExit = false;
        weaponActionLayerWeight = 1f;
        targetWeaponActionLayerWeight = 1f;
        animator.SetLayerWeight(weaponLayerIndex, 1f);
    }

    internal void TickWeaponLayerWeight(
        Animator animator,
        int weaponLayerIndex,
        int weaponActionParamHash,
        bool nativeAction,
        float smoothExitDurationSetting,
        float nativeReloadEnterBlendSeconds,
        float nativeReloadExitBlendSeconds,
        float linearBlendDurationSetting,
        float deltaTime)
    {
        if (!blendWeaponActionLayerWeight || animator == null)
        {
            return;
        }

        if (weaponActionSmoothExit || nativeAction)
        {
            float smoothExitDuration = Mathf.Max(0.01f, smoothExitDurationSetting);
            if (nativeAction)
            {
                smoothExitDuration = nativeReloadEnterBlendSeconds;
                if (weaponActionSmoothExit)
                {
                    smoothExitDuration = nativeReloadExitBlendSeconds;
                }
            }

            weaponActionLayerBlendElapsed = Mathf.Min(weaponActionLayerBlendElapsed + deltaTime, smoothExitDuration);
            float progress = Mathf.SmoothStep(0f, 1f, weaponActionLayerBlendElapsed / smoothExitDuration);
            weaponActionLayerWeight = Mathf.Lerp(weaponActionLayerBlendStartWeight, targetWeaponActionLayerWeight, progress);
            animator.SetLayerWeight(weaponLayerIndex, weaponActionLayerWeight);
            if (weaponActionLayerBlendElapsed >= smoothExitDuration)
            {
                if (nativeAction && weaponActionSmoothExit)
                {
                    animator.SetInteger(weaponActionParamHash, 0);
                }

                weaponActionLayerWeight = targetWeaponActionLayerWeight;
                blendWeaponActionLayerWeight = false;
                weaponActionSmoothExit = false;
            }

            return;
        }

        float linearDuration = Mathf.Max(0.01f, linearBlendDurationSetting);
        weaponActionLayerWeight = Mathf.MoveTowards(weaponActionLayerWeight, targetWeaponActionLayerWeight, deltaTime / linearDuration);
        animator.SetLayerWeight(weaponLayerIndex, weaponActionLayerWeight);
        if (Mathf.Approximately(weaponActionLayerWeight, targetWeaponActionLayerWeight))
        {
            blendWeaponActionLayerWeight = false;
        }
    }

    internal void PrepareFullBodyLayerEntry(Animator animator, int fullBodyLayerIndex, int stateHash, float normalizedStart, int currentFrameCount)
    {
        waitingForFullBodyStateEntry = true;
        pendingFullBodyStateHash = stateHash;
        fullBodyEntryRequestFrame = currentFrameCount;
        blendFullBodyLayerWeight = false;
        blendingFullBodyLayerEntry = false;
        blendingQTEFullBodyExit = false;
        fullBodyLayerWeight = 0f;
        targetFullBodyLayerWeight = 1f;
        if (animator != null)
        {
            animator.SetLayerWeight(fullBodyLayerIndex, 0f);
            animator.Play(stateHash, fullBodyLayerIndex, normalizedStart);
        }
    }

    internal void CancelPendingFullBodyLayerEntry()
    {
        waitingForFullBodyStateEntry = false;
        pendingFullBodyStateHash = 0;
        fullBodyEntryRequestFrame = -1;
        blendingFullBodyLayerEntry = false;
    }

    internal void BeginFullBodyImmediate(Animator animator, int fullBodyLayerIndex)
    {
        blendFullBodyLayerWeight = false;
        blendingFullBodyLayerEntry = false;
        blendingQTEFullBodyExit = false;
        fullBodyLayerWeight = 1f;
        targetFullBodyLayerWeight = 1f;
        if (animator != null)
        {
            animator.SetLayerWeight(fullBodyLayerIndex, 1f);
        }
    }

    internal void BeginFullBodyEntryBlend(Animator animator, int fullBodyLayerIndex)
    {
        float initialWeight = 0.01f;
        if (animator != null)
        {
            initialWeight = Mathf.Max(animator.GetLayerWeight(fullBodyLayerIndex), 0.01f);
            animator.SetLayerWeight(fullBodyLayerIndex, initialWeight);
        }

        fullBodyLayerWeight = initialWeight;
        targetFullBodyLayerWeight = 1f;
        blendFullBodyLayerWeight = true;
        blendingFullBodyLayerEntry = true;
    }

    internal void BeginFullBodyExitBlend(float currentVisibleWeight, bool markClearActionAfterFade)
    {
        if (markClearActionAfterFade)
        {
            clearFullBodyActionAfterFade = true;
        }

        fullBodyLayerWeight = currentVisibleWeight;
        targetFullBodyLayerWeight = 0f;
        blendFullBodyLayerWeight = fullBodyLayerWeight > 0f;
        blendingFullBodyLayerEntry = false;
        blendingQTEFullBodyExit = blendFullBodyLayerWeight;
    }

    internal void BeginFullBodySimpleExitBlend()
    {
        targetFullBodyLayerWeight = 0f;
        blendFullBodyLayerWeight = true;
        blendingFullBodyLayerEntry = false;
        blendingQTEFullBodyExit = false;
    }

    internal void SetClearFullBodyActionAfterFade(bool value)
    {
        clearFullBodyActionAfterFade = value;
    }

    internal void ClearQTEFullBodyExitFlag()
    {
        blendingQTEFullBodyExit = false;
    }

    internal void BeginDeathFullBodyBlend(float currentFullBodyWeight)
    {
        fullBodyLayerWeight = currentFullBodyWeight;
        targetFullBodyLayerWeight = 1f;
        blendFullBodyLayerWeight = !Mathf.Approximately(fullBodyLayerWeight, targetFullBodyLayerWeight);
        blendingFullBodyLayerEntry = blendFullBodyLayerWeight;
        blendingQTEFullBodyExit = false;
    }

    internal void BlendLightHitToMovement(Animator animator, int layer, float progress)
    {
        // 保留受击状态时钟直到事务收到退出标记，不能在松开移动时重新抬高权重。
        float weight = Mathf.SmoothStep(1f, .0001f, progress);
        fullBodyLayerWeight = Mathf.Min(fullBodyLayerWeight, weight);
        animator.SetLayerWeight(layer, fullBodyLayerWeight);
    }

    internal float CaptureHitHandoffWeight(Animator animator, int fullBodyLayerIndex, float lowerRatio, int hitUpperLayerIndex)
    {
        float upperWeight = fullBodyLayerWeight;
        if (animator != null)
        {
            animator.SetLayerWeight(fullBodyLayerIndex, Mathf.Max(0.0001f, lowerRatio) * fullBodyLayerWeight);
            animator.SetLayerWeight(hitUpperLayerIndex, upperWeight);
        }

        return upperWeight;
    }

    internal bool TryConsumeClearAfterFade(Animator animator, int fullBodyActionParamHash, float visibleFullBodyWeight)
    {
        if (!clearFullBodyActionAfterFade || visibleFullBodyWeight > 0.01f)
        {
            return false;
        }

        if (animator != null)
        {
            animator.SetInteger(fullBodyActionParamHash, 0);
        }

        clearFullBodyActionAfterFade = false;
        return true;
    }

    internal void TickFullBodyLayerWeight(
        Animator animator,
        int fullBodyLayerIndex,
        int currentFrameCount,
        FullBodyActionType activeFullBodyAction,
        float qteExitBlendDuration,
        float fullBodyEntryBlendDuration,
        float knifeFullBodyBlendDuration,
        float deltaTime,
        out bool shouldCheckClearAfterFade)
    {
        shouldCheckClearAfterFade = false;
        if (animator == null)
        {
            return;
        }

        if (waitingForFullBodyStateEntry)
        {
            if (currentFrameCount <= fullBodyEntryRequestFrame)
            {
                return;
            }

            AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(fullBodyLayerIndex);
            if (state.shortNameHash != pendingFullBodyStateHash)
            {
                return;
            }

            waitingForFullBodyStateEntry = false;
            pendingFullBodyStateHash = 0;
            fullBodyEntryRequestFrame = -1;
            fullBodyLayerWeight = 0f;
            targetFullBodyLayerWeight = 1f;
            blendFullBodyLayerWeight = true;
            blendingFullBodyLayerEntry = true;
        }

        if (!blendFullBodyLayerWeight)
        {
            shouldCheckClearAfterFade = true;
            return;
        }

        float blendSeconds;
        if (blendingQTEFullBodyExit)
        {
            blendSeconds = qteExitBlendDuration;
            if (activeFullBodyAction == FullBodyActionType.Hit)
            {
                blendSeconds = 0.28f;
            }
            else if (activeFullBodyAction == FullBodyActionType.ItemPickup)
            {
                blendSeconds = 0.20f;
            }
        }
        else if (blendingFullBodyLayerEntry && MeleeActionKinds.IsWoodenBox(activeFullBodyAction))
        {
            blendSeconds = 0.12f;
        }
        else if (blendingFullBodyLayerEntry && activeFullBodyAction == FullBodyActionType.ItemPickup)
        {
            blendSeconds = 0.08f;
        }
        else if (blendingFullBodyLayerEntry && activeFullBodyAction == FullBodyActionType.WindowDropFall)
        {
            blendSeconds = 0.06f;
        }
        else if (blendingFullBodyLayerEntry)
        {
            blendSeconds = fullBodyEntryBlendDuration;
        }
        else
        {
            blendSeconds = knifeFullBodyBlendDuration;
        }

        float duration = Mathf.Max(0.01f, blendSeconds);
        fullBodyLayerWeight = Mathf.MoveTowards(fullBodyLayerWeight, targetFullBodyLayerWeight, deltaTime / duration);
        animator.SetLayerWeight(fullBodyLayerIndex, fullBodyLayerWeight);
        if (Mathf.Approximately(fullBodyLayerWeight, targetFullBodyLayerWeight))
        {
            blendFullBodyLayerWeight = false;
            blendingFullBodyLayerEntry = false;
            blendingQTEFullBodyExit = false;
            shouldCheckClearAfterFade = true;
        }
    }
}
