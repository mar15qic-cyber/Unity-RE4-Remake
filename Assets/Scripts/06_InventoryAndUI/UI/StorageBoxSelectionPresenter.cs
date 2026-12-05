using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 寄存箱焦点、拖拽转移会话与失败反馈表现器，独占交互焦点与失败提示状态。
/// 物品位置、数量、耐久写入及跨容器守恒转移继续由 StorageRulesModel / InventoryRulesModel 负责。
/// </summary>
internal sealed class StorageBoxSelectionPresenter
{
    private struct DragContext
    {
        public GridItem item;
        public InventoryGridView.GridSource source;
        public Vector2 originalPos;
        public bool completed;
    }

    private DragContext dragContext;
    private GridItem focusedItem;
    private Coroutine failHintRoutine;
    private string lastFailMessage = string.Empty;

    internal GridItem ActiveDragItem => dragContext.item;
    internal InventoryGridView.GridSource ActiveDragSource => dragContext.source;
    internal bool IsDragCompleted => dragContext.completed;
    internal GridItem FocusedItem => focusedItem;
    internal string LastFailMessage => lastFailMessage;

    internal void SetFocusedItem(GridItem item, StoredItemPreview itemPreview)
    {
        focusedItem = item;
        if (itemPreview != null)
        {
            if (item != null)
            {
                itemPreview.Select(item);
            }
            else
            {
                itemPreview.Clear();
            }
        }
    }

    internal void ClearFocus(StoredItemPreview itemPreview)
    {
        focusedItem = null;
        if (itemPreview != null)
        {
            itemPreview.Clear();
        }
    }

    internal void BeginStorageDrag(GridItem item)
    {
        if (item == null)
        {
            return;
        }

        dragContext = new DragContext
        {
            item = item,
            source = InventoryGridView.GridSource.Storage,
            originalPos = Vector2.zero,
            completed = false
        };
    }

    internal bool IsDraggingFromStorage(GridItem item)
    {
        return dragContext.item != null
            && !dragContext.completed
            && dragContext.source == InventoryGridView.GridSource.Storage
            && (item == null || dragContext.item == item);
    }

    internal bool TryFinishStorageDrag(out GridItem draggedItem)
    {
        draggedItem = null;
        if (dragContext.item == null
            || dragContext.completed
            || dragContext.source != InventoryGridView.GridSource.Storage)
        {
            return false;
        }

        dragContext.completed = true;
        draggedItem = dragContext.item;
        dragContext.item = null;
        return true;
    }

    internal void BeginInventoryDrag(GridItem item, Vector2 originalPos, StoredItemPreview itemPreview, InventoryGridView gridView)
    {
        if (item == null)
        {
            return;
        }

        dragContext = new DragContext
        {
            item = item,
            source = InventoryGridView.GridSource.Inventory,
            originalPos = originalPos,
            completed = false
        };
        if (gridView != null)
        {
            gridView.ShowSelected(item);
        }

        SetFocusedItem(item, itemPreview);
    }

    internal bool IsDraggingFromInventory()
    {
        return dragContext.item != null && !dragContext.completed;
    }

    internal bool TryFinishInventoryDrag()
    {
        if (dragContext.item == null || dragContext.completed)
        {
            return false;
        }

        dragContext.completed = true;
        return true;
    }

    internal void CompleteInventoryDropCleanup()
    {
        dragContext.item = null;
    }

    internal void ResetClickSuppressionAfterRightClick()
    {
        dragContext.completed = false;
    }

    internal bool ConsumeDragCompletedForClick()
    {
        if (dragContext.completed)
        {
            dragContext.completed = false;
            return true;
        }

        return false;
    }

    internal GridItem ReadActiveInventoryDragItem()
    {
        if (dragContext.source == InventoryGridView.GridSource.Inventory)
        {
            return dragContext.item;
        }

        return null;
    }

    internal void ClearIfMatchingItem(GridItem activeItem, System.Action clearContextVisuals)
    {
        if (dragContext.item == activeItem)
        {
            ClearDragContext(clearContextVisuals);
        }

        if (focusedItem == activeItem)
        {
            focusedItem = null;
        }
    }

    internal void ClearDragContext(System.Action clearContextVisuals)
    {
        if (clearContextVisuals != null)
        {
            clearContextVisuals.Invoke();
        }

        dragContext = default(DragContext);
    }

    internal void ExecuteStorageToInventoryTransfer(GridItem item)
    {
        StorageBoxManager storageManager = StorageBoxManager.Instance;
        if (storageManager != null && !storageManager.TransferToInventory(item))
        {
            return;
        }
    }

    internal bool TryTransferToInventory(GridItem item, MonoBehaviour coroutineHost, Text failHintText, float failHintDuration)
    {
        StorageBoxManager storageManager = StorageBoxManager.Instance;
        if (storageManager == null)
        {
            return false;
        }

        if (!storageManager.TransferToInventory(item))
        {
            ShowFailHint(coroutineHost, failHintText, failHintDuration, "背包空间不足");
            return false;
        }

        return true;
    }

    internal bool TryTransferToStorage(GridItem item, MonoBehaviour coroutineHost, Text failHintText, float failHintDuration)
    {
        StorageBoxManager storageManager = StorageBoxManager.Instance;
        if (storageManager == null)
        {
            ShowFailHint(coroutineHost, failHintText, failHintDuration, "无法存入该物品");
            return false;
        }

        if (!storageManager.TransferToStorage(item))
        {
            ShowFailHint(coroutineHost, failHintText, failHintDuration, "无法存入该物品");
            return false;
        }

        return true;
    }

    internal void ShowFailHint(MonoBehaviour coroutineHost, Text failHintText, float failHintDuration, string message)
    {
        lastFailMessage = message;
        AudioManager.PlayInterface(AudioEventNames.UICaseError);
        if (failHintText == null || coroutineHost == null)
        {
            return;
        }

        if (failHintRoutine != null)
        {
            coroutineHost.StopCoroutine(failHintRoutine);
        }

        failHintRoutine = coroutineHost.StartCoroutine(FailHintRoutine(failHintText, failHintDuration, message));
    }

    internal void ClearFeedback(MonoBehaviour coroutineHost, Text failHintText)
    {
        lastFailMessage = string.Empty;
        if (failHintRoutine != null && coroutineHost != null)
        {
            coroutineHost.StopCoroutine(failHintRoutine);
            failHintRoutine = null;
        }

        if (failHintText != null)
        {
            failHintText.text = string.Empty;
            failHintText.gameObject.SetActive(false);
        }
    }

    internal void ResetForClose(MonoBehaviour coroutineHost, Text failHintText, StoredItemPreview itemPreview, System.Action clearContextVisuals)
    {
        ClearDragContext(clearContextVisuals);
        ClearFocus(itemPreview);
        ClearFeedback(coroutineHost, failHintText);
    }

    private IEnumerator FailHintRoutine(Text failHintText, float failHintDuration, string message)
    {
        failHintText.gameObject.SetActive(true);
        failHintText.text = message;
        failHintText.color = new Color(1f, 0.4f, 0.4f, 1f);
        float elapsed = 0f;
        float duration = Mathf.Max(0.05f, failHintDuration);
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = elapsed / duration;
            float alpha;
            if (t < 0.2f)
            {
                alpha = t / 0.2f;
            }
            else
            {
                float tail;
                if (t > 0.7f)
                {
                    tail = (1f - t) / 0.3f;
                }
                else
                {
                    tail = 1f;
                }

                alpha = tail;
            }

            failHintText.color = new Color(1f, 0.4f, 0.4f, alpha);
            yield return null;
        }

        failHintText.gameObject.SetActive(false);
        failHintRoutine = null;
    }
}
