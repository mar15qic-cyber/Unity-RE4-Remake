using UnityEngine;

/// <summary>
/// 村民敌人对象池复用重置器。
/// 负责在回池前清理死亡、断肢、战斗、感知与AI状态，并在二次出池激活后恢复初始作战能力。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(VillagerController))]
public sealed class EnemyPoolResetter : MonoBehaviour, IPoolable
{
    private VillagerController controller;

    private void Awake()
    {
        controller = GetComponent<VillagerController>();
    }

    /// <summary>从对象池取出并激活后触发；仅对已完成过首轮初始化的复用实例执行二次复活恢复。</summary>
    public void OnPoolGet()
    {
        if (controller == null)
        {
            controller = GetComponent<VillagerController>();
        }

        if (controller != null && controller.IsRuntimeInitialized)
        {
            controller.ResetForPoolAfterEnable();
        }
    }

    /// <summary>归还对象池并停用前触发，先复位全部模块化运行状态。</summary>
    public void OnPoolReturn()
    {
        if (controller == null)
        {
            controller = GetComponent<VillagerController>();
        }

        if (controller != null)
        {
            controller.ResetForPoolBeforeDisable();
        }
    }
}
