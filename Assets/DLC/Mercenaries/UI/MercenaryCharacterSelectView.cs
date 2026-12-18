using System;
using System.Collections.Generic;
using GameArchitecture;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace DlcMercenaries
{
    /// <summary>
    /// 佣兵模式角色选择与公文包配装预览界面（归属 DLC.Mercenaries，复刻 RE4R 原版布局）：
    /// 左侧全尺寸角色立绘/黑色剪影、右侧 10×7 金属公文包真实道具/快捷键/绿字弹匣预览、
    /// 底部 8 名角色剪影横条（仅里昂解锁，其余 7 名含艾达王使用黑色剪影替代）。
    /// </summary>
    public sealed class MercenaryCharacterSelectView : MonoBehaviour
    {
        private readonly List<UnityEngine.UI.RawImage> stripPortraits = new List<UnityEngine.UI.RawImage>(8);
        private readonly List<GameObject> dynamicCaseItems = new List<GameObject>();

        private MercenaryUiAtlasCache atlasCache;
        private IMercenaryItemPreviewProvider previewProvider;
        private MercenaryStageProfile activeStage;
        private IReadOnlyList<MercenaryCharacterProfile> characters;
        private int selectedIndex;
        private bool inputLocked;

        private UnityEngine.UI.RawImage bigPortraitRaw;
        private UnityEngine.UI.RawImage caseRenderRaw;
        private UnityEngine.UI.AspectRatioFitter caseRenderFitter;
        private UnityEngine.UI.Text nameText;
        private UnityEngine.UI.Text detailHeaderText;
        private UnityEngine.UI.Text detailBodyText;
        private RectTransform caseGridArea;
        private GameObject caseLockedLabelObj;
        private RectTransform leftStripArrow;
        private RectTransform rightStripArrow;
        private RectTransform stripContainer;

        private Action<MercenaryStageProfile, MercenaryCharacterProfile> onConfirmLaunch;
        private Action onBackRequested;

        public void Initialize(
            MercenaryUiAtlasCache cache,
            IMercenaryItemPreviewProvider provider,
            Action<MercenaryStageProfile, MercenaryCharacterProfile> confirmCallback,
            Action backCallback)
        {
            atlasCache = cache;
            previewProvider = provider;
            onConfirmLaunch = confirmCallback;
            onBackRequested = backCallback;
            characters = MercenaryCharacterCatalog.CreateDefaultCharacters();
            selectedIndex = 0;

            BuildUi();
        }

        public void SetStageAndReset(MercenaryStageProfile stage)
        {
            activeStage = stage;
            selectedIndex = 0;
            RefreshCharacterDisplay();
        }

        public void SetInputLocked(bool locked)
        {
            inputLocked = locked;
        }

        private void Update()
        {
            if (inputLocked || !gameObject.activeInHierarchy || characters == null || characters.Count == 0)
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
                SelectCharacter((selectedIndex - 1 + characters.Count) % characters.Count);
            }
            else if (rightPressed)
            {
                SelectCharacter((selectedIndex + 1) % characters.Count);
            }
            else if (confirmPressed)
            {
                ConfirmCurrentCharacter();
            }
            else if (backPressed)
            {
                if (onBackRequested != null)
                {
                    onBackRequested.Invoke();
                }
            }
        }

        private void OnDestroy()
        {
            if (previewProvider != null)
            {
                previewProvider.ReleaseAttacheCase3DPreview();
            }
        }

        private void BuildUi()
        {
            Font cnFont = atlasCache.ResolveChineseFont();

            GameObject bgObj = new GameObject("模糊背景底图", typeof(RectTransform));
            bgObj.transform.SetParent(transform, false);
            Stretch(bgObj.GetComponent<RectTransform>());
            UnityEngine.UI.RawImage bgRaw = bgObj.AddComponent<UnityEngine.UI.RawImage>();
            bgRaw.texture = atlasCache.GetTexture("mc_ui5020_stage00_im");
            bgRaw.color = new Color(0.32f, 0.28f, 0.22f, 1f);
            bgRaw.raycastTarget = false;
            UnityEngine.UI.AspectRatioFitter bgFitter = bgObj.AddComponent<UnityEngine.UI.AspectRatioFitter>();
            bgFitter.aspectMode = UnityEngine.UI.AspectRatioFitter.AspectMode.EnvelopeParent;
            bgFitter.aspectRatio = 16f / 9f;

            CreateColorPanel("暗色渐晕遮罩", transform, Vector2.zero, Vector2.one, new Color(0.02f, 0.02f, 0.02f, 0.72f));

            GameObject portraitContainer = new GameObject("左侧立绘容器", typeof(RectTransform));
            portraitContainer.transform.SetParent(transform, false);
            RectTransform portraitContainerRt = portraitContainer.GetComponent<RectTransform>();
            portraitContainerRt.anchorMin = new Vector2(0.00f, 0.04f);
            portraitContainerRt.anchorMax = new Vector2(0.49f, 0.99f);
            portraitContainerRt.offsetMin = Vector2.zero;
            portraitContainerRt.offsetMax = Vector2.zero;

            GameObject portraitObj = new GameObject("左侧角色半身立绘", typeof(RectTransform));
            portraitObj.transform.SetParent(portraitContainer.transform, false);
            Stretch(portraitObj.GetComponent<RectTransform>());
            bigPortraitRaw = portraitObj.AddComponent<UnityEngine.UI.RawImage>();
            bigPortraitRaw.raycastTarget = false;
            UnityEngine.UI.AspectRatioFitter portraitFitter = portraitObj.AddComponent<UnityEngine.UI.AspectRatioFitter>();
            portraitFitter.aspectMode = UnityEngine.UI.AspectRatioFitter.AspectMode.FitInParent;
            portraitFitter.aspectRatio = 0.85f;

            CreateColorPanel("下方剪影护栏底色", transform, new Vector2(0f, 0f), new Vector2(1f, 0.30f), new Color(0f, 0f, 0f, 0.56f));

            CreateText("选择角色标题", transform, cnFont, "选择角色", 20, TextAnchor.MiddleLeft,
                new Vector2(0.175f, 0.515f), new Vector2(0.44f, 0.555f), new Color(0.84f, 0.82f, 0.78f, 0.92f));

            nameText = CreateText("角色名称", transform, cnFont, "里昂", 46, TextAnchor.MiddleLeft,
                new Vector2(0.175f, 0.445f), new Vector2(0.46f, 0.518f), new Color(0.96f, 0.95f, 0.92f, 1f));
            UnityEngine.UI.Outline nameOutline = nameText.gameObject.AddComponent<UnityEngine.UI.Outline>();
            nameOutline.effectColor = new Color(0f, 0f, 0f, 0.88f);
            nameOutline.effectDistance = new Vector2(1.5f, -1.5f);

            CreateColorPanel("名字分割细线", transform, new Vector2(0.175f, 0.438f), new Vector2(0.415f, 0.4405f),
                new Color(0.75f, 0.73f, 0.68f, 0.45f));

            detailHeaderText = CreateText("说明副标题", transform, cnFont, string.Empty, 19, TextAnchor.MiddleLeft,
                new Vector2(0.175f, 0.400f), new Vector2(0.44f, 0.435f), new Color(0.86f, 0.84f, 0.78f, 0.92f));

            detailBodyText = CreateText("角色或解锁说明", transform, cnFont, string.Empty, 19, TextAnchor.UpperLeft,
                new Vector2(0.175f, 0.295f), new Vector2(0.45f, 0.402f), new Color(0.88f, 0.87f, 0.83f, 0.92f));
            detailBodyText.lineSpacing = 1.25f;

            BuildAttacheCasePanel();
            BuildCharacterStrip(cnFont);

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

        private void BuildAttacheCasePanel()
        {
            Font cnFont = atlasCache.ResolveChineseFont();

            GameObject caseRoot = new GameObject("右侧三维公文包容器", typeof(RectTransform));
            caseRoot.transform.SetParent(transform, false);
            RectTransform caseRt = caseRoot.GetComponent<RectTransform>();
            caseRt.anchorMin = new Vector2(0.495f, 0.255f);
            caseRt.anchorMax = new Vector2(0.965f, 0.995f);
            caseRt.offsetMin = Vector2.zero;
            caseRt.offsetMax = Vector2.zero;

            GameObject rtObj = new GameObject("三维公文包画面", typeof(RectTransform));
            rtObj.transform.SetParent(caseRoot.transform, false);
            RectTransform rtRect = rtObj.GetComponent<RectTransform>();
            Stretch(rtRect);
            caseRenderRaw = rtObj.AddComponent<UnityEngine.UI.RawImage>();
            caseRenderRaw.color = Color.white;
            caseRenderRaw.raycastTarget = false;
            caseRenderFitter = rtObj.AddComponent<UnityEngine.UI.AspectRatioFitter>();
            caseRenderFitter.aspectMode = UnityEngine.UI.AspectRatioFitter.AspectMode.FitInParent;
            caseRenderFitter.aspectRatio = 1.0f;

            caseGridArea = rtRect;

            UnityEngine.UI.Text lockedTxt = CreateText("公文包未解锁问号", caseGridArea, cnFont, "???", 34, TextAnchor.MiddleCenter,
                Vector2.zero, Vector2.one, new Color(0.86f, 0.84f, 0.80f, 0.90f));
            caseLockedLabelObj = lockedTxt.gameObject;
        }

        private void BuildCharacterStrip(Font cnFont)
        {
            GameObject stripObj = new GameObject("底部八人选择横条", typeof(RectTransform));
            stripObj.transform.SetParent(transform, false);
            stripContainer = stripObj.GetComponent<RectTransform>();
            stripContainer.anchorMin = new Vector2(0.08f, 0.095f);
            stripContainer.anchorMax = new Vector2(0.92f, 0.335f);
            stripContainer.offsetMin = Vector2.zero;
            stripContainer.offsetMax = Vector2.zero;

            for (int index = 0; index < characters.Count; index++)
            {
                int capturedIndex = index;
                MercenaryCharacterProfile charProfile = characters[index];
                float cellWidth = 1f / characters.Count;
                float minX = index * cellWidth;
                float maxX = minX + cellWidth;

                GameObject slotObj = new GameObject("底部角色_" + charProfile.CharacterId, typeof(RectTransform));
                slotObj.transform.SetParent(stripContainer, false);
                RectTransform slotRt = slotObj.GetComponent<RectTransform>();
                slotRt.anchorMin = new Vector2(minX, 0f);
                slotRt.anchorMax = new Vector2(maxX, 1f);
                slotRt.offsetMin = Vector2.zero;
                slotRt.offsetMax = Vector2.zero;

                UnityEngine.UI.Image clickSurface = slotObj.AddComponent<UnityEngine.UI.Image>();
                clickSurface.color = new Color(1f, 1f, 1f, 0f);

                UnityEngine.UI.Button slotBtn = slotObj.AddComponent<UnityEngine.UI.Button>();
                slotBtn.targetGraphic = clickSurface;
                slotBtn.transition = UnityEngine.UI.Selectable.Transition.None;
                slotBtn.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };
                slotBtn.onClick.AddListener(delegate
                {
                    if (inputLocked)
                    {
                        return;
                    }

                    if (selectedIndex != capturedIndex)
                    {
                        SelectCharacter(capturedIndex);
                    }
                    else
                    {
                        ConfirmCurrentCharacter();
                    }
                });

                GameObject imgObj = new GameObject("立绘缩略", typeof(RectTransform));
                imgObj.transform.SetParent(slotObj.transform, false);
                Stretch(imgObj.GetComponent<RectTransform>());
                UnityEngine.UI.RawImage raw = imgObj.AddComponent<UnityEngine.UI.RawImage>();
                raw.raycastTarget = false;
                if (charProfile.IsUnlocked)
                {
                    raw.texture = atlasCache.GetTexture(charProfile.ThumbnailAssetAddress);
                    raw.color = Color.white;
                }
                else
                {
                    raw.texture = atlasCache.GetTexture(charProfile.LockedThumbnailAssetAddress);
                    raw.color = new Color(0.82f, 0.82f, 0.82f, 0.94f);
                }

                UnityEngine.UI.AspectRatioFitter fitter = imgObj.AddComponent<UnityEngine.UI.AspectRatioFitter>();
                fitter.aspectMode = UnityEngine.UI.AspectRatioFitter.AspectMode.FitInParent;
                fitter.aspectRatio = 0.85f;

                stripPortraits.Add(raw);
            }

            Sprite arrowSp = atlasCache.GetSubSprite("mc_ui1040_iam", "Case_ArrowLeft");
            leftStripArrow = CreateStripArrow("选人左箭头", stripContainer, arrowSp, false, delegate
            {
                if (!inputLocked)
                {
                    SelectCharacter((selectedIndex - 1 + characters.Count) % characters.Count);
                }
            });
            rightStripArrow = CreateStripArrow("选人右箭头", stripContainer, arrowSp, true, delegate
            {
                if (!inputLocked)
                {
                    SelectCharacter((selectedIndex + 1) % characters.Count);
                }
            });
        }

        private void SelectCharacter(int index)
        {
            if (characters == null || index < 0 || index >= characters.Count)
            {
                return;
            }

            selectedIndex = index;
            RefreshCharacterDisplay();
        }

        private void RefreshCharacterDisplay()
        {
            MercenaryCharacterProfile profile = characters[selectedIndex];
            bigPortraitRaw.texture = atlasCache.GetTexture(profile.PortraitAssetAddress);

            if (profile.IsUnlocked)
            {
                bigPortraitRaw.color = Color.white;
                if (caseRenderRaw != null)
                {
                    caseRenderRaw.color = Color.white;
                }
                nameText.text = profile.DisplayName;
                detailHeaderText.text = string.Empty;
                detailBodyText.text = profile.Description;
                caseLockedLabelObj.SetActive(false);
                RebuildAttacheCaseItems(profile);
            }
            else
            {
                bigPortraitRaw.color = new Color(0.14f, 0.14f, 0.15f, 0.96f);
                if (caseRenderRaw != null)
                {
                    caseRenderRaw.color = new Color(0.24f, 0.24f, 0.26f, 0.90f);
                }
                nameText.text = "???";
                detailHeaderText.text = "解锁条件：";
                detailBodyText.text = profile.UnlockCondition;
                ClearAttacheCaseItems();
                RenderAttacheCaseTexture(null, false);
                caseLockedLabelObj.SetActive(true);
            }

            for (int index = 0; index < stripPortraits.Count; index++)
            {
                bool isUnlocked = characters[index].IsUnlocked;
                bool isSel = index == selectedIndex;
                if (isUnlocked)
                {
                    if (isSel)
                    {
                        stripPortraits[index].color = Color.white;
                    }
                    else
                    {
                        stripPortraits[index].color = new Color(0.85f, 0.85f, 0.85f, 0.88f);
                    }
                }
                else
                {
                    if (isSel)
                    {
                        stripPortraits[index].color = Color.white;
                    }
                    else
                    {
                        stripPortraits[index].color = new Color(0.75f, 0.75f, 0.75f, 0.90f);
                    }
                }
            }

            float cellWidth = 1f / characters.Count;
            float centerXNorm = (selectedIndex + 0.5f) * cellWidth;
            if (leftStripArrow != null)
            {
                leftStripArrow.anchorMin = new Vector2(centerXNorm - 0.058f, 0.44f);
                leftStripArrow.anchorMax = new Vector2(centerXNorm - 0.058f, 0.44f);
                leftStripArrow.anchoredPosition = Vector2.zero;
            }

            if (rightStripArrow != null)
            {
                rightStripArrow.anchorMin = new Vector2(centerXNorm + 0.058f, 0.44f);
                rightStripArrow.anchorMax = new Vector2(centerXNorm + 0.058f, 0.44f);
                rightStripArrow.anchoredPosition = Vector2.zero;
            }
        }

        private void ClearAttacheCaseItems()
        {
            for (int index = 0; index < dynamicCaseItems.Count; index++)
            {
                if (dynamicCaseItems[index] != null)
                {
                    Destroy(dynamicCaseItems[index]);
                }
            }

            dynamicCaseItems.Clear();
        }

        private void RenderAttacheCaseTexture(IReadOnlyList<MercenaryLoadoutSlotSpec> slots, bool showItems)
        {
            if (previewProvider == null || caseRenderRaw == null)
            {
                return;
            }

            Texture caseTex = previewProvider.RenderAttacheCase3DPreview(slots, showItems);
            caseRenderRaw.texture = caseTex;
            if (caseTex != null && caseTex.height > 0 && caseRenderFitter != null)
            {
                caseRenderFitter.aspectRatio = (float)caseTex.width / caseTex.height;
            }
        }

        private void RebuildAttacheCaseItems(MercenaryCharacterProfile profile)
        {
            ClearAttacheCaseItems();
            if (profile.InitialLoadoutSlots == null || previewProvider == null)
            {
                RenderAttacheCaseTexture(null, false);
                return;
            }

            RenderAttacheCaseTexture(profile.InitialLoadoutSlots, true);

            Font numFont = atlasCache.ResolveNumericFont();
            Sprite gearSprite = atlasCache.GetSubSprite("mc_ui1040_iam", "Case_GearIcon");

            for (int index = 0; index < profile.InitialLoadoutSlots.Count; index++)
            {
                MercenaryLoadoutSlotSpec spec = profile.InitialLoadoutSlots[index];
                MercenaryItemPreviewInfo previewInfo;
                if (!previewProvider.TryResolveItemPreview(spec.ItemId, spec.ResourcesPath, out previewInfo))
                {
                    continue;
                }

                int cellW = previewInfo.GridWidth;
                int cellH = previewInfo.GridHeight;
                int turns = spec.EffectiveRotationQuarterTurns;
                if (turns == 1 || turns == 3)
                {
                    cellW = previewInfo.GridHeight;
                    cellH = previewInfo.GridWidth;
                }

                Rect projRect;
                if (!previewProvider.TryProjectCaseCellToNormalizedRect(spec.GridX, spec.GridY, cellW, cellH, out projRect))
                {
                    float gridW = MercenaryCharacterCatalog.AttacheCaseWidth;
                    float gridH = MercenaryCharacterCatalog.AttacheCaseHeight;
                    projRect = new Rect(
                        spec.GridX / gridW,
                        1f - (spec.GridY + cellH) / gridH,
                        cellW / gridW,
                        cellH / gridH);
                }

                GameObject itemObj = new GameObject("格位角标_" + spec.ItemId, typeof(RectTransform));
                itemObj.transform.SetParent(caseGridArea, false);
                RectTransform itemRt = itemObj.GetComponent<RectTransform>();
                itemRt.anchorMin = new Vector2(projRect.xMin, projRect.yMin);
                itemRt.anchorMax = new Vector2(projRect.xMax, projRect.yMax);
                itemRt.offsetMin = Vector2.zero;
                itemRt.offsetMax = Vector2.zero;
                dynamicCaseItems.Add(itemObj);

                if (spec.ShortcutSlot > 0)
                {
                    GameObject badgeObj = CreateColorPanel("快捷键角标", itemObj.transform,
                        new Vector2(0.02f, 0.96f), new Vector2(0.02f, 0.96f),
                        new Color(0.06f, 0.06f, 0.06f, 0.88f));
                    RectTransform badgeRt = badgeObj.GetComponent<RectTransform>();
                    badgeRt.pivot = new Vector2(0f, 1f);
                    badgeRt.anchoredPosition = new Vector2(3f, -3f);
                    badgeRt.sizeDelta = new Vector2(20f, 20f);
                    UnityEngine.UI.Outline badgeOut = badgeObj.AddComponent<UnityEngine.UI.Outline>();
                    badgeOut.effectColor = new Color(0.76f, 0.76f, 0.74f, 0.62f);
                    badgeOut.effectDistance = new Vector2(0.8f, -0.8f);
                    UnityEngine.UI.Text badgeTxt = CreateText("数字", badgeObj.transform, numFont, spec.ShortcutSlot.ToString(), 12,
                        TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, new Color(0.95f, 0.95f, 0.93f, 1f));
                    badgeTxt.horizontalOverflow = HorizontalWrapMode.Overflow;
                    badgeTxt.verticalOverflow = VerticalWrapMode.Overflow;
                    badgeTxt.resizeTextForBestFit = false;
                }

                if (spec.MagazineAmmo > 0)
                {
                    UnityEngine.UI.Text magTxt = CreateText("弹匣数", itemObj.transform, numFont, spec.MagazineAmmo.ToString(), 21,
                        TextAnchor.LowerRight, new Vector2(0.35f, 0.04f), new Vector2(0.95f, 0.45f),
                        new Color(0.38f, 0.94f, 0.46f, 1f));
                    magTxt.horizontalOverflow = HorizontalWrapMode.Overflow;
                    magTxt.verticalOverflow = VerticalWrapMode.Overflow;
                    UnityEngine.UI.Outline magOut = magTxt.gameObject.AddComponent<UnityEngine.UI.Outline>();
                    magOut.effectColor = new Color(0f, 0f, 0f, 0.95f);
                    magOut.effectDistance = new Vector2(1.4f, -1.4f);
                }
                else if (spec.StackCount > 1)
                {
                    UnityEngine.UI.Text stackTxt = CreateText("堆叠数", itemObj.transform, numFont, spec.StackCount.ToString(), 19,
                        TextAnchor.LowerRight, new Vector2(0.35f, 0.04f), new Vector2(0.95f, 0.48f),
                        new Color(0.96f, 0.96f, 0.93f, 1f));
                    stackTxt.horizontalOverflow = HorizontalWrapMode.Overflow;
                    stackTxt.verticalOverflow = VerticalWrapMode.Overflow;
                    UnityEngine.UI.Outline stackOut = stackTxt.gameObject.AddComponent<UnityEngine.UI.Outline>();
                    stackOut.effectColor = new Color(0f, 0f, 0f, 0.95f);
                    stackOut.effectDistance = new Vector2(1.4f, -1.4f);
                }

                if (previewInfo.IsKnife)
                {
                    CreateColorPanel("小刀满耐久条", itemObj.transform, new Vector2(0.16f, 0.10f), new Vector2(0.84f, 0.18f),
                        new Color(0.86f, 0.92f, 0.86f, 0.95f));
                }

                if (!string.IsNullOrWhiteSpace(spec.AttachedScopeItemId) || !string.IsNullOrWhiteSpace(spec.ReserveAttachmentLabel))
                {
                    GameObject gearObj = new GameObject("配件图标", typeof(RectTransform));
                    gearObj.transform.SetParent(itemObj.transform, false);
                    RectTransform gearRt = gearObj.GetComponent<RectTransform>();
                    gearRt.anchorMin = new Vector2(0f, 0f);
                    gearRt.anchorMax = new Vector2(0f, 0f);
                    gearRt.pivot = new Vector2(0f, 0f);
                    gearRt.anchoredPosition = new Vector2(4f, 4f);
                    gearRt.sizeDelta = new Vector2(18f, 18f);
                    UnityEngine.UI.Image gearImg = gearObj.AddComponent<UnityEngine.UI.Image>();
                    gearImg.sprite = gearSprite;
                    gearImg.preserveAspect = true;
                    gearImg.raycastTarget = false;
                    if (!string.IsNullOrWhiteSpace(spec.AttachedScopeItemId))
                    {
                        gearImg.color = Color.white;
                    }
                    else
                    {
                        gearImg.color = new Color(0.75f, 0.75f, 0.75f, 0.48f);
                    }
                }
            }
        }

        private void ConfirmCurrentCharacter()
        {
            MercenaryCharacterProfile profile = characters[selectedIndex];
            if (!profile.IsUnlocked)
            {
                return;
            }

            if (onConfirmLaunch != null && activeStage != null)
            {
                onConfirmLaunch.Invoke(activeStage, profile);
            }
        }

        private static RectTransform CreateStripArrow(
            string name,
            Transform parent,
            Sprite arrowSprite,
            bool flipHorizontal,
            UnityEngine.Events.UnityAction onClick)
        {
            GameObject obj = new GameObject(name, typeof(RectTransform));
            obj.transform.SetParent(parent, false);
            RectTransform rt = obj.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(22f, 28f);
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

        private static GameObject CreateColorPanel(string name, Transform parent, Vector2 min, Vector2 max, Color color)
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
