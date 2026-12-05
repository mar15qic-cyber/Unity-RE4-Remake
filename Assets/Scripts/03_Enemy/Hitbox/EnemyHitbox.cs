using UnityEngine;

/// <summary>
/// 挂在骨骼上的 Trigger Collider，负责受击检测。
/// 子弹 Raycast 命中后通过 OnHit 转发给 VillagerController。
/// </summary>
[RequireComponent(typeof(Collider))]
public class EnemyHitbox : MonoBehaviour
{
    [Header("部位设置")]
    public HitboxType hitboxType = HitboxType.Chest;
    private VillagerController owner;
    public VillagerController Owner
    {
        get
        {
            if (owner == null)
            {
                owner = GetComponentInParent<VillagerController>();
            }

            return owner;
        }
    }

    void Awake()
    {
        owner = GetComponentInParent<VillagerController>();
        // 确保 Collider 是 Trigger
        var col = GetComponent<Collider>();
        if (col != null)
        {
            col.isTrigger = true;
        }
    }

    /// <summary>
    /// 被子弹命中时调用。
    /// </summary>
    public void OnHit(float baseDamage, Vector3 hitPoint, Vector3 hitNormal)
    {
        ApplyResolvedHit(Owner, hitboxType, baseDamage, hitPoint, hitNormal);
    }

    public static void ApplyResolvedHit(VillagerController target, HitboxType resolvedType, float baseDamage, Vector3 hitPoint, Vector3 hitNormal)
    {
        DamageResolutionModule.CommitEnemyHit(target, resolvedType, baseDamage, hitPoint, hitNormal);
    }

    /// <summary>
    /// 根据部位返回伤害倍率。
    /// </summary>
    public float GetDamageMultiplier()
    {
        return GetDamageMultiplier(hitboxType);
    }

    public static float GetDamageMultiplier(HitboxType type)
    {
        return DamageResolutionModule.QueryBodyPartMultiplier(type);
    }

    /// <summary>
    /// 将 HitboxType 转换为 Animator HitDir 参数。
    /// </summary>
    public static int ToHitDir(HitboxType type, Vector3 hitPoint, Transform enemyRoot)
    {
        switch (type)
        {
            case HitboxType.Head:
                return 0;
            case HitboxType.LeftArm:
                return 1;
            case HitboxType.RightArm:
                return 2;
            case HitboxType.LeftLeg:
                return 3;
            case HitboxType.RightLeg:
                return 4;
            case HitboxType.Chest:
                return EnemyCombatModule.NativeBodyFrontHitDirection;
            case HitboxType.Pelvis:
                return ResolveSide(hitPoint, enemyRoot, 3, 4);
            default:
                return 0;
        }
    }

    /// <summary>
    /// 按攻击来源（缺省回退命中点）相对敌人根节点的四象限方位，解析普通躯干受击 HitDir。
    /// </summary>
    public static int ToBodyHitDir(Vector3 hitPoint, Vector3 sourcePosition, Transform enemyRoot, int frontDir, int backDir, int leftDir, int rightDir)
    {
        if (enemyRoot == null)
        {
            return frontDir;
        }

        Vector3 referenceWorld = sourcePosition;
        bool hasValidSource = referenceWorld != default;
        if (!hasValidSource)
        {
            referenceWorld = hitPoint;
        }

        if (referenceWorld == default)
        {
            return frontDir;
        }

        Vector3 localDelta = enemyRoot.InverseTransformPoint(referenceWorld);
        localDelta.y = 0f;
        if (localDelta.sqrMagnitude <= 0.0001f)
        {
            if (hitPoint != default)
            {
                localDelta = enemyRoot.InverseTransformPoint(hitPoint);
                localDelta.y = 0f;
            }
        }

        if (localDelta.sqrMagnitude <= 0.0001f)
        {
            return frontDir;
        }

        if (Mathf.Abs(localDelta.z) >= Mathf.Abs(localDelta.x))
        {
            if (localDelta.z >= 0f)
            {
                return frontDir;
            }
            else
            {
                return backDir;
            }
        }

        if (localDelta.x < 0f)
        {
            return leftDir;
        }
        else
        {
            return rightDir;
        }
    }

    private static int ResolveSide(Vector3 hitPoint, Transform enemyRoot, int leftResult, int rightResult)
    {
        if (enemyRoot == null || hitPoint == default)
        {
            if (Random.value < 0.5f)
            {
                return leftResult;
            }
            else
            {
                return rightResult;
            }
        }

        float localX = enemyRoot.InverseTransformPoint(hitPoint).x;
        if (localX <= 0f)
        {
            return leftResult;
        }
        else
        {
            return rightResult;
        }
    }
}
