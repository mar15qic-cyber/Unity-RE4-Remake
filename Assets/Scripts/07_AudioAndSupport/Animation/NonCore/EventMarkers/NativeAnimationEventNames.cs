using System;
using System.Collections.Generic;

/// <summary>
/// 阶段 3 纳管原生动画事件名常量与白名单判定入口。
/// 仅精确匹配本类显式声明的受管事件名，避免误伤项目既有 NativeTrapSound、OnDisarmRelease 等历史事件。
/// </summary>
public static class NativeAnimationEventNames
{
    public const string CabinetPushContactCommit = "NativeCabinetPushContactCommit";
    public const string LegTrapRelease = "NativeLegTrapRelease";
    public const string RevivalComplete = "NativeRevivalComplete";
    public const string HitWindowBegin = "NativeHitWindowBegin";
    public const string HitWindowEnd = "NativeHitWindowEnd";
    public const string GrabWindowBegin = "NativeGrabWindowBegin";
    public const string GrabWindowEnd = "NativeGrabWindowEnd";
    public const string PairInputWindowOpen = "NativePairInputWindowOpen";
    public const string PairContactCommit = "NativePairContactCommit";
    public const string PairManualEscapeContact = "NativePairManualEscapeContact";
    public const string PairContactFallback = "NativePairContactFallback";
    public const string PairKnifeShow = "NativePairKnifeShow";
    public const string PairKnifeHide = "NativePairKnifeHide";
    public const string PairCameraSwitch = "NativePairCameraSwitch";
    public const string PairMoveCancelOpen = "NativePairMoveCancelOpen";
    public const string PairSurvivorRelease = "NativePairSurvivorRelease";
    public const string PairDownedHold = "NativePairDownedHold";
    public const string PairGameOver = "NativePairGameOver";
    public const string SawSeparationDrip = "NativeSawSeparationDrip";
    public const string RevivalAudioCue = "NativeRevivalAudioCue";
    public const string GrabMissRelease = "NativeGrabMissRelease";
    public const string TrapOpportunityBegin = "NativeTrapOpportunityBegin";
    public const string TrapOpportunityEnd = "NativeTrapOpportunityEnd";

    private static readonly HashSet<string> ManagedEventNameSet = new HashSet<string>(StringComparer.Ordinal)
    {
        CabinetPushContactCommit,
        LegTrapRelease,
        RevivalComplete,
        HitWindowBegin,
        HitWindowEnd,
        GrabWindowBegin,
        GrabWindowEnd,
        PairInputWindowOpen,
        PairContactCommit,
        PairManualEscapeContact,
        PairContactFallback,
        PairKnifeShow,
        PairKnifeHide,
        PairCameraSwitch,
        PairMoveCancelOpen,
        PairSurvivorRelease,
        PairDownedHold,
        PairGameOver,
        SawSeparationDrip,
        RevivalAudioCue,
        GrabMissRelease,
        TrapOpportunityBegin,
        TrapOpportunityEnd
    };

    /// <summary>
    /// 判断指定事件函数名是否属于本架构工具显式纳管的事件白名单。
    /// </summary>
    public static bool IsManagedEventName(string functionName)
    {
        if (string.IsNullOrEmpty(functionName))
        {
            return false;
        }

        return ManagedEventNameSet.Contains(functionName);
    }
}
