using System;
using UnityEngine;
using GameArchitecture;

/// <summary>拥有敌人当前生命与死亡事实；不执行动画、掉落、行为树或任务结算。</summary>
[DisallowMultipleComponent]
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "角色生命模块")]
public sealed partial class CharacterHealthModule : MonoBehaviour
{
    private float currentHealthValue;
    private bool initialized;
    private bool deathFact;
    public float CurrentHealth => currentHealthValue;
    public bool HasDeath => !initialized || deathFact;
    public bool Ready => initialized;

    // 仅在实际扣至零时锁定来源，死亡动画延迟不影响归属。
    private int pendingDamageFrame = -1;
    private (int method, int category) pendingDamageSource;
    internal (int method, int category) FatalDamageSource { get; private set; }

    internal void StageDamageSource(int method, int category)
    {
        if (!deathFact)
        {
            pendingDamageFrame = Time.frameCount;
            pendingDamageSource = (method, category);
        }
    }

    private void CaptureFatalSource()
    {
        if (pendingDamageFrame == Time.frameCount)
        {
            FatalDamageSource = pendingDamageSource;
        }
        pendingDamageFrame = -1;
    }

    /// <summary>由角色启动入口显式调用一次，不依赖组件启动回调的先后顺序。</summary>
    internal void Initialize(float initialHealth)
    {
        if (initialized)
        {
            throw new InvalidOperationException("生命模块已经初始化，禁止通过重复启动恢复角色");
        }

        if (float.IsNaN(initialHealth) || float.IsInfinity(initialHealth))
        {
            throw new ArgumentException("初始生命必须是有限数值");
        }

        currentHealthValue = initialHealth;
        deathFact = initialHealth <= 0f;
        initialized = true;
        if (deathFact)
        {
            revivalRules.ConfirmDeath();
        }
    }

    /// <summary>旧受伤入口的内部适配，保持存活角色原先的扣血与下限规则。</summary>
    internal float CommitCompatibleDamage(float damage)
    {
        if (!initialized)
        {
            throw new InvalidOperationException("生命模块尚未初始化");
        }

        if (deathFact)
        {
            return 0f;
        }

        if (float.IsNaN(damage) || float.IsInfinity(damage))
        {
            throw new ArgumentException("伤害必须是有限数值");
        }

        float originalHealth = currentHealthValue;
        currentHealthValue = Mathf.Max(0f, currentHealthValue - damage);
        if (currentHealthValue <= 0f)
        {
            CaptureFatalSource();
            deathFact = true;
            revivalRules.ConfirmDeath();
        }
        pendingDamageFrame = -1;

        return originalHealth - currentHealthValue;
    }

    /// <summary>兼容直接请求死亡的入口；重复确认不产生新结果。</summary>
    internal bool ConfirmDeath()
    {
        if (!initialized)
        {
            throw new InvalidOperationException("生命模块尚未初始化");
        }

        if (deathFact)
        {
            return false;
        }

        CaptureFatalSource();
        currentHealthValue = 0f;
        deathFact = true;
        revivalRules.ConfirmDeath();
        return true;
    }

    /// <summary>保留既有性能采样布置能力；诊断不能复活已经死亡的角色。</summary>
    internal void SetAliveCharacterValidateHealth(float health)
    {
        if (!initialized || deathFact)
        {
            throw new InvalidOperationException("只能设置已初始化且存活的验证对象");
        }

        if (health <= 0f || float.IsNaN(health) || float.IsInfinity(health))
        {
            throw new ArgumentException("验证生命必须为有限正值");
        }

        pendingDamageFrame = -1;
        currentHealthValue = health;
    }

    /// <summary>供对象池归还与重新出池时重置生命状态机。</summary>
    internal void ResetForPool(float initialHealth)
    {
        if (float.IsNaN(initialHealth) || float.IsInfinity(initialHealth))
        {
            initialHealth = 1f;
        }

        currentHealthValue = initialHealth;
        deathFact = initialHealth <= 0f;
        initialized = true;
        pendingDamageFrame = -1;
        pendingDamageSource = default;
        FatalDamageSource = default;
        revivalRules.ResetForPool();
    }
}
