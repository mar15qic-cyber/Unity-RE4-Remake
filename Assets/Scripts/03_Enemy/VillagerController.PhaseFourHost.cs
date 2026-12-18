using System;
using System.Collections.Generic;
using GameArchitecture;
using UnityEngine;

public partial class VillagerController : IEnemyWeaponTransactionHost
{
    float IEnemyWeaponTransactionHost.PhaseFourHitAngle
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.PhaseFourHitAngle;
            }
            return 0f;
        }
    }

    bool IEnemyWeaponTransactionHost.PhaseFourHeavyHit => combatModule != null && combatModule.PhaseFourHeavyHit;

    HitboxType IEnemyWeaponTransactionHost.PhaseFourHitRegion
    {
        get
        {
            if (combatModule != null)
            {
                return combatModule.PhaseFourHitRegion;
            }
            return HitboxType.Chest;
        }
    }

    private readonly List<IEnemyPhaseFourLifecycleParticipant> phaseFourParticipants = new List<IEnemyPhaseFourLifecycleParticipant>(4);
    private readonly List<IEnemyLethalMutationInterceptor> phaseFourLethalInterceptors = new List<IEnemyLethalMutationInterceptor>(2);
    private readonly List<IEnemyPhaseFourFlashInterceptor> phaseFourFlashInterceptors = new List<IEnemyPhaseFourFlashInterceptor>(2);
    private readonly Dictionary<string, Transform> phaseFourSocketCache = new Dictionary<string, Transform>(StringComparer.Ordinal);
    private readonly Dictionary<string, GameObject> phaseFourWeaponSlotObjects = new Dictionary<string, GameObject>(StringComparer.Ordinal);
    private IEnemyRangedCombatHost phaseFourRangedHost;
    private Transform pitchforkTip;
    private CapsuleCollider[] neckCapsules;
    private Transform[] neckEnds;
    private SphereCollider jawCore;
    private EnemyHitbox jawCoreHitbox;
    private Transform jawHead;
    private Transform[] jawTips;
    private CapsuleCollider[] jawShells;
    internal bool HasActiveJaws => phaseFourPlagaActive && neckCapsules != null;
    private bool dedicatedWeaponReleased;
    internal bool DedicatedWeaponReleased => dedicatedWeaponReleased;
    private Transform dedicatedHeldVisual;
    private PooledObject detachedVisual;
    private long detachedRental;

    private void ReturnDetachedVisual()
    {
        if (detachedVisual != null && detachedVisual.IsActive && detachedVisual.RentalVersion == detachedRental
            && detachedVisual.Manager != null)
        {
            detachedVisual.Manager.Return(detachedVisual.gameObject);
        }
        detachedVisual = null;
        detachedRental = 0;
    }

    private void DetachDedicatedVisual()
    {
        var source = dedicatedHeldVisual;
        if (dedicatedWeaponReleased || source == null || !source.gameObject.activeInHierarchy
            || !GameObjectPoolManager.HasInstance)
        {
            return;
        }
        Mesh mesh = null;
        var filter = source.GetComponentInChildren<MeshFilter>();
        if (filter != null)
        {
            mesh = filter.sharedMesh;
        }
        else
        {
            var skin = source.GetComponentInChildren<SkinnedMeshRenderer>();
            if (skin != null)
            {
                mesh = skin.sharedMesh;
            }
        }
        var pool = GameObjectPoolManager.Instance.GetDetachedVisualPool(source.gameObject, mesh, 8);
        if (pool == null)
        {
            return;
        }
        var visual = pool.Get(source.position, source.rotation, null);
        if (visual == null)
        {
            return;
        }
        visual.transform.localScale = source.lossyScale;
        if (!visual.TryGetComponent<BoxCollider>(out var box))
        {
            // 用各渲染器的局部包围盒计算根空间范围，不能复用上一帧的世界包围盒。
            var bounds = new Bounds();
            bool initialized = false;
            foreach (var renderer in source.GetComponentsInChildren<Renderer>())
            {
                Bounds local = renderer.localBounds;
                var matrix = source.worldToLocalMatrix * renderer.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = local.min;
                    if ((i & 1) != 0)
                    {
                        corner.x = local.max.x;
                    }
                    if ((i & 2) != 0)
                    {
                        corner.y = local.max.y;
                    }
                    if ((i & 4) != 0)
                    {
                        corner.z = local.max.z;
                    }
                    Vector3 point = matrix.MultiplyPoint3x4(corner);
                    if (!initialized)
                    {
                        bounds = new Bounds(point, Vector3.zero);
                        initialized = true;
                    }
                    bounds.Encapsulate(point);
                }
            }
            box = visual.AddComponent<BoxCollider>();
            box.center = bounds.center;
            box.size = Vector3.Max(bounds.size, Vector3.one * .02f);
        }
        if (!visual.TryGetComponent<Rigidbody>(out var body))
        {
            body = visual.AddComponent<Rigidbody>();
        }
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        if (!visual.TryGetComponent<RigidbodyReset>(out var reset))
        {
            reset = visual.AddComponent<RigidbodyReset>();
        }
        reset.IgnoreOwnerForRental(box, GetComponentsInChildren<Collider>());
        detachedVisual = visual.GetComponent<PooledObject>();
        detachedVisual.InvalidatePoolableCache();
        detachedRental = detachedVisual.RentalVersion;
        detachedVisual.Manager.ReturnDelayed(visual, 18f);
    }
    internal bool UsesPitchfork => pitchforkTip != null && !phaseFourPlagaActive && !dedicatedWeaponReleased;
    internal bool BlocksUnarmedGrab
    {
        get
        {
            if (phaseFourPlagaActive)
            {
                return true;
            }

            // 投出、补取和装填都不改变本次租用的持械资格。
            if (!dedicatedWeaponReleased && (phaseFourRangedHost != null || pitchforkTip != null))
            {
                return true;
            }

            return TryGetComponent<EnemyHeldWeapon>(out var weapon) && weapon.IsHeld;
        }
    }

    internal void ReleaseWeaponForTransformation()
    {
        if (dedicatedWeaponReleased)
        {
            return;
        }

        DetachDedicatedVisual();
        dedicatedWeaponReleased = true;
        if (TryGetComponent<EnemyHeldWeapon>(out var weapon))
        {
            weapon.ReleaseForTransformation();
        }

        foreach (var participant in phaseFourParticipants)
        {
            if (participant.ParticipantId == "Pitchfork_wp5804" || participant is IEnemyRangedCombatHost)
            {
                participant.OnPhaseFourTerminalDeath(ResolvePhaseFourRentalVersion());
            }
        }
    }
    internal const float PitchforkStartRange = 3.55f;
    private const float PitchforkContactSpacing = 2.02f;
    private float pitchforkGatherDistance;

    private void PreparePitchforkStep(float distance)
    {
        pitchforkGatherDistance = 0f;
        // 仅按起手瞬间的站位收步。玩家之后贴近或侧移，不追踪修正。
        float gather = Mathf.Clamp(PitchforkContactSpacing - distance, 0f, .92f);
        if (gather < .05f)
        {
            return;
        }
        Vector3 destination = transform.position - transform.forward * gather;
        if (TryResolveSupportedNavigationPosition(destination, transform.position.y, out var support) &&
            Mathf.Abs(support.y - transform.position.y) < .18f && CanMoveDirectlyToNavigationPoint(support))
        {
            pitchforkGatherDistance = gather;
        }
    }

    private float ResolvePitchforkAdvance(float advance, float from, float to)
    {
        Vector3 offset = Player.transform.position - transform.position;
        float gap = Vector3.Dot(offset, transform.forward) - PitchforkContactSpacing;
        if (advance > 0f)
        {
            advance = Mathf.Min(advance, Mathf.Max(0f, gap));
        }
        if (pitchforkGatherDistance > 0f && gap < 0f)
        {
            const float gatherDuration = 1.22f;
            float before = Mathf.SmoothStep(0f, pitchforkGatherDistance, from / gatherDuration);
            float after = Mathf.SmoothStep(0f, pitchforkGatherDistance, to / gatherDuration);
            advance -= Mathf.Min(after - before, -gap);
        }
        return advance;
    }

    // 补拔、装填和瞄准都会申请动作编号，不能覆盖倒地、复起或配对事务。
    internal bool CanRunRangedTask()
    {
        if (PhaseFourRangedHost == null || IsDead || HasPendingHit || IsQTEControlled || IsNavigationTraversalProtected)
        {
            return false;
        }
        if (combatModule != null && combatModule.NativeCombatActive)
        {
            return false;
        }
        return healthModule == null || healthModule.LifePhase == EnemyLifePhase.Alive;
    }

    internal bool CanStartRangedAttack()
    {
        if (!CanRunRangedTask() || !CanEvaluateStandingCombatAction || !IsAttackReady)
        {
            return false;
        }

        return phaseFourRangedHost.IsRangedAmmoLoaded() && phaseFourRangedHost.IsInRangedAttackBand()
            && !phaseFourRangedHost.ShouldRetreatFromPlayer() && phaseFourRangedHost.HasLineOfSightToPlayer();
    }
    private bool phaseFourParticipantsInitialized;
    private long phaseFourFallbackActionId;
    private ActionHandle phaseFourFallbackActiveHandle;
    private long phaseFourFallbackLeaseVersion = 1L;
    private bool phaseFourPlagaMutatedInRental;
    private bool storyPlagaMutationBlocked;
    private bool phaseFourPlagaActive;
    private bool phaseFourDismembermentSuppressed;
    private ActionHandle phaseFourMeleeHitHandle;
    private bool phaseFourMeleeHitCommitted;
    private int pitchforkSampleFrame = -1;
    private Vector3 previousPitchforkTip;
    private ActionHandle pendingJawCapture;
    private Vector3 pendingJawContact;
    private float pendingJawDamage;
    internal bool OfferingJawCapture { get; private set; }

    // 先完成骨链扫掠及姿势回写，再交接给配对会话，避免在扫掠栈中切换动画图。
    private void ResolveJawCapture()
    {
        ActionHandle handle = pendingJawCapture;
        pendingJawCapture = default;
        if (!IsActionHandleValid(handle) || !HasActiveJaws || !IsPhaseFourMeleeAttackActive || Player == null)
        {
            return;
        }
        var target = Player;
        bool captured = false;
        if (CurrentState == VillagerState.Attack && TryGetComponent(out VillagerQTEParticipant participant))
        {
            OfferingJawCapture = true;
            try
            {
                captured = participant.TryCaptureWithJaws(target);
            }
            finally
            {
                OfferingJawCapture = false;
            }
        }
        if (!captured && IsActionHandleValid(handle) && Player == target)
        {
            target.TakeDamageFrom(pendingJawDamage, transform.position, pendingJawContact, LeonHitIntensity.Light);
        }
    }

    internal bool IsPhaseFourPlagaActive
    {
        get
        {
            return phaseFourPlagaActive;
        }
    }

    internal bool IsPhaseFourDismembermentSuppressed
    {
        get
        {
            return phaseFourDismembermentSuppressed;
        }
    }

    internal bool HasPhaseFourPlagaMutatedInRental
    {
        get
        {
            return phaseFourPlagaMutatedInRental;
        }
    }

    internal IEnemyRangedCombatHost PhaseFourRangedHost
    {
        get
        {
            if (phaseFourPlagaActive || dedicatedWeaponReleased)
            {
                return null;
            }

            return phaseFourRangedHost;
        }
    }

    internal bool CanStartAcidSpit(float distance)
    {
        if (HasActiveJaws && !IsDead && !IsQTEControlled)
        {
            foreach (var mutation in phaseFourLethalInterceptors)
            {
                if (mutation.CanStartAcidSpit(distance))
                {
                    return true;
                }
            }
        }
        return false;
    }

    internal bool TryStartPhaseFourMeleeAttack(float targetDistance, ActionHandle handle)
    {
        if (!phaseFourParticipantsInitialized || !handle.Valid || actionCoordinator == null || handle != actionCoordinator.CurrentHandle)
        {
            return false;
        }

        if (phaseFourPlagaActive)
        {
            for (int index = 0; index < phaseFourParticipants.Count; index++)
            {
                IEnemyPhaseFourMeleeHost meleeHost = phaseFourParticipants[index] as IEnemyPhaseFourMeleeHost;
                if (meleeHost == null || !phaseFourParticipants[index].ParticipantId.StartsWith("Plaga", StringComparison.Ordinal))
                {
                    continue;
                }

                if (meleeHost.TryStartPhaseFourMeleeAttack(targetDistance, handle))
                {
                    return true;
                }
            }
        }

        if (dedicatedWeaponReleased || phaseFourPlagaActive)
        {
            return false;
        }

        for (int index = 0; index < phaseFourParticipants.Count; index++)
        {
            IEnemyPhaseFourMeleeHost meleeHost = phaseFourParticipants[index] as IEnemyPhaseFourMeleeHost;
            if (meleeHost != null && meleeHost.TryStartPhaseFourMeleeAttack(targetDistance, handle))
            {
                if (UsesPitchfork)
                {
                    PreparePitchforkStep(targetDistance);
                }
                return true;
            }
        }

        return false;
    }

    internal float ReadParryContactSeconds()
    {
        foreach (var participant in phaseFourParticipants)
        {
            if (participant is IEnemyPhaseFourMeleeHost melee && melee.IsPhaseFourMeleeAttackActive)
            {
                return melee.ParryContactSeconds;
            }
        }
        return 0f;
    }

    internal bool IsPhaseFourMeleeAttackActive
    {
        get
        {
            for (int index = 0; index < phaseFourParticipants.Count; index++)
            {
                IEnemyPhaseFourMeleeHost meleeHost = phaseFourParticipants[index] as IEnemyPhaseFourMeleeHost;
                if (meleeHost != null && meleeHost.IsPhaseFourMeleeAttackActive)
                {
                    return true;
                }
            }

            return false;
        }
    }

    internal void CancelPhaseFourMeleeAttack(ActionHandle handle)
    {
        if (!handle.Valid)
        {
            return;
        }

        for (int index = 0; index < phaseFourParticipants.Count; index++)
        {
            IEnemyPhaseFourMeleeHost meleeHost = phaseFourParticipants[index] as IEnemyPhaseFourMeleeHost;
            if (meleeHost != null && meleeHost.IsPhaseFourMeleeAttackActive)
            {
                phaseFourParticipants[index].OnPhaseFourActionCanceled(handle);
            }
        }
    }

    public bool TryCommitPhaseFourMeleeHit(float damage, Vector3 attackOrigin, float reachMeters, ActionHandle handle)
    {
        if (Player == null || actionCoordinator == null || !handle.Valid || handle != actionCoordinator.CurrentHandle
            || float.IsNaN(damage) || float.IsInfinity(damage) || damage <= 0f || reachMeters <= 0f)
        {
            return false;
        }

        if (phaseFourMeleeHitHandle != handle)
        {
            phaseFourMeleeHitHandle = handle;
            phaseFourMeleeHitCommitted = false;
            pitchforkSampleFrame = -1;
        }

        if (phaseFourMeleeHitCommitted)
        {
            return false;
        }

        Vector3 targetPosition = Player.transform.position;
        Vector3 contact = default;
        if (UsesPitchfork)
        {
            // 只扫掠同次有效窗内的叉尖，不能把整段柄或上一次攻击算成接触。
            Vector3 tip = pitchforkTip.position;
            Vector3 previous = tip;
            if (pitchforkSampleFrame >= 0 && pitchforkSampleFrame + 1 == Time.frameCount)
            {
                previous = previousPitchforkTip;
            }
            previousPitchforkTip = tip;
            pitchforkSampleFrame = Time.frameCount;
            attackOrigin = transform.position;
            if (combatModule == null || Vector3.Dot(tip - attackOrigin, transform.forward) <= 0f ||
                !IsPlayerWithinCombatVerticalRange(Player) || !HasClearLineToPlayer(false, reachMeters) ||
                !combatModule.TrySweepPitchforkTip(Player, previous, tip, out contact))
            {
                return false;
            }
        }
        Vector3 planarToTarget = Vector3.ProjectOnPlane(targetPosition - attackOrigin, Vector3.up);
        if (planarToTarget.magnitude > reachMeters)
        {
            return false;
        }

        Vector3 planarForward = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
        if (planarToTarget.sqrMagnitude > 0.001f && planarForward.sqrMagnitude > 0.001f
            && Vector3.Dot(planarForward.normalized, planarToTarget.normalized) < -0.1f)
        {
            return false;
        }

        phaseFourMeleeHitCommitted = true;
        if (UsesPitchfork && combatModule != null && combatModule.TryResolvePitchforkAssist(contact, damage))
        {
            return true;
        }
        if (UsesPitchfork && combatModule != null && combatModule.TryQueueDedicatedContact(damage, contact, Time.timeAsDouble, false))
        {
            return true;
        }
        Player.TakeDamageFrom(damage, attackOrigin, targetPosition + Vector3.up, LeonHitIntensity.Light);
        return true;
    }

    private ActionHandle whipSampleHandle;
    private MeleeCapsule previousWhipTarget;
    private LeonController whipTarget;

    private int movingTargetFrame = -1;
    private long movingTargetLease;
    private LeonController movingTarget;
    private MeleeCapsule movingTargetCapsule;

    public bool TryCommitMovingWhip(long lease, float damage, Vector3[] start, Vector3[] end, float interval)
    {
        LeonController target = Player;
        if (lease <= 0 || lease != ResolvePhaseFourRentalVersion() || !phaseFourPlagaActive
            || HasActiveJaws || IsPhaseFourMeleeAttackActive || IsQTEControlled || IsDead
            || CurrentState != VillagerState.Chase || IsNavigationTraversalProtected
            || target == null || combatModule == null || actionCoordinator == null
            || !float.IsFinite(damage) || damage <= 0f || !float.IsFinite(interval) || interval <= 0f
            || !target.TryGetCurrentWorldCapsule(out var top, out var bottom, out float radius))
        {
            return false;
        }
        var capsule = new MeleeCapsule(top, bottom, radius);
        var previous = capsule;
        if (movingTargetFrame + 1 == Time.frameCount && movingTargetLease == lease && movingTarget == target)
        {
            previous = movingTargetCapsule;
        }
        movingTargetFrame = Time.frameCount;
        movingTargetLease = lease;
        movingTarget = target;
        movingTargetCapsule = capsule;
        if (!TrySweepWhip(start, end, previous, capsule, out float fraction, out Vector3 contact)
            || !HasClearLineToPlayer(false, float.PositiveInfinity))
        {
            return false;
        }
        var playerCombat = target.GetComponent<LeonCombat>();
        if (playerCombat == null || playerCombat.knifeModule == null || !playerCombat.knifeModule.Ready)
        {
            return false;
        }
        double time = Time.timeAsDouble - (1f - fraction) * interval;
        return combatModule.TryQueueDedicatedContact(damage, contact, time, true, true);
    }

    public bool TryCommitPhaseFourWhipHit(ActionHandle handle, float damage, Vector3[] start, Vector3[] end,
        float startFraction, float endFraction, float deltaTime, bool canParry)
    {
        return CommitPlagaSweep(handle, damage, start, end, startFraction, endFraction, deltaTime, false, canParry);
    }

    public bool TryCommitPhaseFourJawHit(ActionHandle handle, float damage, Vector3[] start, Vector3[] end,
        float startFraction, float endFraction, float deltaTime)
    {
        return CommitPlagaSweep(handle, damage, start, end, startFraction, endFraction, deltaTime, true, false);
    }

    private bool CommitPlagaSweep(ActionHandle handle, float damage, Vector3[] start, Vector3[] end,
        float startFraction, float endFraction, float deltaTime, bool jaws, bool canParry)
    {
        LeonController target = Player;
        if (!phaseFourPlagaActive || jaws != HasActiveJaws || target == null || actionCoordinator == null || !handle.Valid
            || handle != actionCoordinator.CurrentHandle || (phaseFourMeleeHitHandle == handle && phaseFourMeleeHitCommitted)
            || !float.IsFinite(damage) || damage <= 0f || !float.IsFinite(deltaTime) || deltaTime <= 0f
            || !(startFraction >= 0f && startFraction <= endFraction && endFraction <= 1f)
            || !target.TryGetCurrentWorldCapsule(out var top, out var bottom, out float radius))
        {
            return false;
        }

        var current = new MeleeCapsule(top, bottom, radius);
        var previous = current;
        if (whipSampleHandle == handle && whipTarget == target)
        {
            previous = previousWhipTarget;
        }
        var from = MeleeCapsule.Interpolate(previous, current, startFraction);
        var to = MeleeCapsule.Interpolate(previous, current, endFraction);
        if (!TrySweepPlaga(start, end, from, to, jaws, out float fraction, out Vector3 contact))
        {
            return false;
        }
        // 骨链已经限定距离，只检查视线遮挡，避免用根节点距离截断有高度差的射线。
        if (!HasClearLineToPlayer(false, float.PositiveInfinity))
        {
            return false;
        }

        phaseFourMeleeHitHandle = handle;
        phaseFourMeleeHitCommitted = true;
        if (jaws)
        {
            pendingJawCapture = handle;
            pendingJawContact = contact;
            pendingJawDamage = damage;
            return true;
        }
        float frameTime = Mathf.Lerp(startFraction, endFraction, fraction);
        double contactTime = Time.timeAsDouble - (1f - frameTime) * deltaTime;
        if (!canParry || combatModule == null || !combatModule.TryQueueDedicatedContact(damage, contact, contactTime, true))
        {
            target.TakeDamageFrom(damage, transform.position, contact, LeonHitIntensity.Light);
        }
        return true;
    }

    internal static bool TrySweepWhip(Vector3[] start, Vector3[] end, MeleeCapsule from, MeleeCapsule to,
        out float earliest, out Vector3 contact)
    {
        return TrySweepPlaga(start, end, from, to, false, out earliest, out contact);
    }

    internal static bool TrySweepPlaga(Vector3[] start, Vector3[] end, MeleeCapsule from, MeleeCapsule to,
        bool jaws, out float earliest, out Vector3 contact)
    {
        earliest = float.PositiveInfinity;
        contact = default;
        if (start == null || end == null || start.Length != 8 || end.Length != start.Length)
        {
            return false;
        }
        // 主鞭取连续骨链，颚部取虫头到四个末端的独立连线，禁止横穿张口空隙。
        int pointCount = 8;
        if (jaws)
        {
            pointCount = 5;
        }
        for (int i = 1; i < pointCount; i++)
        {
            int parent = i - 1;
            if (jaws)
            {
                parent = 0;
            }
            var first = new MeleeCapsule(start[parent], start[i], 0f);
            var last = new MeleeCapsule(end[parent], end[i], 0f);
            if (first.TrySweep(last, from, to, out float fraction, out var point, out _, out _) && fraction < earliest)
            {
                earliest = fraction;
                contact = point;
            }
        }
        return earliest <= 1f;
    }

    internal void RegisterPhaseFourWeaponSlot(string weaponSlotId, GameObject targetObject)
    {
        if (string.IsNullOrWhiteSpace(weaponSlotId) || targetObject == null)
        {
            return;
        }

        phaseFourWeaponSlotObjects[weaponSlotId] = targetObject;
    }

    internal void InitializePhaseFourParticipants()
    {
        phaseFourParticipants.Clear();
        phaseFourLethalInterceptors.Clear();
        phaseFourFlashInterceptors.Clear();
        phaseFourSocketCache.Clear();
        whipSampleHandle = default;
        whipTarget = null;
        phaseFourRangedHost = null;
        pitchforkTip = null;
        neckCapsules = null;
        neckEnds = null;
        jawCore = null;
        jawCoreHitbox = null;
        jawHead = null;
        jawTips = null;
        jawShells = null;

        MonoBehaviour[] behaviours = GetComponents<MonoBehaviour>();
        for (int index = 0; index < behaviours.Length; index++)
        {
            MonoBehaviour candidate = behaviours[index];
            if (candidate == null)
            {
                continue;
            }

            IEnemyPhaseFourLifecycleParticipant participant = candidate as IEnemyPhaseFourLifecycleParticipant;
            if (participant != null)
            {
                participant.BindHostChannel(animationPresenter, this);
                phaseFourParticipants.Add(participant);
                if (participant.ParticipantId == "Pitchfork_wp5804")
                {
                    pitchforkTip = FindChildTransformByName(transform, "TineTipPoint");
                }
                else if (participant.ParticipantId == "Plaga_Che3")
                {
                    CacheNeckHitboxes();
                }
            }

            IEnemyLethalMutationInterceptor interceptor = candidate as IEnemyLethalMutationInterceptor;
            if (interceptor != null)
            {
                phaseFourLethalInterceptors.Add(interceptor);
            }

            IEnemyPhaseFourFlashInterceptor flashInterceptor = candidate as IEnemyPhaseFourFlashInterceptor;
            if (flashInterceptor != null)
            {
                phaseFourFlashInterceptors.Add(flashInterceptor);
            }

            if (phaseFourRangedHost == null)
            {
                IEnemyRangedCombatHost rangedCandidate = candidate as IEnemyRangedCombatHost;
                if (rangedCandidate != null)
                {
                    phaseFourRangedHost = rangedCandidate;
                }
            }
        }

        dedicatedHeldVisual = null;
        if (pitchforkTip != null || phaseFourRangedHost != null)
        {
            foreach (var node in GetComponentsInChildren<Transform>(true))
            {
                if (node.name == "wp5801_Axe" || node.name == "wp5804_Pitchfork" || node.name == "wp5815_Crossbow")
                {
                    dedicatedHeldVisual = node;
                    break;
                }
            }
        }
        phaseFourParticipantsInitialized = true;
    }

    internal void SetStoryPlagaMutationBlocked(bool blocked)
    {
        storyPlagaMutationBlocked = blocked;
    }

    internal void TickPhaseFourParticipants(float deltaTime)
    {
        if (animationPresenter != null)
        {
            animationPresenter.TickPhaseFourDedicatedLayers(deltaTime);
        }

        if (!phaseFourParticipantsInitialized)
        {
            return;
        }

        bool isPaused = deltaTime <= 0f || Time.timeScale <= 0.0001f;
        float simulationTime = Time.time;
        long rentalVersion = ResolvePhaseFourRentalVersion();

        for (int index = 0; index < phaseFourParticipants.Count; index++)
        {
            phaseFourParticipants[index].TickPhaseFour(deltaTime, simulationTime, rentalVersion, isPaused);
        }
        if (!isPaused && pendingJawCapture.Valid)
        {
            ResolveJawCapture();
        }
        if (!isPaused && phaseFourPlagaActive && actionCoordinator != null && !IsDead && !IsQTEControlled)
        {
            for (int index = 0; index < phaseFourLethalInterceptors.Count; index++)
            {
                phaseFourLethalInterceptors[index].SyncRevealedHitboxes(actionCoordinator.CurrentHandle);
            }
        }
        if (!isPaused && phaseFourPlagaActive && IsPhaseFourMeleeAttackActive && actionCoordinator != null)
        {
            whipTarget = Player;
            whipSampleHandle = default;
            if (whipTarget != null && whipTarget.TryGetCurrentWorldCapsule(out var top, out var bottom, out float radius))
            {
                previousWhipTarget = new MeleeCapsule(top, bottom, radius);
                whipSampleHandle = actionCoordinator.CurrentHandle;
            }
        }
    }

    internal void LateTickPhaseFourParticipants(float deltaTime)
    {
        if (!phaseFourParticipantsInitialized)
        {
            return;
        }

        bool isPaused = deltaTime <= 0f || Time.timeScale <= 0.0001f;
        float simulationTime = Time.time;
        long rentalVersion = ResolvePhaseFourRentalVersion();

        for (int index = 0; index < phaseFourParticipants.Count; index++)
        {
            phaseFourParticipants[index].LateTickPhaseFour(deltaTime, simulationTime, rentalVersion, isPaused);
        }
        if (!isPaused && HasActiveJaws)
        {
            FitNeckHitboxes();
        }
    }

    private void CacheNeckHitboxes()
    {
        var capsules = new CapsuleCollider[9];
        var ends = new Transform[9];
        Transform bone = FindChildTransformByName(transform, "Neck_Chain_00");
        for (int i = 0; i < capsules.Length; i++)
        {
            if (bone == null)
            {
                return;
            }
            var node = bone.Find("PlagaNeckHit_" + i);
            string next = "Neck_Chain_end";
            if (i < 8)
            {
                next = "Neck_Chain_0" + (i + 1);
            }
            bone = bone.Find(next);
            if (node == null || bone == null || !node.TryGetComponent(out capsules[i]))
            {
                return;
            }
            ends[i] = bone;
        }
        neckCapsules = capsules;
        neckEnds = ends;
        Transform weak = FindChildTransformByName(transform, "PlagaChe3WeakPoint");
        jawHead = FindChildTransformByName(transform, "ParasiteHead");
        if (weak == null || jawHead == null)
        {
            return;
        }
        string[] names = { "L_UpperJaw2", "R_UpperJaw2", "L_LowerJaw2", "R_LowerJaw2" };
        var tips = new Transform[4];
        var shells = new CapsuleCollider[4];
        for (int i = 0; i < tips.Length; i++)
        {
            tips[i] = FindChildTransformByName(jawHead, names[i]);
            var node = weak.Find("PlagaJawShell_" + i);
            if (tips[i] == null || node == null || !node.TryGetComponent(out shells[i]))
            {
                return;
            }
        }
        jawTips = tips;
        jawShells = shells;
        jawCoreHitbox = weak.GetComponent<EnemyHitbox>();
        jawCore = weak.GetComponent<SphereCollider>();
    }

    private void FitJawHitboxes()
    {
        if (jawCore == null || jawCoreHitbox == null || !jawCore.enabled)
        {
            return;
        }

        // 内核蒙皮靠近虫头。沿用原弱点对象与启停链，不能让颈链中段承受头部倍率。
        Transform root = jawCore.transform;
        jawCore.center = root.InverseTransformPoint(jawHead.position);
        for (int i = 0; i < jawTips.Length; i++)
        {
            var capsule = jawShells[i];
            Vector3 tip = root.InverseTransformPoint(jawTips[i].position);
            Vector3 start = root.InverseTransformPoint(jawTips[i].parent.position);
            Vector3 axis = tip - start;
            capsule.transform.localPosition = (start + tip) * 0.5f;
            if (axis.sqrMagnitude > 0.0000000001f)
            {
                capsule.transform.localRotation = Quaternion.FromToRotation(Vector3.up, axis);
            }
            capsule.height = axis.magnitude + 2f * capsule.radius;
        }

        Vector3 top = (jawTips[0].position + jawTips[1].position) * 0.5f;
        Vector3 bottom = (jawTips[2].position + jawTips[3].position) * 0.5f;
        float gap = Vector3.Distance(top, bottom);
        float scale = Mathf.Max(0.0001f, Mathf.Abs(root.lossyScale.x));
        // 闭颚循环实测最大开口约 0.102 米。两侧壳体相接时只保留普通外壳伤害。
        float aperture = gap * 0.5f - jawShells[0].radius * scale;
        if (aperture <= 0f)
        {
            jawCoreHitbox.hitboxType = HitboxType.Chest;
            jawCore.radius = 0.001f;
        }
        else
        {
            jawCoreHitbox.hitboxType = HitboxType.Head;
            jawCore.radius = Mathf.Min(0.0026f, aperture / scale);
        }
    }

    private void FitNeckHitboxes()
    {
        FitJawHitboxes();
        for (int i = 0; i < neckCapsules.Length; i++)
        {
            CapsuleCollider capsule = neckCapsules[i];
            if (!capsule.enabled)
            {
                continue;
            }
            Vector3 axis = neckEnds[i].localPosition;
            float length = axis.magnitude;
            if (length > 0.000001f)
            {
                capsule.transform.localRotation = Quaternion.FromToRotation(Vector3.up, axis / length);
            }
            capsule.center = Vector3.up * (length * 0.5f);
            capsule.height = length + 2f * capsule.radius;
        }
    }

    internal bool TryInterceptPhaseFourLethalMutation(
        float incomingDamage,
        EnemyLethalDamageSourceKind sourceKind,
        out bool suppressDismemberment)
    {
        suppressDismemberment = false;
        if (storyPlagaMutationBlocked || missionEnemyType != MissionEnemyType.Ganado)
        {
            return false;
        }

        if (!phaseFourParticipantsInitialized || phaseFourLethalInterceptors.Count == 0)
        {
            return false;
        }

        if (phaseFourPlagaMutatedInRental || IsNavigationTraversalProtected || IsQTEControlled)
        {
            return false;
        }

        if (healthModule != null && healthModule.LifePhase != EnemyLifePhase.Alive)
        {
            return false;
        }

        if (sourceKind == EnemyLethalDamageSourceKind.KnifeExecution
            || sourceKind == EnemyLethalDamageSourceKind.QteFinisher
            || sourceKind == EnemyLethalDamageSourceKind.Explosive
            || sourceKind == EnemyLethalDamageSourceKind.Flashbang)
        {
            return false;
        }

        bool isStanding = CurrentState != VillagerState.Crawl && CurrentState != VillagerState.Dead;
        bool isDownFaceUp = false;
        if (combatModule != null)
        {
            isDownFaceUp = combatModule.NativeDownFaceUpForModule;
        }

        long rentalVersion = ResolvePhaseFourRentalVersion();

        for (int index = 0; index < phaseFourLethalInterceptors.Count; index++)
        {
            bool localSuppress;
            if (phaseFourLethalInterceptors[index].TryInterceptLethalDamage(
                incomingDamage,
                sourceKind,
                isStanding,
                isDownFaceUp,
                rentalVersion,
                out localSuppress))
            {
                phaseFourPlagaMutatedInRental = true;
                phaseFourDismembermentSuppressed = localSuppress;
                if (localSuppress)
                {
                    suppressDismemberment = true;
                }

                return true;
            }
        }

        return false;
    }

    internal bool TryInterceptPhaseFourFlashbang(float blindDurationSeconds, bool hasDirectLineOfSight)
    {
        if (!phaseFourParticipantsInitialized || phaseFourFlashInterceptors.Count == 0)
        {
            return false;
        }

        long rentalVersion = ResolvePhaseFourRentalVersion();

        for (int index = 0; index < phaseFourFlashInterceptors.Count; index++)
        {
            if (phaseFourFlashInterceptors[index].TryInterceptFlashbangHit(
                blindDurationSeconds,
                hasDirectLineOfSight,
                rentalVersion))
            {
                return true;
            }
        }

        return false;
    }

    // 仅退出持械层，受击和死亡由动作协调器换发凭证，保留爆虫的独立死亡流程。
    internal void InterruptDedicatedWeaponPose(bool terminal)
    {
        if (!phaseFourParticipantsInitialized)
        {
            return;
        }
        if (terminal && dedicatedHeldVisual != null && !dedicatedWeaponReleased)
        {
            DetachDedicatedVisual();
            dedicatedWeaponReleased = true;
        }
        foreach (var participant in phaseFourParticipants)
        {
            if (phaseFourPlagaActive && participant.ParticipantId.StartsWith("Plaga", StringComparison.Ordinal))
            {
                if (terminal)
                {
                    ApplyWeakPointState("PlagaChe2WeakPoint", false);
                    ApplyWeakPointState("PlagaChe3WeakPoint", false);
                    participant.OnPhaseFourTerminalDeath(ResolvePhaseFourRentalVersion());
                }
                else
                {
                    participant.OnPhaseFourHitInterrupted(ResolvePhaseFourRentalVersion());
                }
                continue;
            }
            if (participant.ParticipantId != "Pitchfork_wp5804" && !(participant is IEnemyRangedCombatHost))
            {
                continue;
            }
            if (terminal)
            {
                participant.OnPhaseFourTerminalDeath(ResolvePhaseFourRentalVersion());
            }
            else
            {
                participant.OnPhaseFourHitInterrupted(ResolvePhaseFourRentalVersion());
            }
        }
    }

    internal void NotifyPhaseFourHitInterrupted()
    {
        InvalidatePhaseFourActionHandle();
        if (!phaseFourParticipantsInitialized)
        {
            return;
        }

        long rentalVersion = ResolvePhaseFourRentalVersion();

        for (int index = 0; index < phaseFourParticipants.Count; index++)
        {
            phaseFourParticipants[index].OnPhaseFourHitInterrupted(rentalVersion);
        }
    }

    internal void NotifyPhaseFourTerminalDeath()
    {
        InvalidatePhaseFourActionHandle();
        if (!phaseFourParticipantsInitialized)
        {
            return;
        }

        long rentalVersion = ResolvePhaseFourRentalVersion();

        for (int index = 0; index < phaseFourParticipants.Count; index++)
        {
            phaseFourParticipants[index].OnPhaseFourTerminalDeath(rentalVersion);
        }
    }

    internal void ResetPhaseFourParticipantsForPool(long nextRentalVersion)
    {
        if (nextRentalVersion > 0)
        {
            phaseFourFallbackLeaseVersion = nextRentalVersion;
        }

        InvalidatePhaseFourActionHandle();
        storyPlagaMutationBlocked = false;
        ReturnDetachedVisual();
        dedicatedWeaponReleased = false;
        phaseFourPlagaMutatedInRental = false;
        pendingJawCapture = default;
        OfferingJawCapture = false;
        movingTargetFrame = -1;
        movingTarget = null;
        movingTargetLease = 0;
        movingTargetCapsule = default;
        phaseFourPlagaActive = false;
        whipTarget = null;
        whipSampleHandle = default;
        phaseFourDismembermentSuppressed = false;
        ApplyPlagaHeadRenderAndHitboxState(false, false);
        ApplyWeakPointState("PlagaChe2WeakPoint", false);
        ApplyWeakPointState("PlagaChe3WeakPoint", false);

        if (!phaseFourParticipantsInitialized)
        {
            return;
        }

        for (int index = 0; index < phaseFourParticipants.Count; index++)
        {
            phaseFourParticipants[index].OnPhaseFourResetForPool(nextRentalVersion);
        }
    }

    public bool TryReadAttachmentWorldPose(
        string socketName,
        out Vector3 worldPosition,
        out Quaternion worldRotation)
    {
        if (string.IsNullOrWhiteSpace(socketName))
        {
            worldPosition = Vector3.zero;
            worldRotation = Quaternion.identity;
            return false;
        }

        Transform target;
        if (!phaseFourSocketCache.TryGetValue(socketName, out target) || target == null)
        {
            target = FindChildTransformByName(transform, socketName);
            if (target != null)
            {
                phaseFourSocketCache[socketName] = target;
            }
        }

        if (target == null)
        {
            worldPosition = Vector3.zero;
            worldRotation = Quaternion.identity;
            return false;
        }

        worldPosition = target.position;
        worldRotation = target.rotation;
        return true;
    }

    public bool TryCommitWeaponVisibility(string weaponSlotId, bool visible, ActionHandle handle)
    {
        if (string.IsNullOrWhiteSpace(weaponSlotId) || (visible && dedicatedWeaponReleased))
        {
            return false;
        }

        if (!IsActionHandleValid(handle))
        {
            return false;
        }

        GameObject slotObj;
        if (phaseFourWeaponSlotObjects.TryGetValue(weaponSlotId, out slotObj) && slotObj != null)
        {
            slotObj.SetActive(visible);
            return true;
        }

        Transform found = FindChildTransformByName(transform, weaponSlotId);
        if (found != null)
        {
            phaseFourWeaponSlotObjects[weaponSlotId] = found.gameObject;
            found.gameObject.SetActive(visible);
            return true;
        }

        return false;
    }

    public string ReadMotionOwnerName()
    {
        if (motionExecutor == null || !motionExecutor.CurrentToken.Valid)
        {
            return "None";
        }

        return motionExecutor.CurrentToken.Source.ToString();
    }

    private long ResolvePhaseFourRentalVersion()
    {
        if (actionCoordinator != null && actionCoordinator.Identity.Valid)
        {
            return actionCoordinator.Identity.LeaseVersion;
        }

        return phaseFourFallbackLeaseVersion;
    }

    public ActionHandle IssuePhaseFourActionHandle()
    {
        if (actionCoordinator != null && actionCoordinator.Identity.Valid)
        {
            return actionCoordinator.IssuePhaseFourHandle();
        }

        phaseFourFallbackActionId++;
        phaseFourFallbackActiveHandle = new ActionHandle(new ObjectIdentity(GetInstanceID(), phaseFourFallbackLeaseVersion), phaseFourFallbackActionId);
        return phaseFourFallbackActiveHandle;
    }

    public void InvalidatePhaseFourActionHandle()
    {
        if (actionCoordinator != null && actionCoordinator.Identity.Valid)
        {
            actionCoordinator.InvalidateCurrentHandleForPhaseFour();
            return;
        }

        phaseFourFallbackActionId++;
        phaseFourFallbackActiveHandle = new ActionHandle(new ObjectIdentity(GetInstanceID(), phaseFourFallbackLeaseVersion), phaseFourFallbackActionId);
    }

    public bool IsActionHandleValid(ActionHandle handle)
    {
        if (!handle.Valid)
        {
            return false;
        }

        if (actionCoordinator != null && actionCoordinator.Identity.Valid)
        {
            return actionCoordinator.CallbackValid(handle);
        }

        return phaseFourFallbackActiveHandle.Valid && handle == phaseFourFallbackActiveHandle;
    }

    public bool TryCommitPlagaHeadState(bool hideHostHead, bool showNeckWound, ActionHandle handle)
    {
        if (!IsActionHandleValid(handle))
        {
            return false;
        }

        ApplyPlagaHeadRenderAndHitboxState(hideHostHead, showNeckWound);
        return true;
    }

    public bool TrySetWeakPointHitboxActive(string weakPointRootName, bool active, ActionHandle handle)
    {
        if (string.IsNullOrWhiteSpace(weakPointRootName) || !IsActionHandleValid(handle))
        {
            return false;
        }

        return ApplyWeakPointState(weakPointRootName, active);
    }

    public bool TryCommitPlagaSurvivalHealth(float mutatedHealth, ActionHandle handle)
    {
        if (!IsActionHandleValid(handle) || healthModule == null || !healthModule.Ready || healthModule.HasDeath)
        {
            return false;
        }

        float resolvedHealth = Mathf.Max(1f, mutatedHealth);
        healthModule.SetAliveCharacterValidateHealth(resolvedHealth);
        if (animationPresenter != null)
        {
            animationPresenter.UpdateHealthAnimationParameter();
        }

        return true;
    }

    public void RequestPhaseFourTerminalDeath(EnemyLethalDamageSourceKind sourceKind, ActionHandle handle)
    {
        if (!IsRuntimeInitialized || IsDead || (handle.Valid && !IsActionHandleValid(handle)))
        {
            return;
        }
        if (healthModule != null && healthModule.Ready && !healthModule.HasDeath)
        {
            float fatalDamage = Mathf.Max(currentHealth, 1f) + 10f;
            healthModule.CommitCompatibleDamage(fatalDamage);
            if (animationPresenter != null)
            {
                animationPresenter.UpdateHealthAnimationParameter();
            }
        }

        if (EnemyAIManager.HasInstance)
        {
            EnemyAIManager.Instance.ReleaseCombatReservation(this);
            if (qteParticipant != null)
            {
                EnemyAIManager.Instance.UnregisterPromptCandidate(qteParticipant);
            }
        }

        BeginDeath();
    }

    public void NotifyPlagaMutationActive(bool active)
    {
        phaseFourPlagaActive = active;
        phaseFourDismembermentSuppressed = active;
        if (!active)
        {
            return;
        }

        if (combatModule != null)
        {
            combatModule.CancelNativeCombat(false);
        }

        if (EnemyAIManager.HasInstance)
        {
            EnemyAIManager.Instance.ReleaseCombatReservation(this);
            if (qteParticipant != null)
            {
                EnemyAIManager.Instance.UnregisterPromptCandidate(qteParticipant);
            }
        }

        ReleaseWeaponForTransformation();

        foreach (KeyValuePair<string, GameObject> pair in phaseFourWeaponSlotObjects)
        {
            if (pair.Value != null)
            {
                pair.Value.SetActive(false);
            }
        }
    }

    public bool IsHostInProtectedAction()
    {
        return IsNavigationTraversalProtected || IsQTEControlled;
    }

    public bool TryReadTargetWorldPosition(out Vector3 targetPosition)
    {
        LeonController currentPlayer = Player;
        if (currentPlayer != null && currentPlayer.isActiveAndEnabled)
        {
            targetPosition = currentPlayer.transform.position;
            return true;
        }

        targetPosition = Vector3.zero;
        return false;
    }

    public bool TryReserveRangedCombatSlot()
    {
        if (IsDead || IsQTEControlled || IsNavigationTraversalProtected)
        {
            return false;
        }

        if (!EnemyAIManager.HasInstance)
        {
            return true;
        }

        return EnemyAIManager.Instance.TryReserveRanged(this);
    }

    public void ReleaseRangedCombatSlot()
    {
        if (EnemyAIManager.HasInstance)
        {
            EnemyAIManager.Instance.ReleaseRanged(this);
        }
    }

    public bool TryRequestRangedMoveDestination(Vector3 worldDestination, float stopDistance)
    {
        if (IsDead || IsQTEControlled || IsNavigationTraversalProtected || agent == null)
        {
            return false;
        }

        if (actionCoordinator != null && CurrentState != VillagerState.Chase)
        {
            actionCoordinator.RequestAction(ActionKind.Chase, "PhaseFourRangedMove");
        }

        agent.isStopped = false;
        return agent.SetDestination(worldDestination);
    }

    public void StopRangedMove()
    {
        if (IsDead || IsQTEControlled)
        {
            return;
        }

        StopPathMovementWithAnimationBlend();
    }

    public void RequestRangedFaceTarget(Vector3 worldTarget)
    {
        if (IsDead || IsQTEControlled || IsNavigationTraversalProtected)
        {
            return;
        }

        float turnRate = Mathf.Max(180f, alertTurnSpeed);
        FaceLookPosition(worldTarget, turnRate);
    }

    private void ApplyPlagaHeadRenderAndHitboxState(bool hideHostHead, bool showNeckWound)
    {
        Transform[] allTransforms = GetComponentsInChildren<Transform>(true);
        for (int index = 0; index < allTransforms.Length; index++)
        {
            Transform node = allTransforms[index];
            if (node == null)
            {
                continue;
            }

            string nodeName = node.name;
            if (nodeName.IndexOf("chc000_10_00__", StringComparison.Ordinal) >= 0
                || string.Equals(nodeName, "chc000_00_00__Group_200_Sub_1__Neck_Mat", StringComparison.Ordinal))
            {
                node.gameObject.SetActive(!hideHostHead);
            }
            else if (string.Equals(nodeName, "chc000_00_00__Group_200_Sub_0__Neck_Damage_Mat", StringComparison.Ordinal))
            {
                // 预制件中的创口蒙皮默认禁用，单独激活节点不会显示创口。
                if (node.TryGetComponent(out SkinnedMeshRenderer wound))
                {
                    wound.enabled = showNeckWound;
                }
                node.gameObject.SetActive(showNeckWound);
            }
        }

        EnemyHitbox[] hitboxes = GetComponentsInChildren<EnemyHitbox>(true);
        for (int index = 0; index < hitboxes.Length; index++)
        {
            EnemyHitbox box = hitboxes[index];
            if (box == null || box.hitboxType != HitboxType.Head)
            {
                continue;
            }

            if (box.name.IndexOf("Plaga", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                continue;
            }

            box.enabled = !hideHostHead;
            Collider col = box.GetComponent<Collider>();
            if (col != null)
            {
                col.enabled = !hideHostHead;
            }
        }
    }

    private bool ApplyWeakPointState(string weakPointRootName, bool active)
    {
        Transform weakRoot = FindChildTransformByName(transform, weakPointRootName);
        if (weakRoot == null)
        {
            return false;
        }

        if (weakPointRootName == "PlagaChe3WeakPoint" && neckCapsules != null)
        {
            foreach (var capsule in neckCapsules)
            {
                capsule.GetComponent<EnemyHitbox>().enabled = active;
                capsule.enabled = active;
            }

        }
        EnemyHitbox[] boxes = weakRoot.GetComponentsInChildren<EnemyHitbox>(true);
        for (int index = 0; index < boxes.Length; index++)
        {
            EnemyHitbox box = boxes[index];
            if (box == null)
            {
                continue;
            }

            box.enabled = active;
            Collider col = box.GetComponent<Collider>();
            if (col != null)
            {
                col.enabled = active;
            }
        }

        if (weakPointRootName == "PlagaChe3WeakPoint" && neckCapsules != null)
        {
            if (active)
            {
                FitNeckHitboxes();
            }
            else if (jawCore != null && jawCoreHitbox != null)
            {
                jawCoreHitbox.hitboxType = HitboxType.Head;
                jawCore.center = Vector3.zero;
                jawCore.radius = 0.0026f;
            }
        }
        return true;
    }

    private static Transform FindChildTransformByName(Transform root, string targetName)
    {
        if (root == null)
        {
            return null;
        }

        Transform[] allChildren = root.GetComponentsInChildren<Transform>(true);
        for (int index = 0; index < allChildren.Length; index++)
        {
            Transform candidate = allChildren[index];
            if (candidate != null && string.Equals(candidate.name, targetName, StringComparison.Ordinal))
            {
                return candidate;
            }
        }

        return null;
    }
}
