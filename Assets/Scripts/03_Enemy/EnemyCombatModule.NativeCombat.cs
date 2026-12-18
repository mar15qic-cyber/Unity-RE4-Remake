using GameArchitecture;
using RE4.ChapterOne;
using UnityEngine;

public sealed partial class EnemyCombatModule
{
    private enum NativeCombatPhase
    {
        None,
        Grab,
        GrabRecovery,
        Falling,
        Landing,
        Down,
        Rising,
        WallImpact,
        LegTrap,
        DyingEntry,
        DyingLoop,
        Reviving
    }

    [Header("原版抓取、倒地与歪脖复起")]
    [SerializeField] private NativeEnemyCombatProfile nativeCombatProfile;
    [Tooltip("正面近距离抓取阈值（米）。水平距离不超过此值时普通村民选用 Native_2000、歪脖复起村民选用 Native_2090；超过此值时沿用远距扑抓 Native_2100 / Native_2190。")]
    [Min(0f)]
    [SerializeField] private float nativeNearFrontGrabMaxDistance = 1.6f;
    [Tooltip("电锯人被跪姿补刀趴地后自然起身的原版动画片段（Salvador_3500）。")]
    [SerializeField] private AnimationClip salvadorFaceDownRiseClip;
    internal NativeEnemyCombatProfile NativeCombatProfile => nativeCombatProfile;
    internal AnimationClip SalvadorFaceDownRiseClip
    {
        get
        {
            return salvadorFaceDownRiseClip;
        }
    }
    private AnimationClip pendingFollowUpRiseClip;
    private bool nativeCombatContinuationResumeChase;
    private NativeCombatPhase nativeCombatPhase;
    [Header("原生动作轨迹诊断")]
    [Tooltip("场景视图显示源位移（绿）、实际位移（蓝）、受阻（黄）和提交失败（红）。")]
    [SerializeField] private bool showNativeMotionTrace;
    private ChapterOnePairMotion.Track nativeCombatTrack;
    private ActionHandle nativeCombatAction;
    private float nativeCombatTime;
    private Pose nativeCombatPreviousSample;
    private Quaternion nativeCombatOrientation;
    private LeonController nativeGrabTarget;
    private QTEKind nativeGrabKind;
    private bool nativeGrabContactChecked;
    private bool nativeDownFaceUp;
    private string nativeLandingMotion;
    private bool nativePairSuspended;
    private Transform[] nativeGrabHands;
    private Transform nativeFinisherHead;
    private float nativeFallLandingTime;
    private float nativeDownElapsed;
    private float nativeKnockdownTravelScale = 1f;
    private bool nativeKickKnockdown;
    private bool nativeRedirectKnockdownTravel;
    private bool nativeWallImpactTriggered;
    private bool nativeWallImpactFallsToKneel;
    private bool nativeWallImpactFaceUpRise;
    private Vector3 nativeWallImpactNormal;
    private float standingWallImpactCooldownUntil;
    private Vector3 nativeKickTravelDirection;
    private int nativeKnockdownDominoDepth;
    private float dominoWallProbeSuppressUntil;
    private readonly System.Collections.Generic.HashSet<VillagerController> nativeDominoHitAllies = new System.Collections.Generic.HashSet<VillagerController>();

    private VillageLegTrap enemyTrap;
    private Transform trapPelvis;
    private Transform trapLeftFoot;
    private Transform trapRightFoot;
    private EnvironmentPoseOffset trapPelvisOffset;
    private bool trapBonesSearched;

    internal bool HasCachedTrapFeet
    {
        get
        {
            EnsureTrapBonesCached();
            return trapLeftFoot != null || trapRightFoot != null;
        }
    }

    private void EnsureTrapBonesCached()
    {
        if (trapBonesSearched || anim == null)
        {
            return;
        }

        trapBonesSearched = true;
        foreach (Transform joint in anim.GetComponentsInChildren<Transform>(true))
        {
            if (joint.name == "Hip")
            {
                trapPelvis = joint;
            }
            else if (joint.name == "L_Foot")
            {
                trapLeftFoot = joint;
            }
            else if (joint.name == "R_Foot")
            {
                trapRightFoot = joint;
            }
        }

        if (trapPelvis != null)
        {
            trapPelvisOffset = new EnvironmentPoseOffset(trapPelvis);
        }
    }

    internal bool IsFootNearLegTrap(Vector3 anklePosition, float maxDistance)
    {
        EnsureTrapBonesCached();
        float maxSqr = maxDistance * maxDistance;
        if (trapLeftFoot != null && (trapLeftFoot.position - anklePosition).sqrMagnitude <= maxSqr)
        {
            return true;
        }

        if (trapRightFoot != null && (trapRightFoot.position - anklePosition).sqrMagnitude <= maxSqr)
        {
            return true;
        }

        return false;
    }

    internal bool TryCatchLegTrap(VillageLegTrap trap)
    {
        if (!host.IsRuntimeInitialized || missionEnemyType != MissionEnemyType.Ganado || IsDead || IsQTEControlled
            || NativeCombatActive || permanentCrawl || host.IsNavigationTraversalProtected
            || !TryReadNativeCombatTrack("Trap2000", out var track))
        {
            return false;
        }
        var handle = ActionCoordinator.BeginNativeCombat(false);
        if (!handle.Valid)
        {
            return false;
        }
        EnsureTrapBonesCached();
        enemyTrap = trap;
        nativeCombatAction = handle;
        nativeCombatOrientation = transform.rotation * Quaternion.Inverse(track.Sample(0f).rotation);
        SetNativeCombatTrack(track, NativeCombatPhase.LegTrap);

        // Trap2000 中由左脚向前踏进夹口（稳态偏移约 (-0.17, 0, +0.52)），入夹瞬间先微调根节点让左脚落点贴近夹口，
        // 避免大幅拉扯骨盆造成明显滑步或错位。
        if (trap != null)
        {
            Vector3 expectedPinnedFootOffset = transform.rotation * new Vector3(-0.17f, 0f, 0.52f);
            Vector3 desiredRoot = trap.Ankle - expectedPinnedFootOffset;
            Vector3 rootShift = Vector3.ProjectOnPlane(desiredRoot - transform.position, Vector3.up);
            if (rootShift.sqrMagnitude > 0.0004f)
            {
                Vector3 clampedShift = Vector3.ClampMagnitude(rootShift, 0.55f);
                host.CommitNativeCombatMotion(handle, clampedShift, transform.rotation, 0f, false, out _);
            }
        }

        return true;
    }

    internal void ApplyLegTrapFootPin()
    {
        if (nativeCombatPhase != NativeCombatPhase.LegTrap || enemyTrap == null || IsDead || IsQTEControlled)
        {
            if (trapPelvisOffset != null)
            {
                trapPelvisOffset.Restore();
            }
            return;
        }

        EnsureTrapBonesCached();
        if (trapPelvis == null || trapPelvisOffset == null || trapLeftFoot == null)
        {
            return;
        }

        float frame = nativeCombatTime * 60f;
        float entryWeight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 8f, frame));
        float releaseWeight = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(366f, 419f, frame));
        float pinWeight = entryWeight * releaseWeight;
        if (pinWeight <= 0.001f)
        {
            trapPelvisOffset.Restore();
            return;
        }

        // 参照里昂踩夹对齐方式：委托动画适配器平移骨盆使被夹左脚精准钉在夹口中心，完整保留原版挣扎动作。
        if (AnimationPresenter != null)
        {
            AnimationPresenter.ApplyLegTrapPelvisPin(trapPelvis, trapPelvisOffset, trapLeftFoot, enemyTrap.Ankle, pinWeight);
        }
    }

    internal bool TryReadTrappedOpportunity(out ActionHandle handle)
    {
        handle = nativeCombatAction;
        if (nativeCombatPhase != NativeCombatPhase.LegTrap || enemyTrap == null
            || !handle.Valid || handle != ActionCoordinator.CurrentHandle
            || nativeCombatTrack == null || nativeCombatTrack.clip == null)
        {
            return false;
        }

        NativeAnimationEventWindow[] windows = AnimationClipEventWindowUtility.GetWindows(
            nativeCombatTrack.clip,
            NativeAnimationEventNames.TrapOpportunityBegin,
            NativeAnimationEventNames.TrapOpportunityEnd);
        for (int i = 0; i < windows.Length; i++)
        {
            if (nativeCombatTime >= windows[i].StartTime && nativeCombatTime < windows[i].EndTime)
            {
                return true;
            }
        }

        return false;
    }

    internal void ReleaseEnemyTrap()
    {
        if (trapPelvisOffset != null)
        {
            trapPelvisOffset.Restore();
        }
        if (enemyTrap != null)
        {
            enemyTrap.ReleaseEnemy(this);
            enemyTrap = null;
        }
    }

    private void Start()
    {
        if (anim != null)
        {
            var hands = new System.Collections.Generic.List<Transform>();
            foreach (Transform joint in anim.GetComponentsInChildren<Transform>())
            {
                if (joint.name == "Head")
                {
                    nativeFinisherHead = joint;
                }
                if (joint.name == "L_Hand" || joint.name == "R_Hand")
                {
                    hands.Add(joint);
                }
            }
            nativeGrabHands = hands.ToArray();
        }
    }

    // 补刀会话拥有受击表现。照常扣血和进入终局死亡，但不再由这次刺击排队一次正面重硬直。
    internal void CommitPairedKnifeDamage(float damage, Vector3 point)
    {
        ApplyIncomingDamage(damage, point, HitboxType.Chest, Vector3.zero, true, out _);
    }

    internal bool NativeCombatActive => nativeCombatPhase != NativeCombatPhase.None;
    internal bool HasGrabWindup => nativeCombatPhase == NativeCombatPhase.Grab && nativeCombatAction == ActionCoordinator.CurrentHandle;
    internal bool HasGroundFinisherPose => HealthModule != null &&
        // 仅在落地完成至起身前开放普通击倒；濒死与变异沿用各自窗口。
        (nativeCombatPhase == NativeCombatPhase.Down && (HealthModule.LifePhase is EnemyLifePhase.Alive or EnemyLifePhase.Revived)
        || nativeCombatPhase == NativeCombatPhase.DyingEntry || nativeCombatPhase == NativeCombatPhase.DyingLoop
        || nativeCombatPhase == NativeCombatPhase.Reviving && IsRevivalPoseNearGround());

    private void InterruptRevivalOnHeavyHit(Vector3 source)
    {
        if (IsQTEControlled || IsDead || host.IsNavigationTraversalProtected || nativePairSuspended)
        {
            return;
        }
        var life = HealthModule.LifePhase;
        bool entering = life == EnemyLifePhase.Dying && nativeCombatPhase == NativeCombatPhase.DyingEntry;
        bool rising = life == EnemyLifePhase.Reviving && nativeCombatPhase == NativeCombatPhase.Reviving;
        if (!entering && !rising)
        {
            return;
        }
        long revision = HealthModule.LifeRevision;
        if (revision != RevivalModule.ActiveLifeRevision)
        {
            return;
        }
        if (rising && !IsRevivalPoseNearGround())
        {
            // 已离地时必须经过实际倒地和着地过程，不能瞬切回地面。
            if (BeginNativeKnockdown(source, true))
            {
                RevivalModule.InterruptReviving(revision);
            }
            return;
        }
        string motion = EnemyRevivalModule.ResolveDyingLoopMotion(nativeDownFaceUp);
        if (!TryReadNativeCombatTrack(motion, out var track))
        {
            return;
        }
        if (rising && !RevivalModule.InterruptReviving(revision))
        {
            return;
        }
        host.ReleaseWeaponForTransformation();
        nativeCombatOrientation = transform.rotation * Quaternion.Inverse(track.Sample(0f).rotation);
        SetNativeCombatTrack(track, NativeCombatPhase.DyingLoop, 0.08f);
    }

    private bool IsRevivalPoseNearGround()
    {
        if (nativeCombatTrack != null && nativeCombatTrack.clip != null)
        {
            AnimationClip clip = nativeCombatTrack.clip;
            float duration = Mathf.Max(0.01f, clip.length);
            float normalizedTime = nativeCombatTime / duration;
            string clipName = clip.name;
            float maxNormalizedTime = 0.65f;
            if (!string.IsNullOrEmpty(clipName))
            {
                if (clipName.IndexOf("3592", System.StringComparison.Ordinal) >= 0)
                {
                    maxNormalizedTime = 0.72f;
                }
                else if (clipName.IndexOf("3597", System.StringComparison.Ordinal) >= 0)
                {
                    maxNormalizedTime = 0.55f;
                }
            }
            if (normalizedTime <= maxNormalizedTime)
            {
                return true;
            }
        }

        if (nativeFinisherHead == null)
        {
            return nativeCombatTime < 2.5f;
        }

        // 两套复起扭动动作的抬头时点不同；在完全站起前保留倒地与变异补刀窗口。
        return nativeFinisherHead.position.y - transform.position.y <= 1.15f;
    }

    // 仅当敌人在起身/复起动画初始极早期仍完全平贴地面时才允许死亡原地定格。
    internal bool IsPoseFlatOnGroundForDeathFreeze()
    {
        if (nativeCombatTrack != null && nativeCombatTrack.clip != null)
        {
            float duration = Mathf.Max(0.01f, nativeCombatTrack.clip.length);
            float normalizedTime = nativeCombatTime / duration;
            if (normalizedTime > 0.12f)
            {
                return false;
            }
        }

        if (nativeFinisherHead != null)
        {
            return nativeFinisherHead.position.y - transform.position.y <= 0.45f;
        }

        return nativeCombatTime < 0.35f;
    }
    internal string GroundFinisherMotion
    {
        get
        {
            if (!HasGroundFinisherPose)
            {
                return null;
            }
            if (nativeDownFaceUp)
            {
                return "Ground1010";
            }
            return "Ground1000";
        }
    }

    private bool TryReadNativeCombatTrack(string motion, out ChapterOnePairMotion.Track track)
    {
        track = null;
        if (nativeCombatProfile == null || anim == null || anim.runtimeAnimatorController == null || anim.isHuman)
        {
            return false;
        }
        var bank = Resources.Load<ChapterOnePairMotion>(ChapterOnePairMotion.ResourceName);
        if (bank == null)
        {
            return false;
        }
        if (UsesArmedNativeBodyTechnique && host != null && host.TryGetComponent<EnemyHeldWeapon>(out var heldWeapon) && heldWeapon.IsHeld)
        {
            if (bank.TryGetVillagerTrack("GanadoArmed", motion, out track))
            {
                return true;
            }
        }
        string role = "GanadoMale";
        if (anim.runtimeAnimatorController.name == "MainGanado")
        {
            role = "Ganado";
        }
        if (bank.TryGetVillagerTrack(role, motion, out track))
        {
            return true;
        }
        if (role != "GanadoMale" && IsNativeWallMotionName(motion))
        {
            return bank.TryGetVillagerTrack("GanadoMale", motion, out track);
        }
        return false;
    }

    internal static bool IsNativeWallMotionName(string motion)
    {
        return motion == "Ganado_0620" || motion == "Ganado_0621"
            || motion == "Ganado_1410" || motion == "Ganado_1411";
    }

    internal static string ResolveGrabMotionName(bool isRevived, QTEKind kind, float planarDistance, float nearGrabMaxDistance)
    {
        if (kind == QTEKind.FrontGrab && planarDistance <= nearGrabMaxDistance)
        {
            if (isRevived)
            {
                return "Native_2090";
            }
            return "Native_2000";
        }
        if (isRevived)
        {
            return "Native_2190";
        }
        return "Native_2100";
    }

    internal static bool IsGrabContactWindowActive(AnimationClip clip, float timeSeconds)
    {
        int segmentIndex;
        return AnimationClipEventWindowUtility.IsTimeInAnyWindow(
            clip,
            NativeAnimationEventNames.GrabWindowBegin,
            NativeAnimationEventNames.GrabWindowEnd,
            timeSeconds,
            out segmentIndex);
    }

    private static bool TryGetLastGrabWindowEndTime(AnimationClip clip, out float endTime)
    {
        endTime = 0f;
        NativeAnimationEventWindow[] windows = AnimationClipEventWindowUtility.GetWindows(
            clip,
            NativeAnimationEventNames.GrabWindowBegin,
            NativeAnimationEventNames.GrabWindowEnd);
        if (windows.Length == 0)
        {
            return false;
        }

        float latestEnd = windows[0].EndTime;
        for (int i = 1; i < windows.Length; i++)
        {
            if (windows[i].EndTime > latestEnd)
            {
                latestEnd = windows[i].EndTime;
            }
        }

        endTime = latestEnd;
        return true;
    }

    internal bool TryBeginGrabAttack(LeonController player, QTEKind kind)
    {
        if (NativeCombatActive || player == null || IsDead || IsQTEControlled || host.BlocksUnarmedGrab || host.IsNavigationTraversalProtected
            || HealthModule.LifePhase == EnemyLifePhase.Dying || HealthModule.LifePhase == EnemyLifePhase.Reviving)
        {
            return false;
        }
        Vector3 direction = Vector3.ProjectOnPlane(player.transform.position - transform.position, Vector3.up);
        float planarDistance = direction.magnitude;
        bool isRevived = HealthModule.LifePhase == EnemyLifePhase.Revived;
        string motion = ResolveGrabMotionName(isRevived, kind, planarDistance, nativeNearFrontGrabMaxDistance);
        if (!TryReadNativeCombatTrack(motion, out ChapterOnePairMotion.Track track))
        {
            string fallbackMotion = "Native_2100";
            if (isRevived)
            {
                fallbackMotion = "Native_2190";
            }
            if (motion == fallbackMotion || !TryReadNativeCombatTrack(fallbackMotion, out track))
            {
                return false;
            }
        }
        ActionHandle handle = ActionCoordinator.BeginNativeCombat(true);
        if (!handle.Valid)
        {
            return false;
        }
        nativeCombatAction = handle;
        nativeGrabTarget = player;
        lastAttackTime = Time.time;
        nativeGrabKind = kind;
        nativeGrabContactChecked = false;
        nativeCombatOrientation = transform.rotation;
        if (direction.sqrMagnitude > .001f)
        {
            nativeCombatOrientation = Quaternion.LookRotation(direction);
        }
        SetNativeCombatTrack(track, NativeCombatPhase.Grab);
        return true;
    }

    internal bool TryBeginFirearmKnockdown(FirearmBodyTechniqueShot shot)
    {
        if (nativeCombatProfile == null || !shot.shotgun || NativeCombatActive || IsDead || IsQTEControlled
            || missionEnemyType != MissionEnemyType.Ganado || pendingCrawl || permanentCrawl
            || shot.pellets < nativeCombatProfile.shotgunKnockdownPellets
            || shot.totalDamage < nativeCombatProfile.shotgunKnockdownDamage)
        {
            return false;
        }
        return BeginNativeKnockdown(shot.sourcePosition, false, 1f, false, 0, shot.shotDirection, true);
    }

    internal bool TryBeginBodyTechniqueKnockdown(Vector3 source, float travelScale)
    {
        if (nativeCombatProfile == null || IsQTEControlled || missionEnemyType != MissionEnemyType.Ganado ||
            host.IsNavigationTraversalProtected || permanentCrawl)
        {
            return false;
        }

        int kneelSide = ConsumeCachedBodyTechniqueKneelState();
        if (IsDead)
        {
            return NativeDeathActive || BeginTerminalDirectionalKnockdown(source, travelScale, true, kneelSide);
        }

        if (nativeCombatPhase == NativeCombatPhase.LegTrap)
        {
            CancelNativeCombat(true);
        }
        if (NativeCombatActive && nativeCombatPhase != NativeCombatPhase.Grab
            && nativeCombatPhase != NativeCombatPhase.GrabRecovery && nativeCombatPhase != NativeCombatPhase.Rising)
        {
            return true;
        }
        return BeginNativeKnockdown(source, false, travelScale, true, kneelSide, releaseWeapon: true);
    }

    internal bool TryBeginDominoKnockdown(Vector3 source, Vector3 travelDirection, float travelScale, int dominoDepth, float impactDamage)
    {
        if (dominoDepth > 2 || nativeCombatProfile == null || IsDead || IsQTEControlled
            || missionEnemyType != MissionEnemyType.Ganado || host == null || host.IsNavigationTraversalProtected
            || permanentCrawl || pendingCrawl)
        {
            return false;
        }

        if (nativeCombatPhase == NativeCombatPhase.Falling
            || nativeCombatPhase == NativeCombatPhase.Landing
            || nativeCombatPhase == NativeCombatPhase.Down
            || nativeCombatPhase == NativeCombatPhase.WallImpact
            || nativeCombatPhase == NativeCombatPhase.DyingEntry
            || nativeCombatPhase == NativeCombatPhase.DyingLoop
            || nativeCombatPhase == NativeCombatPhase.Reviving)
        {
            return false;
        }

        Vector3 hitPoint = transform.position + Vector3.up * 1.0f;
        Vector3 effectDir = Vector3.ProjectOnPlane(travelDirection, Vector3.up);
        if (effectDir.sqrMagnitude > 0.0001f)
        {
            effectDir.Normalize();
        }
        else
        {
            effectDir = transform.forward;
        }

        if (impactDamage > 0f)
        {
            TakeHeavyFrontDamage(impactDamage, hitPoint);
        }

        ChapterOneEffects.TryPlay(ChapterOneEffect.KickImpact, hitPoint, effectDir);
        if (IsDead)
        {
            if (NativeDeathActive)
            {
                return true;
            }
            return BeginTerminalDirectionalKnockdown(source, travelScale, false, 0, effectDir, true, dominoDepth);
        }

        if (nativeCombatPhase == NativeCombatPhase.LegTrap)
        {
            CancelNativeCombat(true);
        }
        else if (NativeCombatActive)
        {
            CancelNativeCombat(true);
        }

        return BeginNativeKnockdown(source, false, travelScale, false, 0, effectDir, true, dominoDepth);
    }

    private bool BeginNativeKnockdown(Vector3 source, bool dying, float travelScale = 1f, bool fromKick = false, int kneelSide = 0,
        Vector3 travelDirectionOverride = default, bool redirectTravel = false, int dominoDepth = 0, bool releaseWeapon = false)
    {
        Vector3 local = transform.InverseTransformDirection(source - transform.position);
        string motion = "Native_1015";
        nativeLandingMotion = "Native_1016";
        nativeDownFaceUp = true;
        if (fromKick && kneelSide == 1 && TryReadNativeCombatTrack("Ganado_1100", out _))
        {
            motion = "Ganado_1100";
            nativeLandingMotion = "Ganado_1101";
            nativeDownFaceUp = true;
        }
        else if (fromKick && kneelSide == 2 && TryReadNativeCombatTrack("Ganado_1105", out _))
        {
            motion = "Ganado_1105";
            nativeLandingMotion = "Ganado_1106";
            nativeDownFaceUp = true;
        }
        else if (local.z < -Mathf.Abs(local.x))
        {
            motion = "Native_1030";
            nativeLandingMotion = "Native_1031";
            nativeDownFaceUp = false;
        }
        else if (Mathf.Abs(local.x) > Mathf.Abs(local.z))
        {
            nativeDownFaceUp = false;
            if (local.x < 0f)
            {
                motion = "Native_1040";
                nativeLandingMotion = "Native_1041";
            }
            else
            {
                motion = "Native_1060";
                nativeLandingMotion = "Native_1061";
            }
        }
        if (!TryReadNativeCombatTrack(motion, out var track))
        {
            return false;
        }
        CancelNativeCombat(false);
        ActionHandle handle = ActionCoordinator.BeginNativeCombat(false);
        if (!handle.Valid)
        {
            return false;
        }
        nativeCombatAction = handle;
        if (releaseWeapon && missionEnemyType == MissionEnemyType.Ganado && !host.IsPhaseFourPlagaActive)
        {
            host.ReleaseWeaponForTransformation();
        }
        nativeCombatOrientation = transform.rotation * Quaternion.Inverse(track.Sample(0f).rotation);
        nativeKnockdownTravelScale = travelScale;
        nativeKickKnockdown = fromKick;
        nativeRedirectKnockdownTravel = fromKick || redirectTravel;
        nativeWallImpactTriggered = false;
        nativeWallImpactFallsToKneel = false;
        nativeWallImpactFaceUpRise = false;
        nativeKnockdownDominoDepth = dominoDepth;
        dominoWallProbeSuppressUntil = 0f;
        nativeDominoHitAllies.Clear();
        Vector3 planarTravel = Vector3.ProjectOnPlane(travelDirectionOverride, Vector3.up);
        if (planarTravel.sqrMagnitude > 0.0001f)
        {
            nativeKickTravelDirection = planarTravel.normalized;
        }
        else
        {
            nativeKickTravelDirection = Vector3.ProjectOnPlane(transform.position - source, Vector3.up).normalized;
        }
        if (dying)
        {
            RevivalModule.SetPendingDyingAnimation(true);
        }
        else if (revivalModule != null)
        {
            revivalModule.SetPendingDyingAnimation(false);
        }
        pendingHit = false;
        pendingCrawl = false;
        pendingStandUp = false;
        standUpFinished = false;
        pendingTripOver = false;
        ClearNativeBodyReaction();
        SetNativeCombatTrack(track, NativeCombatPhase.Falling);
        return true;
    }

    internal static string ResolveNativeWallImpactMotion(Vector3 forward, Vector3 wallNormal, bool burstKnockdown,
        out bool faceTowardWall, out bool fallsToKneel)
    {
        Vector3 forwardXZ = Vector3.ProjectOnPlane(forward, Vector3.up);
        Vector3 wallNormalXZ = Vector3.ProjectOnPlane(wallNormal, Vector3.up);
        float dot = 1f;
        if (forwardXZ.sqrMagnitude > 0.0001f && wallNormalXZ.sqrMagnitude > 0.0001f)
        {
            dot = Vector3.Dot(forwardXZ.normalized, wallNormalXZ.normalized);
        }

        // dot < 0 表示角色正朝墙面撞去（正面撞墙），否则为背朝墙面撞去（背部撞墙）。
        faceTowardWall = dot < 0f;
        fallsToKneel = burstKnockdown;
        if (burstKnockdown)
        {
            if (faceTowardWall)
            {
                return "Ganado_1410";
            }
            else
            {
                return "Ganado_1411";
            }
        }

        if (faceTowardWall)
        {
            return "Ganado_0620";
        }
        else
        {
            return "Ganado_0621";
        }
    }

    internal bool TryBeginStandingWallImpact(VillagerController.NativeWallContactInfo wallContact)
    {
        if (!wallContact.hitWall || nativeCombatProfile == null || IsDead || IsQTEControlled
            || missionEnemyType != MissionEnemyType.Ganado || NativeCombatActive
            || host.IsNavigationTraversalProtected || permanentCrawl || pendingCrawl
            || Time.time < standingWallImpactCooldownUntil)
        {
            return false;
        }

        string motion = ResolveNativeWallImpactMotion(transform.forward, wallContact.wallNormal, false,
            out bool faceTowardWall, out bool fallsToKneel);
        if (!TryReadNativeCombatTrack(motion, out ChapterOnePairMotion.Track track))
        {
            return false;
        }

        ActionHandle handle = ActionCoordinator.BeginNativeCombat(false);
        if (!handle.Valid)
        {
            return false;
        }

        nativeCombatAction = handle;
        nativeWallImpactTriggered = true;
        nativeWallImpactFallsToKneel = fallsToKneel;
        nativeWallImpactFaceUpRise = !faceTowardWall;
        nativeDownFaceUp = !faceTowardWall;
        Vector3 wallNormalXZ = Vector3.ProjectOnPlane(wallContact.wallNormal, Vector3.up);
        if (wallNormalXZ.sqrMagnitude > 0.0001f)
        {
            nativeWallImpactNormal = wallNormalXZ.normalized;
        }
        else
        {
            nativeWallImpactNormal = Vector3.zero;
        }
        standingWallImpactCooldownUntil = Time.time + 4.5f;
        nativeKnockdownTravelScale = 1f;
        nativeKickKnockdown = false;
        nativeRedirectKnockdownTravel = false;
        pendingHit = false;
        pendingCrawl = false;
        pendingStandUp = false;
        standUpFinished = false;
        pendingTripOver = false;
        ClearNativeBodyReaction();

        Quaternion targetFacing = ResolveWallAlignedFacing(wallContact.wallNormal, faceTowardWall);
        nativeCombatOrientation = targetFacing * Quaternion.Inverse(track.Sample(0f).rotation);
        SetNativeCombatTrack(track, NativeCombatPhase.WallImpact);
        host.CommitNativeCombatMotion(nativeCombatAction, nativeWallImpactNormal * 0.10f,
            targetFacing, 0f, false, out _, out _);
        return true;
    }

    private bool TryBeginFallingWallImpact(VillagerController.NativeWallContactInfo wallContact)
    {
        if (!wallContact.hitWall || nativeWallImpactTriggered || IsQTEControlled
            || missionEnemyType != MissionEnemyType.Ganado || host.IsNavigationTraversalProtected)
        {
            return false;
        }

        string motion = ResolveNativeWallImpactMotion(transform.forward, wallContact.wallNormal, true,
            out bool faceTowardWall, out bool fallsToKneel);
        if (!TryReadNativeCombatTrack(motion, out ChapterOnePairMotion.Track track))
        {
            return false;
        }

        nativeWallImpactTriggered = true;
        nativeWallImpactFallsToKneel = fallsToKneel;
        nativeWallImpactFaceUpRise = !faceTowardWall;
        nativeDownFaceUp = !faceTowardWall;
        Vector3 wallNormalXZ = Vector3.ProjectOnPlane(wallContact.wallNormal, Vector3.up);
        if (wallNormalXZ.sqrMagnitude > 0.0001f)
        {
            nativeWallImpactNormal = wallNormalXZ.normalized;
        }
        else
        {
            nativeWallImpactNormal = Vector3.zero;
        }
        nativeKickKnockdown = false;
        nativeRedirectKnockdownTravel = false;
        Quaternion targetFacing = ResolveWallAlignedFacing(wallContact.wallNormal, faceTowardWall);
        nativeCombatOrientation = targetFacing * Quaternion.Inverse(track.Sample(0f).rotation);
        SetNativeCombatTrack(track, NativeCombatPhase.WallImpact);
        host.CommitNativeCombatMotion(nativeCombatAction, nativeWallImpactNormal * 0.12f,
            targetFacing, 0f, false, out _, out _);
        return true;
    }

    private Quaternion ResolveWallAlignedFacing(Vector3 wallNormal, bool faceTowardWall)
    {
        Vector3 wallNormalXZ = Vector3.ProjectOnPlane(wallNormal, Vector3.up);
        if (wallNormalXZ.sqrMagnitude <= 0.0001f)
        {
            return transform.rotation;
        }
        wallNormalXZ.Normalize();
        if (faceTowardWall)
        {
            return Quaternion.LookRotation(-wallNormalXZ, Vector3.up);
        }
        else
        {
            return Quaternion.LookRotation(wallNormalXZ, Vector3.up);
        }
    }

    internal bool TryBeginPairedGroundRecovery()
    {
        if (IsDead || IsQTEControlled || !TryReadNativeCombatTrack("Native_3500", out var track))
        {
            return false;
        }
        CancelNativeCombat(false);
        ActionHandle handle = ActionCoordinator.BeginNativeCombat(false);
        if (!handle.Valid)
        {
            return false;
        }
        nativeCombatAction = handle;
        nativeCombatOrientation = transform.rotation * Quaternion.Inverse(track.Sample(0f).rotation);
        nativeKnockdownTravelScale = 1f;
        nativeKickKnockdown = false;
        pendingHit = false;
        pendingStandUp = false;
        ClearNativeBodyReaction();
        SetNativeCombatTrack(track, NativeCombatPhase.Rising);
        return true;
    }

    internal bool BeginPairedSurvivorContinuation(ChapterOnePairMotion.Track enemyTrack, float startTime, AnimationClip followUpRiseClip = null)
    {
        if (IsDead || IsQTEControlled || host == null || ActionCoordinator == null || enemyTrack == null || enemyTrack.clip == null)
        {
            return false;
        }

        float clipLength = enemyTrack.clip.length;
        float clampedTime = Mathf.Clamp(startTime, 0f, clipLength);
        bool hasPrimaryRemaining = clampedTime < clipLength - 0.02f;
        if (!hasPrimaryRemaining && followUpRiseClip == null)
        {
            return false;
        }

        CancelNativeCombat(false);
        ActionHandle handle = ActionCoordinator.BeginNativeCombat(false);
        if (!handle.Valid)
        {
            return false;
        }

        nativeCombatAction = handle;
        nativeKnockdownTravelScale = 1f;
        nativeKickKnockdown = false;
        pendingHit = false;
        pendingStandUp = false;
        ClearNativeBodyReaction();
        nativeCombatContinuationResumeChase = true;

        if (!hasPrimaryRemaining && followUpRiseClip != null)
        {
            StartClipOnlyRiseContinuation(followUpRiseClip);
            return true;
        }

        pendingFollowUpRiseClip = followUpRiseClip;
        Pose initialSample = enemyTrack.Sample(clampedTime);
        nativeCombatOrientation = transform.rotation * Quaternion.Inverse(initialSample.rotation);
        nativeCombatPhase = NativeCombatPhase.GrabRecovery;
        nativeCombatTrack = enemyTrack;
        nativeCombatTime = clampedTime;
        nativeDownElapsed = 0f;
        nativeCombatPreviousSample = initialSample;
        bool blendOut = pendingFollowUpRiseClip == null;
        AnimationPresenter.PresentNativeCombat(enemyTrack.clip, clampedTime, blendOut, 0f);
        return true;
    }

    private void StartClipOnlyRiseContinuation(AnimationClip riseClip)
    {
        pendingFollowUpRiseClip = null;
        var track = new ChapterOnePairMotion.Track
        {
            clip = riseClip,
            positions = new Vector3[] { Vector3.zero, Vector3.zero },
            rotations = new Quaternion[] { Quaternion.identity, Quaternion.identity }
        };
        Quaternion alignedRotation = transform.rotation;
        // SalvadorPair_SawKneel1020 尾帧躯干（Hip→Head）在局部空间沿 -Z，而 Salvador_3500 首帧沿 +Z；
        // 切换起身片段前按当前趴地躯干的世界方向对齐根朝向，防止切段瞬间原地旋转 180°。
        if (salvadorFaceDownRiseClip != null && riseClip == salvadorFaceDownRiseClip)
        {
            Vector3 liveSpineForward = ChapterOneRootActor.ReadGroundBodySpineForward(transform);
            if (liveSpineForward.sqrMagnitude > 0.001f)
            {
                alignedRotation = Quaternion.LookRotation(liveSpineForward, Vector3.up);
            }
        }
        if (Quaternion.Angle(transform.rotation, alignedRotation) > 0.1f)
        {
            host.CommitNativeCombatMotion(nativeCombatAction, Vector3.zero, alignedRotation, 0f, false, out _);
        }
        nativeCombatOrientation = alignedRotation;
        AnimationPresenter.BlendSurvivorContinuationRise(riseClip, AnimationLayerFadeConfig.PairedSurvivorContinuationBlendSeconds);
        SetNativeCombatTrack(track, NativeCombatPhase.Rising);
    }

    private void SetNativeCombatTrack(ChapterOnePairMotion.Track track, NativeCombatPhase phase, float entryBlendSeconds = 0f)
    {
        if (phase == NativeCombatPhase.GrabRecovery && nativeCombatPhase == NativeCombatPhase.Grab)
        {
            AnimationPresenter.BlendMissedGrab(track.clip);
        }
        else if (phase == NativeCombatPhase.Grab && HealthModule.LifePhase == EnemyLifePhase.Revived)
        {
            AnimationPresenter.BlendRevivedGaitExit(track.clip);
        }
        nativeCombatPhase = phase;
        nativeCombatTrack = track;
        nativeCombatTime = 0f;
        nativeDownElapsed = 0f;
        if (revivalModule != null)
        {
            revivalModule.ResetEventCursor();
        }
        nativeCombatPreviousSample = track.Sample(0f);
        if (phase == NativeCombatPhase.Falling)
        {
            nativeFallLandingTime = ReadNativeFallLandingTime(track);
        }
        if (phase == NativeCombatPhase.Falling)
        {
            entryBlendSeconds = 0.08f;
        }
        AnimationPresenter.PresentNativeCombat(track.clip, 0f, false, entryBlendSeconds);
    }

    private bool SwitchNativeCombatTrack(string motion, NativeCombatPhase phase)
    {
        if (!TryReadNativeCombatTrack(motion, out var track))
        {
            CancelNativeCombat(true);
            return false;
        }
        nativeCombatOrientation = transform.rotation * Quaternion.Inverse(track.Sample(0f).rotation);
        SetNativeCombatTrack(track, phase);
        return true;
    }

    private static float ReadNativeFallLandingTime(ChapterOnePairMotion.Track track)
    {
        // 原起手包含高处跌落尾段；平地按源根轨越过落地平面切换，再确认场景支撑。
        int peak = 0;
        for (int frame = 1; frame < track.positions.Length; frame++)
        {
            if (track.positions[frame].y > track.positions[peak].y)
            {
                peak = frame;
            }
        }
        for (int frame = peak + 1; frame < track.positions.Length; frame++)
        {
            if (track.positions[frame].y <= track.positions[0].y)
            {
                return frame / track.clip.frameRate;
            }
        }
        return track.clip.length;
    }

    internal void SuspendNativeCombatForGroundFinisher()
    {
        // 即使配对在同一帧取消，倒地动作也要在下一帧重新领取凭证。
        if (NativeCombatActive)
        {
            nativePairSuspended = true;
        }
    }

    internal bool TickNativeCombat()
    {
        if (!NativeCombatActive)
        {
            ResumePendingRevival();
        }
        if (!NativeCombatActive)
        {
            return false;
        }
        if (IsQTEControlled)
        {
            nativePairSuspended = true;
            AnimationPresenter.StopNativeCombat();
            if (revivalModule != null)
            {
                revivalModule.ResetEventCursor();
            }
            return true;
        }
        if (nativePairSuspended && !IsDead)
        {
            nativePairSuspended = false;
            nativeCombatAction = ActionCoordinator.BeginNativeCombat(false);
        }
        if (IsDead || !nativeCombatAction.Valid || nativeCombatAction != ActionCoordinator.CurrentHandle)
        {
            CancelNativeCombat(false);
            return false;
        }
        if (Time.deltaTime <= 0f)
        {
            return true;
        }
        float previousTime = nativeCombatTime;
        nativeCombatTime = Mathf.Min(nativeCombatTime + Time.deltaTime, nativeCombatTrack.clip.length);
        if (nativeCombatPhase == NativeCombatPhase.DyingEntry || nativeCombatPhase == NativeCombatPhase.DyingLoop || nativeCombatPhase == NativeCombatPhase.Reviving)
        {
            PlayRevivalMarkers(previousTime, nativeCombatTime);
        }
        Pose sample = nativeCombatTrack.Sample(nativeCombatTime);
        Vector3 displacement = nativeCombatOrientation * (sample.position - nativeCombatPreviousSample.position);
        Vector3 sourceDelta = displacement;
        Vector3 planar = Vector3.ProjectOnPlane(displacement, Vector3.up);
        if (nativeRedirectKnockdownTravel && (nativeCombatPhase == NativeCombatPhase.Falling || nativeCombatPhase == NativeCombatPhase.Landing)
            && nativeKickTravelDirection.sqrMagnitude > .001f)
        {
            planar = nativeKickTravelDirection * planar.magnitude;
        }
        float lift = 0f;
        if (nativeCombatPhase == NativeCombatPhase.Falling)
        {
            displacement = planar * nativeKnockdownTravelScale;
            if (nativeKickKnockdown && nativeCombatTime < nativeFallLandingTime)
            {
                lift = ReadKickLift(nativeCombatTrack, sample);
            }
        }
        if (nativeCombatPhase == NativeCombatPhase.Landing)
        {
            // 原 KneelDown 落地节点的 GroundAdsorberLimitSpeedXZ 为 1。
            displacement = Vector3.ClampMagnitude(planar * nativeKnockdownTravelScale, Time.deltaTime);
        }
        else if (nativeCombatPhase == NativeCombatPhase.WallImpact && nativeWallImpactNormal.sqrMagnitude > 0.0001f)
        {
            float intoWall = Vector3.Dot(planar, -nativeWallImpactNormal);
            if (intoWall > 0f)
            {
                planar += nativeWallImpactNormal * intoWall;
            }
            displacement = planar;
        }
        Quaternion facing = nativeCombatOrientation * sample.rotation;
        bool findingLanding = nativeCombatPhase == NativeCombatPhase.Falling || nativeCombatPhase == NativeCombatPhase.Landing;
        Vector3 startPosition = transform.position;
        bool moved = host.CommitNativeCombatMotion(nativeCombatAction, displacement, facing, lift, findingLanding, out bool onSupport, out VillagerController.NativeWallContactInfo wallContact);
        if (showNativeMotionTrace && Debug.isDebugBuild)
        {
            Vector3 origin = startPosition + Vector3.up * .05f;
            Vector3 actual = transform.position + Vector3.up * .05f;
            Debug.DrawLine(origin, origin + sourceDelta, Color.green, 2f);
            Debug.DrawLine(origin, actual, Color.blue, 2f);
            if (wallContact.hitWall)
            {
                Debug.DrawLine(actual, origin + displacement, Color.yellow, 2f);
            }
            else if (!moved)
            {
                Debug.DrawLine(actual, origin + displacement, Color.red, 2f);
            }
        }
        nativeCombatPreviousSample = sample;
        bool hitRearAllyThisFrame = false;
        if (nativeCombatPhase == NativeCombatPhase.Falling && nativeKnockdownDominoDepth < 2)
        {
            Vector3 allyProbeDir = Vector3.ProjectOnPlane(planar, Vector3.up);
            if (allyProbeDir.sqrMagnitude <= 0.00001f && nativeKickTravelDirection.sqrMagnitude > 0.0001f)
            {
                allyProbeDir = nativeKickTravelDirection;
            }
            if (allyProbeDir.sqrMagnitude > 0.0001f
                && host.TryDetectKnockbackAllyContact(allyProbeDir.normalized, 0.22f, nativeDominoHitAllies, out VillagerController rearAlly))
            {
                nativeDominoHitAllies.Add(rearAlly);
                int nextDepth = nativeKnockdownDominoDepth + 1;
                float childTravelScale = 0.72f;
                if (nextDepth >= 2)
                {
                    childTravelScale = 0.48f;
                }
                Vector3 impactDir = allyProbeDir.normalized;
                Vector3 dominoSource = rearAlly.transform.position - impactDir;
                if (rearAlly.combatModule != null
                    && rearAlly.combatModule.TryBeginDominoKnockdown(dominoSource, impactDir, childTravelScale, nextDepth, 8f))
                {
                    nativeKnockdownTravelScale *= 0.55f;
                }
                dominoWallProbeSuppressUntil = Time.time + 0.15f;
                hitRearAllyThisFrame = true;
            }
        }

        bool canCheckWallImpact = !nativeWallImpactTriggered && !hitRearAllyThisFrame && Time.time >= dominoWallProbeSuppressUntil
            && (nativeCombatPhase == NativeCombatPhase.Falling
                || (nativeCombatPhase == NativeCombatPhase.Landing && nativeCombatTime <= 0.25f && (nativeKickKnockdown || nativeRedirectKnockdownTravel)));
        if (canCheckWallImpact && !wallContact.hitWall)
        {
            Vector3 probeDir = Vector3.zero;
            if (planar.sqrMagnitude > 0.00001f)
            {
                probeDir = planar.normalized;
            }
            else if (nativeCombatPhase == NativeCombatPhase.Falling && nativeCombatTime <= 0.20f && nativeKickTravelDirection.sqrMagnitude > 0.0001f)
            {
                probeDir = nativeKickTravelDirection.normalized;
            }

            if (probeDir.sqrMagnitude > 0.0001f)
            {
                host.TryProbeAdjacentWallContact(probeDir, 0.22f, out wallContact);
            }
        }

        if (canCheckWallImpact && wallContact.hitWall)
        {
            if (TryBeginFallingWallImpact(wallContact))
            {
                return true;
            }
        }
        float poseTime = nativeCombatTime;
        if (nativeCombatPhase == NativeCombatPhase.Falling && !onSupport)
        {
            poseTime = Mathf.Min(poseTime, Mathf.Max(0f, nativeFallLandingTime - 1f / nativeCombatTrack.clip.frameRate));
        }
        float entryBlendSeconds = 0f;
        if (nativeCombatPhase == NativeCombatPhase.Falling)
        {
            entryBlendSeconds = 0.08f;
        }
        string currentClipName = nativeCombatTrack.clip.name;
        float releaseEndTime = -1f;
        bool releaseNearGrabMiss = false;
        if (nativeCombatPhase == NativeCombatPhase.Grab)
        {
            if (currentClipName == "Native_2000")
            {
                releaseNearGrabMiss = true;
                float missReleaseTime;
                if (AnimationClipEventWindowUtility.TryGetFirstEventTime(
                    nativeCombatTrack.clip,
                    NativeAnimationEventNames.GrabMissRelease,
                    out missReleaseTime))
                {
                    releaseEndTime = Mathf.Min(missReleaseTime, nativeCombatTrack.clip.length);
                }
            }
            else if (currentClipName == "Native_2090")
            {
                releaseNearGrabMiss = true;
            }
        }
        bool shouldReleaseBlendOut = (nativeCombatPhase == NativeCombatPhase.GrabRecovery && pendingFollowUpRiseClip == null)
            || (nativeCombatPhase == NativeCombatPhase.Rising && nativeCombatContinuationResumeChase)
            || releaseNearGrabMiss;
        AnimationPresenter.PresentNativeCombat(nativeCombatTrack.clip, poseTime, shouldReleaseBlendOut, entryBlendSeconds, releaseEndTime);
        if (nativeCombatPhase == NativeCombatPhase.LegTrap && enemyTrap != null)
        {
            enemyTrap.SampleEnemy(poseTime);
        }

        if (nativeCombatPhase == NativeCombatPhase.LegTrap)
        {
            float trapReleaseTime;
            if (AnimationClipEventWindowUtility.TryGetFirstEventTime(
                nativeCombatTrack.clip,
                NativeAnimationEventNames.LegTrapRelease,
                out trapReleaseTime) && nativeCombatTime >= trapReleaseTime)
            {
                ReleaseEnemyTrap();
            }
        }
        if (nativeCombatPhase == NativeCombatPhase.Falling)
        {
            if ((onSupport && nativeCombatTime >= nativeFallLandingTime)
                || nativeCombatTime >= nativeFallLandingTime + 0.75f)
            {
                if (onSupport && AudioManager.HasInstance)
                {
                    AudioManager.Instance.PlayBodyGround(transform, false, Physics.DefaultRaycastLayers);
                }
                AdvanceNativeCombatPhase();
            }
            return true;
        }
        if (findingLanding && !onSupport && nativeCombatTime < nativeFallLandingTime + 0.85f)
        {
            return true;
        }

        bool isGrabPhase = nativeCombatPhase == NativeCombatPhase.Grab || nativeCombatPhase == NativeCombatPhase.GrabRecovery;
        if (isGrabPhase && !host.HasPhysicalEnemySupport())
        {
            EnemyWindowTraversal traversal = host.ArchitectureReadSpecialTraversal;
            CancelNativeCombat(true);
            if (traversal != null)
            {
                traversal.TryBeginUnsupportedDrop();
            }
            return true;
        }

        if (!moved && nativeCombatPhase == NativeCombatPhase.Grab)
        {
            nativeGrabContactChecked = true;
        }
        if (nativeCombatPhase == NativeCombatPhase.DyingLoop)
        {
            RevivalModule.TickDyingLoop(nativeCombatTime >= nativeCombatTrack.clip.length);
            return true;
        }
        // 倒地等待独立计时，让短动作也留出接近和补刀的时间。
        if (nativeCombatPhase == NativeCombatPhase.Down)
        {
            nativeDownElapsed += Time.deltaTime;
            if (nativeDownElapsed >= 2f)
            {
                AdvanceNativeCombatPhase();
            }
            return true;
        }
        float grabWindowEndTime;
        bool hasGrabWindowEnd = TryGetLastGrabWindowEndTime(nativeCombatTrack.clip, out grabWindowEndTime);
        if (nativeCombatPhase == NativeCombatPhase.Grab && currentClipName == "Native_2100"
            && hasGrabWindowEnd && nativeCombatTime > grabWindowEndTime)
        {
            nativeGrabContactChecked = true;
            SwitchNativeCombatTrack("Native_2110", NativeCombatPhase.GrabRecovery);
        }
        else if (nativeCombatPhase == NativeCombatPhase.Grab && currentClipName == "Native_2000")
        {
            if (hasGrabWindowEnd && nativeCombatTime > grabWindowEndTime)
            {
                nativeGrabContactChecked = true;
            }
            if (releaseEndTime > 0f && nativeCombatTime >= releaseEndTime)
            {
                AdvanceNativeCombatPhase();
            }
            else if (nativeCombatTime >= nativeCombatTrack.clip.length)
            {
                AdvanceNativeCombatPhase();
            }
        }
        else if (nativeCombatPhase == NativeCombatPhase.Grab && currentClipName == "Native_2090")
        {
            if (hasGrabWindowEnd && nativeCombatTime > grabWindowEndTime)
            {
                nativeGrabContactChecked = true;
            }
            if (nativeCombatTime >= nativeCombatTrack.clip.length)
            {
                AdvanceNativeCombatPhase();
            }
        }
        else if (nativeCombatTime >= nativeCombatTrack.clip.length)
        {
            AdvanceNativeCombatPhase();
        }
        return true;
    }

    private static float ReadKickLift(ChapterOnePairMotion.Track track, Pose sample)
    {
        // 悬空高度取自倒地根轨，并限制到村庄地面探测能连续跟踪的范围。
        return Mathf.Clamp(sample.position.y - track.positions[0].y, 0f, .36f);
    }

    private void AdvanceNativeCombatPhase()
    {
        if (pendingFollowUpRiseClip != null)
        {
            AnimationClip riseClip = pendingFollowUpRiseClip;
            StartClipOnlyRiseContinuation(riseClip);
            return;
        }

        if (nativeCombatPhase == NativeCombatPhase.Falling)
        {
            SwitchNativeCombatTrack(nativeLandingMotion, NativeCombatPhase.Landing);
        }
        else if (nativeCombatPhase == NativeCombatPhase.Landing)
        {
            if (AudioManager.HasInstance && host.HasPhysicalEnemySupport())
            {
                AudioManager.Instance.PlayBodyGround(transform, true, Physics.DefaultRaycastLayers);
            }
            string motion = "Native_3001";
            NativeCombatPhase next = NativeCombatPhase.Down;
            if (nativeDownFaceUp)
            {
                motion = "Native_3011";
            }
            if (revivalModule != null && revivalModule.ConsumePendingDyingAnimation())
            {
                next = NativeCombatPhase.DyingEntry;
                motion = EnemyRevivalModule.ResolveDyingEntryMotion(nativeDownFaceUp);
            }
            SwitchNativeCombatTrack(motion, next);
        }
        else if (nativeCombatPhase == NativeCombatPhase.DyingEntry)
        {
            host.ReleaseWeaponForTransformation();
            string motion = EnemyRevivalModule.ResolveDyingLoopMotion(nativeDownFaceUp);
            SwitchNativeCombatTrack(motion, NativeCombatPhase.DyingLoop);
        }
        else if (nativeCombatPhase == NativeCombatPhase.WallImpact)
        {
            if (!nativeWallImpactFallsToKneel)
            {
                CancelNativeCombat(true);
                return;
            }

            bool enterDyingAfterWallImpact = IsDead;
            if (!enterDyingAfterWallImpact && revivalModule != null)
            {
                enterDyingAfterWallImpact = revivalModule.ConsumePendingDyingAnimation();
            }

            if (enterDyingAfterWallImpact)
            {
                string deathMotion = EnemyRevivalModule.ResolveDyingEntryMotion(nativeWallImpactFaceUpRise);
                SwitchNativeCombatTrack(deathMotion, NativeCombatPhase.DyingEntry);
                return;
            }

            string riseMotion = "Native_3500";
            if (nativeWallImpactFaceUpRise)
            {
                riseMotion = "Native_3510";
            }
            if (TryReadNativeCombatTrack(riseMotion, out ChapterOnePairMotion.Track riseTrack) && riseTrack.clip != null)
            {
                AnimationPresenter.BlendSurvivorContinuationRise(riseTrack.clip, AnimationLayerFadeConfig.PairedSurvivorContinuationBlendSeconds);
                nativeCombatOrientation = transform.rotation * Quaternion.Inverse(riseTrack.Sample(0f).rotation);
                SetNativeCombatTrack(riseTrack, NativeCombatPhase.Rising);
            }
            else
            {
                CancelNativeCombat(true);
            }
        }
        else if (nativeCombatPhase == NativeCombatPhase.Down)
        {
            string motion = "Native_3500";
            if (nativeDownFaceUp)
            {
                motion = "Native_3510";
            }
            SwitchNativeCombatTrack(motion, NativeCombatPhase.Rising);
        }
        else
        {
            if (nativeCombatPhase == NativeCombatPhase.Reviving)
            {
                if (RevivalModule.TryCompleteRevival())
                {
                    bodyTechniquePoise = Vector3.zero;
                    accumulatedPoiseDamage = 0f;
                    UpdateHealthAnimationParameter();
                    CancelNativeCombat(true);
                    AnimationPresenter.PresentRevivalExit();
                    return;
                }
            }
            CancelNativeCombat(true);
        }
    }

    private void CheckNativeGrabContact()
    {
        if (!HasGrabWindup || nativeGrabContactChecked || nativeGrabTarget == null || host.BlocksUnarmedGrab
            || nativeGrabTarget.currentState == LeonState.Dead || IsDead || IsQTEControlled)
        {
            return;
        }
        bool inContactWindow = IsGrabContactWindowActive(nativeCombatTrack.clip, nativeCombatTime);
        if (!inContactWindow || nativeGrabHands == null || !HasClearLineToPlayer(false, 3f)
            || Mathf.Abs(nativeGrabTarget.transform.position.y - transform.position.y) > .28f)
        {
            return;
        }
        if (nativeGrabKind == QTEKind.RearBiteNeck)
        {
            if (!VillagerQTEParticipant.IsValidRearGrabGeometry(
                transform.position,
                transform.forward,
                nativeGrabTarget.transform.position,
                nativeGrabTarget.transform.forward,
                nativeGrabTarget.IsCrouching))
            {
                return;
            }
        }
        if (!nativeGrabTarget.TryGetCurrentWorldCapsule(out Vector3 top, out Vector3 bottom, out float radius))
        {
            return;
        }
        bool touching = false;
        foreach (Transform joint in nativeGrabHands)
        {
            if (joint == null)
            {
                continue;
            }
            Vector3 axis = top - bottom;
            float along = 0f;
            if (axis.sqrMagnitude > .0001f)
            {
                along = Mathf.Clamp01(Vector3.Dot(joint.position - bottom, axis) / axis.sqrMagnitude);
            }
            float reach = radius + .18f;
            if ((joint.position - bottom - axis * along).sqrMagnitude <= reach * reach)
            {
                touching = true;
                break;
            }
        }
        if (!touching)
        {
            return;
        }
        var participant = host.GetComponent<VillagerQTEParticipant>();
        var coordinator = nativeGrabTarget.GetComponent<IPlayerQTEGateway>();
        if (participant == null || coordinator == null)
        {
            return;
        }
        nativeGrabContactChecked = true;
        participant.BeginConfirmedGrabContact(nativeCombatAction, nativeGrabTarget, nativeGrabKind);
        bool started = coordinator.TryStart(nativeGrabKind, participant, out _);
        participant.EndConfirmedGrabContact();
        if (EnemyAIManager.Instance != null)
        {
            EnemyAIManager.Instance.CompleteQTEAttempt(host, nativeGrabKind, started);
        }
        if (started)
        {
            CancelNativeCombat(false);
        }
    }

    internal void CancelNativeCombat(bool resume)
    {
        if (!NativeCombatActive)
        {
            return;
        }
        ActionHandle old = nativeCombatAction;
        bool grab = nativeCombatPhase == NativeCombatPhase.Grab || nativeCombatPhase == NativeCombatPhase.GrabRecovery;
        bool recoverMovement = !grab || nativeCombatContinuationResumeChase;
        ReleaseEnemyTrap();
        nativeCombatPhase = NativeCombatPhase.None;
        nativeCombatAction = default;
        nativeCombatTrack = null;
        pendingFollowUpRiseClip = null;
        nativeCombatContinuationResumeChase = false;
        nativePairSuspended = false;
        nativeGrabTarget = null;
        nativeRedirectKnockdownTravel = false;
        nativeWallImpactTriggered = false;
        nativeWallImpactFallsToKneel = false;
        nativeWallImpactFaceUpRise = false;
        nativeWallImpactNormal = Vector3.zero;
        nativeKnockdownDominoDepth = 0;
        dominoWallProbeSuppressUntil = 0f;
        nativeDominoHitAllies.Clear();
        AnimationPresenter.StopNativeCombat();
        if (revivalModule != null)
        {
            revivalModule.OnNativeCombatCanceled();
        }
        if (grab && !recoverMovement && EnemyAIManager.Instance != null)
        {
            EnemyAIManager.Instance.CompleteQTEAttempt(host, nativeGrabKind, false);
        }
        if (resume)
        {
            ActionCoordinator.EndNativeCombat(old, recoverMovement);
        }
    }
}
