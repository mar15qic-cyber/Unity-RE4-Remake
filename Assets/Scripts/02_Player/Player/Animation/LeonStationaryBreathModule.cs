using UnityEngine;

/// <summary>
/// 站定瞄准呼吸层动画子模块。
/// 管理站定瞄准的呼吸图层、循环相位和相机采样权重。
/// </summary>
internal sealed class LeonStationaryBreathModule
{
    internal const string PistolBreathLayerName = "Stationary Pistol ADS";
    internal const string PistolBreathStateName = "NativePistolStationaryBreath";
    internal const string W870BreathLayerName = "Stationary W870 ADS";
    internal const string W870BreathStateName = "NativeW870StationaryBreath";
    internal const string CqbrBreathLayerName = "Stationary CQBR ADS";
    internal const string CqbrBreathStateName = "NativeCqbrStationaryBreath";
    internal const string SpringfieldBreathLayerName = "Stationary Springfield ADS";
    internal const string SpringfieldBreathStateName = "NativeSpringfieldStationaryBreath";

    private static readonly int PistolBreathState = Animator.StringToHash(PistolBreathStateName);
    private static readonly int W870BreathState = Animator.StringToHash(W870BreathStateName);
    private static readonly int CqbrBreathState = Animator.StringToHash(CqbrBreathStateName);
    private static readonly int SpringfieldBreathState = Animator.StringToHash(SpringfieldBreathStateName);

    private struct StandingBreath
    {
        public bool active;
        public float cameraWeight;
    }

    private readonly LeonAnimatorDriver owner;
    private StandingBreath pistolBreath;
    private StandingBreath w870Breath;
    private StandingBreath cqbrBreath;
    private StandingBreath springfieldBreath;

    public LeonStationaryBreathModule(LeonAnimatorDriver owner)
    {
        this.owner = owner;
    }

    /// <summary>
    /// 供相机读取当前站定瞄准呼吸的归一化相位与权重。
    /// </summary>
    public bool TryReadStandingBreath(out float phase, out float weight)
    {
        phase = 0f;
        weight = 0f;
        WeaponType weapon = owner.CurrentWeaponType;
        string targetLayerName;
        int targetStateHash;
        if (weapon == WeaponType.Shotgun)
        {
            weight = w870Breath.cameraWeight;
            targetLayerName = W870BreathLayerName;
            targetStateHash = W870BreathState;
        }
        else if (weapon == WeaponType.Rifle)
        {
            weight = cqbrBreath.cameraWeight;
            targetLayerName = CqbrBreathLayerName;
            targetStateHash = CqbrBreathState;
        }
        else if (weapon == WeaponType.Pistol)
        {
            weight = pistolBreath.cameraWeight;
            targetLayerName = PistolBreathLayerName;
            targetStateHash = PistolBreathState;
        }
        else if (weapon == WeaponType.SpringfieldM1903)
        {
            weight = springfieldBreath.cameraWeight;
            targetLayerName = SpringfieldBreathLayerName;
            targetStateHash = SpringfieldBreathState;
        }
        else
        {
            return false;
        }

        Animator animator = owner.Animator;
        if (weight <= 0f || animator == null)
        {
            return false;
        }

        int layer = animator.GetLayerIndex(targetLayerName);
        if (layer < 0)
        {
            return false;
        }

        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(layer);
        phase = state.normalizedTime;
        return state.shortNameHash == targetStateHash;
    }

    /// <summary>
    /// 更新站定呼吸，春田和 W870 共用瞄准相位，按当前武器各自控制对应图层。
    /// </summary>
    public void UpdateAll(
        bool pistolHolding,
        bool pistolFiring,
        bool w870Holding,
        bool w870Firing,
        bool cqbrHolding,
        bool cqbrFiring)
    {
        UpdateStationaryGunBreath(PistolBreathLayerName, PistolBreathState, WeaponType.Pistol, pistolHolding, pistolFiring, ref pistolBreath);
        UpdateStationaryGunBreath(W870BreathLayerName, W870BreathState, WeaponType.Shotgun, w870Holding, w870Firing, ref w870Breath);
        UpdateStationaryGunBreath(CqbrBreathLayerName, CqbrBreathState, WeaponType.Rifle, cqbrHolding, cqbrFiring, ref cqbrBreath);
        UpdateStationaryGunBreath(SpringfieldBreathLayerName, SpringfieldBreathState, WeaponType.SpringfieldM1903, w870Holding, w870Firing, ref springfieldBreath);
    }

    private void UpdateStationaryGunBreath(
        string layerName,
        int state,
        WeaponType weapon,
        bool holding,
        bool firing,
        ref StandingBreath breath)
    {
        Animator animator = owner.Animator;
        if (animator == null)
        {
            return;
        }

        int layer = animator.GetLayerIndex(layerName);
        if (layer < 0)
        {
            return;
        }

        ILeonDriverHost host = owner.OwnerHost;
        float weight = animator.GetLayerWeight(layer);
        bool aiming = host != null
            && owner.CurrentWeaponType == weapon
            && host.CurrentState == LeonState.Aiming
            && owner.CurrentAimingState
            && holding
            && owner.ActiveFullBodyAction == FullBodyActionType.None;
        int baseStateHash = animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
        bool isBaseStandingIdle = baseStateHash == LeonAnimatorDriver.NativeIdleState
            || (weapon == WeaponType.Rifle && baseStateHash == LeonAnimatorDriver.NativeCqbrIdleState)
            || (weapon == WeaponType.SpringfieldM1903 && baseStateHash == owner.StateHashBaseIdle);
        bool stationary = aiming
            && host.IsGrounded
            && !host.IsInjured
            && !owner.IsCrouchingState
            && host.MoveInput.sqrMagnitude <= 0.0025f
            && !animator.IsInTransition(0)
            && isBaseStandingIdle;
        bool restart = stationary && weight <= 0f && !breath.active;

        // 开火和泵动接管手臂，站定瞄准继续沿同一呼吸相位前进。
        bool shootingInPlace = breath.active
            && owner.CurrentWeaponType == weapon
            && host != null
            && host.IsAiming
            && host.IsGrounded
            && (host.CurrentState == LeonState.Shooting
                || (host.CurrentState == LeonState.Aiming && (holding || firing)))
            && !host.IsInjured
            && !owner.IsCrouchingState
            && host.MoveInput.sqrMagnitude <= 0.0025f
            && owner.ActiveFullBodyAction == FullBodyActionType.None;
        breath.active = stationary || shootingInPlace;

        float targetCameraWeight = 0f;
        if (breath.active)
        {
            targetCameraWeight = 1f;
        }

        breath.cameraWeight = Mathf.MoveTowards(
            breath.cameraWeight,
            targetCameraWeight,
            Time.deltaTime / AnimationLayerFadeConfig.StationaryBreathBlendSeconds);
        if (restart)
        {
            animator.Play(state, layer, 0f);
        }

        // 移动、放枪、开火或切入全身动作时从当前呼吸姿势平滑淡出，禁止单帧硬切归零。
        bool interrupt = owner.ActiveFullBodyAction != FullBodyActionType.None
            || firing
            || owner.CurrentWeaponType != weapon
            || host == null
            || host.CurrentState is LeonState.Reloading or LeonState.Dead or LeonState.QTE
            || animator.GetLayerWeight(LeonAnimatorDriver.LayerWeaponAction) > 0.01f;
        float targetLayerWeight = 0f;
        if (!interrupt && stationary)
        {
            targetLayerWeight = 1f;
        }

        float next = Mathf.MoveTowards(
            weight,
            targetLayerWeight,
            Time.deltaTime / AnimationLayerFadeConfig.StationaryBreathBlendSeconds);
        if (weight != next)
        {
            animator.SetLayerWeight(layer, next);
        }
    }
}
