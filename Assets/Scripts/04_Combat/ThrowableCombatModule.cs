using System.Collections.Generic;
using GameArchitecture;
using UnityEngine;

/// <summary>
/// 投掷物核心战斗计算模块（归属 04_Combat，纯 C# 无 Update）：
/// 统一提供抛物线预览采样、破片手雷范围伤害衰减与闪光弹范围致盲/爆虫秒杀派发。
/// </summary>
public sealed class ThrowableCombatModule
{
    public const float DefaultGravity = -18f;

    // 与预览相同，固定步长先更新速度再更新位置。
    public static Vector3 ResolvePreviewVelocity(Vector3 displacement, Vector3 gravity, float duration, float step)
    {
        if (duration <= 0f)
        {
            return Vector3.zero;
        }
        return displacement / duration - gravity * (0.5f * (duration + step));
    }

    public static void SampleTrajectoryPoints(
        Vector3 origin,
        Vector3 initialVelocity,
        float gravity,
        int sampleCount,
        float timeStep,
        List<Vector3> outputPoints)
    {
        if (outputPoints == null)
        {
            return;
        }

        outputPoints.Clear();
        if (sampleCount <= 0 || timeStep <= 0f)
        {
            return;
        }

        for (int index = 0; index < sampleCount; index++)
        {
            float t = index * timeStep;
            Vector3 displacement = initialVelocity * t;
            displacement.y += 0.5f * gravity * t * t;
            outputPoints.Add(origin + displacement);
        }
    }

    public static float ComputeExplosionDamage(float maxDamage, float radius, float distance)
    {
        if (maxDamage <= 0f || radius <= 0.001f || distance >= radius)
        {
            return 0f;
        }

        if (distance <= 0f)
        {
            return maxDamage;
        }

        float normalized = 1f - (distance / radius);
        return maxDamage * normalized;
    }

    internal static bool HasExposure(Vector3 center, Vector3 target, LayerMask terrain)
    {
        Vector3 delta = target - center;
        float distance = delta.magnitude;
        if (distance <= 0.001f || terrain.value == 0)
        {
            return true;
        }

        return !Physics.Raycast(center, delta / distance, Mathf.Max(0f, distance - 0.01f), terrain, QueryTriggerInteraction.Ignore);
    }

    internal static float FlashDuration(float distance, float radius, float maximumDuration)
    {
        if (radius <= 0f || distance >= radius)
        {
            return 0f;
        }

        return Mathf.Lerp(maximumDuration, maximumDuration * 0.5f, distance / radius);
    }

    internal static Bounds ReadTargetBounds(Transform target)
    {
        CapsuleCollider capsule = target.GetComponent<CapsuleCollider>();
        if (capsule != null && capsule.enabled)
        {
            return capsule.bounds;
        }

        CharacterController character = target.GetComponent<CharacterController>();
        if (character != null && character.enabled)
        {
            return character.bounds;
        }

        return new Bounds(target.position + Vector3.up * 0.85f, new Vector3(0.55f, 1.7f, 0.55f));
    }

    public static int DispatchFlashbangReactions(
        Vector3 center,
        float radius,
        float blindDurationSeconds,
        LayerMask targetLayerMask,
        LayerMask occlusionLayerMask)
    {
        if (radius <= 0f)
        {
            return 0;
        }

        var receivers = new Dictionary<IEnemyFlashReactionReceiver, Vector3>();
        foreach (Collider hit in Physics.OverlapSphere(center, radius, targetLayerMask, QueryTriggerInteraction.Collide))
        {
            // 同一宿主上的虫体拦截器和各部位命中盒统一交给宿主，避免重复派发。
            IEnemyFlashReactionReceiver receiver = hit.GetComponentInParent<VillagerController>();
            if (receiver == null)
            {
                receiver = hit.GetComponentInParent<IEnemyFlashReactionReceiver>();
            }
            EnemyHitbox box = hit.GetComponentInParent<EnemyHitbox>();
            if (box != null && box.Owner != null)
            {
                receiver = box.Owner;
                if (box.hitboxType == HitboxType.Head)
                {
                    receivers[receiver] = hit.bounds.center;
                }
            }

            Component target = receiver as Component;
            if (target == null || receivers.ContainsKey(receiver))
            {
                continue;
            }

            Bounds targetBounds = ReadTargetBounds(target.transform);
            receivers.Add(receiver, targetBounds.center + Vector3.up * targetBounds.extents.y * 0.8f);
        }

        int affected = 0;
        foreach (KeyValuePair<IEnemyFlashReactionReceiver, Vector3> entry in receivers)
        {
            Component target = entry.Key as Component;
            if (target == null)
            {
                continue;
            }

            float distance = Vector3.Distance(center, ReadTargetBounds(target.transform).center);
            float duration = FlashDuration(distance, radius, blindDurationSeconds);
            if (duration > 0f && HasExposure(center, entry.Value, occlusionLayerMask))
            {
                if (entry.Key is VillagerController villager)
                {
                    villager.ReceiveFlashFrom(duration, center);
                }
                else
                {
                    entry.Key.OnFlashbangHit(duration, true);
                }
                affected++;
            }
        }
        return affected;
    }
}
