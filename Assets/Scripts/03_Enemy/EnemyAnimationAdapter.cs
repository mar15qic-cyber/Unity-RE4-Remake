using System;
using System.Collections;
using System.Collections.Generic;
using BehaviorDesigner.Runtime;
using Pathfinding;
using UnityEngine;

/// <summary>敌人 Animator 驱动适配器：统一同步移动步态、近战攻击、爬梯、受击硬直与弹反反弹动画参数。</summary>
[DisallowMultipleComponent]
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "敌人动画适配器")]
public sealed partial class EnemyAnimationAdapter : MonoBehaviour
{
    [Header("角色组装引用")]
    [UnityEngine.Serialization.FormerlySerializedAs("宿主")]
    [UnityEngine.InspectorName("宿主")]
    public VillagerController host;
    [SerializeField] private AnimationClip[] legacyClipSources = Array.Empty<AnimationClip>();
    [SerializeField] private AnimationClip[] legacyClipRebindings = Array.Empty<AnimationClip>();

    internal AnimationClip ResolveClipForSkeleton(Animator target, AnimationClip source)
    {
        if (source == null || target == null || target.isHuman || !source.humanMotion)
        {
            return source;
        }

        int index = Array.IndexOf(legacyClipSources, source);
        if (index < 0 || index >= legacyClipRebindings.Length)
        {
            return null;
        }
        return legacyClipRebindings[index];
    }
    private Transform bellHead;
    private Quaternion bellHeadBase;
    private Quaternion bellHeadApplied;
    private bool bellHeadAppliedLastFrame;
    private float bellHeadPitch;

    internal void ApplyBellHeadPose(bool looking, Vector3 destination)
    {
        if (bellHead == null)
        {
            if (!looking || anim == null)
            {
                return;
            }
            bellHead = AnimatorBoneBindings.Resolve(anim, HumanBodyBones.Head);
            if (bellHead == null)
            {
                return;
            }
        }
        if (bellHeadAppliedLastFrame && Quaternion.Angle(bellHead.rotation, bellHeadApplied) < .01f)
        {
            bellHead.rotation = bellHeadBase;
        }
        bellHeadAppliedLastFrame = false;

        if (!looking)
        {
            bellHeadPitch = 0f;
            return;
        }

        Vector3 direction = destination - bellHead.position;
        float pitch = Mathf.Atan2(direction.y, Vector3.ProjectOnPlane(direction, Vector3.up).magnitude) * Mathf.Rad2Deg;
        bellHeadPitch = Mathf.MoveTowards(bellHeadPitch, Mathf.Clamp(pitch, 0f, 32f), 90f * Time.deltaTime);
        bellHeadBase = bellHead.rotation;
        bellHeadApplied = Quaternion.AngleAxis(-bellHeadPitch, transform.right) * bellHeadBase;
        bellHead.rotation = bellHeadApplied;
        bellHeadAppliedLastFrame = true;
    }

    /// <summary>在捕兽夹挣扎期间按权重平移骨盆，将左脚踝对齐至夹口中心。</summary>
    internal void ApplyLegTrapPelvisPin(
        Transform pelvis,
        EnvironmentPoseOffset pelvisOffset,
        Transform leftFoot,
        Vector3 trapAnkle,
        float pinWeight)
    {
        if (pelvis == null || pelvisOffset == null || leftFoot == null)
        {
            return;
        }

        pelvisOffset.Capture();
        Vector3 delta = trapAnkle - leftFoot.position;
        pelvis.position += Vector3.ClampMagnitude(delta, 0.75f) * pinWeight;
        pelvisOffset.Commit();
    }

    private EnemyAnimationAdapter AnimationPresenter => host.animationPresenter;

    private float lastVoiceTime = float.NegativeInfinity;
    internal float ReadLastVoiceTime => lastVoiceTime;

    /// <summary>是否绕过语音冷却下一次调用。</summary>
    private bool bypassVoiceCooldownNextCall;
    /// <summary>是否读取绕过语音冷却下一次调用。</summary>
    internal bool ReadBypassVoiceCooldownNextCall => bypassVoiceCooldownNextCall;

    private AudioPlayHandle currentVoiceHandle;
    private float currentVoiceEndTime;
    private AudioEventData.VoicePriority currentVoicePriority;
    internal AudioPlayHandle ReadCurrentVoiceHandle => currentVoiceHandle;

    /// <summary>是否具有移动行为播放速率。</summary>
    private bool hasLocomotionPlaybackRate;
    /// <summary>读取是否具有移动行为播放速率。</summary>
    internal bool ReadHasLocomotionPlaybackRate => hasLocomotionPlaybackRate;

    private float locomotionPlaybackRate = 1f;
    private readonly List<AnimatorClipInfo> walkClip = new List<AnimatorClipInfo>(8);
    internal float ReadLocomotionPlaybackRate => locomotionPlaybackRate;

    private bool healthRatioParameterAvailable;
    /// <summary>是否读取生命比例参数可用。</summary>
    internal bool ReadHealthRatioParameterAvailable => healthRatioParameterAvailable;

    /// <summary>是否硬直触发器参数可用。</summary>
    private bool staggerTriggerParameterAvailable;
    /// <summary>是否读取硬直触发器参数可用。</summary>
    internal bool ReadStaggerTriggerParameterAvailable => staggerTriggerParameterAvailable;

    private float requestedStandingMoveParameter;
    /// <summary>读取请求的站立移动参数。</summary>
    internal float ReadRequestedStandingMoveParameter => requestedStandingMoveParameter;

    /// <summary>上一次站立指令指定的速度。</summary>
    private float lastStandingCommandedSpeed;
    /// <summary>读取上一次站立指令指定的速度。</summary>
    internal float ReadLastStandingCommandedSpeed => lastStandingCommandedSpeed;

    /// <summary>是否此前具有站立移动意图。</summary>
    private bool hadStandingMoveIntent;
    /// <summary>是否读取此前具有站立移动意图。</summary>
    internal bool ReadHadStandingMoveIntent => hadStandingMoveIntent;

    private bool standingLocomotionVisible;
    /// <summary>读取站立移动行为是否可见。</summary>
    internal bool ReadStandingLocomotionVisible => standingLocomotionVisible;

    private float locomotionBlockedDuration;
    /// <summary>读取移动行为阻挡持续时间。</summary>
    internal float ReadLocomotionBlockedDuration => locomotionBlockedDuration;

    /// <summary>移动行为移动中持续时间。</summary>
    private float locomotionMovingDuration;
    /// <summary>读取移动行为移动中持续时间。</summary>
    internal float ReadLocomotionMovingDuration => locomotionMovingDuration;

    private float standingMoveIntentStartedTime = float.NegativeInfinity;
    /// <summary>读取站立移动意图开始时间。</summary>
    internal float ReadStandingMoveIntentStartedTime => standingMoveIntentStartedTime;
    private EnemyMovementMode CurrentMovementMode => host.ArchitectureReadCurrentMovementMode;
    private VillagerState CurrentState => host.ArchitectureReadCurrentState;
    private static int HashATK => VillagerController.ArchitectureReadHashATK;
    /// <summary>爬行待机路径的哈希编号。</summary>
    private static int HashCrawlIdlePath => VillagerController.ArchitectureReadHashCrawlIdlePath;
    /// <summary>爬行待机状态的哈希编号。</summary>
    private static int HashCrawlIdleState => VillagerController.ArchitectureReadHashCrawlIdleState;
    /// <summary>爬行子级状态路径的哈希编号。</summary>
    private static int HashCrawlSubStatePath => VillagerController.ArchitectureReadHashCrawlSubStatePath;
    private static int HashDIE => VillagerController.ArchitectureReadHashDIE;
    private static int HashHIT => VillagerController.ArchitectureReadHashHIT;
    private static int HashHealthRatio => VillagerController.ArchitectureReadHashHealthRatio;
    private static int HashHitTrigger => VillagerController.ArchitectureReadHashHitTrigger;
    /// <summary>移动行为播放速率的哈希编号。</summary>
    private static int HashLocomotionPlaybackRate => VillagerController.ArchitectureReadHashLocomotionPlaybackRate;
    private static int HashMoveSpeed => VillagerController.ArchitectureReadHashMoveSpeed;
    private static int HashMoveX => VillagerController.ArchitectureReadHashMoveX;
    private static int HashMoveY => VillagerController.ArchitectureReadHashMoveY;
    private static int HashStaggerTrigger => VillagerController.ArchitectureReadHashStaggerTrigger;
    private static int HashWALK => VillagerController.ArchitectureReadHashWALK;
    private float actualHorizontalMovementSpeed => host.ArchitectureReadActualHorizontalMovementSpeed;
    private float actualMovementSpeedResponse => host.actualMovementSpeedResponse;
    private PathAgent agent => host.ArchitectureReadAgent;
    private Animator anim => host.ArchitectureReadAnim;
    private EnemyContext ctx => host.ArchitectureReadCtx;
    private float currentHealth => host.currentHealth;
    /// <summary>保持站立移动行为期间是否受阻。</summary>
    private bool keepStandingLocomotionWhileBlocked => host.keepStandingLocomotionWhileBlocked;
    /// <summary>上一次稳定爬行移动方向。</summary>
    private Vector3 lastStableCrawlMoveDirection => host.ArchitectureReadLastStableCrawlMoveDirection;
    /// <summary>上一次稳定站立移动方向。</summary>
    private Vector3 lastStableStandingMoveDirection => host.ArchitectureReadLastStableStandingMoveDirection;
    private float locomotionRestartSpeed => host.locomotionRestartSpeed;
    /// <summary>移动行为起始确认持续时间。</summary>
    private float locomotionStartConfirmationDuration => host.locomotionStartConfirmationDuration;
    /// <summary>移动行为停止确认持续时间。</summary>
    private float locomotionStopConfirmationDuration => host.locomotionStopConfirmationDuration;
    private float locomotionStopSpeed => host.locomotionStopSpeed;
    private float maxHealth => host.maxHealth;
    /// <summary>移动动画起始宽限持续时间。</summary>
    private float movementAnimationStartGraceDuration => host.movementAnimationStartGraceDuration;
    private float movementBlendSpeed => host.movementBlendSpeed;
    private float movementDirectionBlendTime => host.movementDirectionBlendTime;
    /// <summary>是否使用站立动画速度用于路径。</summary>
    private bool useStandingAnimationSpeedForPath => host.useStandingAnimationSpeedForPath;
    private float voiceMinInterval => host.voiceMinInterval;
    private ZombieAudioProfile voiceProfile => host.voiceProfile;

    private float GetTargetMoveSpeed()
    {
        return host.ArchitectureInvokeGetTargetMoveSpeed();
    }

    private bool HasCrawlMovementDirection()
    {
        return host.ArchitectureInvokeHasCrawlMovementDirection();
    }

    private Vector3 ResolveStandingPathDirectionForCurrentFrame()
    {
        return host.ArchitectureInvokeResolveStandingPathDirectionForCurrentFrame();
    }

    internal void UpdateAnimator()
    {
        if (anim == null)
        {
            return;
        }

        if (CurrentState == VillagerState.Staggered || CurrentState == VillagerState.Dead)
        {
            ClearNativeTurnState(false);
            requestedStandingMoveParameter = 0f;
            lastStandingCommandedSpeed = 0f;
            hadStandingMoveIntent = false;
            standingLocomotionVisible = false;
            locomotionBlockedDuration = 0f;
            locomotionMovingDuration = 0f;
            anim.SetFloat(HashMoveSpeed, 0f);
            anim.SetFloat(HashMoveX, 0f);
            anim.SetFloat(HashMoveY, 0f);
            anim.SetBool(HashWALK, false);
            return;
        }

        if (CurrentState == VillagerState.Crawl)
        {
            ClearNativeTurnState(false);
            requestedStandingMoveParameter = 0f;
            lastStandingCommandedSpeed = 0f;
            hadStandingMoveIntent = false;
            standingLocomotionVisible = false;
            locomotionBlockedDuration = 0f;
            locomotionMovingDuration = 0f;
            if (agent == null || !agent.enabled)
            {
                return;
            }

            float crawlMoveSpeed;
            if (HasCrawlMovementDirection())
            {
                crawlMoveSpeed = ctx.CrawlSpeed;
            }
            else
            {
                crawlMoveSpeed = 0f;
            }

            anim.SetFloat(HashMoveSpeed, crawlMoveSpeed);
            agent.speed = ctx.CrawlSpeed;
            Vector3 crawlAnimDirection = lastStableCrawlMoveDirection;
            if (crawlAnimDirection.sqrMagnitude <= 0.0001f && agent != null && agent.enabled && !agent.isStopped && agent.desiredDirection.sqrMagnitude > 0.0001f)
            {
                crawlAnimDirection = agent.desiredDirection;
            }

            if (crawlAnimDirection.sqrMagnitude > 0.0001f)
            {
                Vector3 localDir = transform.InverseTransformDirection(crawlAnimDirection.normalized);
                SetMovementDirection(localDir.x, localDir.z);
            }

            return;
        }

        if (agent == null || !agent.enabled)
        {
            return;
        }

        Vector3 moveDirection;
        if (CurrentMovementMode == EnemyMovementMode.StandingPathRootMotion)
        {
            moveDirection = ResolveStandingPathDirectionForCurrentFrame();
        }
        else
        {
            moveDirection = lastStableStandingMoveDirection;
        }

        bool hasMoveIntent = CurrentMovementMode == EnemyMovementMode.StandingPathRootMotion && !agent.isStopped && moveDirection.sqrMagnitude > 0.0001f;
        Vector3 lv = transform.InverseTransformDirection(moveDirection);
        try
        {
            float requestedTargetMoveSpeed;
            if (hasMoveIntent)
            {
                requestedTargetMoveSpeed = ctx.ClampStandingMoveParameter(GetTargetMoveSpeed());
            }
            else
            {
                requestedTargetMoveSpeed = 0f;
            }

            requestedStandingMoveParameter = Mathf.MoveTowards(requestedStandingMoveParameter, requestedTargetMoveSpeed, movementBlendSpeed * Time.deltaTime);
            float commandedSpeed = host.CalculateStandingAdvanceSpeed(requestedStandingMoveParameter);
            if (hasMoveIntent && !hadStandingMoveIntent)
            {
                standingMoveIntentStartedTime = Time.time;
                standingLocomotionVisible = true;
                locomotionBlockedDuration = 0f;
                locomotionMovingDuration = 0f;
            }

            hadStandingMoveIntent = hasMoveIntent;
            if (hasNativeGaitPace)
            {
                standingLocomotionVisible = hasMoveIntent;
            }
            else
            {
                UpdateStandingLocomotionVisibility(hasMoveIntent);
            }
            float actualTargetMoveSpeed;
            if (standingLocomotionVisible)
            {
                actualTargetMoveSpeed = requestedStandingMoveParameter;
            }
            else
            {
                actualTargetMoveSpeed = 0f;
            }

            float currentMoveSpeed = anim.GetFloat(HashMoveSpeed);
            float newMoveSpeed = Mathf.MoveTowards(currentMoveSpeed, actualTargetMoveSpeed, movementBlendSpeed * Time.deltaTime);
            anim.SetFloat(HashMoveSpeed, newMoveSpeed);
            agent.speed = commandedSpeed;
            lastStandingCommandedSpeed = commandedSpeed;
            anim.SetBool(HashWALK, newMoveSpeed > 0.02f);
            SetMovementDirection(lv.x, lv.z);
        }
        catch
        {
        }
    }

    internal void UpdateStandingLocomotionVisibility(bool hasMoveIntent)
    {
        if (!hasMoveIntent)
        {
            standingLocomotionVisible = false;
            locomotionBlockedDuration = 0f;
            locomotionMovingDuration = 0f;
            return;
        }

        // 追击方向仍然有效时，碰撞只表示当前帧不能前进，不能再反向
        // 关闭走路动画。旧逻辑会先因碰撞停掉动画，再因动画没有根位移
        // 停掉代码推进，表现为敌人一抽一抽或原地搜寻。
        if (keepStandingLocomotionWhileBlocked)
        {
            standingLocomotionVisible = true;
            locomotionBlockedDuration = 0f;
            locomotionMovingDuration = 0f;
            return;
        }

        bool insideStartGrace = Time.time - standingMoveIntentStartedTime <= Mathf.Max(0f, movementAnimationStartGraceDuration);
        if (insideStartGrace || lastStandingCommandedSpeed <= 0.01f)
        {
            standingLocomotionVisible = true;
            locomotionBlockedDuration = 0f;
            locomotionMovingDuration = 0f;
            return;
        }

        if (standingLocomotionVisible)
        {
            if (actualHorizontalMovementSpeed > Mathf.Max(0f, locomotionStopSpeed))
            {
                locomotionBlockedDuration = 0f;
                return;
            }

            locomotionBlockedDuration += Time.deltaTime;
            if (locomotionBlockedDuration >= Mathf.Max(0.05f, locomotionStopConfirmationDuration))
            {
                standingLocomotionVisible = false;
                locomotionBlockedDuration = 0f;
                locomotionMovingDuration = 0f;
            }

            return;
        }

        float restartSpeed = Mathf.Max(locomotionStopSpeed + 0.01f, locomotionRestartSpeed);
        if (actualHorizontalMovementSpeed < restartSpeed)
        {
            locomotionMovingDuration = 0f;
            return;
        }

        locomotionMovingDuration += Time.deltaTime;
        if (locomotionMovingDuration >= Mathf.Max(0.05f, locomotionStartConfirmationDuration))
        {
            standingLocomotionVisible = true;
            locomotionBlockedDuration = 0f;
            locomotionMovingDuration = 0f;
        }
    }

    internal void SetMovementDirection(float moveX, float moveY)
    {
        if (movementDirectionBlendTime <= 0f)
        {
            anim.SetFloat(HashMoveX, moveX);
            anim.SetFloat(HashMoveY, moveY);
            return;
        }

        anim.SetFloat(HashMoveX, moveX, movementDirectionBlendTime, Time.deltaTime);
        anim.SetFloat(HashMoveY, moveY, movementDirectionBlendTime, Time.deltaTime);
    }

    internal void UpdateHealthAnimationParameter()
    {
        if (anim == null || !healthRatioParameterAvailable)
        {
            return;
        }

        float healthRatio;
        if (maxHealth > 0f)
        {
            healthRatio = Mathf.Clamp01(currentHealth / maxHealth);
        }
        else
        {
            healthRatio = 0f;
        }

        anim.SetFloat(HashHealthRatio, healthRatio);
    }

    internal void PlayCrawlIdleImmediately()
    {
        if (anim == null)
        {
            return;
        }

        int stateHash = 0;
        if (anim.HasState(0, HashCrawlIdlePath))
        {
            stateHash = HashCrawlIdlePath;
        }
        else if (anim.HasState(0, HashCrawlSubStatePath))
        {
            stateHash = HashCrawlSubStatePath;
        }
        else if (anim.HasState(0, HashCrawlIdleState))
        {
            stateHash = HashCrawlIdleState;
        }

        if (stateHash == 0)
        {
            return;
        }

        anim.Play(stateHash, 0, 0f);
        anim.Update(0f);
    }

    internal void ApplyDeathAnimatorParameters()
    {
        if (anim == null)
        {
            return;
        }

        anim.SetBool(HashHIT, false);
        anim.SetBool(HashATK, false);
        anim.SetBool(HashDIE, true);
        anim.ResetTrigger(HashHitTrigger);
        if (staggerTriggerParameterAvailable)
        {
            anim.ResetTrigger(HashStaggerTrigger);
        }
    }

    private string reactionBank;
    private int voiceRental;

    internal void BeginVoiceRental()
    {
        reactionBank = null;
        voiceRental++;
    }

    private string ResolveReactionBank()
    {
        if (host.IsPhaseFourPlagaActive)
        {
            if (host.HasActiveJaws)
            {
                return "Che3";
            }
            return null;
        }
        if (host.missionEnemyType == MissionEnemyType.Sawman)
        {
            return "Saw";
        }
        if (string.IsNullOrEmpty(reactionBank) && voiceProfile != null)
        {
            string[] banks = voiceProfile.reactionBanks;
            if (banks != null && banks.Length > 0)
            {
                uint identity = unchecked((uint)host.GetInstanceID() * 2654435761u);
                uint choice = (identity >> 12) + unchecked((uint)voiceRental);
                reactionBank = banks[choice % (uint)banks.Length];
            }
        }
        return reactionBank;
    }

    internal void PlayDamageVoice(HitboxType part, string intensity)
    {
        ZombieVoiceType fallback = ZombieVoiceType.Hurt;
        if (part == HitboxType.Head)
        {
            fallback = ZombieVoiceType.Headshot;
        }
        else if (part == HitboxType.LeftArm || part == HitboxType.RightArm ||
                 part == HitboxType.LeftLeg || part == HitboxType.RightLeg)
        {
            fallback = ZombieVoiceType.LimbHit;
        }
        if (host.IsPhaseFourPlagaActive && intensity == "Light")
        {
            return;
        }
        PlaySelectedVoice(fallback, intensity);
    }

    internal void PlayVoice(ZombieVoiceType voiceType)
    {
        string suffix = null;
        if (voiceType == ZombieVoiceType.Death)
        {
            suffix = "Death";
        }
        else if (voiceType == ZombieVoiceType.Attack)
        {
            suffix = "Attack";
        }
        else if (voiceType == ZombieVoiceType.Detection)
        {
            suffix = "Detection";
        }
        PlaySelectedVoice(voiceType, suffix);
    }

    private void PlaySelectedVoice(ZombieVoiceType voiceType, string suffix)
    {
        if (host == null || !AudioManager.HasInstance)
        {
            return;
        }
        string bank = ResolveReactionBank();
        AudioEventData eventData = null;
        if (!string.IsNullOrEmpty(bank) && !string.IsNullOrEmpty(suffix))
        {
            eventData = AudioManager.Instance.FindContactEvent(bank + suffix);
        }
        if (eventData == null && voiceProfile != null && !host.IsPhaseFourPlagaActive)
        {
            eventData = voiceProfile.GetEvent(voiceType);
        }
        if (eventData == null)
        {
            return;
        }

        bool isCritical = voiceType == ZombieVoiceType.Death;
        bool bypassCooldownOnce = bypassVoiceCooldownNextCall;
        bypassVoiceCooldownNextCall = false;
        bool voicePlaying = currentVoiceHandle.IsValid && Time.time < currentVoiceEndTime;
        bool overridesPriority = voicePlaying && eventData.voicePriority > currentVoicePriority;
        bool pain = voiceType == ZombieVoiceType.Headshot || voiceType == ZombieVoiceType.LimbHit || voiceType == ZombieVoiceType.Hurt;
        if (pain && voicePlaying && !overridesPriority && !bypassCooldownOnce)
        {
            return;
        }
        if (!isCritical && !bypassCooldownOnce && !overridesPriority)
        {
            if (Time.time - lastVoiceTime < voiceMinInterval || (voicePlaying && eventData.voicePriority < currentVoicePriority))
            {
                return;
            }
        }

        AudioManager audio = AudioManager.Instance;
        if (audio == null)
        {
            return;
        }

        AudioPlayHandle handle = audio.Play3D(eventData, transform.position);
        if (handle.IsValid)
        {
            if (currentVoiceHandle.IsValid)
            {
                audio.Stop(currentVoiceHandle);
            }

            currentVoiceHandle = handle;
            currentVoicePriority = eventData.voicePriority;
            currentVoiceEndTime = Time.time + handle.source.clip.length / Mathf.Max(0.01f, Mathf.Abs(handle.source.pitch));
            lastVoiceTime = Time.time;
        }
    }

    internal void ReleaseVoice()
    {
        if (currentVoiceHandle.IsValid && AudioManager.Instance != null)
        {
            AudioManager.Instance.Stop(currentVoiceHandle);
        }

        currentVoiceHandle = default;
        currentVoiceEndTime = 0f;
        lastVoiceTime = float.NegativeInfinity;
        bypassVoiceCooldownNextCall = false;
    }

    internal void UpdateLocomotionPlaybackRate(Vector3 movementStartPosition)
    {
        if (!hasLocomotionPlaybackRate || anim == null)
        {
            return;
        }

        if (host.UsesNativeStandingStride)
        {
            locomotionPlaybackRate = 1f;
            anim.SetFloat(HashLocomotionPlaybackRate, locomotionPlaybackRate);
            return;
        }

        float moveParameter = anim.GetFloat(HashMoveSpeed);
        if (CurrentMovementMode != EnemyMovementMode.StandingPathRootMotion || moveParameter <= 0.02f)
        {
            locomotionPlaybackRate = 1f;
        }
        else
        {
            // 使用本帧经过碰撞、避让和转向限速后的真实位移同步脚步。
            // 参数只绑定移动状态，攻击、翻窗和配对动作保持原有播放节奏。
            Vector3 displacement = transform.position - movementStartPosition;
            displacement.y = 0f;
            float actualSpeed = displacement.magnitude / Mathf.Max(Time.deltaTime, 0.0001f);
            float strideSpeed = ctx.MoveSpeedToAgentSpeed(moveParameter);
            // 代码推进的村民完全受阻时暂停脚步，避免最低倍率继续原地踏动。
            // 动画根运动推进仍保留起步倍率，防止动画与位移互相等待。
            float multiplierMaximum = 1.15f;
            if (host.ArchitectureReadChainsawBridge && anim.GetCurrentAnimatorStateInfo(0).IsName("Base Layer.Locomotion"))
            {
                // 电锯慢走的原始步幅比村民短，按当前混合片段的水平根速度换算实际步频。
                anim.GetCurrentAnimatorClipInfo(0, walkClip);
                float clipSpeed = 0f;
                foreach (var clipValue in walkClip)
                {
                    var speed = clipValue.clip.averageSpeed;
                    clipSpeed += clipValue.weight * Mathf.Sqrt(speed.x * speed.x + speed.z * speed.z);
                }

                if (clipSpeed > .1f)
                {
                    strideSpeed = clipSpeed;
                }

                multiplierMaximum = 2.5f;
            }

            float minimumRate;
            if (useStandingAnimationSpeedForPath)
            {
                minimumRate = 0.1f;
            }
            else
            {
                minimumRate = 0f;
            }

            float targetRate = Mathf.Clamp(actualSpeed / Mathf.Max(0.01f, strideSpeed), minimumRate, multiplierMaximum);
            if (!useStandingAnimationSpeedForPath && actualSpeed <= locomotionStopSpeed)
            {
                locomotionPlaybackRate = 0f;
            }
            else
            {
                // 计算前缓存的左侧实际移动速度响应。
                float leftOperand10 = actualMovementSpeedResponse;
                // 分支选出的2f。
                float selectedValue9;
                if (targetRate < locomotionPlaybackRate)
                {
                    selectedValue9 = 2f;
                }
                else
                {
                    selectedValue9 = 1f;
                }

                float response = leftOperand10 * (selectedValue9);
                locomotionPlaybackRate = Mathf.Lerp(locomotionPlaybackRate, targetRate, 1f - Mathf.Exp(-response * Time.deltaTime));
            }
        }

        anim.SetFloat(HashLocomotionPlaybackRate, locomotionPlaybackRate);
    }

    internal void AllowLowerOnceVoiceBypassCooldown()
    {
        bypassVoiceCooldownNextCall = true;
    }

    internal void ResetMovementPresentationCache()
    {
        requestedStandingMoveParameter = 0f;
        lastStandingCommandedSpeed = 0f;
        hadStandingMoveIntent = false;
        standingLocomotionVisible = false;
        locomotionBlockedDuration = 0f;
        locomotionMovingDuration = 0f;
    }

    internal void InitializeAnimationParameter()
    {
        if (anim == null)
        {
            return;
        }

        anim.applyRootMotion = host.useRootMotion;
        foreach (AnimatorControllerParameter parameter in anim.parameters)
        {
            if (parameter.nameHash == HashNativeGaitPace && parameter.type == AnimatorControllerParameterType.Float)
            {
                hasNativeGaitPace = true;
            }

            if (parameter.nameHash == HashLocomotionPlaybackRate && parameter.type == AnimatorControllerParameterType.Float)
            {
                hasLocomotionPlaybackRate = true;
            }

            if (parameter.name == "HealthRatio" && parameter.type == AnimatorControllerParameterType.Float)
            {
                healthRatioParameterAvailable = true;
            }

            if (parameter.name == "StaggerTrigger" && parameter.type == AnimatorControllerParameterType.Trigger)
            {
                staggerTriggerParameterAvailable = true;
            }
        }
    }

    // 所有敌人动画写入统一经过此处，调用方只提交表现参数。
    internal void SetBoolean(int parameter, bool value)
    {
        if (anim != null)
        {
            anim.SetBool(parameter, value);
        }
    }

    internal void SetIntegerValue(int parameter, int value)
    {
        if (anim != null)
        {
            anim.SetInteger(parameter, value);
        }
    }

    internal void SetFloatValue(int parameter, float value)
    {
        if (anim != null)
        {
            anim.SetFloat(parameter, value);
        }
    }

    internal void SetFloatValue(int parameter, float value, float smoothing, float duration)
    {
        if (anim != null)
        {
            anim.SetFloat(parameter, value, smoothing, duration);
        }
    }

    internal void TriggerPresentation(int parameter)
    {
        if (anim != null)
        {
            anim.SetTrigger(parameter);
        }
    }

    internal void ClearTrigger(int parameter)
    {
        if (anim != null)
        {
            anim.ResetTrigger(parameter);
        }
    }

    internal void SetLayerWeightValue(int layer, float weight)
    {
        if (anim != null)
        {
            anim.SetLayerWeight(layer, weight);
        }
    }

    internal void PlayState(int state, int layer, float progress)
    {
        if (anim != null)
        {
            anim.Play(state, layer, progress);
        }
    }

    internal void SetPlaySpeed(float speedValue)
    {
        if (anim != null)
        {
            anim.speed = speedValue;
        }
    }

    internal void SetRootMotion(bool enable)
    {
        if (anim != null)
        {
            anim.applyRootMotion = enable;
        }
    }

    internal void SetEnable(bool enable)
    {
        if (anim != null)
        {
            anim.enabled = enable;
        }
    }

    /// <summary>供对象池回收时清理语音、步态及原生播控残留状态。</summary>
    internal void ResetForPool()
    {
        reactionBank = null;
        lastVoiceTime = float.NegativeInfinity;
        bypassVoiceCooldownNextCall = false;
        currentVoiceHandle = default;
        currentVoiceEndTime = 0f;
        hitWalkStartUntil = float.NegativeInfinity;
        nativeGaitPace = 0;
        nativeGaitEdge = null;
        ClearNativeTurnState(false);
        bellHeadPitch = 0f;
        bellHeadAppliedLastFrame = false;
        ResetMovementPresentationCache();
        ResetNativeFootContacts();
        StopNativeCombat();
        ClearRevivedGait();
        ClearMeleeReboundArm();
        ResetPhaseFourDedicatedLayers();
    }

    /// <summary>供对象池二次出池后重绑动画状态机并重置初始参数。</summary>
    internal void RebindAnimatorForPool()
    {
        if (anim == null)
        {
            return;
        }

        anim.enabled = true;
        anim.speed = 1f;
        anim.Rebind();
        anim.Update(0f);
        InitializeAnimationParameter();
    }
}
