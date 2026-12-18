using BehaviorDesigner.Runtime.Tasks;
using Pathfinding;
using UnityEngine;

namespace EnemyBehaviorTasks
{
    /// <summary>敌人行为、动作与通行的行为树任务 ExecuteDeath，由框架重写入口调度；具体读取和写入沿成员调用链执行。</summary>
    [TaskCategory("敌人智能/动作")]
    [TaskDescription("执行一次死亡结算并保持终态。")]
    public class ExecuteDeath : EnemyTaskBase
    {
        /// <summary>实现基类的 OnStart 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnStart()
        {
            DiagTaskStart();
            if (ComponentsReady)
            {
                Controller.actionCoordinator.RequestAction(GameArchitecture.ActionKind.Death, GetType().Name);
            }
        }

        /// <summary>实现基类的 OnUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override TaskStatus OnUpdate()
        {
            if (ComponentsReady)
            {
                return TaskStatus.Running;
            }
            else
            {
                return TaskStatus.Failure;
            }
        }
    }

    /// <summary>敌人行为、动作与通行的行为树任务 ExecuteHit，由框架重写入口调度；具体读取和写入沿成员调用链执行。</summary>
    [TaskCategory("敌人智能/动作")]
    [TaskDescription("执行受击并等待动画完成。")]
    public class ExecuteHit : EnemyTaskBase
    {
        private float deadline;
        private bool completed;
        /// <summary>实现基类的 OnStart 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnStart()
        {
            DiagTaskStart();
            completed = false;
            if (!ComponentsReady)
            {
                return;
            }

            // 小刀接触已经同步提交受击，行为树只接管等待，避免再次签发动作并重播。
            if (!Controller.combatModule.HasActiveWhipParryReaction)
            {
                Controller.actionCoordinator.RequestAction(GameArchitecture.ActionKind.HitReaction, GetType().Name);
            }
            deadline = Time.time + Controller.actionSafetyTimeout;
        }

        /// <summary>实现基类的 OnUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override TaskStatus OnUpdate()
        {
            if (!ComponentsReady)
            {
                return TaskStatus.Failure;
            }

            if (Controller.IsDead)
            {
                return TaskStatus.Failure;
            }

            if (Controller.combatModule != null && (Controller.combatModule.NativeCombatActive
                || Controller.combatModule.StandingHitRecoveryActive) && Time.time < deadline + 4f)
            {
                return TaskStatus.Running;
            }

            if (!Controller.HitFinished && Time.time < deadline)
            {
                return TaskStatus.Running;
            }

            Controller.ConsumeHit();
            completed = true;
            return TaskStatus.Success;
        }

        /// <summary>实现基类的 OnEnd 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnEnd()
        {
            DiagTaskEnd();
            if (ComponentsReady && !completed)
            {
                Controller.ClearActionParameters();
            }
        }
    }

    /// <summary>敌人行为、动作与通行的行为树任务 ExecuteCrawl，由框架重写入口调度；具体读取和写入沿成员调用链执行。</summary>
    [TaskCategory("敌人智能/动作")]
    [TaskDescription("沿寻路方向爬行，超时后请求起身。")]
    public class ExecuteCrawl : EnemyTaskBase
    {
        private float endTime;
        private bool completed;
        private VillagerQTEParticipant qteParticipant;
        /// <summary>实现基类的 OnAwake 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnAwake()
        {
            base.OnAwake();
            if (TaskGameObject != null)
            {
                qteParticipant = TaskGameObject.GetComponent<VillagerQTEParticipant>();
            }
        }

        /// <summary>实现基类的 OnStart 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnStart()
        {
            DiagTaskStart();
            completed = false;
            if (!ComponentsReady)
            {
                return;
            }

            Controller.actionCoordinator.RequestAction(GameArchitecture.ActionKind.Crawl, GetType().Name);
            endTime = Time.time + Controller.crawlDuration;
        }

        /// <summary>实现基类的 OnUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override TaskStatus OnUpdate()
        {
            if (!ComponentsReady)
            {
                return TaskStatus.Failure;
            }

            if (Controller.IsDead || Controller.HasPendingHit)
            {
                return TaskStatus.Failure;
            }

            if (Controller.CanEvaluateCrawlCombatAction && qteParticipant != null && qteParticipant.TryStartLegBiteFromAI(Controller.Player))
            {
                completed = true;
                return TaskStatus.Success;
            }

            if (Controller.CanCrawlAttack())
            {
                return TaskStatus.Success;
            }

            if (Controller.Player != null)
            {
                Controller.actionCoordinator.RequestPathTarget(Controller.CurrentChaseTarget);
            }

            if (Controller.IsPermanentlyCrawling)
            {
                return TaskStatus.Running;
            }

            if (Time.time < endTime)
            {
                return TaskStatus.Running;
            }

            Controller.RequestStandUp();
            completed = true;
            return TaskStatus.Success;
        }

        /// <summary>实现基类的 OnEnd 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnEnd()
        {
            DiagTaskEnd();
            if (ComponentsReady && !completed)
            {
                Controller.actionCoordinator.RequestStopMovement();
            }
        }
    }

    /// <summary>敌人行为、动作与通行的行为树任务 ExecuteStandUp，由框架重写入口调度；具体读取和写入沿成员调用链执行。</summary>
    [TaskCategory("敌人智能/动作")]
    [TaskDescription("执行起身并等待完成信号。")]
    public class ExecuteStandUp : EnemyTaskBase
    {
        private float deadline;
        private float bufferDeadline;
        private bool completed;
        private bool timeoutRequested;
        /// <summary>实现基类的 OnStart 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnStart()
        {
            DiagTaskStart();
            completed = false;
            timeoutRequested = false;
            if (!ComponentsReady)
            {
                return;
            }

            Controller.actionCoordinator.RequestAction(GameArchitecture.ActionKind.GetUp, GetType().Name);
            deadline = Time.time + Controller.actionSafetyTimeout;
            bufferDeadline = deadline + 0.25f;
        }

        /// <summary>实现基类的 OnUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override TaskStatus OnUpdate()
        {
            if (!ComponentsReady)
            {
                return TaskStatus.Failure;
            }

            if (Controller.IsDead || Controller.HasPendingHit)
            {
                return TaskStatus.Failure;
            }

            if (Controller.StandUpFinished)
            {
                Controller.CompleteStandUp();
                completed = true;
                return TaskStatus.Success;
            }

            if (Time.time >= deadline && !timeoutRequested)
            {
                timeoutRequested = true;
                Controller.ClearActionParameters();
                Controller.actionCoordinator.RequestMovementMode(EnemyMovementMode.FullyStopped);
            }

            if (Time.time >= bufferDeadline)
            {
                Controller.CancelStandUpAndResumeCrawl();
                completed = true;
                Debug.LogWarning("[ExecuteStandUp] 起身动画超时，已恢复为爬行状态。");
                return TaskStatus.Success;
            }

            return TaskStatus.Running;
        }

        /// <summary>实现基类的 OnEnd 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnEnd()
        {
            DiagTaskEnd();
            if (ComponentsReady && !completed)
            {
                Controller.actionCoordinator.RequestStopMovement();
            }
        }
    }

    /// <summary>敌人行为、动作与通行的行为树任务 ExecuteAttack，由框架重写入口调度；具体读取和写入沿成员调用链执行。</summary>
    [TaskCategory("敌人智能/动作")]
    [TaskDescription("执行攻击并等待统一结束信号。")]
    public class ExecuteAttack : EnemyTaskBase
    {
        private float deadline;
        private float bufferDeadline;
        private bool started;
        private bool timeoutRequested;
        /// <summary>实现基类的 OnStart 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnStart()
        {
            DiagTaskStart();
            started = ComponentsReady && Controller.actionCoordinator.RequestAction(GameArchitecture.ActionKind.Attack, GetType().Name).HasAccept;
            timeoutRequested = false;
            if (!started)
            {
                return;
            }

            deadline = Time.time + Controller.actionSafetyTimeout;
            if (Controller.HasActiveJaws && Controller.IsPhaseFourMeleeAttackActive)
            {
                // 0200 起手、一次 0201 循环及 0202 收势最长 500 源帧。
                deadline = Mathf.Max(deadline, Time.time + 500f / 60f);
            }
            bufferDeadline = deadline + 0.25f;
        }

        /// <summary>实现基类的 OnUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override TaskStatus OnUpdate()
        {
            if (!ComponentsReady || !started)
            {
                return TaskStatus.Failure;
            }

            if (Controller.IsDead || Controller.HasPendingHit || Controller.HasPendingCrawl || Controller.HasPendingStandUp)
            {
                return TaskStatus.Failure;
            }

            if (Controller.AttackFinished)
            {
                return TaskStatus.Success;
            }

            if (Time.time >= deadline && !timeoutRequested)
            {
                timeoutRequested = true;
                Controller.EndAttack();
            }

            if (Time.time >= bufferDeadline)
            {
                Debug.LogWarning("[ExecuteAttack] 攻击动画超时未退出，强制失败。");
                return TaskStatus.Failure;
            }

            return TaskStatus.Running;
        }

        /// <summary>实现基类的 OnEnd 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnEnd()
        {
            DiagTaskEnd();
            if (ComponentsReady && started)
            {
                Controller.EndAttack();
                started = false;
            }
        }
    }

    /// <summary>敌人行为、动作与通行的行为树任务 ExecuteCrawlAttack，由框架重写入口调度；具体读取和写入沿成员调用链执行。</summary>
    [TaskCategory("敌人智能/动作")]
    [TaskDescription("停止爬行移动，面向玩家执行一次爬行攻击并等待动画完成。")]
    public class ExecuteCrawlAttack : EnemyTaskBase
    {
        private float deadline;
        private float bufferDeadline;
        private bool started;
        private bool timeoutRequested;
        private bool completed;
        /// <summary>实现基类的 OnStart 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnStart()
        {
            DiagTaskStart();
            started = ComponentsReady && Controller.actionCoordinator.RequestAction(GameArchitecture.ActionKind.Attack, GetType().Name, true).HasAccept;
            completed = false;
            timeoutRequested = false;
            if (started)
            {
                deadline = Time.time + Controller.actionSafetyTimeout;
                bufferDeadline = deadline + 0.25f;
            }
        }

        /// <summary>实现基类的 OnUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override TaskStatus OnUpdate()
        {
            if (!ComponentsReady || !started)
            {
                return TaskStatus.Failure;
            }

            if (Controller.IsDead || Controller.HasPendingHit || Controller.HasPendingStandUp)
            {
                return TaskStatus.Failure;
            }

            if (Controller.AttackFinished)
            {
                completed = true;
                return TaskStatus.Success;
            }

            if (Time.time >= deadline && !timeoutRequested)
            {
                timeoutRequested = true;
                Controller.EndCrawlAttack();
            }

            if (Time.time >= bufferDeadline)
            {
                Debug.LogWarning("[ExecuteCrawlAttack] 爬行攻击动画超时未退出，已强制恢复爬行。");
                Controller.EndCrawlAttack();
                Controller.RestoreCrawlAfterAttack();
                completed = true;
                return TaskStatus.Success;
            }

            return TaskStatus.Running;
        }

        /// <summary>实现基类的 OnEnd 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnEnd()
        {
            DiagTaskEnd();
            if (!ComponentsReady)
            {
                return;
            }

            if (completed && !Controller.IsDead && !Controller.HasPendingHit && !Controller.HasPendingStandUp)
            {
                Controller.EndCrawlAttack();
                Controller.RestoreCrawlAfterAttack();
            }
            else
            {
                Controller.EndCrawlAttack();
            }
        }
    }

    /// <summary>敌人行为、动作与通行的行为树任务 TryStartFrontGrabQTE，由框架重写入口调度；具体读取和写入沿成员调用链执行。</summary>
    [TaskCategory("敌人智能/动作")]
    [TaskDescription("向里昂快速反应事件协调器提交一次正面抓取请求，提交后立即结束。")]
    public class TryStartFrontGrabQTE : EnemyTaskBase
    {
        private VillagerQTEParticipant participant;
        private bool attempted;
        /// <summary>实现基类的 OnAwake 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnAwake()
        {
            base.OnAwake();
            if (TaskGameObject != null)
            {
                participant = TaskGameObject.GetComponent<VillagerQTEParticipant>();
            }
        }

        /// <summary>实现基类的 OnStart 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnStart()
        {
            attempted = false;
        }

        /// <summary>实现基类的 OnUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override TaskStatus OnUpdate()
        {
            if (attempted || !ComponentsReady || !Controller.CanEvaluateStandingQTEAction || participant == null)
            {
                return TaskStatus.Failure;
            }

            attempted = true;
            if (EnemyAIManager.Instance == null)
            {
                return TaskStatus.Failure;
            }

            IPlayerQTEGateway coordinator;
            EnemyAIManager manager = EnemyAIManager.Instance;
            if (manager != null)
            {
                coordinator = manager.ReadPlayerQte(Controller.Player);
            }
            else
            {
                coordinator = Controller.Player.GetComponent<IPlayerQTEGateway>();
            }
            if (coordinator == null)
            {
                RecordStandingGrabRejection(QTECancelReason.ResourceMissing);
                return TaskStatus.Failure;
            }

            if (participant.CanAttemptRearBiteNeck(Controller.Player) && TryStartStandingGrab(coordinator, QTEKind.RearBiteNeck))
            {
                return TaskStatus.Success;
            }

            if (participant.CanAttemptFrontGrab(Controller.Player) && TryStartStandingGrab(coordinator, QTEKind.FrontGrab))
            {
                return TaskStatus.Success;
            }

            return TaskStatus.Failure;
        }

        /// <summary>实现基类的 OnEnd 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnEnd()
        {
        }

        private bool TryStartStandingGrab(IPlayerQTEGateway coordinator, QTEKind kind)
        {
            if (!EnemyAIManager.Instance.TryAcquireQTEReservation(Controller, kind))
            {
                return false;
            }

            if (Controller.combatModule != null && Controller.combatModule.NativeCombatProfile != null)
            {
                if (Controller.combatModule.TryBeginGrabAttack(Controller.Player, kind))
                {
                    return true;
                }
                EnemyAIManager.Instance.CompleteQTEAttempt(Controller, kind, false);
                return false;
            }

            if (coordinator.TryStart(kind, participant, out _))
            {
                EnemyAIManager.Instance.CompleteQTEAttempt(Controller, kind, true);
                return true;
            }

            participant.RecordQTERejection(coordinator.LastRejectionReason, kind);
            EnemyAIManager.Instance.CompleteQTEAttempt(Controller, kind, false);
            return false;
        }

        private void RecordStandingGrabRejection(QTECancelReason reason)
        {
            QTEKind kind;
            if (participant.CanAttemptRearBiteNeck(Controller.Player))
            {
                kind = QTEKind.RearBiteNeck;
            }
            else
            {
                kind = QTEKind.FrontGrab;
            }

            participant.RecordQTERejection(reason, kind);
        }
    }

    /// <summary>敌人行为、动作与通行的行为树任务 TryStartEnemyQTEBase，由框架重写入口调度；具体读取和写入沿成员调用链执行。</summary>
    [TaskCategory("敌人智能/动作")]
    [TaskDescription("持续更新玩家目的地并追击。")]
    public abstract class TryStartEnemyQTEBase : EnemyTaskBase
    {
        private VillagerQTEParticipant participant;
        private bool attempted;
        protected abstract QTEKind Kind { get; }

        /// <summary>实现基类的 OnAwake 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnAwake()
        {
            base.OnAwake();
            if (TaskGameObject != null)
            {
                participant = TaskGameObject.GetComponent<VillagerQTEParticipant>();
            }
        }

        /// <summary>实现基类的 OnStart 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnStart()
        {
            attempted = false;
        }

        /// <summary>实现基类的 OnUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override TaskStatus OnUpdate()
        {
            bool canEvaluate;
            if (Kind == QTEKind.LegBite)
            {
                canEvaluate = ComponentsReady && Controller.CanEvaluateCrawlCombatAction;
            }
            else
            {
                canEvaluate = ComponentsReady && Controller.CanEvaluateStandingQTEAction;
            }

            if (attempted || !canEvaluate || participant == null)
            {
                return TaskStatus.Failure;
            }

            attempted = true;
            if (EnemyAIManager.Instance == null || !EnemyAIManager.Instance.TryAcquireQTEReservation(Controller, Kind))
            {
                return TaskStatus.Failure;
            }

            IPlayerQTEGateway coordinator;
            EnemyAIManager manager = EnemyAIManager.Instance;
            if (manager != null)
            {
                coordinator = manager.ReadPlayerQte(Controller.Player);
            }
            else
            {
                coordinator = Controller.Player.GetComponent<IPlayerQTEGateway>();
            }
            if (coordinator == null)
            {
                participant.RecordQTERejection(QTECancelReason.ResourceMissing, Kind);
                EnemyAIManager.Instance.CompleteQTEAttempt(Controller, Kind, false);
                return TaskStatus.Failure;
            }

            if (Kind == QTEKind.ChainsawExecution && Controller.combatModule != null)
            {
                if (Controller.combatModule.TryBeginChainsawThreat())
                {
                    return TaskStatus.Success;
                }
                EnemyAIManager.Instance.CompleteQTEAttempt(Controller, Kind, false);
                return TaskStatus.Failure;
            }
            if (Kind == QTEKind.RearBiteNeck && Controller.combatModule != null && Controller.combatModule.NativeCombatProfile != null)
            {
                if (Controller.combatModule.TryBeginGrabAttack(Controller.Player, Kind))
                {
                    return TaskStatus.Success;
                }
                EnemyAIManager.Instance.CompleteQTEAttempt(Controller, Kind, false);
                return TaskStatus.Failure;
            }

            if (coordinator.TryStart(Kind, participant, out _))
            {
                EnemyAIManager.Instance.CompleteQTEAttempt(Controller, Kind, true);
                return TaskStatus.Success;
            }

            participant.RecordQTERejection(coordinator.LastRejectionReason, Kind);
            EnemyAIManager.Instance.CompleteQTEAttempt(Controller, Kind, false);
            return TaskStatus.Failure;
        }

        /// <summary>实现基类的 OnEnd 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnEnd()
        {
        }
    }

    /// <summary>敌人行为、动作与通行的行为树任务 TryStartRearBiteNeckQTE，由框架重写入口调度；具体读取和写入沿成员调用链执行。</summary>
    [TaskCategory("敌人智能/动作")]
    [TaskDescription("向里昂快速反应事件协调器提交一次背后咬脖子请求。")]
    public class TryStartRearBiteNeckQTE : TryStartEnemyQTEBase
    {
        protected override QTEKind Kind => QTEKind.RearBiteNeck;
    }

    /// <summary>敌人行为、动作与通行的行为树任务 TryStartLegBiteQTE，由框架重写入口调度；具体读取和写入沿成员调用链执行。</summary>
    [TaskCategory("敌人智能/动作")]
    [TaskDescription("向里昂快速反应事件协调器提交一次倒地咬腿请求。")]
    public class TryStartLegBiteQTE : TryStartEnemyQTEBase
    {
        protected override QTEKind Kind => QTEKind.LegBite;
    }

    /// <summary>敌人行为、动作与通行的行为树任务 TryStartChainsawExecutionQTE，由框架重写入口调度；具体读取和写入沿成员调用链执行。</summary>
    [TaskCategory("敌人智能/动作")]
    [TaskDescription("向里昂快速反应事件协调器提交一次电锯处决请求。")]
    public class TryStartChainsawExecutionQTE : TryStartEnemyQTEBase
    {
        protected override QTEKind Kind => QTEKind.ChainsawExecution;
    }

    /// <summary>敌人行为、动作与通行的行为树任务 ExecuteCombat，由框架重写入口调度；具体读取和写入沿成员调用链执行。</summary>
    [TaskCategory("敌人智能/动作")]
    [TaskDescription("在一个持续任务内完成追击、近身转向和普通攻击。")]
    public class ExecuteCombat : EnemyTaskBase
    {
        private float attackDeadline;
        /// <summary>实现基类的 OnStart 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnStart()
        {
            DiagTaskStart();
            if (ComponentsReady)
            {
                attackDeadline = Time.time + Controller.actionSafetyTimeout;
            }
            if (ComponentsReady && Controller.IsCombatEngaged && Controller.CurrentState != VillagerState.Attack)
            {
                Controller.actionCoordinator.RequestAction(GameArchitecture.ActionKind.Chase, GetType().Name);
            }
        }

        /// <summary>实现基类的 OnUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override TaskStatus OnUpdate()
        {
            if (!ComponentsReady || Controller.Player == null)
            {
                return TaskStatus.Failure;
            }

            if (Controller.IsDead || Controller.HasPendingHit || Controller.HasPendingCrawl || Controller.HasPendingStandUp)
            {
                return TaskStatus.Failure;
            }

            if (!Controller.IsCombatEngaged)
            {
                return TaskStatus.Failure;
            }

            if (Controller.CurrentState == VillagerState.Attack)
            {
                if (Controller.AttackFinished || Time.time >= attackDeadline)
                {
                    Controller.EndAttack();
                }

                return TaskStatus.Running;
            }

            if (Controller.CanAttack())
            {
                if (Controller.actionCoordinator.RequestAction(GameArchitecture.ActionKind.Attack, GetType().Name).HasAccept)
                {
                    attackDeadline = Time.time + Controller.actionSafetyTimeout;
                    return TaskStatus.Running;
                }
            }

            Controller.ContinueTacticalCombat();

            return TaskStatus.Running;
        }

        /// <summary>实现基类的 OnEnd 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnEnd()
        {
            DiagTaskEnd();
            if (ComponentsReady && Controller.CurrentState == VillagerState.Attack)
            {
                Controller.EndAttack();
            }
        }
    }

    /// <summary>敌人行为、动作与通行的行为树任务 ExecuteChaseRecovery，由框架重写入口调度；具体读取和写入沿成员调用链执行。</summary>
    [TaskCategory("敌人智能/动作")]
    [TaskDescription("保持追击意图，在路径失败时面向玩家并按间隔恢复可达目标。")]
    public class ExecuteChaseRecovery : ExecuteCombat
    {
    }

    /*

    [TaskCategory("敌人智能/动作")]
    [TaskDescription("鎸佺画鏇存柊鐜╁鐩殑鍦板苟杩藉嚮銆?)]
    */
    /// <summary>敌人行为、动作与通行的行为树任务 ChasePlayer，由框架重写入口调度；具体读取和写入沿成员调用链执行。</summary>
    [TaskCategory("敌人智能/动作")]
    [TaskDescription("持续更新玩家目标并追击。")]
    public class ChasePlayer : EnemyTaskBase
    {
        /// <summary>实现基类的 OnStart 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnStart()
        {
            DiagTaskStart();
            if (ComponentsReady)
            {
                Controller.actionCoordinator.RequestAction(GameArchitecture.ActionKind.Chase, GetType().Name);
            }
        }

        /// <summary>实现基类的 OnUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override TaskStatus OnUpdate()
        {
            if (!ComponentsReady || Controller.Player == null)
            {
                return TaskStatus.Failure;
            }

            if (Controller.IsDead || Controller.HasPendingHit || Controller.HasPendingCrawl || Controller.HasPendingStandUp)
            {
                return TaskStatus.Failure;
            }

            if (!Controller.IsCombatEngaged)
            {
                return TaskStatus.Success;
            }

            if (!Controller.ShouldChasePlayer)
            {
                return TaskStatus.Success;
            }

            // 控制器是站立追击的唯一目的地写入者。
            return TaskStatus.Running;
        }

        /// <summary>实现基类的 OnEnd 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnEnd()
        {
            DiagTaskEnd();
            if (ComponentsReady)
            {
                global::EnemyAIManager receiverValue4 = EnemyAIManager.Instance;
                if (!global::System.Object.ReferenceEquals(receiverValue4, null))
                {
                    receiverValue4.ReleaseCombatReservation(Controller);
                }
            }
        }
    }

    /// <summary>敌人行为、动作与通行的行为树任务 InvestigatePlayer，由框架重写入口调度；具体读取和写入沿成员调用链执行。</summary>
    [TaskCategory("敌人智能/动作")]
    [TaskDescription("停止移动、观察玩家并等待警觉度确认。")]
    public class InvestigatePlayer : EnemyTaskBase
    {
        /// <summary>实现基类的 OnStart 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnStart()
        {
            DiagTaskStart();
            if (ComponentsReady)
            {
                Controller.BeginAlert();
            }
        }

        /// <summary>实现基类的 OnUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override TaskStatus OnUpdate()
        {
            if (!ComponentsReady || Controller.IsDead)
            {
                return TaskStatus.Failure;
            }

            if (Controller.HasPendingHit || Controller.HasPendingCrawl || Controller.HasPendingStandUp)
            {
                return TaskStatus.Failure;
            }

            if (Controller.IsFullyAwareOfPlayer || !Controller.HasAnyPlayerAwareness)
            {
                return TaskStatus.Success;
            }

            if (Controller.UpdateInvestigation())
            {
                return TaskStatus.Success;
            }
            else
            {
                return TaskStatus.Running;
            }
        }

        /// <summary>实现基类的 OnEnd 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnEnd()
        {
            DiagTaskEnd();
            if (ComponentsReady)
            {
                Controller.actionCoordinator.RequestStopMovement();
                global::EnemyAIManager receiverValue6 = EnemyAIManager.Instance;
                if (!global::System.Object.ReferenceEquals(receiverValue6, null))
                {
                    receiverValue6.ReleaseCombatReservation(Controller);
                }
            }
        }
    }

    /// <summary>敌人行为、动作与通行的行为树任务 HoldCombatPosition，由框架重写入口调度；具体读取和写入沿成员调用链执行。</summary>
    [TaskCategory("敌人智能/动作")]
    [TaskDescription("在攻击范围内面向玩家等待攻击冷却，避免移动与攻击状态反复切换。")]
    public class HoldCombatPosition : EnemyTaskBase
    {
        /// <summary>实现基类的 OnStart 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnStart()
        {
            DiagTaskStart();
            if (ComponentsReady)
            {
                Controller.BeginCombatHold();
            }
        }

        /// <summary>实现基类的 OnUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override TaskStatus OnUpdate()
        {
            if (!ComponentsReady || Controller.IsDead)
            {
                return TaskStatus.Failure;
            }

            if (Controller.HasPendingHit || Controller.HasPendingCrawl || Controller.HasPendingStandUp)
            {
                return TaskStatus.Failure;
            }

            Controller.UpdateCombatFacing();
            if (Controller.ShouldHoldCombatPosition)
            {
                return TaskStatus.Running;
            }
            else
            {
                return TaskStatus.Success;
            }
        }

        /// <summary>实现基类的 OnEnd 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnEnd()
        {
            DiagTaskEnd();
            if (ComponentsReady)
            {
                Controller.StopPathMovementWithAnimationBlend();
            }
        }
    }

    /// <summary>敌人行为、动作与通行的行为树任务 SelectPatrolPoint，由框架重写入口调度；具体读取和写入沿成员调用链执行。</summary>
    [TaskCategory("敌人智能/动作")]
    [TaskDescription("从巡逻半径内选择同一可达区域的寻路节点。")]
    public class SelectPatrolPoint : EnemyTaskBase
    {
        [BehaviorDesigner.Runtime.Tasks.Tooltip("只在正式村庄的开场发现阶段选择巡逻路线。")]
        public bool villageOpeningOnly;
        private const int MaxAttempts = 8;
        /// <summary>实现基类的 OnUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override TaskStatus OnUpdate()
        {
            if (!ComponentsReady || AstarPath.active == null)
            {
                return TaskStatus.Failure;
            }

            float patrolRadius = Controller.patrolRadius;
            if (villageOpeningOnly)
            {
                EnemyAIManager manager = EnemyAIManager.Instance;
                if (manager == null || !manager.AwaitsVillageDiscovery)
                {
                    return TaskStatus.Failure;
                }

                if (Controller.HasVillageVisualSuspicion || Controller.HasVillageInvestigationTarget)
                {
                    return TaskStatus.Success;
                }

                if (Controller.actionCoordinator != null && Controller.actionCoordinator.HasVillagePatrolPost)
                {
                    NNInfo postOrigin = AstarPath.active.GetNearest(Controller.transform.position, NearestNodeConstraint.Walkable);
                    if (postOrigin.node == null)
                    {
                        return TaskStatus.Failure;
                    }

                    for (int attempt = 0; attempt < 2; attempt++)
                    {
                        if (!Controller.actionCoordinator.TrySelectNextVillagePatrolDestination(out Vector3 destination, out bool holdInPlace))
                        {
                            break;
                        }

                        if (holdInPlace)
                        {
                            Controller.ClearPatrolTarget();
                            return TaskStatus.Success;
                        }

                        NNInfo targetNode = AstarPath.active.GetNearest(destination, NearestNodeConstraint.Walkable);
                        float snapLimit = Mathf.Max(Agent.graphSnapDistance, 2.0f);
                        if (targetNode.node != null && targetNode.node.Area == postOrigin.node.Area && Vector3.Distance(destination, targetNode.position) <= snapLimit)
                        {
                            Controller.SetPatrolTarget(targetNode.position);
                            return TaskStatus.Success;
                        }

                        Controller.actionCoordinator.AdvanceVillageRouteIndex();
                    }

                    Controller.ClearPatrolTarget();
                    return TaskStatus.Success;
                }

                patrolRadius = Mathf.Min(patrolRadius, 4.5f);
            }

            NNInfo origin = AstarPath.active.GetNearest(Controller.transform.position, NearestNodeConstraint.Walkable);
            if (origin.node == null)
            {
                return TaskStatus.Failure;
            }

            for (int i = 0; i < MaxAttempts; i++)
            {
                Vector2 offset = Random.insideUnitCircle * patrolRadius;
                Vector3 candidate = Controller.PatrolCenter + new Vector3(offset.x, 0f, offset.y);
                NNInfo nearest = AstarPath.active.GetNearest(candidate, NearestNodeConstraint.Walkable);
                if (nearest.node == null || nearest.node.Area != origin.node.Area || Vector3.Distance(candidate, nearest.position) > Agent.graphSnapDistance)
                {
                    continue;
                }

                if (villageOpeningOnly && IsNearAnotherEnemy(nearest.position, 3.0f) && i < MaxAttempts - 1)
                {
                    continue;
                }

                Controller.SetPatrolTarget(nearest.position);
                return TaskStatus.Success;
            }

            Controller.ClearPatrolTarget();
            return TaskStatus.Failure;
        }

        private bool IsNearAnotherEnemy(Vector3 candidate, float minimumSpacing)
        {
            EnemyAIManager manager = EnemyAIManager.Instance;
            if (manager == null)
            {
                return false;
            }

            float minSqr = minimumSpacing * minimumSpacing;
            System.Collections.Generic.IReadOnlyList<VillagerController> allEnemies = manager.ReadEnemies;
            for (int index = 0; index < allEnemies.Count; index++)
            {
                VillagerController other = allEnemies[index];
                if (other == null || other == Controller || other.IsDead || !other.gameObject.activeInHierarchy)
                {
                    continue;
                }

                Vector3 diff = other.transform.position - candidate;
                diff.y = 0f;
                if (diff.sqrMagnitude < minSqr)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>敌人行为、动作与通行的行为树任务 MoveToPatrolPoint，由框架重写入口调度；具体读取和写入沿成员调用链执行。</summary>
    [TaskCategory("敌人智能/动作")]
    [TaskDescription("移动到控制器保存的巡逻点。")]
    public class MoveToPatrolPoint : EnemyTaskBase
    {
        [BehaviorDesigner.Runtime.Tasks.Tooltip("村庄战斗开始时结束开场巡逻。")]
        public bool villageOpeningOnly;
        private bool pausedForVillagePerception;
        /// <summary>实现基类的 OnStart 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnStart()
        {
            DiagTaskStart();
            pausedForVillagePerception = false;
            if (!ComponentsReady)
            {
                return;
            }

            if (villageOpeningOnly && (Controller.HasVillageVisualSuspicion || Controller.HasVillageInvestigationTarget))
            {
                pausedForVillagePerception = true;
                return;
            }

            if (!Controller.HasPatrolTarget)
            {
                return;
            }

            Controller.actionCoordinator.RequestAction(GameArchitecture.ActionKind.Patrol, GetType().Name);
            Controller.actionCoordinator.RequestPathTarget(Controller.PatrolTarget);
        }

        /// <summary>实现基类的 OnUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override TaskStatus OnUpdate()
        {
            if (!ComponentsReady)
            {
                return TaskStatus.Failure;
            }

            if (Controller.IsDead || Controller.IsQTEControlled || Controller.HasPendingHit || Controller.HasPendingCrawl ||
                Controller.HasPendingStandUp || (!villageOpeningOnly && Controller.HasAnyPlayerAwareness))
            {
                return TaskStatus.Failure;
            }

            if (villageOpeningOnly)
            {
                EnemyAIManager manager = EnemyAIManager.Instance;
                if (manager == null || !manager.AwaitsVillageDiscovery)
                {
                    return TaskStatus.Failure;
                }

                if (Controller.HasVillageVisualSuspicion)
                {
                    pausedForVillagePerception = true;
                    Controller.actionCoordinator.RequestStopMovement();
                    Controller.UpdateVillageSuspicionFacing();
                    return TaskStatus.Running;
                }

                if (Controller.HasVillageInvestigationTarget)
                {
                    pausedForVillagePerception = true;
                    if (Controller.UpdateInvestigation())
                    {
                        return TaskStatus.Success;
                    }

                    return TaskStatus.Running;
                }

                if (pausedForVillagePerception)
                {
                    pausedForVillagePerception = false;
                    if (!Controller.HasPatrolTarget)
                    {
                        return TaskStatus.Success;
                    }

                    Controller.actionCoordinator.RequestAction(GameArchitecture.ActionKind.Patrol, GetType().Name);
                    Controller.actionCoordinator.RequestPathTarget(Controller.PatrolTarget);
                }

                if (!Controller.HasPatrolTarget && Controller.actionCoordinator != null && Controller.actionCoordinator.ReadVillageStationHoldPending)
                {
                    Controller.actionCoordinator.ClearVillageStationHoldPending();
                    return TaskStatus.Success;
                }
            }

            if (!Controller.HasPatrolTarget)
            {
                return TaskStatus.Failure;
            }

            if (Agent.CurrentPathState == PathAgentState.Failed)
            {
                if (villageOpeningOnly && Controller.actionCoordinator != null)
                {
                    Controller.actionCoordinator.AdvanceVillageRouteIndex();
                }

                return TaskStatus.Failure;
            }

            if (villageOpeningOnly && Controller.HasPatrolTarget && !pausedForVillagePerception)
            {
                Vector3 toTarget = Controller.PatrolTarget - Controller.transform.position;
                toTarget.y = 0f;
                float arrivalRadius = Mathf.Max(Agent.waypointReachedRadius, 0.65f);
                if (toTarget.sqrMagnitude <= arrivalRadius * arrivalRadius)
                {
                    if (Controller.actionCoordinator != null)
                    {
                        Controller.actionCoordinator.AdvanceVillageRouteIndex();
                    }

                    return TaskStatus.Success;
                }
            }

            if (Agent.CurrentPathState == PathAgentState.Arrived)
            {
                if (villageOpeningOnly && Controller.actionCoordinator != null)
                {
                    Controller.actionCoordinator.AdvanceVillageRouteIndex();
                }

                return TaskStatus.Success;
            }

            return TaskStatus.Running;
        }

        /// <summary>实现基类的 OnEnd 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnEnd()
        {
            DiagTaskEnd();
            pausedForVillagePerception = false;
            if (ComponentsReady)
            {
                Controller.ClearPatrolTarget();
                Controller.actionCoordinator.RequestStopMovement();
            }
        }
    }

    /// <summary>敌人行为、动作与通行的行为树任务 PatrolInPlace，由框架重写入口调度；具体读取和写入沿成员调用链执行。</summary>
    [TaskCategory("敌人智能/动作")]
    [TaskDescription("敌人停留在当前位置观察四周，并缓慢转向随机方向。")]
    public class PatrolInPlace : EnemyTaskBase
    {
        private const float TurnParameterHoldDuration = 0.15f;
        private float endTime;
        private float releaseTurnTime;
        private bool turnReleased;
        private Quaternion targetRotation;
        /// <summary>实现基类的 OnStart 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnStart()
        {
            DiagTaskStart();
            if (!ComponentsReady)
            {
                return;
            }

            float maximumTurnAngle = Mathf.Clamp(Controller.stationaryPatrolMaxTurnAngle, 0f, 180f);
            float minimumTurnAngle = Mathf.Min(maximumTurnAngle, Mathf.Max(25f, maximumTurnAngle * 0.45f));
            float turnMagnitude = Random.Range(minimumTurnAngle, maximumTurnAngle);
            float turnAngle;
            if (Random.value < 0.5f)
            {
                turnAngle = -turnMagnitude;
            }
            else
            {
                turnAngle = turnMagnitude;
            }

            targetRotation = Controller.transform.rotation * Quaternion.Euler(0f, turnAngle, 0f);
            Controller.BeginStationaryPatrol(turnAngle);
            turnReleased = false;
            releaseTurnTime = Time.time + TurnParameterHoldDuration;
            float minimum = Mathf.Min(Controller.stationaryPatrolMinDuration, Controller.stationaryPatrolMaxDuration);
            float maximum = Mathf.Max(Controller.stationaryPatrolMinDuration, Controller.stationaryPatrolMaxDuration);
            endTime = Time.time + Random.Range(minimum, maximum);
        }

        /// <summary>实现基类的 OnUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override TaskStatus OnUpdate()
        {
            if (!ComponentsReady || Controller.IsDead)
            {
                return TaskStatus.Failure;
            }

            if (Controller.HasPendingHit || Controller.HasPendingCrawl || Controller.HasPendingStandUp || Controller.HasAnyPlayerAwareness)
            {
                return TaskStatus.Failure;
            }

            if (!turnReleased && Time.time >= releaseTurnTime)
            {
                turnReleased = true;
                Controller.ReleaseStationaryPatrolTurn();
            }

            Controller.UpdateStationaryPatrolFacing(targetRotation);
            if (Time.time >= endTime)
            {
                return TaskStatus.Success;
            }
            else
            {
                return TaskStatus.Running;
            }
        }

        /// <summary>实现基类的 OnEnd 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnEnd()
        {
            DiagTaskEnd();
            if (ComponentsReady)
            {
                Controller.EndStationaryPatrol();
            }
        }
    }

    /// <summary>敌人行为、动作与通行的行为树任务 IdleWait，由框架重写入口调度；具体读取和写入沿成员调用链执行。</summary>
    [TaskCategory("敌人智能/动作")]
    [TaskDescription("进入空闲并等待一段随机时间。")]
    public class IdleWait : EnemyTaskBase
    {
        private float endTime;
        private bool villageOpeningDwell;
        private Vector3 villageLookPosition;
        /// <summary>实现基类的 OnStart 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnStart()
        {
            DiagTaskStart();
            villageOpeningDwell = false;
            if (!ComponentsReady)
            {
                return;
            }

            Controller.actionCoordinator.RequestAction(GameArchitecture.ActionKind.Idle, GetType().Name);
            EnemyAIManager manager = EnemyAIManager.Instance;
            if (manager != null && manager.AwaitsVillageDiscovery)
            {
                if (Controller.HasVillageVisualSuspicion || Controller.HasVillageInvestigationTarget)
                {
                    endTime = Time.time;
                    return;
                }

                if (Controller.actionCoordinator.HasVillagePatrolPost)
                {
                    Controller.actionCoordinator.ReadVillageDwellSettings(out float minSeconds, out float maxSeconds, out float lookSweepAngle, out bool isGuard, out float guardYaw);
                    endTime = Time.time + Random.Range(minSeconds, maxSeconds);
                    villageOpeningDwell = true;
                    float baseYaw;
                    if (isGuard)
                    {
                        baseYaw = guardYaw;
                    }
                    else
                    {
                        baseYaw = Controller.transform.eulerAngles.y;
                    }

                    float yawOffset = Random.Range(-lookSweepAngle, lookSweepAngle);
                    Quaternion lookRotation = Quaternion.Euler(0f, baseYaw + yawOffset, 0f);
                    villageLookPosition = Controller.transform.position + lookRotation * Vector3.forward * 4f;
                    return;
                }
            }

            endTime = Time.time + Random.Range(1f, 2.5f);
        }

        /// <summary>实现基类的 OnUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override TaskStatus OnUpdate()
        {
            if (!ComponentsReady)
            {
                return TaskStatus.Failure;
            }

            if (Controller.IsDead || Controller.HasPendingHit || Controller.HasPendingCrawl || Controller.HasPendingStandUp || Controller.HasAnyPlayerAwareness)
            {
                return TaskStatus.Success;
            }

            EnemyAIManager manager = EnemyAIManager.Instance;
            if (manager != null && manager.AwaitsVillageDiscovery)
            {
                if (Controller.HasVillageVisualSuspicion || Controller.HasVillageInvestigationTarget)
                {
                    return TaskStatus.Success;
                }

                if (villageOpeningDwell)
                {
                    Controller.FaceLookPosition(villageLookPosition, Controller.alertTurnSpeed * 0.45f);
                }
            }
            else if (villageOpeningDwell)
            {
                return TaskStatus.Success;
            }

            if (Time.time >= endTime)
            {
                return TaskStatus.Success;
            }
            else
            {
                return TaskStatus.Running;
            }
        }

        /// <summary>实现基类的 OnEnd 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override void OnEnd()
        {
            DiagTaskEnd();
            if (ComponentsReady)
            {
                Controller.actionCoordinator.RequestStopMovement();
            }
        }
    }

    /// <summary>敌人行为、动作与通行的行为树任务 StopAndClearMovement，由框架重写入口调度；具体读取和写入沿成员调用链执行。</summary>
    [TaskCategory("敌人智能/动作")]
    [TaskDescription("停止寻路并清理移动与动作参数。")]
    public class StopAndClearMovement : EnemyTaskBase
    {
        /// <summary>实现基类的 OnUpdate 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
        public override TaskStatus OnUpdate()
        {
            if (!ComponentsReady)
            {
                return TaskStatus.Failure;
            }

            Controller.actionCoordinator.RequestStopMovement();
            Controller.ClearActionParameters();
            return TaskStatus.Success;
        }
    }

    /// <summary>Phase 4B 远程薄壳：驱动远程敌人寻位至具备视线的有效射程点。</summary>
    [TaskCategory("敌人智能/动作")]
    [TaskDescription("移动到具备视线的远程有利攻击位置。")]
    public class ExecuteMoveToRangedVantagePoint : EnemyTaskBase
    {
        public override void OnStart()
        {
            DiagTaskStart();
        }

        public override TaskStatus OnUpdate()
        {
            if (!ComponentsReady || !Controller.CanRunRangedTask())
            {
                return TaskStatus.Failure;
            }

            GameArchitecture.IEnemyRangedCombatHost rangedHost = Controller.PhaseFourRangedHost;
            if (rangedHost == null)
            {
                return TaskStatus.Failure;
            }

            if (rangedHost.TickMoveToRangedVantagePoint())
            {
                return TaskStatus.Success;
            }

            return TaskStatus.Running;
        }

        public override void OnEnd()
        {
            DiagTaskEnd();
            if (ComponentsReady)
            {
                Controller.StopRangedMove();
            }
        }
    }

    /// <summary>Phase 4B 远程薄壳：委托远程宿主完成腰间补拔或弩机上弦装填。</summary>
    [TaskCategory("敌人智能/动作")]
    [TaskDescription("执行远程武器的装填或腰间补拔。")]
    public class ExecuteRangedReload : EnemyTaskBase
    {
        public override void OnStart()
        {
            DiagTaskStart();
        }

        public override TaskStatus OnUpdate()
        {
            if (!ComponentsReady || !Controller.CanRunRangedTask())
            {
                return TaskStatus.Failure;
            }

            GameArchitecture.IEnemyRangedCombatHost rangedHost = Controller.PhaseFourRangedHost;
            if (rangedHost == null)
            {
                return TaskStatus.Failure;
            }

            if (rangedHost.TickRangedReload())
            {
                return TaskStatus.Success;
            }

            return TaskStatus.Running;
        }

        public override void OnEnd()
        {
            DiagTaskEnd();
        }
    }

    /// <summary>Phase 4B 远程薄壳：预约敌群远程名额并执行瞄准与发射。</summary>
    [TaskCategory("敌人智能/动作")]
    [TaskDescription("占用攻击名额并完成远程瞄准与发射。")]
    public class ExecuteRangedAimAndFire : EnemyTaskBase
    {
        private bool reservationHeld;

        public override void OnStart()
        {
            DiagTaskStart();
            reservationHeld = false;
            if (!ComponentsReady)
            {
                return;
            }

            GameArchitecture.IEnemyRangedCombatHost rangedHost = Controller.PhaseFourRangedHost;
            if (rangedHost != null && Controller.CanStartRangedAttack())
            {
                Controller.StopRangedMove();
                reservationHeld = rangedHost.TryReserveRangedAttack();
            }
        }

        public override TaskStatus OnUpdate()
        {
            if (!ComponentsReady || !Controller.CanRunRangedTask())
            {
                return TaskStatus.Failure;
            }

            GameArchitecture.IEnemyRangedCombatHost rangedHost = Controller.PhaseFourRangedHost;
            if (rangedHost == null || Controller.IsQTEControlled || Controller.IsNavigationTraversalProtected)
            {
                return TaskStatus.Failure;
            }

            if (!reservationHeld)
            {
                if (!Controller.CanStartRangedAttack())
                {
                    return TaskStatus.Failure;
                }

                // 等待错峰名额时保持射程，避免跌回普通追击分支一路贴脸。
                reservationHeld = rangedHost.TryReserveRangedAttack();
                if (!reservationHeld)
                {
                    return TaskStatus.Running;
                }
            }

            if (rangedHost.TickRangedAimAndFire())
            {
                return TaskStatus.Success;
            }

            return TaskStatus.Running;
        }

        public override void OnEnd()
        {
            DiagTaskEnd();
            if (ComponentsReady && reservationHeld && Controller.PhaseFourRangedHost != null)
            {
                Controller.PhaseFourRangedHost.ReleaseRangedAttackReservation();
            }

            reservationHeld = false;
        }
    }
}
