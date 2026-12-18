using System;
using System.Collections.Generic;
using RootMotion.FinalIK;
using UnityEngine;

/// <summary>
/// 里昂手指最终反向动力学控制器。
/// 手臂由现有的 LimbIK 控制，本组件只负责手指链、武器目标点和动作阶段权重。
/// </summary>
[DefaultExecutionOrder(9999)]
public class LeonFingerIKController : MonoBehaviour
{
    /// <summary>手部手指骨骼槽位索引。</summary>
    private enum FingerSlot
    {
        RightIndex,
        RightMiddle,
        RightRing,
        RightPinky,
        RightThumb,
        LeftIndex,
        LeftMiddle,
        LeftRing,
        LeftPinky,
        LeftThumb
    }

    private sealed class FingerBinding
    {
        public FingerSlot slot;
        public Transform bone1;
        public Transform bone2;
        public Transform bone3;
        public Transform tip;
        public bool isLeft;
        public Transform target;
        public int solverIndex = -1;
    }

    private sealed class FingerTargetSet
    {
        public WeaponType weapon;
        public Transform weaponRoot;
        public Transform targetRoot;
        public readonly Dictionary<FingerSlot, Transform> targets = new();
    }

    [Header("最终反向动力学组件")]
    [SerializeField]
    private FingerRig fingerRig;
    [Tooltip("开启后在控制台输出手指反向动力学初始化及武器目标建立日志")]
    [SerializeField]
    private bool enableDebugLog;
    [Header("权重过渡")]
    [SerializeField, Range(0f, 30f)]
    private float weightTransitionSpeed = 12f;
    [SerializeField, Range(0.05f, 0.5f)]
    private float weightTransitionDuration = 0.16f;
    [SerializeField, Range(0f, 1f)]
    private float stableWeight = 0.9f;
    [SerializeField, Range(0f, 1f)]
    private float reloadWeight = 0.35f;
    [SerializeField, Range(0f, 1f)]
    private float transitionWeight = 0.2f;
    [Header("长枪左手")]
    [SerializeField, Range(0f, 1f)]
    private float rifleLeftFingerWeight = 0.98f;
    [Header("手枪左手包握")]
    [Range(0f, 1f)]
    [UnityEngine.Serialization.FormerlySerializedAs("手枪左手手指权重")]
    [UnityEngine.InspectorName("手枪左手手指权重")]
    public float pistolLeftHandFingerWeight = 0.98f;
    [Range(0f, 1f)]
    [UnityEngine.Serialization.FormerlySerializedAs("手枪左手末节旋转权重")]
    [UnityEngine.InspectorName("手枪左手末节旋转权重")]
    public float pistolLeftHandEndSectionRotationWeight = 0.15f;
    [Range(0f, 1f)]
    [UnityEngine.Serialization.FormerlySerializedAs("手枪左手拇指旋转权重")]
    [UnityEngine.InspectorName("手枪左手拇指旋转权重")]
    public float pistolLeftHandThumbRotationWeight = 0.7f;
    /// <summary>是否捕获缺失的武器目标列表。</summary>
    [Header("目标点配置")]
    [SerializeField]
    private bool captureMissingWeaponTargets = true;
    /// <summary>是否显示生成的目标列表。</summary>
    [SerializeField]
    private bool showGeneratedTargets = false;
    [Header("序列化目标")]
    [SerializeField]
    private WeaponType serializedTargetWeapon = WeaponType.Pistol;
    private readonly List<FingerBinding> bindings = new();
    private readonly Dictionary<WeaponType, FingerTargetSet> targetSets = new();
    private readonly HashSet<WeaponType> missingWeaponRoots = new();
    private Animator animator;
    private LeonController controller;
    private LeonCombat combat;
    private LeonAnimRig animRig;
    /// <summary>当前玩家动画动作协调器。</summary>
    private LeonAnimationActionCoordinator coordinator;
    private LeonWeaponVisualController weaponVisualController;
    private float currentWeight;
    private float weightVelocity;
    private WeaponType lastWeapon = (WeaponType)(-1);
    private bool initialized;
    public float CurrentWeight => currentWeight;
    public bool IsInitialized => initialized;
    public int ConfiguredFingerCount => bindings.Count;

    void Start()
    {
        animator = GetComponent<Animator>();
        controller = GetComponent<LeonController>();
        combat = GetComponent<LeonCombat>();
        animRig = GetComponent<LeonAnimRig>();
        coordinator = GetComponent<LeonAnimationActionCoordinator>();
        weaponVisualController = GetComponent<LeonWeaponVisualController>();
        DisableLegacyFingerOverride();
        TryInitialize();
    }

    void LateUpdate()
    {
        WeaponType weapon = GetCurrentWeapon();
        bool ladderOwnsFingers = coordinator != null && coordinator.IsLadderActionActive;
        bool knifeOwnsFingers = combat != null && combat.knifeModule != null && combat.knifeModule.Active;
        bool usesAuthoredWeaponFingers = weapon == WeaponType.SpringfieldM1903 || ProjectileBase.IsThrowable(weapon);
        if (usesAuthoredWeaponFingers)
        {
            if (fingerRig != null && fingerRig.weight > 0f)
            {
                foreach (Finger finger in fingerRig.fingers)
                {
                    finger.weight = 0f;
                }
            }
            // 使用剪辑内的手型，切入时清除前一把武器的手指约束。
            lastWeapon = weapon;
        }
        if (usesAuthoredWeaponFingers || ladderOwnsFingers || knifeOwnsFingers || controller != null && controller.IsHeldByTrap)
        {
            if (fingerRig != null)
            {
                fingerRig.weight = 0;
            }

            currentWeight = 0;
            weightVelocity = 0;
            return;
        }

        if (!initialized && !TryInitialize())
        {
            return;
        }

        if (fingerRig == null)
        {
            return;
        }

        bool allowRuntimeCapture = CanCaptureRuntimeTargets();
        if (weapon != lastWeapon)
        {
            lastWeapon = weapon;
            EnsureWeaponTargetSet(weapon, allowRuntimeCapture);
            weightVelocity = 0f;
        }

        if (!targetSets.ContainsKey(weapon))
        {
            EnsureWeaponTargetSet(weapon, allowRuntimeCapture);
        }

        float targetWeight = EvaluateTargetWeight(weapon);
        currentWeight = Mathf.SmoothDamp(currentWeight, targetWeight, ref weightVelocity, Mathf.Max(0.01f, weightTransitionDuration), Mathf.Max(0.01f, weightTransitionSpeed), Time.deltaTime);
        if (Mathf.Abs(currentWeight - targetWeight) < 0.001f)
        {
            currentWeight = targetWeight;
            weightVelocity = 0f;
        }

        // 总权重只在逐指权重中应用一次，避免平方后在高权重区突然锁死。
        fingerRig.weight = 1f;
        ApplyFingerWeights(weapon, currentWeight);
    }

    private bool TryInitialize()
    {
        if (animator == null)
        {
            animator = GetComponent<Animator>();
        }

        EnsureFingerRig();
        ConfigureFingerRig();
        if (fingerRig == null || bindings.Count == 0)
        {
            return false;
        }

        fingerRig.weight = 0f;
        currentWeight = 0f;
        weightVelocity = 0f;
        initialized = true;
        if (enableDebugLog)
        {
            Debug.Log($"[里昂手指反向动力学] 已配置 {bindings.Count} 根手指，目标将在对应武器首次使用时建立。", this);
        }
        return true;
    }

    [ContextMenu("重新捕获当前武器手指目标")]
    public void RebuildCurrentWeaponTargets()
    {
        WeaponType weapon = GetCurrentWeapon();
        if (!Application.isPlaying)
        {
            animator = GetComponent<Animator>();
            EnsureFingerRig();
            if (bindings.Count == 0)
            {
                ConfigureFingerRig();
            }

            CapturePersistentWeaponTargets(weapon);
            targetSets.Remove(weapon);
            EnsureWeaponTargetSet(weapon);
            WriteWeaponTargetsToFingerRig(weapon);
            return;
        }

        if (targetSets.TryGetValue(weapon, out FingerTargetSet /* 旧集合。 */ oldSet))
        {
            if (oldSet.targetRoot != null)
            {
                DestroySafe(oldSet.targetRoot.gameObject);
            }

            targetSets.Remove(weapon);
        }

        EnsureWeaponTargetSet(weapon);
    }

    [ContextMenu("创建并保存全部武器手指目标")]
    public void CreatePersistentWeaponTargets()
    {
        if (Application.isPlaying)
        {
            return;
        }

        animator = GetComponent<Animator>();
        EnsureFingerRig();
        ConfigureFingerRig();
        CapturePersistentWeaponTargets(WeaponType.Pistol);
        CapturePersistentWeaponTargets(WeaponType.Rifle);
        CapturePersistentWeaponTargets(WeaponType.Shotgun);
        CapturePersistentWeaponTargets(WeaponType.Knife);
        targetSets.Clear();
        WriteWeaponTargetsToFingerRig(serializedTargetWeapon);
        Debug.Log("[里昂手指反向动力学] 已创建可保存的手枪、步枪和刀具逐指目标，请保存当前场景或预制件。", this);
    }

    public bool CreatePersistentTargetsForWeapon(WeaponType weapon)
    {
        if (Application.isPlaying)
        {
            return false;
        }

        animator = GetComponent<Animator>();
        if (weaponVisualController == null)
        {
            weaponVisualController = GetComponent<LeonWeaponVisualController>();
        }

        EnsureFingerRig();
        ConfigureFingerRig();
        CapturePersistentWeaponTargets(weapon);
        targetSets.Remove(weapon);
        EnsureWeaponTargetSet(weapon, false);
        return WriteWeaponTargetsToFingerRig(weapon);
    }

    /// <summary>
    /// 将编辑器当前选择的武器目标写入 FingerRig 的可序列化 target 字段。
    /// 播放模式下改为写入当前实际武器，保证切换武器时仍然能够更新目标。
    /// </summary>
    public bool WriteCurrentWeaponTargetsToFingerRig()
    {
        if (!Application.isPlaying)
        {
            animator = GetComponent<Animator>();
            EnsureFingerRig();
            if (bindings.Count == 0)
            {
                ConfigureFingerRig();
            }
        }

        WeaponType weapon;
        if (Application.isPlaying)
        {
            weapon = GetCurrentWeapon();
        }
        else
        {
            weapon = serializedTargetWeapon;
        }

        return WriteWeaponTargetsToFingerRig(weapon);
    }

    private void DisableLegacyFingerOverride()
    {
        FingerPoseOverride legacy = GetComponent<FingerPoseOverride>();
        if (legacy != null)
        {
            legacy.enabled = false;
            if (enableDebugLog)
            {
                Debug.Log("[里昂手指反向动力学] 已停用旧版手指骨骼覆盖脚本。", this);
            }
        }
    }

    private void EnsureFingerRig()
    {
        if (fingerRig == null)
        {
            fingerRig = GetComponent<FingerRig>();
        }

        if (fingerRig == null)
        {
            fingerRig = gameObject.AddComponent<FingerRig>();
        }
    }

    private void ConfigureFingerRig()
    {
        bindings.Clear();
        fingerRig.fingers = Array.Empty<Finger>();
        Transform rightHand;
        if (animator != null)
        {
            rightHand = AnimatorBoneBindings.Resolve(animator, HumanBodyBones.RightHand);
        }
        else
        {
            rightHand = null;
        }

        Transform leftHand;
        if (animator != null)
        {
            leftHand = AnimatorBoneBindings.Resolve(animator, HumanBodyBones.LeftHand);
        }
        else
        {
            leftHand = null;
        }

        AddFingerBinding(FingerSlot.RightIndex, rightHand, false, "arm right finger index a", "arm right finger index a/arm right finger index b", "arm right finger index a/arm right finger index b/arm right finger index c", "arm right finger index a/arm right finger index b/arm right finger index c_end", true);
        AddFingerBinding(FingerSlot.RightMiddle, rightHand, false, "arm right finger middle a", "arm right finger middle a/arm right finger middle b", "arm right finger middle a/arm right finger middle b/arm right finger middle c", "arm right finger middle a/arm right finger middle b/arm right finger middle c_end", true);
        AddFingerBinding(FingerSlot.RightRing, rightHand, false, "arm right palm/arm right finger ring a", "arm right palm/arm right finger ring a/arm right finger ring b", "arm right palm/arm right finger ring a/arm right finger ring b/arm right finger ring c", "arm right palm/arm right finger ring a/arm right finger ring b/arm right finger ring c_end", true);
        AddFingerBinding(FingerSlot.RightPinky, rightHand, false, "arm right palm/arm right finger pinky a", "arm right palm/arm right finger pinky a/arm right finger pinky b", "arm right palm/arm right finger pinky a/arm right finger pinky b/arm right finger pinky c", "arm right palm/arm right finger pinky a/arm right finger pinky b/arm right finger pinky c_end", true);
        AddFingerBinding(FingerSlot.RightThumb, rightHand, false, "arm right finger thumb a", "arm right finger thumb a/arm right finger thumb b", "arm right finger thumb a/arm right finger thumb b/arm right finger thumb c", "arm right finger thumb a/arm right finger thumb b/arm right finger thumb c_end", false);
        AddFingerBinding(FingerSlot.LeftIndex, leftHand, true, "arm left finger index a", "arm left finger index a/arm left finger index b", "arm left finger index a/arm left finger index b/arm left finger index c", "arm left finger index a/arm left finger index b/arm left finger index c_end", true);
        AddFingerBinding(FingerSlot.LeftMiddle, leftHand, true, "arm left finger middle a", "arm left finger middle a/arm left finger middle b", "arm left finger middle a/arm left finger middle b/arm left finger middle c", "arm left finger middle a/arm left finger middle b/arm left finger middle c_end", true);
        AddFingerBinding(FingerSlot.LeftRing, leftHand, true, "arm left palm/arm left finger ring a", "arm left palm/arm left finger ring a/arm left finger ring b", "arm left palm/arm left finger ring a/arm left finger ring b/arm left finger ring c", "arm left palm/arm left finger ring a/arm left finger ring b/arm left finger ring c_end", true);
        AddFingerBinding(FingerSlot.LeftPinky, leftHand, true, "arm left palm/arm left finger pinky a", "arm left palm/arm left finger pinky a/arm left finger pinky b", "arm left palm/arm left finger pinky a/arm left finger pinky b/arm left finger pinky c", "arm left palm/arm left finger pinky a/arm left finger pinky b/arm left finger pinky c_end", true);
        AddFingerBinding(FingerSlot.LeftThumb, leftHand, true, "arm left finger thumb a", "arm left finger thumb a/arm left finger thumb b", "arm left finger thumb a/arm left finger thumb b/arm left finger thumb c", "arm left finger thumb a/arm left finger thumb b/arm left finger thumb c_end", false);
    }

    private void AddFingerBinding(FingerSlot slot, Transform hand, bool isLeft, string bone1Path, string bone2Path, string bone3Path, string tipPath, bool useOneRotationDegree)
    {
        if (hand == null)
        {
            return;
        }

        // 骨骼1。
        Transform bone1 = hand.Find(bone1Path);
        // 骨骼2。
        Transform bone2 = hand.Find(bone2Path);
        // 骨骼3。
        Transform bone3 = hand.Find(bone3Path);
        Transform tip = hand.Find(tipPath);
        if (tip == null && bone3 != null)
        {
            tip = bone3;
        }

        if (bone1 == null || bone2 == null || tip == null)
        {
            Debug.LogWarning($"[里昂手指反向动力学] 无法绑定手指：{slot}。", this);
            return;
        }

        fingerRig.AddFinger(bone1, bone2, bone3, tip);
        int solverIndex = fingerRig.fingers.Length - 1;
        Finger finger = fingerRig.fingers[solverIndex];
        finger.weight = 0f;
        global::RootMotion.FinalIK.Finger assignmentReceiver4 = finger;
        if (useOneRotationDegree)
        {
            assignmentReceiver4.rotationWeight = 0.85f;
        }
        else
        {
            assignmentReceiver4.rotationWeight = 0.7f;
        }

        global::RootMotion.FinalIK.Finger assignmentReceiver6 = finger;
        if (useOneRotationDegree)
        {
            assignmentReceiver6.rotationDOF = Finger.DOF.One;
        }
        else
        {
            assignmentReceiver6.rotationDOF = Finger.DOF.Three;
        }

        finger.fixBone1Twist = true;
        bindings.Add(new FingerBinding { slot = slot, bone1 = bone1, bone2 = bone2, bone3 = bone3, tip = tip, isLeft = isLeft, solverIndex = solverIndex });
    }

    private void EnsureWeaponTargetSet(WeaponType weapon, bool allowRuntimeCapture = true)
    {
        if (targetSets.ContainsKey(weapon))
        {
            return;
        }

        Transform weaponRoot = FindWeaponRoot(weapon);
        if (weaponRoot == null)
        {
            if (missingWeaponRoots.Add(weapon))
            {
                Debug.LogWarning($"[里昂手指反向动力学] 找不到 {weapon} 的武器模型，暂不建立目标点。", this);
            }

            return;
        }

        Transform persistentTargetRoot = FindDeepChild(weaponRoot, GetTargetRootName(weapon));
        if (persistentTargetRoot != null)
        {
            FingerTargetSet persistentSet = CreateTargetSetFromRoot(weapon, weaponRoot, persistentTargetRoot);
            if (persistentSet.targets.Count > 0)
            {
                targetSets.Add(weapon, persistentSet);
                return;
            }
        }

        if (!allowRuntimeCapture || !captureMissingWeaponTargets || !Application.isPlaying)
        {
            return;
        }

        GameObject targetRootObject = new GameObject($"手指目标_{weapon}");
        Transform targetRoot = targetRootObject.transform;
        targetRoot.SetParent(weaponRoot, false);
        targetRoot.localPosition = Vector3.zero;
        targetRoot.localRotation = Quaternion.identity;
        targetRoot.localScale = Vector3.one;
        targetRoot.gameObject.SetActive(showGeneratedTargets);
        FingerTargetSet set = new FingerTargetSet
        {
            weapon = weapon,
            weaponRoot = weaponRoot,
            targetRoot = targetRoot
        };
        foreach (FingerBinding binding in bindings)
        {
            GameObject targetObject = new GameObject(GetFingerTargetName(binding.slot));
            Transform target = targetObject.transform;
            target.SetParent(targetRoot, false);
            target.SetPositionAndRotation(binding.tip.position, binding.tip.rotation);
            set.targets[binding.slot] = target;
            binding.target = target;
        }

        targetSets.Add(weapon, set);
        if (enableDebugLog)
        {
            Debug.Log($"[里昂手指反向动力学] 已为 {weapon} 建立 {set.targets.Count} 个武器跟随目标。", this);
        }
    }

    private void CapturePersistentWeaponTargets(WeaponType weapon)
    {
        Transform weaponRoot = FindWeaponRoot(weapon);
        if (weaponRoot == null)
        {
            return;
        }

        Transform targetRoot = FindDeepChild(weaponRoot, GetTargetRootName(weapon));
        if (targetRoot == null)
        {
            GameObject targetRootObject = new GameObject(GetTargetRootName(weapon));
            targetRoot = targetRootObject.transform;
            targetRoot.SetParent(weaponRoot, false);
            targetRoot.localPosition = Vector3.zero;
            targetRoot.localRotation = Quaternion.identity;
            targetRoot.localScale = Vector3.one;
        }

        targetRoot.gameObject.SetActive(true);
        foreach (FingerBinding binding in bindings)
        {
            Transform target = FindDeepChild(targetRoot, GetFingerTargetName(binding.slot));
            if (target == null)
            {
                GameObject targetObject = new GameObject(GetFingerTargetName(binding.slot));
                target = targetObject.transform;
                target.SetParent(targetRoot, false);
            }

            target.SetPositionAndRotation(binding.tip.position, binding.tip.rotation);
        }
    }

    private FingerTargetSet CreateTargetSetFromRoot(WeaponType weapon, Transform weaponRoot, Transform targetRoot)
    {
        FingerTargetSet set = new FingerTargetSet
        {
            weapon = weapon,
            weaponRoot = weaponRoot,
            targetRoot = targetRoot
        };
        foreach (FingerBinding binding in bindings)
        {
            Transform target = FindDeepChild(targetRoot, GetFingerTargetName(binding.slot));
            if (target == null)
            {
                continue;
            }

            set.targets[binding.slot] = target;
            binding.target = target;
        }

        return set;
    }

    private bool WriteWeaponTargetsToFingerRig(WeaponType weapon)
    {
        if (fingerRig == null)
        {
            return false;
        }

        if (!targetSets.TryGetValue(weapon, out FingerTargetSet /* 集合。 */ set))
        {
            EnsureWeaponTargetSet(weapon);
            targetSets.TryGetValue(weapon, out set);
        }

        if (set == null)
        {
            return false;
        }

        bool wroteAnyTarget = false;
        foreach (FingerBinding binding in bindings)
        {
            if (binding.solverIndex < 0 || binding.solverIndex >= fingerRig.fingers.Length)
            {
                continue;
            }

            if (!set.targets.TryGetValue(binding.slot, out Transform /* 目标变换节点。 */ target))
            {
                continue;
            }

            fingerRig.fingers[binding.solverIndex].target = target;
            binding.target = target;
            wroteAnyTarget = true;
        }

        return wroteAnyTarget;
    }

    private void ApplyFingerWeights(WeaponType weapon, float masterWeight)
    {
        if (fingerRig == null)
        {
            return;
        }

        targetSets.TryGetValue(weapon, out FingerTargetSet /* 集合。 */ set);
        foreach (FingerBinding binding in bindings)
        {
            if (binding.solverIndex < 0 || binding.solverIndex >= fingerRig.fingers.Length)
            {
                continue;
            }

            Finger finger = fingerRig.fingers[binding.solverIndex];
            bool supportFinger = binding.isLeft && (weapon == WeaponType.Rifle || weapon == WeaponType.Shotgun);
            bool thumb = binding.slot == FingerSlot.LeftThumb || binding.slot == FingerSlot.RightThumb;
            // 包握护木时允许指根修正侧偏，降低末节旋转对指链的扭转牵制。
            global::RootMotion.FinalIK.Finger assignmentReceiver8 = // 包握护木时允许指根修正侧偏，降低末节旋转对指链的扭转牵制。
 finger;
            if (supportFinger || thumb)
            {
                assignmentReceiver8.rotationDOF = Finger.DOF.Three;
            }
            else
            {
                assignmentReceiver8.rotationDOF = Finger.DOF.One;
            }

            global::RootMotion.FinalIK.Finger assignmentReceiver10 = finger;
            if (supportFinger)
            {
                assignmentReceiver10.rotationWeight = 0.4f;
            }
            else
            {
                if (thumb)
                {
                    assignmentReceiver10.rotationWeight = 0.7f;
                }
                else
                {
                    assignmentReceiver10.rotationWeight = 0.85f;
                }
            }

            if (weapon == WeaponType.Pistol && binding.isLeft)
            {
                // 副手包住主手与握把，允许指根侧偏，避免单轴约束把手指扭开。
                finger.rotationDOF = Finger.DOF.Three;
                global::RootMotion.FinalIK.Finger assignmentReceiver13 = finger;
                if (thumb)
                {
                    assignmentReceiver13.rotationWeight = pistolLeftHandThumbRotationWeight;
                }
                else
                {
                    assignmentReceiver13.rotationWeight = pistolLeftHandEndSectionRotationWeight;
                }
            }

            if (set != null && set.targets.TryGetValue(binding.slot, out Transform /* 目标变换节点。 */ target))
            {
                finger.target = target;
            }
            else
            {
                finger.target = null;
            }

            if (binding.isLeft && coordinator != null && coordinator.IsItemPickupActive)
            {
                finger.weight = 0f;
            }
            else
            {
                finger.weight = GetFingerWeight(weapon, binding.isLeft, masterWeight);
            }
        }
    }

    private float GetFingerWeight(WeaponType weapon, bool isLeft, float masterWeight)
    {
        if (weapon == WeaponType.Pistol && isLeft)
        {
            // 左掌离开握把时同步释放指尖，换弹、受伤和全身动作不能拉扯手指。
            float leftArmWeight;
            if (animRig != null)
            {
                leftArmWeight = animRig.PistolLeftWeight;
            }
            else
            {
                leftArmWeight = 0f;
            }

            float phaseWeightValue = Mathf.Clamp01(masterWeight / Mathf.Max(0.001f, stableWeight));
            return phaseWeightValue * pistolLeftHandFingerWeight * leftArmWeight;
        }

        // 先由手臂将左掌放到护木，再由末端解算器贴合逐指目标。
        // 同时读取手臂权重，换弹或全身动作卸除左掌约束时同步释放手指。
        if ((weapon == WeaponType.Rifle || weapon == WeaponType.Shotgun) && isLeft)
        {
            float armWeight;
            if (animRig == null)
            {
                armWeight = 0f;
            }
            else
            {
                if (weapon == WeaponType.Rifle)
                {
                    armWeight = animRig.RifleLeftWeight;
                }
                else
                {
                    armWeight = animRig.ShotgunLeftWeight;
                }
            }

            float phaseWeight = Mathf.Clamp01(masterWeight / Mathf.Max(0.001f, stableWeight));
            return phaseWeight * rifleLeftFingerWeight * armWeight;
        }

        if (weapon == WeaponType.Rifle && animRig != null)
        {
            return masterWeight * animRig.RifleCompatibilityIkWeight;
        }
        if (weapon == WeaponType.Shotgun && animRig != null)
        {
            return masterWeight * animRig.ShotgunCompatibilityIkWeight;
        }
        if (weapon == WeaponType.Pistol && animRig != null)
        {
            return masterWeight * GetSideWeight(weapon, isLeft) * animRig.PistolCompatibilityIkWeight;
        }

        float sideWeight = GetSideWeight(weapon, isLeft);
        return masterWeight * sideWeight;
    }

    private float EvaluateTargetWeight(WeaponType weapon)
    {
        if (!targetSets.ContainsKey(weapon))
        {
            return 0f;
        }

        if (animRig != null && (animRig.IsDead || animRig.IKPhase == WeaponIKPhase.Hit || animRig.IKPhase == WeaponIKPhase.QTE || animRig.IKPhase == WeaponIKPhase.Dead))
        {
            return 0f;
        }

        if (coordinator != null && coordinator.IsDead)
        {
            return 0f;
        }

        if (combat != null && combat.IsKnifeAttackActive)
        {
            return 0f;
        }

        bool pickupActive = coordinator != null && coordinator.IsItemPickupActive;
        if (coordinator != null && coordinator.HasActiveFullBodyAction && !pickupActive)
        {
            return 0f;
        }

        // 全身动作事务会在状态退出通知时结束，但覆盖层仍可能处于淡出。
        // 不能在这段时间重新施加手指约束，否则会与尚未淡出的挣脱姿态争夺骨骼。
        if (!pickupActive && animator != null && animator.GetLayerWeight(LeonAnimatorDriver.LayerFullBodyAction) > 0.001f)
        {
            return 0f;
        }

        if (coordinator != null && coordinator.HasActiveWeaponAction)
        {
            if (coordinator.CurrentPhase == WeaponTransactionPhase.PlayingReload || coordinator.CurrentPhase == WeaponTransactionPhase.AwaitingReloadCommit || coordinator.CurrentPhase == WeaponTransactionPhase.WaitingForReloadExit)
            {
                return reloadWeight;
            }

            return transitionWeight;
        }

        if (combat != null && combat.IsReloading)
        {
            return reloadWeight;
        }

        return stableWeight;
    }

    private bool CanCaptureRuntimeTargets()
    {
        if (!Application.isPlaying)
        {
            return false;
        }

        if (coordinator != null && coordinator.HasActiveWeaponAction)
        {
            return false;
        }

        if (animRig != null && animRig.IKPhase != WeaponIKPhase.Stable)
        {
            return false;
        }

        return true;
    }

    private float GetSideWeight(WeaponType weapon, bool isLeft)
    {
        if (weapon == WeaponType.Knife && isLeft)
        {
            return 0f;
        }

        return 1f;
    }

    private WeaponType GetCurrentWeapon()
    {
        if (controller != null)
        {
            return controller.currentWeapon;
        }

        if (animRig != null)
        {
            return animRig.CurrentWeapon;
        }

        return WeaponType.Pistol;
    }

    private Transform FindWeaponRoot(WeaponType weapon)
    {
        if (weaponVisualController == null)
        {
            weaponVisualController = GetComponent<LeonWeaponVisualController>();
        }

        Transform visualRoot;
        if (weaponVisualController != null)
        {
            visualRoot = weaponVisualController.GetWeaponVisualRoot(weapon);
        }
        else
        {
            visualRoot = null;
        }

        if (visualRoot != null)
        {
            return visualRoot;
        }

        string[] names;
        switch (weapon)
        {
            case WeaponType.Pistol:
                names = new[]
                {
                    "M1911 Handgun_Black (Shooting)",
                    "M1911 Handgun_Model",
                    "手枪"
                };
                break;
            case WeaponType.Rifle:
                names = new[]
                {
                    "M16 Assault Rifle (Shooting)",
                    "M16_Rifle_Model",
                    "步枪",
                    "Rifle"
                };
                break;
            case WeaponType.Shotgun:
                names = new[]
                {
                    "Mossberg 590 Shotgun (Shooting)",
                    "Mossberg_590_Model",
                    "霰弹枪",
                    "Shotgun"
                };
                break;
            case WeaponType.Knife:
                names = new[]
                {
                    "Combat Knife",
                    "Knife",
                    "小刀"
                };
                break;
            default:
                return null;
        }

        foreach (string name in names)
        {
            Transform found = FindDeepChild(transform, name);
            if (found != null)
            {
                return found;
            }
        }

        return null;
    }

    private static Transform FindDeepChild(Transform parent, string name)
    {
        if (parent == null)
        {
            return null;
        }

        if (parent.name == name)
        {
            return parent;
        }

        for (int i = 0; i < parent.childCount; i++)
        {
            Transform result = FindDeepChild(parent.GetChild(i), name);
            if (result != null)
            {
                return result;
            }
        }

        return null;
    }

    private static string GetFingerDisplayName(FingerSlot slot)
    {
        return slot switch
        {
            FingerSlot.RightIndex => "右手食指",
            FingerSlot.RightMiddle => "右手中指",
            FingerSlot.RightRing => "右手无名指",
            FingerSlot.RightPinky => "右手小指",
            FingerSlot.RightThumb => "右手拇指",
            FingerSlot.LeftIndex => "左手食指",
            FingerSlot.LeftMiddle => "左手中指",
            FingerSlot.LeftRing => "左手无名指",
            FingerSlot.LeftPinky => "左手小指",
            FingerSlot.LeftThumb => "左手拇指",
            _ => "手指"
        };
    }

    private static string GetTargetRootName(WeaponType weapon)
    {
        return $"手指目标_{weapon}";
    }

    private static string GetFingerTargetName(FingerSlot slot)
    {
        return GetFingerDisplayName(slot) + "目标";
    }

    private static void DestroySafe(GameObject target)
    {
        if (target == null)
        {
            return;
        }

        if (Application.isPlaying)
        {
            Destroy(target);
        }
        else
        {
            DestroyImmediate(target);
        }
    }
}
