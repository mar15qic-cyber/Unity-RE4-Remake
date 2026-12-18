using System.Collections.Generic;
using GameArchitecture;
using UnityEngine;

/// <summary>敌人攻击名额策略模块向敌群管理器读取与协调群组状态的受控契约。</summary>
internal interface IEnemyAttackReservationHost
{
    bool IsCombatUnlockedState { get; }
    LeonController PlayerTargetReference { get; }
    IReadOnlyList<VillagerController> RegisteredEnemies { get; }
    int MaximumConcurrentAttackersSetting { get; }
    float MinimumConcurrentAttackAngleSetting { get; }
    float AttackRecoveryDelaySetting { get; }
    VillagerController ActiveQTEReservedEnemy { get; }
    bool IsPlayerQTEActive { get; }
    bool IsPlayerQTERearHelper(VillagerController enemy);
    bool HasPendingQTERequestWindow(bool validate);
    bool CanEnemyEngage(VillagerController enemy);
    bool IsEnemyUsableForReservation(VillagerController enemy);
    float ReadTacticsWaitingSince(VillagerController enemy);
    float ReadTacticsNextAttackCandidateTime(VillagerController enemy);
    void RecordTacticsAttackConfirmed(VillagerController enemy, float currentTime);
    void DelayTacticsAttackCandidate(VillagerController enemy, float nextAllowedTime);
    bool IsTacticsBlocked(VillagerController enemy);
}

/// <summary>管理敌群并发攻击名额的候选选择、起手间隔、确认占用、角度冲突与失效释放。</summary>
internal sealed class EnemyAttackReservationModule
{
    private const float MinimumAttackStartInterval = 0.8f;
    private const float StandardEnemyStartInterval = 1.25f;

    private readonly IEnemyAttackReservationHost host;
    private readonly HashSet<VillagerController> attackingEnemies = new HashSet<VillagerController>();
    private readonly Dictionary<VillagerController, ActionHandle> committedAttacks = new Dictionary<VillagerController, ActionHandle>();
    private readonly List<VillagerController> invalidAttackOwners = new List<VillagerController>();
    private VillagerController selectedAttackCandidate;
    private int lastAttackReevaluationFrame = -1;
    private float nextAttackAllowedTime;
    private readonly Dictionary<VillagerController, float> contactAt = new();
    private float hardRecovery;

    /// <summary>创建敌群攻击名额模块实例。</summary>
    internal EnemyAttackReservationModule(IEnemyAttackReservationHost host)
    {
        this.host = host;
    }

    /// <summary>只读：当前占用并发攻击名额的敌人数。</summary>
    internal int ActiveAttackerCount
    {
        get { return attackingEnemies.Count; }
    }

    /// <summary>只读：全局下一次允许起手攻击的时间戳。</summary>
    internal float NextAttackAllowedTime
    {
        get { return nextAttackAllowedTime; }
    }

    /// <summary>只读：当前正在占用并发攻击名额的敌人只读枚举。</summary>
    internal IReadOnlyCollection<VillagerController> ActiveAttackers
    {
        get { return attackingEnemies; }
    }

    /// <summary>查询指定敌人当前是否持有攻击名额。</summary>
    internal bool ContainsAttacker(VillagerController enemy)
    {
        if (enemy == null)
        {
            return false;
        }

        return attackingEnemies.Contains(enemy);
    }

    /// <summary>从当前攻击名额集合中取第一位有效攻击者，供诊断与兼容接口读取。</summary>
    internal VillagerController GetFirstAttacker()
    {
        foreach (VillagerController attacker in attackingEnemies)
        {
            if (attacker != null)
            {
                return attacker;
            }
        }

        return null;
    }

    /// <summary>清空全部攻击名额、候选项与起手冷却。</summary>
    internal void Reset()
    {
        selectedAttackCandidate = null;
        lastAttackReevaluationFrame = -1;
        nextAttackAllowedTime = 0f;
        contactAt.Clear();
        hardRecovery = 0f;
        attackingEnemies.Clear();
        committedAttacks.Clear();
        invalidAttackOwners.Clear();
    }

    /// <summary>在配对动作结束后推迟全局下一击允许时间。</summary>
    internal void EnforceRecoveryDelay(float currentTime, float recoveryDelay)
    {
        hardRecovery = Mathf.Max(hardRecovery, currentTime + recoveryDelay);
        nextAttackAllowedTime = Mathf.Max(nextAttackAllowedTime, hardRecovery);
    }

    /// <summary>集中求解当前敌群允许的最大并发攻击人数上限。</summary>
    internal int ResolveConcurrentAttackerLimit(int configuredMaximum)
    {
        return Mathf.Clamp(configuredMaximum, 1, 3);
    }

    /// <summary>判断候选敌人当前是否同时满足登记存活、交战释放与近战开打基本条件。</summary>
    internal bool IsReservationCandidateValid(VillagerController enemy)
    {
        return host.IsEnemyUsableForReservation(enemy) && host.CanEnemyEngage(enemy) && enemy.IsCombatEngaged;
    }

    /// <summary>为即将启动的动作临时占用并发攻击名额。</summary>
    internal bool TryAcquire(VillagerController enemy)
    {
        if (!CanAcquire(enemy))
        {
            return false;
        }

        if (!attackingEnemies.Add(enemy))
        {
            return false;
        }

        return true;
    }

    /// <summary>核对近身资格、全局间隔、并发人数及当前候选择优条件。</summary>
    internal bool CanAcquire(VillagerController enemy)
    {
        if (!IsReservationCandidateValid(enemy) || attackingEnemies.Contains(enemy) || !CanOpenAttackSlot(enemy))
        {
            return false;
        }

        if (selectedAttackCandidate != enemy && lastAttackReevaluationFrame != Time.frameCount
            && (!IsReadyAttackCandidate(selectedAttackCandidate) || !CanOpenAttackSlot(selectedAttackCandidate)))
        {
            lastAttackReevaluationFrame = Time.frameCount;
            SelectAttackCandidate();
        }

        if (host.IsPlayerQTERearHelper(enemy))
        {
            return true;
        }
        if (selectedAttackCandidate == null && attackingEnemies.Count == 1 &&
            host.PlayerTargetReference != null && CanPairContact(enemy, host.PlayerTargetReference))
        {
            return IsReadyAttackCandidate(enemy);
        }
        return selectedAttackCandidate == enemy;
    }

    /// <summary>判断指定敌人当前是否能够开启一个新的攻击名额。</summary>
    internal bool CanOpenAttackSlot(VillagerController enemy)
    {
        return GetAttackRestriction(enemy, true) == null;
    }

    /// <summary>返回当前阻止该敌人起手的策略原因；返回 null 表示允许开槽。</summary>
    internal string GetAttackRestriction(VillagerController enemy, bool validateQTE)
    {
        bool assisting = host.IsPlayerQTERearHelper(enemy);
        if (!assisting && (host.ActiveQTEReservedEnemy != null || host.IsPlayerQTEActive))
        {
            return "配对动作独占许可";
        }

        bool pending = host.HasPendingQTERequestWindow(validateQTE);
        if (pending && !assisting)
        {
            return "抓取优先等待窗口";
        }

        LeonController player = host.PlayerTargetReference;
        if (assisting && player != null)
        {
            if (!player.RearStrikeReady(enemy))
            {
                return "等待角力接触时机";
            }
            return null;
        }
        bool coordinated = host.MaximumConcurrentAttackersSetting >= 3 && player != null;
        bool closePair = player != null && host.MaximumConcurrentAttackersSetting >= 2 &&
            CanPairContact(enemy, player);
        if (player != null && (player.ReserveRecovery || player.ExecutionWarning))
        {
            return "等待反应窗口";
        }
        if (player != null && player.RecentlyRecovered && player.playerCamera != null &&
            !CameraTargetVisibilityUtility.IsTargetVisibleFromCamera(player.playerCamera,
                enemy.transform, enemy.transform.position + Vector3.up, player.transform, .02f))
        {
            return "视野外错峰";
        }
        bool adjacent = closePair;
        if (Time.time < hardRecovery || (Time.time < nextAttackAllowedTime && !adjacent))
        {
            return "全局攻击起手间隔";
        }

        if (player != null && player.currentState == LeonState.Staggered && enemy.ArchitectureReadChainsawBridge == null)
        {
            return "等待玩家受击恢复";
        }

        int concurrentLimit = ResolveConcurrentAttackerLimit(host.MaximumConcurrentAttackersSetting);
        if (attackingEnemies.Count >= concurrentLimit)
        {
            return "攻击名额已满";
        }

        if (coordinated || adjacent)
        {
            if (adjacent)
            {
                return null;
            }
            foreach (var actor in attackingEnemies)
            {
                if (contactAt.TryGetValue(actor, out float arrival) &&
                    Mathf.Abs(Time.time + enemy.EstimatedWindup - arrival) < .48f)
                {
                    return "等待交错接触";
                }
            }
            return null;
        }
        foreach (VillagerController attacker in attackingEnemies)
        {
            if (attacker != null)
            {
                IEnemyTacticalCombatView attackerView = attacker.TacticalCombatView;
                if (attackerView != null && attackerView.IsStandingParryWindowOpen)
                {
                    return "已有弹反窗口";
                }
            }
        }

        if (!HasConcurrentAttackDirectionSpace(enemy))
        {
            return "攻击方向与现有攻击者重合";
        }

        return null;
    }

    /// <summary>生成供诊断时间线使用的攻击许可描述文案。</summary>
    private bool CanPairContact(VillagerController candidate, LeonController player)
    {
        if (attackingEnemies.Count != 1)
        {
            return false;
        }
        var first = GetFirstAttacker();
        if (first == null || first.ArchitectureReadChainsawBridge != null ||
            candidate.ArchitectureReadChainsawBridge != null || !contactAt.TryGetValue(first, out float expected))
        {
            return false;
        }
        Vector3 a = Vector3.ProjectOnPlane(first.transform.position - player.transform.position, Vector3.up);
        Vector3 b = Vector3.ProjectOnPlane(candidate.transform.position - player.transform.position, Vector3.up);
        return Vector3.Angle(a, b) <= 35f && Vector3.Angle(player.transform.forward, a) <= 60f &&
            Vector3.Angle(player.transform.forward, b) <= 60f &&
            Mathf.Abs(Time.time + candidate.EstimatedWindup - expected) <= .12f;
    }

    internal string DescribePermission(VillagerController enemy)
    {
        if (!host.IsCombatUnlockedState)
        {
            return "入村战斗尚未解锁";
        }

        if (!host.CanEnemyEngage(enemy))
        {
            return "等待本批接战";
        }

        if (attackingEnemies.Contains(enemy))
        {
            return "本人正在攻击";
        }

        string restriction = GetAttackRestriction(enemy, false);
        if (restriction != null)
        {
            return restriction;
        }

        if (selectedAttackCandidate == enemy)
        {
            return "本次出招候选";
        }

        if (host.IsTacticsBlocked(enemy))
        {
            return "外围走位缺少安全落脚点";
        }

        return "等待下次出招评估";
    }

    /// <summary>检查请求并发攻击的敌人是否与现有攻击者保持足够平面夹角。</summary>
    internal bool HasConcurrentAttackDirectionSpace(VillagerController requester)
    {
        LeonController player = host.PlayerTargetReference;
        if (requester == null || player == null)
        {
            return true;
        }

        Vector3 requesterDirection = requester.transform.position - player.transform.position;
        requesterDirection.y = 0f;
        if (requesterDirection.sqrMagnitude <= 0.0001f)
        {
            return attackingEnemies.Count == 0;
        }

        requesterDirection.Normalize();
        float minimumAngle = Mathf.Clamp(host.MinimumConcurrentAttackAngleSetting, 0f, 180f);
        HouseThreeRegionNavigation region = HouseThreeRegionNavigation.Current;
        if (region != null
            && (region.IsOnSecondFloorOuterPlatform(requester.transform.position)
                || region.IsOnSecondFloorOuterPlatform(player.transform.position)))
        {
            // 二楼外平台木板桥和屋檐通道较窄，放宽夹角要求，避免并发攻击名额被退化成单人排队。
            minimumAngle = Mathf.Min(minimumAngle, 35f);
        }

        foreach (VillagerController attacker in attackingEnemies)
        {
            if (attacker == null || attacker == requester)
            {
                continue;
            }

            Vector3 attackerDirection = attacker.transform.position - player.transform.position;
            attackerDirection.y = 0f;
            if (attackerDirection.sqrMagnitude <= 0.0001f)
            {
                return false;
            }

            attackerDirection.Normalize();
            if (Vector3.Angle(requesterDirection, attackerDirection) < minimumAngle)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>从当前所有就绪单敌中挑选综合距离、正面朝向与等待时间最优的出招候选。</summary>
    internal void SelectAttackCandidate()
    {
        selectedAttackCandidate = null;
        LeonController player = host.PlayerTargetReference;
        if (!host.IsCombatUnlockedState || player == null)
        {
            return;
        }

        Vector3 playerPosition = player.transform.position;
        Vector3 playerForward = player.transform.forward;
        playerForward.y = 0f;
        float bestScore = float.PositiveInfinity;
        IReadOnlyList<VillagerController> candidates = host.RegisteredEnemies;
        for (int index = 0; index < candidates.Count; index++)
        {
            VillagerController enemy = candidates[index];
            if (!IsReadyAttackCandidate(enemy) || !CanOpenAttackSlot(enemy))
            {
                continue;
            }

            Vector3 offset = enemy.transform.position - playerPosition;
            offset.y = 0f;
            float waitingSince = host.ReadTacticsWaitingSince(enemy);
            float score = offset.magnitude - Mathf.Clamp((Time.time - waitingSince) * 0.18f, 0f, 2f);
            if (attackingEnemies.Count == 0 && Vector3.Angle(playerForward, offset) <= 60f)
            {
                score -= 2.5f;
            }

            if (score < bestScore)
            {
                selectedAttackCandidate = enemy;
                bestScore = score;
            }
        }
    }

    /// <summary>通过只读战术战斗视图检查候选敌人是否具备起手资格。</summary>
    internal bool IsReadyAttackCandidate(VillagerController enemy)
    {
        if (!IsReservationCandidateValid(enemy) || !enemy.IsRuntimeInitialized || enemy.IsQTEControlled
            || enemy.IsNavigationTraversalProtected || attackingEnemies.Contains(enemy)
            || Time.time < host.ReadTacticsNextAttackCandidateTime(enemy))
        {
            return false;
        }

        IEnemyTacticalCombatView tacticalView = enemy.TacticalCombatView;
        if (tacticalView == null)
        {
            return false;
        }

        if (enemy.CanStartRangedAttack())
        {
            return false;
        }
        return tacticalView.CanStartStandingAttack() || tacticalView.CanStartCrawlAttack();
    }

    /// <summary>绑定正式出招动作句柄并锁定全局错峰起手间隔。</summary>
    internal void ConfirmAttack(VillagerController enemy, ActionHandle handle)
    {
        if (!handle.Valid || !attackingEnemies.Contains(enemy))
        {
            return;
        }

        committedAttacks[enemy] = handle;
        RecordAttackStart(enemy);
    }

    private void RecordAttackStart(VillagerController enemy)
    {
        float startInterval = MinimumAttackStartInterval;
        if (enemy.ArchitectureReadChainsawBridge == null)
        {
            startInterval = StandardEnemyStartInterval;
        }

        contactAt[enemy] = Time.time + enemy.EstimatedWindup;
        if (host.MaximumConcurrentAttackersSetting >= 3)
        {
            startInterval = .74f;
            if (attackingEnemies.Count >= 2 && HasConcurrentAttackDirectionSpace(enemy))
            {
                startInterval = .6f;
            }
            nextAttackAllowedTime = Mathf.Max(hardRecovery, Time.time + startInterval);
        }
        else
        {
            nextAttackAllowedTime = Time.time + Mathf.Max(startInterval, host.AttackRecoveryDelaySetting);
        }
        host.RecordTacticsAttackConfirmed(enemy, Time.time);
        selectedAttackCandidate = null;
        if (EnemyCombatTimeline.IsRecord(enemy))
        {
            EnemyCombatTimeline.Record(enemy, "错峰攻击起手", CombatDiagnosticFields.Count("当前攻击数", attackingEnemies.Count));
        }
    }

    /// <summary>取消未能顺利启动的临时名额预约并给出短暂重选冷却。</summary>
    internal void CancelAttackStart(VillagerController enemy)
    {
        attackingEnemies.Remove(enemy);
        selectedAttackCandidate = null;
        host.DelayTacticsAttackCandidate(enemy, Time.time + 0.3f);
    }

    /// <summary>按动作句柄严格匹配释放已确认的攻击名额，忽略过期旧句柄。</summary>
    internal void ReleaseAttack(VillagerController enemy, ActionHandle handle)
    {
        if (enemy == null)
        {
            return;
        }

        if (!committedAttacks.TryGetValue(enemy, out ActionHandle current) || current != handle)
        {
            return;
        }

        contactAt.Remove(enemy);
        committedAttacks.Remove(enemy);
        attackingEnemies.Remove(enemy);
    }

    /// <summary>在受击、死亡、注销或池回收时无条件剥离攻击者的当前名额占用。</summary>
    internal void ReleaseOwner(VillagerController enemy)
    {
        if (enemy == null)
        {
            return;
        }

        if (committedAttacks.TryGetValue(enemy, out ActionHandle handle))
        {
            ReleaseAttack(enemy, handle);
        }
        else
        {
            attackingEnemies.Remove(enemy);
        }

        if (selectedAttackCandidate == enemy)
        {
            selectedAttackCandidate = null;
        }
    }

    /// <summary>清理已死亡、进入受控状态或动作句柄失效的过期攻击名额。</summary>
    internal void ValidateAttackHandles()
    {
        invalidAttackOwners.Clear();
        foreach (KeyValuePair<VillagerController, ActionHandle> entry in committedAttacks)
        {
            VillagerController enemy = entry.Key;
            if (!IsReservationCandidateValid(enemy) || enemy.IsQTEControlled || enemy.AttackFinished
                || enemy.actionCoordinator == null || enemy.actionCoordinator.CurrentHandle != entry.Value)
            {
                invalidAttackOwners.Add(enemy);
            }
        }

        for (int index = 0; index < invalidAttackOwners.Count; index++)
        {
            VillagerController owner = invalidAttackOwners[index];
            if (owner != null && committedAttacks.TryGetValue(owner, out ActionHandle staleHandle))
            {
                ReleaseAttack(owner, staleHandle);
            }
        }
    }
}
