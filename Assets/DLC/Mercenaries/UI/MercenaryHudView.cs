using UnityEngine;
using UnityEngine.UI;

namespace DlcMercenaries
{
    /// <summary>
    /// RE4R 佣兵模式 1:1 局内 HUD（归属 DLC.Mercenaries，只读 MercenaryRulesModel 快照，严禁修改 Time.timeScale）：
    /// 顶部弧形栏（左：村民头像+杀敌数；中：秒表+MM:SS.cc；右：分数+星标；下方：奖励倍率）+
    /// 右上角连杀与白色衰减条 + 左侧大号时间球加时提示 + 中下方菱形武器徽标/双黄钻狂攻槽/[Ctrl] 激活提示。
    /// </summary>
    public sealed class MercenaryHudView : MonoBehaviour
    {
        private readonly MercenaryUiAtlasCache atlasCache = new MercenaryUiAtlasCache();

        private Canvas parentCanvas;
        private UnityEngine.UI.Image topBarImage;
        private Material frostedArcMaterial;

        private UnityEngine.UI.Text killCountText;
        private UnityEngine.UI.Text timerMainText;
        private UnityEngine.UI.Text timerCentiText;
        private UnityEngine.UI.Text scoreText;

        private GameObject bonusMultiplierRoot;
        private UnityEngine.UI.Text bonusMultiplierText;

        private GameObject scoreBonusRoot;
        private UnityEngine.UI.Text scoreBonusText;
        private float scoreBonusTimer;

        private GameObject comboRoot;
        private UnityEngine.UI.Text comboNumberText;
        private UnityEngine.UI.Image comboBarFill;

        private GameObject centerKillPopupRoot;
        private UnityEngine.UI.Text centerKillTimeText;
        private UnityEngine.UI.Text centerKillPointsText;
        private float centerKillPopupTimer;

        private GameObject timeOrbPopupRoot;
        private UnityEngine.UI.Text timeOrbValueText;
        private float timeOrbPopupTimer;

        private GameObject eliteWarningRoot;
        private UnityEngine.UI.Text eliteWarningTitle;
        private UnityEngine.UI.Text eliteWarningSub;
        private float eliteWarningTimer;

        private GameObject startBannerRoot;
        private UnityEngine.UI.Image startBannerLine;
        private UnityEngine.UI.Text startBannerText;
        private UnityEngine.UI.Outline startBannerOutline;
        private float startBannerTimer;
        private float startBannerDuration;

        private UnityEngine.UI.Image largeDiamondImage;
        private Sprite largeDiamondDarkSprite;
        private Sprite largeDiamondGoldSprite;
        private UnityEngine.UI.Image mayhemBurstStarImage;
        private UnityEngine.UI.Image mayhemBurstRingImage;
        private float mayhemBurstTimer;
        private float mayhemChargePulseTimer;

        private UnityEngine.UI.Image stock0Image;
        private UnityEngine.UI.Image stock1Image;
        private Sprite smallDiamondDarkSprite;
        private Sprite smallDiamondGoldSprite;
        private int lastKnownStocks;
        private float stockPopTimer;

        private UnityEngine.UI.Image mayhemBarFill;
        private GameObject mayhemActivatePromptRoot;
        private UnityEngine.UI.Text mayhemActivatePromptText;

        private UnityEngine.UI.Image transitionCurtain;

        private GameObject interactPromptRoot;
        private RectTransform interactPromptRect;
        private static Sprite downArrowSpriteCache;

        public static MercenaryHudView CreateOverlay()
        {
            GameObject canvasObj = new GameObject("佣兵模式HUD画布");
            Canvas canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 15000;

            CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            MercenaryHudView view = canvasObj.AddComponent<MercenaryHudView>();
            view.parentCanvas = canvas;
            view.BuildUi(canvasObj.transform);
            return view;
        }

        private void OnDestroy()
        {
            if (frostedArcMaterial != null)
            {
                Destroy(frostedArcMaterial);
                frostedArcMaterial = null;
            }

            atlasCache.Dispose();
        }

        public void ShowMatchStartBanner()
        {
            if (startBannerRoot == null)
            {
                return;
            }

            if (startBannerLine != null)
            {
                startBannerLine.gameObject.SetActive(true);
                startBannerLine.color = new Color(1f, 0.98f, 0.92f, 0.85f);
            }

            startBannerText.text = "开  始";
            startBannerText.color = new Color(0.06f, 0.06f, 0.06f, 1f);
            if (startBannerOutline != null)
            {
                startBannerOutline.effectColor = new Color(1f, 1f, 1f, 0.96f);
            }

            startBannerRoot.SetActive(true);
            startBannerDuration = 1.65f;
            startBannerTimer = startBannerDuration;
        }

        public void ShowAllEnemiesClearedBanner()
        {
            ShowFinishBanner("敌人已全灭");
        }

        public void ShowFinishBanner(string text)
        {
            if (startBannerRoot == null)
            {
                return;
            }

            if (startBannerLine != null)
            {
                startBannerLine.gameObject.SetActive(true);
                startBannerLine.color = new Color(1f, 0.98f, 0.94f, 0.82f);
            }

            startBannerText.text = text;
            startBannerText.color = new Color(0.06f, 0.06f, 0.06f, 1f);
            if (startBannerOutline != null)
            {
                startBannerOutline.effectColor = new Color(1f, 1f, 1f, 0.96f);
            }

            startBannerRoot.SetActive(true);
            startBannerDuration = 2.2f;
            startBannerTimer = startBannerDuration;
        }

        public void ShowEliteWarning(string title, string subtitle)
        {
            if (eliteWarningRoot == null)
            {
                return;
            }

            if (eliteWarningTitle != null)
            {
                eliteWarningTitle.text = title;
            }

            if (eliteWarningSub != null)
            {
                eliteWarningSub.text = subtitle;
            }

            eliteWarningRoot.SetActive(true);
            eliteWarningTimer = 3.2f;
        }

        public void ShowScoreBonusLine(string label, int points, Color textColor)
        {
            if (scoreBonusRoot == null || scoreBonusText == null)
            {
                return;
            }

            if (points > 0)
            {
                scoreBonusText.text = label + "  +" + points.ToString("N0");
            }
            else
            {
                scoreBonusText.text = label;
            }

            scoreBonusText.color = textColor;
            scoreBonusRoot.SetActive(true);
            scoreBonusTimer = 2.4f;
        }

        public void TriggerMayhemActivationEffect()
        {
            mayhemBurstTimer = 0.65f;
            if (mayhemBurstStarImage != null)
            {
                mayhemBurstStarImage.gameObject.SetActive(true);
            }

            if (mayhemBurstRingImage != null)
            {
                mayhemBurstRingImage.gameObject.SetActive(true);
            }
        }

        public void SetTransitionCurtainAlpha(float alpha)
        {
            if (transitionCurtain == null)
            {
                return;
            }

            float clamped = Mathf.Clamp01(alpha);
            if (clamped <= 0.001f)
            {
                transitionCurtain.color = new Color(0f, 0f, 0f, 0f);
                if (transitionCurtain.gameObject.activeSelf)
                {
                    transitionCurtain.gameObject.SetActive(false);
                }
            }
            else
            {
                if (!transitionCurtain.gameObject.activeSelf)
                {
                    transitionCurtain.gameObject.SetActive(true);
                }

                transitionCurtain.color = new Color(0f, 0f, 0f, clamped);
            }
        }

        public void PulseMayhemChargeGain()
        {
            mayhemChargePulseTimer = 0.28f;
        }

        public void ShowKillRewardPopup(float addedSeconds, int awardedPoints)
        {
            ShowKillRewardPopup(addedSeconds, awardedPoints, MercenaryKillMethod.Standard, false, false);
        }

        public void ShowKillRewardPopup(
            float addedSeconds,
            int awardedPoints,
            MercenaryKillMethod killMethod,
            bool mayhemActive,
            bool isElite)
        {
            if (centerKillPopupRoot == null)
            {
                return;
            }

            string methodTag = string.Empty;
            if (isElite)
            {
                methodTag = "精英击杀";
            }
            else if (killMethod == MercenaryKillMethod.MeleeOrExecution)
            {
                methodTag = "体术击杀";
            }
            else if (killMethod == MercenaryKillMethod.KnifeParry)
            {
                methodTag = "小刀处决";
            }
            else if (killMethod == MercenaryKillMethod.Headshot)
            {
                methodTag = "爆头击杀";
            }
            else if (killMethod == MercenaryKillMethod.ExplosiveOrFlash)
            {
                methodTag = "爆炸击杀";
            }
            else if (mayhemActive)
            {
                methodTag = "狂攻击杀";
            }

            if (addedSeconds > 0f)
            {
                if (!string.IsNullOrEmpty(methodTag))
                {
                    centerKillTimeText.text = methodTag + "  +" + addedSeconds.ToString("0.00") + " 秒";
                }
                else
                {
                    centerKillTimeText.text = "+" + addedSeconds.ToString("0.00") + " 秒";
                }

                centerKillTimeText.color = new Color(0.32f, 0.90f, 0.42f, 1f);
                centerKillTimeText.gameObject.SetActive(true);
            }
            else if (!string.IsNullOrEmpty(methodTag))
            {
                centerKillTimeText.text = methodTag;
                centerKillTimeText.color = new Color(0.96f, 0.96f, 0.92f, 1f);
                centerKillTimeText.gameObject.SetActive(true);
            }
            else
            {
                centerKillTimeText.gameObject.SetActive(false);
            }

            centerKillPointsText.text = awardedPoints.ToString("N0");
            centerKillPopupRoot.SetActive(true);
            centerKillPopupTimer = 1.15f;
        }

        public void ShowTimeOrbBonus(float addedSeconds)
        {
            if (timeOrbPopupRoot != null)
            {
                timeOrbValueText.text = "+" + addedSeconds.ToString("0.00") + " 秒";
                timeOrbPopupRoot.SetActive(true);
                timeOrbPopupTimer = 2.0f;
            }
        }

        public void ShowMayhemOrbFlash()
        {
            stockPopTimer = 0.45f;
        }

        public void SetOrbInteractPromptVisible(bool visible)
        {
            if (interactPromptRoot != null && interactPromptRoot.activeSelf != visible)
            {
                interactPromptRoot.SetActive(visible);
            }
        }

        public void UpdateOrbInteractPrompt(bool visible, Vector3 worldPos, Camera worldCamera)
        {
            if (interactPromptRoot == null || interactPromptRect == null)
            {
                return;
            }

            if (!visible || worldCamera == null)
            {
                if (interactPromptRoot.activeSelf)
                {
                    interactPromptRoot.SetActive(false);
                }

                return;
            }

            Vector3 screenPos = worldCamera.WorldToScreenPoint(worldPos);
            if (screenPos.z <= 0.1f)
            {
                if (interactPromptRoot.activeSelf)
                {
                    interactPromptRoot.SetActive(false);
                }

                return;
            }

            float clampedX = Mathf.Clamp(screenPos.x, 48f, Screen.width - 48f);
            float clampedY = Mathf.Clamp(screenPos.y, 48f, Screen.height - 48f);
            Vector2 localPoint;
            RectTransform parentRt = interactPromptRect.parent as RectTransform;
            if (parentRt != null && RectTransformUtility.ScreenPointToLocalPointInRectangle(
                parentRt,
                new Vector2(clampedX, clampedY),
                null,
                out localPoint))
            {
                interactPromptRect.anchoredPosition = localPoint;
            }

            if (!interactPromptRoot.activeSelf)
            {
                interactPromptRoot.SetActive(true);
            }
        }

        public void ShowBonusPopup(string text, Color color)
        {
            if (centerKillPopupRoot == null)
            {
                return;
            }

            centerKillTimeText.text = text;
            centerKillTimeText.color = color;
            centerKillTimeText.gameObject.SetActive(true);
            centerKillPointsText.text = string.Empty;
            centerKillPopupRoot.SetActive(true);
            centerKillPopupTimer = 1.35f;
        }

        public void RenderSnapshot(MercenaryRulesModel model, float unscaledDeltaTime)
        {
            if (model == null)
            {
                return;
            }

            int totalSeconds = Mathf.FloorToInt(model.RemainingSeconds);
            int minutes = totalSeconds / 60;
            int seconds = totalSeconds % 60;
            int centiseconds = Mathf.Clamp(Mathf.FloorToInt((model.RemainingSeconds - totalSeconds) * 100f), 0, 99);

            timerMainText.text = string.Format("{0:00}:{1:00}", minutes, seconds);
            timerCentiText.text = string.Format(".{0:00}", centiseconds);

            Color timerColor;
            if (model.RemainingSeconds <= 15f)
            {
                timerColor = new Color(1f, 0.28f, 0.24f, 1f);
            }
            else
            {
                timerColor = new Color(0.96f, 0.96f, 0.94f, 1f);
            }

            timerMainText.color = timerColor;
            timerCentiText.color = timerColor;

            killCountText.text = model.TotalKills.ToString();
            scoreText.text = model.Score.ToString("N0");

            float mult = model.ActiveBonusMultiplier;
            if (mult > 1.01f)
            {
                bonusMultiplierRoot.SetActive(true);
                bonusMultiplierText.text = "奖励倍率  ×" + mult.ToString("0.0");
            }
            else
            {
                bonusMultiplierRoot.SetActive(false);
            }

            if (model.ComboCount > 0)
            {
                comboRoot.SetActive(true);
                comboNumberText.text = model.ComboCount.ToString();
                comboBarFill.fillAmount = model.ComboTimerNormalized;
            }
            else
            {
                comboRoot.SetActive(false);
            }

            int currentStocks = model.MayhemStockCount;
            if (currentStocks > lastKnownStocks)
            {
                stockPopTimer = 0.45f;
            }
            lastKnownStocks = currentStocks;

            if (stock0Image != null)
            {
                stock0Image.gameObject.SetActive(!model.IsMayhemActive);
                if (!model.IsMayhemActive)
                {
                    if (currentStocks >= 1)
                    {
                        stock0Image.sprite = smallDiamondGoldSprite;
                        stock0Image.color = Color.white;
                    }
                    else
                    {
                        stock0Image.sprite = smallDiamondDarkSprite;
                        stock0Image.color = new Color(0.85f, 0.85f, 0.85f, 0.88f);
                    }
                }
            }

            if (stock1Image != null)
            {
                stock1Image.gameObject.SetActive(!model.IsMayhemActive);
                if (!model.IsMayhemActive)
                {
                    if (currentStocks >= 2)
                    {
                        stock1Image.sprite = smallDiamondGoldSprite;
                        stock1Image.color = Color.white;
                    }
                    else
                    {
                        stock1Image.sprite = smallDiamondDarkSprite;
                        stock1Image.color = new Color(0.85f, 0.85f, 0.85f, 0.88f);
                    }
                }
            }

            if (stockPopTimer > 0f)
            {
                stockPopTimer -= unscaledDeltaTime;
                float scaleBoost = 1f + Mathf.Clamp01(stockPopTimer / 0.45f) * 0.35f;
                if (stock0Image != null && currentStocks == 1)
                {
                    stock0Image.rectTransform.localScale = new Vector3(scaleBoost, scaleBoost, 1f);
                }

                if (stock1Image != null && currentStocks >= 2)
                {
                    stock1Image.rectTransform.localScale = new Vector3(scaleBoost, scaleBoost, 1f);
                }
            }
            else
            {
                if (stock0Image != null)
                {
                    stock0Image.rectTransform.localScale = Vector3.one;
                }

                if (stock1Image != null)
                {
                    stock1Image.rectTransform.localScale = Vector3.one;
                }
            }

            if (model.IsMayhemActive)
            {
                largeDiamondImage.sprite = largeDiamondGoldSprite;
                mayhemBarFill.fillAmount = model.MayhemActiveNormalized;
                mayhemBarFill.color = new Color(1f, 0.90f, 0.38f, 1f);
                mayhemActivatePromptRoot.SetActive(false);
            }
            else
            {
                largeDiamondImage.sprite = largeDiamondDarkSprite;
                mayhemBarFill.fillAmount = model.MayhemBarProgress;
                if (currentStocks >= MercenaryRulesModel.MaxMayhemStocks)
                {
                    mayhemBarFill.fillAmount = 1f;
                    mayhemBarFill.color = new Color(0.98f, 0.85f, 0.32f, 1f);
                }
                else if (mayhemChargePulseTimer > 0f)
                {
                    mayhemBarFill.color = new Color(1f, 0.96f, 0.72f, 1f);
                }
                else
                {
                    mayhemBarFill.color = new Color(0.88f, 0.86f, 0.78f, 0.96f);
                }

                if (model.CanActivateMayhem)
                {
                    mayhemActivatePromptRoot.SetActive(true);
                    mayhemActivatePromptText.text = "激活狂攻状态";
                    mayhemActivatePromptText.color = new Color(0.96f, 0.95f, 0.90f, 1f);
                }
                else
                {
                    mayhemActivatePromptRoot.SetActive(false);
                }
            }

            UpdateTimers(unscaledDeltaTime, model.IsMayhemActive);
        }

        private void UpdateTimers(float dt, bool isMayhemActive)
        {
            if (mayhemChargePulseTimer > 0f)
            {
                mayhemChargePulseTimer -= dt;
                if (mayhemChargePulseTimer < 0f)
                {
                    mayhemChargePulseTimer = 0f;
                }
            }

            if (startBannerTimer > 0f)
            {
                startBannerTimer -= dt;
                float fadeStart = 0.45f;
                float alpha = Mathf.Clamp01(startBannerTimer / fadeStart);
                if (startBannerLine != null)
                {
                    startBannerLine.color = new Color(1f, 0.98f, 0.92f, 0.82f * alpha);
                }

                Color textColor = startBannerText.color;
                startBannerText.color = new Color(textColor.r, textColor.g, textColor.b, alpha);
                if (startBannerOutline != null)
                {
                    Color oc = startBannerOutline.effectColor;
                    startBannerOutline.effectColor = new Color(oc.r, oc.g, oc.b, 0.95f * alpha);
                }

                if (startBannerTimer <= 0f)
                {
                    startBannerRoot.SetActive(false);
                }
            }

            if (eliteWarningTimer > 0f)
            {
                eliteWarningTimer -= dt;
                if (eliteWarningTimer <= 0f && eliteWarningRoot != null)
                {
                    eliteWarningRoot.SetActive(false);
                }
            }

            if (scoreBonusTimer > 0f)
            {
                scoreBonusTimer -= dt;
                if (scoreBonusTimer <= 0f && scoreBonusRoot != null)
                {
                    scoreBonusRoot.SetActive(false);
                }
            }

            if (mayhemBurstTimer > 0f)
            {
                mayhemBurstTimer -= dt;
                float progress = 1f - Mathf.Clamp01(mayhemBurstTimer / 0.65f);
                float alpha = 1f - progress;
                if (mayhemBurstStarImage != null)
                {
                    float starScale = Mathf.Lerp(0.5f, 2.25f, progress);
                    mayhemBurstStarImage.rectTransform.localScale = new Vector3(starScale, starScale, 1f);
                    mayhemBurstStarImage.rectTransform.Rotate(0f, 0f, 90f * dt);
                    mayhemBurstStarImage.color = new Color(1f, 0.90f, 0.45f, alpha);
                }

                if (mayhemBurstRingImage != null)
                {
                    float ringScale = Mathf.Lerp(0.6f, 2.65f, progress);
                    mayhemBurstRingImage.rectTransform.localScale = new Vector3(ringScale, ringScale, 1f);
                    mayhemBurstRingImage.color = new Color(0.88f, 0.92f, 1f, alpha * 0.85f);
                }

                if (mayhemBurstTimer <= 0f)
                {
                    if (mayhemBurstStarImage != null)
                    {
                        mayhemBurstStarImage.gameObject.SetActive(false);
                    }

                    if (mayhemBurstRingImage != null)
                    {
                        mayhemBurstRingImage.gameObject.SetActive(false);
                    }
                }
            }

            if (centerKillPopupTimer > 0f)
            {
                centerKillPopupTimer -= dt;
                if (centerKillPopupTimer <= 0f)
                {
                    centerKillPopupRoot.SetActive(false);
                    centerKillTimeText.color = new Color(0.32f, 0.90f, 0.42f, 1f);
                }
            }

            if (timeOrbPopupTimer > 0f)
            {
                timeOrbPopupTimer -= dt;
                if (timeOrbPopupTimer <= 0f)
                {
                    timeOrbPopupRoot.SetActive(false);
                }
            }
        }

        private void BuildUi(Transform parent)
        {
            Font cnFont = atlasCache.ResolveChineseFont();
            Font numFont = atlasCache.ResolveNumericFont();

            Sprite villagerSp = atlasCache.GetSubSprite("mc_ui2700_iam", "Hud_KillVillager");
            Sprite stopwatchSp = atlasCache.GetSubSprite("mc_ui2700_iam", "Hud_Stopwatch");
            Sprite starSp = atlasCache.GetSubSprite("mc_ui2700_iam", "Hud_ScoreStar");
            largeDiamondDarkSprite = atlasCache.GetSubSprite("mc_ui2700_iam", "Hud_DiamondLargeDark");
            largeDiamondGoldSprite = atlasCache.GetSubSprite("mc_ui2700_iam", "Hud_DiamondLargeGold");
            smallDiamondDarkSprite = atlasCache.GetSubSprite("mc_ui2700_iam", "Hud_DiamondSmallDark");
            smallDiamondGoldSprite = atlasCache.GetSubSprite("mc_ui2700_iam", "Hud_DiamondSmallGold");

            // 顶部圆弧磨玻璃主数据托盘（Hud_TopArcFull + UI/MercenaryFrostedArc 着色器）
            Sprite topArcSprite = atlasCache.GetSingleSprite("Hud_TopArcFull");
            GameObject topBarObj = new GameObject("顶部主数据托盘", typeof(RectTransform));
            topBarObj.transform.SetParent(parent, false);
            RectTransform topBarRt = topBarObj.GetComponent<RectTransform>();
            topBarRt.anchorMin = new Vector2(0.135f, 0.855f);
            topBarRt.anchorMax = new Vector2(0.865f, 1.0f);
            topBarRt.offsetMin = Vector2.zero;
            topBarRt.offsetMax = Vector2.zero;
            topBarImage = topBarObj.AddComponent<UnityEngine.UI.Image>();
            topBarImage.raycastTarget = false;
            if (topArcSprite != null)
            {
                topBarImage.sprite = topArcSprite;
                topBarImage.color = Color.white;
                Shader frostedShader = Shader.Find("UI/MercenaryFrostedArc");
                if (frostedShader != null)
                {
                    frostedArcMaterial = new Material(frostedShader);
                    topBarImage.material = frostedArcMaterial;
                }
            }
            else
            {
                topBarImage.color = new Color(0.05f, 0.05f, 0.05f, 0.56f);
            }

            // 左侧：村民头像 + 杀敌数字
            CreateSpriteIcon("击杀村民图标", topBarObj.transform, villagerSp, new Vector2(0.165f, 0.24f), new Vector2(0.228f, 0.84f), Color.white);
            killCountText = CreateText("击杀总数", topBarObj.transform, numFont, "0", 30, TextAnchor.MiddleLeft,
                new Vector2(0.232f, 0.22f), new Vector2(0.320f, 0.82f), new Color(0.95f, 0.95f, 0.93f, 1f));

            // 中央：秒表 + MM:SS.cc
            CreateSpriteIcon("顶部秒表图标", topBarObj.transform, stopwatchSp, new Vector2(0.372f, 0.30f), new Vector2(0.414f, 0.74f), Color.white);
            timerMainText = CreateText("倒计时主段", topBarObj.transform, numFont, "02:00", 54, TextAnchor.MiddleRight,
                new Vector2(0.414f, 0.14f), new Vector2(0.556f, 0.92f), Color.white);
            timerCentiText = CreateText("倒计时百分秒", topBarObj.transform, numFont, ".00", 32, TextAnchor.LowerLeft,
                new Vector2(0.558f, 0.24f), new Vector2(0.630f, 0.74f), Color.white);

            // 右侧：分数 + 五角星
            scoreText = CreateText("总分数值", topBarObj.transform, numFont, "0", 32, TextAnchor.MiddleRight,
                new Vector2(0.665f, 0.22f), new Vector2(0.805f, 0.82f), Color.white);
            CreateSpriteIcon("分数星标", topBarObj.transform, starSp, new Vector2(0.810f, 0.30f), new Vector2(0.848f, 0.74f), Color.white);

            // 分数下方金色加分条（如精英敌人击杀奖励 +8,000）
            scoreBonusRoot = new GameObject("分数额外奖励提示", typeof(RectTransform));
            scoreBonusRoot.transform.SetParent(parent, false);
            RectTransform scoreBonusRt = scoreBonusRoot.GetComponent<RectTransform>();
            scoreBonusRt.anchorMin = new Vector2(0.68f, 0.815f);
            scoreBonusRt.anchorMax = new Vector2(0.93f, 0.858f);
            scoreBonusRt.offsetMin = Vector2.zero;
            scoreBonusRt.offsetMax = Vector2.zero;
            scoreBonusText = CreateText("额外奖励文案", scoreBonusRoot.transform, cnFont, "精英敌人击杀奖励  +8,000", 20,
                TextAnchor.MiddleRight, Vector2.zero, Vector2.one, new Color(1f, 0.86f, 0.32f, 1f));
            UnityEngine.UI.Outline scoreBonusOutline = scoreBonusText.gameObject.AddComponent<UnityEngine.UI.Outline>();
            scoreBonusOutline.effectColor = new Color(0f, 0f, 0f, 0.90f);
            scoreBonusOutline.effectDistance = new Vector2(1.2f, -1.2f);
            scoreBonusRoot.SetActive(false);

            // 顶栏下方金色奖励倍率
            bonusMultiplierRoot = new GameObject("奖励倍率节点", typeof(RectTransform));
            bonusMultiplierRoot.transform.SetParent(parent, false);
            RectTransform multRt = bonusMultiplierRoot.GetComponent<RectTransform>();
            multRt.anchorMin = new Vector2(0.41f, 0.835f);
            multRt.anchorMax = new Vector2(0.59f, 0.872f);
            multRt.offsetMin = Vector2.zero;
            multRt.offsetMax = Vector2.zero;
            CreateSpriteIcon("倍率秒表", bonusMultiplierRoot.transform, stopwatchSp, new Vector2(0.10f, 0.12f), new Vector2(0.22f, 0.88f),
                new Color(0.96f, 0.80f, 0.28f, 1f));
            bonusMultiplierText = CreateText("倍率文案", bonusMultiplierRoot.transform, cnFont, "奖励倍率  ×1.1", 21,
                TextAnchor.MiddleLeft, new Vector2(0.24f, 0f), new Vector2(0.98f, 1f), new Color(0.98f, 0.84f, 0.34f, 1f));
            bonusMultiplierRoot.SetActive(false);

            // 右上角连杀计数 + 白色衰减条
            Sprite whiteBarSprite = GetOrCreateWhiteFillSprite();
            comboRoot = new GameObject("连杀显示节点", typeof(RectTransform));
            comboRoot.transform.SetParent(parent, false);
            RectTransform comboRt = comboRoot.GetComponent<RectTransform>();
            comboRt.anchorMin = new Vector2(0.755f, 0.790f);
            comboRt.anchorMax = new Vector2(0.910f, 0.885f);
            comboRt.offsetMin = Vector2.zero;
            comboRt.offsetMax = Vector2.zero;

            UnityEngine.UI.Text comboTitle = CreateText("连杀标题", comboRoot.transform, cnFont, "连杀", 22, TextAnchor.LowerRight,
                new Vector2(0.02f, 0.18f), new Vector2(0.46f, 0.85f), new Color(0.96f, 0.95f, 0.92f, 0.96f));
            UnityEngine.UI.Outline comboTitleOutline = comboTitle.gameObject.AddComponent<UnityEngine.UI.Outline>();
            comboTitleOutline.effectColor = new Color(0f, 0f, 0f, 0.92f);
            comboTitleOutline.effectDistance = new Vector2(1.5f, -1.5f);

            comboNumberText = CreateText("连杀数字", comboRoot.transform, numFont, "1", 46, TextAnchor.LowerLeft,
                new Vector2(0.54f, 0.14f), new Vector2(0.98f, 1.0f), Color.white);
            UnityEngine.UI.Outline comboNumOutline = comboNumberText.gameObject.AddComponent<UnityEngine.UI.Outline>();
            comboNumOutline.effectColor = new Color(0f, 0f, 0f, 0.92f);
            comboNumOutline.effectDistance = new Vector2(1.8f, -1.8f);

            GameObject comboTrack = CreateRectPanel("连杀条底轨", comboRoot.transform, new Vector2(0.05f, 0.02f), new Vector2(0.98f, 0.08f),
                new Color(1f, 1f, 1f, 0.22f));
            GameObject comboFillObj = CreateRectPanel("连杀条填充", comboTrack.transform, Vector2.zero, Vector2.one, Color.white);
            comboBarFill = comboFillObj.GetComponent<UnityEngine.UI.Image>();
            comboBarFill.sprite = whiteBarSprite;
            comboBarFill.type = UnityEngine.UI.Image.Type.Filled;
            comboBarFill.fillMethod = UnityEngine.UI.Image.FillMethod.Horizontal;
            comboBarFill.fillOrigin = 0;
            comboRoot.SetActive(false);

            // 准星上方击杀加分飘字
            centerKillPopupRoot = new GameObject("击杀回执飘字", typeof(RectTransform));
            centerKillPopupRoot.transform.SetParent(parent, false);
            RectTransform killPopRt = centerKillPopupRoot.GetComponent<RectTransform>();
            killPopRt.anchorMin = new Vector2(0.42f, 0.68f);
            killPopRt.anchorMax = new Vector2(0.58f, 0.78f);
            killPopRt.offsetMin = Vector2.zero;
            killPopRt.offsetMax = Vector2.zero;
            centerKillTimeText = CreateText("加时", centerKillPopupRoot.transform, cnFont, "+4.00 秒", 24,
                TextAnchor.MiddleCenter, new Vector2(0f, 0.45f), new Vector2(1f, 1f), new Color(0.32f, 0.90f, 0.42f, 1f));
            centerKillPointsText = CreateText("加分", centerKillPopupRoot.transform, numFont, "500", 24,
                TextAnchor.MiddleCenter, new Vector2(0f, 0f), new Vector2(1f, 0.48f), Color.white);
            centerKillPopupRoot.SetActive(false);

            // 左侧大号绿球加时显示（如 +30.00 秒）
            timeOrbPopupRoot = new GameObject("绿球加时提示", typeof(RectTransform));
            timeOrbPopupRoot.transform.SetParent(parent, false);
            RectTransform orbPopRt = timeOrbPopupRoot.GetComponent<RectTransform>();
            orbPopRt.anchorMin = new Vector2(0.045f, 0.725f);
            orbPopRt.anchorMax = new Vector2(0.305f, 0.825f);
            orbPopRt.offsetMin = Vector2.zero;
            orbPopRt.offsetMax = Vector2.zero;
            CreateSpriteIcon("绿球秒表", timeOrbPopupRoot.transform, stopwatchSp, new Vector2(0f, 0.14f), new Vector2(0.16f, 0.86f),
                new Color(0.32f, 0.92f, 0.44f, 1f));
            timeOrbValueText = CreateText("绿球加时数值", timeOrbPopupRoot.transform, numFont, "+30.00 秒", 46,
                TextAnchor.MiddleLeft, new Vector2(0.18f, 0.05f), new Vector2(1f, 0.95f), new Color(0.32f, 0.92f, 0.44f, 1f));
            timeOrbPopupRoot.SetActive(false);

            // 精英强敌（电锯村民）出场警示条
            eliteWarningRoot = CreateRectPanel("强敌警告条", parent, new Vector2(0.045f, 0.61f), new Vector2(0.305f, 0.70f),
                new Color(0.06f, 0.04f, 0.04f, 0.72f));
            Sprite warningDiamond = atlasCache.GetSubSprite("mc_ui2764_iam", "Elite_WarningDiamond");
            Sprite eliteAvatar = atlasCache.GetSubSprite("mc_ui2764_iam", "Elite_DrSalvador");
            if (warningDiamond != null)
            {
                CreateSpriteIcon("强敌菱形警示", eliteWarningRoot.transform, warningDiamond, new Vector2(0.02f, 0.08f), new Vector2(0.22f, 0.92f), Color.white);
            }

            if (eliteAvatar != null)
            {
                CreateSpriteIcon("电锯强敌头像", eliteWarningRoot.transform, eliteAvatar, new Vector2(0.045f, 0.14f), new Vector2(0.195f, 0.86f), Color.white);
            }

            eliteWarningTitle = CreateText("强敌名称", eliteWarningRoot.transform, cnFont, "电锯村民", 24, TextAnchor.LowerLeft,
                new Vector2(0.24f, 0.45f), new Vector2(0.98f, 0.95f), new Color(1f, 0.84f, 0.28f, 1f));
            eliteWarningSub = CreateText("警告副文案", eliteWarningRoot.transform, cnFont, "WARNING — 强敌来袭", 17, TextAnchor.UpperLeft,
                new Vector2(0.24f, 0.05f), new Vector2(0.98f, 0.48f), new Color(0.96f, 0.95f, 0.92f, 0.95f));
            eliteWarningRoot.SetActive(false);

            // 开局 / 收尾中心横幅（深色字体 + 亮白边缘辉光 + 细白横线）
            startBannerRoot = new GameObject("开局开始横幅", typeof(RectTransform));
            startBannerRoot.transform.SetParent(parent, false);
            RectTransform bannerRt = startBannerRoot.GetComponent<RectTransform>();
            bannerRt.anchorMin = new Vector2(0.06f, 0.42f);
            bannerRt.anchorMax = new Vector2(0.94f, 0.56f);
            bannerRt.offsetMin = Vector2.zero;
            bannerRt.offsetMax = Vector2.zero;
            GameObject lineObj = CreateRectPanel("横幅扫光带", startBannerRoot.transform, new Vector2(0f, 0.47f), new Vector2(1f, 0.51f),
                new Color(1f, 0.98f, 0.92f, 0.82f));
            startBannerLine = lineObj.GetComponent<UnityEngine.UI.Image>();
            startBannerText = CreateText("开始二字", startBannerRoot.transform, cnFont, "开  始", 58, TextAnchor.MiddleCenter,
                Vector2.zero, Vector2.one, new Color(0.06f, 0.06f, 0.06f, 1f));
            startBannerOutline = startBannerText.gameObject.AddComponent<UnityEngine.UI.Outline>();
            startBannerOutline.effectColor = new Color(1f, 1f, 1f, 0.96f);
            startBannerOutline.effectDistance = new Vector2(2.4f, -2.4f);
            startBannerRoot.SetActive(false);

            // 下方狂攻状态槽（左 45° 菱形里昂手枪徽标 + 双黄钻储备槽 + 金辉进度条 + 激活爆发光效）
            GameObject mayhemRoot = new GameObject("狂攻状态槽区", typeof(RectTransform));
            mayhemRoot.transform.SetParent(parent, false);
            RectTransform mRt = mayhemRoot.GetComponent<RectTransform>();
            mRt.anchorMin = new Vector2(0.335f, 0.105f);
            mRt.anchorMax = new Vector2(0.620f, 0.215f);
            mRt.offsetMin = Vector2.zero;
            mRt.offsetMax = Vector2.zero;

            GameObject bigDiamondObj = new GameObject("武器狂攻菱形徽标", typeof(RectTransform));
            bigDiamondObj.transform.SetParent(mayhemRoot.transform, false);
            RectTransform bdRt = bigDiamondObj.GetComponent<RectTransform>();
            bdRt.anchorMin = new Vector2(0f, 0.14f);
            bdRt.anchorMax = new Vector2(0f, 0.14f);
            bdRt.pivot = new Vector2(0f, 0f);
            bdRt.anchoredPosition = Vector2.zero;
            bdRt.sizeDelta = new Vector2(82f, 82f);
            largeDiamondImage = bigDiamondObj.AddComponent<UnityEngine.UI.Image>();
            largeDiamondImage.sprite = largeDiamondDarkSprite;
            largeDiamondImage.preserveAspect = true;
            largeDiamondImage.raycastTarget = false;

            Sprite leonGunSprite = atlasCache.GetSubSprite("mc_ui2770_01_iam", "MayhemIcon_Leon");
            if (leonGunSprite != null)
            {
                CreateSpriteIcon("菱形内徽标", bigDiamondObj.transform, leonGunSprite, new Vector2(0.14f, 0.14f), new Vector2(0.86f, 0.86f), Color.white);
            }
            else
            {
                Sprite wingIcon = atlasCache.GetSubSprite("mc_ui2700_iam", "Hud_MayhemWing");
                CreateSpriteIcon("菱形内徽标", bigDiamondObj.transform, wingIcon, new Vector2(0.24f, 0.24f), new Vector2(0.76f, 0.76f),
                    new Color(0.92f, 0.90f, 0.85f, 0.90f));
            }

            Sprite burstStarSp = atlasCache.GetSubSprite("mc_ui2770_03_iam", "MayhemBurst_GoldStar");
            if (burstStarSp != null)
            {
                GameObject starBurstObj = new GameObject("狂攻星芒爆发", typeof(RectTransform));
                starBurstObj.transform.SetParent(bigDiamondObj.transform, false);
                RectTransform sbRt = starBurstObj.GetComponent<RectTransform>();
                sbRt.anchorMin = new Vector2(-0.55f, -0.55f);
                sbRt.anchorMax = new Vector2(1.55f, 1.55f);
                sbRt.offsetMin = Vector2.zero;
                sbRt.offsetMax = Vector2.zero;
                mayhemBurstStarImage = starBurstObj.AddComponent<UnityEngine.UI.Image>();
                mayhemBurstStarImage.sprite = burstStarSp;
                mayhemBurstStarImage.preserveAspect = true;
                mayhemBurstStarImage.raycastTarget = false;
                starBurstObj.SetActive(false);
            }

            Sprite burstRingSp = atlasCache.GetSubSprite("mc_ui2770_03_iam", "MayhemBurst_WhiteRing");
            if (burstRingSp != null)
            {
                GameObject ringBurstObj = new GameObject("狂攻白环扩散", typeof(RectTransform));
                ringBurstObj.transform.SetParent(bigDiamondObj.transform, false);
                RectTransform rbRt = ringBurstObj.GetComponent<RectTransform>();
                rbRt.anchorMin = new Vector2(-0.45f, -0.45f);
                rbRt.anchorMax = new Vector2(1.45f, 1.45f);
                rbRt.offsetMin = Vector2.zero;
                rbRt.offsetMax = Vector2.zero;
                mayhemBurstRingImage = ringBurstObj.AddComponent<UnityEngine.UI.Image>();
                mayhemBurstRingImage.sprite = burstRingSp;
                mayhemBurstRingImage.preserveAspect = true;
                mayhemBurstRingImage.raycastTarget = false;
                ringBurstObj.SetActive(false);
            }

            // 两个小黄钻储备槽
            stock0Image = CreateDiamondStock("黄钻槽_0", mayhemRoot.transform, smallDiamondDarkSprite, new Vector2(114f, 68f));
            stock1Image = CreateDiamondStock("黄钻槽_1", mayhemRoot.transform, smallDiamondDarkSprite, new Vector2(154f, 68f));

            // 狂攻充能条（优先使用原版金色辉光条 MayhemBar_GoldGlow）
            GameObject barBg = CreateRectPanel("狂攻充能底槽", mayhemRoot.transform, new Vector2(0.19f, 0.34f), new Vector2(0.98f, 0.42f),
                new Color(0.08f, 0.08f, 0.09f, 0.82f));
            RectTransform barBgRt = barBg.GetComponent<RectTransform>();
            barBgRt.offsetMin = Vector2.zero;
            barBgRt.offsetMax = Vector2.zero;
            GameObject barFillObj = CreateRectPanel("狂攻充能填充", mayhemRoot.transform, new Vector2(0.185f, 0.30f), new Vector2(0.985f, 0.46f),
                new Color(0.88f, 0.86f, 0.78f, 0.96f));
            mayhemBarFill = barFillObj.GetComponent<UnityEngine.UI.Image>();
            Sprite mayhemGlowBar = atlasCache.GetSubSprite("mc_ui2770_03_iam", "MayhemBar_GoldGlow");
            if (mayhemGlowBar != null)
            {
                mayhemBarFill.sprite = mayhemGlowBar;
            }
            else
            {
                mayhemBarFill.sprite = whiteBarSprite;
            }

            mayhemBarFill.type = UnityEngine.UI.Image.Type.Filled;
            mayhemBarFill.fillMethod = UnityEngine.UI.Image.FillMethod.Horizontal;
            mayhemBarFill.fillOrigin = 0;
            mayhemBarFill.fillAmount = 0f;

            mayhemActivatePromptRoot = new GameObject("激活狂攻提示", typeof(RectTransform));
            mayhemActivatePromptRoot.transform.SetParent(mayhemRoot.transform, false);
            RectTransform pRt = mayhemActivatePromptRoot.GetComponent<RectTransform>();
            pRt.anchorMin = new Vector2(0.19f, 0.01f);
            pRt.anchorMax = new Vector2(0.98f, 0.30f);
            pRt.offsetMin = Vector2.zero;
            pRt.offsetMax = Vector2.zero;
            Sprite ctrlSp = atlasCache.GetKeyIconSprite("Ctrl");
            if (ctrlSp != null)
            {
                CreateSpriteIcon("Ctrl按键图标", mayhemActivatePromptRoot.transform, ctrlSp, new Vector2(0f, 0.06f), new Vector2(0.10f, 0.94f), Color.white);
                mayhemActivatePromptText = CreateText("文案", mayhemActivatePromptRoot.transform, cnFont, "激活狂攻状态", 20,
                    TextAnchor.MiddleLeft, new Vector2(0.12f, 0f), Vector2.one, new Color(0.98f, 0.95f, 0.86f, 1f));
            }
            else
            {
                mayhemActivatePromptText = CreateText("文案", mayhemActivatePromptRoot.transform, cnFont, "[Ctrl] 激活狂攻状态", 20,
                    TextAnchor.MiddleLeft, Vector2.zero, Vector2.one, new Color(0.98f, 0.95f, 0.86f, 1f));
            }

            UnityEngine.UI.Outline promptOutline = mayhemActivatePromptText.gameObject.AddComponent<UnityEngine.UI.Outline>();
            promptOutline.effectColor = new Color(0f, 0f, 0f, 0.90f);
            promptOutline.effectDistance = new Vector2(1.4f, -1.4f);
            mayhemActivatePromptRoot.SetActive(false);

            // 靠近能量球世界空间投影紧凑 [F] + 向下箭头提示（对齐 RE4R 原版）
            interactPromptRoot = new GameObject("能量球交互提示", typeof(RectTransform));
            interactPromptRoot.transform.SetParent(parent, false);
            interactPromptRect = interactPromptRoot.GetComponent<RectTransform>();
            interactPromptRect.anchorMin = new Vector2(0.5f, 0.5f);
            interactPromptRect.anchorMax = new Vector2(0.5f, 0.5f);
            interactPromptRect.pivot = new Vector2(0.5f, 0f);
            interactPromptRect.anchoredPosition = Vector2.zero;
            interactPromptRect.sizeDelta = new Vector2(44f, 60f);

            Sprite fSp = atlasCache.GetKeyIconSprite("F");
            if (fSp != null)
            {
                CreateSpriteIcon("F按键图标", interactPromptRoot.transform, fSp, new Vector2(0.08f, 0.34f), new Vector2(0.92f, 1f), Color.white);
            }
            else
            {
                CreateText("F按键文字", interactPromptRoot.transform, numFont, "[F]", 22, TextAnchor.MiddleCenter,
                    new Vector2(0f, 0.34f), Vector2.one, Color.white);
            }

            CreateSpriteIcon("F向下箭头", interactPromptRoot.transform, GetOrCreateDownArrowSprite(),
                new Vector2(0.32f, 0.02f), new Vector2(0.68f, 0.28f), new Color(1f, 1f, 1f, 0.95f));
            interactPromptRoot.SetActive(false);

            // 终局向评分界面过渡的顶层黑幕
            transitionCurtain = CreateFullImage("终局过渡黑幕", parent, new Color(0f, 0f, 0f, 0f));
            transitionCurtain.gameObject.SetActive(false);
        }

        private static Sprite GetOrCreateDownArrowSprite()
        {
            if (downArrowSpriteCache != null)
            {
                return downArrowSpriteCache;
            }

            const int width = 24;
            const int height = 16;
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            Color32[] pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
            {
                float halfSpan = (float)y / (height - 1) * (width * 0.45f);
                float centerX = (width - 1) * 0.5f;
                for (int x = 0; x < width; x++)
                {
                    if (Mathf.Abs(x - centerX) <= halfSpan)
                    {
                        pixels[y * width + x] = new Color32(255, 255, 255, 255);
                    }
                    else
                    {
                        pixels[y * width + x] = new Color32(255, 255, 255, 0);
                    }
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            downArrowSpriteCache = Sprite.Create(tex, new Rect(0f, 0f, width, height), new Vector2(0.5f, 0.5f));
            return downArrowSpriteCache;
        }

        private static Sprite whiteFillSpriteCache;

        private static Sprite GetOrCreateWhiteFillSprite()
        {
            if (whiteFillSpriteCache != null)
            {
                return whiteFillSpriteCache;
            }

            Texture2D tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            Color[] pixels = new Color[16];
            for (int index = 0; index < pixels.Length; index++)
            {
                pixels[index] = Color.white;
            }

            tex.SetPixels(pixels);
            tex.Apply();
            whiteFillSpriteCache = Sprite.Create(tex, new Rect(0f, 0f, 4f, 4f), new Vector2(0.5f, 0.5f));
            return whiteFillSpriteCache;
        }

        private static UnityEngine.UI.Image CreateDiamondStock(string name, Transform parent, Sprite sprite, Vector2 pos)
        {
            GameObject obj = new GameObject(name, typeof(RectTransform));
            obj.transform.SetParent(parent, false);
            RectTransform rt = obj.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.zero;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(30f, 30f);
            UnityEngine.UI.Image img = obj.AddComponent<UnityEngine.UI.Image>();
            img.sprite = sprite;
            img.preserveAspect = true;
            img.raycastTarget = false;
            return img;
        }

        private static UnityEngine.UI.Image CreateFullImage(string name, Transform parent, Color color)
        {
            GameObject obj = CreateRectPanel(name, parent, Vector2.zero, Vector2.one, color);
            return obj.GetComponent<UnityEngine.UI.Image>();
        }

        private static GameObject CreateRectPanel(string name, Transform parent, Vector2 min, Vector2 max, Color color)
        {
            GameObject obj = new GameObject(name, typeof(RectTransform));
            obj.transform.SetParent(parent, false);
            RectTransform rt = obj.GetComponent<RectTransform>();
            rt.anchorMin = min;
            rt.anchorMax = max;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            UnityEngine.UI.Image img = obj.AddComponent<UnityEngine.UI.Image>();
            img.color = color;
            img.raycastTarget = false;
            return obj;
        }

        private static void CreateSpriteIcon(string name, Transform parent, Sprite sprite, Vector2 min, Vector2 max, Color color)
        {
            GameObject obj = new GameObject(name, typeof(RectTransform));
            obj.transform.SetParent(parent, false);
            RectTransform rt = obj.GetComponent<RectTransform>();
            rt.anchorMin = min;
            rt.anchorMax = max;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            UnityEngine.UI.Image img = obj.AddComponent<UnityEngine.UI.Image>();
            img.sprite = sprite;
            img.preserveAspect = true;
            img.color = color;
            img.raycastTarget = false;
        }

        private static UnityEngine.UI.Text CreateText(
            string objName,
            Transform parent,
            Font font,
            string textValue,
            int fontSize,
            TextAnchor align,
            Vector2 min,
            Vector2 max,
            Color color)
        {
            GameObject obj = new GameObject(objName, typeof(RectTransform));
            obj.transform.SetParent(parent, false);
            RectTransform rt = obj.GetComponent<RectTransform>();
            rt.anchorMin = min;
            rt.anchorMax = max;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            UnityEngine.UI.Text txt = obj.AddComponent<UnityEngine.UI.Text>();
            txt.font = font;
            txt.text = textValue;
            txt.fontSize = fontSize;
            txt.alignment = align;
            txt.color = color;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.raycastTarget = false;
            return txt;
        }
    }
}
