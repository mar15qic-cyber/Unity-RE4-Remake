using System.Collections.Generic;
using UnityEngine;

/// <summary>玩家楼梯斜坡辅助运动：在连续台阶上提供平滑的贴面抬升与下阶承接，避免碰撞胶囊卡顿。</summary>
[DefaultExecutionOrder(1200)]
public class LeonPlayerStairRampRuntime : MonoBehaviour
{
    private const float playerEntryPadding = 0.96f;
    private const float playerVerticalLowerPadding = 2.10f;
    private const float playerVerticalUpperPadding = 3.10f;
    private const float playerSurfaceClearance = 0.035f;
    private const float preferredStepHeight = 0.24f;
    private const float stepSupportThickness = 0.08f;
    private const float playerUpProbeDepth = 0.42f;
    private const float playerDownProbeDepth = 0.36f;
    private const float playerUpVerticalSpeedMinimum = 0.85f;
    private const float playerUpVerticalSpeedMaximum = 2.35f;
    private const float playerDownVerticalSpeedMaximum = 2.80f;
    private const float playerVerticalCorrectionGain = 7.5f;
    private const float playerAxisInputDeadZone = 0.12f;
    private const float playerHighExitUpFadeDistance = 0.58f;
    private const float playerHighExitUpStopDistance = 0.22f;
    private const float playerVerticalAssistPadding = 0.36f;
    [Header("楼梯分段与踏面")]
    public RampSource[] rampSources;
    [Header("场景内已有敌人")]
    [UnityEngine.Serialization.FormerlySerializedAs("初始角色")]
    [UnityEngine.InspectorName("初始角色")]
    public VillagerController[] initialCharacter;
    private readonly HashSet<VillagerController> character = new HashSet<VillagerController>();
    private readonly List<Collider> characterCollision = new List<Collider>();
    private bool hasPrepare;
    private static LeonPlayerStairRampRuntime instance;
    private readonly List<Collider> rampColliders = new List<Collider>();
    private readonly List<Collider> enemyIgnoredColliders = new List<Collider>();
    internal static LeonPlayerStairRampRuntime CurrentStair => instance;

    private CapsuleCollider lowerRowCapsule;
    private PhysicsMaterial originalCapsuleMaterial, lowerRowMaterial;
    private double lowerRowPhysicsTimestamp;
    private float nextEnemyRefreshTime;
    public static void EnsureSceneRamps()
    {
        global::LeonPlayerStairRampRuntime receiverValue1 = instance;
        if (!global::System.Object.ReferenceEquals(receiverValue1, null))
        {
            receiverValue1.PrepareTraversal();
        }
    }

    internal static void RegisterCharacter(VillagerController enemy)
    {
        if (instance != null && enemy != null)
        {
            instance.character.Add(enemy);
        }
    }

    internal static void RemoveCharacter(VillagerController enemy)
    {
        if (instance != null)
        {
            instance.character.Remove(enemy);
        }
    }

    internal string ConfigurationError()
    {
        if (rampSources == null || rampSources.Length == 0)
        {
            return nameof(rampSources);
        }

        var name = new HashSet<string>();
        foreach (var segment in rampSources)
        {
            if (segment == null || string.IsNullOrWhiteSpace(segment.rampName) || !name.Add(segment.rampName))
            {
                return "分段名称";
            }

            if (!(segment.thickness > 0f && segment.minimumWidth > 0f))
            {
                return segment.rampName + ".厚度或宽度";
            }

            if (segment.surface == null || segment.surface.gameObject.scene != gameObject.scene ||
                segment.surfaceSize.x <= 0f || segment.surfaceSize.y <= 0f)
            {
                return segment.rampName + ".踏面引用或尺寸";
            }
        }

        return null;
    }

    internal void PrepareTraversal()
    {
        if (hasPrepare || ConfigurationError() != null)
        {
            return;
        }

        hasPrepare = true;
        if (initialCharacter != null)
        {
            foreach (var enemy in initialCharacter)
            {
                if (enemy != null)
                {
                    character.Add(enemy);
                }
            }
        }

        RefreshRamps();
    }

    public static bool ApplyPlayerMotionAssist(LeonController controller, Rigidbody body, CapsuleCollider capsule, Vector3 moveDirection)
    {
        global::LeonActionMotionDriver executor;
        if (controller != null)
        {
            executor = controller.GetComponent<LeonActionMotionDriver>();
        }
        else
        {
            executor = null;
        }

        // 按原顺序缓存的实参里昂玩家控制器。
        global::LeonController argumentValue4 = controller;
        global::UnityEngine.Rigidbody argumentValue5 = body;
        global::UnityEngine.CapsuleCollider argumentValue6 = capsule;
        global::UnityEngine.Vector3 argumentValue7 = moveDirection;
        global::LeonActionMotionDriver argumentValue8 = executor;
        // 分支选出的执行器的当前运动凭证。
        global::GameArchitecture.MotionControlToken selectedValue3;
        if (executor != null)
        {
            selectedValue3 = executor.CurrentMotionToken;
        }
        else
        {
            selectedValue3 = default;
        }

        return ApplyPlayerMotionAssist(argumentValue4, argumentValue5, argumentValue6, argumentValue7, argumentValue8, selectedValue3);
    }

    public static bool ApplyPlayerMotionAssist(LeonController controller, Rigidbody body, CapsuleCollider capsule, Vector3 moveDirection, LeonActionMotionDriver executor, GameArchitecture.MotionControlToken token)
    {
        if (controller == null || body == null || capsule == null || executor == null || token.Source != GameArchitecture.MotionSource.NormalMovement)
        {
            return false;
        }

        return instance != null && instance.hasPrepare && instance.ApplyPlayerMotionAssistInternal(controller, body, capsule, moveDirection, executor, token);
    }

    private void OnEnable() => instance = this;
    private void OnDisable()
    {
        RestoreCapsuleFriction();
        if (lowerRowMaterial)
        {
            Destroy(lowerRowMaterial);
        }

        if (instance == this)
        {
            instance = null;
        }
    }

    private void FixedUpdate()
    {
        if (lowerRowCapsule && lowerRowPhysicsTimestamp != Time.fixedTimeAsDouble)
        {
            RestoreCapsuleFriction();
        }
    }

    private void UseLowerRowFriction(CapsuleCollider capsule)
    {
        lowerRowPhysicsTimestamp = Time.fixedTimeAsDouble;
        if (lowerRowCapsule == capsule && capsule.sharedMaterial == lowerRowMaterial)
        {
            return;
        }

        RestoreCapsuleFriction();
        originalCapsuleMaterial = capsule.sharedMaterial;
        if (!lowerRowMaterial)
        {
            lowerRowMaterial = new PhysicsMaterial("下楼通行");
        }

        lowerRowMaterial.staticFriction = lowerRowMaterial.dynamicFriction = 0f;
        lowerRowMaterial.frictionCombine = PhysicsMaterialCombine.Minimum;
        global::UnityEngine.PhysicsMaterial assignmentReceiver9 = lowerRowMaterial;
        if (originalCapsuleMaterial)
        {
            assignmentReceiver9.bounciness = originalCapsuleMaterial.bounciness;
        }
        else
        {
            assignmentReceiver9.bounciness = 0f;
        }

        global::UnityEngine.PhysicsMaterial assignmentReceiver11 = lowerRowMaterial;
        if (originalCapsuleMaterial)
        {
            assignmentReceiver11.bounceCombine = originalCapsuleMaterial.bounceCombine;
        }
        else
        {
            assignmentReceiver11.bounceCombine = PhysicsMaterialCombine.Average;
        }

        lowerRowCapsule = capsule;
        capsule.sharedMaterial = lowerRowMaterial;
    }

    private void RestoreCapsuleFriction()
    {
        if (lowerRowCapsule && lowerRowCapsule.sharedMaterial == lowerRowMaterial)
        {
            lowerRowCapsule.sharedMaterial = originalCapsuleMaterial;
        }

        lowerRowCapsule = null;
        originalCapsuleMaterial = null;
    }

    private void Update()
    {
        if (Time.time < nextEnemyRefreshTime)
        {
            return;
        }

        nextEnemyRefreshTime = Time.time + 0.5f;
        RefreshEnemyCollisionIgnores();
    }

    private void RefreshRamps()
    {
        rampColliders.Clear();
        enemyIgnoredColliders.Clear();
        for (int i = 0; i < rampSources.Length; i++)
        {
            RefreshRamp(rampSources[i]);
        }

        RefreshEnemyCollisionIgnores();
    }

    private void RefreshRamp(RampSource source)
    {
        GameObject ramp = FindOrCreateChild(source.rampName);
        BoxCollider rampBox = ramp.GetComponent<BoxCollider>();
        if (rampBox == null)
        {
            rampBox = ramp.AddComponent<BoxCollider>();
        }

        Transform surface = source.surface;
        Vector3 center = surface.position + surface.up * (source.surfaceLift - source.thickness * 0.5f);
        ramp.transform.SetPositionAndRotation(center, surface.rotation);
        ramp.transform.localScale = Vector3.one;
        ramp.layer = 0;
        rampBox.center = Vector3.zero;
        rampBox.size = new Vector3(Mathf.Max(source.minimumWidth, source.surfaceSize.x + source.widthPadding),
            source.thickness, source.surfaceSize.y + source.lengthPadding);
        rampBox.isTrigger = true;

        ramp.SetActive(true);
        rampColliders.Add(rampBox);
        enemyIgnoredColliders.Add(rampBox);
        if (source.createsSideGuards)
        {
            RefreshSideGuards(ramp, rampBox);
        }

        RefreshStepSupports(ramp, rampBox);
    }

    private GameObject FindOrCreateChild(string objectName)
    {
        Transform child = transform.Find(objectName);
        if (child != null)
        {
            return child.gameObject;
        }

        GameObject childObject = new GameObject(objectName);
        childObject.transform.SetParent(transform, false);
        return childObject;
    }

    private void RefreshSideGuards(GameObject ramp, BoxCollider rampBox)
    {
        ConfigureSideGuard(ramp, rampBox, "LeftGuard", -1f);
        ConfigureSideGuard(ramp, rampBox, "RightGuard", 1f);
    }

    private void ConfigureSideGuard(GameObject ramp, BoxCollider rampBox, string guardName, float side)
    {
        Transform child = ramp.transform.Find(guardName);
        GameObject guard;
        if (child != null)
        {
            guard = child.gameObject;
        }
        else
        {
            guard = new GameObject(guardName);
        }

        guard.transform.SetParent(ramp.transform, false);
        guard.transform.localPosition = Vector3.zero;
        guard.transform.localRotation = Quaternion.identity;
        guard.transform.localScale = Vector3.one;
        guard.layer = ramp.layer;
        BoxCollider guardBox = guard.GetComponent<BoxCollider>();
        if (guardBox == null)
        {
            guardBox = guard.AddComponent<BoxCollider>();
        }

        Vector3 scale = ResolveScale(ramp.transform);
        float localThickness = 0.18f / Mathf.Max(0.001f, Mathf.Abs(scale.x));
        float localHeight = 1.80f / Mathf.Max(0.001f, Mathf.Abs(scale.y));
        float localBase = -0.10f / Mathf.Max(0.001f, Mathf.Abs(scale.y));
        float localLengthPadding = 0.65f / Mathf.Max(0.001f, Mathf.Abs(scale.z));
        float localSideOffset = rampBox.size.x * 0.5f + localThickness * 0.5f - 0.04f / Mathf.Max(0.001f, Mathf.Abs(scale.x));
        guardBox.center = new Vector3(rampBox.center.x + side * localSideOffset, rampBox.center.y + localBase + localHeight * 0.5f, rampBox.center.z);
        guardBox.size = new Vector3(localThickness, localHeight, rampBox.size.z + localLengthPadding);
        guardBox.isTrigger = true;
        enemyIgnoredColliders.Add(guardBox);
    }

    private void RefreshStepSupports(GameObject ramp, BoxCollider rampBox)
    {
        Transform supportRoot = ramp.transform.Find("StepSupports");
        GameObject supportRootObject;
        if (supportRoot != null)
        {
            supportRootObject = supportRoot.gameObject;
        }
        else
        {
            supportRootObject = new GameObject("StepSupports");
        }

        supportRootObject.transform.SetParent(ramp.transform, false);
        supportRootObject.transform.localPosition = Vector3.zero;
        supportRootObject.transform.localRotation = Quaternion.identity;
        supportRootObject.transform.localScale = Vector3.one;
        if (!TryResolveRampEnds(rampBox, out Vector3 /* 低点。 */ lowPoint, out Vector3 /* 高点。 */ highPoint, out _, out _))
        {
            supportRootObject.SetActive(false);
            return;
        }

        supportRootObject.SetActive(true);
        int stepCount = ResolveStepCount(lowPoint.y, highPoint.y);
        int supportCount = stepCount + 1;
        Vector3 horizontalForward = Vector3.ProjectOnPlane(highPoint - lowPoint, Vector3.up);
        if (horizontalForward.sqrMagnitude <= 0.0001f)
        {
            horizontalForward = Vector3.ProjectOnPlane(ramp.transform.forward, Vector3.up);
        }

        if (horizontalForward.sqrMagnitude <= 0.0001f)
        {
            horizontalForward = Vector3.forward;
        }

        horizontalForward.Normalize();
        Quaternion supportRotation = Quaternion.LookRotation(horizontalForward, Vector3.up);
        float horizontalLength = Vector3.Distance(Vector3.ProjectOnPlane(lowPoint, Vector3.up), Vector3.ProjectOnPlane(highPoint, Vector3.up));
        float supportDepth = Mathf.Max(0.18f, horizontalLength / Mathf.Max(1, supportCount));
        float supportWidth = ResolveWorldWidth(rampBox);
        float rise = highPoint.y - lowPoint.y;
        for (int i = 0; i < supportCount; i++)
        {
            GameObject support = FindOrCreateStepSupport(supportRootObject.transform, i);
            BoxCollider supportBox = support.GetComponent<BoxCollider>();
            if (supportBox == null)
            {
                supportBox = support.AddComponent<BoxCollider>();
            }

            float progress;
            if (supportCount <= 1)
            {
                progress = 0f;
            }
            else
            {
                progress = (i + 0.5f) / supportCount;
            }

            Vector3 basePoint = Vector3.Lerp(lowPoint, highPoint, progress);
            float topY = lowPoint.y + rise * (i / Mathf.Max(1f, stepCount));
            Vector3 center = new Vector3(basePoint.x, topY - stepSupportThickness * 0.5f, basePoint.z);
            support.transform.SetPositionAndRotation(center, supportRotation);
            support.transform.localScale = Vector3.one;
            support.layer = ramp.layer;
            supportBox.center = Vector3.zero;
            supportBox.size = new Vector3(supportWidth, stepSupportThickness, supportDepth);
            supportBox.isTrigger = true;
            support.SetActive(true);
            enemyIgnoredColliders.Add(supportBox);
        }

        for (int i = supportCount; i < supportRootObject.transform.childCount; i++)
        {
            supportRootObject.transform.GetChild(i).gameObject.SetActive(false);
        }
    }

    private static GameObject FindOrCreateStepSupport(Transform root, int index)
    {
        string objectName = "StepSupport_" + index.ToString("00");
        Transform child = root.Find(objectName);
        if (child != null)
        {
            return child.gameObject;
        }

        GameObject support = new GameObject(objectName);
        support.transform.SetParent(root, false);
        return support;
    }

    private void RefreshEnemyCollisionIgnores()
    {
        if (enemyIgnoredColliders.Count == 0)
        {
            return;
        }

        foreach (var enemy in character)
        {
            if (enemy == null)
            {
                continue;
            }

            enemy.GetComponentsInChildren(true, characterCollision);
            for (int rampIndex = 0; rampIndex < enemyIgnoredColliders.Count; rampIndex++)
            {
                Collider ramp = enemyIgnoredColliders[rampIndex];
                if (ramp == null)
                {
                    continue;
                }

                for (int colliderIndex = 0; colliderIndex < characterCollision.Count; colliderIndex++)
                {
                    Collider enemyCollider = characterCollision[colliderIndex];
                    if (enemyCollider == null || enemyCollider == ramp)
                    {
                        continue;
                    }

                    Physics.IgnoreCollision(ramp, enemyCollider, true);
                }
            }
        }
    }

    private bool ApplyPlayerMotionAssistInternal(LeonController controller, Rigidbody body, CapsuleCollider capsule, Vector3 moveDirection, LeonActionMotionDriver executor, GameArchitecture.MotionControlToken token)
    {
        if (rampColliders.Count == 0 || controller.currentState == LeonState.Dead || controller.currentState == LeonState.QTE || controller.currentState == LeonState.Traversing)
        {
            return false;
        }

        if (!TryFindPlayerRamp(body.position, capsule, out BoxCollider /* 斜坡。 */ ramp, out Vector3 /* 局部位置。 */ localPosition))
        {
            return false;
        }

        Vector3 center = ramp.center;
        Vector3 halfSize = ramp.size * 0.5f;
        float coreBottom = center.z - halfSize.z;
        float coreTop = center.z + halfSize.z;
        float localBottom = coreBottom - playerEntryPadding;
        float localTop = coreTop + playerEntryPadding;
        if (!TryResolveStairInput(ramp, moveDirection, out float /* 轴输入。 */ axisInput, out bool /* 是否移动中目标高侧边。 */ movingToHighSide))
        {
            return true;
        }

        if (!IsInsideLocalRange(localPosition.z, coreBottom - playerVerticalAssistPadding, coreTop + playerVerticalAssistPadding))
        {
            return true;
        }

        if (!movingToHighSide)
        {
            UseLowerRowFriction(capsule);
        }

        float probeDepth;
        if (movingToHighSide)
        {
            probeDepth = playerUpProbeDepth;
        }
        else
        {
            probeDepth = playerDownProbeDepth;
        }

        float probeLocalZ = Mathf.Clamp(localPosition.z + Mathf.Sign(axisInput) * probeDepth, localBottom, localTop);
        Vector3 probeLocalPosition = localPosition;
        probeLocalPosition.z = probeLocalZ;
        float surfaceY = ResolveSteppedSurfaceY(ramp, probeLocalPosition);
        float bottomOffset = ResolveCapsuleBottomOffset(capsule);
        float targetRootY = surfaceY - bottomOffset + playerSurfaceClearance;
        Vector3 velocity = body.linearVelocity;
        float heightDelta = targetRootY - body.position.y;
        if (movingToHighSide && heightDelta > 0.015f)
        {
            float exitScale = ResolveHighExitUpAssistScale(ramp, localPosition);
            if (exitScale <= 0.001f)
            {
                if (velocity.y > 0f)
                {
                    velocity.y = 0f;
                }

                executor.CommitSpeed(token, velocity);
                return true;
            }

            velocity.y = Mathf.Max(velocity.y, Mathf.Clamp(heightDelta * playerVerticalCorrectionGain, playerUpVerticalSpeedMinimum, playerUpVerticalSpeedMaximum) * exitScale);
        }
        else if (!movingToHighSide && heightDelta < -0.015f)
        {
            // 只沿楼梯坡度向下跟随。慢走时朝下一踏面强压胶囊会使阶面摩擦抵消水平步速。
            Vector3 slopeAxis = ramp.transform.forward;
            float slopeRatio = Mathf.Abs(slopeAxis.y) / Mathf.Max(.01f, Vector3.ProjectOnPlane(slopeAxis, Vector3.up).magnitude);
            float lowerRowSpeed = Mathf.Abs(Vector3.Dot(velocity, Vector3.ProjectOnPlane(slopeAxis, Vector3.up).normalized)) * slopeRatio;
            velocity.y = Mathf.Min(velocity.y, -Mathf.Min(lowerRowSpeed, playerDownVerticalSpeedMaximum));
        }

        executor.CommitSpeed(token, velocity);
        return true;
    }

    private static float ResolveHighExitUpAssistScale(BoxCollider ramp, Vector3 localPosition)
    {
        if (!TryResolveRampEnds(ramp, out _, out _, out float /* 低局部深度。 */ lowLocalZ, out float /* 高局部深度。 */ highLocalZ))
        {
            return 1f;
        }

        float directionToHighSide = Mathf.Sign(highLocalZ - lowLocalZ);
        if (Mathf.Approximately(directionToHighSide, 0f))
        {
            return 1f;
        }

        Vector3 scale = ResolveScale(ramp.transform);
        float remainingDistance = (highLocalZ - localPosition.z) * directionToHighSide * Mathf.Abs(scale.z);
        if (remainingDistance <= playerHighExitUpStopDistance)
        {
            return 0f;
        }

        if (remainingDistance >= playerHighExitUpFadeDistance)
        {
            return 1f;
        }

        return Mathf.InverseLerp(playerHighExitUpStopDistance, playerHighExitUpFadeDistance, remainingDistance);
    }

    private static bool IsInsideLocalRange(float value, float edgeA, float edgeB)
    {
        float min = Mathf.Min(edgeA, edgeB);
        float max = Mathf.Max(edgeA, edgeB);
        return value >= min && value <= max;
    }

    private static bool TryResolveStairInput(BoxCollider ramp, Vector3 moveDirection, out float axisInput, out bool movingToHighSide)
    {
        axisInput = 0f;
        movingToHighSide = false;
        Vector3 flatMove = Vector3.ProjectOnPlane(moveDirection, Vector3.up);
        if (flatMove.sqrMagnitude <= 0.0001f)
        {
            return false;
        }

        Vector3 localMove = ramp.transform.InverseTransformDirection(flatMove.normalized);
        axisInput = Mathf.Clamp(localMove.z, -1f, 1f);
        if (Mathf.Abs(axisInput) <= playerAxisInputDeadZone)
        {
            return false;
        }

        if (!TryResolveRampEnds(ramp, out _, out _, out float /* 低局部深度。 */ lowLocalZ, out float /* 高局部深度。 */ highLocalZ))
        {
            movingToHighSide = axisInput > 0f;
            return true;
        }

        float directionToHighSide = Mathf.Sign(highLocalZ - lowLocalZ);
        if (Mathf.Approximately(directionToHighSide, 0f))
        {
            movingToHighSide = axisInput > 0f;
            return true;
        }

        movingToHighSide = Mathf.Sign(axisInput) == directionToHighSide;
        return true;
    }

    private bool TryFindPlayerRamp(Vector3 playerPosition, CapsuleCollider capsule, out BoxCollider bestRamp, out Vector3 bestLocalPosition)
    {
        bestRamp = null;
        bestLocalPosition = Vector3.zero;
        float bestScore = float.MaxValue;
        float radius = ResolveCapsuleRadius(capsule);
        for (int i = 0; i < rampColliders.Count; i++)
        {
            BoxCollider ramp = rampColliders[i] as BoxCollider;
            if (ramp == null || !ramp.enabled || !ramp.gameObject.activeInHierarchy)
            {
                continue;
            }

            Vector3 local = ramp.transform.InverseTransformPoint(playerPosition);
            Vector3 center = ramp.center;
            Vector3 halfSize = ramp.size * 0.5f;
            Vector3 scale = ResolveScale(ramp.transform);
            float localRadius = radius / Mathf.Max(0.001f, Mathf.Abs(scale.x));
            float lateralLimit = halfSize.x + Mathf.Max(0.24f, localRadius);
            float lengthLimit = halfSize.z + playerEntryPadding;
            float verticalOffset = local.y - center.y;
            if (Mathf.Abs(local.x - center.x) > lateralLimit || Mathf.Abs(local.z - center.z) > lengthLimit || verticalOffset < -playerVerticalLowerPadding || verticalOffset > playerVerticalUpperPadding)
            {
                continue;
            }

            float overflowZ = Mathf.Max(0f, Mathf.Abs(local.z - center.z) - halfSize.z);
            float score = Mathf.Abs(local.x - center.x) + overflowZ * 0.5f + Mathf.Abs(verticalOffset) * 0.05f;
            if (score >= bestScore)
            {
                continue;
            }

            bestScore = score;
            bestRamp = ramp;
            bestLocalPosition = local;
        }

        return bestRamp != null;
    }

    private static float ResolveCapsuleRadius(CapsuleCollider capsule)
    {
        Vector3 scale = capsule.transform.lossyScale;
        switch (capsule.direction)
        {
            case 0:
                return capsule.radius * Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            case 2:
                return capsule.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y));
            default:
                return capsule.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
        }
    }

    internal bool TryReadFootTread(Vector3 foot, float reach, out float height)
    {
        height = 0f;
        float best = reach;
        bool found = false;
        foreach (Collider collider in rampColliders)
        {
            if (!(collider is BoxCollider ramp) || !ramp.enabled || !ramp.gameObject.activeInHierarchy)
            {
                continue;
            }
            Vector3 local = ramp.transform.InverseTransformPoint(foot);
            Vector3 offset = local - ramp.center;
            if (Mathf.Abs(offset.x) > ramp.size.x * 0.5f || Mathf.Abs(offset.z) > ramp.size.z * 0.5f)
            {
                continue;
            }
            float tread = ResolveSteppedSurfaceY(ramp, local);
            float difference = Mathf.Abs(foot.y - tread);
            if (difference <= best)
            {
                found = true;
                best = difference;
                height = tread;
            }
        }
        return found;
    }

    private static float ResolveSteppedSurfaceY(BoxCollider ramp, Vector3 localPosition)
    {
        if (!TryResolveRampEnds(ramp, out Vector3 /* 低点。 */ lowPoint, out Vector3 /* 高点。 */ highPoint, out float /* 低局部深度。 */ lowLocalZ, out float /* 高局部深度。 */ highLocalZ))
        {
            Vector3 center = ramp.center;
            Vector3 halfSize = ramp.size * 0.5f;
            Vector3 fallback = ramp.transform.TransformPoint(new Vector3(localPosition.x, center.y + halfSize.y, localPosition.z));
            return fallback.y;
        }

        int stepCount = ResolveStepCount(lowPoint.y, highPoint.y);
        float progress = Mathf.InverseLerp(lowLocalZ, highLocalZ, localPosition.z);
        int stepIndex = Mathf.Clamp(Mathf.FloorToInt(progress * stepCount + 0.0001f), 0, stepCount);
        return Mathf.Lerp(lowPoint.y, highPoint.y, stepIndex / Mathf.Max(1f, stepCount));
    }

    private static bool TryResolveRampEnds(BoxCollider ramp, out Vector3 lowPoint, out Vector3 highPoint, out float lowLocalZ, out float highLocalZ)
    {
        lowPoint = Vector3.zero;
        highPoint = Vector3.zero;
        lowLocalZ = 0f;
        highLocalZ = 0f;
        if (ramp == null)
        {
            return false;
        }

        Vector3 center = ramp.center;
        Vector3 halfSize = ramp.size * 0.5f;
        float surfaceLocalY = center.y + halfSize.y;
        float negativeZ = center.z - halfSize.z;
        float positiveZ = center.z + halfSize.z;
        Vector3 negativePoint = ramp.transform.TransformPoint(new Vector3(center.x, surfaceLocalY, negativeZ));
        Vector3 positivePoint = ramp.transform.TransformPoint(new Vector3(center.x, surfaceLocalY, positiveZ));
        if (negativePoint.y <= positivePoint.y)
        {
            lowPoint = negativePoint;
            highPoint = positivePoint;
            lowLocalZ = negativeZ;
            highLocalZ = positiveZ;
        }
        else
        {
            lowPoint = positivePoint;
            highPoint = negativePoint;
            lowLocalZ = positiveZ;
            highLocalZ = negativeZ;
        }

        return true;
    }

    private static int ResolveStepCount(float lowY, float highY)
    {
        float rise = Mathf.Abs(highY - lowY);
        if (rise <= 0.001f)
        {
            return 1;
        }

        return Mathf.Clamp(Mathf.RoundToInt(rise / preferredStepHeight), 1, 24);
    }

    private static float ResolveWorldWidth(BoxCollider ramp)
    {
        if (ramp == null)
        {
            return 1f;
        }

        Vector3 scale = ResolveScale(ramp.transform);
        return Mathf.Max(0.3f, ramp.size.x * Mathf.Abs(scale.x));
    }

    private static float ResolveCapsuleBottomOffset(CapsuleCollider capsule)
    {
        Vector3 scale = capsule.transform.lossyScale;
        switch (capsule.direction)
        {
            case 0:
                return capsule.center.x * scale.x - capsule.height * Mathf.Abs(scale.x) * 0.5f;
            case 2:
                return capsule.center.z * scale.z - capsule.height * Mathf.Abs(scale.z) * 0.5f;
            default:
                return capsule.center.y * scale.y - capsule.height * Mathf.Abs(scale.y) * 0.5f;
        }
    }

    private static Vector3 ResolveScale(Transform target)
    {
        Vector3 scale = target.lossyScale;
        if (Mathf.Abs(scale.x) <= 0.001f)
        {
            scale.x = 1f;
        }

        if (Mathf.Abs(scale.y) <= 0.001f)
        {
            scale.y = 1f;
        }

        if (Mathf.Abs(scale.z) <= 0.001f)
        {
            scale.z = 1f;
        }

        return scale;
    }

    [System.Serializable]
    public sealed class RampSource
    {
        [Tooltip("踏面中心与朝向。前轴沿上行方向，上轴垂直于踏面。")]
        public Transform surface;
        [Tooltip("场景踏面的宽度和长度，单位为米。")]
        public Vector2 surfaceSize;
        public string rampName;
        public float minimumWidth;
        public float widthPadding;
        public float lengthPadding;
        public float surfaceLift;
        public float thickness;
        /// <summary>是否创建的侧边防守集合。</summary>
        public bool createsSideGuards;
    }
}
