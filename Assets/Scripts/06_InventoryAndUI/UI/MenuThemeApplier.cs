using UnityEngine;
using UnityEngine.UI;

/// <summary>菜单公用的字体、细线和交互颜色，不接管任何业务逻辑。</summary>
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "菜单主题应用")]
public static class MenuThemeApplier
{
    public static void Apply(Transform root, UIVisualTheme theme, Transform excludedSubtree = null)
    {
        if (root == null || theme == null)
        {
            return;
        }

        foreach (Text text in root.GetComponentsInChildren<Text>(true))
        {
            if (excludedSubtree != null && text.transform.IsChildOf(excludedSubtree))
            {
                continue;
            }

            if (theme.interfaceFont != null)
            {
                text.font = theme.interfaceFont;
            }

            text.color = new Color(theme.menuText.r, theme.menuText.g, theme.menuText.b, text.color.a);
            text.lineSpacing = 1.15f;
        }

        foreach (Selectable control in root.GetComponentsInChildren<Selectable>(true))
        {
            if (excludedSubtree != null && control.transform.IsChildOf(excludedSubtree))
            {
                continue;
            }

            var colors = control.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.15f, 1.13f, 1.06f, 1f);
            colors.selectedColor = new Color(1.15f, 1.13f, 1.06f, 1f);
            colors.pressedColor = new Color(0.64f, 0.66f, 0.6f, 1f);
            colors.disabledColor = new Color(0.38f, 0.4f, 0.36f, 0.45f);
            colors.fadeDuration = theme.menuTransition;
            control.colors = colors;
            control.transition = Selectable.Transition.ColorTint;
        }
    }
}
