using GameArchitecture;
using UnityEngine;

public sealed partial class EnemyCombatModule : IStandingImpactResolver, IStandingMeleeContactHost
{
    private EnemyStandingMeleeContactModule standingMeleeContactModule;

    /// <summary>获取只读的站立近战接触能力模块实例（按需初始化）。</summary>
    internal EnemyStandingMeleeContactModule StandingMeleeContact
    {
        get { return EnsureStandingMeleeContactModule(); }
    }

    private EnemyStandingMeleeContactModule EnsureStandingMeleeContactModule()
    {
        if (standingMeleeContactModule == null)
        {
            standingMeleeContactModule = new EnemyStandingMeleeContactModule(this);
        }

        return standingMeleeContactModule;
    }

    bool IStandingImpactResolver.IsResolverValid
    {
        get
        {
            return this != null;
        }
    }

    void IStandingImpactResolver.ResolveStandingImpact(EnemyStandingImpact impact)
    {
        ResolveStandingImpact(impact);
    }

    void IStandingImpactResolver.BeginStandingRebound(EnemyStandingImpact impact)
    {
        BeginStandingRebound(impact);
    }

    bool IStandingMeleeContactHost.IsStandingContactHostValid
    {
        get { return this != null && host != null; }
    }

    VillagerController IStandingMeleeContactHost.VillagerHost
    {
        get { return host; }
    }

    Transform IStandingMeleeContactHost.CombatTransform
    {
        get { return transform; }
    }

    Animator IStandingMeleeContactHost.CombatAnimator
    {
        get { return anim; }
    }

    LeonController IStandingMeleeContactHost.TargetPlayer
    {
        get { return Player; }
    }

    KnifeEnemyAttackProfile[] IStandingMeleeContactHost.StandingAttackProfiles
    {
        get { return ActiveKnifeAttackProfiles; }
    }

    KnifeEnemyAttackProfile IStandingMeleeContactHost.ActiveAttackProfile
    {
        get { return CurrentKnifeConfiguration; }
    }

    int IStandingMeleeContactHost.StandingAttackCount
    {
        get { return standingAttackAnimationCount; }
    }

    float IStandingMeleeContactHost.StandingAttackBaseRange
    {
        get { return StandingAttackStartRange; }
    }

    bool IStandingMeleeContactHost.HasChainsawBridge
    {
        get { return chainsawBridge != null; }
    }

    bool IStandingMeleeContactHost.EnableKnifeParrySetting
    {
        get { return enableKnifeParry; }
    }

    float IStandingMeleeContactHost.AttackDamageValue
    {
        get { return attackDamage; }
    }

    float IStandingMeleeContactHost.FriendlyFireHeightTolerance
    {
        get { return enemyFriendlyFireHeightTolerance; }
    }

    bool IStandingMeleeContactHost.EnableFriendlyFireSetting
    {
        get { return enableEnemyFriendlyFire; }
    }

    int IStandingMeleeContactHost.FriendlyFireMaxTargetsSetting
    {
        get { return enemyFriendlyFireMaxTargets; }
    }

    float IStandingMeleeContactHost.FriendlyFireDamageMultiplierSetting
    {
        get { return enemyFriendlyFireDamageMultiplier; }
    }

    long IStandingMeleeContactHost.CurrentAttackId
    {
        get { return KnifeIncomingAttackId; }
    }

    bool IStandingMeleeContactHost.IsAttackFinished
    {
        get { return attackFinished; }
    }

    VillagerState IStandingMeleeContactHost.CurrentVillagerState
    {
        get { return CurrentState; }
    }

    ActionHandle IStandingMeleeContactHost.CurrentActionHandle
    {
        get { return ActionCoordinator.CurrentHandle; }
    }

    int IStandingMeleeContactHost.CurrentRearAssistSession
    {
        get { return rearAssistSession; }
    }

    bool IStandingMeleeContactHost.HasNormalSwingRecoverWindow
    {
        get { return normalSwingHitHasRecoverWindow; }
        set { normalSwingHitHasRecoverWindow = value; }
    }

    bool IStandingMeleeContactHost.IsKnifeTimelineSampled
    {
        get { return knifeTimelineSampled; }
        set { knifeTimelineSampled = value; }
    }

    float IStandingMeleeContactHost.PreviousKnifeClipTimeValue
    {
        get { return previousKnifeClipTime; }
        set { previousKnifeClipTime = value; }
    }

    double IStandingMeleeContactHost.PreviousKnifeWorldTimeValue
    {
        get { return previousKnifeWorldTime; }
        set { previousKnifeWorldTime = value; }
    }

    Vector3 IStandingMeleeContactHost.PreviousKnifeOriginValue
    {
        get { return previousKnifeFrame.origin; }
    }

    Vector3 IStandingMeleeContactHost.PreviousKnifePlayerPositionValue
    {
        get { return previousKnifeFrame.playerPosition; }
    }

    Quaternion IStandingMeleeContactHost.PreviousKnifePlayerRotationValue
    {
        get { return previousKnifeFrame.playerRotation; }
    }

    bool IStandingMeleeContactHost.IsActionCallbackValid(ActionHandle handle)
    {
        return ActionCoordinator != null && ActionCoordinator.CallbackValid(handle);
    }

    bool IStandingMeleeContactHost.IsPlayerInVerticalCombatRange(LeonController player)
    {
        return IsPlayerWithinCombatVerticalRange(player);
    }

    float IStandingMeleeContactHost.MeasureHorizontalSwingDistance(LeonController player)
    {
        return HorizontalSwingDistance(player);
    }

    bool IStandingMeleeContactHost.IsSegmentContacted(int segmentIndex)
    {
        return (knifeContactMask & (1 << segmentIndex)) != 0;
    }

    void IStandingMeleeContactHost.RecordSegmentContact(int segmentIndex)
    {
        knifeContactMask |= 1 << segmentIndex;
        attackHitMask |= 1 << segmentIndex;
    }

    void IStandingMeleeContactHost.SuppressOverlappingSegments(int hitSegmentIndex, KnifeEnemyAttackProfile profile)
    {
        if (profile == null || profile.contactSegments == null
            || hitSegmentIndex < 0 || hitSegmentIndex >= profile.contactSegments.Length)
        {
            return;
        }

        KnifeEnemyAttackSegment hitSegment = profile.contactSegments[hitSegmentIndex];
        if (hitSegment == null)
        {
            return;
        }

        for (int s = 0; s < profile.contactSegments.Length && s < 30; s++)
        {
            KnifeEnemyAttackSegment candidateSegment = profile.contactSegments[s];
            if (candidateSegment != null && candidateSegment.begin <= hitSegment.end && candidateSegment.end >= hitSegment.begin)
            {
                knifeContactMask |= 1 << s;
            }
        }
    }

    void IStandingMeleeContactHost.RecordKnifeSampleFrame(float clipTime, double worldTime, Vector3 origin, Vector3 playerPosition, Quaternion playerRotation)
    {
        knifeTimelineSampled = true;
        previousKnifeClipTime = clipTime;
        previousKnifeWorldTime = worldTime;
        previousKnifeFrame.origin = origin;
        previousKnifeFrame.playerPosition = playerPosition;
        previousKnifeFrame.playerRotation = playerRotation;
    }

    Vector3 IStandingMeleeContactHost.SampleAttackRootOffset(KnifeEnemyAttackProfile profile, float seconds)
    {
        return SampleKnifeRoot(profile, seconds);
    }

    Vector3 IStandingMeleeContactHost.PreviewAttackDisplacement(Vector3 travel)
    {
        return host.PreviewStandingAttackDisplacement(travel);
    }

    float IStandingMeleeContactHost.ResolveTurnSpeedForStandingSwing()
    {
        if (host.TryGetComponent<EnemyHeldWeapon>(out var held) && held.IsHeld)
        {
            return 6.5f;
        }

        return 4.5f;
    }

    void IStandingMeleeContactHost.FaceWorldPosition(Vector3 targetPosition, float turnSpeed)
    {
        host.ArchitectureInvokeFacePosition(targetPosition, turnSpeed);
    }

    KnifeIncomingAttackContext IStandingMeleeContactHost.BuildKnifeIncomingAttack(int segment, float damage, Vector3 contact, Vector3 direction)
    {
        return CreateKnifeIncomingAttack(segment, damage, contact, direction);
    }

    void IStandingMeleeContactHost.StopAndClearCombatMovement()
    {
        StopAndClearMovement();
    }

    bool IStandingMeleeContactHost.TryCommitRearHelperHit(LeonController player, int sessionId, float damage, Vector3 point, Vector3 normal)
    {
        if (player.TryGetComponent<IPlayerQTEGateway>(out var pair))
        {
            pair.CommitRearHelperHit(host, sessionId, damage, point, normal);
            return true;
        }

        return false;
    }

    bool IStandingMeleeContactHost.TryResolvePlayerKnifeIncomingAttack(KnifeCombatModule knife, KnifeIncomingAttackContext context)
    {
        if (knife != null && knife.Ready)
        {
            knife.ResolveIncomingAttack(context);
            return true;
        }

        return false;
    }

    void IStandingMeleeContactHost.ApplyPlayerDirectMeleeContactDamage(LeonController player, float damage, Vector3 origin, Vector3 point, Vector3 normal)
    {
        player.TakeMeleeContactDamage(damage, origin, point, normal);
    }

    void IStandingMeleeContactHost.ApplyAllyFriendlyFireHit(VillagerController ally, ObjectIdentity expectedIdentity, float damage, Vector3 point, HitboxType part, Vector3 normal)
    {
        if (ally != null && ally.actionCoordinator != null && ally.actionCoordinator.Identity == expectedIdentity)
        {
            ally.combatModule.TakeDamage(damage, point, part, normal);
            if (EnemyHitEffectManager.Instance != null)
            {
                // 吃到友方武器命中时，命中声由进攻方的武器表现播放。
                EnemyHitEffectManager.Instance.PlayBloodEffect(point, normal, part, playImpactSound: false);
            }
        }
    }

    void IStandingMeleeContactHost.PlayHeldWeaponHitAudio(Vector3 point)
    {
        if (host != null && host.TryGetComponent(out EnemyHeldWeapon weapon))
        {
            weapon.PlayHitAudio(point);
        }
    }

    bool IStandingMeleeContactHost.TryPrepareMeleeReboundArm(HumanBodyBones hand, Vector3 offset, out Vector3 wristTarget)
    {
        if (AnimationPresenter != null)
        {
            return AnimationPresenter.TryPrepareMeleeReboundArm(hand, offset, out wristTarget);
        }

        wristTarget = default;
        return false;
    }

    void IStandingMeleeContactHost.ApplyMeleeReboundArm(Vector3 wristTarget, float weight)
    {
        if (AnimationPresenter != null)
        {
            AnimationPresenter.ApplyMeleeReboundArm(wristTarget, weight);
        }
    }

    void IStandingMeleeContactHost.ClearMeleeReboundArm()
    {
        if (AnimationPresenter != null)
        {
            AnimationPresenter.ClearMeleeReboundArm();
        }
    }

    void IStandingMeleeContactHost.PauseLocalHitStop(float seconds)
    {
        if (host != null && host.knifeLocalHitStop != null)
        {
            host.knifeLocalHitStop.Pause(seconds);
        }
    }

    void IStandingMeleeContactHost.RestoreLocalHitStopIfActive(double startedAt, float pauseDuration)
    {
        if (host != null && host.knifeLocalHitStop != null && Time.timeAsDouble - startedAt < pauseDuration)
        {
            host.knifeLocalHitStop.Restore();
        }
    }

    void IStandingMeleeContactHost.QueueStandingImpact(EnemyStandingImpact impact)
    {
        if (EnemyAIManager.HasInstance)
        {
            EnemyAIManager.Instance.QueueStandingImpact(impact);
        }
        else
        {
            ResolveStandingImpact(impact);
        }
    }

    internal bool TrySweepPitchforkTip(LeonController player, Vector3 previous, Vector3 tip, out Vector3 contact)
    {
        StandingMeleeBody body = EnsureStandingMeleeContactModule().GetStandingLeonBody(player, true);
        const float tipRadius = .12f;
        var from = new MeleeCapsule(previous, previous, tipRadius);
        var to = new MeleeCapsule(tip, tip, tipRadius);
        float earliest = float.PositiveInfinity;
        return body.Sweep(from, to, 0f, 1f, ref earliest, out contact, out _, out _, out _);
    }

    internal StandingMeleeBody GetStandingAllyBody()
    {
        return EnsureStandingMeleeContactModule().GetStandingAllyBody();
    }

    internal bool CanReachWithStandingPose()
    {
        if (host.UsesPitchfork || host.IsPhaseFourPlagaActive)
        {
            return Player != null && HorizontalSwingDistance(Player) <= StandingAttackStartRange;
        }

        return EnsureStandingMeleeContactModule().CanReachWithStandingPose();
    }

    internal bool CanReachWithStandingPose(int index, LeonController player)
    {
        return EnsureStandingMeleeContactModule().CanReachWithStandingPose(index, player);
    }

    internal float StandingApproachRange
    {
        get
        {
            if (host.UsesPitchfork || host.IsPhaseFourPlagaActive)
            {
                return StandingAttackStartRange;
            }

            return EnsureStandingMeleeContactModule().StandingApproachRange;
        }
    }

    private void UpdateStandingMelee(KnifeEnemyAttackProfile profile, AnimatorStateInfo state, LeonController player, KnifeCombatModule knife)
    {
        EnsureStandingMeleeContactModule().UpdateStandingMelee(profile, state, player, knife);
    }

    internal void ResolveStandingImpact(EnemyStandingImpact impact)
    {
        EnsureStandingMeleeContactModule().ResolveStandingImpact(impact);
    }

    internal void BeginStandingRebound(EnemyStandingImpact impact)
    {
        EnsureStandingMeleeContactModule().BeginStandingRebound(impact);
    }

    private void UpdateStandingRebound()
    {
        EnsureStandingMeleeContactModule().UpdateStandingRebound();
    }

    private void ClearStandingMelee()
    {
        EnsureStandingMeleeContactModule().ClearStandingMelee();
    }
}
