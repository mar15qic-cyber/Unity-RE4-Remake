using GameArchitecture;
using UnityEngine;

internal enum NativeBodyReaction
{
    None,
    HeadStagger,
    LeftKneel,
    RightKneel,
    PerfectParry
}

internal struct FirearmBodyTechniqueShot
{
    internal struct Hit
    {
        internal float damage;
        internal Vector3 point;
        internal Vector3 normal;
        internal HitboxType part;
    }

    internal ActionHandle action;
    internal ObjectIdentity target;
    internal Hit strongest;
    internal Hit rightArm;
    internal Hit collapse;
    internal Hit headHit;
    internal Hit chestHit;
    internal Hit pelvisHit;
    internal Hit leftArmHit;
    internal Hit rightArmHit;
    internal Hit leftLegHit;
    internal Hit rightLegHit;
    internal float head;
    internal float leftLeg;
    internal float rightLeg;
    internal float headRawDamage;
    internal float chestDamage;
    internal float pelvisDamage;
    internal float leftArmDamage;
    internal float rightArmDamage;
    internal float leftLegRawDamage;
    internal float rightLegRawDamage;
    internal WeaponType weaponType;
    internal bool pistol;
    internal bool shotgun;
    internal int pellets;
    internal float totalDamage;
    internal int theoreticalPellets;
    internal float theoreticalTotalDamage;
    internal Vector3 sourcePosition;
    internal Vector3 shotDirection;

    internal void Add(float damage, Vector3 point, Vector3 normal, HitboxType part, bool causedCollapse)
    {
        Add(damage, damage, point, normal, part, causedCollapse);
    }

    internal void Add(float appliedDamage, float theoreticalDamage, Vector3 point, Vector3 normal, HitboxType part, bool causedCollapse)
    {
        pellets++;
        totalDamage += appliedDamage;
        float resolvedTheoretical = theoreticalDamage;
        if (resolvedTheoretical < appliedDamage)
        {
            resolvedTheoretical = appliedDamage;
        }
        theoreticalPellets++;
        theoreticalTotalDamage += resolvedTheoretical;

        var hit = new Hit { damage = appliedDamage, point = point, normal = normal, part = part };
        if (appliedDamage > strongest.damage)
        {
            strongest = hit;
        }

        if (causedCollapse)
        {
            collapse = hit;
        }

        AccumulatePartHit(appliedDamage, resolvedTheoretical, point, normal, part, true);
    }

    internal void AddTheoreticalOnly(float theoreticalDamage, Vector3 point, Vector3 normal, HitboxType part)
    {
        if (theoreticalDamage <= 0f)
        {
            return;
        }

        theoreticalPellets++;
        theoreticalTotalDamage += theoreticalDamage;
        AccumulatePartHit(0f, theoreticalDamage, point, normal, part, false);
    }

    private void AccumulatePartHit(float appliedDamage, float theoreticalDamage, Vector3 point, Vector3 normal, HitboxType part, bool applyPoise)
    {
        float weightDamage = appliedDamage;
        if (weightDamage <= 0f)
        {
            weightDamage = theoreticalDamage;
        }

        var hit = new Hit { damage = weightDamage, point = point, normal = normal, part = part };
        switch (part)
        {
            case HitboxType.Head:
                if (applyPoise)
                {
                    head += appliedDamage * 1.4f;
                }
                headRawDamage += weightDamage;
                if (headHit.damage <= 0f || weightDamage > headHit.damage)
                {
                    headHit = hit;
                }
                break;
            case HitboxType.Chest:
                chestDamage += weightDamage;
                if (chestHit.damage <= 0f || weightDamage > chestHit.damage)
                {
                    chestHit = hit;
                }
                break;
            case HitboxType.Pelvis:
                pelvisDamage += weightDamage;
                if (pelvisHit.damage <= 0f || weightDamage > pelvisHit.damage)
                {
                    pelvisHit = hit;
                }
                break;
            case HitboxType.LeftArm:
                leftArmDamage += weightDamage;
                if (leftArmHit.damage <= 0f || weightDamage > leftArmHit.damage)
                {
                    leftArmHit = hit;
                }
                break;
            case HitboxType.RightArm:
                rightArmDamage += weightDamage;
                if (rightArmHit.damage <= 0f || weightDamage > rightArmHit.damage)
                {
                    rightArmHit = hit;
                }
                if (applyPoise && appliedDamage > rightArm.damage)
                {
                    rightArm = hit;
                }
                break;
            case HitboxType.LeftLeg:
                if (applyPoise)
                {
                    leftLeg += appliedDamage * .7f;
                }
                leftLegRawDamage += weightDamage;
                if (leftLegHit.damage <= 0f || weightDamage > leftLegHit.damage)
                {
                    leftLegHit = hit;
                }
                break;
            case HitboxType.RightLeg:
                if (applyPoise)
                {
                    rightLeg += appliedDamage * .7f;
                }
                rightLegRawDamage += weightDamage;
                if (rightLegHit.damage <= 0f || weightDamage > rightLegHit.damage)
                {
                    rightLegHit = hit;
                }
                break;
        }
    }

    internal Hit ResolveDominantHit(out float dominantDamage)
    {
        float bestDamage = 0f;
        Hit bestHit = strongest;

        if (headRawDamage > bestDamage)
        {
            bestDamage = headRawDamage;
            bestHit = headHit;
        }
        if (chestDamage > bestDamage)
        {
            bestDamage = chestDamage;
            bestHit = chestHit;
        }
        if (pelvisDamage > bestDamage)
        {
            bestDamage = pelvisDamage;
            bestHit = pelvisHit;
        }
        if (leftLegRawDamage > bestDamage)
        {
            bestDamage = leftLegRawDamage;
            bestHit = leftLegHit;
        }
        if (rightLegRawDamage > bestDamage)
        {
            bestDamage = rightLegRawDamage;
            bestHit = rightLegHit;
        }
        if (leftArmDamage > bestDamage)
        {
            bestDamage = leftArmDamage;
            bestHit = leftArmHit;
        }
        if (rightArmDamage > bestDamage)
        {
            bestDamage = rightArmDamage;
            bestHit = rightArmHit;
        }

        if (bestDamage <= 0f)
        {
            dominantDamage = strongest.damage;
            return strongest;
        }

        dominantDamage = bestDamage;
        return bestHit;
    }
}

public sealed partial class EnemyCombatModule
{
    internal const int NativeLeftKneelHitDirection = 11;
    internal const int NativeRightKneelHitDirection = 12;
    internal const int NativeLeftLegFlinchDirection = 13;
    internal const int NativeRightLegFlinchDirection = 14;
    internal const int NativeParryVerAHitDirection = 15;
    internal const int NativeParryVerBHitDirection = 16;
    internal const int NativeArmedParryVerCHitDirection = 17;
    internal const int NativeBodyFrontHitDirection = 18;
    internal const int NativeBodyBackHitDirection = 19;
    internal const int NativeBodyLeftHitDirection = 20;
    internal const int NativeBodyRightHitDirection = 21;

    [SerializeField, Tooltip("枪械头部命中累积到此值时进入可接体术的失衡。")]
    private float headBodyTechniqueThreshold = 30f;
    [SerializeField, Tooltip("枪械命中单条腿累积到此值时进入可接体术的跪地。")]
    private float legBodyTechniqueThreshold = 16f;

    private NativeBodyReaction pendingNativeBodyReaction;
    private NativeBodyReaction currentNativeBodyReaction;
    private ActionHandle nativeBodyReactionAction;
    private ActionHandle lastBodyTechniqueShot;
    internal const float StandingHitRecoveryBlend = .24f;
    private ActionHandle standingHitRecoveryAction;
    private float standingHitRecoveryEndTime;

    internal bool StandingHitRecoveryActive => standingHitRecoveryAction.Valid
        && ActionCoordinator.CallbackValid(standingHitRecoveryAction);
    internal bool HasUnfinishedStandingHit => CurrentState == VillagerState.Staggered
        && pendingHit && !hitFinished && !pendingCrawl;

    private bool TryBeginStandingHitRecovery()
    {
        if (!HasUnfinishedStandingHit || IsQTEControlled)
        {
            return false;
        }

        bool resumePursuit = WillPursueAfterHit() && host.healthModule.LifePhase == EnemyLifePhase.Alive
            && !host.IsNavigationTraversalProtected && host.PlayerDistance > StandingApproachRange;
        if (!AnimationPresenter.TryBlendStandingHitToLocomotion(StandingHitRecoveryBlend, resumePursuit))
        {
            return false;
        }

        standingHitRecoveryAction = ActionCoordinator.CurrentHandle;
        standingHitRecoveryEndTime = Time.time + StandingHitRecoveryBlend;
        SetMovementMode(EnemyMovementMode.FullyStopped);
        return true;
    }

    private bool UpdateNativeStandingHitRecovery()
    {
        if (!StandingHitRecoveryActive || !HasUnfinishedStandingHit || IsQTEControlled)
        {
            standingHitRecoveryAction = default;
            return false;
        }

        bool blendFinished = Time.time >= standingHitRecoveryEndTime && AnimationPresenter.StandingHitBlendCompleted;
        if (blendFinished || Time.time >= standingHitRecoveryEndTime + .5f)
        {
            standingHitRecoveryAction = default;
            AnimationPresenter.SetBoolean(HashHIT, false);
            hitFinished = true;
        }
        return true;
    }
    private Vector3 bodyTechniquePoise;
    private Vector3 bodyTechniquePoiseTime;

    internal bool UsesNativeBodyTechnique => host != null && AnimationPresenter != null && AnimationPresenter.HasNativeBodyTechnique;
    internal bool UsesArmedNativeBodyTechnique => standingWeaponAttackStartRange > 0f;

    internal bool HasNativeBodyTechniqueApproach(LeonController player, float distance)
    {
        return IsPlayerWithinCombatVerticalRange(player) && HasClearLineToPlayer(false, distance);
    }

    internal void TakeNativeFirearmDamage(float damage, Vector3 point, HitboxType part, Vector3 normal, out bool collapse)
    {
        ApplyIncomingDamage(damage, point, part, normal, true, out collapse);
    }

    internal void CompleteBodyTechniqueShot(FirearmBodyTechniqueShot shot)
    {
        if (!shot.action.Valid || shot.action == lastBodyTechniqueShot || shot.target != ActionCoordinator.Identity
            || (shot.strongest.damage <= 0f && shot.theoreticalTotalDamage <= 0f) || IsQTEControlled)
        {
            return;
        }

        lastBodyTechniqueShot = shot.action;
        ResolveBodyTechniqueShot(shot);
        if (shot.totalDamage > 0f && shot.target == ActionCoordinator.Identity)
        {
            PresentDamageVoice(shot.strongest.part, shot.collapse.damage > 0f);
        }
    }

    private void ResolveBodyTechniqueShot(FirearmBodyTechniqueShot shot)
    {
        if (!UsesNativeBodyTechnique)
        {
            CompleteNonNativeShotgunShot(shot);
            return;
        }

        var traversal = host.ArchitectureReadSpecialTraversal;
        if (traversal != null && traversal.DeferLadderGroundReaction)
        {
            if (!IsDead)
            {
                traversal.ReactToLadderFirearmShot(shot.pistol, shot.head > 0f);
            }
            return;
        }

        if (IsDead)
        {
            TryBeginTerminalFirearmKnockdown(shot);
            return;
        }
        if (traversal != null && traversal.IsWindowTraversalActive)
        {
            bool knockdown = shot.collapse.damage > 0f || accumulatedPoiseDamage >= ResolveHitReactionThreshold();
            if (!knockdown)
            {
                knockdown = TrySelectNativeFirearmReaction(shot, out _);
            }
            if (knockdown && traversal.TryInterruptInOpening(shot.sourcePosition, out Vector3 fallSource)
                && BeginNativeKnockdown(fallSource, false, 1f, true))
            {
                return;
            }
            if (traversal.IsWindowTraversalActive)
            {
                return;
            }
        }

        FirearmBodyTechniqueShot.Hit dominant = shot.ResolveDominantHit(out _);
        bool dominantLegCollapse = shot.collapse.damage > 0f
            && (dominant.part == HitboxType.LeftLeg || dominant.part == HitboxType.RightLeg);
        if (!dominantLegCollapse && (NativeCombatActive || TryBeginFirearmKnockdown(shot)))
        {
            return;
        }
        if (shot.collapse.damage > 0f)
        {
            permanentCrawl = true;
            pendingTripOver = true;
            float collapseDamage = shot.totalDamage;
            if (shot.collapse.damage > collapseDamage)
            {
                collapseDamage = shot.collapse.damage;
            }
            ScheduleDamageReaction(collapseDamage, shot.collapse.point, shot.collapse.part, shot.collapse.normal, true, shot.sourcePosition);
            ActionCoordinator.RequestAction(ActionKind.HitReaction, "枪械命中后倒地");
            return;
        }
        if (NativeCombatActive || TryBeginFirearmKnockdown(shot))
        {
            return;
        }

        bool disarmDominantEligible = !shot.shotgun
            || dominant.part == HitboxType.RightArm
            || (shot.totalDamage > 0f && shot.rightArmDamage >= shot.totalDamage * 0.4f);
        bool dedicatedWeapon = host.UsesPitchfork || host.PhaseFourRangedHost != null;
        bool effectiveArmHit = shot.rightArm.damage > 0f && disarmDominantEligible && !pendingCrawl
            && accumulatedPoiseDamage >= ResolveHitReactionThreshold();
        // 专用持物没有普通手斧的缴械标记，按本次射击汇总结算，随后继续部位受击。
        if (effectiveArmHit && dedicatedWeapon && missionEnemyType == MissionEnemyType.Ganado)
        {
            host.ReleaseWeaponForTransformation();
        }
        bool canDisarm = effectiveArmHit && !dedicatedWeapon && standingWeaponAttackStartRange > 0f;
        if (canDisarm)
        {
            if (pendingHitDirection != ArmedDisarmHitDirection || !pendingHit)
            {
                hitReactionImmuneUntil = Time.time;
                float armDamage = shot.rightArmDamage;
                if (shot.rightArm.damage > armDamage)
                {
                    armDamage = shot.rightArm.damage;
                }
                ScheduleDamageReaction(armDamage, shot.rightArm.point, shot.rightArm.part, shot.rightArm.normal, false, shot.sourcePosition);
                ActionCoordinator.RequestAction(ActionKind.HitReaction, "枪械命中后缴械");
            }
            return;
        }

        if (pendingCrawl || (pendingHit && pendingHitDirection == ArmedDisarmHitDirection)
            || pendingNativeBodyReaction != NativeBodyReaction.None
            || (currentNativeBodyReaction != NativeBodyReaction.None && ActionCoordinator.CallbackValid(nativeBodyReactionAction)))
        {
            return;
        }

        NativeBodyReaction reaction = NativeBodyReaction.None;
        bool hasBodyTechReaction = !crawlPose && !permanentCrawl && TrySelectNativeFirearmReaction(shot, out reaction);
        bool firearmWallShock = !crawlPose && !permanentCrawl && !NativeCombatActive
            && (hasBodyTechReaction || shot.shotgun || (!shot.pistol && shot.totalDamage > 0f)
                || shot.head > 0f || accumulatedPoiseDamage >= ResolveHitReactionThreshold());
        if (firearmWallShock)
        {
            Vector3 impactDir = Vector3.ProjectOnPlane(shot.shotDirection, Vector3.up);
            if (impactDir.sqrMagnitude <= 0.0001f)
            {
                impactDir = Vector3.ProjectOnPlane(transform.position - shot.sourcePosition, Vector3.up);
            }
            if (impactDir.sqrMagnitude > 0.0001f
                && host.TryProbeAdjacentWallContact(impactDir.normalized, 0.35f, out VillagerController.NativeWallContactInfo shotWallContact)
                && TryBeginStandingWallImpact(shotWallContact))
            {
                return;
            }
        }

        if (hasBodyTechReaction)
        {
            pendingStandingStagger = false;
            pendingStandingStaggerBodyTechnique = false;
            pendingStaggerDirection = 0;
            pendingStaggerLevel = 0;
            pendingHitDirection = 0;
            if (reaction == NativeBodyReaction.LeftKneel)
            {
                pendingHitDirection = NativeLeftKneelHitDirection;
            }
            else if (reaction == NativeBodyReaction.RightKneel)
            {
                pendingHitDirection = NativeRightKneelHitDirection;
            }

            pendingNativeBodyReaction = reaction;
            MarkDamageReactionPending(false, dominant.part, shot.sourcePosition);
            ActionCoordinator.RequestAction(ActionKind.HitReaction, "枪械命中后失衡");
            return;
        }

        float resolvedReactionDamage = shot.totalDamage;
        if (dominant.damage > resolvedReactionDamage)
        {
            resolvedReactionDamage = dominant.damage;
        }
        ScheduleDamageReaction(resolvedReactionDamage, dominant.point, dominant.part, dominant.normal, false, shot.sourcePosition);
    }

    private void CompleteNonNativeShotgunShot(FirearmBodyTechniqueShot shot)
    {
        if (IsDead || NativeCombatActive)
        {
            return;
        }

        var traversal = host.ArchitectureReadSpecialTraversal;
        if (traversal != null && traversal.DeferLadderGroundReaction)
        {
            traversal.TryReactToLadderDamage();
            return;
        }

        FirearmBodyTechniqueShot.Hit dominant = shot.ResolveDominantHit(out _);
        float reactionDamage = shot.totalDamage;
        if (dominant.damage > reactionDamage)
        {
            reactionDamage = dominant.damage;
        }

        bool shouldCrawl = shot.collapse.damage > 0f;
        Vector3 reactionPoint = dominant.point;
        HitboxType reactionPart = dominant.part;
        Vector3 reactionNormal = dominant.normal;
        if (shouldCrawl)
        {
            permanentCrawl = true;
            reactionPoint = shot.collapse.point;
            reactionPart = shot.collapse.part;
            reactionNormal = shot.collapse.normal;
        }

        ScheduleDamageReaction(reactionDamage, reactionPoint, reactionPart, reactionNormal, shouldCrawl, shot.sourcePosition);
    }

    private bool TrySelectNativeFirearmReaction(FirearmBodyTechniqueShot shot, out NativeBodyReaction reaction)
    {
        var contributions = new Vector3(shot.head, shot.leftLeg, shot.rightLeg);
        if (shot.pistol && nativeCombatProfile != null)
        {
            contributions.x *= nativeCombatProfile.pistolHeadStaggerMultiplier;
        }
        float highest = 0f;
        int selected = -1;
        for (int index = 0; index < 3; index++)
        {
            float contribution = contributions[index];
            if (contribution <= 0f)
            {
                continue;
            }

            float decayTime = Mathf.Max(0f, Time.time - bodyTechniquePoiseTime[index] - host.poiseDecayDelay);
            bodyTechniquePoise[index] = Mathf.Max(0f, bodyTechniquePoise[index] - decayTime * host.poiseDecayPerSecond) + contribution;
            bodyTechniquePoiseTime[index] = Time.time;
            float threshold = legBodyTechniqueThreshold;
            if (index == 0)
            {
                threshold = headBodyTechniqueThreshold;
            }

            if (HealthModule.LifePhase == EnemyLifePhase.Revived)
            {
                threshold *= 2f;
            }
            threshold = Mathf.Max(.01f, threshold);
            float score = contribution / threshold;
            if (bodyTechniquePoise[index] >= threshold && score > highest)
            {
                highest = score;
                selected = index;
            }
        }

        reaction = NativeBodyReaction.None;
        if (selected < 0)
        {
            return false;
        }

        bodyTechniquePoise[selected] = 0f;
        reaction = (NativeBodyReaction)((int)NativeBodyReaction.HeadStagger + selected);
        return true;
    }

    internal bool TryReadNativeBodyReaction(out NativeBodyReaction reaction, out ActionHandle action)
    {
        reaction = currentNativeBodyReaction;
        action = nativeBodyReactionAction;
        return reaction != NativeBodyReaction.None && CurrentState == VillagerState.Staggered && !hitFinished
            && !pendingCrawl && ActionCoordinator.CallbackValid(action);
    }

    private void ClearNativeBodyReaction()
    {
        pendingNativeBodyReaction = NativeBodyReaction.None;
        currentNativeBodyReaction = NativeBodyReaction.None;
        nativeBodyReactionAction = default;
    }
}
