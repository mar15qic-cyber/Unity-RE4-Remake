using UnityEngine;
using System;

/// <summary>
/// 玩家生命值组件（唯一状态拥有者）。
/// 统一处理扣血、治疗、上限提升与重置，提交后通过事件同步给玩家控制器和 HUD。
/// </summary>
public class HealthComponent : MonoBehaviour
{
    [Header("数值")]
    [HideInInspector]
    public float maxHealth = 100f;
    private float currentHealth;

    public float CurrentHealth => currentHealth;
    public float MaxHealth => maxHealth;
    public float InitialMaximum { get; private set; }

    /// <summary>当前生命百分比（0~1）。</summary>
    public float HealthRatio
    {
        get
        {
            if (maxHealth > 0)
            {
                return currentHealth / maxHealth;
            }
            else
            {
                return 0f;
            }
        }
    }

    public bool IsDead => currentHealth <= 0f;

    /// <summary>血量变化时触发（参数：当前血量、最大血量）。</summary>
    public event Action<float, float> OnHealthChanged;
    /// <summary>血量归零死亡时触发。</summary>
    public event Action OnDeath;

    /// <summary>按指定上限初始化满血（通常在角色启动时调用）。</summary>
    public void Initialize(float max)
    {
        RestoreSessionHealth(max, max, max);
    }

    internal void RestoreSessionHealth(float initial, float max, float current)
    {
        InitialMaximum = initial;
        maxHealth = max;
        currentHealth = Mathf.Clamp(current, 0f, max);
        global::System.Action<float, float> receiverValue2 = OnHealthChanged;
        if (!global::System.Object.ReferenceEquals(receiverValue2, null))
        {
            receiverValue2.Invoke(currentHealth, maxHealth);
        }
    }

    /// <summary>回复生命值，死亡状态下不生效，上限不超过 MaxHealth。</summary>
    public void Heal(float amount)
    {
        if (IsDead)
        {
            return;
        }

        currentHealth = Mathf.Min(maxHealth, currentHealth + amount);
        global::System.Action<float, float> receiverValue3 = OnHealthChanged;
        if (!global::System.Object.ReferenceEquals(receiverValue3, null))
        {
            receiverValue3.Invoke(currentHealth, maxHealth);
        }
    }

    /// <summary>永久提高生命上限，不改变当前剩余血量。</summary>
    public void IncreaseMaxHealth(float amount)
    {
        if (IsDead || amount <= 0f)
        {
            return;
        }

        maxHealth += amount;
        global::System.Action<float, float> receiverValue4 = OnHealthChanged;
        if (!global::System.Object.ReferenceEquals(receiverValue4, null))
        {
            receiverValue4.Invoke(currentHealth, maxHealth);
        }
    }

    /// <summary>结算扣血并返回实际扣除值；血量归零时触发 OnDeath。</summary>
    public float TakeDamage(float damage)
    {
        if (IsDead)
        {
            return 0f;
        }

        float actual = Mathf.Min(damage, currentHealth);
        currentHealth = Mathf.Max(0, currentHealth - damage);
        global::System.Action<float, float> receiverValue5 = OnHealthChanged;
        if (!global::System.Object.ReferenceEquals(receiverValue5, null))
        {
            receiverValue5.Invoke(currentHealth, maxHealth);
        }

        if (currentHealth <= 0)
        {
            global::System.Action receiverValue6 = OnDeath;
            if (!global::System.Object.ReferenceEquals(receiverValue6, null))
            {
                receiverValue6.Invoke();
            }
        }

        return actual;
    }

    /// <summary>将当前生命回满（用于重生或重新开局）。</summary>
    public void ResetHealth()
    {
        currentHealth = maxHealth;
        global::System.Action<float, float> receiverValue7 = OnHealthChanged;
        if (!global::System.Object.ReferenceEquals(receiverValue7, null))
        {
            receiverValue7.Invoke(currentHealth, maxHealth);
        }
    }
}
