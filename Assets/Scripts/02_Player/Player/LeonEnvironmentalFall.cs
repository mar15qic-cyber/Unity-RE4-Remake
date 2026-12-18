using GameArchitecture;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Experimental.Animations;
using UnityEngine.Playables;

/// <summary>玩家受冲撞或踩陷后的环境跌倒 Playable 动作驱动组件。</summary>
public sealed class LeonEnvironmentalFall : MonoBehaviour
{
    [SerializeField, Tooltip("受冲撞时的摔落动作。")]
    private AnimationClip fallClip;
    [SerializeField, Tooltip("着地时播放的身体落地声。")]
    private AudioEventData landSound;

    private LeonController player;
    private LeonAnimationActionCoordinator actions;
    private LeonActionMotionDriver motion;
    private Animator animator;
    private LeonWeaponVisualController weapon;
    private Transform hip;
    private EnvironmentPoseOffset hipOffset;
    private int transaction;
    private MotionControlToken token;
    private Vector3 direction;
    private float elapsed;
    private bool landed;
    private bool usesImpactMotion;
    private float impactDuration;
    private float landingTime;
    private AnimationClip frontImpact;
    private AnimationClip frontLeftImpact;
    private AnimationClip frontRightImpact;
    private AnimationClip rearLeftImpact;
    private AnimationClip rearRightImpact;
    private PlayableGraph graph;
    private AnimationPlayableOutput output;

    internal bool CanStart => player != null && hip != null && player.IsGrounded &&
        (player.IsHeldByTrap || !actions.HasActiveFullBodyAction) &&
        player.currentState != LeonState.QTE && player.currentState != LeonState.Traversing;

    private void Start()
    {
        frontImpact = Resources.Load<AnimationClip>("Impact/0160");
        frontLeftImpact = Resources.Load<AnimationClip>("Impact/0150");
        frontRightImpact = Resources.Load<AnimationClip>("Impact/0152");
        rearLeftImpact = Resources.Load<AnimationClip>("Impact/0156");
        rearRightImpact = Resources.Load<AnimationClip>("Impact/0158");
        player = GetComponent<LeonController>();
        actions = GetComponent<LeonAnimationActionCoordinator>();
        motion = GetComponent<LeonActionMotionDriver>();
        animator = GetComponent<Animator>();
        weapon = GetComponent<LeonWeaponVisualController>();
        if (animator != null)
        {
            hip = AnimatorBoneBindings.Resolve(animator, HumanBodyBones.Hips);
            hipOffset = new EnvironmentPoseOffset(hip);
        }
    }

    private AnimationClip SelectImpactMotion(Vector3 source)
    {
        landingTime = 0.4f;
        if (source.z < 0f)
        {
            if (source.x < 0f)
            {
                landingTime = 0.67f;
                return rearLeftImpact;
            }

            landingTime = 0.76f;
            return rearRightImpact;
        }

        if (Mathf.Abs(source.x) < 0.35f)
        {
            return frontImpact;
        }
        if (source.x < 0f)
        {
            return frontLeftImpact;
        }
        return frontRightImpact;
    }

    internal bool TryStart(Vector3 away)
    {
        if (!CanStart || !actions.RequestEnvironmentalFall())
        {
            return false;
        }

        transaction = actions.CurrentFullBodyTransactionId;
        token = motion.AuthorizeMotion(MotionSource.Traversal, transaction);
        if (!token.Valid)
        {
            Finish(true);
            return false;
        }

        elapsed = 0f;
        landed = false;
        direction = Vector3.ProjectOnPlane(away, Vector3.up).normalized;
        player.ResetMovementInputForWindow();
        player.ChangeState(LeonState.Traversing);
        motion.StopHorizontalSpeed(token);
        if (weapon != null)
        {
            weapon.SetTraversalWeaponVisible(false);
        }

        AnimationClip selected = SelectImpactMotion(transform.InverseTransformDirection(-direction));
        usesImpactMotion = selected != null && animator != null && !animator.isHuman;
        if (usesImpactMotion)
        {
            impactDuration = selected.length;
        }
        else
        {
            selected = fallClip;
            impactDuration = 1.55f;
            landingTime = 0.42f;
        }

        if (selected != null)
        {
            graph = PlayableGraph.Create("牛撞倒地动作");
            var clip = AnimationClipPlayable.Create(graph, selected);
            clip.SetApplyFootIK(false);
            output = AnimationPlayableOutput.Create(graph, "倒地", animator);
            output.SetAnimationStreamSource(AnimationStreamSource.PreviousInputs);
            output.SetSourcePlayable(clip);
            output.SetWeight(0f);
            graph.Play();
        }

        return true;
    }

    private void FixedUpdate()
    {
        if (transaction == 0 || !motion.TokenValid(token) || !actions.OwnsLadderAction(transaction, FullBodyActionType.EnvironmentalFall))
        {
            return;
        }

        motion.StopHorizontalSpeed(token);
        if (elapsed >= 0.4f || !player.TryGetCurrentWorldCapsule(out Vector3 top, out Vector3 bottom, out float radius))
        {
            return;
        }

        float move = 2.4f * (1f - elapsed / 0.4f) * Time.fixedDeltaTime;
        if (!Physics.CapsuleCast(bottom, top, radius * .94f, direction, move + .28f, 1, QueryTriggerInteraction.Ignore))
        {
            motion.CommitPosition(token, transform.position + direction * move);
        }
    }

    private void Update()
    {
        if (transaction == 0)
        {
            return;
        }

        if (!actions.OwnsLadderAction(transaction, FullBodyActionType.EnvironmentalFall) ||
            GameManager.HasInstance && GameManager.Instance.IsTerminal)
        {
            Finish(true);
            return;
        }

        elapsed += Time.deltaTime;
        if (!landed && elapsed >= landingTime)
        {
            landed = true;
            if (AudioManager.HasInstance)
            {
                bool sounded = AudioManager.Instance.PlayBodyGround(transform, false, Physics.DefaultRaycastLayers);
                if (!sounded && landSound != null)
                {
                    AudioManager.Instance.Play3D(landSound, transform.position);
                }
            }
        }

        if (elapsed >= impactDuration)
        {
            Finish(false);
        }
        else if (graph.IsValid())
        {
            output.SetWeight(Mathf.Min(Mathf.Clamp01(elapsed * 6f), Mathf.Clamp01((impactDuration - elapsed) * 3f)));
        }
    }

    private void LateUpdate()
    {
        if (transaction == 0 || usesImpactMotion)
        {
            return;
        }

        float down = Mathf.Min(Mathf.InverseLerp(0.05f, 0.44f, elapsed), 1f - Mathf.InverseLerp(.85f, 1.45f, elapsed));
        hipOffset.Capture();
        Vector3 axis = Vector3.Cross(Vector3.up, direction);
        float tilt = 76f;
        if (graph.IsValid())
        {
            tilt = 45f;
        }
        hip.rotation = Quaternion.AngleAxis(tilt * down, axis) * hip.rotation;
        hip.position -= Vector3.up * (down * .61f);
        hipOffset.Commit();
    }

    private void OnDisable()
    {
        Finish(true);
    }

    private void Finish(bool interrupted)
    {
        if (transaction == 0)
        {
            return;
        }

        if (graph.IsValid())
        {
            graph.Destroy();
        }

        hipOffset.Restore();
        motion.ReleaseMotion(token);
        actions.EndLadderAction(transaction, FullBodyActionType.EnvironmentalFall, interrupted);
        if (player.currentState == LeonState.Traversing && !actions.HasActiveFullBodyAction)
        {
            player.ChangeState(LeonState.Idle);
            if (weapon != null)
            {
                weapon.SetTraversalWeaponVisible(true);
            }
        }

        transaction = 0;
    }
}
