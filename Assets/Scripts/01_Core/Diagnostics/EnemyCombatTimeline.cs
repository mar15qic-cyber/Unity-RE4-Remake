using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using UnityEngine;

/// <summary>按需采集纯数据，后台格式化和写入；停用时没有诊断分配。</summary>
[DefaultExecutionOrder(-300)]
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "敌人战斗时间轴")]
public class EnemyCombatTimeline : MonoBehaviour
{
    [Header("记录设置")]
    public bool enableRecording;
    public bool firstWaveOnly = true;
    [Min(.1f)]
    public float snapshotInterval = .5f;
    public VillagerController selectedEnemy;
    [Header("场景引用")]
    public EnemyAIManager manager;
    public LeonController player;
    private sealed class Entry
    {
        internal VillagerController enemy;
        internal int number, wave, key;
        internal Vector3 lastPosition;
        internal float lastSampleTime, stillDuration, nextSample;
    }

    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "敌人战斗时间轴+记录项")]
    private struct TimelineEntry
    {
        internal int sequence, frame, enemy, wave;
        internal float gameTime, realTimeTime;
        internal string category, text;
        internal bool isSnapshot;
        internal CombatTimelineSnapshot snapshot;
        internal CombatDiagnosticFields one, two, three, four, five, six, seven, eight;
    }

    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "敌人战斗时间轴+写入会话")]
    private sealed class WriteSession
    {
        private readonly TimelineEntry[] queue = new TimelineEntry[4096];
        private readonly int[] backItem = new int[4096], frontItem = new int[4096];
        private readonly Dictionary<int, int> cyclePosition = new(32);
        private readonly object queueLock = new();
        private readonly AutoResetEvent wake = new(false);
        private readonly string path;
        private readonly Thread thread;
        private int emptyPosition, queueFirst = -1, queueTail = -1;
        private volatile bool close, refresh;
        internal volatile string error;
        internal int missedEvent, missedSnapshot;
        internal WriteSession(string path)
        {
            this.path = path;
            for (int sequence = 0; sequence < backItem.Length; sequence++)
            {
                backItem[sequence] = sequence + 1;
            }

            backItem[backItem.Length - 1] = -1;
            thread = new Thread(Execute)
            {
                IsBackground = true,
                Name = "战斗时间轴写入"
            };
            thread.Start();
        }

        internal void Enqueue(in TimelineEntry item)
        {
            if (close || error != null)
            {
                return;
            }

            if (!Monitor.TryEnter(queueLock))
            {
                Missed(item.isSnapshot);
                return;
            }

            try
            {
                // 同一敌人只保留最新周期快照，状态事件不会被周期采样挤出。
                if (item.isSnapshot && cyclePosition.TryGetValue(item.enemy, out int /* 前一次位置。 */ previousPosition))
                {
                    RemoveValue(previousPosition);
                    Missed(true);
                }

                if (emptyPosition < 0 && !item.isSnapshot && cyclePosition.Count > 0)
                {
                    int evict = -1;
                    foreach (var pair in cyclePosition)
                    {
                        evict = pair.Value;
                        break;
                    }

                    RemoveValue(evict);
                    Missed(true);
                }

                if (emptyPosition < 0)
                {
                    Missed(item.isSnapshot);
                    return;
                }

                int position = emptyPosition;
                emptyPosition = backItem[position];
                queue[position] = item;
                frontItem[position] = queueTail;
                backItem[position] = -1;
                if (queueTail >= 0)
                {
                    backItem[queueTail] = position;
                }
                else
                {
                    queueFirst = position;
                }

                queueTail = position;
                if (item.isSnapshot)
                {
                    cyclePosition[item.enemy] = position;
                }
            }
            finally
            {
                Monitor.Exit(queueLock);
            }

            // 仅主线程生产和停止；后台退出不会提前释放仍可能使用的唤醒句柄。
            wake.Set();
        }

        private void RemoveValue(int position)
        {
            if (queue[position].isSnapshot)
            {
                cyclePosition.Remove(queue[position].enemy);
            }

            int front = frontItem[position], back = backItem[position];
            if (front >= 0)
            {
                backItem[front] = back;
            }
            else
            {
                queueFirst = back;
            }

            if (back >= 0)
            {
                frontItem[back] = front;
            }
            else
            {
                queueTail = front;
            }

            queue[position] = default;
            backItem[position] = emptyPosition;
            emptyPosition = position;
        }

        private void Missed(bool snapshot)
        {
            if (snapshot)
            {
                Interlocked.Increment(ref missedSnapshot);
            }
            else
            {
                Interlocked.Increment(ref missedEvent);
            }
        }

        private bool Extract(out TimelineEntry item)
        {
            lock (queueLock)
            {
                item = default;
                if (queueFirst < 0)
                {
                    return false;
                }

                item = queue[queueFirst];
                RemoveValue(queueFirst);
                return true;
            }
        }

        internal void RequestRefresh()
        {
            refresh = true;
            if (!close)
            {
                wake.Set();
            }
        }

        internal void Stop(bool waiting)
        {
            if (!close)
            {
                close = true;
                wake.Set();
            }

            if (waiting && thread.IsAlive)
            {
                thread.Join(1000);
            }
        }

        private void Execute()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using var write = new StreamWriter(path, false, new UTF8Encoding(true), 65536);
                var text = new StringBuilder(4096);
                write.WriteLine("敌人战斗时间轴；数值主线程采集，格式化及文件写入由后台完成。");
                DateTime nextRefresh = DateTime.UtcNow.AddSeconds(1);
                while (true)
                {
                    while (Extract(out var /* 当前时间轴入口。 */ item))
                    {
                        text.Clear();
                        text.Append("[记录").Append(item.sequence).Append("][游戏时间").Append(item.gameTime).Append("秒][实时时间").Append(item.realTimeTime).Append("秒][帧").Append(item.frame).Append("][第").Append(item.enemy).Append("号][波次").Append(item.wave).Append("][").Append(item.category).Append("] ");
                        if (item.isSnapshot)
                        {
                            item.snapshot.AppendValue(text);
                        }
                        else
                        {
                            text.Append(item.text);
                            item.one.AppendValue(text);
                            item.two.AppendValue(text);
                            item.three.AppendValue(text);
                            item.four.AppendValue(text);
                            item.five.AppendValue(text);
                            item.six.AppendValue(text);
                            item.seven.AppendValue(text);
                            item.eight.AppendValue(text);
                        }

                        write.WriteLine(text.ToString());
                    }

                    if (close)
                    {
                        break;
                    }

                    if (refresh || DateTime.UtcNow >= nextRefresh)
                    {
                        write.Flush();
                        refresh = false;
                        nextRefresh = DateTime.UtcNow.AddSeconds(1);
                    }

                    wake.WaitOne(100);
                }

                write.WriteLine("遗漏周期快照=" + missedSnapshot + "，遗漏状态事件=" + missedEvent);
                write.Flush();
            }
            catch (Exception /* 中文含义：捕获的异常信息。保存当前 catch 捕获的异常，供记录和错误处理使用。 */ exception)
            {
                error = exception.Message;
            }
        // 唤醒对象由会话持有，避免停用与最后一次唤醒并发时访问已释放句柄。
        }
    }

    private static EnemyCombatTimeline active;
    private readonly Dictionary<int, Entry> entries = new(32);
    private readonly List<Entry> order = new(32);
    private WriteSession session;
    private bool hasStartup;
    private int cursor, sequence, nextNumber, nextSceneNumber;
    public string LogPath { get; private set; }
    public static bool IsRecording => active != null && active.enableRecording && active.session != null && active.session.error == null;

    public static bool IsRecord(VillagerController enemy) => IsRecording && enemy != null && (!active.firstWaveOnly || enemy.diagnosticWave <= 1) && (active.selectedEnemy == null || active.selectedEnemy == enemy);
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetSession()
    {
        if (active != null)
        {
            active.EndSession(false);
        }

        active = null;
    }

    void Start()
    {
        if (manager == null)
        {
            manager = GetComponent<EnemyAIManager>();
        }

        if (player == null && manager != null)
        {
            player = manager.PlayerTarget;
        }

        hasStartup = true;
        active = this;
    }

    void OnEnable()
    {
        if (hasStartup)
        {
            active = this;
        }
    }

    void BeginSession()
    {
        string root;
        if (Application.isEditor)
        {
            root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "战斗日志"));
        }
        else
        {
            root = Path.Combine(Application.persistentDataPath, "战斗日志");
        }

        LogPath = Path.Combine(root, "敌人时间轴_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + "_" + Guid.NewGuid().ToString("N") + ".txt");
        session = new WriteSession(LogPath);
        // 仅在显式开启记录时补登记场景现存角色，包括不在战斗管理器中的展示角色。
        foreach (var enemy in FindObjectsByType<VillagerController>(FindObjectsSortMode.None))
        {
            Register(enemy, enemy.diagnosticWave);
        }
    }

    void EndSession(bool waiting)
    {
        global::EnemyCombatTimeline.WriteSession receiverValue2 = session;
        if (!global::System.Object.ReferenceEquals(receiverValue2, null))
        {
            receiverValue2.Stop(waiting);
        }

        session = null;
        entries.Clear();
        order.Clear();
        cursor = sequence = nextNumber = nextSceneNumber = 0;
    }

    public static int Register(VillagerController enemy, int wave = 0)
    {
        if (enemy == null)
        {
            return 0;
        }

        if (wave > 0)
        {
            enemy.diagnosticWave = wave;
        }

        if (!IsRecording)
        {
            return 0;
        }

        int key = enemy.GetInstanceID();
        if (active.entries.TryGetValue(key, out var /* 前一次物品。 */ previousItem))
        {
            previousItem.wave = enemy.diagnosticWave;
            return previousItem.number;
        }

        global::EnemyCombatTimeline.Entry createdValue3 = new Entry();
        createdValue3.enemy = enemy;
        createdValue3.key = key;
        createdValue3.wave = enemy.diagnosticWave;
        if (wave == 0)
        {
            createdValue3.number = 1000 + ++active.nextSceneNumber;
        }
        else
        {
            createdValue3.number = ++active.nextNumber;
        }

        createdValue3.lastPosition = enemy.transform.position;
        createdValue3.lastSampleTime = Time.time;
        createdValue3.nextSample = Time.unscaledTime + (active.order.Count % 16) * Mathf.Max(.1f, active.snapshotInterval) / 16f;
        var item = createdValue3;
        active.entries.Add(key, item);
        active.order.Add(item);
        enemy.diagnosticEnemyNumber = item.number;
        Record(enemy, "登记", CombatDiagnosticFields.Count("波次", item.wave), CombatDiagnosticFields.Count("对象标识", key));
        return item.number;
    }

    public static void Unregister(VillagerController enemy)
    {
        if (active == null || enemy == null)
        {
            return;
        }

        if (active.entries.Remove(enemy.GetInstanceID(), out var /* 当前入口。 */ item))
        {
            active.order.Remove(item);
        }
    }

    public static string Number(VillagerController enemy)
    {
        if (enemy == null)
        {
            return "无";
        }
        else
        {
            return "第" + enemy.diagnosticEnemyNumber + "号";
        }
    }

    public static void Record(VillagerController enemy, string category, string detail)
    {
        if (!IsRecord(enemy))
        {
            return;
        }

        var item = active.CreateRecord(enemy, category);
        item.text = detail;
        active.session.Enqueue(item);
    }

    public static void Record(VillagerController enemy, string category, CombatDiagnosticFields one = default, CombatDiagnosticFields two = default, CombatDiagnosticFields three = default, CombatDiagnosticFields four = default, CombatDiagnosticFields five = default, CombatDiagnosticFields six = default, CombatDiagnosticFields seven = default, CombatDiagnosticFields eight = default)
    {
        if (!IsRecord(enemy))
        {
            return;
        }

        var item = active.CreateRecord(enemy, category);
        item.one = one;
        item.two = two;
        item.three = three;
        item.four = four;
        item.five = five;
        item.six = six;
        item.seven = seven;
        item.eight = eight;
        active.session.Enqueue(item);
    }

    private TimelineEntry CreateRecord(VillagerController enemy, string category)
    {
        if (!entries.ContainsKey(enemy.GetInstanceID()))
        {
            Register(enemy, enemy.diagnosticWave);
        }

        return new TimelineEntry
        {
            sequence = ++sequence,
            frame = Time.frameCount,
            enemy = enemy.diagnosticEnemyNumber,
            wave = enemy.diagnosticWave,
            gameTime = Time.timeSinceLevelLoad,
            realTimeTime = Time.realtimeSinceStartup,
            category = category
        };
    }

    void LateUpdate()
    {
        if (!enableRecording)
        {
            if (session != null)
            {
                EndSession(false);
            }

            return;
        }

        if (session == null)
        {
            BeginSession();
        }

        if (session.error != null)
        {
            Debug.LogWarning("战斗时间轴已停止，文件写入失败：" + session.error, this);
            enableRecording = false;
            EndSession(false);
            return;
        }

        foreach (var item in order)
        {
            if (item.enemy != null && item.enemy.isActiveAndEnabled && IsRecord(item.enemy))
            {
                item.enemy.RecordTimelineAnimationChanges();
            }
        }

        int budget = 2, checkCount = order.Count;
        while (budget > 0 && checkCount-- > 0 && order.Count > 0)
        {
            if (cursor >= order.Count)
            {
                cursor = 0;
            }

            var item = order[cursor++];
            if (item.enemy == null || !item.enemy.isActiveAndEnabled)
            {
                order.Remove(item);
                entries.Remove(item.key);
                continue;
            }

            if (!IsRecord(item.enemy))
            {
                continue;
            }

            if (budget <= 0 || Time.unscaledTime < item.nextSample)
            {
                continue;
            }

            using (CombatPerformanceCounters.snapshotMarker.Auto())
            {
                float timeValue = Mathf.Max(0, Time.time - item.lastSampleTime);
                float displacement = Vector3.Distance(item.enemy.transform.position, item.lastPosition);
                global::EnemyCombatTimeline.Entry assignmentReceiver6 = item;
                if (displacement < .025f)
                {
                    assignmentReceiver6.stillDuration = item.stillDuration + timeValue;
                }
                else
                {
                    assignmentReceiver6.stillDuration = 0;
                }

                item.lastSampleTime = Time.time;
                item.lastPosition = item.enemy.transform.position;
                item.nextSample = Time.unscaledTime + Mathf.Max(.1f, snapshotInterval);
                var record = CreateRecord(item.enemy, "快照");
                record.isSnapshot = true;
                record.snapshot = item.enemy.CollectCombatTimelineSnapshot();
                record.snapshot.sampleDisplacement = displacement;
                record.snapshot.stationaryTime = item.stillDuration;
                session.Enqueue(record);
                CombatPerformanceCounters.snapshotCount++;
                budget--;
            }
        }
    }

    [ContextMenu("立即保存时间轴")]
    public void Flush()
    {
        global::EnemyCombatTimeline.WriteSession receiverValue8 = session;
        if (!global::System.Object.ReferenceEquals(receiverValue8, null))
        {
            receiverValue8.RequestRefresh();
        }
    }

    void OnApplicationPause(bool paused)
    {
        if (paused)
        {
            Flush();
        }
    }

    void OnApplicationQuit()
    {
        EndSession(true);
    }

    void OnDisable()
    {
        EndSession(false);
        if (active == this)
        {
            active = null;
        }
    }

    public static string Describe(bool value)
    {
        if (value)
        {
            return "是";
        }
        else
        {
            return "否";
        }
    }

    public static string Describe</* 中文含义：由调用方指定的通用类型参数。 */ T>(T value)
        where T : struct, Enum
    {
        if (EnumLabels<T>.cache.TryGetValue(value, out var /* 文字。 */ text))
        {
            return text;
        }
        else
        {
            return "其他状态";
        }
    }

    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "敌人战斗时间轴+枚举文字")]
    private static class EnumLabels</* 中文含义：泛型枚举类型参数。 */ T>
        where T : struct, Enum
    {
        internal static readonly Dictionary<T, string> cache = Create();
        private static Dictionary<T, string> Create()
        {
            var dictionary = new Dictionary<T, string>();
            foreach (T value in Enum.GetValues(typeof(T)))
            {
                dictionary[value] = Describe(value.ToString());
            }

            return dictionary;
        }
    }

    public static string Describe(string value)
    {
        if (value == null)
        {
            return "无";
        }

        switch (value)
        {
            case "True":
                return "是";
            case "False":
                return "否";
            case "Idle":
                return "待机";
            case "Patrol":
                return "巡逻";
            case "Alert":
                return "警戒待命";
            case "Chase":
                return "追击";
            case "Attack":
                return "站立攻击";
            case "CrawlAttack":
                return "爬行攻击";
            case "Staggered":
                return "受击硬直";
            case "Crawl":
                return "爬行";
            case "StandUp":
                return "起身";
            case "Dead":
                return "死亡";
            case "QTE":
                return "配对抓取";
            case "Search":
                return "搜寻";
            case "FullyStopped":
                return "完全停止";
            case "StandingPathRootMotion":
                return "站立寻路移动";
            case "CrawlCodeDriven":
                return "爬行代码移动";
            case "FullRootMotion":
                return "全根运动";
            case "ActionRootMotion":
                return "动作根运动";
            case "Calculating":
                return "计算中";
            case "Valid":
                return "有效";
            case "Arrived":
                return "到达";
            case "Failed":
                return "失败";
            case "Cancelled":
                return "已取消";
            case "None":
                return "无";
            case "Lower":
                return "下段";
            case "Junction":
                return "交接段";
            case "Upper":
                return "上段";
            case "Approach":
                return "入口接近";
            case "WaitingForPassage":
                return "等候通路";
            case "Crossing":
                return "正在穿门";
            case "ClearingEntrance":
                return "离开门口";
            case "BeginChase":
                return "开始追击";
            case "BeginCombatHold":
                return "进入近战等待";
            case "BeginAlert":
                return "进入警戒";
            case "BeginAttack":
                return "开始站立攻击";
            case "BeginCrawlAttack":
                return "开始爬行攻击";
            case "EndAttack":
                return "结束攻击";
            case "BeginHit":
                return "进入受击";
            case "ConsumeHit":
                return "受击收尾";
            case "BeginCrawl":
                return "进入爬行";
            case "BeginStandUp":
                return "开始起身";
            case "BeginDeath":
                return "进入死亡";
            case "Start":
                return "初始化";
            case "OnDisable":
                return "组件停用";
            case "OnEnd":
                return "行为动作退出";
            case "OnUpdate":
                return "行为动作更新";
            case "ExecuteCombat":
                return "战斗追击与占位";
            case "ExecuteChase":
                return "追击动作";
            case "ExecuteAttack":
                return "站立攻击动作";
            case "ExecuteCrawlAttack":
                return "爬行攻击动作";
            case "ExecuteHit":
                return "受击动作";
            case "ExecuteCrawl":
                return "爬行动作";
            case "ExecuteStandUp":
                return "起身动作";
            case "ExecuteDeath":
                return "死亡动作";
            case "ExecutePatrol":
                return "巡逻动作";
            case "ExecuteAlert":
                return "警戒动作";
            case "ExecuteIdle":
                return "待机动作";
            case "TraversalCodeDriven":
                return "特殊通路代码移动";
            case "CompleteTraversalAndResumeChase":
                return "特殊通路结束后恢复追击";
            case "RequestStandUp":
                return "请求起身";
            case "CompleteStandUp":
                return "起身完成";
            case "CancelStandUpAndResumeCrawl":
                return "起身取消后恢复爬行";
            case "ForceCrawlPoseAfterQTE":
                return "配对动作结束后恢复爬行";
            case "EndCrawlAttack":
                return "结束爬行攻击";
            case "RestoreCrawlAfterAttack":
                return "攻击收尾后恢复爬行";
            case "BeginPatrol":
                return "开始巡逻";
            case "BeginStationaryPatrol":
                return "原地巡逻";
            case "BeginIdle":
                return "进入待机";
            case "ApplyDeadChainsawPulse":
                return "死亡电锯余势";
            case "UpdateInvestigation":
                return "更新调查";
            case "NotifyHitStateMachineExited":
                return "受击动画退出";
            case "ApplyKnifeParryStagger":
                return "刀挡引发硬直";
            case "TryApplyFriendlyFire":
                return "同伴误伤";
            case "TryStartFrontGrabQTE":
                return "尝试正面抓取";
            case "TryStartEnemyQTEBase":
                return "尝试配对动作";
            case "TryStartRearBiteNeckQTE":
                return "尝试背后擒抱";
            case "TryStartLegBiteQTE":
                return "尝试咬腿";
            case "TryStartChainsawExecutionQTE":
                return "尝试电锯处决";
            case "ExecuteChaseRecovery":
                return "追击路径恢复";
            case "ChasePlayer":
                return "追击玩家";
            case "InvestigatePlayer":
                return "调查玩家位置";
            case "HoldCombatPosition":
                return "近战待命";
            case "SelectPatrolPoint":
                return "选择巡逻点";
            case "MoveToPatrolPoint":
                return "走向巡逻点";
            case "PatrolInPlace":
                return "原地巡逻动作";
            case "IdleWait":
                return "待机等待";
            case "StopAndClearMovement":
                return "停止并清路径动作";
            case "ExecuteChainsawStart":
                return "电锯启动";
            case "ExecuteChainsawIntroTaunt":
                return "电锯出场威慑";
            default:
                return "其他动作入口";
        }
    }
}
