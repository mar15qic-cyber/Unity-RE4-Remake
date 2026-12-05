using UnityEngine;

/// <summary>
/// 敌人配对动画事件中继。动画事件只报告接触标记，不直接造成伤害。
/// </summary>
public class EnemyQTEAnimationEventRelay : MonoBehaviour
{
    [Header("参与者")]
    public VillagerQTEParticipant participant;
    void Start()
    {
        if (participant == null)
        {
            participant = GetComponent<VillagerQTEParticipant>();
        }
    }

    public void OnQTEBiteContact()
    {
        global::VillagerQTEParticipant receiverValue1 = participant;
        if (!global::System.Object.ReferenceEquals(receiverValue1, null))
        {
            receiverValue1.NotifyBiteContactFromAnimation();
        }
    }

    public void OnQTEAssassinationContact()
    {
        global::VillagerQTEParticipant receiverValue2 = participant;
        if (!global::System.Object.ReferenceEquals(receiverValue2, null))
        {
            receiverValue2.NotifyAssassinationContactFromAnimation();
        }
    }
}
