using System.Globalization;
using System.Text;
using UnityEngine;

[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "战斗诊断字段")]
// 队列只传递数值和不可变文字，不向写入线程传递任何引擎对象。
public struct CombatDiagnosticFields
{
    [UnityEngine.Serialization.FormerlySerializedAs("名称")]
    [UnityEngine.InspectorName("名称")]
    public string name;
    [UnityEngine.Serialization.FormerlySerializedAs("文字")]
    [UnityEngine.InspectorName("文字")]
    public string text;
    [UnityEngine.Serialization.FormerlySerializedAs("数字")]
    [UnityEngine.InspectorName("数字")]
    public double countCharacter;
    [UnityEngine.Serialization.FormerlySerializedAs("坐标")]
    [UnityEngine.InspectorName("坐标")]
    public Vector3 coordinate;
    [UnityEngine.Serialization.FormerlySerializedAs("类型")]
    [UnityEngine.InspectorName("类型")]
    public byte type;
    public static CombatDiagnosticFields Text(string name, string value) => new()
    {
        name = name,
        text = value,
        type = 1
    };
    public static CombatDiagnosticFields Count(string name, double value) => new()
    {
        name = name,
        countCharacter = value,
        type = 2
    };
    public static CombatDiagnosticFields Position(string name, Vector3 value) => new()
    {
        name = name,
        coordinate = value,
        type = 3
    };
    internal void AppendValue(StringBuilder text)
    {
        if (type == 0)
        {
            return;
        }

        text.Append(name).Append('=');
        if (type == 1)
        {
            text.Append(this.text);
        }
        else if (type == 2)
        {
            text.Append(countCharacter.ToString("0.####", CultureInfo.InvariantCulture));
        }
        else
        {
            AppendCoordinate(text, coordinate);
        }

        text.Append('，');
    }

    internal static void AppendCoordinate(StringBuilder text, Vector3 value)
    {
        text.Append('(').Append(value.x.ToString("F3", CultureInfo.InvariantCulture)).Append(',').Append(value.y.ToString("F3", CultureInfo.InvariantCulture)).Append(',').Append(value.z.ToString("F3", CultureInfo.InvariantCulture)).Append(')');
    }
}

[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "战斗时间轴快照")]
internal struct CombatTimelineSnapshot
{
    internal VillagerState state;
    internal EnemyMovementMode movement;
    internal PathAgentState path;
    internal string reason, doorway, stair, permission;
    internal Vector3 position, target, playerPosition, waypoint, pathDirection, chaseDirection, surroundTarget, intentDisplacement, avoidanceDisplacement, speedLimitDisplacement;
    internal bool joinCombat, hitReaction, attackComplete, stop, hasPlayer, hasPath, hasWaypoint, hasAnimation, animationTransition, directChase, hasSurroundSlot;
    internal float attackCooldown, rootSpeed, requestSpeed, blockedTime, distance, heightDifference, angle;
    internal float animationProgress, animationSpeed, grabWaiting, attackInterval, sampleDisplacement, stationaryTime;
    internal int blockingPathAlly, requestVersion, waypointSequence, animationIdentifier, attackCharacterCount, attackerOne, attackerTwo, attackerThree, attackerFour;
    internal int grabHolder, grabWaitingActor, surroundSlot;
    internal void AppendValue(StringBuilder text)
    {
        text.Append("状态=").Append(EnemyCombatTimeline.Describe(state)).Append("，移动=").Append(EnemyCombatTimeline.Describe(movement)).Append("，原因=").Append(reason).Append('，');
        CombatDiagnosticFields.Position("位置", position).AppendValue(text);
        CombatDiagnosticFields.Text("参战", EnemyCombatTimeline.Describe(joinCombat)).AppendValue(text);
        CombatDiagnosticFields.Text("受击待处理", EnemyCombatTimeline.Describe(hitReaction)).AppendValue(text);
        CombatDiagnosticFields.Text("攻击完成", EnemyCombatTimeline.Describe(attackComplete)).AppendValue(text);
        CombatDiagnosticFields.Count("攻击冷却剩余", attackCooldown).AppendValue(text);
        // 按原顺序缓存的实参文字“路径”。
        string argumentValue2 = "路径";
        string selectedValue1;
        if (hasPath)
        {
            selectedValue1 = EnemyCombatTimeline.Describe(path);
        }
        else
        {
            selectedValue1 = "无";
        }

        CombatDiagnosticFields.Text(argumentValue2, selectedValue1).AppendValue(text);
        CombatDiagnosticFields.Text("路径停止", EnemyCombatTimeline.Describe(stop)).AppendValue(text);
        CombatDiagnosticFields.Position("路径目标", target).AppendValue(text);
        CombatDiagnosticFields.Count("动画根速度", rootSpeed).AppendValue(text);
        CombatDiagnosticFields.Count("请求移动速度", requestSpeed).AppendValue(text);
        CombatDiagnosticFields.Count("堵路同伴", blockingPathAlly).AppendValue(text);
        CombatDiagnosticFields.Count("受阻累计", blockedTime).AppendValue(text);
        CombatDiagnosticFields.Text("门洞阶段", doorway).AppendValue(text);
        CombatDiagnosticFields.Text("楼梯分段", stair).AppendValue(text);
        if (hasPlayer)
        {
            CombatDiagnosticFields.Position("玩家位置", playerPosition).AppendValue(text);
            CombatDiagnosticFields.Count("水平距离", distance).AppendValue(text);
            CombatDiagnosticFields.Count("高度差", heightDifference).AppendValue(text);
        }

        if (hasPath)
        {
            CombatDiagnosticFields.Count("寻路请求版本", requestVersion).AppendValue(text);
            CombatDiagnosticFields.Count("路点序号", waypointSequence).AppendValue(text);
            if (hasWaypoint)
            {
                CombatDiagnosticFields.Position("当前路点", waypoint).AppendValue(text);
            }

            CombatDiagnosticFields.Position("路径方向", pathDirection).AppendValue(text);
            CombatDiagnosticFields.Position("追击方向", chaseDirection).AppendValue(text);
            CombatDiagnosticFields.Count("朝向夹角", angle).AppendValue(text);
            CombatDiagnosticFields.Position("意图位移", intentDisplacement).AppendValue(text);
            CombatDiagnosticFields.Position("避让位移", avoidanceDisplacement).AppendValue(text);
            CombatDiagnosticFields.Position("转向限速后位移", speedLimitDisplacement).AppendValue(text);
        }

        if (hasAnimation)
        {
            CombatDiagnosticFields.Count("基础动画标识", animationIdentifier).AppendValue(text);
            CombatDiagnosticFields.Count("动画进度", animationProgress).AppendValue(text);
            CombatDiagnosticFields.Count("动画移动参数", animationSpeed).AppendValue(text);
            CombatDiagnosticFields.Text("动画过渡", EnemyCombatTimeline.Describe(animationTransition)).AppendValue(text);
        }

        CombatDiagnosticFields.Text("许可情况", permission).AppendValue(text);
        CombatDiagnosticFields.Count("当前攻击人数", attackCharacterCount).AppendValue(text);
        text.Append("攻击者序号=").Append(attackerOne).Append(' ').Append(attackerTwo).Append(' ').Append(attackerThree).Append(' ').Append(attackerFour).Append('，');
        CombatDiagnosticFields.Count("抓取持有者", grabHolder).AppendValue(text);
        CombatDiagnosticFields.Count("抓取等待者", grabWaitingActor).AppendValue(text);
        CombatDiagnosticFields.Count("等待剩余", grabWaiting).AppendValue(text);
        CombatDiagnosticFields.Count("全局攻击间隔剩余", attackInterval).AppendValue(text);
        CombatDiagnosticFields.Text("直接追击名额", EnemyCombatTimeline.Describe(directChase)).AppendValue(text);
        if (hasSurroundSlot)
        {
            CombatDiagnosticFields.Count("包围槽", surroundSlot).AppendValue(text);
            CombatDiagnosticFields.Position("包围目标", surroundTarget).AppendValue(text);
        }

        CombatDiagnosticFields.Count("采样位移", sampleDisplacement).AppendValue(text);
        CombatDiagnosticFields.Count("持续静止", stationaryTime).AppendValue(text);
    }
}
