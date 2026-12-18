using UnityEngine;
using GameArchitecture;

/// <summary>部位倍率规则和伤害提交入口。不拥有生命、动画或特效状态。</summary>
/// <remarks>部位倍率和伤害提交边界，不拥有生命、动画或特效；基础伤害、倍率结算值和实际扣血分别保留各自语义。</remarks>
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "伤害结算模块")]
public static class DamageResolutionModule
{
    // 只对佣兵生成的实例生效。特殊阶段使用独立倍率，不再叠加普通增伤。
    internal const float MercenaryEnemyHealthScale = 0.9f;
    internal const float MercenaryPlayerHealth = 100f;
    internal const float MercenaryMayhemFireRateMultiplier = 1.85f;
    internal const float MercenaryMayhemReloadSpeedMultiplier = 1.90f;
    internal const float MercenaryMayhemDamageMultiplier = 1.50f;
    internal const float MercenaryMayhemMoveSpeedMultiplier = 1.15f;

    private const float MercenarySpecialScale = 1.2f;
    private const float MercenaryPistolScale = 2f;
    private const float MercenaryShotgunScale = 2.4f;
    private const float MercenaryTechniqueDamage = 60f;
    private static bool mercenaryMayhemCombatActive;

    internal static bool IsMercenaryMayhemCombatActive
    {
        get
        {
            return mercenaryMayhemCombatActive && GameModeLaunchContext.IsMercenariesMode;
        }
    }

    internal static float ActiveFireRateMultiplier
    {
        get
        {
            if (IsMercenaryMayhemCombatActive)
            {
                return MercenaryMayhemFireRateMultiplier;
            }

            return 1f;
        }
    }

    internal static float ActiveReloadSpeedMultiplier
    {
        get
        {
            if (IsMercenaryMayhemCombatActive)
            {
                return MercenaryMayhemReloadSpeedMultiplier;
            }

            return 1f;
        }
    }

    internal static float ActiveDamageMultiplier
    {
        get
        {
            if (IsMercenaryMayhemCombatActive)
            {
                return MercenaryMayhemDamageMultiplier;
            }

            return 1f;
        }
    }

    internal static float ActiveMoveSpeedMultiplier
    {
        get
        {
            if (IsMercenaryMayhemCombatActive)
            {
                return MercenaryMayhemMoveSpeedMultiplier;
            }

            return 1f;
        }
    }

    internal static void SetMercenaryMayhemCombatActive(bool active)
    {
        if (active && GameModeLaunchContext.IsMercenariesMode)
        {
            mercenaryMayhemCombatActive = true;
        }
        else
        {
            mercenaryMayhemCombatActive = false;
        }
    }

    internal static float ResolveFirearmBaseDamage(VillagerController target, WeaponType type, float damage)
    {
        if (target == null || !target.IsMercenarySpawn)
        {
            return damage;
        }

        float resolved = damage;
        if (type == WeaponType.Pistol || type == WeaponType.Shotgun || type == WeaponType.RiotGun)
        {
            if (target.IsMercenarySpecialPhase)
            {
                resolved = damage * MercenarySpecialScale;
            }
            else if (type == WeaponType.Pistol)
            {
                resolved = damage * MercenaryPistolScale;
            }
            else
            {
                resolved = damage * MercenaryShotgunScale;
            }
        }

        return resolved * ActiveDamageMultiplier;
    }

    internal static float ResolveTechniqueDamage(VillagerController target, float damage)
    {
        if (target == null || !target.IsMercenarySpawn)
        {
            return damage;
        }

        float resolved;
        if (target.IsMercenarySpecialPhase)
        {
            resolved = damage * MercenarySpecialScale;
        }
        else
        {
            resolved = MercenaryTechniqueDamage;
        }

        return resolved * ActiveDamageMultiplier;
    }

    /// <summary>由武器普通命中调用，将伤害和命中位置提交给可受伤目标。</summary>
    public static void CommitNormalHit(IDamageable target, float damage, Vector3 position)
    {
        global::IDamageable receiverValue1 = target;
        if (!global::System.Object.ReferenceEquals(receiverValue1, null))
        {
            receiverValue1.TakeDamage(damage, position);
        }
    }

    /// <summary>由暗杀配对结果调用，将重击伤害交给村民控制器。</summary>
    public static void CommitPairedActionHeavyStrike(VillagerController target, float damage, Vector3 position)
    {
        if (target != null)
        {
            target.TakeHeavyFrontDamage(damage, position);
        }
    }

    /// <summary>由武器命中提交伤害请求；交由内部校验与敌人结算，返回接受状态和实际扣血。</summary>
    public static DamageResult Commit(DamageRequest request, VillagerController target, HitboxType bodyPart, Vector3 normal, bool impactSoundHandled = false,
        ChapterOneEffect bloodEffect = ChapterOneEffect.None)
    {
        FirearmBodyTechniqueShot shot = default;
        return Commit(request, target, bodyPart, normal, impactSoundHandled, false, ref shot, bloodEffect);
    }

    /// <summary>由枪械伤害入口调用，将枪械体术状态交给内部伤害校验与结算。</summary>
    internal static DamageResult CommitFirearm(DamageRequest request, VillagerController target, HitboxType bodyPart,
        Vector3 normal, bool impactSoundHandled, ref FirearmBodyTechniqueShot shot, ChapterOneEffect bloodEffect, bool deferBloodPresentation = false, Vector3 bloodDirection = default)
    {
        return Commit(request, target, bodyPart, normal, impactSoundHandled, true, ref shot, bloodEffect, deferBloodPresentation, bloodDirection);
    }

    internal static void CommitBlast(VillagerController target, float damage, Vector3 center, Vector3 hitPoint,
        float strength, bool heavy)
    {
        if (target == null || target.IsDead || target.combatModule == null || damage <= 0f)
        {
            return;
        }

        EnemyAIManager enemies = EnemyAIManager.Instance;
        if (enemies != null && enemies.IsBellWithdrawal)
        {
            return;
        }

        float before = target.currentHealth;
        CombatEventDispatcher.PublishEnemyDamageContext(target, 4, 4);
        target.combatModule.TakeBlastDamage(damage, center, hitPoint, strength, heavy);
        float applied = Mathf.Max(0f, before - target.currentHealth);
        if (applied > 0f)
        {
            Vector3 normal = (hitPoint - center).normalized;
            CombatEventDispatcher.PublishHit(new HitResult(target.gameObject, hitPoint, normal, HitboxType.Chest,
                applied, target.IsDead, false, true));
            VillageLeonDialogue.ReportEnemyHealth(target, before, target.currentHealth);
        }
    }

    /// <summary>由公开伤害入口和枪械伤害入口调用；校验请求与目标，提交命中并返回实际扣血结果。</summary>
    private static DamageResult Commit(DamageRequest request, VillagerController target, HitboxType bodyPart,
        Vector3 normal, bool impactSoundHandled, bool firearm, ref FirearmBodyTechniqueShot shot, ChapterOneEffect bloodEffect, bool deferBloodPresentation = false, Vector3 bloodDirection = default)
    {
        if (!request.Context.Valid || !request.AttackAction.Valid || request.HitSequence < 0)
        {
            return new DamageResult(request, false, RejectionReason.ParameterInvalid, 0, false);
        }

        if (target == null || target.actionCoordinator == null || request.Context.Target != target.actionCoordinator.Identity)
        {
            return new DamageResult(request, false, RejectionReason.ObjectHasInvalidate, 0, false);
        }

        var enemyGroup = EnemyAIManager.Instance;
        if (enemyGroup != null && enemyGroup.IsBellWithdrawal)
        {
            return new DamageResult(request, false, RejectionReason.PermissionBeingOccupancy, 0, false);
        }

        float originalHealth = target.currentHealth;
        bool deferReaction = firearm && target.combatModule != null
            && (target.combatModule.UsesNativeBodyTechnique || shot.shotgun);
        if (deferReaction)
        {
            if (shot.action.Valid && (shot.action != request.AttackAction || shot.target != request.Context.Target))
            {
                return new DamageResult(request, false, RejectionReason.ParameterInvalid, 0, false);
            }

            shot.action = request.AttackAction;
            shot.target = request.Context.Target;
        }

        if (firearm)
        {
            int killMethodCode = 0;
            if (bodyPart == HitboxType.Head)
            {
                killMethodCode = 1;
            }
            else if (target.IsMercenarySpawn && shot.shotgun && shot.headRawDamage > 0f)
            {
                // 同一发在同一目标上已有头部伤害。只修正加时归属，不重复增加爆头狂攻能量。
                killMethodCode = CombatEventDispatcher.MixedHeadshotCode;
            }

            int weaponCategoryCode = ResolveFirearmCategory(shot.weaponType);
            CombatEventDispatcher.PublishEnemyDamageContext(target, killMethodCode, weaponCategoryCode);
        }

        CommitEnemyHit(target, bodyPart, request.BaseDamage, request.HitPosition, normal, impactSoundHandled,
            deferReaction, ref shot, bloodEffect, deferBloodPresentation, bloodDirection);
        if (firearm && originalHealth > 0f && target.IsDead)
        {
            VillageLeonDialogue.ReportGunKill(target);
        }
        return new DamageResult(request, true, RejectionReason.None, Mathf.Max(0, originalHealth - target.currentHealth), originalHealth > 0 && target.currentHealth <= 0);
    }

    /// <summary>由敌人命中结算或命中盒调用，将部位交给伤害规则并返回倍率。</summary>
    public static float QueryBodyPartMultiplier(HitboxType bodyPart) => BodyPartDamageRules.QueryBodyPartMultiplier(bodyPart);
    /// <summary>由敌人命中盒、小刀或内部结算调用；按部位倍率向敌人提交伤害，实际扣血后广播命中事实。</summary>
    public static void CommitEnemyHit(VillagerController target, HitboxType bodyPart, float baseDamage, Vector3 position, Vector3 normal, bool impactSoundHandled = false,
        ChapterOneEffect bloodEffect = ChapterOneEffect.None)
    {
        FirearmBodyTechniqueShot shot = default;
        CommitEnemyHit(target, bodyPart, baseDamage, position, normal, impactSoundHandled, false, ref shot, bloodEffect);
    }

    /// <summary>由伤害入口调用，执行部位倍率、敌人扣血与命中事件广播。</summary>
    private static void CommitEnemyHit(VillagerController target, HitboxType bodyPart, float baseDamage, Vector3 position,
        Vector3 normal, bool impactSoundHandled, bool deferReaction, ref FirearmBodyTechniqueShot shot, ChapterOneEffect bloodEffect, bool deferBloodPresentation = false, Vector3 bloodDirection = default)
    {
        if (target == null || baseDamage <= 0f)
        {
            return;
        }

        float multiplier = QueryBodyPartMultiplier(bodyPart);
        float theoreticalDamage = baseDamage * multiplier;
        if (target.IsDead)
        {
            if (deferReaction && shot.shotgun && shot.pellets > 0)
            {
                shot.AddTheoreticalOnly(theoreticalDamage, position, normal, bodyPart);
            }
            return;
        }

        float originalHealth = target.currentHealth;
        bool collapse = false;
        if (deferReaction)
        {
            target.combatModule.TakeNativeFirearmDamage(theoreticalDamage, position, bodyPart, normal, out collapse);
        }
        else
        {
            target.TakeDamage(theoreticalDamage, position, bodyPart, normal);
        }
        float appliedDamage = Mathf.Max(0f, originalHealth - target.currentHealth);
        if (appliedDamage <= 0f)
        {
            return;
        }

        if (deferReaction)
        {
            shot.Add(appliedDamage, theoreticalDamage, position, normal, bodyPart, collapse);
        }

        Debug.Log($"敌人命中：部位={bodyPart}，基础伤害={baseDamage:F1}，倍率={multiplier:F1}，最终伤害={appliedDamage:F1}", target);
        var hit = new HitResult(target.gameObject, position, normal, bodyPart, appliedDamage, target.currentHealth <= 0, bodyPart == HitboxType.Head, impactSoundHandled, bloodEffect, deferBloodPresentation);
        if (bloodDirection.sqrMagnitude > .0001f)
        {
            hit.bloodDirection = bloodDirection;
        }
        CombatEventDispatcher.PublishHit(hit);
        VillageLeonDialogue.ReportEnemyHealth(target, originalHealth, target.currentHealth);
    }

    internal static int ResolveFirearmCategory(WeaponType type)
    {
        if (type == WeaponType.Shotgun || type == WeaponType.RiotGun)
        {
            return 1;
        }
        if (type == WeaponType.Rifle || type == WeaponType.SpringfieldM1903 || type == WeaponType.Stingray)
        {
            return 2;
        }
        return 0;
    }
}
