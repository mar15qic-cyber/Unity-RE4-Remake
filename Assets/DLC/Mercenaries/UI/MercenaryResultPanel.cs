using System;
using System.Collections;
using GameArchitecture;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace DlcMercenaries
{
    /// <summary>
    /// 佣兵模式局末「战绩」全屏结算界面（归属 DLC.Mercenaries，严禁直改 Time.timeScale）：
    /// 1:1 复刻 RE4R 原版全屏布局：左侧里昂立绘 + 中央细线分隔数据表（杀敌数/最高连杀/游戏分数/剩余时间奖励/总分数+新纪录）
    /// + 右侧金属大评级图章 + 底部原版键帽图标（[Space] 选择关卡 / [Tab] 重新开始）。
    /// </summary>
    public sealed class MercenaryResultPanel : MonoBehaviour
    {
        private readonly MercenaryUiAtlasCache atlasCache = new MercenaryUiAtlasCache();

        private Action restartAction;
        private Action returnStageAction;
        private Action<string> playCueAction;
        private bool actionDispatched;
        private bool revealFinished;
        private Coroutine revealRoutine;

        private readonly CanvasGroup[] rowGroups = new CanvasGroup[5];
        private Text baseScoreValueText;
        private Text timeBonusValueText;
        private Text totalScoreValueText;
        private GameObject newRecordObj;
        private RectTransform rankStampRect;
        private CanvasGroup rankStampGroup;
        private RectTransform rankStarburstRect;
        private MercenaryRulesModel cachedModel;

        public static MercenaryResultPanel ShowResult(
            MercenaryRulesModel model,
            bool isNewRecord,
            Action onRestartClicked,
            Action onReturnTitleClicked)
        {
            return ShowResult(model, isNewRecord, onRestartClicked, onReturnTitleClicked, null);
        }

        public static MercenaryResultPanel ShowResult(
            MercenaryRulesModel model,
            bool isNewRecord,
            Action onRestartClicked,
            Action onReturnTitleClicked,
            Action<string> onPlayAudioCue)
        {
            GameObject canvasObj = new GameObject("佣兵模式结算画布");
            Canvas canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 26000;

            CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            canvasObj.AddComponent<GraphicRaycaster>();

            MercenaryResultPanel panel = canvasObj.AddComponent<MercenaryResultPanel>();
            panel.playCueAction = onPlayAudioCue;
            panel.BuildUi(canvasObj.transform, model, isNewRecord, onRestartClicked, onReturnTitleClicked);
            return panel;
        }

        private void OnDestroy()
        {
            if (revealRoutine != null)
            {
                StopCoroutine(revealRoutine);
                revealRoutine = null;
            }

            atlasCache.Dispose();
        }

        private void Update()
        {
            if (actionDispatched)
            {
                return;
            }

            bool spacePressed = Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return);
            bool tabPressed = Input.GetKeyDown(KeyCode.Tab);

            Keyboard kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.spaceKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame)
                {
                    spacePressed = true;
                }

                if (kb.tabKey.wasPressedThisFrame)
                {
                    tabPressed = true;
                }
            }

            if (spacePressed)
            {
                if (!revealFinished)
                {
                    FinishRevealImmediately();
                    return;
                }

                TriggerReturnStage();
            }
            else if (tabPressed)
            {
                if (!revealFinished)
                {
                    FinishRevealImmediately();
                    return;
                }

                TriggerRestart();
            }
        }

        private void TriggerReturnStage()
        {
            if (actionDispatched)
            {
                return;
            }

            actionDispatched = true;
            Destroy(gameObject);
            if (returnStageAction != null)
            {
                returnStageAction.Invoke();
            }
        }

        private void TriggerRestart()
        {
            if (actionDispatched)
            {
                return;
            }

            actionDispatched = true;
            Destroy(gameObject);
            if (restartAction != null)
            {
                restartAction.Invoke();
            }
        }

        private void BuildUi(
            Transform parent,
            MercenaryRulesModel model,
            bool isNewRecord,
            Action onRestartClicked,
            Action onReturnTitleClicked)
        {
            restartAction = onRestartClicked;
            returnStageAction = onReturnTitleClicked;
            cachedModel = model;
            actionDispatched = false;
            revealFinished = false;

            Font cnFont = atlasCache.ResolveChineseFont();
            Font numFont = atlasCache.ResolveNumericFont();

            // 全屏暗景村庄背景 + 渐晕压暗
            GameObject bgObj = new GameObject("战绩模糊底图", typeof(RectTransform));
            bgObj.transform.SetParent(parent, false);
            Stretch(bgObj.GetComponent<RectTransform>());
            RawImage bgRaw = bgObj.AddComponent<RawImage>();
            bgRaw.texture = atlasCache.GetTexture("mc_ui5020_stage00_im");
            bgRaw.color = new Color(0.28f, 0.25f, 0.20f, 1f);
            bgRaw.raycastTarget = true;
            AspectRatioFitter bgFitter = bgObj.AddComponent<AspectRatioFitter>();
            bgFitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            bgFitter.aspectRatio = 16f / 9f;

            CreateColorPanel("暗色压暗遮罩", parent, Vector2.zero, Vector2.one, new Color(0.015f, 0.015f, 0.018f, 0.78f));

            // 左侧里昂全尺寸半身立绘
            GameObject portraitContainer = new GameObject("左侧里昂容器", typeof(RectTransform));
            portraitContainer.transform.SetParent(parent, false);
            RectTransform portraitContainerRt = portraitContainer.GetComponent<RectTransform>();
            portraitContainerRt.anchorMin = new Vector2(-0.04f, 0.00f);
            portraitContainerRt.anchorMax = new Vector2(0.36f, 0.99f);
            portraitContainerRt.offsetMin = Vector2.zero;
            portraitContainerRt.offsetMax = Vector2.zero;

            GameObject portraitObj = new GameObject("里昂立绘", typeof(RectTransform));
            portraitObj.transform.SetParent(portraitContainer.transform, false);
            Stretch(portraitObj.GetComponent<RectTransform>());
            RawImage portraitRaw = portraitObj.AddComponent<RawImage>();
            portraitRaw.texture = atlasCache.GetTexture("mc_ui1030_cha00_0_iam");
            portraitRaw.color = Color.white;
            portraitRaw.raycastTarget = false;
            AspectRatioFitter portraitFitter = portraitObj.AddComponent<AspectRatioFitter>();
            portraitFitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            portraitFitter.aspectRatio = 0.85f;

            // 中央战绩数据列
            GameObject centerCol = new GameObject("战绩数据列", typeof(RectTransform));
            centerCol.transform.SetParent(parent, false);
            RectTransform colRt = centerCol.GetComponent<RectTransform>();
            colRt.anchorMin = new Vector2(0.335f, 0.140f);
            colRt.anchorMax = new Vector2(0.655f, 0.865f);
            colRt.offsetMin = Vector2.zero;
            colRt.offsetMax = Vector2.zero;

            Text header = CreateText("战绩标题", centerCol.transform, cnFont, "战绩", 48, TextAnchor.MiddleCenter,
                new Vector2(0f, 0.835f), new Vector2(1f, 0.975f), new Color(0.93f, 0.92f, 0.88f, 1f));
            AddSoftOutline(header);

            // 杀敌数
            CreateHairline(centerCol.transform, 0.805f);
            rowGroups[0] = CreateStatRow(centerCol.transform, cnFont, numFont, "杀敌数", model.TotalKills.ToString(), 0.700f, 0.798f, out _);

            // 最高连杀数
            CreateHairline(centerCol.transform, 0.692f);
            rowGroups[1] = CreateStatRow(centerCol.transform, cnFont, numFont, "最高连杀数", model.MaxComboCount.ToString(), 0.588f, 0.686f, out _);

            // 游戏分数
            CreateHairline(centerCol.transform, 0.578f);
            rowGroups[2] = CreateStatRow(centerCol.transform, cnFont, numFont, "游戏分数", "0", 0.474f, 0.572f, out baseScoreValueText);

            // 剩余时间奖励
            CreateHairline(centerCol.transform, 0.465f);
            GameObject timeRowObj = CreateRowGroupObj("剩余时间奖励行", centerCol.transform, 0.315f, 0.455f, out rowGroups[3]);
            CreateText("剩余时间奖励_标签", timeRowObj.transform, cnFont, "剩余时间奖励", 21, TextAnchor.MiddleLeft,
                new Vector2(0.02f, 0.36f), new Vector2(0.48f, 0.96f), new Color(0.76f, 0.75f, 0.71f, 0.90f));
            timeBonusValueText = CreateText("剩余时间奖励_数值", timeRowObj.transform, numFont, "+0",
                31, TextAnchor.MiddleRight, new Vector2(0.45f, 0.42f), new Vector2(0.98f, 0.98f),
                new Color(0.94f, 0.93f, 0.90f, 1f));
            AddSoftOutline(timeBonusValueText);
            string subTimeText = model.RemainingSeconds.ToString("0.00") + " 秒   ×"
                + MercenaryRulesModel.DefaultRemainingSecondPoints.ToString("N0");
            CreateText("剩余时间明细", timeRowObj.transform, cnFont, subTimeText, 16, TextAnchor.MiddleRight,
                new Vector2(0.35f, 0f), new Vector2(0.98f, 0.42f), new Color(0.70f, 0.69f, 0.65f, 0.85f));

            // 总分数
            CreateHairline(centerCol.transform, 0.305f);
            GameObject totalRowObj = CreateRowGroupObj("总分数行", centerCol.transform, 0.105f, 0.285f, out rowGroups[4]);
            CreateText("总分数_标签", totalRowObj.transform, cnFont, "总分数", 22, TextAnchor.MiddleLeft,
                new Vector2(0.02f, 0.33f), new Vector2(0.40f, 0.94f), new Color(0.84f, 0.83f, 0.78f, 0.95f));
            totalScoreValueText = CreateText("总分数_数值", totalRowObj.transform, numFont, "0",
                50, TextAnchor.MiddleRight, new Vector2(0.36f, 0.28f), new Vector2(0.98f, 1f),
                new Color(0.92f, 0.72f, 0.34f, 1f));
            AddSoftOutline(totalScoreValueText);

            if (isNewRecord)
            {
                Text newRecTxt = CreateText("新纪录标识", totalRowObj.transform, cnFont, "新纪录", 18, TextAnchor.MiddleRight,
                    new Vector2(0.55f, 0f), new Vector2(0.98f, 0.32f), new Color(0.86f, 0.84f, 0.76f, 0.90f));
                newRecordObj = newRecTxt.gameObject;
                newRecordObj.SetActive(false);
            }

            CreateHairline(centerCol.transform, 0.088f);

            // 右侧评价星芒光效 + 大号金属评级图章
            GameObject rankHolder = new GameObject("评级盖章区", typeof(RectTransform));
            rankHolder.transform.SetParent(parent, false);
            rankStampRect = rankHolder.GetComponent<RectTransform>();
            rankStampRect.anchorMin = new Vector2(0.68f, 0.33f);
            rankStampRect.anchorMax = new Vector2(0.93f, 0.70f);
            rankStampRect.offsetMin = Vector2.zero;
            rankStampRect.offsetMax = Vector2.zero;
            rankStampGroup = rankHolder.AddComponent<CanvasGroup>();
            rankStampGroup.alpha = 0f;

            Sprite starburstSp = atlasCache.GetSingleSprite("mc_ui2720_iam");
            if (starburstSp != null)
            {
                GameObject starObj = new GameObject("评价星芒底效", typeof(RectTransform));
                starObj.transform.SetParent(rankHolder.transform, false);
                rankStarburstRect = starObj.GetComponent<RectTransform>();
                rankStarburstRect.anchorMin = new Vector2(-0.18f, -0.18f);
                rankStarburstRect.anchorMax = new Vector2(1.18f, 1.18f);
                rankStarburstRect.offsetMin = Vector2.zero;
                rankStarburstRect.offsetMax = Vector2.zero;
                Image starImg = starObj.AddComponent<Image>();
                starImg.sprite = starburstSp;
                starImg.color = new Color(1f, 0.88f, 0.42f, 0.55f);
                starImg.preserveAspect = true;
                starImg.raycastTarget = false;
            }

            Sprite rankSprite = atlasCache.GetRankLargeSprite(model.CurrentRank);
            if (rankSprite != null)
            {
                GameObject rankObj = new GameObject("评级金属图章", typeof(RectTransform));
                rankObj.transform.SetParent(rankHolder.transform, false);
                Stretch(rankObj.GetComponent<RectTransform>());
                Image rankImg = rankObj.AddComponent<Image>();
                rankImg.sprite = rankSprite;
                rankImg.preserveAspect = true;
                rankImg.raycastTarget = false;
            }
            else
            {
                string rankLabel = MercenaryRulesModel.FormatRankLabel(model.CurrentRank);
                CreateText("评级文本", rankHolder.transform, numFont, rankLabel, 96, TextAnchor.MiddleCenter,
                    Vector2.zero, Vector2.one, new Color(0.95f, 0.78f, 0.32f, 1f));
            }

            // 底部居中键帽提示（可点击 + 支持 Space/Tab 快捷键）
            GameObject bottomBar = new GameObject("底部操作提示栏", typeof(RectTransform));
            bottomBar.transform.SetParent(parent, false);
            RectTransform barRt = bottomBar.GetComponent<RectTransform>();
            barRt.anchorMin = new Vector2(0.32f, 0.025f);
            barRt.anchorMax = new Vector2(0.68f, 0.072f);
            barRt.offsetMin = Vector2.zero;
            barRt.offsetMax = Vector2.zero;

            HorizontalLayoutGroup hGroup = bottomBar.AddComponent<HorizontalLayoutGroup>();
            hGroup.childAlignment = TextAnchor.MiddleCenter;
            hGroup.spacing = 46f;
            hGroup.childControlWidth = true;
            hGroup.childControlHeight = true;
            hGroup.childForceExpandWidth = false;
            hGroup.childForceExpandHeight = false;

            GameObject stageBtnObj = MercenaryUiAtlasCache.CreateSingleKeyPromptGroup(
                bottomBar.transform, "选择关卡按钮", atlasCache.GetKeyIconSprite("Space"), "选择关卡", cnFont, 18, 34f, 28f);
            AddTransparentButton(stageBtnObj, TriggerReturnStage);

            GameObject retryBtnObj = MercenaryUiAtlasCache.CreateSingleKeyPromptGroup(
                bottomBar.transform, "重新开始按钮", atlasCache.GetKeyIconSprite("Tab"), "重新开始", cnFont, 18, 32f, 28f);
            AddTransparentButton(retryBtnObj, TriggerRestart);

            revealRoutine = StartCoroutine(RevealSequenceRoutine(model, isNewRecord));
        }

        private IEnumerator RevealSequenceRoutine(MercenaryRulesModel model, bool isNewRecord)
        {
            for (int index = 0; index < rowGroups.Length; index++)
            {
                if (rowGroups[index] != null)
                {
                    rowGroups[index].alpha = 0f;
                }
            }

            yield return new WaitForSecondsRealtime(0.18f);

            // 逐行淡入前两行（杀敌数与最高连杀数）
            for (int rowIndex = 0; rowIndex <= 1; rowIndex++)
            {
                yield return FadeRowGroup(rowGroups[rowIndex], 0.18f);
                PlayAudioCue("score_tick");
                yield return new WaitForSecondsRealtime(0.08f);
            }

            // 游戏分数滚动
            yield return FadeRowGroup(rowGroups[2], 0.16f);
            yield return RollIntText(baseScoreValueText, 0, model.BaseGameScore, 0.42f, string.Empty);

            // 剩余时间奖励滚动
            yield return FadeRowGroup(rowGroups[3], 0.16f);
            yield return RollIntText(timeBonusValueText, 0, model.TimeBonusScore, 0.35f, "+");

            // 总分数滚动
            yield return FadeRowGroup(rowGroups[4], 0.16f);
            yield return RollIntText(totalScoreValueText, 0, model.Score, 0.50f, string.Empty);
            if (isNewRecord && newRecordObj != null)
            {
                newRecordObj.SetActive(true);
            }

            yield return new WaitForSecondsRealtime(0.18f);

            // 右侧评价图章星芒旋入与盖章
            PlayAudioCue("rank_stamp");
            if (rankStampGroup != null && rankStampRect != null)
            {
                float stampDuration = 0.28f;
                float elapsed = 0f;
                while (elapsed < stampDuration)
                {
                    elapsed += Time.unscaledDeltaTime;
                    float t = Mathf.Clamp01(elapsed / stampDuration);
                    rankStampGroup.alpha = t;
                    float scale = Mathf.Lerp(1.85f, 1.0f, Mathf.SmoothStep(0f, 1f, t));
                    rankStampRect.localScale = new Vector3(scale, scale, 1f);
                    if (rankStarburstRect != null)
                    {
                        rankStarburstRect.Rotate(0f, 0f, 140f * Time.unscaledDeltaTime);
                    }

                    yield return null;
                }

                rankStampGroup.alpha = 1f;
                rankStampRect.localScale = Vector3.one;
            }

            revealFinished = true;
            revealRoutine = null;
        }

        private void FinishRevealImmediately()
        {
            if (revealRoutine != null)
            {
                StopCoroutine(revealRoutine);
                revealRoutine = null;
            }

            for (int index = 0; index < rowGroups.Length; index++)
            {
                if (rowGroups[index] != null)
                {
                    rowGroups[index].alpha = 1f;
                }
            }

            if (cachedModel != null)
            {
                if (baseScoreValueText != null)
                {
                    baseScoreValueText.text = cachedModel.BaseGameScore.ToString("N0");
                }

                if (timeBonusValueText != null)
                {
                    timeBonusValueText.text = "+" + cachedModel.TimeBonusScore.ToString("N0");
                }

                if (totalScoreValueText != null)
                {
                    totalScoreValueText.text = cachedModel.Score.ToString("N0");
                }
            }

            if (newRecordObj != null)
            {
                newRecordObj.SetActive(true);
            }

            if (rankStampGroup != null)
            {
                rankStampGroup.alpha = 1f;
            }

            if (rankStampRect != null)
            {
                rankStampRect.localScale = Vector3.one;
            }

            revealFinished = true;
        }

        private IEnumerator FadeRowGroup(CanvasGroup group, float duration)
        {
            if (group == null)
            {
                yield break;
            }

            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                group.alpha = Mathf.Clamp01(elapsed / duration);
                yield return null;
            }

            group.alpha = 1f;
        }

        private IEnumerator RollIntText(Text targetText, int fromVal, int toVal, float duration, string prefix)
        {
            if (targetText == null)
            {
                yield break;
            }

            float elapsed = 0f;
            float tickAccumulator = 0f;
            while (elapsed < duration)
            {
                float dt = Time.unscaledDeltaTime;
                elapsed += dt;
                tickAccumulator += dt;
                float t = Mathf.Clamp01(elapsed / duration);
                int current = Mathf.RoundToInt(Mathf.Lerp(fromVal, toVal, t));
                targetText.text = prefix + current.ToString("N0");
                if (tickAccumulator >= 0.06f && toVal > 0)
                {
                    tickAccumulator = 0f;
                    PlayAudioCue("score_tick");
                }

                yield return null;
            }

            targetText.text = prefix + toVal.ToString("N0");
        }

        private void PlayAudioCue(string cueKey)
        {
            if (playCueAction != null)
            {
                playCueAction.Invoke(cueKey);
            }
        }

        private static void AddTransparentButton(GameObject obj, UnityEngine.Events.UnityAction onClick)
        {
            Image hitImg = obj.AddComponent<Image>();
            hitImg.color = new Color(1f, 1f, 1f, 0f);
            Button btn = obj.AddComponent<Button>();
            btn.targetGraphic = hitImg;
            btn.transition = Selectable.Transition.None;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };
            btn.onClick.AddListener(onClick);
        }

        private static GameObject CreateRowGroupObj(string objName, Transform parent, float minY, float maxY, out CanvasGroup group)
        {
            GameObject rowObj = new GameObject(objName, typeof(RectTransform));
            rowObj.transform.SetParent(parent, false);
            RectTransform rt = rowObj.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, minY);
            rt.anchorMax = new Vector2(1f, maxY);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            group = rowObj.AddComponent<CanvasGroup>();
            group.alpha = 0f;
            return rowObj;
        }

        private static CanvasGroup CreateStatRow(
            Transform parent,
            Font cnFont,
            Font numFont,
            string label,
            string value,
            float minY,
            float maxY,
            out Text valTxt)
        {
            CanvasGroup group;
            GameObject rowObj = CreateRowGroupObj(label + "_行", parent, minY, maxY, out group);
            CreateText(label + "_标签", rowObj.transform, cnFont, label, 21, TextAnchor.MiddleLeft,
                new Vector2(0.02f, 0f), new Vector2(0.50f, 1f), new Color(0.76f, 0.75f, 0.71f, 0.90f));
            valTxt = CreateText(label + "_数值", rowObj.transform, numFont, value, 32, TextAnchor.MiddleRight,
                new Vector2(0.45f, 0f), new Vector2(0.98f, 1f), new Color(0.95f, 0.94f, 0.91f, 1f));
            AddSoftOutline(valTxt);
            return group;
        }

        private static void CreateHairline(Transform parent, float yNorm)
        {
            CreateColorPanel("分隔细线_" + yNorm.ToString("0.00"), parent,
                new Vector2(0f, yNorm), new Vector2(1f, yNorm + 0.0022f),
                new Color(0.78f, 0.77f, 0.74f, 0.28f));
        }

        private static void AddSoftOutline(Text txt)
        {
            Outline outline = txt.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0f, 0f, 0f, 0.85f);
            outline.effectDistance = new Vector2(1.4f, -1.4f);
        }

        private static GameObject CreateColorPanel(string objName, Transform parent, Vector2 min, Vector2 max, Color color)
        {
            GameObject obj = new GameObject(objName, typeof(RectTransform));
            obj.transform.SetParent(parent, false);
            RectTransform rect = obj.GetComponent<RectTransform>();
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            Image img = obj.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            return obj;
        }

        private static Text CreateText(
            string objName,
            Transform parent,
            Font font,
            string text,
            int size,
            TextAnchor align,
            Vector2 min,
            Vector2 max,
            Color color)
        {
            GameObject obj = new GameObject(objName, typeof(RectTransform));
            obj.transform.SetParent(parent, false);
            RectTransform rect = obj.GetComponent<RectTransform>();
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            Text txt = obj.AddComponent<Text>();
            txt.font = font;
            txt.text = text;
            txt.fontSize = size;
            txt.alignment = align;
            txt.color = color;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.raycastTarget = false;
            return txt;
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }
    }
}
