using GameArchitecture;
using UnityEngine;

/// <summary>
/// 普通村民濒死拦截、突变复活排期、阶段推进、音频标记与恢复清理的子模块。
/// 全部复活运行状态（活跃生命版本号、待进入濒死标记、事件游标）由本模块独占维护，
/// 仅通过 EnemyCombatModule 暴露的内部入口协作动画与动作。
/// </summary>
internal sealed class EnemyRevivalModule
{
    private const int RevivalCueMutationPulse = 0;
    private const int RevivalCueRiseShort = 1;
    private const int RevivalCueRiseLong = 2;
    private const int RevivalCueRiseMiddle = 3;

    private readonly EnemyCombatModule owner;
    private AnimationClipEventCursor revivalEventCursor;
    private long activeLifeRevision;
    private bool pendingDyingAnimation;

    public EnemyRevivalModule(EnemyCombatModule owner)
    {
        this.owner = owner;
    }

    internal bool HasPendingDyingAnimation => pendingDyingAnimation;
    internal long ActiveLifeRevision => activeLifeRevision;

    internal static string ResolveDyingEntryMotion(bool faceUp)
    {
        if (faceUp)
        {
            return "Native_3595";
        }

        return "Native_3590";
    }

    internal static string ResolveDyingLoopMotion(bool faceUp)
    {
        if (faceUp)
        {
            return "Native_3596";
        }

        return "Native_3591";
    }

    internal static string ResolveRevivingMotion(bool faceUp)
    {
        if (faceUp)
        {
            return "Native_3597";
        }

        return "Native_3592";
    }

    internal void ResetEventCursor()
    {
        revivalEventCursor.Reset();
    }

    internal void SetPendingDyingAnimation(bool pending)
    {
        pendingDyingAnimation = pending;
    }

    internal bool ConsumePendingDyingAnimation()
    {
        if (!pendingDyingAnimation)
        {
            return false;
        }

        pendingDyingAnimation = false;
        return true;
    }

    internal void OnNativeCombatCanceled()
    {
        revivalEventCursor.Reset();
        pendingDyingAnimation = false;
        activeLifeRevision = 0;
    }

    internal void ResetForPool()
    {
        revivalEventCursor.Reset();
        pendingDyingAnimation = false;
        activeLifeRevision = 0;
    }

    internal void PlayRevivalMarkers(float previousTime, float time)
    {
        NativeEnemyCombatProfile profile = owner.NativeCombatProfile;
        AnimationClip activeClip = owner.NativeCombatClipForModule;
        if (profile == null || activeClip == null)
        {
            return;
        }

        revivalEventCursor.Advance(activeClip, previousTime, time, this, HandleRevivalAnimationEvent);
    }

    private static void HandleRevivalAnimationEvent(EnemyRevivalModule module, NativeAnimationEventEntry entry)
    {
        if (module == null ||
            !string.Equals(entry.FunctionName, NativeAnimationEventNames.RevivalAudioCue, System.StringComparison.Ordinal))
        {
            return;
        }

        NativeEnemyCombatProfile profile = module.owner.NativeCombatProfile;
        if (profile == null || !AudioManager.HasInstance)
        {
            return;
        }

        AudioEventData sound = null;
        if (entry.IntParameter == RevivalCueMutationPulse)
        {
            sound = profile.mutationPulse;
        }
        else if (entry.IntParameter == RevivalCueRiseShort)
        {
            sound = profile.riseShort;
        }
        else if (entry.IntParameter == RevivalCueRiseLong)
        {
            sound = profile.riseLong;
        }
        else if (entry.IntParameter == RevivalCueRiseMiddle)
        {
            sound = profile.riseMiddle;
        }

        if (sound == null)
        {
            return;
        }

        Transform head = module.owner.NativeFinisherHeadForModule;
        Vector3 position;
        if (head != null)
        {
            position = head.position;
        }
        else
        {
            position = module.owner.transform.position;
        }

        AudioManager.Instance.Play3D(sound, position);
    }

    internal void ResumePendingRevival()
    {
        CharacterHealthModule healthModule = owner.HealthModuleForModule;
        NativeEnemyCombatProfile profile = owner.NativeCombatProfile;
        if (healthModule == null
            || !healthModule.Ready
            || owner.IsDeadForModule
            || owner.IsQTEControlledForModule
            || profile == null
            || !profile.enableRevival)
        {
            return;
        }

        EnemyLifePhase life = healthModule.LifePhase;
        if (life != EnemyLifePhase.Dying && life != EnemyLifePhase.Reviving)
        {
            return;
        }

        bool downFaceUp = owner.NativeDownFaceUpForModule;
        bool reviving = life == EnemyLifePhase.Reviving;
        string motion;
        if (reviving)
        {
            motion = ResolveRevivingMotion(downFaceUp);
        }
        else
        {
            motion = ResolveDyingLoopMotion(downFaceUp);
        }

        if (owner.TryResumeRevivalTrackForModule(motion, reviving))
        {
            activeLifeRevision = healthModule.LifeRevision;
        }
    }

    internal bool TryInterceptLethalRevival(float damage, Vector3 point)
    {
        NativeEnemyCombatProfile profile = owner.NativeCombatProfile;
        CharacterHealthModule healthModule = owner.HealthModuleForModule;
        if (profile == null
            || healthModule == null
            || !profile.enableRevival
            || profile.revivalContinuationHealth <= 0f
            || damage < owner.CurrentHealthForModule
            || damage <= 0f
            || owner.MissionEnemyTypeForModule != MissionEnemyType.Ganado
            || owner.IsQTEControlledForModule
            || owner.HostForModule.IsNavigationTraversalProtected
            || healthModule.LifePhase != EnemyLifePhase.Alive
            || owner.ReadPermanentCrawl)
        {
            return false;
        }

        if (!EnemyRevivalRules.ShouldRevive(true, profile.revivalProbability, Random.value))
        {
            return false;
        }

        // 等待从原版倒地起身前置动作结束后开始，不能在落地过程中提前耗尽。
        if (!owner.BeginRevivalKnockdownForModule(point))
        {
            return false;
        }

        if (!healthModule.TryBeginDying(damage, profile.revivalContinuationHealth, double.MaxValue))
        {
            owner.CancelNativeCombat(true);
            return false;
        }

        activeLifeRevision = healthModule.LifeRevision;
        pendingDyingAnimation = true;
        return true;
    }

    internal bool InterruptReviving(long revision)
    {
        var health = owner.HealthModuleForModule;
        if (health == null || !health.InterruptReviving(revision))
        {
            return false;
        }
        activeLifeRevision = health.LifeRevision;
        return true;
    }

    internal void BeginNativeRevivalWait()
    {
        NativeEnemyCombatProfile profile = owner.NativeCombatProfile;
        CharacterHealthModule healthModule = owner.HealthModuleForModule;
        if (profile == null || healthModule == null || healthModule.RevivalDeadline != double.MaxValue)
        {
            return;
        }

        double deadline = Time.timeAsDouble + profile.revivalWaitBase + Random.value * profile.revivalWaitRandom;
        healthModule.ScheduleRevivalWait(activeLifeRevision, deadline);
    }

    internal void TickDyingLoop(bool clipFinished)
    {
        BeginNativeRevivalWait();
        CharacterHealthModule healthModule = owner.HealthModuleForModule;
        if (healthModule != null && healthModule.TryBeginReviving(activeLifeRevision, Time.timeAsDouble))
        {
            string motion = ResolveRevivingMotion(owner.NativeDownFaceUpForModule);
            owner.SwitchRevivalTrackForModule(motion, true);
            return;
        }

        if (clipFinished)
        {
            owner.RestartCurrentRevivalLoopForModule();
        }
    }

    internal bool TryCompleteRevival()
    {
        NativeEnemyCombatProfile profile = owner.NativeCombatProfile;
        CharacterHealthModule healthModule = owner.HealthModuleForModule;
        if (profile == null || healthModule == null)
        {
            return false;
        }

        // 濒死入口已给出延续生命，保留倒地期间的实际扣血。
        if (!healthModule.CompleteRevival(activeLifeRevision, healthModule.CurrentHealth))
        {
            return false;
        }

        pendingDyingAnimation = false;
        activeLifeRevision = 0;
        return true;
    }
}
