using UnityEngine;

public partial class LeonAnimRig
{
    [SerializeField] private WeaponBase nativeCqbrWeapon;
    [SerializeField] private Transform nativeCqbrAimSpine;
    [SerializeField] private Vector3 nativeCqbrAimForward;
    [SerializeField] private WeaponBase nativeW870Weapon;
    [SerializeField] private Vector3 nativeW870AimForward;
    [SerializeField] private WeaponBase nativeSpringfieldWeapon;
    [SerializeField] private Vector3 nativeSpringfieldAimForward;
    [SerializeField] private WeaponBase nativePistolWeapon;
    [SerializeField] private Vector3 nativePistolAimForward;
    [SerializeField] private AnimationClip nativePistolReadyMechanism;
    [SerializeField] private AnimationClip nativePistolEmptyMechanism;
    [SerializeField] private AnimationClip nativePistolEmptyReloadMechanism;
    [SerializeField] private AnimationClip nativePistolTacticalReloadMechanism;
    [SerializeField] private Transform nativePistolIncomingMagazine;
    [SerializeField] private Transform nativePistolOutgoingMagazine;
    [SerializeField] private AnimationClip nativeCqbrShotMechanism;
    [SerializeField] private AnimationClip nativeCqbrLastMechanism;
    [SerializeField] private AnimationClip nativeCqbrDryMechanism;
    [SerializeField] private AnimationClip nativeCqbrEmptyMechanism;
    [SerializeField] private AnimationClip nativeCqbrReloadMechanism;
    [SerializeField] private Transform nativeCqbrBolt;
    [SerializeField] private Transform nativeCqbrMagazine;
    [SerializeField] private Vector3 nativeCqbrOpenBoltPosition;

    private bool nativeCqbrMechanismDirty;
    private bool nativeCqbrReloadSampled;
    private bool nativeCqbrReloadStartedOpen;
    private bool nativeCqbrSpineAdjusted;
    private Quaternion nativeCqbrSpineBeforeAim;
    private Quaternion nativeCqbrSpineAfterAim;
    private float nativeCqbrAimWeight;
    private Transform nativeW870Head;
    private Transform nativeW870Neck;
    private bool nativeW870HeadBindingsRead;
    private Quaternion nativeW870NeckBeforeAim;
    private Quaternion nativeW870NeckAfterAim;
    private bool nativeW870HeadAdjusted;
    private Quaternion nativeW870HeadBeforeAim;
    private Quaternion nativeW870HeadAfterAim;
    private Transform nativeW870SpineMiddle;
    private Transform nativeW870SpineLower;
    private Quaternion nativeW870MiddleBeforeAim;
    private Quaternion nativeW870MiddleAfterAim;
    private Quaternion nativeW870LowerBeforeAim;
    private Quaternion nativeW870LowerAfterAim;
    private bool nativeW870SpineDistributed;
    private WeaponBase nativeAimAppliedWeapon;
    private AnimationClip nativePistolSampledReload;
    private KnifeCombatModule nativeKnifeAim;
    private float nativeKnifePitch;
    private Transform lookPitchNeck;
    private Quaternion lookPitchBefore;
    private Quaternion lookPitchAfter;
    private float lookPitchOffset;
    private bool lookPitchApplied;
    private Transform throwableEarLeft;
    private Transform throwableEarRight;
    private float throwableLookWeight;
    private RE4.ChapterOne.ChapterOneArmAim.Arm springfieldSupportArm;
    private Transform springfieldMiddleBase;
    private readonly Transform[] supportBones = new Transform[3];
    private readonly Quaternion[] supportBefore = new Quaternion[3];
    private readonly Quaternion[] supportAfter = new Quaternion[3];
    private bool supportApplied;

    // 在白盒的 0160 持枪首姿上标定掌面。方向相对模型，避免混合步态带走手腕。
    private static readonly Vector3 supportPalm = new Vector3(-0.013f, 0.015f, 0.420f);
    private static readonly Quaternion supportRotation = Quaternion.AngleAxis(8f, Vector3.forward)
        * new Quaternion(-0.376315f, -0.831004f, -0.392881f, 0.116040f).normalized;

    private void BindSpringfieldSupport(Transform wrist)
    {
        if (wrist == null || wrist.parent == null || wrist.parent.parent == null)
        {
            return;
        }
        springfieldMiddleBase = wrist.Find("arm left finger middle a");
        if (springfieldMiddleBase == null)
        {
            return;
        }
        supportBones[0] = wrist.parent.parent;
        supportBones[1] = wrist.parent;
        supportBones[2] = wrist;
        springfieldSupportArm = new RE4.ChapterOne.ChapterOneArmAim.Arm(wrist);
    }

    private void RestoreSpringfieldSupport()
    {
        if (!supportApplied)
        {
            return;
        }
        for (int i = 0; i < supportBones.Length; i++)
        {
            Transform bone = supportBones[i];
            if (bone != null && bone.localRotation.Equals(supportAfter[i]))
            {
                bone.localRotation = supportBefore[i];
            }
        }
        supportApplied = false;
    }

    // 最终镜头对齐后重新取样，避免转镜、移动层和贴地修正沿用前一姿态的手腕目标。
    internal void RefreshSpringfieldSupportForRender()
    {
        if (!isActiveAndEnabled || controller == null || controller.IsHeldByTrap)
        {
            return;
        }
        RestoreSpringfieldSupport();
        ApplySpringfieldSupport();
    }

    private LeonWeaponHandler longGunHolder;
    private Transform rightIndexContact;
    private WeaponBase mountedLongGun;
    private Quaternion socketRotation;
    private Vector3 socketPosition;
    private Quaternion longGunChestRotation = Quaternion.identity;
    private Transform rightGripPalm;
    private Quaternion lastLongGunAimRotation = Quaternion.identity;

    // 仅调整武器根节点。手腕、手指及两臂保持动画采样结果，换弹和收拔时让副手自由离枪。
    private void FollowAnimatedGrip(WeaponBase weapon)
    {
        if (weapon == null || rightIndexContact == null || springfieldMiddleBase == null)
        {
            return;
        }
        Transform model = weapon.transform;
        if (mountedLongGun != weapon)
        {
            if (mountedLongGun != null)
            {
                mountedLongGun.transform.SetLocalPositionAndRotation(socketPosition, socketRotation);
            }
            lastLongGunAimRotation = Quaternion.identity;
            mountedLongGun = weapon;
            socketRotation = model.localRotation;
            socketPosition = model.localPosition;
            longGunChestRotation = Quaternion.identity;
        }
        Transform socket = model.parent;
        Vector3 index = socket.InverseTransformPoint(rightIndexContact.position);
        Vector3 axis = socket.InverseTransformPoint(springfieldMiddleBase.position) - index;
        LeonWeaponHandler.ReadLongGunGrip(currentWeapon, out Vector3 trigger, out Vector3 support);
        Vector3 rail = support - trigger;
        float weight = 1f - Mathf.Max(anim.GetLayerWeight(LeonAnimatorDriver.LayerFullBodyAction),
            anim.GetLayerWeight(LeonAnimatorDriver.LayerWeaponAction));
        if (axis.sqrMagnitude < 0.025f || axis.sqrMagnitude > 0.30f || isDead)
        {
            weight = 0f;
        }
        Quaternion alignment = Quaternion.FromToRotation(socketRotation * rail, axis);
        Quaternion heldRotation = alignment * socketRotation;
        // 以两手连线为轴校正枪的滚转，保持扳机、护木相对双手的接触位置。
        Vector3 up = socket.InverseTransformDirection(transform.up);
        Vector3 vertical = Vector3.ProjectOnPlane(up, axis);
        if (vertical.sqrMagnitude > 0.08f)
        {
            Vector3 modelUp = Vector3.ProjectOnPlane(heldRotation * Vector3.up, axis);
            float roll = Vector3.SignedAngle(modelUp, vertical, axis);
            heldRotation = Quaternion.AngleAxis(roll, axis) * heldRotation;
        }
        Quaternion target = Quaternion.Slerp(socketRotation, heldRotation, weight);
        Vector3 position = Vector3.Lerp(socketPosition, index - target * trigger, weight);
        if (currentWeapon == WeaponType.RiotGun && !isDead)
        {
            float handWeight = 1f - anim.GetLayerWeight(LeonAnimatorDriver.LayerFullBodyAction);
            position = Vector3.Lerp(socketPosition, index - target * trigger, handWeight);
        }
        bool shotgunReload = currentWeapon == WeaponType.RiotGun
            && (driver.NativeW870ReloadActive || driver.IsNativeW870ReloadPlaying()
                || controller.currentState == LeonState.Reloading);
        if (!isDead && rightGripPalm != null && (driver.IsNativeW870SwitchPlaying() || shotgunReload))
        {
            // 收拔时食指会伸直、左手会离开枪体。用握把处的掌指关节和腕骨标定单手握持。
            Vector3 palmLocal = new Vector3(0.011f, -0.037f, 0.003f);
            Quaternion wristOffset = new Quaternion(-0.36f, 0.59f, 0.408f, 0.597f).normalized;
            if (currentWeapon == WeaponType.Stingray)
            {
                palmLocal = new Vector3(0.014f, -0.033f, -0.036f);
                wristOffset = new Quaternion(0.344f, -0.765f, -0.352f, -0.415f).normalized;
            }
            Quaternion wristRotation = Quaternion.Inverse(socket.rotation) * rightGripPalm.parent.rotation;
            Quaternion singleHand = wristRotation * wristOffset;
            Vector3 palm = socket.InverseTransformPoint(rightGripPalm.position);
            float switchWeight = anim.GetLayerWeight(LeonAnimatorDriver.LayerWeaponAction);
            float bodyWeight = 1f - anim.GetLayerWeight(LeonAnimatorDriver.LayerFullBodyAction);
            float blend = Mathf.SmoothStep(0f, 1f, switchWeight);
            // 左掌靠近护木才参与定向，单手取枪阶段保持手腕滚转。
            Vector3 handSpan = socket.InverseTransformPoint(springfieldMiddleBase.position) - palm;
            Vector3 foreEnd = singleHand * (support - palmLocal);
            float reach = Mathf.InverseLerp(0.13f, 0.27f, handSpan.magnitude);
            float proximity = 1f - Mathf.InverseLerp(0.42f, 0.53f, handSpan.magnitude);
            float approach = Mathf.InverseLerp(0.28f, 0.85f, Vector3.Dot(handSpan.normalized, foreEnd.normalized));
            float supportWeight = Mathf.SmoothStep(0f, 1f, reach * proximity * approach);
            Quaternion supported = Quaternion.FromToRotation(foreEnd, handSpan) * singleHand;
            singleHand = Quaternion.Slerp(singleHand, supported, supportWeight);
            if (shotgunReload)
            {
                // 填弹手移向弹仓时由握把手独立承重，回到护木再交还双手定向。
                singleHand = Quaternion.Slerp(wristRotation * wristOffset, supported, supportWeight * proximity);
            }
            Quaternion rotation = Quaternion.Slerp(heldRotation, singleHand, blend);
            Vector3 grip = Vector3.Lerp(index - rotation * trigger, palm - rotation * palmLocal, blend);
            target = Quaternion.Slerp(socketRotation, rotation, bodyWeight);
            position = Vector3.Lerp(socketPosition, grip, bodyWeight);
        }
        model.SetLocalPositionAndRotation(position, target);
    }

    private WeaponBase ResolveSupportWeapon()
    {
        if (currentWeapon == WeaponType.SpringfieldM1903)
        {
            return nativeSpringfieldWeapon;
        }
        if (currentWeapon != WeaponType.RiotGun && currentWeapon != WeaponType.Stingray)
        {
            return null;
        }
        if (longGunHolder == null && !TryGetComponent(out longGunHolder))
        {
            return null;
        }
        return longGunHolder.GetWeapon(currentWeapon);
    }

    private void ApplySpringfieldSupport()
    {
        if (currentWeapon != WeaponType.SpringfieldM1903)
        {
            return;
        }
        WeaponBase supportWeapon = nativeSpringfieldWeapon;
        if (springfieldSupportArm == null || springfieldMiddleBase == null
            || supportWeapon == null || supportWeapon.VisualModel == null || ikPhase != WeaponIKPhase.Stable
            || isDead || driver == null || driver.IsLightHitPose
            || controller == null || controller.currentState == LeonState.Staggered
            || anim.GetLayerWeight(LeonAnimatorDriver.LayerFullBodyAction) > 0.01f
            || anim.GetLayerWeight(LeonAnimatorDriver.LayerWeaponAction) > 0.01f)
        {
            return;
        }

        float weight = Mathf.SmoothStep(0f, 1f, driver.NativeW870AimCorrectionWeight * 3f);
        // 握持跟随瞄准意图与拉栓事务，避免步态混合时随瞄准层权重一起松手。
        if (controller.IsAiming || driver.NativeW870FireCycleActive)
        {
            weight = 1f;
        }
        Transform model = supportWeapon.VisualModel.transform;
        if (weight <= 0f || !model.gameObject.activeInHierarchy)
        {
            return;
        }

        // 先确定腕角，再由掌面接触点反推腕部目标。保留原片段的手指和肘部弯曲方向。
        Transform wrist = springfieldSupportArm.wrist;
        Vector3 palmOffset = wrist.InverseTransformDirection(springfieldMiddleBase.position - wrist.position) * 0.7f;
        Quaternion orientation = model.rotation * supportRotation;
        Vector3 target = model.TransformPoint(supportPalm) - orientation * palmOffset;
        for (int i = 0; i < supportBones.Length; i++)
        {
            supportBefore[i] = supportBones[i].localRotation;
        }
        springfieldSupportArm.Solve(Vector3.Lerp(wrist.position, target, weight),
            Quaternion.Slerp(wrist.rotation, orientation, weight), -transform.up);
        for (int i = 0; i < supportBones.Length; i++)
        {
            supportAfter[i] = supportBones[i].localRotation;
        }
        supportApplied = true;
    }

    internal void RestoreNativePresentationOffsets()
    {
        RestoreSpringfieldSupport();
        if (lookPitchApplied && lookPitchNeck != null && lookPitchNeck.localRotation.Equals(lookPitchAfter))
        {
            lookPitchNeck.localRotation = lookPitchBefore;
        }
        lookPitchApplied = false;
        if (nativeCqbrSpineAdjusted && nativeCqbrAimSpine.localRotation.Equals(nativeCqbrSpineAfterAim))
        {
            nativeCqbrAimSpine.localRotation = nativeCqbrSpineBeforeAim;
        }
        nativeCqbrSpineAdjusted = false;
        if (nativeW870SpineDistributed)
        {
            if (nativeW870SpineMiddle.localRotation.Equals(nativeW870MiddleAfterAim))
            {
                nativeW870SpineMiddle.localRotation = nativeW870MiddleBeforeAim;
            }
            if (nativeW870SpineLower.localRotation.Equals(nativeW870LowerAfterAim))
            {
                nativeW870SpineLower.localRotation = nativeW870LowerBeforeAim;
            }
            nativeW870SpineDistributed = false;
        }
        if (nativeW870HeadAdjusted && nativeW870Neck != null && nativeW870Neck.localRotation.Equals(nativeW870NeckAfterAim))
        {
            nativeW870Neck.localRotation = nativeW870NeckBeforeAim;
        }
        if (nativeW870HeadAdjusted && nativeW870Head != null && nativeW870Head.localRotation.Equals(nativeW870HeadAfterAim))
        {
            nativeW870Head.localRotation = nativeW870HeadBeforeAim;
        }
        nativeW870HeadAdjusted = false;
    }

    private static readonly int stingrayStandingReload = Animator.StringToHash("StingrayReload");
    private static readonly int stingrayCrouchReload = Animator.StringToHash("StingrayCrouchReload");
    private WeaponBase animatedReloadWeapon;

    private void RestoreStingrayReload()
    {
        if (animatedReloadWeapon != null)
        {
            if (animatedReloadWeapon.WeaponAudioRef != null)
            {
                animatedReloadWeapon.WeaponAudioRef.ResetReloadCues();
            }
            animatedReloadWeapon.RestoreReloadMechanism();
            animatedReloadWeapon = null;
        }
    }

    private static readonly int[] riotMechanismStates = System.Array.ConvertAll(new[]
    {
        "RiotGunReloadStart", "RiotGunReloadLoop", "RiotGunReloadFinish",
        "RiotGunCrouchReloadStart", "RiotGunCrouchReloadLoop", "RiotGunCrouchReloadFinish"
    }, Animator.StringToHash);

    private void UpdateLongGunReload()
    {
        if (currentWeapon is not (WeaponType.Stingray or WeaponType.RiotGun) || isDead || driver == null
            || controller == null || controller.currentState != LeonState.Reloading || anim == null)
        {
            RestoreStingrayReload();
            return;
        }
        int layer = LeonAnimatorDriver.LayerWeaponAction;
        AnimatorStateInfo state = anim.GetCurrentAnimatorStateInfo(layer);
        if (anim.IsInTransition(layer))
        {
            state = anim.GetNextAnimatorStateInfo(layer);
        }
        float progress = Mathf.Clamp01(state.normalizedTime);
        if (currentWeapon == WeaponType.RiotGun)
        {
            int index = System.Array.IndexOf(riotMechanismStates, state.shortNameHash);
            if (index < 0)
            {
                RestoreStingrayReload();
                return;
            }
            // 原枪械三段轨道按 60 帧拼接，最后一帧只用于取消或退出时收回弹壳。
            int stage = index % 3;
            if (stage == 0)
            {
                progress = progress * 80f / 358f;
            }
            else if (stage == 1)
            {
                progress = (81f + progress * 193f) / 358f;
            }
            else
            {
                progress = (275f + progress * 82f) / 358f;
            }
        }
        else if (state.shortNameHash != stingrayStandingReload && state.shortNameHash != stingrayCrouchReload)
        {
            RestoreStingrayReload();
            return;
        }

        WeaponBase weapon = ResolveSupportWeapon();
        if (weapon != animatedReloadWeapon)
        {
            RestoreStingrayReload();
            animatedReloadWeapon = weapon;
        }
        if (animatedReloadWeapon != null)
        {
            // 这里只同步模型，装填仍由动作事务提交。
            animatedReloadWeapon.SampleReloadMechanism(progress);
            if (animatedReloadWeapon.WeaponAudioRef != null)
            {
                animatedReloadWeapon.WeaponAudioRef.SampleReloadCues(currentWeapon, progress);
            }
        }
    }

    private void UpdateNativeGunPresentation()
    {
        UpdateLongGunReload();
        RestoreNativePresentationOffsets();
        if (controller != null && controller.IsHeldByTrap)
        {
            ResetSpringfieldMechanism();
            lookPitchOffset = 0f;
            return;
        }
        if (nativeKnifeAim != null && nativeKnifeAim.ShouldTrackKnifeAimPitch)
        {
            ResetSpringfieldMechanism();
            return;
        }
        nativeKnifePitch = 0f;
        UpdateNativeFirearmPresentation();
        UpdateSpringfieldMechanism();
        ApplySpringfieldSupport();
        UpdateRelaxedLookPitch();
    }

    private void UpdateSpringfieldMechanism()
    {
        if (nativeSpringfieldWeapon == null || nativeSpringfieldWeapon.SpringfieldTriggerContact == null)
        {
            return;
        }

        if (currentWeapon != WeaponType.SpringfieldM1903 || ikPhase != WeaponIKPhase.Stable || isDead || driver == null)
        {
            ResetSpringfieldMechanism();
            if (currentWeapon == WeaponType.SpringfieldM1903 && !isDead && driver != null
                && (ikPhase == WeaponIKPhase.Equip || ikPhase == WeaponIKPhase.Reload)
                && driver.TryReadSpringfieldWeaponAction(out WeaponActionType action, out W870ReloadStage reloadStage, out float progress))
            {
                nativeSpringfieldWeapon.SampleSpringfieldMechanismAction(action, reloadStage, progress);
            }
            else
            {
                nativeSpringfieldWeapon.SetSpringfieldMechanismAim(false);
            }
            return;
        }

        if (driver.TryReadSpringfieldBolt(out float boltProgress))
        {
            nativeSpringfieldWeapon.SampleSpringfieldBoltCycle(boltProgress);
            return;
        }
 
        nativeSpringfieldWeapon.FinishSpringfieldBoltCycle();
        if (!driver.NativeW870ShotActive)
        {
            nativeSpringfieldWeapon.SetSpringfieldMechanismAim(controller != null && controller.IsAiming);
        }
    }
 
    private void ResetSpringfieldMechanism()
    {
        if (nativeSpringfieldWeapon != null)
        {
            nativeSpringfieldWeapon.FinishSpringfieldBoltCycle();
        }
    }
 
    private void UpdateRelaxedLookPitch()
    {
        if (controller == null || controller.playerCamera == null || nativeCqbrAimSpine == null)
        {
            return;
        }
        if (lookPitchNeck == null)
        {
            foreach (Transform bone in nativeCqbrAimSpine.GetComponentsInChildren<Transform>(true))
            {
                if (bone.name == "head neck upper")
                {
                    lookPitchNeck = bone;
                }
                else if (bone.name == "head ear left upper")
                {
                    throwableEarLeft = bone;
                }
                else if (bone.name == "head ear right upper")
                {
                    throwableEarRight = bone;
                }
            }
        }
        if (lookPitchNeck == null)
        {
            return;
        }

        if (UpdateThrowableLook())
        {
            return;
        }
        float targetPitch = 0f;
        bool relaxed = controller.currentState == LeonState.Idle || controller.currentState == LeonState.Walking
            || controller.currentState == LeonState.Running || controller.currentState == LeonState.Sprinting;
        if (!isDead && relaxed && !controller.IsAiming && !controller.IsolateObserveCameraSteering)
        {
            float pitch = Mathf.DeltaAngle(0f, controller.playerCamera.transform.eulerAngles.x);
            targetPitch = Mathf.Clamp(pitch * 0.48f, -29f, 32f);
        }
        lookPitchOffset = Mathf.MoveTowards(lookPitchOffset, targetPitch, 220f * Time.deltaTime);
        if (relaxed && !controller.IsAiming && Mathf.Abs(lookPitchOffset) > 0.01f)
        {
            lookPitchBefore = lookPitchNeck.localRotation;
            lookPitchNeck.rotation = Quaternion.AngleAxis(lookPitchOffset, controller.transform.right) * lookPitchNeck.rotation;
            lookPitchAfter = lookPitchNeck.localRotation;
            lookPitchApplied = true;
        }
    }

    private bool UpdateThrowableLook()
    {
        if (isDead || driver == null || !ProjectileBase.IsThrowable(currentWeapon)
            || controller.IsolateObserveCameraSteering || throwableEarLeft == null || throwableEarRight == null)
        {
            throwableLookWeight = 0f;
            return false;
        }

        float target = 0f;
        if (controller.IsAiming && !controller.IsCrouching)
        {
            target = 1f;
        }
        throwableLookWeight = Mathf.MoveTowards(throwableLookWeight, target, Time.deltaTime * 8f);
        float weight = Mathf.Min(throwableLookWeight, driver.ThrowablePoseWeight);
        if (weight <= 0f)
        {
            return false;
        }

        // 耳间轴给出动画后的实际水平朝向，移动姿态超出颈部范围时由胸椎分担。
        Vector3 across = throwableEarRight.position - throwableEarLeft.position;
        Vector3 facing = Vector3.Cross(across, Vector3.up);
        Vector3 aim = Vector3.ProjectOnPlane(controller.playerCamera.transform.forward, Vector3.up);
        if (facing.sqrMagnitude < 0.0001f || aim.sqrMagnitude < 0.0001f)
        {
            return false;
        }
        float yaw = Mathf.Clamp(Vector3.SignedAngle(facing, aim, Vector3.up), -95f, 95f);
        float chestYaw = yaw - Mathf.Clamp(yaw, -35f, 35f);
        if (Mathf.Abs(chestYaw) > 0.001f)
        {
            nativeCqbrSpineBeforeAim = nativeCqbrAimSpine.localRotation;
            nativeCqbrAimSpine.rotation = Quaternion.AngleAxis(chestYaw * weight, Vector3.up) * nativeCqbrAimSpine.rotation;
            nativeCqbrSpineAfterAim = nativeCqbrAimSpine.localRotation;
            nativeCqbrSpineAdjusted = true;
            yaw -= chestYaw;
        }
        lookPitchBefore = lookPitchNeck.localRotation;
        lookPitchNeck.rotation = Quaternion.AngleAxis(yaw * weight, Vector3.up) * lookPitchNeck.rotation;
        lookPitchAfter = lookPitchNeck.localRotation;
        lookPitchApplied = true;
        lookPitchOffset = 0f;
        return true;
    }

    internal void ApplyKnifeAimAfterPose()
    {
        if (!isDead && nativeKnifeAim != null && nativeKnifeAim.ShouldTrackKnifeAimPitch
            && nativeCqbrAimSpine != null && controller != null && controller.playerCamera != null)
        {
            float pitch;
            if (controller.IsolateObserveCameraSteering)
            {
                pitch = 0f;
            }
            else if (nativeKnifeAim.GuardViewFrame == Time.frameCount)
            {
                pitch = nativeKnifeAim.GuardViewPitch;
            }
            else
            {
                pitch = Mathf.DeltaAngle(0f, controller.playerCamera.transform.eulerAngles.x);
            }

            float targetPitch = Mathf.Clamp(pitch, -45f, 58f);
            if (nativeKnifeAim.IsHoldingGuardPose || nativeKnifeAim.IsThrustAttack)
            {
                nativeKnifePitch = targetPitch;
            }
            else if (!nativeKnifeAim.IsGuardAiming)
            {
                // 快速前刺中途松开防守后，在收招过渡段平滑回正，避免突兀弹直。
                nativeKnifePitch = Mathf.MoveTowards(nativeKnifePitch, 0f, 360f * Time.deltaTime);
            }
            else
            {
                nativeKnifePitch = Mathf.MoveTowards(nativeKnifePitch, targetPitch, 540f * Time.deltaTime);
            }
            nativeCqbrSpineBeforeAim = nativeCqbrAimSpine.localRotation;
            nativeCqbrAimSpine.rotation = Quaternion.AngleAxis(nativeKnifePitch, controller.transform.right)
                * nativeCqbrAimSpine.rotation;
            nativeCqbrSpineAfterAim = nativeCqbrAimSpine.localRotation;
            nativeCqbrSpineAdjusted = true;
        }
    }

    // 镜头构图完成后、蒙皮更新前补偿视线残差，双手随同一上身骨骼运动。
    internal void AlignIronSightForRender(Quaternion viewRotation, float weight)
    {
        if (!isActiveAndEnabled || isDead || !nativeCqbrSpineAdjusted || driver == null
            || driver.NativeW870FireCycleActive || nativeSpringfieldWeapon == null
            || nativeAimAppliedWeapon != nativeSpringfieldWeapon || !controller.IsAiming
            || nativeSpringfieldWeapon.VisualModel == null
            || !nativeSpringfieldWeapon.TryGetAdsPose(WeaponAimStyle.IronSightAds, out Pose sight, out _))
        {
            return;
        }

        Vector3 up = nativeSpringfieldWeapon.VisualModel.transform.up;
        Quaternion current = Quaternion.LookRotation(sight.rotation * Vector3.forward, up);
        Quaternion residual = viewRotation * Quaternion.Inverse(current);
        Quaternion correction = Quaternion.Slerp(Quaternion.identity, residual, weight);
        nativeCqbrAimSpine.rotation = correction * nativeCqbrAimSpine.rotation;
        nativeCqbrSpineAfterAim = nativeCqbrAimSpine.localRotation;
    }

    internal void AlignShoulderFirearmForRender(Quaternion viewRotation)
    {
        if (!isActiveAndEnabled || isDead || controller == null || !controller.IsAiming
            || !nativeCqbrSpineAdjusted || nativeCqbrAimWeight < 0.01f || nativeAimAppliedWeapon == null
            || currentWeapon is not (WeaponType.Pistol or WeaponType.Shotgun or WeaponType.Stingray or WeaponType.RiotGun or WeaponType.Rifle or WeaponType.SpringfieldM1903)
            || controller.currentState is not (LeonState.Aiming or LeonState.Shooting))
        {
            return;
        }
        float weight = Mathf.SmoothStep(0f, 1f, nativeCqbrAimWeight);
        if (currentWeapon == WeaponType.SpringfieldM1903 && driver.NativeW870FireCycleActive && !driver.NativeW870ShotActive)
        {
            return;
        }
        if (currentWeapon == WeaponType.Stingray)
        {
            // 机瞄与光学镜使用同一枪身轴线，镜头位置由最终的瞄具挂点提供。
            Quaternion sightCorrection = viewRotation * Quaternion.Inverse(nativeAimAppliedWeapon.transform.rotation);
            nativeCqbrAimSpine.rotation = Quaternion.Slerp(Quaternion.identity, sightCorrection, weight)
                * nativeCqbrAimSpine.rotation;
            nativeCqbrSpineAfterAim = nativeCqbrAimSpine.localRotation;
            return;
        }
        Vector3 viewForward = viewRotation * Vector3.forward;
        Transform muzzle = nativeAimAppliedWeapon.muzzlePoint;
        if (muzzle == null)
        {
            return;
        }
        Vector3 barrelDirection = muzzle.forward;
        if (currentWeapon == WeaponType.Rifle)
        {
            // CQBR 的枪口节点带有安装旋转，使用已有的胸椎空间枪管标定轴。
            barrelDirection = nativeCqbrAimSpine.TransformDirection(nativeCqbrAimForward).normalized;
        }
        if (Vector3.Dot(barrelDirection, viewForward) < 0.6f)
        {
            return;
        }
        // 取镜头已包含累积反冲的最终方向，让上身与双臂共同补足残差，避免重复叠加镜头反冲。
        Quaternion residual = Quaternion.FromToRotation(barrelDirection, viewForward);
        nativeCqbrAimSpine.rotation = Quaternion.Slerp(Quaternion.identity, residual, weight)
            * nativeCqbrAimSpine.rotation;
        nativeCqbrSpineAfterAim = nativeCqbrAimSpine.localRotation;
    }

    private void UpdateNativeFirearmPresentation()
    {
        WeaponBase weapon = null;
        Vector3 forward = Vector3.zero;
        float targetWeight = 0f;
        if (!isDead && driver != null && currentWeapon == WeaponType.Rifle && nativeCqbrWeapon != null)
        {
            SampleNativeCqbrMechanism();
            weapon = nativeCqbrWeapon;
            forward = nativeCqbrAimForward;
            targetWeight = driver.NativeCqbrAimCorrectionWeight;
        }
        else
        {
            RestoreNativeCqbrReloadMechanism();
            if (!isDead && driver != null && currentWeapon == WeaponType.Shotgun)
            {
                weapon = nativeW870Weapon;
                forward = nativeW870AimForward;
                targetWeight = driver.NativeW870AimCorrectionWeight;
            }
            else if (!isDead && driver != null && currentWeapon is WeaponType.RiotGun or WeaponType.Stingray)
            {
                weapon = ResolveSupportWeapon();
                FollowAnimatedGrip(weapon);
                forward = Vector3.forward;
                targetWeight = driver.NativeW870AimCorrectionWeight;
            }
            else if (!isDead && driver != null && currentWeapon == WeaponType.SpringfieldM1903)
            {
                weapon = nativeSpringfieldWeapon;
                forward = nativeSpringfieldAimForward;
                targetWeight = driver.NativeW870AimCorrectionWeight;
            }
            else if (!isDead && driver != null && currentWeapon == WeaponType.Pistol && nativePistolWeapon != null)
            {
                SampleNativePistolMechanism();
                weapon = nativePistolWeapon;
                forward = nativePistolAimForward;
                targetWeight = driver.NativePistolAimCorrectionWeight;
            }
        }
        if (weapon != nativePistolWeapon || isDead)
        {
            RestoreNativePistolReloadMechanism();
        }
        if (nativeAimAppliedWeapon != weapon)
        {
            nativeAimAppliedWeapon = weapon;
            nativeCqbrAimWeight = 0f;
        }

        nativeCqbrAimWeight = Mathf.MoveTowards(nativeCqbrAimWeight,
            targetWeight, Time.deltaTime / 0.10f);
        if (weapon == null || nativeCqbrAimSpine == null || controller == null || controller.playerCamera == null)
        {
            return;
        }

        var cameraTransform = controller.playerCamera.transform;
        var muzzle = weapon.muzzlePoint;
        if (muzzle == null)
        {
            return;
        }
        Vector3 aimForward = cameraTransform.forward;
        if (controller.CameraController != null && controller.CameraController.gameplayDriver != null)
        {
            aimForward = controller.CameraController.gameplayDriver.CurrentAimWorldForward;
        }
        var aimPoint = cameraTransform.position + aimForward * 100f;
        if (currentWeapon == WeaponType.RiotGun && controller.IsAiming && controller.CameraController != null)
        {
            // 使用实际视口准星的目标，轨道方向没有包含越肩构图产生的偏角。
            aimPoint = controller.CameraController.ResolveAimPoint(weapon.data.range);
            // 俯视脚下时，目标可能就在枪口后方。退回稳定的视线方向，避免水平投影反向。
            Vector3 toTarget = aimPoint - muzzle.position;
            if (Vector3.Dot(toTarget, cameraTransform.forward) < 1.2f)
            {
                aimPoint = cameraTransform.position + cameraTransform.forward * 12f;
            }
        }
        var direction = nativeCqbrAimSpine.TransformDirection(forward);
        if (currentWeapon is WeaponType.RiotGun or WeaponType.Stingray)
        {
            direction = muzzle.forward;
        }
        if (currentWeapon == WeaponType.SpringfieldM1903
            && driver != null
            && driver.NativeW870FireCycleActive
            && weapon.TryGetAdsPose(WeaponAimStyle.IronSightAds, out Pose liveBoltSight, out _))
        {
            // 拉栓动画期间手部会带动枪身相对脊柱侧偏，改用实时枪管轴向对齐相机正前方，
            // 仅保留极轻微的自然拉栓倾角，确保枪身始终指向正前方。
            Vector3 liveBarrelForward = liveBoltSight.rotation * Vector3.forward;
            if (liveBarrelForward.sqrMagnitude > 0.0001f)
            {
                direction = Vector3.Slerp(direction.normalized, liveBarrelForward.normalized, 0.88f);
            }
        }
        Vector3 targetDirection = aimPoint - muzzle.position;
        float steepAim = 0f;
        if (currentWeapon == WeaponType.RiotGun && controller.IsAiming)
        {
            // 高低角沿用散弹枪的视线轴，防止近处地面命中点越过枪口后改变水平朝向。
            steepAim = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.42f, 0.78f, Mathf.Abs(aimForward.y)));
            targetDirection = Vector3.Slerp(targetDirection.normalized, aimForward.normalized, steepAim);
        }
        if (weapon == nativeSpringfieldWeapon && controller.IsAiming && !driver.NativeW870FireCycleActive
            && controller.CameraController != null && controller.CameraController.gameplayDriver != null
            && controller.CameraController.gameplayDriver.IsSpringfieldIronSight
            && weapon.TryGetAdsPose(WeaponAimStyle.IronSightAds, out Pose ironSight, out _))
        {
            direction = ironSight.rotation * Vector3.forward;
            // 镜头最终俯仰还包含构图修正，不能直接拿轨道角度当作画面中心。
            targetDirection = cameraTransform.forward;
        }
        Quaternion correction = ComputeAimCorrectionWithoutRoll(
            direction,
            targetDirection,
            controller.transform.right,
            out Vector3 pitchAxis,
            out float purePitchAngle);
        if (currentWeapon == WeaponType.RiotGun && controller.IsAiming && steepAim < 1f && nativeW870SpineLower != null
            && nativeW870SpineMiddle != null)
        {
            // 近距离按实际胸椎分担比例估算枪口。腰部保持基础姿态，避免俯视时身体整体侧翻。
            Vector3 middle = nativeW870SpineMiddle.position;
            Vector3 upper = nativeCqbrAimSpine.position;
            for (int pass = 0; pass < 4; pass++)
            {
                Quaternion middleTurn = Quaternion.Slerp(Quaternion.identity, correction, 0.22f);
                Vector3 predicted = middle + middleTurn * (upper - middle) + correction * (muzzle.position - upper);
                Vector3 remaining = aimPoint - predicted;
                if (Vector3.Dot(remaining, correction * direction) < 0.15f
                    || Vector3.Dot(remaining, controller.transform.forward) < 0.1f)
                {
                    break;
                }
                Vector3 refined = Vector3.Slerp(remaining.normalized, aimForward.normalized, steepAim);
                correction = ComputeAimCorrectionWithoutRoll(direction, refined, controller.transform.right,
                    out pitchAxis, out purePitchAngle);
            }
        }
        float maxCorrection = 80f;
        if (currentWeapon == WeaponType.RiotGun)
        {
            maxCorrection = 115f;
        }
        correction = Quaternion.RotateTowards(Quaternion.identity, correction, maxCorrection);
        Quaternion appliedCorrection = Quaternion.Slerp(Quaternion.identity, correction, nativeCqbrAimWeight);
        float appliedPitchAngle = purePitchAngle * nativeCqbrAimWeight;
        bool independentLongGun = currentWeapon is WeaponType.RiotGun or WeaponType.Stingray;
        bool stabilizeHead = weapon == nativeW870Weapon || weapon == nativeSpringfieldWeapon || independentLongGun;
        if (stabilizeHead && !independentLongGun && driver.NativeW870ShotActive && controller.IsGrounded && !controller.IsCrouching
            && controller.MoveInput.sqrMagnitude <= .0025f)
        {
            // LeonR4R 的 0500 重绑将枪口俯仰反向。绕横轴翻回上扬，保留水平偏转、双手与护木的相对姿态。
            Vector3 heldAxis = appliedCorrection * direction.normalized;
            Vector3 bore = appliedCorrection * muzzle.forward;
            Vector3 right = Vector3.Cross(Vector3.up, heldAxis).normalized;
            float drop = Vector3.SignedAngle(Vector3.ProjectOnPlane(heldAxis, right),
                Vector3.ProjectOnPlane(bore, right), right);
            if (drop > 0f)
            {
                appliedCorrection = Quaternion.AngleAxis(-2f * drop * nativeCqbrAimWeight, right) * appliedCorrection;
            }
        }
        if (weapon == nativeSpringfieldWeapon
            && weapon.VisualModel != null && controller.IsAiming
            && !driver.NativeW870FireCycleActive)
        {
            // 瞄准回正作用于双臂共同的上身骨骼，保留持枪动画中的掌面接触。
            Vector3 barrel = appliedCorrection * weapon.VisualModel.transform.forward;
            Vector3 gunUp = appliedCorrection * weapon.VisualModel.transform.up;
            float roll = Vector3.SignedAngle(Vector3.ProjectOnPlane(gunUp, barrel),
                Vector3.ProjectOnPlane(Vector3.up, barrel), barrel);
            appliedCorrection = Quaternion.AngleAxis(roll * nativeCqbrAimWeight, barrel) * appliedCorrection;
        }
        if (independentLongGun)
        {
            // 待机与蹲姿由基础步态决定。退出时淡出最后一次瞄准修正，放枪动画不参与反向解算。
            if (controller.IsAiming && nativeCqbrAimWeight > 0f)
            {
                lastLongGunAimRotation = correction;
            }
            float freeWeight = 1f - Mathf.Max(anim.GetLayerWeight(LeonAnimatorDriver.LayerFullBodyAction),
                anim.GetLayerWeight(LeonAnimatorDriver.LayerWeaponAction));
            float sightWeight = Mathf.SmoothStep(0f, 1f, nativeCqbrAimWeight) * freeWeight;
            Quaternion targetRotation = Quaternion.Slerp(Quaternion.identity, lastLongGunAimRotation, sightWeight);
            longGunChestRotation = Quaternion.RotateTowards(longGunChestRotation, targetRotation, 360f * Time.deltaTime);
            appliedCorrection = longGunChestRotation;
        }
        else
        {
            lastLongGunAimRotation = Quaternion.identity;
            longGunChestRotation = Quaternion.identity;
        }
        Quaternion animatedHeadRotation = Quaternion.identity;
        Quaternion animatedNeckRotation = Quaternion.identity;
        if (stabilizeHead)
        {
            if (!nativeW870HeadBindingsRead)
            {
                nativeW870HeadBindingsRead = true;
                var middle = nativeCqbrAimSpine.parent;
                if (middle != null && middle.name == "spine middle" && middle.parent != null && middle.parent.name == "spine lower")
                {
                    nativeW870SpineMiddle = middle;
                    nativeW870SpineLower = middle.parent;
                }
                foreach (Transform bone in nativeCqbrAimSpine.GetComponentsInChildren<Transform>(true))
                {
                    if (bone.name == "head")
                    {
                        nativeW870Head = bone;
                    }
                    else if (bone.name == "head neck upper")
                    {
                        nativeW870Neck = bone;
                    }
                }
            }

            if (nativeW870Neck != null)
            {
                animatedNeckRotation = nativeW870Neck.rotation;
                nativeW870NeckBeforeAim = nativeW870Neck.localRotation;
            }
            if (nativeW870Head != null)
            {
                animatedHeadRotation = nativeW870Head.rotation;
                nativeW870HeadBeforeAim = nativeW870Head.localRotation;
            }
        }

        nativeCqbrSpineBeforeAim = nativeCqbrAimSpine.localRotation;
        Quaternion animatedSpine = nativeCqbrAimSpine.rotation;
        if (stabilizeHead && nativeW870SpineMiddle != null && nativeW870SpineLower != null)
        {
            // 散弹枪本身侧身较深，腰椎保持正直不向左侧折歪，仅由中胸分担少量纯俯仰，避免整身偏左。
            Quaternion animatedMiddle = nativeW870SpineMiddle.rotation;
            nativeW870MiddleBeforeAim = nativeW870SpineMiddle.localRotation;
            nativeW870LowerBeforeAim = nativeW870SpineLower.localRotation;
            Quaternion middlePitch = Quaternion.AngleAxis(appliedPitchAngle * 0.22f, pitchAxis);
            if (independentLongGun)
            {
                // 与 W870 相同，基础步态保留腰椎，中胸只承担少量转动。
                middlePitch = Quaternion.Slerp(Quaternion.identity, appliedCorrection, 0.22f);
            }
            nativeW870SpineMiddle.rotation = middlePitch * animatedMiddle;
            nativeW870LowerAfterAim = nativeW870SpineLower.localRotation;
            nativeW870MiddleAfterAim = nativeW870SpineMiddle.localRotation;
            nativeW870SpineDistributed = true;
        }
        nativeCqbrAimSpine.rotation = appliedCorrection * animatedSpine;
        if (stabilizeHead)
        {
            // 让头颈随脊柱与视线自然向下俯视，仅在极深俯角下做温和领口防穿模收敛，不再锁死 12 度抬头。
            float steepRatio = Mathf.InverseLerp(40f, 80f, Mathf.Abs(appliedPitchAngle));
            float headFollowFraction = Mathf.Lerp(1.0f, 0.88f, steepRatio);
            Quaternion gaze = Quaternion.Slerp(Quaternion.identity, appliedCorrection, headFollowFraction);
            if (nativeW870Neck != null)
            {
                nativeW870Neck.rotation = gaze * animatedNeckRotation;
                nativeW870NeckAfterAim = nativeW870Neck.localRotation;
                nativeW870HeadAdjusted = true;
            }
            if (nativeW870Head != null)
            {
                nativeW870Head.rotation = gaze * animatedHeadRotation;
                nativeW870HeadAfterAim = nativeW870Head.localRotation;
                nativeW870HeadAdjusted = true;
            }
        }
        nativeCqbrSpineAfterAim = nativeCqbrAimSpine.localRotation;
        nativeCqbrSpineAdjusted = true;
    }

    internal static Quaternion ComputeAimCorrectionWithoutRoll(
        Vector3 currentDirection,
        Vector3 targetDirection,
        Vector3 fallbackRight,
        out Vector3 pitchAxis,
        out float purePitchAngle)
    {
        if (currentDirection.sqrMagnitude <= 0.00001f || targetDirection.sqrMagnitude <= 0.00001f)
        {
            pitchAxis = fallbackRight;
            purePitchAngle = 0f;
            return Quaternion.identity;
        }

        Vector3 currentNorm = currentDirection.normalized;
        Vector3 targetNorm = targetDirection.normalized;
        Vector3 flatCurrent = Vector3.ProjectOnPlane(currentNorm, Vector3.up);
        Vector3 flatTarget = Vector3.ProjectOnPlane(targetNorm, Vector3.up);

        Quaternion yawRotation = Quaternion.identity;
        if (flatCurrent.sqrMagnitude > 0.0001f && flatTarget.sqrMagnitude > 0.0001f)
        {
            yawRotation = Quaternion.FromToRotation(flatCurrent.normalized, flatTarget.normalized);
        }

        Vector3 yawAlignedDir = (yawRotation * currentNorm).normalized;
        if (flatTarget.sqrMagnitude > 0.0001f)
        {
            pitchAxis = Vector3.Cross(Vector3.up, flatTarget.normalized);
        }
        else
        {
            pitchAxis = Vector3.Cross(Vector3.up, yawAlignedDir);
        }

        if (pitchAxis.sqrMagnitude <= 0.0001f)
        {
            pitchAxis = fallbackRight;
        }
        else
        {
            pitchAxis.Normalize();
        }

        purePitchAngle = Vector3.SignedAngle(yawAlignedDir, targetNorm, pitchAxis);
        Quaternion pitchRotation = Quaternion.AngleAxis(purePitchAngle, pitchAxis);
        return pitchRotation * yawRotation;
    }

    private void SampleNativePistolMechanism()
    {
        var model = nativePistolWeapon.VisualModel;
        if (model.activeInHierarchy && driver.TryReadNativePistolReload(out float progress))
        {
            var reload = nativePistolTacticalReloadMechanism;
            if (driver.NativePistolEmptyReload)
            {
                reload = nativePistolEmptyReloadMechanism;
            }
            if (reload != null)
            {
                reload.SampleAnimation(model, progress * reload.length);
                ClampMagazineScale(nativePistolIncomingMagazine);
                ClampMagazineScale(nativePistolOutgoingMagazine);
                nativePistolSampledReload = reload;
                return;
            }
        }

        RestoreNativePistolReloadMechanism();
        if (!model.activeInHierarchy)
        {
            return;
        }
        // 开火期间保留动画驱动的套筒。其他状态按当前弹仓保持锁开或闭合。
        if (!driver.NativePistolFireCycleActive)
        {
            var motion = nativePistolReadyMechanism;
            if (nativePistolWeapon.currentAmmo == 0)
            {
                motion = nativePistolEmptyMechanism;
            }
            if (motion != null)
            {
                motion.SampleAnimation(model, 0f);
            }
        }
        // 静置枪体的源片会恢复退下的弹匣节点，播放换弹之外只显示枪内弹匣。
        if (nativePistolIncomingMagazine != null)
        {
            nativePistolIncomingMagazine.localScale = Vector3.one;
        }
        if (nativePistolOutgoingMagazine != null)
        {
            nativePistolOutgoingMagazine.localScale = Vector3.one * 0.001f;
        }
    }

    private void RestoreNativePistolReloadMechanism()
    {
        if (nativePistolSampledReload == null)
        {
            return;
        }
        if (nativePistolWeapon != null && nativePistolWeapon.VisualModel != null)
        {
            nativePistolSampledReload.SampleAnimation(nativePistolWeapon.VisualModel, nativePistolSampledReload.length);
            ClampMagazineScale(nativePistolIncomingMagazine);
            ClampMagazineScale(nativePistolOutgoingMagazine);
        }
        nativePistolSampledReload = null;
    }

    private static void ClampMagazineScale(Transform magazine)
    {
        if (magazine != null)
        {
            magazine.localScale = Vector3.Min(Vector3.one,
                Vector3.Max(Vector3.one * 0.001f, magazine.localScale));
        }
    }

    [Tooltip("CQBR 原版持枪时的枪体静置片段，与角色的专用持枪姿势配对。")]
    [SerializeField] private AnimationClip nativeCqbrCarryMechanism;
    private Transform cqbrMechanismRoot;
    private Pose cqbrCarryRootPose;
    private Pose cqbrAimRootPose;

    private void PositionNativeCqbrOnBack()
    {
        if (nativeCqbrAimSpine == null || nativeCqbrWeapon == null || nativeCqbrWeapon.data == null)
        {
            return;
        }
        var mount = nativeCqbrWeapon.data.stowedRootInSpine;
        var model = nativeCqbrAimSpine.Find("CQBR Native Back");
        if (model == null || mount.rotation.Equals(default(Quaternion)))
        {
            return;
        }
        var gun = model.Find("wp4402_Skeleton/root/_00");
        if (gun != null)
        {
            Quaternion rotation = nativeCqbrAimSpine.rotation * mount.rotation;
            model.rotation = rotation * Quaternion.Inverse(gun.rotation) * model.rotation;
            model.position += nativeCqbrAimSpine.TransformPoint(mount.position) - gun.position;
        }
    }

    private void SampleNativeCqbrMechanism()
    {
        var model = nativeCqbrWeapon.VisualModel;
        if (cqbrMechanismRoot == null && nativeCqbrCarryMechanism != null && nativeCqbrBolt != null)
        {
            cqbrMechanismRoot = nativeCqbrBolt.parent;
            // 原作持枪与瞄准各有一套枪体根骨位姿。读取静置帧后只混合枪体，不牵引手腕。
            nativeCqbrCarryMechanism.SampleAnimation(model, 0f);
            cqbrCarryRootPose = new Pose(cqbrMechanismRoot.localPosition, cqbrMechanismRoot.localRotation);
            nativeCqbrShotMechanism.SampleAnimation(model, 0f);
            cqbrAimRootPose = new Pose(cqbrMechanismRoot.localPosition, cqbrMechanismRoot.localRotation);
        }
        if (nativeCqbrReloadMechanism != null && driver.NativeCqbrReloadActive
            && driver.TryReadNativeCqbrReload(out float reloadProgress))
        {
            if (!nativeCqbrReloadSampled)
            {
                nativeCqbrReloadStartedOpen = nativeCqbrWeapon.currentAmmo == 0;
            }
            nativeCqbrReloadMechanism.SampleAnimation(model, reloadProgress * nativeCqbrReloadMechanism.length);
            // FBX 插值会越过隐藏缩放下界。限制弹匣比例以免中途镜像。
            ClampMagazineScale(nativeCqbrMagazine);
            if (nativeCqbrReloadStartedOpen && reloadProgress < LeonAnimatorDriver.NativeCqbrBoltReleaseTime)
            {
                nativeCqbrBolt.localPosition = nativeCqbrOpenBoltPosition;
            }
            nativeCqbrReloadSampled = true;
            nativeCqbrMechanismDirty = true;
            return;
        }
        RestoreNativeCqbrReloadMechanism();
        if (driver.ReadNativeCqbrMechanism(out float progress, out bool last, out bool dry))
        {
            var motion = nativeCqbrShotMechanism;
            if (last)
            {
                motion = nativeCqbrLastMechanism;
            }
            if (dry)
            {
                motion = nativeCqbrDryMechanism;
            }
            float time = RE4.ChapterOne.ChapterOneRootActor.RifleRecoilSourceFrame(progress * 30f) / motion.frameRate;
            if (dry)
            {
                time = progress * motion.length;
            }
            motion.SampleAnimation(model, time);
            nativeCqbrMechanismDirty = true;
            return;
        }
        else if (nativeCqbrWeapon.currentAmmo == 0)
        {
            nativeCqbrEmptyMechanism.SampleAnimation(model, 0f);
            nativeCqbrMechanismDirty = true;
        }
        else if (nativeCqbrMechanismDirty)
        {
            nativeCqbrShotMechanism.SampleAnimation(model, 0f);
            nativeCqbrMechanismDirty = false;
        }
        if (cqbrMechanismRoot != null)
        {
            float aim = driver.NativeCqbrAimCorrectionWeight;
            cqbrMechanismRoot.SetLocalPositionAndRotation(
                Vector3.Lerp(cqbrCarryRootPose.position, cqbrAimRootPose.position, aim),
                Quaternion.Slerp(cqbrCarryRootPose.rotation, cqbrAimRootPose.rotation, aim));

        }
    }

    private void RestoreNativeCqbrReloadMechanism()
    {
        if (!nativeCqbrReloadSampled)
        {
            return;
        }
        nativeCqbrReloadSampled = false;
        nativeCqbrReloadStartedOpen = false;
        if (nativeCqbrWeapon == null || nativeCqbrWeapon.VisualModel == null)
        {
            return;
        }
        nativeCqbrReloadMechanism.SampleAnimation(nativeCqbrWeapon.VisualModel, nativeCqbrReloadMechanism.length);
        if (nativeCqbrWeapon.currentAmmo == 0 && nativeCqbrBolt != null)
        {
            nativeCqbrBolt.localPosition = nativeCqbrOpenBoltPosition;
        }
    }
}
