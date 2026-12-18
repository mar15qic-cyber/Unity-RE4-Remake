using GameArchitecture;
using UnityEngine;

/// <summary>站立近战接触模块向宿主战斗组件读取与提交的受控契约。</summary>
internal interface IStandingMeleeContactHost : IStandingImpactResolver
{
    bool IsStandingContactHostValid { get; }
    VillagerController VillagerHost { get; }
    Transform CombatTransform { get; }
    Animator CombatAnimator { get; }
    LeonController TargetPlayer { get; }
    KnifeEnemyAttackProfile[] StandingAttackProfiles { get; }
    KnifeEnemyAttackProfile ActiveAttackProfile { get; }
    int StandingAttackCount { get; }
    float StandingAttackBaseRange { get; }
    bool HasChainsawBridge { get; }
    bool EnableKnifeParrySetting { get; }
    float AttackDamageValue { get; }
    float FriendlyFireHeightTolerance { get; }
    bool EnableFriendlyFireSetting { get; }
    int FriendlyFireMaxTargetsSetting { get; }
    float FriendlyFireDamageMultiplierSetting { get; }
    long CurrentAttackId { get; }
    bool IsAttackFinished { get; }
    VillagerState CurrentVillagerState { get; }
    ActionHandle CurrentActionHandle { get; }
    int CurrentRearAssistSession { get; }
    bool HasNormalSwingRecoverWindow { get; set; }
    bool IsKnifeTimelineSampled { get; set; }
    float PreviousKnifeClipTimeValue { get; set; }
    double PreviousKnifeWorldTimeValue { get; set; }
    Vector3 PreviousKnifeOriginValue { get; }
    Vector3 PreviousKnifePlayerPositionValue { get; }
    Quaternion PreviousKnifePlayerRotationValue { get; }

    bool IsActionCallbackValid(ActionHandle handle);
    bool IsPlayerInVerticalCombatRange(LeonController player);
    float MeasureHorizontalSwingDistance(LeonController player);
    bool IsSegmentContacted(int segmentIndex);
    void RecordSegmentContact(int segmentIndex);
    void SuppressOverlappingSegments(int hitSegmentIndex, KnifeEnemyAttackProfile profile);
    void RecordKnifeSampleFrame(float clipTime, double worldTime, Vector3 origin, Vector3 playerPosition, Quaternion playerRotation);
    Vector3 SampleAttackRootOffset(KnifeEnemyAttackProfile profile, float seconds);
    Vector3 PreviewAttackDisplacement(Vector3 travel);
    float ResolveTurnSpeedForStandingSwing();
    void FaceWorldPosition(Vector3 targetPosition, float turnSpeed);
    KnifeIncomingAttackContext BuildKnifeIncomingAttack(int segment, float damage, Vector3 contact, Vector3 direction);
    void StopAndClearCombatMovement();
    bool TryCommitRearHelperHit(LeonController player, int sessionId, float damage, Vector3 point, Vector3 normal);
    bool TryResolvePlayerKnifeIncomingAttack(KnifeCombatModule knife, KnifeIncomingAttackContext context);
    void ApplyPlayerDirectMeleeContactDamage(LeonController player, float damage, Vector3 origin, Vector3 point, Vector3 normal);
    void ApplyAllyFriendlyFireHit(VillagerController ally, ObjectIdentity expectedIdentity, float damage, Vector3 point, HitboxType part, Vector3 normal);
    void PlayHeldWeaponHitAudio(Vector3 point);
    bool TryPrepareMeleeReboundArm(HumanBodyBones hand, Vector3 offset, out Vector3 wristTarget);
    void ApplyMeleeReboundArm(Vector3 wristTarget, float weight);
    void ClearMeleeReboundArm();
    void PauseLocalHitStop(float seconds);
    void RestoreLocalHitStopIfActive(double startedAt, float pauseDuration);
    void QueueStandingImpact(EnemyStandingImpact impact);
}

/// <summary>负责敌人站立近战姿态的骨骼采样、轨迹扫掠、墙体遮挡、待结算去重、命中结算与反弹恢复。</summary>
internal sealed class EnemyStandingMeleeContactModule : IStandingImpactResolver
{
    private const float StandingContactPause = .03f;
    private const float StandingContactRecovery = .11f;
    private const float StandingForecastStep = 1f / 60f;

    private readonly IStandingMeleeContactHost host;
    private readonly RaycastHit[] standingWallHits = new RaycastHit[24];
    private StandingMeleeBody standingAllyBody;
    private StandingMeleeBody standingLeonBody;
    private LeonController standingLeon;
    private Transform[] standingBones;
    private MeleeCapsule[] standingPrevious;
    private MeleeCapsule[] standingCurrent;
    private KnifeEnemyAttackProfile standingPoseProfile;
    private bool standingImpactPending;
    private int standingReachFrame = -1;
    private int standingReachMask;
    private ActionHandle standingReboundAction;
    private double standingReboundStart;
    private Vector3 standingWristTarget;
    private Vector3 standingReboundNormal;

    /// <summary>创建站立近战接触模块实例。</summary>
    internal EnemyStandingMeleeContactModule(IStandingMeleeContactHost host)
    {
        this.host = host;
    }

    /// <summary>只读：当前是否有待结算的站立近战接触。</summary>
    internal bool IsStandingImpactPending
    {
        get { return standingImpactPending; }
    }

    /// <summary>只读：当前站立反弹动作是否激活。</summary>
    internal bool IsStandingReboundActive
    {
        get { return standingReboundAction.Valid; }
    }

    bool IStandingImpactResolver.IsResolverValid
    {
        get
        {
            if (host != null)
            {
                return host.IsStandingContactHostValid;
            }

            return false;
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

    /// <summary>获取并按需刷新玩家近战全身包络体。</summary>
    internal StandingMeleeBody GetStandingLeonBody(LeonController player, bool refresh)
    {
        if (standingLeon != player || standingLeonBody == null)
        {
            standingLeon = player;
            standingLeonBody = StandingMeleeBody.ForLeon(player);
        }

        standingLeonBody.Capture(player.transform.position, refresh);
        return standingLeonBody;
    }

    /// <summary>获取并采样当前村民自身供友伤判定使用的身体包络体。</summary>
    internal StandingMeleeBody GetStandingAllyBody()
    {
        if (standingAllyBody == null)
        {
            standingAllyBody = StandingMeleeBody.ForVillager(host.VillagerHost);
        }

        standingAllyBody.Capture(host.CombatTransform.position);
        return standingAllyBody;
    }

    /// <summary>判定当前站立近战招式序列中是否存在可触达玩家的攻击动作。</summary>
    internal bool CanReachWithStandingPose()
    {
        KnifeEnemyAttackProfile[] profiles = host.StandingAttackProfiles;
        if (host.HasChainsawBridge || profiles == null || profiles.Length == 0
            || profiles[0] == null || !profiles[0].usePoseContact)
        {
            return true;
        }

        LeonController player = host.TargetPlayer;
        if (player == null)
        {
            return false;
        }

        int limit = Mathf.Min(profiles.Length, host.StandingAttackCount);
        for (int index = 0; index < limit; index++)
        {
            if (CanReachWithStandingPose(index, player))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>返回站立近战接近起手距离（无法触达时收缩至贴身阈值）。</summary>
    internal float StandingApproachRange
    {
        get
        {
            float range = host.StandingAttackBaseRange;
            LeonController player = host.TargetPlayer;
            if (player != null && host.MeasureHorizontalSwingDistance(player) <= range && !CanReachWithStandingPose())
            {
                return Mathf.Min(range, .65f);
            }

            return range;
        }
    }

    internal bool CanReachWithStandingPose(int index, LeonController player)
    {
        KnifeEnemyAttackProfile[] profiles = host.StandingAttackProfiles;
        if (profiles[index] == null)
        {
            return false;
        }

        if (!profiles[index].usePoseContact)
        {
            return true;
        }

        if (standingReachFrame != Time.frameCount)
        {
            standingReachFrame = Time.frameCount;
            standingReachMask = 0;
            Vector3 offset = player.transform.position - host.CombatTransform.position;
            Vector3 planar = Vector3.ProjectOnPlane(offset, Vector3.up);
            if (planar.sqrMagnitude > .0001f)
            {
                Quaternion facing = Quaternion.LookRotation(planar, Vector3.up);
                StandingMeleeBody body = GetStandingLeonBody(player, false);
                int count = Mathf.Min(Mathf.Min(profiles.Length, host.StandingAttackCount), 30);
                for (int move = 0; move < count; move++)
                {
                    KnifeEnemyAttackProfile profile = profiles[move];
                    if (profile != null && profile.usePoseContact && planar.magnitude <= profile.maximumStartDistance)
                    {
                        EnemyStandingImpact predicted = PredictStandingImpact(profile, player, body, facing, 0f, float.PositiveInfinity, false);
                        if (predicted.leon == player)
                        {
                            standingReachMask |= 1 << move;
                        }
                    }
                }
            }
        }

        return (standingReachMask & (1 << index)) != 0;
    }

    /// <summary>每帧更新站立近战轨迹采样、墙体过滤、命中入队与弹反预警。</summary>
    internal void UpdateStandingMelee(KnifeEnemyAttackProfile profile, AnimatorStateInfo state, LeonController player, KnifeCombatModule knife)
    {
        if (standingImpactPending || host.HasNormalSwingRecoverWindow)
        {
            return;
        }

        float clipTime = Mathf.Clamp01(state.normalizedTime) * profile.sourceClip.length;
        double now = Time.timeAsDouble;
        bool wasTimelineSampled = host.IsKnifeTimelineSampled;
        if (!wasTimelineSampled && clipTime > 0.30f)
        {
            return;
        }

        float firstBegin = float.PositiveInfinity;
        for (int index = 0; index < profile.contactSegments.Length && index < 30; index++)
        {
            KnifeEnemyAttackSegment segment = profile.contactSegments[index];
            if (segment != null && segment.begin < firstBegin)
            {
                firstBegin = segment.begin;
            }
        }

        if (!float.IsInfinity(firstBegin) && clipTime < firstBegin - 0.14f)
        {
            float turnSpeed = host.ResolveTurnSpeedForStandingSwing();
            host.FaceWorldPosition(player.transform.position, turnSpeed);
        }

        Vector3 currentPlayerPosition = player.transform.position;
        StandingMeleeBody body = GetStandingLeonBody(player, true);
        EnsureStandingPoseBindings(profile);
        CaptureStandingArms(profile);

        Animator anim = host.CombatAnimator;
        float rate = Mathf.Abs(anim.speed * state.speed * state.speedMultiplier);
        float previousClipTime = host.PreviousKnifeClipTimeValue;
        double previousWorldTime = host.PreviousKnifeWorldTimeValue;
        bool continuous = wasTimelineSampled && clipTime >= previousClipTime && now > previousWorldTime;
        if (continuous && clipTime > previousClipTime)
        {
            rate = (clipTime - previousClipTime) / (float)(now - previousWorldTime);
        }

        var earliest = new EnemyStandingImpact { clipTime = float.PositiveInfinity };
        float lastEnd = 0f;
        bool canHitPlayer = host.IsPlayerInVerticalCombatRange(player);
        Transform combatTransform = host.CombatTransform;

        for (int index = 0; index < standingBones.Length; index++)
        {
            KnifeEnemyAttackSegment segment = profile.contactSegments[index];
            lastEnd = Mathf.Max(lastEnd, segment.end);
            if (host.IsSegmentContacted(index) || standingCurrent[index].radius <= 0f)
            {
                continue;
            }

            bool canSweep = continuous && clipTime > previousClipTime && standingPrevious[index].radius > 0f;
            if (!canSweep && (wasTimelineSampled || clipTime < segment.begin || clipTime > segment.end))
            {
                continue;
            }

            float begin = clipTime;
            if (canSweep)
            {
                begin = Mathf.Max(previousClipTime, segment.begin);
            }

            float end = Mathf.Min(clipTime, segment.end);
            if (end < begin)
            {
                continue;
            }

            float from = 1f;
            float to = 1f;
            MeleeCapsule first = standingCurrent[index];
            MeleeCapsule last = first;
            if (canSweep)
            {
                from = Mathf.InverseLerp(previousClipTime, clipTime, begin);
                to = Mathf.InverseLerp(previousClipTime, clipTime, end);
                first = MeleeCapsule.Interpolate(standingPrevious[index], standingCurrent[index], from);
                last = MeleeCapsule.Interpolate(standingPrevious[index], standingCurrent[index], to);
            }

            EnemyStandingImpact impact = QueryStandingImpact(first, last, player, body, from, to, canHitPlayer, true, false);
            if (impact.wall)
            {
                continue;
            }

            if (impact.Found)
            {
                impact.clipTime = Mathf.Lerp(begin, end, impact.fraction);
                if (impact.clipTime < earliest.clipTime)
                {
                    float frameFraction = Mathf.Lerp(from, to, impact.fraction);
                    impact.segment = index;
                    impact.time = now;
                    impact.origin = combatTransform.position;
                    impact.playerPosition = currentPlayerPosition;
                    impact.playerForward = player.transform.forward;
                    if (canSweep)
                    {
                        impact.time = previousWorldTime + (now - previousWorldTime) * frameFraction;
                        impact.origin = Vector3.Lerp(host.PreviousKnifeOriginValue, impact.origin, frameFraction);
                        impact.playerPosition = Vector3.Lerp(host.PreviousKnifePlayerPositionValue, impact.playerPosition, frameFraction);
                        impact.playerForward = Quaternion.Slerp(host.PreviousKnifePlayerRotationValue, player.transform.rotation, frameFraction) * Vector3.forward;
                    }

                    MeleeCapsule attack = standingCurrent[index];
                    impact.wristOffset = impact.point + impact.normal * attack.radius
                        - Vector3.Lerp(attack.start, attack.end, impact.axisFraction);
                    earliest = impact;
                }
            }
        }

        if (earliest.Found)
        {
            earliest.attacker = host;
            earliest.action = host.CurrentActionHandle;
            earliest.attackId = host.CurrentAttackId;
            standingImpactPending = true;
            host.QueueStandingImpact(earliest);
        }
        else if (knife != null && knife.Ready && host.EnableKnifeParrySetting && profile.canParry && rate > .0001f && canHitPlayer)
        {
            float lead = profile.promptEarly;
            VillagerController villager = host.VillagerHost;
            if (villager == null || !villager.TryGetComponent<EnemyHeldWeapon>(out var heldWeapon) || !heldWeapon.IsHeld)
            {
                lead = Mathf.Max(lead, .34f);
            }

            float window = Mathf.Min(knife.configuration.EffectiveTapWindow, lead);
            EnemyStandingImpact forecast = PredictStandingImpact(profile, player, body, combatTransform.rotation, clipTime, clipTime + rate * window, true);
            if (forecast.leon == player && forecast.clipTime > clipTime)
            {
                KnifeIncomingAttackContext prompt = CreateStandingContext(forecast);
                prompt.expectedContactTime = now + (forecast.clipTime - clipTime) / rate;
                knife.RegisterIncomingAttackPrompt(prompt);
            }
        }

        if (clipTime >= lastEnd && !standingImpactPending)
        {
            if (knife != null && knife.recordDiagnostics)
            {
                for (int index = 0; index < standingBones.Length; index++)
                {
                    if (!host.IsSegmentContacted(index) && profile.contactSegments[index] != null)
                    {
                        knife.RecordMiss(host.VillagerHost, host.CurrentAttackId, index, profile.sourceClip.name, clipTime);
                    }
                }
            }
            host.HasNormalSwingRecoverWindow = true;
        }

        host.RecordKnifeSampleFrame(clipTime, now, combatTransform.position, currentPlayerPosition, player.transform.rotation);
        MeleeCapsule[] swap = standingPrevious;
        standingPrevious = standingCurrent;
        standingCurrent = swap;
    }

    private void EnsureStandingPoseBindings(KnifeEnemyAttackProfile profile)
    {
        if (standingPoseProfile == profile)
        {
            return;
        }

        standingPoseProfile = profile;
        int count = Mathf.Min(30, profile.contactSegments.Length);
        standingBones = new Transform[count];
        standingPrevious = new MeleeCapsule[count];
        standingCurrent = new MeleeCapsule[count];
        Animator anim = host.CombatAnimator;
        for (int index = 0; index < count; index++)
        {
            KnifeEnemyAttackSegment segment = profile.contactSegments[index];
            if (!string.IsNullOrEmpty(segment.contactBonePath) && anim != null)
            {
                standingBones[index] = anim.transform.Find(segment.contactBonePath);
            }
        }
    }

    private void CaptureStandingArms(KnifeEnemyAttackProfile profile)
    {
        for (int index = 0; index < standingBones.Length; index++)
        {
            Transform bone = standingBones[index];
            standingCurrent[index] = default;
            if (bone == null)
            {
                continue;
            }

            KnifeEnemyAttackSegment segment = profile.contactSegments[index];
            float radius = segment.radius + Mathf.Clamp(profile.contactPadding, 0f, .05f);
            standingCurrent[index] = new MeleeCapsule(bone.TransformPoint(segment.contactLocalStart),
                bone.TransformPoint(segment.contactLocalEnd), radius);
        }
    }

    private EnemyStandingImpact PredictStandingImpact(KnifeEnemyAttackProfile profile, LeonController player, StandingMeleeBody body,
        Quaternion facing, float startTime, float endTime, bool includeAllies)
    {
        var result = new EnemyStandingImpact { clipTime = float.PositiveInfinity };
        Vector3 rootAtStart = host.SampleAttackRootOffset(profile, startTime);
        Transform combatTransform = host.CombatTransform;
        Vector3 separation = player.transform.position - combatTransform.position;
        float horizontal = Vector3.ProjectOnPlane(separation, Vector3.up).magnitude;
        float slope = Mathf.Clamp(separation.y / Mathf.Max(.35f, horizontal), -.55f, .55f);
        for (int index = 0; index < profile.contactSegments.Length && index < 30; index++)
        {
            KnifeEnemyAttackSegment segment = profile.contactSegments[index];
            if (segment.localEndPoints.Length != segment.localPoints.Length || segment.localPoints.Length < 2
                || (includeAllies && host.IsSegmentContacted(index)))
            {
                continue;
            }

            float begin = Mathf.Max(segment.begin, startTime);
            float end = Mathf.Min(segment.end, endTime);
            if (end <= begin || begin >= result.clipTime)
            {
                continue;
            }

            Vector3 travel = facing * (host.SampleAttackRootOffset(profile, end) - rootAtStart);
            // 预判使用根位移已有的碰撞预算，实际命中直接读取骨骼世界位置。
            travel = profile.LimitApproach(travel, separation, combatTransform.lossyScale);
            float allowed = host.PreviewAttackDisplacement(travel).magnitude;
            float cursor = begin;
            MeleeCapsule first = PredictStandingCapsule(profile, segment, facing, rootAtStart, allowed, slope, cursor);
            while (cursor < end && cursor < result.clipTime)
            {
                float next = Mathf.Min(end, cursor + StandingForecastStep);
                MeleeCapsule last = PredictStandingCapsule(profile, segment, facing, rootAtStart, allowed, slope, next);
                EnemyStandingImpact impact = QueryStandingImpact(first, last, player, body, 1f, 1f, true, includeAllies, includeAllies);
                if (impact.Found)
                {
                    if (!impact.wall)
                    {
                        float contactTime = Mathf.Lerp(cursor, next, impact.fraction);
                        if (contactTime < result.clipTime)
                        {
                            impact.clipTime = contactTime;
                            impact.segment = index;
                            impact.origin = combatTransform.position;
                            impact.playerPosition = player.transform.position;
                            impact.playerForward = player.transform.forward;
                            result = impact;
                        }
                    }

                    break;
                }

                cursor = next;
                first = last;
            }
        }

        return result;
    }

    private MeleeCapsule PredictStandingCapsule(KnifeEnemyAttackProfile profile, KnifeEnemyAttackSegment segment,
        Quaternion facing, Vector3 rootAtStart, float allowed, float slope, float time)
    {
        Transform combatTransform = host.CombatTransform;
        Vector3 offset = Vector3.ClampMagnitude(host.SampleAttackRootOffset(profile, time) - rootAtStart, allowed);
        Vector3 origin = combatTransform.position + facing * offset + Vector3.up * (offset.z * slope);
        Vector3 scale = combatTransform.lossyScale;
        float sample = Mathf.InverseLerp(segment.begin, segment.end, time) * (segment.localEndPoints.Length - 1);
        int left = Mathf.Min(Mathf.FloorToInt(sample), segment.localEndPoints.Length - 2);
        Vector3 end = Vector3.Lerp(segment.localEndPoints[left], segment.localEndPoints[left + 1], sample - left);
        return new MeleeCapsule(origin + facing * Vector3.Scale(segment.Sample(time), scale),
            origin + facing * Vector3.Scale(end, scale), segment.radius + Mathf.Clamp(profile.contactPadding, 0f, .05f));
    }

    /// <summary>执行胶囊扫掠、友军包络检测与墙体/遮挡过滤。</summary>
    internal EnemyStandingImpact QueryStandingImpact(MeleeCapsule first, MeleeCapsule last, LeonController player, StandingMeleeBody body,
        float bodyFrom, float bodyTo, bool canHitPlayer, bool includeAllies, bool checkEmptySweep = true)
    {
        var result = new EnemyStandingImpact { fraction = 1.00001f };
        float time = result.fraction;
        if (canHitPlayer && body.Sweep(first, last, bodyFrom, bodyTo, ref time, out Vector3 point, out Vector3 normal,
            out float axis, out HitboxType part))
        {
            result.leon = player;
            result.fraction = time;
            result.point = point;
            result.normal = normal;
            result.part = part;
            result.axisFraction = axis;
        }

        if (includeAllies && EnemyAIManager.HasInstance)
        {
            VillagerController selfVillager = host.VillagerHost;
            Vector3 selfPosition = host.CombatTransform.position;
            float heightTolerance = host.FriendlyFireHeightTolerance;
            foreach (VillagerController ally in EnemyAIManager.Instance.StandingContactEnemies)
            {
                if (ally == null || ally == selfVillager || !ally.isActiveAndEnabled || ally.IsDead || ally.IsQTEControlled
                    || ally.combatModule == null || Mathf.Abs(ally.transform.position.y - selfPosition.y) > heightTolerance
                    || (ally.transform.position - first.start).sqrMagnitude > 9f)
                {
                    continue;
                }

                time = result.fraction;
                StandingMeleeBody allyBody = ally.combatModule.GetStandingAllyBody();
                if (allyBody.Sweep(first, last, bodyFrom, bodyTo, ref time, out point, out normal, out axis, out part))
                {
                    result.leon = null;
                    result.ally = ally;
                    result.targetIdentity = ally.actionCoordinator.Identity;
                    result.fraction = time;
                    result.point = point;
                    result.normal = normal;
                    result.part = part;
                    result.axisFraction = axis;
                }
            }
        }

        bool wallInSweep = (checkEmptySweep || result.Found)
            && StandingWallBlocks(first, last, Mathf.Min(1f, result.fraction));
        if (wallInSweep || (result.Found && StandingContactIsOccluded(result.point)))
        {
            return new EnemyStandingImpact { wall = true };
        }

        return result;
    }

    private bool StandingWallBlocks(MeleeCapsule first, MeleeCapsule last, float until)
    {
        float selfY = host.CombatTransform.position.y;
        for (int index = 0; index <= 2; index++)
        {
            float axis = index * .5f;
            Vector3 start = Vector3.Lerp(first.start, first.end, axis);
            Vector3 delta = (Vector3.Lerp(last.start, last.end, axis) - start) * until;
            float distance = delta.magnitude;
            if (distance <= .0001f)
            {
                continue;
            }

            Vector3 sweepDir = delta / distance;
            RaycastHit[] hits = standingWallHits;
            int count = Physics.SphereCastNonAlloc(start, first.radius, sweepDir, hits, distance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (count == hits.Length)
            {
                hits = Physics.SphereCastAll(start, first.radius, sweepDir, distance,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                count = hits.Length;
            }

            for (int hit = 0; hit < count; hit++)
            {
                RaycastHit hitInfo = hits[hit];
                if (IsStandingWall(hitInfo.collider)
                    && hitInfo.normal.y <= 0.35f
                    && hitInfo.point.y >= selfY + 0.55f
                    && Vector3.Dot(sweepDir, -hitInfo.normal) >= 0.45f)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsStandingWall(Collider collider)
    {
        return collider != null && collider.GetComponentInParent<VillagerController>() == null
            && collider.GetComponentInParent<LeonController>() == null;
    }

    private bool StandingContactIsOccluded(Vector3 point)
    {
        // 起手时斧刃可能已绕过薄墙。接触侧还需要与攻击者躯干连通。
        Vector3 origin = host.CombatTransform.position + Vector3.up * 1.2f;
        Vector3 delta = point - origin;
        float distance = delta.magnitude;
        if (distance <= .001f)
        {
            return false;
        }

        Vector3 direction = delta / distance;
        RaycastHit[] hits = standingWallHits;
        int count = Physics.RaycastNonAlloc(origin, direction, hits, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        if (count == hits.Length)
        {
            hits = Physics.RaycastAll(origin, direction, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            count = hits.Length;
        }

        for (int index = 0; index < count; index++)
        {
            if (hits[index].normal.y <= 0.55f && IsStandingWall(hits[index].collider))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>结算已入队的站立近战接触；验证当前攻击号、动作句柄与命中去重。</summary>
    internal void ResolveStandingImpact(EnemyStandingImpact impact)
    {
        if (impact.attackId != host.CurrentAttackId)
        {
            return;
        }

        standingImpactPending = false;
        if (!host.IsActionCallbackValid(impact.action) || host.IsAttackFinished || host.CurrentVillagerState != VillagerState.Attack)
        {
            return;
        }

        if (host.IsSegmentContacted(impact.segment))
        {
            return;
        }

        host.RecordSegmentContact(impact.segment);
        KnifeEnemyAttackProfile activeProfile = host.ActiveAttackProfile;
        if (activeProfile != null && impact.leon != null)
        {
            host.SuppressOverlappingSegments(impact.segment, activeProfile);
        }

        if (impact.leon != null && impact.leon.currentState != LeonState.Dead)
        {
            if (host.CurrentRearAssistSession > 0 || impact.leon.currentState == LeonState.QTE)
            {
                host.TryCommitRearHelperHit(impact.leon, host.CurrentRearAssistSession, host.AttackDamageValue, impact.point, impact.normal);
                BeginStandingRebound(impact);
                return;
            }

            var knife = impact.leon.GetComponent<KnifeCombatModule>();
            if (knife != null && knife.Ready)
            {
                KnifeIncomingAttackContext contact = CreateStandingContext(impact);
                contact.standingImpact = impact;
                host.TryResolvePlayerKnifeIncomingAttack(knife, contact);
                return;
            }

            BeginStandingRebound(impact);
            host.ApplyPlayerDirectMeleeContactDamage(impact.leon, host.AttackDamageValue, impact.origin, impact.point, impact.normal);
        }
        else if (impact.ally != null)
        {
            BeginStandingRebound(impact);
            if (!impact.ally.IsDead && !impact.ally.IsQTEControlled && host.EnableFriendlyFireSetting
                && host.FriendlyFireMaxTargetsSetting != 0 && host.FriendlyFireDamageMultiplierSetting > 0f)
            {
                host.ApplyAllyFriendlyFireHit(
                    impact.ally,
                    impact.targetIdentity,
                    host.AttackDamageValue * host.FriendlyFireDamageMultiplierSetting,
                    impact.point,
                    impact.part,
                    impact.normal);
            }
        }
    }

    private KnifeIncomingAttackContext CreateStandingContext(EnemyStandingImpact impact)
    {
        KnifeIncomingAttackContext context = host.BuildKnifeIncomingAttack(impact.segment, host.AttackDamageValue, impact.point, host.CombatTransform.forward);
        context.contactTime = impact.time;
        context.attackOrigin = impact.origin;
        context.hasAttackOrigin = true;
        context.playerPositionAtContact = impact.playerPosition;
        context.hasPlayerPositionAtContact = true;
        context.playerForwardAtContact = impact.playerForward;
        context.hasPlayerFacingAtContact = true;
        KnifeEnemyAttackProfile activeProfile = host.ActiveAttackProfile;
        if (activeProfile != null && activeProfile.contactSegments != null
            && impact.segment >= 0 && impact.segment < activeProfile.contactSegments.Length)
        {
            KnifeEnemyAttackSegment segment = activeProfile.contactSegments[impact.segment];
            if (segment != null)
            {
                context.segmentBegin = segment.begin;
                context.segmentEnd = segment.end;
            }
        }

        context.animationTime = impact.clipTime;
        context.contactEvidence = "实际姿态胶囊";
        return context;
    }

    /// <summary>开始站立近战命中反弹与局部停顿表现。</summary>
    internal void BeginStandingRebound(EnemyStandingImpact impact)
    {
        if (!host.IsActionCallbackValid(impact.action) || impact.attackId != host.CurrentAttackId || host.HasNormalSwingRecoverWindow)
        {
            return;
        }

        // 命中后仅清理位移并播放受阻停顿/手感反馈，保持当前攻击状态自然播完收招，不截断挥斧后摇。
        host.StopAndClearCombatMovement();
        host.PlayHeldWeaponHitAudio(impact.point);

        KnifeEnemyAttackProfile activeProfile = host.ActiveAttackProfile;
        if (activeProfile == null || activeProfile.contactSegments == null
            || impact.segment < 0 || impact.segment >= activeProfile.contactSegments.Length)
        {
            return;
        }

        KnifeEnemyAttackSegment segment = activeProfile.contactSegments[impact.segment];
        if (segment == null)
        {
            return;
        }

        Vector3 offset = impact.wristOffset + impact.normal * .012f;
        if (!host.TryPrepareMeleeReboundArm(segment.hand, offset, out standingWristTarget))
        {
            return;
        }

        standingReboundAction = impact.action;
        standingReboundStart = Time.timeAsDouble;
        standingReboundNormal = impact.normal;
        host.PauseLocalHitStop(StandingContactPause);
        ApplyStandingRebound(0f);
    }

    /// <summary>更新站立近战反弹手臂插值。</summary>
    internal void UpdateStandingRebound()
    {
        if (!standingReboundAction.Valid)
        {
            return;
        }

        float time = (float)(Time.timeAsDouble - standingReboundStart);
        if (!host.IsActionCallbackValid(standingReboundAction) || time >= StandingContactRecovery)
        {
            ClearStandingRebound();
            return;
        }

        ApplyStandingRebound(time);
    }

    private void ApplyStandingRebound(float time)
    {
        float progress = Mathf.InverseLerp(StandingContactPause, StandingContactRecovery, time);
        host.ApplyMeleeReboundArm(standingWristTarget + standingReboundNormal * (.08f * progress), 1f - progress);
    }

    private void ClearStandingRebound()
    {
        if (standingReboundAction.Valid && host.IsStandingContactHostValid)
        {
            host.ClearMeleeReboundArm();
            host.RestoreLocalHitStopIfActive(standingReboundStart, StandingContactPause);
        }

        standingReboundAction = default;
    }

    /// <summary>清空站立近战接触待结算标志、反弹状态与触达缓存。</summary>
    internal void ClearStandingMelee()
    {
        ClearStandingRebound();
        standingPoseProfile = null;
        standingImpactPending = false;
        standingReachFrame = -1;
        standingReachMask = 0;
    }
}
