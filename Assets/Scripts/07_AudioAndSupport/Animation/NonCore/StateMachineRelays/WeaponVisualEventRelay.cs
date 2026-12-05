using UnityEngine;

/// <summary>
/// 动画视觉事件中继器。
/// 接收动画剪辑中的Animation Event，转发给协调者。
/// 挂载在拥有Animator的Leon根对象上。
/// 不直接修改任何视觉对象、参数、权重或业务状态。
/// </summary>
public class WeaponVisualEventRelay : MonoBehaviour
{
    /// <summary>当前玩家动画动作协调器。</summary>
    [SerializeField]
    private LeonAnimationActionCoordinator coordinator;
    [SerializeField]
    private Animator animator;
    private bool errorLogged;
    void Start()
    {
        if (animator == null)
        {
            animator = GetComponent<Animator>();
        }

        if (coordinator == null)
        {
            coordinator = GetComponent<LeonAnimationActionCoordinator>();
        }
    }

    /// <summary>
    /// 动画事件入口：收枪视觉提交点。
    /// 由HolsterPistol_Anim和HolsterRifle_Anim中的Animation Event调用。
    /// </summary>
    public void OnHolsterVisualCommit()
    {
        if (coordinator == null || animator == null)
        {
            if (!errorLogged)
            {
                Debug.LogError("[VisualEventRelay] Coordinator or Animator missing");
                errorLogged = true;
            }

            return;
        }

        coordinator.NotifyVisualMarker(animator, VisualMarker.HolsterVisualCommit);
    }

    /// <summary>
    /// 动画事件入口：拔枪视觉显示点。
    /// 由EquipPistol_Anim和EquipRifle_Anim中的Animation Event调用。
    /// </summary>
    public void OnEquipVisualReveal()
    {
        if (coordinator == null || animator == null)
        {
            if (!errorLogged)
            {
                Debug.LogError("[VisualEventRelay] Coordinator or Animator missing");
                errorLogged = true;
            }

            return;
        }

        coordinator.NotifyVisualMarker(animator, VisualMarker.EquipVisualReveal);
    }

    /// <summary>
    /// 动画事件入口：背部步枪隐藏点。
    /// 由EquipRifle_Anim在OnEquipVisualReveal前一帧调用。
    /// </summary>
    public void OnRifleBackHideBeforeReveal()
    {
        if (coordinator == null || animator == null)
        {
            if (!errorLogged)
            {
                Debug.LogError("[VisualEventRelay] Coordinator or Animator missing");
                errorLogged = true;
            }

            return;
        }

        coordinator.NotifyVisualMarker(animator, VisualMarker.RifleBackHideBeforeReveal);
    }

    /// <summary>
    /// 动画事件入口：长枪副手到达护木握把点。
    /// 该事件只负责触发长枪副手反向动力学淡入，不承担武器显隐。
    /// </summary>
    public void OnLongGunSupportHandGrip()
    {
        if (coordinator == null || animator == null)
        {
            if (!errorLogged)
            {
                Debug.LogError("[VisualEventRelay] 协调者或动画器未赋值");
                errorLogged = true;
            }

            return;
        }

        coordinator.NotifyVisualMarker(animator, VisualMarker.LongGunSupportHandGrip);
    }
}
