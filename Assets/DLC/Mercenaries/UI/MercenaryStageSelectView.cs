using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace DlcMercenaries
{
    /// <summary>
    /// 佣兵模式关卡选择与 2×4 得分纪录界面（归属 DLC.Mercenaries，复刻 RE4R 原版设计）：
    /// 上部展示 4 张斜切平行四边形关卡卡（村庄解锁 + 3 锁定 ???），
    /// 下部 2×4 战绩栏展示 8 位角色（仅里昂解锁头像，其余 7 位含艾达王为黑色剪影），长线显示得分、短线显示原版金属评级图。
    /// </summary>
    public sealed class MercenaryStageSelectView : MonoBehaviour
    {
        private readonly List<UnityEngine.UI.Image> cardFrames = new List<UnityEngine.UI.Image>(4);
        private readonly List<UnityEngine.UI.Image> cardGlows = new List<UnityEngine.UI.Image>(4);
        private readonly List<UnityEngine.UI.Image> recordPortraits = new List<UnityEngine.UI.Image>(8);
        private readonly List<UnityEngine.UI.Text> recordScoreTexts = new List<UnityEngine.UI.Text>(8);
        private readonly List<GameObject> recordLongLines = new List<GameObject>(8);
        private readonly List<UnityEngine.UI.Image> recordRankImages = new List<UnityEngine.UI.Image>(8);
        private readonly List<GameObject> recordShortLines = new List<GameObject>(8);

        private MercenaryUiAtlasCache atlasCache;
        private IReadOnlyList<MercenaryStageProfile> stages;
        private IReadOnlyList<MercenaryCharacterProfile> characters;
        private int selectedStageIndex;
        private bool inputLocked;

        private UnityEngine.UI.RawImage backdropRaw;
        private UnityEngine.UI.Image backdropDimmer;
        private UnityEngine.UI.Text stageNameText;
        private RectTransform leftArrowRect;
        private RectTransform rightArrowRect;
        private Action<MercenaryStageProfile> onStageConfirmed;
        private Action onBackRequested;

        public void Initialize(
            MercenaryUiAtlasCache cache,
            Action<MercenaryStageProfile> confirmCallback,
            Action backCallback)
        {
            atlasCache = cache;
            onStageConfirmed = confirmCallback;
            onBackRequested = backCallback;
            stages = MercenaryCharacterCatalog.CreateDefaultStages();
            characters = MercenaryCharacterCatalog.CreateDefaultCharacters();
            selectedStageIndex = 0;

            BuildUi();
            RefreshStageSelection();
        }

        public void SetInputLocked(bool locked)
        {
            inputLocked = locked;
        }

        public void RefreshRecords()
        {
            RefreshStageSelection();
        }

        private void Update()
        {
            if (inputLocked || !gameObject.activeInHierarchy || stages == null || stages.Count == 0)
            {
                return;
            }

            Keyboard kb = Keyboard.current;
            bool leftPressed = Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A);
            bool rightPressed = Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D);
            bool confirmPressed = Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return);
            bool backPressed = Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1);

            if (kb != null)
            {
                if (kb.leftArrowKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame)
                {
                    leftPressed = true;
                }

                if (kb.rightArrowKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame)
                {
                    rightPressed = true;
                }

                if (kb.spaceKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame)
                {
                    confirmPressed = true;
                }

                if (kb.escapeKey.wasPressedThisFrame)
                {
                    backPressed = true;
                }
            }

            if (leftPressed)
            {
                SelectStage((selectedStageIndex - 1 + stages.Count) % stages.Count);
            }
            else if (rightPressed)
            {
                SelectStage((selectedStageIndex + 1) % stages.Count);
            }
            else if (confirmPressed)
            {
                ConfirmCurrentStage();
            }
            else if (backPressed)
            {
                if (onBackRequested != null)
                {
                    onBackRequested.Invoke();
                }
            }
        }

        private void BuildUi()
        {
            Font cnFont = atlasCache.ResolveChineseFont();
            Font numFont = atlasCache.ResolveNumericFont();

            GameObject bgObj = new GameObject("关卡模糊背景", typeof(RectTransform));
            bgObj.transform.SetParent(transform, false);
            Stretch(bgObj.GetComponent<RectTransform>());
            backdropRaw = bgObj.AddComponent<UnityEngine.UI.RawImage>();
            backdropRaw.raycastTarget = false;
            UnityEngine.UI.AspectRatioFitter fitter = bgObj.AddComponent<UnityEngine.UI.AspectRatioFitter>();
            fitter.aspectMode = UnityEngine.UI.AspectRatioFitter.AspectMode.EnvelopeParent;
            fitter.aspectRatio = 16f / 9f;

            GameObject dimObj = new GameObject("背景压暗遮罩", typeof(RectTransform));
            dimObj.transform.SetParent(transform, false);
            Stretch(dimObj.GetComponent<RectTransform>());
            backdropDimmer = dimObj.AddComponent<UnityEngine.UI.Image>();
            backdropDimmer.color = new Color(0f, 0f, 0f, 0.56f);
            backdropDimmer.raycastTarget = false;

            CreateText("顶部副标题", transform, cnFont, "选择关卡", 21, TextAnchor.MiddleCenter,
                new Vector2(0.35f, 0.805f), new Vector2(0.65f, 0.845f), new Color(0.84f, 0.83f, 0.78f, 0.90f));

            stageNameText = CreateText("关卡大标题", transform, cnFont, "村庄", 56, TextAnchor.MiddleCenter,
                new Vector2(0.30f, 0.720f), new Vector2(0.70f, 0.810f), new Color(0.95f, 0.94f, 0.90f, 1f));
            UnityEngine.UI.Outline stageOutline = stageNameText.gameObject.AddComponent<UnityEngine.UI.Outline>();
            stageOutline.effectColor = new Color(0f, 0f, 0f, 0.85f);
            stageOutline.effectDistance = new Vector2(2f, -2f);

            GameObject bandObj = new GameObject("关卡轮播横带", typeof(RectTransform));
            bandObj.transform.SetParent(transform, false);
            RectTransform bandRt = bandObj.GetComponent<RectTransform>();
            bandRt.anchorMin = new Vector2(0f, 0.495f);
            bandRt.anchorMax = new Vector2(1f, 0.695f);
            bandRt.offsetMin = Vector2.zero;
            bandRt.offsetMax = Vector2.zero;
            UnityEngine.UI.Image bandImg = bandObj.AddComponent<UnityEngine.UI.Image>();
            bandImg.color = new Color(0.03f, 0.03f, 0.03f, 0.58f);
            bandImg.raycastTarget = false;

            Sprite dividerSp = atlasCache.GetSubSprite("mc_ui1022_iam", "Stage_Divider");
            CreateDivider("顶部分割线", bandObj.transform, dividerSp, 1f);
            CreateDivider("底部分割线", bandObj.transform, dividerSp, 0f);

            Sprite fillSp = atlasCache.GetSubSprite("mc_ui1022_iam", "StageCard_Fill");
            Sprite maskSp = atlasCache.GetSubSprite("mc_ui1022_iam", "StageCard_Mask");
            Sprite outlineSp = atlasCache.GetSubSprite("mc_ui1022_iam", "StageCard_Outline");
            Sprite selectedSp = atlasCache.GetSubSprite("mc_ui1022_iam", "StageCard_SelectedFrame");
            Sprite lockSp = atlasCache.GetSubSprite("mc_ui1022_iam", "Stage_Lock");
            Sprite arrowSp = atlasCache.GetSubSprite("mc_ui1022_iam", "Stage_ArrowLeft");

            float cardWidth = 266f;
            float cardHeight = 172f;
            float cardSpacing = 252f;
            float startX = -1.5f * cardSpacing;

            for (int index = 0; index < stages.Count; index++)
            {
                int capturedIndex = index;
                MercenaryStageProfile stage = stages[index];

                GameObject cardObj = new GameObject("关卡卡片_" + stage.StageId, typeof(RectTransform));
                cardObj.transform.SetParent(bandObj.transform, false);
                RectTransform cardRt = cardObj.GetComponent<RectTransform>();
                cardRt.anchorMin = new Vector2(0.5f, 0.5f);
                cardRt.anchorMax = new Vector2(0.5f, 0.5f);
                cardRt.pivot = new Vector2(0.5f, 0.5f);
                cardRt.anchoredPosition = new Vector2(startX + index * cardSpacing, 0f);
                cardRt.sizeDelta = new Vector2(cardWidth, cardHeight);

                UnityEngine.UI.Image fillImg = cardObj.AddComponent<UnityEngine.UI.Image>();
                fillImg.sprite = fillSp;
                fillImg.color = new Color(0.10f, 0.10f, 0.11f, 0.92f);

                UnityEngine.UI.Button cardBtn = cardObj.AddComponent<UnityEngine.UI.Button>();
                cardBtn.targetGraphic = fillImg;
                cardBtn.transition = UnityEngine.UI.Selectable.Transition.None;
                cardBtn.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };
                cardBtn.onClick.AddListener(delegate
                {
                    if (inputLocked)
                    {
                        return;
                    }

                    if (selectedStageIndex != capturedIndex)
                    {
                        SelectStage(capturedIndex);
                    }
                    else
                    {
                        ConfirmCurrentStage();
                    }
                });

                GameObject maskObj = new GameObject("平行四边形遮罩", typeof(RectTransform));
                maskObj.transform.SetParent(cardObj.transform, false);
                Stretch(maskObj.GetComponent<RectTransform>());
                UnityEngine.UI.Image maskImg = maskObj.AddComponent<UnityEngine.UI.Image>();
                maskImg.sprite = maskSp;
                maskImg.color = Color.white;
                maskImg.raycastTarget = false;
                UnityEngine.UI.Mask uiMask = maskObj.AddComponent<UnityEngine.UI.Mask>();
                uiMask.showMaskGraphic = false;

                GameObject thumbObj = new GameObject("关卡缩略图", typeof(RectTransform));
                thumbObj.transform.SetParent(maskObj.transform, false);
                Stretch(thumbObj.GetComponent<RectTransform>());
                UnityEngine.UI.RawImage thumbRaw = thumbObj.AddComponent<UnityEngine.UI.RawImage>();
                thumbRaw.raycastTarget = false;
                if (stage.IsUnlocked)
                {
                    thumbRaw.texture = atlasCache.GetTexture(stage.ThumbnailAssetAddress);
                    thumbRaw.color = Color.white;
                }
                else
                {
                    thumbRaw.texture = null;
                    thumbRaw.color = new Color(0.06f, 0.06f, 0.07f, 0.95f);
                }

                if (!stage.IsUnlocked)
                {
                    GameObject lockObj = new GameObject("锁头图标", typeof(RectTransform));
                    lockObj.transform.SetParent(cardObj.transform, false);
                    RectTransform lockRt = lockObj.GetComponent<RectTransform>();
                    lockRt.anchorMin = new Vector2(0.5f, 0.5f);
                    lockRt.anchorMax = new Vector2(0.5f, 0.5f);
                    lockRt.sizeDelta = new Vector2(44f, 44f);
                    UnityEngine.UI.Image lockImg = lockObj.AddComponent<UnityEngine.UI.Image>();
                    lockImg.sprite = lockSp;
                    lockImg.preserveAspect = true;
                    lockImg.color = new Color(0.80f, 0.80f, 0.80f, 0.85f);
                    lockImg.raycastTarget = false;
                }

                GameObject outObj = new GameObject("边框线", typeof(RectTransform));
                outObj.transform.SetParent(cardObj.transform, false);
                Stretch(outObj.GetComponent<RectTransform>());
                UnityEngine.UI.Image outImg = outObj.AddComponent<UnityEngine.UI.Image>();
                outImg.sprite = outlineSp;
                outImg.color = new Color(0.55f, 0.55f, 0.55f, 0.55f);
                outImg.raycastTarget = false;
                cardFrames.Add(outImg);

                GameObject glowObj = new GameObject("选中外发光框", typeof(RectTransform));
                glowObj.transform.SetParent(cardObj.transform, false);
                Stretch(glowObj.GetComponent<RectTransform>());
                UnityEngine.UI.Image glowImg = glowObj.AddComponent<UnityEngine.UI.Image>();
                glowImg.sprite = selectedSp;
                glowImg.color = new Color(1f, 1f, 1f, 0f);
                glowImg.raycastTarget = false;
                cardGlows.Add(glowImg);
            }

            leftArrowRect = CreateArrow("左切换箭头", bandObj.transform, arrowSp, false, delegate
            {
                if (!inputLocked)
                {
                    SelectStage((selectedStageIndex - 1 + stages.Count) % stages.Count);
                }
            });
            rightArrowRect = CreateArrow("右切换箭头", bandObj.transform, arrowSp, true, delegate
            {
                if (!inputLocked)
                {
                    SelectStage((selectedStageIndex + 1) % stages.Count);
                }
            });

            CreateText("战绩区标题", transform, cnFont, "关卡得分纪录", 24, TextAnchor.MiddleCenter,
                new Vector2(0.35f, 0.405f), new Vector2(0.65f, 0.448f), new Color(0.88f, 0.87f, 0.83f, 0.94f));

            GameObject recBand = new GameObject("得分纪录底板", typeof(RectTransform));
            recBand.transform.SetParent(transform, false);
            RectTransform recBandRt = recBand.GetComponent<RectTransform>();
            recBandRt.anchorMin = new Vector2(0.18f, 0.155f);
            recBandRt.anchorMax = new Vector2(0.82f, 0.388f);
            recBandRt.offsetMin = Vector2.zero;
            recBandRt.offsetMax = Vector2.zero;
            UnityEngine.UI.Image recBg = recBand.AddComponent<UnityEngine.UI.Image>();
            recBg.color = new Color(0.04f, 0.04f, 0.05f, 0.72f);
            recBg.raycastTarget = false;

            CreateDivider("纪录顶线", recBand.transform, dividerSp, 1f);
            CreateDivider("纪录底线", recBand.transform, dividerSp, 0f);

            for (int index = 0; index < characters.Count; index++)
            {
                int row = index / 4;
                int col = index % 4;
                float cellMinX = 0.03f + col * 0.24f;
                float cellMaxX = cellMinX + 0.22f;
                float cellMaxY = 0.88f - row * 0.44f;
                float cellMinY = cellMaxY - 0.36f;

                GameObject cellObj = new GameObject("战绩格_" + characters[index].CharacterId, typeof(RectTransform));
                cellObj.transform.SetParent(recBand.transform, false);
                RectTransform cellRt = cellObj.GetComponent<RectTransform>();
                cellRt.anchorMin = new Vector2(cellMinX, cellMinY);
                cellRt.anchorMax = new Vector2(cellMaxX, cellMaxY);
                cellRt.offsetMin = Vector2.zero;
                cellRt.offsetMax = Vector2.zero;

                GameObject frameObj = new GameObject("头像框", typeof(RectTransform));
                frameObj.transform.SetParent(cellObj.transform, false);
                RectTransform frameRt = frameObj.GetComponent<RectTransform>();
                frameRt.anchorMin = new Vector2(0f, 0f);
                frameRt.anchorMax = new Vector2(0f, 1f);
                frameRt.pivot = new Vector2(0f, 0.5f);
                frameRt.anchoredPosition = Vector2.zero;
                frameRt.sizeDelta = new Vector2(76f, 0f);
                UnityEngine.UI.Image frameBg = frameObj.AddComponent<UnityEngine.UI.Image>();
                frameBg.color = new Color(0.08f, 0.08f, 0.09f, 0.90f);
                frameBg.raycastTarget = false;
                UnityEngine.UI.Outline frameOut = frameObj.AddComponent<UnityEngine.UI.Outline>();
                frameOut.effectColor = new Color(0.45f, 0.45f, 0.42f, 0.42f);
                frameOut.effectDistance = new Vector2(1f, -1f);

                GameObject thumbObj = new GameObject("角色缩略图", typeof(RectTransform));
                thumbObj.transform.SetParent(frameObj.transform, false);
                Stretch(thumbObj.GetComponent<RectTransform>());
                UnityEngine.UI.Image thumbImg = thumbObj.AddComponent<UnityEngine.UI.Image>();
                thumbImg.preserveAspect = true;
                thumbImg.raycastTarget = false;
                recordPortraits.Add(thumbImg);

                UnityEngine.UI.Text scoreTxt = CreateText("最高分数值", cellObj.transform, numFont, string.Empty, 22,
                    TextAnchor.MiddleLeft, new Vector2(0.32f, 0.52f), new Vector2(0.98f, 0.96f),
                    new Color(0.95f, 0.94f, 0.90f, 1f));
                recordScoreTexts.Add(scoreTxt);

                GameObject longLineObj = new GameObject("长横线", typeof(RectTransform));
                longLineObj.transform.SetParent(cellObj.transform, false);
                RectTransform longRt = longLineObj.GetComponent<RectTransform>();
                longRt.anchorMin = new Vector2(0.34f, 0.68f);
                longRt.anchorMax = new Vector2(0.76f, 0.68f);
                longRt.sizeDelta = new Vector2(0f, 2f);
                UnityEngine.UI.Image longImg = longLineObj.AddComponent<UnityEngine.UI.Image>();
                longImg.color = new Color(0.78f, 0.78f, 0.76f, 0.48f);
                longImg.raycastTarget = false;
                recordLongLines.Add(longLineObj);

                GameObject rankImgObj = new GameObject("评级贴图", typeof(RectTransform));
                rankImgObj.transform.SetParent(cellObj.transform, false);
                RectTransform rankRt = rankImgObj.GetComponent<RectTransform>();
                rankRt.anchorMin = new Vector2(0.32f, 0.04f);
                rankRt.anchorMax = new Vector2(0.60f, 0.48f);
                rankRt.offsetMin = Vector2.zero;
                rankRt.offsetMax = Vector2.zero;
                UnityEngine.UI.Image rankImg = rankImgObj.AddComponent<UnityEngine.UI.Image>();
                rankImg.preserveAspect = true;
                rankImg.raycastTarget = false;
                recordRankImages.Add(rankImg);

                GameObject shortLineObj = new GameObject("短横线", typeof(RectTransform));
                shortLineObj.transform.SetParent(cellObj.transform, false);
                RectTransform shortRt = shortLineObj.GetComponent<RectTransform>();
                shortRt.anchorMin = new Vector2(0.34f, 0.25f);
                shortRt.anchorMax = new Vector2(0.46f, 0.25f);
                shortRt.sizeDelta = new Vector2(0f, 2f);
                UnityEngine.UI.Image shortImg = shortLineObj.AddComponent<UnityEngine.UI.Image>();
                shortImg.color = new Color(0.78f, 0.78f, 0.76f, 0.48f);
                shortImg.raycastTarget = false;
                recordShortLines.Add(shortLineObj);
            }

            MercenaryUiAtlasCache.CreateBottomKeyPromptBar(
                transform,
                atlasCache,
                cnFont,
                "Space",
                "确定",
                "RMB",
                "返回",
                new Vector2(0.28f, 0.022f),
                new Vector2(0.72f, 0.062f));
        }

        private void SelectStage(int index)
        {
            if (stages == null || index < 0 || index >= stages.Count)
            {
                return;
            }

            selectedStageIndex = index;
            RefreshStageSelection();
        }

        private void RefreshStageSelection()
        {
            MercenaryStageProfile stage = stages[selectedStageIndex];

            if (stage.IsUnlocked)
            {
                stageNameText.text = stage.DisplayName;
                backdropRaw.texture = atlasCache.GetTexture(stage.LoadingBackdropAssetAddress);
                backdropDimmer.color = new Color(0f, 0f, 0f, 0.46f);
            }
            else
            {
                stageNameText.text = "???";
                backdropRaw.texture = atlasCache.GetTexture(stages[0].LoadingBackdropAssetAddress);
                backdropDimmer.color = new Color(0f, 0f, 0f, 0.84f);
            }

            for (int index = 0; index < cardFrames.Count; index++)
            {
                bool isSel = index == selectedStageIndex;
                if (isSel)
                {
                    cardFrames[index].color = new Color(1f, 1f, 1f, 0.96f);
                    cardGlows[index].color = new Color(1f, 0.98f, 0.92f, 0.32f);
                }
                else
                {
                    cardFrames[index].color = new Color(0.55f, 0.55f, 0.55f, 0.48f);
                    cardGlows[index].color = new Color(1f, 1f, 1f, 0f);
                }
            }

            float cardSpacing = 252f;
            float centerX = (-1.5f + selectedStageIndex) * cardSpacing;
            if (leftArrowRect != null)
            {
                leftArrowRect.anchoredPosition = new Vector2(centerX - 152f, 0f);
            }

            if (rightArrowRect != null)
            {
                rightArrowRect.anchoredPosition = new Vector2(centerX + 152f, 0f);
            }

            for (int index = 0; index < characters.Count && index < recordPortraits.Count; index++)
            {
                MercenaryCharacterProfile charProfile = characters[index];
                if (charProfile.IsUnlocked)
                {
                    recordPortraits[index].sprite = atlasCache.GetSingleSprite(charProfile.ThumbnailAssetAddress);
                    recordPortraits[index].color = Color.white;
                }
                else
                {
                    recordPortraits[index].sprite = atlasCache.GetSingleSprite(charProfile.LockedThumbnailAssetAddress);
                    recordPortraits[index].color = new Color(0.28f, 0.28f, 0.30f, 0.92f);
                }

                MercenaryRecordEntry entry = null;
                if (stage.IsUnlocked && charProfile.IsUnlocked)
                {
                    entry = MercenarySaveStore.GetRecord(stage.StageId, charProfile.CharacterId);
                }

                if (entry != null && entry.bestScore > 0)
                {
                    recordScoreTexts[index].text = entry.bestScore.ToString("N0");
                    recordScoreTexts[index].gameObject.SetActive(true);
                    recordLongLines[index].SetActive(false);

                    Sprite rankSp = atlasCache.GetRankSmallSprite((MercenaryRank)entry.bestRankValue);
                    recordRankImages[index].sprite = rankSp;
                    recordRankImages[index].gameObject.SetActive(rankSp != null);
                    recordShortLines[index].SetActive(rankSp == null);
                }
                else
                {
                    recordScoreTexts[index].text = string.Empty;
                    recordScoreTexts[index].gameObject.SetActive(false);
                    recordLongLines[index].SetActive(true);
                    recordRankImages[index].gameObject.SetActive(false);
                    recordShortLines[index].SetActive(true);
                }
            }
        }

        private void ConfirmCurrentStage()
        {
            MercenaryStageProfile stage = stages[selectedStageIndex];
            if (!stage.IsUnlocked)
            {
                return;
            }

            if (onStageConfirmed != null)
            {
                onStageConfirmed.Invoke(stage);
            }
        }

        private static RectTransform CreateArrow(
            string name,
            Transform parent,
            Sprite arrowSprite,
            bool flipHorizontal,
            UnityEngine.Events.UnityAction onClick)
        {
            GameObject obj = new GameObject(name, typeof(RectTransform));
            obj.transform.SetParent(parent, false);
            RectTransform rt = obj.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(28f, 34f);
            if (flipHorizontal)
            {
                rt.localScale = new Vector3(-1f, 1f, 1f);
            }

            UnityEngine.UI.Image img = obj.AddComponent<UnityEngine.UI.Image>();
            img.sprite = arrowSprite;
            img.preserveAspect = true;
            img.color = Color.white;

            UnityEngine.UI.Button btn = obj.AddComponent<UnityEngine.UI.Button>();
            btn.targetGraphic = img;
            btn.transition = UnityEngine.UI.Selectable.Transition.None;
            btn.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };
            btn.onClick.AddListener(onClick);
            return rt;
        }

        private static void CreateDivider(string name, Transform parent, Sprite sprite, float anchorY)
        {
            GameObject obj = new GameObject(name, typeof(RectTransform));
            obj.transform.SetParent(parent, false);
            RectTransform rt = obj.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.08f, anchorY);
            rt.anchorMax = new Vector2(0.92f, anchorY);
            rt.sizeDelta = new Vector2(0f, 2f);
            UnityEngine.UI.Image img = obj.AddComponent<UnityEngine.UI.Image>();
            img.sprite = sprite;
            img.color = new Color(0.92f, 0.90f, 0.86f, 0.45f);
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
