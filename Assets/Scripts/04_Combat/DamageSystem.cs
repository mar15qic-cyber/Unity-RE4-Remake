using UnityEngine;

/// <summary>全局命中特效与受击伤害转发辅助组件。</summary>
public class DamageSystem : MonoBehaviour
{
    public static DamageSystem Instance { get; private set; }

    [Header("Hit Effects")]
    public GameObject hitBloodEffect;
    public GameObject hitSparkEffect;
    public float hitEffectLifetime = 1f;
    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
    }

    public void SpawnHitEffect(Vector3 position, Vector3 normal, bool isHeadshot)
    {
        ChapterOneEffects.TryPlay(ChapterOneEffect.PlayerHitBlood, position, normal);
    }

    public void ApplyDamageToPlayer(float baseDamage)
    {
        LeonController player = LeonController.Instance;
        if (player != null)
        {
            player.TakeDamage(baseDamage);
        }
    }
}
