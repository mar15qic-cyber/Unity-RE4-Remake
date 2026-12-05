using BehaviorDesigner.Runtime.Tasks;
using UnityEngine;

namespace EnemyBehaviorTasks
{
    /// <summary>敌人行为、动作与通行的行为树任务 EnemyTaskBase，由框架重写入口调度；具体读取和写入沿成员调用链执行。</summary>
    public abstract class EnemyTaskBase : Task
    {
        protected VillagerController Controller;
        protected PathAgent Agent;
        protected Animator Animator;
        protected GameObject TaskGameObject;
        protected bool ComponentsReady => Controller != null && Controller.isActiveAndEnabled && Agent != null && Animator != null && Controller.IsRuntimeInitialized;

        private string diagnosticsName;
        protected void DiagTaskStart()
        {
            if (EnemyCombatTimeline.IsRecord(Controller))
            {
                global::VillagerController argumentValue4 = Controller;
                // 按原顺序缓存的实参文字“行为动作开始”。
                string argumentValue5 = "行为动作开始";
                string availableValue1 = diagnosticsName;
                // 分支选出的可用值1。
                string selectedValue2;
                if (!global::System.Object.ReferenceEquals(availableValue1, null))
                {
                    selectedValue2 = availableValue1;
                }
                else
                {
                    string assignedValue3 = EnemyCombatTimeline.Describe(GetType().Name);
                    diagnosticsName = assignedValue3;
                    selectedValue2 = assignedValue3;
                }

                EnemyCombatTimeline.Record(argumentValue4, argumentValue5, selectedValue2);
            }

            if (ComponentsReady && Controller.enableMovementDiagnostic)
            {
                Controller.DiagLogBT("动作开始", GetType().Name);
            }
        }

        protected void DiagTaskEnd()
        {
            if (EnemyCombatTimeline.IsRecord(Controller))
            {
                global::VillagerController argumentValue9 = Controller;
                // 按原顺序缓存的实参文字“行为动作结束”。
                string argumentValue10 = "行为动作结束";
                string availableValue6 = diagnosticsName;
                // 分支选出的可用值6。
                string selectedValue7;
                if (!global::System.Object.ReferenceEquals(availableValue6, null))
                {
                    selectedValue7 = availableValue6;
                }
                else
                {
                    string assignedValue8 = EnemyCombatTimeline.Describe(GetType().Name);
                    diagnosticsName = assignedValue8;
                    selectedValue7 = assignedValue8;
                }

                EnemyCombatTimeline.Record(argumentValue9, argumentValue10, selectedValue7);
            }

            if (ComponentsReady && Controller.enableMovementDiagnostic)
            {
                Controller.DiagLogBT("动作结束", GetType().Name);
            }
        }

        /// <summary>实现基类的 OnAwake 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnAwake()
        {
            TaskGameObject = GetDefaultGameObject(null);
            if (TaskGameObject == null)
            {
                return;
            }

            Controller = TaskGameObject.GetComponent<VillagerController>();
            Agent = TaskGameObject.GetComponent<PathAgent>();
            Animator = TaskGameObject.GetComponent<Animator>();
        }
    }

    /// <summary>敌人行为、动作与通行的行为树任务 EnemyConditionalTaskBase，由框架重写入口调度；具体读取和写入沿成员调用链执行。</summary>
    public abstract class EnemyConditionalTaskBase : Conditional
    {
        protected VillagerController Controller;
        protected PathAgent Agent;
        protected Animator Animator;
        protected GameObject TaskGameObject;
        protected bool ComponentsReady => Controller != null && Controller.isActiveAndEnabled && Agent != null && Animator != null && Controller.IsRuntimeInitialized;

        /// <summary>实现基类的 OnAwake 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnAwake()
        {
            TaskGameObject = GetDefaultGameObject(null);
            if (TaskGameObject == null)
            {
                return;
            }

            Controller = TaskGameObject.GetComponent<VillagerController>();
            Agent = TaskGameObject.GetComponent<PathAgent>();
            Animator = TaskGameObject.GetComponent<Animator>();
        }
    }
}
