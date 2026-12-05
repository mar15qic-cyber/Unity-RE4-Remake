using UnityEngine;

internal enum PistolAimPose
{
    None,
    Raise,
    Lower,
    ReverseRaise,
    ReverseLower,
    Hold,
    Shot,
    LastShot,
    DryFire
}

/// <summary>
/// 手枪原版站立瞄准与射击手臂姿态子模块。
/// 管理手枪举枪、放枪、反向打断、射击与空仓击锤姿态，不直接驱动其他武器模块或呼吸模块。
/// </summary>
internal sealed class LeonNativePistolAimModule
{
    private static readonly int[] PistolAimHashes = CreatePistolAimHashes();

    private readonly LeonAnimatorDriver owner;
    private float nextPistolShotTime;
    private PistolAimPose pistolAimPose;
    private float pistolAimRequestedProgress;
    private bool pistolAimFadingOut;

    public LeonNativePistolAimModule(LeonAnimatorDriver owner)
    {
        this.owner = owner;
    }

    internal static string PistolAimStateName(PistolAimPose pose)
    {
        return "NativePistolAim" + pose;
    }

    internal bool UsesNativePistolAim
    {
        get
        {
            Animator animator = owner.Animator;
            return owner.IsValid
                && owner.CurrentWeaponType == WeaponType.Pistol
                && !owner.IsCrouchingState
                && !owner.TraversalLandingBasePoseLocked
                && owner.ActiveFullBodyAction == FullBodyActionType.None
                && animator.HasState(LeonAnimatorDriver.LayerRifleCrouch, PistolAimHashes[(int)PistolAimPose.Hold]);
        }
    }

    internal bool NativePistolOwnsAimArms => pistolAimPose != PistolAimPose.None;

    internal bool IsHoldingAim => pistolAimPose == PistolAimPose.Hold;

    internal bool NativePistolFireCycleActive => pistolAimPose is PistolAimPose.Shot or PistolAimPose.LastShot or PistolAimPose.DryFire;

    private bool NativePistolAimReady => pistolAimPose == PistolAimPose.Hold || NativePistolFireCycleActive;

    private bool PistolShotRecovering => pistolAimPose is PistolAimPose.Shot or PistolAimPose.LastShot;

    private bool CanStartPistolShot => pistolAimPose == PistolAimPose.Hold
        || (PistolShotRecovering && Time.time >= nextPistolShotTime);

    internal bool NativePistolBlocksFire => owner.CurrentAimingState && UsesNativePistolAim && !CanStartPistolShot;

    internal bool CanShowAimReticle => !UsesNativePistolAim || NativePistolAimReady;

    internal float NativePistolAimCorrectionWeight
    {
        get
        {
            Animator animator = owner.Animator;
            if (!NativePistolOwnsAimArms || pistolAimFadingOut || animator.GetLayerWeight(LeonAnimatorDriver.LayerFullBodyAction) > 0.02f)
            {
                return 0f;
            }

            float weight = animator.GetLayerWeight(LeonAnimatorDriver.LayerRifleCrouch)
                * (1f - animator.GetLayerWeight(LeonAnimatorDriver.LayerWeaponAction));
            switch (pistolAimPose)
            {
                case PistolAimPose.Raise:
                case PistolAimPose.ReverseLower:
                    return weight * Mathf.SmoothStep(0f, 1f, ReadNativePistolAimProgress());
                case PistolAimPose.Lower:
                case PistolAimPose.ReverseRaise:
                    return weight * Mathf.SmoothStep(1f, 0f, ReadNativePistolAimProgress());
                default:
                    return weight;
            }
        }
    }

    internal bool TryPlayShot(bool lastRound)
    {
        if (!owner.CurrentAimingState || !UsesNativePistolAim || !CanStartPistolShot)
        {
            return false;
        }

        PistolAimPose pose = PistolAimPose.Shot;
        if (lastRound)
        {
            pose = PistolAimPose.LastShot;
        }

        ILeonDriverHost host = owner.OwnerHost;
        float fireInterval = 0f;
        if (host != null)
        {
            fireInterval = host.GetPistolFireInterval();
        }

        nextPistolShotTime = Time.time + fireInterval;
        PlayNativePistolAim(pose);
        return true;
    }

    internal bool TryPlayDryFire()
    {
        if (!owner.CurrentAimingState || !UsesNativePistolAim || !CanStartPistolShot)
        {
            return false;
        }

        PlayNativePistolAim(PistolAimPose.DryFire);
        return true;
    }

    internal void Tick()
    {
        if (!UsesNativePistolAim)
        {
            End();
            return;
        }

        if (pistolAimFadingOut)
        {
            if (owner.CurrentAimingState)
            {
                pistolAimFadingOut = false;
                owner.BlendLongGunCrouchLayerForModule(1f);
                ReverseNativePistolAim(1f);
            }
            else if (!owner.BlendLongGunCrouchLayer)
            {
                End();
            }

            return;
        }

        if (!NativePistolOwnsAimArms)
        {
            if (owner.CurrentAimingState)
            {
                owner.BlendLongGunCrouchLayerForModule(1f);
                PlayNativePistolAim(PistolAimPose.Raise);
            }

            return;
        }

        if (pistolAimPose == PistolAimPose.Hold)
        {
            if (!owner.CurrentAimingState)
            {
                PlayNativePistolAim(PistolAimPose.Lower);
            }

            return;
        }

        float progress = ReadNativePistolAimProgress();
        if (PistolShotRecovering && !owner.CurrentAimingState && Time.time >= nextPistolShotTime)
        {
            PlayNativePistolAim(PistolAimPose.Lower);
            return;
        }

        bool raising = pistolAimPose is PistolAimPose.Raise or PistolAimPose.ReverseLower;
        bool lowering = pistolAimPose is PistolAimPose.Lower or PistolAimPose.ReverseRaise;
        if (progress < 0.999f)
        {
            if ((raising && !owner.CurrentAimingState) || (lowering && owner.CurrentAimingState))
            {
                ReverseNativePistolAim(progress);
            }

            return;
        }

        if (owner.CurrentAimingState)
        {
            PlayNativePistolAim(PistolAimPose.Hold);
        }
        else if (lowering)
        {
            pistolAimFadingOut = true;
            owner.BlendLongGunCrouchLayerForModule(0f);
        }
        else
        {
            PlayNativePistolAim(PistolAimPose.Lower);
        }
    }

    internal void End()
    {
        if (!NativePistolOwnsAimArms)
        {
            return;
        }

        Animator animator = owner.Animator;
        pistolAimPose = PistolAimPose.None;
        pistolAimFadingOut = false;
        owner.StopLongGunCrouchLayerBlendForModule();
        animator.SetLayerWeight(LeonAnimatorDriver.LayerRifleCrouch, 0f);
        animator.Play(LeonAnimatorDriver.StateHashRifleCrouchEmpty, LeonAnimatorDriver.LayerRifleCrouch, 0f);
        owner.SetAimLayerWeight(owner.CompatibilityAimLayerWeight);
    }

    private static int[] CreatePistolAimHashes()
    {
        int[] hashes = new int[(int)PistolAimPose.DryFire + 1];
        for (int index = 1; index < hashes.Length; index++)
        {
            hashes[index] = Animator.StringToHash(PistolAimStateName((PistolAimPose)index));
        }

        return hashes;
    }

    private void ReverseNativePistolAim(float progress)
    {
        PistolAimPose pose = PistolAimPose.ReverseRaise;
        switch (pistolAimPose)
        {
            case PistolAimPose.ReverseRaise:
                pose = PistolAimPose.Raise;
                break;
            case PistolAimPose.Lower:
                pose = PistolAimPose.ReverseLower;
                break;
            case PistolAimPose.ReverseLower:
                pose = PistolAimPose.Lower;
                break;
        }

        PlayNativePistolAim(pose, 1f - progress);
    }

    private void PlayNativePistolAim(PistolAimPose pose, float progress = 0f)
    {
        Animator animator = owner.Animator;
        pistolAimPose = pose;
        pistolAimRequestedProgress = progress;
        animator.SetLayerWeight(LeonAnimatorDriver.LayerAim, 0f);
        animator.Play(PistolAimHashes[(int)pose], LeonAnimatorDriver.LayerRifleCrouch, progress);
    }

    private float ReadNativePistolAimProgress()
    {
        AnimatorStateInfo state = owner.Animator.GetCurrentAnimatorStateInfo(LeonAnimatorDriver.LayerRifleCrouch);
        if (state.shortNameHash != PistolAimHashes[(int)pistolAimPose])
        {
            return pistolAimRequestedProgress;
        }

        return Mathf.Clamp01(state.normalizedTime);
    }
}
