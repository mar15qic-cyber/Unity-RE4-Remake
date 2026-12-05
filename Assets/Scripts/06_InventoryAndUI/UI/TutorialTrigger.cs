using UnityEngine;

/// <summary>
/// 放在关键位置的教学触发器，用于首次进入时显示举枪射击提示。
/// </summary>
[RequireComponent(typeof(BoxCollider))]
public class TutorialTrigger : MonoBehaviour
{
    [Header("触发设置")]
    public string playerTag = "Player";
    public bool disableAfterTriggered = true;
    /// <summary>是否需要玩家退出之前触发器。</summary>
    public bool requirePlayerExitBeforeTrigger;
    [Min(0f)]
    public float activationDelaySeconds;
    private bool triggeredThisSession;
    private bool waitingForPlayerExit;
    private float readyTime;
    void Start()
    {
        ArmStartupProtection();
    }

    public void ArmStartupProtection()
    {
        BoxCollider boxCollider = GetComponent<BoxCollider>();
        boxCollider.isTrigger = true;
        readyTime = Time.time + activationDelaySeconds;
        waitingForPlayerExit = requirePlayerExitBeforeTrigger && IsPlayerInside(boxCollider);
    }

    void OnTriggerEnter(Collider other)
    {
        if (triggeredThisSession)
        {
            return;
        }

        if (!IsPlayer(other))
        {
            return;
        }

        if (Time.time < readyTime)
        {
            waitingForPlayerExit = true;
            return;
        }

        if (waitingForPlayerExit)
        {
            return;
        }

        TutorialManager manager = TutorialManager.Instance;
        if (manager == null)
        {
            return;
        }

        bool shown = manager.TryShowAimShootTutorial();
        if (!shown)
        {
            return;
        }

        triggeredThisSession = true;
        if (disableAfterTriggered)
        {
            enabled = false;
        }
    }

    void OnTriggerExit(Collider other)
    {
        if (!waitingForPlayerExit)
        {
            return;
        }

        if (!IsPlayer(other))
        {
            return;
        }

        waitingForPlayerExit = false;
    }

    private bool IsPlayer(Collider other)
    {
        if (!string.IsNullOrEmpty(playerTag) && other.CompareTag(playerTag))
        {
            return true;
        }

        return other.GetComponentInParent<LeonController>() != null;
    }

    private bool IsPlayerInside(BoxCollider boxCollider)
    {
        if (boxCollider == null)
        {
            return false;
        }

        Vector3 center = transform.TransformPoint(boxCollider.center);
        Vector3 halfExtents = Vector3.Scale(boxCollider.size, transform.lossyScale) * 0.5f;
        Collider[] hits = Physics.OverlapBox(center, halfExtents, transform.rotation, ~0, QueryTriggerInteraction.Collide);
        for (int i = 0; i < hits.Length; i++)
        {
            if (hits[i] != null && IsPlayer(hits[i]))
            {
                return true;
            }
        }

        return false;
    }
}
