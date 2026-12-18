using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using GameArchitecture;
using UnityEngine;

/// <summary>
/// Phase 4 专项验证场景（Assets/Scenes/Phase4EnemyAnimationVerify.unity）确定性逐帧遥测与双机位帧序列采集器。
/// 支持固定 30 / 60 FPS（Time.captureFramerate），输出全 12 项字段 CSV/JSON 与全身+手部/头部特写关键帧 PNG。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(200)]
public sealed class PhaseFourAnimationVerifyHarness : MonoBehaviour
{
    public enum VerifyScenarioKind
    {
        PitchforkBatch1 = 0,
        AxeBatch2 = 1,
        CrossbowBatch2 = 2,
        PlagaChe2Batch3 = 3,
        PlagaChe3Batch3 = 4
    }

    [Header("运行配置")]
    [SerializeField] private VerifyScenarioKind scenarioKind = VerifyScenarioKind.PitchforkBatch1;
    [SerializeField] private int targetFrameRate = 60;
    [SerializeField] private bool autoRunOnStart = true;
    [SerializeField] private string outputDirectory = "Docs/Phase4/Evidence/Batch1_Pitchfork_60fps";

    [Header("场景引用")]
    [SerializeField] private VillagerController targetVillager;
    [SerializeField] private Camera fullBodyCamera;
    [SerializeField] private Camera closeUpCamera;

    private readonly List<string> csvLines = new List<string>(1024);
    private readonly List<string> capturedFrames = new List<string>(32);
    private IEnemyDedicatedAnimationChannel dedicatedChannel;
    private IEnemyWeaponTransactionHost weaponHost;
    private MonoBehaviour pitchforkComponent;
    private MonoBehaviour axeComponent;
    private MonoBehaviour crossbowComponent;
    private MonoBehaviour plagaComponent;
    private Transform offHandGripPoint;
    private Transform leftHandBone;
    private Transform leftPalmFocusBone;
    private Transform rightHandBone;
    private Transform axeSocketTransform;
    private Transform crossbowSocketTransform;
    private Transform headBoneTransform;
    private Transform spine2BoneTransform;
    private bool running;
    private bool completed;
    private float simulationTime;
    private float phaseElapsed;
    private int frameCounter;
    private int scriptPhase;
    private long actionIdCounter = 100;
    private ActionHandle activeHandle;
    private bool capturedBlendMid;
    private bool capturedHitWindow;
    private bool capturedRecoveryEnd;
    private bool capturedInterruptFirst;
    private bool capturedExitFirst;
    private bool capturedCockCommit;
    private bool capturedLoadCommit;
    private bool capturedAimLow;
    private int exitObserveRemainingFrames;
    private bool isPausedStep;

    public bool IsCompleted
    {
        get
        {
            return completed;
        }
    }

    public int RecordedFrameCount
    {
        get
        {
            return frameCounter;
        }
    }

    public string OutputDirectory
    {
        get
        {
            return outputDirectory;
        }
    }

    public void ConfigureHarness(
        VillagerController villager,
        Camera fullBodyCam,
        Camera closeUpCam,
        int fps,
        string outDir,
        bool runOnStart)
    {
        ConfigureHarness(VerifyScenarioKind.PitchforkBatch1, villager, fullBodyCam, closeUpCam, fps, outDir, runOnStart);
    }

    public void ConfigureHarness(
        VerifyScenarioKind kind,
        VillagerController villager,
        Camera fullBodyCam,
        Camera closeUpCam,
        int fps,
        string outDir,
        bool runOnStart)
    {
        scenarioKind = kind;
        targetVillager = villager;
        fullBodyCamera = fullBodyCam;
        closeUpCamera = closeUpCam;
        targetFrameRate = fps;
        outputDirectory = outDir;
        autoRunOnStart = runOnStart;
    }

    public void BeginVerificationRun(int fpsOverride, string outputDirOverride)
    {
        if (fpsOverride > 0)
        {
            targetFrameRate = fpsOverride;
        }

        if (!string.IsNullOrWhiteSpace(outputDirOverride))
        {
            outputDirectory = outputDirOverride;
        }

        PrepareRun();
    }

    private void Start()
    {
        if (autoRunOnStart)
        {
            PrepareRun();
        }
    }

    private void PrepareRun()
    {
        csvLines.Clear();
        capturedFrames.Clear();
        csvLines.Add(
            "Frame,SimulationTime,SourceClipTime,SlaveClipTime,CurrentState,TargetState,LayerWeight,PlayablesWeight,EffectiveSpeed,ActionId,RentalVersion,MotionOwner,OffHandGripDeltaMeters,ConsumedMarker,BusinessCommit,Paused");

        if (targetFrameRate <= 0)
        {
            targetFrameRate = 60;
        }

        Time.captureFramerate = targetFrameRate;
        simulationTime = 0f;
        phaseElapsed = 0f;
        frameCounter = 0;
        scriptPhase = 0;
        completed = false;
        running = true;
        isPausedStep = false;
        capturedBlendMid = false;
        capturedHitWindow = false;
        capturedRecoveryEnd = false;
        capturedInterruptFirst = false;
        capturedExitFirst = false;
        capturedCockCommit = false;
        capturedLoadCommit = false;
        capturedAimLow = false;
        exitObserveRemainingFrames = 0;
        pitchforkComponent = null;
        axeComponent = null;
        crossbowComponent = null;
        plagaComponent = null;

        if (targetVillager != null)
        {
            targetVillager.assassinationShowcaseIdle = true;
            targetVillager.InitializePhaseFourParticipants();
            dedicatedChannel = targetVillager.animationPresenter;
            weaponHost = targetVillager;

            MonoBehaviour[] components = targetVillager.GetComponents<MonoBehaviour>();
            for (int index = 0; index < components.Length; index++)
            {
                MonoBehaviour item = components[index];
                if (item == null)
                {
                    continue;
                }

                string typeName = item.GetType().Name;
                if (typeName == "EnemyPitchforkComponent")
                {
                    pitchforkComponent = item;
                }
                else if (typeName == "EnemyAxeComponent")
                {
                    axeComponent = item;
                }
                else if (typeName == "EnemyCrossbowComponent")
                {
                    crossbowComponent = item;
                }
                else if (typeName == "EnemyPlagaMutationComponent")
                {
                    plagaComponent = item;
                }
            }

            offHandGripPoint = FindChildByName(targetVillager.transform, "OffHandGripPoint");
            leftHandBone = FindChildByName(targetVillager.transform, "L_Hand");
            leftPalmFocusBone = FindChildByName(targetVillager.transform, "L_MiddleF1");
            rightHandBone = FindChildByName(targetVillager.transform, "R_Hand");
            axeSocketTransform = FindChildByName(targetVillager.transform, "wp5801_Axe");
            crossbowSocketTransform = FindChildByName(targetVillager.transform, "wp5815_Crossbow");
            headBoneTransform = FindChildByName(targetVillager.transform, "Head");
            spine2BoneTransform = FindChildByName(targetVillager.transform, "Spine_2");
        }

        if (scenarioKind == VerifyScenarioKind.PitchforkBatch1 && pitchforkComponent != null && targetVillager != null)
        {
            activeHandle = IssueHandle();
            InvokeComponentMethod(pitchforkComponent, "TryStartCarry", activeHandle);
            CaptureDualCameraFrame("01_CarryEnter");
        }
        else if (scenarioKind == VerifyScenarioKind.AxeBatch2 && axeComponent != null && targetVillager != null)
        {
            activeHandle = IssueHandle();
            InvokeComponentMethod(axeComponent, "TryStartCarry", activeHandle);
            CaptureDualCameraFrame("01_AxeCarryEnter");
        }
        else if (scenarioKind == VerifyScenarioKind.CrossbowBatch2 && crossbowComponent != null && targetVillager != null)
        {
            activeHandle = IssueHandle();
            InvokeComponentMethod(crossbowComponent, "TryStartEmpty", activeHandle);
            CaptureDualCameraFrame("01_CrossbowEmptyEnter");
        }
        else if ((scenarioKind == VerifyScenarioKind.PlagaChe2Batch3 || scenarioKind == VerifyScenarioKind.PlagaChe3Batch3)
            && plagaComponent != null && targetVillager != null)
        {
            SetPlagaForceTriggerMode();
            CaptureDualCameraFrame("01_PlagaDormantFullHead");
        }
    }

    private ActionHandle IssueHandle()
    {
        if (weaponHost != null)
        {
            return weaponHost.IssuePhaseFourActionHandle();
        }

        ObjectIdentity identity = new ObjectIdentity(targetVillager.GetInstanceID(), 1);
        return new ActionHandle(identity, ++actionIdCounter);
    }

    private void Update()
    {
        if (!running || completed)
        {
            return;
        }

        float dt = Time.deltaTime;
        if (!isPausedStep)
        {
            simulationTime += dt;
            phaseElapsed += dt;
        }

        frameCounter++;
        if (scenarioKind == VerifyScenarioKind.AxeBatch2)
        {
            DriveAxeScript(dt);
        }
        else if (scenarioKind == VerifyScenarioKind.CrossbowBatch2)
        {
            DriveCrossbowScript(dt);
        }
        else if (scenarioKind == VerifyScenarioKind.PlagaChe2Batch3)
        {
            DrivePlagaScript(dt, false);
        }
        else if (scenarioKind == VerifyScenarioKind.PlagaChe3Batch3)
        {
            DrivePlagaScript(dt, true);
        }
        else
        {
            DrivePitchforkScript(dt);
        }
        RecordTelemetryRow();
    }

    private void OnDestroy()
    {
        Time.captureFramerate = 0;
    }

    private void DrivePitchforkScript(float dt)
    {
        if (pitchforkComponent == null)
        {
            FinishRun();
            return;
        }

        string stageName = ReadPitchforkPropertyString("CurrentStage");
        float sampleTime = ReadPitchforkPropertyFloat("CurrentSampleTimeSeconds");

        if (scriptPhase == 0)
        {
            // 阶段 0：Carry 持叉待机 0.50 秒，随后进入完整 Thrust 突刺。
            if (phaseElapsed >= 0.50f)
            {
                ObjectIdentity identity = new ObjectIdentity(targetVillager.GetInstanceID(), 1);
                activeHandle = new ActionHandle(identity, ++actionIdCounter);
                InvokePitchforkThrust(activeHandle, false);
                scriptPhase = 1;
                phaseElapsed = 0f;
                CaptureDualCameraFrame("02_ThrustEnterFirst");
            }
        }
        else if (scriptPhase == 1)
        {
            // 阶段 1：突刺混合中段截图 + 伤害窗口首帧截图 + 暂停/恢复验证 + 自然进入 Recovery。
            if (!capturedBlendMid && phaseElapsed >= 0.08f)
            {
                capturedBlendMid = true;
                CaptureDualCameraFrame("03_ThrustBlendMid");
            }

            bool hitWindowOpen = ReadPitchforkPropertyBool("HitWindowOpen");
            if (!capturedHitWindow && hitWindowOpen)
            {
                capturedHitWindow = true;
                CaptureDualCameraFrame("04_ThrustHitWindowBegin");
            }

            if (stageName == "PitchforkRecovery")
            {
                scriptPhase = 2;
                phaseElapsed = 0f;
                CaptureDualCameraFrame("05_RecoveryEnter");
            }
        }
        else if (scriptPhase == 2)
        {
            // 阶段 2：等待完整收势回归 Carry，期间观察收势末帧与退出后首帧。
            if (!capturedRecoveryEnd && phaseElapsed >= 2.40f)
            {
                capturedRecoveryEnd = true;
                CaptureDualCameraFrame("06_RecoveryTail");
            }

            if (stageName == "PitchforkCarry")
            {
                CaptureDualCameraFrame("07_NaturalReturnCarry");
                scriptPhase = 3;
                phaseElapsed = 0f;
                ObjectIdentity identity = new ObjectIdentity(targetVillager.GetInstanceID(), 1);
                activeHandle = new ActionHandle(identity, ++actionIdCounter);
                InvokePitchforkThrust(activeHandle, false);
            }
        }
        else if (scriptPhase == 3)
        {
            // 阶段 3：第二次突刺到 0.45 秒时触发受击抢占（0.12 秒平滑撤层）。
            if (!capturedInterruptFirst && phaseElapsed >= 0.45f)
            {
                targetVillager.NotifyPhaseFourHitInterrupted();
                capturedInterruptFirst = true;
                CaptureDualCameraFrame("08_HitInterruptFirst");
                scriptPhase = 4;
                phaseElapsed = 0f;
                exitObserveRemainingFrames = 12;
            }
        }
        else if (scriptPhase == 4)
        {
            if (exitObserveRemainingFrames > 0)
            {
                exitObserveRemainingFrames--;
                EnemyDedicatedLayerTelemetry tel;
                if (!capturedExitFirst && dedicatedChannel != null
                    && dedicatedChannel.TryReadDedicatedTelemetry(EnemyPhaseFourLayerNames.PitchforkFullBody, out tel)
                    && tel.LayerWeight <= 0.01f)
                {
                    capturedExitFirst = true;
                    CaptureDualCameraFrame("09_InterruptExitFirst");
                }
            }
            else
            {
                FinishRun();
            }
        }

        if (sampleTime < 0f)
        {
            FinishRun();
        }
    }

    private void DriveAxeScript(float dt)
    {
        if (axeComponent == null)
        {
            FinishRun();
            return;
        }

        string stageName = ReadPropertyString(axeComponent, "CurrentStage");
        if (scriptPhase == 0)
        {
            if (phaseElapsed >= 0.40f)
            {
                activeHandle = IssueHandle();
                InvokeComponentMethod(axeComponent, "TryStartThrow", activeHandle);
                scriptPhase = 1;
                phaseElapsed = 0f;
                CaptureDualCameraFrame("02_AxeThrowEnterFirst");
            }
        }
        else if (scriptPhase == 1)
        {
            if (!capturedBlendMid && phaseElapsed >= 0.08f)
            {
                capturedBlendMid = true;
                CaptureDualCameraFrame("03_AxeThrowBlendMid");
            }

            if (!capturedHitWindow && !ReadPropertyBool(axeComponent, "AxeInHand"))
            {
                capturedHitWindow = true;
                CaptureDualCameraFrame("04_AxeReleaseCommit");
            }

            if (stageName == "AxeFollowThrough")
            {
                scriptPhase = 2;
                phaseElapsed = 0f;
                CaptureDualCameraFrame("05_AxeFollowThroughEnter");
            }
        }
        else if (scriptPhase == 2)
        {
            if (stageName == "AxeDraw")
            {
                scriptPhase = 3;
                phaseElapsed = 0f;
                CaptureDualCameraFrame("06_AxeDrawEnter");
            }
        }
        else if (scriptPhase == 3)
        {
            if (!capturedRecoveryEnd && ReadPropertyBool(axeComponent, "AxeInHand"))
            {
                capturedRecoveryEnd = true;
                CaptureDualCameraFrame("07_AxeDrawCommitVisible");
            }

            if (stageName == "AxeCarry")
            {
                CaptureDualCameraFrame("08_AxeNaturalReturnCarry");
                scriptPhase = 4;
                phaseElapsed = 0f;
                activeHandle = IssueHandle();
                InvokeComponentMethod(axeComponent, "TryStartDraw", activeHandle);
            }
        }
        else if (scriptPhase == 4)
        {
            if (!capturedInterruptFirst && phaseElapsed >= 0.30f)
            {
                targetVillager.NotifyPhaseFourHitInterrupted();
                capturedInterruptFirst = true;
                CaptureDualCameraFrame("09_AxeHitInterruptBeforeDrawCommit");
                scriptPhase = 5;
                phaseElapsed = 0f;
                exitObserveRemainingFrames = 12;
            }
        }
        else if (scriptPhase == 5)
        {
            if (exitObserveRemainingFrames > 0)
            {
                exitObserveRemainingFrames--;
                EnemyDedicatedLayerTelemetry tel;
                if (!capturedExitFirst && dedicatedChannel != null
                    && dedicatedChannel.TryReadDedicatedTelemetry(EnemyPhaseFourLayerNames.AxeFullBody, out tel)
                    && tel.LayerWeight <= 0.01f)
                {
                    capturedExitFirst = true;
                    CaptureDualCameraFrame("10_AxeInterruptExitFirst");
                    activeHandle = IssueHandle();
                    InvokeComponentMethod(axeComponent, "TryRecoverAfterInterrupt", activeHandle);
                }
            }
            else
            {
                FinishRun();
            }
        }
    }

    private void DriveCrossbowScript(float dt)
    {
        if (crossbowComponent == null)
        {
            FinishRun();
            return;
        }

        string stageName = ReadPropertyString(crossbowComponent, "CurrentStage");
        if (scriptPhase == 0)
        {
            if (stageName == "CrossbowCock")
            {
                scriptPhase = 1;
                phaseElapsed = 0f;
                CaptureDualCameraFrame("02_CrossbowCockEnter");
            }
        }
        else if (scriptPhase == 1)
        {
            if (!capturedBlendMid && phaseElapsed >= 0.08f)
            {
                capturedBlendMid = true;
                CaptureDualCameraFrame("03_CrossbowCockBlendMid");
            }

            if (!capturedCockCommit && ReadPropertyBool(crossbowComponent, "IsCocked"))
            {
                capturedCockCommit = true;
                CaptureDualCameraFrame("04_CrossbowCockCommit");
            }

            if (!capturedLoadCommit && ReadPropertyBool(crossbowComponent, "IsLoaded"))
            {
                capturedLoadCommit = true;
                CaptureDualCameraFrame("05_CrossbowLoadCommitBoltVisible");
            }

            if (stageName == "CrossbowAim")
            {
                scriptPhase = 2;
                phaseElapsed = 0f;
                CaptureDualCameraFrame("06_CrossbowAimMid");
                InvokeComponentFloatMethod(crossbowComponent, "TrySetAimPitch", -1f);
            }
        }
        else if (scriptPhase == 2)
        {
            if (!capturedAimLow && phaseElapsed >= 0.25f)
            {
                capturedAimLow = true;
                CaptureDualCameraFrame("07_CrossbowAimLow");
                InvokeComponentFloatMethod(crossbowComponent, "TrySetAimPitch", 1f);
            }
            else if (capturedAimLow && phaseElapsed >= 0.50f)
            {
                CaptureDualCameraFrame("08_CrossbowAimHigh");
                InvokeComponentFloatMethod(crossbowComponent, "TrySetAimPitch", 0f);
                activeHandle = IssueHandle();
                InvokeComponentMethod(crossbowComponent, "TryStartFire", activeHandle);
                scriptPhase = 3;
                phaseElapsed = 0f;
            }
        }
        else if (scriptPhase == 3)
        {
            if (!capturedHitWindow && !ReadPropertyBool(crossbowComponent, "IsLoaded"))
            {
                capturedHitWindow = true;
                CaptureDualCameraFrame("09_CrossbowFireCommitBoltFired");
            }

            if (stageName == "CrossbowFollowThrough")
            {
                scriptPhase = 4;
                phaseElapsed = 0f;
                CaptureDualCameraFrame("10_CrossbowFollowThroughEnter");
            }
        }
        else if (scriptPhase == 4)
        {
            if (stageName == "CrossbowCock")
            {
                scriptPhase = 5;
                phaseElapsed = 0f;
            }
        }
        else if (scriptPhase == 5)
        {
            if (!capturedInterruptFirst && ReadPropertyBool(crossbowComponent, "IsCocked") && !ReadPropertyBool(crossbowComponent, "IsLoaded") && phaseElapsed >= 1.40f)
            {
                targetVillager.NotifyPhaseFourHitInterrupted();
                capturedInterruptFirst = true;
                CaptureDualCameraFrame("11_CrossbowHitInterruptMidLoad");
                scriptPhase = 6;
                phaseElapsed = 0f;
                exitObserveRemainingFrames = 12;
            }
        }
        else if (scriptPhase == 6)
        {
            if (exitObserveRemainingFrames > 0)
            {
                exitObserveRemainingFrames--;
                EnemyDedicatedLayerTelemetry tel;
                if (!capturedExitFirst && dedicatedChannel != null
                    && dedicatedChannel.TryReadDedicatedTelemetry(EnemyPhaseFourLayerNames.CrossbowFullBody, out tel)
                    && tel.LayerWeight <= 0.01f)
                {
                    capturedExitFirst = true;
                    CaptureDualCameraFrame("12_CrossbowInterruptExitFirst");
                    activeHandle = IssueHandle();
                    InvokeComponentMethod(crossbowComponent, "TryRecoverAfterInterrupt", activeHandle);
                }
            }
            else
            {
                FinishRun();
            }
        }
    }

    private void DrivePlagaScript(float dt, bool isChe3)
    {
        if (plagaComponent == null || targetVillager == null)
        {
            FinishRun();
            return;
        }

        string stageName = ReadPropertyString(plagaComponent, "CurrentStage");
        if (scriptPhase == 0)
        {
            if (phaseElapsed >= 0.25f)
            {
                bool unused;
                targetVillager.TryInterceptPhaseFourLethalMutation(200f, EnemyLethalDamageSourceKind.Headshot, out unused);
                scriptPhase = 1;
                phaseElapsed = 0f;
            }
        }
        else if (scriptPhase == 1)
        {
            if (!capturedBlendMid && ReadPropertyBool(plagaComponent, "HostHeadHidden"))
            {
                capturedBlendMid = true;
                CaptureDualCameraFrame("02_PlagaWoundExposeStagger");
            }

            if (!capturedCockCommit && phaseElapsed >= 0.90f)
            {
                capturedCockCommit = true;
                CaptureDualCameraFrame("03_PlagaStaggerWalkMid");
            }

            if (!capturedLoadCommit && ReadPropertyBool(plagaComponent, "ParasiteRevealed"))
            {
                capturedLoadCommit = true;
                CaptureDualCameraFrame("04_PlagaRevealCommit");
            }

            if (stageName == "ActiveIdle")
            {
                CaptureDualCameraFrame("05_PlagaActiveIdle");
                activeHandle = IssueHandle();
                InvokeComponentMethod(plagaComponent, "TryStartAttackNear", activeHandle);
                scriptPhase = 2;
                phaseElapsed = 0f;
                capturedHitWindow = false;
            }
        }
        else if (scriptPhase == 2)
        {
            if (!capturedHitWindow && ReadPropertyBool(plagaComponent, "AttackHitWindowActive"))
            {
                capturedHitWindow = true;
                CaptureDualCameraFrame("06_PlagaAttackNearHitWindow");
            }

            if (stageName == "ActiveIdle")
            {
                activeHandle = IssueHandle();
                if (isChe3)
                {
                    InvokeComponentMethod(plagaComponent, "TryStartAttackSpit", activeHandle);
                }
                else
                {
                    InvokeComponentMethod(plagaComponent, "TryStartAttackMediumOrFar", activeHandle);
                }
                scriptPhase = 3;
                phaseElapsed = 0f;
                capturedAimLow = false;
            }
        }
        else if (scriptPhase == 3)
        {
            float secondarySnapTime = 0.85f;
            if (isChe3)
            {
                secondarySnapTime = 2.05f;
            }

            if (!capturedAimLow && phaseElapsed >= secondarySnapTime)
            {
                capturedAimLow = true;
                CaptureDualCameraFrame("07_PlagaAttackSecondary");
            }

            if (stageName == "ActiveIdle")
            {
                activeHandle = IssueHandle();
                InvokeComponentMethod(plagaComponent, "TryStartHitReaction", activeHandle);
                scriptPhase = 4;
                phaseElapsed = 0f;
                capturedRecoveryEnd = false;
            }
        }
        else if (scriptPhase == 4)
        {
            if (!capturedRecoveryEnd && phaseElapsed >= 0.35f)
            {
                capturedRecoveryEnd = true;
                CaptureDualCameraFrame("08_PlagaHitReaction");
            }

            if (stageName == "ActiveIdle")
            {
                targetVillager.OnFlashbangHit(5f, true);
                scriptPhase = 5;
                phaseElapsed = 0f;
                capturedInterruptFirst = false;
            }
        }
        else if (scriptPhase == 5)
        {
            if (!capturedInterruptFirst && phaseElapsed >= 0.35f)
            {
                capturedInterruptFirst = true;
                CaptureDualCameraFrame("09_PlagaDeadFlash");
            }

            if (phaseElapsed >= 1.00f)
            {
                targetVillager.ResetPhaseFourParticipantsForPool(2L);
                SetPlagaForceTriggerMode();
                CaptureDualCameraFrame("10_PlagaPoolResetRestored");
                InvokePlagaLethalDirect(false, false, 2L);
                scriptPhase = 6;
                phaseElapsed = 0f;
                capturedExitFirst = false;
            }
        }
        else if (scriptPhase == 6)
        {
            if (!capturedExitFirst && ReadPropertyBool(plagaComponent, "ParasiteRevealed"))
            {
                capturedExitFirst = true;
                CaptureDualCameraFrame("11_PlagaRevealFaceDown");
            }

            if (capturedExitFirst && phaseElapsed >= 2.80f)
            {
                targetVillager.ResetPhaseFourParticipantsForPool(3L);
                SetPlagaForceTriggerMode();
                InvokePlagaLethalDirect(false, true, 3L);
                scriptPhase = 7;
                phaseElapsed = 0f;
                capturedExitFirst = false;
            }
        }
        else if (scriptPhase == 7)
        {
            if (!capturedExitFirst && ReadPropertyBool(plagaComponent, "ParasiteRevealed"))
            {
                capturedExitFirst = true;
                CaptureDualCameraFrame("12_PlagaRevealFaceUp");
            }

            if (capturedExitFirst && phaseElapsed >= 0.60f)
            {
                FinishRun();
            }
        }
    }

    private void SetPlagaForceTriggerMode()
    {
        if (plagaComponent == null)
        {
            return;
        }

        var prop = plagaComponent.GetType().GetProperty("TriggerOverrideMode");
        if (prop != null)
        {
            object forceVal = Enum.ToObject(prop.PropertyType, 1);
            prop.SetValue(plagaComponent, forceVal);
        }
    }

    private void InvokePlagaLethalDirect(bool isStanding, bool isDownFaceUp, long rentalVersion)
    {
        if (plagaComponent == null)
        {
            return;
        }

        var method = plagaComponent.GetType().GetMethod("TryInterceptLethalDamage");
        if (method != null)
        {
            object[] args = new object[]
            {
                200f,
                EnemyLethalDamageSourceKind.Standard,
                isStanding,
                isDownFaceUp,
                rentalVersion,
                false
            };
            method.Invoke(plagaComponent, args);
        }
    }

    private void RecordTelemetryRow()
    {
        MonoBehaviour activeComp = pitchforkComponent;
        string fullBodyLayer = EnemyPhaseFourLayerNames.PitchforkFullBody;
        string upperLayer = EnemyPhaseFourLayerNames.PitchforkUpper;
        if (scenarioKind == VerifyScenarioKind.AxeBatch2)
        {
            activeComp = axeComponent;
            fullBodyLayer = EnemyPhaseFourLayerNames.AxeFullBody;
            upperLayer = EnemyPhaseFourLayerNames.AxeUpper;
        }
        else if (scenarioKind == VerifyScenarioKind.CrossbowBatch2)
        {
            activeComp = crossbowComponent;
            fullBodyLayer = EnemyPhaseFourLayerNames.CrossbowFullBody;
            upperLayer = EnemyPhaseFourLayerNames.CrossbowUpper;
        }
        else if (scenarioKind == VerifyScenarioKind.PlagaChe2Batch3)
        {
            activeComp = plagaComponent;
            fullBodyLayer = EnemyPhaseFourLayerNames.PlagaChe2FullBody;
            upperLayer = EnemyPhaseFourLayerNames.PlagaChe2FullBody;
        }
        else if (scenarioKind == VerifyScenarioKind.PlagaChe3Batch3)
        {
            activeComp = plagaComponent;
            fullBodyLayer = EnemyPhaseFourLayerNames.PlagaChe3FullBody;
            upperLayer = EnemyPhaseFourLayerNames.PlagaChe3FullBody;
        }

        EnemyDedicatedLayerTelemetry fullBodyTel = default;
        EnemyDedicatedLayerTelemetry upperTel = default;
        bool hasFullBody = false;
        bool hasUpper = false;

        if (dedicatedChannel != null)
        {
            hasFullBody = dedicatedChannel.TryReadDedicatedTelemetry(fullBodyLayer, out fullBodyTel);
            hasUpper = dedicatedChannel.TryReadDedicatedTelemetry(upperLayer, out upperTel);
        }

        EnemyDedicatedLayerTelemetry activeTel = fullBodyTel;
        string activeLayer = ReadPropertyString(activeComp, "ActiveLayerName");
        if (string.Equals(activeLayer, upperLayer, StringComparison.Ordinal) && hasUpper)
        {
            activeTel = upperTel;
        }
        else if (!hasFullBody && hasUpper)
        {
            activeTel = upperTel;
        }

        string motionOwner = "None";
        if (weaponHost != null)
        {
            motionOwner = weaponHost.ReadMotionOwnerName();
        }

        float slaveClipTime = 0f;
        float gripDelta = 0f;
        if (scenarioKind == VerifyScenarioKind.PitchforkBatch1)
        {
            gripDelta = ReadPropertyFloat(activeComp, "LastOffHandGripErrorMeters");
        }
        else if (scenarioKind == VerifyScenarioKind.CrossbowBatch2)
        {
            slaveClipTime = ReadPropertyFloat(activeComp, "SlaveClipTimeSeconds");
            gripDelta = ReadPropertyFloat(activeComp, "LastOffHandGripErrorMeters");
        }
        else if (scenarioKind == VerifyScenarioKind.PlagaChe2Batch3 || scenarioKind == VerifyScenarioKind.PlagaChe3Batch3)
        {
            slaveClipTime = ReadPropertyFloat(activeComp, "SlaveClipTimeSeconds");
            gripDelta = ReadPropertyFloat(activeComp, "LastAttachmentPoseDeltaMeters");
        }

        string markerName = ReadPropertyString(activeComp, "LastConsumedMarkerName");
        string commitResult = ReadPropertyString(activeComp, "LastBusinessCommitResult");
        int pausedFlag = 0;
        if (isPausedStep)
        {
            pausedFlag = 1;
        }

        string row = string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            "{0},{1:F4},{2:F4},{3:F4},{4},{5},{6:F4},{7:F4},{8:F2},{9},{10},{11},{12:F4},{13},{14},{15}",
            frameCounter,
            simulationTime,
            activeTel.SourceClipTime,
            slaveClipTime,
            SanitizeCsv(activeTel.CurrentStateFullPath),
            SanitizeCsv(activeTel.TargetStateFullPath),
            activeTel.LayerWeight,
            activeTel.PlayablesOutputWeight,
            activeTel.EffectiveSpeed,
            activeTel.ActionId,
            activeTel.RentalVersion,
            SanitizeCsv(motionOwner),
            gripDelta,
            SanitizeCsv(markerName),
            SanitizeCsv(commitResult),
            pausedFlag);
        csvLines.Add(row);
    }

    private void FinishRun()
    {
        running = false;
        completed = true;
        Time.captureFramerate = 0;

        string dir = outputDirectory;
        if (string.IsNullOrWhiteSpace(dir))
        {
            dir = "Docs/Phase4/Evidence/Batch1_Pitchfork";
        }

        Directory.CreateDirectory(dir);
        string csvPath = Path.Combine(dir, "telemetry.csv");
        File.WriteAllLines(csvPath, csvLines, new UTF8Encoding(false));

        string summaryPath = Path.Combine(dir, "summary.json");
        string summaryJson = "{\n"
            + "  \"fps\": " + targetFrameRate + ",\n"
            + "  \"recordedFrames\": " + frameCounter + ",\n"
            + "  \"simulationSeconds\": " + simulationTime.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + ",\n"
            + "  \"capturedScreenshots\": " + capturedFrames.Count + ",\n"
            + "  \"completed\": true\n"
            + "}";
        File.WriteAllText(summaryPath, summaryJson, new UTF8Encoding(false));
        Debug.Log("[PhaseFourAnimationVerifyHarness] 采集完成: " + csvPath + " | 帧数=" + frameCounter);
    }

    private void CaptureDualCameraFrame(string tag)
    {
        if (string.IsNullOrWhiteSpace(outputDirectory))
        {
            return;
        }

        UpdateCameraTrackingForSnapshot();
        Directory.CreateDirectory(outputDirectory);
        if (fullBodyCamera != null)
        {
            string fullPath = Path.Combine(outputDirectory, tag + "_FullBody.png");
            RenderCameraToPng(fullBodyCamera, fullPath, 960, 540);
            capturedFrames.Add(fullPath);
        }

        if (closeUpCamera != null)
        {
            string closePath = Path.Combine(outputDirectory, tag + "_HandCloseUp.png");
            RenderCameraToPng(closeUpCamera, closePath, 960, 540);
            capturedFrames.Add(closePath);
        }
    }

    private void UpdateCameraTrackingForSnapshot()
    {
        if (targetVillager == null)
        {
            return;
        }

        Transform pelvis = FindChildByName(targetVillager.transform, "Hip");
        Vector3 bodyCenter = targetVillager.transform.position + new Vector3(0f, 1.0f, 0f);
        if (pelvis != null)
        {
            bodyCenter = pelvis.position;
        }

        if (fullBodyCamera != null)
        {
            if (scenarioKind == VerifyScenarioKind.PlagaChe2Batch3 || scenarioKind == VerifyScenarioKind.PlagaChe3Batch3)
            {
                fullBodyCamera.transform.position = bodyCenter + new Vector3(2.8f, 0.55f, 2.5f);
                fullBodyCamera.transform.LookAt(bodyCenter + new Vector3(0f, 0.45f, 0f));
            }
            else
            {
                fullBodyCamera.transform.position = bodyCenter + new Vector3(2.4f, 0.4f, 2.0f);
                fullBodyCamera.transform.LookAt(bodyCenter);
            }
        }

        if (closeUpCamera != null)
        {
            Vector3 handFocus = bodyCenter + new Vector3(0f, 0.1f, 0.25f);
            if (scenarioKind == VerifyScenarioKind.AxeBatch2)
            {
                if (axeSocketTransform != null && axeSocketTransform.gameObject.activeInHierarchy)
                {
                    handFocus = axeSocketTransform.position;
                }
                else if (rightHandBone != null)
                {
                    handFocus = rightHandBone.position;
                }
            }
            else if (scenarioKind == VerifyScenarioKind.CrossbowBatch2)
            {
                if (crossbowSocketTransform != null)
                {
                    handFocus = crossbowSocketTransform.position + targetVillager.transform.forward * 0.12f;
                }
                else if (rightHandBone != null)
                {
                    handFocus = rightHandBone.position;
                }
            }
            else if (scenarioKind == VerifyScenarioKind.PlagaChe2Batch3 || scenarioKind == VerifyScenarioKind.PlagaChe3Batch3)
            {
                if (spine2BoneTransform != null)
                {
                    handFocus = spine2BoneTransform.position + new Vector3(0f, 0.35f, 0f);
                }
                else if (headBoneTransform != null)
                {
                    handFocus = headBoneTransform.position + new Vector3(0f, 0.15f, 0f);
                }
                else
                {
                    handFocus = bodyCenter + new Vector3(0f, 0.65f, 0f);
                }
            }
            else
            {
                if (leftPalmFocusBone != null && offHandGripPoint != null)
                {
                    handFocus = (leftPalmFocusBone.position + offHandGripPoint.position) * 0.5f;
                }
                else if (leftHandBone != null && offHandGripPoint != null)
                {
                    handFocus = (leftHandBone.position + offHandGripPoint.position) * 0.5f;
                }
                else if (leftHandBone != null)
                {
                    handFocus = leftHandBone.position;
                }
            }

            Vector3 camDir = targetVillager.transform.forward * 0.45f - targetVillager.transform.right * 0.55f + Vector3.up * 0.15f;
            if (scenarioKind == VerifyScenarioKind.AxeBatch2)
            {
                camDir = targetVillager.transform.forward * 0.50f + targetVillager.transform.right * 0.55f + Vector3.up * 0.18f;
            }
            else if (scenarioKind == VerifyScenarioKind.CrossbowBatch2)
            {
                camDir = targetVillager.transform.forward * 0.60f - targetVillager.transform.right * 0.48f + Vector3.up * 0.22f;
            }
            else if (scenarioKind == VerifyScenarioKind.PlagaChe2Batch3 || scenarioKind == VerifyScenarioKind.PlagaChe3Batch3)
            {
                camDir = targetVillager.transform.forward * 0.95f - targetVillager.transform.right * 0.75f + Vector3.up * 0.25f;
            }

            closeUpCamera.transform.position = handFocus + camDir;
            closeUpCamera.transform.LookAt(handFocus);
        }
    }

    private static void RenderCameraToPng(Camera cam, string filePath, int width, int height)
    {
        RenderTexture rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
        RenderTexture prevTarget = cam.targetTexture;
        RenderTexture prevActive = RenderTexture.active;
        try
        {
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            byte[] png = tex.EncodeToPNG();
            File.WriteAllBytes(filePath, png);
            DestroyImmediate(tex);
        }
        finally
        {
            cam.targetTexture = prevTarget;
            RenderTexture.active = prevActive;
            RenderTexture.ReleaseTemporary(rt);
        }
    }

    private void InvokePitchforkBoolMethod(string methodName, ActionHandle handle)
    {
        InvokeComponentMethod(pitchforkComponent, methodName, handle);
    }

    private void InvokeComponentMethod(MonoBehaviour targetComp, string methodName, ActionHandle handle)
    {
        if (targetComp == null)
        {
            return;
        }

        var method = targetComp.GetType().GetMethod(methodName);
        if (method != null)
        {
            object result = method.Invoke(targetComp, new object[] { handle });
            if (result is bool && !((bool)result))
            {
                string failure = ReadPropertyString(targetComp, "LastValidationFailure");
                Debug.LogError("[PhaseFourAnimationVerifyHarness] 调用 " + targetComp.GetType().Name + "." + methodName + " 返回 false，原因: " + failure, this);
            }
        }
    }

    private void InvokeComponentFloatMethod(MonoBehaviour targetComp, string methodName, float val)
    {
        if (targetComp == null)
        {
            return;
        }

        var method = targetComp.GetType().GetMethod(methodName);
        if (method != null)
        {
            method.Invoke(targetComp, new object[] { val });
        }
    }

    private void InvokePitchforkThrust(ActionHandle handle, bool largeVariant)
    {
        if (pitchforkComponent == null)
        {
            return;
        }

        var method = pitchforkComponent.GetType().GetMethod("TryStartThrust");
        if (method != null)
        {
            method.Invoke(pitchforkComponent, new object[] { handle, largeVariant });
        }
    }

    private string ReadPitchforkPropertyString(string propertyName)
    {
        return ReadPropertyString(pitchforkComponent, propertyName);
    }

    private string ReadPropertyString(MonoBehaviour targetComp, string propertyName)
    {
        if (targetComp == null)
        {
            return string.Empty;
        }

        var prop = targetComp.GetType().GetProperty(propertyName);
        if (prop == null)
        {
            return string.Empty;
        }

        object val = prop.GetValue(targetComp);
        if (val == null)
        {
            return string.Empty;
        }

        return val.ToString();
    }

    private float ReadPitchforkPropertyFloat(string propertyName)
    {
        return ReadPropertyFloat(pitchforkComponent, propertyName);
    }

    private float ReadPropertyFloat(MonoBehaviour targetComp, string propertyName)
    {
        if (targetComp == null)
        {
            return 0f;
        }

        var prop = targetComp.GetType().GetProperty(propertyName);
        if (prop == null)
        {
            return 0f;
        }

        object val = prop.GetValue(targetComp);
        if (val is float)
        {
            return (float)val;
        }

        return 0f;
    }

    private bool ReadPitchforkPropertyBool(string propertyName)
    {
        return ReadPropertyBool(pitchforkComponent, propertyName);
    }

    private bool ReadPropertyBool(MonoBehaviour targetComp, string propertyName)
    {
        if (targetComp == null)
        {
            return false;
        }

        var prop = targetComp.GetType().GetProperty(propertyName);
        if (prop == null)
        {
            return false;
        }

        object val = prop.GetValue(targetComp);
        if (val is bool)
        {
            return (bool)val;
        }

        return false;
    }

    private static Transform FindChildByName(Transform root, string targetName)
    {
        if (root == null)
        {
            return null;
        }

        Transform[] all = root.GetComponentsInChildren<Transform>(true);
        for (int index = 0; index < all.Length; index++)
        {
            if (all[index] != null && string.Equals(all[index].name, targetName, StringComparison.Ordinal))
            {
                return all[index];
            }
        }

        return null;
    }

    private static string SanitizeCsv(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return text.Replace(',', ';');
    }
}
