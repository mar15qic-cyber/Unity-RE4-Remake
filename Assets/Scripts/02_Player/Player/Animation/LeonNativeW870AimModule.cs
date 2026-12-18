using UnityEngine;

internal enum W870Pose
{
    None,
    Carry,
    EmptyCarry,
    Raise,
    Lower,
    ReverseRaise,
    ReverseLower,
    Aim,
    EmptyAim,
    Shot,
    LastShot,
    Pump,
    DryFire
}

/// <summary>
/// W870 霰弹枪原版持枪、瞄准、开火、泵动相位与退壳表现子模块。
/// 不包含门面总调度方法 UpdateNativeGunPose，也不直接引用其他动画子模块。
/// </summary>
internal sealed class LeonNativeW870AimModule
{
    private static readonly int[] W870PoseHashes = CreateW870PoseHashes();
    private static readonly int[] SpringfieldPoseHashes = CreateSpringfieldPoseHashes();
    private static readonly int[] riotPoseHashes = CreateIndependentPoseHashes("NativeRiotGun");
    private static readonly int[] stingrayPoseHashes = CreateIndependentPoseHashes("NativeStingray");

    private static int[] CreateIndependentPoseHashes(string prefix)
    {
        int[] hashes = new int[(int)W870Pose.DryFire + 1];
        for (int i = 1; i < hashes.Length; i++)
        {
            if (i == (int)W870Pose.Pump)
            {
                continue;
            }
            string poseName = SpringfieldPoseName((W870Pose)i).Substring("NativeSpringfield".Length);
            hashes[i] = Animator.StringToHash(prefix + poseName);
        }
        return hashes;
    }

    private static readonly int riotCrouchCarry = Animator.StringToHash("NativeRiotGunCrouchCarry");
    private static readonly int stingrayCrouchCarry = Animator.StringToHash("NativeStingrayCrouchCarry");

    private int ResolvePoseHash(W870Pose pose)
    {
        if (owner.IsCrouchingState && pose is W870Pose.Carry or W870Pose.EmptyCarry)
        {
            if (owner.CurrentWeaponType == WeaponType.RiotGun)
            {
                return riotCrouchCarry;
            }
            if (owner.CurrentWeaponType == WeaponType.Stingray)
            {
                return stingrayCrouchCarry;
            }
        }
        return ActivePoseHashes[(int)pose];
    }

    private static readonly int W870CrouchEnter = Animator.StringToHash("Rifle Crouch Enter");

    private readonly LeonAnimatorDriver owner;
    private W870Pose w870Pose;
    private bool hasActivePoseWeapon;
    private WeaponType activePoseWeapon;
    private float w870RequestedProgress;
    private bool w870CaseMarkerCrossed;

    public LeonNativeW870AimModule(LeonAnimatorDriver owner)
    {
        this.owner = owner;
    }

    internal static string W870PoseName(W870Pose pose)
    {
        return "NativeW870" + pose;
    }

    internal static string SpringfieldPoseName(W870Pose pose)
    {
        switch (pose)
        {
            case W870Pose.Carry:
            case W870Pose.EmptyCarry:
                return "NativeSpringfieldCarry";
            case W870Pose.Raise:
            case W870Pose.ReverseLower:
                return "NativeSpringfieldRaise";
            case W870Pose.Lower:
            case W870Pose.ReverseRaise:
                return "NativeSpringfieldLower";
            case W870Pose.Aim:
            case W870Pose.EmptyAim:
                return "NativeSpringfieldAim";
            case W870Pose.Shot:
            case W870Pose.LastShot:
                return "NativeSpringfieldShot";
            case W870Pose.Pump:
                return "NativeSpringfieldBolt";
            case W870Pose.DryFire:
                return "NativeSpringfieldDryFire";
            default:
                return string.Empty;
        }
    }

    private int[] ActivePoseHashes
    {
        get
        {
            if (owner.CurrentWeaponType == WeaponType.RiotGun)
            {
                return riotPoseHashes;
            }
            if (owner.CurrentWeaponType == WeaponType.Stingray)
            {
                return stingrayPoseHashes;
            }
            if (owner.CurrentWeaponType == WeaponType.SpringfieldM1903 || (hasActivePoseWeapon && activePoseWeapon == WeaponType.SpringfieldM1903))
            {
                return SpringfieldPoseHashes;
            }

            return W870PoseHashes;
        }
    }

    internal bool SupportsNativeW870Aim
    {
        get
        {
            if (!owner.IsValid)
            {
                return false;
            }

            if (owner.CurrentWeaponType is WeaponType.RiotGun or WeaponType.Stingray)
            {
                return owner.Animator.HasState(LeonAnimatorDriver.LayerRifleCrouch, ActivePoseHashes[(int)W870Pose.Aim]);
            }
            if (owner.CurrentWeaponType == WeaponType.Shotgun)
            {
                return owner.Animator.HasState(LeonAnimatorDriver.LayerRifleCrouch, W870PoseHashes[(int)W870Pose.Aim]);
            }

            if (owner.CurrentWeaponType == WeaponType.SpringfieldM1903)
            {
                return owner.Animator.HasState(LeonAnimatorDriver.LayerRifleCrouch, SpringfieldPoseHashes[(int)W870Pose.Aim]);
            }

            return false;
        }
    }

    internal bool CanDriveNativeW870Aim => SupportsNativeW870Aim
        && (!owner.IsCrouchingState || owner.CurrentWeaponType != WeaponType.Shotgun)
        && !owner.LongGunCrouchLayerExitPending
        && !owner.TraversalLandingBasePoseLocked
        && owner.ActiveFullBodyAction == FullBodyActionType.None;

    internal bool NativeW870OwnsAimArms => w870Pose != W870Pose.None;

    internal bool NativeW870ShotActive => w870Pose is W870Pose.Shot or W870Pose.LastShot;

    internal bool NativeW870FireCycleActive => NativeW870ShotActive || w870Pose == W870Pose.Pump;

    internal bool IsW870AimPose => w870Pose is W870Pose.Aim or W870Pose.EmptyAim;

    internal bool IsDryFiring => w870Pose == W870Pose.DryFire;

    internal bool TryReadSpringfieldBolt(out float progress)
    {
        progress = 0f;
        if (!hasActivePoseWeapon || activePoseWeapon != WeaponType.SpringfieldM1903 || w870Pose != W870Pose.Pump)
        {
            return false;
        }

        progress = ReadNativeW870PoseProgress();
        return true;
    }

    private bool CanRepeatShot => hasActivePoseWeapon && activePoseWeapon is (WeaponType.Stingray or WeaponType.RiotGun)
        && owner.CurrentWeaponType == activePoseWeapon && NativeW870ShotActive;

    internal bool NativeW870BlocksFire => !CanRepeatShot && (NativeW870FireCycleActive
        || (owner.CurrentAimingState && CanDriveNativeW870Aim && !IsW870AimPose));

    internal float NativeW870AimCorrectionWeight
    {
        get
        {
            Animator animator = owner.Animator;
            if (!NativeW870OwnsAimArms || animator.GetLayerWeight(LeonAnimatorDriver.LayerFullBodyAction) > 0.02f)
            {
                return 0f;
            }

            float weight = animator.GetLayerWeight(LeonAnimatorDriver.LayerRifleCrouch)
                * (1f - animator.GetLayerWeight(LeonAnimatorDriver.LayerWeaponAction));
            switch (w870Pose)
            {
                case W870Pose.Carry:
                case W870Pose.EmptyCarry:
                    return 0f;
                case W870Pose.Raise:
                case W870Pose.ReverseLower:
                    return weight * Mathf.SmoothStep(0f, 1f, ReadNativeW870PoseProgress());
                case W870Pose.Lower:
                case W870Pose.ReverseRaise:
                    return weight * Mathf.SmoothStep(1f, 0f, ReadNativeW870PoseProgress());
                default:
                    return weight;
            }
        }
    }

    internal bool TryReadW870ShotPumpPhase(out float phase)
    {
        phase = 0f;
        if (!NativeW870FireCycleActive)
        {
            return false;
        }

        // 0500 / 0510 源帧数分别为 49 与 51，且帧率一致。
        float progress = ReadNativeW870PoseProgress();
        if (w870Pose == W870Pose.Pump)
        {
            phase = 0.49f + 0.51f * progress;
        }
        else
        {
            phase = 0.49f * progress;
        }

        return true;
    }

    internal bool TryPlayShot(bool lastRound)
    {
        if (!CanDriveNativeW870Aim || !owner.CurrentAimingState || (!IsW870AimPose && !CanRepeatShot))
        {
            return false;
        }

        W870Pose pose = W870Pose.Shot;
        if (lastRound)
        {
            pose = W870Pose.LastShot;
        }

        PlayNativeW870Pose(pose);
        return true;
    }

    internal bool TryPlayDryFire()
    {
        if (!CanDriveNativeW870Aim || !owner.CurrentAimingState || !IsW870AimPose)
        {
            return false;
        }

        PlayNativeW870Pose(W870Pose.DryFire);
        return true;
    }

    internal void Tick()
    {
        if (!CanDriveNativeW870Aim)
        {
            End();
            return;
        }

        if (hasActivePoseWeapon && activePoseWeapon != owner.CurrentWeaponType)
        {
            End();
        }

        ILeonDriverHost host = owner.OwnerHost;
        bool empty = host != null && host.GetCurrentAmmo() == 0;
        W870Pose carry = W870Pose.Carry;
        W870Pose hold = W870Pose.Aim;
        if (empty)
        {
            carry = W870Pose.EmptyCarry;
            hold = W870Pose.EmptyAim;
        }

        Animator animator = owner.Animator;
        if (w870Pose is W870Pose.None or W870Pose.Carry or W870Pose.EmptyCarry)
        {
            if (owner.CurrentAimingState)
            {
                PlayNativeW870Pose(W870Pose.Raise);
            }
            else if (w870Pose != carry
                || (animator.GetCurrentAnimatorStateInfo(LeonAnimatorDriver.LayerRifleCrouch).shortNameHash != ResolvePoseHash(carry)
                    && animator.GetNextAnimatorStateInfo(LeonAnimatorDriver.LayerRifleCrouch).shortNameHash != ResolvePoseHash(carry))
                || (owner.BlendLongGunCrouchLayer && owner.LongGunCrouchLayerTarget < 0.99f)
                || (!owner.BlendLongGunCrouchLayer && animator.GetLayerWeight(LeonAnimatorDriver.LayerRifleCrouch) < 0.99f))
            {
                PlayNativeW870Pose(carry);
            }

            return;
        }

        if (IsW870AimPose)
        {
            if (!owner.CurrentAimingState)
            {
                PlayNativeW870Pose(W870Pose.Lower);
            }
            else if (w870Pose != hold)
            {
                PlayNativeW870Pose(hold);
            }

            return;
        }

        float progress = ReadNativeW870PoseProgress();
        if (activePoseWeapon == WeaponType.Shotgun && w870Pose == W870Pose.Pump && !w870CaseMarkerCrossed && progress >= 5f / 51f)
        {
            w870CaseMarkerCrossed = true;
            if (host != null)
            {
                host.PlayShotgunPumpCase();
            }
        }

        bool raising = w870Pose is W870Pose.Raise or W870Pose.ReverseLower;
        bool lowering = w870Pose is W870Pose.Lower or W870Pose.ReverseRaise;
        if (progress < 0.999f)
        {
            if ((raising && !owner.CurrentAimingState) || (lowering && owner.CurrentAimingState))
            {
                ReverseNativeW870Pose(progress);
            }

            return;
        }

        if (NativeW870ShotActive && activePoseWeapon is WeaponType.Shotgun or WeaponType.SpringfieldM1903)
        {
            PlayNativeW870Pose(W870Pose.Pump);
        }
        else if (lowering && !owner.CurrentAimingState)
        {
            PlayNativeW870Pose(carry);
        }
        else if (lowering)
        {
            PlayNativeW870Pose(W870Pose.Raise);
        }
        else if (owner.CurrentAimingState)
        {
            PlayNativeW870Pose(hold);
        }
        else
        {
            PlayNativeW870Pose(W870Pose.Lower);
        }
    }

    internal void End()
    {
        if (!NativeW870OwnsAimArms)
        {
            return;
        }

        ILeonDriverHost host = owner.OwnerHost;
        if (NativeW870FireCycleActive && host != null)
        {
            host.CancelShotgunPumpCase();
        }

        Animator animator = owner.Animator;
        w870Pose = W870Pose.None;
        hasActivePoseWeapon = false;
        bool isCrouchSupportedLongGun = owner.CurrentWeaponType is WeaponType.Shotgun or WeaponType.SpringfieldM1903
            or WeaponType.RiotGun or WeaponType.Stingray;
        if (owner.IsCrouchingState
            && isCrouchSupportedLongGun
            && !owner.SupportsNativeLongGunCrouch
            && animator.HasState(LeonAnimatorDriver.LayerRifleCrouch, W870CrouchEnter))
        {
            animator.CrossFadeInFixedTime(W870CrouchEnter, 0.16f, LeonAnimatorDriver.LayerRifleCrouch, 0f);
        }
        else
        {
            animator.SetLayerWeight(LeonAnimatorDriver.LayerRifleCrouch, 0f);
            animator.Play(LeonAnimatorDriver.StateHashRifleCrouchEmpty, LeonAnimatorDriver.LayerRifleCrouch, 0f);
        }

        owner.SetAimLayerWeight(owner.CompatibilityAimLayerWeight);
    }

    private static int[] CreateW870PoseHashes()
    {
        int[] hashes = new int[(int)W870Pose.DryFire + 1];
        for (int i = 1; i < hashes.Length; i++)
        {
            hashes[i] = Animator.StringToHash(W870PoseName((W870Pose)i));
        }

        return hashes;
    }

    private static int[] CreateSpringfieldPoseHashes()
    {
        int[] hashes = new int[(int)W870Pose.DryFire + 1];
        for (int i = 1; i < hashes.Length; i++)
        {
            hashes[i] = Animator.StringToHash(SpringfieldPoseName((W870Pose)i));
        }

        return hashes;
    }

    private void ReverseNativeW870Pose(float progress)
    {
        W870Pose reverse = W870Pose.ReverseRaise;
        switch (w870Pose)
        {
            case W870Pose.ReverseRaise:
                reverse = W870Pose.Raise;
                break;
            case W870Pose.Lower:
                reverse = W870Pose.ReverseLower;
                break;
            case W870Pose.ReverseLower:
                reverse = W870Pose.Lower;
                break;
        }

        PlayNativeW870Pose(reverse, 1f - progress);
    }

    private void PlayNativeW870Pose(W870Pose pose, float progress = 0f)
    {
        Animator animator = owner.Animator;
        if (!NativeW870OwnsAimArms
            || owner.LongGunCrouchLayerTarget < 0.99f
            || (!owner.BlendLongGunCrouchLayer && animator.GetLayerWeight(LeonAnimatorDriver.LayerRifleCrouch) < 0.99f))
        {
            owner.BlendLongGunCrouchLayerForModule(1f);
        }

        w870Pose = pose;
        hasActivePoseWeapon = true;
        activePoseWeapon = owner.CurrentWeaponType;
        if (pose == W870Pose.Pump)
        {
            w870CaseMarkerCrossed = false;
        }

        w870RequestedProgress = progress;
        animator.SetLayerWeight(LeonAnimatorDriver.LayerAim, 0f);
        int[] poseHashes = ActivePoseHashes;
        if (activePoseWeapon is WeaponType.RiotGun or WeaponType.Stingray)
        {
            // 按秒过渡，避免七秒待机循环把开火和放枪过渡拖长。
            float fade = 0.09f;
            float offset = 0f;
            if (pose is W870Pose.Shot or W870Pose.LastShot)
            {
                fade = 0.035f;
            }
            else if (pose is W870Pose.Carry or W870Pose.EmptyCarry)
            {
                fade = 0.18f;
            }
            else if (pose == W870Pose.ReverseRaise)
            {
                offset = progress * 0.4f;
            }
            else if (pose == W870Pose.ReverseLower)
            {
                offset = progress / 3f;
            }
            animator.CrossFadeInFixedTime(ResolvePoseHash(pose), fade, LeonAnimatorDriver.LayerRifleCrouch, offset);
            return;
        }
        animator.Play(poseHashes[(int)pose], LeonAnimatorDriver.LayerRifleCrouch, progress);
    }

    private float ReadNativeW870PoseProgress()
    {
        AnimatorStateInfo state = owner.Animator.GetCurrentAnimatorStateInfo(LeonAnimatorDriver.LayerRifleCrouch);
        int[] poseHashes = ActivePoseHashes;
        if (state.shortNameHash != poseHashes[(int)w870Pose])
        {
            return w870RequestedProgress;
        }

        return Mathf.Clamp01(state.normalizedTime);
    }
}
