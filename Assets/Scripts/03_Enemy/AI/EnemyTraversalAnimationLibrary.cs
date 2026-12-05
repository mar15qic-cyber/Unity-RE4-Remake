using UnityEngine;

/// <summary>
/// 敌人特殊通行动画的场景级引用库。
/// 动画仅负责姿态，翻窗轨迹和坠落重力均由代码驱动。
/// </summary>
[DisallowMultipleComponent]
public class EnemyTraversalAnimationLibrary : MonoBehaviour
{
    public static EnemyTraversalAnimationLibrary Active { get; private set; }

    [Header("翻窗")]
    public AnimationClip windowClimbThrough;
    [Header("坠楼")]
    public AnimationClip dropJumpStart;
    public AnimationClip dropFallLoop;
    public AnimationClip dropLanding;
    void OnEnable()
    {
        Active = this;
    }

    void OnDisable()
    {
        if (Active == this)
        {
            Active = null;
        }
    }
}
