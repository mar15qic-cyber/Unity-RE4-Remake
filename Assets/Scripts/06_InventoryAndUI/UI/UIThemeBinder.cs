using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 将视觉主题中的图片应用到场景对象。
/// 一个绑定器可以服务整个画布，也可以只服务单个面板。
/// </summary>
public class UIThemeBinder : MonoBehaviour
{
    [Serializable]
    public sealed class ImageBinding
    {
        public Image target;
        public UIVisualRole role;
        /// <summary>是否应用图片后将图片组件颜色重置为白色。应用图片后将图片组件颜色重置为白色。</summary>
        [Tooltip("应用图片后将图片组件颜色重置为白色")]
        public bool resetColor = true;
        /// <summary>是否应用图片后使用图片原始尺寸。应用图片后使用图片原始尺寸。</summary>
        [Tooltip("应用图片后使用图片原始尺寸")]
        public bool useNativeSize;
    }

    [Serializable]
    public sealed class SelectableBinding
    {
        public Selectable target;
        public UIVisualRole normal = UIVisualRole.ButtonNormal;
        public UIVisualRole highlighted = UIVisualRole.ButtonHighlighted;
        public UIVisualRole pressed = UIVisualRole.ButtonPressed;
        public UIVisualRole disabled = UIVisualRole.ButtonDisabled;
    }

    [Header("主题")]
    public UIVisualTheme theme;
    /// <summary>是否组件启用时自动应用主题。组件启用时自动应用主题。</summary>
    [Tooltip("组件启用时自动应用主题")]
    public bool applyOnEnable = true;
    [Header("图片绑定")]
    public ImageBinding[] images;
    [Header("可交互控件绑定")]
    public SelectableBinding[] selectables;
    [Header("可选光标管理器")]
    public UICursorManager cursorManager;
    void OnEnable()
    {
        if (applyOnEnable)
        {
            ApplyTheme();
        }
    }

    [ContextMenu("应用界面主题")]
    public void ApplyTheme()
    {
        if (theme == null)
        {
            return;
        }

        ApplyImages();
        ApplySelectables();
        ApplyCursor();
    }

    void ApplyImages()
    {
        if (images == null)
        {
            return;
        }

        for (int i = 0; i < images.Length; i++)
        {
            ImageBinding binding = images[i];
            if (binding == null || binding.target == null)
            {
                continue;
            }

            Sprite sprite = theme.GetSprite(binding.role);
            if (sprite == null)
            {
                continue;
            }

            binding.target.sprite = sprite;
            if (binding.resetColor)
            {
                binding.target.color = Color.white;
            }

            if (binding.useNativeSize)
            {
                binding.target.SetNativeSize();
            }
        }
    }

    void ApplySelectables()
    {
        if (selectables == null)
        {
            return;
        }

        for (int i = 0; i < selectables.Length; i++)
        {
            SelectableBinding binding = selectables[i];
            if (binding == null || binding.target == null)
            {
                continue;
            }

            Image image = binding.target.targetGraphic as Image;
            Sprite normal = theme.GetSprite(binding.normal);
            if (image != null && normal != null)
            {
                image.sprite = normal;
            }

            SpriteState state = binding.target.spriteState;
            state.highlightedSprite = theme.GetSprite(binding.highlighted);
            state.pressedSprite = theme.GetSprite(binding.pressed);
            state.disabledSprite = theme.GetSprite(binding.disabled);
            binding.target.spriteState = state;
            binding.target.transition = Selectable.Transition.SpriteSwap;
        }
    }

    void ApplyCursor()
    {
        if (cursorManager == null)
        {
            return;
        }

        if (theme.cursorDefault != null)
        {
            cursorManager.defaultCursorTex = theme.cursorDefault;
        }

        if (theme.cursorHighlighted != null)
        {
            cursorManager.pressedCursorTex = theme.cursorHighlighted;
        }
    }
}
