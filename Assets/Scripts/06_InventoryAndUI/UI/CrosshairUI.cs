using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 唯一准心控制器。
/// 各武器复用同一组视觉节点，仅切换数据配置；小刀使用中心单点。
/// </summary>
/// <remarks>正式准星显示入口，联合当前武器配置、瞄准状态和已提交命中反馈更新表现；初始化会停用旧准星组件以避免重复显示。</remarks>
[DefaultExecutionOrder(-80)]
public class CrosshairUI : MonoBehaviour
{
    public static CrosshairUI Instance { get; private set; }

    [Header("准心线段")]
    public RectTransform lineTop;
    public RectTransform lineBottom;
    public RectTransform lineLeft;
    public RectTransform lineRight;
    /// <summary>准心所属画布。未赋值时仅沿父级查找，找不到会输出诊断。</summary>
    [Header("画布引用")]
    [Tooltip("准心所属画布。未赋值时仅沿父级查找，找不到会输出诊断。")]
    public Canvas targetCanvas;
    public RectTransform centerDot;
    /// <summary>留空时使用当前武器数据中的准心配置。</summary>
    [Header("武器准心配置")]
    [Tooltip("留空时使用当前武器数据中的准心配置。")]
    public CrosshairConfig pistolConfig;
    /// <summary>留空时使用当前武器数据中的准心配置。</summary>
    [Tooltip("留空时使用当前武器数据中的准心配置。")]
    public CrosshairConfig rifleConfig;
    /// <summary>留空时使用当前武器数据中的准心配置。</summary>
    [Tooltip("留空时使用当前武器数据中的准心配置。")]
    public CrosshairConfig shotgunConfig;
    /// <summary>预留给未来小刀操作的单点准心配置。</summary>
    [Tooltip("预留给未来小刀操作的单点准心配置。")]
    public CrosshairConfig knifeConfig;
    [Header("显示过渡")]
    public float spreadSmoothSpeed = 12f;
    public float alphaSmoothSpeed = 14f;
    public Color fallbackColor = new Color(1f, 1f, 1f, 0.86f);
    private KnifeCombatModule knifeCombat;
    private CanvasGroup canvasGroup;
    private LeonController leon;
    /// <summary>管理当前装备与武器切换的组件。</summary>
    private LeonWeaponHandler weaponHandler;
    private CrosshairConfig currentConfig;
    [SerializeField, Min(0.15f), Tooltip("从举枪完成到稳定瞄准的收束时间。")]
    private float aimSettleTime = 1.25f;
    private float aimSettleProgress;
    private bool guardReticleActive;
    private Image centerDotImage;
    private Sprite originalCenterSprite;
    private Sprite knifeDotSprite;
    private WeaponType currentWeaponType;
    private CrosshairConfig fallbackPistolConfig;
    private CrosshairConfig fallbackRifleConfig;
    private CrosshairConfig fallbackShotgunConfig;
    private CrosshairConfig fallbackKnifeConfig;
    private WeaponBase subscribedWeapon;
    private float displayedSize;
    private float displayedAlpha;
    private float fireBloom;
    private bool initialized;
    /// <summary>视觉表现状态是否已初始化。</summary>
    private bool visualStateInitialized;
    private bool previousShowDot;
#if UNITY_EDITOR
    private UnityEngine.UI.Outline whiteboxOutline;
#endif
    private bool previousShowCross;
    private float lineUnit = 1f;
    private ShotgunArcCrosshair shotgunAmmoCrosshair;
    private UnityEngine.UI.RawImage scopeOverlay;
    private Material scopeGlass;
    private Text zoomHint;
    private Image zoomKey;
    private LeonInputBridge zoomInput;
    private Texture2D scopeOverlayTexture;
    private bool scopeOverlayTextureIsProcedural;
    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            HideOwnedVisuals();
            enabled = false;
            return;
        }

        Instance = this;
    }

    void Start()
    {
        EnsureVisuals();
        centerDotImage = centerDot.GetComponent<Image>();
        if (centerDotImage != null)
        {
            originalCenterSprite = centerDotImage.overrideSprite;
#if UNITY_EDITOR
            if (gameObject.scene.path == "Assets/Scenes/EnemyCombatWhitebox.unity")
            {
                whiteboxOutline = centerDotImage.gameObject.AddComponent<UnityEngine.UI.Outline>();
                whiteboxOutline.effectColor = new Color(0f, 0f, 0f, 0.95f);
                foreach (RectTransform line in new[] { lineTop, lineBottom, lineLeft, lineRight })
                {
                    var outline = line.gameObject.AddComponent<UnityEngine.UI.Outline>();
                    outline.effectColor = whiteboxOutline.effectColor;
                    outline.effectDistance = new Vector2(1f, -1f);
                }
            }
#endif
            knifeDotSprite = Resources.Load<Sprite>("UI/KnifeReticle");
        }
        ResolvePlayer();
        DisableCompetingCrosshairs();
        initialized = true;
        RefreshWeaponConfig(true);
        SetVisualState(false, true);
    }

    void OnDestroy()
    {
        if (scopeGlass != null)
        {
            Destroy(scopeGlass);
        }
        if (laserMount != null)
        {
            Destroy(laserMount.gameObject);
        }
        SetSubscribedWeapon(null);
        if (scopeOverlay != null)
        {
            Destroy(scopeOverlay.gameObject);
            if (scopeOverlayTextureIsProcedural && scopeOverlayTexture != null)
            {
                Destroy(scopeOverlayTexture);
            }
            scopeOverlay = null;
            scopeOverlayTexture = null;
            scopeOverlayTextureIsProcedural = false;
        }
        if (Instance == this)
        {
            Instance = null;
        }
    }

    private void OnEnable()
    {
        Camera.onPreCull += RefreshLaserBeforeRender;
    }

    void OnDisable()
    {
        Camera.onPreCull -= RefreshLaserBeforeRender;
        HideLaser();
        if (scopeOverlay != null)
        {
            HideScopeOverlay();
        }
    }

    void LateUpdate()
    {
        if (!initialized)
        {
            return;
        }

        if (leon == null || weaponHandler == null)
        {
            ResolvePlayer();
            if (leon == null || weaponHandler == null)
            {
                HideLaser();
                RecoverFireBloom();
                SetVisualState(false, false);
                SetScopeOverlay(0f);
                return;
            }
        }

        RefreshWeaponConfig(false);
        bool gameplayVisible = GameUIManager.Instance == null || GameUIManager.Instance.currentState == GameUIManager.State.Gameplay;
        bool isReloading = leon.currentState == LeonState.Reloading;
        float scopeWeight = 0f;
        bool usesSpringfieldSight = false;
        bool isSpringfieldBoltCycling = false;
        if (leon.CameraController != null && leon.CameraController.gameplayDriver != null)
        {
            RE4RThirdPersonCamera cameraDriver = leon.CameraController.gameplayDriver;
            usesSpringfieldSight = cameraDriver.IsSpringfieldSightView;
            isSpringfieldBoltCycling = cameraDriver.IsSpringfieldBoltCycling;
            if (usesSpringfieldSight && gameplayVisible)
            {
                scopeWeight = cameraDriver.ScopeOverlayWeight;
            }
        }
        SetScopeOverlay(scopeWeight);
        // visible（是否可见）：使用位置：作为 CrosshairUI.SetVisualState(bool, bool) 的参数、CrosshairUI.Update()。
        bool poseReady = leon.AnimDriver == null || leon.AnimDriver.CanShowAimReticle;
        bool guardAiming = knifeCombat != null && knifeCombat.IsGuardAiming;
        bool useKnifeDot = guardAiming || currentWeaponType == WeaponType.Knife;
        bool showWhiteboxDot = false;
#if UNITY_EDITOR
        showWhiteboxDot = whiteboxOutline != null && gameplayVisible && !usesSpringfieldSight
            && !isSpringfieldBoltCycling && leon.currentState != LeonState.QTE
            && leon.currentState != LeonState.Dead && leon.currentState != LeonState.MeleeAttacking;
        if (showWhiteboxDot && !guardAiming && !leon.IsAiming)
        {
            useKnifeDot = false;
        }
#endif
        if (guardReticleActive != useKnifeDot && centerDotImage != null)
        {
            if (useKnifeDot)
            {
                centerDotImage.overrideSprite = knifeDotSprite;
            }
            else
            {
                centerDotImage.overrideSprite = originalCenterSprite;
            }
        }
        guardReticleActive = useKnifeDot;
        bool visible = gameplayVisible && (guardAiming || leon.IsAiming && poseReady)
            && !isReloading && currentConfig != null && !usesSpringfieldSight && !isSpringfieldBoltCycling;
        if (visible)
        {
            if (aimSettleProgress == 0f)
            {
                displayedSize = currentConfig.maxSize;
            }

            aimSettleProgress = Mathf.MoveTowards(aimSettleProgress, 1f,
                Time.deltaTime / Mathf.Max(0.15f, aimSettleTime));
            UpdateSpread();
        }
        else
        {
            aimSettleProgress = 0f;
            RecoverFireBloom();
        }

        bool laserActive = UpdateLaser(visible && !guardAiming && currentWeaponType == WeaponType.Pistol);
        SetVisualState(visible && !laserActive, false, showWhiteboxDot && !laserActive);
    }

    private LineRenderer laserBeam;
    private Transform laserDot;
    private Transform laserMount;
    private Transform laserOwner;

    private void HideLaser()
    {
        if (laserBeam != null)
        {
            laserBeam.enabled = false;
        }
        if (laserDot != null)
        {
            laserDot.gameObject.SetActive(false);
        }
    }

    private bool UpdateLaser(bool aiming)
    {
        WeaponBase pistol = weaponHandler.pistol;
        bool equipped = InventoryManager.HasInstance && InventoryManager.Instance.HasPistolLaser;
        if (pistol == null || pistol.muzzlePoint == null || !equipped)
        {
            HideLaser();
            if (laserMount != null)
            {
                laserMount.gameObject.SetActive(false);
            }
            return false;
        }

        if (laserOwner != pistol.muzzlePoint)
        {
            HideLaser();
            if (laserMount != null)
            {
                Destroy(laserMount.gameObject);
            }

            GameObject prefab = Resources.Load<GameObject>("P1Equipment/PistolLaserMount");
            if (prefab == null)
            {
                return false;
            }
            laserOwner = pistol.muzzlePoint;
            laserMount = Instantiate(prefab, laserOwner, false).transform;
            // 枪口位于导入骨架下，配件预制件已经按米制作，不能再次继承导入倍率。
            Vector3 scale = laserOwner.lossyScale;
            laserMount.localScale = new Vector3(
                1f / Mathf.Max(0.0001f, Mathf.Abs(scale.x)),
                1f / Mathf.Max(0.0001f, Mathf.Abs(scale.y)),
                1f / Mathf.Max(0.0001f, Mathf.Abs(scale.z)));
            laserBeam = laserMount.GetComponentInChildren<LineRenderer>(true);
            laserDot = laserMount.Find("LaserDot");
        }

        if (laserMount == null || laserBeam == null || laserDot == null)
        {
            return false;
        }
        if (!laserMount.gameObject.activeSelf)
        {
            laserMount.gameObject.SetActive(true);
        }
        if (!aiming || !laserMount.gameObject.activeInHierarchy || leon.CameraController == null
            || leon.currentState == LeonState.Dead || leon.currentState == LeonState.QTE)
        {
            HideLaser();
            return false;
        }

        AimResolver resolver = leon.CameraController.aimResolver;
        if (resolver == null || !resolver.IsConfigured)
        {
            HideLaser();
            return false;
        }

        laserBeam.enabled = true;
        return true;
    }

    private void RefreshLaserBeforeRender(Camera camera)
    {
        if (laserBeam == null || !laserBeam.enabled || !laserBeam.gameObject.activeInHierarchy
            || laserDot == null || leon == null || leon.CameraController == null || weaponHandler == null)
        {
            return;
        }
        AimResolver resolver = leon.CameraController.aimResolver;
        WeaponBase pistol = weaponHandler.pistol;
        if (resolver == null || camera != resolver.mainCamera || pistol == null || pistol.data == null)
        {
            return;
        }
        // 以最终镜头为准，避免先于镜头更新而使用上一帧的落点。
        Vector3 start = laserBeam.transform.position;
        Vector3 end = resolver.Resolve(pistol.data.range);
        bool showDot = resolver.HasWorldHit;
        if (Physics.Linecast(start, end, out RaycastHit obstruction, resolver.aimMask, QueryTriggerInteraction.Ignore)
            && obstruction.collider.GetComponentInParent<LeonController>() == null)
        {
            end = obstruction.point;
            showDot = true;
        }

        laserBeam.SetPosition(0, start);
        laserBeam.SetPosition(1, end);
        laserDot.gameObject.SetActive(showDot);
        if (showDot)
        {
            Vector3 offset = resolver.mainCamera.transform.position - end;
            laserDot.position = end + offset.normalized * 0.008f;
            Camera view = resolver.mainCamera;
            float depth = Vector3.Dot(-offset, view.transform.forward);
            float halfHeight = depth * Mathf.Tan(view.fieldOfView * Mathf.Deg2Rad * 0.5f);
            float radius = halfHeight * 5f / Mathf.Max(1, view.pixelHeight);
            laserDot.localScale = Vector3.one * Mathf.Clamp(radius, 0.0005f, 0.08f);
        }
    }

    private void SetScopeOverlay(float weight)
    {
        if (weight <= 0.001f || targetCanvas == null)
        {
            if (scopeOverlay != null)
            {
                HideScopeOverlay();
            }
            return;
        }

        if (scopeOverlay == null)
        {
            var node = new GameObject("春田瞄准镜视野", typeof(RectTransform), typeof(UnityEngine.UI.RawImage));
            node.transform.SetParent(targetCanvas.transform, false);
            node.transform.SetAsFirstSibling();
            scopeOverlay = node.GetComponent<UnityEngine.UI.RawImage>();
            scopeOverlay.raycastTarget = false;
            scopeOverlay.rectTransform.anchorMin = Vector2.zero;
            scopeOverlay.rectTransform.anchorMax = Vector2.one;
            scopeOverlay.rectTransform.offsetMin = Vector2.zero;
            scopeOverlay.rectTransform.offsetMax = Vector2.zero;
            Texture2D authoredOverlay = Resources.Load<Texture2D>("UI/RE4R_RifleScopeOverlay");
            if (authoredOverlay != null)
            {
                scopeOverlayTexture = authoredOverlay;
                scopeOverlayTextureIsProcedural = false;
            }
            else
            {
                scopeOverlayTexture = BuildScopeOverlayTexture();
                scopeOverlayTextureIsProcedural = true;
            }
            scopeOverlay.texture = scopeOverlayTexture;
        }

        Vector2 size = scopeOverlay.rectTransform.rect.size;
        if (!scopeOverlayTextureIsProcedural && scopeOverlayTexture != null && scopeOverlayTexture.height > 0 && size.y > 1f)
        {
            float texAspect = (float)scopeOverlayTexture.width / scopeOverlayTexture.height;
            float screenAspect = size.x / size.y;
            float uvWidth = screenAspect / texAspect;
            scopeOverlay.uvRect = new Rect((1f - uvWidth) * 0.5f, 0f, uvWidth, 1f);
        }
        else
        {
            float diameter = Mathf.Max(1f, Mathf.Min(size.x, size.y));
            Vector2 scale = size / diameter;
            scopeOverlay.uvRect = new Rect((1f - scale.x) * 0.5f, (1f - scale.y) * 0.5f, scale.x, scale.y);
        }
        scopeOverlay.color = new Color(1f, 1f, 1f, weight);
        scopeOverlay.enabled = true;
        UpdateZoomHint(weight);
    }

    private void HideScopeOverlay()
    {
        scopeOverlay.enabled = false;
        if (zoomHint != null)
        {
            zoomHint.gameObject.SetActive(false);
        }
    }

    private void UpdateZoomHint(float weight)
    {
        if (zoomHint == null)
        {
            zoomHint = new GameObject("倍率提示", typeof(RectTransform), typeof(Text), typeof(Shadow)).GetComponent<Text>();
            RectTransform rect = zoomHint.rectTransform;
            rect.SetParent(scopeOverlay.transform, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.055f);
            rect.sizeDelta = new Vector2(320f, 44f);
            zoomHint.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            zoomHint.fontSize = 25;
            zoomHint.alignment = TextAnchor.MiddleCenter;
            zoomHint.raycastTarget = false;
            zoomKey = new GameObject("倍率按键", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            zoomKey.rectTransform.SetParent(rect, false);
            zoomKey.rectTransform.sizeDelta = new Vector2(54f, 34f);
            zoomKey.rectTransform.anchoredPosition = new Vector2(-32f, 0f);
            zoomKey.preserveAspect = true;
            zoomKey.raycastTarget = false;
            zoomKey.sprite = Resources.Load<Sprite>("NativeInteractionArt/Key_Alt");
            Shader shader = Resources.Load<Shader>("P1Equipment/ScopeGlass");
            if (shader != null && shader.isSupported)
            {
                scopeGlass = new Material(shader);
            }
        }
        Material activeGlass = null;
        if (weight < 0.95f || leon == null || leon.CameraController == null)
        {
            zoomHint.gameObject.SetActive(false);
            scopeOverlay.material = null;
            return;
        }
        var driver = leon.CameraController.gameplayDriver;
        if (driver == null)
        {
            zoomHint.gameObject.SetActive(false);
            scopeOverlay.material = null;
            return;
        }
        if (scopeGlass != null)
        {
            float housing = 0f;
            if (driver.HasScopeHousing)
            {
                housing = 1f;
            }
            scopeGlass.SetFloat("_Housing", housing);
            scopeGlass.SetFloat("_Blur", driver.ScopeGlassBlur);
            scopeGlass.SetFloat("_Aspect", scopeOverlay.rectTransform.rect.width / Mathf.Max(1f, scopeOverlay.rectTransform.rect.height));
            activeGlass = scopeGlass;
        }
        scopeOverlay.material = activeGlass;
        if (zoomInput == null && !leon.TryGetComponent(out zoomInput))
        {
            zoomHint.gameObject.SetActive(false);
            scopeOverlay.material = null;
            return;
        }
        string path = zoomInput.ReadPromptBinding("FreeLook", true);
        bool alt = zoomKey.sprite != null && string.Equals(path, "<Keyboard>/leftAlt", System.StringComparison.OrdinalIgnoreCase);
        zoomKey.enabled = alt;
        string label = "1×";
        if (driver.ScopeMagnification == 2)
        {
            label = "2×";
        }
        if (alt)
        {
            zoomHint.text = "       " + label;
        }
        else
        {
            zoomHint.text = zoomInput.ReadPromptBinding("FreeLook") + "   " + label;
        }
        zoomHint.rectTransform.localScale = Vector3.one * (scopeOverlay.rectTransform.rect.height / 1080f);
        zoomHint.gameObject.SetActive(true);
    }

    private static Texture2D BuildScopeOverlayTexture()
    {
        const int size = 512;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        texture.name = "春田瞄准镜遮罩";
        texture.wrapMode = TextureWrapMode.Clamp;
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float horizontal = Mathf.Abs((x + 0.5f) / size - 0.5f);
                float vertical = Mathf.Abs((y + 0.5f) / size - 0.5f);
                float radius = Mathf.Sqrt(horizontal * horizontal + vertical * vertical);
                float alpha = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.435f, 0.474f, radius));
                bool fineReticle = Mathf.Min(horizontal, vertical) <= 0.002f && radius < 0.38f;
                bool outerPost = Mathf.Min(horizontal, vertical) <= 0.006f && radius > 0.24f && radius < 0.447f;
                if (fineReticle || outerPost)
                {
                    alpha = Mathf.Max(alpha, 0.9f);
                }
                pixels[y * size + x] = new Color32(4, 6, 6, (byte)Mathf.RoundToInt(alpha * 255f));
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return texture;
    }

    void ResolvePlayer()
    {
        knifeCombat = null;
        leon = LeonController.Instance;
        if (leon == null)
        {
            GameObject player = GameObject.FindGameObjectWithTag("Player");
            if (player != null)
            {
                leon = player.GetComponent<LeonController>();
            }
        }

        if (leon != null)
        {
            weaponHandler = leon.GetComponent<LeonWeaponHandler>();
            knifeCombat = leon.GetComponent<KnifeCombatModule>();
        }
    }

    void RefreshWeaponConfig(bool force)
    {
        if (leon == null || weaponHandler == null)
        {
            return;
        }

        if (!force && currentWeaponType == leon.currentWeapon && currentConfig != null)
        {
            return;
        }

        currentWeaponType = leon.currentWeapon;
        aimSettleProgress = 0f;
        WeaponBase weapon = weaponHandler.GetWeapon(currentWeaponType);
        SetSubscribedWeapon(weapon);
        bool weaponDataMatches = weapon != null && weapon.data != null && weapon.data.weaponType == currentWeaponType;
        CrosshairConfig weaponConfig;
        if (weaponDataMatches)
        {
            weaponConfig = weapon.data.crosshairConfig;
        }
        else
        {
            weaponConfig = null;
        }

        CrosshairConfig inspectorConfig = GetInspectorConfig(currentWeaponType);
        if (weaponConfig != null && currentWeaponType is (WeaponType.RiotGun or WeaponType.Stingray))
        {
            currentConfig = weaponConfig;
        }
        else if (inspectorConfig != null)
        {
            currentConfig = inspectorConfig;
        }
        else
        {
            if (weaponConfig != null)
            {
                currentConfig = weaponConfig;
            }
            else
            {
                currentConfig = GetFallbackConfig(currentWeaponType);
            }
        }

        if (currentConfig != null)
        {
            displayedSize = currentConfig.maxSize;
        }
        else
        {
            displayedSize = 0f;
        }

        fireBloom = 0f;
        ApplyStyle();
    }

    void SetSubscribedWeapon(WeaponBase weapon)
    {
        if (subscribedWeapon == weapon)
        {
            return;
        }

        if (subscribedWeapon != null)
        {
            subscribedWeapon.OnFired -= HandleWeaponFired;
        }

        subscribedWeapon = weapon;
        if (subscribedWeapon != null)
        {
            subscribedWeapon.OnFired += HandleWeaponFired;
        }
    }

    void HandleWeaponFired()
    {
        if (currentWeaponType == WeaponType.Shotgun || currentConfig == null || currentConfig.crosshairType == CrosshairType.Dot || currentConfig.crosshairType == CrosshairType.None)
        {
            return;
        }

        fireBloom = Mathf.Clamp01(fireBloom + Mathf.Clamp01(currentConfig.fireBloomAmount));
        float curveValue;
        if (currentConfig.spreadCurve != null)
        {
            curveValue = currentConfig.spreadCurve.Evaluate(fireBloom);
        }
        else
        {
            curveValue = fireBloom;
        }

        float shotSize = Mathf.Lerp(currentConfig.minSize, currentConfig.maxSize, curveValue);
        // 开火帧立即张开，收缩仍由每帧平滑处理。
        displayedSize = Mathf.Max(displayedSize, shotSize);
    }

    CrosshairConfig GetInspectorConfig(WeaponType weaponType)
    {
        switch (weaponType)
        {
            case WeaponType.Pistol:
                return pistolConfig;
            case WeaponType.Rifle:
            case WeaponType.Stingray:
            case WeaponType.SpringfieldM1903:
                return rifleConfig;
            case WeaponType.RiotGun:
            case WeaponType.Shotgun:
                return shotgunConfig;
            case WeaponType.Knife:
                return knifeConfig;
            default:
                return null;
        }
    }

    CrosshairConfig GetFallbackConfig(WeaponType weaponType)
    {
        switch (weaponType)
        {
            case WeaponType.Pistol:
                if (fallbackPistolConfig == null)
                {
                    fallbackPistolConfig = CreateFallbackConfig("手枪后备准心", CrosshairType.Cross, 2f, 15f, 12f, true);
                    fallbackPistolConfig.thickness = 4f;
                    fallbackPistolConfig.dynamicSpreadSpeed = 36f;
                    fallbackPistolConfig.lineSprite = Resources.Load<Sprite>("UI/SG09RReticle");
                }

                return fallbackPistolConfig;
            case WeaponType.Rifle:
            case WeaponType.Stingray:
            case WeaponType.SpringfieldM1903:
                if (fallbackRifleConfig == null)
                {
                    fallbackRifleConfig = CreateFallbackConfig("步枪后备准心", CrosshairType.Cross, 9f, 54f, 7f, true);
                }

                return fallbackRifleConfig;
            case WeaponType.RiotGun:
            case WeaponType.Shotgun:
                if (fallbackShotgunConfig == null)
                {
                    fallbackShotgunConfig = CreateFallbackConfig("霰弹枪后备准心", CrosshairType.Circle, 136f, 158f, 0f, true);
                }

                return fallbackShotgunConfig;
            case WeaponType.Knife:
                if (fallbackKnifeConfig == null)
                {
                    fallbackKnifeConfig = CreateFallbackConfig("小刀后备准心", CrosshairType.Dot, 4f, 4f, 0f, false);
                }

                return fallbackKnifeConfig;
            default:
                return null;
        }
    }

    CrosshairConfig CreateFallbackConfig(string configName, CrosshairType type, float minSize, float maxSize, float lineLength, bool dynamicSpread)
    {
        CrosshairConfig config = ScriptableObject.CreateInstance<CrosshairConfig>();
        config.name = configName;
        config.hideFlags = HideFlags.HideAndDontSave;
        config.crosshairType = type;
        config.minSize = minSize;
        config.maxSize = maxSize;
        if (type == CrosshairType.Dot)
        {
            config.thickness = minSize;
        }

        config.lineLength = lineLength;
        config.showInAim = true;
        config.showInHipFire = false;
        config.showInReload = false;
        config.dynamicSpread = dynamicSpread;
        global::CrosshairConfig assignmentReceiver6 = config;
        if (maxSize > 40f)
        {
            assignmentReceiver6.dynamicSpreadSpeed = 15f;
        }
        else
        {
            assignmentReceiver6.dynamicSpreadSpeed = 12f;
        }

        return config;
    }

    void UpdateSpread()
    {
        if (guardReticleActive)
        {
            if (centerDot != null)
            {
                centerDot.sizeDelta = Vector2.one * 9f;
            }
            return;
        }
        if (currentConfig == null || weaponHandler == null)
        {
            return;
        }

        if ((currentWeaponType == WeaponType.Shotgun || currentWeaponType == WeaponType.RiotGun))
        {
            if (shotgunAmmoCrosshair != null)
            {
                float scale = ReadCanvasUnit(shotgunAmmoCrosshair.transform.parent);
                if (currentWeaponType == WeaponType.RiotGun)
                {
                    float ratio = currentConfig.maxSize / Mathf.Max(1f, currentConfig.minSize);
                    scale *= Mathf.Lerp(1f, ratio, fireBloom);
                    RecoverFireBloom();
                }
                shotgunAmmoCrosshair.SetLayoutScale(scale);
            }
            return;
        }

        WeaponBase weapon = weaponHandler.GetWeapon(currentWeaponType);
        float weaponSpread;
        if (weapon != null)
        {
            weaponSpread = weapon.GetSpreadNormalized();
        }
        else
        {
            weaponSpread = 0f;
        }

        float moveSpread;
        if (leon != null)
        {
            moveSpread = Mathf.Clamp01(leon.MoveInput.magnitude * 0.7f);
        }
        else
        {
            moveSpread = 0f;
        }

        // normalized（归一化）：保存 Mathf.Max(float, float) 的返回结果，供当前步骤使用。使用位置：作为 AnimationCurve.Evaluate(float) 的参数、CrosshairUI.UpdateSpread()。
        float focusSpread = 1f - Mathf.SmoothStep(0f, 1f, aimSettleProgress);
        if (currentConfig.lineSprite != null)
        {
            // 原作先缓慢收拢，最后一小段快速合到聚焦间距。
            float finish = Mathf.InverseLerp(.88f, 1f, aimSettleProgress);
            focusSpread = 1f - .4f * aimSettleProgress * aimSettleProgress - .6f * Mathf.SmoothStep(0f, 1f, finish);
            if (!Mathf.Approximately(lineUnit, ReadLineUnit())) ApplyStyle();
        }
        float normalized = Mathf.Max(Mathf.Max(weaponSpread, moveSpread), Mathf.Max(fireBloom, focusSpread));
        float curveValue;
        if (currentConfig.spreadCurve != null)
        {
            curveValue = currentConfig.spreadCurve.Evaluate(normalized);
        }
        else
        {
            curveValue = normalized;
        }

        float targetSize = Mathf.Lerp(currentConfig.minSize, currentConfig.maxSize, curveValue);
        float speed;
        if (currentConfig.dynamicSpread)
        {
            speed = Mathf.Max(0.01f, currentConfig.dynamicSpreadSpeed);
        }
        else
        {
            speed = spreadSmoothSpeed;
        }

        displayedSize = Mathf.Lerp(displayedSize, targetSize, 1f - Mathf.Exp(-Time.deltaTime * speed));
        fireBloom = Mathf.MoveTowards(fireBloom, 0f, Mathf.Max(0.01f, currentConfig.fireBloomRecoverySpeed) * Time.deltaTime);
        if (currentConfig.crosshairType == CrosshairType.Dot)
        {
            if (centerDot != null)
            {
                centerDot.sizeDelta = Vector2.one * Mathf.Max(2f, displayedSize);
            }

            return;
        }

        float lineLength = currentConfig.lineLength;
        float gap = (displayedSize + lineLength * 0.5f) * lineUnit;
#if UNITY_EDITOR
        if (whiteboxOutline != null)
        {
            // 留出中心点和描边的空间，同时保留原有的动态扩散量。
            gap += 5f / Mathf.Max(0.01f, lineTop.parent.lossyScale.x);
        }
#endif
        SetPosition(lineTop, 0f, gap);
        SetPosition(lineBottom, 0f, -gap);
        SetPosition(lineLeft, -gap, 0f);
        SetPosition(lineRight, gap, 0f);
    }

    void RecoverFireBloom()
    {
        if (currentConfig == null)
        {
            fireBloom = 0f;
            return;
        }

        fireBloom = Mathf.MoveTowards(fireBloom, 0f, Mathf.Max(0.01f, currentConfig.fireBloomRecoverySpeed) * Time.deltaTime);
    }

    void ApplyStyle()
    {
        if (currentConfig == null)
        {
            return;
        }

        // thickness（厚度）：保存 Mathf.Max(float, float) 的返回结果，供当前步骤使用。使用位置：作为 CrosshairUI.SetSize(RectTransform, float, float) 的参数。
        lineUnit = ReadLineUnit();
#if UNITY_EDITOR
        if (whiteboxOutline != null)
        {
            lineUnit = Mathf.Max(lineUnit, 0.5f / Mathf.Max(0.01f, lineTop.lossyScale.x));
        }
#endif
        float thickness = Mathf.Max(1f, currentConfig.thickness) * lineUnit;
        float length = Mathf.Max(2f, currentConfig.lineLength) * lineUnit;
        SetSize(lineTop, thickness, length);
        SetSize(lineBottom, thickness, length);
        SetSize(lineLeft, length, thickness);
        SetSize(lineRight, length, thickness);
        if (centerDot != null)
        {
            centerDot.sizeDelta = Vector2.one * Mathf.Max(2f, currentConfig.minSize);
        }
    }

    void SetVisualState(bool visible, bool immediate, bool showWhiteboxDot = false)
    {
        CrosshairType type;
        if (currentConfig != null)
        {
            type = currentConfig.crosshairType;
        }
        else
        {
            type = CrosshairType.None;
        }

        bool showShotgunAmmo = visible && !guardReticleActive && (currentWeaponType == WeaponType.Shotgun || currentWeaponType == WeaponType.RiotGun);
        bool showDot = visible && !showShotgunAmmo && (guardReticleActive || type == CrosshairType.Dot);
        bool showCross = visible && !guardReticleActive && !showShotgunAmmo && type == CrosshairType.Cross;
#if UNITY_EDITOR
        // 白盒常驻中心参考点，武器扩散线和霰弹弧仍由正式瞄准状态控制。
        if (showWhiteboxDot && !showShotgunAmmo && !guardReticleActive)
        {
            float pixelsPerUnit = Mathf.Max(0.01f, centerDot.lossyScale.x);
            centerDot.sizeDelta = Vector2.one * (4f / pixelsPerUnit);
            whiteboxOutline.effectDistance = new Vector2(1f, -1f) / pixelsPerUnit;
            showDot = true;
            visible = true;
        }
#endif
        if (shotgunAmmoCrosshair != null)
        {
            shotgunAmmoCrosshair.enabled = showShotgunAmmo;
        }

        float targetAlpha;
        if (visible)
        {
            targetAlpha = 1f;
        }
        else
        {
            targetAlpha = 0f;
        }

        if (immediate)
        {
            displayedAlpha = targetAlpha;
        }
        else
        {
            displayedAlpha = Mathf.Lerp(displayedAlpha, targetAlpha, Time.deltaTime * alphaSmoothSpeed);
        }

        if (Mathf.Abs(displayedAlpha - targetAlpha) < 0.001f)
        {
            displayedAlpha = targetAlpha;
        }

        bool alphaReachedTarget = displayedAlpha == targetAlpha;
        if (canvasGroup != null && canvasGroup.alpha != displayedAlpha && (alphaReachedTarget || Mathf.Abs(canvasGroup.alpha - displayedAlpha) > 0.001f))
        {
            canvasGroup.alpha = displayedAlpha;
        }

        bool visualStateChanged = !visualStateInitialized || previousShowDot != showDot || previousShowCross != showCross;
        if (visualStateChanged)
        {
            SetGraphicEnabled(centerDot, showDot);
            SetGraphicEnabled(lineTop, showCross);
            SetGraphicEnabled(lineBottom, showCross);
            SetGraphicEnabled(lineLeft, showCross);
            SetGraphicEnabled(lineRight, showCross);
            previousShowDot = showDot;
            previousShowCross = showCross;
            visualStateInitialized = true;
        }

        // 隐藏后只保留透明度和后坐扩散收敛，避免继续写入图形颜色。
        if (!visible)
        {
            return;
        }

        Color color;
        if (guardReticleActive)
        {
            color = Color.white;
        }
        else if (currentConfig != null)
        {
            color = currentConfig.baseColor;
        }
        else
        {
            color = fallbackColor;
        }

        if (shotgunAmmoCrosshair != null)
        {
            shotgunAmmoCrosshair.color = color;
        }

        color.a *= displayedAlpha;
        SetColor(centerDot, color);
        SetColor(lineTop, color);
        SetColor(lineBottom, color);
        SetColor(lineLeft, color);
        SetColor(lineRight, color);
    }

    void EnsureVisuals()
    {
        if (targetCanvas == null)
        {
            targetCanvas = GetComponentInParent<Canvas>();
        }

        if (targetCanvas == null)
        {
            Debug.LogError("[准心界面] 未设置所属画布引用，且父级没有画布；已停止创建准心视觉节点。", this);
            return;
        }

        Transform visualParent = targetCanvas.transform;
        Transform panel = transform.Find("统一准心显示");
        if (panel == null && visualParent != transform)
        {
            panel = visualParent.Find("统一准心显示");
        }

        if (panel == null)
        {
            GameObject panelObject = new GameObject("统一准心显示", typeof(RectTransform), typeof(CanvasGroup));
            panelObject.transform.SetParent(visualParent, false);
            panel = panelObject.transform;
            RectTransform panelRect = panelObject.GetComponent<RectTransform>();
            panelRect.anchorMin = Vector2.zero;
            panelRect.anchorMax = Vector2.one;
            panelRect.offsetMin = Vector2.zero;
            panelRect.offsetMax = Vector2.zero;
        }
        else if (panel.parent != visualParent && !visualParent.IsChildOf(panel))
        {
            panel.SetParent(visualParent, false);
        }

        canvasGroup = panel.GetComponent<CanvasGroup>();
        if (canvasGroup == null)
        {
            canvasGroup = panel.gameObject.AddComponent<CanvasGroup>();
        }

        canvasGroup.interactable = false;
        canvasGroup.blocksRaycasts = false;
        if (lineTop == null)
        {
            lineTop = CreatePart(panel, "上");
        }

        if (lineBottom == null)
        {
            lineBottom = CreatePart(panel, "下");
        }

        if (lineLeft == null)
        {
            lineLeft = CreatePart(panel, "左");
        }

        if (lineRight == null)
        {
            lineRight = CreatePart(panel, "右");
        }

        if (centerDot == null)
        {
            centerDot = CreatePart(panel, "中心点");
        }

        Transform arcNode = panel.Find("霰弹枪弧线");
        if (arcNode == null)
        {
            GameObject node = new GameObject("霰弹枪弧线", typeof(RectTransform), typeof(CanvasRenderer), typeof(ShotgunArcCrosshair));
            node.transform.SetParent(panel, false);
            arcNode = node.transform;
        }

        shotgunAmmoCrosshair = arcNode.GetComponent<ShotgunArcCrosshair>();
        shotgunAmmoCrosshair.rectTransform.anchorMin = shotgunAmmoCrosshair.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        shotgunAmmoCrosshair.sprite = Resources.Load<Sprite>("UI/W870Reticle");
        shotgunAmmoCrosshair.raycastTarget = false;
        shotgunAmmoCrosshair.enabled = false;
        foreach (RectTransform lineSegment in new[]
        {
            lineTop,
            lineBottom,
            lineLeft,
            lineRight
        }

        )
        {
            if (!lineSegment.TryGetComponent(out Shadow /* 投影。 */ projection))
            {
                projection = lineSegment.gameObject.AddComponent<Shadow>();
            }

            projection.effectColor = new Color(0f, 0f, 0f, 0.48f);
            projection.effectDistance = new Vector2(0.6f, -0.6f);
        }
    }

    RectTransform CreatePart(Transform parent, string partName)
    {
        GameObject part = new GameObject(partName, typeof(RectTransform), typeof(Image));
        part.transform.SetParent(parent, false);
        RectTransform rect = part.GetComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        Image image = part.GetComponent<Image>();
        image.raycastTarget = false;
        image.color = fallbackColor;
        return rect;
    }

    void DisableCompetingCrosshairs()
    {
        CrosshairUI[] allControllers = FindObjectsByType<CrosshairUI>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < allControllers.Length; i++)
        {
            CrosshairUI other = allControllers[i];
            if (other == this)
            {
                continue;
            }

            other.HideOwnedVisuals();
            other.enabled = false;
        }

        CrosshairPresenterValue[] oldCrosshairs = FindObjectsByType<CrosshairPresenterValue>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < oldCrosshairs.Length; i++)
        {
            CrosshairPresenterValue oldCrosshair = oldCrosshairs[i];
            if (oldCrosshair == null)
            {
                continue;
            }

            oldCrosshair.enabled = false;
            HideLegacyPart(oldCrosshair.Top);
            HideLegacyPart(oldCrosshair.Bottom);
            HideLegacyPart(oldCrosshair.Left);
            HideLegacyPart(oldCrosshair.Right);
            HideLegacyPart(oldCrosshair.Center);
        }

        CrosshairPresenter[] presenters = FindObjectsByType<CrosshairPresenter>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < presenters.Length; i++)
        {
            CrosshairPresenter presenter = presenters[i];
            if (presenter == null)
            {
                continue;
            }

            presenter.enabled = false;
            CrossRenderer[] crossRenderers = presenter.GetComponentsInChildren<CrossRenderer>(true);
            DotRenderer[] dotRenderers = presenter.GetComponentsInChildren<DotRenderer>(true);
            CircleRenderer[] circleRenderers = presenter.GetComponentsInChildren<CircleRenderer>(true);
            for (int j = 0; j < crossRenderers.Length; j++)
            {
                crossRenderers[j].gameObject.SetActive(false);
            }

            for (int j = 0; j < dotRenderers.Length; j++)
            {
                dotRenderers[j].gameObject.SetActive(false);
            }

            for (int j = 0; j < circleRenderers.Length; j++)
            {
                circleRenderers[j].gameObject.SetActive(false);
            }
        }

        if (CombatHUD.Instance != null)
        {
            CombatHUD.Instance.DisableLegacyCrosshair();
        }
    }

    void HideLegacyPart(RectTransform part)
    {
        if (part == null || IsOwnedPart(part))
        {
            return;
        }

        Image image = part.GetComponent<Image>();
        if (image != null)
        {
            image.enabled = false;
        }
    }

    bool IsOwnedPart(RectTransform part)
    {
        return part == lineTop || part == lineBottom || part == lineLeft || part == lineRight || part == centerDot;
    }

    void HideOwnedVisuals()
    {
        if (shotgunAmmoCrosshair != null)
        {
            shotgunAmmoCrosshair.enabled = false;
        }

        SetGraphicEnabled(lineTop, false);
        SetGraphicEnabled(lineBottom, false);
        SetGraphicEnabled(lineLeft, false);
        SetGraphicEnabled(lineRight, false);
        SetGraphicEnabled(centerDot, false);
    }

    void SetPosition(RectTransform rect, float x, float y)
    {
        if (rect != null)
        {
            rect.anchoredPosition = new Vector2(x, y);
        }
    }

    float ReadLineUnit()
    {
        if (currentConfig.lineSprite == null) return 1f;
        return ReadCanvasUnit(lineTop != null ? lineTop.parent : transform);
    }

    float ReadCanvasUnit(Transform parent)
    {
        if (targetCanvas == null) return 1f;
        var canvas = targetCanvas.rootCanvas;
        float panelScale = canvas.transform.InverseTransformVector(parent.TransformVector(Vector3.up)).magnitude;
        return canvas.pixelRect.height / (1080f * Mathf.Max(.001f, canvas.scaleFactor * panelScale));
    }

    void SetSize(RectTransform rect, float width, float height)
    {
        if (rect == null) return;
        rect.sizeDelta = new Vector2(width, height);
        if (!rect.TryGetComponent<Image>(out var image)) return;
        var sprite = currentConfig.lineSprite;
        image.overrideSprite = sprite;
        image.type = sprite != null ? Image.Type.Sliced : Image.Type.Simple;
        if (rect.TryGetComponent<Shadow>(out var shadow)) shadow.enabled = sprite == null;
        // 原图块的十个边缘纹素在 1080p 占一个像素。
        image.pixelsPerUnitMultiplier = sprite != null && targetCanvas != null
            ? 10f * targetCanvas.rootCanvas.referencePixelsPerUnit / (sprite.pixelsPerUnit * Mathf.Max(.001f, lineUnit))
            : 1f;
    }

    void SetGraphicEnabled(RectTransform rect, bool value)
    {
        Image image;
        if (rect != null)
        {
            image = rect.GetComponent<Image>();
        }
        else
        {
            image = null;
        }

        if (image != null && image.enabled != value)
        {
            image.enabled = value;
        }
    }

    void SetColor(RectTransform rect, Color color)
    {
        Image image;
        if (rect != null)
        {
            image = rect.GetComponent<Image>();
        }
        else
        {
            image = null;
        }

        if (image != null && image.color != color)
        {
            image.color = color;
        }
    }
}
