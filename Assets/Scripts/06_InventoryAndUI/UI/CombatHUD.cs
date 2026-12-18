using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 正式战斗 HUD 宿主：读取生命、弹药、快捷武器与小刀耐久快照并驱动屏幕右下角状态与准星点显示，
/// 不拥有伤害或背包状态修改权。
/// </summary>
[DefaultExecutionOrder(10100)]
public class CombatHUD : Singleton<CombatHUD>
{
    protected override bool Persistent => false;

    [Header("Laser Dot")]
    public RectTransform laserDot;
    public float laserDotBaseSize = 6f;
    public float laserDotMaxSize = 18f;
    public float spreadSmoothSpeed = 8f;
    [Header("Ammo Display")]
    public CanvasGroup ammoGroup;
    public Text ammoText;
    public Text weaponNameText;
    public float ammoShowDuration = 3f;
    public float ammoFadeSpeed = 4f;
    [Header("武器图标")]
    public Image weaponIcon;
    public Sprite pistolIcon;
    public Sprite rifleIcon;
    public Sprite shotgunIcon;
    public Sprite springfieldIcon;
    public Sprite knifeIcon;
    /// <summary>小刀状态精灵图。右下角状态栏使用的战斗小刀切片。为空时会从现有界面图集自动加载。</summary>
    [Tooltip("右下角状态栏使用的战斗小刀切片。为空时会从现有界面图集自动加载。")]
    public Sprite knifeStatusSprite;
    /// <summary>损坏小刀状态精灵图。小刀破损后使用的状态栏切片。为空时会沿用战斗小刀切片并降低亮度。</summary>
    [Tooltip("小刀破损后使用的状态栏切片。为空时会沿用战斗小刀切片并降低亮度。")]
    public Sprite brokenKnifeStatusSprite;
    [Header("Blood Vignette")]
    public CanvasGroup bloodVignette;
    public float maxVignetteAlpha = 0.2f;
    public float vignetteSmoothSpeed = 3f;
    private LeonInputBridge parryInputBridge;
    private LeonController leon;
    /// <summary>管理当前装备与武器切换的组件。</summary>
    private LeonWeaponHandler weaponHandler;
    private const float GaugeHoldDuration = 2.5f;
    private const float GaugeFadeDuration = 0.25f;
    private const float GaugeFadeInDuration = 0.10f;
    private const float KnifeLossDuration = 0.38f;
    private const float KnifeBreakDuration = 0.5f;
    private static readonly Vector2 KnifeIconPosition = new Vector2(-57f, 58f);
    private const float KnifeBarWidth = 42f;
    private CanvasGroup gaugeGroup;
    private WeaponWheelUI weaponWheel;
    private InventoryManager observedInventory;
    private GridItem observedKnife;
    private float lastHealth;
    private float revealUntil;
    private bool wasBlocked;
    private RectTransform inventoryGaugeParent;
    private Transform gameplayGaugeParent;
    private int gameplayGaugeSibling;
    private float cachedHealthMaximum;
    private const float BaseHealthSweep = 168f;
    private const float MaximumHealthSweep = 270f;
    private WeaponType lastFirearm;
    private bool hasLastFirearm;
    private Image knifeTrack;
    private Image knifeLoss;
    private Image knifeBreakGlow;
    private Image knifeBrokenMark;
    private float knifeRatio;
    private float knifeLossStart;
    private float knifeLossEnd;
    private float knifeLossUntil;
    private float knifeBreakUntil;
    private bool hasBrokenKnife;
    [Header("受击闪烁")]
    private float hitFlashAlpha;
    public float hitFlashFadeSpeed = 3f;
    [Range(0f, 0.5f)]
    public float hitFlashMaxAlpha = 0.3f;
    /// <summary>血量环外框（Sprite 68）。</summary>
    [Header("血量环 UI")]
    [Tooltip("血量环外框（Sprite 68）")]
    public Image healthFrame;
    /// <summary>血量环填充（Sprite 69）。</summary>
    [Tooltip("血量环填充（Sprite 69）")]
    public Image healthFill;
    [Tooltip("血量环平滑变化速度")]
    public float healthLerpSpeed = 3f;
    [Tooltip("血量环尺寸（像素）")]
    public float healthGaugeSize = 140f;
    /// <summary>血量环相对屏幕右下角的偏移。</summary>
    [Tooltip("血量环相对屏幕右下角的偏移")]
    public Vector2 healthGaugeOffset = new Vector2(-134f, 138f);
    [Tooltip("低血量时填充颜色")]
    public Color healthLowColor = new Color(0.8f, 0.1f, 0.1f, 1f);
    [Tooltip("正常血量时填充颜色")]
    public Color healthNormalColor = new Color(0.48f, 0.70f, 0.38f, 0.96f);
    /// <summary>生命武器环总根节点，留空时会在运行时自动建立。</summary>
    [Header("RE4 风格生命武器环")]
    [Tooltip("生命武器环总根节点，留空时会在运行时自动建立。")]
    public RectTransform healthGaugeRoot;
    [Tooltip("暗色的完整圆弧背景。")]
    public HealthRingGraphic healthRingBackground;
    /// <summary>随当前血量线性缩短的绿色圆弧。</summary>
    [Tooltip("随当前血量线性缩短的绿色圆弧。")]
    public HealthRingGraphic healthRingValue;
    /// <summary>常驻的小刀状态图标，后续可接入耐久度。</summary>
    [Tooltip("常驻的小刀状态图标，后续可接入耐久度。")]
    public Image knifeStatusIcon;
    /// <summary>小刀耐久度线，当前默认显示满耐久。</summary>
    [Tooltip("小刀耐久度线，当前默认显示满耐久。")]
    public Image knifeStatusLine;
    public Color healthRingBackgroundColor = new Color(0.62f, 0.65f, 0.67f, 0.48f);
    public float healthRingThickness = 8f;
    [Header("弹反提示")]
    public CanvasGroup parryPromptGroup;
    public Text parryPromptKeyLabel;
    private Image parryKeyImage;
    private KnifeParryPromptKind shownParryPrompt;
    public Text parryPromptActionLabel;
    public Image parryPromptKnifeIcon;
    public Vector2 parryPromptOffset = new Vector2(-255f, 150f);
    public Color parryPromptColor = new Color(0.96f, 0.97f, 0.98f, 0.96f);
    private float displayHealth;
    private Image innerWeaponIcon;
    private Text innerAmmoText;
    /// <summary>生命计量条是否已初始化。</summary>
    private bool healthGaugeInitialized;
    // 战斗信息缓存：只有原始数据变化时才更新文本和图标。
    private bool ammoCacheInitialized;
    private int cachedCurrentAmmo;
    private int cachedReserveAmmo;
    private WeaponType cachedAmmoWeaponType;
    private WeaponBase cachedAmmoWeapon;
    private Sprite cachedAmmoSprite;
    private float cachedHealthRatio = -1f;
    private Color cachedHealthColor;
    private bool cachedHealthAtTarget;
    /// <summary>生命视觉表现缓存是否已初始化。</summary>
    private bool healthVisualCacheInitialized;
    private LeonCombat combat;
    /// <summary>实现基类的 OnDestroy 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    protected override void OnDestroy()
    {
        if (leon != null)
        {
            leon.OnHealthChanged -= OnHealthChanged;
        }

        UnbindInventory();
        base.OnDestroy();
    }

    private void OnEnable()
    {
        if (healthGaugeInitialized && leon != null)
        {
            lastHealth = leon.currentHealth;
            leon.OnHealthChanged += OnHealthChanged;
            wasBlocked = true;
        }
    }

    private void OnDisable()
    {
        if (healthGaugeInitialized && leon != null)
        {
            leon.OnHealthChanged -= OnHealthChanged;
        }
        RestoreGameplayGauge();
        UnbindInventory();
        revealUntil = 0f;
        if (gaugeGroup != null)
        {
            gaugeGroup.alpha = 0f;
        }
    }

    /// <summary>
    /// 受击瞬间触发血红闪烁
    /// </summary>
    public void HitFlash()
    {
        hitFlashAlpha = hitFlashMaxAlpha;
    }

    void Start()
    {
        LoadKnifeStatusSprites();
        if (bloodVignette)
        {
            bloodVignette.alpha = 0f;
            bloodVignette.blocksRaycasts = false;
        }

        DisableLegacyCrosshair();
        TryInitializeHealthGauge();
    }

    void LoadKnifeStatusSprites()
    {
        Sprite nativeKnife = GetNativeHudSprite("CombatKnife");
        if (nativeKnife != null)
        {
            knifeStatusSprite = nativeKnife;
        }

        Sprite nativeBrokenKnife = GetNativeHudSprite("BrokenKnife");
        if (nativeBrokenKnife != null)
        {
            brokenKnifeStatusSprite = nativeBrokenKnife;
        }
    }

    void TryInitializeHealthGauge()
    {
        if (healthGaugeInitialized)
        {
            return;
        }

        if (leon == null)
        {
            leon = LeonController.Instance;
            if (leon == null)
            {
                GameObject playerObject = GameObject.FindGameObjectWithTag("Player");
                if (playerObject != null)
                {
                    leon = playerObject.GetComponent<LeonController>();
                }
            }
        }

        if (leon != null && weaponHandler == null)
        {
            weaponHandler = leon.GetComponent<LeonWeaponHandler>();
        }

        if (leon != null && combat == null)
        {
            combat = leon.GetComponent<LeonCombat>();
        }

        if (leon == null || weaponHandler == null)
        {
            return;
        }

        parryInputBridge = leon.GetComponent<LeonInputBridge>();
        weaponWheel = leon.GetComponent<WeaponWheelUI>();
        BuildOrRepairHealthGauge();
        innerWeaponIcon = weaponIcon;
        innerAmmoText = ammoText;
        displayHealth = leon.currentHealth;
        lastHealth = displayHealth;
        leon.OnHealthChanged += OnHealthChanged;
        UpdateHealthFill(leon.currentHealth, ReadHealthMaximum(), true);
        RefreshAmmoText();
        healthGaugeInitialized = true;
    }

    void BuildOrRepairHealthGauge()
    {
        if (healthGaugeRoot == null)
        {
            Transform existing = transform.Find("RE4生命武器环");
            if (existing != null)
            {
                healthGaugeRoot = existing.GetComponent<RectTransform>();
            }
        }

        if (healthGaugeRoot == null)
        {
            GameObject root = new GameObject("RE4生命武器环", typeof(RectTransform));
            root.transform.SetParent(transform, false);
            healthGaugeRoot = root.GetComponent<RectTransform>();
        }

        Vector2 bottomRight = new Vector2(1f, 0f);
        healthGaugeRoot.anchorMin = bottomRight;
        healthGaugeRoot.anchorMax = bottomRight;
        healthGaugeRoot.pivot = bottomRight;
        float resolvedSize;
        if (healthGaugeSize < 140f || healthGaugeSize > 360f)
        {
            resolvedSize = 140f;
            healthNormalColor = new Color(0.48f, 0.70f, 0.38f, 0.96f);
        }
        else
        {
            resolvedSize = healthGaugeSize;
        }

        Vector2 resolvedOffset = healthGaugeOffset;
        bool legacyOffset = resolvedOffset.x > -16f || resolvedOffset.x < -240f || resolvedOffset.y < 16f || resolvedOffset.y > 240f;
        if (legacyOffset)
        {
            resolvedOffset = new Vector2(-134f, 138f);
        }

        healthGaugeRoot.anchoredPosition = resolvedOffset;
        healthGaugeRoot.sizeDelta = Vector2.one * resolvedSize;
        healthGaugeRoot.SetAsLastSibling();
        gaugeGroup = healthGaugeRoot.GetComponent<CanvasGroup>();
        if (gaugeGroup == null)
        {
            gaugeGroup = healthGaugeRoot.gameObject.AddComponent<CanvasGroup>();
        }
        gaugeGroup.alpha = 0f;
        gaugeGroup.interactable = false;
        gaugeGroup.blocksRaycasts = false;
        if (healthRingBackground == null)
        {
            healthRingBackground = CreateRing("生命环背景", healthGaugeRoot);
        }

        if (healthRingValue == null)
        {
            healthRingValue = CreateRing("生命环数值", healthGaugeRoot);
        }

        ConfigureRing(healthRingBackground, healthRingBackgroundColor, 1f);
        ConfigureRing(healthRingValue, healthNormalColor, 1f);
        if (healthFill != null)
        {
            healthFill.enabled = false;
        }

        if (healthFrame != null)
        {
            healthFrame.enabled = false;
        }

        if (weaponIcon == null)
        {
            weaponIcon = CreateImage("当前武器图标", healthGaugeRoot);
        }

        ConfigureWeaponIcon(weaponIcon);
        if (ammoText == null)
        {
            ammoText = CreateText("当前弹药", healthGaugeRoot, 30);
        }

        ConfigureAmmoText(ammoText);
        if (weaponNameText != null)
        {
            weaponNameText.enabled = false;
        }

        if (knifeStatusIcon == null)
        {
            knifeStatusIcon = CreateImage("小刀状态图标", healthGaugeRoot);
        }

        ConfigureKnifeStatus();
        BuildOrRepairParryPrompt();
    }

    HealthRingGraphic CreateRing(string objectName, RectTransform parent)
    {
        GameObject ring = new GameObject(objectName, typeof(RectTransform), typeof(CanvasRenderer), typeof(HealthRingGraphic));
        ring.transform.SetParent(parent, false);
        RectTransform rect = ring.GetComponent<RectTransform>();
        StretchToParent(rect);
        return ring.GetComponent<HealthRingGraphic>();
    }

    void ConfigureRing(HealthRingGraphic ring, Color color, float fill)
    {
        if (ring == null)
        {
            return;
        }

        RectTransform rect = ring.rectTransform;
        rect.SetParent(healthGaugeRoot, false);
        StretchToParent(rect);
        ring.raycastTarget = false;
        ring.thickness = Mathf.Clamp(healthRingThickness, 6f, 8f);
        ring.startAngle = 90f;
        ring.sweepAngle = MaximumHealthSweep;
        ring.clockwise = true;
        ring.segmentCount = 112;
        ring.color = color;
        ring.SetFillAmount(fill);
    }

    Image CreateImage(string objectName, RectTransform parent)
    {
        GameObject imageObject = new GameObject(objectName, typeof(RectTransform), typeof(Image));
        imageObject.transform.SetParent(parent, false);
        Image image = imageObject.GetComponent<Image>();
        image.raycastTarget = false;
        return image;
    }

    Text CreateText(string objectName, RectTransform parent, int fontSize)
    {
        GameObject textObject = new GameObject(objectName, typeof(RectTransform), typeof(Text));
        textObject.transform.SetParent(parent, false);
        Text text = textObject.GetComponent<Text>();
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = fontSize;
        text.alignment = TextAnchor.MiddleCenter;
        text.raycastTarget = false;
        return text;
    }

    void ConfigureWeaponIcon(Image image)
    {
        if (image == null)
        {
            return;
        }

        image.rectTransform.SetParent(healthGaugeRoot, false);
        image.rectTransform.anchorMin = image.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        image.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        image.rectTransform.anchoredPosition = new Vector2(0f, 9f);
        image.rectTransform.sizeDelta = new Vector2(82f, 34f);
        image.preserveAspect = true;
        image.raycastTarget = false;
        image.transform.SetAsLastSibling();
    }

    void ConfigureAmmoText(Text text)
    {
        if (text == null)
        {
            return;
        }

        text.rectTransform.SetParent(healthGaugeRoot, false);
        text.rectTransform.anchorMin = text.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        text.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        text.rectTransform.anchoredPosition = new Vector2(0f, -29f);
        text.rectTransform.sizeDelta = new Vector2(116f, 33f);
        text.fontSize = 24;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = new Color(1f, 1f, 1f, 0.94f);
        text.raycastTarget = false;
        text.transform.SetAsLastSibling();
    }

    void ConfigureKnifeStatus()
    {
        ConfigureKnifeRect(knifeStatusIcon.rectTransform, KnifeIconPosition, new Vector2(35f, 31f));
        knifeStatusIcon.preserveAspect = true;
        knifeStatusIcon.raycastTarget = false;

        knifeBreakGlow = CreateImage("断刀红光", healthGaugeRoot);
        ConfigureKnifeRect(knifeBreakGlow.rectTransform, KnifeIconPosition, new Vector2(49f, 49f));
        knifeBreakGlow.sprite = GetNativeHudSprite("KnifeBreakGlow");
        knifeBreakGlow.preserveAspect = true;
        knifeBreakGlow.enabled = false;
        knifeStatusIcon.transform.SetAsLastSibling();

        knifeBrokenMark = CreateImage("小刀报废红线", healthGaugeRoot);
        ConfigureKnifeRect(knifeBrokenMark.rectTransform, KnifeIconPosition, new Vector2(30f, 3f));
        knifeBrokenMark.color = new Color(1f, 0.19f, 0.16f, 0.96f);
        knifeBrokenMark.enabled = false;

        knifeTrack = CreateImage("耐久条底轨", healthGaugeRoot);
        ConfigureKnifeRect(knifeTrack.rectTransform, new Vector2(-76f + KnifeBarWidth * 0.5f, 35f), new Vector2(KnifeBarWidth, 3f));
        knifeTrack.color = new Color(0.8f, 0.82f, 0.78f, 0.29f);
        if (knifeStatusLine == null)
        {
            knifeStatusLine = CreateImage("小刀耐久", healthGaugeRoot);
        }
        ConfigureKnifeRect(knifeStatusLine.rectTransform, new Vector2(-76f, 35f), new Vector2(KnifeBarWidth, 3f));
        knifeStatusLine.rectTransform.pivot = new Vector2(0f, 0.5f);
        knifeStatusLine.type = Image.Type.Simple;
        knifeStatusLine.raycastTarget = false;
        knifeStatusLine.transform.SetAsLastSibling();

        knifeLoss = CreateImage("本次小刀耐久损失", healthGaugeRoot);
        ConfigureKnifeRect(knifeLoss.rectTransform, new Vector2(-76f, 35f), new Vector2(0f, 3f));
        knifeLoss.rectTransform.pivot = new Vector2(0f, 0.5f);
        knifeLoss.enabled = false;
    }

    private void ConfigureKnifeRect(RectTransform rect, Vector2 position, Vector2 size)
    {
        rect.SetParent(healthGaugeRoot, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    void BuildOrRepairParryPrompt()
    {
        if (parryPromptGroup == null)
        {
            Transform existing = transform.Find("弹反提示");
            if (existing != null)
            {
                parryPromptGroup = existing.GetComponent<CanvasGroup>();
            }
        }

        if (parryPromptGroup == null)
        {
            GameObject root = new GameObject("弹反提示", typeof(RectTransform), typeof(CanvasGroup));
            root.transform.SetParent(transform, false);
            parryPromptGroup = root.GetComponent<CanvasGroup>();
        }

        var rootRect = parryPromptGroup.GetComponent<RectTransform>();
        ConfigureKnifeRect(rootRect, new Vector2(KnifeIconPosition.x, 22f), new Vector2(43f, 19f));
        rootRect.pivot = new Vector2(.5f, .5f);
        var existingKey = rootRect.Find("空格键");
        if (existingKey != null)
        {
            parryKeyImage = existingKey.GetComponent<Image>();
        }
        if (parryKeyImage == null)
        {
            parryKeyImage = CreateImage("空格键", rootRect);
        }
        StretchToParent(parryKeyImage.rectTransform);
        parryKeyImage.sprite = Resources.Load<Sprite>("NativeInteractionArt/Key_Space");
        parryKeyImage.preserveAspect = true;
        parryKeyImage.color = Color.white;
        parryKeyImage.raycastTarget = false;
        if (parryKeyImage.TryGetComponent<Outline>(out var outline))
        {
            outline.enabled = false;
        }
        if (parryPromptKeyLabel == null)
        {
            parryPromptKeyLabel = CreateText("按键文字", rootRect, 13);
        }
        parryPromptKeyLabel.rectTransform.SetParent(rootRect, false);
        StretchToParent(parryPromptKeyLabel.rectTransform);
        parryPromptKeyLabel.resizeTextForBestFit = true;
        parryPromptKeyLabel.resizeTextMinSize = 8;
        parryPromptKeyLabel.resizeTextMaxSize = 13;
        parryPromptKeyLabel.alignment = TextAnchor.MiddleCenter;
        if (parryPromptKnifeIcon != null)
        {
            parryPromptKnifeIcon.enabled = false;
        }
        if (parryPromptActionLabel == null)
        {
            parryPromptActionLabel = CreateText("重按提示", rootRect, 13);
        }

        RectTransform actionRect = parryPromptActionLabel.rectTransform;
        actionRect.SetParent(rootRect, false);
        actionRect.anchorMin = new Vector2(.5f, .5f);
        actionRect.anchorMax = actionRect.anchorMin;
        actionRect.pivot = actionRect.anchorMin;
        actionRect.anchoredPosition = Vector2.zero;
        actionRect.sizeDelta = new Vector2(84f, 19f);
        parryPromptActionLabel.alignment = TextAnchor.MiddleCenter;
        parryPromptActionLabel.text = "松开再按";
        parryPromptActionLabel.color = parryPromptColor;
        parryPromptActionLabel.raycastTarget = false;
        parryPromptActionLabel.enabled = false;
        shownParryPrompt = KnifeParryPromptKind.None;
        parryPromptGroup.alpha = 0f;
        parryPromptGroup.interactable = false;
        parryPromptGroup.blocksRaycasts = false;
    }

    void StretchToParent(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.localScale = Vector3.one;
    }

    void OnHealthChanged(float current, float max)
    {
        if (current < lastHealth)
        {
            HitFlash();
        }

        if (!Mathf.Approximately(current, lastHealth) && isActiveAndEnabled && !IsCombatVisualBlocked())
        {
            RevealGauge();
        }
        lastHealth = current;
    }

    void UpdateHealthFill(float current, float max, bool isFinalTarget = false)
    {
        float ratio;
        if (max > 0f)
        {
            ratio = Mathf.Clamp01(current / max);
        }
        else
        {
            ratio = 0f;
        }

        Color targetColor;
        if (ratio < 0.25f)
        {
            targetColor = healthLowColor;
        }
        else
        {
            targetColor = healthNormalColor;
        }

        if (healthVisualCacheInitialized && cachedHealthMaximum == max && Mathf.Abs(cachedHealthRatio - ratio) < 0.001f && cachedHealthColor == targetColor && (!isFinalTarget || cachedHealthAtTarget))
        {
            return;
        }

        cachedHealthMaximum = max;
        cachedHealthRatio = ratio;
        cachedHealthColor = targetColor;
        cachedHealthAtTarget = isFinalTarget;
        healthVisualCacheInitialized = true;
        if (healthRingValue == null)
        {
            return;
        }

        float startingMaximum = max;
        if (leon.Health != null && leon.Health.InitialMaximum > 0f)
        {
            startingMaximum = leon.Health.InitialMaximum;
        }

        float baseHealthMaximum = Mathf.Max(1f, startingMaximum);
        float bonus = Mathf.Max(0f, max - baseHealthMaximum);
        float growth = bonus / (baseHealthMaximum * 0.5f + bonus);
        float availableArc = Mathf.Lerp(BaseHealthSweep, MaximumHealthSweep, growth) / MaximumHealthSweep;
        if (GameArchitecture.GameModeLaunchContext.IsMercenariesMode && max >= DamageResolutionModule.MercenaryPlayerHealth)
        {
            availableArc = 1f;
        }
        healthRingBackground.SetFillAmount(availableArc);
        healthRingValue.SetFillAmount(availableArc * ratio);
        healthRingValue.color = targetColor;
    }

    void Update()
    {
        if (!healthGaugeInitialized)
        {
            TryInitializeHealthGauge();
        }

        if (!healthGaugeInitialized)
        {
            return;
        }

        BindInventory();
        bool showingInventoryGauge = inventoryGaugeParent != null && inventoryGaugeParent.gameObject.activeInHierarchy
            && (!GameUIManager.HasInstance || GameUIManager.Instance.currentState == GameUIManager.State.Inventory);
        bool blocked = leon.currentState == LeonState.Dead || (!showingInventoryGauge && IsCombatVisualBlocked());
        if (blocked)
        {
            gaugeGroup.alpha = 0f;
            revealUntil = 0f;
            knifeLossUntil = 0f;
            knifeBreakUntil = 0f;
            wasBlocked = true;
            SetSniperScopeOverlayAlpha(0f);
            return;
        }

        if (wasBlocked)
        {
            displayHealth = leon.currentHealth;
            healthVisualCacheInitialized = false;
            wasBlocked = false;
        }

        RefreshAmmoText();
        UpdateSmoothHealth();
        UpdateKnifeDurability();
        UpdateSniperScopeOverlay();
        if (showingInventoryGauge)
        {
            gaugeGroup.alpha = 1f;
        }
        else
        {
            UpdateBloodVignette();
            UpdateGaugeVisibility();
        }
    }

    internal void ShowInventoryGauge(RectTransform parent)
    {
        if (parent == null)
        {
            return;
        }

        TryInitializeHealthGauge();
        if (!healthGaugeInitialized || inventoryGaugeParent == parent)
        {
            return;
        }

        RestoreGameplayGauge();
        gameplayGaugeParent = healthGaugeRoot.parent;
        gameplayGaugeSibling = healthGaugeRoot.GetSiblingIndex();
        inventoryGaugeParent = parent;
        healthGaugeRoot.SetParent(parent, false);
        healthGaugeRoot.SetAsLastSibling();
        gaugeGroup.alpha = 1f;
    }

    internal void RestoreGameplayGauge()
    {
        if (gameplayGaugeParent == null || healthGaugeRoot == null)
        {
            return;
        }

        healthGaugeRoot.SetParent(gameplayGaugeParent, false);
        healthGaugeRoot.SetSiblingIndex(gameplayGaugeSibling);
        inventoryGaugeParent = null;
        gameplayGaugeParent = null;
        revealUntil = 0f;
        gaugeGroup.alpha = 0f;
    }

    private float ReadHealthMaximum()
    {
        if (leon.Health != null)
        {
            return leon.Health.MaxHealth;
        }

        return leon.maxHealth;
    }

    private void RevealGauge()
    {
        revealUntil = Time.unscaledTime + GaugeHoldDuration;
    }

    private void UpdateGaugeVisibility()
    {
        bool weaponActive = weaponHandler.IsSwitching || leon.currentState == LeonState.Shooting;
        if (combat != null)
        {
            weaponActive |= combat.IsParryPromptVisible || combat.IsAiming || combat.IsReloading || combat.IsKnifeAttackActive
                || (combat.knifeModule != null && combat.knifeModule.Active);
        }

        bool frontGrab = leon.QTECoordinator != null && leon.QTECoordinator.IsFrontGrabActive;
        if (frontGrab || weaponActive || (weaponWheel != null && weaponWheel.IsOpen))
        {
            RevealGauge();
        }

        bool isMercenaries = GameArchitecture.GameModeLaunchContext.IsMercenariesMode;
        if (isMercenaries)
        {
            gaugeGroup.alpha = Mathf.MoveTowards(gaugeGroup.alpha, 1f, Time.unscaledDeltaTime / GaugeFadeInDuration);
            return;
        }

        if (revealUntil <= 0f)
        {
            gaugeGroup.alpha = 0f;
            return;
        }

        if (Time.unscaledTime <= revealUntil)
        {
            gaugeGroup.alpha = Mathf.MoveTowards(gaugeGroup.alpha, 1f, Time.unscaledDeltaTime / GaugeFadeInDuration);
        }
        else
        {
            gaugeGroup.alpha = Mathf.MoveTowards(gaugeGroup.alpha, 0f, Time.unscaledDeltaTime / GaugeFadeDuration);
        }
    }

    private void LateUpdate()
    {
        UpdateParryPrompt();
    }

    bool IsCombatVisualBlocked()
    {
        if (GameUIManager.HasInstance && (GameUIManager.Instance.currentState != GameUIManager.State.Gameplay || GameUIManager.Instance.IsCursorRequested))
        {
            return true;
        }

        if (InventorySceneLoader.HasInstance && (InventorySceneLoader.Instance.IsVisible || InventorySceneLoader.Instance.IsLoading))
        {
            return true;
        }

        if (StorageBoxUI.Instance != null && StorageBoxUI.Instance.IsVisible)
        {
            return true;
        }

        return false;
    }

    private void BindInventory()
    {
        InventoryManager inventory = InventoryManager.Instance;
        if (observedInventory == inventory)
        {
            return;
        }

        UnbindInventory();
        observedInventory = inventory;
        ammoCacheInitialized = false;
        if (observedInventory != null)
        {
            observedInventory.OnInventoryChanged += OnInventoryChanged;
        }
        ReadKnifeStatus(false);
    }

    private void UnbindInventory()
    {
        if (observedInventory != null)
        {
            observedInventory.OnInventoryChanged -= OnInventoryChanged;
        }
        observedInventory = null;
        observedKnife = null;
        knifeRatio = 0f;
        knifeLossUntil = 0f;
        knifeBreakUntil = 0f;
    }

    private void OnInventoryChanged()
    {
        ammoCacheInitialized = false;
        ReadKnifeStatus(isActiveAndEnabled && !IsCombatVisualBlocked());
    }

    private void ReadKnifeStatus(bool showLoss)
    {
        GridItem usable = null;
        hasBrokenKnife = false;
        if (observedInventory != null)
        {
            usable = observedInventory.GetPreferredKnife();
            hasBrokenKnife = observedInventory.GetFirstItem("broken_knife") != null;
        }

        float newRatio = 0f;
        if (usable != null)
        {
            newRatio = usable.DurabilityNormalized;
        }

        if (usable != null && usable.currentDurability == 0)
        {
            hasBrokenKnife = true;
        }

        bool justBroke = observedKnife != null && observedKnife.item != null
            && (observedKnife.item.itemId == "broken_knife" ||
                (ReferenceEquals(usable, observedKnife) && observedKnife.currentDurability == 0 && knifeRatio > 0f));
        bool lostDurability = justBroke || (usable != null && ReferenceEquals(usable, observedKnife) && newRatio < knifeRatio);
        if (showLoss && lostDurability)
        {
            knifeLossStart = newRatio;
            if (justBroke)
            {
                knifeLossStart = 0f;
                knifeBreakUntil = Time.unscaledTime + KnifeBreakDuration;
            }
            float lossEnd = Mathf.Max(knifeRatio, knifeLossStart);
            if (knifeLossUntil > Time.unscaledTime && !justBroke)
            {
                lossEnd = Mathf.Max(lossEnd, knifeLossEnd);
            }
            knifeLossEnd = lossEnd;
            knifeLossUntil = Time.unscaledTime + KnifeLossDuration;
            RevealGauge();
        }
        else if (!ReferenceEquals(usable, observedKnife))
        {
            knifeLossUntil = 0f;
        }

        observedKnife = usable;
        knifeRatio = newRatio;
    }

    void UpdateKnifeDurability()
    {
        float now = Time.unscaledTime;
        bool showingLoss = now < knifeLossUntil;
        bool showingBreak = now < knifeBreakUntil;
        bool hasUsableKnife = observedKnife != null && observedKnife.currentDurability != 0;
        bool showBroken = hasBrokenKnife && !hasUsableKnife && !showingBreak;
        bool showKnife = hasUsableKnife || showBroken || showingBreak;
        knifeTrack.enabled = !showBroken && (hasUsableKnife || showingLoss);
        knifeStatusLine.enabled = hasUsableKnife && !showingBreak;
        knifeBrokenMark.enabled = showBroken;
        UpdateKnifeBreakPulse(showingBreak, now);
        knifeStatusLine.rectTransform.sizeDelta = new Vector2(KnifeBarWidth * knifeRatio, 3f);
        knifeStatusLine.color = Color.Lerp(new Color(0.87f, 0.28f, 0.22f, 1f), new Color(0.91f, 0.94f, 0.88f, 1f), knifeRatio);

        Sprite sprite = knifeStatusSprite;
        if (sprite == null)
        {
            sprite = knifeIcon;
        }
        knifeStatusIcon.color = Color.white;
        if ((showingBreak || showBroken) && brokenKnifeStatusSprite != null)
        {
            sprite = brokenKnifeStatusSprite;
        }
        if (showBroken)
        {
            knifeStatusIcon.color = new Color(0.60f, 0.57f, 0.54f, 0.76f);
        }
        knifeStatusIcon.sprite = sprite;
        knifeStatusIcon.enabled = showKnife && sprite != null;

        knifeLoss.enabled = showingLoss;
        if (showingLoss)
        {
            knifeLoss.rectTransform.anchoredPosition = new Vector2(-76f + KnifeBarWidth * knifeLossStart, 35f);
            knifeLoss.rectTransform.sizeDelta = new Vector2(KnifeBarWidth * (knifeLossEnd - knifeLossStart), 3f);
            float remaining = Mathf.Clamp01((knifeLossUntil - now) / KnifeLossDuration);
            knifeLoss.color = new Color(1f, 0.82f, 0.48f, remaining);
        }
    }

    private void UpdateKnifeBreakPulse(bool showingBreak, float now)
    {
        float scale = 1f;
        knifeBreakGlow.enabled = showingBreak && knifeBreakGlow.sprite != null;
        if (showingBreak)
        {
            float phase = 1f - Mathf.Clamp01((knifeBreakUntil - now) / KnifeBreakDuration);
            float settle = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.24f, 1f, phase));
            scale = Mathf.Lerp(1.58f, 1f, settle);
            float glowAlpha = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.16f, 0.96f, phase));
            knifeBreakGlow.color = new Color(1f, 0.06f, 0.04f, glowAlpha);
        }

        knifeStatusIcon.rectTransform.localScale = Vector3.one * scale;
        knifeBreakGlow.rectTransform.localScale = Vector3.one * scale;
    }

    void UpdateParryPrompt()
    {
        if (parryPromptGroup == null || parryKeyImage == null || parryPromptKeyLabel == null || parryPromptActionLabel == null)
        {
            return;
        }

        if (combat == null && leon != null)
        {
            combat = leon.GetComponent<LeonCombat>();
        }

        LeonInputBridge inputBridge = parryInputBridge;
        bool canReadInput = leon != null && combat != null && !IsCombatVisualBlocked()
            && inputBridge != null && inputBridge.CanReadParryInput;
        KnifeParryPromptKind prompt = KnifeParryPromptKind.None;
        if (combat != null && combat.knifeModule != null)
        {
            bool held = canReadInput && inputBridge.IsParryInputHeld;
            prompt = combat.knifeModule.ReadParryPrompt(canReadInput, held);
        }
        else if (canReadInput && combat.IsParryPromptVisible)
        {
            prompt = KnifeParryPromptKind.Perfect;
        }

        if (shownParryPrompt == prompt)
        {
            return;
        }

        shownParryPrompt = prompt;
        bool showKey = prompt == KnifeParryPromptKind.Perfect;
        parryKeyImage.enabled = false;
        parryPromptKeyLabel.enabled = false;
        parryPromptActionLabel.enabled = prompt == KnifeParryPromptKind.PressAgain;
        if (showKey && inputBridge != null)
        {
            string binding = inputBridge.GetParryBindingDisplayName();
            bool nativeSpace = binding == "空格" && parryKeyImage.sprite != null;
            parryKeyImage.enabled = nativeSpace;
            parryPromptKeyLabel.enabled = !nativeSpace;
            parryPromptKeyLabel.text = binding;
            parryPromptKeyLabel.color = parryPromptColor;
        }

        if (prompt == KnifeParryPromptKind.None)
        {
            parryPromptGroup.alpha = 0f;
        }
        else
        {
            parryPromptGroup.alpha = 1f;
        }
    }

    void UpdateSmoothHealth()
    {
        if (healthRingValue == null)
        {
            return;
        }

        float targetHealth = leon.currentHealth;
        displayHealth = Mathf.Lerp(displayHealth, targetHealth, healthLerpSpeed * Time.unscaledDeltaTime);
        if (Mathf.Abs(displayHealth - targetHealth) < 0.1f)
        {
            displayHealth = targetHealth;
        }

        UpdateHealthFill(displayHealth, ReadHealthMaximum(), Mathf.Abs(displayHealth - targetHealth) < 0.0001f);
    }

    public void SetLaserVisible(bool v)
    {
        global::UnityEngine.RectTransform receiverValue15 = laserDot;
        global::UnityEngine.UI.Image img;
        if (!global::System.Object.ReferenceEquals(receiverValue15, null))
        {
            img = receiverValue15.GetComponent<Image>();
        }
        else
        {
            img = default;
        }

        if (img)
        {
            Color c = img.color;
            if (v)
            {
                c.a = 0.85f;
            }
            else
            {
                c.a = 0f;
            }

            img.color = c;
        }
    }

    public void DisableLegacyCrosshair()
    {
        SetLaserVisible(false);
        if (laserDot != null)
        {
            laserDot.gameObject.SetActive(false);
        }
    }

    public bool TryGetDisplayedFirearm(out WeaponType type)
    {
        type = default;
        if (weaponHandler == null)
        {
            return false;
        }

        WeaponType equipment = weaponHandler.CurrentEquipment;
        if (ProjectileBase.IsThrowable(equipment))
        {
            type = equipment;
            return true;
        }

        if (equipment != WeaponType.Knife && weaponHandler.HasWeaponInInventory(equipment)
            && weaponHandler.GetWeapon(equipment) != null)
        {
            lastFirearm = equipment;
            hasLastFirearm = true;
        }

        if (hasLastFirearm && weaponHandler.HasWeaponInInventory(lastFirearm))
        {
            type = lastFirearm;
            return true;
        }

        return false;
    }

    void RefreshAmmoText()
    {
        if (!TryGetDisplayedFirearm(out WeaponType type))
        {
            innerWeaponIcon.enabled = false;
            innerAmmoText.enabled = false;
            ammoCacheInitialized = false;
            return;
        }

        WeaponBase weapon = weaponHandler.GetWeapon(type);
        if (ProjectileBase.IsThrowable(type))
        {
            int count = weaponHandler.GetThrowableCount(type);
            if (!ammoCacheInitialized || cachedAmmoWeaponType != type)
            {
                ItemData item = weaponHandler.ReadThrowableItem(type);
                innerWeaponIcon.sprite = null;
                if (item != null)
                {
                    innerWeaponIcon.sprite = item.icon;
                }
                innerWeaponIcon.enabled = innerWeaponIcon.sprite != null;
                cachedAmmoWeaponType = type;
                cachedAmmoWeapon = null;
                cachedReserveAmmo = -1;
                ammoCacheInitialized = false;
            }
            if (!ammoCacheInitialized || cachedCurrentAmmo != count)
            {
                innerAmmoText.text = count.ToString();
                cachedCurrentAmmo = count;
            }
            innerAmmoText.enabled = true;
            ammoCacheInitialized = true;
            return;
        }
        if (weapon == null)
        {
            innerWeaponIcon.enabled = false;
            innerAmmoText.enabled = false;
            ammoCacheInitialized = false;
            return;
        }

        int magazine = weapon.currentAmmo;
        int reserve = weaponHandler.GetReserveAmmo(type);
        if (!ammoCacheInitialized || cachedAmmoWeaponType != type || cachedAmmoWeapon != weapon)
        {
            cachedAmmoSprite = GetFirearmHudSprite(type, weapon);
            innerWeaponIcon.sprite = cachedAmmoSprite;
            innerWeaponIcon.enabled = cachedAmmoSprite != null;
            cachedAmmoWeapon = weapon;
            cachedAmmoWeaponType = type;
        }

        if (!ammoCacheInitialized || cachedCurrentAmmo != magazine || cachedReserveAmmo != reserve)
        {
            innerAmmoText.text = FormatAmmo(magazine, reserve);
            cachedCurrentAmmo = magazine;
            cachedReserveAmmo = reserve;
        }
        innerAmmoText.enabled = true;
        ammoCacheInitialized = true;
    }

    private static readonly System.Collections.Generic.Dictionary<string, Sprite> hudSprites =
        new System.Collections.Generic.Dictionary<string, Sprite>();

    internal static Sprite GetNativeHudSprite(string name)
    {
        if (!hudSprites.TryGetValue(name, out Sprite sprite))
        {
            sprite = Resources.Load<Sprite>("NativeCombatHUD/" + name);
            hudSprites.Add(name, sprite);
        }
        return sprite;
    }

    internal static Sprite GetFirearmHudSprite(WeaponType type, WeaponBase weapon)
    {
        Sprite sprite = null;
        if (InventoryManager.HasInstance)
        {
            InventoryManager inventory = InventoryManager.Instance;
            if (type == WeaponType.Pistol && inventory.HasPistolLaser)
            {
                sprite = GetNativeHudSprite("SG09RLaser");
            }
            else if ((type == WeaponType.Rifle || type == WeaponType.SpringfieldM1903 || type == WeaponType.Stingray)
                && inventory.HasWeaponWithAttachedScope(type))
            {
                switch (type)
                {
                    case WeaponType.Rifle:
                        sprite = GetNativeHudSprite("CQBRScope");
                        break;
                    case WeaponType.SpringfieldM1903:
                        sprite = GetNativeHudSprite("SpringfieldM1903Scope");
                        break;
                    case WeaponType.Stingray:
                        sprite = GetNativeHudSprite("StingrayScope");
                        break;
                }
            }
            if (sprite != null)
            {
                return sprite;
            }
        }

        switch (type)
        {
            case WeaponType.Pistol:
                sprite = GetNativeHudSprite("SG09R");
                break;
            case WeaponType.Rifle:
                sprite = GetNativeHudSprite("CQBR");
                break;
            case WeaponType.Shotgun:
                sprite = GetNativeHudSprite("W870");
                break;
            case WeaponType.RiotGun:
                sprite = GetNativeHudSprite("RiotGun");
                break;
            case WeaponType.Stingray:
                sprite = GetNativeHudSprite("Stingray");
                break;
            case WeaponType.SpringfieldM1903:
                sprite = GetNativeHudSprite("SpringfieldM1903");
                break;
            case WeaponType.FragGrenade:
                sprite = GetNativeHudSprite("FragGrenade");
                break;
            case WeaponType.HeavyGrenade:
                sprite = GetNativeHudSprite("HeavyGrenade");
                break;
            case WeaponType.FlashGrenade:
                sprite = GetNativeHudSprite("FlashGrenade");
                break;
        }

        if (sprite == null && weapon != null && weapon.data != null)
        {
            sprite = weapon.data.hudIcon;
        }
        return sprite;
    }

    internal static string FormatAmmo(int magazine, int reserve)
    {
        string magazineColor = "#A5D589";
        if (magazine == 0)
        {
            magazineColor = "#EA7E6A";
        }
        return $"<color={magazineColor}>{magazine}</color><color=#B9B9AE>/{reserve}</color>";
    }

    void UpdateBloodVignette()
    {
        if (bloodVignette == null)
        {
            return;
        }

        if (hitFlashAlpha > 0f)
        {
            hitFlashAlpha = Mathf.MoveTowards(hitFlashAlpha, 0f, hitFlashFadeSpeed * Time.deltaTime);
        }

        float maxHealth = Mathf.Max(0.001f, leon.maxHealth);
        float hp = Mathf.Clamp01(leon.currentHealth / maxHealth);
        float targetAlpha;
        float comfortableMaximumAlpha = Mathf.Min(maxVignetteAlpha, 0.2f);
        if (hp >= 0.35f)
        {
            targetAlpha = 0f;
        }
        else if (hp <= 0.12f)
        {
            targetAlpha = comfortableMaximumAlpha;
        }
        else
        {
            targetAlpha = Mathf.Lerp(comfortableMaximumAlpha, 0f, (hp - 0.12f) / 0.23f);
        }

        float currentAlpha = bloodVignette.alpha;
        float desiredAlpha = Mathf.Max(targetAlpha, hitFlashAlpha);
        float nextAlpha = Mathf.Lerp(currentAlpha, desiredAlpha, Time.deltaTime * vignetteSmoothSpeed);
        if (Mathf.Abs(nextAlpha - desiredAlpha) < 0.001f)
        {
            nextAlpha = desiredAlpha;
        }

        if (hp < 0.2f)
        {
            float pulse = Mathf.Abs(Mathf.Sin(Time.time * 1.4f)) * 0.04f;
            nextAlpha = Mathf.Max(nextAlpha, Mathf.Min(0.24f, targetAlpha + pulse));
        }

        if (currentAlpha != nextAlpha)
        {
            bloodVignette.alpha = nextAlpha;
        }
    }

    private CanvasGroup sniperScopeOverlayGroup;
    private UnityEngine.UI.RawImage sniperScopeOverlayImage;
    private Texture2D sniperScopeOverlayTexture;

    private void UpdateSniperScopeOverlay()
    {
        // 全屏光学开镜视野 UI 统一由 CrosshairUI 加载 RE4R_RifleScopeOverlay 渲染，避免双层叠加。
        SetSniperScopeOverlayAlpha(0f);
    }

    private void SetSniperScopeOverlayAlpha(float alpha)
    {
        if (sniperScopeOverlayGroup == null)
        {
            return;
        }

        float clamped = Mathf.Clamp01(alpha);
        sniperScopeOverlayGroup.alpha = clamped;
        bool shouldShow = clamped > 0.005f;
        if (sniperScopeOverlayGroup.gameObject.activeSelf != shouldShow)
        {
            sniperScopeOverlayGroup.gameObject.SetActive(shouldShow);
        }
    }

    private void EnsureSniperScopeOverlay()
    {
        if (sniperScopeOverlayGroup != null)
        {
            return;
        }

        Canvas parentCanvas = GetComponentInParent<Canvas>();
        if (parentCanvas == null)
        {
            parentCanvas = FindFirstObjectByType<Canvas>();
        }

        if (parentCanvas == null)
        {
            return;
        }

        GameObject overlayGo = new GameObject("SniperScopeOverlay");
        overlayGo.transform.SetParent(parentCanvas.transform, false);
        RectTransform rect = overlayGo.AddComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        sniperScopeOverlayGroup = overlayGo.AddComponent<CanvasGroup>();
        sniperScopeOverlayGroup.blocksRaycasts = false;
        sniperScopeOverlayGroup.interactable = false;
        sniperScopeOverlayGroup.alpha = 0f;

        sniperScopeOverlayTexture = BuildSniperScopeReticleTexture(512);
        sniperScopeOverlayImage = overlayGo.AddComponent<UnityEngine.UI.RawImage>();
        sniperScopeOverlayImage.texture = sniperScopeOverlayTexture;
        sniperScopeOverlayImage.raycastTarget = false;
        overlayGo.SetActive(false);
    }

    private static Texture2D BuildSniperScopeReticleTexture(int size)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        Color32[] pixels = new Color32[size * size];
        float half = size * 0.5f;
        float radius = size * 0.41f;
        float edgeFeather = size * 0.025f;

        for (int y = 0; y < size; y++)
        {
            float dy = y - half;
            for (int x = 0; x < size; x++)
            {
                float dx = x - half;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                Color32 c = new Color32(0, 0, 0, 0);

                if (dist >= radius)
                {
                    float t = Mathf.Clamp01((dist - radius) / edgeFeather);
                    byte a = (byte)Mathf.RoundToInt(Mathf.Lerp(210f, 255f, t));
                    c = new Color32(0, 0, 0, a);
                }
                else
                {
                    bool onHoriz = Mathf.Abs(dy) <= 1.1f;
                    bool onVert = Mathf.Abs(dx) <= 1.1f;
                    bool isMilDot = (Mathf.Abs(dy) <= 3.5f && Mathf.Abs(Mathf.Abs(dx) % (size * 0.06f)) <= 1.2f && Mathf.Abs(dx) > 10f && Mathf.Abs(dx) < radius * 0.72f)
                        || (Mathf.Abs(dx) <= 3.5f && Mathf.Abs(Mathf.Abs(dy) % (size * 0.06f)) <= 1.2f && Mathf.Abs(dy) > 10f && Mathf.Abs(dy) < radius * 0.72f);

                    if (dist <= 2.2f)
                    {
                        c = new Color32(230, 45, 45, 235);
                    }
                    else if (onHoriz || onVert || isMilDot)
                    {
                        c = new Color32(10, 10, 10, 220);
                    }
                }

                pixels[y * size + x] = c;
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(false, false);
        return tex;
    }
}
