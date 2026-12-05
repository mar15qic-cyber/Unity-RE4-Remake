using UnityEngine;

/// <summary>
/// 村庄梯子几何与入位求解器，独占梯口端点、横档步距、攀爬坐标与抬梯站位计算。
/// 不持有预约、运动凭证或通路生命周期。
/// </summary>
internal sealed class VillageLadderGeometrySolver
{
    private Vector3 foot;
    private Vector3 head;
    private Vector3 exit;
    private float approachDistance;
    private float ladderLength;
    private Vector3 outward;
    private Quaternion downRotation;
    private float raisedAngle;
    private bool isFixed;
    private bool hasWindow;
    private Vector3 windowOpeningCenter;
    private float windowOpeningHeight;

    internal Vector3 Foot => foot;
    internal Vector3 Head => head;
    internal Vector3 Exit => exit;
    internal float LadderLength => ladderLength;
    internal Vector3 Outward => outward;
    internal Quaternion DownRotation => downRotation;
    internal float RaisedAngle => raisedAngle;
    internal Quaternion Facing => Quaternion.LookRotation(-outward);

    internal int LastRung
    {
        get
        {
            if (isFixed)
            {
                return 10;
            }

            return 8;
        }
    }

    internal float RungSpacing
    {
        get
        {
            if (isFixed)
            {
                // 塔楼原版模型的横档沿世界高度每半米一格。
                return 0.50f;
            }

            return ladderLength * 0.10f;
        }
    }

    internal float FirstRung
    {
        get
        {
            if (isFixed)
            {
                return 0.423f;
            }

            return ladderLength * 0.095f;
        }
    }

    internal Vector3 RungOrigin => foot + Vector3.up * 0.06f;
    internal Vector3 ClimbAxis => (head - foot).normalized;
    internal Vector3 Across => Facing * Vector3.right;
    internal Vector3 Approach => foot + outward * Mathf.Max(0.53f, approachDistance);

    internal float TopClimbHeight
    {
        get
        {
            if (hasWindow)
            {
                return Mathf.Min(head.y - 1.35f, windowOpeningCenter.y - windowOpeningHeight * 0.5f - 0.69f);
            }

            return head.y - 1.35f;
        }
    }

    internal bool ConfigureLeaning(
        Vector3 ladderFoot,
        Vector3 ladderHead,
        Vector3 ladderExit,
        float configuredApproachDistance,
        bool windowBound,
        Vector3 openingCenter,
        float openingHeight,
        out Vector3 slope)
    {
        foot = ladderFoot;
        head = ladderHead;
        exit = ladderExit;
        approachDistance = configuredApproachDistance;
        isFixed = false;
        hasWindow = windowBound;
        windowOpeningCenter = openingCenter;
        windowOpeningHeight = openingHeight;

        slope = head - foot;
        outward = Vector3.ProjectOnPlane(-slope, Vector3.up).normalized;
        ladderLength = slope.magnitude;
        if (outward.sqrMagnitude < 0.9f || slope.y < 1.6f)
        {
            downRotation = Quaternion.identity;
            raisedAngle = 0f;
            return false;
        }

        downRotation = Quaternion.LookRotation(-Vector3.up, outward);
        raisedAngle = Vector3.SignedAngle(outward, slope.normalized, downRotation * Vector3.right);
        return true;
    }

    internal void ConfigureFixed(
        Vector3 ladderFoot,
        Vector3 ladderHead,
        Vector3 ladderExit,
        Vector3 outwardForward,
        float configuredApproachDistance)
    {
        foot = ladderFoot;
        head = ladderHead;
        exit = ladderExit;
        approachDistance = configuredApproachDistance;
        isFixed = true;
        hasWindow = false;
        windowOpeningCenter = Vector3.zero;
        windowOpeningHeight = 0f;
        outward = Vector3.ProjectOnPlane(outwardForward, Vector3.up).normalized;
        ladderLength = Vector3.Distance(foot, head);
        downRotation = Quaternion.LookRotation(-Vector3.up, outward);
        Vector3 slope = head - foot;
        raisedAngle = Vector3.SignedAngle(outward, slope.normalized, downRotation * Vector3.right);
    }

    internal Vector3 ReadPromptPosition(bool candidateRaise, bool candidateClimb, bool isWindowPushCandidate)
    {
        if (candidateRaise)
        {
            return Approach + Vector3.up * 0.40f;
        }

        if (candidateClimb)
        {
            return foot + Vector3.up * 1.05f;
        }

        if (isWindowPushCandidate && hasWindow)
        {
            return windowOpeningCenter - outward * 0.12f - Vector3.up * 0.12f;
        }

        return exit + outward * 0.25f + Vector3.up * 0.72f;
    }

    internal Vector3 ReadClimbPosition(float height)
    {
        // 斜梯在胸口高度比脚下更靠墙，按胸口的可达距离安排身体。
        float along = Mathf.Clamp01((height + 1.38f - foot.y) / (head.y - foot.y));
        float clearance = 0.36f;
        if (hasWindow)
        {
            clearance = 0.28f;
        }

        Vector3 position = Vector3.Lerp(foot, head, along) + outward * clearance;
        position.y = height;
        return position;
    }

    internal Vector3 ReadRungPosition(int rung, float across, float outwardOffset)
    {
        float distance = FirstRung + Mathf.Clamp(rung, 0, LastRung) * RungSpacing;
        return RungOrigin + ClimbAxis * distance + Across * across + outward * outwardOffset;
    }

    internal int ReadRungAtHeight(float height)
    {
        float distance = (height - RungOrigin.y) / ClimbAxis.y;
        return Mathf.Clamp(Mathf.RoundToInt((distance - FirstRung) / RungSpacing), 0, LastRung);
    }

    internal Vector3 ReadPlayerWindowPosition(Vector3 start, float phase)
    {
        // 按出梯片段的撑台、收膝和落脚阶段安排越窗。收膝前留在墙外，身体落下前越过窗台内沿。
        float cross = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.29f, 0.71f, phase));
        Vector3 position = Vector3.Lerp(start, exit, cross);
        float sillHeight = windowOpeningCenter.y - windowOpeningHeight * 0.5f;
        float liftHeight = Mathf.Min(exit.y + 0.28f, sillHeight + 0.12f);
        if (phase < 0.5f)
        {
            position.y = Mathf.Lerp(start.y, liftHeight, Mathf.SmoothStep(0f, 1f, phase * 2f));
        }
        else
        {
            position.y = Mathf.Lerp(liftHeight, exit.y, Mathf.SmoothStep(0f, 1f, phase * 2f - 1f));
        }

        float kneeClearance = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.37f, 0.46f, phase));
        kneeClearance *= 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.56f, 0.69f, phase));
        position.y += 0.09f * kneeClearance;
        return position;
    }

    internal Vector3 ReadPlayerWindowHandContact()
    {
        Vector3 sill = windowOpeningCenter - Vector3.up * (windowOpeningHeight * 0.5f - 0.035f);
        return sill + Across * 0.17f + outward * 0.17f;
    }

    internal Vector3 ComputeRaiseStanceCandidate(
        Quaternion pushStartRotation,
        bool hasAlternateClip,
        out bool useAlternateClip)
    {
        Vector3 cross = Vector3.Cross(Facing * Vector3.forward, pushStartRotation * Vector3.forward);
        float side = -1f;
        useAlternateClip = false;
        if (cross.y < -0.25f && hasAlternateClip)
        {
            useAlternateClip = true;
            side = 1f;
        }

        // 从梯框侧边抬梯，避免梯框转过腰和肩。保留动画自己的肘弯和腕部朝向。
        return Approach + downRotation * Vector3.right * (0.60f * side);
    }

    internal float ComputeRaiseGripLift(Vector3 gripWorld, float phase, float currentLiftFraction)
    {
        Vector3 hinge = downRotation * Vector3.right;
        Vector3 lever = Vector3.ProjectOnPlane(gripWorld - RungOrigin, hinge);
        float gripLift = Mathf.Clamp01(Vector3.SignedAngle(outward, lever, hinge) / raisedAngle);
        float release = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.68f, 1f, phase));
        float lift = Mathf.Lerp(gripLift, 1f, release);
        lift *= Mathf.SmoothStep(0f, 1f, phase / 0.12f);
        return Mathf.Max(currentLiftFraction, lift);
    }

    internal Quaternion ComputeLadderLiftRotation(float liftFraction)
    {
        return Quaternion.AngleAxis(raisedAngle * liftFraction, downRotation * Vector3.right) * downRotation;
    }

    internal Vector3 ComputeExitCapsuleCenter(Vector3 capsuleCenter, Vector3 capsuleLossyScale)
    {
        return exit + Facing * Vector3.Scale(capsuleCenter, capsuleLossyScale) + Vector3.up * 0.06f;
    }
}
