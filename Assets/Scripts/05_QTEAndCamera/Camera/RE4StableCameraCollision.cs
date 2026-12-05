using Unity.Cinemachine;
using UnityEngine;

/// <summary>
/// 从稳定上身观察点到期望镜头位置执行三自由度连续避障求解。
/// 优先忽略敌人与动态刚体，顶头时下压高度、贴墙时内收肩位并平滑舒展恢复。
/// </summary>
[DisallowMultipleComponent]
sealed class RE4StableCameraCollision : CinemachineExtension
{
    private const float AbsoluteMinimumCameraDistance = 0.12f;
    private readonly CameraCollisionSolver solver = new CameraCollisionSolver();
    private RE4RThirdPersonCamera gameplayDriver;
    private Transform followTarget;
    private CinemachineThirdPersonFollow thirdPersonFollow;
    private LayerMask collisionMask;
    private float cameraRadius;
    private float safetySkin;
    private float focusHeightRatio;
    private float releaseDelay;
    private float recoveryDamping;
    private float minimumExternalDistance;

    internal CameraCollisionSolver.DebugSnapshot LastSnapshot
    {
        get { return solver.LastSnapshot; }
    }

    public void Configure(
        RE4RThirdPersonCamera driver,
        Transform target,
        CinemachineThirdPersonFollow follow,
        LayerMask mask,
        float radius,
        float skin,
        float heightRatio,
        float obstructionReleaseDelay,
        float obstructionRecoveryDamping,
        float externalDistance)
    {
        gameplayDriver = driver;
        followTarget = target;
        thirdPersonFollow = follow;
        collisionMask = mask;
        cameraRadius = Mathf.Max(0.05f, radius);
        safetySkin = Mathf.Max(0f, skin);
        focusHeightRatio = Mathf.Clamp(heightRatio, 0.5f, 1f);
        releaseDelay = Mathf.Max(0f, obstructionReleaseDelay);
        recoveryDamping = Mathf.Max(0.01f, obstructionRecoveryDamping);
        minimumExternalDistance = Mathf.Max(AbsoluteMinimumCameraDistance, externalDistance);
        ResetCollisionState();
        enabled = true;
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        ResetCollisionState();
    }

    protected override void PostPipelineStageCallback(
        CinemachineVirtualCameraBase vcam,
        CinemachineCore.Stage stage,
        ref CameraState state,
        float deltaTime)
    {
        if (stage == CinemachineCore.Stage.Finalize && gameplayDriver != null)
        {
            gameplayDriver.KeepUpperBodyInFrame(ref state, deltaTime);
            return;
        }

        if (stage != CinemachineCore.Stage.Body || followTarget == null || thirdPersonFollow == null)
        {
            return;
        }

        if (gameplayDriver != null)
        {
            Vector3 basePosition = state.GetCorrectedPosition();
            Vector3 raisedPosition = gameplayDriver.PlaceShoulderCamera(
                in state,
                basePosition,
                deltaTime,
                vcam.PreviousStateIsValid);
            state.RawPosition += raisedPosition - basePosition;
        }

        if (collisionMask.value == 0)
        {
            if (gameplayDriver != null)
            {
                gameplayDriver.SetCollisionCompressionRatio(0f);
            }

            return;
        }

        Vector3 up;
        if (state.ReferenceUp.sqrMagnitude > 0.001f)
        {
            up = state.ReferenceUp.normalized;
        }
        else
        {
            up = Vector3.up;
        }

        Vector3 focusPosition;
        if (gameplayDriver != null)
        {
            focusPosition = gameplayDriver.ReadStableCollisionFocusPosition(up);
        }
        else
        {
            float focusHeight = Mathf.Max(0f, thirdPersonFollow.VerticalArmLength) * focusHeightRatio;
            focusPosition = followTarget.position + up * focusHeight;
        }

        Vector3 desiredPosition = state.GetCorrectedPosition();
        float near = Mathf.Max(0.01f, state.Lens.NearClipPlane);
        float halfHeight = near * Mathf.Tan(state.Lens.FieldOfView * Mathf.Deg2Rad * 0.5f);
        float nearPlaneRadius = Mathf.Max(
            cameraRadius,
            Mathf.Sqrt(near * near + halfHeight * halfHeight * (1f + state.Lens.Aspect * state.Lens.Aspect)));

        CameraCollisionSolver.SolveSettings settings;
        Transform playerRoot = null;
        WindowTraversalPoint activeWindow = null;
        bool inPassage = false;
        float exitEaseWeight = 0f;
        float aimShoulderLockWeight = 0f;

        if (gameplayDriver != null)
        {
            settings = gameplayDriver.ReadCollisionSolverSettings();
            playerRoot = gameplayDriver.ControllerTransform;
            activeWindow = gameplayDriver.ActiveTraversalWindow;
            inPassage = gameplayDriver.PassageCameraWeight > 0.01f;
            exitEaseWeight = gameplayDriver.ExitEaseWeight;
            aimShoulderLockWeight = gameplayDriver.AimShoulderLockWeight;
        }
        else
        {
            settings = CameraCollisionSolver.SolveSettings.CreateDefault();
            settings.releaseDelay = releaseDelay;
            settings.normalRecoveryDamping = recoveryDamping;
        }

        float actualShoulderOffset = Mathf.Max(0f, Vector3.Dot(desiredPosition - focusPosition, followTarget.right));
        float effectiveDesiredShoulderOffset = thirdPersonFollow.ShoulderOffset.x;
        if (gameplayDriver != null && gameplayDriver.PistolFramingWeight > 0.001f)
        {
            effectiveDesiredShoulderOffset = Mathf.Lerp(
                effectiveDesiredShoulderOffset,
                actualShoulderOffset,
                gameplayDriver.PistolFramingWeight);
        }

        CameraCollisionSolver.SolveRequest request = new CameraCollisionSolver.SolveRequest
        {
            focusPosition = focusPosition,
            desiredPosition = desiredPosition,
            referenceUp = up,
            cameraRight = followTarget.right,
            desiredShoulderOffset = effectiveDesiredShoulderOffset,
            cameraRadius = cameraRadius,
            safetySkin = safetySkin,
            nearPlaneRadius = nearPlaneRadius,
            minimumDistance = MinimumDistance,
            collisionMask = collisionMask.value,
            playerRoot = playerRoot,
            activeWindow = activeWindow,
            inPassage = inPassage,
            exitEaseWeight = exitEaseWeight,
            deltaTime = deltaTime,
            resetState = !vcam.PreviousStateIsValid,
            aimShoulderLockWeight = aimShoulderLockWeight
        };

        Vector3 correctedPosition = solver.Solve(in request, in settings);
        if (gameplayDriver != null)
        {
            gameplayDriver.SetCollisionCompressionRatio(solver.CompressionRatio);
        }

        state.RawPosition += correctedPosition - desiredPosition;
    }

    private float MinimumDistance
    {
        get { return Mathf.Max(AbsoluteMinimumCameraDistance, minimumExternalDistance); }
    }

    private void ResetCollisionState()
    {
        solver.Reset();
        if (gameplayDriver != null)
        {
            gameplayDriver.SetCollisionCompressionRatio(0f);
        }
    }
}
