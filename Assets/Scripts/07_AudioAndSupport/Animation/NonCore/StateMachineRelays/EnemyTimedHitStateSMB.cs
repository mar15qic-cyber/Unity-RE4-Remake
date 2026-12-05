using UnityEngine;

/// <summary>
/// 通用定时受击状态行为。用于没有 OnHitComplete Animation Event 的受击动画。
/// 在 normalizedTime 达到 completeNormalizedTime 时调用 OnHitComplete。
/// 不修改任何 Animator 参数。
/// </summary>
public class EnemyTimedHitStateSMB : StateMachineBehaviour
{
    private VillagerController ownerController;
    private EnemyActionCoordinator actionCoordinator;
    private GameArchitecture.ActionHandle actionToken;
    [Header("通知时刻")]
    [Range(0.01f, 0.99f)]
    public float completeNormalizedTime = 0.9f;
    private bool completeSent;
    [HideInInspector] public float opportunityTimeScale = 1f;
    private float timingRecoveryNormalized;
    private bool timingLookupExhausted;
    private readonly System.Collections.Generic.List<AnimatorClipInfo> activeClipInfos = new System.Collections.Generic.List<AnimatorClipInfo>(2);
    /// <summary>实现基类的 OnStateEnter 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    /// <param name="stateInfo">中文含义：当前动画状态信息。</param>
    public override void OnStateEnter(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        global::VillagerController receiverValue1 = animator.GetComponent<VillagerController>();
        ownerController = receiverValue1;
        if (!global::System.Object.ReferenceEquals(receiverValue1, null))
        {
            actionCoordinator = receiverValue1.actionCoordinator;
        }
        else
        {
            actionCoordinator = default;
        }

        if (actionCoordinator != null)
        {
            actionToken = actionCoordinator.CurrentHandle;
        }
        else
        {
            actionToken = default;
        }

        completeSent = false;
        timingRecoveryNormalized = 0f;
        timingLookupExhausted = false;
        TryResolveTimingRecovery(animator, stateInfo, layerIndex);
        if (animator.TryGetComponent<VillagerQTEParticipant>(out var participant))
        {
            participant.SetHitWindowClock(stateInfo.fullPathHash, opportunityTimeScale);
        }
        animator.gameObject.SendMessage(EnemyAnimationMessageNames.ChainsawHitAudioEnter, SendMessageOptions.DontRequireReceiver);
    }

    /// <summary>实现基类的 OnStateUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    public override void OnStateUpdate(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        // 配对存活释放阶段可能先于 QTE 结束切入受击状态，QTE 释放前不提前吞掉完成通知。
        if (!global::System.Object.ReferenceEquals(ownerController, null) && ownerController.IsQTEControlled)
        {
            return;
        }

        if (!completeSent && timingRecoveryNormalized <= 0f && !timingLookupExhausted)
        {
            TryResolveTimingRecovery(animator, stateInfo, layerIndex);
        }

        // 已在 EnemyHitAnimationTimingConfig 显式标定受击恢复帧的片段（如电锯人 0100~0520 与 B04 弹反），
        // 直接按标定恢复时刻释放控制，避免被 0.22s 尾段下限强行拉长到 3~6 秒的站立待机尾段。
        float effectiveCompleteNormalizedTime = ComputeEffectiveCompleteNormalizedTime(
            completeNormalizedTime,
            timingRecoveryNormalized,
            stateInfo.length);
        if (!completeSent && stateInfo.normalizedTime >= effectiveCompleteNormalizedTime)
        {
            global::EnemyActionCoordinator receiverValue4 = actionCoordinator;
            bool accepted = false;
            if (!global::System.Object.ReferenceEquals(receiverValue4, null))
            {
                accepted = receiverValue4.ReceiveAnimationNotification(actionToken, "OnHitComplete");
                if (!accepted
                    && !global::System.Object.ReferenceEquals(ownerController, null)
                    && ownerController.CurrentState == VillagerState.Staggered
                    && ownerController.HasPendingHit)
                {
                    // QTE 释放后行为树首次领取 Hit 动作会刷新凭证，此时同步当前有效凭证再提交一次。
                    actionToken = receiverValue4.CurrentHandle;
                    accepted = receiverValue4.ReceiveAnimationNotification(actionToken, "OnHitComplete");
                }
            }

            if (accepted || global::System.Object.ReferenceEquals(receiverValue4, null))
            {
                completeSent = true;
            }
        }
    }

    /// <summary>实现基类的 OnStateExit 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    /// <param name="stateInfo">中文含义：当前动画状态信息。</param>
    public override void OnStateExit(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        animator.gameObject.SendMessage(EnemyAnimationMessageNames.ChainsawActionAudioExit, SendMessageOptions.DontRequireReceiver);
    }

    internal static float ComputeEffectiveCompleteNormalizedTime(float serializedComplete, float timingRecoveryNormalized, float clipLength)
    {
        if (timingRecoveryNormalized > 0f)
        {
            return Mathf.Max(serializedComplete, timingRecoveryNormalized);
        }

        const float recoveryBlendAllowanceSeconds = 0.22f;
        float resolvedClipLength = Mathf.Max(0.25f, clipLength);
        float minCompleteNormalized = Mathf.Clamp(1f - recoveryBlendAllowanceSeconds / resolvedClipLength, 0.01f, 0.96f);
        return Mathf.Max(serializedComplete, minCompleteNormalized);
    }

    private void TryResolveTimingRecovery(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        if (animator == null)
        {
            timingLookupExhausted = true;
            return;
        }

        bool readingNextClips = false;
        if (animator.IsInTransition(layerIndex) && animator.GetNextAnimatorStateInfo(layerIndex).fullPathHash == stateInfo.fullPathHash)
        {
            readingNextClips = true;
        }

        activeClipInfos.Clear();
        if (readingNextClips)
        {
            animator.GetNextAnimatorClipInfo(layerIndex, activeClipInfos);
        }
        else
        {
            animator.GetCurrentAnimatorClipInfo(layerIndex, activeClipInfos);
        }

        AnimationClip dominantClip = null;
        float bestWeight = float.NegativeInfinity;
        for (int index = 0; index < activeClipInfos.Count; index++)
        {
            AnimatorClipInfo info = activeClipInfos[index];
            if (info.clip == null)
            {
                continue;
            }

            if (info.weight > bestWeight)
            {
                bestWeight = info.weight;
                dominantClip = info.clip;
            }
        }

        if (dominantClip != null
            && EnemyHitAnimationTimingConfig.TryGetByName(dominantClip.name, out EnemyHitTimingEntry timingEntry)
            && timingEntry.totalFrames > 0
            && timingEntry.recoveryBlendFrame > 0)
        {
            timingRecoveryNormalized = Mathf.Clamp((float)timingEntry.recoveryBlendFrame / timingEntry.totalFrames, 0.01f, 0.96f);
            timingLookupExhausted = true;
            return;
        }

        // 若仍处于过渡中（下一状态片段可能尚在混合队列中），保留后续帧再查一次的机会；
        // 仅当过渡已彻底落定且当前状态即为本状态时结束查找。
        if (!animator.IsInTransition(layerIndex) && animator.GetCurrentAnimatorStateInfo(layerIndex).fullPathHash == stateInfo.fullPathHash)
        {
            timingLookupExhausted = true;
        }
    }
}
