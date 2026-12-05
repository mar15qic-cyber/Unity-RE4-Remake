using System.Collections.Generic;
using RootMotion.FinalIK;
using UnityEngine;

/// <summary>为敌人双足贴地 IK 提供当前地面与攻击状态允许条件。</summary>
[DefaultExecutionOrder(8900)]
[DisallowMultipleComponent]
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "敌人足部动作")]
public sealed class EnemyFootAction : MonoBehaviour, IFootActionState, IFootActionHandoff
{
    private VillagerController enemy;
    private BipedFootPlanting dualFoot;
    private bool needsGroundContactReset = true;
    private Vector3 previousFramePosition;
    public bool IsStepping { get; private set; }
    public bool AttackStartupMiddle => enemy && enemy.IsActive && !enemy.IsDead && !enemy.HasPendingHit && !enemy.IsPermanentlyCrawling && !enemy.IsQTEControlled && enemy.CurrentState == VillagerState.Attack;
    public bool AllowGroundContact => BipedFootPlanting.EnemyGroundIKEnabled && enemy && enemy.isActiveAndEnabled && enemy.IsRuntimeInitialized && enemy.IsActive && !enemy.IsDead && !enemy.IsPermanentlyCrawling && !enemy.HasPendingHit && !enemy.IsQTEControlled && !(enemy.ArchitectureReadSpecialTraversal && enemy.ArchitectureReadSpecialTraversal.IsMovementProtected) && enemy.CurrentMovementMode is EnemyMovementMode.StandingPathRootMotion or EnemyMovementMode.FullyStopped && enemy.CurrentState is VillagerState.Idle or VillagerState.Alert or VillagerState.Patrol or VillagerState.Chase;

    private void Start()
    {
        enemy = GetComponent<VillagerController>();
        var animation = GetComponent<Animator>();
        dualFoot = GetComponent<BipedFootPlanting>();
        if (!BipedFootPlanting.EnemyGroundIKEnabled || !animation || !animation.isHuman || dualFoot)
        {
            return;
        }

        var staticRotation = new Dictionary<string, Quaternion>();
        foreach (var bone in animation.avatar.humanDescription.skeleton)
        {
            staticRotation[bone.name] = bone.rotation;
        }

        dualFoot = gameObject.AddComponent<BipedFootPlanting>();
        dualFoot.movingStableFeet = true;
        dualFoot.actionSource = this;
        dualFoot.pelvis = animation.GetBoneTransform(HumanBodyBones.Hips);
        dualFoot.leftToes = animation.GetBoneTransform(HumanBodyBones.LeftToes);
        dualFoot.rightToes = animation.GetBoneTransform(HumanBodyBones.RightToes);
        dualFoot.leftLeg = BindingLeg(animation, staticRotation, true, out dualFoot.leftSole, out dualFoot.leftSoleFacingUp);
        dualFoot.rightLeg = BindingLeg(animation, staticRotation, false, out dualFoot.rightSole, out dualFoot.rightSoleFacingUp);
        previousFramePosition = transform.position;
    }

    private LimbIK BindingLeg(Animator animation, Dictionary<string, Quaternion> staticRotation, bool left, out Vector3 sole, out Vector3 facingUp)
    {
        global::UnityEngine.Animator callReceiver2 = animation;
        // 分支选出的人形身体骨骼集合的左侧大腿。
        global::UnityEngine.HumanBodyBones selectedValue1;
        if (left)
        {
            selectedValue1 = HumanBodyBones.LeftUpperLeg;
        }
        else
        {
            selectedValue1 = HumanBodyBones.RightUpperLeg;
        }

        var largeLeg = callReceiver2.GetBoneTransform(selectedValue1);
        global::UnityEngine.Animator callReceiver4 = animation;
        // 分支选出的人形身体骨骼集合的左侧小腿。
        global::UnityEngine.HumanBodyBones selectedValue3;
        if (left)
        {
            selectedValue3 = HumanBodyBones.LeftLowerLeg;
        }
        else
        {
            selectedValue3 = HumanBodyBones.RightLowerLeg;
        }

        var smallLeg = callReceiver4.GetBoneTransform(selectedValue3);
        global::UnityEngine.Animator callReceiver6 = animation;
        // 分支选出的人形身体骨骼集合的左脚。
        global::UnityEngine.HumanBodyBones selectedValue5;
        if (left)
        {
            selectedValue5 = HumanBodyBones.LeftFoot;
        }
        else
        {
            selectedValue5 = HumanBodyBones.RightFoot;
        }

        var footPosition = callReceiver6.GetBoneTransform(selectedValue5);
        // 从人形骨架的参考姿势标定鞋底，不把生成时正在播放的动画姿势当作站姿。
        var orientation = Quaternion.identity;
        for (var bone = footPosition; bone && bone != animation.transform; bone = bone.parent)
        {
            global::UnityEngine.Quaternion selectedValue7;
            if (staticRotation.TryGetValue(bone.name, out var /* 旋转角度。 */ rotateAngle))
            {
                selectedValue7 = rotateAngle;
            }
            else
            {
                selectedValue7 = bone.localRotation;
            }

            orientation = (selectedValue7) * orientation;
        }

        facingUp = Quaternion.Inverse(orientation) * Vector3.up;
        float thickness;
        if (left)
        {
            thickness = animation.leftFeetBottomHeight;
        }
        else
        {
            thickness = animation.rightFeetBottomHeight;
        }

        sole = -facingUp * (thickness / Mathf.Max(.001f, footPosition.TransformVector(facingUp).magnitude));
        var chain = largeLeg.gameObject.AddComponent<LimbIK>();
        chain.fixTransforms = false;
        var solve = chain.solver;
        global::RootMotion.FinalIK.IKSolverLimb assignmentReceiver9 = solve;
        if (left)
        {
            assignmentReceiver9.goal = AvatarIKGoal.LeftFoot;
        }
        else
        {
            assignmentReceiver9.goal = AvatarIKGoal.RightFoot;
        }

        solve.bendModifier = IKSolverLimb.BendModifier.Animation;
        solve.bendNormal = transform.right;
        solve.bone1.transform = largeLeg;
        solve.bone2.transform = smallLeg;
        solve.bone3.transform = footPosition;
        solve.IKPositionWeight = solve.IKRotationWeight = 0f;
        return chain;
    }

    private void OnEnable() => needsGroundContactReset = true;
    private void LateUpdate()
    {
        if (!enemy || !dualFoot || Time.deltaTime <= 0f)
        {
            return;
        }

        if (needsGroundContactReset)
        {
            dualFoot.ResetGroundContact();
            previousFramePosition = transform.position;
            IsStepping = false;
            needsGroundContactReset = false;
        }

        var translation = Vector3.ProjectOnPlane(transform.position - previousFramePosition, Vector3.up);
        // 原地跺脚仍有摆动脚，只在真正待机时锁定双脚。
        var chainsaw = enemy.ArchitectureReadChainsawBridge;
        IsStepping = translation.magnitude > .025f * Time.deltaTime || (chainsaw && chainsaw.InPlaceIntimidationMiddle);
        previousFramePosition = transform.position;
    }
}
