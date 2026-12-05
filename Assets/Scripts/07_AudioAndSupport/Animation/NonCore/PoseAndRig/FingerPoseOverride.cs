using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// 手指姿态覆盖：在 Animator 更新后覆盖手指骨骼旋转，精准握枪
/// 挂在 LeonR4R 上，LateUpdate 中执行（Animator 之后）
/// </summary>
public class FingerPoseOverride : MonoBehaviour
{
    [Header("权重")]
    [Range(0f, 1f)]
    public float weight = 1f;
    public float blendSpeed = 8f;
    [Header("食指（扣扳机：伸直搭在扳机护圈上）")]
    public Vector3 indexA_Rot = new Vector3(10f, 30f, 0f);
    public Vector3 indexB_Rot = new Vector3(15f, 0f, 0f);
    public Vector3 indexC_Rot = new Vector3(10f, 0f, 0f);
    [Header("中指（握紧枪柄）")]
    public Vector3 middleA_Rot = new Vector3(20f, 48f, 0f);
    public Vector3 middleB_Rot = new Vector3(50f, 0f, 0f);
    public Vector3 middleC_Rot = new Vector3(20f, 0f, 0f);
    [Header("无名指（握紧枪柄）")]
    public Vector3 ringA_Rot = new Vector3(0f, 342f, 7f);
    public Vector3 ringB_Rot = new Vector3(55f, 0f, 0f);
    public Vector3 ringC_Rot = new Vector3(20f, 0f, 0f);
    [Header("小指（握紧枪柄）")]
    public Vector3 pinkyA_Rot = new Vector3(11f, 357f, 10f);
    public Vector3 pinkyB_Rot = new Vector3(50f, 0f, 0f);
    public Vector3 pinkyC_Rot = new Vector3(25f, 0f, 0f);
    [Header("拇指（搭在保险/握把上）")]
    public Vector3 thumbA_Rot = new Vector3(38f, 294f, 343f);
    public Vector3 thumbB_Rot = new Vector3(15f, 46f, 330f);
    public Vector3 thumbC_Rot = new Vector3(10f, 0f, 0f);
    private Animator anim;
    private LeonAnimationActionCoordinator pickupCoordinator;
    private Transform indexA, indexB, indexC;
    private Transform middleA, middleB, middleC;
    private Transform ringA, ringB, ringC;
    private Transform pinkyA, pinkyB, pinkyC;
    private Transform thumbA, thumbB, thumbC;
    private List<(Transform /* 中文含义：元组中的骨骼。 */ bone, Vector3 /* 中文含义：目标骨骼的旋转值。 */ targetRot)> fingerBones = new();
    void Start()
    {
        anim = GetComponent<Animator>();
        pickupCoordinator = GetComponent<LeonAnimationActionCoordinator>();
        var rightHand = AnimatorBoneBindings.Resolve(anim, HumanBodyBones.RightHand);
        if (rightHand == null)
        {
            return;
        }

        indexA = rightHand.Find("arm right finger index a");
        indexB = rightHand.Find("arm right finger index a/arm right finger index b");
        indexC = rightHand.Find("arm right finger index a/arm right finger index b/arm right finger index c");
        middleA = rightHand.Find("arm right finger middle a");
        middleB = rightHand.Find("arm right finger middle a/arm right finger middle b");
        middleC = rightHand.Find("arm right finger middle a/arm right finger middle b/arm right finger middle c");
        thumbA = rightHand.Find("arm right finger thumb a");
        thumbB = rightHand.Find("arm right finger thumb a/arm right finger thumb b");
        thumbC = rightHand.Find("arm right finger thumb a/arm right finger thumb b/arm right finger thumb c");
        var palm = rightHand.Find("arm right palm");
        if (palm != null)
        {
            pinkyA = palm.Find("arm right finger pinky a");
            global::UnityEngine.Transform receiverValue1 = pinkyA;
            if (!global::System.Object.ReferenceEquals(receiverValue1, null))
            {
                pinkyB = receiverValue1.Find("arm right finger pinky b");
            }
            else
            {
                pinkyB = default;
            }

            global::UnityEngine.Transform receiverValue3 = pinkyB;
            if (!global::System.Object.ReferenceEquals(receiverValue3, null))
            {
                pinkyC = receiverValue3.Find("arm right finger pinky c");
            }
            else
            {
                pinkyC = default;
            }

            ringA = palm.Find("arm right finger ring a");
            global::UnityEngine.Transform receiverValue5 = ringA;
            if (!global::System.Object.ReferenceEquals(receiverValue5, null))
            {
                ringB = receiverValue5.Find("arm right finger ring b");
            }
            else
            {
                ringB = default;
            }

            global::UnityEngine.Transform receiverValue7 = ringB;
            if (!global::System.Object.ReferenceEquals(receiverValue7, null))
            {
                ringC = receiverValue7.Find("arm right finger ring c");
            }
            else
            {
                ringC = default;
            }
        }

        // 注册需要覆盖的骨骼
        Register(indexA, indexA_Rot);
        Register(indexB, indexB_Rot);
        Register(indexC, indexC_Rot);
        Register(middleA, middleA_Rot);
        Register(middleB, middleB_Rot);
        Register(middleC, middleC_Rot);
        Register(ringA, ringA_Rot);
        Register(ringB, ringB_Rot);
        Register(ringC, ringC_Rot);
        Register(pinkyA, pinkyA_Rot);
        Register(pinkyB, pinkyB_Rot);
        Register(pinkyC, pinkyC_Rot);
        Register(thumbA, thumbA_Rot);
        Register(thumbB, thumbB_Rot);
        Register(thumbC, thumbC_Rot);
    }

    void Register(Transform bone, Vector3 targetRot)
    {
        if (bone != null)
        {
            fingerBones.Add((bone, targetRot));
        }
    }

    void LateUpdate()
    {
        if (weight <= 0.01f || pickupCoordinator != null && pickupCoordinator.IsItemPickupActive)
        {
            return;
        }

        foreach (var(/* 骨骼。 */ bone, /* 目标旋转。 */ targetRot)in fingerBones)
        {
            if (bone == null)
            {
                continue;
            }

            Quaternion targetQ = Quaternion.Euler(targetRot);
            bone.localRotation = Quaternion.Slerp(bone.localRotation, targetQ, weight);
        }
    }
}
