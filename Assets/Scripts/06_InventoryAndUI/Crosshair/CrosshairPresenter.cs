using UnityEngine;

/// <summary>
/// 准心 Presenter — 薄控制器
///
/// 职责（仅限）：
///   1. Update() — 读 DataProvider.Spread → Lerp → 计算 Model → 推送 View（每帧仅 1 次 float 读取）
///   2. 事件回调 — 更新 Model 状态（Phase / HitType / 可见性）
///   3. 武器切换 — 切换 DataProvider + 通知 View 切换 Renderer
///
/// 禁止：
///   - 操作 Image / RectTransform / CanvasGroup
///   - 访问 LeonController / Animator / WeaponBase 等具体类
///   - 在 Update() 中轮询业务状态（IsAiming / currentState 等）
///   - 包含任何渲染逻辑
/// </summary>
/// <remarks>兼容旧准星资源的表现控制器；当前正式 CrosshairUI 会停用本组件，保留接口与字段用于既有资源兼容，不能据此视为正式入口。</remarks>
public class CrosshairPresenter : MonoBehaviour
{
    // === 接口源（Inspector 中拖入实现了接口的 MonoBehaviour）===
    /// <summary>数据提供者来源。实现 ICrosshairDataProvider 的组件 (Stage 4: WeaponBase)。</summary>
    [Header("接口引用 (Inspector 拖入)")]
    [Tooltip("实现 ICrosshairDataProvider 的组件 (Stage 4: WeaponBase)")]
    [SerializeField]
    private MonoBehaviour dataProviderSource;
    /// <summary>状态提供者来源。实现 ICrosshairStateProvider 的组件 (Stage 4: 适配器)。</summary>
    [Tooltip("实现 ICrosshairStateProvider 的组件 (Stage 4: 适配器)")]
    [SerializeField]
    private MonoBehaviour stateProviderSource;
    /// <summary>生命周期提供者来源。实现 ICrosshairLifecycleProvider 的组件 (Stage 4: 适配器)。</summary>
    [Tooltip("实现 ICrosshairLifecycleProvider 的组件 (Stage 4: 适配器)")]
    [SerializeField]
    private MonoBehaviour lifecycleProviderSource;
    /// <summary>武器提供者来源。实现 ICrosshairWeaponProvider 的组件 (Stage 4: LeonWeaponHandler)。</summary>
    [Tooltip("实现 ICrosshairWeaponProvider 的组件 (Stage 4: LeonWeaponHandler)")]
    [SerializeField]
    private MonoBehaviour weaponProviderSource;
    [Header("View 引用")]
    [SerializeField]
    private CrosshairView view;
    // === 运行时状态 ===
    private CrosshairModel _model;
    private ICrosshairDataProvider _dataProvider;
    private ICrosshairStateProvider _stateProvider;
    private ICrosshairLifecycleProvider _lifecycleProvider;
    private ICrosshairWeaponProvider _weaponProvider;
    // 生命周期标志（仅由事件更新，不在 Update 中轮询）
    private bool _isPaused;
    private bool _isGameOver;
    private bool _isInventoryOpen;
    /// <summary>Lazy Init 兜底 — Awake 中的初始化仍然存在，此属性仅在 Awake 未执行时自动创建。 场景：Domain Reload / Scene Reload 后 stale delegate 在 Awake 之前触发事件回调。</summary>
    private CrosshairModel Model
    {
        get
        {
            global::CrosshairModel availableValue1 = _model;
            if (!global::System.Object.ReferenceEquals(availableValue1, null))
            {
                return availableValue1;
            }
            else
            {
                return (_model = new CrosshairModel());
            }
        }
    }

    // === 生命周期 ===
    void Awake()
    {
        _model = new CrosshairModel();
    }

    void OnEnable()
    {
        ResolveInterfaces();
        SubscribeEvents();
        InitializeFromProviders();
    }

    void OnDisable()
    {
        UnsubscribeEvents();
    }

    // === 接口解析 ===
    private void ResolveInterfaces()
    {
        if (dataProviderSource is ICrosshairDataProvider /* 目标位置。 */ dp)
        {
            _dataProvider = dp;
        }

        if (stateProviderSource is ICrosshairStateProvider /* 屏幕位置。 */ sp)
        {
            _stateProvider = sp;
        }

        if (lifecycleProviderSource is ICrosshairLifecycleProvider /* 局部位置。 */ lp)
        {
            _lifecycleProvider = lp;
        }

        if (weaponProviderSource is ICrosshairWeaponProvider /* 世界位置。 */ wp)
        {
            _weaponProvider = wp;
        }
    }

    private void SubscribeEvents()
    {
        if (_stateProvider != null)
        {
            _stateProvider.OnAimStateChanged += HandleAimChanged;
            _stateProvider.OnReloadingChanged += HandleReloadingChanged;
        }

        // Combat Event — 命中反馈通过统一事件总线，不再订阅 WeaponBase.OnHit
        CombatEventDispatcher.OnHitConfirmed += HandleHitConfirmed;
        if (_lifecycleProvider != null)
        {
            _lifecycleProvider.OnLifecycleChanged += HandleLifecycleChanged;
        }

        if (_weaponProvider != null)
        {
            _weaponProvider.OnDataProviderSwitched += HandleWeaponSwitched;
        }
    }

    private void UnsubscribeEvents()
    {
        if (_stateProvider != null)
        {
            _stateProvider.OnAimStateChanged -= HandleAimChanged;
            _stateProvider.OnReloadingChanged -= HandleReloadingChanged;
        }

        CombatEventDispatcher.OnHitConfirmed -= HandleHitConfirmed;
        if (_lifecycleProvider != null)
        {
            _lifecycleProvider.OnLifecycleChanged -= HandleLifecycleChanged;
        }

        if (_weaponProvider != null)
        {
            _weaponProvider.OnDataProviderSwitched -= HandleWeaponSwitched;
        }
    }

    private void InitializeFromProviders()
    {
        // 从 DataProvider 获取初始配置
        if (_dataProvider != null)
        {
            Model.Config = _dataProvider.GetCrosshairConfig();
            global::CrosshairView receiverValue3 = view;
            if (!global::System.Object.ReferenceEquals(receiverValue3, null))
            {
                receiverValue3.SwitchRenderer(Model.Config);
            }
        }

        // 从 LifecycleProvider 读取初始生命周期状态
        if (_lifecycleProvider != null)
        {
            _isPaused = _lifecycleProvider.IsPaused;
            _isGameOver = _lifecycleProvider.IsGameOver;
            _isInventoryOpen = _lifecycleProvider.IsInventoryOpen;
        }

        UpdateVisibility();
    }

    // === Update — 薄 Presenter：仅 Spread 读取 + Model 更新 + View 推送 ===
    void Update()
    {
        if (_dataProvider == null)
        {
            return;
        }

        // 延迟获取 Config — WeaponBase.Initialize() 可能在 OnEnable 之后才执行
        if (Model.Config == null)
        {
            Model.Config = _dataProvider.GetCrosshairConfig();
            if (Model.Config == null)
            {
                return;
            }

            global::CrosshairView receiverValue4 = view;
            if (!global::System.Object.ReferenceEquals(receiverValue4, null))
            {
                receiverValue4.SwitchRenderer(Model.Config);
            }
        }

        // 1. 读取真实 Spread（每帧仅 1 次 float）
        Model.CurrentSpread = Mathf.Clamp01(_dataProvider.GetSpreadNormalized());
        // 2. Lerp 平滑
        float lerpSpeed;
        if (Model.Config.dynamicSpread)
        {
            lerpSpeed = Model.Config.dynamicSpreadSpeed;
        }
        else
        {
            lerpSpeed = 100f;
        }

        Model.DisplayedSpread = Mathf.Lerp(Model.DisplayedSpread, Model.CurrentSpread, Time.deltaTime * lerpSpeed);
        // 3. 通过 spreadCurve 计算最终 UI 尺寸
        float curveValue = Model.Config.spreadCurve.Evaluate(Model.DisplayedSpread);
        Model.ComputedSize = Model.Config.minSize + (Model.Config.maxSize - Model.Config.minSize) * curveValue;
        // 4. 命中反馈计时器衰减
        if (Model.HitTimer > 0f)
        {
            Model.HitTimer -= Time.deltaTime * Model.Config.hitFeedbackFadeSpeed;
            if (Model.HitTimer <= 0f)
            {
                Model.HitTimer = 0f;
                Model.HitBlend = 0f;
            }
            else
            {
                Model.HitBlend = Mathf.Clamp01(Model.HitTimer / Model.Config.hitFeedbackDuration);
            }
        }

        // 5. 推送到 View（纯数据推送，不含任何渲染逻辑）
        global::CrosshairView receiverValue6 = // 5. 推送到 View（纯数据推送，不含任何渲染逻辑）
 view;
        if (!global::System.Object.ReferenceEquals(receiverValue6, null))
        {
            receiverValue6.ApplyModel(Model);
        }
    }

    // === 事件处理（不在 Update 中轮询）===
    private void HandleAimChanged(bool isAiming)
    {
        if (Model.Config == null)
        {
            return;
        }

        if (isAiming)
        {
            Model.Phase = CrosshairPhase.Aim;
        }
        else
        {
            global::CrosshairModel assignmentReceiver7 = Model;
            if (Model.Config.showInHipFire)
            {
                assignmentReceiver7.Phase = CrosshairPhase.HipFire;
            }
            else
            {
                assignmentReceiver7.Phase = CrosshairPhase.Hidden;
            }
        }

        UpdateVisibility();
    }

    private void HandleReloadingChanged(bool isReloading)
    {
        if (Model.Config == null)
        {
            return;
        }

        if (isReloading)
        {
            global::CrosshairModel assignmentReceiver9 = Model;
            if (Model.Config.showInReload)
            {
                assignmentReceiver9.Phase = CrosshairPhase.Reload;
            }
            else
            {
                assignmentReceiver9.Phase = CrosshairPhase.Hidden;
            }
        }
        else
        {
            // 换弹完成 — 根据当前瞄准状态恢复
            bool aiming = _stateProvider != null && _stateProvider.IsAiming;
            global::CrosshairModel assignmentReceiver11 = Model;
            if (aiming)
            {
                assignmentReceiver11.Phase = CrosshairPhase.Aim;
            }
            else
            {
                global::CrosshairPhase selectedValue12;
                if (Model.Config.showInHipFire)
                {
                    selectedValue12 = CrosshairPhase.HipFire;
                }
                else
                {
                    selectedValue12 = CrosshairPhase.Hidden;
                }

                assignmentReceiver11.Phase = (selectedValue12);
            }
        }

        UpdateVisibility();
    }

    /// <summary>
    /// 命中确认 — 由 CombatEventDispatcher.OnHitConfirmed 事件触发。
    /// 直接读取 HitResult 中的 isHeadshot / isKill / hitboxType，映射为 HitType。
    /// </summary>
    private void HandleHitConfirmed(HitResult result)
    {
        if (Model.Config == null)
        {
            return;
        }

        // HitResult → HitType 映射
        HitType hitType = HitType.Normal;
        if (result.isKill)
        {
            hitType = HitType.Kill;
        }
        else if (result.isHeadshot)
        {
            hitType = HitType.Headshot;
        }

        Model.CurrentHitType = hitType;
        Model.HitTimer = Model.Config.hitFeedbackDuration;
        Model.HitBlend = 1f;
    }

    private void HandleLifecycleChanged(CrosshairLifecycleEvent evt)
    {
        switch (evt)
        {
            case CrosshairLifecycleEvent.PauseEntered:
                _isPaused = true;
                break;
            case CrosshairLifecycleEvent.PauseExited:
                _isPaused = false;
                break;
            case CrosshairLifecycleEvent.Death:
                _isGameOver = true;
                break;
            case CrosshairLifecycleEvent.Respawn:
                _isGameOver = false;
                break;
            case CrosshairLifecycleEvent.InventoryOpened:
                _isInventoryOpen = true;
                break;
            case CrosshairLifecycleEvent.InventoryClosed:
                _isInventoryOpen = false;
                break;
            case CrosshairLifecycleEvent.CutsceneStarted:
                _isPaused = true;
                break;
            case CrosshairLifecycleEvent.CutsceneEnded:
                _isPaused = false;
                break;
        }

        UpdateVisibility();
    }

    // === 武器切换（由 Stage 4 适配器调用）===
    /// <summary>
    /// 武器切换 — 由 ICrosshairWeaponProvider.OnDataProviderSwitched 事件触发。
    /// 切换 DataProvider 引用，加载新配置。
    /// 命中反馈已迁移至 CombatEventDispatcher，不再需要订阅/取消 OnHit。
    /// </summary>
    public void HandleWeaponSwitched(ICrosshairDataProvider newProvider)
    {
        // newProvider 为 null — 说明 GetCurrentWeapon() 返回了 null
        // 这通常意味着 WeaponBase 字段未正确初始化
        if (newProvider == null)
        {
            Debug.LogWarning("[CrosshairPresenter] HandleWeaponSwitched: newProvider is null — WeaponBase 可能未初始化");
            return;
        }

        _dataProvider = newProvider;
        // 加载新武器配置 + 切换渲染策略
        var config = _dataProvider.GetCrosshairConfig();
        if (config == null)
        {
            Debug.LogWarning("[CrosshairPresenter] GetCrosshairConfig() returned null — WeaponData 可能未赋值");
            return;
        }

        Model.Config = config;
        global::CrosshairView receiverValue14 = view;
        if (!global::System.Object.ReferenceEquals(receiverValue14, null))
        {
            receiverValue14.SwitchRenderer(Model.Config);
        }

        // 切换期间标记为 Switching，后续 Aim 事件会恢复
        Model.Phase = CrosshairPhase.Switching;
        UpdateVisibility();
    }

    // === 可见性计算（仅由事件驱动的状态决定，不在 Update 中轮询）===
    private void UpdateVisibility()
    {
        if (Model.Config == null)
        {
            Model.IsVisible = false;
            return;
        }

        // None 类型 — 永远隐藏（Knife）
        if (Model.Config.crosshairType == CrosshairType.None)
        {
            Model.IsVisible = false;
            return;
        }

        // 生命周期阻断
        if (_isPaused || _isGameOver || _isInventoryOpen)
        {
            Model.IsVisible = false;
            return;
        }

        // 阶段决定
        switch (Model.Phase)
        {
            case CrosshairPhase.Aim:
                Model.IsVisible = Model.Config.showInAim;
                break;
            case CrosshairPhase.HipFire:
                Model.IsVisible = Model.Config.showInHipFire;
                break;
            case CrosshairPhase.Reload:
                Model.IsVisible = Model.Config.showInReload;
                break;
            default:
                Model.IsVisible = false;
                break;
        }
    }
}
