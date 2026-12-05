using UnityEngine;
using UnityEngine.SceneManagement;
using System.Collections;

/// <summary>
/// 背包场景加载器 — 在游戏场景中常驻，管理背包附加场景的首次加载与复用。
/// 打开背包：首次加载背包场景，后续直接重新显示。
/// 关闭背包：隐藏背包界面和相机，立即恢复游戏画面，不在游玩过程中卸载场景。
/// </summary>
public class InventorySceneLoader : Singleton<InventorySceneLoader>, IManualSingleton
{
    protected override bool Persistent => false;

    [Header("场景")]
    public string inventorySceneName = "InventoryScene";
    [Header("游戏场景引用")]
    public Canvas gameCanvas;
    public Camera mainCamera;
    private bool isLoading;
    private bool closeRequested;
    private bool isClosing;
    /// <summary>是否正在加载期预热背包场景与相机。</summary>
    private bool isPrewarming;
    /// <summary>是否已完成本局背包场景与相机预热。</summary>
    public bool IsPrewarmed { get; private set; }
    // === Crosshair 生命周期事件（additive）===
    /// <summary>生命周期变化时的通知回调。</summary>
    public event System.Action<CrosshairLifecycleEvent> OnLifecycleChanged;
    public bool IsVisible { get; private set; }
    public bool IsLoading => isLoading;

    void Start()
    {
        if (mainCamera == null)
        {
            Debug.LogError("背包加载器缺少主相机引用", this);
        }

        if (gameCanvas == null)
        {
            Debug.LogError("[背包加载器] 未设置游戏主画布引用，请在检查器中指定。", this);
        }
    }

    public void Toggle()
    {
        if (isLoading)
        {
            if (!isClosing)
            {
                closeRequested = true;
            }

            return;
        }

        if (StorageBoxController.IsAnyBoxBusy)
        {
            return;
        }

        if (IsVisible)
        {
            Hide();
        }
        else
        {
            Show();
        }
    }

    public void Show()
    {
        if (VillageBellSequence.IsPresenting || IsVisible || isLoading || StorageBoxController.IsAnyBoxBusy)
        {
            return;
        }

        isLoading = true;
        closeRequested = false;
        StartCoroutine(LoadInventoryScene());
    }

    private WeaponType? equipOnClose;

    internal void EquipAndClose(WeaponType weapon)
    {
        if (!IsVisible || isLoading || VillageBellSequence.IsPresenting)
        {
            return;
        }
        equipOnClose = weapon;
        Hide();
    }

    public void Hide()
    {
        if (isLoading)
        {
            if (!isClosing)
            {
                closeRequested = true;
            }

            return;
        }

        if (!IsVisible)
        {
            return;
        }

        isClosing = true;
        isLoading = true;
        AudioManager.PlayInterface(AudioEventNames.UICaseClose);
        StartCoroutine(HideInventoryScene());
    }

    internal IEnumerator PrewarmInventoryScene()
    {
        if (IsPrewarmed || isPrewarming || IsVisible || isLoading)
        {
            yield break;
        }

        Scene inventoryScene = SceneManager.GetSceneByName(inventorySceneName);
        bool sceneAlreadyLoaded = inventoryScene.IsValid() && inventoryScene.isLoaded;
        if (!sceneAlreadyLoaded && !Application.CanStreamedLevelBeLoaded(inventorySceneName))
        {
            yield break;
        }

        isPrewarming = true;
        if (!sceneAlreadyLoaded)
        {
            AsyncOperation op = SceneManager.LoadSceneAsync(inventorySceneName, LoadSceneMode.Additive);
            if (op != null)
            {
                while (!op.isDone)
                {
                    yield return null;
                }
            }
        }

        inventoryScene = SceneManager.GetSceneByName(inventorySceneName);
        if (!inventoryScene.IsValid() || !inventoryScene.isLoaded)
        {
            isPrewarming = false;
            yield break;
        }

        Camera invCam = FindInventoryCamera();
        if (invCam != null)
        {
            invCam.enabled = false;
        }

        DisableInventoryEventSystems();
        InventoryUI invUi = FindInventoryUIInScene(inventoryScene);
        if (invUi == null)
        {
            isPrewarming = false;
            yield break;
        }

        // 等待一帧让背包界面与画布完成首轮 Start 初始化，再在遮罩下预热网格与三维展示相机。
        yield return null;
        invCam = FindInventoryCamera();
        if (invCam != null)
        {
            invCam.enabled = false;
        }

        try
        {
            invUi.PrewarmPresentation(mainCamera, invCam);
        }
        catch (System.Exception exception)
        {
            Debug.LogException(exception, this);
        }

        if (invCam != null)
        {
            invCam.enabled = false;
        }

        IsPrewarmed = true;
        isPrewarming = false;
    }

    private static InventoryUI FindInventoryUIInScene(Scene inventoryScene)
    {
        if (!inventoryScene.IsValid() || !inventoryScene.isLoaded)
        {
            return null;
        }

        foreach (GameObject root in inventoryScene.GetRootGameObjects())
        {
            InventoryUI ui = root.GetComponentInChildren<InventoryUI>(true);
            if (ui != null)
            {
                return ui;
            }
        }

        return null;
    }

    IEnumerator LoadInventoryScene()
    {
        while (isPrewarming)
        {
            yield return null;
        }

        // 先登记状态，暂停、光标和输入阻断由统一中枢处理。
        global::GameUIManager receiverValue1 = // 先登记状态，暂停、光标和输入阻断由统一中枢处理。
 GameUIManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue1, null))
        {
            receiverValue1.ShowInventory();
        }

        Scene inventoryScene = SceneManager.GetSceneByName(inventorySceneName);
        bool sceneAlreadyLoaded = inventoryScene.IsValid() && inventoryScene.isLoaded;
        if (!sceneAlreadyLoaded && !Application.CanStreamedLevelBeLoaded(inventorySceneName))
        {
            Debug.LogError("[背包界面] 场景未加入构建设置：" + inventorySceneName);
            global::GameUIManager receiverValue2 = GameUIManager.Instance;
            if (!global::System.Object.ReferenceEquals(receiverValue2, null))
            {
                receiverValue2.HideInventory();
            }

            isLoading = false;
            yield break;
        }

        // 只在本局第一次打开时加载；关闭后保留场景，后续打开不会产生加载延迟。
        if (!sceneAlreadyLoaded)
        {
            var op = SceneManager.LoadSceneAsync(inventorySceneName, LoadSceneMode.Additive);
            if (op != null)
            {
                yield return op;
            }
        }

        // 连接 InventoryUI 的相机引用
        // invUi（背包界面）：使用位置：InventorySceneLoader.LoadInventoryScene()。
        inventoryScene = SceneManager.GetSceneByName(inventorySceneName);
        InventoryUI invUi = null;
        if (inventoryScene.IsValid() && inventoryScene.isLoaded)
        {
            foreach (GameObject root in inventoryScene.GetRootGameObjects())
            {
                invUi = root.GetComponentInChildren<InventoryUI>(true);
                if (invUi != null)
                {
                    break;
                }
            }
        }
        if (invUi == null)
        {
            Debug.LogError("[背包界面] 背包场景中未找到界面控制器。", this);
            global::GameUIManager receiverValue3 = GameUIManager.Instance;
            if (!global::System.Object.ReferenceEquals(receiverValue3, null))
            {
                receiverValue3.HideInventory();
            }

            isLoading = false;
            yield break;
        }

        invUi.mainCamera = mainCamera;
        invUi.inventoryCamera = FindInventoryCamera();
        DisableInventoryEventSystems();
        bool presentationFailure = false;
        try
        {
            invUi.OnSceneLoaded();
        }
        catch (System.Exception /* 中文含义：捕获的异常信息。保存当前 catch 捕获的异常，供记录和错误处理使用。 */ exception)
        {
            presentationFailure = true;
            Debug.LogException(exception, this);
        }

        if (presentationFailure)
        {
            global::AttacheCasePresentationController receiverValue4 = invUi.threeDimensionalPresentation;
            if (!global::System.Object.ReferenceEquals(receiverValue4, null))
            {
                receiverValue4.ImmediateHide();
            }

            if (invUi.inventoryPanel != null)
            {
                invUi.inventoryPanel.gameObject.SetActive(false);
            }

            if (invUi.inventoryCamera != null)
            {
                invUi.inventoryCamera.enabled = false;
            }

            if (mainCamera != null)
            {
                mainCamera.enabled = true;
            }

            if (gameCanvas != null)
            {
                gameCanvas.enabled = true;
            }

            isLoading = false;
            isClosing = false;
            closeRequested = false;
            IsVisible = false;
            global::GameUIManager receiverValue5 = GameUIManager.Instance;
            if (!global::System.Object.ReferenceEquals(receiverValue5, null))
            {
                receiverValue5.HideInventory();
            }

            yield break;
        }

        // 背包相机已激活，现在关闭游戏 HUD 和主相机
        if (CombatHUD.HasInstance && invUi.inventoryPanel != null)
        {
            CombatHUD.Instance.ShowInventoryGauge((RectTransform)invUi.inventoryPanel.transform);
        }

        if (gameCanvas != null)
        {
            gameCanvas.enabled = false;
        }

        if (mainCamera != null)
        {
            mainCamera.enabled = false;
        }

        IsVisible = true;
        isLoading = false;
        AudioManager.PlayInterface(AudioEventNames.UICaseOpen);
        global::System.Action<global::CrosshairLifecycleEvent> receiverValue6 = OnLifecycleChanged;
        if (!global::System.Object.ReferenceEquals(receiverValue6, null))
        {
            receiverValue6.Invoke(CrosshairLifecycleEvent.InventoryOpened);
        }

        if (closeRequested)
        {
            closeRequested = false;
            Hide();
        }
    }

    IEnumerator HideInventoryScene()
    {
        // 先播放淡出动画，动画完成后卸载场景
        var invUi = InventoryUI.Instance;
        if (invUi != null)
        {
            bool animDone = false;
            invUi.PlayExitAnimation(() => animDone = true);
            // 使用未缩放时间设置保护期限，避免动画回调异常时永久卡在黑屏。
            // 计算前缓存的左侧引擎启动后经过的真实时间。
            float leftOperand10 = Time.realtimeSinceStartup;
            // 按原顺序缓存的实参1.5f。
            float argumentValue9 = 1.5f;
            // 计算前缓存的左侧背包界面的界面淡入淡出的持续时间。
            float leftOperand8 = invUi.fadeDuration;
            // 分支选出的0f。
            float selectedValue7;
            if (invUi.threeDimensionalPresentation != null)
            {
                selectedValue7 = invUi.threeDimensionalPresentation.openDuration + invUi.threeDimensionalPresentation.closeDuration;
            }
            else
            {
                selectedValue7 = 0f;
            }

            // 使用未缩放时间设置保护期限，避免动画回调异常时永久卡在黑屏。
            float exitDeadline = leftOperand10 + Mathf.Max(argumentValue9, leftOperand8 + (selectedValue7) + 0.75f);
            while (!animDone && Time.realtimeSinceStartup < exitDeadline)
            {
                yield return null;
            }

            if (!animDone)
            {
                Debug.LogWarning("[背包界面] 淡出动画未按时结束，已强制恢复游戏画面。", this);
            }
        }

        if (invUi != null)
        {
            global::AttacheCasePresentationController receiverValue11 = invUi.threeDimensionalPresentation;
            if (!global::System.Object.ReferenceEquals(receiverValue11, null))
            {
                receiverValue11.ImmediateHide();
            }
        }

        isClosing = false;
        // 背包相机的深度高于主相机，并会清屏为黑色，必须先停用。
        Camera inventoryCamera;
        if (invUi != null)
        {
            inventoryCamera = invUi.inventoryCamera;
        }
        else
        {
            inventoryCamera = FindInventoryCamera();
        }

        if (inventoryCamera != null)
        {
            inventoryCamera.enabled = false;
        }

        if (CombatHUD.HasInstance)
        {
            CombatHUD.Instance.RestoreGameplayGauge();
        }

        if (gameCanvas != null)
        {
            gameCanvas.enabled = true;
        }

        if (mainCamera != null)
        {
            mainCamera.enabled = true;
        }

        IsVisible = false;
        isLoading = false;
        global::GameUIManager receiverValue13 = GameUIManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue13, null))
        {
            receiverValue13.HideInventory();
        }

        WeaponType? selectedWeapon = equipOnClose;
        equipOnClose = null;
        if (selectedWeapon.HasValue && !VillageBellSequence.IsPresenting && LeonController.Instance != null)
        {
            LeonController.Instance.TrySwitchWeapon(selectedWeapon.Value);
        }

        global::System.Action<global::CrosshairLifecycleEvent> receiverValue14 = OnLifecycleChanged;
        if (!global::System.Object.ReferenceEquals(receiverValue14, null))
        {
            receiverValue14.Invoke(CrosshairLifecycleEvent.InventoryClosed);
        }
    }

    Camera FindInventoryCamera()
    {
        // 摄像机集合（含未激活对象，避免预热关闭后二次打开找不到相机）。
        var cams = FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var c in cams)
        {
            if (c.gameObject.name == "InventoryCamera")
            {
                return c;
            }
        }

        return null;
    }

    void DisableInventoryEventSystems()
    {
        var eventSystems = FindObjectsByType<UnityEngine.EventSystems.EventSystem>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var eventSystem in eventSystems)
        {
            if (eventSystem.gameObject.scene.name == inventorySceneName)
            {
                eventSystem.enabled = false;
            }
        }
    }
}
