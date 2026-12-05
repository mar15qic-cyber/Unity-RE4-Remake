using GameArchitecture;
using RE4.ChapterOne;
using UnityEngine;

public sealed partial class EnemyCombatModule
{
    private ChapterOnePairMotion.Track nativeDeathTrack;
    private string nativeDeathLanding;
    private float nativeDeathTime;
    private bool nativeDeathFrozen;
    private float assassinationEndTime;
    private Pose nativeDeathPreviousSample;
    private Quaternion nativeDeathOrientation;
    private ActionHandle nativeDeathAction;
    private float nativeDeathTravelScale = 1f;
    private bool nativeKickDeath;
    private bool nativeRedirectDeathTravel;
    private bool nativeDeathWallImpactTriggered;
    private bool nativeDeathWallCollapsePending;
    private bool nativeDeathWallImpactFaceUp;
    private int nativeDeathDominoDepth;
    private float nativeDeathDominoWallSuppressUntil;
    private readonly System.Collections.Generic.HashSet<VillagerController> nativeDeathDominoHitAllies = new System.Collections.Generic.HashSet<VillagerController>();
    private Vector3 nativeDeathWallImpactNormal;
    private Vector3 nativeDeathTravelDirection;
    internal bool NativeDeathActive => nativeDeathTrack != null;
    internal bool NativeDeathPoseReady => NativeDeathActive && (nativeDeathFrozen ||
        (!nativeDeathWallCollapsePending && string.IsNullOrEmpty(nativeDeathLanding) && nativeDeathTime >= nativeDeathTrack.clip.length));

    internal void ContinueAssassinationDeath(ChapterOnePairMotion.Track track, float time, float endTime)
    {
        if (!host.IsDead || track == null || track.clip == null)
        {
            return;
        }
        nativeDeathTrack = track;
        assassinationEndTime = Mathf.Min(endTime, track.clip.length);
        nativeDeathTime = Mathf.Clamp(time, 0f, assassinationEndTime);
        nativeDeathFrozen = nativeDeathTime >= assassinationEndTime;
        nativeDeathLanding = null;
        nativeKickDeath = false;
        nativeDeathWallCollapsePending = false;
        nativeDeathWallImpactFaceUp = false;
        nativeDeathDominoDepth = 0;
        nativeDeathDominoWallSuppressUntil = 0f;
        nativeDeathDominoHitAllies.Clear();
        nativeDeathPreviousSample = track.Sample(nativeDeathTime);
        nativeDeathOrientation = transform.rotation * Quaternion.Inverse(nativeDeathPreviousSample.rotation);
        nativeDeathTravelScale = 1f;
        // 配对释放后，遗体的位移和地面支撑使用死亡动作的凭证。
        ActionCoordinator.ApproveMotionMode(EnemyMovementMode.FullRootMotion);
        BindNativeDeathAction();
        AnimationPresenter.SetPlaySpeed(1f);
        AnimationPresenter.PresentNativeCombat(track.clip, nativeDeathTime);
    }

    internal void PrepareNativeDeathPresentation()
    {
        if (nativeCombatTrack == null || IsQTEControlled
            || nativeCombatPhase == NativeCombatPhase.Grab || nativeCombatPhase == NativeCombatPhase.GrabRecovery
            || (nativeCombatPhase == NativeCombatPhase.Rising || nativeCombatPhase == NativeCombatPhase.Reviving)
                && !IsPoseFlatOnGroundForDeathFreeze())
        {
            return;
        }
        if (nativeCombatPhase == NativeCombatPhase.WallImpact && !nativeWallImpactFallsToKneel)
        {
            // 站立撞墙（Ganado_0620/0621）尾段会重新站直；中途死亡时不接管定格，直接走标准倒地死亡流程。
            return;
        }
        assassinationEndTime = 0f;
        nativeDeathTrack = nativeCombatTrack;
        nativeDeathTime = nativeCombatTime;
        nativeDeathPreviousSample = nativeCombatPreviousSample;
        nativeDeathOrientation = nativeCombatOrientation;
        nativeDeathLanding = null;
        nativeDeathFrozen = false;
        nativeDeathWallCollapsePending = false;
        nativeDeathWallImpactFaceUp = false;
        nativeDeathTravelScale = nativeKnockdownTravelScale;
        nativeKickDeath = nativeKickKnockdown;
        nativeRedirectDeathTravel = nativeRedirectKnockdownTravel;
        nativeDeathWallImpactTriggered = nativeWallImpactTriggered;
        nativeDeathWallImpactNormal = nativeWallImpactNormal;
        nativeDeathTravelDirection = nativeKickTravelDirection;
        nativeDeathDominoDepth = nativeKnockdownDominoDepth;
        nativeDeathDominoWallSuppressUntil = dominoWallProbeSuppressUntil;
        nativeDeathDominoHitAllies.Clear();
        foreach (VillagerController hitAlly in nativeDominoHitAllies)
        {
            nativeDeathDominoHitAllies.Add(hitAlly);
        }
        if (nativeCombatPhase == NativeCombatPhase.Falling)
        {
            nativeDeathLanding = nativeLandingMotion;
        }
        else if (nativeCombatPhase == NativeCombatPhase.WallImpact)
        {
            // 击飞撞墙滑落（Ganado_1410/1411）中途死亡：先播完滑落段，随后切入 Native_3590/3595 倒地躺平。
            nativeDeathLanding = null;
            nativeDeathWallImpactTriggered = true;
            nativeRedirectDeathTravel = false;
            nativeDeathWallCollapsePending = true;
            nativeDeathWallImpactFaceUp = nativeWallImpactFaceUpRise;
        }
        else if (nativeCombatPhase != NativeCombatPhase.Landing)
        {
            // 已经在地上的终结保留当前姿势，不再执行普通起身或复起。
            nativeDeathFrozen = true;
        }
    }

    internal void BindNativeDeathAction()
    {
        if (nativeDeathTrack != null)
        {
            nativeDeathAction = ActionCoordinator.CurrentHandle;
        }
    }

    private void TryBeginTerminalFirearmKnockdown(FirearmBodyTechniqueShot shot)
    {
        int effectivePellets = Mathf.Max(shot.pellets, shot.theoreticalPellets);
        float effectiveDamage = Mathf.Max(shot.totalDamage, shot.theoreticalTotalDamage);
        if (nativeCombatProfile == null || !shot.shotgun || IsQTEControlled
            || missionEnemyType != MissionEnemyType.Ganado || permanentCrawl || NativeDeathActive
            || effectivePellets < nativeCombatProfile.shotgunKnockdownPellets
            || effectiveDamage < nativeCombatProfile.shotgunKnockdownDamage)
        {
            return;
        }
        BeginTerminalDirectionalKnockdown(shot.sourcePosition, 1f, false, 0, shot.shotDirection, true);
    }

    private bool BeginTerminalDirectionalKnockdown(Vector3 source, float travelScale = 1f, bool fromKick = false, int kneelSide = 0,
        Vector3 travelDirectionOverride = default, bool redirectTravel = false, int dominoDepth = 0)
    {
        var traversal = host.ArchitectureReadSpecialTraversal;
        if (traversal != null && traversal.DeferLadderGroundReaction)
        {
            return false;
        }

        Vector3 local = transform.InverseTransformDirection(source - transform.position);
        string motion = "Native_1015";
        string landing = "Native_1016";
        if (fromKick && kneelSide == 1 && TryReadNativeCombatTrack("Ganado_1100", out _))
        {
            motion = "Ganado_1100";
            landing = "Ganado_1101";
        }
        else if (fromKick && kneelSide == 2 && TryReadNativeCombatTrack("Ganado_1105", out _))
        {
            motion = "Ganado_1105";
            landing = "Ganado_1106";
        }
        else if (local.z < -Mathf.Abs(local.x))
        {
            motion = "Native_1030";
            landing = "Native_1031";
        }
        else if (Mathf.Abs(local.x) > Mathf.Abs(local.z))
        {
            motion = "Native_1040";
            landing = "Native_1041";
            if (local.x >= 0f)
            {
                motion = "Native_1060";
                landing = "Native_1061";
            }
        }
        if (!TryReadNativeCombatTrack(motion, out var track))
        {
            return false;
        }
        // 终局死亡照常提交一次；后续只有表现与有效死亡运动凭证，没有恢复生命。
        ActionCoordinator.BeginDeath();
        // 确保即使 BeginDeath() 此前已在其他路径触发过，死亡运动执行器也持有 FullRootMotion 与有效的 Death 凭证。
        ActionCoordinator.ApproveMotionMode(EnemyMovementMode.FullRootMotion);
        nativeDeathTrack = track;
        nativeDeathLanding = landing;
        nativeDeathTime = 0f;
        nativeDeathFrozen = false;
        nativeDeathTravelScale = travelScale;
        nativeKickDeath = fromKick;
        nativeRedirectDeathTravel = fromKick || redirectTravel;
        nativeDeathWallImpactTriggered = false;
        nativeDeathWallCollapsePending = false;
        nativeDeathWallImpactFaceUp = false;
        nativeDeathDominoDepth = dominoDepth;
        nativeDeathDominoWallSuppressUntil = 0f;
        nativeDeathDominoHitAllies.Clear();
        nativeDeathWallImpactNormal = Vector3.zero;
        Vector3 planarTravel = Vector3.ProjectOnPlane(travelDirectionOverride, Vector3.up);
        if (planarTravel.sqrMagnitude > 0.0001f)
        {
            nativeDeathTravelDirection = planarTravel.normalized;
        }
        else
        {
            nativeDeathTravelDirection = Vector3.ProjectOnPlane(transform.position - source, Vector3.up).normalized;
        }
        nativeDeathPreviousSample = track.Sample(0f);
        nativeDeathOrientation = transform.rotation * Quaternion.Inverse(nativeDeathPreviousSample.rotation);
        BindNativeDeathAction();
        return true;
    }

    internal void TickNativeDeathPresentation()
    {
        if (nativeDeathTrack == null || !IsDead)
        {
            return;
        }
        if (!nativeDeathAction.Valid || nativeDeathAction != ActionCoordinator.CurrentHandle)
        {
            nativeDeathTrack = null;
            AnimationPresenter.StopNativeCombat();
            return;
        }
        if (NativeDeathPoseReady)
        {
            float frozenBlendSeconds = 0f;
            if (nativeDeathTrack.clip.name.StartsWith("Ganado_110", System.StringComparison.Ordinal)
                || nativeDeathTrack.clip.name.StartsWith("Native_10", System.StringComparison.Ordinal))
            {
                frozenBlendSeconds = 0.08f;
            }
            AnimationPresenter.PresentNativeCombat(nativeDeathTrack.clip, nativeDeathTime, false, frozenBlendSeconds);
            return;
        }
        nativeDeathTime = Mathf.Min(nativeDeathTime + Time.deltaTime, nativeDeathTrack.clip.length);
        if (assassinationEndTime > 0f && nativeDeathTime >= assassinationEndTime)
        {
            nativeDeathTime = assassinationEndTime;
            nativeDeathFrozen = true;
        }
        Pose sample = nativeDeathTrack.Sample(nativeDeathTime);
        Vector3 movement = Vector3.ProjectOnPlane(
            nativeDeathOrientation * (sample.position - nativeDeathPreviousSample.position), Vector3.up) * nativeDeathTravelScale;
        if (nativeRedirectDeathTravel && nativeDeathTravelDirection.sqrMagnitude > .001f)
        {
            movement = nativeDeathTravelDirection * movement.magnitude;
        }
        float landingTime = ReadNativeFallLandingTime(nativeDeathTrack);
        float lift = 0f;
        if (string.IsNullOrEmpty(nativeDeathLanding))
        {
            movement = Vector3.ClampMagnitude(movement, Time.deltaTime);
        }
        else if (nativeKickDeath && nativeDeathTime < landingTime)
        {
            lift = ReadKickLift(nativeDeathTrack, sample);
        }
        bool findingLanding = !string.IsNullOrEmpty(nativeDeathLanding);
        if (nativeDeathWallImpactTriggered && nativeDeathWallImpactNormal.sqrMagnitude > 0.0001f)
        {
            float intoWall = Vector3.Dot(movement, -nativeDeathWallImpactNormal);
            if (intoWall > 0f)
            {
                movement += nativeDeathWallImpactNormal * intoWall;
            }
        }
        host.CommitNativeCombatMotion(nativeDeathAction, movement, nativeDeathOrientation * sample.rotation, lift, true, out bool onSupport, out VillagerController.NativeWallContactInfo wallContact);
        nativeDeathPreviousSample = sample;
        if (nativeDeathWallCollapsePending && nativeDeathTime >= nativeDeathTrack.clip.length - 0.10f)
        {
            nativeDeathWallCollapsePending = false;
            string collapseMotion = "Native_3590";
            if (nativeDeathWallImpactFaceUp)
            {
                collapseMotion = "Native_3595";
            }
            if (TryReadNativeCombatTrack(collapseMotion, out ChapterOnePairMotion.Track collapseTrack) && collapseTrack.clip != null)
            {
                nativeDeathTrack = collapseTrack;
                nativeDeathTime = 0f;
                nativeDeathPreviousSample = collapseTrack.Sample(0f);
                nativeDeathOrientation = transform.rotation * Quaternion.Inverse(nativeDeathPreviousSample.rotation);
                AnimationPresenter.PresentNativeCombat(nativeDeathTrack.clip, 0f, false, 0.12f);
                return;
            }
            nativeDeathFrozen = true;
            return;
        }
        bool hitRearAllyThisFrame = false;
        if (findingLanding && nativeDeathDominoDepth < 2)
        {
            Vector3 allyProbeDir = Vector3.ProjectOnPlane(movement, Vector3.up);
            if (allyProbeDir.sqrMagnitude <= 0.00001f && nativeDeathTravelDirection.sqrMagnitude > 0.0001f)
            {
                allyProbeDir = nativeDeathTravelDirection;
            }
            if (allyProbeDir.sqrMagnitude > 0.0001f
                && host.TryDetectKnockbackAllyContact(allyProbeDir.normalized, 0.22f, nativeDeathDominoHitAllies, out VillagerController rearAlly))
            {
                nativeDeathDominoHitAllies.Add(rearAlly);
                int nextDepth = nativeDeathDominoDepth + 1;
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
                    nativeDeathTravelScale *= 0.55f;
                }
                nativeDeathDominoWallSuppressUntil = Time.time + 0.15f;
                hitRearAllyThisFrame = true;
            }
        }
        bool canCheckDeathWall = !nativeDeathWallImpactTriggered && !hitRearAllyThisFrame && Time.time >= nativeDeathDominoWallSuppressUntil
            && (findingLanding || (nativeDeathTime <= 0.25f && (nativeKickDeath || nativeRedirectDeathTravel)));
        if (canCheckDeathWall && !wallContact.hitWall)
        {
            Vector3 probeDir = Vector3.ProjectOnPlane(movement, Vector3.up);
            if (probeDir.sqrMagnitude <= 0.00001f && nativeDeathTime <= 0.25f && nativeDeathTravelDirection.sqrMagnitude > 0.0001f)
            {
                probeDir = nativeDeathTravelDirection;
            }
            if (probeDir.sqrMagnitude > 0.0001f)
            {
                host.TryProbeAdjacentWallContact(probeDir.normalized, 0.22f, out wallContact);
            }
        }
        if (canCheckDeathWall && wallContact.hitWall
            && missionEnemyType == MissionEnemyType.Ganado && !IsQTEControlled && !host.IsNavigationTraversalProtected)
        {
            string wallMotion = ResolveNativeWallImpactMotion(transform.forward, wallContact.wallNormal, true, out bool faceTowardWall, out _);
            if (TryReadNativeCombatTrack(wallMotion, out ChapterOnePairMotion.Track wallTrack))
            {
                nativeDeathWallImpactTriggered = true;
                nativeDeathWallCollapsePending = true;
                nativeDeathWallImpactFaceUp = !faceTowardWall;
                Vector3 wallNormalXZ = Vector3.ProjectOnPlane(wallContact.wallNormal, Vector3.up);
                if (wallNormalXZ.sqrMagnitude > 0.0001f)
                {
                    nativeDeathWallImpactNormal = wallNormalXZ.normalized;
                }
                else
                {
                    nativeDeathWallImpactNormal = Vector3.zero;
                }
                nativeDeathLanding = null;
                nativeKickDeath = false;
                nativeRedirectDeathTravel = false;
                Quaternion aligned = ResolveWallAlignedFacing(wallContact.wallNormal, faceTowardWall);
                nativeDeathTrack = wallTrack;
                nativeDeathTime = 0f;
                nativeDeathPreviousSample = wallTrack.Sample(0f);
                nativeDeathOrientation = aligned * Quaternion.Inverse(nativeDeathPreviousSample.rotation);
                host.CommitNativeCombatMotion(nativeDeathAction, nativeDeathWallImpactNormal * 0.12f,
                    aligned, 0f, false, out _, out _);
                AnimationPresenter.PresentNativeCombat(nativeDeathTrack.clip, 0f, false, 0.06f);
                return;
            }
        }
        float poseTime = nativeDeathTime;
        // 与存活击飞（EnemyCombatModule.NativeCombat）一致：高处未落地期间钳制在落地前沿，超过坠落宽限后仍切入落地段，避免斜坡或边缘卡死在侧身姿态。
        if (findingLanding && !onSupport && nativeDeathTime < landingTime + 0.75f)
        {
            poseTime = Mathf.Min(poseTime, Mathf.Max(0f, landingTime - 1f / nativeDeathTrack.clip.frameRate));
        }
        float activeBlendSeconds = 0f;
        if (nativeDeathTrack.clip.name.StartsWith("Ganado_110", System.StringComparison.Ordinal)
            || nativeDeathTrack.clip.name.StartsWith("Native_10", System.StringComparison.Ordinal))
        {
            activeBlendSeconds = 0.08f;
        }
        AnimationPresenter.PresentNativeCombat(nativeDeathTrack.clip, poseTime, false, activeBlendSeconds);
        if (findingLanding && ((onSupport && nativeDeathTime >= landingTime) || nativeDeathTime >= landingTime + 0.75f))
        {
            if (TryReadNativeCombatTrack(nativeDeathLanding, out var landing))
            {
                nativeDeathTrack = landing;
                nativeDeathTime = 0f;
                nativeDeathPreviousSample = landing.Sample(0f);
                nativeDeathOrientation = transform.rotation * Quaternion.Inverse(nativeDeathPreviousSample.rotation);
            }
            nativeDeathLanding = null;
        }
    }
}
