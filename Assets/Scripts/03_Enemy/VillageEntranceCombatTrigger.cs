using UnityEngine;

/// <summary>村庄入口交战触发盒：玩家踏入触发区后通知 EnemyAIManager 解除待机并激活村口巡逻遇敌。</summary>
[RequireComponent(typeof(BoxCollider))]
public class VillageEntranceCombatTrigger : MonoBehaviour
{
    [Header("战斗管理器")]
    public EnemyAIManager manager;
    public void Configure(EnemyAIManager owner, Vector3 triggerSize)
    {
        manager = owner;
        BoxCollider boxCollider = GetComponent<BoxCollider>();
        boxCollider.isTrigger = true;
        boxCollider.center = Vector3.zero;
        boxCollider.size = triggerSize;
    }

    void OnTriggerEnter(Collider other)
    {
        if (manager == null || manager.IsCombatUnlocked || manager.AwaitsVillageDiscovery)
        {
            return;
        }

        LeonController player = other.GetComponentInParent<LeonController>();
        if (player == null)
        {
            return;
        }

        manager.UnlockCombatAtVillageEntrance(player);
    }
}
