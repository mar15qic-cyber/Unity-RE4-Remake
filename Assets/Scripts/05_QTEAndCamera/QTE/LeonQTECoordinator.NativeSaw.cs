using System;
using RE4.ChapterOne;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Experimental.Animations;
using UnityEngine.Playables;

public partial class LeonQTECoordinator
{
    private const int SawInputFrame = 24;
    private const int SawGameOverFrame = 520;
    // 0030 的前段仍在抵挡，刀链在源第 374 帧首次压到头部。
    private const int SawDamageContactFrame = 374;
    private const float SawPairBlend = 0.16f;
    private NativePairPlayback nativePair;
    private NativePairPlayback fadingNativePair;
    private NativePairPlayback terminalNativePair;
    private bool survivorRecoilAnimatorStarted;
    [Tooltip("启用已在本场景验证的原版村民配对。")]
    [SerializeField] private bool useNativeVillagerPairs;

    internal bool HoldsNativeDeathPose => terminalNativePair != null;

    internal bool OwnsNativeFailureDeath(int session)
    {
        return session != 0 && session == activeSessionId && nativePair != null
            && !nativePair.UseOrdinaryDeath && phase == QTEPhase.FailureResult;
    }

    internal bool IsNativePairPlayerRecovering => nativePair != null && nativePair.IsPlayerRecovering;

    internal bool HasNativePairCameraClock(int sessionId)
    {
        return sessionId != 0 && sessionId == activeSessionId && nativePair != null;
    }

    internal bool TryGetNativePairCameraFrame(int sessionId, out string clipName, out float frame,
        out int frameRate, out Pose stage)
    {
        clipName = null;
        frame = 0f;
        frameRate = 0;
        stage = default;
        if (!HasNativePairCameraClock(sessionId) || phase is not (QTEPhase.Entering or QTEPhase.WaitingForInput
            or QTEPhase.SuccessResult or QTEPhase.FailureResult))
        {
            return false;
        }

        clipName = nativePair.PlayerClipName;
        frame = nativePair.SourceFrame;
        frameRate = Mathf.RoundToInt(nativePair.FrameRate);
        stage = nativePair.CameraStage;
        if (nativePair.IsPlayerRecovering)
        {
            clipName = nativePair.Failure.player.clip.name;
            frame = nativePair.Failure.finalFrame;
        }
        return true;
    }

    private bool UsesNativeSawPair(QTEKind kind, IEnemyQTEParticipant target)
    {
        return kind == QTEKind.ChainsawExecution && playerAnimator != null && !playerAnimator.isHuman
            && target is VillagerQTEParticipant saw && saw.controller != null
            && saw.controller.missionEnemyType == MissionEnemyType.Sawman && saw.Animator != null && !saw.Animator.isHuman;
    }

    private static bool TryLoadNativeSawPair(out NativePairPlayback playback)
    {
        playback = null;
        var bank = Resources.Load<ChapterOnePairMotion>(ChapterOnePairMotion.ResourceName);
        if (bank == null
            || !bank.TryGetNamedTrack("LeonPair_1200", out var guardPlayer)
            || !bank.TryGetNamedTrack("SalvadorPair_1200", out var guardEnemy)
            || !bank.TryGetNamedTrack("LeonPair_1202", out var escapePlayer)
            || !bank.TryGetNamedTrack("SalvadorPair_1202", out var escapeEnemy)
            || !bank.TryGetNamedTrack("LeonPair_0030_jack_pl_2nd_wp5300", out var failurePlayer)
            || !bank.TryGetNamedTrack("SalvadorPair_0030", out var failureEnemy))
        {
            return false;
        }

        var candidate = new NativePairPlayback(
            new NativePairPlayback.Stage(guardPlayer, guardEnemy, ChapterOneLoop.SawTimeoutFrame),
            new NativePairPlayback.Stage(escapePlayer, escapeEnemy, 160),
            new NativePairPlayback.Stage(failurePlayer, failureEnemy, SawGameOverFrame),
            SawInputFrame, SawDamageContactFrame, ChapterOneLoop.SawEscapeFrames);
        if (!candidate.HasValidStages)
        {
            return false;
        }
        playback = candidate;
        return true;
    }

    internal bool IsJawCapture => IsActive && activeKind == QTEKind.PlagaSwallow;

    internal NativeQTECameraTracks JawCameraTracks
    {
        get
        {
            if (participant is VillagerQTEParticipant victim)
            {
                return victim.jawCameras;
            }
            return null;
        }
    }

    private GridItem ReadJawKnife()
    {
        if (combat == null || combat.knifeModule == null || inputBridge == null || !inputBridge.HasKnifeEscapeBinding)
        {
            return null;
        }
        var knife = combat.knifeModule.SelectFrontGrabEscapeKnife();
        if (knife == null || !combat.knifeModule.TryReadFrontGrabKnifeDamage(knife, out _))
        {
            return null;
        }
        return knife;
    }

    private bool TryPrepareJawStage(VillagerQTEParticipant target, bool counter, out NativePairPlayback playback)
    {
        playback = null;
        string id = "6510";
        // 6510 在第 260 帧交给死亡流程，原片保留到 370 帧。
        int lastFrame = 260;
        int contactFrame = 114;
        var slave = target.jawFatalClip;
        if (counter)
        {
            id = "6500";
            // 6500 在第 209 帧释放玩家，提前释放目标的第 101 帧不结束反制。
            lastFrame = 209;
            contactFrame = 122;
            slave = target.jawCounterClip;
        }
        var motion = target.jawMotion;
        if (motion == null || target.jawCameras == null || slave == null || slave.frameRate != 60f
            || slave.name != "Che3Aligned_" + id || slave.length * 60f < lastFrame - 0.01f
            || !motion.TryGetNamedTrack("LeonPair_Plaga" + id, out var playerTrack)
            || !motion.TryGetNamedTrack("GanadoPair_Plaga" + id, out var enemyTrack)
            || playerTrack.clip.frameRate != 60f || target.jawCameras.Find(playerTrack.clip.name, 60) == null)
        {
            return false;
        }
        var stage = new NativePairPlayback.Stage(playerTrack, enemyTrack, lastFrame);
        if (!stage.IsValid)
        {
            return false;
        }
        var pair = new NativePairPlayback(stage, default, default, 0, contactFrame, System.Array.Empty<int>(), true);
        pair.PreserveFatalPose = !counter;
        pair.SetStage(stage, transform, target.Root, SawPairBlend);
        if (!NativePairStageHasClearance(pair, target, false, true))
        {
            return false;
        }
        playback = pair;
        return true;
    }

    private void UpdateJawChoice()
    {
        if (Time.deltaTime <= 0f)
        {
            return;
        }
        int session = activeSessionId;
        inputBridge.ObserveKnifeEscapeRelease();
        remainingTime = Mathf.Max(0f, remainingTime - Time.deltaTime);
        bool counter = pairedKnife != null && combat != null && combat.knifeModule != null
            && combat.knifeModule.TryReadFrontGrabKnifeDamage(pairedKnife, out _);
        if (!counter && remainingTime > 0f && ReadJawKnife() != null)
        {
            PublishProgress();
            return;
        }
        if (participant is not VillagerQTEParticipant target || !TryPrepareJawStage(target, counter, out var pair))
        {
            Cancel(session, QTECancelReason.SpaceBlocked);
            return;
        }
        nativePair = pair;
        pair.BeginGraph(playerAnimator, participant.Animator);
        if (!target.SampleJawPair(session, counter, 0f))
        {
            Cancel(session, QTECancelReason.AnimationInterrupted);
            return;
        }
        if (counter)
        {
            SetAssassinationKnifeVisualIfNeeded(QTEKind.PlagaSwallow);
            pendingResult = QTEResult.Success;
            ChangePhase(QTEPhase.SuccessResult);
        }
        else
        {
            pendingResult = QTEResult.Failure;
            ChangePhase(QTEPhase.FailureResult);
        }
    }

    private void CommitJawContact(NativePairPlayback pair)
    {
        int session = activeSessionId;
        if (pair.ContactSent || pair.SourceFrame < pair.ContactFrame - 0.001f
            || participant is not VillagerQTEParticipant victim || victim.ActiveSessionId != session)
        {
            return;
        }
        pair.ContactSent = true;
        if (phase == QTEPhase.FailureResult)
        {
            CommitBiteDamage(session);
            return;
        }
        if (phase != QTEPhase.SuccessResult || !victim.IsAlive || combat == null || combat.knifeModule == null
            || !combat.knifeModule.TryReadFrontGrabKnifeDamage(pairedKnife, out float damage)
            || !combat.knifeModule.TryCommitFinisherCost(pairedKnife))
        {
            Cancel(session, QTECancelReason.PlayerUnavailable);
            return;
        }
        if (activeSessionId == session && victim.IsAlive)
        {
            // 原生直接伤害指向宿主，是否致死由敌人生命模块决定。
            victim.CommitPairedKnifeDamage(damage, victim.Root.position + Vector3.up * 1.4f);
        }
    }

    private bool BeginNativePair(int session)
    {
        var pair = nativePair;
        if (session != activeSessionId || pair == null || participant == null)
        {
            return false;
        }
        survivorRecoilAnimatorStarted = false;

        ChangePhase(QTEPhase.Aligning);
        if (session != activeSessionId)
        {
            return false;
        }

        bool preparedFinisher = activeKind == QTEKind.GroundFinisher
            && participant is VillagerQTEParticipant finisherTarget
            && TryReadGroundFinisherPlan(finisherTarget, out var preparedPlan, false)
            && ReferenceEquals(pair, preparedPlan.pair);
        bool startFailureBranch = false;
        if (!preparedFinisher)
        {
            pair.SetStage(pair.Guard, transform, participant.Root, SawPairBlend);
        }
        if (activeKind == QTEKind.ChainsawExecution)
        {
            ChainsawContactSessionModule.BeginNativeChainsawStage(
                out startFailureBranch,
                out bool _);
            if (startFailureBranch)
            {
                pair.SetStage(pair.Failure, transform, participant.Root, SawPairBlend);
            }
        }
        bool groundFinisher = activeKind == QTEKind.GroundFinisher;
        bool fitsStage;
        if (groundFinisher)
        {
            if (preparedFinisher)
            {
                fitsStage = NativePairStageHasClearance(pair, participant, true);
            }
            else
            {
                fitsStage = TryFitGroundFinisherStage(pair, participant);
            }
        }
        else if (activeKind == QTEKind.ChainsawExecution)
        {
            var stage = pair.Guard;
            if (startFailureBranch)
            {
                stage = pair.Failure;
            }
            fitsStage = TryFitStandingPairStage(pair, participant, stage, SawPairBlend);
        }
        else
        {
            fitsStage = NativePairStageHasClearance(pair, participant);
        }
        if (!fitsStage)
        {
            Cancel(session, QTECancelReason.SpaceBlocked);
            return Reject(QTECancelReason.SpaceBlocked);
        }

        if (!animationCoordinator.RequestQTE(session, false))
        {
            Cancel(session, QTECancelReason.AnimationInterrupted);
            return Reject(QTECancelReason.AnimationInterrupted);
        }

        pair.BeginGraph(playerAnimator, participant.Animator);
        if (activeKind == QTEKind.ChainsawExecution && startFailureBranch)
        {
            pendingResult = QTEResult.Failure;
            ChangePhase(QTEPhase.FailureResult);
        }
        else if (pair.SingleShot)
        {
            pendingResult = QTEResult.Success;
            ChangePhase(QTEPhase.SuccessResult);
        }
        else
        {
            ChangePhase(QTEPhase.Entering);
        }
        return session == activeSessionId;
    }

    private void AdvanceRearHold(NativePairPlayback pair)
    {
        // 只允许会话开始时锁定的同伴参与，中途失效不替补。
        if (!IsRearHelper(rearHelper))
        {
            rearHelper = null;
        }
        if (!pair.EscapeQueued && remainingTime > 0f && config.rearDrainPerSecond > 0f)
        {
            int currentSession = activeSessionId;
            float drainDelta = Mathf.Min(Time.deltaTime, remainingTime);
            if (drainDelta > 0f)
            {
                float drainDamage = controller.maxHealth * config.rearDrainPerSecond * drainDelta;
                bool lethalDrain = controller != null && controller.Health != null
                    && !controller.Health.IsDead && controller.Health.CurrentHealth <= drainDamage;
                if (lethalDrain && pair.Fatal.IsValid)
                {
                    if (!TryPlaceFatalStage(pair, pair.Fatal, SawPairBlend))
                    {
                        pair.UseOrdinaryDeath = true;
                        controller.ApplyRearHoldDamage(drainDamage);
                        return;
                    }
                    pendingResult = QTEResult.Failure;
                    pair.HoldEnemyResultPose = true;
                    pair.BeginResult();
                    StopQTEStruggleLoop();
                    ChangePhase(QTEPhase.FailureResult);
                    damageCommitted = true;
                    controller.ApplyRearHoldDamage(drainDamage);
                    return;
                }
                controller.ApplyRearHoldDamage(drainDamage);
                if (activeSessionId != currentSession || !IsActive)
                {
                    return;
                }
            }
        }
    }

    private Vector3 escapeTravelAxis;

    private void TrackEscapeImpact(Pose thrown)
    {
        if (!trackingThrow || !EnemyAIManager.HasInstance)
        {
            return;
        }
        Vector3 start = lastThrownPosition;
        lastThrownPosition = thrown.position;
        Vector3 step = Vector3.ProjectOnPlane(thrown.position - start, Vector3.up);
        if (step.sqrMagnitude < .000001f || Vector3.Dot(step.normalized, escapeTravelAxis) < .12f ||
            Vector3.Dot(thrown.position - transform.position, escapeTravelAxis) < .18f)
        {
            return;
        }
        foreach (var actor in EnemyAIManager.Instance.StandingContactEnemies)
        {
            if (actor == null || actor.transform == participant.Root || actor.IsDead || actor.IsQTEControlled ||
                actor.IsNavigationTraversalProtected || actor.missionEnemyType != MissionEnemyType.Ganado ||
                actor.combatModule == null || rearImpacts.Contains(actor))
            {
                continue;
            }
            Vector3 offset = actor.transform.position - start;
            float travel = Mathf.Clamp01(Vector3.Dot(offset, step) / step.sqrMagnitude);
            Vector3 separation = Vector3.ProjectOnPlane(offset - travel * step, Vector3.up);
            if (Mathf.Abs(offset.y) > .85f || separation.sqrMagnitude > .82f * .82f ||
                Vector3.Dot(offset, escapeTravelAxis) < -.15f || IsThrowBlocked(start, offset))
            {
                continue;
            }
            rearImpacts.Add(actor);
            float lateral = Mathf.Abs(Vector3.Dot(Vector3.Cross(Vector3.up, escapeTravelAxis), offset));
            VillagerQTEParticipant.ReceiveThrowImpact(actor, escapeTravelAxis, lateral < .53f, config.rearImpactDamage);
        }
    }

    private bool IsThrowBlocked(Vector3 origin, Vector3 offset)
    {
        if (offset.sqrMagnitude < .000001f)
        {
            return false;
        }
        foreach (var hit in Physics.RaycastAll(origin + Vector3.up, offset.normalized, offset.magnitude,
            config.clearanceMask, QueryTriggerInteraction.Ignore))
        {
            if (ContainsCollider(playerColliders, hit.collider) || ContainsCollider(participant.Colliders, hit.collider) ||
                NavigationCollisionCache.Enemy(hit.collider) != null)
            {
                continue;
            }
            return true;
        }
        return false;
    }

    public bool CommitRearHelperHit(VillagerController enemy, int session, float damage, Vector3 point, Vector3 normal)
    {
        if (session != activeSessionId || phase != QTEPhase.WaitingForInput || !IsRearHelper(enemy) ||
            nativePair == null || nativePair.EscapeQueued)
        {
            return false;
        }
        if (remainingTime > 0f || enemy.HasPendingHit || enemy.IsNavigationTraversalProtected)
        {
            return false;
        }
        if (enemy.missionEnemyType == MissionEnemyType.Sawman)
        {
            sawAssistFatal = true;
            damage = controller.Health.CurrentHealth;
        }
        pendingResult = QTEResult.Failure;
        rearHelperHit = true;
        damageCommitted = true;
        bool lethalHelper = controller != null && controller.Health != null
            && !controller.Health.IsDead && damage > 0f && controller.Health.CurrentHealth <= damage;
        if (lethalHelper && nativePair.Fatal.IsValid && TryPlaceFatalStage(nativePair, nativePair.Fatal, SawPairBlend))
        {
            nativePair.HoldEnemyResultPose = true;
            nativePair.BeginResult();
            StopQTEStruggleLoop();
            ChangePhase(QTEPhase.FailureResult);
        }
        controller.ApplyRearHoldDamage(damage);
        if (enemy.TryGetComponent<EnemyHeldWeapon>(out var weapon) && weapon.IsHeld)
        {
            ChapterOneEffects.TryPlay(ChapterOneEffect.PlayerHitBlood, point, normal);
            weapon.PlayHitAudio(point);
        }
        else
        {
            ChapterOneEffects.TryPlay(ChapterOneEffect.KickImpact, point, normal);
        }
        if (session == activeSessionId && phase != QTEPhase.FailureResult)
        {
            BeginNativePairResult(nativePair, false);
        }
        return true;
    }

    private void UpdateNativePair()
    {
        var pair = nativePair;
        int session = activeSessionId;
        if (activeKind == QTEKind.RearGrab && phase == QTEPhase.WaitingForInput)
        {
            AdvanceRearHold(pair);
            if (session != activeSessionId)
            {
                return;
            }
        }
        pair.Step(Time.deltaTime);
        pair.ReadPoses(out var playerPose, out var enemyPose);
        if (activeKind == QTEKind.GroundFinisher)
        {
            bool playerBlocked = IsPairingSpaceBlocked(playerPose.position, participant)
                || !IsGroundFinisherMotionClear(transform.position, playerPose.position, participant);
            bool enemyBlocked = IsPairingSpaceBlocked(enemyPose.position, participant)
                || !IsGroundFinisherMotionClear(participant.Root.position, enemyPose.position, participant);
            if ((playerBlocked || enemyBlocked) && !assassinationCommitted)
            {
                Cancel(session, QTECancelReason.SpaceBlocked);
                return;
            }

            // 命中后的收步可以停在障碍前，保持已提交的补刀和收刀动画。
            if (playerBlocked)
            {
                playerPose.position = transform.position;
            }
            if (enemyBlocked)
            {
                enemyPose.position = participant.Root.position;
            }
        }
        else if (activeKind == QTEKind.FrontGrab || activeKind == QTEKind.RearGrab)
        {
            if (activeKind == QTEKind.RearGrab && phase == QTEPhase.WaitingForInput &&
                rearHelper != null && remainingTime > 0f && !pair.EscapeQueued)
            {
                Vector3 toward = Vector3.ProjectOnPlane(rearHelper.transform.position - playerPose.position, Vector3.up);
                float turn = Mathf.Clamp(Vector3.SignedAngle(playerPose.rotation * Vector3.forward, toward, Vector3.up),
                    -38f * Time.deltaTime, 38f * Time.deltaTime);
                Quaternion delta = Quaternion.AngleAxis(turn, Vector3.up);
                Vector3 rotated = playerPose.position + delta * (enemyPose.position - playerPose.position);
                if ((ResolveRearEscapeStep(participant.Root.position, rotated) - rotated).sqrMagnitude < .0001f)
                {
                    pair.TurnHold(playerPose.position, delta);
                    playerPose.rotation = delta * playerPose.rotation;
                    enemyPose.rotation = delta * enemyPose.rotation;
                    enemyPose.position = rotated;
                }
            }
            playerPose.position = ResolveRearEscapeStep(transform.position, playerPose.position);
            enemyPose.position = ResolveRearEscapeStep(participant.Root.position, enemyPose.position);
        }
        else if (!NativePairHasClearance(playerPose, enemyPose, participant))
        {
            Cancel(session, QTECancelReason.SpaceBlocked);
            return;
        }
        bool supportsSurvivorRelease = activeKind == QTEKind.GroundFinisher || activeKind == QTEKind.KnifeAssassination;
        if (supportsSurvivorRelease && pair.SurvivorReleaseFrame > 0
            && !pair.SurvivorRecoilTriggered && pair.SourceFrame >= pair.SurvivorReleaseFrame)
        {
            pair.BeginSurvivorEnemyRelease(enemyPose);
        }
        if (!playerMotion.CommitPairedActionPose(session, playerPose.position, playerPose.rotation, true)
            || !participant.CommitPairedActionPose(session, enemyPose.position, enemyPose.rotation))
        {
            Cancel(session, QTECancelReason.AnimationInterrupted);
            return;
        }
        if (trackingThrow && phase == QTEPhase.SuccessResult)
        {
            PresentRearRelease(pair);
            TrackEscapeImpact(enemyPose);
        }
        if (supportsSurvivorRelease && pair.SurvivorRecoilTriggered && !survivorRecoilAnimatorStarted)
        {
            survivorRecoilAnimatorStarted = true;
            if (participant != null && participant.IsAlive)
            {
                float staggerFadeSeconds = 0.14f;
                if (activeKind == QTEKind.GroundFinisher)
                {
                    staggerFadeSeconds = 0.28f;
                }
                participant.BeginPairedSurvivorStagger(staggerFadeSeconds);
            }
        }
        pair.Present();
        if (activeKind == QTEKind.PlagaSwallow)
        {
            bool counter = phase == QTEPhase.SuccessResult;
            if (participant is not VillagerQTEParticipant target
                || !target.SampleJawPair(session, counter, pair.SourceFrame / pair.FrameRate))
            {
                Cancel(session, QTECancelReason.AnimationInterrupted);
                return;
            }
            if (pair.Finished && pair.ContactSent)
            {
                CompleteNativePair(counter);
            }
            return;
        }
        if (activeKind == QTEKind.FrontGrab && phase == QTEPhase.FailureResult &&
            participant.Root.TryGetComponent<NativeActionAudio>(out var villagerAudio))
        {
            // 失败结果可能继续以同一段动画求值，当前事务内的发声标记只跨过一次。
            villagerAudio.SamplePair(pair.EnemyClipName, session, pair.EnemyAudioTime, null, allowRewind: false);
        }
        if (TryGetComponent<NativeActionAudio>(out var audio))
        {
            var source = participant.Root;
            var saw = source.GetComponentInChildren<ChainsawManAnimationBridge>();
            if (saw != null && saw.chainsawDamageOrigin != null)
            {
                source = saw.chainsawDamageOrigin;
                audio.SamplePairedWeapon(pair.EnemyClipName, session, pair.EnemyAudioTime, source);
            }
            audio.SamplePair(pair.EnemyClipName, session, pair.EnemyAudioTime, source);
            audio.SamplePlayerPair(pair.PlayerClipName, session, pair.PlayerAudioTime);
        }

        if (activeKind == QTEKind.ChainsawExecution)
        {
            QTEPhase phaseBeforeStep = phase;
            ChainsawContactSessionModule.AdvancePlaybackProgress(
                session,
                phase,
                pair.SourceFrame,
                pair.InputFrame,
                pair.Guard.finalFrame,
                pair.FrameRate,
                pair.EscapeQueued,
                pair.Finished,
                out float sawRemaining);
            if (session != activeSessionId)
            {
                return;
            }

            if (phaseBeforeStep == QTEPhase.WaitingForInput && phase == QTEPhase.WaitingForInput)
            {
                remainingTime = sawRemaining;
                PublishProgress();
            }
            if (session != activeSessionId)
            {
                return;
            }

            if (phaseBeforeStep != QTEPhase.WaitingForInput && phase == QTEPhase.SuccessResult && pair.Finished)
            {
                CompleteNativePair(true);
            }
            else if (phaseBeforeStep != QTEPhase.WaitingForInput && phase == QTEPhase.FailureResult && pair.Finished)
            {
                CompleteNativePair(false);
            }
            return;
        }

        if (phase == QTEPhase.Entering && pair.SourceFrame >= pair.InputFrame)
        {
            ChangePhase(QTEPhase.WaitingForInput);
        }
        if (session != activeSessionId)
        {
            return;
        }
        if (phase == QTEPhase.WaitingForInput)
        {
            bool grab = activeKind == QTEKind.FrontGrab || activeKind == QTEKind.RearGrab;
            bool resultReady = pair.Finished;
            if (grab)
            {
                remainingTime = Mathf.Max(0f, (pair.Guard.finalFrame - pair.SourceFrame) / pair.FrameRate);
                resultReady = remainingTime <= 0f || pair.EscapeQueued && pair.Finished;
                if (activeKind == QTEKind.RearGrab)
                {
                    if (pair.EscapeQueued)
                    {
                        resultReady = pair.Finished;
                    }
                    else if (remainingTime <= 0f && IsRearHelper(rearHelper))
                    {
                        // 截止后仅等待真实接触，不再接收输入，也不补算协攻。
                        if (rearContactDeadline <= 0f)
                        {
                            rearContactDeadline = Time.time + .45f;
                        }
                        resultReady = Time.time >= rearContactDeadline;
                    }
                }
                if (activeKind == QTEKind.FrontGrab && frontGrabChoice == FrontGrabChoice.Manual)
                {
                    // 已达标的手动挣脱等待下一个动作衔接点，计时到零也不改判。
                    resultReady = pair.EscapeQueued && pair.Finished;
                }
            }
            else
            {
                remainingTime = Mathf.Max(0f, (pair.Guard.finalFrame - pair.SourceFrame) / pair.FrameRate);
            }
            PublishProgress();
            if (resultReady)
            {
                BeginNativePairResult(pair, pair.EscapeQueued);
            }
        }
        else if (phase == QTEPhase.SuccessResult && pair.Finished)
        {
            if (activeKind == QTEKind.GroundFinisher && !pair.ContactSent)
            {
                Cancel(session, QTECancelReason.SpaceBlocked);
                return;
            }
            CompleteNativePair(true);
        }
        else if (phase == QTEPhase.FailureResult && pair.Finished)
        {
            // 0010 已包含倒地、推开和起身，结束时直接释放，避免再次追加 0403。
            // 处决接触帧已结算伤害。结尾只完成配对，并保留受害者最后的姿势。
            CompleteNativePair(false);
        }
    }

    private void DispatchNativePairContact()
    {
        var pair = nativePair;
        if (pair == null || frontGrabChoice == FrontGrabChoice.Knife)
        {
            return;
        }
        if (activeKind == QTEKind.PlagaSwallow)
        {
            CommitJawContact(pair);
            return;
        }
        UpdateSawAppearance(pair);
        PresentNativeFrontGrabLanding(pair);
        if (pair.ContactSent || pair.SourceFrame < pair.ContactFrame - 0.001f)
        {
            return;
        }

        int session = activeSessionId;
        if (pair.SingleShot && phase == QTEPhase.SuccessResult)
        {
            if (activeKind == QTEKind.GroundFinisher)
            {
                if (!TryCommitGroundFinisher(session))
                {
                    // 接触标记之后给刀刃短暂的实际接触窗口。耗损及伤害只在有效接触时提交。
                    if (session == activeSessionId && pair.SourceFrame >= pair.ContactFrame + 6f)
                    {
                        Cancel(session, QTECancelReason.SpaceBlocked);
                    }
                    return;
                }
            }
            else
            {
                CommitAssassination(session);
            }
            pair.ContactSent = true;
            if (session == activeSessionId && OnQTEAssassinationContact != null)
            {
                OnQTEAssassinationContact.Invoke(session);
            }
        }
        else if (phase == QTEPhase.FailureResult)
        {
            pair.ContactSent = true;
            if (activeKind == QTEKind.ChainsawExecution)
            {
                ReportChainsawDiscreteContact(session, 0);
                return;
            }

            if (activeKind != QTEKind.RearGrab && OnQTEBiteContact != null)
            {
                OnQTEBiteContact.Invoke(session);
            }
            if (session == activeSessionId && activeKind == QTEKind.FrontGrab)
            {
                CommitBiteDamage(session);
                if (session == activeSessionId && controller.Health.IsDead && !pair.IsPlayingFatalFailure)
                {
                    pair.HoldDownedPlayerAtFrame(FrontGrabDownedFrame);
                }
            }
        }
    }

    private void PresentRearRelease(NativePairPlayback pair)
    {
        if (activeKind != QTEKind.RearGrab || pair.ContactVfxPlayed)
        {
            return;
        }
        // 背抱挣脱时左手先回摆，随后才是抱摔。只消费本会话的姿态，不改变接触判定。
        Transform hand = GetPlayerBone(HumanBodyBones.LeftHand);
        Transform head = AnimatorBoneBindings.Resolve(participant.Animator, HumanBodyBones.Head);
        if (hand == null || head == null || (hand.position - head.position).sqrMagnitude > .37f * .37f)
        {
            return;
        }
        Vector3 outward = Vector3.Cross(escapeTravelAxis, Vector3.up) + .68f * Vector3.up;
        Vector3 contact = Vector3.Lerp(head.position, hand.position, .2f);
        pair.ContactVfxPlayed = ChapterOneEffects.TryPlay(ChapterOneEffect.GrabReleaseBlood, contact, outward);
    }

    private void PresentNativeFrontGrabLanding(NativePairPlayback pair)
    {
        if (activeKind != QTEKind.FrontGrab || pair.GroundVfxPlayed)
        {
            return;
        }
        Transform actor;
        if (phase == QTEPhase.SuccessResult && pair.SourceFrame >= 64f && pair.SourceFrame <= 79f)
        {
            actor = participant.Root;
        }
        else if (phase == QTEPhase.FailureResult && pair.SourceFrame >= 72f && pair.SourceFrame <= 81f)
        {
            actor = transform;
        }
        else
        {
            return;
        }

        if (FootstepSurface.TryFindGround(actor, 0.48f, Physics.DefaultRaycastLayers, out var ground))
        {
            pair.GroundVfxPlayed = ChapterOneEffects.TryPlay(ChapterOneEffect.PairLandingDust, ground.point, ground.normal);
        }
    }

    private void BeginNativePairResult(NativePairPlayback pair, bool escaped)
    {
        var stage = pair.Failure;
        float blend = 0.24f;
        pendingResult = QTEResult.Failure;
        var resultPhase = QTEPhase.FailureResult;
        if (escaped)
        {
            if (activeKind == QTEKind.RearGrab || (activeKind == QTEKind.FrontGrab && frontGrabChoice == FrontGrabChoice.Manual))
            {
                escapeTravelAxis = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
                if (activeKind == QTEKind.FrontGrab)
                {
                    // 正面挣脱过渡时角色根朝向可能反转，以双方站位确定踢出方向。
                    Vector3 outward = Vector3.ProjectOnPlane(participant.Root.position - transform.position, Vector3.up);
                    if (outward.sqrMagnitude > .0001f)
                    {
                        escapeTravelAxis = outward.normalized;
                    }
                }
                trackingThrow = true;
                lastThrownPosition = participant.Root.position;
            }
            stage = pair.Escape;
            blend = SawPairBlend;
            pendingResult = QTEResult.Success;
            resultPhase = QTEPhase.SuccessResult;
        }

        if (!escaped && activeKind == QTEKind.RearBiteNeck)
        {
            // 协攻缺席或落空时只保留角力消耗，不追加虚构的接触。
            bool hasNativeFailure = rearHelperHit && pair.Failure.IsValid && pair.Failure.player != pair.Guard.player;
            if (hasNativeFailure)
            {
                if (!TryFitStandingPairStage(pair, participant, pair.Failure, SawPairBlend))
                {
                    pair.SetStage(pair.Failure, transform, participant.Root, SawPairBlend);
                }
                pair.HoldEnemyResultPose = false;
                pair.SmoothFailureExit = true;
                pair.BeginResult();
                StopQTEStruggleLoop();
                if (phase != resultPhase)
                {
                    ChangePhase(resultPhase);
                }
                return;
            }

            pair.BeginRearPush(config.rearPushStagger, transform, participant.Root);
            if (TryGetComponent<NativeActionAudio>(out var audio))
            {
                audio.SeekPair(pair.EnemyClipName, activeSessionId, pair.EnemyAudioTime);
            }
            StopQTEStruggleLoop();
            ChangePhase(resultPhase);
            return;
        }

        bool stageClear;
        bool lethalFailure = !escaped && controller != null && controller.Health != null
            && (activeKind == QTEKind.ChainsawExecution || activeKind == QTEKind.FrontGrab)
            && controller.Health.CurrentHealth <= ResolveFailureDamage();
        if (lethalFailure)
        {
            if (activeKind == QTEKind.FrontGrab && pair.Fatal.IsValid)
            {
                stage = pair.Fatal;
            }
            stageClear = TryPlaceFatalStage(pair, stage, blend);
            if (!stageClear)
            {
                // 不平移角色寻找演出空间，仍经过失败会话的一次性伤害许可。
                int session = activeSessionId;
                pair.UseOrdinaryDeath = true;
                StopQTEStruggleLoop();
                ChangePhase(QTEPhase.FailureResult);
                if (session == activeSessionId && nativePair == pair)
                {
                    CommitBiteDamage(session);
                }
                if (session == activeSessionId && nativePair == pair)
                {
                    Cancel(session, QTECancelReason.SpaceBlocked);
                }
                return;
            }
        }
        else if (activeKind == QTEKind.ChainsawExecution)
        {
            stageClear = TryFitStandingPairStage(pair, participant, stage, blend);
        }
        else if (activeKind == QTEKind.FrontGrab || activeKind == QTEKind.RearGrab)
        {
            if (!TryFitStandingPairStage(pair, participant, stage, blend))
            {
                // 挣脱输入已经生效。狭窄处限制双方的落步，继续播放脱手与退让。
                pair.SetStage(stage, transform, participant.Root, blend);
            }
            stageClear = true;
        }
        else
        {
            pair.SetStage(stage, transform, participant.Root, blend);
            stageClear = NativePairStageHasClearance(pair, participant);
        }
        if (!stageClear)
        {
            Cancel(activeSessionId, QTECancelReason.SpaceBlocked);
            return;
        }
        if (lethalFailure && activeKind == QTEKind.FrontGrab && pair.IsPlayingFatalFailure)
        {
            pair.HoldEnemyResultPose = true;
        }
        if (escaped && activeKind == QTEKind.FrontGrab && frontGrabChoice == FrontGrabChoice.Manual)
        {
            pair.SuccessContactFrame = FrontGrabManualContactFrame;
        }
        if (escaped && activeKind == QTEKind.RearGrab)
        {
            // 摔落后直接交给地面起身轨道，玩家淡出时不能露出敌人的站立底层。
            pair.HoldEnemyResultPose = true;
        }
        pair.BeginResult();
        if (activeKind == QTEKind.ChainsawExecution)
        {
            ChainsawContactSessionModule.OnResultBranchSelected(escaped);
        }
        else if (!escaped)
        {
            HideNativeSawKnife();
        }
        StopQTEStruggleLoop();
        if (phase != resultPhase)
        {
            ChangePhase(resultPhase);
        }
    }

    private Vector3 ResolveRearEscapeStep(Vector3 from, Vector3 to)
    {
        if (RearEscapeStepIsClear(to))
        {
            return to;
        }

        float low = 0f;
        float high = 1f;
        for (int check = 0; check < 4; check++)
        {
            float weight = (low + high) * .5f;
            if (RearEscapeStepIsClear(Vector3.Lerp(from, to, weight)))
            {
                low = weight;
            }
            else
            {
                high = weight;
            }
        }
        return Vector3.Lerp(from, to, low);

        bool RearEscapeStepIsClear(Vector3 destination)
        {
            // 踢飞和抱摔沿动作轨迹扫掠人群，静态墙体仍由胶囊检测阻挡。
            return !IsPairingSpaceBlocked(destination, participant, trackingThrow)
                && IsGroundFinisherMotionClear(from, destination, participant);
        }
    }

    private bool TryFitStandingPairStage(NativePairPlayback pair, IEnemyQTEParticipant target,
        NativePairPlayback.Stage stage, float blend)
    {
        pair.SetStage(stage, transform, target.Root, blend);
        if (IsStandingPairStageClear(pair, target))
        {
            return true;
        }

        // 整体移到附近的净空位置，保持双方接触姿态及两条根轨的相对位置。
        Vector3 forward = Vector3.ProjectOnPlane(target.Root.position - transform.position, Vector3.up).normalized;
        if (forward.sqrMagnitude < .01f)
        {
            forward = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
        }
        Vector3 side = Vector3.Cross(Vector3.up, forward);
        for (int ring = 1; ring <= 2; ring++)
        {
            for (int direction = 0; direction < 8; direction++)
            {
                Vector3 offset = Quaternion.AngleAxis(direction * 45f, Vector3.up) * side * (ring * .27f);
                pair.SetStage(stage, transform, target.Root, blend);
                pair.TranslateStage(offset);
                if (IsStandingPairStageClear(pair, target))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private bool TryPlaceFatalStage(NativePairPlayback pair, NativePairPlayback.Stage stage, float blend)
    {
        pair.SetStage(stage, transform, participant.Root, blend);
        Vector3 playerFoot = pair.PlayerStart.position;
        Vector3 enemyFoot = pair.EnemyStart.position;
        if (Mathf.Abs(playerFoot.y - enemyFoot.y) > 0.12f)
        {
            return false;
        }

        return HasLevelFooting(transform.position) && HasLevelFooting(participant.Root.position)
            && HasLevelFooting(playerFoot) && HasLevelFooting(enemyFoot)
            && IsStandingPairStageClear(pair, participant);
    }

    private bool HasLevelFooting(Vector3 center)
    {
        for (int i = 0; i < 4; i++)
        {
            Vector3 offset = Quaternion.Euler(0f, i * 90f, 0f) * Vector3.forward * 0.32f;
            Vector3 origin = center + offset + Vector3.up * 0.35f;
            bool supported = false;
            foreach (RaycastHit hit in Physics.RaycastAll(origin, Vector3.down, 0.7f,
                config.clearanceMask, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider.attachedRigidbody != null)
                {
                    continue;
                }
                if (hit.normal.y < 0.97f || Mathf.Abs(hit.point.y - center.y) > 0.11f)
                {
                    return false;
                }
                supported = true;
            }

            if (!supported)
            {
                return false;
            }
        }

        return true;
    }

    private bool IsStandingPairStageClear(NativePairPlayback pair, IEnemyQTEParticipant target)
    {
        return PairStartHasSupport(pair.PlayerStart.position) && PairStartHasSupport(pair.EnemyStart.position)
            && NativePairStageHasClearance(pair, target, sweepMotion: true);
    }

    private bool PairStartHasSupport(Vector3 foot)
    {
        foreach (var hit in Physics.RaycastAll(foot + Vector3.up * .25f, Vector3.down,
            .75f, config.clearanceMask, QueryTriggerInteraction.Ignore))
        {
            if (hit.normal.y >= .65f && hit.collider.attachedRigidbody == null)
            {
                return true;
            }
        }
        return false;
    }

    private bool NativePairStageHasClearance(NativePairPlayback pair, IEnemyQTEParticipant target,
        bool groundFinisher = false, bool sweepMotion = false)
    {
        if (!NativePairHasClearance(pair.PlayerStart, pair.EnemyStart, target, groundFinisher || trackingThrow))
        {
            return false;
        }

        float duration = pair.StageDuration;
        if (groundFinisher)
        {
            // 补刀只要求能走到刀刃接触帧，收步的障碍在播放时处理。
            duration = Mathf.Min(duration, pair.ContactFrame / pair.FrameRate);
            if (!IsGroundFinisherMotionClear(transform.position, pair.PlayerStart.position, target)
                || !IsGroundFinisherMotionClear(target.Root.position, pair.EnemyStart.position, target))
            {
                return false;
            }
        }

        Vector3 previousPlayerPosition = transform.position;
        Vector3 previousEnemyPosition = target.Root.position;
        int checks = Mathf.Max(1, Mathf.CeilToInt(duration * 12f));
        for (int index = 1; index <= checks; index++)
        {
            pair.ReadPosesAt(duration * index / checks, out var playerPose, out var enemyPose);
            if (!NativePairHasClearance(playerPose, enemyPose, target, groundFinisher || trackingThrow)
                || (groundFinisher || sweepMotion) && (!IsGroundFinisherMotionClear(previousPlayerPosition, playerPose.position, target)
                    || !IsGroundFinisherMotionClear(previousEnemyPosition, enemyPose.position, target)))
            {
                return false;
            }
            previousPlayerPosition = playerPose.position;
            previousEnemyPosition = enemyPose.position;
        }
        return true;
    }

    private bool NativePairHasClearance(Pose playerPose, Pose enemyPose, IEnemyQTEParticipant target, bool ignoreOtherEnemies = false)
    {
        return !IsPairingSpaceBlocked(playerPose.position, target, ignoreOtherEnemies)
            && !IsPairingSpaceBlocked(enemyPose.position, target, ignoreOtherEnemies);
    }

    private void CompleteNativePair(bool escaped)
    {
        int session = activeSessionId;
        if (escaped && activeKind == QTEKind.ChainsawExecution)
        {
            VillageLeonDialogue.Report(controller, VillageSpeechCue.SawParry);
        }
        if (participant is VillagerQTEParticipant saw)
        {
            saw.RecordNativePairResult(session, escaped);
        }
        var result = pendingResult;
        ChangePhase(QTEPhase.Exiting);
        if (session == activeSessionId)
        {
            ChangePhase(QTEPhase.Completed);
            FinishCleanup(result, QTECancelReason.None);
        }
    }

    private void StopNativePair(bool fadeOut = false, bool keepPlayerDeathPose = false)
    {
        var pair = nativePair;
        if (pair == null)
        {
            return;
        }

        if (!keepPlayerDeathPose)
        {
            ClearSawAppearance();
        }
        nativePair = null;
        if (keepPlayerDeathPose)
        {
            DisposeNativeDeathPose();
            terminalNativePair = pair;
            pair.HoldPlayerDeathPose();
        }
        else if (fadeOut && pair.BeginFade())
        {
            DisposeNativePairFade();
            fadingNativePair = pair;
        }
        else
        {
            pair.Dispose();
        }
        HideNativeSawKnife();
    }

    private void UpdateNativePairFade()
    {
        if (fadingNativePair != null && fadingNativePair.AdvanceFade(Time.deltaTime))
        {
            DisposeNativePairFade();
        }
    }

    private void DisposeNativePairFade()
    {
        if (fadingNativePair != null)
        {
            fadingNativePair.Dispose();
            fadingNativePair = null;
        }
    }

    private void DisposeNativeDeathPose()
    {
        if (terminalNativePair != null)
        {
            ClearSawAppearance();
            terminalNativePair.Dispose();
            terminalNativePair = null;
        }
    }

    private void HideNativeSawKnife()
    {
        ChainsawContactSessionModule.HideSawKnife();
    }

    private sealed class NativePairPlayback : IDisposable
    {
        internal readonly struct Stage
        {
            public readonly ChapterOnePairMotion.Track player;
            public readonly ChapterOnePairMotion.Track enemy;
            public readonly int finalFrame;

            public Stage(ChapterOnePairMotion.Track player, ChapterOnePairMotion.Track enemy, int finalFrame)
            {
                this.player = player;
                this.enemy = enemy;
                this.finalFrame = finalFrame;
            }

            public bool IsValid => player != null && enemy != null && player.clip != null && enemy.clip != null
                && player.clip.frameRate == enemy.clip.frameRate
                && player.positions.Length > finalFrame && enemy.positions.Length > finalFrame
                && (player.sourceOrigin - enemy.sourceOrigin).sqrMagnitude > 0.05f;
        }

        private readonly PairOutput playerOutput = new();
        private readonly PairOutput enemyOutput = new();
        private PlayableGraph graph;
        private Stage current;
        private Pose previousPlayer;
        private Pose previousEnemy;
        private float time;
        private float carryStep;
        private float blend;
        private float presentationWeight;
        private float fadeElapsed;
        private bool rearPush;
        private float rearPushDuration;
        private float enemyReleaseStart;
        private int escapeFrame;
        private bool isResult;
        private bool continuedGuard;
        private float recoveryEnemyTime;
        private float playerDeathTime = -1f;
        public bool IsPlayerRecovering { get; private set; }

        public readonly Stage Guard;
        public readonly Stage Escape;
        public readonly Stage Failure;
        public Stage Fatal { get; set; }
        public bool IsPlayingFatalFailure { get; private set; }
        public bool SmoothFailureExit { get; set; }
        public readonly int InputFrame;
        public readonly int ContactFrame;
        public int SuccessContactFrame { get; set; } = -1;
        public readonly bool SingleShot;
        private readonly int[] escapeFrames;
        public Pose PlayerStart { get; private set; }
        public Pose EnemyStart { get; private set; }
        public float FrameRate => current.player.clip.frameRate;
        public string EnemyClipName => current.enemy.clip.name;
        public float EnemyAudioTime
        {
            get
            {
                if (rearPush)
                {
                    return enemyReleaseStart + time;
                }
                if (IsPlayerRecovering && HoldEnemyResultPose)
                {
                    return recoveryEnemyTime;
                }
                return time;
            }
        }
        public ChapterOnePairMotion.Track EnemyTrack => current.enemy;
        public float EnemyFinalTime => current.finalFrame / FrameRate;
        public AnimationClip EnemyClip => current.enemy.clip;
        public string PlayerClipName => current.player.clip.name;
        public float PlayerAudioTime => ReadPlayerPoseTime(time);
        public Pose CameraStage => new(PlayerStart.position - PlayerStart.rotation * current.player.sourceOrigin,
            PlayerStart.rotation);
        public float SourceFrame => time * FrameRate;
        public float StageDuration => current.finalFrame / FrameRate;
        public bool EscapeQueued => escapeFrame > 0;
        public bool Finished
        {
            get
            {
                return SourceFrame >= ReadEffectiveEndFrame() - 0.001f;
            }
        }
        public bool GroundVfxPlayed { get; set; }
        public bool ContactVfxPlayed { get; set; }
        public bool UseOrdinaryDeath { get; set; }
        public bool ContactSent { get; set; }
        public bool PreserveFatalPose { get; set; }
        public bool HoldEnemyResultPose { get; set; }
        public int SurvivorReleaseFrame { get; set; }
        public int SurvivorPlayerExitFrame { get; set; }
        public float SurvivorReleaseFadeDuration { get; set; } = SurvivorReleaseFadeSeconds;
        public bool SurvivorRecoilTriggered { get; set; }
        private Pose survivorEnemyPose;
        private float survivorReleaseTime = -1f;
        private bool enemyDetachedForContinuation;
        private const float SurvivorReleaseFadeSeconds = 0.14f;

        public void DetachEnemyForContinuation()
        {
            enemyDetachedForContinuation = true;
        }

        private int ReadEffectiveEndFrame()
        {
            int endFrame = EndFrame;
            if (SingleShot && ContactSent && SurvivorPlayerExitFrame > ContactFrame && SurvivorPlayerExitFrame < endFrame)
            {
                return SurvivorPlayerExitFrame;
            }

            return endFrame;
        }

        public void BeginSurvivorEnemyRelease(Pose releasePose)
        {
            SurvivorRecoilTriggered = true;
            survivorEnemyPose = releasePose;
            survivorReleaseTime = time;
            if (graph.IsValid())
            {
                enemyOutput.RestoreAnimator();
            }
        }

        private float EnemyTrackTime(float seconds)
        {
            if (SurvivorReleaseFrame > 0)
            {
                return Mathf.Min(seconds, SurvivorReleaseFrame / FrameRate);
            }
            return seconds;
        }
        public bool HasValidStages => Guard.IsValid && (SingleShot || Escape.IsValid && Failure.IsValid);

        private int EndFrame
        {
            get
            {
                if (rearPush)
                {
                    return Mathf.RoundToInt(rearPushDuration * FrameRate);
                }
                if (!isResult && EscapeQueued)
                {
                    return escapeFrame;
                }
                return current.finalFrame;
            }
        }

        public NativePairPlayback(Stage guard, Stage escape, Stage failure, int inputFrame,
            int contactFrame, int[] resultSeams, bool singleShot = false)
        {
            Guard = guard;
            Escape = escape;
            Failure = failure;
            InputFrame = inputFrame;
            ContactFrame = contactFrame;
            escapeFrames = resultSeams;
            SingleShot = singleShot;
        }

        public void SetStage(Stage stage, Transform player, Transform enemy, float blendSeconds)
        {
            current = stage;
            IsPlayingFatalFailure = Fatal.player != null && stage.player == Fatal.player;
            time = 0f;
            carryStep = 0f;
            blend = blendSeconds;
            previousPlayer = new Pose(player.position, player.rotation);
            previousEnemy = new Pose(enemy.position, enemy.rotation);
            Vector3 nativeOffset = Vector3.ProjectOnPlane(stage.enemy.sourceOrigin - stage.player.sourceOrigin, Vector3.up);
            Vector3 currentOffset = Vector3.ProjectOnPlane(enemy.position - player.position, Vector3.up);
            Quaternion facing = player.rotation;
            if (graph.IsValid())
            {
                facing = PlayerStart.rotation;
            }
            if (currentOffset.sqrMagnitude > 0.01f)
            {
                facing = Quaternion.AngleAxis(Vector3.SignedAngle(nativeOffset, currentOffset, Vector3.up), Vector3.up);
            }
            Vector3 center = (player.position + enemy.position) * 0.5f;
            Vector3 halfOffset = facing * (nativeOffset * 0.5f);
            PlayerStart = new Pose(center - halfOffset, facing);
            EnemyStart = new Pose(center + halfOffset, facing);
        }

        public void TurnHold(Vector3 pivot, Quaternion delta)
        {
            PlayerStart = new Pose(pivot + delta * (PlayerStart.position - pivot), delta * PlayerStart.rotation);
            EnemyStart = new Pose(pivot + delta * (EnemyStart.position - pivot), delta * EnemyStart.rotation);
        }

        public void TranslateStage(Vector3 offset)
        {
            PlayerStart = new Pose(PlayerStart.position + offset, PlayerStart.rotation);
            EnemyStart = new Pose(EnemyStart.position + offset, EnemyStart.rotation);
        }

        public bool FitGroundFinisher(Transform player, Transform enemy, float maximumDistance, float maximumHeightDifference, Vector3 stageOffset, float yawOffset = 0f)
        {
            Quaternion facing = enemy.rotation;
            Vector3 observed = ChapterOneRootActor.ReadGroundBodyRight(enemy);
            Vector3 source = Vector3.ProjectOnPlane(current.enemy.sourceRight, Vector3.up);
            bool isLyingGroundFinisher = false;
            if (current.enemy.clip != null)
            {
                string enemyClipName = current.enemy.clip.name;
                if (enemyClipName == "GanadoPair_Ground1000")
                {
                    isLyingGroundFinisher = true;
                    if (source.sqrMagnitude <= 0.001f)
                    {
                        source = Vector3.right;
                    }
                }
                else if (enemyClipName == "GanadoPair_Ground1010")
                {
                    isLyingGroundFinisher = true;
                    if (source.sqrMagnitude <= 0.001f)
                    {
                        source = Vector3.left;
                    }
                }
            }

            if (observed.sqrMagnitude > .001f && source.sqrMagnitude > .001f)
            {
                facing = Quaternion.AngleAxis(Vector3.SignedAngle(source, observed, Vector3.up), Vector3.up);
                if (isLyingGroundFinisher)
                {
                    // 俯卧/仰卧原版处决首帧中敌方躯干（Hip→Head）均沿 +Z；
                    // 复起扭动期间若腿部交叉导致右向基准反向，则按实时躯干头脚方向校准，杜绝 180° 翻转。
                    Vector3 observedSpine = ChapterOneRootActor.ReadGroundBodySpineForward(enemy);
                    if (observedSpine.sqrMagnitude > 0.001f)
                    {
                        Vector3 predictedSpine = facing * Vector3.forward;
                        if (Vector3.Dot(observedSpine, predictedSpine) < 0f)
                        {
                            facing = Quaternion.LookRotation(observedSpine, Vector3.up);
                        }
                    }
                }
            }
            else if (isLyingGroundFinisher)
            {
                Vector3 observedSpine = ChapterOneRootActor.ReadGroundBodySpineForward(enemy);
                if (observedSpine.sqrMagnitude > 0.001f)
                {
                    facing = Quaternion.LookRotation(observedSpine, Vector3.up);
                }
            }
            else if (source.sqrMagnitude <= .001f)
            {
                Vector3 nativeOffset = Vector3.ProjectOnPlane(current.enemy.sourceOrigin - current.player.sourceOrigin, Vector3.up);
                Vector3 currentOffset = Vector3.ProjectOnPlane(enemy.position - player.position, Vector3.up);
                if (nativeOffset.sqrMagnitude > .001f && currentOffset.sqrMagnitude > .001f)
                {
                    facing = Quaternion.AngleAxis(Vector3.SignedAngle(nativeOffset, currentOffset, Vector3.up), Vector3.up);
                }
                else
                {
                    facing = player.rotation;
                }
            }
            facing = Quaternion.AngleAxis(yawOffset, Vector3.up) * facing;
            Vector3 offset = facing * (current.player.sourceOrigin - current.enemy.sourceOrigin);
            Vector3 enemyTarget = enemy.position + stageOffset;
            Vector3 playerTarget = enemyTarget + offset;
            EnemyStart = new Pose(enemyTarget, facing);
            PlayerStart = new Pose(playerTarget, facing);

            float distance = Vector3.ProjectOnPlane(playerTarget - player.position, Vector3.up).magnitude;
            if (Mathf.Abs(playerTarget.y - player.position.y) > maximumHeightDifference || distance > maximumDistance)
            {
                return false;
            }

            blend = Mathf.Max(SawPairBlend, Mathf.Min(distance / 5f, ContactFrame / FrameRate * .75f));
            return true;
        }

        public void BeginGraph(Animator player, Animator enemy)
        {
            graph = PlayableGraph.Create("原版配对动画");
            graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
            playerOutput.Bind(graph, player, current.player.clip);
            enemyOutput.Bind(graph, enemy, current.enemy.clip);
            graph.Play();
        }

        public void BeginRearPush(AnimationClip stagger, Transform player, Transform enemy)
        {
            rearPush = true;
            isResult = true;
            previousPlayer = new Pose(player.position, player.rotation);
            previousEnemy = new Pose(enemy.position, enemy.rotation);
            rearPushDuration = .85f;
            if (stagger != null)
            {
                rearPushDuration = Mathf.Min(stagger.length, rearPushDuration);
                playerOutput.BindResult(graph, stagger);
            }
            else
            {
                playerOutput.BindResult(graph, Escape.player.clip);
            }
            enemyReleaseStart = Mathf.Max(0f, Guard.enemy.clip.length - rearPushDuration);
            enemyOutput.BindResult(graph, Guard.enemy.clip);
            HoldEnemyResultPose = false;
            time = 0f;
            carryStep = 0f;
            blend = .16f;
        }

        public void ContinueStage(Stage stage)
        {
            current = stage;
            isResult = true;
            continuedGuard = true;
        }

        public void BeginResult()
        {
            isResult = true;
            playerOutput.BindResult(graph, current.player.clip);
            enemyOutput.BindResult(graph, current.enemy.clip);
        }

        public void BeginPlayerRecovery(ChapterOnePairMotion.Track track, Transform player, Transform enemy)
        {
            recoveryEnemyTime = time;
            previousPlayer = new Pose(player.position, player.rotation);
            previousEnemy = new Pose(enemy.position, enemy.rotation);
            Pose first = track.Sample(0f);
            Quaternion facing = player.rotation * Quaternion.Inverse(first.rotation);
            PlayerStart = new Pose(player.position - facing * first.position, facing);
            current = new Stage(track, current.enemy, Mathf.RoundToInt(track.clip.length * track.clip.frameRate));
            playerOutput.ContinueWithResult(graph, track.clip);
            IsPlayerRecovering = true;
            time = 0f;
            carryStep = 0f;
            blend = SawPairBlend;
        }

        public void QueueEscape()
        {
            if (EscapeQueued)
            {
                return;
            }
            foreach (int frame in escapeFrames)
            {
                if (frame >= SourceFrame)
                {
                    escapeFrame = frame;
                    return;
                }
            }
            escapeFrame = Mathf.Min(Guard.finalFrame, Mathf.CeilToInt(SourceFrame + 1f));
        }

        public void Step(float delta)
        {
            float available = Mathf.Max(0f, delta) + carryStep;
            float advance = available;
            float next = Mathf.Min(time + advance, ReadEffectiveEndFrame() / FrameRate);
            bool successContact = isResult && SuccessContactFrame >= 0;
            int frame = ContactFrame;
            if (successContact)
            {
                frame = SuccessContactFrame;
            }
            float contact = frame / FrameRate;
            // 双方在同一帧停到接触标记，未消费的时间留给下一次步进。
            if ((successContact || SingleShot || current.player == Failure.player)
                && !ContactSent && time < contact && next >= contact)
            {
                advance = contact - time;
                next = contact;
            }
            carryStep = Mathf.Max(0f, available - advance);
            time = next;
        }

        private float BlendWeight => Mathf.SmoothStep(0f, 1f, time / blend);

        public void ReadPoses(out Pose player, out Pose enemy) => ReadPosesAt(time, out player, out enemy);

        public void HoldDownedPlayerAtFrame(int frame)
        {
            playerDeathTime = frame / FrameRate;
        }

        private float ReadPlayerPoseTime(float seconds)
        {
            if (playerDeathTime >= 0f)
            {
                return Mathf.Min(seconds, playerDeathTime);
            }
            return seconds;
        }

        public void ReadPosesAt(float seconds, out Pose player, out Pose enemy)
        {
            if (rearPush)
            {
                float weightPush = Mathf.SmoothStep(0f, 1f, seconds / .58f);
                player = previousPlayer;
                enemy = previousEnemy;
                player.position += previousPlayer.rotation * Vector3.forward * (.55f * weightPush);
                enemy.position -= previousEnemy.rotation * Vector3.forward * (.12f * weightPush);
                return;
            }
            float weight = Mathf.SmoothStep(0f, 1f, seconds / blend);
            player = BlendRoot(PlayerStart, previousPlayer, current.player.Sample(ReadPlayerPoseTime(seconds)), weight);
            if (IsPlayerRecovering)
            {
                enemy = previousEnemy;
                return;
            }
            if (SurvivorRecoilTriggered)
            {
                enemy = survivorEnemyPose;
                return;
            }
            enemy = BlendRoot(EnemyStart, previousEnemy, current.enemy.Sample(EnemyTrackTime(seconds)), weight);
        }

        private static Pose BlendRoot(Pose start, Pose previous, Pose sample, float weight)
        {
            return new Pose(Vector3.Lerp(previous.position, start.position + start.rotation * sample.position, weight),
                Quaternion.Slerp(previous.rotation, start.rotation * sample.rotation, weight));
        }

        public void Present()
        {
            float outputWeight = BlendWeight;
            if (SingleShot && ContactSent && !PreserveFatalPose)
            {
                outputWeight = Mathf.SmoothStep(0f, 1f, (ReadEffectiveEndFrame() / FrameRate - time) / SawPairBlend);
            }
            if (isResult)
            {
                outputWeight = 1f;
                if (rearPush || (!IsPlayingFatalFailure && SmoothFailureExit) || current.player == Escape.player || IsPlayerRecovering || SuccessContactFrame >= 0)
                {
                    outputWeight = Mathf.SmoothStep(0f, 1f, (EndFrame / FrameRate - time) / SawPairBlend);
                }
            }
            presentationWeight = outputWeight;
            playerOutput.Present(ReadPlayerPoseTime(time), BlendWeight, outputWeight, isResult && !continuedGuard);
            float enemyWeight = outputWeight;
            if (HoldEnemyResultPose && (isResult || SingleShot && ContactSent))
            {
                enemyWeight = 1f;
            }
            if (IsPlayerRecovering)
            {
                enemyOutput.Present(recoveryEnemyTime, 1f, 1f, true);
            }
            else if (SurvivorRecoilTriggered)
            {
                float fadeDuration = SurvivorReleaseFadeDuration;
                if (fadeDuration <= 0.001f)
                {
                    fadeDuration = SurvivorReleaseFadeSeconds;
                }
                float fadeOutWeight = 0f;
                if (survivorReleaseTime >= 0f)
                {
                    float releaseElapsed = time - survivorReleaseTime;
                    if (releaseElapsed < fadeDuration)
                    {
                        fadeOutWeight = 1f - Mathf.SmoothStep(0f, 1f, releaseElapsed / fadeDuration);
                    }
                }
                if (fadeOutWeight > 0.001f)
                {
                    enemyOutput.Present(EnemyTrackTime(time), BlendWeight, fadeOutWeight, isResult && !continuedGuard);
                }
                else
                {
                    enemyOutput.SetWeight(0f);
                }
            }
            else
            {
                float enemyTime = time;
                if (rearPush)
                {
                    enemyTime += enemyReleaseStart;
                }
                enemyOutput.Present(EnemyTrackTime(enemyTime), BlendWeight, enemyWeight, isResult && !continuedGuard);
            }
        }

        public void HoldPlayerDeathPose()
        {
            if (graph.IsValid())
            {
                playerOutput.Present(ReadPlayerPoseTime(time), 1f, 1f, isResult && !continuedGuard);
                enemyOutput.SetWeight(0f);
                enemyOutput.RestoreAnimator();
            }
        }

        public bool BeginFade()
        {
            if (!graph.IsValid() || presentationWeight <= 0f)
            {
                return false;
            }

            // 根位移、物理步与输入立即交还，图仅保留最后的可见姿势做淡出。
            playerOutput.RestoreAnimator();
            enemyOutput.RestoreAnimator();
            return true;
        }

        public bool AdvanceFade(float delta)
        {
            if (!graph.IsValid())
            {
                return true;
            }

            fadeElapsed += Mathf.Max(0f, delta);
            float weight = presentationWeight * (1f - Mathf.SmoothStep(0f, 1f, fadeElapsed / SawPairBlend));
            playerOutput.SetWeight(weight);
            if (enemyDetachedForContinuation)
            {
                return fadeElapsed >= SawPairBlend;
            }

            if (!SurvivorRecoilTriggered)
            {
                enemyOutput.SetWeight(weight);
            }
            else
            {
                float releaseFadeWeight = 0f;
                if (survivorReleaseTime >= 0f)
                {
                    float releaseElapsed = time + fadeElapsed - survivorReleaseTime;
                    if (releaseElapsed < SurvivorReleaseFadeSeconds)
                    {
                        releaseFadeWeight = 1f - Mathf.SmoothStep(0f, 1f, releaseElapsed / SurvivorReleaseFadeSeconds);
                    }
                }
                enemyOutput.SetWeight(Mathf.Min(weight, releaseFadeWeight));
            }
            return fadeElapsed >= SawPairBlend;
        }

        public void Dispose()
        {
            if (graph.IsValid())
            {
                graph.Destroy();
                playerOutput.RestoreAnimator();
                enemyOutput.RestoreAnimator();
            }
        }

        private sealed class PairOutput
        {
            private AnimationClipPlayable guard;
            private AnimationClipPlayable result;
            private AnimationMixerPlayable mixer;
            private AnimationPlayableOutput output;
            private Animator animator;
            private AnimatorUpdateMode previousUpdateMode;
            private bool updateModeOverridden;

            public void Bind(PlayableGraph graph, Animator target, AnimationClip clip)
            {
                animator = target;
                previousUpdateMode = animator.updateMode;
                animator.updateMode = AnimatorUpdateMode.Normal;
                updateModeOverridden = true;
                guard = Create(graph, clip);
                mixer = AnimationMixerPlayable.Create(graph, 2);
                graph.Connect(guard, 0, mixer, 0);
                mixer.SetInputWeight(0, 1f);
                output = AnimationPlayableOutput.Create(graph, "配对姿势", animator);
                output.SetSourcePlayable(mixer);
                output.SetAnimationStreamSource(AnimationStreamSource.PreviousInputs);
                output.SetSortingOrder(100);
                output.SetWeight(0f);
            }

            public void RestoreAnimator()
            {
                if (updateModeOverridden && animator != null)
                {
                    animator.updateMode = previousUpdateMode;
                }
                updateModeOverridden = false;
            }

            public void SetWeight(float weight)
            {
                if (animator != null)
                {
                    output.SetWeight(weight);
                }
            }

            public void BindResult(PlayableGraph graph, AnimationClip clip)
            {
                result = Create(graph, clip);
                graph.Connect(result, 0, mixer, 1);
            }

            public void ContinueWithResult(PlayableGraph graph, AnimationClip clip)
            {
                graph.Disconnect(mixer, 0);
                graph.Disconnect(mixer, 1);
                graph.DestroyPlayable(guard);
                guard = result;
                graph.Connect(guard, 0, mixer, 0);
                mixer.SetInputWeight(0, 1f);
                mixer.SetInputWeight(1, 0f);
                BindResult(graph, clip);
            }

            private static AnimationClipPlayable Create(PlayableGraph graph, AnimationClip clip)
            {
                var playable = AnimationClipPlayable.Create(graph, clip);
                playable.SetApplyFootIK(false);
                playable.SetApplyPlayableIK(false);
                playable.SetSpeed(0d);
                return playable;
            }

            public void Present(float time, float blend, float weight, bool playingResult)
            {
                output.SetWeight(weight);
                if (playingResult)
                {
                    result.SetTime(time);
                    mixer.SetInputWeight(0, 1f - blend);
                    mixer.SetInputWeight(1, blend);
                }
                else
                {
                    guard.SetTime(time);
                }
            }
        }
    }
}
