using System;
using UnityEngine;

/// <summary>
/// 原版基础层步态（标准起停循环、8 向移动、基础跑急转与侧倾、蹲起衔接、待机变体、脚步相位与锁脚窗口）子模块。
/// 由 LeonAnimatorDriver 门面单向调度，不直接引用其他动画子模块。
/// </summary>
internal sealed class LeonNativeGaitModule
{
    private enum NativePace
    {
        Walk,
        Jog,
        Sprint,
        Crouch,
        HurtWalk,
        HurtJog,
        ForwardLeft,
        StrafeLeft,
        BackLeft,
        Backstep,
        BackRight,
        StrafeRight,
        ForwardRight,
        AimForward,
        AimForwardLeft,
        AimStrafeLeft,
        AimBackLeft,
        AimBackstep,
        AimBackRight,
        AimStrafeRight,
        AimForwardRight,
        HurtForwardLeft,
        HurtStrafeLeft,
        HurtBackLeft,
        HurtBackstep,
        HurtBackRight,
        HurtStrafeRight,
        HurtForwardRight
    }

    private enum NativePhase
    {
        Idle,
        Start,
        Loop,
        Stop,
        Stance,
        Turn
    }

    private enum NativeStance
    {
        Down,
        Up,
        MovingDown,
        MovingUpLeft,
        MovingUpRight
    }

    internal const string NativeIdleName = "NativePistolIdle";
    internal const string NativeCrouchIdleName = "NativePistolCrouchIdle";
    internal const string NativeHurtIdleName = "NativePistolHurtIdle";
    internal const string NativeCqbrIdleName = "NativeCqbrIdle";
    internal const string NativeCqbrHurtIdleName = "NativeCqbrHurtIdle";
    internal const string NativeKnifeIdleName = "NativeKnifeIdle";

    internal static readonly int NativeIdleState = Animator.StringToHash(NativeIdleName);
    private static readonly int NativeCrouchIdleState = Animator.StringToHash(NativeCrouchIdleName);
    internal static readonly int NativeHurtIdleState = Animator.StringToHash(NativeHurtIdleName);
    internal static readonly int NativeCqbrIdleState = Animator.StringToHash(NativeCqbrIdleName);
    private static readonly int NativeCqbrHurtIdleState = Animator.StringToHash(NativeCqbrHurtIdleName);
    internal static readonly int NativeKnifeIdleState = Animator.StringToHash(NativeKnifeIdleName);
    private static readonly int NativeLegacyMove = Animator.StringToHash("MovementLoop");
    private static readonly int NativeLegacyCrouch = Animator.StringToHash("CrouchMovement");

    internal static readonly (string name, string start, string loop, string stop, int startExit,
        int loopEntry, int loopFrames, int stopExit, float commonPhase)[] NativeGaits =
    {
        ("Walk", "LeonMove_0400", "LeonMove_0403_GaitCycle", "LeonMove_0406", 29, 42, 63, 21, 0f),
        ("Jog", "LeonMove_0500", "LeonMove_0520_GaitCycle", "LeonMove_0540", 22, 25, 47, 42, 41f / 47f),
        ("Sprint", "LeonMove_0700", "LeonMove_0720_GaitCycle", "LeonMove_0740", 28, 22, 34, 54, 0f),
        ("Crouch", "LeonMove_1400", "LeonMove_1403_GaitCycle", "LeonMove_1406", 45, 47, 64, 15, 0f),
        ("HurtWalk", "LeonHurt_0400", "LeonHurt_0403_GaitCycle", "LeonHurt_0406", 35, 2, 59, 52, 14f / 59f),
        ("HurtJog", "LeonHurt_0500", "LeonHurt_0520_GaitCycle", "LeonHurt_0540", 24, 22, 47, 95, 40f / 47f)
    };

    internal const string BasicRunLeanParameter = "NativeRunLean";
    internal static readonly int BasicRunLeanHash = Animator.StringToHash(BasicRunLeanParameter);

    // 帧数为转身片段结束帧，以及接回 0520 时的同脚相位。
    internal static readonly (string clip, int exitFrame, int loopEntry)[] BasicRunTurns =
    {
        ("LeonMove_0530", 56, 1),
        ("LeonMove_0532", 60, 1),
        ("LeonMove_0534", 60, 25),
        ("LeonMove_0536", 60, 25)
    };

    private static readonly int[,] BasicRunTurnStates = BuildBasicRunTurnHashes();
    private static readonly int[] BasicRunLoopStates =
    {
        Animator.StringToHash("NativePistolBasicRunLoop"),
        Animator.StringToHash("NativeCqbrBasicRunLoop"),
        Animator.StringToHash("NativeKnifeBasicRunLoop")
    };

    internal static int PrimaryBasicRunLoopState => BasicRunLoopStates[0];

    private const float WalkReverseBrakeSeconds = 0.08f;

    // 循环帧和锁脚窗口来自原版标记。镜像片段交换左右脚窗口。
    private static readonly (string name, int startExit, int loopEntry, int loopFrames, int stopExit,
        int leftContact, int rightContact, int contactFrames)[] DirectionalGaits =
    {
        ("ForwardLeft", 43, 37, 67, 67, 21, 55, 20),
        ("StrafeLeft", 35, 31, 65, 67, 16, 50, 20),
        ("BackLeft", 39, 30, 65, 67, 50, 20, 20),
        ("Backstep", 41, 31, 65, 67, 20, 53, 20),
        ("BackRight", 39, 30, 65, 67, 20, 50, 20),
        ("StrafeRight", 36, 33, 65, 63, 23, 53, 20),
        ("ForwardRight", 43, 37, 67, 67, 55, 21, 20),
        ("AimForward", 27, 35, 70, 55, 23, 56, 20),
        ("AimForwardLeft", 27, 35, 70, 55, 23, 58, 20),
        ("AimStrafeLeft", 34, 22, 70, 50, 42, 8, 20),
        ("AimBackLeft", 25, 0, 70, 67, 52, 21, 20),
        ("AimBackstep", 31, 19, 70, 67, 42, 5, 20),
        ("AimBackRight", 25, 0, 70, 67, 21, 52, 20),
        ("AimStrafeRight", 31, 34, 70, 45, 20, 55, 20),
        ("AimForwardRight", 27, 35, 70, 55, 58, 23, 20),
        ("HurtForwardLeft", 32, 35, 63, 65, 17, 52, 15),
        ("HurtStrafeLeft", 38, 33, 70, 62, 22, 56, 15),
        ("HurtBackLeft", 39, 29, 66, 72, 50, 14, 15),
        ("HurtBackstep", 49, 34, 69, 72, 19, 53, 15),
        ("HurtBackRight", 39, 29, 66, 72, 14, 50, 15),
        ("HurtStrafeRight", 49, 28, 66, 69, 17, 42, 15),
        ("HurtForwardRight", 32, 35, 63, 65, 52, 17, 15)
    };

    private static readonly int[,] DirectionalStates = BuildDirectionalHashes();

    internal static readonly (string state, string clip, int exitFrame, int loopEntry)[] NativeStances =
    {
        ("NativePistolCrouchDown", "LeonMove_0169", 56, -1),
        ("NativePistolCrouchUp", "LeonMove_1169", 56, -1),
        ("NativePistolCrouchMovingDown", "LeonMove_0543", 79, 53),
        ("NativePistolCrouchMovingUpLeft", "LeonMove_1500", 59, 4),
        ("NativePistolCrouchMovingUpRight", "LeonMove_1510", 64, 30)
    };

    private static readonly int[] NativeStanceStates = BuildNativeStanceHashes();
    private static readonly int[,] NativeGaitStates = BuildNativeGaitHashes();
    private static readonly int[,] NativeCqbrStates = BuildNativeGaitHashes("NativeCqbr");
    private static readonly int[,] NativeKnifeStates = BuildNativeGaitHashes("NativeKnife");

    // 接触区间来自重绑循环中脚尖落地至抬离的归一化相位。
    private static readonly (float left, float right, float leftDuration, float rightDuration)[] NativeFootPhases =
    {
        (0.445f, 0.95f, 0.505f, 0.505f),
        (0.345f, 0.86f, 0.32f, 0.32f),
        (0.515f, 0.99f, 0.285f, 0.285f),
        (0.515f, 0.01f, 0.46f, 0.46f),
        (0.59f, 0.132f, 0.625f, 0.59f),
        (0.25f, 0.765f, 0.495f, 0.385f)
    };

    internal static readonly string[] NativeIdleVariationNames =
    {
        "NativeIdleLookA",
        "NativeIdleLookB",
        "NativeIdleLookD",
        "NativeIdleBreath",
        "NativeIdleLookC",
        "NativeIdleBrush",
        "NativeIdleSway"
    };

    private static readonly int[] NativeIdleVariationStates = Array.ConvertAll(NativeIdleVariationNames, Animator.StringToHash);
    private static readonly int[] NativeLongGunCrouchStates = BuildLongGunCrouchHashes();

    internal const float NativeCqbrRevealTime = (float)RE4.ChapterOne.ChapterOneRootActor.RifleDrawVisibleFrame / RE4.ChapterOne.ChapterOneRootActor.RifleDrawFrames;
    internal const float NativeCqbrGripTime = (float)RE4.ChapterOne.ChapterOneRootActor.RifleGripReadyFrame / RE4.ChapterOne.ChapterOneRootActor.RifleDrawFrames;

    private readonly LeonAnimatorDriver owner;
    private bool basicGaitActive;
    private float walkReverseRemaining;
    private Vector3 runTurnHeading;
    private bool previousRunForward;
    private bool basicRunRequested;
    private int runTurnIndex;
    private float basicRunLean;
    private int footstepLoopStateHash;
    private float previousFootstepLoopPhase;
    private bool hasFootstepLoopSample;

    private bool ownsNativeGait;
    private bool holdsNativeInjuryDuringKnifeAction;
    private int requestedNativeState;
    private NativePace nativePace;
    private NativePhase nativePhase;
    private float nativeResumeLoopPhase;
    private NativeStance nativeStance;
    private bool nativeCrouching;
    private WeaponType nativeGaitWeaponType;
    private bool nativeInjuryPoseActive;
    private bool nativeCqbrCarry;
    private bool nativeKnifeGait;
    private bool nativeStanceHasInput;
    private float idleVariationWait;
    private int idleVariationIndex = -1;
    private float continuousIdleTime;
    private readonly System.Random idleRandom = new System.Random();
    private int playingIdleVariation;

    public LeonNativeGaitModule(LeonAnimatorDriver owner)
    {
        this.owner = owner;
    }

    internal Vector3 NativeGaitDirection { get; private set; }

    internal bool NativeInjuryPoseActive => nativeInjuryPoseActive;

    internal bool IsKnifeCarrySuppressedByGait => ownsNativeGait && nativeKnifeGait;

    internal bool CanUseBasicGait
    {
        get
        {
            Animator animator = owner.Animator;
            return CanUseNativeGait(false, false)
                && animator.HasState(0, BasicRunLoopStates[BasicRunTurnRow])
                && animator.HasState(0, BasicRunTurnStates[BasicRunTurnRow, 0]);
        }
    }

    internal bool IsBasicGaitActive => ownsNativeGait && basicGaitActive;

    internal bool IsBasicWalkBraking => IsBasicGaitActive && walkReverseRemaining > 0f;

    internal bool IsBasicRunTurning => IsBasicGaitActive && nativePhase == NativePhase.Turn;

    internal bool IsBasicRunning => IsBasicGaitActive && (basicRunRequested
        || (nativePace == NativePace.Jog && nativePhase != NativePhase.Idle));

    internal bool IsNativeDirectionalMoving => ownsNativeGait && IsDirectionalPace(nativePace) && nativePhase != NativePhase.Idle;

    internal bool IsNativeGaitMoving => ownsNativeGait && nativePhase != NativePhase.Idle;

    internal bool IsNativeJogging => ownsNativeGait
        && (nativePace == NativePace.Jog || nativePace == NativePace.HurtJog)
        && (nativePhase == NativePhase.Start || nativePhase == NativePhase.Loop);

    internal bool IsNativeSprintStopping => ownsNativeGait && nativePhase == NativePhase.Stop && nativePace == NativePace.Sprint;

    private bool IsNativeCrouchRising => ownsNativeGait && !owner.IsCrouchingState
        && (nativeCrouching || nativePhase == NativePhase.Stance);

    internal bool IsRisingForFirearm => IsNativeCrouchRising
        || (owner.IsValid && !owner.IsCrouchingState
            && owner.Animator.GetCurrentAnimatorStateInfo(0).shortNameHash == NativeLegacyCrouch);

    internal bool SupportsNativeCrouch => owner.IsValid && owner.Animator.HasState(0, NativeCrouchIdleState);

    internal bool SupportsNativeInjury => owner.IsValid && owner.Animator.HasState(0, NativeHurtIdleState);

    internal bool SupportsNativeCqbr => owner.IsValid && owner.Animator.HasState(0, NativeCqbrIdleState);

    internal bool SupportsNativeKnifeGait => owner.IsValid && owner.Animator.HasState(0, NativeKnifeIdleState);

    internal bool IsNativeCqbrCarrying => ownsNativeGait && nativeCqbrCarry;

    internal bool IsNativeW870Carrying => ownsNativeGait && owner.SupportsNativeW870Aim;

    internal bool IsNativePistolCarrying => ownsNativeGait && owner.CurrentWeaponType == WeaponType.Pistol;

    internal bool SupportsNativeLongGunCrouch => owner.IsValid
        && LeonAnimatorDriver.IsLongGunWeapon(owner.CurrentWeaponType)
        && owner.Animator.HasState(0, Animator.StringToHash(NativeLongGunCrouchPrefix + "CrouchIdle"));

    internal bool OwnsNativeLoopFootsteps
    {
        get
        {
            if (!ownsNativeGait || nativePhase != NativePhase.Loop || !owner.IsValid)
            {
                return false;
            }

            Animator animator = owner.Animator;
            AnimatorStateInfo current = animator.GetCurrentAnimatorStateInfo(0);
            if (TryGetLoopPace(current.shortNameHash, out _))
            {
                return true;
            }

            if (animator.IsInTransition(0))
            {
                AnimatorStateInfo next = animator.GetNextAnimatorStateInfo(0);
                if (TryGetLoopPace(next.shortNameHash, out _))
                {
                    return true;
                }
            }

            return false;
        }
    }

    private int BasicRunTurnRow
    {
        get
        {
            WeaponType weapon = owner.CurrentWeaponType;
            if (weapon is WeaponType.Rifle or WeaponType.SpringfieldM1903 or WeaponType.Stingray)
            {
                return 1;
            }

            if (weapon == WeaponType.Knife)
            {
                return 2;
            }

            return 0;
        }
    }

    private string NativeLongGunCrouchPrefix
    {
        get
        {
            if (owner.CurrentWeaponType == WeaponType.Rifle)
            {
                return "NativeCqbr";
            }

            if (owner.CurrentWeaponType == WeaponType.RiotGun)
            {
                return "NativeRiotGun";
            }
            if (owner.CurrentWeaponType == WeaponType.Stingray)
            {
                return "NativeStingray";
            }
            return "NativeW870";
        }
    }

    internal static string BasicRunTurnStateName(string prefix, string clip)
    {
        return prefix + "JogTurn" + clip.Substring(9);
    }

    internal static string NativeGaitStateName(string pace, string phase)
    {
        return "NativePistol" + pace + phase;
    }

    internal static string NativeCqbrStateName(string pace, string phase)
    {
        return "NativeCqbr" + pace + phase;
    }

    internal static string NativeKnifeStateName(string pace, string phase)
    {
        return "NativeKnife" + pace + phase;
    }

    internal void CancelBasicGaitTransition()
    {
        walkReverseRemaining = 0f;
        if (nativePhase == NativePhase.Turn)
        {
            nativeResumeLoopPhase = BasicRunTurns[runTurnIndex].loopEntry / (float)GaitFor(NativePace.Jog).loopFrames;
            PlayNativeGait(NativePhase.Stop, 0.12f);
        }
    }

    internal bool CanUseNativeDirectionalGait(LeonAnimatorDriver.NativeDirection direction, bool nativeAim, bool injured)
    {
        if (!owner.IsValid)
        {
            return false;
        }

        NativePace pace = DirectionalPace(direction, nativeAim, injured);
        if (IsDirectionalPace(pace))
        {
            Animator animator = owner.Animator;
            int index = DirectionalIndex(pace);
            return animator.HasState(0, DirectionalStates[index, (int)NativePhase.Start])
                && animator.HasState(0, DirectionalStates[index, (int)NativePhase.Loop])
                && animator.HasState(0, DirectionalStates[index, (int)NativePhase.Stop]);
        }

        return pace == NativePace.HurtWalk && SupportsNativeInjury;
    }

    internal bool UsesNativeDirectionalRootMotion()
    {
        return IsNativeDirectionalMoving || IsDirectionalState(owner.Animator.GetCurrentAnimatorStateInfo(0).shortNameHash);
    }

    internal bool CanUseNativeGait(bool crouching, bool injured)
    {
        if (!owner.IsValid || owner.TraversalLandingBasePoseLocked)
        {
            return false;
        }

        Animator animator = owner.Animator;
        WeaponType weapon = owner.CurrentWeaponType;
        if (weapon == WeaponType.Rifle)
        {
            return (!crouching || SupportsNativeLongGunCrouch)
                && SupportsNativeCqbr
                && (!injured || animator.HasState(0, NativeCqbrHurtIdleState));
        }

        if (weapon is WeaponType.Shotgun or WeaponType.SpringfieldM1903 or WeaponType.RiotGun or WeaponType.Stingray)
        {
            return (!crouching || SupportsNativeLongGunCrouch)
                && owner.SupportsNativeW870Aim
                && animator.HasState(0, NativeIdleState)
                && (!injured || SupportsNativeInjury);
        }

        if (weapon == WeaponType.Knife)
        {
            return !crouching
                && owner.SupportsNativeKnifeCarry
                && animator.HasState(0, NativeIdleState)
                && (!injured || SupportsNativeInjury);
        }

        if (ProjectileBase.IsThrowable(weapon))
        {
            return !crouching && animator.HasState(0, NativeIdleState)
                && (!injured || SupportsNativeInjury);
        }

        return weapon == WeaponType.Pistol
            && animator.HasState(0, NativeIdleState)
            && (!crouching || SupportsNativeCrouch)
            && (!injured || SupportsNativeInjury);
    }

    internal void WriteLegacyCrouchParameter()
    {
        Animator animator = owner.Animator;
        if (animator == null)
        {
            return;
        }

        // 原版蹲姿由基础层接管，避免旧 Any State 和兼容层再次覆盖。
        bool nativeCrouch = owner.CurrentWeaponType == WeaponType.Pistol && SupportsNativeCrouch;
        nativeCrouch |= SupportsNativeLongGunCrouch;
        animator.SetBool(owner.ParamHashCrouch, owner.IsCrouchingState && !(ownsNativeGait && nativeCrouch));
    }

    internal void DriveNativeGait(
        Vector3 heading,
        float inputMagnitude,
        bool sprint,
        bool crouching,
        bool injured,
        LeonAnimatorDriver.NativeDirection direction,
        bool nativeAim,
        bool basicGait,
        bool running,
        bool forwardRun,
        float runLean,
        Vector3 facing,
        float planarSpeed)
    {
        Animator animator = owner.Animator;
        WeaponType weapon = owner.CurrentWeaponType;
        holdsNativeInjuryDuringKnifeAction = false;
        bool rifle = weapon == WeaponType.Rifle;
        // 低血量时用原版伤势步态，持刀层只负责上身。
        bool knife = !injured && weapon == WeaponType.Knife && SupportsNativeKnifeGait;
        if (!ownsNativeGait)
        {
            ownsNativeGait = true;
            nativePhase = NativePhase.Idle;
            requestedNativeState = 0;
            nativeCrouching = crouching && animator.GetCurrentAnimatorStateInfo(0).shortNameHash == NativeLegacyCrouch;
            nativeCqbrCarry = rifle;
            nativeKnifeGait = knife;
            nativeGaitWeaponType = weapon;
            WriteLegacyCrouchParameter();
        }

        bool injuryChanged = SetNativeInjuryPose(injured && !crouching);
        float phase = ReadNativeGaitState();
        nativeStanceHasInput = inputMagnitude > 0.05f;
        bool wasBasicGait = basicGaitActive;
        basicGaitActive = basicGait;
        basicRunRequested = running;
        bool weaponChanged = nativeGaitWeaponType != weapon;
        if (wasBasicGait && (!basicGait || weaponChanged))
        {
            CancelBasicGaitTransition();
            phase = ReadNativeGaitState();
        }

        if (wasBasicGait || basicGait)
        {
            basicRunLean = Mathf.MoveTowards(basicRunLean, runLean, 9f * Time.fixedDeltaTime);
            animator.SetFloat(BasicRunLeanHash, basicRunLean);
        }

        bool steerForwardArc = forwardRun && nativeStanceHasInput && previousRunForward;
        previousRunForward = forwardRun && nativeStanceHasInput;
        if (basicGait && UpdateBasicGaitTransition(heading, facing, running, steerForwardArc, planarSpeed, phase))
        {
            return;
        }

        float changeDirectionDot = Vector3.Dot(NativeGaitDirection, heading.normalized);
        if (nativeStanceHasInput)
        {
            continuousIdleTime = 0f;
            idleVariationWait = 0f;
            playingIdleVariation = 0;
            Vector3 nextHeading = heading.normalized;
            bool blendsDirection = IsDirectionalPace(nativePace) || direction != LeonAnimatorDriver.NativeDirection.Forward || nativeAim;
            if (nativePhase != NativePhase.Idle && blendsDirection && changeDirectionDot > 0.15f)
            {
                nextHeading = Vector3.RotateTowards(
                    NativeGaitDirection,
                    nextHeading,
                    600f * Mathf.Deg2Rad * Time.fixedDeltaTime,
                    0f);
            }

            NativeGaitDirection = nextHeading;
        }

        if (nativeCqbrCarry != rifle || nativeKnifeGait != knife || nativeGaitWeaponType != weapon)
        {
            nativeCqbrCarry = rifle;
            nativeKnifeGait = knife;
            nativeGaitWeaponType = weapon;
            if (nativePhase == NativePhase.Idle
                || (nativePhase != NativePhase.Stance && nativePace is NativePace.Walk or NativePace.Jog or NativePace.Sprint or NativePace.Crouch))
            {
                if (nativePhase == NativePhase.Loop)
                {
                    phase = Mathf.Repeat(phase, GaitFor(nativePace).loopFrames / 60f);
                }

                PlayNativeGait(nativePhase, 0.16f, phase);
                return;
            }

            nativePhase = NativePhase.Idle;
            requestedNativeState = 0;
        }

        if (crouching != nativeCrouching)
        {
            BeginNativeStance(crouching, phase);
            return;
        }

        NativePace desired = NativePace.Jog;
        if (basicGait)
        {
            if (!running)
            {
                desired = DirectionalPace(direction, false, false);
            }
        }
        else if (!crouching && (direction != LeonAnimatorDriver.NativeDirection.Forward || nativeAim))
        {
            desired = DirectionalPace(direction, nativeAim, injured);
        }
        else if (crouching)
        {
            desired = NativePace.Crouch;
        }
        else if (injured)
        {
            desired = NativePace.HurtJog;
            if (!sprint && inputMagnitude <= 0.55f)
            {
                desired = NativePace.HurtWalk;
            }
        }
        else if (sprint)
        {
            desired = NativePace.Sprint;
        }
        else if (inputMagnitude <= 0.55f)
        {
            desired = NativePace.Walk;
        }

        if (nativePhase == NativePhase.Stance)
        {
            if (phase >= NativeStances[(int)nativeStance].exitFrame / 60f)
            {
                FinishNativeStance(desired);
            }

            return;
        }

        if (inputMagnitude <= 0.05f)
        {
            if (nativePhase == NativePhase.Start || nativePhase == NativePhase.Loop)
            {
                nativeResumeLoopPhase = ReadGaitLoopPhase(phase);
                PlayNativeGait(NativePhase.Stop, 0.15f);
            }
            else if (nativePhase == NativePhase.Stop && phase >= GaitFor(nativePace).stopExit / 60f)
            {
                PlayNativeGait(NativePhase.Idle, 0.16f);
            }
            else if (requestedNativeState == 0 || (nativePhase == NativePhase.Idle && injuryChanged))
            {
                PlayNativeGait(NativePhase.Idle, 0.18f);
            }
            else if (nativePhase == NativePhase.Idle)
            {
                UpdateNativeIdleVariation();
            }

            return;
        }

        if (nativePhase == NativePhase.Idle)
        {
            nativePace = desired;
            PlayNativeGait(NativePhase.Start, 0.13f);
        }
        else if (nativePhase == NativePhase.Stop || nativePace != desired)
        {
            if (!basicGait && IsDirectionalPace(desired) && nativePace != desired && changeDirectionDot < 0.15f)
            {
                nativePace = desired;
                PlayNativeGait(NativePhase.Start, 0.12f);
                return;
            }

            float sourcePhase = nativeResumeLoopPhase;
            if (nativePhase != NativePhase.Stop)
            {
                sourcePhase = ReadGaitLoopPhase(phase);
            }

            float targetPhase = MapGaitLoopPhase(sourcePhase, nativePace, desired);
            float blend = 0.16f;
            if (IsDirectionalPace(nativePace) || IsDirectionalPace(desired))
            {
                blend = 0.20f;
            }

            nativePace = desired;
            PlayNativeGait(NativePhase.Loop, blend, targetPhase * GaitFor(nativePace).loopFrames / 60f);
        }
        else if (nativePhase == NativePhase.Start && phase >= GaitFor(nativePace).startExit / 60f)
        {
            PlayNativeGait(NativePhase.Loop, 0.14f, GaitFor(nativePace).loopEntry / 60f);
        }
        else if (nativePhase == NativePhase.Loop && nativePace == NativePace.Jog && wasBasicGait != basicGait)
        {
            float entry = ReadGaitLoopPhase(phase) * GaitFor(nativePace).loopFrames / 60f;
            PlayNativeGait(NativePhase.Loop, 0.14f, entry);
        }
    }

    internal void HoldNativeInjuryDuringKnifeAction()
    {
        if (holdsNativeInjuryDuringKnifeAction)
        {
            return;
        }

        // 小刀事务控制位移，保留伤势待机作为动作和收招的基础姿势。
        holdsNativeInjuryDuringKnifeAction = true;
        basicGaitActive = false;
        walkReverseRemaining = 0f;
        previousRunForward = false;
        ownsNativeGait = true;
        nativeCrouching = false;
        nativeCqbrCarry = false;
        nativeKnifeGait = false;
        NativeGaitDirection = Vector3.zero;
        WriteLegacyCrouchParameter();
        SetNativeInjuryPose(true);
        if (requestedNativeState != NativeHurtIdleState)
        {
            PlayNativeGait(NativePhase.Idle, 0.16f);
        }
    }

    internal void ResetNativeGaitToIdleImmediate()
    {
        WeaponType weapon = owner.CurrentWeaponType;
        ownsNativeGait = false;
        holdsNativeInjuryDuringKnifeAction = false;
        hasFootstepLoopSample = false;
        footstepLoopStateHash = 0;
        basicGaitActive = false;
        basicRunRequested = false;
        walkReverseRemaining = 0f;
        basicRunLean = 0f;
        previousRunForward = false;
        continuousIdleTime = 0f;
        idleVariationWait = 0f;
        playingIdleVariation = 0;
        nativePhase = NativePhase.Idle;
        nativePace = NativePace.Walk;
        nativeResumeLoopPhase = 0f;
        nativeCrouching = false;
        nativeCqbrCarry = weapon == WeaponType.Rifle;
        nativeKnifeGait = weapon == WeaponType.Knife && SupportsNativeKnifeGait;
        nativeGaitWeaponType = weapon;
        nativeStanceHasInput = false;
        NativeGaitDirection = Vector3.zero;
        requestedNativeState = 0;
        if (!owner.IsValid)
        {
            return;
        }

        Animator animator = owner.Animator;
        animator.SetFloat(owner.ParamHashHorizontal, 0f);
        animator.SetFloat(owner.ParamHashVertical, 0f);
        animator.SetFloat(BasicRunLeanHash, 0f);
        WriteLegacyCrouchParameter();
        if (CanUseNativeGait(false, nativeInjuryPoseActive))
        {
            PlayNativeGait(NativePhase.Idle, 0f, 0f);
        }
        else
        {
            animator.CrossFadeInFixedTime(owner.StateHashBaseIdle, 0f, 0, 0f, 0f);
        }

        animator.Update(0f);
    }

    internal void ReleaseNativeGait(bool moving, bool crouching = false)
    {
        holdsNativeInjuryDuringKnifeAction = false;
        basicGaitActive = false;
        walkReverseRemaining = 0f;
        basicRunLean = 0f;
        previousRunForward = false;
        if (!ownsNativeGait)
        {
            return;
        }

        ILeonDriverHost host = owner.OwnerHost;
        FullBodyActionType activeFullBody = owner.ActiveFullBodyAction;
        if ((MeleeActionKinds.IsWoodenBox(activeFullBody) || MeleeActionKinds.IsEnemyKick(activeFullBody))
            && host != null
            && host.CurrentState == LeonState.MeleeAttacking)
        {
            // 体术遮住基础层时保留当前武器的原版待机，收势可直接混回。
            if (nativePhase != NativePhase.Idle)
            {
                PlayNativeGait(NativePhase.Idle, 0.16f);
            }

            return;
        }

        ownsNativeGait = false;
        continuousIdleTime = 0f;
        idleVariationWait = 0f;
        playingIdleVariation = 0;
        requestedNativeState = 0;
        hasFootstepLoopSample = false;
        footstepLoopStateHash = 0;
        SetNativeInjuryPose(false);
        NativeGaitDirection = Vector3.zero;
        WriteLegacyCrouchParameter();

        Animator animator = owner.Animator;
        if (IsNativeState(animator.GetCurrentAnimatorStateInfo(0).shortNameHash)
            || (animator.IsInTransition(0) && IsNativeState(animator.GetNextAnimatorStateInfo(0).shortNameHash)))
        {
            int target = owner.StateHashBaseIdle;
            if (crouching)
            {
                target = NativeLegacyCrouch;
            }
            else if (moving)
            {
                target = NativeLegacyMove;
            }

            animator.CrossFadeInFixedTime(target, 0.18f, 0, 0f, 0f);
        }
    }

    internal bool TryReadNativeGaitDirection(out Vector3 direction)
    {
        direction = NativeGaitDirection;
        FullBodyActionType activeFullBody = owner.ActiveFullBodyAction;
        if (MeleeActionKinds.IsWoodenBox(activeFullBody) || MeleeActionKinds.IsEnemyKick(activeFullBody) || holdsNativeInjuryDuringKnifeAction)
        {
            return false;
        }

        Animator animator = owner.Animator;
        if (!ownsNativeGait
            || (!IsNativeState(animator.GetCurrentAnimatorStateInfo(0).shortNameHash)
                && !(animator.IsInTransition(0) && IsNativeState(animator.GetNextAnimatorStateInfo(0).shortNameHash))))
        {
            return false;
        }

        if (nativePhase == NativePhase.Idle || (nativePhase == NativePhase.Stance && !nativeStanceHasInput))
        {
            direction = Vector3.zero;
        }

        return true;
    }

    internal bool TrySampleNativeLoopFootstep(float planarSpeed, out bool isLeftFoot, out NativeActionAudio.Pace pace)
    {
        isLeftFoot = false;
        pace = NativeActionAudio.Pace.Walk;
        if (!ownsNativeGait || nativePhase != NativePhase.Loop || !owner.IsValid)
        {
            hasFootstepLoopSample = false;
            footstepLoopStateHash = 0;
            return false;
        }

        Animator animator = owner.Animator;
        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
        if (animator.IsInTransition(0) && animator.GetAnimatorTransitionInfo(0).normalizedTime >= 0.5f)
        {
            AnimatorStateInfo next = animator.GetNextAnimatorStateInfo(0);
            if (TryGetLoopPace(next.shortNameHash, out _))
            {
                state = next;
            }
        }

        if (!TryGetLoopPace(state.shortNameHash, out NativePace activePace))
        {
            hasFootstepLoopSample = false;
            footstepLoopStateHash = 0;
            return false;
        }

        pace = ResolveFootstepPace(activePace);
        float phase = state.normalizedTime;
        if (!float.IsFinite(phase) || planarSpeed < 0.20f)
        {
            footstepLoopStateHash = state.shortNameHash;
            previousFootstepLoopPhase = phase;
            hasFootstepLoopSample = float.IsFinite(phase);
            return false;
        }

        if (!hasFootstepLoopSample || footstepLoopStateHash != state.shortNameHash || phase < previousFootstepLoopPhase - 0.01f)
        {
            footstepLoopStateHash = state.shortNameHash;
            previousFootstepLoopPhase = phase;
            hasFootstepLoopSample = true;
            return false;
        }

        bool triggered = TryCheckLoopFootstepPhaseCrossing(
            previousFootstepLoopPhase,
            phase,
            activePace,
            out isLeftFoot);
        previousFootstepLoopPhase = phase;
        return triggered;
    }

    internal static bool TryCheckLoopFootstepPhaseCrossing(
        float previousPhase,
        float currentPhase,
        float leftContact,
        float rightContact,
        out bool isLeftFoot)
    {
        isLeftFoot = false;
        if (!float.IsFinite(previousPhase) || !float.IsFinite(currentPhase) || currentPhase <= previousPhase)
        {
            return false;
        }

        int prevLeftCycle = Mathf.FloorToInt(previousPhase - leftContact);
        int currLeftCycle = Mathf.FloorToInt(currentPhase - leftContact);
        if (currLeftCycle > prevLeftCycle)
        {
            isLeftFoot = true;
            return true;
        }

        int prevRightCycle = Mathf.FloorToInt(previousPhase - rightContact);
        int currRightCycle = Mathf.FloorToInt(currentPhase - rightContact);
        if (currRightCycle > prevRightCycle)
        {
            isLeftFoot = false;
            return true;
        }

        return false;
    }

    internal void ReadNativeFootContacts(out bool left, out bool right)
    {
        left = false;
        right = false;
        if (!ownsNativeGait || nativePhase != NativePhase.Loop)
        {
            return;
        }

        Animator animator = owner.Animator;
        AnimatorStateInfo current = animator.GetCurrentAnimatorStateInfo(0);
        if (animator.IsInTransition(0))
        {
            AnimatorStateInfo next = animator.GetNextAnimatorStateInfo(0);
            if (next.shortNameHash != requestedNativeState
                || !TryGetLoopPace(current.shortNameHash, out NativePace currentPace)
                || (!IsDirectionalPace(currentPace) && !IsDirectionalPace(nativePace)))
            {
                return;
            }

            // 只有两条循环都在支撑的脚才跨过混合保留锁定。
            ReadFootContacts(current.normalizedTime, currentPace, out bool currentLeft, out bool currentRight);
            ReadFootContacts(next.normalizedTime, nativePace, out bool nextLeft, out bool nextRight);
            left = currentLeft && nextLeft;
            right = currentRight && nextRight;
            return;
        }

        if (current.shortNameHash == requestedNativeState
            && (IsDirectionalPace(nativePace) || Vector3.Dot(owner.transform.forward, NativeGaitDirection) >= 0.97f))
        {
            ReadFootContacts(current.normalizedTime, nativePace, out left, out right);
        }
    }

    private static NativePace DirectionalPace(LeonAnimatorDriver.NativeDirection direction, bool nativeAim, bool injured)
    {
        int sector = (int)direction;
        if (injured)
        {
            if (direction == LeonAnimatorDriver.NativeDirection.Forward)
            {
                return NativePace.HurtWalk;
            }

            return (NativePace)((int)NativePace.HurtForwardLeft + sector - 1);
        }

        if (nativeAim)
        {
            return (NativePace)((int)NativePace.AimForward + sector);
        }

        if (direction == LeonAnimatorDriver.NativeDirection.Forward)
        {
            return NativePace.Walk;
        }

        return (NativePace)((int)NativePace.ForwardLeft + sector - 1);
    }

    private static bool IsDirectionalPace(NativePace pace)
    {
        return DirectionalIndex(pace) >= 0 && DirectionalIndex(pace) < DirectionalGaits.Length;
    }

    private static int DirectionalIndex(NativePace pace)
    {
        return (int)pace - (int)NativePace.ForwardLeft;
    }

    private static bool IsDirectionalState(int hash)
    {
        foreach (int state in DirectionalStates)
        {
            if (state != 0 && state == hash)
            {
                return true;
            }
        }

        return false;
    }

    private static int[,] BuildBasicRunTurnHashes()
    {
        string[] prefixes = { "NativePistol", "NativeCqbr", "NativeKnife" };
        int[,] hashes = new int[prefixes.Length, BasicRunTurns.Length];
        for (int row = 0; row < prefixes.Length; row++)
        {
            for (int col = 0; col < BasicRunTurns.Length; col++)
            {
                hashes[row, col] = Animator.StringToHash(BasicRunTurnStateName(prefixes[row], BasicRunTurns[col].clip));
            }
        }

        return hashes;
    }

    private static int[,] BuildDirectionalHashes()
    {
        int[,] states = new int[DirectionalGaits.Length, 4];
        for (int index = 0; index < DirectionalGaits.Length; index++)
        {
            for (int phase = 1; phase <= 3; phase++)
            {
                states[index, phase] = Animator.StringToHash("Native" + DirectionalGaits[index].name + (NativePhase)phase);
            }
        }

        return states;
    }

    private static (int startExit, int loopEntry, int loopFrames, int stopExit, float commonPhase) GaitFor(NativePace pace)
    {
        if (IsDirectionalPace(pace))
        {
            var gait = DirectionalGaits[DirectionalIndex(pace)];
            return (gait.startExit, gait.loopEntry, gait.loopFrames, gait.stopExit, 0f);
        }

        var standard = NativeGaits[(int)pace];
        return (standard.startExit, standard.loopEntry, standard.loopFrames, standard.stopExit, standard.commonPhase);
    }

    private int ResolveNativeStanceState(NativeStance stance)
    {
        if (SupportsNativeLongGunCrouch)
        {
            return Animator.StringToHash(NativeStances[(int)stance].state.Replace("NativePistol", NativeLongGunCrouchPrefix));
        }

        return NativeStanceStates[(int)stance];
    }

    private void UpdateNativeIdleVariation()
    {
        ILeonDriverHost host = owner.OwnerHost;
        bool canPlay = host != null
            && host.CurrentState == LeonState.Idle
            && (!GameUIManager.HasInstance || !GameUIManager.Instance.IsPlayerInputBlocked)
            && host.IsGrounded
            && !host.IsAiming
            && !host.IsFreeLooking
            && owner.CurrentWeaponType == WeaponType.Pistol
            && owner.ActiveFullBodyAction == FullBodyActionType.None
            && !nativeCrouching
            && !nativeInjuryPoseActive;
        LeonController player = host as LeonController;
        if (canPlay && player != null && EnemyAIManager.HasInstance)
        {
            canPlay = !EnemyAIManager.Instance.HasLocalCombatThreat(player);
        }

        if (!canPlay)
        {
            continuousIdleTime = 0f;
            idleVariationWait = 0f;
            if (playingIdleVariation != 0)
            {
                playingIdleVariation = 0;
                PlayNativeGait(NativePhase.Idle, 0.18f);
            }

            return;
        }

        continuousIdleTime += Time.fixedDeltaTime;
        Animator animator = owner.Animator;
        if (playingIdleVariation != 0)
        {
            AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
            bool playing = state.shortNameHash == playingIdleVariation;
            if ((playing && state.normalizedTime >= 0.98f) || (!playing && !animator.IsInTransition(0)))
            {
                playingIdleVariation = 0;
                PlayNativeGait(NativePhase.Idle, 0.22f);
            }

            return;
        }

        idleVariationWait += Time.fixedDeltaTime;
        float idleCycle = animator.GetCurrentAnimatorStateInfo(0).length;
        // 等普通待机走完一轮，再播放环顾等变体。
        if (idleVariationWait < Mathf.Max(6f, idleCycle) || animator.IsInTransition(0))
        {
            return;
        }

        idleVariationWait = 0f;
        int count = 5;
        if (continuousIdleTime >= 15f)
        {
            count = 6;
        }

        int choice;
        if (continuousIdleTime >= 30f && idleVariationIndex != 6 && idleRandom.Next(5) == 0)
        {
            choice = 6;
        }
        else if (idleVariationIndex >= 0 && idleVariationIndex < count)
        {
            choice = idleRandom.Next(count - 1);
            if (choice >= idleVariationIndex)
            {
                choice++;
            }
        }
        else
        {
            choice = idleRandom.Next(count);
        }
        idleVariationIndex = choice;
        int next = NativeIdleVariationStates[choice];
        if (animator.HasState(0, next))
        {
            playingIdleVariation = next;
            requestedNativeState = next;
            animator.CrossFadeInFixedTime(next, 0.24f, 0);
        }
    }

    private static int[,] BuildNativeGaitHashes(string prefix = "NativePistol")
    {
        int count = NativeGaits.Length;
        if (prefix == "NativeKnife")
        {
            count = (int)NativePace.Crouch;
        }

        int[,] hashes = new int[count, 4];
        for (int index = 0; index < count; index++)
        {
            for (int phase = 1; phase <= 3; phase++)
            {
                string phaseName = ((NativePhase)phase).ToString();
                hashes[index, phase] = Animator.StringToHash(prefix + NativeGaits[index].name + phaseName);
            }
        }

        return hashes;
    }

    private static int[] BuildNativeStanceHashes()
    {
        int[] hashes = new int[NativeStances.Length];
        for (int index = 0; index < hashes.Length; index++)
        {
            hashes[index] = Animator.StringToHash(NativeStances[index].state);
        }

        return hashes;
    }

    private bool UpdateBasicGaitTransition(
        Vector3 heading,
        Vector3 facing,
        bool running,
        bool steerForwardArc,
        float planarSpeed,
        float phase)
    {
        if (nativePhase == NativePhase.Turn)
        {
            if (!running || !nativeStanceHasInput || Vector3.Dot(runTurnHeading, heading) < 0.76f)
            {
                CancelBasicGaitTransition();
                return false;
            }

            var turn = BasicRunTurns[runTurnIndex];
            if (phase >= turn.exitFrame / 60f)
            {
                NativeGaitDirection = heading;
                PlayNativeGait(NativePhase.Loop, 0.12f, turn.loopEntry / 60f);
            }

            return true;
        }

        if (walkReverseRemaining > 0f)
        {
            if (!running)
            {
                walkReverseRemaining = Mathf.Max(0f, walkReverseRemaining - Time.fixedDeltaTime);
                if (walkReverseRemaining > 0.0001f)
                {
                    return true;
                }
            }

            walkReverseRemaining = 0f;
            return false;
        }

        Animator animator = owner.Animator;
        bool moving = nativePhase == NativePhase.Start || nativePhase == NativePhase.Loop;
        if (running && nativeStanceHasInput && moving && nativePace == NativePace.Jog && planarSpeed > 0.65f)
        {
            float angle = Vector3.SignedAngle(facing, heading, Vector3.up);
            // 正后方固定从右侧掉头，避免输入与浮点误差反复改变选边。
            if (Mathf.Abs(angle) >= 179.5f)
            {
                angle = 180f;
            }

            float magnitude = Mathf.Abs(angle);
            // 两个前斜输入共用慢跑循环，连续切换时只改变朝向和侧倾。
            if (!steerForwardArc && magnitude >= 72f)
            {
                int index = 0;
                if (angle >= 0f)
                {
                    index = 2;
                }

                if (magnitude >= 135f)
                {
                    index++;
                }

                int turnState = BasicRunTurnStates[BasicRunTurnRow, index];
                if (animator.HasState(0, turnState))
                {
                    runTurnIndex = index;
                    runTurnHeading = heading;
                    nativePhase = NativePhase.Turn;
                    requestedNativeState = turnState;
                    animator.CrossFadeInFixedTime(turnState, 0.08f, 0, 0f, 0f);
                    return true;
                }
            }
        }
        else if (!running
            && planarSpeed > 0.2f
            && (moving || nativePhase == NativePhase.Stop)
            && (nativePace == NativePace.Walk || IsBasicDirectionalPace(nativePace)))
        {
            bool reversing = nativeStanceHasInput && Vector3.Dot(NativeGaitDirection, heading) <= -0.707f;
            if (reversing || (!nativeStanceHasInput && moving))
            {
                walkReverseRemaining = WalkReverseBrakeSeconds;
                if (moving)
                {
                    nativeResumeLoopPhase = ReadGaitLoopPhase(phase);
                    PlayNativeGait(NativePhase.Stop, WalkReverseBrakeSeconds);
                }

                return true;
            }
        }

        return false;
    }

    private static bool IsBasicDirectionalPace(NativePace pace)
    {
        return pace >= NativePace.ForwardLeft && pace <= NativePace.ForwardRight;
    }

    private bool SetNativeInjuryPose(bool active)
    {
        if (nativeInjuryPoseActive == active)
        {
            return false;
        }

        nativeInjuryPoseActive = active;
        owner.ApplyPresentationModeForModule(0.16f);
        return true;
    }

    private void BeginNativeStance(bool crouching, float currentTime)
    {
        NativeStance stance = NativeStance.Up;
        bool moving = nativeStanceHasInput && nativePhase is NativePhase.Start or NativePhase.Loop;
        if (crouching)
        {
            stance = NativeStance.Down;
            if (moving && nativePace is NativePace.Jog or NativePace.Sprint or NativePace.HurtJog)
            {
                stance = NativeStance.MovingDown;
            }
        }
        else if (moving)
        {
            float phase = GetCommonGaitPhase(currentTime) * 360f;
            float left = Mathf.Abs(Mathf.DeltaAngle(phase, 21f / 64f * 360f));
            float right = Mathf.Abs(Mathf.DeltaAngle(phase, 42f / 64f * 360f));
            stance = NativeStance.MovingUpLeft;
            if (right < left)
            {
                stance = NativeStance.MovingUpRight;
            }
        }

        nativeCrouching = crouching;
        nativeStance = stance;
        nativePhase = NativePhase.Stance;
        requestedNativeState = ResolveNativeStanceState(stance);
        if (SupportsNativeLongGunCrouch)
        {
            owner.ClearLongGunCrouchExitPendingForModule();
            owner.BlendLongGunCrouchLayerForModule(0f);
        }

        owner.Animator.CrossFadeInFixedTime(requestedNativeState, 0.18f, 0, 0f, 0f);
    }

    private void FinishNativeStance(NativePace desired)
    {
        if (!nativeStanceHasInput)
        {
            PlayNativeGait(NativePhase.Idle, 0.15f);
            return;
        }

        nativePace = desired;
        int entry = NativeStances[(int)nativeStance].loopEntry;
        if (entry < 0)
        {
            PlayNativeGait(NativePhase.Start, 0.16f);
            return;
        }

        var destination = GaitFor(desired);
        float entryTime = entry / 60f;
        if (!nativeCrouching && desired != NativePace.Jog)
        {
            var jog = GaitFor(NativePace.Jog);
            float commonPhase = entry / (float)jog.loopFrames - jog.commonPhase;
            entryTime = Mathf.Repeat(commonPhase + destination.commonPhase, 1f) * destination.loopFrames / 60f;
        }

        PlayNativeGait(NativePhase.Loop, 0.18f, entryTime);
    }

    private static bool TryCheckLoopFootstepPhaseCrossing(
        float previousPhase,
        float currentPhase,
        NativePace activePace,
        out bool isLeftFoot)
    {
        var contact = GaitFootContacts(activePace);
        return TryCheckLoopFootstepPhaseCrossing(previousPhase, currentPhase, contact.left, contact.right, out isLeftFoot);
    }

    private static NativeActionAudio.Pace ResolveFootstepPace(NativePace activePace)
    {
        if (activePace == NativePace.Jog || activePace == NativePace.Sprint || activePace == NativePace.HurtJog)
        {
            return NativeActionAudio.Pace.Run;
        }

        if (activePace == NativePace.Crouch)
        {
            return NativeActionAudio.Pace.Crouch;
        }

        return NativeActionAudio.Pace.Walk;
    }

    private static bool TryGetLoopPace(int hash, out NativePace pace)
    {
        if (Array.IndexOf(BasicRunLoopStates, hash) >= 0)
        {
            pace = NativePace.Jog;
            return true;
        }

        if (hash == Animator.StringToHash("NativeW870CrouchLoop")
            || hash == Animator.StringToHash("NativeRiotGunCrouchLoop")
            || hash == Animator.StringToHash("NativeStingrayCrouchLoop"))
        {
            pace = NativePace.Crouch;
            return true;
        }

        int loop = (int)NativePhase.Loop;
        for (int index = 0; index < DirectionalGaits.Length; index++)
        {
            if (hash == DirectionalStates[index, loop])
            {
                pace = (NativePace)((int)NativePace.ForwardLeft + index);
                return true;
            }
        }

        for (int index = 0; index < NativeGaits.Length; index++)
        {
            if (hash == NativeGaitStates[index, loop]
                || hash == NativeCqbrStates[index, loop]
                || (index < NativeKnifeStates.GetLength(0) && hash == NativeKnifeStates[index, loop]))
            {
                pace = (NativePace)index;
                return true;
            }
        }

        pace = default;
        return false;
    }

    private static (float left, float right, float leftDuration, float rightDuration) GaitFootContacts(NativePace pace)
    {
        if (IsDirectionalPace(pace))
        {
            var gait = DirectionalGaits[DirectionalIndex(pace)];
            float frame = 1f / gait.loopFrames;
            return (gait.leftContact * frame, gait.rightContact * frame, gait.contactFrames * frame, gait.contactFrames * frame);
        }

        return NativeFootPhases[(int)pace];
    }

    private static void ReadFootContacts(float phase, NativePace pace, out bool left, out bool right)
    {
        var contact = GaitFootContacts(pace);
        left = Mathf.Repeat(phase - contact.left, 1f) < contact.leftDuration;
        right = Mathf.Repeat(phase - contact.right, 1f) < contact.rightDuration;
    }

    private static float MapGaitLoopPhase(float phase, NativePace source, NativePace destination)
    {
        if (!IsDirectionalPace(source) && !IsDirectionalPace(destination))
        {
            return Mathf.Repeat(phase - GaitFor(source).commonPhase + GaitFor(destination).commonPhase, 1f);
        }

        // 按支撑脚校准相位，分别对齐左右脚落地的两个半周期。
        var from = GaitFootContacts(source);
        var to = GaitFootContacts(destination);
        float fromHalf = Mathf.Repeat(from.right - from.left, 1f);
        float toHalf = Mathf.Repeat(to.right - to.left, 1f);
        float elapsed = Mathf.Repeat(phase - from.left, 1f);
        if (elapsed < fromHalf)
        {
            return Mathf.Repeat(to.left + toHalf * (elapsed / fromHalf), 1f);
        }

        float rightElapsed = (elapsed - fromHalf) / (1f - fromHalf);
        return Mathf.Repeat(to.right + (1f - toHalf) * rightElapsed, 1f);
    }

    private void PlayNativeGait(NativePhase phase, float blend, float time = 0f)
    {
        nativePhase = phase;
        requestedNativeState = NativeIdleState;
        if (phase == NativePhase.Idle && nativeCrouching)
        {
            requestedNativeState = NativeCrouchIdleState;
            if (SupportsNativeLongGunCrouch)
            {
                requestedNativeState = Animator.StringToHash(NativeLongGunCrouchPrefix + "CrouchIdle");
            }
        }
        else if (phase == NativePhase.Idle && nativeInjuryPoseActive)
        {
            requestedNativeState = NativeHurtIdleState;
            if (nativeCqbrCarry)
            {
                requestedNativeState = NativeCqbrHurtIdleState;
            }
        }
        else if (phase == NativePhase.Idle && nativeCqbrCarry)
        {
            requestedNativeState = NativeCqbrIdleState;
        }
        else if (phase == NativePhase.Idle && nativeKnifeGait)
        {
            requestedNativeState = NativeKnifeIdleState;
        }
        else if (phase == NativePhase.Loop && nativePace == NativePace.Jog && basicGaitActive)
        {
            requestedNativeState = BasicRunLoopStates[BasicRunTurnRow];
        }
        else if (phase != NativePhase.Idle && IsDirectionalPace(nativePace))
        {
            requestedNativeState = DirectionalStates[DirectionalIndex(nativePace), (int)phase];
        }
        else if (phase != NativePhase.Idle)
        {
            int[,] states = NativeGaitStates;
            if (nativeCqbrCarry)
            {
                states = NativeCqbrStates;
            }
            else if (nativeKnifeGait)
            {
                states = NativeKnifeStates;
            }

            requestedNativeState = states[(int)nativePace, (int)phase];
        }

        if (phase != NativePhase.Idle && nativePace == NativePace.Crouch && SupportsNativeLongGunCrouch)
        {
            requestedNativeState = Animator.StringToHash(NativeLongGunCrouchPrefix + "Crouch" + phase);
        }

        owner.Animator.CrossFadeInFixedTime(requestedNativeState, blend, 0, time, 0f);
    }

    private float ReadNativeGaitState()
    {
        Animator animator = owner.Animator;
        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
        if (animator.IsInTransition(0) && animator.GetNextAnimatorStateInfo(0).shortNameHash == requestedNativeState)
        {
            state = animator.GetNextAnimatorStateInfo(0);
        }

        if (state.shortNameHash != requestedNativeState)
        {
            return 0f;
        }

        return state.normalizedTime * state.length;
    }

    private float GetCommonGaitPhase(float time)
    {
        return Mathf.Repeat(ReadGaitLoopPhase(time) - GaitFor(nativePace).commonPhase, 1f);
    }

    private float ReadGaitLoopPhase(float time)
    {
        var spec = GaitFor(nativePace);
        float frame = time * 60f;
        if (nativePhase == NativePhase.Start)
        {
            frame += spec.loopEntry - spec.startExit;
        }

        return Mathf.Repeat(frame / spec.loopFrames, 1f);
    }

    private static bool IsNativeState(int hash)
    {
        if (Array.IndexOf(NativeLongGunCrouchStates, hash) >= 0)
        {
            return true;
        }

        if (Array.IndexOf(BasicRunLoopStates, hash) >= 0)
        {
            return true;
        }

        if (hash == NativeIdleState
            || hash == NativeCrouchIdleState
            || hash == NativeHurtIdleState
            || hash == NativeCqbrIdleState
            || hash == NativeCqbrHurtIdleState
            || hash == NativeKnifeIdleState
            || IsDirectionalState(hash)
            || Array.IndexOf(NativeIdleVariationStates, hash) >= 0)
        {
            return true;
        }

        foreach (int turn in BasicRunTurnStates)
        {
            if (turn == hash)
            {
                return true;
            }
        }

        foreach (int state in NativeStanceStates)
        {
            if (hash == state)
            {
                return true;
            }
        }

        foreach (int state in NativeGaitStates)
        {
            if (state != 0 && state == hash)
            {
                return true;
            }
        }

        foreach (int state in NativeCqbrStates)
        {
            if (state != 0 && state == hash)
            {
                return true;
            }
        }

        foreach (int state in NativeKnifeStates)
        {
            if (state != 0 && state == hash)
            {
                return true;
            }
        }

        return false;
    }

    private static int[] BuildLongGunCrouchHashes()
    {
        string[] prefixes = { "NativeCqbr", "NativeW870", "NativeRiotGun", "NativeStingray" };
        string[] suffixes =
        {
            "CrouchIdle",
            "CrouchStart",
            "CrouchLoop",
            "CrouchStop",
            "CrouchDown",
            "CrouchUp",
            "CrouchMovingDown",
            "CrouchMovingUpLeft",
            "CrouchMovingUpRight"
        };
        int[] hashes = new int[prefixes.Length * suffixes.Length];
        int index = 0;
        foreach (string prefix in prefixes)
        {
            foreach (string suffix in suffixes)
            {
                hashes[index++] = Animator.StringToHash(prefix + suffix);
            }
        }

        return hashes;
    }
}
