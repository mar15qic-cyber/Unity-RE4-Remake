using System.Collections.Generic;
using UnityEngine;

public sealed partial class EnemyCombatModule
{
    // 原版 WP5300 刀链网格的半长与横向半径，使用刀链中心挂点的武器局部坐标。
    private const float NativeSawBladeHalfLength = 0.45425f;
    private const float NativeSawBladeRadius = 0.074f;
    private static readonly int[] NativeSawAttackStateHashes =
    {
        Animator.StringToHash("Attack_RightSwing"),
        Animator.StringToHash("Attack_LeftSwing"),
        Animator.StringToHash("Attack_DoubleSwing"),
        Animator.StringToHash("Attack_FullSpinSwing")
    };

    private readonly List<AnimatorClipInfo> nativeSawClipInfoBuffer = new List<AnimatorClipInfo>(4);
    private LeonController nativeSawContactTarget;
    private float nativeSawPreviousFrame;
    private ContactCapsule nativeSawPreviousBlade;
    private ContactCapsule nativeSawPreviousBody;
    private int nativeSawFriendlyHitMask;

    private bool UsesNativeSawContact => CurrentState == VillagerState.Attack && anim != null && !anim.isHuman
        && chainsawBridge != null && chainsawBridge.chainsawDamageOrigin != null
        && chainsawBridge.chainsawDamageOrigin.name == "RE4_ChainsawBlade"
        && currentKnifeAttackMove >= 0 && currentKnifeAttackMove < NativeSawAttackStateHashes.Length;

    private void UpdateNativeSawContact()
    {
        if (IsDead || IsQTEControlled || attackFinished || Time.timeScale <= 0f)
        {
            return;
        }

        var player = Player;
        if (player == null || player.currentState == LeonState.Dead
            || !player.TryGetCurrentWorldCapsule(out var top, out var bottom, out var radius))
        {
            nativeSawContactTarget = null;
            return;
        }

        int expectedStateHash = NativeSawAttackStateHashes[currentKnifeAttackMove];
        bool useNextState = false;
        AnimatorStateInfo state = anim.GetCurrentAnimatorStateInfo(0);
        if (anim.IsInTransition(0))
        {
            AnimatorStateInfo next = anim.GetNextAnimatorStateInfo(0);
            if (next.shortNameHash == expectedStateHash)
            {
                state = next;
                useNextState = true;
            }
        }

        if (state.shortNameHash != expectedStateHash)
        {
            return;
        }

        AnimationClip activeClip = ResolveNativeSawDominantClip(useNextState);
        if (activeClip == null)
        {
            return;
        }

        NativeAnimationEventWindow[] windows = AnimationClipEventWindowUtility.GetWindows(
            activeClip,
            NativeAnimationEventNames.HitWindowBegin,
            NativeAnimationEventNames.HitWindowEnd);
        if (windows.Length == 0)
        {
            return;
        }

        float frameRate = activeClip.frameRate;
        if (frameRate <= 0f)
        {
            frameRate = 60f;
        }

        float clipTime = Mathf.Clamp01(state.normalizedTime) * activeClip.length;
        float frame = clipTime * frameRate;
        if (rearAssistSession == 0)
        {
            UpdateChainsawWarning(frame, Mathf.RoundToInt(windows[0].StartFrame));
        }

        var marker = chainsawBridge.chainsawDamageOrigin;
        var scale = marker.lossyScale;
        float bladeRadius = NativeSawBladeRadius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y));
        Vector3 bladeAxis = marker.TransformVector(Vector3.forward * NativeSawBladeHalfLength);
        bladeAxis = Vector3.ClampMagnitude(bladeAxis, Mathf.Max(0f, bladeAxis.magnitude - bladeRadius));
        var blade = new ContactCapsule(marker.position, bladeAxis, bladeRadius);
        var body = new ContactCapsule((top + bottom) * 0.5f, (top - bottom) * 0.5f, radius);
        if (nativeSawContactTarget != player || frame < nativeSawPreviousFrame)
        {
            nativeSawContactTarget = player;
            nativeSawPreviousFrame = frame;
            nativeSawPreviousBlade = blade;
            nativeSawPreviousBody = body;
        }

        for (int index = 0; index < windows.Length; index++)
        {
            NativeAnimationEventWindow window = windows[index];
            CheckNativeSawWindow(
                player,
                blade,
                body,
                frame,
                window.SegmentIndex,
                window.StartFrame,
                window.EndFrame);
            if (nativeSawPreviousFrame < window.EndFrame && frame >= window.EndFrame
                && (attackHitMask & (1 << window.SegmentIndex)) == 0
                && player.TryGetComponent<KnifeCombatModule>(out var knife) && knife.recordDiagnostics)
            {
                knife.RecordMiss(host, KnifeIncomingAttackId, window.SegmentIndex, activeClip.name, clipTime);
            }
        }

        nativeSawPreviousFrame = frame;
        nativeSawPreviousBlade = blade;
        nativeSawPreviousBody = body;
    }

    private AnimationClip ResolveNativeSawDominantClip(bool useNextState)
    {
        nativeSawClipInfoBuffer.Clear();
        if (useNextState)
        {
            anim.GetNextAnimatorClipInfo(0, nativeSawClipInfoBuffer);
        }
        else
        {
            anim.GetCurrentAnimatorClipInfo(0, nativeSawClipInfoBuffer);
        }

        AnimationClip bestClip = null;
        float bestWeight = -1f;
        for (int i = 0; i < nativeSawClipInfoBuffer.Count; i++)
        {
            AnimatorClipInfo info = nativeSawClipInfoBuffer[i];
            if (info.clip != null && info.weight > bestWeight)
            {
                bestWeight = info.weight;
                bestClip = info.clip;
            }
        }

        return bestClip;
    }

    private void CheckNativeSawWindow(LeonController player, ContactCapsule blade, ContactCapsule body,
        float frame, int hitIndex, float windowStart, float windowEnd)
    {
        int mask = 1 << hitIndex;
        float first = Mathf.Max(nativeSawPreviousFrame, windowStart);
        float last = Mathf.Min(frame, windowEnd);
        if ((attackHitMask & mask) != 0 || last < first)
        {
            return;
        }

        // 在两个实际呈现姿势之间用同一比例采样刀链与玩家胶囊，覆盖窗口内的快速挥击。
        int steps = Mathf.Max(1, Mathf.CeilToInt((last - first) * 2f));
        for (int index = 0; index <= steps; index++)
        {
            float sample = Mathf.Lerp(first, last, index / (float)steps);
            float weight = 1f;
            if (frame > nativeSawPreviousFrame)
            {
                weight = Mathf.InverseLerp(nativeSawPreviousFrame, frame, sample);
            }
            var sampledBlade = ContactCapsule.Interpolate(nativeSawPreviousBlade, blade, weight);
            if (SiegeDoorModule.ActiveDoor != null)
            {
                if (SiegeDoorModule.TryCommitNativeSawContact(sampledBlade.center, sampledBlade.OuterRadius))
                {
                    return;
                }
                continue;
            }

            var sampledBody = ContactCapsule.Interpolate(nativeSawPreviousBody, body, weight);
            if (!sampledBlade.Touches(sampledBody, out var point))
            {
                continue;
            }

            if (!HasClearLineToPlayer(false, Mathf.Max(attackHitRange + 0.5f, PlayerDistance + 0.1f)))
            {
                return;
            }
            attackHitMask |= mask;
            if (rearAssistSession > 0 || player.currentState == LeonState.QTE)
            {
                if (player.TryGetComponent<IPlayerQTEGateway>(out var rearPair))
                {
                    int assistSession = rearAssistSession;
                    if (assistSession == 0 && rearPair.IsRearHelper(host))
                    {
                        assistSession = rearPair.CurrentSessionId;
                    }
                    Vector3 impactNormal = (point - sampledBlade.center).normalized;
                    if (rearPair.CommitRearHelperHit(host, assistSession,
                        chainsawBridge.ResolveAttackDamage(attackDamage), point, impactNormal))
                    {
                        chainsawBridge.PlayChainsawHit();
                    }
                }
                return;
            }
            if (TryCommitChainsawThreatContact(player, sampledBlade.center, point))
            {
                return;
            }
            player.TakeDamageFrom(chainsawBridge.ResolveAttackDamage(attackDamage), transform.position, point, LeonHitIntensity.Medium);
            chainsawBridge.PlayChainsawHit();
            return;
        }
    }

    private readonly struct ContactCapsule
    {
        public readonly Vector3 center;
        private readonly Vector3 halfAxis;
        private readonly float radius;
        public float OuterRadius => halfAxis.magnitude + radius;

        public ContactCapsule(Vector3 center, Vector3 halfAxis, float radius)
        {
            this.center = center;
            this.halfAxis = halfAxis;
            this.radius = radius;
        }

        public static ContactCapsule Interpolate(ContactCapsule previous, ContactCapsule current, float weight)
        {
            return new ContactCapsule(Vector3.Lerp(previous.center, current.center, weight),
                Vector3.Slerp(previous.halfAxis, current.halfAxis, weight), Mathf.Lerp(previous.radius, current.radius, weight));
        }

        public bool Touches(ContactCapsule other, out Vector3 point)
        {
            const float epsilon = 0.000001f;
            Vector3 start = center - halfAxis;
            Vector3 otherStart = other.center - other.halfAxis;
            Vector3 axis = 2f * halfAxis;
            Vector3 otherAxis = 2f * other.halfAxis;
            Vector3 between = start - otherStart;
            float length = axis.sqrMagnitude;
            float otherLength = otherAxis.sqrMagnitude;
            float alignment = Vector3.Dot(axis, otherAxis);
            float projected = Vector3.Dot(axis, between);
            float otherProjected = Vector3.Dot(otherAxis, between);
            float first = 0f;
            float second = 0f;

            if (otherLength > epsilon)
            {
                float denominator = length * otherLength - alignment * alignment;
                if (denominator > epsilon)
                {
                    first = Mathf.Clamp01((alignment * otherProjected - projected * otherLength) / denominator);
                }
                second = Mathf.Clamp01((alignment * first + otherProjected) / otherLength);
            }
            if (length > epsilon)
            {
                first = Mathf.Clamp01((alignment * second - projected) / length);
                if (otherLength > epsilon)
                {
                    second = Mathf.Clamp01((alignment * first + otherProjected) / otherLength);
                }
            }

            point = start + axis * first;
            Vector3 otherPoint = otherStart + otherAxis * second;
            float reach = radius + other.radius;
            return (point - otherPoint).sqrMagnitude <= reach * reach;
        }
    }
}
