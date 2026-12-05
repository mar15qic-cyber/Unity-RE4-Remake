using UnityEngine;

/// <summary>
/// CQBR 步枪原版持枪、瞄准、举枪反向打断与射击枪机子模块。
/// 只读写门面公开/内部访问器，不直接引用其他动画子模块。
/// </summary>
internal sealed class LeonNativeCqbrAimModule
{
    private enum CqbrPose
    {
        None,
        Raise,
        Lower,
        ReverseRaise,
        ReverseLower,
        AimHold,
        Shot,
        LastShot,
        DryFire,
        Carry
    }

    internal const float NativeCqbrShotSeconds = 0.10f;

    private static readonly int[] CqbrPoseHashes =
    {
        0,
        Animator.StringToHash(NativeCqbrPoseName("Raise")),
        Animator.StringToHash(NativeCqbrPoseName("Lower")),
        Animator.StringToHash(NativeCqbrPoseName("ReverseRaise")),
        Animator.StringToHash(NativeCqbrPoseName("ReverseLower")),
        Animator.StringToHash(NativeCqbrPoseName("AimHold")),
        Animator.StringToHash(NativeCqbrPoseName("Shot")),
        Animator.StringToHash(NativeCqbrPoseName("LastShot")),
        Animator.StringToHash(NativeCqbrPoseName("DryFire")),
        Animator.StringToHash("NativeCqbrCarryUpper")
    };

    private readonly LeonAnimatorDriver owner;
    private CqbrPose cqbrPose;
    private float cqbrRequestedProgress;

    public LeonNativeCqbrAimModule(LeonAnimatorDriver owner)
    {
        this.owner = owner;
    }

    internal static string NativeCqbrPoseName(string pose)
    {
        return "NativeCqbr" + pose;
    }

    internal bool CanDriveNativeCqbrAim
    {
        get
        {
            Animator animator = owner.Animator;
            return owner.SupportsNativeCqbr
                && owner.CurrentWeaponType == WeaponType.Rifle
                && !owner.IsCrouchingState
                && !owner.TraversalLandingBasePoseLocked
                && animator.HasState(LeonAnimatorDriver.LayerRifleCrouch, CqbrPoseHashes[(int)CqbrPose.AimHold]);
        }
    }

    internal bool NativeCqbrOwnsAimArms => cqbrPose != CqbrPose.None && cqbrPose != CqbrPose.Carry;

    internal bool IsHoldingAim => cqbrPose == CqbrPose.AimHold;

    internal bool IsFiringOrDryFiring => cqbrPose == CqbrPose.Shot
        || cqbrPose == CqbrPose.LastShot
        || cqbrPose == CqbrPose.DryFire;

    internal bool NativeCqbrBlocksFire => owner.NativeCqbrReloadActive
        || owner.TryReadNativeCqbrReload(out _)
        || (owner.CurrentAimingState && CanDriveNativeCqbrAim && cqbrPose != CqbrPose.AimHold);

    internal float NativeCqbrAimCorrectionWeight
    {
        get
        {
            Animator animator = owner.Animator;
            if (!NativeCqbrOwnsAimArms || animator.GetLayerWeight(LeonAnimatorDriver.LayerFullBodyAction) > 0.02f)
            {
                return 0f;
            }

            float weaponWeight = animator.GetLayerWeight(LeonAnimatorDriver.LayerWeaponAction);
            float aimWeight = 1f;
            if (owner.NativeCqbrReloadActive)
            {
                aimWeight -= weaponWeight;
            }
            else if (weaponWeight > 0.02f)
            {
                return 0f;
            }

            float progress = ReadNativeCqbrProgress();
            switch (cqbrPose)
            {
                case CqbrPose.Raise:
                case CqbrPose.ReverseLower:
                    return aimWeight * Mathf.SmoothStep(0f, 1f, progress);
                case CqbrPose.Lower:
                case CqbrPose.ReverseRaise:
                    return aimWeight * Mathf.SmoothStep(1f, 0f, progress);
                default:
                    return aimWeight;
            }
        }
    }

    internal bool ReadNativeCqbrMechanism(out float progress, out bool last, out bool dry)
    {
        last = cqbrPose == CqbrPose.LastShot;
        dry = cqbrPose == CqbrPose.DryFire;
        progress = 0f;
        if (cqbrPose != CqbrPose.Shot && !last && !dry)
        {
            return false;
        }

        progress = ReadNativeCqbrProgress();
        return true;
    }

    internal void TryPlayDryFire()
    {
        if (owner.CurrentAimingState && CanDriveNativeCqbrAim && cqbrPose == CqbrPose.AimHold)
        {
            PlayNativeCqbrPose(CqbrPose.DryFire);
        }
    }

    internal bool TryPlayShot(bool lastRound)
    {
        if (!owner.CurrentAimingState || !CanDriveNativeCqbrAim)
        {
            return false;
        }

        bool allowPose = cqbrPose == CqbrPose.AimHold || cqbrPose == CqbrPose.Shot || cqbrPose == CqbrPose.LastShot;
        if (!allowPose)
        {
            return false;
        }

        bool reenterShot = cqbrPose != CqbrPose.AimHold;
        CqbrPose pose = CqbrPose.Shot;
        if (lastRound)
        {
            pose = CqbrPose.LastShot;
        }

        PlayNativeCqbrPose(pose, 0f, reenterShot);
        return true;
    }

    internal void Tick()
    {
        if (!CanDriveNativeCqbrAim || owner.ActiveFullBodyAction != FullBodyActionType.None)
        {
            End();
            return;
        }

        Animator animator = owner.Animator;
        if (cqbrPose == CqbrPose.None || cqbrPose == CqbrPose.Carry)
        {
            if (owner.CurrentAimingState)
            {
                PlayNativeCqbrPose(CqbrPose.Raise);
            }
            else if (animator.HasState(LeonAnimatorDriver.LayerRifleCrouch, CqbrPoseHashes[(int)CqbrPose.Carry])
                && (cqbrPose != CqbrPose.Carry
                    || animator.GetLayerWeight(LeonAnimatorDriver.LayerRifleCrouch) < 0.99f
                    || (owner.BlendLongGunCrouchLayer && owner.LongGunCrouchLayerTarget < 0.99f)
                    || animator.GetCurrentAnimatorStateInfo(LeonAnimatorDriver.LayerRifleCrouch).shortNameHash != CqbrPoseHashes[(int)CqbrPose.Carry]))
            {
                // 方向步态只提供位移与身体姿势，双手由当前长枪的持枪片段接管。
                PlayNativeCqbrPose(CqbrPose.Carry);
            }

            return;
        }

        float progress = ReadNativeCqbrProgress();
        bool raising = cqbrPose is CqbrPose.Raise or CqbrPose.ReverseLower;
        bool lowering = cqbrPose is CqbrPose.Lower or CqbrPose.ReverseRaise;
        if (progress < 0.999f)
        {
            if ((raising && !owner.CurrentAimingState) || (lowering && owner.CurrentAimingState))
            {
                ReverseNativeCqbrPose(progress);
            }
            else if (cqbrPose == CqbrPose.AimHold && !owner.CurrentAimingState)
            {
                PlayNativeCqbrPose(CqbrPose.Lower);
            }

            return;
        }

        if (owner.CurrentAimingState && lowering)
        {
            PlayNativeCqbrPose(CqbrPose.Raise);
        }
        else if (owner.CurrentAimingState && cqbrPose != CqbrPose.AimHold)
        {
            PlayNativeCqbrPose(CqbrPose.AimHold);
        }
        else if (!owner.CurrentAimingState && lowering)
        {
            if (!owner.IsNativeCqbrCarrying || !animator.IsInTransition(0))
            {
                End();
            }
        }
        else if (!owner.CurrentAimingState)
        {
            PlayNativeCqbrPose(CqbrPose.Lower);
        }
    }

    internal void End()
    {
        if (cqbrPose == CqbrPose.None)
        {
            return;
        }

        Animator animator = owner.Animator;
        cqbrPose = CqbrPose.None;
        animator.Play(LeonAnimatorDriver.StateHashRifleCrouchEmpty, LeonAnimatorDriver.LayerRifleCrouch, 0f);
        if (!owner.IsCrouchingState || owner.SupportsNativeLongGunCrouch)
        {
            animator.SetLayerWeight(LeonAnimatorDriver.LayerRifleCrouch, 0f);
        }

        owner.SetAimLayerWeight(owner.CompatibilityAimLayerWeight);
    }

    private void ReverseNativeCqbrPose(float progress)
    {
        CqbrPose target = CqbrPose.ReverseRaise;
        switch (cqbrPose)
        {
            case CqbrPose.ReverseRaise:
                target = CqbrPose.Raise;
                break;
            case CqbrPose.Lower:
                target = CqbrPose.ReverseLower;
                break;
            case CqbrPose.ReverseLower:
                target = CqbrPose.Lower;
                break;
        }

        PlayNativeCqbrPose(target, 1f - progress);
    }

    private void PlayNativeCqbrPose(CqbrPose pose, float progress = 0f, bool useCrossfade = false)
    {
        Animator animator = owner.Animator;
        cqbrPose = pose;
        cqbrRequestedProgress = progress;
        owner.ResetLongGunCrouchBlendFlagsForModule();
        animator.SetLayerWeight(LeonAnimatorDriver.LayerAim, 0f);
        animator.SetLayerWeight(LeonAnimatorDriver.LayerRifleCrouch, 1f);
        if (useCrossfade)
        {
            animator.CrossFadeInFixedTime(CqbrPoseHashes[(int)pose], 0.03f, LeonAnimatorDriver.LayerRifleCrouch, progress);
        }
        else
        {
            animator.Play(CqbrPoseHashes[(int)pose], LeonAnimatorDriver.LayerRifleCrouch, progress);
        }
    }

    private float ReadNativeCqbrProgress()
    {
        AnimatorStateInfo state = owner.Animator.GetCurrentAnimatorStateInfo(LeonAnimatorDriver.LayerRifleCrouch);
        if (state.shortNameHash != CqbrPoseHashes[(int)cqbrPose])
        {
            return cqbrRequestedProgress;
        }

        return Mathf.Clamp01(state.normalizedTime);
    }
}
