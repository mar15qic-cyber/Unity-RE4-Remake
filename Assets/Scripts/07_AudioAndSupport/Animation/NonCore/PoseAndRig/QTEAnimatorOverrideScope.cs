using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 只覆盖快速反应事件四个动作片段的运行时作用域。
/// 不修改正式动画控制器资源，结束时恢复原控制器引用。
/// </summary>
public sealed class QTEAnimatorOverrideScope
{
    private Animator animator;
    private RuntimeAnimatorController originalController;
    private AnimatorOverrideController overrideController;
    private bool applied;
    public bool Apply(Animator target, AnimationClip enter, AnimationClip hold, AnimationClip success, AnimationClip failure)
    {
        Clear();
        if (target == null || target.runtimeAnimatorController == null || enter == null || hold == null || success == null || failure == null)
        {
            return false;
        }

        animator = target;
        originalController = target.runtimeAnimatorController;
        var overrides = new List<KeyValuePair<AnimationClip, AnimationClip>>();
        if (originalController is AnimatorOverrideController inherited)
        {
            overrideController = new AnimatorOverrideController(inherited.runtimeAnimatorController);
            inherited.GetOverrides(overrides);
            overrideController.ApplyOverrides(overrides);
        }
        else
        {
            overrideController = new AnimatorOverrideController(originalController);
            overrideController.GetOverrides(overrides);
        }
        bool enterFound = false;
        bool holdFound = false;
        bool successFound = false;
        bool failureFound = false;
        foreach (var pair in overrides)
        {
            AnimationClip original = pair.Key;
            if (original == null)
            {
                continue;
            }

            // name（名称）：保存 string.ToLowerInvariant() 的返回结果，供当前步骤使用。使用位置：作为 QTEAnimatorOverrideScope.IsEnterClip(string) 的参数、作为 QTEAnimatorOverrideScope.IsFailureClip(string) 的参数、作为 QTEAnimatorOverrideScope.IsHoldClip(string) 的参数 等共 4 处。
            // 变体替换四个基础抓取占位片段。枪械动画也有 Start、Hold 和 End 后缀。
            string name = original.name;
            if (!name.Contains("_正面抓取_"))
            {
                continue;
            }
            if (!enterFound && IsEnterClip(name))
            {
                overrideController[original] = enter;
                enterFound = true;
            }
            else if (!holdFound && IsHoldClip(name))
            {
                overrideController[original] = hold;
                holdFound = true;
            }
            else if (!successFound && IsSuccessClip(name))
            {
                overrideController[original] = success;
                successFound = true;
            }
            else if (!failureFound && IsFailureClip(name))
            {
                overrideController[original] = failure;
                failureFound = true;
            }
        }

        if (!enterFound || !holdFound || !successFound || !failureFound)
        {
            Clear();
            return false;
        }

        target.runtimeAnimatorController = overrideController;
        applied = true;
        return true;
    }

    public void Clear()
    {
        if (animator != null && originalController != null && applied)
        {
            animator.runtimeAnimatorController = originalController;
        }

        if (overrideController != null)
        {
            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(overrideController);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(overrideController);
            }
        }
        animator = null;
        originalController = null;
        overrideController = null;
        applied = false;
    }

    private static bool IsEnterClip(string name)
    {
        return name.EndsWith("_进入", System.StringComparison.Ordinal);
    }

    private static bool IsHoldClip(string name)
    {
        return name.EndsWith("_挣扎", System.StringComparison.Ordinal);
    }

    private static bool IsSuccessClip(string name)
    {
        return name.EndsWith("推开_原地驱动", System.StringComparison.Ordinal);
    }

    private static bool IsFailureClip(string name)
    {
        return name.EndsWith("_咬颈_原地驱动", System.StringComparison.Ordinal);
    }
}
