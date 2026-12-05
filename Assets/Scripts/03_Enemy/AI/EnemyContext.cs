using UnityEngine;

/// <summary>
/// 敌人运动与动画执行上下文，由控制器统一维护，不参与智能状态转换。
/// </summary>
public class EnemyContext
{
    public const float StandingWalkMoveParameter = 0.5f;
    public const float StandingWalkAgentSpeed = 1.2f;
    public const float StandingChaseMoveParameter = 0.8f;
    public const float StandingChaseAgentSpeed = 1.65f;
    private const float WalkSlowParameter = 0.2f;
    private const float WalkNormalParameter = 0.35f;
    private const float WalkMediumParameter = 0.43f;
    private const float WalkSlowSpeed = 0.21f;
    private const float WalkNormalSpeed = 0.36f;
    private const float WalkMediumSpeed = 0.34f;
    public LeonController Player;
    private readonly CharacterHealthModule healthModule;
    public float CurrentHealth
    {
        get
        {
            if (healthModule != null)
            {
                return healthModule.CurrentHealth;
            }
            else
            {
                return 0f;
            }
        }
    }

    private readonly EnemyCombatModule combatModule;
    public EnemyContext(CharacterHealthModule healthModule, EnemyCombatModule combatModule = null)
    {
        this.healthModule = healthModule;
        this.combatModule = combatModule;
    }

    public bool IsCrawl => combatModule != null && combatModule.IsInCrawlPose;

    public bool IsActive = true;
    public const float groundDecelerationAmount = .2f;
    public float CrawlSpeed = .8f - groundDecelerationAmount;
    public float MaximumStandingMoveParameter = StandingChaseMoveParameter;
    /// <summary>爬行移动意图独立于寻路期望速度。 当寻路不可用时仍可驱动爬行动画与实际位移。</summary>
    public bool HasCrawlMoveIntent;
    /// <summary>目标移动动画参数。普通村民允许从走路过渡到匹配步幅的追击档。</summary>
    public float TargetMoveSpeed = 0f;
    public float ClampStandingMoveParameter(float moveSpeed)
    {
        return Mathf.Clamp(moveSpeed, 0f, MaximumStandingMoveParameter);
    }

    /// <summary>
    /// 将站立移动动画参数映射为寻路位移速度。
    /// 走路与追击分别对应动画混合树的步幅标尺，不改变爬行和动作根位移。
    /// </summary>
    public float MoveSpeedToAgentSpeed(float moveSpeed)
    {
        if (moveSpeed <= 0f)
        {
            return 0f;
        }

        moveSpeed = ClampStandingMoveParameter(moveSpeed);
        if (moveSpeed > StandingWalkMoveParameter)
        {
            return Mathf.Lerp(StandingWalkAgentSpeed, StandingChaseAgentSpeed, Mathf.InverseLerp(StandingWalkMoveParameter, StandingChaseMoveParameter, moveSpeed));
        }

        if (moveSpeed <= WalkSlowParameter)
        {
            return Mathf.Lerp(0f, WalkSlowSpeed, Mathf.Clamp01(moveSpeed / WalkSlowParameter));
        }

        if (moveSpeed <= WalkNormalParameter)
        {
            return Mathf.Lerp(WalkSlowSpeed, WalkNormalSpeed, Mathf.InverseLerp(WalkSlowParameter, WalkNormalParameter, moveSpeed));
        }

        if (moveSpeed <= WalkMediumParameter)
        {
            return Mathf.Lerp(WalkNormalSpeed, WalkMediumSpeed, Mathf.InverseLerp(WalkNormalParameter, WalkMediumParameter, moveSpeed));
        }

        return Mathf.Lerp(WalkMediumSpeed, StandingWalkAgentSpeed, Mathf.InverseLerp(WalkMediumParameter, StandingWalkMoveParameter, Mathf.Min(moveSpeed, StandingWalkMoveParameter)));
    }
}
