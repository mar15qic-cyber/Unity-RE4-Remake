using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 敌人 QTE 参与者正式注册表。
/// 由参与者随启用、停用、销毁和回池自动登记与移除，替代测试专用候选覆写钩子，
/// 供配对协调器与电锯预警等模块统一发现所有实现了 IEnemyQTEParticipant 的正式或替代参与者。
/// </summary>
internal static class EnemyQTEParticipantRegistry
{
    private static readonly List<IEnemyQTEParticipant> RegisteredParticipants = new List<IEnemyQTEParticipant>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetOnSubsystemRegistration()
    {
        RegisteredParticipants.Clear();
    }

    internal static void Register(IEnemyQTEParticipant participant)
    {
        if (!IsLiveParticipant(participant))
        {
            return;
        }

        if (!RegisteredParticipants.Contains(participant))
        {
            RegisteredParticipants.Add(participant);
        }
    }

    internal static void Unregister(IEnemyQTEParticipant participant)
    {
        if (participant == null)
        {
            PruneDeadEntries();
            return;
        }

        RegisteredParticipants.Remove(participant);
    }

    internal static bool Contains(IEnemyQTEParticipant participant)
    {
        return participant != null && RegisteredParticipants.Contains(participant);
    }

    internal static IReadOnlyList<IEnemyQTEParticipant> GetCandidates()
    {
        PruneDeadEntries();
        return RegisteredParticipants;
    }

    private static void PruneDeadEntries()
    {
        for (int i = RegisteredParticipants.Count - 1; i >= 0; i--)
        {
            if (!IsLiveParticipant(RegisteredParticipants[i]))
            {
                RegisteredParticipants.RemoveAt(i);
            }
        }
    }

    private static bool IsLiveParticipant(IEnemyQTEParticipant participant)
    {
        if (participant == null)
        {
            return false;
        }

        UnityEngine.Object unityObject = participant as UnityEngine.Object;
        if (unityObject != null)
        {
            return true;
        }

        // 非 UnityEngine.Object 的纯 C# 替代实现只按引用判活，若提供了 Root 则要求 Root 未销毁。
        if (ReferenceEquals(unityObject, null))
        {
            Component component = participant as Component;
            if (component != null)
            {
                return false;
            }
        }

        return participant.Root != null;
    }
}
