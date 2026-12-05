using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Experimental.Animations;
using UnityEngine.Playables;

public sealed partial class EnemyAnimationAdapter
{
    private PlayableGraph nativeCombatGraph;
    private AnimationClipPlayable nativeCombatPlayable;
    private AnimationPlayableOutput nativeCombatOutput;

    private AnimationClipPlayable grabOutgoing;
    private AnimationMixerPlayable grabMixer;
    private double grabOutgoingStart;
    private float activeContinuationBlendDuration;
    private const float MissBlendTime = 12f / 60f;

    // 抓取判定结束后仍采样伸手动作的尾部，位移仍由当前战斗轨道独占。
    internal void BlendMissedGrab(AnimationClip recovery)
    {
        if (!nativeCombatGraph.IsValid() || !nativeCombatPlayable.IsValid() || grabMixer.IsValid())
        {
            return;
        }
        grabOutgoing = nativeCombatPlayable;
        grabOutgoingStart = grabOutgoing.GetTime();
        activeContinuationBlendDuration = MissBlendTime;
        nativeCombatPlayable = CreateCombatPlayable(recovery);
        grabMixer = AnimationMixerPlayable.Create(nativeCombatGraph, 2);
        nativeCombatGraph.Connect(grabOutgoing, 0, grabMixer, 0);
        nativeCombatGraph.Connect(nativeCombatPlayable, 0, grabMixer, 1);
        grabMixer.SetInputWeight(0, 1f);
        grabMixer.SetInputWeight(1, 0f);
        nativeCombatOutput.SetSourcePlayable(grabMixer);
    }

    // 存活处决趴地尾段向自然起身片段交叉混合（如 SawKneel1020 至 Salvador_3500），消除单帧硬切。
    internal void BlendSurvivorContinuationRise(AnimationClip riseClip, float blendSeconds)
    {
        if (riseClip == null)
        {
            return;
        }
        if (!nativeCombatGraph.IsValid() || !nativeCombatPlayable.IsValid())
        {
            return;
        }
        if (grabMixer.IsValid())
        {
            nativeCombatOutput.SetSourcePlayable(nativeCombatPlayable);
            nativeCombatGraph.Disconnect(grabMixer, 1);
            nativeCombatGraph.DestroySubgraph(grabMixer);
            grabMixer = default;
            grabOutgoing = default;
        }
        grabOutgoing = nativeCombatPlayable;
        grabOutgoingStart = grabOutgoing.GetTime();
        if (blendSeconds > 0.01f)
        {
            activeContinuationBlendDuration = blendSeconds;
        }
        else
        {
            activeContinuationBlendDuration = AnimationLayerFadeConfig.PairedSurvivorContinuationBlendSeconds;
        }
        nativeCombatPlayable = CreateCombatPlayable(riseClip);
        grabMixer = AnimationMixerPlayable.Create(nativeCombatGraph, 2);
        nativeCombatGraph.Connect(grabOutgoing, 0, grabMixer, 0);
        nativeCombatGraph.Connect(nativeCombatPlayable, 0, grabMixer, 1);
        grabMixer.SetInputWeight(0, 1f);
        grabMixer.SetInputWeight(1, 0f);
        nativeCombatOutput.SetSourcePlayable(grabMixer);
        nativeCombatGraph.Evaluate(0f);
    }

    private AnimationClipPlayable CreateCombatPlayable(AnimationClip clip)
    {
        var playable = AnimationClipPlayable.Create(nativeCombatGraph, clip);
        playable.SetApplyFootIK(false);
        playable.SetApplyPlayableIK(false);
        playable.SetSpeed(0d);
        return playable;
    }

    internal void PresentNativeCombat(AnimationClip clip, float time, bool releaseMiss = false, float entryBlendSeconds = 0f, float releaseEndTime = -1f)
    {
        if (clip != null && !clip.name.StartsWith("Revived_", System.StringComparison.Ordinal))
        {
            ClearRevivedGait();
        }
        if (anim == null || clip == null)
        {
            return;
        }
        bool createdGraph = false;
        bool isBlenderPresent = grabMixer.IsValid();
        bool switchingWithActiveBlender = isBlenderPresent && activeContinuationBlendDuration > 0.01f
            && nativeCombatPlayable.IsValid() && nativeCombatPlayable.GetAnimationClip() == clip;
        if (!nativeCombatGraph.IsValid() || (!switchingWithActiveBlender && nativeCombatPlayable.GetAnimationClip() != clip))
        {
            StopNativeCombat();
            nativeCombatGraph = PlayableGraph.Create("村民原版接触与倒地");
            nativeCombatGraph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
            nativeCombatPlayable = CreateCombatPlayable(clip);
            nativeCombatOutput = AnimationPlayableOutput.Create(nativeCombatGraph, "原版村民动作", anim);
            nativeCombatOutput.SetSourcePlayable(nativeCombatPlayable);
            nativeCombatOutput.SetAnimationStreamSource(AnimationStreamSource.PreviousInputs);
            nativeCombatOutput.SetSortingOrder(60);
            nativeCombatGraph.Play();
            createdGraph = true;
        }
        nativeCombatPlayable.SetTime(time);
        if (grabMixer.IsValid())
        {
            float blendDuration = MissBlendTime;
            if (activeContinuationBlendDuration > 0.01f)
            {
                blendDuration = activeContinuationBlendDuration;
            }
            float weight = Mathf.SmoothStep(0f, 1f, time / blendDuration);
            double outgoingTime = grabOutgoingStart + time;
            AnimationClip outgoingClip = grabOutgoing.GetAnimationClip();
            if (outgoingClip != null && outgoingClip.length > 0f)
            {
                outgoingTime = System.Math.Min(outgoingTime, outgoingClip.length);
            }
            grabOutgoing.SetTime(outgoingTime);
            grabMixer.SetInputWeight(0, 1f - weight);
            grabMixer.SetInputWeight(1, weight);
            if (time >= blendDuration)
            {
                nativeCombatOutput.SetSourcePlayable(nativeCombatPlayable);
                nativeCombatGraph.Disconnect(grabMixer, 1);
                nativeCombatGraph.DestroySubgraph(grabMixer);
                grabMixer = default;
                grabOutgoing = default;
                activeContinuationBlendDuration = 0f;
            }
        }
        float releaseWeight = 1f;
        if (releaseMiss)
        {
            float effectiveEndTime = clip.length;
            if (releaseEndTime > 0f && releaseEndTime < effectiveEndTime)
            {
                effectiveEndTime = releaseEndTime;
            }
            releaseWeight = Mathf.SmoothStep(0f, 1f, (effectiveEndTime - time) / MissBlendTime);
        }

        float entryWeight = 1f;
        if (entryBlendSeconds > 0f && time < entryBlendSeconds)
        {
            entryWeight = Mathf.SmoothStep(0f, 1f, time / entryBlendSeconds);
        }

        float outputWeight = releaseWeight * entryWeight;
        nativeCombatOutput.SetWeight(outputWeight);
        if (createdGraph)
        {
            // 新建图或切换续播片段时立即求值当前帧姿势，防止配对退场与起身交接之间露出 1 帧底层站立动画。
            nativeCombatGraph.Evaluate(0f);
        }
    }

    internal void StopNativeCombat()
    {
        if (nativeCombatGraph.IsValid())
        {
            nativeCombatGraph.Destroy();
        }
    }
}
