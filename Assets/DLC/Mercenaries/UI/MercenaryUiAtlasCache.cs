using System;
using System.Collections.Generic;
using GameArchitecture;
using UnityEngine;
using YooAsset;

namespace DlcMercenaries
{
    /// <summary>
    /// 佣兵模式原版 UI 贴图、UVS 子精灵与字体缓存（归属 DLC.Mercenaries）：
    /// 优先从 YooAsset「DLC_Mercenaries」分包加载，开发期或未打热更包时自动回退 Resources/MercenariesUI，
    /// 并在销毁/退出时统一释放全部 AssetHandle。
    /// </summary>
    public sealed class MercenaryUiAtlasCache
    {
        private readonly List<HandleBase> assetHandles = new List<HandleBase>();
        private readonly Dictionary<string, Texture2D> textureCache = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        private readonly Dictionary<string, Sprite> subSpriteCache = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        private readonly Dictionary<string, Sprite> singleSpriteCache = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        private readonly Dictionary<string, Sprite> keyIconCache = new Dictionary<string, Sprite>(StringComparer.Ordinal);

        private IMercenaryItemPreviewProvider previewProvider;
        private Font cachedChineseFont;
        private Font cachedNumericFont;
        private bool yooManifestUnavailable;

        public void SetPreviewProvider(IMercenaryItemPreviewProvider provider)
        {
            previewProvider = provider;
        }

        public Font ResolveChineseFont()
        {
            if (cachedChineseFont != null)
            {
                return cachedChineseFont;
            }

            if (previewProvider != null)
            {
                cachedChineseFont = previewProvider.ResolveChineseFont();
                if (cachedChineseFont != null)
                {
                    return cachedChineseFont;
                }
            }

            GameObject holder = Resources.Load<GameObject>("MercenariesUI/MercenaryFontHolder");
            if (holder != null)
            {
                UnityEngine.UI.Text cn = holder.GetComponent<UnityEngine.UI.Text>();
                if (cn != null && cn.font != null)
                {
                    cachedChineseFont = cn.font;
                    return cachedChineseFont;
                }
            }

            cachedChineseFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            return cachedChineseFont;
        }

        public Font ResolveNumericFont()
        {
            if (cachedNumericFont != null)
            {
                return cachedNumericFont;
            }

            if (previewProvider != null)
            {
                cachedNumericFont = previewProvider.ResolveNumericFont();
                if (cachedNumericFont != null)
                {
                    return cachedNumericFont;
                }
            }

            Font oswald = Resources.Load<Font>("MercenariesUI/Oswald-Medium");
            if (oswald != null)
            {
                cachedNumericFont = oswald;
                return cachedNumericFont;
            }

            cachedNumericFont = ResolveChineseFont();
            return cachedNumericFont;
        }

        public Texture2D GetTexture(string assetKey)
        {
            if (string.IsNullOrWhiteSpace(assetKey))
            {
                return null;
            }

            Texture2D existing;
            if (textureCache.TryGetValue(assetKey, out existing))
            {
                return existing;
            }

            Texture2D loaded = null;
            ResourcePackage pkg;
            AssetInfo info;
            if (TryResolveInitializedPackage(out pkg) && TryGetValidAssetInfo(pkg, assetKey, out info))
            {
                AssetHandle handle = pkg.LoadAssetSync<Texture2D>(assetKey);
                if (handle != null)
                {
                    assetHandles.Add(handle);
                    loaded = handle.AssetObject as Texture2D;
                }
            }

            if (loaded == null)
            {
                loaded = Resources.Load<Texture2D>("MercenariesUI/" + assetKey);
            }

            textureCache[assetKey] = loaded;
            return loaded;
        }

        public Sprite GetSingleSprite(string assetKey)
        {
            if (string.IsNullOrWhiteSpace(assetKey))
            {
                return null;
            }

            Sprite cached;
            if (singleSpriteCache.TryGetValue(assetKey, out cached))
            {
                return cached;
            }

            Sprite loaded = null;
            ResourcePackage pkg;
            AssetInfo info;
            if (TryResolveInitializedPackage(out pkg) && TryGetValidAssetInfo(pkg, assetKey, out info))
            {
                AssetHandle handle = pkg.LoadAssetSync<Sprite>(assetKey);
                if (handle != null)
                {
                    assetHandles.Add(handle);
                    loaded = handle.AssetObject as Sprite;
                }
            }

            if (loaded == null)
            {
                loaded = Resources.Load<Sprite>("MercenariesUI/" + assetKey);
            }

            if (loaded == null)
            {
                Texture2D tex = GetTexture(assetKey);
                if (tex != null)
                {
                    loaded = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f));
                }
            }

            singleSpriteCache[assetKey] = loaded;
            return loaded;
        }

        public Sprite GetSubSprite(string atlasKey, string spriteName)
        {
            if (string.IsNullOrWhiteSpace(atlasKey) || string.IsNullOrWhiteSpace(spriteName))
            {
                return null;
            }

            string cacheKey = atlasKey + "::" + spriteName;
            Sprite cached;
            if (subSpriteCache.TryGetValue(cacheKey, out cached))
            {
                return cached;
            }

            Sprite[] sprites = null;
            ResourcePackage pkg;
            AssetInfo info;
            if (TryResolveInitializedPackage(out pkg) && TryGetValidAssetInfo(pkg, atlasKey, out info))
            {
                SubAssetsHandle handle = pkg.LoadSubAssetsSync<Sprite>(atlasKey);
                if (handle != null)
                {
                    assetHandles.Add(handle);
                    IReadOnlyList<Sprite> loadedSprites = handle.GetSubAssetObjects<Sprite>();
                    if (loadedSprites != null && loadedSprites.Count > 0)
                    {
                        Sprite[] copied = new Sprite[loadedSprites.Count];
                        for (int index = 0; index < loadedSprites.Count; index++)
                        {
                            copied[index] = loadedSprites[index];
                        }

                        sprites = copied;
                    }
                }
            }

            if (sprites == null || sprites.Length == 0)
            {
                sprites = Resources.LoadAll<Sprite>("MercenariesUI/" + atlasKey);
            }

            if (sprites != null)
            {
                for (int index = 0; index < sprites.Length; index++)
                {
                    Sprite sp = sprites[index];
                    if (sp != null)
                    {
                        subSpriteCache[atlasKey + "::" + sp.name] = sp;
                    }
                }
            }

            Sprite resolved;
            subSpriteCache.TryGetValue(cacheKey, out resolved);
            return resolved;
        }

        public Sprite GetKeyIconSprite(string keyName)
        {
            if (string.IsNullOrWhiteSpace(keyName))
            {
                return null;
            }

            Sprite cached;
            if (keyIconCache.TryGetValue(keyName, out cached))
            {
                return cached;
            }

            Sprite loaded = Resources.Load<Sprite>("NativeInteractionArt/Key_" + keyName);
            keyIconCache[keyName] = loaded;
            return loaded;
        }

        public static GameObject CreateBottomKeyPromptBar(
            Transform parent,
            MercenaryUiAtlasCache cache,
            Font font,
            string key1,
            string label1,
            string key2,
            string label2,
            Vector2 anchorMin,
            Vector2 anchorMax,
            int fontSize = 18)
        {
            GameObject barObj = new GameObject("底部键位提示栏", typeof(RectTransform));
            barObj.transform.SetParent(parent, false);
            RectTransform barRt = barObj.GetComponent<RectTransform>();
            barRt.anchorMin = anchorMin;
            barRt.anchorMax = anchorMax;
            barRt.offsetMin = Vector2.zero;
            barRt.offsetMax = Vector2.zero;

            UnityEngine.UI.HorizontalLayoutGroup outerLayout = barObj.AddComponent<UnityEngine.UI.HorizontalLayoutGroup>();
            outerLayout.childAlignment = TextAnchor.MiddleCenter;
            outerLayout.spacing = 42f;
            outerLayout.childControlWidth = true;
            outerLayout.childControlHeight = true;
            outerLayout.childForceExpandWidth = false;
            outerLayout.childForceExpandHeight = false;

            if (!string.IsNullOrEmpty(label1))
            {
                Sprite sp1 = null;
                if (cache != null)
                {
                    sp1 = cache.GetKeyIconSprite(key1);
                }

                CreateSingleKeyPromptGroup(barObj.transform, "键位_" + key1, sp1, label1, font, fontSize, 32f, 26f);
            }

            if (!string.IsNullOrEmpty(label2))
            {
                Sprite sp2 = null;
                if (cache != null)
                {
                    sp2 = cache.GetKeyIconSprite(key2);
                }

                CreateSingleKeyPromptGroup(barObj.transform, "键位_" + key2, sp2, label2, font, fontSize, 28f, 28f);
            }

            return barObj;
        }

        public static GameObject CreateSingleKeyPromptGroup(
            Transform parent,
            string objName,
            Sprite keySprite,
            string labelText,
            Font font,
            int fontSize,
            float iconWidth,
            float iconHeight)
        {
            GameObject groupObj = new GameObject(objName, typeof(RectTransform));
            groupObj.transform.SetParent(parent, false);

            UnityEngine.UI.HorizontalLayoutGroup layout = groupObj.AddComponent<UnityEngine.UI.HorizontalLayoutGroup>();
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.spacing = 8f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;

            if (keySprite != null)
            {
                GameObject iconObj = new GameObject("图标", typeof(RectTransform));
                iconObj.transform.SetParent(groupObj.transform, false);
                UnityEngine.UI.Image iconImg = iconObj.AddComponent<UnityEngine.UI.Image>();
                iconImg.sprite = keySprite;
                iconImg.preserveAspect = true;
                iconImg.raycastTarget = false;
                UnityEngine.UI.LayoutElement iconLayout = iconObj.AddComponent<UnityEngine.UI.LayoutElement>();
                iconLayout.preferredWidth = iconWidth;
                iconLayout.preferredHeight = iconHeight;
            }

            GameObject txtObj = new GameObject("文字", typeof(RectTransform));
            txtObj.transform.SetParent(groupObj.transform, false);
            UnityEngine.UI.Text txt = txtObj.AddComponent<UnityEngine.UI.Text>();
            txt.font = font;
            txt.text = labelText;
            txt.fontSize = fontSize;
            txt.alignment = TextAnchor.MiddleLeft;
            txt.color = new Color(0.86f, 0.85f, 0.81f, 0.94f);
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.raycastTarget = false;
            UnityEngine.UI.Outline outline = txtObj.AddComponent<UnityEngine.UI.Outline>();
            outline.effectColor = new Color(0f, 0f, 0f, 0.88f);
            outline.effectDistance = new Vector2(1.2f, -1.2f);
            UnityEngine.UI.LayoutElement txtLayout = txtObj.AddComponent<UnityEngine.UI.LayoutElement>();
            txtLayout.preferredHeight = Mathf.Max(26f, fontSize + 8f);

            return groupObj;
        }

        public Sprite GetRankLargeSprite(MercenaryRank rank)
        {
            string name = ResolveLargeRankSpriteName(rank);
            return GetSubSprite("mc_ui1020_iam", name);
        }

        public Sprite GetRankSmallSprite(MercenaryRank rank)
        {
            string name = ResolveSmallRankSpriteName(rank);
            return GetSubSprite("mc_ui1021_iam", name);
        }

        private static string ResolveLargeRankSpriteName(MercenaryRank rank)
        {
            if (rank == MercenaryRank.SPlusPlus)
            {
                return "Rank_SPlusPlus";
            }

            if (rank == MercenaryRank.SPlus)
            {
                return "Rank_SPlus";
            }

            if (rank == MercenaryRank.S)
            {
                return "Rank_S";
            }

            if (rank == MercenaryRank.A)
            {
                return "Rank_A";
            }

            if (rank == MercenaryRank.B)
            {
                return "Rank_B";
            }

            return "Rank_None";
        }

        private static string ResolveSmallRankSpriteName(MercenaryRank rank)
        {
            if (rank == MercenaryRank.SPlusPlus)
            {
                return "RecordRank_SPlusPlus";
            }

            if (rank == MercenaryRank.SPlus)
            {
                return "RecordRank_SPlus";
            }

            if (rank == MercenaryRank.S)
            {
                return "RecordRank_S";
            }

            if (rank == MercenaryRank.A)
            {
                return "RecordRank_A";
            }

            if (rank == MercenaryRank.B)
            {
                return "RecordRank_B";
            }

            return "RecordRank_None";
        }

        private static bool TryResolveInitializedPackage(out ResourcePackage package)
        {
            package = null;
            if (!YooAssets.IsInitialized)
            {
                return false;
            }

            if (!YooAssets.TryGetPackage("DLC_Mercenaries", out package) || package == null)
            {
                return false;
            }

            if (package.InitializeStatus != EOperationStatus.Succeeded)
            {
                package = null;
                return false;
            }

            return true;
        }

        private bool TryGetValidAssetInfo(ResourcePackage package, string assetKey, out AssetInfo info)
        {
            info = null;
            if (yooManifestUnavailable || package == null || string.IsNullOrWhiteSpace(assetKey))
            {
                return false;
            }

            try
            {
                info = package.GetAssetInfo(assetKey);
                if (info != null && info.IsValid)
                {
                    return true;
                }
            }
            catch (Exception)
            {
                yooManifestUnavailable = true;
            }

            info = null;
            return false;
        }

        public void Dispose()
        {
            yooManifestUnavailable = false;
            for (int index = 0; index < assetHandles.Count; index++)
            {
                HandleBase handle = assetHandles[index];
                if (handle != null)
                {
                    handle.Release();
                }
            }

            assetHandles.Clear();
            textureCache.Clear();
            subSpriteCache.Clear();
            singleSpriteCache.Clear();
            keyIconCache.Clear();
        }
    }
}
