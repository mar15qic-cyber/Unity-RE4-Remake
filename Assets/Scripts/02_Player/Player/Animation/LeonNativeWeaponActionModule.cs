using System;
using UnityEngine;

internal enum W870ReloadStage
{
    None,
    Start,
    Loop,
    Finish,
    EmptyFinish
}

/// <summary>
/// 武器动作层（LayerWeaponAction）原版换弹与收拔枪动作编码及状态查询子模块。
/// 统一托管手枪、W870 与 CQBR 的动作参数路由、阶段读写及原版淡入淡出判断，不直接引用其他动画子模块。
/// </summary>
internal sealed class LeonNativeWeaponActionModule
{
    internal const int PistolHolsterAction = 18;
    internal const int PistolEquipAction = 19;
    internal const string PistolHolsterState = "NativePistolHolster";
    internal const string PistolEquipState = "NativePistolEquip";
    internal const int PistolDrawFrames = LeonWeaponAnimationFrameConfig.PistolDrawFrames;
    internal const int PistolHolsterFrames = LeonWeaponAnimationFrameConfig.PistolHolsterFrames;
    internal const int PistolDrawContactFrame = LeonWeaponAnimationFrameConfig.PistolDrawContactFrame;
    internal const int PistolRevealFrame = LeonWeaponAnimationFrameConfig.PistolRevealFrame;
    internal const int PistolStowFrame = LeonWeaponAnimationFrameConfig.PistolStowFrame;

    private const int FirstNativePistolReload = 20;
    internal const int PistolReloadFrames = LeonWeaponAnimationFrameConfig.PistolReloadFrames;
    internal const int PistolMagazineCommitFrame = LeonWeaponAnimationFrameConfig.PistolMagazineCommitFrame;
    internal const int PistolEmptyMagazineDetachFrame = LeonWeaponAnimationFrameConfig.PistolEmptyMagazineDetachFrame;
    internal const int PistolTacticalMagazineDetachFrame = LeonWeaponAnimationFrameConfig.PistolTacticalMagazineDetachFrame;
    internal const int PistolSlideReleaseFrame = LeonWeaponAnimationFrameConfig.PistolSlideReleaseFrame;

    private const int W870StandingReloadAction = 8;
    private const int W870CrouchReloadAction = 12;
    private const int W870ReloadStages = 4;
    internal const int W870HolsterAction = 16;
    internal const int W870EquipAction = 17;
    internal const string W870HolsterName = "NativeW870Holster";
    internal const string W870EquipName = "NativeW870Equip";
    internal const string HolsterSourceWeapon = "HolsterSourceWeapon";
    internal const int W870DrawFrames = LeonWeaponAnimationFrameConfig.W870DrawFrames;
    internal const int W870HolsterFrames = LeonWeaponAnimationFrameConfig.W870HolsterFrames;
    internal const int W870RevealFrame = LeonWeaponAnimationFrameConfig.W870RevealFrame;
    internal const int W870GripFrame = LeonWeaponAnimationFrameConfig.W870GripFrame;
    internal const int W870StowFrame = LeonWeaponAnimationFrameConfig.W870StowFrame;

    internal const string NativeCqbrStandingReload = "NativeCqbrReload";
    internal const string NativeCqbrCrouchReload = "NativeCqbrCrouchReload";
    internal const int NativeCqbrStandingReloadAction = 6;
    internal const int NativeCqbrCrouchReloadAction = 7;
    internal const int NativeCqbrReloadFrames = LeonWeaponAnimationFrameConfig.CqbrReloadFrames;
    internal const float NativeCqbrMagazineDetachTime = LeonWeaponAnimationFrameConfig.CqbrMagazineDetachNormalized;
    internal const float NativeCqbrMagazineCommitTime = LeonWeaponAnimationFrameConfig.CqbrMagazineCommitNormalized;
    internal const float NativeCqbrBoltReleaseTime = LeonWeaponAnimationFrameConfig.CqbrBoltReleaseNormalized;
    internal const float NativeReloadEnterBlendSeconds = AnimationLayerFadeConfig.NativeReloadEnterSeconds;
    internal const float NativeReloadExitBlendSeconds = AnimationLayerFadeConfig.NativeReloadExitSeconds;

    private static readonly int PistolHolsterHash = Animator.StringToHash(PistolHolsterState);
    private static readonly int PistolEquipHash = Animator.StringToHash(PistolEquipState);
    private static readonly int[] PistolReloadHashes =
    {
        Animator.StringToHash(PistolReloadStateName(false, false)),
        Animator.StringToHash(PistolReloadStateName(true, false)),
        Animator.StringToHash(PistolReloadStateName(false, true)),
        Animator.StringToHash(PistolReloadStateName(true, true))
    };

    private static readonly int[] W870ReloadHashes = CreateW870ReloadHashes();
    private static readonly int W870HolsterHash = Animator.StringToHash(W870HolsterName);
    private static readonly int W870EquipHash = Animator.StringToHash(W870EquipName);
    internal static readonly int HolsterSourceWeaponHash = Animator.StringToHash(HolsterSourceWeapon);

    private static readonly int CqbrStandingReloadHash = Animator.StringToHash(NativeCqbrStandingReload);
    private static readonly int CqbrCrouchReloadHash = Animator.StringToHash(NativeCqbrCrouchReload);

    private readonly LeonAnimatorDriver owner;

    public LeonNativeWeaponActionModule(LeonAnimatorDriver owner)
    {
        this.owner = owner;
    }

    internal static string PistolReloadStateName(bool empty, bool crouched)
    {
        string name = "NativePistol";
        if (crouched)
        {
            name += "Crouch";
        }

        if (empty)
        {
            return name + "EmptyReload";
        }

        return name + "TacticalReload";
    }

    internal static int PistolReloadAction(bool empty, bool crouched)
    {
        int action = FirstNativePistolReload;
        if (crouched)
        {
            action += 2;
        }

        if (empty)
        {
            action++;
        }

        return action;
    }

    internal static string W870ReloadStateName(W870ReloadStage stage, bool crouched)
    {
        if (crouched)
        {
            return "NativeW870CrouchReload" + stage;
        }

        return "NativeW870Reload" + stage;
    }

    internal static int W870ReloadAction(W870ReloadStage stage, bool crouched)
    {
        int first = W870StandingReloadAction;
        if (crouched)
        {
            first = W870CrouchReloadAction;
        }

        return first + (int)stage - 1;
    }

    internal bool SupportsNativePistolSwitch
    {
        get
        {
            Animator animator = owner.Animator;
            return owner.IsValid
                && animator.HasState(LeonAnimatorDriver.LayerWeaponAction, PistolEquipHash)
                && animator.HasState(LeonAnimatorDriver.LayerWeaponAction, PistolHolsterHash);
        }
    }

    internal bool NativePistolHolsterActive => owner.IsValid
        && owner.Animator.GetInteger(LeonAnimatorDriver.ParamHashWeaponAction) == PistolHolsterAction;

    internal bool NativePistolEquipActive => owner.IsValid
        && owner.Animator.GetInteger(LeonAnimatorDriver.ParamHashWeaponAction) == PistolEquipAction;

    private int NativePistolReloadIndex
    {
        get
        {
            if (!owner.IsValid)
            {
                return -1;
            }

            int index = owner.Animator.GetInteger(LeonAnimatorDriver.ParamHashWeaponAction) - FirstNativePistolReload;
            if (index < 0 || index >= PistolReloadHashes.Length)
            {
                return -1;
            }

            return index;
        }
    }

    internal bool NativePistolReloadActive => NativePistolReloadIndex >= 0;

    internal bool NativePistolEmptyReload => NativePistolReloadIndex is 1 or 3;

    internal W870ReloadStage W870Stage
    {
        get
        {
            if (!owner.IsValid)
            {
                return W870ReloadStage.None;
            }

            int action = owner.Animator.GetInteger(LeonAnimatorDriver.ParamHashWeaponAction) - W870StandingReloadAction;
            if (action < 0 || action >= W870ReloadHashes.Length)
            {
                return W870ReloadStage.None;
            }

            return (W870ReloadStage)(action % W870ReloadStages + 1);
        }
    }

    internal bool NativeW870ReloadActive => W870Stage != W870ReloadStage.None;

    internal bool HasNativeW870SwitchStates
    {
        get
        {
            Animator animator = owner.Animator;
            return animator.HasState(LeonAnimatorDriver.LayerWeaponAction, W870EquipHash)
                && animator.HasState(LeonAnimatorDriver.LayerWeaponAction, W870HolsterHash);
        }
    }

    internal bool SupportsNativeW870Switch => owner.IsValid && HasNativeW870SwitchStates;

    private bool NativeW870SwitchActive => owner.IsValid
        && owner.Animator.GetInteger(LeonAnimatorDriver.ParamHashWeaponAction) is W870HolsterAction or W870EquipAction;

    internal bool NativeCqbrReloadActive => owner.IsValid
        && owner.Animator.GetInteger(LeonAnimatorDriver.ParamHashWeaponAction) is NativeCqbrStandingReloadAction or NativeCqbrCrouchReloadAction;

    internal bool UsesNativeReloadLayerFade => NativeCqbrReloadActive || NativeW870ReloadActive || NativePistolReloadActive;

    // 动作命令会比状态退出回调早清除一帧。换弹退出前继续保持当前的基础步相。
    internal bool PreservesNativeReloadGait => UsesNativeReloadLayerFade
        || TryReadNativeCqbrReload(out _)
        || IsNativeW870ReloadPlaying()
        || IsNativePistolReloadPlaying();

    internal bool UsesWeaponEquipLayerFade
    {
        get
        {
            if (NativePistolEquipActive)
            {
                return true;
            }

            if (!owner.IsValid)
            {
                return false;
            }

            int actionParam = owner.Animator.GetInteger(LeonAnimatorDriver.ParamHashWeaponAction);
            return actionParam == W870EquipAction
                || (actionParam == (int)WeaponActionType.Equip && SupportsNativeW870Switch);
        }
    }

    internal bool UsesNativeWeaponLayerFade => UsesNativeReloadLayerFade
        || NativeW870SwitchActive
        || NativePistolHolsterActive
        || UsesWeaponEquipLayerFade
        || (owner.SupportsNativeCqbr
            && owner.CurrentWeaponType == WeaponType.Rifle
            && owner.Animator.GetInteger(LeonAnimatorDriver.ParamHashWeaponAction) == (int)WeaponActionType.Holster);

    internal bool IsNativePistolSwitchPlaying()
    {
        if (!owner.IsValid)
        {
            return false;
        }

        Animator animator = owner.Animator;
        int current = animator.GetCurrentAnimatorStateInfo(LeonAnimatorDriver.LayerWeaponAction).shortNameHash;
        int next = animator.GetNextAnimatorStateInfo(LeonAnimatorDriver.LayerWeaponAction).shortNameHash;
        return current == PistolEquipHash || current == PistolHolsterHash || next == PistolEquipHash || next == PistolHolsterHash;
    }

    internal bool IsNativePistolReloadPlaying()
    {
        if (!owner.IsValid)
        {
            return false;
        }

        Animator animator = owner.Animator;
        int current = animator.GetCurrentAnimatorStateInfo(LeonAnimatorDriver.LayerWeaponAction).shortNameHash;
        int next = animator.GetNextAnimatorStateInfo(LeonAnimatorDriver.LayerWeaponAction).shortNameHash;
        return Array.IndexOf(PistolReloadHashes, current) >= 0 || Array.IndexOf(PistolReloadHashes, next) >= 0;
    }

    internal bool TryReadNativePistolReload(out float progress)
    {
        progress = 0f;
        int index = NativePistolReloadIndex;
        if (index < 0)
        {
            return false;
        }

        Animator animator = owner.Animator;
        int hash = PistolReloadHashes[index];
        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(LeonAnimatorDriver.LayerWeaponAction);
        if (state.shortNameHash != hash)
        {
            state = animator.GetNextAnimatorStateInfo(LeonAnimatorDriver.LayerWeaponAction);
            if (state.shortNameHash != hash)
            {
                return false;
            }
        }

        progress = Mathf.Clamp01(state.normalizedTime);
        return true;
    }

    internal bool IsNativeW870SwitchPlaying()
    {
        if (!owner.IsValid)
        {
            return false;
        }

        Animator animator = owner.Animator;
        int current = animator.GetCurrentAnimatorStateInfo(LeonAnimatorDriver.LayerWeaponAction).shortNameHash;
        int next = animator.GetNextAnimatorStateInfo(LeonAnimatorDriver.LayerWeaponAction).shortNameHash;
        return current == W870EquipHash || current == W870HolsterHash || next == W870EquipHash || next == W870HolsterHash;
    }

    internal bool IsNativeW870ReloadPlaying()
    {
        if (!owner.IsValid)
        {
            return false;
        }

        Animator animator = owner.Animator;
        return Array.IndexOf(W870ReloadHashes, animator.GetCurrentAnimatorStateInfo(LeonAnimatorDriver.LayerWeaponAction).shortNameHash) >= 0
            || Array.IndexOf(W870ReloadHashes, animator.GetNextAnimatorStateInfo(LeonAnimatorDriver.LayerWeaponAction).shortNameHash) >= 0;
    }

    internal void AdvanceNativeW870Reload(W870ReloadStage stage)
    {
        Animator animator = owner.Animator;
        bool crouched = animator.GetInteger(LeonAnimatorDriver.ParamHashWeaponAction) >= W870CrouchReloadAction;
        animator.SetInteger(LeonAnimatorDriver.ParamHashWeaponAction, W870ReloadAction(stage, crouched));
    }

    internal bool TryReadNativeCqbrReload(out float progress)
    {
        progress = 0f;
        if (!owner.IsValid)
        {
            return false;
        }

        Animator animator = owner.Animator;
        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(LeonAnimatorDriver.LayerWeaponAction);
        if (state.shortNameHash != CqbrStandingReloadHash && state.shortNameHash != CqbrCrouchReloadHash)
        {
            state = animator.GetNextAnimatorStateInfo(LeonAnimatorDriver.LayerWeaponAction);
            if (state.shortNameHash != CqbrStandingReloadHash && state.shortNameHash != CqbrCrouchReloadHash)
            {
                return false;
            }
        }

        progress = Mathf.Clamp01(state.normalizedTime);
        return true;
    }

    internal int ResolveWeaponActionParameter(WeaponActionType action)
    {
        WeaponType weapon = owner.CurrentWeaponType;
        if (weapon == WeaponType.Pistol && action == WeaponActionType.Reload)
        {
            return ResolvePistolReloadAction();
        }

        if (weapon == WeaponType.Pistol && SupportsNativePistolSwitch)
        {
            if (action == WeaponActionType.Holster)
            {
                return PistolHolsterAction;
            }

            if (action == WeaponActionType.Equip)
            {
                return PistolEquipAction;
            }
        }

        if (weapon == WeaponType.Shotgun)
        {
            if (action == WeaponActionType.Reload)
            {
                return ResolveW870ReloadAction();
            }

            if (SupportsNativeW870Switch)
            {
                if (action == WeaponActionType.Holster)
                {
                    return W870HolsterAction;
                }

                if (action == WeaponActionType.Equip)
                {
                    return W870EquipAction;
                }
            }
        }

        Animator animator = owner.Animator;
        if (action == WeaponActionType.Reload && weapon == WeaponType.Rifle && owner.SupportsNativeCqbr)
        {
            if (owner.IsCrouchingState && animator.HasState(LeonAnimatorDriver.LayerWeaponAction, CqbrCrouchReloadHash))
            {
                return NativeCqbrCrouchReloadAction;
            }

            if (!owner.IsCrouchingState && animator.HasState(LeonAnimatorDriver.LayerWeaponAction, CqbrStandingReloadHash))
            {
                return NativeCqbrStandingReloadAction;
            }
        }

        return (int)action;
    }

    private int ResolvePistolReloadAction()
    {
        ILeonDriverHost host = owner.OwnerHost;
        bool empty = host != null && host.GetCurrentAmmo() == 0;
        int action = PistolReloadAction(empty, owner.IsCrouchingState);
        if (owner.Animator.HasState(LeonAnimatorDriver.LayerWeaponAction, PistolReloadHashes[action - FirstNativePistolReload]))
        {
            return action;
        }

        return (int)WeaponActionType.Reload;
    }

    private int ResolveW870ReloadAction()
    {
        int action = W870ReloadAction(W870ReloadStage.Start, owner.IsCrouchingState);
        if (owner.Animator.HasState(LeonAnimatorDriver.LayerWeaponAction, W870ReloadHashes[action - W870StandingReloadAction]))
        {
            return action;
        }

        return (int)WeaponActionType.Reload;
    }

    private static int[] CreateW870ReloadHashes()
    {
        int[] hashes = new int[2 * W870ReloadStages];
        for (int stance = 0; stance < 2; stance++)
        {
            for (int stage = 1; stage <= W870ReloadStages; stage++)
            {
                hashes[stance * W870ReloadStages + stage - 1] =
                    Animator.StringToHash(W870ReloadStateName((W870ReloadStage)stage, stance == 1));
            }
        }

        return hashes;
    }
}
