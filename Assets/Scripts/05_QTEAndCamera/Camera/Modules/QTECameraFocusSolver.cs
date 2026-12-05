using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Splines;

/// <summary>
/// 配对动作镜头焦点计算与路径阻挡修正求解器。
/// 独占焦点平滑速度与环境探针缓冲区，按配置模式计算双方焦点并评估轨道遮挡分值；
/// 镜头接管、平滑恢复和会话身份继续留在 QTECameraPresenter 中。
/// </summary>
internal sealed class QTECameraFocusSolver
{
    private readonly Collider[] overlapBuffer = new Collider[32];
    private readonly RaycastHit[] raycastBuffer = new RaycastHit[32];
    private Vector3 focusVelocity;

    internal void Reset()
    {
        focusVelocity = Vector3.zero;
    }

    internal static Transform SelectLowerLeg(
        QTECameraProfile profile,
        Transform currentSelected,
        Transform leftLowerLeg,
        Transform rightLowerLeg,
        Transform enemyHead,
        Transform enemyRoot)
    {
        if (currentSelected != null || profile == null || !profile.preferClosestLowerLeg)
        {
            if (currentSelected != null)
            {
                return currentSelected;
            }

            if (leftLowerLeg != null)
            {
                return leftLowerLeg;
            }

            return rightLowerLeg;
        }

        if (leftLowerLeg != null && rightLowerLeg != null)
        {
            Vector3 enemyPosition;
            if (enemyHead != null)
            {
                enemyPosition = enemyHead.position;
            }
            else if (enemyRoot != null)
            {
                enemyPosition = enemyRoot.position;
            }
            else
            {
                enemyPosition = Vector3.zero;
            }

            if (Vector3.SqrMagnitude(leftLowerLeg.position - enemyPosition) <= Vector3.SqrMagnitude(rightLowerLeg.position - enemyPosition))
            {
                return leftLowerLeg;
            }

            return rightLowerLeg;
        }

        if (leftLowerLeg != null)
        {
            return leftLowerLeg;
        }

        return rightLowerLeg;
    }

    internal static Vector3 ResolveDesiredFocus(
        QTECameraProfile profile,
        Transform pairRoot,
        Transform playerRoot,
        Transform enemyRoot,
        Transform playerUpperChest,
        Transform playerHips,
        Transform playerNeck,
        Transform playerHead,
        Transform playerLeftUpperLeg,
        Transform playerRightUpperLeg,
        Transform selectedLowerLeg,
        Transform playerLeftLowerLeg,
        Transform enemyChest,
        Transform enemyHead,
        float biteLegSideSign,
        bool isFailureMotion,
        bool isFrontGrabFailureMotion,
        bool isHighAngleSuccessMotion)
    {
        if (profile.focusMode == QTECameraFocusMode.LegBiteInteractionCenter)
        {
            Vector3 lowerLegPosition = GetBonePosition(selectedLowerLeg, null, playerRoot, profile.lowerLegFallbackHeight);
            Vector3 enemyHeadPosition = GetBonePosition(enemyHead, enemyChest, enemyRoot, profile.lowerLegFallbackHeight);
            Vector3 legDesired = Vector3.Lerp(lowerLegPosition, enemyHeadPosition, profile.legBiteEnemyHeadWeight);
            legDesired += TransformFocusOffset(pairRoot, profile.focusOffset);
            return legDesired;
        }

        if (profile.focusMode == QTECameraFocusMode.HighLegBiteInteractionCenter)
        {
            Transform upperLeg;
            if (selectedLowerLeg == playerLeftLowerLeg)
            {
                upperLeg = playerLeftUpperLeg;
            }
            else
            {
                upperLeg = playerRightUpperLeg;
            }

            Vector3 hipsPosition = GetBonePosition(playerHips, upperLeg, playerRoot, 0.95f);
            Vector3 upperLegPosition = GetBonePosition(upperLeg, selectedLowerLeg, playerRoot, 0.72f);
            Vector3 playerThighPosition = Vector3.Lerp(hipsPosition, upperLegPosition, profile.highAngleThighBlend);
            Vector3 enemyChestPosition = GetBonePosition(enemyChest, enemyHead, enemyRoot, 0.82f);
            Vector3 enemyHeadPosition = GetBonePosition(enemyHead, enemyChest, enemyRoot, 1.05f);
            Vector3 enemyUpperBodyPosition = Vector3.Lerp(enemyChestPosition, enemyHeadPosition, 0.28f);
            Vector3 desired = Vector3.Lerp(playerThighPosition, enemyUpperBodyPosition, profile.highAngleEnemyUpperBodyWeight);
            if (isHighAngleSuccessMotion)
            {
                desired = Vector3.Lerp(desired, playerThighPosition, profile.highAngleSuccessPlayerWeight);
            }

            if (pairRoot != null)
            {
                desired += pairRoot.right * biteLegSideSign * profile.highAngleBiteLegSideOffset;
                desired += pairRoot.TransformVector(profile.focusOffset);
            }

            return desired;
        }

        if (profile.focusMode == QTECameraFocusMode.NeckBiteInteractionCenter)
        {
            Vector3 playerNeckPosition = GetBonePosition(playerNeck, playerHead, playerRoot, 1.58f);
            Vector3 enemyChestPosition = GetBonePosition(enemyChest, enemyHead, enemyRoot, 1.42f);
            Vector3 enemyHeadPosition = GetBonePosition(enemyHead, enemyChest, enemyRoot, 1.7f);
            Vector3 enemyUpperBody = Vector3.Lerp(enemyChestPosition, enemyHeadPosition, 0.72f);
            Vector3 desired = Vector3.Lerp(playerNeckPosition, enemyUpperBody, profile.rearBiteEnemyHeadWeight);
            desired += TransformFocusOffset(pairRoot, profile.focusOffset);
            if (isFailureMotion)
            {
                desired += TransformFocusOffset(pairRoot, profile.rearBiteFailureFocusOffset);
            }

            return desired;
        }

        if (profile.focusMode == QTECameraFocusMode.FrontBreakFreeInteractionCenter)
        {
            Vector3 playerChestPosition = GetBonePosition(playerUpperChest, playerNeck, playerRoot, 1.42f);
            Vector3 playerHeadPosition = GetBonePosition(playerHead, playerNeck, playerRoot, 1.68f);
            Vector3 enemyChestPosition = GetBonePosition(enemyChest, enemyHead, enemyRoot, 1.4f);
            Vector3 enemyHeadPosition = GetBonePosition(enemyHead, enemyChest, enemyRoot, 1.7f);
            Vector3 playerShoulder = Vector3.Lerp(playerChestPosition, playerHeadPosition, 0.58f);
            Vector3 enemyFace = Vector3.Lerp(enemyChestPosition, enemyHeadPosition, 0.82f);
            float enemyWeight;
            if (isFrontGrabFailureMotion)
            {
                enemyWeight = profile.frontGrabFailureEnemyWeight;
            }
            else
            {
                enemyWeight = profile.frontGrabEnemyFaceWeight;
            }

            Vector3 desired = Vector3.Lerp(playerShoulder, enemyFace, enemyWeight);
            desired += TransformFocusOffset(pairRoot, profile.focusOffset);
            if (isFrontGrabFailureMotion)
            {
                desired += TransformFocusOffset(pairRoot, profile.frontGrabFailureFocusOffset);
            }

            return desired;
        }

        Vector3 defaultPlayerChest = GetBonePosition(playerUpperChest, playerHead, playerRoot, 1.42f);
        Vector3 defaultPlayerNeck = GetBonePosition(playerNeck, playerHead, playerRoot, 1.62f);
        Vector3 defaultEnemyChest = GetBonePosition(enemyChest, enemyHead, enemyRoot, 1.4f);
        Vector3 defaultEnemyHead = GetBonePosition(enemyHead, enemyChest, enemyRoot, 1.7f);
        Vector3 playerFocus = Vector3.Lerp(defaultPlayerChest, defaultPlayerNeck, profile.playerNeckBlend);
        Vector3 enemyFocus = Vector3.Lerp(defaultEnemyChest, defaultEnemyHead, profile.enemyHeadBlend);
        Vector3 defaultDesired = Vector3.Lerp(playerFocus, enemyFocus, profile.enemyFocusWeight);
        defaultDesired += TransformFocusOffset(pairRoot, profile.focusOffset);
        return defaultDesired;
    }

    internal static Vector3 ComputeAssassinationFocus(
        Vector3 leon,
        Vector3 victim,
        Vector3 leonTorso,
        Vector3 victimTorso,
        Vector3 playerRootPosition,
        Vector3 enemyRootPosition,
        Vector3 assassinationForward,
        Vector3 right,
        float aftermathProgress,
        QTECameraProfile profile)
    {
        Vector3 upperBodyCenter = Vector3.Lerp(leon, victim, 0.5f) - Vector3.up * 0.28f;
        Vector3 aftermathCenter = (leonTorso + victimTorso) * 0.5f;
        Vector3 focus = Vector3.Lerp(upperBodyCenter, aftermathCenter, aftermathProgress);
        float floor = Mathf.Max(playerRootPosition.y, enemyRootPosition.y);
        float minimumHeight = Mathf.Lerp(profile.assassinationMinimumFocusHeight, 0.42f, aftermathProgress);
        focus.y = Mathf.Max(focus.y, floor + minimumHeight);
        focus += right * profile.focusOffset.x + Vector3.up * profile.focusOffset.y
            + assassinationForward * profile.focusOffset.z;
        return focus;
    }

    internal void ApplyFocusPosition(
        Transform focusTarget,
        Vector3 desired,
        QTECameraProfile profile,
        bool useEntryCurve,
        Vector3 entryLookPoint,
        float motionElapsed,
        float motionDuration,
        bool immediate,
        float deltaTime)
    {
        if (focusTarget == null || profile == null)
        {
            return;
        }

        if (useEntryCurve)
        {
            float normalized;
            if (motionDuration > 0f)
            {
                normalized = Mathf.Clamp01(motionElapsed / motionDuration);
            }
            else
            {
                normalized = 1f;
            }

            float curved;
            if (profile.entryCurve != null)
            {
                curved = profile.entryCurve.Evaluate(normalized);
            }
            else
            {
                curved = normalized;
            }

            desired = Vector3.Lerp(entryLookPoint, desired, curved);
        }

        if (immediate || profile.focusSmoothTime <= 0f)
        {
            focusTarget.position = desired;
            focusVelocity = Vector3.zero;
            return;
        }

        focusTarget.position = Vector3.SmoothDamp(
            focusTarget.position,
            desired,
            ref focusVelocity,
            profile.focusSmoothTime,
            Mathf.Infinity,
            deltaTime);
    }

    internal int ScorePath(
        SplineContainer path,
        QTECameraProfile profile,
        Vector3 focusPosition,
        Transform playerRoot,
        Transform enemyRoot)
    {
        if (path == null || profile == null)
        {
            return int.MaxValue;
        }

        int score = 0;
        int samples = Mathf.Max(4, profile.pathProbeSamples);
        for (int i = 0; i < samples; i++)
        {
            float t;
            if (samples <= 1)
            {
                t = 0f;
            }
            else
            {
                t = (float)i / (samples - 1);
            }

            float3 sample = path.EvaluatePosition(t);
            Vector3 cameraPosition = new Vector3(sample.x, sample.y, sample.z);
            int overlapCount = Physics.OverlapSphereNonAlloc(
                cameraPosition,
                profile.pathProbeRadius,
                overlapBuffer,
                profile.environmentMask,
                QueryTriggerInteraction.Ignore);
            for (int hitIndex = 0; hitIndex < overlapCount; hitIndex++)
            {
                if (!IsParticipantCollider(overlapBuffer[hitIndex], playerRoot, enemyRoot))
                {
                    score += 3;
                }
            }

            Vector3 toFocus = focusPosition - cameraPosition;
            float distance = toFocus.magnitude;
            if (distance <= 0.001f)
            {
                continue;
            }

            int hitCount = Physics.SphereCastNonAlloc(
                cameraPosition,
                profile.pathProbeRadius * 0.5f,
                toFocus / distance,
                raycastBuffer,
                distance,
                profile.environmentMask,
                QueryTriggerInteraction.Ignore);
            for (int hitIndex = 0; hitIndex < hitCount; hitIndex++)
            {
                if (!IsParticipantCollider(raycastBuffer[hitIndex].collider, playerRoot, enemyRoot))
                {
                    score++;
                }
            }
        }

        return score;
    }

    internal static bool IsParticipantCollider(Collider candidate, Transform playerRoot, Transform enemyRoot)
    {
        if (candidate == null)
        {
            return false;
        }

        Transform candidateTransform = candidate.transform;
        bool inPlayer = playerRoot != null && candidateTransform.IsChildOf(playerRoot);
        bool inEnemy = enemyRoot != null && candidateTransform.IsChildOf(enemyRoot);
        return inPlayer || inEnemy;
    }

    internal static Vector3 GetBonePosition(Transform preferred, Transform fallback, Transform root, float fallbackHeight)
    {
        if (preferred != null)
        {
            return preferred.position;
        }

        if (fallback != null)
        {
            return fallback.position;
        }

        if (root != null)
        {
            return root.position + Vector3.up * fallbackHeight;
        }

        return Vector3.up * fallbackHeight;
    }

    private static Vector3 TransformFocusOffset(Transform pairRoot, Vector3 offset)
    {
        if (pairRoot != null)
        {
            return pairRoot.TransformVector(offset);
        }

        return offset;
    }
}
