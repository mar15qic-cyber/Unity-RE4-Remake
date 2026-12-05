using GameArchitecture;
using UnityEngine;

/// <summary>
/// 站立近战接触结果的裁决者接口，用于解耦 EnemyAIManager 与 EnemyCombatModule 的双向类型依赖。
/// </summary>
internal interface IStandingImpactResolver
{
    /// <summary>对应宿主对象是否仍存活且未销毁。</summary>
    bool IsResolverValid { get; }

    /// <summary>裁决一次排期到位的站立接触命中。</summary>
    void ResolveStandingImpact(EnemyStandingImpact impact);

    /// <summary>在防御反制或格挡失败后进入站立弹刀恢复阶段。</summary>
    void BeginStandingRebound(EnemyStandingImpact impact);
}

/// <summary>
/// 敌人站立攻击命中的排期快照。
/// 从 EnemyCombatModule 提升为顶层结构，避免敌群管理与小刀模块直接耦合具体战斗组件类型。
/// </summary>
internal struct EnemyStandingImpact
{
    internal IStandingImpactResolver attacker;
    internal ActionHandle action;
    internal long attackId;
    internal ObjectIdentity targetIdentity;
    internal LeonController leon;
    internal VillagerController ally;
    internal int segment;
    internal HitboxType part;
    internal Vector3 point;
    internal Vector3 normal;
    internal Vector3 origin;
    internal Vector3 playerPosition;
    internal Vector3 playerForward;
    internal Vector3 wristOffset;
    internal float axisFraction;
    internal float clipTime;
    internal float fraction;
    internal double time;
    internal bool wall;

    internal bool Found
    {
        get
        {
            return wall || leon != null || ally != null;
        }
    }
}
