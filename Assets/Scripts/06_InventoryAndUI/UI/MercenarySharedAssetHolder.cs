using UnityEngine;

/// <summary>
/// 佣兵模式与主包共享的编辑器配置引用持有人（仅承载配置引用，无运行时逻辑与 Update）。
/// </summary>
public sealed class MercenarySharedAssetHolder : MonoBehaviour
{
    [Header("公文包三维展示配置")]
    public InventoryPresentationConfiguration presentationConfiguration;
}
