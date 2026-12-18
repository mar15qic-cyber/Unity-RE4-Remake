using GameArchitecture;
using RE4.ChapterOne;
using UnityEngine;

public sealed partial class EnemyAnimationAdapter
{
    private ChapterOnePairMotion.Track revivedGaitTrack;
    private float revivedGaitTime;
    private float revivedGaitStride;
    private float revivedForwardPeak;
    private int revivedPauseFrame = -1;
    private bool revivedGaitActive;
    internal bool HasRevivedGait => revivedGaitActive;
    internal float RevivedGaitStride => revivedGaitStride;

    private bool UpdateRevivedStandingGait()
    {
        return UpdateRevivedStandingGait(Time.deltaTime);
    }

    internal void PresentRevivalExit()
    {
        // 复起动作已经提交本帧位移，交接时只显示步态首姿。
        UpdateRevivedStandingGait(0f);
    }

    private bool UpdateRevivedStandingGait(float deltaTime)
    {
        if (host.healthModule.LifePhase != EnemyLifePhase.Revived || host.IsDead || host.IsQTEControlled
            || host.IsNavigationTraversalProtected || host.IsNativeCombatActive
            || CurrentState != VillagerState.Idle && CurrentState != VillagerState.Chase)
        {
            if (revivedGaitActive)
            {
                ClearRevivedGait();
                StopNativeCombat();
            }
            return false;
        }
        // 直追尚差几厘米时仍需完成最后一步，否则会在攻击距离之外反复播放待机。
        float remaining = host.NativeGaitDistanceToStop;
        bool finalApproach = CurrentState == VillagerState.Chase && host.Player != null
            && remaining > 0f && host.PlayerDistance > host.StandingApproachRange;
        bool moving = CurrentMovementMode == EnemyMovementMode.StandingPathRootMotion && standingLocomotionVisible
            && requestedStandingMoveParameter > .02f && (remaining > .04f || finalApproach);
        // 追击重选路径时可丢失一帧意图。保持脚步相位，但这帧不允许提交步幅。
        if (!moving && CurrentState == VillagerState.Chase && revivedGaitTrack != null
            && revivedGaitTrack.clip.name != "Revived_6000")
        {
            if (revivedPauseFrame < 0)
            {
                revivedPauseFrame = Time.frameCount;
            }
            if (revivedPauseFrame == Time.frameCount)
            {
                revivedGaitStride = 0f;
                PresentNativeCombat(revivedGaitTrack.clip, revivedGaitTime);
                return true;
            }
        }
        revivedPauseFrame = -1;
        string motion = "Revived_6000";
        if (moving)
        {
            motion = "Revived_6140";
            if (revivedGaitTrack != null && (revivedGaitTrack.clip.name == "Revived_6141"
                || revivedGaitTrack.clip.name == "Revived_6140" && revivedGaitTime >= revivedGaitTrack.clip.length))
            {
                motion = "Revived_6141";
            }
        }
        if (revivedGaitTrack == null || revivedGaitTrack.clip.name != motion)
        {
            var bank = Resources.Load<ChapterOnePairMotion>(ChapterOnePairMotion.ResourceName);
            string role = "GanadoMale";
            if (anim.runtimeAnimatorController.name == "MainGanado")
            {
                role = "Ganado";
            }
            if (bank == null || !bank.TryGetVillagerTrack(role, motion, out var nextTrack))
            {
                ClearRevivedGait();
                return false;
            }
            if (revivedGaitActive)
            {
                BlendRevivedGaitExit(nextTrack.clip);
            }
            revivedGaitTrack = nextTrack;
            revivedGaitTime = 0f;
            revivedForwardPeak = 0f;
        }
        revivedGaitActive = true;
        ResetNativeFootContacts();
        float gaitRate = 1f;
        if (moving && motion == "Revived_6140" && host.Player != null
            && (host.Player.transform.position - transform.position).sqrMagnitude <= 3.2f * 3.2f)
        {
            gaitRate = 1.38f;
        }
        float next = revivedGaitTime + deltaTime * gaitRate;
        float duration = revivedGaitTrack.clip.length;
        revivedGaitStride = 0f;
        if (moving)
        {
            revivedGaitStride = ReadRevivedStride(revivedGaitTrack, motion == "Revived_6141",
                ref next, ref revivedForwardPeak);
        }
        else if (next > duration)
        {
            next = Mathf.Repeat(next, duration);
        }
        revivedGaitTime = next;
        PresentNativeCombat(revivedGaitTrack.clip, revivedGaitTime);
        return true;
    }

    internal static float ReadRevivedStride(ChapterOnePairMotion.Track track, bool loop, ref float next, ref float peak)
    {
        // 寻路只接收前进距离。6140 起步先后移约七厘米，回到起点前不重复计入前进。
        float duration = track.clip.length;
        if (duration <= 0f)
        {
            next = 0f;
            peak = 0f;
            return 0f;
        }
        float origin = track.Sample(0f).position.z;
        float stride = 0f;
        if (loop && next > duration)
        {
            int cycles = Mathf.FloorToInt(next / duration);
            float travel = track.Sample(duration).position.z - origin;
            stride = Mathf.Max(0f, cycles * travel - peak);
            peak = 0f;
            next = Mathf.Repeat(next, duration);
        }
        else
        {
            next = Mathf.Min(next, duration);
        }
        float forward = track.Sample(next).position.z - origin;
        float advance = Mathf.Max(0f, forward - peak);
        peak = Mathf.Max(peak, forward);
        return stride + advance;
    }

    private void ClearRevivedGait()
    {
        revivedGaitActive = false;
        revivedPauseFrame = -1;
        revivedGaitTrack = null;
        revivedForwardPeak = 0f;
        revivedGaitTime = 0f;
        revivedGaitStride = 0f;
    }
}
