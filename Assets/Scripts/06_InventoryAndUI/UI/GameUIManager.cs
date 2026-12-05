using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 游戏内界面中枢。
/// 各面板只负责自身动画和交互；暂停、光标、输入阻断统一由本类协调。
/// </summary>
/// <remarks>本局模态界面栈与输入路由宿主，使用 GameplayPermissionService 汇总占用；关闭面板只释放其对应占用，不能覆盖其他面板的阻断。</remarks>
public class GameUIManager : Singleton<GameUIManager>, IManualSingleton, ICrosshairLifecycleProvider
{
    protected override bool Persistent => false;

    /// <summary>当前激活的全局界面状态。</summary>
    public enum State
    {
        Gameplay,
        Paused,
        Options,
        GameOver,
        MissionCleared,
        WaveCleared,
        Inventory,
        Storage,
        ItemInspection,
        Custom
    }

    [Serializable]
    private sealed class ModalEntry
    {
        public UnityEngine.Object owner;
        public State state;
        public bool pausesGame;
        public bool showsCursor;
        public bool blocksPlayerInput;
        [UnityEngine.Serialization.FormerlySerializedAs("许可句柄")]
        [UnityEngine.InspectorName("许可句柄")]
        [Newtonsoft.Json.JsonProperty("许可句柄")]
        public GameArchitecture.GameplayPermissionHandle permissionHandle;
    }

    [Header("子面板引用")]
    public PauseMenu pauseMenu;
    public GameOverScreen gameOverScreen;
    public MissionClearedScreen missionClearedScreen;
    public MissionProgressHUD missionProgressHUD;
    public WaveClearedUI waveClearedUI;
    /// <summary>三页签设置界面（与标题界面 OptionsPanel 同构）。</summary>
    [Tooltip("统一使用的三页签设置界面（与标题界面 OptionsPanel 同构）。")]
    public OptionsTabManager optionsTabManager;
    /// <summary>选项集合菜单（旧版兼容引用）。</summary>
    public OptionsMenu optionsMenu;
    /// <summary>是否已绑定任意可用的设置界面宿主。</summary>
    public bool HasOptionsMenu
    {
        get
        {
            return optionsTabManager != null || optionsMenu != null;
        }
    }
    [Header("界面策略")]
    [Tooltip("波次结算显示时是否暂停游戏")]
    public bool pauseOnWaveCleared;
    /// <summary>对局结束时是否暂停游戏。死亡画面显示时是否暂停游戏。</summary>
    [Tooltip("死亡画面显示时是否暂停游戏")]
    public bool pauseOnGameOver = true;
    /// <summary>是否状态变化时输出调试信息。状态变化时输出调试信息。</summary>
    [Tooltip("状态变化时输出调试信息")]
    public bool logStateChanges;
    /// <summary>绑定本局玩家的输入组件。</summary>
    [Header("玩家输入")]
    [Tooltip("绑定本局玩家的输入组件")]
    public LeonInputBridge playerInputBridge;
    /// <summary>模态界面打开时自动隐藏。战斗信息画布；模态界面打开时自动隐藏。</summary>
    [Header("战斗界面可见性")]
    [Tooltip("战斗信息画布；模态界面打开时自动隐藏")]
    public CanvasGroup gameplayHudRoot;
    /// <summary>模态界面打开时需要隐藏的额外对象，例如准心根对象。</summary>
    [Tooltip("模态界面打开时需要隐藏的额外对象，例如准心根对象")]
    public GameObject[] gameplayOnlyObjects;
    /// <summary>模态界面打开时是否隐藏战斗信息。</summary>
    [Tooltip("模态界面打开时是否隐藏战斗信息")]
    public bool hideGameplayHudWhenBlocked = true;
    public State currentState { get; private set; } = State.Gameplay;
    public bool IsGamePaused => currentSessionPermission != null && currentSessionPermission.Current.PauseAudio;
    public bool IsPlayerInputBlocked => currentSessionPermission != null && !currentSessionPermission.Current.AllowInput;
    public bool IsCursorRequested { get; private set; }

    /// <summary>状态变化时的通知回调。</summary>
    public event Action<State> OnStateChanged;
    /// <summary>玩家输入阻断变化时的通知回调。</summary>
    public event Action<bool> OnPlayerInputBlockChanged;
    /// <summary>生命周期变化时的通知回调。</summary>
    public event Action<CrosshairLifecycleEvent> OnLifecycleChanged;
    public bool IsPaused => IsGamePaused;
    /// <summary>是否已进入对局结束状态。</summary>
    public bool IsGameOver => currentState == State.GameOver;
    public bool IsMissionCleared => currentState == State.MissionCleared;
    public bool IsInventoryOpen => currentState == State.Inventory || currentState == State.Storage;

    private readonly List<ModalEntry> modalStack = new List<ModalEntry>();
    private bool escDebounce;
    private int modalInputFrame = -1;
    private GameplayPermissionService currentSessionPermission;
    private GameManager bindingMatch;
    private bool hasConnectPresentation;
    private bool lastPausePresentation, lastInputBlockPresentation;
    [Obsolete("请在场景中显式绑定界面引用")]
    public void AutoWireMissingReferences()
    {
        if (pauseMenu == null)
        {
            pauseMenu = SceneStartupEntry.QueryHasHasReference<PauseMenu>(this);
        }

        if (optionsTabManager == null)
        {
            optionsTabManager = SceneStartupEntry.QueryHasHasReference<OptionsTabManager>(this);
        }

        if (optionsMenu == null)
        {
            optionsMenu = SceneStartupEntry.QueryHasHasReference<OptionsMenu>(this);
        }

        if (gameOverScreen == null)
        {
            gameOverScreen = SceneStartupEntry.QueryHasHasReference<GameOverScreen>(this);
        }

        if (missionClearedScreen == null)
        {
            missionClearedScreen = SceneStartupEntry.QueryHasHasReference<MissionClearedScreen>(this);
        }

        if (missionProgressHUD == null)
        {
            missionProgressHUD = SceneStartupEntry.QueryHasHasReference<MissionProgressHUD>(this);
        }

        if (waveClearedUI == null)
        {
            waveClearedUI = SceneStartupEntry.QueryHasHasReference<WaveClearedUI>(this);
        }

        if (playerInputBridge == null)
        {
            playerInputBridge = SceneStartupEntry.QueryHasHasReference<LeonInputBridge>(this);
        }
    }

    internal void BindingCurrentSession(GameManager gameManager)
    {
        BreakOpenPresentation();
        bindingMatch = gameManager;
        if (gameManager != null)
        {
            currentSessionPermission = gameManager.Permission;
        }
        else
        {
            currentSessionPermission = null;
        }

        if (isActiveAndEnabled)
        {
            ConnectPresentation();
        }
    }

    void ConnectPresentation()
    {
        if (bindingMatch == null || hasConnectPresentation)
        {
            return;
        }

        hasConnectPresentation = true;
        bindingMatch.OnPlayerDied += OnPlayerDied;
        bindingMatch.OnMissionCompleted += OnMissionCompleted;
        if (pauseMenu != null)
        {
            pauseMenu.onResume = OnPauseResume;
            pauseMenu.onOpenOptions = OpenOptionsFromPause;
        }

        if (optionsTabManager != null)
        {
            optionsTabManager.onClosed = OnOptionsClosed;
            optionsTabManager.isManagedByGameUI = IsOptionsManagedByGameUI;
        }
        else if (optionsMenu != null)
        {
            optionsMenu.onClosed = OnOptionsClosed;
        }

        if (bindingMatch.IsGameOver)
        {
            OnPlayerDied();
        }
        else if (bindingMatch.IsMissionCompleted)
        {
            OnMissionCompleted(bindingMatch.Flow.LevelCompleteResult);
        }
        else
        {
            ApplyModalState();
        }
    }

    void BreakOpenPresentation()
    {
        if (hasConnectPresentation && bindingMatch != null)
        {
            bindingMatch.OnPlayerDied -= OnPlayerDied;
            bindingMatch.OnMissionCompleted -= OnMissionCompleted;
        }

        hasConnectPresentation = false;
        RestoreGameplayState();
    }

    /// <summary>实现基类的 OnDestroy 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    private bool IsOptionsManagedByGameUI()
    {
        return HasInstance && currentState == State.Options;
    }

    protected override void OnDestroy()
    {
        if (optionsTabManager != null)
        {
            optionsTabManager.isManagedByGameUI = null;
        }
        BreakOpenPresentation();
        base.OnDestroy();
    }

    void OnDisable() => BreakOpenPresentation();
    void OnEnable() => ConnectPresentation();
    void Update()
    {
        if (bindingMatch == null || ChapterLoadingView.IsPresenting)
        {
            return;
        }

        RemoveDestroyedOwners();
        if (currentState == State.GameOver || currentState == State.MissionCleared)
        {
            return;
        }

        if (Input.GetKeyDown(KeyCode.Escape) && !escDebounce)
        {
            escDebounce = true;
            StartCoroutine(ClearEscDebounce());
            HandleEscPress();
        }
    }

    IEnumerator ClearEscDebounce()
    {
        yield return new WaitForSecondsRealtime(0.2f);
        escDebounce = false;
    }

    void HandleEscPress()
    {
        switch (currentState)
        {
            case State.Gameplay:
                ShowPause();
                break;
            case State.Paused:
                if (pauseMenu != null && pauseMenu.HandleBackRequest())
                {
                    break;
                }

                HidePause();
                break;
            case State.Options:
                if (optionsTabManager != null)
                {
                    if (!optionsTabManager.ShouldSuppressEscapeThisFrame)
                    {
                        optionsTabManager.Hide();
                    }
                }
                else
                {
                    global::OptionsMenu receiverValue2 = optionsMenu;
                    if (!global::System.Object.ReferenceEquals(receiverValue2, null))
                    {
                        receiverValue2.Hide();
                    }
                }

                break;
            case State.Inventory:
                global::InventorySceneLoader receiverValue3 = InventorySceneLoader.Instance;
                if (!global::System.Object.ReferenceEquals(receiverValue3, null))
                {
                    receiverValue3.Hide();
                }

                break;
            case State.ItemInspection:
                if (ItemInspectionUI.HasInstance)
                {
                    ItemInspectionUI.Instance.RequestClose();
                }

                break;
        }
    }

    /// <summary>
    /// 登记一个模态界面。重复登记同一拥有者时会更新原记录，不会重复入栈。
    /// 新增界面可直接使用此方法接入统一暂停、光标和输入阻断。
    /// </summary>
    public void RegisterModal(UnityEngine.Object owner, State state, bool pausesGame = true, bool showsCursor = true, bool blocksPlayerInput = true)
    {
        if (owner == null)
        {
            Debug.LogWarning("[界面中枢] 登记失败：界面拥有者为空。");
            return;
        }

        GameArchitecture.GameplayPermissionHandle originalHandle = default;
        for (int i = modalStack.Count - 1; i >= 0; i--)
        {
            if (modalStack[i].owner != owner)
            {
                continue;
            }

            originalHandle = modalStack[i].permissionHandle;
            modalStack.RemoveAt(i);
            break;
        }

        if (currentSessionPermission == null)
        {
            return;
        }

        bool hasUpdate;
        if (currentSessionPermission != null)
        {
            global::GameplayPermissionService callReceiver9 = currentSessionPermission;
            global::GameArchitecture.GameplayPermissionHandle argumentValue5 = originalHandle;
            // 按原顺序缓存的实参是否阻断项玩家输入。
            bool argumentValue6 = blocksPlayerInput;
            bool argumentValue7 = state != State.Gameplay;
            // 按原顺序缓存的实参是否暂停项游戏。
            bool argumentValue8 = pausesGame;
            // 分支选出的0。
            int selectedValue4;
            if (pausesGame)
            {
                selectedValue4 = 0;
            }
            else
            {
                selectedValue4 = 1;
            }

            hasUpdate = callReceiver9.Update(argumentValue5, argumentValue6, argumentValue7, argumentValue8, selectedValue4);
        }
        else
        {
            hasUpdate = false;
        }

        global::System.Collections.Generic.List<global::GameUIManager.ModalEntry> callReceiver20 = modalStack;
        global::GameUIManager.ModalEntry createdValue11 = new ModalEntry();
        createdValue11.owner = owner;
        createdValue11.state = state;
        createdValue11.pausesGame = pausesGame;
        createdValue11.showsCursor = showsCursor;
        createdValue11.blocksPlayerInput = blocksPlayerInput;
        if (hasUpdate)
        {
            createdValue11.permissionHandle = originalHandle;
        }
        else
        {
            if (currentSessionPermission != null)
            {
                global::GameplayPermissionService callReceiver17 = currentSessionPermission;
                // 按原顺序缓存的实参对象身份标识的返回结果。
                global::GameArchitecture.ObjectIdentity argumentValue13 = new GameArchitecture.ObjectIdentity(owner.GetInstanceID(), 1);
                // 按原顺序缓存的实参是否阻断项玩家输入。
                bool argumentValue14 = blocksPlayerInput;
                bool argumentValue15 = state != State.Gameplay;
                // 按原顺序缓存的实参是否暂停项游戏。
                bool argumentValue16 = pausesGame;
                // 分支选出的0。
                int selectedValue12;
                if (pausesGame)
                {
                    selectedValue12 = 0;
                }
                else
                {
                    selectedValue12 = 1;
                }

                createdValue11.permissionHandle = callReceiver17.Request(argumentValue13, argumentValue14, argumentValue15, argumentValue16, selectedValue12);
            }
            else
            {
                createdValue11.permissionHandle = default;
            }
        }

        callReceiver20.Add(createdValue11);
        ApplyModalState();
    }

    /// <summary>注销由指定对象登记的模态界面。</summary>
    public void UnregisterModal(UnityEngine.Object owner)
    {
        if (owner == null)
        {
            return;
        }

        bool changed = false;
        for (int i = modalStack.Count - 1; i >= 0; i--)
        {
            if (modalStack[i].owner != owner)
            {
                continue;
            }

            global::GameplayPermissionService receiverValue21 = currentSessionPermission;
            bool? optionalValue22;
            if (!global::System.Object.ReferenceEquals(receiverValue21, null))
            {
                optionalValue22 = receiverValue21.Release(modalStack[i].permissionHandle);
            }
            else
            {
                optionalValue22 = default;
            }

            modalStack.RemoveAt(i);
            changed = true;
        }

        if (changed)
        {
            ApplyModalState();
        }
    }

    internal bool IsMissionResultShowing => missionClearedScreen != null && missionClearedScreen.IsShowing;

    /// <summary>清空全部模态状态，常用于重新加载或切换场景前。</summary>
    public void ClearAllModals()
    {
        foreach (var item in modalStack)
        {
            global::GameplayPermissionService receiverValue23 = currentSessionPermission;
            bool? optionalValue24;
            if (!global::System.Object.ReferenceEquals(receiverValue23, null))
            {
                optionalValue24 = receiverValue23.Release(item.permissionHandle);
            }
            else
            {
                optionalValue24 = default;
            }
        }

        modalStack.Clear();
        ApplyModalState();
    }

    public void ShowPause()
    {
        if (VillageBellSequence.IsPresenting || currentState == State.GameOver || currentState == State.MissionCleared || pauseMenu == null)
        {
            return;
        }

        RegisterModal(pauseMenu, State.Paused);
        pauseMenu.Show();
    }

    public void HidePause()
    {
        if (pauseMenu == null)
        {
            return;
        }

        pauseMenu.Hide();
        UnregisterModal(pauseMenu);
    }

    void OnPauseResume()
    {
        UnregisterModal(pauseMenu);
    }

    void OnPlayerDied()
    {
        ClearAllModals();
        if (gameOverScreen == null)
        {
            return;
        }

        RegisterModal(gameOverScreen, State.GameOver, pauseOnGameOver, true, true);
        gameOverScreen.Show();
    }

    void OnMissionCompleted(MissionResult result)
    {
        if (currentState == State.GameOver || missionClearedScreen == null)
        {
            return;
        }

        ClearAllModals();
        RegisterModal(missionClearedScreen, State.MissionCleared, true, true, true);
        var mission = ChapterOneMissionManager.Instance;
        missionClearedScreen.Show(result, mission != null && mission.IsBellEnding);
    }

    public void OpenOptionsFromPause()
    {
        if (optionsTabManager != null)
        {
            optionsTabManager.onClosed = OnOptionsClosed;
            optionsTabManager.isManagedByGameUI = IsOptionsManagedByGameUI;
            global::PauseMenu receiverTabPause = pauseMenu;
            if (!global::System.Object.ReferenceEquals(receiverTabPause, null))
            {
                receiverTabPause.SetInteractionEnabled(false);
            }

            RegisterModal(optionsTabManager, State.Options);
            optionsTabManager.Show();
            return;
        }

        if (optionsMenu == null)
        {
            Debug.LogError("[界面中枢] 无法打开设置页：场景中没有可用的设置菜单。");
            global::PauseMenu receiverValue25 = pauseMenu;
            if (!global::System.Object.ReferenceEquals(receiverValue25, null))
            {
                receiverValue25.SetInteractionEnabled(true);
            }

            return;
        }

        optionsMenu.onClosed = OnOptionsClosed;
        global::PauseMenu receiverValue26 = pauseMenu;
        if (!global::System.Object.ReferenceEquals(receiverValue26, null))
        {
            receiverValue26.SetInteractionEnabled(false);
        }

        RegisterModal(optionsMenu, State.Options);
        optionsMenu.Show();
    }

    public void HideOptions()
    {
        if (optionsTabManager != null)
        {
            optionsTabManager.Hide();
            return;
        }

        global::OptionsMenu receiverValue27 = optionsMenu;
        if (!global::System.Object.ReferenceEquals(receiverValue27, null))
        {
            receiverValue27.Hide();
        }
    }

    void OnOptionsClosed()
    {
        if (optionsTabManager != null)
        {
            UnregisterModal(optionsTabManager);
        }
        if (optionsMenu != null)
        {
            UnregisterModal(optionsMenu);
        }
        global::PauseMenu receiverValue28 = pauseMenu;
        if (!global::System.Object.ReferenceEquals(receiverValue28, null))
        {
            receiverValue28.SetInteractionEnabled(true);
        }
    }

    public void ShowInventory()
    {
        RegisterModal(this, State.Inventory);
    }

    public void HideInventory()
    {
        UnregisterModal(this);
    }

    /// <summary>
    /// 同一帧只允许一个模态界面消费切换输入，避免存储箱与背包竞争同一个按键。
    /// </summary>
    public bool TryClaimModalInput()
    {
        int frame = Time.frameCount;
        if (modalInputFrame == frame)
        {
            return false;
        }

        modalInputFrame = frame;
        return true;
    }

    public void ShowConfirmDialog(string message, Action onYes, Action onNo)
    {
        Debug.Log("[界面中枢] 尚未配置通用确认弹窗：" + message);
    }

    // 配对动作本身会锁住普通输入。QTE 只需额外检查真正占用输入的界面。
    internal bool HasBlockingModal
    {
        get
        {
            foreach (var entry in modalStack)
            {
                if (entry.owner != null && entry.blocksPlayerInput)
                {
                    return true;
                }
            }
            return false;
        }
    }

    public bool CanPlayerAct()
    {
        return !IsPlayerInputBlocked;
    }

    void RemoveDestroyedOwners()
    {
        bool changed = false;
        for (int i = modalStack.Count - 1; i >= 0; i--)
        {
            if (modalStack[i].owner != null)
            {
                continue;
            }

            global::GameplayPermissionService receiverValue29 = currentSessionPermission;
            bool? optionalValue30;
            if (!global::System.Object.ReferenceEquals(receiverValue29, null))
            {
                optionalValue30 = receiverValue29.Release(modalStack[i].permissionHandle);
            }
            else
            {
                optionalValue30 = default;
            }

            modalStack.RemoveAt(i);
            changed = true;
        }

        if (changed)
        {
            ApplyModalState();
        }
    }

    void ApplyModalState()
    {
        State previousState = currentState;
        bool previousInputBlocked = lastInputBlockPresentation;
        bool wasPaused = lastPausePresentation;
        bool wasGameOver = IsGameOver;
        bool wasInventoryOpen = IsInventoryOpen;
        if (modalStack.Count > 0)
        {
            currentState = modalStack[modalStack.Count - 1].state;
        }
        else
        {
            currentState = State.Gameplay;
        }

        IsCursorRequested = false;
        for (int i = 0; i < modalStack.Count; i++)
        {
            IsCursorRequested |= modalStack[i].showsCursor;
        }

        if (IsCursorRequested)
        {
            global::UICursorManager receiverValue32 = UICursorManager.Instance;
            if (!global::System.Object.ReferenceEquals(receiverValue32, null))
            {
                receiverValue32.ShowCustomCursor();
            }
        }
        else
        {
            global::UICursorManager receiverValue33 = UICursorManager.Instance;
            if (!global::System.Object.ReferenceEquals(receiverValue33, null))
            {
                receiverValue33.HideCustomCursor();
            }
        }

        if (previousState != currentState)
        {
            if (logStateChanges)
            {
                Debug.Log("[界面中枢] 当前状态：" + currentState);
            }

            global::System.Action<global::GameUIManager.State> receiverValue34 = OnStateChanged;
            if (!global::System.Object.ReferenceEquals(receiverValue34, null))
            {
                receiverValue34.Invoke(currentState);
            }
        }

        if (previousInputBlocked != IsPlayerInputBlocked)
        {
            global::System.Action<bool> receiverValue35 = OnPlayerInputBlockChanged;
            if (!global::System.Object.ReferenceEquals(receiverValue35, null))
            {
                receiverValue35.Invoke(IsPlayerInputBlocked);
            }
        }

        ApplyGameplayHudVisibility();
        NotifyLifecycleChanges(wasPaused, wasGameOver, wasInventoryOpen);
        lastPausePresentation = IsGamePaused;
        lastInputBlockPresentation = IsPlayerInputBlocked;
    }

    void ApplyGameplayHudVisibility()
    {
        if (!hideGameplayHudWhenBlocked)
        {
            return;
        }

        bool visible = !IsPlayerInputBlocked;
        if (gameplayHudRoot != null)
        {
            // 赋值前保存的目标模态界面打开时自动隐藏。
            global::UnityEngine.CanvasGroup assignmentReceiver36 = gameplayHudRoot;
            if (visible)
            {
                assignmentReceiver36.alpha = 1f;
            }
            else
            {
                assignmentReceiver36.alpha = 0f;
            }

            gameplayHudRoot.interactable = false;
            gameplayHudRoot.blocksRaycasts = false;
        }

        if (gameplayOnlyObjects == null)
        {
            return;
        }

        for (int i = 0; i < gameplayOnlyObjects.Length; i++)
        {
            if (gameplayOnlyObjects[i] != null)
            {
                gameplayOnlyObjects[i].SetActive(visible);
            }
        }
    }

    void NotifyLifecycleChanges(bool wasPaused, bool wasGameOver, bool wasInventoryOpen)
    {
        if (wasPaused != IsGamePaused)
        {
            global::System.Action<global::CrosshairLifecycleEvent> receiverValue38 = OnLifecycleChanged;
            if (!global::System.Object.ReferenceEquals(receiverValue38, null))
            {
                // 分支选出的准星生命周期事件的暂停已进入。
                global::CrosshairLifecycleEvent selectedValue39;
                if (IsGamePaused)
                {
                    selectedValue39 = CrosshairLifecycleEvent.PauseEntered;
                }
                else
                {
                    selectedValue39 = CrosshairLifecycleEvent.PauseExited;
                }

                receiverValue38.Invoke(selectedValue39);
            }
        }

        if (wasGameOver != IsGameOver)
        {
            global::System.Action<global::CrosshairLifecycleEvent> receiverValue40 = OnLifecycleChanged;
            if (!global::System.Object.ReferenceEquals(receiverValue40, null))
            {
                // 分支选出的准星生命周期事件的死亡。
                global::CrosshairLifecycleEvent selectedValue41;
                if (IsGameOver)
                {
                    selectedValue41 = CrosshairLifecycleEvent.Death;
                }
                else
                {
                    selectedValue41 = CrosshairLifecycleEvent.Respawn;
                }

                receiverValue40.Invoke(selectedValue41);
            }
        }

        if (wasInventoryOpen != IsInventoryOpen)
        {
            global::System.Action<global::CrosshairLifecycleEvent> receiverValue42 = OnLifecycleChanged;
            if (!global::System.Object.ReferenceEquals(receiverValue42, null))
            {
                // 分支选出的准星生命周期事件的背包已打开。
                global::CrosshairLifecycleEvent selectedValue43;
                if (IsInventoryOpen)
                {
                    selectedValue43 = CrosshairLifecycleEvent.InventoryOpened;
                }
                else
                {
                    selectedValue43 = CrosshairLifecycleEvent.InventoryClosed;
                }

                receiverValue42.Invoke(selectedValue43);
            }
        }
    }

    void RestoreGameplayState()
    {
        foreach (var item in modalStack)
        {
            global::GameplayPermissionService receiverValue44 = currentSessionPermission;
            bool? optionalValue45;
            if (!global::System.Object.ReferenceEquals(receiverValue44, null))
            {
                optionalValue45 = receiverValue44.Release(item.permissionHandle);
            }
            else
            {
                optionalValue45 = default;
            }
        }

        modalStack.Clear();
    }
}
