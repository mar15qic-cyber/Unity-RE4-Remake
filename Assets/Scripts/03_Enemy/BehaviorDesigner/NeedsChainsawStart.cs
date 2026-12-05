using BehaviorDesigner.Runtime.Tasks;

namespace EnemyBehaviorTasks
{
    /// <summary>敌人行为、动作与通行的行为树任务 NeedsChainsawStart，由框架重写入口调度；具体读取和写入沿成员调用链执行。</summary>
    [TaskCategory("敌人智能/条件")]
    [TaskDescription("ChainsawMan 专属：判断是否需要启动电锯。")]
    public class NeedsChainsawStart : EnemyConditionalTaskBase
    {
        private ChainsawManAnimationBridge bridge;
        /// <summary>实现基类的 OnAwake 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnAwake()
        {
            base.OnAwake();
            if (TaskGameObject != null)
            {
                bridge = TaskGameObject.GetComponent<ChainsawManAnimationBridge>();
            }
        }

        /// <summary>实现基类的 OnUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override TaskStatus OnUpdate()
        {
            if (!ComponentsReady || bridge == null || Controller.IsDead || Controller.IsNavigationTraversalProtected)
            {
                return TaskStatus.Failure;
            }

            if (bridge.HasStartedChainsaw)
            {
                return TaskStatus.Failure;
            }

            if (!Controller.IsCombatEngaged && !Controller.IsFullyAwareOfPlayer)
            {
                return TaskStatus.Failure;
            }

            return TaskStatus.Success;
        }
    }

    /// <summary>敌人行为、动作与通行的行为树任务 NeedsChainsawIntroTaunt，由框架重写入口调度；具体读取和写入沿成员调用链执行。</summary>
    [TaskCategory("敌人智能/条件")]
    [TaskDescription("电锯村民专属：判断是否需要处理一次入战威慑。")]
    public class NeedsChainsawIntroTaunt : EnemyConditionalTaskBase
    {
        private ChainsawManAnimationBridge bridge;
        /// <summary>实现基类的 OnAwake 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnAwake()
        {
            base.OnAwake();
            if (TaskGameObject != null)
            {
                bridge = TaskGameObject.GetComponent<ChainsawManAnimationBridge>();
            }
        }

        /// <summary>实现基类的 OnUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override TaskStatus OnUpdate()
        {
            if (ComponentsReady && bridge != null && !Controller.IsDead && !Controller.IsNavigationTraversalProtected && bridge.HasStartedChainsaw && !bridge.HasResolvedIntroTaunt)
            {
                return TaskStatus.Success;
            }
            else
            {
                return TaskStatus.Failure;
            }
        }
    }
}
