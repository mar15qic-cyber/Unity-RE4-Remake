using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// Runtime Animator helper for LeonR4R.
/// Validates and configures the existing AnimatorController.
/// BlendTree/State setup must be done in Unity Editor (see Docs/Animator控制器配置.md).
/// This script handles runtime parameter assignment and clip overrides.
/// </summary>
public class LeonAnimSetup : MonoBehaviour
{
    [Header("Animation Clips (from PistolAnimsetPro.fbx)")]
    public AnimationClip idle;
    public AnimationClip walkForward;
    public AnimationClip walkBack;
    public AnimationClip walkLeft;
    public AnimationClip walkRight;
    public AnimationClip runForward;
    public AnimationClip runBack;
    public AnimationClip runLeft;
    public AnimationClip runRight;
    public AnimationClip aimIdle;
    public AnimationClip shoot;
    public AnimationClip reload;
    public AnimationClip melee;
    private Animator anim;
    private AnimatorOverrideController overrideController;
    void Start()
    {
        anim = GetComponent<Animator>();
        if (anim == null)
        {
            Debug.LogError("[LeonAnimSetup] No Animator found!");
            return;
        }

        ApplyOverrides();
    }

    /// <summary>
    /// Creates an AnimatorOverrideController so we can swap clips at runtime
    /// without modifying the original controller asset.
    /// </summary>
    void ApplyOverrides()
    {
        if (anim.runtimeAnimatorController == null)
        {
            Debug.LogWarning("[LeonAnimSetup] No AnimatorController assigned!");
            return;
        }

        overrideController = new AnimatorOverrideController(anim.runtimeAnimatorController);
        anim.runtimeAnimatorController = overrideController;
        // Map assigned clips to known animation names
        var overrides = new System.Collections.Generic.List<KeyValuePair<AnimationClip, AnimationClip>>();
        overrideController.GetOverrides(overrides);
        // Try to override clips by name
        if (idle != null)
        {
            OverrideClip("Idle", idle);
        }

        if (walkForward != null)
        {
            OverrideClip("WalkForward", walkForward);
        }

        if (walkBack != null)
        {
            OverrideClip("WalkBack", walkBack);
        }

        if (walkLeft != null)
        {
            OverrideClip("WalkLeft", walkLeft);
        }

        if (walkRight != null)
        {
            OverrideClip("WalkRight", walkRight);
        }

        if (runForward != null)
        {
            OverrideClip("RunForward", runForward);
        }

        if (aimIdle != null)
        {
            OverrideClip("AimIdle", aimIdle);
        }

        if (shoot != null)
        {
            OverrideClip("Shoot", shoot);
        }

        if (reload != null)
        {
            OverrideClip("Reload", reload);
        }

        if (melee != null)
        {
            OverrideClip("Melee", melee);
        }

        Debug.Log($"[LeonAnimSetup] Animator configured with {overrides.Count} clips ready for override.");
    }

    void OverrideClip(string name, AnimationClip clip)
    {
        if (overrideController[name] != null)
        {
            overrideController[name] = clip;
        }
    }
}
