using System;
using System.Collections.Generic;
using Unity.Cinemachine;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Splines;

/// <summary>
/// 配对 QTE 专属镜头演出总控：接管主镜头、实例化轨道 Rig、平滑恢复过肩视角并维护会话身份，
/// 焦点模式计算与遮挡绕行委托给 QTECameraFocusSolver。
/// </summary>
[DefaultExecutionOrder(-150)]
[DisallowMultipleComponent]
public sealed partial class QTECameraPresenter : MonoBehaviour
{
    [Serializable]
    public sealed class CameraPreset
    {
        public QTEKind kind;
        public QTECameraRig rigPrefab;
        public QTECameraProfile profile;
    }

    private sealed class RuntimePreset
    {
        public QTECameraRig rig;
        public QTECameraProfile profile;
    }

    private enum CameraMotion
    {
        None,
        Entering,
        Holding,
        Success,
        FailureAnticipation,
        FailureOrbit,
        FailureContactSettle,
        FailureHold,
        FailureFallback,
        FrontGrabFailurePressure,
        FrontGrabFailureOrbit,
        FrontGrabFailureContact,
        FrontGrabFailureHold
    }

    /// <summary>当前里昂配对动作协调器。</summary>
    [Header("系统引用")]
    public LeonQTECoordinator coordinator;
    public RE4CameraController cameraController;
    public Transform runtimeRoot;
    [Header("事件镜头")]
    public CameraPreset[] presets;
    private readonly Dictionary<QTEKind, RuntimePreset> runtimePresets = new Dictionary<QTEKind, RuntimePreset>();
    /// <summary>配对动作镜头焦点与阻挡修正求解器。</summary>
    private readonly QTECameraFocusSolver focusSolver = new QTECameraFocusSolver();
    private RuntimePreset activePreset;
    private QTESessionContext sessionContext;
    private CameraMotion motion;
    private Transform playerUpperChest;
    private Transform playerHips;
    private Transform playerNeck;
    private Transform playerHead;
    private Transform playerLeftUpperLeg;
    private Transform playerRightUpperLeg;
    private Transform playerLeftLowerLeg;
    private Transform playerRightLowerLeg;
    private Transform selectedLowerLeg;
    private Transform enemyChest;
    private Transform enemyHead;
    private Vector3 resultStartPosition;
    private Vector3 resultTargetPosition;
    private float motionElapsed;
    private float motionDuration;
    private float motionStartFieldOfView;
    private float motionTargetFieldOfView;
    private float grabImpactStartTime = -1f;
    private float biteImpactStartTime = -1f;
    private float kickImpactStartTime = -1f;
    private float feedbackFadeStartTime = -1f;
    private float biteLegSideSign = -1f;
    private float orbitSideSign = -1f;
    private float holdSplinePosition = 1f;
    private float failureSettleStartSplinePosition;
    /// <summary>正面抓取失败起始样条位置。</summary>
    private float frontGrabFailureStartSplinePosition;
    /// <summary>正面抓取失败压力样条位置。</summary>
    private float frontGrabFailurePressureSplinePosition;
    /// <summary>正面抓取失败前置接触样条位置。</summary>
    private float frontGrabFailurePreContactSplinePosition;
    /// <summary>正面抓取失败目标样条位置。</summary>
    private float frontGrabFailureTargetSplinePosition;
    private Vector3 entryLookPoint;
    private int activeSessionId;
    private bool cameraTaken;
    private bool failureOrbitBlocked;
    private bool frontGrabPathBlocked;
    /// <summary>是否正面抓取接触已接收。</summary>
    private bool frontGrabContactReceived;
    private bool started;
    private bool eventsBound;
    void Start()
    {
        if (runtimeRoot == null)
        {
            GameObject root = new GameObject("RuntimeQTECameraRoot");
            root.transform.SetParent(transform, false);
            runtimeRoot = root.transform;
        }

        CreateRuntimePresets();
        started = true;
        BindEvents();
    }

    void OnEnable()
    {
        RegisterNativeBlendOverride();
        if (started)
        {
            BindEvents();
        }
    }

    void OnDisable()
    {
        UnbindEvents();
        ReleaseCamera();
        UnregisterNativeBlendOverride();
    }

    void OnDestroy()
    {
        UnbindEvents();
        ReleaseCamera();
        UnregisterNativeBlendOverride();
    }

    void LateUpdate()
    {
        if (activeSessionId != 0 && activePreset == null)
        {
            if (sessionContext.kind == QTEKind.KnifeAssassination)
            {
                UpdateAssassinationCamera();
            }
            else
            {
                UpdateNativeCamera();
            }
            return;
        }
        if (activePreset == null || activeSessionId == 0)
        {
            return;
        }

        if (!sessionContext.IsValid || sessionContext.playerRoot == null || sessionContext.enemyRoot == null)
        {
            ReleaseCamera();
            return;
        }

        UpdateFocusTarget(false);
        UpdateMotion();
        UpdateCameraFeedback();
        if (sessionContext.kind == QTEKind.RearGrab)
        {
            UpdateRearComposition();
        }
    }

    private void CreateRuntimePresets()
    {
        runtimePresets.Clear();
        assassinationProfile = null;
        if (presets != null)
        {
            foreach (CameraPreset preset in presets)
            {
                if (preset == null || preset.kind == QTEKind.LegBite || preset.profile == null)
                {
                    continue;
                }
                if (preset.kind == QTEKind.KnifeAssassination)
                {
                    if (assassinationProfile == null)
                    {
                        assassinationProfile = preset.profile;
                    }
                    continue;
                }
                if (preset.rigPrefab == null)
                {
                    continue;
                }

                if (runtimePresets.ContainsKey(preset.kind))
                {
                    Debug.LogWarning($"[快速反应事件摄像机] 类型 {preset.kind} 存在重复配置，已忽略后者。", this);
                    continue;
                }

                QTECameraRig instance = Instantiate(preset.rigPrefab, runtimeRoot, false);
                instance.name = preset.rigPrefab.name;
                instance.gameObject.SetActive(false);
                runtimePresets.Add(preset.kind, new RuntimePreset { rig = instance, profile = preset.profile });
            }
        }

        CreatePresetFromResources(QTEKind.RearGrab, "QTECamera/RearGrabQTECameraRig", "QTECamera/RearGrabQTECameraProfile", "背后环抱镜头");
        if (assassinationProfile == null)
        {
            assassinationProfile = Resources.Load<QTECameraProfile>("QTECamera/KnifeAssassinationQTECameraProfile");
        }
    }

    private void CreatePresetFromResources(QTEKind kind, string rigPath, string profilePath, string displayName)
    {
        if (runtimePresets.ContainsKey(kind))
        {
            return;
        }

        QTECameraRig rigPrefab = Resources.Load<QTECameraRig>(rigPath);
        QTECameraProfile profile = Resources.Load<QTECameraProfile>(profilePath);
        if (rigPrefab == null || profile == null)
        {
            Debug.LogError("[快速反应事件摄像机] 咬腿镜头资源缺失，会话继续使用游戏摄像机。", this);
            return;
        }

        QTECameraRig instance = Instantiate(rigPrefab, runtimeRoot, false);
        instance.name = rigPrefab.name;
        instance.gameObject.SetActive(false);
        runtimePresets.Add(kind, new RuntimePreset { rig = instance, profile = profile });
    }

    private void BindEvents()
    {
        if (eventsBound || coordinator == null)
        {
            return;
        }

        coordinator.OnQTESessionStarted += HandleSessionStarted;
        coordinator.OnQTEPhaseChanged += HandlePhaseChanged;
        coordinator.OnQTEBiteContact += HandleBiteContact;
        coordinator.OnQTEAssassinationContact += HandleAssassinationContact;
        coordinator.OnQTESessionEnded += HandleSessionEnded;
        eventsBound = true;
    }

    private void UnbindEvents()
    {
        if (!eventsBound || coordinator == null)
        {
            return;
        }

        coordinator.OnQTESessionStarted -= HandleSessionStarted;
        coordinator.OnQTEPhaseChanged -= HandlePhaseChanged;
        coordinator.OnQTEBiteContact -= HandleBiteContact;
        coordinator.OnQTEAssassinationContact -= HandleAssassinationContact;
        coordinator.OnQTESessionEnded -= HandleSessionEnded;
        eventsBound = false;
    }

    private void HandleSessionStarted(int sessionId, QTEKind kind)
    {
        ReleaseCamera();
        if (kind == QTEKind.PlagaSwallow)
        {
            return;
        }
        if (kind == QTEKind.KnifeAssassination)
        {
            StartAssassinationCamera(sessionId);
            return;
        }
        if (TryStartNativeCameraSession(sessionId))
        {
            return;
        }
        if (!runtimePresets.TryGetValue(kind, out RuntimePreset /* 预设。 */ preset))
        {
            Debug.LogWarning($"[快速反应事件摄像机] 类型 {kind} 没有镜头配置，会话继续使用游戏摄像机。", this);
            return;
        }

        if (!coordinator.TryGetSessionContext(sessionId, out QTESessionContext /* 上下文。 */ context))
        {
            Debug.LogWarning("[快速反应事件摄像机] 无法读取当前会话上下文，会话继续使用游戏摄像机。", this);
            return;
        }

        if (kind == QTEKind.RearGrab && !CanUseRearGrabCamera(context))
        {
            Debug.Log("[快速反应事件摄像机] 背后环抱镜头只用于普通村民，当前敌人继续使用游戏摄像机。", this);
            return;
        }

        if (!preset.rig.IsConfigured)
        {
            Debug.LogError("[快速反应事件摄像机] 镜头预制件引用不完整，会话继续使用游戏摄像机。", preset.rig);
            return;
        }

        activePreset = preset;
        sessionContext = context;
        activeSessionId = sessionId;
        activePreset.rig.gameObject.SetActive(true);
        CacheFocusBones();
        UpdateFocusTarget(true);
        float initialFieldOfView;
        if (cameraController != null && cameraController.MainCamera != null)
        {
            initialFieldOfView = cameraController.MainCamera.fieldOfView;
        }
        else
        {
            initialFieldOfView = activePreset.profile.holdingFieldOfView;
        }

        activePreset.rig.Prepare(initialFieldOfView);
        grabImpactStartTime = -1f;
        biteImpactStartTime = -1f;
        kickImpactStartTime = -1f;
        feedbackFadeStartTime = -1f;
        orbitSideSign = -1f;
        holdSplinePosition = activePreset.profile.entrySplinePosition;
        failureOrbitBlocked = false;
        frontGrabPathBlocked = false;
        frontGrabContactReceived = false;
        motion = CameraMotion.None;
    }

    private static bool CanUseRearGrabCamera(QTESessionContext context)
    {
        if (context.enemyRoot == null)
        {
            return false;
        }

        VillagerController villager = context.enemyRoot.GetComponentInParent<VillagerController>();
        return villager != null && villager.missionEnemyType == MissionEnemyType.Ganado;
    }

    private void HandlePhaseChanged(int sessionId, QTEPhase phase)
    {
        if (coordinator != null && coordinator.IsJawCapture && coordinator.CurrentSessionId == sessionId
            && (phase == QTEPhase.SuccessResult || phase == QTEPhase.FailureResult))
        {
            TryStartNativeCameraSession(sessionId);
            return;
        }
        if (sessionId == 0 || sessionId != activeSessionId)
        {
            return;
        }
        if (activePreset == null)
        {
            if (sessionContext.kind == QTEKind.KnifeAssassination && phase == QTEPhase.SuccessResult
                && !coordinator.HasNativePairCameraClock(sessionId))
            {
                HandleAssassinationContact(sessionId);
            }
            if (phase is QTEPhase.Exiting or QTEPhase.Completed or QTEPhase.Cancelled)
            {
                ReleaseCamera();
            }
            return;
        }

        switch (phase)
        {
            case QTEPhase.Entering:
                BeginEntry();
                break;
            case QTEPhase.WaitingForInput:
                HoldAtEnd();
                break;
            case QTEPhase.SuccessResult:
                BeginResult(true);
                break;
            case QTEPhase.FailureResult:
                BeginResult(false);
                break;
            case QTEPhase.Exiting:
            case QTEPhase.Completed:
            case QTEPhase.Cancelled:
                ReleaseCamera();
                break;
        }
    }

    private void HandleSessionEnded(QTESessionEndInfo endInfo)
    {
        if (endInfo.sessionId == activeSessionId)
        {
            ReleaseCamera();
        }
    }

    private void HandleBiteContact(int sessionId)
    {
        if (sessionId == 0 || sessionId != activeSessionId || activePreset == null || !cameraTaken)
        {
            return;
        }

        QTECameraRig rig = activePreset.rig;
        QTECameraProfile profile = activePreset.profile;
        if (sessionContext.kind == QTEKind.FrontGrab)
        {
            if (frontGrabContactReceived)
            {
                return;
            }

            frontGrabContactReceived = true;
            biteImpactStartTime = Time.time;
            if (frontGrabPathBlocked)
            {
                motion = CameraMotion.FrontGrabFailureHold;
                return;
            }

            failureSettleStartSplinePosition = rig.SplinePosition;
            motionStartFieldOfView = rig.qteCamera.Lens.FieldOfView;
            motionTargetFieldOfView = profile.frontGrabFailureFieldOfView;
            motionElapsed = 0f;
            motionDuration = Mathf.Max(0.01f, profile.frontGrabFailureContactDuration);
            motion = CameraMotion.FrontGrabFailureContact;
            return;
        }

        if (sessionContext.kind == QTEKind.LegBite)
        {
            biteImpactStartTime = Time.time;
            return;
        }

        if (sessionContext.kind != QTEKind.RearGrab)
        {
            return;
        }

        biteImpactStartTime = Time.time;
        if (failureOrbitBlocked || rig.SplinePosition >= 0.999f)
        {
            return;
        }

        failureSettleStartSplinePosition = rig.SplinePosition;
        motionStartFieldOfView = rig.qteCamera.Lens.FieldOfView;
        motionTargetFieldOfView = profile.failureFieldOfView;
        motionElapsed = 0f;
        motionDuration = Mathf.Max(0.01f, profile.biteContactSettleDuration);
        motion = CameraMotion.FailureContactSettle;
    }

    private void BeginEntry()
    {
        SetupPairRoot();
        QTECameraRig rig = activePreset.rig;
        QTECameraProfile profile = activePreset.profile;
        Camera outputCamera;
        if (cameraController != null)
        {
            outputCamera = cameraController.MainCamera;
        }
        else
        {
            outputCamera = null;
        }

        Vector3 outputPosition;
        if (outputCamera != null)
        {
            outputPosition = outputCamera.transform.position;
        }
        else
        {
            outputPosition = rig.primaryPath.transform.TransformPoint(rig.primaryPath.Spline[0].Position);
        }

        Vector3 outputForward;
        if (outputCamera != null)
        {
            outputForward = outputCamera.transform.forward;
        }
        else
        {
            outputForward = sessionContext.playerRoot.forward;
        }

        rig.ConfigureDynamicEntry(outputPosition, profile.dynamicEntryTangentScale);
        SplineContainer preferredPath = GetPreferredPath(rig, profile);
        UpdateFocusTarget(true);
        SplineContainer alternativePath;
        if (preferredPath == rig.primaryPath)
        {
            alternativePath = rig.fallbackPath;
        }
        else
        {
            alternativePath = rig.primaryPath;
        }

        int primaryScore = ScorePath(preferredPath, profile);
        int fallbackScore = ScorePath(alternativePath, profile);
        bool preferContinuity = primaryScore <= fallbackScore + profile.sidePreferenceScoreTolerance;
        if (sessionContext.kind == QTEKind.RearGrab && outputCamera != null)
        {
            preferContinuity = ScoreRearPath(preferredPath, profile, primaryScore) <=
                ScoreRearPath(alternativePath, profile, fallbackScore);
            rig.splineDolly.enabled = false;
            rig.rotationComposer.enabled = false;
        }
        SplineContainer selectedPath;
        if (preferContinuity)
        {
            selectedPath = preferredPath;
        }
        else
        {
            selectedPath = alternativePath;
        }

        rig.SelectPath(selectedPath);
        if (selectedPath == rig.fallbackPath)
        {
            orbitSideSign = 1f;
        }
        else
        {
            orbitSideSign = -1f;
        }

        failureOrbitBlocked = sessionContext.kind == QTEKind.RearGrab && Mathf.Min(primaryScore, fallbackScore) >= profile.blockedPathScore;
        frontGrabPathBlocked = sessionContext.kind == QTEKind.FrontGrab && Mathf.Min(primaryScore, fallbackScore) >= profile.blockedPathScore;
        if (profile.entryKnotIndex >= 0)
        {
            holdSplinePosition = rig.GetNormalizedPositionAtKnot(profile.entryKnotIndex);
        }
        else
        {
            holdSplinePosition = profile.entrySplinePosition;
        }

        rig.SetSplinePosition(0f);
        rig.resultOffsetRoot.localPosition = Vector3.zero;
        rig.resultOffsetRoot.localRotation = Quaternion.identity;
        float lookDistance = Mathf.Max(2f, Vector3.Distance(outputPosition, rig.focusTarget.position));
        entryLookPoint = outputPosition + outputForward * lookDistance;
        rig.focusTarget.position = entryLookPoint;
        motionStartFieldOfView = rig.qteCamera.Lens.FieldOfView;
        motionTargetFieldOfView = profile.holdingFieldOfView;
        motionElapsed = 0f;
        motionDuration = Mathf.Max(0.01f, profile.entryDuration);
        if (profile.enableCameraFeedback)
        {
            grabImpactStartTime = Time.time + profile.grabImpactDelay;
        }

        nativeExitBlendSeconds = .23f;
        nativeExitBlendStyle = CinemachineBlendDefinition.Styles.EaseInOut;
        cameraTaken = cameraController != null && (sessionContext.kind == QTEKind.RearGrab
            || cameraController.RequestExternalCamera(this, rig.qteCamera, true));
        if (!cameraTaken)
        {
            Debug.LogWarning("[快速反应事件摄像机] 外部镜头正被其他系统占用，本次会话继续使用游戏摄像机。", this);
            ReleaseCamera();
            return;
        }

        motion = CameraMotion.Entering;
    }

    private void HoldAtEnd()
    {
        if (!cameraTaken)
        {
            return;
        }

        activePreset.rig.SetSplinePosition(holdSplinePosition);
        activePreset.rig.SetFieldOfView(activePreset.profile.holdingFieldOfView);
        motionElapsed = 0f;
        motionDuration = Mathf.Max(0.01f, activePreset.profile.holdingDriftDuration);
        motion = CameraMotion.Holding;
    }

    private void BeginResult(bool success)
    {
        if (!cameraTaken)
        {
            return;
        }

        QTECameraRig rig = activePreset.rig;
        QTECameraProfile profile = activePreset.profile;
        Vector3 cameraPosition = rig.qteCamera.State.GetFinalPosition();
        Vector3 focusPosition = rig.focusTarget.position;
        Vector3 away = cameraPosition - focusPosition;
        if (away.sqrMagnitude <= 0.0001f)
        {
            away = -sessionContext.playerRoot.forward;
        }

        away.Normalize();
        resultStartPosition = rig.resultOffsetRoot.position;
        motionStartFieldOfView = rig.qteCamera.Lens.FieldOfView;
        if (success)
        {
            Vector3 lateralOffset;
            if (sessionContext.kind == QTEKind.RearGrab || sessionContext.kind == QTEKind.FrontGrab)
            {
                lateralOffset = rig.pairRoot.right * orbitSideSign * profile.successSideOffset;
            }
            else
            {
                lateralOffset = Vector3.zero;
            }

            resultTargetPosition = resultStartPosition + away * profile.successPullBackDistance + Vector3.up * profile.successVerticalOffset + lateralOffset;
            motionDuration = Mathf.Max(0.01f, profile.successDuration);
            motionTargetFieldOfView = profile.successFieldOfView;
            motion = CameraMotion.Success;
            if (profile.enableCameraFeedback)
            {
                kickImpactStartTime = Time.time + profile.kickImpactDelay;
            }
        }
        else
        {
            if (sessionContext.kind == QTEKind.FrontGrab)
            {
                feedbackFadeStartTime = Time.time;
                frontGrabFailureStartSplinePosition = rig.SplinePosition;
                frontGrabFailureTargetSplinePosition = rig.GetNormalizedPositionAtKnot(profile.frontGrabFailureKnotIndex);
                frontGrabFailurePressureSplinePosition = Mathf.Lerp(frontGrabFailureStartSplinePosition, frontGrabFailureTargetSplinePosition, profile.frontGrabFailurePressureTravel);
                frontGrabFailurePreContactSplinePosition = Mathf.Lerp(frontGrabFailureStartSplinePosition, frontGrabFailureTargetSplinePosition, profile.frontGrabFailurePreContactTravel);
                motionTargetFieldOfView = profile.frontGrabFailureFieldOfView;
                motionElapsed = 0f;
                motionDuration = Mathf.Max(0.01f, profile.frontGrabFailurePressureDuration);
                if (frontGrabPathBlocked)
                {
                    motion = CameraMotion.FrontGrabFailureHold;
                }
                else
                {
                    motion = CameraMotion.FrontGrabFailurePressure;
                }

                return;
            }

            motionTargetFieldOfView = profile.failureFieldOfView;
            if (sessionContext.kind == QTEKind.RearGrab && !failureOrbitBlocked)
            {
                motionDuration = Mathf.Max(0.01f, profile.failureAnticipationDuration);
                motion = CameraMotion.FailureAnticipation;
                feedbackFadeStartTime = Time.time;
                motionElapsed = 0f;
                return;
            }

            resultTargetPosition = resultStartPosition - away * profile.failurePushInDistance + Vector3.up * profile.failureVerticalOffset;
            motionDuration = Mathf.Max(0.01f, profile.failureDuration);
            motion = CameraMotion.FailureFallback;
        }

        feedbackFadeStartTime = Time.time;
        motionElapsed = 0f;
    }

    private void UpdateMotion()
    {
        if (!cameraTaken || activePreset == null)
        {
            return;
        }

        QTECameraRig rig = activePreset.rig;
        QTECameraProfile profile = activePreset.profile;
        switch (motion)
        {
            case CameraMotion.Entering:
            {
                motionElapsed += Time.deltaTime;
                float normalized = Mathf.Clamp01(motionElapsed / motionDuration);
                float curved;
                if (profile.entryCurve != null)
                {
                    curved = profile.entryCurve.Evaluate(normalized);
                }
                else
                {
                    curved = normalized;
                }

                rig.SetSplinePosition(curved * holdSplinePosition);
                rig.SetFieldOfView(Mathf.Lerp(motionStartFieldOfView, motionTargetFieldOfView, curved));
                if (normalized >= 1f)
                {
                    motionElapsed = 0f;
                    motionDuration = Mathf.Max(0.01f, profile.holdingDriftDuration);
                    motion = CameraMotion.Holding;
                }

                break;
            }

            case CameraMotion.Holding:
            {
                if (sessionContext.kind == QTEKind.RearGrab)
                {
                    rig.SetSplinePosition(holdSplinePosition);
                    break;
                }

                if (sessionContext.kind == QTEKind.FrontGrab)
                {
                    rig.SetSplinePosition(holdSplinePosition);
                    break;
                }

                motionElapsed += Time.deltaTime;
                float normalized = Mathf.Clamp01(motionElapsed / motionDuration);
                float curved = normalized * normalized * (3f - 2f * normalized);
                rig.SetSplinePosition(Mathf.Lerp(holdSplinePosition, 1f, curved));
                break;
            }

            case CameraMotion.Success:
            case CameraMotion.FailureFallback:
            {
                motionElapsed += Time.deltaTime;
                float normalized = Mathf.Clamp01(motionElapsed / motionDuration);
                float curved = normalized * normalized * (3f - 2f * normalized);
                rig.resultOffsetRoot.position = Vector3.Lerp(resultStartPosition, resultTargetPosition, curved);
                rig.SetFieldOfView(Mathf.Lerp(motionStartFieldOfView, motionTargetFieldOfView, curved));
                if (normalized >= 1f)
                {
                    motion = CameraMotion.None;
                }

                break;
            }

            case CameraMotion.FailureAnticipation:
            {
                motionElapsed += Time.deltaTime;
                float normalized = Mathf.Clamp01(motionElapsed / motionDuration);
                float curved = normalized * normalized * (3f - 2f * normalized);
                float anticipationEnd = Mathf.Lerp(holdSplinePosition, 1f, profile.failureAnticipationTravel);
                rig.SetSplinePosition(Mathf.Lerp(holdSplinePosition, anticipationEnd, curved));
                rig.SetFieldOfView(Mathf.Lerp(motionStartFieldOfView, motionTargetFieldOfView, curved * 0.25f));
                if (normalized >= 1f)
                {
                    motionElapsed = 0f;
                    motionDuration = Mathf.Max(0.01f, profile.failureOrbitDuration);
                    motionStartFieldOfView = rig.qteCamera.Lens.FieldOfView;
                    motion = CameraMotion.FailureOrbit;
                }

                break;
            }

            case CameraMotion.FailureOrbit:
            {
                motionElapsed += Time.deltaTime;
                float normalized = Mathf.Clamp01(motionElapsed / motionDuration);
                float curved;
                if (profile.failureOrbitCurve != null)
                {
                    curved = profile.failureOrbitCurve.Evaluate(normalized);
                }
                else
                {
                    curved = normalized;
                }

                float orbitStart = Mathf.Lerp(holdSplinePosition, 1f, profile.failureAnticipationTravel);
                rig.SetSplinePosition(Mathf.Lerp(orbitStart, 1f, curved));
                rig.SetFieldOfView(Mathf.Lerp(motionStartFieldOfView, motionTargetFieldOfView, curved));
                if (normalized >= 1f)
                {
                    motion = CameraMotion.FailureHold;
                }

                break;
            }

            case CameraMotion.FailureContactSettle:
            {
                motionElapsed += Time.deltaTime;
                float normalized = Mathf.Clamp01(motionElapsed / motionDuration);
                float curved = normalized * normalized * (3f - 2f * normalized);
                rig.SetSplinePosition(Mathf.Lerp(failureSettleStartSplinePosition, 1f, curved));
                rig.SetFieldOfView(Mathf.Lerp(motionStartFieldOfView, motionTargetFieldOfView, curved));
                if (normalized >= 1f)
                {
                    motion = CameraMotion.FailureHold;
                }

                break;
            }

            case CameraMotion.FailureHold:
                break;
            case CameraMotion.FrontGrabFailurePressure:
            {
                motionElapsed += Time.deltaTime;
                float normalized = Mathf.Clamp01(motionElapsed / motionDuration);
                float curved = normalized * normalized * (3f - 2f * normalized);
                rig.SetSplinePosition(Mathf.Lerp(frontGrabFailureStartSplinePosition, frontGrabFailurePressureSplinePosition, curved));
                rig.SetFieldOfView(Mathf.Lerp(motionStartFieldOfView, motionTargetFieldOfView, curved * 0.22f));
                if (normalized >= 1f)
                {
                    motionElapsed = 0f;
                    motionDuration = Mathf.Max(0.01f, profile.frontGrabFailureOrbitDuration);
                    motionStartFieldOfView = rig.qteCamera.Lens.FieldOfView;
                    motion = CameraMotion.FrontGrabFailureOrbit;
                }

                break;
            }

            case CameraMotion.FrontGrabFailureOrbit:
            {
                motionElapsed += Time.deltaTime;
                float normalized = Mathf.Clamp01(motionElapsed / motionDuration);
                float curved;
                if (profile.failureOrbitCurve != null)
                {
                    curved = profile.failureOrbitCurve.Evaluate(normalized);
                }
                else
                {
                    curved = normalized;
                }

                rig.SetSplinePosition(Mathf.Lerp(frontGrabFailurePressureSplinePosition, frontGrabFailurePreContactSplinePosition, curved));
                rig.SetFieldOfView(Mathf.Lerp(motionStartFieldOfView, motionTargetFieldOfView, curved * 0.82f));
                if (normalized >= 1f)
                {
                    motion = CameraMotion.FrontGrabFailureHold;
                }

                break;
            }

            case CameraMotion.FrontGrabFailureContact:
            {
                motionElapsed += Time.deltaTime;
                float normalized = Mathf.Clamp01(motionElapsed / motionDuration);
                float curved = normalized * normalized * (3f - 2f * normalized);
                rig.SetSplinePosition(Mathf.Lerp(failureSettleStartSplinePosition, frontGrabFailureTargetSplinePosition, curved));
                rig.SetFieldOfView(Mathf.Lerp(motionStartFieldOfView, motionTargetFieldOfView, curved));
                if (normalized >= 1f)
                {
                    motion = CameraMotion.FrontGrabFailureHold;
                }

                break;
            }

            case CameraMotion.FrontGrabFailureHold:
                if (frontGrabContactReceived && !frontGrabPathBlocked)
                {
                    rig.SetSplinePosition(frontGrabFailureTargetSplinePosition);
                }

                break;
        }
    }

    private void SetupPairRoot()
    {
        Vector3 forward = sessionContext.enemyRoot.position - sessionContext.playerRoot.position;
        forward.y = 0f;
        if (forward.sqrMagnitude <= 0.0001f)
        {
            forward = sessionContext.playerRoot.forward;
        }

        forward.Normalize();
        activePreset.rig.pairRoot.SetPositionAndRotation(sessionContext.playerRoot.position, Quaternion.LookRotation(forward, Vector3.up));
        activePreset.rig.resultOffsetRoot.localPosition = Vector3.zero;
        activePreset.rig.resultOffsetRoot.localRotation = Quaternion.identity;
    }

    private void CacheFocusBones()
    {
        playerUpperChest = GetHumanBone(sessionContext.playerAnimator, HumanBodyBones.UpperChest);
        playerHips = GetHumanBone(sessionContext.playerAnimator, HumanBodyBones.Hips);
        playerNeck = GetHumanBone(sessionContext.playerAnimator, HumanBodyBones.Neck);
        playerHead = GetHumanBone(sessionContext.playerAnimator, HumanBodyBones.Head);
        playerLeftLowerLeg = GetHumanBone(sessionContext.playerAnimator, HumanBodyBones.LeftLowerLeg);
        playerRightLowerLeg = GetHumanBone(sessionContext.playerAnimator, HumanBodyBones.RightLowerLeg);
        playerLeftUpperLeg = GetHumanBone(sessionContext.playerAnimator, HumanBodyBones.LeftUpperLeg);
        playerRightUpperLeg = GetHumanBone(sessionContext.playerAnimator, HumanBodyBones.RightUpperLeg);
        enemyChest = GetHumanBone(sessionContext.enemyAnimator, HumanBodyBones.Chest);
        enemyHead = GetHumanBone(sessionContext.enemyAnimator, HumanBodyBones.Head);
    }

    private void UpdateFocusTarget(bool immediate)
    {
        if (activePreset == null)
        {
            return;
        }

        QTECameraProfile profile = activePreset.profile;
        if (profile.focusMode == QTECameraFocusMode.LegBiteInteractionCenter
            || profile.focusMode == QTECameraFocusMode.HighLegBiteInteractionCenter)
        {
            SelectLowerLegIfNeeded(profile);
        }

        Vector3 desired = QTECameraFocusSolver.ResolveDesiredFocus(
            profile,
            activePreset.rig.pairRoot,
            sessionContext.playerRoot,
            sessionContext.enemyRoot,
            playerUpperChest,
            playerHips,
            playerNeck,
            playerHead,
            playerLeftUpperLeg,
            playerRightUpperLeg,
            selectedLowerLeg,
            playerLeftLowerLeg,
            enemyChest,
            enemyHead,
            biteLegSideSign,
            IsFailureMotion(),
            IsFrontGrabFailureMotion(),
            motion == CameraMotion.Success);
        ApplyFocusPosition(desired, profile, immediate);
    }

    private void ApplyFocusPosition(Vector3 desired, QTECameraProfile profile, bool immediate)
    {
        bool useEntryCurve = (sessionContext.kind == QTEKind.RearGrab || sessionContext.kind == QTEKind.FrontGrab)
            && motion == CameraMotion.Entering;
        focusSolver.ApplyFocusPosition(
            activePreset.rig.focusTarget,
            desired,
            profile,
            useEntryCurve,
            entryLookPoint,
            motionElapsed,
            motionDuration,
            immediate,
            Time.deltaTime);
    }

    private bool IsFailureMotion()
    {
        return motion == CameraMotion.FailureAnticipation || motion == CameraMotion.FailureOrbit || motion == CameraMotion.FailureContactSettle || motion == CameraMotion.FailureHold || motion == CameraMotion.FailureFallback || IsFrontGrabFailureMotion();
    }

    private bool IsFrontGrabFailureMotion()
    {
        return motion == CameraMotion.FrontGrabFailurePressure || motion == CameraMotion.FrontGrabFailureOrbit || motion == CameraMotion.FrontGrabFailureContact || motion == CameraMotion.FrontGrabFailureHold;
    }

    private void SelectLowerLegIfNeeded(QTECameraProfile profile)
    {
        selectedLowerLeg = QTECameraFocusSolver.SelectLowerLeg(
            profile,
            selectedLowerLeg,
            playerLeftLowerLeg,
            playerRightLowerLeg,
            enemyHead,
            sessionContext.enemyRoot);
    }

    private SplineContainer GetPreferredPath(QTECameraRig rig, QTECameraProfile profile)
    {
        if ((sessionContext.kind == QTEKind.RearGrab || sessionContext.kind == QTEKind.FrontGrab) && cameraController != null && cameraController.MainCamera != null)
        {
            float side = Vector3.Dot(cameraController.MainCamera.transform.position - sessionContext.playerRoot.position, rig.pairRoot.right);
            if (side >= 0f)
            {
                return rig.fallbackPath;
            }
            else
            {
                return rig.primaryPath;
            }
        }

        if (profile.focusMode != QTECameraFocusMode.LegBiteInteractionCenter && profile.focusMode != QTECameraFocusMode.HighLegBiteInteractionCenter)
        {
            return rig.primaryPath;
        }

        SelectLowerLegIfNeeded(profile);
        if (selectedLowerLeg != null)
        {
            float side = Vector3.Dot(selectedLowerLeg.position - sessionContext.playerRoot.position, rig.pairRoot.right);
            if (side >= 0f)
            {
                biteLegSideSign = 1f;
            }
            else
            {
                biteLegSideSign = -1f;
            }
        }

        if (biteLegSideSign >= 0f)
        {
            return rig.fallbackPath;
        }
        else
        {
            return rig.primaryPath;
        }
    }

    private void UpdateCameraFeedback()
    {
        if (activePreset == null || !cameraTaken)
        {
            return;
        }

        QTECameraProfile profile = activePreset.profile;
        QTECameraRig rig = activePreset.rig;
        if (!profile.enableCameraFeedback)
        {
            rig.ResetCameraFeedback();
            return;
        }

        Vector3 offset = Vector3.zero;
        float dutch = 0f;
        float now = Time.time;
        float feedbackSideSign;
        if (sessionContext.kind == QTEKind.RearGrab || sessionContext.kind == QTEKind.FrontGrab)
        {
            feedbackSideSign = orbitSideSign;
        }
        else
        {
            feedbackSideSign = biteLegSideSign;
        }

        if (motion == CameraMotion.Holding)
        {
            float noiseFade;
            if (feedbackFadeStartTime < 0f)
            {
                noiseFade = 1f;
            }
            else
            {
                noiseFade = Mathf.Clamp01(1f - (now - feedbackFadeStartTime) / profile.feedbackRecoveryDuration);
            }

            float noiseTime = now * profile.holdNoiseFrequency;
            float horizontal = Mathf.PerlinNoise(activeSessionId * 0.31f, noiseTime) - 0.5f;
            float vertical = Mathf.PerlinNoise(activeSessionId * 0.73f, noiseTime + 17.3f) - 0.5f;
            offset += new Vector3(horizontal * profile.holdNoisePosition * 2f, vertical * profile.holdNoisePosition * 2f, 0f) * noiseFade;
            dutch += feedbackSideSign * horizontal * profile.holdNoiseDutch * 2f * noiseFade;
        }

        AddImpactFeedback(ref offset, ref dutch, grabImpactStartTime, profile.grabImpactDuration, new Vector3(feedbackSideSign * profile.grabImpactSideOffset, -profile.grabImpactVerticalOffset, 0f), feedbackSideSign * profile.grabImpactDutch, now);
        AddImpactFeedback(ref offset, ref dutch, biteImpactStartTime, profile.biteImpactDuration, new Vector3(orbitSideSign * profile.biteImpactSideOffset, -profile.biteImpactVerticalOffset, 0f), orbitSideSign * profile.biteImpactDutch, now);
        AddImpactFeedback(ref offset, ref dutch, kickImpactStartTime, profile.kickImpactDuration, new Vector3(feedbackSideSign * profile.kickImpactSideOffset, 0.01f, 0.015f), feedbackSideSign * profile.kickImpactDutch, now);
        rig.SetCameraFeedback(offset, dutch);
    }

    private static void AddImpactFeedback(ref Vector3 offset, ref float dutch, float startTime, float duration, Vector3 peakOffset, float peakDutch, float now)
    {
        if (startTime < 0f || now < startTime)
        {
            return;
        }

        float normalized = (now - startTime) / Mathf.Max(0.01f, duration);
        if (normalized >= 1f)
        {
            return;
        }

        float envelope = 1f - normalized;
        offset += peakOffset * envelope;
        dutch += peakDutch * envelope;
    }

    private int ScorePath(SplineContainer path, QTECameraProfile profile)
    {
        return focusSolver.ScorePath(
            path,
            profile,
            activePreset.rig.focusTarget.position,
            sessionContext.playerRoot,
            sessionContext.enemyRoot);
    }

    private bool IsParticipantCollider(Collider candidate)
    {
        return QTECameraFocusSolver.IsParticipantCollider(candidate, sessionContext.playerRoot, sessionContext.enemyRoot);
    }

    private void ReleaseCamera()
    {
        PreserveBlendContextForFrame();
        ResetNativeCameraSession();
        assassinationEntryTime = -1f;
        assassinationContactTime = -1f;
        if (cameraTaken && cameraController != null)
        {
            cameraController.ReleaseExternalCamera(this, true);
        }

        cameraTaken = false;
        motion = CameraMotion.None;
        activeSessionId = 0;
        sessionContext = default;
        grabScreenSide = 0;
        focusSolver.Reset();
        playerUpperChest = null;
        playerHips = null;
        playerNeck = null;
        playerHead = null;
        playerLeftUpperLeg = null;
        playerRightUpperLeg = null;
        playerLeftLowerLeg = null;
        playerRightLowerLeg = null;
        selectedLowerLeg = null;
        enemyChest = null;
        enemyHead = null;
        grabImpactStartTime = -1f;
        biteImpactStartTime = -1f;
        kickImpactStartTime = -1f;
        feedbackFadeStartTime = -1f;
        biteLegSideSign = -1f;
        orbitSideSign = -1f;
        holdSplinePosition = 1f;
        failureSettleStartSplinePosition = 0f;
        frontGrabFailureStartSplinePosition = 0f;
        frontGrabFailurePressureSplinePosition = 0f;
        frontGrabFailurePreContactSplinePosition = 0f;
        frontGrabFailureTargetSplinePosition = 0f;
        entryLookPoint = Vector3.zero;
        failureOrbitBlocked = false;
        frontGrabPathBlocked = false;
        frontGrabContactReceived = false;
        if (activePreset != null && activePreset.rig != null)
        {
            activePreset.rig.resultOffsetRoot.localPosition = Vector3.zero;
            activePreset.rig.resultOffsetRoot.localRotation = Quaternion.identity;
            activePreset.rig.ResetCameraFeedback();
            activePreset.rig.qteCamera.Priority = 0;
            activePreset.rig.qteCamera.enabled = false;
            activePreset.rig.gameObject.SetActive(false);
        }

        activePreset = null;
    }

    private static Transform GetHumanBone(Animator animator, HumanBodyBones bone)
    {
        return AnimatorBoneBindings.Resolve(animator, bone);
    }

    private static Vector3 GetBonePosition(Transform preferred, Transform fallback, Transform root, float fallbackHeight)
    {
        return QTECameraFocusSolver.GetBonePosition(preferred, fallback, root, fallbackHeight);
    }
}
