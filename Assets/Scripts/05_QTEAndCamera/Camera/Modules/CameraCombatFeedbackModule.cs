using System;
using UnityEngine;

/// <summary>
/// 镜头战斗反馈模块：负责近战镜头微推与敌人近距离自动拉远。
/// </summary>
public sealed class CameraCombatFeedbackModule
{
    private float meleePushTimer;
    private float meleePushRatio;
    private bool wasMelee;

    private float currentEnemyZoom = 1f;
    private int enemyFrameCounter;
    private bool hasNearbyEnemy;
    private float enemyProximityHoldUntil;

    public float MeleePushRatio
    {
        get { return meleePushRatio; }
    }

    public float CurrentEnemyZoom
    {
        get { return currentEnemyZoom; }
    }

    public void TriggerMeleePush(float meleePushDuration, float meleeRecoverDuration, Action<float, float> triggerShake, float meleeShakeIntensity)
    {
        meleePushTimer = meleePushDuration + meleeRecoverDuration;
        if (triggerShake != null)
        {
            triggerShake.Invoke(meleeShakeIntensity, meleePushDuration);
        }
    }

    public void UpdateMeleePush(
        float dt,
        bool autoDetectMelee,
        LeonController controller,
        float meleePushDuration,
        float meleeRecoverDuration,
        Action<float, float> triggerShake,
        float meleeShakeIntensity)
    {
        if (autoDetectMelee && controller != null)
        {
            bool isMelee = controller.currentState == LeonState.MeleeAttacking;
            if (isMelee && !wasMelee && !controller.IsKnifeAttackActive)
            {
                TriggerMeleePush(meleePushDuration, meleeRecoverDuration, triggerShake, meleeShakeIntensity);
            }

            wasMelee = isMelee;
        }

        if (meleePushTimer > 0f)
        {
            meleePushTimer -= dt;
            float totalDuration = meleePushDuration + meleeRecoverDuration;
            float elapsed = totalDuration - meleePushTimer;
            if (elapsed <= meleePushDuration)
            {
                float t = elapsed / meleePushDuration;
                meleePushRatio = t * t * (3f - 2f * t);
            }
            else
            {
                float t = (elapsed - meleePushDuration) / meleeRecoverDuration;
                meleePushRatio = 1f - (t * t * (3f - 2f * t));
            }

            if (meleePushTimer <= 0f)
            {
                meleePushTimer = 0f;
                meleePushRatio = 0f;
            }
        }
        else
        {
            meleePushRatio = 0f;
        }
    }

    public void UpdateEnemyProximity(
        float dt,
        Transform target,
        LayerMask enemyLayerMask,
        int enemyCheckFrameInterval,
        float enemyProximityRange,
        float enemyZoomOutFactor,
        float enemyZoomSpeed,
        bool tracksExploreZoom,
        float knifeFramingWeight,
        float currentCollisionCompression)
    {
        if (enemyLayerMask == 0)
        {
            return;
        }

        int safeInterval = Mathf.Max(1, enemyCheckFrameInterval);
        enemyFrameCounter++;
        if (enemyFrameCounter % safeInterval == 0)
        {
            Vector3 center = target.position + Vector3.up * 1f;
            if (Physics.CheckSphere(center, enemyProximityRange, enemyLayerMask, QueryTriggerInteraction.UseGlobal))
            {
                hasNearbyEnemy = true;
                enemyProximityHoldUntil = Time.time + 0.35f;
            }
            else if (Time.time >= enemyProximityHoldUntil)
            {
                hasNearbyEnemy = false;
            }
        }

        float targetZoom = 1f;
        // 瞄准镜头保留原有肩距，近敌拉远仅用于一般观察；室内或贴墙受阻时自动衰减，防止与避障互相拉扯。
        if (hasNearbyEnemy && tracksExploreZoom && knifeFramingWeight <= 0.01f)
        {
            float openSpaceWeight = 1f - Mathf.SmoothStep(0.10f, 0.45f, currentCollisionCompression);
            targetZoom = Mathf.Lerp(1f, enemyZoomOutFactor, openSpaceWeight);
        }

        currentEnemyZoom = Mathf.Lerp(currentEnemyZoom, targetZoom, dt * enemyZoomSpeed);
    }

    public void ResetForHandoff()
    {
        currentEnemyZoom = 1f;
        enemyProximityHoldUntil = 0f;
    }

    public void ResetForRecovery()
    {
        currentEnemyZoom = 1f;
        meleePushTimer = 0f;
        meleePushRatio = 0f;
    }

    public bool IsFiniteState()
    {
        return IsFinite(currentEnemyZoom) && IsFinite(meleePushRatio);
    }

    private static bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
