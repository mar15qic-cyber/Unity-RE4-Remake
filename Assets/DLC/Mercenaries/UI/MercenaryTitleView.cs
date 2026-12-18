using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace DlcMercenaries
{
    /// <summary>
    /// 佣兵模式主视觉标题界面（归属 DLC.Mercenaries，复刻 RE4R 原版布局）：
    /// 全屏里昂与村民群像主视觉 + 顶部「THE MERCENARIES」子弹 Logo + 开始游戏 / 设置选项 / 退出游戏 + 底部键位说明。
    /// </summary>
    public sealed class MercenaryTitleView : MonoBehaviour
    {
        private static readonly string[] OptionLabels =
        {
            "开始游戏",
            "设置选项",
            "退出游戏"
        };

        private static readonly string[] OptionHints =
        {
            "进入佣兵模式",
            "变更游戏设置",
            "返回主标题"
        };

        private readonly UnityEngine.UI.Text[] itemLabels = new UnityEngine.UI.Text[3];
        private readonly UnityEngine.UI.Image[] itemHighlights = new UnityEngine.UI.Image[3];
        private readonly RectTransform[] itemRects = new RectTransform[3];
        private Texture2D bottomShadeGradientTex;

        private MercenaryUiAtlasCache atlasCache;
        private UnityEngine.UI.Text hintLabel;
        private int selectedIndex;
        private Action onStartGameClicked;
        private Action onOptionsClicked;
        private Action onExitClicked;
        private bool inputLocked;

        public void Initialize(
            MercenaryUiAtlasCache cache,
            Action startCallback,
            Action optionsCallback,
            Action exitCallback)
        {
            atlasCache = cache;
            onStartGameClicked = startCallback;
            onOptionsClicked = optionsCallback;
            onExitClicked = exitCallback;
            BuildUi();
            SelectOption(0);
        }

        public void SetInputLocked(bool locked)
        {
            inputLocked = locked;
        }

        private void Update()
        {
            if (inputLocked || !gameObject.activeInHierarchy)
            {
                return;
            }

            Keyboard kb = Keyboard.current;
            bool upPressed = Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W);
            bool downPressed = Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S);
            bool confirmPressed = Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return);
            bool backPressed = Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1);

            if (kb != null)
            {
                if (kb.upArrowKey.wasPressedThisFrame || kb.wKey.wasPressedThisFrame)
                {
                    upPressed = true;
                }

                if (kb.downArrowKey.wasPressedThisFrame || kb.sKey.wasPressedThisFrame)
                {
                    downPressed = true;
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

            if (upPressed)
            {
                SelectOption((selectedIndex - 1 + OptionLabels.Length) % OptionLabels.Length);
            }
            else if (downPressed)
            {
                SelectOption((selectedIndex + 1) % OptionLabels.Length);
            }
            else if (confirmPressed)
            {
                ExecuteOption(selectedIndex);
            }
            else if (backPressed)
            {
                ExecuteOption(2);
            }

            HandleMouseHover();
        }

        private void HandleMouseHover()
        {
            Vector2 mousePos = Input.mousePosition;
            for (int index = 0; index < itemRects.Length; index++)
            {
                RectTransform rt = itemRects[index];
                if (rt != null && RectTransformUtility.RectangleContainsScreenPoint(rt, mousePos))
                {
                    if (selectedIndex != index)
                    {
                        SelectOption(index);
                    }
                    break;
                }
            }
        }

        private void BuildUi()
        {
            Font cnFont = atlasCache.ResolveChineseFont();

            GameObject bgObj = new GameObject("主视觉底图", typeof(RectTransform));
            bgObj.transform.SetParent(transform, false);
            Stretch(bgObj.GetComponent<RectTransform>());
            UnityEngine.UI.RawImage bgRaw = bgObj.AddComponent<UnityEngine.UI.RawImage>();
            bgRaw.texture = atlasCache.GetTexture("mc_ui1000_im");
            bgRaw.raycastTarget = false;
            UnityEngine.UI.AspectRatioFitter fitter = bgObj.AddComponent<UnityEngine.UI.AspectRatioFitter>();
            fitter.aspectMode = UnityEngine.UI.AspectRatioFitter.AspectMode.EnvelopeParent;
            if (bgRaw.texture != null && bgRaw.texture.height > 0)
            {
                fitter.aspectRatio = (float)bgRaw.texture.width / bgRaw.texture.height;
            }
            else
            {
                fitter.aspectRatio = 16f / 9f;
            }

            CreateSmoothShadeBand("底部暗角遮罩", transform, new Vector2(0f, 0f), new Vector2(1f, 0.34f), 0.72f);

            GameObject logoContainer = new GameObject("THE_MERCENARIES_LOGO_容器", typeof(RectTransform));
            logoContainer.transform.SetParent(transform, false);
            RectTransform logoContainerRt = logoContainer.GetComponent<RectTransform>();
            logoContainerRt.anchorMin = new Vector2(0.12f, 0.36f);
            logoContainerRt.anchorMax = new Vector2(0.88f, 0.95f);
            logoContainerRt.offsetMin = Vector2.zero;
            logoContainerRt.offsetMax = Vector2.zero;

            GameObject logoObj = new GameObject("THE_MERCENARIES_LOGO", typeof(RectTransform));
            logoObj.transform.SetParent(logoContainer.transform, false);
            Stretch(logoObj.GetComponent<RectTransform>());
            UnityEngine.UI.RawImage logoRaw = logoObj.AddComponent<UnityEngine.UI.RawImage>();
            logoRaw.texture = atlasCache.GetTexture("mc_ui1001_iam");
            logoRaw.raycastTarget = false;
            UnityEngine.UI.AspectRatioFitter logoFitter = logoObj.AddComponent<UnityEngine.UI.AspectRatioFitter>();
            logoFitter.aspectMode = UnityEngine.UI.AspectRatioFitter.AspectMode.FitInParent;
            if (logoRaw.texture != null && logoRaw.texture.height > 0)
            {
                logoFitter.aspectRatio = (float)logoRaw.texture.width / logoRaw.texture.height;
            }
            else
            {
                logoFitter.aspectRatio = 3.2f;
            }

            for (int index = 0; index < OptionLabels.Length; index++)
            {
                int capturedIndex = index;
                float top = 0.315f - index * 0.054f;
                float bottom = top - 0.048f;

                GameObject rowObj = new GameObject("菜单项_" + OptionLabels[index], typeof(RectTransform));
                rowObj.transform.SetParent(transform, false);
                RectTransform rowRt = rowObj.GetComponent<RectTransform>();
                rowRt.anchorMin = new Vector2(0.40f, bottom);
                rowRt.anchorMax = new Vector2(0.60f, top);
                rowRt.offsetMin = Vector2.zero;
                rowRt.offsetMax = Vector2.zero;
                itemRects[index] = rowRt;

                UnityEngine.UI.Image highlightImg = rowObj.AddComponent<UnityEngine.UI.Image>();
                highlightImg.color = new Color(1f, 1f, 1f, 0f);
                itemHighlights[index] = highlightImg;

                UnityEngine.UI.Button btn = rowObj.AddComponent<UnityEngine.UI.Button>();
                btn.targetGraphic = highlightImg;
                btn.transition = UnityEngine.UI.Selectable.Transition.None;
                btn.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };
                btn.onClick.AddListener(delegate
                {
                    if (!inputLocked)
                    {
                        ExecuteOption(capturedIndex);
                    }
                });

                UnityEngine.UI.Text txt = CreateText("文本", rowObj.transform, cnFont, OptionLabels[index], 26,
                    TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, Color.white);
                txt.verticalOverflow = VerticalWrapMode.Overflow;
                txt.horizontalOverflow = HorizontalWrapMode.Overflow;
                UnityEngine.UI.Outline outline = txt.gameObject.AddComponent<UnityEngine.UI.Outline>();
                outline.effectColor = new Color(0f, 0f, 0f, 0.85f);
                outline.effectDistance = new Vector2(1.5f, -1.5f);
                itemLabels[index] = txt;
            }

            hintLabel = CreateText("操作提示文案", transform, cnFont, OptionHints[0], 20, TextAnchor.MiddleCenter,
                new Vector2(0.30f, 0.072f), new Vector2(0.70f, 0.112f), new Color(0.86f, 0.85f, 0.81f, 0.92f));
            hintLabel.verticalOverflow = VerticalWrapMode.Overflow;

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

        private void SelectOption(int index)
        {
            selectedIndex = index;
            for (int i = 0; i < OptionLabels.Length; i++)
            {
                bool active = i == selectedIndex;
                if (itemLabels[i] != null)
                {
                    if (active)
                    {
                        itemLabels[i].color = new Color(0.99f, 0.98f, 0.95f, 1f);
                        itemLabels[i].fontStyle = FontStyle.Bold;
                    }
                    else
                    {
                        itemLabels[i].color = new Color(0.72f, 0.72f, 0.70f, 0.72f);
                        itemLabels[i].fontStyle = FontStyle.Normal;
                    }
                }

                if (itemHighlights[i] != null)
                {
                    itemHighlights[i].color = new Color(1f, 1f, 1f, 0f);
                }
            }

            if (hintLabel != null)
            {
                hintLabel.text = OptionHints[selectedIndex];
            }
        }

        private void ExecuteOption(int index)
        {
            if (index == 0)
            {
                if (onStartGameClicked != null)
                {
                    onStartGameClicked.Invoke();
                }
            }
            else if (index == 1)
            {
                if (onOptionsClicked != null)
                {
                    onOptionsClicked.Invoke();
                }
            }
            else if (index == 2)
            {
                if (onExitClicked != null)
                {
                    onExitClicked.Invoke();
                }
            }
        }

        private void OnDestroy()
        {
            if (bottomShadeGradientTex != null)
            {
                Destroy(bottomShadeGradientTex);
                bottomShadeGradientTex = null;
            }
        }

        private void CreateSmoothShadeBand(string name, Transform parent, Vector2 min, Vector2 max, float maxBottomAlpha)
        {
            GameObject obj = new GameObject(name, typeof(RectTransform));
            obj.transform.SetParent(parent, false);
            RectTransform rt = obj.GetComponent<RectTransform>();
            rt.anchorMin = min;
            rt.anchorMax = max;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            if (bottomShadeGradientTex == null)
            {
                bottomShadeGradientTex = new Texture2D(1, 32, TextureFormat.RGBA32, false);
                bottomShadeGradientTex.wrapMode = TextureWrapMode.Clamp;
                Color32[] pixels = new Color32[32];
                for (int y = 0; y < 32; y++)
                {
                    float t = 1f - (float)y / 31f;
                    float smoothAlpha = maxBottomAlpha * t * t;
                    pixels[y] = new Color32(0, 0, 0, (byte)Mathf.RoundToInt(Mathf.Clamp01(smoothAlpha) * 255f));
                }

                bottomShadeGradientTex.SetPixels32(pixels);
                bottomShadeGradientTex.Apply(false, false);
            }

            UnityEngine.UI.RawImage raw = obj.AddComponent<UnityEngine.UI.RawImage>();
            raw.texture = bottomShadeGradientTex;
            raw.color = Color.white;
            raw.raycastTarget = false;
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
