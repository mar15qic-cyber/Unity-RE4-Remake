using UnityEngine;

public partial class InventoryUI
{
    private void PresentItemCommands(GridItem item, Vector2 pointer)
    {
        itemCommandController.PresentItemCommands(
            this,
            contextMenu,
            gridView,
            item,
            pointer,
            actionButtonHoverSprite,
            ctxUseButtonText,
            HandleContextUseButtonClicked,
            HandleContextStoreButtonClicked,
            HandleContextDiscardButtonClicked,
            HideContextMenu,
            RegisterWeaponToWheel);
    }
}
