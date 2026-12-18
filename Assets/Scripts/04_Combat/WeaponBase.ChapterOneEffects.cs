using UnityEngine;

/// <summary>WeaponBase：第一章村庄武器枪口火光与抛壳特效扩展。</summary>
public partial class WeaponBase
{
    private Transform nativeCaseJoint;
    private bool resolvedNativeCaseJoint;
    private bool shotgunCasePending;
    private bool springfieldCasePending;
    private int pendingMuzzleFlashes;
    private bool springfieldBoltSoundPending;
    private int springfieldMechanismState;
    private static readonly int SpringfieldShotState = Animator.StringToHash("Aim_Fire");
    private static readonly int SpringfieldBoltCycleState = Animator.StringToHash("Aim_Fire_after");
    private static readonly int SpringfieldIdleState = Animator.StringToHash("Idle_Loop");
    private static readonly int SpringfieldAimState = Animator.StringToHash("Aim_Loop");
    private static readonly int SpringfieldEquipState = Animator.StringToHash("Put_Out");
    private static readonly int SpringfieldReloadStartState = Animator.StringToHash("Reload_Start");
    private static readonly int SpringfieldReloadLoopState = Animator.StringToHash("Reload_Loop");
    private static readonly int SpringfieldReloadEndState = Animator.StringToHash("Reload_End");

    private void PlayChapterOneShotEffects()
    {
        if (muzzlePoint != null)
        {
            pendingMuzzleFlashes++;
            if (controller == null || controller.currentWeapon != data.weaponType
                || controller.AnimRig == null || !controller.AnimRig.isActiveAndEnabled)
            {
                FlushChapterOneMuzzleFlashes();
            }
        }

        switch (data.weaponType)
        {
            case WeaponType.Pistol:
                ChapterOneEffects.PlayCase(ChapterOneEffect.PistolCase, GetNativeCaseJoint(),
                    new Vector3(0f, 0.03f, 0f), new Vector3(0.4932974f, 0.5422038f, -0.6891291f) * 3f,
                    new Vector3(50f, -100f, 0f));
                break;
            case WeaponType.RiotGun:
                shotgunCasePending = true;
                PlayChapterOnePumpCase();
                break;
            case WeaponType.Shotgun:
                shotgunCasePending = true;
                break;
            case WeaponType.SpringfieldM1903:
                springfieldCasePending = true;
                springfieldBoltSoundPending = true;
                PlaySpringfieldMechanismState(SpringfieldShotState, 0f, false);
                break;
            case WeaponType.Stingray:
            case WeaponType.Rifle:
                ChapterOneEffects.PlayCase(ChapterOneEffect.RifleCase, GetNativeCaseJoint(),
                    new Vector3(0f, 0f, -0.03f), new Vector3(0.7005645f, 0.5088375f, -0.5087862f) * 2f,
                    Vector3.zero);
                break;
        }
    }

    internal void FlushChapterOneMuzzleFlashes()
    {
        int count = pendingMuzzleFlashes;
        pendingMuzzleFlashes = 0;
        if (count == 0 || muzzlePoint == null)
        {
            return;
        }

        ChapterOneEffect kind;
        switch (data.weaponType)
        {
            case WeaponType.Pistol:
                kind = ChapterOneEffect.PistolMuzzle;
                break;
            case WeaponType.RiotGun:
            case WeaponType.Shotgun:
                kind = ChapterOneEffect.ShotgunMuzzle;
                break;
            case WeaponType.Stingray:
            case WeaponType.Rifle:
            case WeaponType.SpringfieldM1903:
                kind = ChapterOneEffect.RifleMuzzle;
                break;
            default:
                return;
        }

        for (int index = 0; index < count; index++)
        {
            ChapterOneEffects.PlayMuzzle(kind, muzzlePoint);
        }
    }

    internal void PlayChapterOnePumpCase()
    {
        if (!shotgunCasePending)
        {
            return;
        }
        shotgunCasePending = false;
        ChapterOneEffects.PlayCase(ChapterOneEffect.ShotgunCase, GetNativeCaseJoint(),
            new Vector3(0.01f, -0.03f, 0.03f), new Vector3(0.8375815f, 0.2004322f, 0.229864f) * 2.5f,
            new Vector3(0f, 50f, 0f));
    }

    internal void CancelChapterOnePumpCase()
    {
        shotgunCasePending = false;
    }

    internal void SampleSpringfieldBoltCycle(float progress)
    {
        PlaySpringfieldMechanismState(SpringfieldBoltCycleState, progress, true);

        // 0510 和 0513 都是 78 帧，枪身与人物以同一个相位推进。
        if (springfieldBoltSoundPending && progress >= 5f / 78f)
        {
            springfieldBoltSoundPending = false;
            if (WeaponAudioRef != null)
            {
                WeaponAudioRef.PlayActionMarker(VisualMarker.ReloadMechanism);
            }
        }

        if (springfieldCasePending && progress >= 22f / 78f)
        {
            springfieldCasePending = false;
            ChapterOneEffects.PlayCase(ChapterOneEffect.RifleCase, GetNativeCaseJoint(),
                new Vector3(0f, 0f, -0.03f), new Vector3(0.7005645f, 0.5088375f, -0.5087862f) * 2f,
                Vector3.zero);
        }
    }

    internal void FinishSpringfieldBoltCycle()
    {
        if (springfieldMechanismState == SpringfieldBoltCycleState)
        {
            CancelSpringfieldFireCycle();
        }
    }

    internal void CancelSpringfieldFireCycle()
    {
        springfieldCasePending = false;
        springfieldBoltSoundPending = false;
        SetSpringfieldMechanismAim(false);
    }

    internal void SetSpringfieldMechanismAim(bool aim)
    {
        int state = SpringfieldIdleState;
        if (aim)
        {
            state = SpringfieldAimState;
        }
        if (springfieldMechanismState != state)
        {
            PlaySpringfieldMechanismState(state, 0f, true);
        }
    }

    internal void SampleSpringfieldMechanismAction(WeaponActionType action, W870ReloadStage reloadStage, float progress)
    {
        int state;
        if (action == WeaponActionType.Equip)
        {
            state = SpringfieldEquipState;
        }
        else if (reloadStage == W870ReloadStage.Start)
        {
            state = SpringfieldReloadStartState;
        }
        else if (reloadStage == W870ReloadStage.Loop)
        {
            state = SpringfieldReloadLoopState;
        }
        else if (reloadStage == W870ReloadStage.Finish)
        {
            state = SpringfieldReloadEndState;
        }
        else
        {
            return;
        }

        PlaySpringfieldMechanismState(state, Mathf.Clamp01(progress), true);
    }

    private void PlaySpringfieldMechanismState(int state, float progress, bool applyImmediately)
    {
        if (VisualModel != null && VisualModel.TryGetComponent(out Animator gunAnimator)
            && gunAnimator.isActiveAndEnabled && gunAnimator.HasState(0, state))
        {
            springfieldMechanismState = state;
            gunAnimator.Play(state, 0, progress);
            if (applyImmediately)
            {
                gunAnimator.Update(0f);
            }
        }
    }

    private Transform GetNativeCaseJoint()
    {
        if (!resolvedNativeCaseJoint && VisualModel != null)
        {
            foreach (var joint in VisualModel.GetComponentsInChildren<Transform>(true))
            {
                if (joint.name == "vfx_muzzle2")
                {
                    nativeCaseJoint = joint;
                    break;
                }
            }
            resolvedNativeCaseJoint = true;
        }
        return nativeCaseJoint;
    }

    private void PlayChapterOneSurfaceImpact(RaycastHit hit)
    {
        if (data.weaponType == WeaponType.Knife)
        {
            return;
        }
        SurfaceType surface = FootstepSurface.Resolve(hit);
        if (surface == SurfaceType.Water)
        {
            ChapterOneEffects.TryPlay(ChapterOneEffect.WaterImpact, hit.point, hit.normal);
            return;
        }
        PlayChapterOneImpactBurst(hit);
        var collider = hit.collider;
        var material = collider.sharedMaterial;
        if (material != null && TryPlayHardSurface(material.name, hit))
        {
            return;
        }
        if (TryPlayHardSurface(collider.name, hit)
            || collider.TryGetComponent<Renderer>(out var renderer) && renderer.sharedMaterial != null
            && TryPlayHardSurface(renderer.sharedMaterial.name, hit))
        {
            return;
        }

        ChapterOneEffect effect = ChapterOneEffect.OtherImpact;
        switch (surface)
        {
            case SurfaceType.Concrete:
                effect = ChapterOneEffect.StoneImpact;
                break;
            case SurfaceType.Wood:
                effect = ChapterOneEffect.WoodImpact;
                break;
            case SurfaceType.Grass:
            case SurfaceType.Mud:
            case SurfaceType.Sand:
            case SurfaceType.Snow:
                effect = ChapterOneEffect.DirtImpact;
                break;
        }
        ChapterOneEffects.TryPlay(effect, hit.point + hit.normal * 0.004f, hit.normal);
    }

    private void PlayChapterOneImpactBurst(RaycastHit hit)
    {
        var effect = ChapterOneEffect.HandgunImpactBurst;
        if (data.weaponType == WeaponType.Shotgun || data.weaponType == WeaponType.RiotGun)
        {
            effect = ChapterOneEffect.ShotgunImpactBurst;
        }
        ChapterOneEffects.TryPlay(effect, hit.point, hit.normal);
    }

    private static bool TryPlayHardSurface(string name, RaycastHit hit)
    {
        ChapterOneEffect effect;
        if (name.Contains("metal", System.StringComparison.OrdinalIgnoreCase) || name.Contains("iron", System.StringComparison.OrdinalIgnoreCase) || name.Contains("铁"))
        {
            effect = ChapterOneEffect.MetalImpact;
        }
        else if (name.Contains("glass", System.StringComparison.OrdinalIgnoreCase) || name.Contains("玻璃"))
        {
            effect = ChapterOneEffect.GlassImpact;
        }
        else
        {
            return false;
        }

        ChapterOneEffects.TryPlay(effect, hit.point + hit.normal * 0.004f, hit.normal);
        return true;
    }
}
