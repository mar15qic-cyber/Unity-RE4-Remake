using System;
using System.Collections.Generic;
using GameArchitecture;
using UnityEngine;
using UnityEngine.Playables;

public sealed partial class EnemyAnimationAdapter : IEnemyDedicatedAnimationChannel
{
    [Serializable]
    internal struct DedicatedStateClipBinding
    {
        public string layerName;
        public string fullStatePath;
        public AnimationClip clip;
        public AnimationCurve travelX;
        public AnimationCurve travelZ;
    }

    private sealed class DedicatedLayerTransitionTask
    {
        public int layerIndex;
        public string layerName;
        public float startWeight;
        public float targetWeight;
        public float elapsedSeconds;
        public float durationSeconds;
        public string currentStateFullPath;
        public string targetStateFullPath;
        public string activeClipName;
        public float activeClipLength;
        public float sourceClipTime;
        public AnimationCurve travelX;
        public AnimationCurve travelZ;
        public float consumedTravelTime;
        public bool inTransition;
        public ActionHandle actionHandle;
    }

    [Header("Phase 4 专用动画绑定")]
    [Tooltip("Phase 4 专用层状态与期望 Clip 绑定表，用于阻断错误控制器或跨武器错绑 Motion。")]
    [SerializeField] private List<DedicatedStateClipBinding> phaseFourStateBindings = new List<DedicatedStateClipBinding>();

    private readonly Dictionary<string, DedicatedLayerTransitionTask> dedicatedLayerTasks = new Dictionary<string, DedicatedLayerTransitionTask>(StringComparer.Ordinal);
    private bool dedicatedPlayableExitRequested;
    private float dedicatedPlayableExitElapsed;
    private float dedicatedPlayableExitDuration;

    internal void SetPhaseFourStateBindings(List<DedicatedStateClipBinding> bindings)
    {
        phaseFourStateBindings.Clear();
        if (bindings == null)
        {
            return;
        }

        for (int index = 0; index < bindings.Count; index++)
        {
            phaseFourStateBindings.Add(bindings[index]);
        }
    }

    public bool IsControllerBaselineOnly()
    {
        if (anim == null || anim.runtimeAnimatorController == null)
        {
            return true;
        }

        string controllerName = anim.runtimeAnimatorController.name;
        if (string.Equals(controllerName, "MainGanado", StringComparison.Ordinal)
            || string.Equals(controllerName, "MainGanadoMale", StringComparison.Ordinal)
            || string.Equals(controllerName, "MainGanadoArmed", StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

    public bool TrySetDedicatedFloatParameter(string parameterName, float value, out string failureReason)
    {
        if (anim == null || anim.runtimeAnimatorController == null)
        {
            failureReason = "敌人 [" + name + "] 缺少 Animator 或控制器，无法设置专用参数 [" + parameterName + "]。";
            return false;
        }

        if (IsControllerBaselineOnly())
        {
            failureReason = "敌人 [" + name + "] 仍绑定旧基线控制器 [" + anim.runtimeAnimatorController.name + "]，禁止写入 Phase 4 参数 [" + parameterName + "]。";
            return false;
        }

        if (string.IsNullOrWhiteSpace(parameterName) || !parameterName.StartsWith("P4_", StringComparison.Ordinal))
        {
            failureReason = "敌人 [" + name + "] 仅允许写入 P4_ 前缀专用参数，已阻断越权参数 [" + parameterName + "]。";
            return false;
        }

        if (!HasDedicatedFloatParameter(parameterName))
        {
            failureReason = "敌人 [" + name + "] 控制器 [" + anim.runtimeAnimatorController.name + "] 缺少浮点参数 [" + parameterName + "]。";
            return false;
        }

        anim.SetFloat(parameterName, value);
        failureReason = string.Empty;
        return true;
    }

    public bool TryReadDedicatedFloatParameter(string parameterName, out float value)
    {
        if (anim == null || anim.runtimeAnimatorController == null
            || string.IsNullOrWhiteSpace(parameterName)
            || !parameterName.StartsWith("P4_", StringComparison.Ordinal))
        {
            value = 0f;
            return false;
        }

        if (!HasDedicatedFloatParameter(parameterName))
        {
            value = 0f;
            return false;
        }

        value = anim.GetFloat(parameterName);
        return true;
    }

    public bool ValidateDedicatedBinding(
        string layerName,
        string fullStatePath,
        string expectedClipName,
        out string failureReason)
    {
        if (anim == null)
        {
            failureReason = "敌人 [" + name + "] 缺少 Animator 组件，阻止启动专用层 [" + layerName + "] 状态 [" + fullStatePath + "]。";
            return false;
        }

        if (anim.runtimeAnimatorController == null)
        {
            failureReason = "敌人 [" + name + "] Animator 未绑定控制器，阻止启动专用层 [" + layerName + "] 状态 [" + fullStatePath + "]。";
            return false;
        }

        if (IsControllerBaselineOnly())
        {
            failureReason = "敌人 [" + name + "] 仍绑定旧基线控制器 [" + anim.runtimeAnimatorController.name + "]，禁止借用旧控制器执行 Phase 4 动作 [" + fullStatePath + "]。";
            return false;
        }

        if (string.IsNullOrWhiteSpace(layerName) || string.IsNullOrWhiteSpace(fullStatePath))
        {
            failureReason = "敌人 [" + name + "] 专用层名或状态全路径为空。";
            return false;
        }

        int layerIndex = anim.GetLayerIndex(layerName);
        if (layerIndex <= 0)
        {
            failureReason = "敌人 [" + name + "] 控制器 [" + anim.runtimeAnimatorController.name + "] 缺少专用层 [" + layerName + "]（索引=" + layerIndex + "）。";
            return false;
        }

        int stateHash = Animator.StringToHash(fullStatePath);
        if (!anim.HasState(layerIndex, stateHash))
        {
            failureReason = "敌人 [" + name + "] 控制器 [" + anim.runtimeAnimatorController.name + "] 在层 [" + layerName + "] 中缺少状态 [" + fullStatePath + "]。";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(expectedClipName))
        {
            AnimationClip boundClip = FindBoundDedicatedClip(layerName, fullStatePath);
            if (boundClip != null)
            {
                if (!string.Equals(boundClip.name, expectedClipName, StringComparison.Ordinal))
                {
                    failureReason = "敌人 [" + name + "] 状态 [" + fullStatePath + "] 实际绑定 Clip [" + boundClip.name + "] 与期望 [" + expectedClipName + "] 不一致（疑似跨武器/跨虫种错绑 Motion）。";
                    return false;
                }
            }
            else if (!HasClipInController(anim.runtimeAnimatorController, expectedClipName))
            {
                failureReason = "敌人 [" + name + "] 控制器 [" + anim.runtimeAnimatorController.name + "] 不包含期望 Clip [" + expectedClipName + "]。";
                return false;
            }
        }

        failureReason = string.Empty;
        return true;
    }

    public bool TryCrossFadeDedicatedStateInFixedTime(
        string layerName,
        string fullStatePath,
        string expectedClipName,
        float fixedTransitionSeconds,
        ActionHandle actionHandle,
        out string failureReason)
    {
        if (fixedTransitionSeconds <= 0f)
        {
            failureReason = "敌人 [" + name + "] 状态 [" + fullStatePath + "] 过渡秒数无效 (" + fixedTransitionSeconds + ")，严禁零时长转换。";
            return false;
        }

        if (anim != null && !Mathf.Approximately(anim.speed, 1f) && anim.speed > 0f)
        {
            failureReason = "敌人 [" + name + "] Animator.speed=" + anim.speed + "，违反原始 1.0 倍率红线。";
            return false;
        }

        if (!ValidateDedicatedBinding(layerName, fullStatePath, expectedClipName, out failureReason))
        {
            return false;
        }

        int layerIndex = anim.GetLayerIndex(layerName);
        int stateHash = Animator.StringToHash(fullStatePath);

        // 若既有 Playables 处于激活状态，让其沿固定秒数平稳退场而不是立即销毁。
        if (nativeCombatGraph.IsValid())
        {
            dedicatedPlayableExitRequested = true;
            dedicatedPlayableExitElapsed = 0f;
            dedicatedPlayableExitDuration = fixedTransitionSeconds;
        }

        DedicatedLayerTransitionTask task;
        if (!dedicatedLayerTasks.TryGetValue(layerName, out task))
        {
            task = new DedicatedLayerTransitionTask();
            task.layerIndex = layerIndex;
            task.layerName = layerName;
            task.currentStateFullPath = string.Empty;
            dedicatedLayerTasks[layerName] = task;
        }

        string previousState = task.targetStateFullPath;
        if (string.IsNullOrEmpty(previousState))
        {
            previousState = task.currentStateFullPath;
        }

        AnimationClip targetClip = ResolveDedicatedClip(layerName, fullStatePath, expectedClipName);
        float clipLength = 0f;
        string clipName = expectedClipName;
        if (targetClip != null)
        {
            clipLength = targetClip.length;
            clipName = targetClip.name;
        }

        float currentWeight = anim.GetLayerWeight(layerIndex);
        task.layerIndex = layerIndex;
        task.startWeight = currentWeight;
        task.targetWeight = 1f;
        task.elapsedSeconds = 0f;
        task.durationSeconds = fixedTransitionSeconds;
        task.currentStateFullPath = previousState;
        task.targetStateFullPath = fullStatePath;
        task.activeClipName = clipName;
        task.activeClipLength = clipLength;
        task.sourceClipTime = 0f;
        task.consumedTravelTime = 0f;
        task.travelX = null;
        task.travelZ = null;
        foreach (DedicatedStateClipBinding binding in phaseFourStateBindings)
        {
            if (binding.layerName == layerName && binding.fullStatePath == fullStatePath)
            {
                task.travelX = binding.travelX;
                task.travelZ = binding.travelZ;
                break;
            }
        }
        task.inTransition = true;
        task.actionHandle = actionHandle;

        anim.CrossFadeInFixedTime(stateHash, fixedTransitionSeconds, layerIndex, 0f);
        anim.Update(0f);

        failureReason = string.Empty;
        return true;
    }

    public bool TryFadeDedicatedLayerWeight(
        string layerName,
        float targetWeight,
        float fixedDurationSeconds,
        ActionHandle actionHandle,
        out string failureReason)
    {
        if (anim == null || anim.runtimeAnimatorController == null)
        {
            failureReason = "敌人 [" + name + "] 缺少 Animator 或控制器。";
            return false;
        }

        if (fixedDurationSeconds <= 0f)
        {
            failureReason = "敌人 [" + name + "] 层 [" + layerName + "] 权重渐变时长必须大于 0。";
            return false;
        }

        int layerIndex = anim.GetLayerIndex(layerName);
        if (layerIndex <= 0)
        {
            failureReason = "敌人 [" + name + "] 缺少专用层 [" + layerName + "]。";
            return false;
        }

        DedicatedLayerTransitionTask task;
        if (!dedicatedLayerTasks.TryGetValue(layerName, out task))
        {
            task = new DedicatedLayerTransitionTask();
            task.layerIndex = layerIndex;
            task.layerName = layerName;
            dedicatedLayerTasks[layerName] = task;
        }

        task.layerIndex = layerIndex;
        task.startWeight = anim.GetLayerWeight(layerIndex);
        task.targetWeight = Mathf.Clamp01(targetWeight);
        task.elapsedSeconds = 0f;
        task.durationSeconds = fixedDurationSeconds;
        task.inTransition = true;
        task.actionHandle = actionHandle;

        failureReason = string.Empty;
        return true;
    }

    public bool TryReadDedicatedTelemetry(string layerName, out EnemyDedicatedLayerTelemetry telemetry)
    {
        if (anim == null || string.IsNullOrWhiteSpace(layerName))
        {
            telemetry = default;
            return false;
        }

        int layerIndex = anim.GetLayerIndex(layerName);
        if (layerIndex <= 0)
        {
            telemetry = default;
            return false;
        }

        DedicatedLayerTransitionTask task;
        dedicatedLayerTasks.TryGetValue(layerName, out task);

        float layerWeight = anim.GetLayerWeight(layerIndex);
        bool inTransition = anim.IsInTransition(layerIndex);
        string currentPath = string.Empty;
        string targetPath = string.Empty;
        string clipName = string.Empty;
        float clipLength = 0f;
        float sourceTime = 0f;
        float duration = 0f;
        long actionId = 0;
        long rentalVersion = 0;

        if (task != null)
        {
            if (task.inTransition)
            {
                inTransition = true;
            }
            currentPath = task.currentStateFullPath;
            targetPath = task.targetStateFullPath;
            clipName = task.activeClipName;
            clipLength = task.activeClipLength;
            sourceTime = task.sourceClipTime;
            duration = task.durationSeconds;
            actionId = task.actionHandle.Id;
            rentalVersion = task.actionHandle.Object.LeaseVersion;
        }

        float playableWeight = 0f;
        if (nativeCombatGraph.IsValid() && nativeCombatOutput.IsOutputValid())
        {
            playableWeight = nativeCombatOutput.GetWeight();
        }

        float effectiveSpeed = anim.speed;
        telemetry = new EnemyDedicatedLayerTelemetry(
            layerName,
            layerIndex,
            layerWeight,
            currentPath,
            targetPath,
            clipName,
            clipLength,
            sourceTime,
            effectiveSpeed,
            inTransition,
            duration,
            playableWeight,
            actionId,
            rentalVersion);
        return true;
    }

    public void ReleaseDedicatedLayer(string layerName, float fadeOutSeconds)
    {
        if (anim == null || string.IsNullOrWhiteSpace(layerName))
        {
            return;
        }

        int layerIndex = anim.GetLayerIndex(layerName);
        if (layerIndex <= 0)
        {
            return;
        }

        if (fadeOutSeconds <= 0f)
        {
            fadeOutSeconds = 0.12f;
        }

        string emptyStatePath = layerName + ".P4_Empty";
        int emptyHash = Animator.StringToHash(emptyStatePath);
        if (anim.HasState(layerIndex, emptyHash))
        {
            anim.CrossFadeInFixedTime(emptyHash, fadeOutSeconds, layerIndex, 0f);
        }

        DedicatedLayerTransitionTask task;
        if (!dedicatedLayerTasks.TryGetValue(layerName, out task))
        {
            task = new DedicatedLayerTransitionTask();
            task.layerIndex = layerIndex;
            task.layerName = layerName;
            dedicatedLayerTasks[layerName] = task;
        }

        task.layerIndex = layerIndex;
        task.startWeight = anim.GetLayerWeight(layerIndex);
        task.targetWeight = 0f;
        task.elapsedSeconds = 0f;
        task.durationSeconds = fadeOutSeconds;
        task.targetStateFullPath = emptyStatePath;
        task.inTransition = true;
    }

    private void UpdateCarryPose()
    {
        if (host == null || phaseFourStateBindings.Count == 0)
        {
            return;
        }

        bool canCarry = CurrentState == VillagerState.Idle || CurrentState == VillagerState.Patrol
            || CurrentState == VillagerState.Chase || CurrentState == VillagerState.Alert;
        canCarry = canCarry && !host.IsQTEControlled && !host.HasPendingHit && !host.IsNavigationTraversalProtected
            && !nativeCombatGraph.IsValid() && !host.IsPhaseFourPlagaActive && !host.DedicatedWeaponReleased;
        for (int index = 0; index < phaseFourStateBindings.Count; index++)
        {
            DedicatedStateClipBinding binding = phaseFourStateBindings[index];
            string layer = binding.layerName;
            if (layer != EnemyPhaseFourLayerNames.PitchforkUpper && layer != EnemyPhaseFourLayerNames.AxeUpper)
            {
                continue;
            }

            dedicatedLayerTasks.TryGetValue(layer, out var task);
            if (!canCarry)
            {
                if (task != null && task.targetWeight > 0f)
                {
                    ReleaseDedicatedLayer(layer, 0.12f);
                }

                return;
            }

            bool walking = anim.GetBool("WALK");
            bool walkPose = binding.fullStatePath.EndsWith("CarryWalk", StringComparison.Ordinal);
            if (walkPose != walking || binding.clip == null)
            {
                continue;
            }

            if (task != null && task.targetWeight > 0f && task.targetStateFullPath == binding.fullStatePath)
            {
                return;
            }

            // 持握只占用上身层，沿用当前动作凭证，不抢占攻击和配对事务。
            TryCrossFadeDedicatedStateInFixedTime(layer, binding.fullStatePath, binding.clip.name,
                0.15f, host.actionCoordinator.CurrentHandle, out _);
            return;
        }
    }

    internal void TickPhaseFourDedicatedLayers(float deltaTime)
    {
        if (anim == null || deltaTime <= 0f)
        {
            return;
        }

        if (dedicatedPlayableExitRequested)
        {
            if (nativeCombatGraph.IsValid() && nativeCombatOutput.IsOutputValid())
            {
                dedicatedPlayableExitElapsed += deltaTime;
                float t = 1f;
                if (dedicatedPlayableExitDuration > 0f)
                {
                    t = Mathf.Clamp01(dedicatedPlayableExitElapsed / dedicatedPlayableExitDuration);
                }

                float weight = Mathf.Lerp(1f, 0f, t);
                nativeCombatOutput.SetWeight(weight);
                if (t >= 1f)
                {
                    dedicatedPlayableExitRequested = false;
                    StopNativeCombat();
                }
            }
            else
            {
                dedicatedPlayableExitRequested = false;
            }
        }

        UpdateCarryPose();
        foreach (KeyValuePair<string, DedicatedLayerTransitionTask> pair in dedicatedLayerTasks)
        {
            DedicatedLayerTransitionTask task = pair.Value;
            if (task.layerIndex <= 0)
            {
                continue;
            }

            // 保持源片采样时间按 1.0 倍率随游戏时间连续推进。
            task.sourceClipTime += deltaTime;

            if (task.inTransition)
            {
                task.elapsedSeconds += deltaTime;
                float progress = 1f;
                if (task.durationSeconds > 0f)
                {
                    progress = Mathf.Clamp01(task.elapsedSeconds / task.durationSeconds);
                }

                float weightProgress = progress;
                if (task.layerName == EnemyPhaseFourLayerNames.AxeFullBody && task.targetWeight == 0f)
                {
                    weightProgress = Mathf.SmoothStep(0f, 1f, progress);
                }
                float nextWeight = Mathf.Lerp(task.startWeight, task.targetWeight, weightProgress);
                anim.SetLayerWeight(task.layerIndex, nextWeight);
                if (progress >= 1f)
                {
                    task.inTransition = false;
                    task.currentStateFullPath = task.targetStateFullPath;
                }
            }
        }
    }

    // 只取本次动作的水平增量，过渡、重播与回池不继承上一段的绝对坐标。
    internal float ReadPlagaStride(float deltaTime)
    {
        if (deltaTime <= 0f || anim == null)
        {
            return 0f;
        }
        foreach (var binding in phaseFourStateBindings)
        {
            if (binding.clip == null || binding.travelZ == null || binding.travelZ.length < 2
                || !binding.fullStatePath.EndsWith(".PlagaActiveMove", StringComparison.Ordinal))
            {
                continue;
            }
            int layer = anim.GetLayerIndex(binding.layerName);
            if (layer <= 0 || anim.GetLayerWeight(layer) <= 0f)
            {
                continue;
            }
            AnimatorStateInfo state = anim.GetCurrentAnimatorStateInfo(layer);
            if (anim.IsInTransition(layer))
            {
                state = anim.GetNextAnimatorStateInfo(layer);
            }
            if (state.fullPathHash != Animator.StringToHash(binding.fullStatePath))
            {
                return 0f;
            }
            float duration = binding.clip.length;
            float elapsed = state.normalizedTime * duration;
            float step = deltaTime * anim.speed * state.speed * state.speedMultiplier;
            float start = Mathf.Max(0f, elapsed - step);
            return SampleLoopDistance(binding.travelZ, duration, elapsed) - SampleLoopDistance(binding.travelZ, duration, start);
        }
        return 0f;
    }

    internal static float SampleLoopDistance(AnimationCurve travel, float duration, float time)
    {
        if (duration <= 0f || time <= 0f)
        {
            return 0f;
        }
        // 每轮首帧的相对位置为零，跨循环时保留上一轮已经走完的距离。
        float loops = Mathf.Floor(time / duration);
        return loops * travel.Evaluate(duration) + travel.Evaluate(time - loops * duration);
    }

    internal bool TryConsumeDedicatedTravel(out Vector3 localDelta, out float fromTime, out float toTime)
    {
        localDelta = Vector3.zero;
        fromTime = 0f;
        toTime = 0f;
        foreach (DedicatedLayerTransitionTask task in dedicatedLayerTasks.Values)
        {
            if (task.targetWeight <= 0f || task.travelZ == null || task.travelZ.length < 2
                || task.travelX == null || !task.actionHandle.Valid)
            {
                continue;
            }
            float from = task.consumedTravelTime;
            float to = Mathf.Min(task.sourceClipTime, task.activeClipLength);
            task.consumedTravelTime = to;
            if (!host.IsActionHandleValid(task.actionHandle))
            {
                continue;
            }
            if (to > from)
            {
                fromTime = from;
                toTime = to;
                localDelta.x = task.travelX.Evaluate(to) - task.travelX.Evaluate(from);
                localDelta.z = task.travelZ.Evaluate(to) - task.travelZ.Evaluate(from);
                localDelta = Vector3.ClampMagnitude(localDelta, Mathf.Min(0.16f, 4f * Time.deltaTime));
            }
            return true;
        }
        return false;
    }

    internal void ResetPhaseFourDedicatedLayers()
    {
        dedicatedPlayableExitRequested = false;
        dedicatedPlayableExitElapsed = 0f;
        dedicatedPlayableExitDuration = 0f;

        if (anim != null)
        {
            foreach (KeyValuePair<string, DedicatedLayerTransitionTask> pair in dedicatedLayerTasks)
            {
                int layerIndex = pair.Value.layerIndex;
                if (layerIndex > 0 && layerIndex < anim.layerCount)
                {
                    anim.SetLayerWeight(layerIndex, 0f);
                }
            }
        }

        dedicatedLayerTasks.Clear();
    }

    private AnimationClip FindBoundDedicatedClip(string layerName, string fullStatePath)
    {
        for (int index = 0; index < phaseFourStateBindings.Count; index++)
        {
            DedicatedStateClipBinding binding = phaseFourStateBindings[index];
            if (string.Equals(binding.layerName, layerName, StringComparison.Ordinal)
                && string.Equals(binding.fullStatePath, fullStatePath, StringComparison.Ordinal))
            {
                return binding.clip;
            }
        }

        return null;
    }

    private AnimationClip ResolveDedicatedClip(string layerName, string fullStatePath, string expectedClipName)
    {
        AnimationClip bound = FindBoundDedicatedClip(layerName, fullStatePath);
        if (bound != null)
        {
            return bound;
        }

        if (anim == null || anim.runtimeAnimatorController == null || string.IsNullOrWhiteSpace(expectedClipName))
        {
            return null;
        }

        AnimationClip[] clips = anim.runtimeAnimatorController.animationClips;
        for (int index = 0; index < clips.Length; index++)
        {
            AnimationClip candidate = clips[index];
            if (candidate != null && string.Equals(candidate.name, expectedClipName, StringComparison.Ordinal))
            {
                return candidate;
            }
        }

        return null;
    }

    private static bool HasClipInController(RuntimeAnimatorController controller, string expectedClipName)
    {
        if (controller == null || string.IsNullOrWhiteSpace(expectedClipName))
        {
            return false;
        }

        AnimationClip[] clips = controller.animationClips;
        for (int index = 0; index < clips.Length; index++)
        {
            AnimationClip candidate = clips[index];
            if (candidate != null && string.Equals(candidate.name, expectedClipName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private bool HasDedicatedFloatParameter(string parameterName)
    {
        if (anim == null || anim.runtimeAnimatorController == null)
        {
            return false;
        }

        AnimatorControllerParameter[] parameters = anim.parameters;
        if (parameters == null)
        {
            return false;
        }

        for (int index = 0; index < parameters.Length; index++)
        {
            AnimatorControllerParameter param = parameters[index];
            if (param != null
                && param.type == AnimatorControllerParameterType.Float
                && string.Equals(param.name, parameterName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
