using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

/// <summary>按已验收预览的流程求值完整姿态，由正式动画驱动器提交到角色。</summary>
public sealed class KnifePoseSampler : IDisposable
{
    private readonly GameObject model;
    private readonly Animator animator;
    private readonly KnifeCombatConfiguration configuration;
    private readonly Transform[] bones;
    private readonly Transform[] targets;
    private readonly Transform[] upperBones;
    private readonly bool[] lowerBody;
    private readonly bool[] rightArm;
    private readonly bool[] guardStance;
    private readonly Transform spine;
    private readonly Transform motionRoot;
    private readonly Transform leftFoot;
    private readonly Transform rightFoot;
    private readonly Transform targetRoot;
    private readonly Transform targetLeftFoot;
    private readonly Transform targetRightFoot;
    internal const float GuardTurnSettleDuration = .32f;
    private Pose guardTurnLeftPose;
    private Pose guardTurnRightPose;
    private bool guardTurnLeftFirst;
    private float guardTurnSettleTime = GuardTurnSettleDuration;
    private readonly Vector3[] upperPositions;
    private readonly Quaternion[] upperRotations;
    private readonly Vector3[] blendPositions;
    private readonly Quaternion[] blendRotations;
    private readonly Vector3[] presentedPositions;
    private readonly Quaternion[] presentedRotations;
    private readonly Vector3[] underlyingPositions;
    private readonly Quaternion[] underlyingRotations;
    private readonly Dictionary<string, Transform> fingerBones = new Dictionary<string, Transform>();
    private PlayableGraph graph;
    private AnimationLayerMixerPlayable layers;
    private AnimationClipPlayable mainPlayable;
    private AnimationClipPlayable walkPlayable;
    private AnimationClipPlayable idlePlayable;
    private AnimationMixerPlayable locomotionMixer;
    private AnimationClip currentClip;
    private AnimationClip currentWalk;
    private float blendDuration;
    private float blendElapsed;
    private double lastBlendTime;
    private bool hasBlend;
    private bool hasPresentedPose;
    private bool hasUnderlyingPose;
    public GameObject Model
    {
        get
        {
            return model;
        }
    }

    public Animator Animator
    {
        get
        {
            return animator;
        }
    }

    public KnifePoseSampler(KnifeCombatConfiguration configuration, Animator target)
    {
        this.configuration = configuration;
        if (configuration.poseSkeleton == null)
        {
            throw new InvalidOperationException("缺少已经验收的小刀采样骨架。");
        }

        model = UnityEngine.Object.Instantiate(configuration.poseSkeleton);
        model.name = "小刀姿态隔离求值";
        model.hideFlags = HideFlags.HideAndDontSave;
        model.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        model.transform.localScale = Vector3.one;
        animator = model.GetComponent<Animator>();
        animator.runtimeAnimatorController = null;
        animator.applyRootMotion = false;
        animator.fireEvents = false;
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        Transform hips = RequireBone(HumanBodyBones.Hips);
        bones = hips.GetComponentsInChildren<Transform>(true);
        targets = new Transform[bones.Length];
        blendPositions = new Vector3[bones.Length];
        blendRotations = new Quaternion[bones.Length];
        presentedPositions = new Vector3[bones.Length];
        presentedRotations = new Quaternion[bones.Length];
        underlyingPositions = new Vector3[bones.Length];
        underlyingRotations = new Quaternion[bones.Length];
        for (int index = 0; index < bones.Length; index++)
        {
            string path = GetPath(bones[index], model.transform);
            targets[index] = target.transform.Find(path);
            if (targets[index] == null)
            {
                throw new InvalidOperationException("正式角色缺少预览骨骼：" + path);
            }
        }

        spine = RequireBone(HumanBodyBones.Spine);
        motionRoot = hips.parent;
        leftFoot = RequireBone(HumanBodyBones.LeftFoot);
        rightFoot = RequireBone(HumanBodyBones.RightFoot);
        targetRoot = target.transform;
        targetLeftFoot = targets[Array.IndexOf(bones, leftFoot)];
        targetRightFoot = targets[Array.IndexOf(bones, rightFoot)];
        upperBones = spine.GetComponentsInChildren<Transform>(true);
        lowerBody = new bool[bones.Length];
        rightArm = new bool[bones.Length];
        guardStance = new bool[bones.Length];
        Transform leftArm = RequireBone(HumanBodyBones.LeftUpperArm);
        Transform upperArm = RequireBone(HumanBodyBones.RightUpperArm);
        for (int index = 0; index < bones.Length; index++)
        {
            lowerBody[index] = bones[index] != spine && !bones[index].IsChildOf(spine);
            bool sharedSpine = leftArm.IsChildOf(bones[index]) && upperArm.IsChildOf(bones[index]);
            guardStance[index] = lowerBody[index] || sharedSpine || bones[index] == leftArm.parent || bones[index] == upperArm.parent;
            rightArm[index] = bones[index] == upperArm || bones[index].IsChildOf(upperArm);
        }
        upperPositions = new Vector3[upperBones.Length];
        upperRotations = new Quaternion[upperBones.Length];
        foreach (Transform bone in RequireBone(HumanBodyBones.RightHand).GetComponentsInChildren<Transform>(true))
        {
            fingerBones[bone.name] = bone;
        }

        if (configuration.previewIdle != null && !configuration.previewIdle.humanMotion && !target.isHuman)
        {
            animator.avatar = target.avatar;
        }

        graph = PlayableGraph.Create("小刀完整姿态求值");
        graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
        layers = AnimationLayerMixerPlayable.Create(graph, 2);
        layers.SetInputWeight(0, 1f);
        layers.SetInputWeight(1, 0f);
        AnimationPlayableOutput output = AnimationPlayableOutput.Create(graph, "小刀采样骨架", animator);
        output.SetSourcePlayable(layers);
        graph.Play();
    }

    private Transform RequireBone(HumanBodyBones id)
    {
        Transform bone = AnimatorBoneBindings.Resolve(animator, id);
        if (bone == null)
        {
            throw new InvalidOperationException("小刀采样骨架缺少骨骼 " + id);
        }
        return bone;
    }

    private static string GetPath(Transform bone, Transform root)
    {
        string path = bone.name;
        Transform parent = bone.parent;
        while (parent != null && parent != root)
        {
            path = parent.name + "/" + path;
            parent = parent.parent;
        }

        return path;
    }

    private AnimationClipPlayable CreateClip(AnimationClip clip)
    {
        AnimationClipPlayable playable = AnimationClipPlayable.Create(graph, clip);
        playable.SetApplyFootIK(false);
        playable.SetApplyPlayableIK(false);
        playable.SetSpeed(0);
        return playable;
    }

    public void Sample(AnimationClip clip, float actionTime, int movementMode, float locomotionTime,
        float movementWeight = 1f, bool originalGrip = false, AnimationClip guardTurn = null, float guardTorsoLead = 0f)
    {
 AnimationClip walk = guardTurn;
        if (walk == null && movementMode > 0 && movementMode <= configuration.previewLocomotion.Length)
        {
            walk = configuration.previewLocomotion[movementMode - 1];
        }

        if (currentClip != clip || currentWalk != walk)
        {
            if (mainPlayable.IsValid())
            {
                int input = 0;
                if (currentWalk != null)
                {
                    input = 1;
                }

                graph.Disconnect(layers, input);
                graph.DestroyPlayable(mainPlayable);
            }

            if (locomotionMixer.IsValid())
            {
                graph.Disconnect(layers, 0);
                graph.DestroySubgraph(locomotionMixer);
                walkPlayable = default;
                idlePlayable = default;
                locomotionMixer = default;
            }

            currentClip = clip;
            currentWalk = walk;
            mainPlayable = CreateClip(clip);
            if (walk != null)
            {
                walkPlayable = CreateClip(walk);
                idlePlayable = CreateClip(configuration.previewLocomotionIdle);
                locomotionMixer = AnimationMixerPlayable.Create(graph, 2);
                graph.Connect(idlePlayable, 0, locomotionMixer, 0);
                graph.Connect(walkPlayable, 0, locomotionMixer, 1);
                graph.Connect(locomotionMixer, 0, layers, 0);
                graph.Connect(mainPlayable, 0, layers, 1);
                layers.SetInputWeight(1, 0f);
            }
            else
            {
                graph.Connect(mainPlayable, 0, layers, 0);
                layers.SetInputWeight(1, 0f);
            }
        }

        mainPlayable.SetTime(Mathf.Clamp(actionTime, 0f, clip.length));
        if (walk != null)
        {
            walkPlayable.SetTime(Mathf.Repeat(locomotionTime, walk.length));
            idlePlayable.SetTime(0f);
            float weight = Mathf.Clamp01(movementWeight);
            if (movementMode == 5)
            {
                float phase = Mathf.Repeat(locomotionTime, 3f);
                weight *= Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(phase / .35f));
                weight *= 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((phase - 1.8f) / .35f));
            }

            locomotionMixer.SetInputWeight(0, 1f - weight);
            locomotionMixer.SetInputWeight(1, weight);
            // 保留完整源动作的上身朝向，步态只决定骨盆和下身。
            clip.SampleAnimation(model, Mathf.Clamp(actionTime, 0f, clip.length));
            model.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            Vector3 guardRootPosition = motionRoot.localPosition;
            Quaternion guardRootRotation = motionRoot.localRotation;
            Quaternion spineRotation = spine.rotation;
            for (int index = 0; index < upperBones.Length; index++)
            {
                upperPositions[index] = upperBones[index].localPosition;
                upperRotations[index] = upperBones[index].localRotation;
            }

            graph.Evaluate(0f);
            graph.Evaluate(0f);
            model.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            if (guardTurn != null)
            {
                // 刚体已跟随镜头转向。保持采样根骨中立，避免转身片段再转一次。
                motionRoot.SetLocalPositionAndRotation(guardRootPosition, guardRootRotation);
            }
            for (int index = 0; index < upperBones.Length; index++)
            {
                upperBones[index].localPosition = upperPositions[index];
                upperBones[index].localRotation = upperRotations[index];
            }

            spine.rotation = Quaternion.AngleAxis(guardTorsoLead, Vector3.up) * spineRotation;
            if (clip == configuration.previewIdle && clip.humanMotion)
            {
                Transform leftFoot = RequireBone(HumanBodyBones.LeftFoot);
                Transform rightFoot = RequireBone(HumanBodyBones.RightFoot);
                float stride = Mathf.Clamp((leftFoot.position.z - rightFoot.position.z) / .65f, -1f, 1f) * weight;
                Transform leftArm = RequireBone(HumanBodyBones.LeftUpperArm);
                Transform rightArm = RequireBone(HumanBodyBones.RightUpperArm);
                leftArm.rotation = Quaternion.AngleAxis(stride * 7f, Vector3.right) * leftArm.rotation;
                rightArm.rotation = Quaternion.AngleAxis(-stride * 4f, Vector3.right) * rightArm.rotation;
            }
        }
        else
        {
            graph.Evaluate(0f);
            graph.Evaluate(0f);
        }

        model.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        if (!originalGrip)
        {
            for (int index = 0; index < configuration.fingerBoneName.Length; index++)
            {
                Transform finger;
                if (fingerBones.TryGetValue(configuration.fingerBoneName[index], out finger))
                {
                    finger.localRotation = configuration.fingerBoneRotation[index];
                }
            }
        }
    }

    internal AnimationClip LocomotionClip => currentWalk;

    internal float ReadLeftFootHeightDifference()
    {
        return leftFoot.position.y - rightFoot.position.y;
    }

    public void BeginBlend(float duration, float elapsed)
    {
        for (int index = 0; index < targets.Length; index++)
        {
            // 起点必须是上一帧真正显示的姿态，不能读取本帧已被动画器覆盖的骨架。
            if (hasPresentedPose)
            {
                blendPositions[index] = presentedPositions[index];
                blendRotations[index] = presentedRotations[index];
            }
            else
            {
                blendPositions[index] = targets[index].localPosition;
                blendRotations[index] = targets[index].localRotation;
            }
        }

        blendDuration = Mathf.Max(.001f, duration);
        blendElapsed = Mathf.Max(0, elapsed);
        lastBlendTime = Time.timeAsDouble;
        hasBlend = true;
    }

    public void Apply(float deltaTime, float lowerBodySettle = 0f, float poseWeight = 1f, bool rightArmOnly = false,
        float standingGuardRelease = -1f, bool guardTurning = false, bool guardStanding = false, bool steadySlashHips = false)
    {
        CaptureUnderlyingPose();
        float weight = 1f;
        if (hasBlend)
        {
            AdvanceBlend(deltaTime);
            weight = Mathf.SmoothStep(0, 1, Mathf.Clamp01(blendElapsed / blendDuration));
            if (weight >= 1f)
            {
                hasBlend = false;
            }
        }

        for (int index = 0; index < targets.Length; index++)
        {
            if (rightArmOnly && !rightArm[index])
            {
                continue;
            }
            if (standingGuardRelease >= 0f && guardStance[index])
            {
                // 原地松键时逐帧追随正在播放的待机，骨盆和双腿不会再回弹到按键前的旧姿态。
                Vector3 settledPosition = Vector3.Lerp(blendPositions[index], underlyingPositions[index], standingGuardRelease);
                if (steadySlashHips && index == 0)
                {
                    // 骨盆是采样树根。保留纵向起伏，避免先追随旧待机的侧移再切回待机首帧。
                    Transform parent = targets[index].parent;
                    Vector3 shift = parent.TransformVector(settledPosition - blendPositions[index]);
                    Vector3 lateral = Vector3.Project(shift, targetRoot.right);
                    settledPosition -= parent.InverseTransformVector(lateral);
                }
                targets[index].SetLocalPositionAndRotation(
                    settledPosition,
                    Quaternion.Slerp(blendRotations[index], underlyingRotations[index], standingGuardRelease));
                continue;
            }
            Vector3 position = bones[index].localPosition;
            Quaternion rotation = bones[index].localRotation;
            if (lowerBodySettle > 0f && lowerBody[index])
            {
                position = Vector3.Lerp(position, underlyingPositions[index], lowerBodySettle);
                rotation = Quaternion.Slerp(rotation, underlyingRotations[index], lowerBodySettle);
            }

            Vector3 blendedPosition = Vector3.Lerp(blendPositions[index], position, weight);
            Quaternion blendedRotation = Quaternion.Slerp(blendRotations[index], rotation, weight);
            targets[index].localPosition = Vector3.Lerp(underlyingPositions[index], blendedPosition, poseWeight);
            targets[index].localRotation = Quaternion.Slerp(underlyingRotations[index], blendedRotation, poseWeight);
        }

        if (guardTurning)
        {
            guardTurnLeftPose = new Pose(targetLeftFoot.position, targetLeftFoot.rotation);
            guardTurnRightPose = new Pose(targetRightFoot.position, targetRightFoot.rotation);
            guardTurnSettleTime = GuardTurnSettleDuration;
        }
        else if (guardStanding && guardTurnSettleTime < GuardTurnSettleDuration)
        {
            guardTurnSettleTime = Mathf.Min(guardTurnSettleTime + deltaTime, GuardTurnSettleDuration);
            float phase = guardTurnSettleTime * 2f / GuardTurnSettleDuration;
            float delay = 0f;
            if (!guardTurnLeftFirst)
            {
                delay = 1f;
            }
            SettleGuardFoot(leftFoot, targetLeftFoot, guardTurnLeftPose, Mathf.Clamp01(phase - delay));
            SettleGuardFoot(rightFoot, targetRightFoot, guardTurnRightPose, Mathf.Clamp01(phase - (1f - delay)));
        }
        else if (!guardStanding)
        {
            guardTurnSettleTime = GuardTurnSettleDuration;
        }

        CapturePresentedPose();
    }

    internal void BeginGuardTurnSettle()
    {
        // 较低的脚先留在原地承重，另一脚先迈回站姿。
        guardTurnLeftFirst = guardTurnLeftPose.position.y > guardTurnRightPose.position.y;
        guardTurnSettleTime = 0f;
        BeginBlend(GuardTurnSettleDuration, 0f);
    }

    private void SettleGuardFoot(Transform source, Transform foot, Pose from, float phase)
    {
        Vector3 end = targetRoot.TransformPoint(model.transform.InverseTransformPoint(source.position));
        Quaternion endRotation = targetRoot.rotation * Quaternion.Inverse(model.transform.rotation) * source.rotation;
        float travel = Mathf.SmoothStep(0f, 1f, phase);
        Vector3 goal = Vector3.Lerp(from.position, end, travel);
        float distance = Vector3.ProjectOnPlane(end - from.position, Vector3.up).magnitude;
        float lift = Mathf.Min(.075f, distance * .29f);
        goal += Vector3.up * (4f * travel * (1f - travel) * lift);

        Transform knee = foot.parent;
        Transform thigh = knee.parent;
        Vector3 upper = knee.position - thigh.position;
        Vector3 lower = foot.position - knee.position;
        Vector3 bendNormal = Vector3.Cross(upper, lower);
        if (bendNormal.sqrMagnitude < .000001f)
        {
            bendNormal = targetRoot.right;
        }
        float reach = upper.magnitude + lower.magnitude - .002f;
        goal = thigh.position + Vector3.ClampMagnitude(goal - thigh.position, reach);
        RootMotion.FinalIK.IKSolverTrigonometric.Solve(thigh, knee, foot, goal, bendNormal.normalized, 1f);
        foot.rotation = Quaternion.Slerp(from.rotation, endRotation, travel);
    }

    public bool ApplyExit(float deltaTime)
    {
        CaptureUnderlyingPose();
        AdvanceBlend(deltaTime);
        float weight = Mathf.SmoothStep(0, 1, Mathf.Clamp01(blendElapsed / blendDuration));
        for (int index = 0; index < targets.Length; index++)
        {
            targets[index].localPosition = Vector3.Lerp(blendPositions[index], targets[index].localPosition, weight);
            targets[index].localRotation = Quaternion.Slerp(blendRotations[index], targets[index].localRotation, weight);
        }

        CapturePresentedPose();
        if (weight >= 1f)
        {
            ReleasePresentation();
        }

        return weight < 1f;
    }

    private void CaptureUnderlyingPose()
    {
        for (int index = 0; index < targets.Length; index++)
        {
            underlyingPositions[index] = targets[index].localPosition;
            underlyingRotations[index] = targets[index].localRotation;
        }

        hasUnderlyingPose = true;
    }

    private void CapturePresentedPose()
    {
        for (int index = 0; index < targets.Length; index++)
        {
            presentedPositions[index] = targets[index].localPosition;
            presentedRotations[index] = targets[index].localRotation;
        }

        hasPresentedPose = true;
    }

    public void RestoreUnderlyingPose()
    {
        if (!hasUnderlyingPose)
        {
            return;
        }

        // 在下一次动画求值之前撤回直接写骨，防止没有曲线的骨骼留下小刀姿态。
        for (int index = 0; index < targets.Length; index++)
        {
            if (targets[index] != null)
            {
                // 固定步 Animator 已经写入新姿态时，保留它的结果。
                if (targets[index].localPosition.Equals(presentedPositions[index]))
                {
                    targets[index].localPosition = underlyingPositions[index];
                }
                if (targets[index].localRotation.Equals(presentedRotations[index]))
                {
                    targets[index].localRotation = underlyingRotations[index];
                }
            }
        }

        hasUnderlyingPose = false;
    }

    public void ReleasePresentation()
    {
        hasPresentedPose = false;
        hasUnderlyingPose = false;
        hasBlend = false;
    }

    private void AdvanceBlend(float deltaTime)
    {
        double time = Time.timeAsDouble;
        if (deltaTime > 0)
        {
            blendElapsed += Mathf.Max(0, (float)(time - lastBlendTime));
        }

        lastBlendTime = time;
    }

    public void Dispose()
    {
        RestoreUnderlyingPose();
        if (graph.IsValid())
        {
            graph.Destroy();
        }

        if (model != null)
        {
            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(model);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(model);
            }
        }
    }
}
