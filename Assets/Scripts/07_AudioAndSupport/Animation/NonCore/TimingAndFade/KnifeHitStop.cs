using UnityEngine;

/// <summary>只冻结参与本次刀刃接触的敌人，退出时恢复原播放速度。</summary>
[DisallowMultipleComponent, DefaultExecutionOrder(-100)]
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "小刀受击停顿")]
public sealed class KnifeHitStop : MonoBehaviour
{
    [Header("动画引用")]
    [UnityEngine.Serialization.FormerlySerializedAs("动画器")]
    [UnityEngine.InspectorName("动画器")]
    public Animator animator;
    private double endTime;
    private float originalSpeed;
    private bool hasFreeze;
    public bool IsHitStop => hasFreeze && Time.timeAsDouble < endTime;

    private void Start()
    {
        if (animator == null)
        {
            animator = GetComponent<Animator>();
        }
    }

    public void Pause(float seconds)
    {
        if (!isActiveAndEnabled || animator == null)
        {
            return;
        }

        if (!hasFreeze)
        {
            originalSpeed = animator.speed;
            hasFreeze = true;
        }

        endTime = System.Math.Max(endTime, Time.timeAsDouble + seconds);
        animator.speed = 0;
    }

    private void Update()
    {
        if (hasFreeze && !IsHitStop)
        {
            Restore();
        }
    }

    private void OnDisable() => Restore();
    public void Restore()
    {
        if (hasFreeze && animator != null && animator.speed == 0)
        {
            animator.speed = originalSpeed;
        }

        hasFreeze = false;
        endTime = 0;
    }
}
