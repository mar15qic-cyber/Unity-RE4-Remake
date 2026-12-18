using RE4.ChapterOne;
using UnityEngine;

public sealed partial class EnemyAnimationAdapter
{
    internal const string NativeGaitPaceParameter = "NativeGaitPace";
    internal const string NativeGaitTag = "NativeGanadoGait";
    private const float NativeGaitBlendSeconds = 0.12f;
    private const float SourceGaitFrameRate = 60f;
    private static readonly int HashSawWalkStart = Animator.StringToHash("Salvador_1000");
    private static readonly int HashGanadoWalkStart = Animator.StringToHash("Base Layer.Ganado_1000");
    private float hitWalkStartUntil = float.NegativeInfinity;
    private static readonly int HashNativeGaitPace = Animator.StringToHash(NativeGaitPaceParameter);
    private static readonly int HashNativeLocomotion = Animator.StringToHash("Base Layer.Locomotion");

    [SerializeField] private bool nativeArmedGait;
    [SerializeField] private bool nativeSawGait;
    private bool hasNativeGaitPace;
    private int nativeGaitPace;
    private string nativeGaitEdge;

    private const float NativeTurnEnterAngle90 = 55f;
    private const float NativeTurnEnterAngle180 = 135f;
    private const float NativeTurnMovingReverseAngle = 135f;
    private const float NativeTurnCooldownSeconds = 0.6f;
    private const float NativeTurnMaxCorrectionRate = 140f;
    private const float NativeTurnPostWindowTrackRate = 120f;
    private const float NativeTurnInPlaceMaxDisplacement = 0.35f;

    private string activeNativeTurnEdge;
    private int activeNativeTurnStateHash;
    private ChapterOneRootActor.EnemyTurnGait activeNativeTurnData;
    private bool nativeTurnInPlaceMode;
    private Vector3 nativeTurnTargetDirection;
    private float nativeTurnAccumulatedAnimYaw;
    private float nativeTurnInPlaceMovedDistance;
    private float nativeTurnCooldownUntil = float.NegativeInfinity;
    private bool nativeSawTurnUseVariantB;
    private int nativeTurnStartFrameCount = -1;

    /// <summary>当前是否处于原生转向动画接管期间。</summary>
    internal bool IsNativeTurnActive
    {
        get
        {
            return activeNativeTurnEdge != null;
        }
    }

    /// <summary>当前原生转向是否属于原地警戒或近身等待转向模式。</summary>
    internal bool IsNativeTurnInPlace
    {
        get
        {
            return activeNativeTurnEdge != null && nativeTurnInPlaceMode;
        }
    }

    internal void SwitchToUnarmedGanadoGait()
    {
        ResetNativeFootContacts();
        nativeArmedGait = false;
        ConfigureNativeFootContacts(true);
        nativeGaitEdge = null;
        ClearNativeTurnState(false);
        SetNativeGaitPace(0);
    }

    internal void UpdateNativeStandingGait()
    {
        if (UpdateRevivedStandingGait())
        {
            return;
        }
        if (!hasNativeGaitPace || !host.UsesNativeStandingStride)
        {
            ClearNativeTurnState(false);
            return;
        }

        if (activeNativeTurnEdge != null)
        {
            UpdateActiveNativeStandingTurn();
            return;
        }

        AnimatorStateInfo state = anim.GetCurrentAnimatorStateInfo(0);
        bool gaitState = state.IsTag(NativeGaitTag);
        if (!gaitState && state.fullPathHash != HashNativeLocomotion)
        {
            if (!anim.IsInTransition(0))
            {
                nativeGaitEdge = null;
                SetNativeGaitPace(0);
            }
            return;
        }

        // 让受击和攻击从当前脚相淡出，等动作接管后再清理步态参数。
        if (anim.IsInTransition(0) || host.IsQTEControlled
            || CurrentState == VillagerState.Staggered || CurrentState == VillagerState.Dead
            || CurrentState == VillagerState.Attack || CurrentState == VillagerState.CrawlAttack
            || CurrentMovementMode != EnemyMovementMode.StandingPathRootMotion && CurrentMovementMode != EnemyMovementMode.FullyStopped)
        {
            return;
        }

        if (nativeSawGait)
        {
            ChainsawManAnimationBridge bridge = host.ArchitectureReadChainsawBridge;
            if (bridge != null && bridge.InPlaceIntimidationMiddle)
            {
                return;
            }
        }

        float remaining = host.NativeGaitDistanceToStop;
        int requested = ResolveNativeGaitPace(remaining);
        if (gaitState)
        {
            if (nativeSawGait && state.shortNameHash == HashSawWalkStart
                || Time.time < hitWalkStartUntil && state.fullPathHash == HashGanadoWalkStart)
            {
                // Animator 在受击通知中接收过渡，下一个更新才会报告起步状态。
                nativeGaitEdge = "Ganado_1000";
                if (requested == 0 && Time.time < hitWalkStartUntil && CurrentState == VillagerState.Chase
                    && host.Player != null && host.PlayerDistance > host.StandingApproachRange)
                {
                    // 寻路重新给出步速前，保留已进入的起步。碰撞与实际位移仍由运动执行器决定。
                    return;
                }
            }
            if (nativeGaitEdge == null || !TryGetStandingGait(nativeGaitEdge, out var edge))
            {
                ReturnToNativeCycle(0, 0);
                return;
            }
            float resumeWalkThreshold = edge.travel + 0.55f;
            if (nativeSawGait)
            {
                resumeWalkThreshold = Mathf.Max(resumeWalkThreshold, 1.25f);
            }
            if (edge.toPace == 0 && requested > 0 && remaining > resumeWalkThreshold)
            {
                StartNativeGaitEdge("Ganado_1000");
                return;
            }
            if (edge.toPace > 0 && requested == 0)
            {
                if (edge.fromPace == 0 && state.normalizedTime * state.length < 0.25f)
                {
                    ReturnToNativeCycle(0, 0);
                }
                else
                {
                    StartNativeGaitEdge(SelectNativeGaitStop(edge.toPace, edge.entryPhase, remaining));
                }
                return;
            }
            if (state.normalizedTime * state.length >= edge.exitFrame / SourceGaitFrameRate)
            {
                ReturnToNativeCycle(edge.toPace, edge.cycleFrame);
            }
            return;
        }

        float phase = Mathf.Repeat(state.normalizedTime, 1f);
        if (nativeGaitPace > 0)
        {
            string stop = SelectNativeGaitStop(nativeGaitPace, phase, remaining);
            if (requested == 0 || TryGetStandingGait(stop, out var brake) && remaining <= brake.travel + 0.05f)
            {
                StartNativeGaitEdge(stop);
                return;
            }
        }
        if (requested == nativeGaitPace)
        {
            return;
        }
        if (nativeGaitPace == 0)
        {
            float walkStartThreshold = 0.04f;
            if (nativeSawGait)
            {
                if (host != null && host.HasActivePlatformExitClearance)
                {
                    walkStartThreshold = 0.25f;
                }
                else
                {
                    // 电锯人停步制动距离最高达 1.11m，起步增加滞回门槛，避免原地反复放锯起步又立刻抬锯停步。
                    walkStartThreshold = 1.25f;
                }
            }
            if (requested == 2)
            {
                if (lastStableStandingMoveDirection.sqrMagnitude > 0.01f
                    && TryBeginNativeStandingTurn(lastStableStandingMoveDirection, false))
                {
                    return;
                }
                StartNativeGaitEdge("Ganado_2000");
            }
            else if (remaining > walkStartThreshold)
            {
                if (lastStableStandingMoveDirection.sqrMagnitude > 0.01f
                    && TryBeginNativeStandingTurn(lastStableStandingMoveDirection, false))
                {
                    return;
                }
                StartNativeGaitEdge("Ganado_1000");
            }
        }
        else if (nativeGaitPace < requested)
        {
            StartNativeGaitEdge(SelectNativeGaitEdge("Ganado_0350", "Ganado_0351", phase, remaining - 2.1f));
        }
        else
        {
            StartNativeGaitEdge(SelectNativeGaitEdge("Ganado_0352", "Ganado_0353", phase, remaining));
        }
    }

    private int ResolveNativeGaitPace(float remaining)
    {
        if (CurrentMovementMode != EnemyMovementMode.StandingPathRootMotion || !standingLocomotionVisible
            || requestedStandingMoveParameter <= 0.02f)
        {
            return 0;
        }

        float runRange = 6.6f;
        if (nativeGaitPace == 2)
        {
            runRange = 4.3f;
        }
        if (nativeArmedGait)
        {
            runRange += 0.9f;
        }
        if (CurrentState == VillagerState.Chase && requestedStandingMoveParameter >= EnemyContext.StandingWalkMoveParameter
            && remaining >= runRange)
        {
            return 2;
        }
        return 1;
    }

    private string SelectNativeGaitStop(int pace, float phase, float remaining)
    {
        if (pace == 2)
        {
            if (nativeSawGait)
            {
                return "Ganado_2002";
            }
            return SelectNativeGaitEdge("Ganado_2002", "Ganado_2003", phase, remaining + 0.18f);
        }
        return SelectNativeGaitEdge("Ganado_1002", "Ganado_1003", phase, remaining + 0.18f);
    }

    private string SelectNativeGaitEdge(string first, string second, float phase, float available)
    {
        TryGetStandingGait(first, out var firstEdge);
        TryGetStandingGait(second, out var secondEdge);
        if (Cost(firstEdge) <= Cost(secondEdge))
        {
            return first;
        }
        return second;

        float Cost(ChapterOneRootActor.EnemyGait edge)
        {
            float phaseError = Mathf.Abs(Mathf.DeltaAngle(phase * 360f, edge.entryPhase * 360f)) / 360f;
            return phaseError + Mathf.Max(0f, edge.travel - available) * 0.7f;
        }
    }

    private bool TryGetStandingGait(string id, out ChapterOneRootActor.EnemyGait edge)
    {
        if (nativeSawGait)
        {
            return ChapterOneRootActor.TryGetEnemyGait(SawGaitStateName(id), out edge);
        }
        if (nativeArmedGait)
        {
            string suffix = id.Substring("Ganado".Length);
            return ChapterOneRootActor.TryGetEnemyGait("GanadoArmed" + suffix, out edge);
        }
        return ChapterOneRootActor.TryGetEnemyGait(id, out edge);
    }

    internal bool BlendSawHitIntoPursuit()
    {
        if (!nativeSawGait || !hasNativeGaitPace || anim == null || !host.UsesNativeStandingStride)
        {
            return false;
        }

        // 起步与受击末尾都是低位持锯。直接交接，避免经过高位待机。
        var state = anim.GetCurrentAnimatorStateInfo(0);
        float remaining = Mathf.Max(0f, (1f - state.normalizedTime) * state.length);
        StartHitWalk(Mathf.Min(.22f, remaining), 0f);
        return true;
    }

    private void StartHitWalk(float visualBlend, float recoverySeconds)
    {
        hitWalkStartUntil = Time.time + recoverySeconds + host.staggerRecoveryMovementDelay
            + host.staggerRecoveryAccelerationDuration;
        StartNativeGaitEdge("Ganado_1000", visualBlend);
    }

    private void StartNativeGaitEdge(string edge, float blendSeconds = NativeGaitBlendSeconds)
    {
        nativeGaitEdge = edge;
        string state = edge;
        if (nativeSawGait)
        {
            state = SawGaitStateName(edge);
        }
        anim.CrossFadeInFixedTime(Animator.StringToHash("Base Layer." + state), blendSeconds, 0);
    }

    private static string SawGaitStateName(string id) => "Salvador" + id.Substring("Ganado".Length);

    private void ReturnToNativeCycle(int pace, int sourceFrame)
    {
        nativeGaitEdge = null;
        SetNativeGaitPace(pace);
        anim.CrossFadeInFixedTime(HashNativeLocomotion, NativeGaitBlendSeconds, 0, sourceFrame / SourceGaitFrameRate);
    }

    private void SetNativeGaitPace(int pace)
    {
        if (nativeGaitPace != pace)
        {
            nativeGaitPace = pace;
            anim.SetFloat(HashNativeGaitPace, pace);
        }
    }

    /// <summary>清理原生转向事务全部运行状态；按需设置短暂触发冷却防止角度边界抖动。</summary>
    internal void ClearNativeTurnState(bool applyCooldown)
    {
        activeNativeTurnEdge = null;
        activeNativeTurnStateHash = 0;
        activeNativeTurnData = default;
        nativeTurnInPlaceMode = false;
        nativeTurnTargetDirection = Vector3.zero;
        nativeTurnAccumulatedAnimYaw = 0f;
        nativeTurnInPlaceMovedDistance = 0f;
        nativeTurnStartFrameCount = -1;
        if (applyCooldown)
        {
            nativeTurnCooldownUntil = Time.time + NativeTurnCooldownSeconds;
        }
    }

    /// <summary>在转向期间刷新实时目标方向，供增量角修正收敛至最新目标。</summary>
    internal void UpdateNativeTurnTargetDirection(Vector3 desiredDirection)
    {
        if (activeNativeTurnEdge == null)
        {
            return;
        }

        desiredDirection.y = 0f;
        if (desiredDirection.sqrMagnitude > 0.0001f)
        {
            nativeTurnTargetDirection = desiredDirection.normalized;
        }
    }

    /// <summary>尝试启动一次原生站立转向动画；未满足角度门槛、处于狭窄豁免区或冷却中时返回 false。</summary>
    internal bool TryBeginNativeStandingTurn(Vector3 desiredDirection, bool inPlaceMode)
    {
        if (anim == null || host == null || !hasNativeGaitPace || !host.UsesNativeStandingStride || HasRevivedGait)
        {
            return false;
        }

        if (activeNativeTurnEdge != null || Time.time < nativeTurnCooldownUntil || anim.IsInTransition(0))
        {
            return false;
        }

        if (host.IsQTEControlled || host.IsDead || host.IsNativeTurnExempted)
        {
            return false;
        }

        if (CurrentState == VillagerState.Staggered || CurrentState == VillagerState.Dead
            || CurrentState == VillagerState.Attack || CurrentState == VillagerState.CrawlAttack
            || CurrentState == VillagerState.Crawl)
        {
            return false;
        }

        if (nativeSawGait)
        {
            ChainsawManAnimationBridge bridge = host.ArchitectureReadChainsawBridge;
            if (bridge != null && bridge.InPlaceIntimidationMiddle)
            {
                return false;
            }
        }

        AnimatorStateInfo currentState = anim.GetCurrentAnimatorStateInfo(0);
        bool inLocomotion = currentState.fullPathHash == HashNativeLocomotion;
        bool inGaitEdge = currentState.IsTag(NativeGaitTag);
        if (!inLocomotion && !inGaitEdge)
        {
            return false;
        }

        desiredDirection.y = 0f;
        if (desiredDirection.sqrMagnitude <= 0.0001f)
        {
            return false;
        }

        Vector3 normalizedDesired = desiredDirection.normalized;
        Vector3 currentForward = transform.forward;
        currentForward.y = 0f;
        if (currentForward.sqrMagnitude <= 0.0001f)
        {
            return false;
        }
        currentForward.Normalize();

        float signedAngle = Vector3.SignedAngle(currentForward, normalizedDesired, Vector3.up);
        int evaluationPace = nativeGaitPace;
        if (inPlaceMode)
        {
            evaluationPace = 0;
        }

        string edgeId = SelectNativeTurnEdgeId(nativeSawGait, nativeSawTurnUseVariantB, evaluationPace, inPlaceMode, signedAngle);
        if (edgeId == null)
        {
            return false;
        }

        if (!TryGetStandingTurnGait(edgeId, out ChapterOneRootActor.EnemyTurnGait turnData))
        {
            return false;
        }

        string stateName = edgeId;
        if (nativeSawGait)
        {
            stateName = SawGaitStateName(edgeId);
        }

        int shortHash = Animator.StringToHash(stateName);
        int fullHash = Animator.StringToHash("Base Layer." + stateName);
        if (!anim.HasState(0, fullHash))
        {
            return false;
        }

        if (nativeSawGait && evaluationPace == 0)
        {
            nativeSawTurnUseVariantB = !nativeSawTurnUseVariantB;
        }

        activeNativeTurnEdge = edgeId;
        activeNativeTurnStateHash = shortHash;
        activeNativeTurnData = turnData;
        nativeTurnInPlaceMode = inPlaceMode;
        nativeTurnTargetDirection = normalizedDesired;
        nativeTurnAccumulatedAnimYaw = 0f;
        nativeTurnInPlaceMovedDistance = 0f;
        nativeTurnStartFrameCount = Time.frameCount;
        nativeGaitEdge = null;

        anim.CrossFadeInFixedTime(fullHash, NativeGaitBlendSeconds, 0);
        return true;
    }

    /// <summary>按敌人类型、当前步速、原地/移动模式及目标带符号夹角选择对应的转向片段编号。</summary>
    internal static string SelectNativeTurnEdgeId(
        bool sawGait,
        bool useVariantB,
        int currentPace,
        bool inPlaceMode,
        float signedAngleDegrees)
    {
        float absAngle = Mathf.Abs(signedAngleDegrees);
        if (!inPlaceMode && currentPace == 1)
        {
            if (absAngle >= NativeTurnMovingReverseAngle)
            {
                return "Ganado_3036";
            }

            return null;
        }

        if (!inPlaceMode && currentPace == 2)
        {
            if (absAngle >= NativeTurnMovingReverseAngle)
            {
                if (sawGait)
                {
                    return "Ganado_3046";
                }

                return "Ganado_3036";
            }

            return null;
        }

        if (absAngle < NativeTurnEnterAngle90)
        {
            return null;
        }

        if (absAngle < NativeTurnEnterAngle180)
        {
            if (signedAngleDegrees < 0f)
            {
                if (sawGait && useVariantB)
                {
                    return "Ganado_3062";
                }

                return "Ganado_3012";
            }

            if (sawGait && useVariantB)
            {
                return "Ganado_3063";
            }

            return "Ganado_3013";
        }

        if (sawGait)
        {
            if (signedAngleDegrees < 0f)
            {
                if (useVariantB)
                {
                    return "Ganado_3064";
                }

                return "Ganado_3014";
            }

            if (useVariantB)
            {
                return "Ganado_3065";
            }

            return "Ganado_3015";
        }

        // 赤拳与持斧村民缺失右转 180° 时跨侧复用原生左转 180° 片段，结合增量角修正精准对齐。
        return "Ganado_3014";
    }

    /// <summary>推进已激活的原生转向事务，并在转身完成或被打断时平滑回归步态循环。</summary>
    private void UpdateActiveNativeStandingTurn()
    {
        if (host.IsQTEControlled || host.IsDead || host.IsNativeTurnExempted
            || CurrentState == VillagerState.Staggered || CurrentState == VillagerState.Dead
            || CurrentState == VillagerState.Attack || CurrentState == VillagerState.CrawlAttack
            || CurrentState == VillagerState.Crawl)
        {
            ClearNativeTurnState(false);
            return;
        }

        if (nativeSawGait)
        {
            ChainsawManAnimationBridge bridge = host.ArchitectureReadChainsawBridge;
            if (bridge != null && bridge.InPlaceIntimidationMiddle)
            {
                ClearNativeTurnState(false);
                return;
            }
        }

        if (nativeTurnInPlaceMode)
        {
            if (CurrentMovementMode != EnemyMovementMode.FullyStopped && CurrentMovementMode != EnemyMovementMode.StandingPathRootMotion)
            {
                ClearNativeTurnState(false);
                return;
            }
        }
        else
        {
            if (CurrentMovementMode != EnemyMovementMode.StandingPathRootMotion && CurrentMovementMode != EnemyMovementMode.FullyStopped)
            {
                ClearNativeTurnState(false);
                return;
            }
        }

        if (!TryReadActiveNativeTurnFrame(out float currentFrame, out float normalizedTime, out bool inTransition))
        {
            if (Time.frameCount > nativeTurnStartFrameCount + 2)
            {
                ClearNativeTurnState(false);
            }
            return;
        }

        if (inTransition || Time.frameCount <= nativeTurnStartFrameCount + 1)
        {
            return;
        }

        float remaining = host.NativeGaitDistanceToStop;
        int requested = ResolveNativeGaitPace(remaining);

        // 原地大角度转向期间若立刻转为一致方向的追击移动，直接顺势升级为移动转向并接上步态循环。
        if (nativeTurnInPlaceMode && requested > 0 && remaining > 0.45f
            && lastStableStandingMoveDirection.sqrMagnitude > 0.01f
            && Vector3.Angle(nativeTurnTargetDirection, lastStableStandingMoveDirection) < 60f)
        {
            nativeTurnInPlaceMode = false;
            nativeTurnTargetDirection = lastStableStandingMoveDirection.normalized;
        }

        if (nativeTurnInPlaceMode)
        {
            if (currentFrame >= activeNativeTurnData.turnDoneFrame || normalizedTime >= 0.95f)
            {
                ClearNativeTurnState(true);
                ReturnToNativeCycle(0, 0);
            }
            return;
        }

        if (requested == 0 && currentFrame >= activeNativeTurnData.turnDoneFrame)
        {
            ClearNativeTurnState(true);
            ReturnToNativeCycle(0, 0);
            return;
        }

        if (currentFrame >= activeNativeTurnData.exitFrame || normalizedTime >= 0.95f)
        {
            int targetPace = activeNativeTurnData.toPace;
            int cycleFrame = activeNativeTurnData.cycleFrame;
            if (requested == 0)
            {
                targetPace = 0;
                cycleFrame = 0;
            }

            ClearNativeTurnState(true);
            ReturnToNativeCycle(targetPace, cycleFrame);
        }
    }

    /// <summary>结合动画 RootQ 增量与剩余目标角偏差，计算本帧应当提交的新朝向。</summary>
    internal Quaternion ResolveNativeTurnStepRotation(Quaternion currentRotation, Quaternion animatorDeltaRotation, float deltaTime)
    {
        if (activeNativeTurnEdge == null)
        {
            return currentRotation;
        }

        Vector3 deltaForward = animatorDeltaRotation * Vector3.forward;
        deltaForward.y = 0f;
        float animDeltaYaw = 0f;
        if (deltaForward.sqrMagnitude > 0.0001f)
        {
            animDeltaYaw = Vector3.SignedAngle(Vector3.forward, deltaForward.normalized, Vector3.up);
        }

        nativeTurnAccumulatedAnimYaw += animDeltaYaw;

        float currentFrame = 0f;
        if (TryReadActiveNativeTurnFrame(out float sampledFrame, out _, out _))
        {
            currentFrame = sampledFrame;
        }

        Vector3 currentForward = currentRotation * Vector3.forward;
        currentForward.y = 0f;
        float remainingTargetYaw = 0f;
        if (currentForward.sqrMagnitude > 0.0001f && nativeTurnTargetDirection.sqrMagnitude > 0.0001f)
        {
            remainingTargetYaw = Vector3.SignedAngle(currentForward.normalized, nativeTurnTargetDirection, Vector3.up);
        }

        float stepYaw = ComputeNativeTurnStepYaw(
            animDeltaYaw,
            nativeTurnAccumulatedAnimYaw,
            activeNativeTurnData.nominalYawDegrees,
            remainingTargetYaw,
            currentFrame,
            activeNativeTurnData.turnDoneFrame,
            deltaTime);

        return currentRotation * Quaternion.Euler(0f, stepYaw, 0f);
    }

    /// <summary>纯计算转向单帧水平偏航增量（RootQ 增量 + 旋转窗口内限速残余角修正）。</summary>
    internal static float ComputeNativeTurnStepYaw(
        float animDeltaYaw,
        float accumulatedAnimYaw,
        float nominalYawDegrees,
        float remainingTargetYaw,
        float currentFrame,
        int turnDoneFrame,
        float deltaTime)
    {
        if (deltaTime <= 0f)
        {
            return animDeltaYaw;
        }

        float correctionYaw = 0f;
        if (currentFrame <= turnDoneFrame + 12f)
        {
            // remainingTargetYaw 采样自叠加本帧 animDeltaYaw 之前的朝向，因此先扣除本帧 animDeltaYaw 以与 accumulatedAnimYaw 处于同一时间点。
            float remainingAfterAnim = Mathf.DeltaAngle(animDeltaYaw, remainingTargetYaw);
            float remainingAnimYaw = nominalYawDegrees - accumulatedAnimYaw;
            float neededCorrection = Mathf.DeltaAngle(remainingAnimYaw, remainingAfterAnim);
            float remainingWindowSeconds = Mathf.Max(deltaTime, (turnDoneFrame - currentFrame) / SourceGaitFrameRate);
            float desiredRate = Mathf.Clamp(neededCorrection / remainingWindowSeconds, -NativeTurnMaxCorrectionRate, NativeTurnMaxCorrectionRate);
            correctionYaw = desiredRate * deltaTime;
        }
        else
        {
            float maxTrackStep = NativeTurnPostWindowTrackRate * deltaTime;
            correctionYaw = Mathf.Clamp(remainingTargetYaw - animDeltaYaw, -maxTrackStep, maxTrackStep);
        }

        return animDeltaYaw + correctionYaw;
    }

    /// <summary>限制原地转向期间允许的水平重心微调位移上限，避免角色冲出站位或挤入目标。</summary>
    internal Vector3 ClampNativeTurnInPlaceDisplacement(Vector3 planarDelta)
    {
        planarDelta.y = 0f;
        float remainingBudget = Mathf.Max(0f, NativeTurnInPlaceMaxDisplacement - nativeTurnInPlaceMovedDistance);
        if (remainingBudget <= 0.0001f || planarDelta.sqrMagnitude <= 0.000001f)
        {
            return Vector3.zero;
        }

        Vector3 allowed = Vector3.ClampMagnitude(planarDelta, remainingBudget);
        nativeTurnInPlaceMovedDistance += allowed.magnitude;
        return allowed;
    }

    private bool TryReadActiveNativeTurnFrame(out float currentFrame, out float normalizedTime, out bool inTransition)
    {
        currentFrame = 0f;
        normalizedTime = 0f;
        inTransition = false;
        if (anim == null || activeNativeTurnEdge == null)
        {
            return false;
        }

        AnimatorStateInfo currentState = anim.GetCurrentAnimatorStateInfo(0);
        if (currentState.shortNameHash == activeNativeTurnStateHash)
        {
            normalizedTime = currentState.normalizedTime;
            currentFrame = normalizedTime * currentState.length * SourceGaitFrameRate;
            return true;
        }

        if (anim.IsInTransition(0))
        {
            AnimatorStateInfo nextState = anim.GetNextAnimatorStateInfo(0);
            if (nextState.shortNameHash == activeNativeTurnStateHash)
            {
                inTransition = true;
                normalizedTime = nextState.normalizedTime;
                currentFrame = normalizedTime * nextState.length * SourceGaitFrameRate;
                return true;
            }
        }

        if (Time.frameCount <= nativeTurnStartFrameCount + 1)
        {
            inTransition = true;
            return true;
        }

        return false;
    }

    private bool TryGetStandingTurnGait(string id, out ChapterOneRootActor.EnemyTurnGait edge)
    {
        if (nativeSawGait)
        {
            return ChapterOneRootActor.TryGetEnemyTurnGait(SawGaitStateName(id), out edge);
        }

        if (nativeArmedGait)
        {
            string suffix = id.Substring("Ganado".Length);
            return ChapterOneRootActor.TryGetEnemyTurnGait("GanadoArmed" + suffix, out edge);
        }

        return ChapterOneRootActor.TryGetEnemyTurnGait(id, out edge);
    }
}
